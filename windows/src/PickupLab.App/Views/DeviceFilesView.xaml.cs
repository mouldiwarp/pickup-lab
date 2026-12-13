using System.Windows.Controls;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Views;

public partial class DeviceFilesView : UserControl
{
    public DeviceFilesView()
    {
        InitializeComponent();
        // A fresh listing drops the old selection.
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is DeviceFilesViewModel old) old.PropertyChanged -= OnVmChanged;
            if (e.NewValue is DeviceFilesViewModel vm) vm.PropertyChanged += OnVmChanged;
            Sync();
        };
        Unloaded += (_, _) => { if (Vm is { } vm) vm.PropertyChanged -= OnVmChanged; };
    }

    // Keep the chosen sort when the listing is refreshed.
    void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DeviceFilesViewModel.Rows))
            Dispatcher.InvokeAsync(() => GridSorting.Reapply<DeviceFileRow>(Grid, Value));
    }

    DeviceFilesViewModel? Vm => DataContext as DeviceFilesViewModel;

    void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => Sync();

    void Sync()
    {
        if (Vm is not { } vm) return;
        vm.Selected.Clear();
        foreach (var r in Grid.SelectedItems.OfType<DeviceFileRow>()) vm.Selected.Add(r);
        vm.SelectionChanged();
    }

    // Names sort in Explorer order; blanks (no record) go last either way.
    void OnSorting(object sender, DataGridSortingEventArgs e) => GridSorting.Apply<DeviceFileRow>(Grid, e, Value);

    static Services.SortValue Value(DeviceFileRow r, string key) => key switch
        {
            "Size" => Services.SortValue.Of(r.Size),
            "BackedUp" => Services.SortValue.Of(r.BackedUp ? 1 : 0),
            "Record" => Services.SortValue.Of(r.View?.Name),
            _ => Services.SortValue.Of(r.Name),
        };
}
