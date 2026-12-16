using System.Windows;
using System.Windows.Controls;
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
    /// The chart points for one curve (Curves.Points, as on the Mac), so peak labels land on the same points.
    public static IReadOnlyList<(double, double?)> FromCapture(Capture c, CurveKind kind) =>
        Curves.Points(c.Data, kind).Select(p => (p.F, (double?)p.Db)).ToList();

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

/// A labelled point on a response chart, e.g. a modelled resonant peak (PeakMarker in ChartViews.swift).
/// Automatic curve peaks have no vertical rule and a fainter outline for dashed curves.
public sealed record PeakMarker(double Hz, double Db, string ColorHex, string? Label = null, bool Dashed = false, bool Rule = true)
{
    public string Text => Label ?? $"{Fmt.Hz(Hz)}  {Fmt.Db(Db)}";
}

/// Magnitude response (dB) against a log-frequency axis, drawn with ScottPlot.
/// ScottPlot has no log axis, so X is log10(Hz) with hand-placed ticks. Reusable by Compare and other pages:
/// set Series (and optionally YMin/YMax for a shared scale across pickups).
///
/// Rendered with the ScottPlot core library into a bitmap rather than the ScottPlot.WPF control: that control
/// depends on SkiaSharp.Views.WPF, which only ships net8.0-windows10.0.19041 and net462 builds, so with this
/// project's 10.0.17763 target it would fall back to the .NET Framework build (NU1701). The charts here are
/// redrawn as a bitmap on resize and on every zoom step; the mouse handling below maps the pointer onto the plot
/// area of the last render (ScottPlot measures it in WPF units, whatever the display scaling).
///
/// Zoom (port of BodePlot in ChartViews.swift, rules in ChartMath): dragging across the plot zooms into that band,
/// the mouse wheel zooms around the pointer, Shift-drag moves a zoomed view along, a middle-button drag moves the chart
/// in any direction (up/down fixes the level range until reset), double-click / right-click > Reset zoom / the Reset zoom button go back to the whole range.
/// While zoomed the level range fits what's in view. Each curve gets a label at its highest point in view.
public sealed class ResponseChart : ContentControl
{
    readonly ScottPlot.Plot _model = new();
    readonly System.Windows.Controls.Image _image = new() { Stretch = Stretch.Fill };
    readonly Button _reset = new()
    {
        Content = "Reset zoom", FontSize = 11, Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 8, 44),
        HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = System.Windows.VerticalAlignment.Bottom, Visibility = Visibility.Collapsed,
    };
    readonly ContextMenu _menu = new();
    /// The zoomed frequency range; null shows the whole FMin..FMax range.
    (double Lo, double Hi)? _zoom;
    (double X, (double Lo, double Hi) Range)? _dragStart;
    /// The level range after a middle-button drag moved the chart up or down; null fits or uses YMin..YMax as usual.
    (double Lo, double Hi)? _yView;
    /// The level range last drawn, where a middle-button drag starts from.
    (double Lo, double Hi) _shownY = (-30, 20);
    /// A middle-button drag: where it started, and the frequency and level ranges then.
    (System.Windows.Point P, (double Lo, double Hi)? X, (double Lo, double Hi) Y)? _middleStart;
    /// The band being dragged out to zoom into: where the drag started and where the pointer is (WPF units).
    (double From, double To)? _selection;
    readonly System.Windows.Shapes.Rectangle _band = new()
    {
        HorizontalAlignment = System.Windows.HorizontalAlignment.Left, VerticalAlignment = System.Windows.VerticalAlignment.Top,
        Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 0x4A, 0x9E, 0xFF)),
        Stroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(150, 0x4A, 0x9E, 0xFF)),
        StrokeThickness = 1, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };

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

    public static readonly DependencyProperty YLabelProperty = DependencyProperty.Register(
        nameof(YLabel), typeof(string), typeof(ResponseChart), new PropertyMetadata("dB", Redraw));
    public static readonly DependencyProperty PeaksProperty = DependencyProperty.Register(
        nameof(Peaks), typeof(IReadOnlyList<PeakMarker>), typeof(ResponseChart), new PropertyMetadata(null, Redraw));
    public static readonly DependencyProperty ClampYProperty = DependencyProperty.Register(
        nameof(ClampY), typeof(bool), typeof(ResponseChart), new PropertyMetadata(false, Redraw));
    public static readonly DependencyProperty CurvePeaksProperty = DependencyProperty.Register(
        nameof(CurvePeaks), typeof(bool), typeof(ResponseChart), new PropertyMetadata(true, Redraw));
    public static readonly DependencyProperty ZoomableProperty = DependencyProperty.Register(
        nameof(Zoomable), typeof(bool), typeof(ResponseChart), new PropertyMetadata(true, ResetZoom));

    public IReadOnlyList<BodeSeries>? Series { get => (IReadOnlyList<BodeSeries>?)GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }
    public double YMin { get => (double)GetValue(YMinProperty); set => SetValue(YMinProperty, value); }
    public double YMax { get => (double)GetValue(YMaxProperty); set => SetValue(YMaxProperty, value); }
    public double FMin { get => (double)GetValue(FMinProperty); set => SetValue(FMinProperty, value); }
    public double FMax { get => (double)GetValue(FMaxProperty); set => SetValue(FMaxProperty, value); }
    public bool ShowLegend { get => (bool)GetValue(ShowLegendProperty); set => SetValue(ShowLegendProperty, value); }
    public string YLabel { get => (string)GetValue(YLabelProperty); set => SetValue(YLabelProperty, value); }
    public IReadOnlyList<PeakMarker>? Peaks { get => (IReadOnlyList<PeakMarker>?)GetValue(PeaksProperty); set => SetValue(PeaksProperty, value); }
    /// With YMin and YMax set: keeps lines inside that range (very quiet settings run along the floor instead of
    /// off the chart) and puts Y ticks on whole 6 or 12 dB steps from the bottom, as the Mac's fixed yDomain does.
    public bool ClampY { get => (bool)GetValue(ClampYProperty); set => SetValue(ClampYProperty, value); }
    /// Hides axes, ticks and legend (thumbnails).
    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }
    /// Label each curve's highest point in view (only when Peaks is empty). Off for difference curves.
    public bool CurvePeaks { get => (bool)GetValue(CurvePeaksProperty); set => SetValue(CurvePeaksProperty, value); }
    /// Mouse zoom and pan. Never on Compact charts.
    public bool Zoomable { get => (bool)GetValue(ZoomableProperty); set => SetValue(ZoomableProperty, value); }

    bool Interactive => Zoomable && !Compact;

    public ResponseChart()
    {
        var grid = new Grid { Background = System.Windows.Media.Brushes.Transparent };
        grid.Children.Add(_image);
        grid.Children.Add(_band);
        grid.Children.Add(_reset);
        Content = grid;
        _reset.Click += (_, _) => SetZoom(null);
        _reset.ToolTip = Tips.ChartZoomWindows;
        var item = new MenuItem { Header = "Reset zoom" };
        item.Click += (_, _) => SetZoom(null);
        _menu.Items.Add(item);
        // Width changes redraw (peak label spacing depends on it); height-only changes just re-render.
        SizeChanged += (_, e) => { if (e.WidthChanged) Draw(); else Render(); };
        Draw();
    }

    static void Redraw(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ResponseChart)d).Draw();
    static void ResetZoom(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ResponseChart)d).SetZoom(null);

    (double Lo, double Hi) Limits
    {
        get
        {
            double fMin = Math.Max(1, FMin), fMax = Math.Max(fMin * 2, FMax);
            return (fMin, fMax);
        }
    }

    void SetZoom((double Lo, double Hi)? range)
    {
        _zoom = Interactive ? range : null;
        if (range is null) _yView = null;
        Draw();
    }

    // MARK: Mouse

    /// Where the pointer is across the plot area (0 = left edge, 1 = right edge), or null outside it.
    double? PlotFraction(System.Windows.Point p, bool clamp = false)
    {
        var r = _model.RenderManager.LastRender.DataRect;
        if (r.Width <= 1) return null;
        var t = (p.X - r.Left) / r.Width;
        if (clamp) return Math.Clamp(t, 0, 1);
        return p.X >= r.Left && p.X <= r.Right && p.Y >= r.Top && p.Y <= r.Bottom ? t : null;
    }

    protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Interactive || PlotFraction(e.GetPosition(this)) is not { } t) return;
        var current = _zoom ?? Limits;
        SetZoom(ChartMath.Zoom(current, Math.Pow(1.15, e.Delta / 120.0), t, Limits));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!Interactive || PlotFraction(e.GetPosition(this)) is null) return;
        if (e.ClickCount == 2) { SetZoom(null); e.Handled = true; return; }
        var x = e.GetPosition(this).X;
        // Shift-drag moves a zoomed view along; a plain drag picks a band to zoom into.
        if (_zoom is { } z && System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift))
            _dragStart = (x, z);
        else
            _selection = (x, x);
        CaptureMouse();
        e.Handled = true;
    }

    /// A middle-button (wheel) drag moves the chart in any direction: along the frequencies when zoomed in, and up
    /// or down the dB scale, which then stays where it is put until the zoom is reset.
    protected override void OnMouseDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton != System.Windows.Input.MouseButton.Middle || !Interactive || PlotFraction(e.GetPosition(this)) is null) return;
        _middleStart = (e.GetPosition(this), _zoom, _shownY);
        Cursor = System.Windows.Input.Cursors.SizeAll;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != System.Windows.Input.MouseButton.Middle || _middleStart is null) return;
        _middleStart = null;
        ReleaseMouseCapture();
        Draw();
        e.Handled = true;
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_middleStart is { } m && e.MiddleButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            var rect = _model.RenderManager.LastRender.DataRect;
            var p = e.GetPosition(this);
            if (m.X is { } xr) _zoom = ChartMath.Pan(xr, -(p.X - m.P.X) / Math.Max(rect.Width, 1), Limits);
            var dy = (p.Y - m.P.Y) / Math.Max(rect.Height, 1) * (m.Y.Hi - m.Y.Lo);
            if (Math.Abs(p.Y - m.P.Y) >= 2 || _yView is not null) _yView = (m.Y.Lo + dy, m.Y.Hi + dy);
            Draw();
            return;
        }
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
        var r = _model.RenderManager.LastRender.DataRect;
        var x = e.GetPosition(this).X;
        if (_dragStart is { } d)
        {
            _zoom = ChartMath.Pan(d.Range, -(x - d.X) / Math.Max(r.Width, 1), Limits);
            Draw();
        }
        else if (_selection is { } sel)
        {
            _selection = (sel.From, Math.Clamp(x, r.Left, r.Right));
            ShowBand(r);
        }
    }

    void ShowBand(ScottPlot.PixelRect r)
    {
        if (_selection is not { } sel) { _band.Visibility = Visibility.Collapsed; return; }
        double a = Math.Min(sel.From, sel.To), b = Math.Max(sel.From, sel.To);
        _band.Margin = new Thickness(a, r.Top, 0, 0);
        _band.Width = Math.Max(b - a, 1);
        _band.Height = Math.Max(r.Height, 1);
        _band.Visibility = Visibility.Visible;
    }

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragStart is null && _selection is null) return;
        _dragStart = null;
        var sel = _selection;
        _selection = null;
        _band.Visibility = Visibility.Collapsed;
        ReleaseMouseCapture();
        // A band narrower than a few pixels is a click, not a selection.
        var r = _model.RenderManager.LastRender.DataRect;
        if (sel is { } s && Math.Abs(s.To - s.From) >= 6 && r.Width > 1)
            SetZoom(ChartMath.Select(_zoom ?? Limits, (s.From - r.Left) / r.Width, (s.To - r.Left) / r.Width, Limits));
    }

    protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragStart = null;
        _selection = null;
        _middleStart = null;
        _band.Visibility = Visibility.Collapsed;
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // A new frequency range starts unzoomed.
        if (e.Property == FMinProperty || e.Property == FMaxProperty || e.Property == CompactProperty) _zoom = null;
        // A new frequency or level range drops a level range set by dragging.
        if (e.Property == FMinProperty || e.Property == FMaxProperty || e.Property == CompactProperty
            || e.Property == YMinProperty || e.Property == YMaxProperty) _yView = null;
    }

    static readonly double[] TickHz = [20, 30, 50, 100, 200, 300, 500, 1000, 2000, 3000, 5000, 10000, 20000];

    /// Frequency ticks for the visible range: the usual 1-2-5 steps, with finer ones when zoomed in close
    /// (port of xTicks in ChartViews.swift).
    static List<double> XTicks(double lo, double hi)
    {
        var baseTicks = TickHz.Where(t => t >= lo && t <= hi && !((int)t).ToString(System.Globalization.CultureInfo.InvariantCulture).StartsWith('3')).ToList();
        if (baseTicks.Count >= 4) return baseTicks;
        var fine = new List<double>();
        for (var decade = Math.Pow(10, Math.Floor(Math.Log10(lo))); decade <= hi; decade *= 10)
            foreach (var m in (double[])[1, 1.5, 2, 3, 4, 5, 6, 7, 8])
                if (decade * m >= lo && decade * m <= hi) fine.Add(decade * m);
        return fine;
    }

    /// Each curve's highest point in view, unless markers were given (port of allPeaks).
    List<PeakMarker> AllPeaks(double lo, double hi)
    {
        if ((Peaks?.Count ?? 0) > 0 || Compact || !CurvePeaks) return [.. Peaks ?? []];
        var list = new List<PeakMarker>();
        foreach (var s in Series ?? [])
            if (ChartMath.Peak(s.Points, lo, hi) is { } p)
                list.Add(new PeakMarker(p.F, p.Db, s.ColorHex, Dashed: s.Dashed, Rule: false));
        return list;
    }

    void Draw()
    {
        var plot = _model;
        plot.Clear();
        plot.FigureBackground.Color = Colors.Transparent;
        plot.DataBackground.Color = Color.FromHex(ThemeColors.Obsidian).WithAlpha(0.35);
        plot.Axes.Color(Color.FromHex(ThemeColors.Steel));
        plot.Grid.MajorLineColor = Color.FromHex("#FFFFFF").WithAlpha(0.08);

        if (!Interactive) { _zoom = null; _yView = null; }
        var moved = _yView is not null;
        var zoomed = _zoom is not null;
        var (fMin, fMax) = _zoom ?? Limits;
        var peaks = AllPeaks(fMin, fMax);
        // Zoomed: the level range fits the curves and peaks in view (ChartMath.FittedRange); otherwise as set.
        (double Lo, double Hi)? fitted = null;
        if (zoomed)
        {
            var values = (Series ?? []).SelectMany(s => s.Points.Where(p => p.Hz >= fMin && p.Hz <= fMax && p.Db is not null).Select(p => p.Db!.Value))
                .Concat(peaks.Select(m => m.Db));
            fitted = ChartMath.FittedRange(values);
        }
        var clamp = !zoomed && !moved && ClampY && !double.IsNaN(YMin) && !double.IsNaN(YMax) && YMax > YMin;
        double Y(double db) => clamp ? Math.Clamp(db, YMin, YMax) : db;
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (var s in Series ?? [])
        {
            var color = Color.FromHex(s.ColorHex).WithAlpha(s.Opacity);
            var first = true;
            // The whole curve; ScottPlot clips it to the zoomed plot area, so lines run to the edges.
            foreach (var seg0 in Segments(s.Points, Limits.Lo, Limits.Hi))
            {
                var seg = (seg0.Xs, Ys: seg0.Ys.Select(Y).ToArray());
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
        foreach (var t in Compact ? TickHz.Where(t => t >= fMin && t <= fMax).ToList() : XTicks(fMin, fMax))
            ticks.AddMajor(Math.Log10(t), Fmt.HzTick(t));
        plot.Axes.Bottom.TickGenerator = ticks;

        double yMin = double.IsNaN(YMin) ? (double.IsFinite(lo) ? Math.Floor(lo / 6) * 6 : -30) : YMin;
        double yMax = double.IsNaN(YMax) ? (double.IsFinite(hi) ? Math.Ceiling(hi + 3) : 20) : YMax;
        if (fitted is { } fr) (yMin, yMax) = fr;
        if (_yView is { } yv) (yMin, yMax) = yv;
        if (yMax <= yMin) yMax = yMin + 6;
        var shown = peaks.Where(m => m.Hz >= fMin && m.Hz <= fMax && double.IsFinite(m.Hz) && double.IsFinite(m.Db)).OrderBy(m => m.Hz).ToList();
        var levels = PickupLab.Reports.PeakLabels.Levels(shown.Select(m => m.Hz).ToList(),
            ChartMath.LabelSpan(ActualWidth > 0 ? ActualWidth : 600, 115) * Math.Log10(fMax / fMin));
        var plotHeight = Math.Max((ActualHeight > 0 ? ActualHeight : 300) - 50, 40);
        static double Above(int level) => 6 + level * 20 + 19;
        if (!Compact && !moved && (fitted is not null || (!clamp && double.IsNaN(YMax))))
            yMax = PickupLab.Reports.PeakLabels.Top(shown.Select((m, i) => (Y(m.Db), Above(levels[i]))), yMin, yMax, plotHeight);
        if (clamp || fitted is not null || moved)
        {
            // Ticks on whole steps from the bottom; the top keeps its exact headroom. A dragged range isn't on
            // whole steps, so its ticks start at the first whole step in view.
            var span = yMax - yMin;
            var step = moved ? (span > 36 ? 10 : 5) : fitted is not null ? (span > 36 ? 6 : 3) : ChartMath.FixedTickStep(yMin, yMax);
            var yTicks = new ScottPlot.TickGenerators.NumericManual();
            for (var t = moved ? Math.Ceiling(yMin / step) * step : yMin; t <= yMax + 1e-9; t += step) yTicks.AddMajor(t, t.ToString("0", System.Globalization.CultureInfo.CurrentCulture));
            plot.Axes.Left.TickGenerator = yTicks;
        }
        else plot.Axes.Left.TickGenerator = new ScottPlot.TickGenerators.NumericAutomatic();
        // Peak markers: a faint dashed line (given markers only), a dot and a label. Labels of nearby peaks stack
        // (PeakLabels); a range that scales to the data grows at the top to fit them, and in a fixed range a label
        // moves down to fit, like the Mac chart's annotation overflow. Dots go in before labels.
        foreach (var m in shown)
        {
            var color = Color.FromHex(m.ColorHex);
            if (m.Rule)
            {
                var rule = plot.Add.VerticalLine(Math.Log10(m.Hz), 1, color.WithAlpha(0.35));
                rule.LinePattern = LinePattern.Dashed;
            }
            plot.Add.Marker(Math.Log10(m.Hz), Y(m.Db), MarkerShape.FilledCircle, Compact ? 4 : 7, color).LegendText = "";
        }
        for (var i = 0; i < shown.Count && !Compact; i++)
        {
            var m = shown[i];
            var color = Color.FromHex(m.ColorHex);
            var label = plot.Add.Text(m.Text, Math.Log10(m.Hz), PickupLab.Reports.PeakLabels.Anchor(Y(m.Db), Above(levels[i]), yMin, yMax, plotHeight));
            label.LabelFontSize = 10;
            label.LabelBold = true;
            label.LabelFontColor = color;
            label.LabelBackgroundColor = Color.FromHex(ThemeColors.Obsidian).WithAlpha(0.85);
            // ScottPlot has no dashed label outline: a dashed curve's label gets a fainter one instead.
            label.LabelBorderColor = color.WithAlpha(m.Dashed ? 0.25 : 0.5);
            label.LabelBorderWidth = 0.5f;
            label.LabelPadding = 3;
            label.LabelAlignment = Alignment.LowerCenter;
            label.LabelOffsetY = -(6 + levels[i] * 20);
        }

        plot.Axes.SetLimits(Math.Log10(fMin), Math.Log10(fMax), yMin, yMax);
        _shownY = (yMin, yMax);
        _reset.Visibility = zoomed || moved ? Visibility.Visible : Visibility.Collapsed;
        ContextMenu = zoomed || moved ? _menu : null;
        ToolTip = Interactive ? Tips.ChartZoomWindows : null;
        Cursor = _middleStart is not null ? System.Windows.Input.Cursors.SizeAll : zoomed ? System.Windows.Input.Cursors.SizeWE : null;

        if (Compact)
        {
            plot.Axes.Frameless();
            plot.HideGrid();
            plot.HideLegend();
        }
        else
        {
            plot.Axes.Left.Label.Text = YLabel;
            plot.Axes.Bottom.Label.Text = "Frequency (Hz)";
            plot.Axes.Left.Label.ForeColor = Color.FromHex(ThemeColors.Steel);
            plot.Axes.Bottom.Label.ForeColor = Color.FromHex(ThemeColors.Steel);
            if (ShowLegend && (Series?.Count ?? 0) > 0)
            {
                plot.ShowLegend(Alignment.LowerLeft); // peak labels sit at the top, and curves fall away to the bottom right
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
