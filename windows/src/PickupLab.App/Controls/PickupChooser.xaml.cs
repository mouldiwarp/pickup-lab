using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using PickupLab.App.Themes;
using PickupLab.App.ViewModels;
using PickupLab.Core;

namespace PickupLab.App.Controls;

/// A group's heading in the chooser.
public sealed partial class ChooserGroup(PickupGroup g, bool open, bool searching) : ObservableObject
{
    public PickupGroup Group { get; } = g;
    public bool IsOpen { get; } = open;
    /// A search opens every group.
    public bool CanFold { get; } = !searching;
    public string Title => Group.Title;
    public bool IsBatch => Group.Kind == PickupGroupKind.Batch;
    public string Day { get; } = g.StartedAt is { } d ? Fmt.Day(d) : "";
    public string Arrow => IsOpen ? "\uE70D" : "\uE76C";
    public string Count { get; } = (searching ? g.Rows.Count : g.PickupCount).ToString();
    public string Spoken => $"{Title}, {(IsOpen ? "open" : "closed")}";
    [ObservableProperty] private string _chosen = "";
}

/// "One report for each pickup…" under a batch, in Reports.
public sealed record ChooserReport(string BatchId);

public sealed partial class ChooserPickup(PickupGroup.Row row, bool multi) : ObservableObject
{
    readonly (string Label, string Glyph, string Color)? _verdict = row.Verdict is { } v ? VerdictStyle.Of(v) : null;

    public string Id => row.Id;
    public string Name => row.View.Name;
    public bool InGuitarOnly => row.View.HasInGuitar && !row.View.HasBench;
    public Thickness Indent => new(row.Role == BatchRole.Earlier ? 32 : 16, 0, 0, 0);
    public string RoleText => row.Role switch { BatchRole.Master => "Master", BatchRole.Earlier => "Earlier measurement", _ => "" };
    public Brush NameColor => ThemeColors.Brush(row.Role == BatchRole.Earlier ? ThemeColors.Steel : ThemeColors.OffWhite);
    public string VerdictGlyph => _verdict?.Glyph ?? "";
    public Brush VerdictColor => ThemeColors.Brush(_verdict?.Color ?? ThemeColors.Steel);
    public string Spoken => string.Join(", ", new[] { Name, RoleText, _verdict?.Label ?? "", On ? "chosen" : "" }.Where(s => s.Length > 0));

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Tick)), NotifyPropertyChangedFor(nameof(TickColor)), NotifyPropertyChangedFor(nameof(Spoken))]
    private bool _on;
    [ObservableProperty] private bool _enabled = true;
    /// Several pickups: a box to tick. One pickup: a tick beside the current choice.
    public string Tick => multi ? On ? "\uE73A" : "\uE739" : On ? "\uE73E" : "";
    public Brush TickColor => ThemeColors.Brush(On ? ThemeColors.Gold : ThemeColors.Steel);
}

/// Chooses pickups, the same way on every page: a button that opens a search box over groups that fold (the user's own
/// pickups, each batch, the samples). C# counterpart of PickupChooser.swift.
/// One pickup: bind `SelectedId`; the panel closes on a choice. Several: bind `SelectedIds` and `ToggleCommand` and set
/// `Limit`; the panel stays open with a tick beside each one chosen.
public partial class PickupChooser : UserControl
{
    static DependencyProperty Prop(string name, Type type, object? initial = null, bool twoWay = false) => DependencyProperty.Register(name, type,
        typeof(PickupChooser), new FrameworkPropertyMetadata(initial, twoWay ? FrameworkPropertyMetadataOptions.BindsTwoWayByDefault : 0,
            (d, e) => ((PickupChooser)d).OnInput(e)));

    public static readonly DependencyProperty LibraryProperty = Prop(nameof(Library), typeof(Library));
    public static readonly DependencyProperty SelectedIdProperty = Prop(nameof(SelectedId), typeof(string), twoWay: true);
    public static readonly DependencyProperty SelectedIdsProperty = Prop(nameof(SelectedIds), typeof(IReadOnlyCollection<string>));
    public static readonly DependencyProperty LimitProperty = Prop(nameof(Limit), typeof(int), 0);
    public static readonly DependencyProperty ToggleCommandProperty = Prop(nameof(ToggleCommand), typeof(ICommand));
    public static readonly DependencyProperty ReportBatchCommandProperty = Prop(nameof(ReportBatchCommand), typeof(ICommand));

    public Library? Library { get => (Library?)GetValue(LibraryProperty); set => SetValue(LibraryProperty, value); }
    /// "" or null = no choice.
    public string? SelectedId { get => (string?)GetValue(SelectedIdProperty); set => SetValue(SelectedIdProperty, value); }
    public IReadOnlyCollection<string>? SelectedIds { get => (IReadOnlyCollection<string>?)GetValue(SelectedIdsProperty); set => SetValue(SelectedIdsProperty, value); }
    /// How many can be chosen; 0 = one pickup, through `SelectedId`.
    public int Limit { get => (int)GetValue(LimitProperty); set => SetValue(LimitProperty, value); }
    /// Adds or removes the pickup id it's given.
    public ICommand? ToggleCommand { get => (ICommand?)GetValue(ToggleCommandProperty); set => SetValue(ToggleCommandProperty, value); }
    /// Adds "One report for each pickup" to every batch. Gets the batch's id.
    public ICommand? ReportBatchCommand { get => (ICommand?)GetValue(ReportBatchCommandProperty); set => SetValue(ReportBatchCommandProperty, value); }

    /// Groups the user has opened or closed since the panel opened. The others follow `StartsOpen`.
    readonly Dictionary<string, bool> _opened = [];
    List<PickupGroup> _groups = [];

