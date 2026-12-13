using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

public sealed record SnapshotRow(string Name, string Reason);

/// Settings → Maintenance (MaintenanceSettings in SettingsView.swift): import, rebuild, backup zips, snapshots.
public sealed partial class MaintenanceViewModel : ObservableObject
{
    readonly AppViewModel _app;

    public MaintenanceViewModel(AppViewModel app)
    {
        _app = app;
        Backups = app.Backups;
        Refresh();
    }

    public BackupActions Backups { get; }
    public ObservableCollection<SnapshotRow> Snapshots { get; } = [];
    public bool HasSnapshots => Snapshots.Count > 0;

    public string DataHelp => "Rebuilding re-parses every raw file (useful after an app update). Pickup groupings, construction details and notes are kept. A backup is taken first.";
    public string BackupHelp => "Export saves one date-and-time-stamped .zip with your library database, dropdown lists, report records, logo, background and every raw capture file. Import compares a backup with your library and lets you choose, pickup by pickup, which copy to keep before anything changes.";

    [RelayCommand]
    public void Refresh()
    {
        Snapshots.Clear();
        try
        {
            var store = _app.Service.Store;
            foreach (var n in store.ListBackups()) Snapshots.Add(new SnapshotRow(n, store.BackupReason(n)));
        }
        catch (Exception) { } // no backups folder yet
        OnPropertyChanged(nameof(HasSnapshots));
    }

    [RelayCommand]
    async Task ImportFiles() { await Backups.ImportFiles(); Refresh(); }

    [RelayCommand]
    async Task Rebuild() { await Backups.Rebuild(); Refresh(); }

    [RelayCommand]
    async Task ExportBackup() { await Backups.ExportBackup(); Refresh(); }

    [RelayCommand]
    async Task ImportBackup() { await Backups.ChooseBackupToImport(); Refresh(); }

    [RelayCommand]
    async Task Restore(SnapshotRow? row)
    {
        if (row is null) return;
        await Backups.Restore(row.Name);
        Refresh();
    }

    [RelayCommand]
    void ShowBackupsFolder()
    {
        var dir = _app.Service.Paths.Backups;
        try { Directory.CreateDirectory(dir); } catch (Exception) { }
        _app.Dialogs.OpenFolder(dir);
    }
}
