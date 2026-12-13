using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Views;

/// Reordering values: drag a row by its grip (the Mac's List.onMove), or Alt+Up / Alt+Down on a focused row.
public partial class DropdownsView : UserControl
{
    const string RowFormat = "PickupLab.OptionItemRow";
    Point _dragStart;
    OptionItemRow? _dragRow;

    public DropdownsView() => InitializeComponent();

    DropdownsViewModel? Vm => DataContext as DropdownsViewModel;

    void Grip_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        _dragRow = (sender as FrameworkElement)?.DataContext as OptionItemRow;
    }

    void Grip_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragRow is null || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - _dragStart;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var row = _dragRow;
        _dragRow = null;
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(RowFormat, row), DragDropEffects.Move);
    }

    void Items_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(RowFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    void Items_Drop(object sender, DragEventArgs e)
    {
        if (Vm is not { } vm || e.Data.GetData(RowFormat) is not OptionItemRow row) return;
        // Dropped on a row: take its place. Dropped below the last row: go to the end.
        var target = ContainerAt(e.OriginalSource as DependencyObject)?.DataContext as OptionItemRow;
        var to = target is null ? vm.Items.Count - 1 : vm.Items.IndexOf(target);
        vm.Move(row, to);
        ItemsList.SelectedItem = row;
        e.Handled = true;
    }

    void Items_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || e.Key != Key.System || Keyboard.Modifiers != ModifierKeys.Alt) return;
        if (e.SystemKey is not (Key.Up or Key.Down)) return;
        if ((Keyboard.FocusedElement as FrameworkElement)?.DataContext is not OptionItemRow row) return;
        var i = vm.Items.IndexOf(row);
        vm.Move(row, e.SystemKey == Key.Up ? i - 1 : i + 1);
        e.Handled = true; // the focused box stays focused: Items.Move keeps its container
    }

    static ListBoxItem? ContainerAt(DependencyObject? d)
    {
        while (d is not null and not ListBoxItem) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as ListBoxItem;
    }
}
