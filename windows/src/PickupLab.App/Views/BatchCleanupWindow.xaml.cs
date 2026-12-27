using System.ComponentModel;
using System.Windows;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Views;

public partial class BatchCleanupWindow : Window
{
    public BatchCleanupWindow()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
    }

    /// It stays open while files are being deleted, so the result is always seen.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is BatchCleanupViewModel { Working: true }) e.Cancel = true;
        base.OnClosing(e);
    }
}
