using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// A batch that can be ticked in the Clean up window.
public sealed partial class BatchCleanupRow(BatchView b, Action changed) : ObservableObject
{
    public string Id { get; } = b.Id;
    public string Title { get; } = b.Title;
    public string Detail { get; } = $"{Fmt.Date(b.Batch.StartedAt)} · {b.CountText}";
    [ObservableProperty] private bool _chosen;
    partial void OnChosenChanged(bool value) => changed();
}

/// Tidies away batches that are finished with: their files on the Tonefinder, their pickups in the library, or both.
/// Opened for one batch from its summary, or for several from Previous batches. Mac: BatchCleanupSheet.
public sealed partial class BatchCleanupViewModel : ObservableObject
{
    readonly AppViewModel _app;
    List<DeviceFile>? _listing;
    List<DeviceFile> _verified = [];
    int _unverified;
    BatchCleanup _plan;
    bool _updatingAll;
    int _match;
    /// Still finding out what's on the Tonefinder. Deleting pickups now could leave their files stuck there.
    bool _looking = true;

    public Action? Close { get; set; }
    public string Title { get; }
    public IReadOnlyList<BatchCleanupRow> Batches { get; }
    /// With only one batch there's no list.
    public bool HasList => Batches.Count > 1;
    public string SelectAllLabel => Batches.All(b => b.Chosen) ? "Select none" : "Select all";

    [ObservableProperty] private string? _deviceProblem;
    [ObservableProperty] private string? _deviceNote;
    [ObservableProperty] private bool _fromDevice = true;
    [ObservableProperty] private bool _trashRaw;
    [ObservableProperty] private string? _failures;
    [ObservableProperty] private bool _working;
    BatchLibraryChoice _choice = BatchLibraryChoice.Leave;

    public bool Leave { get => _choice == BatchLibraryChoice.Leave; set { if (value) Choose(BatchLibraryChoice.Leave); } }
    public bool Pickups { get => _choice == BatchLibraryChoice.Pickups; set { if (value) Choose(BatchLibraryChoice.Pickups); } }
    public bool Everything { get => _choice == BatchLibraryChoice.Everything; set { if (value) Choose(BatchLibraryChoice.Everything); } }
    void Choose(BatchLibraryChoice c) { _choice = c; Refresh(); }

    const string LookingNote = "Looking for the files…";
    public bool Idle => !Working;
    public bool HasFiles => _verified.Count > 0 || _unverified > 0;
    public bool CanDeleteFiles => _verified.Count > 0;
    public string FilesLabel => $"Delete {_verified.Count} file{(_verified.Count == 1 ? "" : "s")}";
    public string? UnverifiedNote => _unverified == 0 ? null
        : $"{_unverified} more will stay: there's no verified copy of {(_unverified == 1 ? "it" : "them")} in your library.";
    public string PickupsLabel => $"Delete the pickups ({_plan.Pickups.Count}), keep the results";
    public string EverythingLabel => $"Delete the pickups ({_plan.Pickups.Count}) and the results";
    public bool ChangesLibrary => _choice != BatchLibraryChoice.Leave;
    public string UndoNote => "Your library is backed up first, so you can undo this from Settings > Maintenance > Restore"
        + (TrashRaw ? ", as long as the raw files are still in the Recycle Bin to put back." : ".");
    public string? LeftNote => ChangesLibrary && (DeviceProblem is not null || (!FromDevice && _verified.Count > 0))
        ? "Any files left on the Tonefinder can't be deleted from Pickup Lab once their pickups are gone." : null;
    public string? KeptNote => !ChangesLibrary || _plan.Kept.Count == 0 ? null
        : "Staying in your library: " + string.Join(", ", _plan.Kept.Take(4).Select(k => $"{k.Name} ({k.Reason})"))
            + (_plan.Kept.Count > 4 ? $" and {_plan.Kept.Count - 4} more" : "") + ".";

