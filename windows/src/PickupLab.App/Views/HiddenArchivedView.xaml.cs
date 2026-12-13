using System.Windows.Controls;
using System.Windows.Input;
using PickupLab.App.Services;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Views;

public partial class HiddenArchivedView : UserControl
{
    public HiddenArchivedView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is HiddenArchivedViewModel old) old.PropertyChanged -= OnVmChanged;
            if (e.NewValue is HiddenArchivedViewModel vm) vm.PropertyChanged += OnVmChanged;
            Sync();
        };
        Unloaded += (_, _) => { if (Vm is { } vm) vm.PropertyChanged -= OnVmChanged; };
    }

    HiddenArchivedViewModel? Vm => DataContext as HiddenArchivedViewModel;

    void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HiddenArchivedViewModel.Rows))
            Dispatcher.InvokeAsync(() => { GridSorting.Reapply<HiddenRowViewModel>(Grid, Value); Sync(); });
    }

    void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => Sync();

    void Sync()
    {
        if (Vm is not { } vm) return;
        vm.Selected.Clear();
        foreach (var r in Grid.SelectedItems.OfType<HiddenRowViewModel>()) vm.Selected.Add(r);
        vm.SelectionChanged();
    }

    // Double-click opens the pickup (Mac: the table's primary action).
    void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGridRow { Item: HiddenRowViewModel row }) row.OpenCommand.Execute(null);
    }

    void OnSorting(object sender, DataGridSortingEventArgs e) => GridSorting.Apply<HiddenRowViewModel>(Grid, e, Value);

    static SortValue Value(HiddenRowViewModel r, string key) => r.View.SortValueFor(key);
}
