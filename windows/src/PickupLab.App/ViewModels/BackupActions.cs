using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using PickupLab.App.Services;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// Backup zips and housekeeping (BackupViews.swift and AppModel's import / rebuild / restore).
/// Shared by Settings → Maintenance and the PICKUPLAB_OPEN_BACKUP launch hook. Store work runs off the UI thread;
/// Store holds its own lock, so it never interleaves with a sync.
public sealed partial class BackupActions(AppViewModel app) : ObservableObject
{
    [ObservableProperty] private bool _busy;

    Store Store => app.Service.Store;
    DataPaths Paths => app.Service.Paths;

    /// "Version 1.2.3" → "1.2.3", as the Mac writes into the manifest.
    string AppVersionNumber => app.AppVersion.StartsWith("Version ", StringComparison.Ordinal) ? app.AppVersion[8..] : app.AppVersion;

    /// Save a date-and-time-stamped backup zip where the user chooses (the backups folder by default).
    public async Task ExportBackup()
    {
        try { Directory.CreateDirectory(Paths.Backups); } catch (Exception) { }
        var path = app.Dialogs.PickSaveFile("Backup (*.zip)|*.zip", Paths.Backups, Store.BackupFileName());
        if (path is null) return;
        Busy = true;
        try
        {
            var version = AppVersionNumber;
            var m = await Task.Run(() => Store.ExportBackup(path, version));
            app.ShowToast($"Backup saved: {Path.GetFileName(path)} ({m.Pickups} pickups, {m.Captures} captures)");
            Shell.Reveal(path);
        }
        catch (Exception e) { app.ShowToast("Backup failed: " + e.Message); }
        finally { Busy = false; }
    }

    /// Pick a backup zip and compare it with the library. Opens the review window; nothing changes yet.
    public async Task ChooseBackupToImport()
    {
        var path = app.Dialogs.PickFile("Pickup Lab backup (*.zip)|*.zip", Paths.Backups);
        if (path is not null) await OpenBackupForImport(path);
    }

    public async Task OpenBackupForImport(string path)
    {
        Busy = true;
        BackupContents? b = null;
        BackupMergePlan plan;
        try
        {
            b = await Task.Run(() => Store.OpenBackup(path));
            var opened = b;
            plan = await Task.Run(() => Store.PlanImport(opened));
        }
        catch (Exception e)
        {
            if (b is not null) Store.Discard(b);
            app.ShowToast("Couldn't open the backup: " + e.Message);
            return;
        }
        finally { Busy = false; }

        if (plan.IsEmpty)
        {
            Store.Discard(b);
            app.ShowToast($"Nothing to import: your library already has everything in {Path.GetFileName(path)}");
            return;
        }
        try
        {
            var review = new ImportBackupViewModel(b, plan, app.Library.Options);
            if (!app.Dialogs.ShowImportBackup(review)) return;
            Busy = true;
            var choices = review.Choices();
            var restore = review.RestoreIds();
            var r = await Task.Run(() => Store.ApplyBackup(b, choices, restore));
            app.ShowToast($"Imported {b.FileName}: {r.Summary}");
            app.Reload();
        }
        catch (Exception e)
        {
            app.ShowToast("Import failed, nothing was changed after the safety backup: " + e.Message);
        }
        finally
        {
            Store.Discard(b);
            Busy = false;
        }
    }

    public async Task ImportFiles()
    {
        var files = app.Dialogs.PickFiles("Tonefinder captures (*.txt)|*.txt|All files (*.*)|*.*", null);
        if (files is not { Count: > 0 }) return;
        Busy = true;
        try
        {
            var rule = app.Config.InGuitar;
            var r = await Task.Run(() => Store.ImportFiles(files, rule));
            app.ShowToast($"Imported {r.Added}, already known {r.Skipped}" + (r.Errors.Count == 0 ? "" : $", {r.Errors.Count} failed"));
            app.Reload();
        }
        catch (Exception e) { app.ShowToast(e.Message); }
        finally { Busy = false; }
    }

    public async Task Rebuild()
    {
        if (!app.Dialogs.Confirm("Rebuild the library from raw files?",
                "Rebuilding re-parses every raw file (useful after an app update). Pickup groupings, construction details and notes are kept. A backup is taken first."))
            return;
        Busy = true;
        try
        {
            var rule = app.Config.InGuitar;
            var r = await Task.Run(() => Store.ReimportFromRaw(rule));
            app.ShowToast($"Rebuilt {r.Captures} captures from {r.Files} raw files" + (r.Errors > 0 ? $" ({r.Errors} errors)" : ""));
            app.Reload();
        }
        catch (Exception e) { app.ShowToast(e.Message); }
        finally { Busy = false; }
    }

    /// Restore a snapshot of db/ and config/ (the current state is snapshotted first). Returns true if it ran.
    public async Task<bool> Restore(string name)
    {
        if (!app.Dialogs.Confirm($"Restore {name}?",
                "Replaces the current library database and dropdown lists with this snapshot. The current state is backed up first, and raw files are untouched."))
            return false;
        Busy = true;
        try
        {
            await Task.Run(() => Store.RestoreBackup(name));
            app.ShowToast($"Restored {name}");
            app.Reload();
            return true;
        }
        catch (Exception e) { app.ShowToast(e.Message); return false; }
        finally { Busy = false; }
    }
}
