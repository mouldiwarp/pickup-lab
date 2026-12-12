namespace PickupLab.App.Themes;

/// Theme.swift colours for code (charts). XAML uses the brushes in Theme.xaml.
public static class ThemeColors
{
    public const string Gold = "#C5A059";
    public const string Obsidian = "#121212";
    public const string Slate = "#1E1E1E";
    public const string Steel = "#8E8E8E";
    public const string OffWhite = "#E0E0E0";
    public const string InGuitar = "#F0A020";
    public const string Ok = "#6FBF73";
    public const string Warn = "#F0A020";
    public const string Error = "#E0736A";

    static readonly Dictionary<string, System.Windows.Media.SolidColorBrush> Brushes = [];

    /// A frozen brush for a hex colour (cached).
    public static System.Windows.Media.SolidColorBrush Brush(string hex)
    {
        if (Brushes.TryGetValue(hex, out var b)) return b;
        b = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        b.Freeze();
        Brushes[hex] = b;
        return b;
    }

    /// Distinct series colours that read on the dark UI (gold, teal, ...).
    public static readonly string[] Series = ["#C5A059", "#4FB3BF", "#E0736A", "#9D8CF0", "#7FBF5F", "#E38FC4"];
    /// Darker variants for the white printed report.
    public static readonly string[] Print = ["#A8823A", "#2F8A96", "#C0574E", "#7462C8", "#5A9A3C", "#B8609A"];

    public static string SeriesAt(int i) => Series[((i % Series.Length) + Series.Length) % Series.Length];
}
