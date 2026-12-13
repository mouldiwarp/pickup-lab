using PickupLab.Core;
using ScottPlot;
using SkiaSharp;

namespace PickupLab.Reports;

/// One curve on a printed response chart. Port of BodeSeries (ChartViews.swift) for the report.
public sealed record ReportSeries(string Label, string ColorHex, IReadOnlyList<Curves.Point> Points, bool Dashed = false, double Opacity = 1);

/// One profile on a Tone DNA radar. Dashed = estimated by Pickup Lab, not rated by the Tonefinder.
public sealed record RadarEntry(ToneDna Dna, string ColorHex, bool Dashed);

/// Charts for the printed report, drawn to PNG on white paper: response plots with ScottPlot, the Tone DNA radar
/// with SkiaSharp (to match DnaRadar in ChartViews.swift: rings, spokes, filled outline, dashed when estimated).
public static class ReportCharts
{
    /// Pixels per point. 3 gives about 216 dpi, sharp in print without bloating the PDF.
    public const float Scale = 3;

    static readonly double[] TickHz = [20, 50, 100, 200, 500, 1000, 2000, 5000, 10000];

    /// Magnitude response against log frequency. `yDomain` fixes the dB range (values outside are clamped to it, like
    /// BodePlot's yDomain); null scales to the data.
    public static byte[] Bode(IReadOnlyList<ReportSeries> series, float widthPt, float heightPt, string yLabel = "dB",
                              bool showLegend = true, (double Lower, double Upper)? yDomain = null,
                              double fMin = 20, double fMax = Library.ChartMaxHz)
    {
        var plot = new Plot();
        plot.FigureBackground.Color = Colors.White;
        plot.DataBackground.Color = Colors.White;
        var muted = Color.FromHex(ReportStyle.Muted);
        plot.Axes.Color(muted);
        plot.Grid.MajorLineColor = Color.FromHex(ReportStyle.Rule);
        plot.Axes.Bottom.TickLabelStyle.FontSize = 8;
        plot.Axes.Left.TickLabelStyle.FontSize = 8;
        plot.Axes.Left.Label.Text = yLabel;
        plot.Axes.Left.Label.FontSize = 9;
        plot.Axes.Left.Label.Bold = false;
        plot.Axes.Left.Label.ForeColor = muted;
        plot.Axes.Bottom.Label.Text = "Hz";
        plot.Axes.Bottom.Label.FontSize = 9;
        plot.Axes.Bottom.Label.Bold = false;
        plot.Axes.Bottom.Label.ForeColor = muted;

        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (var s in series)
        {
            var color = Color.FromHex(s.ColorHex).WithAlpha(s.Opacity);
            var first = true;
            foreach (var (xs, ys) in Segments(s.Points, fMin, fMax, yDomain))
            {
                var line = plot.Add.ScatterLine(xs, ys, color);
                line.LineWidth = 1.8f;
                line.MarkerSize = 0;
                if (s.Dashed) line.LinePattern = LinePattern.Dashed;
                if (first) line.LegendText = s.Label;
                first = false;
                lo = Math.Min(lo, ys.Min());
                hi = Math.Max(hi, ys.Max());
            }
        }

        var xt = new ScottPlot.TickGenerators.NumericManual();
        foreach (var t in TickHz.Where(t => t >= fMin && t <= fMax)) xt.AddMajor(Math.Log10(t), Fmt.HzTick(t));
        plot.Axes.Bottom.TickGenerator = xt;

        double yMin, yMax;
        if (yDomain is { } d)
        {
            (yMin, yMax) = (d.Lower, d.Upper);
            // Ticks on whole steps from the bottom; the top keeps its exact headroom.
            var step = d.Upper - d.Lower > 50 ? 12 : 6;
            var yt = new ScottPlot.TickGenerators.NumericManual();
            for (var v = d.Lower; v <= d.Upper + 1e-9; v += step) yt.AddMajor(v, Fmt.Fixed(v, 0));
            plot.Axes.Left.TickGenerator = yt;
        }
        else
        {
            yMin = double.IsFinite(lo) ? Math.Floor(lo / 6) * 6 : -30;
            yMax = double.IsFinite(hi) ? Math.Ceiling(hi + 3) : 20;
        }
        if (yMax <= yMin) yMax = yMin + 6;
        plot.Axes.SetLimits(Math.Log10(fMin), Math.Log10(fMax), yMin, yMax);

        if (showLegend && series.Count > 0)
        {
            plot.ShowLegend(Alignment.UpperLeft);
            plot.Legend.FontSize = 8;
            plot.Legend.BackgroundColor = Colors.White.WithAlpha(0.85);
            plot.Legend.OutlineColor = Color.FromHex(ReportStyle.Rule);
            plot.Legend.FontColor = Color.FromHex(ReportStyle.Ink);
        }
        else plot.HideLegend();

        plot.ScaleFactor = Scale;
        return plot.GetImage((int)Math.Ceiling(widthPt * Scale), (int)Math.Ceiling(heightPt * Scale)).GetImageBytes(ImageFormat.Png, 100);
    }

