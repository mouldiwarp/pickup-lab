// C# counterpart of Sources/PickupLabCore/Models.swift. JSON names and shapes match db/*.json exactly,
// so the macOS and Windows apps can open the same data folder.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PickupLab.Core;

// MARK: - Tone DNA

public enum DnaAxis { Brightness, Clarity, Compression, Attack, Body }

public static class DnaAxes
{
    public static readonly DnaAxis[] All = [DnaAxis.Brightness, DnaAxis.Clarity, DnaAxis.Compression, DnaAxis.Attack, DnaAxis.Body];

    /// Raw value as in Swift ("brightness").
    public static string Id(this DnaAxis a) => a.ToString().ToLowerInvariant();
    public static string Label(this DnaAxis a) => a.ToString();

    public static string Help(this DnaAxis a) => a switch
    {
        DnaAxis.Brightness => "How much upper-mid and treble sparkle the pickup delivers.",
        DnaAxis.Clarity => "Note separation and definition in chords, especially with drive.",
        DnaAxis.Compression => "How much the pickup evens out picking dynamics. Higher feels smoother, lower feels more touch-sensitive.",
        DnaAxis.Attack => "How fast and pronounced the front edge of each note is.",
        _ => "Low-mid weight and warmth.",
    };

    public static DnaAxis? FromId(string id) => All.Cast<DnaAxis?>().FirstOrDefault(a => a!.Value.Id() == id);
}

public sealed record ToneDna
{
    [JsonPropertyName("brightness")] public double Brightness { get; set; }
    [JsonPropertyName("clarity")] public double Clarity { get; set; }
    [JsonPropertyName("compression")] public double Compression { get; set; }
    [JsonPropertyName("attack")] public double Attack { get; set; }
    [JsonPropertyName("body")] public double Body { get; set; }

    public ToneDna() { }
    public ToneDna(double brightness, double clarity, double compression, double attack, double body)
    {
        Brightness = brightness; Clarity = clarity; Compression = compression; Attack = attack; Body = body;
    }

    public static ToneDna Zero => new(0, 0, 0, 0, 0);
    public static ToneDna Neutral => new(50, 50, 50, 50, 50);

    public double this[DnaAxis axis]
    {
        get => axis switch
        {
            DnaAxis.Brightness => Brightness, DnaAxis.Clarity => Clarity, DnaAxis.Compression => Compression,
            DnaAxis.Attack => Attack, _ => Body,
        };
        set
        {
            switch (axis)
            {
                case DnaAxis.Brightness: Brightness = value; break;
                case DnaAxis.Clarity: Clarity = value; break;
                case DnaAxis.Compression: Compression = value; break;
                case DnaAxis.Attack: Attack = value; break;
                default: Body = value; break;
            }
        }
    }

    /// RMS distance across the five axes (0–100 scale).
    public double DistanceTo(ToneDna o) =>
        Math.Sqrt(DnaAxes.All.Sum(a => Math.Pow(this[a] - o[a], 2)) / DnaAxes.All.Length);

    public ToneDna Copy() => new(Brightness, Clarity, Compression, Attack, Body);
}

// MARK: - Measurements

public enum MetricKey
{
    Resistance, Resistance20C, CapacitancePf, InductanceH, TemperatureC,
    SelfResonantHz, SelfResonantPeakDb, LoadedResonantHz, LoadedResonantPeakDb,
    QUnloaded, QLoaded, InductanceResonanceHz, LoadedPeakLossDb, SeriesQ,
    CalculatedLoadedResonantHz, Gauss,
}

public static class MetricKeys
{
    public static readonly MetricKey[] All = Enum.GetValues<MetricKey>();

    /// Raw value as in Swift ("resistance20C", "qUnloaded").
    public static string Id(this MetricKey k) { var s = k.ToString(); return char.ToLowerInvariant(s[0]) + s[1..]; }
    public static MetricKey? FromId(string id) => All.Cast<MetricKey?>().FirstOrDefault(k => k!.Value.Id() == id);
}

