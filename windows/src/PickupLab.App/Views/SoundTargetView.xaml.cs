using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PickupLab.App.ViewModels;
using PickupLab.Core;

namespace PickupLab.App.Views;

public partial class SoundTargetView : UserControl
{
    public SoundTargetView()
    {
        InitializeComponent();
        Radar.AxisDragged += OnAxisDragged;
    }

    SoundTargetViewModel? Vm => DataContext as SoundTargetViewModel;

    void OnAxisDragged(DnaAxis axis, double value) => Vm?.SetAxis(axis, value);

    void Row_MouseEnter(object sender, MouseEventArgs e) => Vm?.Hover((sender as FrameworkElement)?.DataContext as TargetRow);

    void Row_MouseLeave(object sender, MouseEventArgs e) => Vm?.Hover(null);
}
