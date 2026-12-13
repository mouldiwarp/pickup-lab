using System.Collections;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using PickupLab.App.Services;

namespace PickupLab.App.Views;

/// Column-header sorting for DataGrids that matches the Mac tables: numbers by value, text in Explorer order,
/// blanks at the bottom whichever way you sort.
static class GridSorting
{
    public static void Apply<T>(DataGrid grid, DataGridSortingEventArgs e, Func<T, string, SortValue> value)
    {
        e.Handled = true;
        var column = e.Column;
        var key = column.SortMemberPath;
        if (string.IsNullOrEmpty(key)) return;
        var dir = column.SortDirection == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        foreach (var c in grid.Columns) if (!ReferenceEquals(c, column)) c.SortDirection = null;
        column.SortDirection = dir;
        if (CollectionViewSource.GetDefaultView(grid.ItemsSource) is ListCollectionView view)
            view.CustomSort = new Comparer<T>(key, dir == ListSortDirection.Ascending, value);
    }

    /// Re-applies the column that is currently sorted (after the items were replaced).
    public static void Reapply<T>(DataGrid grid, Func<T, string, SortValue> value)
    {
        var column = grid.Columns.FirstOrDefault(c => c.SortDirection is not null);
        if (column is null || string.IsNullOrEmpty(column.SortMemberPath)) return;
        if (CollectionViewSource.GetDefaultView(grid.ItemsSource) is ListCollectionView view)
            view.CustomSort = new Comparer<T>(column.SortMemberPath, column.SortDirection == ListSortDirection.Ascending, value);
    }

    sealed class Comparer<T>(string key, bool ascending, Func<T, string, SortValue> value) : IComparer
    {
        public int Compare(object? x, object? y)
        {
            if (x is not T a || y is not T b) return 0;
            var va = value(a, key);
            var vb = value(b, key);
            if (va.IsBlank != vb.IsBlank) return va.IsBlank ? 1 : -1;
            var r = va.CompareTo(vb);
            return ascending ? r : -r;
        }
    }
}
