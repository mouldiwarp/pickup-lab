using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

// Setting up a batch, and measuring it pickup by pickup (BatchMeasurementView.swift).

/// One construction detail for every pickup in the batch: a list, or free text (Turns).
public sealed partial class BatchDetailField(string id, string label) : ObservableObject
{
    public string Id { get; } = id;
    public string Label { get; } = label;
    /// Null for free text.
    [ObservableProperty] private IReadOnlyList<ChoiceItem>? _choices;
    [ObservableProperty] private string? _value = "";
    public string Text => (Value ?? "").Trim();
}

/// A line of "Previous batches".
public sealed partial class BatchListRow(AppViewModel app, BatchView b)
{
    public string Title => b.Title;
    public string Date { get; } = Fmt.Date(b.Batch.StartedAt);
    public BatchSummary Summary { get; } = new(b);
    public string Against { get; } = "against " + b.Batch.ReferenceName;
    public bool HasReport => b.Measured > 0;
    [RelayCommand] void Open() => app.OpenBatch(b.Id);
    [RelayCommand] Task Report() => app.OpenBatchReport(b);
}

public sealed partial class BatchSetupViewModel : PageViewModel
{
    /// The fields Tonefinder's batch page has.
    static readonly string[] ListFields = ["pickupType", "position", "magnetType", "wireAWG"];

    [ObservableProperty] private string? _referenceId;
    [ObservableProperty] private string _baseName;
    [ObservableProperty] private double _firstNumber;
    [ObservableProperty] private double _count;
    [ObservableProperty] private IReadOnlyList<BatchListRow> _previous = [];
    public IReadOnlyList<BatchDetailField> Details { get; }
    public IReadOnlyList<BatchDetailField> Lists { get; }
    public BatchDetailField Turns { get; } = new("turns", "Turns");
    int _suggested;

    public BatchRunner Run => App.BatchRunner;
    PickupView? Reference => App.Library.View(ReferenceId ?? "");

    public BatchSetupViewModel(AppViewModel app) : base(app, AppSection.BatchMeasurement)
    {
        (_referenceId, _baseName, _count) = (app.Ui.BatchReference, app.Ui.BatchBaseName, app.Ui.BatchCount);
        Lists = ListFields.Select(f => new BatchDetailField(f, app.Library.Options.Lists.FirstOrDefault(l => l.Id == f)?.Label ?? f)).ToList();
        Details = [.. Lists, Turns];
        foreach (var d in Details) d.Value = app.Ui.BatchDetails?.GetValueOrDefault(d.Id) ?? "";
        _firstNumber = _suggested = NextNumber;
        BuildLibrary();
        app.BatchRunner.PropertyChanged += (_, _) => Refresh();
    }

    public override void OnShown()
    {
        Refresh();
        _ = Run.CheckDevice();
    }

    public override void OnLibraryChanged()
    {
        BuildLibrary();
        SuggestNumber();
        Refresh();
    }

    void BuildLibrary()
    {
        Previous = App.Library.Batches.Select(b => new BatchListRow(App, b)).ToList();
        foreach (var d in Lists) BuildChoices(d, d.Text);
    }

    void BuildChoices(BatchDetailField d, string value)
    {
        var items = App.Library.Options.Lists.FirstOrDefault(l => l.Id == d.Id)?.Items.Where(i => !i.IsArchived || i.Value == value)
            .Select(i => new ChoiceItem(i.Value, i.Label)).ToList() ?? [];
        items.Insert(0, new ChoiceItem("", "Not set"));
        // From the reference, but not one of the list's choices.
        if (items.All(i => i.Value != value)) items.Add(new ChoiceItem(value, value));
        d.Choices = items;
        d.Value = value;
    }

    /// Carries on from the highest number already used with this name.
    int NextNumber
    {
        get
        {
            var used = App.Library.Captures.Where(c => c.FileName.StartsWith(BaseName, StringComparison.OrdinalIgnoreCase))
                .Select(c => int.TryParse(new string(c.FileName[BaseName.Length..].Take(3).ToArray()), out var n) ? n : 0);
            return Math.Min(used.DefaultIfEmpty(0).Max() + 1, 999);
        }
    }

    /// Leaves a number the user chose alone.
    void SuggestNumber()
    {
        var mine = (int)FirstNumber != _suggested;
        _suggested = NextNumber;
        if (!mine) FirstNumber = _suggested;
    }

    partial void OnReferenceIdChanged(string? value) { App.Ui.BatchReference = value ?? ""; App.Ui.Save(); Refresh(); }
    partial void OnBaseNameChanged(string value)
    {
        App.Ui.BatchBaseName = value;
        App.Ui.Save();
        FirstNumber = _suggested = NextNumber;
        Refresh();
    }
    partial void OnFirstNumberChanged(double value) => Refresh();
    partial void OnCountChanged(double value) { App.Ui.BatchCount = (int)Math.Round(value); App.Ui.Save(); Refresh(); }

