using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using PickupLab.App.ViewModels;

namespace PickupLab.App;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    /// The sidebar's Help button opens its menu on a normal click, above the button.
    void HelpMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { ContextMenu: { } menu } button) return;
        menu.DataContext = DataContext;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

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