/// Numeric measurements from a capture's META block. null = blank / nan on the device.
public sealed class Metrics
{
    [JsonPropertyName("resistance")] public double? Resistance { get; set; }
    [JsonPropertyName("resistance20C")] public double? Resistance20C { get; set; }
    [JsonPropertyName("capacitancePf")] public double? CapacitancePf { get; set; }
    [JsonPropertyName("inductanceH")] public double? InductanceH { get; set; }
    [JsonPropertyName("temperatureC")] public double? TemperatureC { get; set; }
    [JsonPropertyName("selfResonantHz")] public double? SelfResonantHz { get; set; }
    [JsonPropertyName("selfResonantPeakDb")] public double? SelfResonantPeakDb { get; set; }
    [JsonPropertyName("loadedResonantHz")] public double? LoadedResonantHz { get; set; }
    [JsonPropertyName("loadedResonantPeakDb")] public double? LoadedResonantPeakDb { get; set; }
    [JsonPropertyName("qUnloaded")] public double? QUnloaded { get; set; }
    [JsonPropertyName("qLoaded")] public double? QLoaded { get; set; }
    [JsonPropertyName("inductanceResonanceHz")] public double? InductanceResonanceHz { get; set; }
    [JsonPropertyName("loadedPeakLossDb")] public double? LoadedPeakLossDb { get; set; }
    [JsonPropertyName("seriesQ")] public double? SeriesQ { get; set; }
    [JsonPropertyName("calculatedLoadedResonantHz")] public double? CalculatedLoadedResonantHz { get; set; }
    [JsonPropertyName("gauss")] public double? Gauss { get; set; }

    public double? this[MetricKey key]
    {
        get => key switch
        {
            MetricKey.Resistance => Resistance, MetricKey.Resistance20C => Resistance20C,
            MetricKey.CapacitancePf => CapacitancePf, MetricKey.InductanceH => InductanceH,
            MetricKey.TemperatureC => TemperatureC, MetricKey.SelfResonantHz => SelfResonantHz,
            MetricKey.SelfResonantPeakDb => SelfResonantPeakDb, MetricKey.LoadedResonantHz => LoadedResonantHz,
            MetricKey.LoadedResonantPeakDb => LoadedResonantPeakDb, MetricKey.QUnloaded => QUnloaded,
            MetricKey.QLoaded => QLoaded, MetricKey.InductanceResonanceHz => InductanceResonanceHz,
            MetricKey.LoadedPeakLossDb => LoadedPeakLossDb, MetricKey.SeriesQ => SeriesQ,
            MetricKey.CalculatedLoadedResonantHz => CalculatedLoadedResonantHz, _ => Gauss,
        };
        set
        {
            switch (key)
            {
                case MetricKey.Resistance: Resistance = value; break;
                case MetricKey.Resistance20C: Resistance20C = value; break;
                case MetricKey.CapacitancePf: CapacitancePf = value; break;
                case MetricKey.InductanceH: InductanceH = value; break;
                case MetricKey.TemperatureC: TemperatureC = value; break;
                case MetricKey.SelfResonantHz: SelfResonantHz = value; break;
                case MetricKey.SelfResonantPeakDb: SelfResonantPeakDb = value; break;
                case MetricKey.LoadedResonantHz: LoadedResonantHz = value; break;
                case MetricKey.LoadedResonantPeakDb: LoadedResonantPeakDb = value; break;
                case MetricKey.QUnloaded: QUnloaded = value; break;
                case MetricKey.QLoaded: QLoaded = value; break;
                case MetricKey.InductanceResonanceHz: InductanceResonanceHz = value; break;
                case MetricKey.LoadedPeakLossDb: LoadedPeakLossDb = value; break;
                case MetricKey.SeriesQ: SeriesQ = value; break;
                case MetricKey.CalculatedLoadedResonantHz: CalculatedLoadedResonantHz = value; break;
                default: Gauss = value; break;
            }
        }
    }

    public Metrics Copy() => (Metrics)MemberwiseClone();
}

/// Bode magnitude data: frequency (Hz), unloaded dB, loaded dB. null entries are nan on the device.
public sealed class CurveData
{
    [JsonPropertyName("freq")] public List<double> Freq { get; set; } = [];
    [JsonPropertyName("unloaded")] public List<double?> Unloaded { get; set; } = [];
    [JsonPropertyName("loaded")] public List<double?> Loaded { get; set; } = [];

    public CurveData Copy() => new() { Freq = [.. Freq], Unloaded = [.. Unloaded], Loaded = [.. Loaded] };
}

public enum CurveKind { Loaded, Unloaded }

public sealed class ParsedCapture
{
    public string Name { get; set; } = "";
    public string? MeasuredAt { get; set; }
    public string Comments { get; set; } = "";
    public Metrics Metrics { get; set; } = new();
    public List<string> Integrity { get; set; } = [];
    public ToneDna? DeviceDna { get; set; }
    public Dictionary<string, string> DeviceConstruction { get; set; } = [];
    public Dictionary<string, string> Meta { get; set; } = [];
    public CurveData Data { get; set; } = new();
    public bool HasUnloaded { get; set; }
    public bool HasLoaded { get; set; }
}

