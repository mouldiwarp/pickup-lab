using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.Controls;

/// One profile on a Tone DNA radar. Dashed = estimated by Pickup Lab rather than rated by the Tonefinder.
public sealed record RadarEntry(ToneDna Dna, string ColorHex, bool Dashed = false);

/// Five-axis Tone DNA radar with several overlaid profiles (DnaRadar in ChartViews.swift).
/// Drawn directly, square, centred in the space it is given.
public sealed class DnaRadar : FrameworkElement
{
    public static readonly DependencyProperty EntriesProperty = DependencyProperty.Register(
        nameof(Entries), typeof(IReadOnlyList<RadarEntry>), typeof(DnaRadar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ShowLabelsProperty = DependencyProperty.Register(
        nameof(ShowLabels), typeof(bool), typeof(DnaRadar),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<RadarEntry>? Entries { get => (IReadOnlyList<RadarEntry>?)GetValue(EntriesProperty); set => SetValue(EntriesProperty, value); }
    public bool ShowLabels { get => (bool)GetValue(ShowLabelsProperty); set => SetValue(ShowLabelsProperty, value); }

    static readonly Pen Ring = MakePen("#73808080", 0.7);
    static readonly Pen RingFaint = MakePen("#33808080", 0.7);
    static readonly Pen Spoke = MakePen("#40808080", 0.7);

    static Pen MakePen(string hex, double width)
    {
        var p = new Pen(ThemeColors.Brush(hex), width);
        p.Freeze();
        return p;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var axes = DnaAxes.All;
        double w = ActualWidth, h = ActualHeight;
        var inset = ShowLabels ? 34.0 : 4.0;
        var r = Math.Max(4, Math.Min(w, h) / 2 - inset);
        var c = new Point(w / 2, h / 2);
        Point Pt(int i, double v)
        {
            var a = -Math.PI / 2 + i * 2 * Math.PI / axes.Length;
            return new Point(c.X + Math.Cos(a) * v / 100 * r, c.Y + Math.Sin(a) * v / 100 * r);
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

        if (ShowLabels)
        {
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
            for (var i = 0; i < axes.Length; i++)
            {
                var text = new FormattedText(axes[i].Label(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 10,
                    ThemeColors.Brush(ThemeColors.Steel), dpi);
                var p = Pt(i, 122);
                dc.DrawText(text, new Point(p.X - text.Width / 2, p.Y - text.Height / 2));
            }
        }
    }
}

/// Similarity score as a gold ring (ScoreRing in ExploreViews.swift).
public sealed class ScoreRing : FrameworkElement
{
    public static readonly DependencyProperty ScoreProperty = DependencyProperty.Register(
        nameof(Score), typeof(int), typeof(ScoreRing), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Score { get => (int)GetValue(ScoreProperty); set => SetValue(ScoreProperty, value); }

    public ScoreRing()
    {
        Width = 38;
        Height = 38;
        ToolTip = "Similarity score (100 = identical)";
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = size / 2 - 2;
        dc.DrawEllipse(null, new Pen(ThemeColors.Brush("#33808080"), 4), c, r, r);
        var frac = Math.Clamp(Score / 100.0, 0, 1);
        var gold = new Pen(ThemeColors.Brush(ThemeColors.Gold), 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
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
        var text = new FormattedText(Score.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 11,
            ThemeColors.Brush(ThemeColors.OffWhite), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(c.X - text.Width / 2, c.Y - text.Height / 2));
    }
}