    BatchPlan Plan => new()
    {
        ReferenceId = ReferenceId ?? "", BaseName = BaseName.Trim(), FirstNumber = (int)Math.Round(FirstNumber), Count = (int)Math.Round(Count),
        Details = Details.Where(d => d.Text.Length > 0).ToDictionary(d => d.Id, d => d.Text), Tolerances = App.Ui.Tolerances,
    };

    public string? NamesProblem => Plan is var p && p.NameProblem(App.Config.InGuitar) is { } bad ? bad
        : p.SpaceProblem(Run.DeviceFiles, App.Library.Captures.Select(c => c.FileName));
    public string Names => Plan.Names is { Count: > 1 } n ? $"{n[0]} to {n[^1]}" : Plan.Names.FirstOrDefault() ?? "";
    public string NamesNote => Run.DeviceFiles is null ? "They will be checked against the Tonefinder's files when it answers." : "None of these names is in use.";
    public string? Problem => App.FirmwareLocked ? null : Reference is not { } r ? "Choose a reference pickup."
        : !r.HasBench ? "The reference needs a bench measurement, not only one in a guitar."
        : App.Ui.Tolerances.Count == 0 ? "Give at least one parameter a tolerance." : null;
    public bool HasReference => Reference is not null;
    public bool CanStart => App.FirmwareUsable && NamesProblem is null && Problem is null && Run.DeviceReady && !Run.CheckingDevice;
    public Brush DeviceColor => ThemeColors.Brush(Run.DeviceReady ? ThemeColors.Ok : ThemeColors.Warn);
    public bool HasPrevious => Previous.Count > 0;

    public string ToleranceText
    {
        get
        {
            var all = App.Ui.Tolerances;
            var lines = QualityControl.RowOrder.Select(m => all.FirstOrDefault(t => t.Metric == m)).OfType<QcTolerance>().GroupBy(QualityControl.ToleranceText)
                .Select(g => $"{g.Key}: {string.Join(", ", g.Select(t => QualityControl.Label(t.Metric)))}").ToList();
            return lines.Count == 0 ? "No parameter has a tolerance yet." : string.Join("\n", lines);
        }
    }

    void Refresh()
    {
        foreach (var n in new[] { nameof(NamesProblem), nameof(Names), nameof(NamesNote), nameof(Problem), nameof(HasReference), nameof(CanStart),
                     nameof(DeviceColor), nameof(HasPrevious), nameof(ToleranceText), nameof(Run) }) OnPropertyChanged(n);
    }

    [RelayCommand] async Task Start() { if (CanStart && Reference is { } r) await Run.Start(Plan, r); }
    [RelayCommand] Task CheckDevice() => Run.CheckDevice();
    [RelayCommand] void CleanUp() => App.Dialogs.ShowBatchCleanup(new BatchCleanupViewModel(App, App.Library.Batches));
    [RelayCommand] void EditTolerances() => App.EditTolerances(ReferenceId ?? "");

    [RelayCommand]
    void CopyReference()
    {
        if (Reference is not { } r) return;
        foreach (var d in Lists) BuildChoices(d, r.Field(d.Id));
        Turns.Value = r.Field("turns");
    }

    [RelayCommand]
    void SaveTemplate()
    {
        App.Ui.BatchDetails = Plan.Details;
        App.Ui.Save();
        App.ShowToast("Saved. New batches will start with these details.");
    }
}

/// One square per pickup, coloured by its latest result.
public sealed record BatchSquare(string Number, Brush Fill, Brush Ink, Brush Border, bool Measured, string Spoken, IRelayCommand ShowCommand);

public sealed record BatchValueRow(string Label, string Help, string Reference, string Sample, string Deviation, Brush DeviationColor,
                                   double? Position, bool Failed, string Tolerance);

public sealed partial class BatchRunViewModel : PageViewModel
{
    public BatchRunner Run => App.BatchRunner;
    BatchView _batch;

    public BatchRunViewModel(AppViewModel app) : base(app, AppSection.BatchMeasurement)
    {
        _batch = Run.View!;
        Run.PropertyChanged += (_, _) => Refresh();
        Build();
    }

    public override void OnShown() => Refresh();
    public override void OnLibraryChanged() => Refresh();

    void Refresh()
    {
        if (Run.View is not { } b) return; // ended: another page shows
        _batch = b;
        Build();
        OnPropertyChanged(string.Empty);
    }

    public override string Title => _batch.Title;
    public string Reference => "Reference " + _batch.Batch.ReferenceName;
    public BatchSummary Summary { get; private set; } = null!;
    public string ToGo => $"{_batch.Count(null)} to go";
    public IReadOnlyList<BatchSquare> Squares { get; private set; } = [];
    public IReadOnlyList<BatchValueRow> Values { get; private set; } = [];
    public string ValuesTitle { get; private set; } = "";
    public bool ShowsEarlier { get; private set; }

    BatchView.Unit Current => _batch.Units[Run.Job?.Current ?? 0];
    BatchView.Attempt? Result => Current.Last;
    bool IsResult => Run.Phase == BatchPhase.Result;

