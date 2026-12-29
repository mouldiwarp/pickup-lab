using System.IO;
using PickupLab.Core;

namespace PickupLab.App.Services;

/// Result of reading the data folder. `Error` is set (and `Library` is whatever could be read) when something failed.
public sealed record LoadResult(Library Library, UpdatesDb Updates, string? Error, bool SamplesHidden = false,
                                IReadOnlyList<string>? UnreadableBatches = null);

/// Thin layer between the view models and Core's `Store` (the same JSON files, backups and sync as the Mac app).
///
/// Rule: opening a library never writes to it. Load only reads; missing files mean "empty", a missing
/// options.json means the built-in defaults, held in memory only. The only writes are explicit user actions
/// (edits, sync), and Store snapshots the library into backups/ before changing it.
public sealed class LibraryService
{
    public AppConfig Config { get; private set; }
    public DataPaths Paths => Store.Paths;
    public Store Store { get; private set; }

    public LibraryService(AppConfig config)
    {
        Config = config;
        Store = NewStore(config);
    }

    static Store NewStore(AppConfig c) => new(new DataPaths(c), c.BackupsToKeep) { Trash = RecycleBin.Instance };

    public void UseConfig(AppConfig config)
    {
        if (new DataPaths(config) != Store.Paths) Store = NewStore(config);
        else Store.SetBackupsToKeep(config.BackupsToKeep);
        Config = config;
    }

    /// Reads captures, pickups, options, sync log and pending updates. Never throws, never writes.
    public LoadResult Load()
    {
        var errors = new List<string>();
        T Read<T>(string file, Func<T> read, Func<T> fallback)
        {
            try { return read(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException)
            {
                errors.Add($"{file}: {e.Message}");
                return fallback();
            }
        }
        var captures = Read("captures.json", Store.LoadCaptures, () => new CapturesDb());
        var pickups = Read("pickups.json", Store.LoadPickups, () => new PickupsDb());
        // Store.LoadOptions writes the defaults when options.json is missing; opening a library shouldn't.
        var options = Read("options.json", () => JsonFile.Read<OptionsConfig>(Paths.Options) ?? Options.Defaults, () => Options.Defaults);
        var syncLog = Read("sync-log.json", Store.LoadSyncLog, () => new List<SyncLogEntry>());
        // The built-in samples are added in memory, never written to the data folder.
        var sampleState = Read("samples.json", Store.LoadSampleState, () => new SampleState());
        var merged = SampleLibrary.Merged(captures.Captures, pickups.Pickups, sampleState);
        captures.Captures = merged.Captures;
        pickups.Pickups = merged.Pickups;
        var updates = Read("updates.json", Store.LoadUpdates, () => new UpdatesDb());

        var batches = Store.LoadBatches();

        Library lib;
        try
        {
            lib = new Library(captures.Captures, pickups.Pickups, options, syncLog, batches.Batches);
        }
        catch (Exception e)
        {
            errors.Add("Could not build the library: " + e.Message);
            lib = new Library([], [], Options.Defaults, []);
        }
        var error = errors.Count == 0 ? null : "Could not read the data folder: " + string.Join("; ", errors);
        return new LoadResult(lib, updates, error, sampleState.Hidden, batches.Unreadable);
    }

    /// Saves edited pickups (snapshot first). Returns how many actually changed. Throws on I/O errors.
    public int UpdatePickups(IReadOnlyList<Pickup> edits) => Store.UpdatePickups(edits);

    /// Checks the device and downloads anything new, off the UI thread. Never modifies the device.
    /// Cancelling `ct` stops after the file in progress; `progress` is called from a worker thread.
    /// Re-sync one pickup from the analyser (Store.ResyncPickupAsync), off the UI thread.
    public Task<ResyncResult> ResyncAsync(string pickupId)
    {
        var c = Config;
        var store = Store;
        return Task.Run(() => store.ResyncPickupAsync(pickupId, new DeviceClient(c), c.InGuitar));
    }

    public Task<SyncLogEntry> SyncAsync(bool background, bool full, CancellationToken ct = default, Action<SyncProgress>? progress = null)
    {
        var c = Config;
        var opts = new SyncOptions
        {
            Quiet = background,
            FullCheck = full,
            AskBeforeUpdating = c.AskBeforeApplyingUpdates,
            DelayBetweenDownloadsMs = c.DelayBetweenDownloadsMs,
            InGuitar = c.InGuitar,
            Progress = progress,
        };
        var store = Store;
        // ct isn't passed to Task.Run: a sync cancelled before it starts still returns its "Sync cancelled" entry.
        return Task.Run(() => store.SyncAsync(new DeviceClient(c), opts, ct));
    }

    /// Raw capture text for "Show raw file". Read-only.
    public string? ReadRaw(Capture c)
    {
        try
        {
            var p = Paths.RawFile(c.RawPath);
            return File.Exists(p) ? File.ReadAllText(p) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    // MARK: Device

    /// Strips a scheme, path and single-colon port from what the user typed. Port of DeviceAddressEditor's cleanHost.
    public static string CleanHost(string raw)
    {
        var s = raw.Trim();
        var scheme = s.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) s = s[(scheme + 3)..];
        var slash = s.IndexOf('/');
        if (slash >= 0) s = s[..slash];
        if (s.Count(ch => ch == ':') == 1) s = s[..s.IndexOf(':')];
        return s.Trim();
    }

    /// Splits "host:port" typed into the address box. Returns the port only when it is a valid single-colon port.
    public static (string Host, int? Port) ParseAddress(string raw)
    {
        var s = raw.Trim();
        var scheme = s.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) s = s[(scheme + 3)..];
        var slash = s.IndexOf('/');
        if (slash >= 0) s = s[..slash];
        if (s.Count(ch => ch == ':') == 1)
        {
            var parts = s.Split(':');
            if (int.TryParse(parts[1], out var port) && port is >= 1 and <= 65535) return (parts[0].Trim(), port);
            return (parts[0].Trim(), null);
        }
        return (s.Trim(), null);
    }

    public bool DeviceConfigured => CleanHost(Config.DeviceHost).Length > 0;

    /// Read-only connection test: which software the device has, then its file listing.
    public static async Task<string> TestConnectionAsync(string host, int port, double timeoutSeconds)
    {
        var h = CleanHost(host);
        if (h.Length == 0) return "No device address set. Add the Tonefinder's IP in Settings > Device.";
        try
        {
            var client = new DeviceClient(h, port, listTimeout: Math.Clamp(timeoutSeconds, 1, 60));
            var software = await Task.Run(() => new DirectControlClient(h, port).FirmwareAsync()).ConfigureAwait(false);
            var files = await Task.Run(() => client.ListAsync()).ConfigureAwait(false);
            return $"Connected: {files.Count} capture file{(files.Count == 1 ? "" : "s")} on the device. {software.Text}{(software.IsOutdated ? " " + Firmware.Short : "")}";
        }
        catch (Exception e) { return "Failed: " + e.Message; }
    }
}
