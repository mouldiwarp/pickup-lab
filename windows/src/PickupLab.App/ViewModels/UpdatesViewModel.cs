using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

public sealed record UpdateChangeRow(string Key, string Old, string New)
{
    public bool OldBlank => Old.Length == 0;
    public bool NewBlank => New.Length == 0;
    public string OldText => OldBlank ? "(blank)" : Old;
    public string NewText => NewBlank ? "(blank)" : New;
}

/// One pending update (Mac: UpdateCard).
public sealed class UpdateCardViewModel
{
    public UpdateCardViewModel(PendingUpdate u, Library lib)
    {
        Id = u.Id;
        Title = $"Data change detected on {u.FileName}";
        var view = u.PickupId is { } pid ? lib.View(pid) : null;
        Detail = (view is not null ? $"Pickup: {view.Pickup.Name}" : "Pickup: not in the library")
            + $" · found by {u.Via} · {Fmt.Date(u.DetectedAt)}";
        Changes = u.Changes.Take(30).Select(c => new UpdateChangeRow(c.Key, c.Old, c.New)).ToList();
        More = u.Changes.Count > 30 ? $"…and {u.Changes.Count - 30} more" : null;
        CurveChanged = u.CurveChanged;
        FormattingOnly = u.Changes.Count == 0 && !u.CurveChanged;
    }

    public string Id { get; }
    public string Title { get; }
    public string Detail { get; }
    public IReadOnlyList<UpdateChangeRow> Changes { get; }
    public string? More { get; }
    public bool HasMore => More is not null;
    public bool CurveChanged { get; }
    public bool FormattingOnly { get; }
    public bool HasTable => !FormattingOnly;
}

/// Changed files held back for the user to accept or ignore (Mac: UpdatesView).
public sealed partial class UpdatesViewModel(AppViewModel app) : PageViewModel(app, AppSection.Updates)
{
    [ObservableProperty] private IReadOnlyList<UpdateCardViewModel> _cards = [];
    [ObservableProperty] private string _checkSummary = "";

    public bool IsEmpty => Cards.Count == 0;
    public bool ShowBulk => Cards.Count > 1;
    partial void OnCardsChanged(IReadOnlyList<UpdateCardViewModel> value)
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowBulk));
    }

    bool _watching;

    public override void OnShown()
    {
        if (!_watching)
        {
            _watching = true;
            App.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(AppViewModel.NextFullCheck) or nameof(AppViewModel.Config)) Summarise();
                if (e.PropertyName is nameof(AppViewModel.Syncing) or nameof(AppViewModel.FullChecking))
                    FullCheckCommand.NotifyCanExecuteChanged();
            };
        }
        Build();
    }

    public override void OnLibraryChanged()
    {
        if (ReferenceEquals(App.CurrentPage, this)) Build();
    }

    void Build()
    {
        var lib = App.Library;
        Cards = App.PendingUpdates.Select(u => new UpdateCardViewModel(u, lib)).ToList();
        Summarise();
    }

    void Summarise()
    {
        var parts = new List<string>
        {
            App.Updates.LastFullCheckAt is { Length: > 0 } at ? $"Last full check {Fmt.Date(at)}" : "No full check yet",
        };
        if (App.Config.FullCheckHours == 0) parts.Add("scheduled checks off");
        else if (App.NextFullCheck is { } n)
        {
            var c = CultureInfo.CurrentCulture;
            parts.Add($"next {n.ToString("d MMM yyyy", c)}, {n.ToString(c.DateTimeFormat.ShortTimePattern, c)}");
        }
        CheckSummary = string.Join(" · ", parts);
    }

    bool CanFullCheck() => !App.Syncing && App.DeviceConfigured;

    [RelayCommand(CanExecute = nameof(CanFullCheck))]
    Task FullCheck() => App.RunSync(full: true);

    [RelayCommand]
    Task Accept(string? id) => id is null ? Task.CompletedTask : App.AcceptUpdates([id]);

    [RelayCommand]
    Task Ignore(string? id) => id is null ? Task.CompletedTask : App.DismissUpdates([id]);

    [RelayCommand]
    Task AcceptAll() => App.AcceptUpdates(Cards.Select(c => c.Id).ToList());

    [RelayCommand]
    Task IgnoreAll() => App.DismissUpdates(Cards.Select(c => c.Id).ToList());
}
