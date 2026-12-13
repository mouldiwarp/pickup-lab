using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace PickupLab.App.Controls;

/// A number you can type into (Tab or Enter to apply) with up / down buttons alongside, clamped to
/// Minimum..Maximum. Port of NumberField in Theme.swift. Bind Value two-way.
public sealed class NumberField : StackPanel
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(NumberField),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((NumberField)d).Sync()));
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(NumberField), new PropertyMetadata(0.0));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(NumberField), new PropertyMetadata(double.MaxValue));
    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
        nameof(Step), typeof(double), typeof(NumberField), new PropertyMetadata(1.0));
    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(NumberField), new PropertyMetadata("", (d, e) => ((NumberField)d)._unit.Text = e.NewValue as string ?? ""));
    /// Shown next to the field when the value is 0, e.g. "none".
    public static readonly DependencyProperty ZeroNoteProperty = DependencyProperty.Register(
        nameof(ZeroNote), typeof(string), typeof(NumberField), new PropertyMetadata(null, (d, _) => ((NumberField)d).Sync()));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Step { get => (double)GetValue(StepProperty); set => SetValue(StepProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public string? ZeroNote { get => (string?)GetValue(ZeroNoteProperty); set => SetValue(ZeroNoteProperty, value); }

    readonly TextBox _box = new() { Width = 72, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBlock _unit = new() { Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _zero = new() { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };

    public NumberField()
    {
        Orientation = Orientation.Horizontal;
        _box.SetResourceReference(Control.FontFamilyProperty, "MonoFont");
        _unit.SetResourceReference(TextBlock.ForegroundProperty, "SteelBrush");
        _zero.SetResourceReference(TextBlock.ForegroundProperty, "SteelBrush");
        _box.LostKeyboardFocus += (_, _) => Commit();
        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Up) { Nudge(1); e.Handled = true; }
            else if (e.Key == Key.Down) { Nudge(-1); e.Handled = true; }
        };
        var down = new RepeatButton { Content = "−", Width = 24, Padding = new Thickness(0), ToolTip = "Decrease" };
        var up = new RepeatButton { Content = "+", Width = 24, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0), ToolTip = "Increase" };
        down.Click += (_, _) => Nudge(-1);
        up.Click += (_, _) => Nudge(1);
        Children.Add(_box);
        Children.Add(_unit);
        Children.Add(down);
        Children.Add(up);
        Children.Add(_zero);
        Sync();
    }

    void Nudge(int dir)
    {
        Commit();
        Set(Value + dir * Step);
    }

    void Commit()
    {
        var text = _box.Text.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var v)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            Set(v);
        else Sync(); // not a number: put the current value back
    }

    void Set(double v)
    {
        v = Math.Min(Math.Max(v, Minimum), Maximum);
        if (v != Value) SetCurrentValue(ValueProperty, v);
        Sync();
        GetBindingExpression(ValueProperty)?.UpdateSource();
    }

    void Sync()
    {
        _box.Text = Math.Round(Value, 2).ToString("0.##", CultureInfo.CurrentCulture);
        _zero.Text = ZeroNote ?? "";
        _zero.Visibility = ZeroNote is { Length: > 0 } && Value == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