/// One imported capture file. JSON layout matches db/captures.json.
public sealed class Capture
{
    [JsonPropertyName("id")] public string Id { get; set; } = ""; // first 16 hex chars of sha256
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    [JsonPropertyName("fileName")] public string FileName { get; set; } = ""; // name on the device, e.g. "G_PAF.txt"
    [JsonPropertyName("deviceSize")] public int DeviceSize { get; set; }
    [JsonPropertyName("rawPath")] public string RawPath { get; set; } = ""; // "raw/<day>/<file>"
    [JsonPropertyName("importedAt")] public string ImportedAt { get; set; } = "";
    [JsonPropertyName("inGuitar")] public bool InGuitar { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("previousId")] public string? PreviousId { get; set; }
    [JsonPropertyName("pickupId")] public string PickupId { get; set; } = "";

    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("measuredAt")] public string? MeasuredAt { get; set; }
    [JsonPropertyName("comments")] public string Comments { get; set; } = "";
    [JsonPropertyName("metrics")] public Metrics Metrics { get; set; } = new();
    [JsonPropertyName("integrity")] public List<string> Integrity { get; set; } = [];
    [JsonPropertyName("deviceDna")] public ToneDna? DeviceDna { get; set; }
    [JsonPropertyName("deviceConstruction")] public Dictionary<string, string> DeviceConstruction { get; set; } = [];
    [JsonPropertyName("meta")] public Dictionary<string, string> Meta { get; set; } = [];
    [JsonPropertyName("data")] public CurveData Data { get; set; } = new();
    [JsonPropertyName("hasUnloaded")] public bool HasUnloaded { get; set; }
    [JsonPropertyName("hasLoaded")] public bool HasLoaded { get; set; }

    /// Loaded curve where present (always for in-guitar captures), otherwise unloaded.
    [JsonIgnore] public CurveKind PrimaryKind => HasLoaded ? CurveKind.Loaded : CurveKind.Unloaded;
    [JsonIgnore] public string SortDate => MeasuredAt ?? ImportedAt;

    public Capture Copy()
    {
        var c = (Capture)MemberwiseClone();
        c.Metrics = Metrics.Copy();
        c.Integrity = [.. Integrity];
        c.DeviceDna = DeviceDna?.Copy();
        c.DeviceConstruction = new(DeviceConstruction);
        c.Meta = new(Meta);
        c.Data = Data.Copy();
        return c;
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<PickupStatus>))]
public enum PickupStatus
{
    [JsonStringEnumMemberName("active")] Active,
    [JsonStringEnumMemberName("hidden")] Hidden,
    [JsonStringEnumMemberName("archived")] Archived,
}

/// A physical pickup: groups bench and in-guitar captures and holds user-entered details.
public sealed class Pickup
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("captureIds")] public List<string> CaptureIds { get; set; } = [];
    /// User-chosen construction values (keys are option list ids or free-field ids). Override device values.
    [JsonPropertyName("construction")] public Dictionary<string, string> Construction { get; set; } = [];
    [JsonPropertyName("maker")] public string Maker { get; set; } = "";
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("serial")] public string Serial { get; set; } = "";
    [JsonPropertyName("guitar")] public string Guitar { get; set; } = "";
    [JsonPropertyName("notes")] public string Notes { get; set; } = "";
    [JsonPropertyName("tags")] public List<string> Tags { get; set; } = [];
    [JsonPropertyName("createdAt")] public string CreatedAt { get; set; } = "";
    [JsonPropertyName("updatedAt")] public string UpdatedAt { get; set; } = "";
    /// null / active = shown everywhere; hidden or archived = only on the Hidden & Archived page.
    [JsonPropertyName("status")] public PickupStatus? Status { get; set; }

    [JsonIgnore] public PickupStatus EffectiveStatus => Status ?? PickupStatus.Active;
    [JsonIgnore] public bool IsVisible => EffectiveStatus == PickupStatus.Active;

    public Pickup Copy()
    {
        var p = (Pickup)MemberwiseClone();
        p.CaptureIds = [.. CaptureIds];
        p.Construction = new(Construction);
        p.Tags = [.. Tags];
        return p;
    }
}

// MARK: - Dropdown options

public sealed class OptionItem
{
    [JsonPropertyName("value")] public string Value { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("aliases")] public List<string> Aliases { get; set; } = [];
    [JsonPropertyName("archived")] public bool? Archived { get; set; }