    /// Splits a curve at gaps, keeps fMin..fMax, clamps to the fixed range; X becomes log10(Hz).
    static IEnumerable<(double[] Xs, double[] Ys)> Segments(IReadOnlyList<Curves.Point> pts, double fMin, double fMax,
                                                           (double Lower, double Upper)? clamp)
    {
        var xs = new List<double>();
        var ys = new List<double>();
        foreach (var p in pts)
        {
            if (p.F < fMin || p.F > fMax || p.F <= 0) continue;
            if (double.IsFinite(p.Db))
            {
                xs.Add(Math.Log10(p.F));
                ys.Add(clamp is { } c ? Math.Min(Math.Max(p.Db, c.Lower), c.Upper) : p.Db);
                continue;
            }
            if (xs.Count > 1) yield return (xs.ToArray(), ys.ToArray());
            xs.Clear(); ys.Clear();
        }
        if (xs.Count > 1) yield return (xs.ToArray(), ys.ToArray());
    }

    /// Tone DNA radar: rings at 25/50/75/100, spokes, one filled outline per entry (dashed when estimated), axis labels.
    public static byte[] Radar(IReadOnlyList<RadarEntry> entries, float sizePt, bool showLabels = true)
    {
        var px = (int)Math.Ceiling(sizePt * Scale);
        using var surface = SKSurface.Create(new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(Scale);

        var axes = DnaAxes.All;
        float inset = showLabels ? 34 : 4;
        var r = Math.Max(4, sizePt / 2 - inset);
        float cx = sizePt / 2, cy = sizePt / 2;
        SKPoint Pt(int i, double v)
        {
            var a = -Math.PI / 2 + i * 2 * Math.PI / axes.Length;
            return new SKPoint(cx + (float)(Math.Cos(a) * v / 100) * r, cy + (float)(Math.Sin(a) * v / 100) * r);
        }
        SKPath Polygon(Func<int, double> value)
        {
            var p = new SKPath();
            for (var i = 0; i < axes.Length; i++)
            {
                if (i == 0) p.MoveTo(Pt(i, value(i))); else p.LineTo(Pt(i, value(i)));
            }
            p.Close();
            return p;
        }

        var gray = SKColor.Parse("#8E8E93");
        using (var grid = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.7f })
        {
            foreach (var ring in new[] { 25.0, 50, 75, 100 })
            {
                grid.Color = gray.WithAlpha((byte)(255 * (ring == 100 ? 0.45 : 0.2)));
                using var p = Polygon(_ => ring);
                canvas.DrawPath(p, grid);
            }
            grid.Color = gray.WithAlpha((byte)(255 * 0.25));
            for (var i = 0; i < axes.Length; i++) canvas.DrawLine(new SKPoint(cx, cy), Pt(i, 100), grid);
        }

        foreach (var e in entries)
        {
            var color = SKColor.Parse(e.ColorHex);
            using var path = Polygon(i => e.Dna[axes[i]]);
            using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = color.WithAlpha((byte)(255 * 0.18)) };
            canvas.DrawPath(path, fill);
            using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f, Color = color, StrokeJoin = SKStrokeJoin.Round };
            using var dash = e.Dashed ? SKPathEffect.CreateDash([4, 3], 0) : null;
            stroke.PathEffect = dash;
            canvas.DrawPath(path, stroke);
        }

        if (showLabels)
        {
            using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Medium, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
                                 ?? SKTypeface.Default;
            using var font = new SKFont(typeface, 10);
            using var text = new SKPaint { IsAntialias = true, Color = SKColor.Parse(ReportStyle.Muted) };
            for (var i = 0; i < axes.Length; i++)
            {
                var lp = Pt(i, 122);
                // Centre the label on its point, as SwiftUI's ctx.draw(Text, at:) does.
                canvas.DrawText(axes[i].Label(), lp.X, lp.Y + font.Size * 0.35f, SKTextAlign.Center, font, text);
            }
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
