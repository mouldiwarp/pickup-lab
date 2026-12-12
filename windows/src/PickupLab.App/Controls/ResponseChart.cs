using System.Windows;
using System.Windows.Controls;
using PickupLab.App.Interim; // TODO(core-merge): remove; PickupView comes from PickupLab.Core.
using PickupLab.App.Themes;
using PickupLab.Core;
using ScottPlot;
using Color = ScottPlot.Color;
using Colors = ScottPlot.Colors;
using System.IO;
using Stretch = System.Windows.Media.Stretch;
using VisualTreeHelper = System.Windows.Media.VisualTreeHelper;
using System.Windows.Media.Imaging;

namespace PickupLab.App.Controls;

/// One curve on a response chart. Points are (Hz, dB); null dB values break the line.
public sealed record BodeSeries(string Label, string ColorHex, IReadOnlyList<(double Hz, double? Db)> Points, bool Dashed = false, double Opacity = 1)
{
    public static IReadOnlyList<(double, double?)> FromCapture(Capture c, CurveKind kind)
    {
        var ys = kind == CurveKind.Loaded ? c.Data.Loaded : c.Data.Unloaded;
        var n = Math.Min(c.Data.Freq.Count, ys.Count);
        var list = new List<(double, double?)>(n);
        for (var i = 0; i < n; i++) list.Add((c.Data.Freq[i], ys[i]));
        return list;
    }

    /// Port of BodeSeries.forView (ChartViews.swift): bench unloaded (dashed), bench loaded, in-guitar.
    public static List<BodeSeries> ForView(PickupView v, string colorHex, string prefix = "", bool includeUnloaded = true)
    {
        var outList = new List<BodeSeries>();
        if (v.Bench is { } b)
        {
            if (includeUnloaded && b.HasUnloaded)
                outList.Add(new BodeSeries(prefix + "Unloaded", colorHex, FromCapture(b, CurveKind.Unloaded), Dashed: true, Opacity: 0.7));
            if (b.HasLoaded)
                outList.Add(new BodeSeries(prefix + "Loaded", colorHex, FromCapture(b, CurveKind.Loaded)));
        }
        if (v.InGuitar is { } g)
            outList.Add(new BodeSeries(prefix + "In guitar", prefix.Length == 0 ? ThemeColors.InGuitar : colorHex,
                FromCapture(g, CurveKind.Loaded), Dashed: prefix.Length > 0));
        return outList;
    }
}

