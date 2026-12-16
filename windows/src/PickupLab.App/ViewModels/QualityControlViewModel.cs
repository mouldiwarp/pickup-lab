using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Services;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// One measurement row. The tolerance fields stay the same objects while you edit, so a text box keeps its focus;
/// the comparison columns are updated in place.
public sealed partial class QcRowViewModel : ObservableObject
{
    readonly QualityControlViewModel _owner;
    public MetricKey Metric { get; }
    public string Label { get; }
    public string Help { get; }
    /// Unit shown for an absolute tolerance (resistance is entered in kΩ) and the factor from stored units.
    public string AbsoluteUnit { get; }
    readonly double _absScale;

    [ObservableProperty] private string _reference = "—";
    [ObservableProperty] private string _measured = "—";
    [ObservableProperty] private string _deviation = "—";
    [ObservableProperty] private string _statusText = "—";
    [ObservableProperty] private string _statusColor = "#8E8E8E";
    [ObservableProperty] private string _deviationColor = "#E0E0E0";

    public QcRowViewModel(QualityControlViewModel owner, MetricKey metric)
    {
        _owner = owner;
        Metric = metric;
        var def = Core.Metric.Def(metric);
        Label = def.Label;
        Help = def.Help;
        (_absScale, AbsoluteUnit) = metric is MetricKey.Resistance20C or MetricKey.Resistance ? (1e-3, "kΩ")
            : (1, def.Unit.Length == 0 ? "abs" : def.Unit);
    }

    QcTolerance? Tol => _owner.Tolerances.FirstOrDefault(t => t.Metric == Metric);

    public bool IsChecked
    {
        get => Tol is not null;
        set
        {
            if (value == IsChecked) return;
            _owner.SetTolerance(Metric, value
                ? QualityControl.DefaultTolerances.FirstOrDefault(t => t.Metric == Metric) ?? new QcTolerance(Metric, QcToleranceKind.Percent, 5)
                : null);
        }
    }

    public double ToleranceValue
    {
        get => Tol is { } t ? t.Value * (t.Kind == QcToleranceKind.Absolute ? _absScale : 1) : 0;
        set
        {
            if (Tol is not { } t || value < 0) return;
            _owner.SetTolerance(Metric, t with { Value = value / (t.Kind == QcToleranceKind.Absolute ? _absScale : 1) });
        }
    }

    public bool IsPercent
    {
        get => Tol?.Kind != QcToleranceKind.Absolute;
        set { if (Tol is { } t) _owner.SetTolerance(Metric, t with { Kind = value ? QcToleranceKind.Percent : QcToleranceKind.Absolute }); }
    }

    public bool IsAbsolute { get => !IsPercent; set => IsPercent = !value; }

    internal void Update(QcRow row)
    {
        var def = Core.Metric.Def(Metric);
        Reference = def.Format(row.Reference);
        Measured = def.Format(row.Measured);
        Deviation = Format(row, def);
        (StatusText, StatusColor) = row.Status switch
        {
            QcStatus.Pass => ("✓ Pass", "#6FBF73"),
            QcStatus.Fail => ("✗ Fail", "#E0736A"),
            QcStatus.Missing => ("? No data", "#F0A020"),
            _ => ("—", "#8E8E8E"),
        };
        DeviationColor = row.Status == QcStatus.Fail ? "#E0736A" : "#E0E0E0";
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(ToleranceValue));
        OnPropertyChanged(nameof(IsPercent));
        OnPropertyChanged(nameof(IsAbsolute));
    }

    static string Format(QcRow row, MetricDef def)
    {
        if (row.Deviation is not { } d) return "—";
        var sign = d > 0 ? "+" : d < 0 ? "−" : "±";
        var amount = sign + def.Format(Math.Abs(d)).Replace("+", "");
        if (row.DeviationPercent is not { } p) return amount;
        return $"{amount}  ({(p > 0 ? "+" : p < 0 ? "−" : "")}{Fmt.Fixed(Math.Abs(p), 1)} %)";
    }
}

