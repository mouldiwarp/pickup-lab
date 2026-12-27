using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// How a Quality Control result looks everywhere: PASS / FAIL / INCOMPLETE, an icon and a colour (QcVerdict in
/// BatchViews.swift).
public static class VerdictStyle
{
    public static (string Label, string Glyph, string Color) Of(QcVerdict v) => v switch
    {
        QcVerdict.Pass => ("PASS", "\uE73E", ThemeColors.Ok),
        QcVerdict.Fail => ("FAIL", "\uE711", ThemeColors.Error),
        _ => ("INCOMPLETE", "\uE9CE", ThemeColors.Warn),
    };
}

/// "11 pass", with its icon and colour.
public sealed record BatchCount(string Text, string Glyph, Brush Color);

/// What the list of batches and the batch's own page both show about a batch.
public sealed class BatchSummary(BatchView b)
{
    public string Title { get; } = b.Title;
    public IReadOnlyList<QcVerdict?> Verdicts { get; } = b.Units.Select(u => u.Verdict).ToList();
    /// Leaves out results nobody has.
    public IReadOnlyList<BatchCount> Counts { get; } = new[] { QcVerdict.Pass, QcVerdict.Fail, QcVerdict.Incomplete }
        .Where(v => b.Count(v) > 0).Select(v =>
        {
            var (label, glyph, color) = VerdictStyle.Of(v);
            return new BatchCount($"{b.Count(v)} {label.ToLowerInvariant()}", glyph, ThemeColors.Brush(color));
        }).ToList();
    public bool NothingMeasured { get; } = b.Measured == 0;
}

/// A line of the master's table: the master's value, the tolerance and how the batch did.
public sealed record BatchParameterRow(string Label, string Help, string Master, string Tolerance, string Average, string Failed, Brush FailedColor);

/// A row of the spread chart: one reading, with a dot for each pickup.
public sealed record BatchSpread(string Label, string Help, string Range, double? Mean, double Extent, string Description, IReadOnlyList<BatchSpreadDot> Points);
public sealed record BatchSpreadDot(double Position, bool Failed, string Tip);

public sealed record BatchFilter(string Id, string Label);

/// One line of the pickup list: a pickup's latest result, or one of its measurements when it was retested.
public sealed partial class BatchLine(AppViewModel app, string name, BatchView.Attempt? attempt, bool latest, string reasons) : ObservableObject
{
    readonly (string Label, string Glyph, string Color)? _style = attempt is null ? null : VerdictStyle.Of(attempt.Result.Verdict);

    public string? PickupId { get; } = attempt?.PickupId is { } id && app.Library.View(id) is not null ? id : null;
    public string Name { get; } = name;
    public bool IsMeasurement => !latest;
    public bool Measured => attempt is not null;
    public string Verdict => _style?.Label ?? "Not measured";
    public string Glyph => _style?.Glyph ?? "";
    public Brush Color => ThemeColors.Brush(_style?.Color ?? ThemeColors.Steel);
    public string Reasons { get; } = reasons;
    public string Date { get; } = attempt is null ? "" : Fmt.Date(attempt.Run.MeasuredAt);
    public bool CanOpen => PickupId is not null;
    /// Measured, but the pickup was deleted from the library since.
    public bool Gone => Measured && !CanOpen;

    public string CompareLabel => PickupId is { } p && app.InCompare(p) ? "Remove from Compare" : "Add to Compare";
    public string ReportLabel => PickupId is { } p && app.InReport(p) ? "Remove from Report" : "Add to Report";
    public void RefreshLabels() { OnPropertyChanged(nameof(CompareLabel)); OnPropertyChanged(nameof(ReportLabel)); }

    /// Leaves the batch page underneath, so Back returns to it.
    [RelayCommand] void Open() { if (PickupId is { } p) app.SelectedPickupId = p; }
    [RelayCommand] void ToggleCompare() => app.ToggleCompare(PickupId);
    [RelayCommand] void ToggleReport() => app.ToggleReport(PickupId);
}

/// One pickup of the batch, with every measurement under it when it was retested.
public sealed record BatchUnitRow(IReadOnlyList<BatchLine> Lines);

/// A batch's page: the master, and every pickup with its results and retests (BatchDetailView in BatchViews.swift).
public sealed partial class BatchDetailViewModel : PageViewModel
{
    BatchView _batch;
    public string BatchId => _batch.Id;
    public override string Title => _batch.Title;

    [ObservableProperty] private BatchSummary _summary;
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private string _masterName = "";
    [ObservableProperty] private bool _hasMaster;
    [ObservableProperty] private bool _canReport;
    /// "Outside tolerance most often: …", or "".
    [ObservableProperty] private string _commonFailures = "";
    [ObservableProperty] private bool _hasPassed;
    /// One batch is measured at a time.
    public bool CanStartNew => App.BatchRunner.Job is null;
    public bool CanContinue => CanStartNew && _batch.Count(null) > 0;
    [ObservableProperty] private IReadOnlyList<BatchParameterRow> _parameters = [];
    [ObservableProperty] private IReadOnlyList<BatchSpread> _spreads = [];
    [ObservableProperty] private IReadOnlyList<BatchFilter> _filters = [];
    [ObservableProperty] private BatchFilter? _filter;
    [ObservableProperty] private IReadOnlyList<BatchUnitRow> _units = [];