    public OptionItem() { }
    public OptionItem(string value, string? label = null, IEnumerable<string>? aliases = null, bool? archived = null)
    {
        Value = value; Label = label ?? value; Aliases = aliases?.ToList() ?? []; Archived = archived;
    }

    [JsonIgnore] public bool IsArchived => Archived ?? false;
    /// Fields this version doesn't know (e.g. from a newer Mac app), kept so saving doesn't drop them.
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class OptionList
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    /// Device META key that feeds this list, if any.
    [JsonPropertyName("deviceKey")] public string? DeviceKey { get; set; }
    [JsonPropertyName("items")] public List<OptionItem> Items { get; set; } = [];
    /// Fields this version doesn't know (e.g. from a newer Mac app), kept so saving doesn't drop them.
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class OptionsConfig
{
    [JsonPropertyName("lists")] public List<OptionList> Lists { get; set; } = [];
    /// Fields this version doesn't know (e.g. from a newer Mac app), kept so saving doesn't drop them.
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

// MARK: - Databases

/// Result of deleting one file from the device.
public sealed record DeviceDeleteResult(string Name, bool Ok, string Message);

public sealed class SyncLogEntry
{
    [JsonPropertyName("at")] public string At { get; set; } = "";
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("listed")] public int Listed { get; set; }
    [JsonPropertyName("downloaded")] public List<string> Downloaded { get; set; } = [];
    [JsonPropertyName("newCaptures")] public List<string> NewCaptures { get; set; } = [];
    [JsonPropertyName("unchanged")] public int Unchanged { get; set; }
    [JsonPropertyName("errors")] public List<string> Errors { get; set; } = [];
    [JsonPropertyName("offline")] public bool? Offline { get; set; }
    /// Files deleted from the device by the Device Files page.
    [JsonPropertyName("deleted")] public List<string>? Deleted { get; set; }
    /// Changed files held for the user to accept (file names).
    [JsonPropertyName("pendingUpdates")] public List<string>? PendingUpdates { get; set; }
    /// True for a full check (every file downloaded and compared by checksum).
    [JsonPropertyName("fullCheck")] public bool? FullCheck { get; set; }
    [JsonIgnore] public string Id => At + Message;
}

/// One META value that differs between the stored capture and the updated file on the device.
public sealed class FieldChange
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("old")] public string Old { get; set; } = "";
    [JsonPropertyName("new")] public string New { get; set; } = "";
}

/// A changed copy of a capture the library already has, held until the user accepts or ignores it.
public sealed class PendingUpdate
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    [JsonPropertyName("fileName")] public string FileName { get; set; } = "";
    [JsonPropertyName("size")] public int Size { get; set; }
    [JsonPropertyName("detectedAt")] public string DetectedAt { get; set; } = "";
    /// "sync" (size changed) or "full check" (checksum changed).
    [JsonPropertyName("via")] public string Via { get; set; } = "";
    /// File name inside the data folder's incoming/ folder.
    [JsonPropertyName("stagedFile")] public string StagedFile { get; set; } = "";
    [JsonPropertyName("previousCaptureId")] public string? PreviousCaptureId { get; set; }
    [JsonPropertyName("pickupId")] public string? PickupId { get; set; }
    [JsonPropertyName("changes")] public List<FieldChange> Changes { get; set; } = [];
    [JsonPropertyName("curveChanged")] public bool CurveChanged { get; set; }
}

/// db/updates.json.
public sealed class UpdatesDb
{
    [JsonPropertyName("pending")] public List<PendingUpdate> Pending { get; set; } = [];
    /// fileName -> sha256 values the user chose to ignore.
    [JsonPropertyName("dismissed")] public Dictionary<string, List<string>> Dismissed { get; set; } = [];
    [JsonPropertyName("lastFullCheckAt")] public string? LastFullCheckAt { get; set; }
}

public sealed class IndexEntry
{
    [JsonPropertyName("size")] public int Size { get; set; }
    [JsonPropertyName("captureId")] public string CaptureId { get; set; } = "";
}

public sealed class CapturesDb
{
    [JsonPropertyName("captures")] public List<Capture> Captures { get; set; } = [];
    /// fileName -> size + capture id of the last version seen on the device.
    [JsonPropertyName("index")] public Dictionary<string, IndexEntry> Index { get; set; } = [];
    /// Captures deleted from the library. Syncs and "rebuild from raw" skip them.
    [JsonPropertyName("deletedIds")] public List<string>? DeletedIds { get; set; }
}

