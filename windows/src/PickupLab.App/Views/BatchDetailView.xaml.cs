using System.Windows;
using System.Windows.Controls;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Views;

public partial class BatchDetailView : UserControl
{
    public BatchDetailView() => InitializeComponent();

    /// Only pickups still in the library have a menu, and its words follow the Compare and Report choices.
    void Row_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BatchLine { CanOpen: true } line) line.RefreshLabels();
        else e.Handled = true;
    }
}