/// Magnitude response (dB) against a log-frequency axis, drawn with ScottPlot.
/// ScottPlot has no log axis, so X is log10(Hz) with hand-placed ticks. Reusable by Compare and other pages:
/// set Series (and optionally YMin/YMax for a shared scale across pickups).
///
/// Rendered with the ScottPlot core library into a bitmap rather than the ScottPlot.WPF control: that control
/// depends on SkiaSharp.Views.WPF, which only ships net8.0-windows10.0.19041 and net462 builds, so with this
/// project's 10.0.17763 target it would fall back to the .NET Framework build (NU1701). The charts here are
/// not interactive, so a bitmap redrawn on resize is enough.
public sealed class ResponseChart : ContentControl
{
    readonly ScottPlot.Plot _model = new();
    readonly System.Windows.Controls.Image _image = new() { Stretch = Stretch.Fill };

    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series), typeof(IReadOnlyList<BodeSeries>), typeof(ResponseChart), new PropertyMetadata(null, Redraw));
    public static readonly DependencyProperty YMinProperty = DependencyProperty.Register(
        nameof(YMin), typeof(double), typeof(ResponseChart), new PropertyMetadata(double.NaN, Redraw));
    public static readonly DependencyProperty YMaxProperty = DependencyProperty.Register(
        nameof(YMax), typeof(double), typeof(ResponseChart), new PropertyMetadata(double.NaN, Redraw));
    public static readonly DependencyProperty FMinProperty = DependencyProperty.Register(
        nameof(FMin), typeof(double), typeof(ResponseChart), new PropertyMetadata(20.0, Redraw));
    public static readonly DependencyProperty FMaxProperty = DependencyProperty.Register(
        nameof(FMax), typeof(double), typeof(ResponseChart), new PropertyMetadata(Library.ChartMaxHz, Redraw));
    public static readonly DependencyProperty ShowLegendProperty = DependencyProperty.Register(
        nameof(ShowLegend), typeof(bool), typeof(ResponseChart), new PropertyMetadata(true, Redraw));
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact), typeof(bool), typeof(ResponseChart), new PropertyMetadata(false, Redraw));

    public IReadOnlyList<BodeSeries>? Series { get => (IReadOnlyList<BodeSeries>?)GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }
    public double YMin { get => (double)GetValue(YMinProperty); set => SetValue(YMinProperty, value); }
    public double YMax { get => (double)GetValue(YMaxProperty); set => SetValue(YMaxProperty, value); }
    public double FMin { get => (double)GetValue(FMinProperty); set => SetValue(FMinProperty, value); }
    public double FMax { get => (double)GetValue(FMaxProperty); set => SetValue(FMaxProperty, value); }
    public bool ShowLegend { get => (bool)GetValue(ShowLegendProperty); set => SetValue(ShowLegendProperty, value); }
    /// Hides axes, ticks and legend (thumbnails).
    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }

    public ResponseChart()
    {
        Content = _image;
        SizeChanged += (_, _) => Render();
        Draw();
    }

    static void Redraw(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ResponseChart)d).Draw();

    static readonly double[] TickHz = [20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000];

    void Draw()
    {
        var plot = _model;
        plot.Clear();
        plot.FigureBackground.Color = Colors.Transparent;
        plot.DataBackground.Color = Color.FromHex(ThemeColors.Obsidian).WithAlpha(0.35);
        plot.Axes.Color(Color.FromHex(ThemeColors.Steel));
        plot.Grid.MajorLineColor = Color.FromHex("#FFFFFF").WithAlpha(0.08);

        double fMin = Math.Max(1, FMin), fMax = Math.Max(fMin * 2, FMax);
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (var s in Series ?? [])
        {
            var color = Color.FromHex(s.ColorHex).WithAlpha(s.Opacity);
            var first = true;
            foreach (var seg in Segments(s.Points, fMin, fMax))
            {
                var line = plot.Add.ScatterLine(seg.Xs, seg.Ys, color);
                line.LineWidth = Compact ? 1.5f : 2f;
                line.MarkerSize = 0;
                if (s.Dashed) line.LinePattern = LinePattern.Dashed;
                if (first && !Compact) line.LegendText = s.Label;
                first = false;
                lo = Math.Min(lo, seg.Ys.Min());
                hi = Math.Max(hi, seg.Ys.Max());
            }
        }

        var ticks = new ScottPlot.TickGenerators.NumericManual();
        foreach (var t in TickHz.Where(t => t >= fMin && t <= fMax)) ticks.AddMajor(Math.Log10(t), Fmt.HzTick(t));
        plot.Axes.Bottom.TickGenerator = ticks;

        double yMin = double.IsNaN(YMin) ? (double.IsFinite(lo) ? Math.Floor(lo / 6) * 6 : -30) : YMin;
        double yMax = double.IsNaN(YMax) ? (double.IsFinite(hi) ? Math.Ceiling(hi + 3) : 20) : YMax;
        if (yMax <= yMin) yMax = yMin + 6;
        plot.Axes.SetLimits(Math.Log10(fMin), Math.Log10(fMax), yMin, yMax);

        if (Compact)
        {
            plot.Axes.Frameless();
            plot.HideGrid();
            plot.HideLegend();
        }
        else
        {
            plot.Axes.Left.Label.Text = "dB";
            plot.Axes.Bottom.Label.Text = "Frequency (Hz)";
            plot.Axes.Left.Label.ForeColor = Color.FromHex(ThemeColors.Steel);
            plot.Axes.Bottom.Label.ForeColor = Color.FromHex(ThemeColors.Steel);
            if (ShowLegend && (Series?.Count ?? 0) > 0)
            {
                plot.ShowLegend(Alignment.UpperLeft);
                plot.Legend.BackgroundColor = Color.FromHex(ThemeColors.Slate).WithAlpha(0.8);
                plot.Legend.FontColor = Color.FromHex(ThemeColors.OffWhite);
                plot.Legend.OutlineColor = Color.FromHex(ThemeColors.Steel).WithAlpha(0.4);
            }
            else plot.HideLegend();
        }
        Render();
    }

    /// Draws the plot at the control's size and pixel density.
    void Render()
    {
        if (ActualWidth < 4 || ActualHeight < 4) return;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            _model.ScaleFactor = (float)dpi.DpiScaleX;
            var w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
            var h = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
            var bytes = _model.GetImage(w, h).GetImageBytes(ScottPlot.ImageFormat.Png, 100);
            var bmp = new BitmapImage();
            using (var ms = new MemoryStream(bytes))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
            }
            bmp.Freeze();
            _image.Source = bmp;
        }
        catch (Exception e)
        {
            // A chart failure must not take the page down.
            System.Diagnostics.Debug.WriteLine("ResponseChart render failed: " + e.Message);
            _image.Source = null;
        }
    }

    /// Splits a curve at missing values and keeps fMin..fMax; X becomes log10(Hz).
    static IEnumerable<(double[] Xs, double[] Ys)> Segments(IReadOnlyList<(double Hz, double? Db)> pts, double fMin, double fMax)
    {
        var xs = new List<double>();
        var ys = new List<double>();
        foreach (var (hz, db) in pts)
        {
            if (hz < fMin || hz > fMax || hz <= 0) continue;
            if (db is { } y && double.IsFinite(y)) { xs.Add(Math.Log10(hz)); ys.Add(y); continue; }
            if (xs.Count > 1) yield return (xs.ToArray(), ys.ToArray());
            xs.Clear(); ys.Clear();
        }
        if (xs.Count > 1) yield return (xs.ToArray(), ys.ToArray());
    }
}
