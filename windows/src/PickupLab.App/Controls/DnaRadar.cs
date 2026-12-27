using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.Controls;

/// One profile on a Tone DNA radar. Dashed = estimated by Pickup Lab rather than rated by the Tonefinder.
public sealed record RadarEntry(ToneDna Dna, string ColorHex, bool Dashed = false);

/// How the axes are named.
public enum RadarLabels
{
    Full,
    /// The first three letters, for list rows and library cards.
    Short,
}

/// Five-axis Tone DNA radar with several overlaid profiles (DnaRadar in ChartViews.swift). Brightness points right,
/// then clockwise, as on the Tonefinder. Drawn as large as fits with its axis names.
public sealed class DnaRadar : FrameworkElement
{
    public static readonly DependencyProperty EntriesProperty = DependencyProperty.Register(
        nameof(Entries), typeof(IReadOnlyList<RadarEntry>), typeof(DnaRadar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelsProperty = DependencyProperty.Register(
        nameof(Labels), typeof(RadarLabels), typeof(DnaRadar),
        new FrameworkPropertyMetadata(RadarLabels.Full, FrameworkPropertyMetadataOptions.AffectsRender));

    /// Profile with a handle on each axis that can be dragged (Sound Target's target). Null = not draggable.
    public static readonly DependencyProperty HandleDnaProperty = DependencyProperty.Register(
        nameof(HandleDna), typeof(ToneDna), typeof(DnaRadar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<RadarEntry>? Entries { get => (IReadOnlyList<RadarEntry>?)GetValue(EntriesProperty); set => SetValue(EntriesProperty, value); }
    public RadarLabels Labels { get => (RadarLabels)GetValue(LabelsProperty); set => SetValue(LabelsProperty, value); }
    public ToneDna? HandleDna { get => (ToneDna?)GetValue(HandleDnaProperty); set => SetValue(HandleDnaProperty, value); }

    /// A handle was dragged: the axis and its new value (0–100, whole numbers).
    public event Action<DnaAxis, double>? AxisDragged;

    const double Reach = 18;
    int? _dragging;
    int? _hover;

    const double Start = RadarMath.TonefinderStart;
    static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);

    double LabelSize => Labels == RadarLabels.Short ? 8.5 : 10;
    double Gap => Labels == RadarLabels.Short ? 2 : 4;
    double HalfHeight => LabelSize * 0.6;
    string Text(DnaAxis a) => Labels == RadarLabels.Short ? a.Label()[..3] : a.Label();
    FormattedText AxisName(DnaAxis a, double dpi) => new(Text(a), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, LabelSize,
        ThemeColors.Brush(ThemeColors.Steel), dpi);

    /// Half the width of each axis name. Measured once: radars are drawn on every library card.
    static readonly Dictionary<RadarLabels, double[]> Widths = [];
    double[] HalfWidths => Widths.TryGetValue(Labels, out var w) ? w : Widths[Labels] = DnaAxes.All.Select(a => AxisName(a, 1).Width / 2).ToArray();

    /// Centre and outer radius at the current size.
    (double X, double Y, double Radius) Fit() => RadarMath.Fit(ActualWidth, ActualHeight, HalfWidths, HalfHeight, Gap, Start);

    double[] HandleValues() => HandleDna is { } d ? DnaAxes.All.Select(a => d[a]).ToArray() : [];
    (double Dx, double Dy, double Radius) FromCentre(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        var (x, y, r) = Fit();
        return (p.X - x, p.Y - y, r);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (HandleDna is null) return;
        var (dx, dy, r) = FromCentre(e);
        _dragging = RadarMath.NearestHandle(dx, dy, HandleValues(), r, Reach, Start);
        if (_dragging is null) return;
        CaptureMouse();
        e.Handled = true;
        DragTo(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (HandleDna is null) return;
        if (_dragging is not null && IsMouseCaptured) { DragTo(e); return; }
        var (dx, dy, r) = FromCentre(e);
        var hover = RadarMath.NearestHandle(dx, dy, HandleValues(), r, Reach, Start);
        if (hover != _hover)
        {
            _hover = hover;
            Cursor = hover is null ? null : Cursors.Hand;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragging is null) return;
        _dragging = null;
        ReleaseMouseCapture();
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover is null) return;
        _hover = null;
        Cursor = null;
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragging = null;
    }

    void DragTo(MouseEventArgs e)
    {
        if (_dragging is not { } i) return;
        var (dx, dy, r) = FromCentre(e);
        var v = RadarMath.Value(dx, dy, i, DnaAxes.All.Length, r, Start);
        AxisDragged?.Invoke(DnaAxes.All[i], v);
    }

    static readonly Pen Ring = MakePen("#73808080", 0.7);
    static readonly Pen RingFaint = MakePen("#33808080", 0.7);
    static readonly Pen Spoke = MakePen("#B3808080", 0.7, dash: 2.5);

    static Pen MakePen(string hex, double width, double dash = 0)
    {
        var p = new Pen(ThemeColors.Brush(hex), width);
        if (dash > 0) p.DashStyle = new DashStyle([dash / width, dash / width], 0);
        p.Freeze();
        return p;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var axes = DnaAxes.All;
        double w = ActualWidth, h = ActualHeight;
        var (cx, cy, r) = Fit();
        // Something to hit, so dragging and the tooltip work anywhere on the radar.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var c = new Point(cx, cy);
        Point Pt(int i, double v)
        {
            var (x, y) = RadarMath.Handle(v, i, axes.Length, r, Start);
            return new Point(cx + x, cy + y);
        }
        Geometry Polygon(Func<int, double> value)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(Pt(0, value(0)), true, true);
                for (var i = 1; i < axes.Length; i++) ctx.LineTo(Pt(i, value(i)), true, false);
            }
            g.Freeze();
            return g;
        }

        foreach (var ring in new[] { 25.0, 50, 75, 100 })
            dc.DrawGeometry(null, ring == 100 ? Ring : RingFaint, Polygon(_ => ring));
        for (var i = 0; i < axes.Length; i++) dc.DrawLine(Spoke, c, Pt(i, 100));

        foreach (var e in Entries ?? [])
        {
            var color = (Color)ColorConverter.ConvertFromString(e.ColorHex);
            var fill = new SolidColorBrush(Color.FromArgb((byte)(0.18 * color.A), color.R, color.G, color.B));
            fill.Freeze();
            var pen = new Pen(new SolidColorBrush(color), 1.8) { LineJoin = PenLineJoin.Round };
            if (e.Dashed) pen.DashStyle = new DashStyle([4.0 / 1.8, 3.0 / 1.8], 0);
            pen.Freeze();
            dc.DrawGeometry(fill, pen, Polygon(i => Math.Clamp(e.Dna[axes[i]], 0, 100)));
        }

        if (HandleDna is { } target)
        {
            var gold = ThemeColors.Brush(ThemeColors.Gold);
            var edge = MakePen("#80000000", 1);
            var values = HandleValues();
            for (var i = 0; i < values.Length; i++)
            {
                var (hx, hy) = RadarMath.Handle(values[i], i, values.Length, r, Start);
                var size = i == _dragging || i == _hover ? 6.5 : 4.5;
                dc.DrawEllipse(gold, edge, new Point(c.X + hx, c.Y + hy), size, size);
            }
        }

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var half = HalfWidths;
        for (var i = 0; i < axes.Length; i++)
        {
            var text = AxisName(axes[i], dpi);
            var (x, y) = RadarMath.LabelCentre(i, axes.Length, r, half[i], HalfHeight, Gap, Start);
            dc.DrawText(text, new Point(cx + x - text.Width / 2, cy + y - text.Height / 2));
        }
    }
}

/// Similarity score as a gold ring (ScoreRing in ExploreViews.swift). Weaker matches have a fainter arc;
/// the selected match gets a bright outline.
public sealed class ScoreRing : FrameworkElement
{
    public static readonly DependencyProperty ScoreProperty = DependencyProperty.Register(
        nameof(Score), typeof(int), typeof(ScoreRing),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, e) => AutomationProperties.SetName(d, ScoreRingStyle.Spoken((int)e.NewValue))));
    public static readonly DependencyProperty HighlightedProperty = DependencyProperty.Register(
        nameof(Highlighted), typeof(bool), typeof(ScoreRing), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Score { get => (int)GetValue(ScoreProperty); set => SetValue(ScoreProperty, value); }
    public bool Highlighted { get => (bool)GetValue(HighlightedProperty); set => SetValue(HighlightedProperty, value); }

    public ScoreRing()
    {
        Width = 44;
        Height = 44;
        ToolTip = Tips.SimilarScore;
        AutomationProperties.SetName(this, ScoreRingStyle.Spoken(0));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = size / 2 - 6;
        var goldColor = (Color)ColorConverter.ConvertFromString(ThemeColors.Gold);
        if (Highlighted) dc.DrawEllipse(null, new Pen(new SolidColorBrush(goldColor), 1.5), c, size / 2 - 0.75, size / 2 - 0.75);
        dc.DrawEllipse(null, new Pen(ThemeColors.Brush("#33808080"), 4), c, r, r);
        var frac = Math.Clamp(Score / 100.0, 0, 1);
        var arc = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * ScoreRingStyle.Opacity(Score)), goldColor.R, goldColor.G, goldColor.B));
        var gold = new Pen(arc, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (frac >= 0.999) dc.DrawEllipse(null, gold, c, r, r);
        else if (frac > 0)
        {
            var end = -Math.PI / 2 + frac * 2 * Math.PI;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(c.X, c.Y - r), false, false);
                ctx.ArcTo(new Point(c.X + r * Math.Cos(end), c.Y + r * Math.Sin(end)), new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            dc.DrawGeometry(null, gold, g);
        }
        var text = new FormattedText(Score.ToString(CultureInfo.InvariantCulture) + "%", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), Math.Max(9, size * 0.24),
            ThemeColors.Brush(ThemeColors.OffWhite), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(c.X - text.Width / 2, c.Y - text.Height / 2));
    }
}
