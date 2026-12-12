using System.IO;
using System.Net.Http;
using PickupLab.App.Interim; // TODO(core-merge): remove; Library/PickupView come from PickupLab.Core.
using PickupLab.Core;

namespace PickupLab.App.Services;

/// Result of reading the data folder. `Error` is set (and `Library` is whatever could be read) when something failed.
public sealed record LoadResult(Library Library, UpdatesDb Updates, string? Error);

/// Thin data layer between the view models and the data folder.
///
/// TODO(core-merge): this stands in for Core-B's Store (Store.cs) and Core-A's Library (Library.cs).
/// The public methods mirror Store.swift (load / updatePickups / snapshot) so view models don't change when
/// the real Store lands: replace the bodies with calls to `Store` and `new Library(...)`.
///
/// Rule: opening a library never writes to it. Load only reads; missing files mean "empty", a missing
/// options.json means the built-in defaults, held in memory only. The only writes are explicit user edits,
/// each preceded by a snapshot in backups/ (same format as the Mac app).
public sealed class LibraryService
{
    public AppConfig Config { get; private set; }
    public DataPaths Paths { get; private set; }

    public LibraryService(AppConfig config)
    {
        Config = config;
        Paths = new DataPaths(config);
    }

    public void UseConfig(AppConfig config)
    {
        Config = config;
        Paths = new DataPaths(config);
    }

    /// Reads captures, pickups, options, sync log and pending updates. Never throws, never writes.
    public LoadResult Load()
    {
        var errors = new List<string>();
        T Read<T>(string path, Func<T> fallback) where T : class
        {
            try { return JsonFile.Read<T>(path) ?? fallback(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException)
            {
                errors.Add($"{Path.GetFileName(path)}: {e.Message}");
                return fallback();
            }
        }
        // TODO(core-merge): Store.LoadCaptures / LoadPickups / LoadOptions / LoadSyncLog / LoadUpdates.
        // Note the Mac Store.loadOptions writes the defaults when options.json is missing; this deliberately doesn't.
        var captures = Read(Paths.Captures, () => new CapturesDb());
        var pickups = Read(Paths.Pickups, () => new PickupsDb());
        var options = Read(Paths.Options, () => Options.Defaults);
        var syncLog = Read(Paths.SyncLog, () => new List<SyncLogEntry>());
        var updates = Read(Paths.Updates, () => new UpdatesDb());

        Library lib;
        try
        {
            // TODO(core-merge): new PickupLab.Core.Library(captures, pickups, options, syncLog) with DNA estimates.
            lib = new Library(captures.Captures, pickups.Pickups, options, syncLog);
        }
        catch (Exception e)
        {
            errors.Add("Could not build the library: " + e.Message);
            lib = Library.Empty;
        }
        var error = errors.Count == 0 ? null : "Could not read the data folder: " + string.Join("; ", errors);
        return new LoadResult(lib, updates, error);
    }

    /// Saves edited pickups. Keeps capture ids and creation dates, skips unchanged records,
    /// snapshots the library first and stamps updatedAt. Port of Store.updatePickups.
    /// Returns the number of pickups actually changed. Throws on I/O errors (callers show them).
    /// TODO(core-merge): replace with Store.UpdatePickups(edits).
    public int UpdatePickups(IReadOnlyList<Pickup> edits)
    {
        if (edits.Count == 0) return 0;
        var db = JsonFile.Read<PickupsDb>(Paths.Pickups)
                 ?? throw new IOException("pickups.json is missing, so there is nothing to edit.");
        var changed = 0;
        var now = Iso.Now();
        foreach (var e in edits)
        {
            var i = db.Pickups.FindIndex(p => p.Id == e.Id);
            if (i < 0) continue;
            var old = db.Pickups[i];
            var n = e.Copy();
            n.CaptureIds = [.. old.CaptureIds];
            n.CreatedAt = old.CreatedAt;
            n.UpdatedAt = old.UpdatedAt;
            if (JsonFile.Serialize(n) == JsonFile.Serialize(old)) continue;
            if (changed == 0) Snapshot(edits.Count == 1 ? $"before editing {e.Id}" : $"before bulk edit of {edits.Count} pickups");
            changed++;
            n.UpdatedAt = now;
            db.Pickups[i] = n;
        }
        if (changed > 0) JsonFile.Write(db, Paths.Pickups);
        return changed;
    }

    /// Copies db/ and config/ into backups/db-<stamp>/ with a REASON.txt, then prunes old snapshots.
    /// Same layout as Store.swift's snapshot, so backups move between the Mac and Windows apps.
    /// TODO(core-merge): replace with Store.Snapshot(reason).
    public string? Snapshot(string reason)
    {
        var hasDb = Directory.Exists(Paths.Db);
        var hasCfg = Directory.Exists(Paths.Config);
        if (!hasDb && !hasCfg) return null;
        var stamp = Iso.Now().Replace(':', '-').Replace('.', '-');
        var dir = Path.Combine(Paths.Backups, $"db-{stamp}");
        for (var n = 2; Directory.Exists(dir); n++) dir = Path.Combine(Paths.Backups, $"db-{stamp}-{n}");
        Directory.CreateDirectory(dir);
        if (hasDb) CopyDirectory(Paths.Db, Path.Combine(dir, "db"));
        if (hasCfg) CopyDirectory(Paths.Config, Path.Combine(dir, "config"));
        File.WriteAllText(Path.Combine(dir, "REASON.txt"), $"{reason}\n{Iso.Now()}\n");
        var all = ListBackups().Reverse().ToList(); // oldest first
        foreach (var old in all.Take(Math.Max(0, all.Count - Math.Max(1, Config.BackupsToKeep))))
        {
            try { Directory.Delete(Path.Combine(Paths.Backups, old), recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return dir;
    }

    /// Snapshot folder names, newest first.
    public IReadOnlyList<string> ListBackups()
    {
        if (!Directory.Exists(Paths.Backups)) return [];
        return Directory.GetDirectories(Paths.Backups).Select(Path.GetFileName).OfType<string>()
            .Where(n => n.StartsWith("db-", StringComparison.Ordinal)).Order(StringComparer.Ordinal).Reverse().ToList();
    }

    static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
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

    /// Read-only connection test: one GET of the device's file listing.
    /// TODO(core-merge): replace with Core-B's DeviceClient.List() (raw HTTP/1.0, allow-listed paths only).
    public static async Task<string> TestConnectionAsync(string host, int port, double timeoutSeconds)
    {
        var h = CleanHost(host);
        if (h.Length == 0) return "No device address set. Add the Tonefinder's IP in Settings > Device.";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 60)) };
            var url = port == 80 ? $"http://{h}/serverFiles" : $"http://{h}:{port}/serverFiles";
            var html = await http.GetStringAsync(url).ConfigureAwait(false);
            var files = ListingParser.Parse(html);
            return $"Connected. The Tonefinder lists {files.Count} capture file{(files.Count == 1 ? "" : "s")}.";
        }
        catch (TaskCanceledException) { return "Timed out. Check the address and that the Tonefinder is on the same network."; }
        catch (Exception e) { return "Could not connect: " + e.Message; }
    }
}