    bool DeletesFiles => FromDevice && _verified.Count > 0;
    bool DeletesLibrary => _choice == BatchLibraryChoice.Everything ? _plan.BatchIds.Count > 0 : _choice == BatchLibraryChoice.Pickups && _plan.Pickups.Count > 0;
    public bool HasNames => DeletesFiles || DeletesLibrary;
    /// Exactly what goes, by name.
    public string Names => string.Join("\n",
        (DeletesFiles ? _verified.Select(f => "Tonefinder  " + f.Name) : [])
        .Concat(DeletesLibrary ? _plan.Pickups.Select(v => "Library     " + v.Name) : [])
        .Concat(DeletesLibrary && Everything ? _plan.BatchIds.Select(id => "Results     " + id) : []));
    public string WorkingText => DeletesFiles ? "Deleting. Keep the Tonefinder on…" : "Deleting…";

    public BatchCleanupViewModel(AppViewModel app, IReadOnlyList<BatchView> batches)
    {
        _app = app;
        Title = batches.Count == 1 ? $"Clean up {batches[0].Title}" : "Clean up batches";
        Batches = batches.Select(b => new BatchCleanupRow(b, () => { if (!_updatingAll) _ = Match(); })).ToList();
        _plan = Plan();
        _ = Look();
    }

    BatchCleanup Plan() => new(Batches.Where(b => b.Chosen || !HasList).Select(b => b.Id).ToHashSet(), _app.Library);

    partial void OnFromDeviceChanged(bool value) => Refresh();
    partial void OnTrashRawChanged(bool value) => Refresh();
    partial void OnWorkingChanged(bool value) => Refresh();

    void Refresh()
    {
        OnPropertyChanged(string.Empty); // every label depends on the same few choices
        CleanUpCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    void SelectAll()
    {
        var on = !Batches.All(b => b.Chosen);
        _updatingAll = true;
        foreach (var b in Batches) b.Chosen = on;
        _updatingAll = false;
        _ = Match();
    }

    [RelayCommand]
    async Task Look()
    {
        _match++; // a match still running is for the old listing
        _listing = null;
        _looking = true;
        DeviceProblem = null;
        DeviceNote = LookingNote;
        Refresh();
        try { _listing = await _app.ListDevice(); }
        catch (Exception e) { DeviceProblem = "Couldn't look on the Tonefinder: " + e.Message; }
        await Match();
    }

    async Task Match()
    {
        var turn = ++_match;
        _plan = Plan();
        // Until the files are matched again, nothing can be deleted.
        (_verified, _unverified) = ([], 0);
        _looking = DeviceProblem is null;
        if (_looking) DeviceNote = LookingNote;
        Refresh();
        var (store, captures, listing) = (_app.Service.Store, _plan.CaptureIds, _listing ?? []);
        var (ok, not) = await Task.Run(() => store.DeviceFilesOf(captures, listing));
        if (turn != _match) return; // the choice changed meanwhile
        if (_listing is null && DeviceProblem is null) return; // not listed yet: Look matches again
        (_verified, _unverified) = (ok, not.Count);
        _looking = false;
        DeviceNote = DeviceProblem is not null || HasFiles ? null
            : _plan.BatchIds.Count == 0 ? "Choose a batch." : "None of its files are there.";
        Refresh();
    }

    bool CanCleanUp() => !Working && !_looking && !_app.Measuring && HasNames;

    [RelayCommand(CanExecute = nameof(CanCleanUp))]
    async Task CleanUp()
    {
        Failures = null;
        Working = true;
        List<DeviceDeleteResult> failed;
        try { failed = await _app.CleanUpBatches(_plan, DeletesFiles ? _verified : [], _choice, ChangesLibrary && TrashRaw); }
        finally { Working = false; }
        if (failed.Count == 0) { Close?.Invoke(); return; }
        Failures = "Some files weren't deleted from the Tonefinder, so nothing in your library was changed. You can try again.\n"
            + string.Join("\n", failed.Take(4).Select(f => $"{f.Name}: {f.Message}"));
        await Look();
    }
}
