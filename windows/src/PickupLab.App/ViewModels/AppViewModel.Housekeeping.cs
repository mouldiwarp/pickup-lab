using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using PickupLab.App.Services;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// Hide / archive / delete from library, and updates to existing captures (accept, ignore, the "Data change
/// detected" prompt). Port of the matching parts of AppModel.swift.
public sealed partial class AppViewModel
{
    /// True while Bulk Edit has unsaved changes, so the updates prompt waits instead of interrupting (Mac: busyEditing).
    [ObservableProperty] private bool _busyEditing;
    /// When the next scheduled full check is due (null = none scheduled).
    [ObservableProperty] private DateTime? _nextFullCheck;

    bool _updatePromptShowing;

    /// Pending updates, newest first.
    public IReadOnlyList<PendingUpdate> PendingUpdates =>
        Updates.Pending.OrderByDescending(u => Iso.Date(u.DetectedAt) ?? DateTime.MinValue).ToList();

    // Offer updates that were held back while Bulk Edit had unsaved changes.
    partial void OnBusyEditingChanged(bool value)
    {
        if (!value && !_updatePromptShowing && Updates.Pending.Count > 0 && Section != AppSection.Updates)
            OfferUpdates(PendingUpdates);
    }

    // MARK: Hide / archive / delete

