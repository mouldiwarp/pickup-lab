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
    /// A built-in sample: it can be archived or brought back, never hidden or deleted.
    public bool IsSample => View.IsSample;
    public bool IsOwn => !View.IsSample;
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
    /// Hide and Delete apply to the user's own pickups only.
    public bool HasOwnSelection => Selected.Any(r => r.IsOwn);
    /// "Archive all samples (n)" / "Restore samples (n)" (Mac: HiddenArchivedView.samplesMenu).
    public int ActiveSampleCount => App.Library.AllViews.Count(v => v.IsSample && v.Pickup.IsVisible);
    public int ArchivedSampleCount => App.Library.AllViews.Count(v => v.IsSample && !v.Pickup.IsVisible);
    public bool HasSamples => ActiveSampleCount + ArchivedSampleCount > 0;
    public bool CanArchiveSamples => ActiveSampleCount > 0;
    public bool CanRestoreSamples => ArchivedSampleCount > 0;
    public string ArchiveSamplesLabel => $"Archive all samples ({ActiveSampleCount})";
    public string RestoreSamplesLabel => $"Restore samples ({ArchivedSampleCount})";
    public string EmptyTitle => Filter.Id == "all" ? "Nothing hidden or archived" : $"No {Filter.Id} pickups";

    bool _stale = true;

    partial void OnFilterChanged(FilterChoice value) { OnPropertyChanged(nameof(EmptyTitle)); Build(); }
    partial void OnRowsChanged(IReadOnlyList<HiddenRowViewModel> value) => OnPropertyChanged(nameof(IsEmpty));

    public void SelectionChanged() { OnPropertyChanged(nameof(HasSelection)); OnPropertyChanged(nameof(HasOwnSelection)); }

    public override void OnShown() { if (_stale) Build(); }

    public override void OnLibraryChanged()
    {
        _stale = true;
        if (ReferenceEquals(App.CurrentPage, this)) Build();
    }

    void Build()
    {
        _stale = false;
        foreach (var n in new[] { nameof(HasSamples), nameof(CanArchiveSamples), nameof(CanRestoreSamples), nameof(ArchiveSamplesLabel), nameof(RestoreSamplesLabel) })
            OnPropertyChanged(n);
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

    public async Task Delete(IReadOnlyList<PickupView> views)
    {
        var own = views.Where(v => !v.IsSample).ToList(); // built-in samples are never deleted
        if (own.Count > 0) await App.ConfirmAndDeleteFromLibrary(own);
    }

    List<string> SelectedIds() => Selected.Select(r => r.Id).ToList();
    List<string> SelectedOwnIds() => Selected.Where(r => r.IsOwn).Select(r => r.Id).ToList();

    [RelayCommand] Task UnhideSelected() => Act(PickupStatus.Active, SelectedIds());
    [RelayCommand] Task HideSelected() => Act(PickupStatus.Hidden, SelectedOwnIds());
    [RelayCommand] Task ArchiveSelected() => Act(PickupStatus.Archived, SelectedIds());
    [RelayCommand] Task DeleteSelected() => Delete(Selected.Where(r => r.IsOwn).Select(r => r.View).ToList());

    [RelayCommand]
    Task ArchiveSamples() => Act(PickupStatus.Archived, App.Library.AllViews.Where(v => v.IsSample && v.Pickup.IsVisible).Select(v => v.Id).ToList());

    [RelayCommand]
    Task RestoreSamples() => Act(PickupStatus.Active, App.Library.AllViews.Where(v => v.IsSample && !v.Pickup.IsVisible).Select(v => v.Id).ToList());
}
