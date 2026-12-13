using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Controls;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// A pickup in the Compare legend: colour dot, name, IN GUITAR when the drawn curve is in-guitar, × to remove.
public sealed record CompareChip(string Id, string Name, Brush Color, bool InGuitar, ICommand Remove, ICommand Open);

/// One column heading of the measurements table, in the pickup's series colour.
public sealed record CompareHeader(string Name, Brush Color);

/// One value in the measurements table. Arrow is "↑" (highest), "↓" (lowest) or "".
public sealed record CompareCell(string Text, string Arrow, string? ArrowHelp)
{
    public bool HasArrow => Arrow.Length > 0;
}

public sealed record CompareMetricRow(string Label, string Help, IReadOnlyList<CompareCell> Cells);

/// Compare: up to 6 pickups, overlaid responses, Tone DNA radar and a measurements table (CompareView in ExploreViews.swift).
public sealed partial class CompareViewModel : PageViewModel
{
    /// Rows of the measurements table (MetricTable.keys on the Mac).
    public static readonly MetricKey[] TableKeys =
    [
        MetricKey.Resistance20C, MetricKey.InductanceH, MetricKey.CapacitancePf, MetricKey.SelfResonantHz,
        MetricKey.SelfResonantPeakDb, MetricKey.LoadedResonantHz, MetricKey.LoadedResonantPeakDb, MetricKey.QUnloaded,
        MetricKey.QLoaded, MetricKey.LoadedPeakLossDb, MetricKey.TemperatureC,
    ];

    public const string EstimatedNote = "Dashed: estimated by Pickup Lab from the frequency response, not a Tonefinder rating.";

    [ObservableProperty] private IReadOnlyList<ChoiceItem> _choices = [];
    /// "Add pickup" picker; picking toggles the pickup into Compare and the picker goes back to "Choose…".
    [ObservableProperty] private string? _addingId = "";
    [ObservableProperty] private bool _unloaded;
    [ObservableProperty] private bool _normalise = true;
    [ObservableProperty] private bool _delta;
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private bool _canDelta;
    /// Peak labels on the chart: not for difference curves, where the highest point isn't a resonance.
    [ObservableProperty] private bool _curvePeaks = true;
    [ObservableProperty] private IReadOnlyList<CompareChip> _chips = [];
    [ObservableProperty] private string _chartTitle = "Frequency response";
    [ObservableProperty] private string _yLabel = "dB re 1 kHz";
    [ObservableProperty] private IReadOnlyList<BodeSeries> _series = [];
    [ObservableProperty] private IReadOnlyList<RadarEntry> _radar = [];
    [ObservableProperty] private bool _anyEstimated;
    [ObservableProperty] private IReadOnlyList<CompareHeader> _headers = [];
    [ObservableProperty] private IReadOnlyList<CompareMetricRow> _rows = [];
    [ObservableProperty] private bool _showMarkerKey;

    public bool Loaded
    {
        get => !Unloaded;
        set => Unloaded = !value;
    }

    public CompareViewModel(AppViewModel app) : base(app, AppSection.Compare)
    {
        app.CompareIds.CollectionChanged += (_, _) => Refresh();
        Choices = Explore.PickupChoices(app.Library);
        Refresh();
    }

    public override void OnLibraryChanged()
    {
        Choices = Explore.PickupChoices(App.Library);
        Refresh();
    }

    public override void OnShown() => Refresh();

    partial void OnAddingIdChanged(string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        App.ToggleCompare(value);
        Explore.Later(() => AddingId = "");
    }

    partial void OnUnloadedChanged(bool value)
    {
        OnPropertyChanged(nameof(Loaded));
        Refresh();
    }

    partial void OnNormaliseChanged(bool value) => Refresh();
    partial void OnDeltaChanged(bool value) => Refresh();

    [RelayCommand]
    void Clear() => App.CompareIds.Clear();

    List<PickupView> Views() => App.CompareIds.Select(App.Library.View).OfType<PickupView>().ToList();