/// Quality Control: one pickup checked against a reference pickup (QualityControlView.swift).
/// Tolerances are saved with the window settings (ui-state.json), not in the data folder.
public sealed partial class QualityControlViewModel : PageViewModel
{
    [ObservableProperty] private List<ChoiceItem> _choices = [];
    [ObservableProperty] private string? _referenceId;
    [ObservableProperty] private string? _unitId;
    [ObservableProperty] private IReadOnlyList<QcRowViewModel> _rows = [];
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private string _verdict = "";
    [ObservableProperty] private string _verdictGlyph = "";
    [ObservableProperty] private string _verdictColor = "#8E8E8E";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _mixedSetups;
    [ObservableProperty] private bool _customTolerances;

    public List<QcTolerance> Tolerances { get; private set; } = [];

    public QualityControlViewModel(AppViewModel app) : base(app, AppSection.QualityControl)
    {
        Tolerances = Load();
        CustomTolerances = App.Ui.QcTolerances is not null;
        Choices = Explore.PickupChoices(app.Library);
        _referenceId = App.Ui.QcReference;
        _unitId = App.Ui.QcUnit;
        Refresh(rebuild: true);
    }

    public override void OnLibraryChanged()
    {
        Choices = Explore.PickupChoices(App.Library);
        Refresh(rebuild: true);
    }

    partial void OnReferenceIdChanged(string? value) { App.Ui.QcReference = value ?? ""; App.Ui.Save(); Refresh(rebuild: true); }
    partial void OnUnitIdChanged(string? value) { App.Ui.QcUnit = value ?? ""; App.Ui.Save(); Refresh(rebuild: true); }

    [RelayCommand]
    void Swap() => (ReferenceId, UnitId) = (UnitId, ReferenceId);

    [RelayCommand]
    void ResetTolerances()
    {
        App.Ui.QcTolerances = null;
        App.Ui.Save();
        Tolerances = [.. QualityControl.DefaultTolerances];
        CustomTolerances = false;
        Refresh(rebuild: false);
    }

    List<QcTolerance> Load() =>
        App.Ui.QcTolerances is { } saved
            ? saved.Select(s => MetricKeys.FromId(s.Metric) is { } k ? new QcTolerance(k, s.Kind, s.Value) : null)
                   .OfType<QcTolerance>().ToList()
            : [.. QualityControl.DefaultTolerances];

    internal void SetTolerance(MetricKey metric, QcTolerance? t)
    {
        var i = Tolerances.FindIndex(x => x.Metric == metric);
        if (t is null) { if (i >= 0) Tolerances.RemoveAt(i); }
        else if (i >= 0) Tolerances[i] = t;
        else Tolerances.Add(t);
        App.Ui.QcTolerances = Tolerances.Select(x => new QcToleranceState { Metric = x.Metric.Id(), Kind = x.Kind, Value = x.Value }).ToList();
        App.Ui.Save();
        CustomTolerances = true;
        Refresh(rebuild: false);
    }

    void Refresh(bool rebuild)
    {
        var lib = App.Library;
        if (lib.View(ReferenceId ?? "") is not { } reference || lib.View(UnitId ?? "") is not { } unit)
        {
            IsEmpty = true;
            Rows = [];
            return;
        }
        IsEmpty = false;
        var r = QualityControl.Compare(reference, unit, Tolerances);
        if (rebuild || Rows.Count != r.Rows.Count || Rows.Zip(r.Rows).Any(p => p.First.Metric != p.Second.Metric))
            Rows = r.Rows.Select(x => new QcRowViewModel(this, x.Metric)).ToList();
        foreach (var (vm, row) in Rows.Zip(r.Rows)) vm.Update(row);
        (Verdict, VerdictGlyph, VerdictColor) = r.Verdict switch
        {
            QcVerdict.Pass => ("Pass", "", "#6FBF73"),
            QcVerdict.Fail => ("Fail", "", "#E0736A"),
            _ => ("Incomplete", "", "#F0A020"),
        };
        Summary = $"{unit.Name} against {reference.Name}: {r.Passed} of {r.Checked} checked measurements within tolerance";
        MixedSetups = r.MixedSetups;
    }
}
