using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using PickupLab.App.Services;
using PickupLab.App.ViewModels;
using PickupLab.Core;

namespace PickupLab.App.Views;

/// Bulk Edit grid. The construction columns are added here (they come from the option lists), and the column
/// layout (order, visibility, width) is saved to ui-state.json like the Mac's @AppStorage("bulkEditColumns").
public partial class BulkEditView : UserControl
{
    static readonly DependencyPropertyDescriptor WidthDescriptor =
        DependencyPropertyDescriptor.FromProperty(DataGridColumn.WidthProperty, typeof(DataGridColumn));

    readonly List<DataGridColumn> _constructionColumns = [];
    readonly DispatcherTimer _saveTimer;
    bool _applying;
    bool _reselecting;
    BulkEditViewModel? _vm;

    public BulkEditView()
    {
        InitializeComponent();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveLayout(); };
        DataContextChanged += (_, e) => Attach(e.NewValue as BulkEditViewModel);
        Loaded += (_, _) => Attach(DataContext as BulkEditViewModel);
        Unloaded += (_, _) => Detach();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    // MARK: View model

    void Attach(BulkEditViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        Detach();
        _vm = vm;
        if (vm is null) return;
        vm.PropertyChanged += OnVmChanged;
        foreach (var c in Grid.Columns) WidthDescriptor.AddValueChanged(c, OnColumnWidthChanged);
        BuildConstructionColumns();
        RestoreSort();
        Reselect();
    }

