using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// One "What will change" line, shown only when its count is above zero.
public sealed record ImportSummaryRow(string Icon, string Text, bool Warning);

/// One differing field of a conflicting pickup.
public sealed partial class ConflictFieldRow(string label, string mine, string backup, ConflictRow owner) : ObservableObject
{
    public string Label { get; } = label;
    public string Mine { get; } = mine.Length == 0 ? "(blank)" : mine;
    public string Backup { get; } = backup.Length == 0 ? "(blank)" : backup;
    public bool MineChosen => !owner.UseBackup;
    public bool BackupChosen => owner.UseBackup;
    internal void Refresh()
    {
        OnPropertyChanged(nameof(MineChosen));
        OnPropertyChanged(nameof(BackupChosen));
    }
}

/// A pickup edited both here and in the backup: the user keeps one whole record.
public sealed partial class ConflictRow : ObservableObject
{
    public ConflictRow(PickupConflict c, OptionsConfig options, bool expanded)
    {
        Conflict = c;
        _useBackup = c.BackupIsNewer;
        IsExpanded = expanded;
        Fields = c.Changes.Select(ch => new ConflictFieldRow(
            options.Lists.FirstOrDefault(l => l.Id == ch.Field)?.Label ?? ch.Field, ch.Mine, ch.Backup, this)).ToList();
    }

    public PickupConflict Conflict { get; }
    public string Id => Conflict.Id;
    public string Name => Conflict.Mine.Name;
    public string Differences => $"· {Conflict.Changes.Count} difference{(Conflict.Changes.Count == 1 ? "" : "s")}";
    public string Newer => Conflict.BackupIsNewer ? "backup is newer" : "yours is newer";
    public string MineHeader => $"Your library (changed {Fmt.Date(Conflict.Mine.UpdatedAt)})";
    public string BackupHeader => $"Backup (changed {Fmt.Date(Conflict.Backup.UpdatedAt)})";
    public bool IsExpanded { get; set; }
    public IReadOnlyList<ConflictFieldRow> Fields { get; }

    [ObservableProperty] private bool _useBackup;

    public bool KeepMine
    {
        get => !UseBackup;
        set => UseBackup = !value;
    }

    partial void OnUseBackupChanged(bool value)
    {
        OnPropertyChanged(nameof(KeepMine));
        foreach (var f in Fields) f.Refresh();
    }

    public MergeChoice Choice => UseBackup ? MergeChoice.UseBackup : MergeChoice.KeepMine;
}

/// A capture deleted here that the backup still has; ticked ones come back.
public sealed partial class DeletedCaptureRow(Capture c) : ObservableObject
{
    public string Id { get; } = c.Id;
    public string Name { get; } = c.Name;
    public string Detail { get; } = $"{c.FileName} · v{c.Version}";
    [ObservableProperty] private bool _restore;
}

/// The Import backup review (ImportBackupSheet in BackupViews.swift). Nothing changes until the user clicks Import.
public sealed partial class ImportBackupViewModel : ObservableObject
{
    public ImportBackupViewModel(BackupContents backup, BackupMergePlan plan, OptionsConfig options)
    {
        FileName = backup.FileName;
        var m = backup.Manifest;
        MadeBy = $"Made {Fmt.Date(m.CreatedAt)} by Pickup Lab {m.AppVersion} · {m.Pickups} pickups, {m.Captures} captures, {m.RawFiles} raw files";

        var rows = new List<ImportSummaryRow>();
        void Row(string icon, int n, string noun, string text, bool warning = false, string plural = "s")
        {
            if (n > 0) rows.Add(new ImportSummaryRow(icon, $"{n} {noun}{(n == 1 ? "" : plural)} {text}", warning));
        }
        Row("", plan.NewPickups.Count, "new pickup", "added from the backup");
        Row("", plan.NewCaptures.Count, "new capture", "added, with their raw files");
        Row("\uE81E", plan.NewBatches.Count, "new batch", "added, with its results", plural: "es");
        Row("\uE81E", plan.UpdatedBatches.Count, "batch", "replaced: the backup has more measurements", plural: "es");
        Row("", plan.Conflicts.Count, "pickup", "edited differently: choose below", warning: true);
        Row("", plan.DeletedHere.Count, "capture", "you deleted here: stays deleted unless you tick Restore");
        Row("", plan.NewDropdownValues, "dropdown value", "added to your lists");
        Row("", plan.NewReportSpecs, "report record", "added");
        Row("", plan.IdenticalPickups, "pickup", "already identical: no change");
        Row("", plan.OnlyInLibrary, "pickup", "only in your library: kept");
        Summary = rows;

        Conflicts = plan.Conflicts.Select(c => new ConflictRow(c, options, plan.Conflicts.Count <= 3)).ToList();
        Deleted = plan.DeletedHere.Select(c => new DeletedCaptureRow(c)).ToList();
        foreach (var d in Deleted) d.PropertyChanged += (_, _) => OnPropertyChanged(nameof(RestoreAllLabel));
        NewPickups = string.Join(", ", plan.NewPickups.Select(p => p.Name));
    }

    public string FileName { get; }
    public string MadeBy { get; }
    public IReadOnlyList<ImportSummaryRow> Summary { get; }
    public IReadOnlyList<ConflictRow> Conflicts { get; }
    public IReadOnlyList<DeletedCaptureRow> Deleted { get; }
    public string NewPickups { get; }
    public bool HasConflicts => Conflicts.Count > 0;
    public bool HasDeleted => Deleted.Count > 0;
    public bool HasNewPickups => NewPickups.Length > 0;

    public string ConflictsHelp => "The same pickup was edited in both places. Measured values can't differ, so these are your own details. The whole pickup record comes from the copy you choose.";
    public string DeletedHelp => "These captures are in the backup but you deleted them here. They stay deleted unless you tick them.";
    public string FooterText => "A snapshot of your library is taken first, so Settings → Maintenance → Restore can undo this.";

    bool AllRestored => Deleted.All(d => d.Restore);
    public string RestoreAllLabel => AllRestored ? "Restore none" : "Restore all";

    [RelayCommand]
    void KeepAllMine() { foreach (var c in Conflicts) c.UseBackup = false; }

    [RelayCommand]
    void UseAllBackup() { foreach (var c in Conflicts) c.UseBackup = true; }

    [RelayCommand]
    void NewestWins() { foreach (var c in Conflicts) c.UseBackup = c.Conflict.BackupIsNewer; }

    [RelayCommand]
    void ToggleRestoreAll()
    {
        var value = !AllRestored;
        foreach (var d in Deleted) d.Restore = value;
    }

    public IReadOnlyDictionary<string, MergeChoice> Choices() => Conflicts.ToDictionary(c => c.Id, c => c.Choice);
    public IReadOnlySet<string> RestoreIds() => Deleted.Where(d => d.Restore).Select(d => d.Id).ToHashSet();

    /// Set by the window: closes it with the given result. (Cancel is the window's own IsCancel button.)
    public Action<bool>? Close { get; set; }

    [RelayCommand]
    void Import() => Close?.Invoke(true);
}
