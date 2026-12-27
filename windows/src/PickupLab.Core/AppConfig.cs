// C# counterpart of Sources/PickupLabCore/AppConfig.swift (plus LoadParams and InGuitarRule, which the config holds).
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PickupLab.Core;

[JsonConverter(typeof(JsonStringEnumConverter<Paper>))]
public enum Paper
{
    [JsonStringEnumMemberName("a4")] A4,
    [JsonStringEnumMemberName("letter")] Letter,
}

public static class PaperExtensions
{
    public static string Label(this Paper p) => p == Paper.A4 ? "A4" : "US Letter";
    /// Points (1/72 in).
    public static (double Width, double Height) Size(this Paper p) => p == Paper.A4 ? (595, 842) : (612, 792);
}

/// Guitar load: cable capacitance, volume pot, tone pot + cap, amp input.
public sealed record LoadParams
{
    [JsonPropertyName("cablePf")] public double CablePf { get; set; }
    [JsonPropertyName("volumeKohm")] public double VolumeKohm { get; set; } // 0 = no pot
    [JsonPropertyName("toneKohm")] public double ToneKohm { get; set; } // tone pot in circuit
    [JsonPropertyName("toneCapNf")] public double ToneCapNf { get; set; } // 0 = no tone circuit
    [JsonPropertyName("ampInputKohm")] public double AmpInputKohm { get; set; }

    public LoadParams() { }
    public LoadParams(double cablePf, double volumeKohm, double toneKohm, double toneCapNf, double ampInputKohm)
    {
        CablePf = cablePf; VolumeKohm = volumeKohm; ToneKohm = toneKohm; ToneCapNf = toneCapNf; AmpInputKohm = ampInputKohm;
    }

    public static LoadParams Standard => new(470, 500, 500, 22, 1000);

    /// Tone capacitors builders reach for, in nF (shown in µF: 0.01 … 0.22 µF).
    public static readonly IReadOnlyList<double> CommonToneCapsNf = [10, 15, 22, 33, 47, 50, 68, 100, 220];
    /// Largest tone cap the editors accept, in nF (0.47 µF).
    public const double MaxToneCapNf = 470;

    /// A tone cap value in µF as builders write it, e.g. 22 nF → "0.022".
    public static string Microfarads(double nf) =>
        (nf / 1000).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
}

/// Rules for deciding whether a capture was taken in a guitar (always loaded). Configurable in Settings.
public sealed record InGuitarRule
{
    /// File-name prefixes, matched case-insensitively. Default "G_" and "G-".
    [JsonPropertyName("prefixes")] public List<string> Prefixes { get; set; } = ["G_", "G-"];
    /// Also treat captures as in-guitar when the device flagged a GUITAR TEST.
    [JsonPropertyName("honourDeviceFlag")] public bool HonourDeviceFlag { get; set; } = true;

    public bool Matches(string fileName, IEnumerable<string> integrity)
    {
        var name = fileName.Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        var b = (slash >= 0 ? name[(slash + 1)..] : name).ToLowerInvariant();
        if (Prefixes.Any(p => p.Length > 0 && b.StartsWith(p.ToLowerInvariant(), StringComparison.Ordinal))) return true;
        return HonourDeviceFlag && integrity.Any(i => i.Contains("GUITAR TEST", StringComparison.OrdinalIgnoreCase));
    }
}

/// App configuration. Kept outside the data folder (because it says where the data folder is),
/// in %APPDATA%\PickupLab\config.json. Every field is editable in Settings.
public sealed class AppConfig
{
    // Storage
    [JsonPropertyName("dataRoot")] public string DataRoot { get; set; } = DefaultDataRoot;
    /// Optional overrides; empty = inside dataRoot.
    [JsonPropertyName("rawFolder")] public string RawFolder { get; set; } = "";
    [JsonPropertyName("reportsFolder")] public string ReportsFolder { get; set; } = "";
    [JsonPropertyName("backupsFolder")] public string BackupsFolder { get; set; } = "";
    [JsonPropertyName("backupsToKeep")] public int BackupsToKeep { get; set; } = 20;

