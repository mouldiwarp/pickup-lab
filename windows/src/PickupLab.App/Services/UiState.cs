using System.IO;
using System.Text.Json.Serialization;
using PickupLab.Core;

namespace PickupLab.App.Services;

/// Small UI preferences (the Mac app keeps these in @AppStorage). Stored next to the settings file,
/// so a PICKUPLAB_CONFIG scratch setup keeps its own copy. Never stored in the data folder.
public sealed class UiState
{
    [JsonPropertyName("librarySort")] public string LibrarySort { get; set; } = "captured";
    [JsonPropertyName("librarySortAscending")] public bool LibrarySortAscending { get; set; }
    [JsonPropertyName("showUnloaded")] public bool ShowUnloaded { get; set; } = true;
    /// The Library and Explore pages also use pickups measured in a batch (includeBatchPickups on the Mac).
    [JsonPropertyName("includeBatchPickups")] public bool IncludeBatchPickups { get; set; }
    /// Pickup page dB range: "standard" (−15 to +25 dB) or "library" (pickupChart.dbRange on the Mac).
    [JsonPropertyName("pickupDbRange")] public string PickupDbRange { get; set; } = ResponseScale.Standard;
    /// Pickup Pairing suggests neck / middle / bridge sets instead of neck / bridge pairs (pairingThree on the Mac).
    [JsonPropertyName("pairingThree")] public bool PairingThree { get; set; }
    /// Pickup page Tone DNA section open (pickup.toneDnaExpanded on the Mac).
    [JsonPropertyName("pickupToneDnaExpanded")] public bool PickupToneDnaExpanded { get; set; } = true;
    /// Quality Control reference and checked pickup ids (qc.reference / qc.unit on the Mac).
    [JsonPropertyName("qcReference")] public string QcReference { get; set; } = "";
    [JsonPropertyName("qcUnit")] public string QcUnit { get; set; } = "";
    /// Quality Control tolerances (qc.tolerances on the Mac). Null = Pickup Lab's starting values.
    [JsonPropertyName("qcTolerances")] public List<QcToleranceState>? QcTolerances { get; set; }
    /// The tolerances as chosen, or the starting values. Used by Quality Control, reports and new batches.
    [JsonIgnore] public List<QcTolerance> Tolerances =>
        QcTolerances is { } saved
            ? saved.Select(s => MetricKeys.FromId(s.Metric) is { } k ? new QcTolerance(k, s.Kind, s.Value) : null).OfType<QcTolerance>().ToList()
            : [.. QualityControl.DefaultTolerances];
    /// Setting up a batch (batch.* on the Mac). Details are the saved template, by field id.
    [JsonPropertyName("batchReference")] public string BatchReference { get; set; } = "";
    [JsonPropertyName("batchBaseName")] public string BatchBaseName { get; set; } = "STRAT_";
    [JsonPropertyName("batchCount")] public int BatchCount { get; set; } = 8;
    [JsonPropertyName("batchDetails")] public Dictionary<string, string>? BatchDetails { get; set; }
    /// Label sheet and printer adjustment in mm (labels.* on the Mac). "" = the usual sheet for the paper size.
    [JsonPropertyName("labelsSheet")] public string LabelsSheet { get; set; } = "";
    [JsonPropertyName("labelsOffsetX")] public double LabelsOffsetX { get; set; }
    [JsonPropertyName("labelsOffsetY")] public double LabelsOffsetY { get; set; }
    /// Tone Map X axis: "output", "metric:<MetricKey id>" or "dna:<DnaAxis id>" (toneMap.xAxis on the Mac).
    [JsonPropertyName("toneMapX")] public string ToneMapX { get; set; } = "output";
    [JsonPropertyName("toneMapY")] public string ToneMapY { get; set; } = "loadedResonantHz";
    [JsonPropertyName("toneMapColour")] public string ToneMapColour { get; set; } = "pickupType";
    /// Bulk Edit columns: order, visibility and width (the Mac's @AppStorage("bulkEditColumns")). Null = the standard layout.
    [JsonPropertyName("bulkEditColumns")] public List<BulkEditColumnState>? BulkEditColumns { get; set; }
    /// Where the Help window was last left (the Mac autosaves its frame). Null = centred, standard size.
    [JsonPropertyName("helpWindow")] public WindowBounds? HelpWindow { get; set; }

    static string FilePath => Path.Combine(Path.GetDirectoryName(AppConfigStore.Path) ?? ".", "ui-state.json");

    public static UiState Load()
    {
        try { return JsonFile.Read<UiState>(FilePath) ?? new UiState(); }
        catch (Exception) { return new UiState(); }
    }

    public void Save()
    {
        try { JsonFile.Write(this, FilePath); }
        catch (Exception) { /* preferences are best-effort */ }
    }
}

/// One Bulk Edit column as the user left it. `Id` is the column's sort key ("name", "maker", "f.turns", ...).
public sealed class BulkEditColumnState
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("visible")] public bool Visible { get; set; } = true;
    /// Width in device-independent pixels; null = the standard width.
    [JsonPropertyName("width")] public double? Width { get; set; }
    /// Position from the left (DataGrid DisplayIndex).
    [JsonPropertyName("order")] public int Order { get; set; }
}

/// A window's position and size in device-independent pixels.
public sealed class WindowBounds
{
    [JsonPropertyName("left")] public double Left { get; set; }
    [JsonPropertyName("top")] public double Top { get; set; }
    [JsonPropertyName("width")] public double Width { get; set; }
    [JsonPropertyName("height")] public double Height { get; set; }
    [JsonPropertyName("maximized")] public bool Maximized { get; set; }
}

/// The pickup page's dB range choices (ResponseScale on the Mac). Its report pages follow the same choice.
public static class ResponseScale
{
    public const string Standard = "standard";
    public const string Library = "library";

    public static IReadOnlyList<PickupLab.App.ViewModels.ChoiceItem> Choices { get; } =
        [new(Standard, "−15 to +25 dB"), new(Library, "Fit library")];

    /// Library.StandardResponseRange, or one range covering every capture in the library.
    public static (double Lower, double Upper) Range(string? choice, PickupLab.Core.Library library) =>
        choice == Library ? library.ResponseRange : PickupLab.Core.Library.StandardResponseRange;
}

/// One saved Quality Control tolerance: metric id ("inductanceH"), "percent" or "absolute", and the ± value.
public sealed class QcToleranceState
{
    [JsonPropertyName("metric")] public string Metric { get; set; } = "";
    [JsonPropertyName("kind")] public QcToleranceKind Kind { get; set; }
    [JsonPropertyName("value")] public double Value { get; set; }
}
