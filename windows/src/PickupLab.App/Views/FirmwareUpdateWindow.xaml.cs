using System.ComponentModel;
using System.Windows;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Views;

public partial class FirmwareUpdateWindow : Window
{
    public FirmwareUpdateWindow() => InitializeComponent();

    /// Stays open while the Tonefinder is being updated; the main window can't be closed behind it.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is FirmwareUpdateViewModel vm)
        {
            if (vm.Updating) e.Cancel = true;
            else vm.Closed();
        }
        base.OnClosing(e);
    }
}