    /// Hide, archive or restore pickups. Captures and raw files are untouched.
    public async Task SetStatus(PickupStatus status, IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0) return;
        try
        {
            var store = Service.Store;
            await Task.Run(() => store.SetStatus(status, ids));
            if (status != PickupStatus.Active)
            {
                foreach (var id in ids) { CompareIds.Remove(id); ReportIds.Remove(id); }
                if (SelectedPickupId is { } s && ids.Contains(s) && Section == AppSection.Library) SelectedPickupId = null;
            }
            Reload();
            var first = ids.First();
            var n = ids.Count == 1 ? (Library.View(first)?.Name ?? "1 pickup") : $"{ids.Count} pickups";
            ShowToast(status == PickupStatus.Active ? $"Restored {n} to the library" : $"{status}: {n}");
        }
        catch (Exception e) { ShowToast(e.Message); }
    }

    /// "Hide sample data" on the Library page (db/samples.json).
    public bool SamplesHidden { get; private set; }

    /// Leaves every built-in sample out of the library, or brings them back (archived ones stay archived).
    public async Task SetSamplesHidden(bool hidden)
    {
        try
        {
            var store = Service.Store;
            await Task.Run(() => store.SetSamplesHidden(hidden));
            if (hidden && SelectedPickupId is { } s && SampleLibrary.IsSample(s)) SelectedPickupId = null;
            Reload();
        }
        catch (Exception e) { ShowToast(e.Message); }
    }

    /// Removes pickups and their captures from the library (a backup is taken first). Raw files go to the
    /// Recycle Bin only when `trashRaw` is set. Nothing on the device is touched.
    public async Task DeleteFromLibrary(IReadOnlyCollection<string> ids, bool trashRaw)
    {
        ids = ids.Where(id => !SampleLibrary.IsSample(id)).ToList(); // built-in samples can be archived, never deleted
        if (ids.Count == 0) return;
        try
        {
            var store = Service.Store;
            var r = await Task.Run(() => store.DeleteFromLibrary(ids, trashRaw));
            foreach (var id in ids) { CompareIds.Remove(id); ReportIds.Remove(id); }
            if (SelectedPickupId is { } s && ids.Contains(s)) SelectedPickupId = null;
            Reload();
            ShowToast($"Deleted {r.Pickups} pickup{(r.Pickups == 1 ? "" : "s")} from the library"
                + (trashRaw ? $" ({r.RawTrashed} raw file{(r.RawTrashed == 1 ? "" : "s")} moved to the Recycle Bin)" : ""));
        }
        catch (Exception e) { ShowToast(e.Message); }
    }

    /// The Tonefinder's files, or an error that says why they can't be listed.
    public async Task<List<DeviceFile>> ListDevice()
    {
        if (!DeviceConfigured) throw new InvalidOperationException("Set the device address in Settings > Device");
        if (Measuring) throw new InvalidOperationException(MeasuringNote);
        var client = new DeviceClient(Config);
        return await Task.Run(() => client.ListAsync());
    }

    /// Cleans up batches. The Tonefinder comes first: its files can only be deleted while the library still has their
    /// copies, so if one fails the library is left alone. Returns the files that weren't deleted.
    public async Task<List<DeviceDeleteResult>> CleanUpBatches(BatchCleanup plan, IReadOnlyList<DeviceFile> files, BatchLibraryChoice choice, bool trashRaw)
    {
        if (Measuring) return [new("Tonefinder", false, MeasuringNote)];
        var store = Service.Store;
        var done = new List<string>();
        if (files.Count > 0)
        {
            List<DeviceDeleteResult> failed;
            try
            {
                var client = new DeviceClient(Config);
                failed = (await Task.Run(() => store.DeleteFromDeviceAsync(files, client))).Where(r => !r.Ok).ToList();
            }
            catch (Exception e) { failed = [new("Tonefinder", false, e.Message)]; }
            if (failed.Count > 0) { Reload(); return failed; }
            done.Add($"{files.Count} file{(files.Count == 1 ? "" : "s")} from the Tonefinder");
        }
        if (choice != BatchLibraryChoice.Leave)
        {
            var ids = plan.Pickups.Select(v => v.Id).ToList();
            IReadOnlyList<string> batches = choice == BatchLibraryChoice.Everything ? plan.BatchIds : [];
            try
            {
                var r = await Task.Run(() => store.DeleteFromLibrary(ids, trashRaw, batches));
                foreach (var id in ids) { CompareIds.Remove(id); ReportIds.Remove(id); }
                if (SelectedPickupId is { } s && ids.Contains(s)) SelectedPickupId = null;
                if (r.Pickups > 0) done.Add($"{r.Pickups} pickup{(r.Pickups == 1 ? "" : "s")} from the library");
                if (batches.Count > 0) done.Add($"{batches.Count} batch{(batches.Count == 1 ? "" : "es")}");
            }
            catch (Exception e)
            {
                Reload();
                ShowToast("Couldn't clean up the library: " + e.Message);
                return [];
            }
        }
        Reload();
        ShowToast("Deleted " + string.Join(", ", done));
        return [];
    }

    /// Asks before deleting pickups from the library (Mac: LibraryDeleteSheet), then deletes them.
    public async Task<bool> ConfirmAndDeleteFromLibrary(IReadOnlyList<PickupView> pickups)
    {
        if (pickups.Count == 0) return false;
        var captures = pickups.Sum(v => v.Captures.Count);
        var title = $"Delete {pickups.Count} pickup{(pickups.Count == 1 ? "" : "s")} from the library?";
        var message = $"Removes {(pickups.Count == 1 ? "this pickup" : "these pickups")}, {captures} capture{(captures == 1 ? "" : "s")}, "
            + "notes and construction details from Pickup Lab. A backup is taken first, so you can undo this from Settings > Maintenance > Restore. "
            + "Files on the Tonefinder are not touched, and a later sync won't bring these back.";
        var lines = pickups.Select(v => $"{v.Name}  ·  {string.Join(", ", v.Captures.Select(c => c.FileName))}").ToList();
        if (Dialogs.ConfirmLibraryDelete(title, message, lines) is not { } trashRaw) return false;
        await DeleteFromLibrary(pickups.Select(v => v.Id).ToList(), trashRaw);
        return true;
    }

    // MARK: Updates

    /// Ask about new updates, unless the user is mid-edit: then a toast says so and the prompt waits.
    public void OfferUpdates(IReadOnlyList<PendingUpdate> us)
    {
        if (us.Count == 0) return;
        if (BusyEditing)
        {
            ShowToast($"Data change detected on {FileList(us)}. Review it on the Updates page when you're ready.");
            return;
        }
        if (_updatePromptShowing || _firmwarePromptShowing) return; // the update message offers these when it closes
        _updatePromptShowing = true;
        // After the current sync has finished, so the prompt never holds a sync open.
        _ = Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
        {
            try
            {
                var choice = Dialogs.AskAboutUpdates($"Data change detected on {FileList(us)}. Accept update?", UpdateMessage(us),
                    us.Count == 1 ? "Accept update" : "Accept updates");
                // Only those still waiting (another window or sync may have handled some).
                var ids = us.Select(u => u.Id).Where(id => Updates.Pending.Any(p => p.Id == id)).ToList();
                if (choice == UpdatePromptChoice.Accept) await AcceptUpdates(ids);
                else if (choice == UpdatePromptChoice.Review) Section = AppSection.Updates;
            }
            finally { _updatePromptShowing = false; }
        }, DispatcherPriority.Background);
    }

    public static string FileList(IReadOnlyList<PendingUpdate> us)
    {
        var names = us.Select(u => u.FileName.Replace(".txt", "")).ToList();
        return names.Count <= 2 ? string.Join(" and ", names) : $"{names.Count} files";
    }

    static string UpdateMessage(IReadOnlyList<PendingUpdate> us)
    {
        var lines = new List<string>
        {
            "The Tonefinder has a changed copy of a capture already in your library. Accepting adds it as a new version of the same pickup and keeps your notes and details. Nothing changes until you accept.",
        };
        if (us.Count == 1)
        {
            var u = us[0];
            var shown = u.Changes.Take(4).Select(c => $"{c.Key}: {(c.Old.Length == 0 ? "blank" : c.Old)} → {(c.New.Length == 0 ? "blank" : c.New)}").ToList();
            if (shown.Count > 0) lines.Add(string.Join("\n", shown) + (u.Changes.Count > 4 ? $"\n…and {u.Changes.Count - 4} more" : ""));
            if (u.CurveChanged) lines.Add("The measured response curve has changed too.");
        }
        return string.Join("\n\n", lines);
    }

    public async Task AcceptUpdates(IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0) return;
        try
        {
            var store = Service.Store;
            var rule = Config.InGuitar;
            var r = await Task.Run(() => store.AcceptUpdates(ids, rule));
            Reload();
            ShowToast(AcceptMessage(r));
            // A copy that went missing is fetched from the device again and offered again.
            if (r.FetchAgain.Count > 0 && !Syncing) _ = RunSync(background: true);
        }
        catch (Exception e)
        {
            ShowToast("Couldn't apply the update: " + e.Message);
            Reload();
        }
    }

    /// Port of AppModel.acceptMessage.
    public static string AcceptMessage(AcceptResult r)
    {
        var parts = new List<string>();
        if (r.Applied > 0 || (r.AlreadyInLibrary == 0 && r.FetchAgain.Count == 0))
            parts.Add($"Applied {r.Applied} update{(r.Applied == 1 ? "" : "s")} as new capture versions");
        if (r.AlreadyInLibrary > 0)
            parts.Add($"{r.AlreadyInLibrary} {(r.AlreadyInLibrary == 1 ? "was" : "were")} already in the library");
        if (r.FetchAgain.Count > 0)
        {
            var names = r.FetchAgain.Select(n => n.Replace(".txt", "")).ToList();
            var list = names.Count <= 2 ? string.Join(" and ", names) : $"{names.Count} files";
            parts.Add($"The downloaded copy of {list} was missing, so it will be fetched from the device again");
        }
        return string.Join(". ", parts);
    }

    public async Task DismissUpdates(IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0) return;
        try
        {
            var store = Service.Store;
            await Task.Run(() => store.DismissUpdates(ids));
            Reload();
            ShowToast("Ignored. The library is unchanged");
        }
        catch (Exception e) { ShowToast(e.Message); }
    }
}
