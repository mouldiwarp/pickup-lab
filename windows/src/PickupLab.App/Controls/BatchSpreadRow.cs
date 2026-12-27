using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PickupLab.App.Themes;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Controls;

/// One reading of the batch's spread chart: a dot for each pickup, the tolerance shaded, the master in the middle and
/// the batch's average in gold (BatchSpreadRow in BatchViews.swift).
public sealed class BatchSpreadRow : Canvas
{
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(BatchSpread), typeof(BatchSpreadRow), new PropertyMetadata(null, (d, _) => ((BatchSpreadRow)d).Draw()));
    public BatchSpread? Row { get => (BatchSpread?)GetValue(RowProperty); set => SetValue(RowProperty, value); }

    public BatchSpreadRow()
    {
        ClipToBounds = true;
        SizeChanged += (_, _) => Draw();
    }

    void Draw()
    {
        Children.Clear();
        double w = ActualWidth, h = ActualHeight;
        if (Row is not { } row || w <= 10 || h <= 0) return;
        AutomationProperties.SetName(this, row.Description);
        double X(double p) => w / 2 + Math.Clamp(p / row.Extent, -1, 1) * (w / 2 - 5);
        void Block(double x, double width, string color, double radius = 0)
        {
            var r = new Rectangle { Width = width, Height = h, Fill = ThemeColors.Brush(color), RadiusX = radius, RadiusY = radius };
            SetLeft(r, x);
            Children.Add(r);
        }
        Block(0, w, "#148E8E8E", 3);
        Block(X(-1), X(1) - X(-1), "#2E6FBF73");
        Block(w / 2 - 0.5, 1, "#B28E8E8E");
        if (row.Mean is { } m) Block(X(m) - 1, 2, ThemeColors.Gold);
        var xs = row.Points.Select(p => X(p.Position)).ToList();
        var lanes = Lanes(xs);
        for (var i = 0; i < xs.Count; i++)
        {
            var dot = new Ellipse
            {
                Width = 8, Height = 8, Opacity = 0.85, ToolTip = row.Points[i].Tip,
                Fill = ThemeColors.Brush(row.Points[i].Failed ? ThemeColors.Error : ThemeColors.Ok),
            };
            SetLeft(dot, xs[i] - 4);
            SetTop(dot, h / 2 + lanes[i] * 5 - 4);
            Children.Add(dot);
        }
    }

    /// Moves dots that would overlap up or down, by up to two steps.
    static int[] Lanes(List<double> xs)
    {
        int[] order = [0, -1, 1, -2, 2], result = new int[xs.Count];
        var last = order.ToDictionary(l => l, _ => double.NegativeInfinity);
        foreach (var i in Enumerable.Range(0, xs.Count).OrderBy(i => xs[i]))
        {
            var free = order.Where(l => xs[i] - last[l] >= 9).ToList();
            var lane = free.Count > 0 ? free[0] : order.MinBy(l => last[l]);
            result[i] = lane;
            last[lane] = xs[i];
        }
        return result;
    }
}