    bool _loading;

    public BatchDetailViewModel(AppViewModel app, BatchView batch) : base(app, AppSection.BatchMeasurement)
    {
        _batch = batch;
        _summary = new BatchSummary(batch);
        Load();
    }

    public override void OnLibraryChanged()
    {
        if (App.Library.Batch(BatchId) is not { } b) return;
        _batch = b;
        Load();
    }

    public override void OnShown() { OnPropertyChanged(nameof(CanStartNew)); OnPropertyChanged(nameof(CanContinue)); }

    void Load()
    {
        var b = _batch;
        Summary = new BatchSummary(b);
        Subtitle = $"Batch · {Fmt.Date(b.Batch.StartedAt)} · {b.CountText}";
        MasterName = b.Batch.ReferenceName;
        HasMaster = App.Library.View(b.ReferencePickupId ?? "") is not null;
        CanReport = b.Measured > 0;
        HasPassed = b.Count(QcVerdict.Pass) > 0;
        CommonFailures = b.CommonFailuresText;
        OnShown();
        // The batch's tolerances in the Quality Control page's order.
        Parameters = QualityControl.RowOrder.Select(m => b.Batch.Plan.Tolerances.FirstOrDefault(t => t.Metric == m)).OfType<QcTolerance>().Select(t =>
        {
            var def = Metric.Def(t.Metric);
            var failed = b.Failures(t.Metric);
            return new BatchParameterRow(QualityControl.Label(t.Metric), def.Help, def.Format(b.Batch.ReferenceMetrics[t.Metric]),
                QualityControl.ToleranceText(t), def.Format(b.Mean(t.Metric)), failed == 0 ? "—" : failed.ToString(),
                ThemeColors.Brush(failed == 0 ? ThemeColors.Steel : ThemeColors.Error));
        }).ToList();

        var spreads = b.Spreads();
        var extent = BatchView.ChartExtent(spreads);
        Spreads = spreads.Select(s =>
        {
            var def = Metric.Def(s.Metric);
            var range = $"{def.Format(s.Low)} to {def.Format(s.High)}";
            return new BatchSpread(QualityControl.Label(s.Metric), def.Help, range, s.Mean, extent,
                $"{QualityControl.Label(s.Metric)}: {s.Points.Count(p => p.Failed)} of {s.Points.Count} outside tolerance, {range}",
                s.Points.Select(p => new BatchSpreadDot(p.Position, p.Failed, $"{p.Name}: {def.Format(p.Value)}")).ToList());
        }).ToList();

        var filters = new List<BatchFilter> { new("all", $"All {b.Units.Count}") };
        foreach (var (v, name) in new[] { (QcVerdict.Pass, "Passed"), (QcVerdict.Fail, "Failed"), (QcVerdict.Incomplete, "Incomplete") })
            if (b.Count(v) > 0) filters.Add(new BatchFilter(v.ToString(), $"{name} {b.Count(v)}"));
        if (b.Count(null) > 0) filters.Add(new BatchFilter("none", $"Not measured {b.Count(null)}"));
        // A filter can lose its last pickup while the page is open (a backup import), so fall back to all.
        var current = filters.FirstOrDefault(f => f.Id == Filter?.Id) ?? filters[0];
        _loading = true;
        Filters = filters;
        Filter = current;
        _loading = false;
        BuildUnits();
        OnPropertyChanged(nameof(Title));
    }

    partial void OnFilterChanged(BatchFilter? value) { if (!_loading && value is not null) BuildUnits(); }

    void BuildUnits() => Units = _batch.Units.Where(u => (Filter?.Id ?? "all") switch
    {
        "all" => true,
        "none" => u.Verdict is null,
        var id => u.Verdict?.ToString() == id,
    }).Select(Row).ToList();

    BatchUnitRow Row(BatchView.Unit u)
    {
        if (u.Last is not { } last) return new BatchUnitRow([new BatchLine(App, u.Name, null, latest: true, "")]);
        static string Reasons(BatchView.Attempt a) => string.Join(" · ", Batch.Reasons(a.Result));
        var why = Reasons(last);
        var lines = new List<BatchLine>
        {
            new(App, u.Name, last, latest: true, u.Attempts.Count > 1 && why.Length == 0 ? $"Passed on measurement {u.Attempts.Count}" : why),
        };
        if (u.Attempts.Count > 1)
            lines.AddRange(u.Attempts.Select((a, i) => new BatchLine(App, $"Measurement {i + 1}", a, latest: false, Reasons(a))));
        return new BatchUnitRow(lines);
    }

    [RelayCommand] void Back() => App.SelectedBatchId = null;
    [RelayCommand] void OpenMaster() { if (HasMaster) App.SelectedPickupId = _batch.ReferencePickupId; }
    [RelayCommand] void Continue() => App.BatchRunner.CarryOn(_batch);
    [RelayCommand] void StartNew() => App.ShowBatches();
    [RelayCommand] void Labels() => App.OpenBatchLabels(BatchId);
    [RelayCommand] Task ExportReport() => App.ExportBatchReport(_batch);
    [RelayCommand] void CleanUp() => App.Dialogs.ShowBatchCleanup(new BatchCleanupViewModel(App, [_batch]));
    [RelayCommand] void Reports() => App.OpenBatchReports(BatchId);
}
