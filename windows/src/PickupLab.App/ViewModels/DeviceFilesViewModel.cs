using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Services;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// One file on the Tonefinder, with its local backup state and pickup record.
public sealed class DeviceFileRow(DeviceFile file, bool backedUp, PickupView? view)
{
    public DeviceFile File { get; } = file;
    public string Name => File.Name;
    public int Size => File.Size;
    public string SizeText => $"{File.Size} B";
    public bool BackedUp { get; } = backedUp;
    public PickupView? View { get; } = view;
    public string Record => View?.Name ?? "—";
    public bool HasRecord => View is not null;
    public bool ShowStatus => View is not null && View.Pickup.EffectiveStatus != PickupStatus.Active;
    public string StatusText => View?.Pickup.EffectiveStatus.ToString() ?? "";
    public string StatusRaw => View?.Pickup.EffectiveStatus.ToString().ToLowerInvariant() ?? "";
}

public sealed record DeviceDeleteLine(string Text, bool Ok)
{
    public string Glyph => Ok ? "" : "";
}

/// What's on the Tonefinder right now, and deleting files that have a verified local backup
/// (Mac: DeviceFilesView). Listing is a read-only GET; deleting needs a confirmation and a byte-checked backup.
public sealed partial class DeviceFilesViewModel(AppViewModel app) : PageViewModel(app, AppSection.DeviceFiles)
{
    static readonly string[] ThenOptions = ["Leave in library", "Hide in library", "Archive in library"];
    static readonly PickupStatus?[] ThenStatus = [null, PickupStatus.Hidden, PickupStatus.Archived];

