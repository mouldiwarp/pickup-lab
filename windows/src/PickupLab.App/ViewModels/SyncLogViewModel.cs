using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// One row of the Sync Log, with its text worked out once.
public sealed record SyncLogRow(string When, string Message, string State, string Glyph, int Listed, int Downloaded, string Files, string Errors)
{
    public string? FilesTip => Files.Length == 0 ? null : Files;
    public string? ErrorsTip => Errors.Length == 0 ? null : Errors;
}

/// Every sync, full check and device delete, newest first (Mac: SyncLogView).
public sealed partial class SyncLogViewModel(AppViewModel app) : PageViewModel(app, AppSection.SyncLog)
{
    [ObservableProperty] private IReadOnlyList<SyncLogRow> _rows = [];
    public bool IsEmpty => Rows.Count == 0;
    bool _stale = true;

    public override void OnLibraryChanged()
    {
        _stale = true;
        if (ReferenceEquals(App.CurrentPage, this)) Build();
    }

    public override void OnShown() { if (_stale) Build(); }

    void Build()
    {
        _stale = false;
        var lib = App.Library;
        var names = lib.Captures.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().FileName);
        Rows = lib.SyncLog.Select(e =>
        {
            var files = e.Deleted is { } d ? "Deleted: " + string.Join(", ", d)
                : string.Join(", ", e.NewCaptures.Select(id => names.GetValueOrDefault(id)).Where(n => n is not null));
            var state = e.Ok ? "ok" : e.Offline == true ? "offline" : "error";
            var glyph = e.Ok ? "" : e.Offline == true ? "" : ""; // CheckMark / NetworkOffline / Warning
            return new SyncLogRow(Fmt.Date(e.At), e.Message, state, glyph, e.Listed, e.Downloaded.Count, files, string.Join("; ", e.Errors));
        }).ToList();
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    void ShowRawFiles() => App.Dialogs.OpenFolder(App.Service.Paths.Raw);
}
