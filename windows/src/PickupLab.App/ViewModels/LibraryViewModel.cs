using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Services;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

public sealed record FilterChoice(string Id, string Label);

/// A dropdown that narrows the grid to one value of a construction field ("Any pickup type", "Humbucker", ...).
public sealed partial class FacetViewModel(string fieldId, string label, Action changed) : ObservableObject
{
    public string FieldId { get; } = fieldId;
    public string Label { get; } = label;
    public string AnyLabel => "Any " + Label.ToLowerInvariant();
    public ObservableCollection<ChoiceItem> Choices { get; } = [];
    /// "" = any.
    [ObservableProperty] private string? _selected = "";
    partial void OnSelectedChanged(string? value) => changed();
}

/// One "Possibly the same pickup" row: name A ↔ name B · reason, and Merge (into A, from B).
public sealed partial class SuggestionRowViewModel(AppViewModel app, GroupSuggestion s)
{
    public string NameA { get; } = app.Library.View(s.A)?.Name ?? s.A;
    public string NameB { get; } = app.Library.View(s.B)?.Name ?? s.B;
    public string Reason { get; } = "· " + s.Reason;

    [RelayCommand] Task Merge() => app.Merge(s.A, s.B);
}

/// The Library page: searchable, sortable grid of active pickups (LibraryView.swift).
public sealed partial class LibraryViewModel : PageViewModel
{
    public static readonly string[] FacetFields = ["pickupType", "position", "magnetType", "wireAWG"];
    public static readonly IReadOnlyList<FilterChoice> Filters =
        [new("all", "All"), new("bench", "Bench"), new("inGuitar", "In guitar")];

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private FilterChoice _filter = Filters[0];
    [ObservableProperty] private PickupSortKey _sortKey;
    [ObservableProperty] private bool _sortAscending;
    [ObservableProperty] private string? _queryErrors;
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private IReadOnlyList<PickupCardViewModel> _cards = [];
    [ObservableProperty] private IReadOnlyList<SuggestionRowViewModel> _suggestions = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBatches))] private IReadOnlyList<BatchCardViewModel> _batches = [];
    public bool HasBatches => Batches.Count > 0;
    /// The batch cards are showing, remembered for next time.
    public bool BatchesExpanded
    {
        get => App.Ui.LibraryBatchesExpanded;
        set
        {
            if (value == App.Ui.LibraryBatchesExpanded) return;
            App.Ui.LibraryBatchesExpanded = value;
            App.Ui.Save();
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<PickupSortKey> SortKeys => PickupSortKey.All;
    public ObservableCollection<FacetViewModel> Facets { get; } = [];
    public string QueryHelp => PickupLab.Core.Query.Help;
    public string SearchPlaceholder => "Search, e.g. humbucker L>5 R<9k fres:2k-3k bright>=50 alnico";

    public bool IsEmpty => App.Library.Views.Count == 0 && App.Library.Batches.Count == 0;
    public string EmptyMessage => (App.DeviceConfigured
        ? "Press Sync now to download captures from the Tonefinder."
        : "Set the Tonefinder's address in Settings > Device, or import .txt files (Ctrl+Shift+I).")
        + (App.SamplesHidden && !App.Library.HasOwnPickups ? " Untick Hide sample data to see the built-in sample pickups." : "");
    /// "Hide sample data" (Mac: LibraryView's checkbox): leaves the built-in samples out of every page.
    public bool HideSamples
    {
        get => App.SamplesHidden;
        set { if (value != App.SamplesHidden) _ = App.SetSamplesHidden(value); }
    }
    public bool HasSuggestions => Suggestions.Count > 0;
    /// Shown while the library holds only the built-in samples (Mac: LibraryView.samplesHint).
    public bool ShowSamplesHint => !App.Library.HasOwnPickups;
    public string SamplesHintTail => " pickups from the Tonefinder reference library, so there's something to compare with. "
        + (App.DeviceConfigured ? "Press Sync now to add your own captures."
            : "Set the Tonefinder's address in Settings > Device, or import .txt files (Ctrl+Shift+I), to add your own.")
        + " When you don't need them, tick Hide sample data, or archive them from Hidden & Archived.";
    public string SortDirectionGlyph => SortAscending ? "" : ""; // Up / Down arrows
    public string SortDirectionHelp => SortAscending ? Tips.LibrarySortAscending : Tips.LibrarySortDescending;

    bool _ready;

    public LibraryViewModel(AppViewModel app) : base(app, AppSection.Library)
    {
        _sortKey = PickupSortKey.Find(app.Ui.LibrarySort);
        _sortAscending = app.Ui.LibrarySortAscending;
        app.SelectionsChanged += (_, _) => { foreach (var c in Cards) c.RefreshSelection(); };
        BuildFacets();
        BuildSuggestions();
        _ready = true;
        Refresh();
    }

    public override void OnLibraryChanged()
    {
        _ready = false;
        BuildFacets();
        BuildSuggestions();
        _ready = true;
        Refresh();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(ShowSamplesHint));
        OnPropertyChanged(nameof(SamplesHintTail));
        OnPropertyChanged(nameof(HideSamples));
    }

    public override void OnShown()
    {
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(SamplesHintTail));
        foreach (var c in Cards) c.RefreshSelection();
    }

    partial void OnSuggestionsChanged(IReadOnlyList<SuggestionRowViewModel> value) => OnPropertyChanged(nameof(HasSuggestions));

    void BuildSuggestions() => Suggestions = App.Library.Suggestions.Select(s => new SuggestionRowViewModel(App, s)).ToList();

    void BuildFacets()
    {
        var previous = Facets.ToDictionary(f => f.FieldId, f => f.Selected ?? "");
        Facets.Clear();
        foreach (var id in FacetFields)
        {
            var label = App.Library.Options.Lists.FirstOrDefault(l => l.Id == id)?.Label ?? id;
            var f = new FacetViewModel(id, label, Refresh);
            f.Choices.Add(new ChoiceItem("", f.AnyLabel));
            foreach (var v in App.Library.Values(id)) f.Choices.Add(new ChoiceItem(v, v));
            var prev = previous.GetValueOrDefault(id) ?? "";
            f.Selected = f.Choices.Any(c => c.Value == prev) ? prev : "";
            Facets.Add(f);
        }
    }

    partial void OnQueryChanged(string value) => Refresh();
    partial void OnFilterChanged(FilterChoice value) => Refresh();

    partial void OnSortKeyChanged(PickupSortKey value)
    {
        // Picking a key sorts the natural way for it (newest / highest first for dates and measurements).
        SortAscending = !value.DescendingByDefault;
        SaveSort();
        Refresh();
    }

    partial void OnSortAscendingChanged(bool value)
    {
        OnPropertyChanged(nameof(SortDirectionGlyph));
        OnPropertyChanged(nameof(SortDirectionHelp));
        SaveSort();
        Refresh();
    }

    void SaveSort()
    {
        if (!_ready) return;
        App.Ui.LibrarySort = SortKey.Id;
        App.Ui.LibrarySortAscending = SortAscending;
        App.Ui.Save();
    }

    [RelayCommand]
    void ToggleSortDirection() => SortAscending = !SortAscending;

    /// The Mac toolbar's Import files button (same as Ctrl+Shift+I and Settings → Maintenance).
    [RelayCommand]
    Task ImportFiles() => App.Backups.ImportFiles();

    [RelayCommand]
    void ClearQuery() => Query = "";

    [RelayCommand]
    void Open(PickupCardViewModel? card)
    {
        if (card is not null) App.OpenPickup(card.Id);
    }

    void Refresh()
    {
        if (!_ready) return;
        var (pred, errors) = PickupLab.Core.Query.Compile(Query);
        QueryErrors = errors.Count == 0 ? null : string.Join(" · ", errors);
        var facets = Facets.Where(f => !string.IsNullOrEmpty(f.Selected)).ToList();
        // A search or filter looks at every pickup. Otherwise a batch's pickups are behind its card.
        var filtering = Filter.Id != "all" || facets.Count > 0;
        var pool = App.Library.ViewsIncluding(filtering || !string.IsNullOrWhiteSpace(Query));
        Batches = filtering ? [] : App.Library.Batches.Where(b => b.Matches(Query)).Select(b => new BatchCardViewModel(App, b)).ToList();
        var filtered = pool.Where(v =>
        {
            if (Filter.Id == "bench" && !v.HasBench) return false;
            if (Filter.Id == "inGuitar" && !v.HasInGuitar) return false;
            foreach (var f in facets) if (v.Field(f.FieldId) != f.Selected) return false;
            return pred(v);
        });
        var sorted = PickupSorting.Sorted(filtered, SortKey.Id, SortAscending);
        var range = App.Library.ResponseRange;
        Cards = sorted.Select(v => new PickupCardViewModel(App, v, SortKey, range)).ToList();
        CountText = $"{Cards.Count} of {pool.Count}";
    }
}