    public PickupChooser()
    {
        InitializeComponent();
        // The page view is made again on each visit while the selection lives on, so only listen while it's showing.
        Loaded += (_, _) => { Listen(SelectedIds, false); Listen(SelectedIds, true); UpdateLabel(); };
        Unloaded += (_, _) => { Listen(SelectedIds, false); Panel.IsOpen = false; };
        UpdateLabel();
    }

    bool Multi => Limit > 0;
    IReadOnlyCollection<string> Chosen => Multi ? SelectedIds ?? [] : string.IsNullOrEmpty(SelectedId) ? [] : [SelectedId];
    bool Full => Multi && Chosen.Count >= Limit;
    string Query => Search.Text.Trim();

    void Listen(object? list, bool on)
    {
        if (list is not INotifyCollectionChanged c) return;
        if (on) c.CollectionChanged += SelectionChanged; else c.CollectionChanged -= SelectionChanged;
    }

    void SelectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateStates();

    void OnInput(DependencyPropertyChangedEventArgs e)
    {
        if (e.Property == SelectedIdsProperty) { Listen(e.OldValue, false); if (IsLoaded) Listen(e.NewValue, true); }
        UpdateLabel();
        if (!Panel.IsOpen) return;
        if (e.Property == LibraryProperty) Rebuild(); else UpdateStates();
    }

    void UpdateLabel()
    {
        Label.Text = Multi ? "Choose pickups…" : Library?.View(SelectedId ?? "")?.Name ?? "Choose…";
        AutomationProperties.SetName(Opener, Label.Text);
    }

    void Rebuild()
    {
        var searching = Query.Length > 0;
        _groups = Library is { } lib ? PickupGroup.List(lib, Query) : [];
        var items = new List<object>();
        foreach (var g in _groups)
        {
            var open = searching || (_opened.TryGetValue(g.Id, out var o) ? o : StartsOpen(g));
            items.Add(new ChooserGroup(g, open, searching));
            if (!open) continue;
            if (g.Kind == PickupGroupKind.Batch && ReportBatchCommand is not null) items.Add(new ChooserReport(g.Id));
            items.AddRange(g.Rows.Select(r => new ChooserPickup(r, Multi)));
        }
        List.ItemsSource = items;
        Empty.Text = searching ? "No matches" : "No pickups in the library yet";
        Empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateStates();
    }

    /// The user's own pickups start open unless they'd push the other groups out of sight. So does a lone group, and
    /// the one holding the current choice.
    bool StartsOpen(PickupGroup g)
    {
        if (_groups.Count == 1) return true;
        if (!Multi && Chosen.FirstOrDefault() is { } s) return _groups.FirstOrDefault(x => x.Rows.Any(r => r.Id == s))?.Id == g.Id;
        return g.Kind == PickupGroupKind.Pickups && g.Rows.Count <= 8;
    }

    /// Ticks, counts and the footer, without rebuilding the list, so it doesn't jump and the keyboard keeps its place.
    void UpdateStates()
    {
        var chosen = Chosen.ToHashSet();
        var full = Full;
        foreach (var i in List.Items)
        {
            if (i is ChooserPickup p) { p.On = chosen.Contains(p.Id); p.Enabled = !full || p.On; }
            else if (i is ChooserGroup g)
                g.Chosen = Multi && g.Group.Rows.Count(r => chosen.Contains(r.Id)) is > 0 and var n ? $"{n} chosen" : "";
        }
        LimitText.Text = !Multi ? "" : $"{chosen.Count} of {Limit} chosen" + (full ? ". Untick one to add another." : "");
        ClearChoice.Visibility = !Multi && chosen.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Footer.Visibility = Multi || chosen.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Choose(string id)
    {
        if (Multi) { ToggleCommand?.Execute(id); return; }
        SetCurrentValue(SelectedIdProperty, id);
        Panel.IsOpen = false;
    }

    void Opener_Click(object sender, RoutedEventArgs e) => Panel.IsOpen = true;

    void Panel_Opened(object? sender, EventArgs e)
    {
        _opened.Clear();
        Search.Text = "";
        Rebuild();
        Dispatcher.BeginInvoke(() => Search.Focus(), DispatcherPriority.Input);
    }

    void Panel_Closed(object? sender, EventArgs e) => List.ItemsSource = null;

    void Panel_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Panel.IsOpen = false;
            Opener.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && Search.IsKeyboardFocusWithin)
        {
            Search.MoveFocus(new TraversalRequest(FocusNavigationDirection.Down));
            e.Handled = true;
        }
    }

    void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        var any = Search.Text.Length > 0;
        Placeholder.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        if (Panel.IsOpen) Rebuild();
    }

    /// Return takes the first match, skipping pickups already chosen.
    void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Query.Length == 0 || Full) return;
        var chosen = Chosen;
        if (_groups.SelectMany(g => g.Rows).FirstOrDefault(r => !chosen.Contains(r.Id)) is { } r) Choose(r.Id);
    }

    void ClearChoice_Click(object sender, RoutedEventArgs e)
    {
        SetCurrentValue(SelectedIdProperty, "");
        Panel.IsOpen = false;
    }

    void Group_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ChooserGroup { CanFold: true } g) return;
        _opened[g.Group.Id] = !g.IsOpen;
        Rebuild();
        // The heading was made again: put the keyboard back on it.
        Dispatcher.BeginInvoke(() =>
        {
            var item = List.Items.OfType<ChooserGroup>().FirstOrDefault(x => x.Group.Id == g.Group.Id);
            if (item is not null && List.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement c)
                c.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, DispatcherPriority.Input);
    }

    void Report_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ChooserReport r) return;
        Panel.IsOpen = false;
        ReportBatchCommand?.Execute(r.BatchId);
    }

    void Pickup_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ChooserPickup p) Choose(p.Id);
    }
}