    [ObservableProperty] private IReadOnlyList<DeviceFileRow> _rows = [];
    [ObservableProperty] private string? _error;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(DeleteCommand))]
    private bool _busy;
    [ObservableProperty] private IReadOnlyList<DeviceDeleteLine> _results = [];

    /// Kept in the view model (DataGrid.SelectedItems isn't bindable); the view keeps it in step.
    public ObservableCollection<DeviceFileRow> Selected { get; } = [];

    IReadOnlyList<DeviceFile> _files = [];
    IReadOnlyDictionary<string, IndexEntry> _index = new Dictionary<string, IndexEntry>();
    HashSet<string> _verified = [];
    int _thenIndex = 1; // Mac default: hide in library

    public string Address => App.DeviceConfigured ? App.Config.DeviceBaseDescription : "No device set";
    public string CountText => $"{Rows.Count} files";
    public bool ShowError => Error is not null;
    public bool ShowEmpty => Error is null && Rows.Count == 0 && !Busy;
    public bool ShowGrid => Error is null && !ShowEmpty;
    public bool HasResults => Results.Count > 0;
    public bool CanMark => Selected.Any(r => r.HasRecord);

    partial void OnRowsChanged(IReadOnlyList<DeviceFileRow> value) => NotifyState();
    partial void OnErrorChanged(string? value) => NotifyState();
    partial void OnBusyChanged(bool value) { App.DeviceBusy = value; NotifyState(); }
    partial void OnResultsChanged(IReadOnlyList<DeviceDeleteLine> value) => OnPropertyChanged(nameof(HasResults));

    void NotifyState()
    {
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(ShowError));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(ShowGrid));
    }

    public void SelectionChanged()
    {
        OnPropertyChanged(nameof(CanMark));
        DeleteCommand.NotifyCanExecuteChanged();
    }

    public override void OnShown()
    {
        OnPropertyChanged(nameof(Address));
        _ = Refresh();
    }

    // Records may have been hidden, renamed or deleted elsewhere: rebuild the rows from the last listing.
    public override void OnLibraryChanged() => _ = RefreshBackups();

    bool CanRefresh() => !Busy;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    public async Task Refresh()
    {
        OnPropertyChanged(nameof(Address));
        if (!App.DeviceConfigured)
        {
            Error = "Set the device address in Settings > Device";
            return;
        }
        if (App.Measuring) { Error = AppViewModel.MeasuringNote; return; }
        Busy = true;
        try
        {
            var client = new DeviceClient(App.Config);
            var files = await Task.Run(() => client.ListAsync());
            _files = files.Order(Comparer<DeviceFile>.Create((a, b) => SortValue.NaturalCompare(a.Name, b.Name))).ToList();
            Error = null;
        }
        catch (Exception e) { Error = e.Message; }
        finally { Busy = false; }
        await RefreshBackups();
    }

    /// Which listed files have a byte-identical copy in the raw folder (checked off the UI thread).
    async Task RefreshBackups()
    {
        var store = App.Service.Store;
        var files = _files;
        var (index, verified) = await Task.Run(() =>
        {
            IReadOnlyDictionary<string, IndexEntry> idx;
            try { idx = store.LoadCaptures().Index; } catch { idx = new Dictionary<string, IndexEntry>(); }
            var ok = files.Where(f => store.HasVerifiedBackup(f.Name, f.Size)).Select(f => f.Name).ToHashSet();
            return (idx, ok);
        });
        _index = index;
        _verified = verified;
        var lib = App.Library;
        Rows = files.Select(f => new DeviceFileRow(f, verified.Contains(f.Name), lib.ViewForDeviceFile(f.Name, index))).ToList();
    }

    [RelayCommand]
    Task HideRecords() => Mark(PickupStatus.Hidden);

    [RelayCommand]
    Task ArchiveRecords() => Mark(PickupStatus.Archived);

    Task Mark(PickupStatus status)
    {
        var ids = Selected.Where(r => r.View is not null).Select(r => r.View!.Id).Distinct().ToList();
        return App.SetStatus(status, ids);
    }

    bool CanDelete() => !Busy && Selected.Count > 0;

    /// Asks first (Mac: DeleteConfirmSheet). Only files with a verified backup are sent; Store checks again.
    [RelayCommand(CanExecute = nameof(CanDelete))]
    async Task Delete()
    {
        var chosen = Selected.Select(r => r.File).ToList();
        if (chosen.Count == 0) return;
        if (App.Measuring) { App.ShowToast(AppViewModel.MeasuringNote); return; }
        var ok = chosen.Where(f => _verified.Contains(f.Name)).ToList();
        var lines = chosen.Select(f => _verified.Contains(f.Name)
            ? new PromptLine(f.Name)
            : new PromptLine($"{f.Name}  (skipped: no verified backup)", Warn: true)).ToList();
        var title = $"Delete {ok.Count} file{(ok.Count == 1 ? "" : "s")} from the Tonefinder?";
        const string message = "This can't be undone on the device. Local backups are kept, so the captures stay in Pickup Lab.";
        if (App.Dialogs.ConfirmDeviceDelete(title, message, lines, ThenOptions, _thenIndex, ok.Count > 0) is not { } then) return;
        _thenIndex = then;
        if (ok.Count == 0) return;

        Busy = true;
        List<DeviceDeleteResult> results;
        try
        {
            var store = App.Service.Store;
            var client = new DeviceClient(App.Config);
            results = await Task.Run(() => store.DeleteFromDeviceAsync(ok, client));
        }
        catch (Exception e)
        {
            Busy = false;
            App.ShowToast(e.Message);
            return;
        }
        Busy = false;
        if (ThenStatus[then] is { } status)
        {
            var deleted = results.Where(r => r.Ok).Select(r => r.Name).ToHashSet();
            var ids = ok.Where(f => deleted.Contains(f.Name))
                .Select(f => App.Library.ViewForDeviceFile(f.Name, _index)?.Id)
                .OfType<string>().Distinct().ToList();
            if (ids.Count > 0) await App.SetStatus(status, ids);
        }
        App.Reload();
        await Refresh();
        var good = results.Count(r => r.Ok);
        var bad = results.Count - good;
        App.ShowToast($"Deleted {good} file{(good == 1 ? "" : "s")} from the device" + (bad > 0 ? $", {bad} not deleted" : ""));
        Results = results.Select(r => new DeviceDeleteLine($"{r.Name}: {r.Message}", r.Ok)).ToList();
        Selected.Clear();
        SelectionChanged();
    }
}
