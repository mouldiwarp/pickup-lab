namespace PickupLab.App;

/// The app's pages, in the same order and with the same raw values as the Mac app's `enum Section`
/// (AppModel.swift). The raw value (camelCase) is what PICKUPLAB_SECTION takes.
public enum AppSection
{
    Library, BulkEdit, Compare, QualityControl, ToneMap, Similar, SoundTarget, LoadSim, Pairing, Reports, Labels, DirectControl, BatchMeasurement, Updates, DeviceFiles, SyncLog, Hidden,
}

public static class AppSections
{
    public static readonly AppSection[] All = Enum.GetValues<AppSection>();

    public static string RawValue(this AppSection s) { var n = s.ToString(); return char.ToLowerInvariant(n[0]) + n[1..]; }

    public static AppSection? FromRawValue(string? raw) =>
        All.Cast<AppSection?>().FirstOrDefault(s => s!.Value.RawValue() == raw?.Trim());

    public static string Title(this AppSection s) => s switch
    {
        AppSection.Library => "Library",
        AppSection.BulkEdit => "Bulk Edit",
        AppSection.Compare => "Compare",
        AppSection.QualityControl => "Quality Control",
        AppSection.ToneMap => "Tone Map",
        AppSection.Similar => "Find Similar",
        AppSection.SoundTarget => "Sound Target",
        AppSection.LoadSim => "Load Simulator",
        AppSection.Pairing => "Pickup Pairing",
        AppSection.Reports => "Reports",
        AppSection.Labels => "Labels",
        AppSection.DirectControl => "Direct Control",
        AppSection.BatchMeasurement => "Batch Measurement",
        AppSection.SyncLog => "Sync Log",
        AppSection.Hidden => "Hidden & Archived",
        AppSection.DeviceFiles => "Device Files",
        AppSection.Updates => "Updates",
        _ => s.ToString(),
    };

    /// Segoe Fluent Icons glyph (Windows 11; falls back to Segoe MDL2 Assets on Windows 10, same code points).
    public static string Glyph(this AppSection s) => s switch
    {
        AppSection.Library => "",     // GridView
        AppSection.BulkEdit => "",    // Table-like (ViewAll)
        AppSection.Compare => "",     // AreaChart
        AppSection.QualityControl => "\uE73E", // CheckMark
        AppSection.ToneMap => "",     // World / map
        AppSection.Similar => "",     // Search
        AppSection.SoundTarget => "", // Equalizer
        AppSection.LoadSim => "",     // Lightning bolt
        AppSection.Pairing => "",     // Link
        AppSection.Reports => "",     // Document
        AppSection.Labels => "\uED14",         // QRCode
        AppSection.DirectControl => "\uE704",  // NetworkTower
        AppSection.BatchMeasurement => "\uE81E", // MapLayers
        AppSection.SyncLog => "",     // History
        AppSection.Hidden => "",      // Hide
        AppSection.DeviceFiles => "", // HardDrive
        AppSection.Updates => "",     // Download
        _ => "",
    };

    /// Sidebar groups, as in the Mac sidebar.
    public static readonly (string Title, AppSection[] Sections)[] Groups =
    [
        ("Pickups", [AppSection.Library, AppSection.BulkEdit, AppSection.Compare, AppSection.QualityControl, AppSection.Hidden]),
        ("Explore", [AppSection.ToneMap, AppSection.Similar, AppSection.SoundTarget, AppSection.LoadSim, AppSection.Pairing]),
        // Making documents from the pickups, apart from working with the pickups themselves.
        ("Paperwork", [AppSection.Reports, AppSection.Labels]),
        ("Device", [AppSection.DirectControl, AppSection.BatchMeasurement, AppSection.Updates, AppSection.DeviceFiles, AppSection.SyncLog]),
    ];
}
