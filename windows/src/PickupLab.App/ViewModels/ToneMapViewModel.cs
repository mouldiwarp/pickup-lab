using CommunityToolkit.Mvvm.ComponentModel;
using PickupLab.App.Controls;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// An entry in a Tone Map axis picker. Separators are disabled, empty entries.
public sealed record AxisChoice(string Value, string Label, bool IsSeparator = false);

/// Tone Map: every pickup on a scatter chart of two measurements (ToneMapView in ExploreViews.swift).
public sealed partial class ToneMapViewModel : PageViewModel
{
    public const string OutputHelp = "Output is estimated from inductance (√L, as Neck / Bridge Pairing does), as a percentage of the library's median pickup. It doesn't include magnet strength.";
    public const string OutputLabel = "Output (% of library median, from inductance)";
    static readonly string[] ColourFields = ["pickupType", "position", "magnetType", "wireAWG", "magnetShape"];
    static readonly MetricKey[] LogKeys = [MetricKey.LoadedResonantHz, MetricKey.SelfResonantHz, MetricKey.InductanceResonanceHz];

    public IReadOnlyList<AxisChoice> XChoices { get; }
    public IReadOnlyList<AxisChoice> YChoices { get; }
    [ObservableProperty] private IReadOnlyList<AxisChoice> _colourChoices = [];

    /// "output", "metric:<MetricKey>" or "dna:<DnaAxis>". Output is the default.
    [ObservableProperty] private string _xAxis;
    [ObservableProperty] private string _yKey;
    [ObservableProperty] private string _colourField;
    [ObservableProperty] private IReadOnlyList<ScatterPoint> _points = [];
    [ObservableProperty] private string _xLabel = OutputLabel;
    [ObservableProperty] private string _yLabel = "";
    [ObservableProperty] private bool _xLog;
    [ObservableProperty] private bool _yLog;

    public ToneMapViewModel(AppViewModel app) : base(app, AppSection.ToneMap)
    {
        var x = new List<AxisChoice> { new("output", "Output"), new("-1", "", true) };
        x.AddRange(Metric.All.Select(m => new AxisChoice("metric:" + m.Key.Id(), m.Label)));
        x.Add(new AxisChoice("-2", "", true));
        x.AddRange(DnaAxes.All.Select(a => new AxisChoice("dna:" + a.Id(), "Tone DNA: " + a.Label())));
        XChoices = x;
        YChoices = Metric.All.Select(m => new AxisChoice(m.Key.Id(), m.Label)).ToList();

        // Stored choices that no longer exist fall back to the defaults.
        _xAxis = XChoices.Any(c => !c.IsSeparator && c.Value == app.Ui.ToneMapX) ? app.Ui.ToneMapX : "output";
        _yKey = YChoices.Any(c => c.Value == app.Ui.ToneMapY) ? app.Ui.ToneMapY : MetricKey.LoadedResonantHz.Id();
        _colourField = app.Ui.ToneMapColour;
        BuildColourChoices();
        Refresh();
    }

    public override void OnLibraryChanged()
    {
        BuildColourChoices();
        Refresh();
    }

    void BuildColourChoices() =>
        ColourChoices = App.Library.Options.Lists.Where(l => ColourFields.Contains(l.Id)).Select(l => new AxisChoice(l.Id, l.Label)).ToList();

    partial void OnXAxisChanged(string value)
    {
        if (XChoices.FirstOrDefault(c => c.Value == value) is not { IsSeparator: false }) return;
        App.Ui.ToneMapX = value;
        App.Ui.Save();
        Refresh();
    }

    partial void OnYKeyChanged(string value)
    {
        App.Ui.ToneMapY = value;
        App.Ui.Save();
        Refresh();
    }

    partial void OnColourFieldChanged(string value)
    {
        App.Ui.ToneMapColour = value;
        App.Ui.Save();
        Refresh();
    }

    static string Unit(MetricKey k) => Metric.Def(k).Unit is { Length: > 0 } u ? $" ({u})" : "";

    void Refresh()
    {
        var views = App.Library.Views;
        // Output: open-circuit voltage scales with turns and L ∝ turns², so √L tracks output
        // (the same proxy Neck / Bridge Pairing uses). Shown as % of the library's median pickup.
        var median = App.Library.OutputMedian;
        MetricKey? xKey = XAxis.StartsWith("metric:", StringComparison.Ordinal) ? MetricKeys.FromId(XAxis[7..]) : null;
        DnaAxis? dnaX = XAxis.StartsWith("dna:", StringComparison.Ordinal) ? DnaAxes.FromId(XAxis[4..]) : null;
        var yKey = MetricKeys.FromId(YKey) ?? MetricKey.LoadedResonantHz;

        var pts = new List<ScatterPoint>();
        foreach (var v in views)
        {
            double? x = xKey is { } xk ? v.Primary.Metrics[xk]
                : dnaX is { } a ? v.Dna[a]
                : v.Primary.Metrics.InductanceH is { } l && l > 0 ? 100 * Math.Sqrt(l) / median : null;
            if (x is not { } xv || v.Primary.Metrics[yKey] is not { } yv) continue;
            var g = v.Field(ColourField);
            pts.Add(new ScatterPoint(v.Id, v.Name, xv, yv, g.Length == 0 ? "Unknown" : g, v.Primary.InGuitar));
        }
        XLog = xKey is { } k1 && LogKeys.Contains(k1);
        YLog = LogKeys.Contains(yKey);
        XLabel = xKey is { } k2 ? Metric.Def(k2).Label + Unit(k2) : dnaX?.Label() ?? OutputLabel;
        YLabel = Metric.Def(yKey).Label + Unit(yKey);
        Points = pts;
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyMessage));
    }

    /// Shown instead of an empty chart (Mac: ToneMapView.toneMapEmptyMessage).
    public bool IsEmpty => Points.Count == 0;
    public string EmptyMessage => App.Library.Views.Count > 0
        ? "No pickup has values for both of these axes. Choose others above."
        : "The library is empty." + (App.SamplesHidden ? " Untick Hide sample data on the Library page to see the built-in sample pickups." : "");
}