public sealed class PickupsDb
{
    [JsonPropertyName("pickups")] public List<Pickup> Pickups { get; set; } = [];
}

// MARK: - Reports

public sealed class ReportSections
{
    [JsonPropertyName("cover")] public bool Cover { get; set; } = true;
    [JsonPropertyName("perPickup")] public bool PerPickup { get; set; } = true;
    [JsonPropertyName("comparison")] public bool Comparison { get; set; } = true;
    [JsonPropertyName("loadModel")] public bool LoadModel { get; set; } = true;
    [JsonPropertyName("glossary")] public bool Glossary { get; set; } = true;
    /// Tone DNA radar on each pickup page.
    [JsonPropertyName("toneDna")] public bool ToneDna { get; set; } = true;
    /// Quality Control page: each other pickup checked against ReportSpec.QcReferenceId.
    [JsonPropertyName("qualityControl")] public bool QualityControl { get; set; }
    /// Comparison page: plot the unloaded (pickup on its own) responses instead of the loaded ones.
    [JsonPropertyName("comparisonUnloaded")] public bool ComparisonUnloaded { get; set; }
}

public sealed class ReportSpec
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("createdAt")] public string CreatedAt { get; set; } = "";
    [JsonPropertyName("pickupIds")] public List<string> PickupIds { get; set; } = [];
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("customer")] public string Customer { get; set; } = "";
    [JsonPropertyName("build")] public string Build { get; set; } = "";
    [JsonPropertyName("serial")] public string Serial { get; set; } = "";
    [JsonPropertyName("guitar")] public string Guitar { get; set; } = "";
    [JsonPropertyName("voicing")] public string Voicing { get; set; } = "";
    [JsonPropertyName("sections")] public ReportSections Sections { get; set; } = new();
    /// Quality Control page: the reference pickup, and the tolerances used (recorded at export).
    [JsonPropertyName("qcReferenceId")] public string? QcReferenceId { get; set; }
    [JsonPropertyName("qcTolerances")] public List<QcTolerance>? QcTolerances { get; set; }
    /// The exported file's name in the reports folder. For a batch, the folder holding one PDF per pickup.
    [JsonPropertyName("pdf")] public string? Pdf { get; set; }
    /// One report for each pickup in this batch (its folder name), instead of one report on `PickupIds`.
    [JsonPropertyName("batchId")] public string? BatchId { get; set; }
    /// With `BatchId`: only the pickups that passed.
    [JsonPropertyName("batchPassedOnly")] public bool? BatchPassedOnly { get; set; }

    public ReportSpec() { }

    public static ReportSpec Create(IEnumerable<string> pickupIds, string title = "Pickup measurement report") => new()
    {
        Id = Guid.NewGuid().ToString("D").ToLowerInvariant()[..8],
        CreatedAt = Iso.Now(),
        PickupIds = pickupIds.ToList(),
        Title = title,
    };

    [JsonIgnore]
    public string FileSlug
    {
        get
        {
            var t = Regex.Replace(Title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            // Date and time (local) so every export gets its own file.
            var d = Iso.Date(CreatedAt);
            var stamp = d is { } dd ? Iso.FileStamp(dd) : (CreatedAt.Length >= 10 ? CreatedAt[..10] : CreatedAt);
            return $"{stamp}_{(t.Length == 0 ? "report" : (t.Length > 60 ? t[..60] : t))}";
        }
    }
}

// MARK: - Helpers

public static class Iso
{
    /// "2026-12-02T14:17:28.914Z" (UTC, milliseconds), as Swift's ISO8601DateFormatter with fractional seconds.
    public static string Now() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// "2026-12-02_1530" in local time, for file names.
    public static string FileStamp(DateTime d) => d.ToLocalTime().ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture);

    /// Parses both "2026-12-02T14:17:28.914Z" and the device's local "2026-12-01T21:13:05". Returns a UTC DateTime.
    public static DateTime? Date(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        var styles = DateTimeStyles.AdjustToUniversal;
        // Strings with an offset or Z.
        if (s.EndsWith('Z') || Regex.IsMatch(s, @"[+-]\d{2}:?\d{2}$"))
        {
            if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var o)) return o.UtcDateTime;
            return null;
        }
        // Local times without a zone.
        string[] formats = ["yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss.FFF", "yyyy-MM-dd'T'H:mm:ss", "yyyy-MM-dd'T'H:mm"];
        if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | styles, out var d)) return d;
        return null;
    }
}
