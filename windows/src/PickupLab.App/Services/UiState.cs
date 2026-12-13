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
    /// Tone Map X axis: "output", "metric:<MetricKey id>" or "dna:<DnaAxis id>" (toneMap.xAxis on the Mac).
    [JsonPropertyName("toneMapX")] public string ToneMapX { get; set; } = "output";
    [JsonPropertyName("toneMapY")] public string ToneMapY { get; set; } = "loadedResonantHz";
    [JsonPropertyName("toneMapColour")] public string ToneMapColour { get; set; } = "pickupType";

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
