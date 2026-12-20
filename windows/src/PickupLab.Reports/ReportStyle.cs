namespace PickupLab.Reports;

/// Paper colours and fonts of the printed report (ReportDocument.swift / Theme.swift).
public static class ReportStyle
{
    public const string Ink = "#1A1A1A";
    public const string Muted = "#6B6B6B";
    public const string Rule = "#DDDDDD";
    public const string Accent = "#A8823A";
    public const string Gold = "#C5A059";
    public const string OffWhite = "#E0E0E0";
    public const string CoverBackground = "#121212";
    /// Badge for pickups only measured in a guitar.
    public const string InGuitar = "#F0A020";
    /// The in-guitar curve on a printed response chart (darker than the on-screen amber so it reads on white).
    public const string InGuitarPrint = "#D08400";

    /// Pickup colours on paper, in report order (Theme.print).
    public static readonly string[] Print = ["#A8823A", "#2F8A96", "#C0574E", "#7462C8", "#5A9A3C", "#B8609A", "#3B6FB6", "#8C5A2B", "#3A3A3A", "#9A9A2E"];

    public static string PickupColor(int i) => Print[i % Print.Length];

    /// First installed family wins. Segoe UI and Georgia ship with Windows; the others cover macOS (tests).
    public static readonly string[] Sans = ["Segoe UI", "Helvetica Neue", "Arial"];
    public static readonly string[] Serif = ["Georgia", "Times New Roman"];
}
