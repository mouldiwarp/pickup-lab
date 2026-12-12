using System.ComponentModel;
using System.Windows;
using PickupLab.App.ViewModels;

namespace PickupLab.App;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    /// Closing with unsaved pickup edits asks first, as leaving the page does.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is AppViewModel { CurrentPage: PickupDetailViewModel { IsDirty: true } d } &&
            MessageBox.Show(this, $"Discard your unsaved changes to {d.Name}?", "Unsaved changes",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            e.Cancel = true;
        base.OnClosing(e);
    }
}
