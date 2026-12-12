using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PickupLab.App.Converters;

/// true → Visible. ConverterParameter="Invert" flips it.
public sealed class BoolToVisibility : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var b = value is true;
        if (parameter as string == "Invert") b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is Visibility.Visible) ^ (parameter as string == "Invert");
}

/// Non-null and non-empty string → Visible. ConverterParameter="Invert" flips it.
public sealed class NullToVisibility : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var has = value is not null && (value is not string s || s.Length > 0);
        if (parameter as string == "Invert") has = !has;
        return has ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InverseBool : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// 0.3 → "30%".
public sealed class Percent : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d ? $"{Math.Round(d * 100)}%" : "";
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// Sidebar status dot: AppViewModel.StatusState → colour (same as the Mac status panel).
public sealed class StatusBrush : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value as string) switch
    {
        "syncing" => Themes.ThemeColors.Brush(Themes.ThemeColors.Gold),
        "ok" => Themes.ThemeColors.Brush(Themes.ThemeColors.Ok),
        "offline" => Themes.ThemeColors.Brush(Themes.ThemeColors.Warn),
        "error" => Themes.ThemeColors.Brush(Themes.ThemeColors.Error),
        _ => Themes.ThemeColors.Brush(Themes.ThemeColors.Steel),
    };
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// Integrity chip kind ("good" / "warn" / other) → colour.
public sealed class ChipBrush : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value as string) switch
    {
        "good" => Themes.ThemeColors.Brush(Themes.ThemeColors.Ok),
        "warn" => Themes.ThemeColors.Brush(Themes.ThemeColors.Warn),
        _ => Themes.ThemeColors.Brush(Themes.ThemeColors.Steel),
    };
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
