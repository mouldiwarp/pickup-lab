using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PickupLab.Core;

namespace PickupLab.App.Controls;

/// Tone capacitor in µF, as guitar builders talk about it: type a value or pick a common one from the list.
/// The value is kept in nF (LoadParams.ToneCapNf); only the display is µF. 0 = no tone circuit.
/// Port of ToneCapField in Theme.swift. Bind ValueNf two-way.
public sealed class ToneCapField : StackPanel
{
    public static readonly DependencyProperty ValueNfProperty = DependencyProperty.Register(
        nameof(ValueNf), typeof(double), typeof(ToneCapField),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ToneCapField)d).Sync()));

    public double ValueNf { get => (double)GetValue(ValueNfProperty); set => SetValue(ValueNfProperty, value); }

    readonly ComboBox _box = new() { IsEditable = true, Width = 96, IsTextSearchEnabled = false };
    readonly TextBlock _zero = new() { Text = "none", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
    bool _syncing;

    public ToneCapField()
    {
        Orientation = Orientation.Horizontal;
        _box.SetResourceReference(Control.FontFamilyProperty, "MonoFont");
        _box.ToolTip = Tips.LoadSimToneCapCommon;
        foreach (var nf in LoadParams.CommonToneCapsNf) _box.Items.Add(Uf(nf));
        _box.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _box.SelectedIndex >= 0)
            {
                var nf = LoadParams.CommonToneCapsNf[_box.SelectedIndex];
                Dispatcher.InvokeAsync(() => Set(nf));
            }
        };
        _box.LostKeyboardFocus += (_, _) => Commit(_box.Text);
        _box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(_box.Text); e.Handled = true; } };
        var unit = new TextBlock { Text = "µF", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        unit.SetResourceReference(TextBlock.ForegroundProperty, "SteelBrush");
        _zero.SetResourceReference(TextBlock.ForegroundProperty, "SteelBrush");
        Children.Add(_box);
        Children.Add(unit);
        Children.Add(_zero);
        Sync();
    }

    void Commit(string text)
    {
        text = text.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var uf)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out uf))
            Set(uf * 1000);
        else Sync(); // not a number: put the current value back
    }

    void Set(double nf)
    {
        nf = Math.Clamp(nf, 0, LoadParams.MaxToneCapNf);
        if (nf != ValueNf) SetCurrentValue(ValueNfProperty, nf);
        GetBindingExpression(ValueNfProperty)?.UpdateSource();
        Sync();
    }

    static string Uf(double nf) => (nf / 1000).ToString("0.####", CultureInfo.CurrentCulture);

    void Sync()
    {
        _syncing = true;
        var i = LoadParams.CommonToneCapsNf.ToList().FindIndex(v => Math.Abs(v - ValueNf) < 1e-6);
        _box.SelectedIndex = i;
        _box.Text = Uf(ValueNf);
        _zero.Visibility = ValueNf == 0 ? Visibility.Visible : Visibility.Collapsed;
        _syncing = false;
    }
}