    void Build()
    {
        Summary = new BatchSummary(_batch);
        var current = Run.Job?.Current ?? 0;
        Squares = _batch.Units.Select((u, i) => new BatchSquare(
            (_batch.Batch.Plan.FirstNumber + i).ToString(),
            ThemeColors.Brush(u.Verdict is { } v ? VerdictStyle.Of(v).Color : "#268E8E8E"),
            ThemeColors.Brush(u.Verdict is null ? ThemeColors.Steel : "#000000"),
            i == Run.Shown ? ThemeColors.Brush("#FFFFFF") : i == current ? ThemeColors.Brush(ThemeColors.Gold) : Brushes.Transparent,
            u.Last is not null, $"{u.Name}, {(u.Verdict is { } w ? VerdictStyle.Of(w).Label : "not measured")}",
            new RelayCommand(() => Run.Shown = i == current && IsResult ? null : i))).ToList();

        var shown = Run.Shown is { } s && s < _batch.Units.Count ? _batch.Units[s].Last : null;
        var attempt = shown ?? (IsResult ? Result : null);
        ShowsEarlier = shown is not null;
        ValuesTitle = shown is not null ? $"{shown.Run.Name} (earlier result)" : attempt is null ? "Measurements will appear here" : "Measurements";
        // Before the first result, the reference and tolerances with nothing beside them.
        var rows = attempt?.Result.Rows ?? _batch.Batch.Check(new BatchRun()).Rows;
        Values = rows.Select(r => new BatchValueRow(QualityControl.Label(r.Metric), Metric.Def(r.Metric).Help, Fmt.Metric(r.Metric, r.Reference),
            attempt is null ? "—" : Fmt.Metric(r.Metric, r.Measured), attempt is null ? "—" : Batch.DeviationText(r),
            ThemeColors.Brush(attempt is not null && r.Status == QcStatus.Fail ? ThemeColors.Error : ThemeColors.OffWhite),
            attempt is null ? null : r.Position, r.Status == QcStatus.Fail, r.Tolerance is { } t ? QualityControl.ToleranceText(t) : "")).ToList();
    }

    // MARK: the pickup on the bench

    public string Position => $"Pickup {(Run.Job?.Current ?? 0) + 1} of {_batch.Units.Count}";
    public string Name => Run.Job?.Pending?.Name ?? (IsResult ? Result?.Run.Name : Run.Job?.NextName) ?? Run.Job?.Unit.Name ?? "";
    public bool ShowReady => Run.Phase == BatchPhase.Ready;
    public bool ShowChecking => Run.Phase == BatchPhase.Checking;
    public bool ShowMeasuring => Run.Phase == BatchPhase.Measuring;
    public bool ShowProblem => Run.Phase == BatchPhase.Problem;
    public bool ShowResult => IsResult && Result is not null;
    public bool CanAct => !Run.Working;
    public bool CanPrimary => !Run.NeedsUpdate;

    QcResult? R => Result?.Result;
    public string Verdict => R is { } r ? VerdictStyle.Of(r.Verdict).Label : "";
    public string VerdictGlyph => R is { } r ? VerdictStyle.Of(r.Verdict).Glyph : "";
    public Brush VerdictColor => ThemeColors.Brush(R is { } r ? VerdictStyle.Of(r.Verdict).Color : ThemeColors.Steel);
    public string VerdictText => R switch
    {
        { Verdict: QcVerdict.Pass, Checked: 1 } => "The checked parameter is within tolerance.",
        { Verdict: QcVerdict.Pass } r => $"All {r.Checked} parameters are within tolerance.",
        { Verdict: QcVerdict.Fail } => "Outside tolerance:",
        _ => "Some values are missing, so it can't be passed:",
    };
    public string Reasons => R is { } r && r.Verdict != QcVerdict.Pass ? string.Join("\n", Batch.Reasons(r)) : "";

    public string PrimaryText => Run.Phase switch
    {
        BatchPhase.Problem => "Check again",
        BatchPhase.Result when _batch.Count(null) == 0 => "See batch summary",
        BatchPhase.Result => R?.Verdict switch { QcVerdict.Fail => "Keep as FAIL and continue", QcVerdict.Incomplete => "Keep and continue", _ => "Next pickup" },
        _ => "Measure",
    };
    public string Hint => !IsResult ? "Or press the space bar."
        : R?.Verdict == QcVerdict.Pass ? "Remove this pickup first. The space bar continues." : "Set this pickup aside if you keep it. The space bar continues.";

    [RelayCommand(AllowConcurrentExecutions = true)] Task Primary() => Run.Primary();
    [RelayCommand] void MeasureAgain() => Run.MeasureAgain();
    [RelayCommand] void StopWaiting() => Run.StopWaiting();
    [RelayCommand] void BackToCurrent() => Run.Shown = null;

    [RelayCommand]
    async Task End()
    {
        if (Run.Phase == BatchPhase.Problem && !App.Dialogs.Confirm("End the batch without this result?",
                $"The result of {Run.Job?.Pending?.Name ?? "this pickup"} hasn't arrived. If the Tonefinder saves it, Sync now brings it to your library, but it won't count in this batch."))
            return;
        await Run.Finish();
    }
}