    /// The capture to draw for the chosen curve kind.
    Capture? CurveCapture(PickupView v)
    {
        if (Unloaded) return v.Bench is { HasUnloaded: true } ? v.Bench : null;
        if (v.Bench is { HasLoaded: true } b) return b;
        return v.InGuitar;
    }

    bool UsesInGuitar(PickupView v) => CurveCapture(v)?.InGuitar == true;

    void Refresh()
    {
        var views = Views();
        IsEmpty = views.Count == 0;
        CanDelta = views.Count >= 2;
        var delta = Delta && views.Count >= 2;
        CurvePeaks = !delta;

        Chips = views.Select((v, i) => new CompareChip(v.Id, v.Name, ThemeColors.Brush(Explore.Series(i)), UsesInGuitar(v),
            new RelayCommand(() => App.ToggleCompare(v.Id)), new RelayCommand(() => App.OpenPickup(v.Id)))).ToList();
        ChartTitle = delta ? $"Difference from {views[0].Name}" : "Frequency response";
        YLabel = delta ? "Δ dB" : Normalise ? "dB re 1 kHz" : "dB";
        Series = BuildSeries(views, delta);

        Radar = views.Select((v, i) => new RadarEntry(v.Dna, Explore.Series(i), v.DnaSource == DnaSource.Estimated)).ToList();
        AnyEstimated = views.Any(v => v.DnaSource == DnaSource.Estimated);

        Headers = views.Select((v, i) => new CompareHeader(v.Name, ThemeColors.Brush(Explore.Series(i)))).ToList();
        Rows = BuildRows(views);
        ShowMarkerKey = views.Count > 1;
    }

    List<BodeSeries> BuildSeries(List<PickupView> views, bool delta)
    {
        var kind = Unloaded ? CurveKind.Unloaded : CurveKind.Loaded;
        var grid = Curves.LogGrid(20, 20000, 220);
        double?[]? Curve(PickupView v)
        {
            if (CurveCapture(v) is not { } c) return null;
            var vals = Curves.Values(c.Data, kind);
            var ys = grid.Select(f => Curves.Sample(c.Data.Freq, vals, f)).ToArray();
            if (Normalise && Curves.Sample(c.Data.Freq, vals, 1000) is { } r)
                ys = ys.Select(y => y - r).ToArray();
            return ys;
        }
        var baseline = delta ? Curve(views[0]) : null;
        var list = new List<BodeSeries>();
        for (var i = 0; i < views.Count; i++)
        {
            if (Curve(views[i]) is not { } ys) continue;
            if (baseline is not null) ys = ys.Select((y, j) => y is { } a && baseline[j] is { } b ? a - b : (double?)null).ToArray();
            var pts = grid.Select((f, j) => (f, ys[j])).Where(p => p.Item2 is not null).Select(p => (p.f, p.Item2)).ToList();
            list.Add(new BodeSeries(views[i].Name, Explore.Series(i), pts, Dashed: UsesInGuitar(views[i])));
        }
        return list;
    }

    /// Highest and lowest are marked with arrows, not colour: the colours belong to the pickups.
    /// Like the Mac, they are found by comparing the formatted values, so equal-looking values are not marked.
    static List<CompareMetricRow> BuildRows(List<PickupView> views)
    {
        var rows = new List<CompareMetricRow>();
        foreach (var k in TableKeys)
        {
            var d = Metric.Def(k);
            var vals = views.Select(v => v.Primary.Metrics[k]).ToList();
            var present = vals.OfType<double>().ToList();
            if (present.Count == 0) continue;
            var maxText = d.Format(present.Max());
            var minText = d.Format(present.Min());
            var spread = present.Count > 1 && maxText != minText;
            var cells = vals.Select(v =>
            {
                var text = d.Format(v);
                var hi = spread && v is not null && text == maxText;
                var lo = spread && v is not null && text == minText;
                return new CompareCell(text, hi ? "↑" : lo ? "↓" : "",
                    hi ? Tips.CompareHighest : lo ? Tips.CompareLowest : null);
            }).ToList();
            rows.Add(new CompareMetricRow(d.Label, d.Help, cells));
        }
        return rows;
    }
}
