using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using PickupLab.App.ViewModels;

namespace PickupLab.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        FitToWorkArea();
    }

    /// The 1280 × 820 design size doesn't fit small screens or large display scaling (at 1920 × 1080 and 150 % the
    /// title bar was off the top of the screen). Shrink the window, and its minimum size, to the work area;
    /// CenterScreen then keeps it all on screen.
    void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        if (area.Width <= 0 || area.Height <= 0) return;
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
    }

    /// The sidebar's Help button opens its menu on a normal click, above the button.
    /// Clicking Library or Batch Measurement while it's already selected goes back to its first page: the selection
    /// doesn't change then, so the click is caught here.
    void Sidebar_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var d = e.OriginalSource as DependencyObject;
        while (d is not null and not System.Windows.Controls.ListBoxItem)
            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        if (DataContext is AppViewModel vm && (d as FrameworkElement)?.DataContext is SidebarItem { Section: { } s } && s == vm.Section)
        {
            if (s == AppSection.Library) vm.ShowLibrary();
            else if (s == AppSection.BatchMeasurement) vm.ShowBatches();
        }
    }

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
        else if (DataContext is AppViewModel { ClosingWarning: { } warning } app &&
            MessageBox.Show(this, warning, app.Updating ? "The Tonefinder is being updated" : "The Tonefinder is still measuring", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            e.Cancel = true;
        base.OnClosing(e);
    }
}
