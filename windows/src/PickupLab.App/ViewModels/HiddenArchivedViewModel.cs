using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Services;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// One hidden or archived pickup. Commands act on this row alone (the per-row "Set" menu).
public sealed partial class HiddenRowViewModel(PickupView view, HiddenArchivedViewModel page)
{
    public PickupView View { get; } = view;
    public string Id => View.Id;
    public string Name => View.Name;
    public bool HasInGuitar => View.HasInGuitar;
    public PickupStatus Status => View.Pickup.EffectiveStatus;
    public string StatusText => Status.ToString();
    public string StatusRaw => StatusText.ToLowerInvariant();
    public bool IsHidden => Status == PickupStatus.Hidden;
    public bool IsArchived => Status == PickupStatus.Archived;
    public string UnhideLabel => IsArchived ? "Unarchive (back to library)" : "Unhide (back to library)";
    public string Type { get; } = string.Join(" · ", new[] { view.Field("pickupType"), view.Field("position") }.Where(s => s.Length > 0));
    public string Captures { get; } = string.Join(", ", view.Captures.Select(c => c.FileName));
    public string CapturesTip => string.Join("\n", View.Captures.Select(c => c.FileName));
    public string Changed { get; } = Fmt.Date(view.Pickup.UpdatedAt);

    [RelayCommand] void Open() => page.App.OpenPickup(Id);
    [RelayCommand] Task Unhide() => page.Act(PickupStatus.Active, [Id]);
    [RelayCommand] Task Hide() => page.Act(PickupStatus.Hidden, [Id]);
    [RelayCommand] Task Archive() => page.Act(PickupStatus.Archived, [Id]);
    [RelayCommand] Task Delete() => page.Delete([View]);
}

/// Pickups taken out of the library: Hidden = put aside for now; Archived = retired for good. Nothing here
/// deletes data except "Delete from library", which asks first and takes a backup (Mac: HiddenArchivedView).
public sealed partial class HiddenArchivedViewModel(AppViewModel app) : PageViewModel(app, AppSection.Hidden)
{
    public static readonly IReadOnlyList<FilterChoice> Filters =
        [new("all", "All"), new("hidden", "Hidden"), new("archived", "Archived")];

    [ObservableProperty] private FilterChoice _filter = Filters[0];
    [ObservableProperty] private IReadOnlyList<HiddenRowViewModel> _rows = [];

    /// Kept in step with the grid's selection by the view.
    public ObservableCollection<HiddenRowViewModel> Selected { get; } = [];

    public bool IsEmpty => Rows.Count == 0;
    public bool HasSelection => Selected.Count > 0;
    public string EmptyTitle => Filter.Id == "all" ? "Nothing hidden or archived" : $"No {Filter.Id} pickups";

    bool _stale = true;

    partial void OnFilterChanged(FilterChoice value) { OnPropertyChanged(nameof(EmptyTitle)); Build(); }
    partial void OnRowsChanged(IReadOnlyList<HiddenRowViewModel> value) => OnPropertyChanged(nameof(IsEmpty));

    public void SelectionChanged() => OnPropertyChanged(nameof(HasSelection));

    public override void OnShown() { if (_stale) Build(); }

    public override void OnLibraryChanged()
    {
        _stale = true;
        if (ReferenceEquals(App.CurrentPage, this)) Build();
    }

    void Build()
    {
        _stale = false;
        var rows = App.Library.AllViews.Where(v => Filter.Id switch
        {
            "hidden" => v.Pickup.EffectiveStatus == PickupStatus.Hidden,
            "archived" => v.Pickup.EffectiveStatus == PickupStatus.Archived,
            _ => !v.Pickup.IsVisible,
        });
        Rows = rows.OrderBy(v => v.Name, Comparer<string>.Create(SortValue.NaturalCompare))
            .Select(v => new HiddenRowViewModel(v, this)).ToList();
    }

    public async Task Act(PickupStatus status, IReadOnlyList<string> ids)
    {
        await App.SetStatus(status, ids);
    }

    public async Task Delete(IReadOnlyList<PickupView> views) => await App.ConfirmAndDeleteFromLibrary(views);

    List<string> SelectedIds() => Selected.Select(r => r.Id).ToList();

    [RelayCommand] Task UnhideSelected() => Act(PickupStatus.Active, SelectedIds());
    [RelayCommand] Task HideSelected() => Act(PickupStatus.Hidden, SelectedIds());
    [RelayCommand] Task ArchiveSelected() => Act(PickupStatus.Archived, SelectedIds());
    [RelayCommand] Task DeleteSelected() => Delete(Selected.Select(r => r.View).ToList());
}