    // Device
    /// Host name or IP of the Tonefinder. Empty until set in Settings.
    [JsonPropertyName("deviceHost")] public string DeviceHost { get; set; } = "";
    [JsonPropertyName("devicePort")] public int DevicePort { get; set; } = 80;
    [JsonPropertyName("listTimeoutSeconds")] public double ListTimeoutSeconds { get; set; } = 5;
    [JsonPropertyName("downloadTimeoutSeconds")] public double DownloadTimeoutSeconds { get; set; } = 15;
    [JsonPropertyName("retries")] public int Retries { get; set; } = 1;
    [JsonPropertyName("delayBetweenDownloadsMs")] public int DelayBetweenDownloadsMs { get; set; }

    // Sync
    [JsonPropertyName("autoSyncMinutes")] public int AutoSyncMinutes { get; set; } = 10; // 0 = off
    [JsonPropertyName("syncOnLaunch")] public bool SyncOnLaunch { get; set; } = true;
    [JsonPropertyName("notifyOnNewCaptures")] public bool NotifyOnNewCaptures { get; set; } = true;
    /// Play a sound when a measurement started from the app ends.
    [JsonPropertyName("measuringSounds")] public bool MeasuringSounds { get; set; } = true;
    /// Hours between full checks (every file downloaded and compared by checksum). 0 = off.
    [JsonPropertyName("fullCheckHours")] public int FullCheckHours { get; set; } = 24;
    /// Hold changed copies of existing captures until the user accepts them.
    [JsonPropertyName("askBeforeApplyingUpdates")] public bool AskBeforeApplyingUpdates { get; set; } = true;

    // Capture rules
    [JsonPropertyName("inGuitar")] public InGuitarRule InGuitar { get; set; } = new();

    // Reports
    [JsonPropertyName("companyName")] public string CompanyName { get; set; } = "";
    [JsonPropertyName("reportFooter")] public string ReportFooter { get; set; } = "Individually measured pickups";
    [JsonPropertyName("reportSignOff")] public string ReportSignOff { get; set; } = "";
    /// Path to a logo image (PNG/JPEG); empty = text only.
    [JsonPropertyName("logoPath")] public string LogoPath { get; set; } = "";
    [JsonPropertyName("paper")] public Paper Paper { get; set; } = Paper.A4;
    [JsonPropertyName("openPdfAfterExport")] public bool OpenPdfAfterExport { get; set; } = true;

    // Appearance
    /// Photo shown faintly behind the app (PNG/JPEG); empty = plain dark atmosphere.
    [JsonPropertyName("backgroundImagePath")] public string BackgroundImagePath { get; set; } = "";
    /// 0…1 strength of the background photo.
    [JsonPropertyName("backgroundOpacity")] public double BackgroundOpacity { get; set; } = 0.3;
    [JsonPropertyName("showBackground")] public bool ShowBackground { get; set; } = true;

    // Load model defaults (Load Simulator and report "In a typical guitar")
    [JsonPropertyName("load")] public LoadParams Load { get; set; } = LoadParams.Standard;

    public const string DefaultDataRoot = "~/Documents/Pickup Lab";

    [JsonIgnore]
    public string DeviceBaseDescription => DeviceHost.Length == 0 ? "not set"
        : DevicePort == 80 ? $"http://{DeviceHost}" : $"http://{DeviceHost}:{DevicePort}";

    public AppConfig Copy() => JsonFile.Deserialize<AppConfig>(JsonFile.Serialize(this))!;

    /// Decodes tolerantly, like the Swift app: a missing or malformed field keeps its default,
    /// so new fields can be added without breaking old config files.
    public static AppConfig Decode(string json)
    {
        var cfg = new AppConfig();
        JsonObject? obj;
        try { obj = JsonNode.Parse(json) as JsonObject; } catch (JsonException) { return cfg; }
        if (obj is null) return cfg;
        foreach (var p in typeof(AppConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var name = p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name;
            if (name is null || !p.CanWrite || !obj.TryGetPropertyValue(name, out var node) || node is null) continue;
            try
            {
                var v = node.Deserialize(p.PropertyType, JsonFile.Options);
                if (v is not null) p.SetValue(cfg, v);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        }
        return cfg;
    }
}

public static class AppConfigStore
{
    /// `PICKUPLAB_CONFIG=C:\path\config.json` points the app at a different settings file
    /// (used for demo data, documentation screenshots and testing against a scratch library).
    public static string Path
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("PICKUPLAB_CONFIG");
            if (!string.IsNullOrEmpty(custom)) return DataPaths.ExpandTilde(custom);
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return System.IO.Path.Combine(appData, "PickupLab", "config.json");
        }
    }

