using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Services;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// Lightweight shapes for thumbnails (a full chart per card would be slow).
public static class MiniGeometry
{
    public const double BodeWidth = 200, BodeHeight = 70, RadarSize = 70;

    /// Curve as Polyline points in a BodeWidth x BodeHeight box, log frequency 50 Hz..10 kHz.
    public static PointCollection Bode(Capture? c, CurveKind kind, (double Lo, double Hi) range, double fMin = 50, double fMax = Library.ChartMaxHz)
    {
        var pts = new PointCollection();
        if (c is null) return pts;
        var ys = kind == CurveKind.Loaded ? c.Data.Loaded : c.Data.Unloaded;
        double l0 = Math.Log10(fMin), l1 = Math.Log10(fMax), span = Math.Max(1e-9, range.Hi - range.Lo);
        for (var i = 0; i < c.Data.Freq.Count && i < ys.Count; i++)
        {
            var f = c.Data.Freq[i];
            if (f < fMin || f > fMax || ys[i] is not { } db || !double.IsFinite(db)) continue;
            var x = (Math.Log10(f) - l0) / (l1 - l0) * BodeWidth;
            var y = (1 - (Math.Clamp(db, range.Lo, range.Hi) - range.Lo) / span) * BodeHeight;
            pts.Add(new Point(x, y));
        }
        pts.Freeze();
        return pts;
    }

    /// Five-axis Tone DNA polygon (0..100 per axis), starting at the top and going clockwise.
    public static PointCollection Radar(ToneDna? dna, double size = RadarSize, double scale = 1)
    {
        var pts = new PointCollection();
        var r = size / 2 - 2;
        for (var i = 0; i < DnaAxes.All.Length; i++)
        {
            var v = dna is null ? scale : Math.Clamp(dna[DnaAxes.All[i]] / 100, 0, 1);
            var a = -Math.PI / 2 + i * 2 * Math.PI / DnaAxes.All.Length;
            pts.Add(new Point(size / 2 + r * v * Math.Cos(a), size / 2 + r * v * Math.Sin(a)));
        }
        pts.Freeze();
        return pts;
    }
}

/// One card in the Library grid (PickupCard in LibraryView.swift).
public sealed partial class PickupCardViewModel : ObservableObject
{
    readonly AppViewModel _app;
    public PickupView View { get; }

    public PickupCardViewModel(AppViewModel app, PickupView v, PickupSortKey sort, (double Lo, double Hi) range)
    {
        _app = app;
        View = v;
        var c = v.Primary;
        Subtitle = string.Join(" · ", new[] { v.Field("pickupType"), v.Field("position"), v.Field("magnetType") }.Where(s => s.Length > 0));
        R = Fmt.Ohm(c.Metrics.Resistance20C ?? c.Metrics.Resistance);
        L = Fmt.Henry(c.Metrics.InductanceH);
        FLabel = c.InGuitar ? "f in gtr" : "f loaded";
        F = Fmt.Hz(c.Metrics.LoadedResonantHz);
        if (sort.CardLabel is { } label) { HighlightLabel = label; HighlightValue = sort.CardValue(v) ?? "—"; }
        Day = Fmt.Day(c.SortDate);
        BodeLoaded = MiniGeometry.Bode(v.Bench is { HasLoaded: true } ? v.Bench : v.InGuitar, CurveKind.Loaded, range);
        BodeUnloaded = MiniGeometry.Bode(v.Bench is { HasUnloaded: true } ? v.Bench : null, CurveKind.Unloaded, range);
        BodeInGuitar = v.Bench is not null && v.InGuitar is not null ? MiniGeometry.Bode(v.InGuitar, CurveKind.Loaded, range) : new PointCollection();
        // Every pickup has DNA: the Tonefinder's rating, or Pickup Lab's estimate (dashed).
        HasDna = true;
        if (v.DnaSource == DnaSource.Estimated)
        {
            RadarDash = new DoubleCollection { 3, 2 };
            RadarHelp = "Estimated by Pickup Lab, not a Tonefinder rating. The Tonefinder left Tone DNA blank for this capture, so Pickup Lab estimated it from the measured frequency response.";
        }
        Radar = MiniGeometry.Radar(v.Dna);
    }

    public string Id => View.Id;
    public string Name => View.Name;
    public string Subtitle { get; }
    public bool HasInGuitar => View.HasInGuitar;
    /// Only in-guitar captures: amber outline, as on the Mac.
    public bool InGuitarOnly => View.HasInGuitar && !View.HasBench;
    public string R { get; }
    public string L { get; }
    public string FLabel { get; }
    public string F { get; }
    public string? HighlightLabel { get; }
    public string? HighlightValue { get; }
    public string Day { get; }
    public string DnaBadge => HasDna ? "" : "DNA not rated";
    public bool HasDna { get; }
    public PointCollection BodeLoaded { get; }
    public PointCollection BodeUnloaded { get; }
    public PointCollection BodeInGuitar { get; }
    public PointCollection Radar { get; }
    /// Dashed outline and tooltip when the DNA is Pickup Lab's estimate.
    public DoubleCollection? RadarDash { get; }
    public string? RadarHelp { get; }
    public PointCollection RadarGrid { get; } = MiniGeometry.Radar(null);

    public bool InCompare => _app.InCompare(Id);
    public bool InReport => _app.InReport(Id);

    public void RefreshSelection()
    {
        OnPropertyChanged(nameof(InCompare));
        OnPropertyChanged(nameof(InReport));
    }

    [RelayCommand] void ToggleCompare() => _app.ToggleCompare(Id);
    [RelayCommand] void ToggleReport() => _app.ToggleReport(Id);
    [RelayCommand] void Open() => _app.OpenPickup(Id);
}
