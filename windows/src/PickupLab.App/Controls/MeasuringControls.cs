using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PickupLab.App.Themes;

namespace PickupLab.App.Controls;

/// Minutes and seconds since a measurement started; empty when none is running.
public sealed class ElapsedTime : TextBlock
{
    public static readonly DependencyProperty SinceProperty = DependencyProperty.Register(
        nameof(Since), typeof(DateTime?), typeof(ElapsedTime), new PropertyMetadata(null, (d, _) => ((ElapsedTime)d).Update()));
    public DateTime? Since { get => (DateTime?)GetValue(SinceProperty); set => SetValue(SinceProperty, value); }

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public ElapsedTime()
    {
        SetResourceReference(FontFamilyProperty, "MonoFont");
        _timer.Tick += (_, _) => Update();
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => _timer.Stop();
    }

    void Update()
    {
        if (Since is not { } since) { Text = ""; _timer.Stop(); return; }
        var s = Math.Max(0, (int)(DateTime.Now - since).TotalSeconds);
        Text = $"{s / 60}:{s % 60:00}";
        if (IsLoaded) _timer.Start();
    }
}

/// Where a value sits within its tolerance: middle = the reference, ends = the limits (ToleranceBar on the Mac).
public sealed class ToleranceBar : FrameworkElement
{
    static DependencyProperty Prop(string name, Type type) => DependencyProperty.Register(name, type, typeof(ToleranceBar),
        new FrameworkPropertyMetadata(type == typeof(bool) ? false : null, FrameworkPropertyMetadataOptions.AffectsRender));
    /// −1 to 1 is within tolerance; null draws no marker.
    public static readonly DependencyProperty PositionProperty = Prop(nameof(Position), typeof(double?));
    public static readonly DependencyProperty FailedProperty = Prop(nameof(Failed), typeof(bool));
    public double? Position { get => (double?)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public bool Failed { get => (bool)GetValue(FailedProperty); set => SetValue(FailedProperty, value); }

    public ToleranceBar() => ToolTip = Tips.BatchPosition;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, y = ActualHeight / 2, mid = w / 2;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawRoundedRectangle(ThemeColors.Brush("#408E8E8E"), null, new Rect(0, y - 2, w, 4), 2, 2);
        dc.DrawRectangle(ThemeColors.Brush("#998E8E8E"), null, new Rect(mid - 0.5, 0, 1, ActualHeight));
        if (Position is { } p)
            dc.DrawEllipse(ThemeColors.Brush(Failed ? ThemeColors.Error : ThemeColors.Ok), null, new Point(mid + Math.Clamp(p, -1, 1) * (mid - 5), y), 4.5, 4.5);
    }
}