    public static AppConfig Load(string? path = null)
    {
        path ??= Path;
        try { return File.Exists(path) ? AppConfig.Decode(File.ReadAllText(path)) : new AppConfig(); }
        catch (IOException) { return new AppConfig(); }
    }

    public static void Save(AppConfig cfg, string? path = null) => JsonFile.Write(cfg, path ?? Path);
}

/// Resolved folder locations for a config.
public sealed record DataPaths
{
    public string Root { get; init; }
    public string Raw { get; init; }
    public string Reports { get; init; }
    public string Backups { get; init; }

    public DataPaths(AppConfig cfg)
    {
        Root = Resolve(cfg.DataRoot);
        Raw = cfg.RawFolder.Length == 0 ? System.IO.Path.Combine(Root, "raw") : Resolve(cfg.RawFolder);
        Reports = cfg.ReportsFolder.Length == 0 ? System.IO.Path.Combine(Root, "reports") : Resolve(cfg.ReportsFolder);
        Backups = cfg.BackupsFolder.Length == 0 ? System.IO.Path.Combine(Root, "backups") : Resolve(cfg.BackupsFolder);
    }

    public DataPaths(string root)
    {
        Root = System.IO.Path.GetFullPath(root);
        Raw = System.IO.Path.Combine(Root, "raw");
        Reports = System.IO.Path.Combine(Root, "reports");
        Backups = System.IO.Path.Combine(Root, "backups");
    }

    /// "~" is the user's home folder; "~/Documents" is the user's Documents folder (which may be redirected, e.g. to OneDrive).
    public static string ExpandTilde(string p)
    {
        if (p == "~") return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (p.StartsWith("~/Documents", StringComparison.Ordinal) || p.StartsWith(@"~\Documents", StringComparison.Ordinal))
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var rest = p["~/Documents".Length..].TrimStart('/', '\\');
            return rest.Length == 0 ? docs : System.IO.Path.Combine(docs, rest);
        }
        if (p.StartsWith("~/", StringComparison.Ordinal) || p.StartsWith(@"~\", StringComparison.Ordinal))
            return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), p[2..]);
        return p;
    }

    public static string Resolve(string p) => System.IO.Path.GetFullPath(ExpandTilde(p));

    public string Db => System.IO.Path.Combine(Root, "db");
    public string Config => System.IO.Path.Combine(Root, "config");
    public string Captures => System.IO.Path.Combine(Db, "captures.json");
    public string Pickups => System.IO.Path.Combine(Db, "pickups.json");
    public string SyncLog => System.IO.Path.Combine(Db, "sync-log.json");
    public string Updates => System.IO.Path.Combine(Db, "updates.json");
    /// Which built-in samples are archived (SampleState).
    public string Samples => System.IO.Path.Combine(Db, "samples.json");
    /// Changed files from the device waiting to be accepted (kept out of raw/ so a rebuild never applies them).
    public string Incoming => System.IO.Path.Combine(Root, "incoming");
    public string Options => System.IO.Path.Combine(Config, "options.json");
    /// One folder per batch: batch.json and a copy of the master's capture.
    public string Batches => System.IO.Path.Combine(Root, "batches");
    public string Specs => System.IO.Path.Combine(Reports, "specs");

    /// Capture.RawPath is stored as "raw/<day>/<file>" (always forward slashes, for compatibility with the Mac app).
    /// Maps it to the configured raw folder.
    public string RawFile(string rawPath)
    {
        var rel = rawPath.StartsWith("raw/", StringComparison.Ordinal) ? rawPath[4..] : rawPath;
        return System.IO.Path.Combine([Raw, .. rel.Split('/', StringSplitOptions.RemoveEmptyEntries)]);
    }
}
