using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using PickupLab.App.Themes;
using PickupLab.Core;
using ScottPlot;
using Color = ScottPlot.Color;
using Colors = ScottPlot.Colors;
using Stretch = System.Windows.Media.Stretch;
using VisualTreeHelper = System.Windows.Media.VisualTreeHelper;

namespace PickupLab.App.Controls;

/// One point on the Tone Map. Triangle = in-guitar capture.
public sealed record ScatterPoint(string Id, string Name, double X, double Y, string Group, bool InGuitar);

/// Scatter plot of pickups, coloured by group, points labelled with their names where they fit (the Tone Map's chart).
/// Hovering a point enlarges it; clicking it raises PointClicked. Rendered with ScottPlot core to a bitmap,
/// like ResponseChart; hit testing uses the last render's data area.
public sealed class ScatterChart : ContentControl
{
    readonly Plot _plot = new();
    readonly System.Windows.Controls.Image _image = new() { Stretch = Stretch.Fill };
    string? _hovered;

    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IReadOnlyList<ScatterPoint>), typeof(ScatterChart), new PropertyMetadata(null, Redraw));
    public static readonly DependencyProperty XLabelProperty = DependencyProperty.Register(
        nameof(XLabel), typeof(string), typeof(ScatterChart), new PropertyMetadata("", Redraw));
    public static readonly DependencyProperty YLabelProperty = DependencyProperty.Register(
        nameof(YLabel), typeof(string), typeof(ScatterChart), new PropertyMetadata("", Redraw));
    public static readonly DependencyProperty XLogProperty = DependencyProperty.Register(
        nameof(XLog), typeof(bool), typeof(ScatterChart), new PropertyMetadata(false, Redraw));
    public static readonly DependencyProperty YLogProperty = DependencyProperty.Register(
        nameof(YLog), typeof(bool), typeof(ScatterChart), new PropertyMetadata(false, Redraw));

    public IReadOnlyList<ScatterPoint>? Points { get => (IReadOnlyList<ScatterPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public string XLabel { get => (string)GetValue(XLabelProperty); set => SetValue(XLabelProperty, value); }
    public string YLabel { get => (string)GetValue(YLabelProperty); set => SetValue(YLabelProperty, value); }
    /// Log scale (used for frequency axes).
    public bool XLog { get => (bool)GetValue(XLogProperty); set => SetValue(XLogProperty, value); }
    public bool YLog { get => (bool)GetValue(YLogProperty); set => SetValue(YLogProperty, value); }

    /// Raised with the pickup id when a point is clicked.
    public event EventHandler<string>? PointClicked;

    public ScatterChart()
    {
        Content = _image;
        Background = System.Windows.Media.Brushes.Transparent; // so the mouse is tracked over empty areas too
        SizeChanged += (_, _) => Draw(); // which labels fit depends on the size
        MouseMove += (_, e) => Hover(e.GetPosition(this));
        MouseLeave += (_, _) => SetHovered(null);
        MouseLeftButtonUp += (_, _) => { if (_hovered is { } id) PointClicked?.Invoke(this, id); };
        Draw();
    }

    static void Redraw(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ScatterChart)d).Draw();

    double Tx(double x) => XLog ? Math.Log10(x) : x;
    double Ty(double y) => YLog ? Math.Log10(y) : y;

    /// The points that can be drawn (log axes need positive values).
    IEnumerable<ScatterPoint> Drawable => (Points ?? []).Where(p =>
        double.IsFinite(p.X) && double.IsFinite(p.Y) && (!XLog || p.X > 0) && (!YLog || p.Y > 0));

    void Draw()
    {
        var plot = _plot;
        plot.Clear();
        plot.FigureBackground.Color = Colors.Transparent;
        plot.DataBackground.Color = Color.FromHex(ThemeColors.Obsidian).WithAlpha(0.35);
        plot.Axes.Color(Color.FromHex(ThemeColors.Steel));
        plot.Grid.MajorLineColor = Color.FromHex("#FFFFFF").WithAlpha(0.08);

        var pts = Drawable.ToList();
        var groups = pts.Select(p => p.Group).Distinct().Order(StringComparer.CurrentCulture).ToList();
        var steel = Color.FromHex(ThemeColors.Steel);
        for (var gi = 0; gi < groups.Count; gi++)
        {
            var color = Color.FromHex(ThemeColors.SeriesAt(gi));
            var first = true;
            foreach (var p in pts.Where(p => p.Group == groups[gi]))
            {
                var size = p.Id == _hovered ? 14 : 9;
                var m = plot.Add.Marker(Tx(p.X), Ty(p.Y), p.InGuitar ? MarkerShape.FilledTriangleUp : MarkerShape.FilledCircle, size, color);
                if (first) m.LegendText = groups[gi];
                first = false;
            }
        }

        // Domain from the data, not including zero, with a little room for labels.
        AxisLimits? lim = null;
        if (pts.Count > 0)
        {
            double x0 = pts.Min(p => Tx(p.X)), x1 = pts.Max(p => Tx(p.X));
            double y0 = pts.Min(p => Ty(p.Y)), y1 = pts.Max(p => Ty(p.Y));
            double dx = x1 > x0 ? (x1 - x0) * 0.08 : Math.Max(Math.Abs(x0) * 0.1, 0.1);
            double dy = y1 > y0 ? (y1 - y0) * 0.1 : Math.Max(Math.Abs(y0) * 0.1, 0.1);
            lim = new AxisLimits(x0 - dx, x1 + dx, y0 - dy, y1 + dy * 1.6);
            plot.Axes.SetLimits(lim.Value);
        }
        plot.Axes.Bottom.TickGenerator = XLog ? LogTicks() : new ScottPlot.TickGenerators.NumericAutomatic();
        plot.Axes.Left.TickGenerator = YLog ? LogTicks() : new ScottPlot.TickGenerators.NumericAutomatic();

        plot.Axes.Bottom.Label.Text = XLabel;
        plot.Axes.Left.Label.Text = YLabel;
        plot.Axes.Bottom.Label.ForeColor = steel;
        plot.Axes.Left.Label.ForeColor = steel;
        if (groups.Count > 0)
        {
            plot.ShowLegend(Alignment.UpperRight);
            plot.Legend.BackgroundColor = Color.FromHex(ThemeColors.Slate).WithAlpha(0.8);
            plot.Legend.FontColor = Color.FromHex(ThemeColors.OffWhite);
            plot.Legend.OutlineColor = steel.WithAlpha(0.4);
        }
        else plot.HideLegend();
        if (lim is { } l) AddLabels(plot, pts, l, steel);
        Render();
    }

    /// Point names, placed by PointLabels (shared with the Mac): above, below, right or left of each point, never over
    /// another point or name, inside the plot; names with no room are left out (UAT IN-04). The hovered point's name
    /// always shows. Positions need the data area, so the plot is laid out at the current size first.
    void AddLabels(Plot plot, List<ScatterPoint> pts, AxisLimits lim, Color colour)
    {
        if (ActualWidth < 4 || ActualHeight < 4) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        plot.ScaleFactor = (float)dpi.DpiScaleX;
        plot.RenderInMemory((int)Math.Ceiling(ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
        var last = plot.RenderManager.LastRender;
        if (last.DataRect.Width <= 0) return;
        var data = last.DataRect; // unscaled units, the same as WPF's
        var typeface = new System.Windows.Media.Typeface(ScottPlot.Fonts.Default);
        var items = pts.Select(p =>
        {
            var text = new System.Windows.Media.FormattedText(p.Name, System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, typeface, LabelFontSize, System.Windows.Media.Brushes.White, dpi.PixelsPerDip);
            return new PointLabels.Item(p.Id,
                data.Left + (Tx(p.X) - lim.Left) / (lim.Right - lim.Left) * data.Width,
                data.Bottom - (Ty(p.Y) - lim.Bottom) / (lim.Top - lim.Bottom) * data.Height,
                (p.Id == _hovered ? 14 : 9) / 2.0, text.WidthIncludingTrailingWhitespace + 2, text.Height);
        }).ToList();
        foreach (var l in PointLabels.Place(items, (data.Left, data.Top, data.Right, data.Bottom), _hovered))
        {
            var name = pts.First(p => p.Id == l.Id).Name;
            // Back from screen to plot coordinates, centred there.
            var x = lim.Left + (l.X - data.Left) / data.Width * (lim.Right - lim.Left);
            var y = lim.Bottom + (data.Bottom - l.Y) / data.Height * (lim.Top - lim.Bottom);
            var label = plot.Add.Text(name, x, y);
            label.LabelFontSize = LabelFontSize;
            label.LabelFontColor = colour;
            label.LabelAlignment = Alignment.MiddleCenter;
        }
    }

    const float LabelFontSize = 9;

    /// Ticks for a log10 axis: 1, 2, 5 steps labelled in real units (Hz values read as 2k, 5k...).
    static ScottPlot.TickGenerators.NumericManual LogTicks()
    {
        var t = new ScottPlot.TickGenerators.NumericManual();
        for (var e = -3; e <= 7; e++)
            foreach (var m in new[] { 1, 2, 5 })
            {
                var v = m * Math.Pow(10, e);
                t.AddMajor(Math.Log10(v), v >= 1 ? Fmt.HzTick(v) : v.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture));
            }
        return t;
    }

    void Hover(System.Windows.Point mouse)
    {
        string? best = null;
        var bestDist = 20.0;
        if (_plot.RenderManager.LastRender is { } last && last.FigureRect.Width > 0 && ActualWidth > 0)
        {
            // DataRect is in ScottPlot's unscaled units (device pixels / ScaleFactor), FigureRect in device pixels.
            var scale = last.FigureRect.Width / _plot.ScaleFactor / ActualWidth; // data-rect units per WPF unit (≈ 1)
            var data = last.DataRect;
            var lim = last.AxisLimits;
            foreach (var p in Drawable)
            {
                var px = data.Left + (Tx(p.X) - lim.Left) / (lim.Right - lim.Left) * data.Width;
                var py = data.Bottom - (Ty(p.Y) - lim.Bottom) / (lim.Top - lim.Bottom) * data.Height;
                var d = Math.Sqrt(Math.Pow(px / scale - mouse.X, 2) + Math.Pow(py / scale - mouse.Y, 2));
                if (d < bestDist) { bestDist = d; best = p.Id; }
            }
        }
        SetHovered(best);
    }

    void SetHovered(string? id)
    {
        if (id == _hovered) return;
        _hovered = id;
        Cursor = id is null ? null : Cursors.Hand;
        Draw();
    }

    void Render()
    {
        if (ActualWidth < 4 || ActualHeight < 4) return;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            _plot.ScaleFactor = (float)dpi.DpiScaleX;
            var w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
            var h = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
            var bytes = _plot.GetImage(w, h).GetImageBytes(ImageFormat.Png, 100);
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
            System.Diagnostics.Debug.WriteLine("ScatterChart render failed: " + e.Message);
            _image.Source = null;
        }
    }
}