    void Detach()
    {
        _saveTimer.Stop();
        if (_vm is null) return;
        _vm.PropertyChanged -= OnVmChanged;
        foreach (var c in Grid.Columns) WidthDescriptor.RemoveValueChanged(c, OnColumnWidthChanged);
        _vm = null;
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BulkEditViewModel.ConstructionFields):
                BuildConstructionColumns();
                break;
            case nameof(BulkEditViewModel.Rows):
                Dispatcher.InvokeAsync(() => { RestoreSort(); Reselect(); }, DispatcherPriority.Background);
                break;
        }
    }

    // MARK: Construction columns

    void BuildConstructionColumns()
    {
        if (_vm is null) return;
        _applying = true;
        foreach (var c in _constructionColumns)
        {
            WidthDescriptor.RemoveValueChanged(c, OnColumnWidthChanged);
            Grid.Columns.Remove(c);
        }
        _constructionColumns.Clear();
        foreach (var f in _vm.ConstructionFields)
        {
            var col = new DataGridTemplateColumn
            {
                Header = f.Label,
                SortMemberPath = "f." + f.Id,
                Width = new DataGridLength(120),
                MinWidth = 90,
                CellTemplate = MakeTemplate(CellXaml(f.Id)),
                CellEditingTemplate = MakeTemplate(f.IsList ? ListEditXaml(f.Id) : TextEditXaml(f.Id)),
            };
            _constructionColumns.Add(col);
            Grid.Columns.Add(col);
            WidthDescriptor.AddValueChanged(col, OnColumnWidthChanged);
        }
        _applying = false;
        ApplyLayout();
    }

    const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'";

    // Field ids are option-list ids (letters and digits), so they are safe in a binding path.
    static string CellXaml(string id) =>
        $"<DataTemplate {Ns}><TextBlock Text='{{Binding [{id}].Display}}' Opacity='{{Binding [{id}].DisplayOpacity}}' "
        + $"ToolTip='{{Binding [{id}].ToolTip}}' VerticalAlignment='Center' TextTrimming='CharacterEllipsis' /></DataTemplate>";

    static string ListEditXaml(string id) =>
        $"<DataTemplate {Ns}><ComboBox ItemsSource='{{Binding [{id}].Choices, Mode=OneTime}}' DisplayMemberPath='Label' "
        + $"SelectedValuePath='Value' SelectedValue='{{Binding [{id}].Value, UpdateSourceTrigger=PropertyChanged}}' "
        + $"ToolTip='{{Binding [{id}].ToolTip}}' /></DataTemplate>";

    static string TextEditXaml(string id) =>
        $"<DataTemplate {Ns}><TextBox Text='{{Binding [{id}].Value, UpdateSourceTrigger=PropertyChanged}}' "
        + $"ToolTip='{{Binding [{id}].ToolTip}}' /></DataTemplate>";

    static DataTemplate MakeTemplate(string xaml) => (DataTemplate)XamlReader.Parse(xaml);

    static string Id(DataGridColumn c) => c.SortMemberPath;

    // MARK: Column layout

    void ApplyLayout()
    {
        var saved = (_vm?.App.Ui.BulkEditColumns ?? []).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        _applying = true;
        try
        {
            var cols = Grid.Columns.ToList();
            foreach (var c in cols)
            {
                if (!saved.TryGetValue(Id(c), out var s)) continue;
                c.Visibility = s.Visible || Id(c) == "name" ? Visibility.Visible : Visibility.Collapsed;
                if (s.Width is { } w && w > 20) c.Width = new DataGridLength(w);
            }
            // Name first (it's frozen), then the saved order; new columns keep their place at the end.
            var ordered = cols
                .Select((c, i) => (c, key: Id(c) == "name" ? -1 : saved.TryGetValue(Id(c), out var s) ? s.Order : 10_000 + i))
                .OrderBy(x => x.key).Select(x => x.c).ToList();
            for (var i = 0; i < ordered.Count; i++) ordered[i].DisplayIndex = i;
        }
        finally { _applying = false; }
        UpdateColumnsLabel();
    }

    void SaveLayout()
    {
        if (_vm is null || _applying) return;
        var current = Grid.Columns.Select(c => new BulkEditColumnState
        {
            Id = Id(c),
            Visible = c.Visibility == Visibility.Visible,
            Width = c.Width.IsAbsolute ? c.Width.Value : c.ActualWidth > 0 ? c.ActualWidth : null,
            Order = c.DisplayIndex,
        }).ToList();
        // Keep saved columns that aren't in the grid right now (construction columns are added once the
        // dropdown lists have loaded). Dropping them here lost their place, so the order was only
        // sometimes kept (UAT BE-02).
        var ids = current.Select(c => c.Id).ToHashSet();
        current.AddRange((_vm.App.Ui.BulkEditColumns ?? []).Where(s => !ids.Contains(s.Id)));
        _vm.App.Ui.BulkEditColumns = current;
        _vm.App.Ui.Save();
    }

    void OnColumnWidthChanged(object? sender, EventArgs e)
    {
        if (_applying) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    void OnColumnReordered(object? sender, DataGridColumnEventArgs e)
    {
        // Name stays first.
        var name = Grid.Columns.FirstOrDefault(c => Id(c) == "name");
        if (name is not null && name.DisplayIndex != 0)
        {
            _applying = true;
            name.DisplayIndex = 0;
            _applying = false;
        }
        SaveLayout();
    }

    void SetVisible(DataGridColumn c, bool visible)
    {
        if (Id(c) == "name") return;
        c.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SaveLayout();
        UpdateColumnsLabel();
    }

    void UpdateColumnsLabel()
    {
        var hidden = Grid.Columns.Count(c => c.Visibility != Visibility.Visible);
        ColumnsLabel.Text = hidden == 0 ? "Columns" : $"Columns ({hidden} hidden)";
    }

    // MARK: Columns menu (button and column headings)

    ContextMenu BuildColumnsMenu()
    {
        var menu = new ContextMenu();
        var byId = Grid.Columns.GroupBy(Id).ToDictionary(g => g.Key, g => g.First());
        void Section(string title, IEnumerable<(string Id, string Label)> items)
        {
            menu.Items.Add(new MenuItem { Header = title, IsEnabled = false, FontWeight = FontWeights.SemiBold });
            foreach (var (id, label) in items)
            {
                if (!byId.TryGetValue(id, out var col)) continue;
                var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = col.Visibility == Visibility.Visible, StaysOpenOnClick = true };
                item.Click += (_, _) => SetVisible(col, item.IsChecked);
                menu.Items.Add(item);
            }
        }
        Section("Details", BulkEditViewModel.DetailColumns.Select(f => (f.Id, f.Label)));
        Section("Construction", (_vm?.ConstructionFields ?? []).Select(f => ("f." + f.Id, f.Label)));
        menu.Items.Add(new Separator());
        var all = new MenuItem { Header = "Show All Columns", IsEnabled = Grid.Columns.Any(c => c.Visibility != Visibility.Visible) };
        all.Click += (_, _) =>
        {
            foreach (var c in Grid.Columns) c.Visibility = Visibility.Visible;
            SaveLayout();
            UpdateColumnsLabel();
        };
        menu.Items.Add(all);
        return menu;
    }

    void OnColumnsClick(object sender, RoutedEventArgs e)
    {
        var menu = BuildColumnsMenu();
        menu.PlacementTarget = ColumnsButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    // MARK: Hide / archive

    ContextMenu BuildMoveMenu()
    {
        var menu = new ContextMenu();
        if (_vm is not { } vm) return menu;
        var ids = vm.SelectedIds.ToList();
        var n = ids.Count == 1 ? "" : $" {ids.Count} Pickups";
        void Add(string header, PickupStatus status)
        {
            var item = new MenuItem { Header = header, IsEnabled = ids.Count > 0 };
            item.Click += async (_, _) => { CommitEdits(); await vm.Move(ids, status); };
            menu.Items.Add(item);
        }
        Add($"Hide{n} from Library", PickupStatus.Hidden);
        Add($"Archive{n}", PickupStatus.Archived);
        if (vm.IncludeHidden) Add("Back to Library", PickupStatus.Active);
        return menu;
    }

    void OnMoveClick(object sender, RoutedEventArgs e)
    {
        var menu = BuildMoveMenu();
        menu.PlacementTarget = MoveButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    void OnGridRightClick(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<DataGridColumnHeader>(e.OriginalSource as DependencyObject) is null)
        {
            // On a row: select it if it isn't already, then offer hide / archive for the selection.
            if (FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject) is not { } row) return;
            if (!row.IsSelected) { Grid.SelectedItems.Clear(); row.IsSelected = true; }
            var rowMenu = BuildMoveMenu();
            rowMenu.PlacementTarget = Grid;
            rowMenu.Placement = PlacementMode.MousePoint;
            rowMenu.IsOpen = true;
            e.Handled = true;
            return;
        }
        var menu = BuildColumnsMenu();
        menu.PlacementTarget = Grid;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
        e.Handled = true;
    }

    // MARK: Sorting

    void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        CommitEdits();
        GridSorting.Apply<BulkRowViewModel>(Grid, e, Value);
        if (_vm is not null && e.Column.SortDirection is { } dir)
        {
            _vm.SortKey = Id(e.Column);
            _vm.SortAscending = dir == ListSortDirection.Ascending;
        }
    }

    void RestoreSort()
    {
        if (_vm?.SortKey is not { } key) return;
        foreach (var c in Grid.Columns)
            c.SortDirection = Id(c) == key ? (_vm.SortAscending ? ListSortDirection.Ascending : ListSortDirection.Descending) : null;
        GridSorting.Reapply<BulkRowViewModel>(Grid, Value);
    }

    /// Sorts by the saved values ("Rows re-sort when you save"). Measured columns use the bench capture, as the cells do.
    static SortValue Value(BulkRowViewModel r, string key)
    {
        if (key.StartsWith("m.", StringComparison.Ordinal) && MetricKeys.FromId(key[2..]) is { } k)
        {
            var m = (r.View.Bench ?? r.View.Primary).Metrics;
            return SortValue.Of(m[k] ?? (k == MetricKey.Resistance20C ? m.Resistance : null));
        }
        return r.View.SortValueFor(key);
    }

    // MARK: Selection

    void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || _reselecting) return;
        _vm.SelectedIds.Clear();
        foreach (var r in Grid.SelectedItems.OfType<BulkRowViewModel>()) _vm.SelectedIds.Add(r.Id);
        _vm.SelectedCount = _vm.SelectedIds.Count;
    }

    /// Keeps the selection when the rows are rebuilt (after a save, filter or library change).
    void Reselect()
    {
        if (_vm is null) return;
        _reselecting = true;
        try
        {
            Grid.SelectedItems.Clear();
            foreach (var r in _vm.Rows.Where(r => _vm.SelectedIds.Contains(r.Id))) Grid.SelectedItems.Add(r);
        }
        finally { _reselecting = false; }
        var shown = _vm.Rows.Where(r => _vm.SelectedIds.Contains(r.Id)).Select(r => r.Id).ToHashSet();
        _vm.SelectedIds.IntersectWith(shown);
        _vm.SelectedCount = _vm.SelectedIds.Count;
    }

    // MARK: Editing

    /// Opens a dropdown, or focuses the text box, as soon as a cell goes into edit mode.
    void OnPreparingCellForEdit(object? sender, DataGridPreparingCellForEditEventArgs e)
    {
        var el = e.EditingElement;
        Dispatcher.InvokeAsync(() => FocusEditor(el), DispatcherPriority.Input);
    }

    static void FocusEditor(FrameworkElement el)
    {
        if ((el as ComboBox ?? FindChild<ComboBox>(el)) is { } combo)
        {
            combo.Focus();
            // Open once the list has its items, or it can drop down empty.
            combo.Dispatcher.InvokeAsync(() => combo.IsDropDownOpen = true, DispatcherPriority.Loaded);
        }
        else if ((el as TextBox ?? FindChild<TextBox>(el)) is { } box)
        {
            box.Focus();
            box.SelectAll();
        }
    }

    void CommitEdits()
    {
        Grid.CommitEdit(DataGridEditingUnit.Cell, true);
        Grid.CommitEdit(DataGridEditingUnit.Row, true);
    }

    void OnCommitEdits(object sender, RoutedEventArgs e) => CommitEdits();

    void OnCancelEdits(object sender, RoutedEventArgs e)
    {
        Grid.CancelEdit(DataGridEditingUnit.Cell);
        Grid.CancelEdit(DataGridEditingUnit.Row);
    }

    // Ctrl+S saves (Mac: ⌘S).
    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.S || Keyboard.Modifiers != ModifierKeys.Control || _vm is null) return;
        CommitEdits();
        if (_vm.SaveCommand.CanExecute(null)) _vm.SaveCommand.Execute(null);
        e.Handled = true;
    }

    // MARK: Helpers

    static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    static T? FindChild<T>(DependencyObject? d) where T : DependencyObject
    {
        if (d is null) return null;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } found) return found;
        }
        return null;
    }
}
