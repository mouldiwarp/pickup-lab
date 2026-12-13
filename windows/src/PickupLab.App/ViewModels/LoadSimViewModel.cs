using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Controls;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

public sealed record BleedKindChoice(TrebleBleedKind Kind, string Label);

/// An entry of the "Typical values" picker; the first (no Bleed) is its title.
public sealed record BleedPresetChoice(string Name, TrebleBleed? Bleed);

public sealed record YRangeChoice(string Id, string Label, double Min, double Max);

/// A row of the table under the Load Simulator chart.
public sealed record SimRow(string Name, Brush Color, string Peak, string Level, string At3k);

/// Load Simulator: each pickup's response modelled from its R, L and C under a chosen guitar circuit
/// (LoadSimView and BleedSection in ExploreViews.swift).
public sealed partial class LoadSimViewModel : PageViewModel
{
    public const string WomanToneNote = "Near 0 the tone cap sits almost directly across the pickup and resonates with its inductance, so a lower, broader bump appears (the “woman tone” effect). This is real circuit behaviour, not a glitch.";
    public const string BleedFooter = "Fitted between the volume pot's input lug and wiper. Cap only passes treble round the pot as you turn down; a series resistor tames the brightness and keeps the sweep more even; adding a resistor across the cap lets some full-range signal through too.";
    public const string Caption = "Pickups come from Compare (or the first three in the library). Curves are modelled from each pickup's measured R, L and C, so pickups captured under different loads can be compared fairly. The volume pot is modelled as an audio-taper divider with the tone circuit on its input lug.";

    public static readonly IReadOnlyList<BleedKindChoice> BleedKinds = TrebleBleedKinds.All.Select(k => new BleedKindChoice(k, k.Label())).ToList();
    public static readonly IReadOnlyList<YRangeChoice> YRanges =
        [new("tight", "−24 to +24 dB", -24, 24), new("standard", "−48 to +24 dB", -48, 24), new("wide", "−72 to +24 dB", -72, 24)];

    /// Circuit edits made here; null = the defaults from Settings.
    LoadParams? _load;
    TrebleBleed _bleed = TrebleBleed.None;

    [ObservableProperty] private IReadOnlyList<ChoiceItem> _choices = [];
    [ObservableProperty] private string? _addingId = "";
    [ObservableProperty] private double _volumeKnob = 10;
    [ObservableProperty] private double _toneKnob = 10;
    [ObservableProperty] private bool _showWithoutBleed = true;
    [ObservableProperty] private YRangeChoice _yRange = YRanges[1];
    [ObservableProperty] private IReadOnlyList<BleedPresetChoice> _presets = [];
    [ObservableProperty] private BleedPresetChoice? _selectedPreset;
    [ObservableProperty] private IReadOnlyList<BodeSeries> _series = [];
    [ObservableProperty] private IReadOnlyList<PeakMarker> _peaks = [];
    [ObservableProperty] private IReadOnlyList<SimRow> _rows = [];
    [ObservableProperty] private bool _bleedActive;
    [ObservableProperty] private string _bleedLegend = "";

    public LoadSimViewModel(AppViewModel app) : base(app, AppSection.LoadSim)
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

    LoadParams Base => _load ?? App.Config.Load;

    void SetLoad(Func<LoadParams, LoadParams> change)
    {
        _load = change(Base with { });
        Refresh();
    }

    // Guitar circuit
    public double CablePf { get => Base.CablePf; set => SetLoad(l => l with { CablePf = value }); }
    public double VolumeKohm { get => Base.VolumeKohm; set => SetLoad(l => l with { VolumeKohm = value }); }
    public double ToneKohm { get => Base.ToneKohm; set => SetLoad(l => l with { ToneKohm = value }); }
    public double ToneCapNf { get => Base.ToneCapNf; set => SetLoad(l => l with { ToneCapNf = value }); }
    public double AmpInputKohm { get => Base.AmpInputKohm; set => SetLoad(l => l with { AmpInputKohm = value }); }

    // Knobs
    public string VolumeLabel => $"Volume {Fmt.Fixed(VolumeKnob, 1)}";
    public string ToneLabel => $"Tone {Fmt.Fixed(ToneKnob, 1)}";
    public bool VolumeEnabled => Base.VolumeKohm != 0;
    public bool ToneEnabled => Base.ToneCapNf != 0;
    public bool ShowWomanTone => ToneKnob < 2 && Base.ToneCapNf > 0;

    // Treble bleed
    public BleedKindChoice BleedKind
    {
        get => BleedKinds.First(k => k.Kind == _bleed.Kind);
        set
        {
            if (value is null || value.Kind == _bleed.Kind) return;
            SetBleed(TrebleBleed.Defaults(value.Kind));
        }
    }
    public double CapPf { get => _bleed.CapPf; set => SetBleed(_bleed with { CapPf = value }); }
    public double SeriesKohm { get => _bleed.SeriesKohm; set => SetBleed(_bleed with { SeriesKohm = value }); }
    public double ParallelKohm { get => _bleed.ParallelKohm; set => SetBleed(_bleed with { ParallelKohm = value }); }
    public bool HasBleed => _bleed.Kind != TrebleBleedKind.None;
    public bool ShowSeries => HasBleed && _bleed.Kind != TrebleBleedKind.CapOnly;
    public bool ShowParallel => _bleed.Kind == TrebleBleedKind.SeriesRCParallel;
    public string? CornerText => _bleed.CornerHz is { } fc ? Fmt.Hz(fc) : null;
    public bool NeedsVolumeNote => HasBleed && Base.VolumeKohm <= 0;
    public bool VolumeOnTenNote => HasBleed && Base.VolumeKohm > 0 && VolumeKnob >= 10;

    public double YMin => YRange.Min;
    public double YMax => YRange.Max;

    void SetBleed(TrebleBleed b)
    {
        _bleed = b;
        Presets = b.Kind == TrebleBleedKind.None ? [] :
            [new BleedPresetChoice("Typical values…", null), .. TrebleBleed.Presets(b.Kind).Select(p => new BleedPresetChoice(p.Name, p.Bleed))];
        SelectedPreset = Presets.FirstOrDefault();
        Refresh();
    }

    partial void OnSelectedPresetChanged(BleedPresetChoice? value)
    {
        if (value?.Bleed is not { } b) return;
        _bleed = b;
        Explore.Later(() => SelectedPreset = Presets.FirstOrDefault());
        Refresh();
    }

    partial void OnAddingIdChanged(string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        App.ToggleCompare(value);
        Explore.Later(() => AddingId = "");
    }

    partial void OnVolumeKnobChanged(double value) => Refresh();
    partial void OnToneKnobChanged(double value) => Refresh();
    partial void OnShowWithoutBleedChanged(bool value) => Refresh();
    partial void OnYRangeChanged(YRangeChoice value)
    {
        OnPropertyChanged(nameof(YMin));
        OnPropertyChanged(nameof(YMax));
    }

    [RelayCommand]
    void Reset()
    {
        _load = null;
        VolumeKnob = 10;
        ToneKnob = 10;
        SetBleed(TrebleBleed.None);
    }

    /// Level at the point nearest f (in log distance).
    static double Level(IReadOnlyList<Curves.Point> pts, double f) =>
        pts.Count == 0 ? 0 : pts.MinBy(p => Math.Abs(Math.Log(p.F / f))).Db;

    static List<(double, double?)> Pts(IReadOnlyList<Curves.Point> pts) => pts.Select(p => (p.F, (double?)p.Db)).ToList();

    void Refresh()
    {
        var b = Base;
        var eff = new LoadParams(b.CablePf, b.VolumeKohm, RlcModel.ToneKnobToKohm(ToneKnob, b.ToneKohm), b.ToneCapNf, b.AmpInputKohm);
        var vol = new VolumeSetting(VolumeKnob, _bleed);
        var bleedActive = _bleed.Kind != TrebleBleedKind.None && b.VolumeKohm > 0;
        var lib = App.Library;
        var views = App.CompareIds.Count == 0 ? lib.Views.Take(3).ToList() : App.CompareIds.Select(lib.View).OfType<PickupView>().ToList();

        var series = new List<BodeSeries>();
        var peaks = new List<PeakMarker>();
        var rows = new List<SimRow>();
        for (var i = 0; i < views.Count; i++)
        {
            var v = views[i];
            if ((v.Bench ?? v.InGuitar) is not { } c || RlcModel.Simulate(c, eff, vol) is not { } r) continue;
            var reference = bleedActive ? RlcModel.Simulate(c, eff, new VolumeSetting(VolumeKnob)) : null;
            var color = Explore.Series(i);
            series.Add(new BodeSeries(v.Name, color, Pts(r.Points)));
            if (bleedActive && ShowWithoutBleed && reference is not null)
                series.Add(new BodeSeries(v.Name + " (no bleed)", color, Pts(reference.Points), Dashed: true, Opacity: 0.55));
            if (r.HasPeak) peaks.Add(new PeakMarker(r.PeakHz, r.PeakDb, color));
            rows.Add(new SimRow(v.Name, ThemeColors.Brush(color),
                r.HasPeak ? Fmt.Hz(r.PeakHz) : "no peak",
                r.HasPeak ? Fmt.Db(r.PeakDb) : "—",
                reference is not null ? Fmt.Db(Level(r.Points, 3000) - Level(reference.Points, 3000)) : ""));
        }
        Series = series;
        Peaks = peaks;
        Rows = rows;
        BleedActive = bleedActive;
        BleedLegend = bleedActive ? $"Solid: with {_bleed.Kind.Short()}" + (ShowWithoutBleed ? " · dashed: no bleed" : "") : "";

        foreach (var name in new[]
                 {
                     nameof(CablePf), nameof(VolumeKohm), nameof(ToneKohm), nameof(ToneCapNf), nameof(AmpInputKohm),
                     nameof(VolumeLabel), nameof(ToneLabel), nameof(VolumeEnabled), nameof(ToneEnabled), nameof(ShowWomanTone),
                     nameof(BleedKind), nameof(CapPf), nameof(SeriesKohm), nameof(ParallelKohm), nameof(HasBleed),
                     nameof(ShowSeries), nameof(ShowParallel), nameof(CornerText), nameof(NeedsVolumeNote), nameof(VolumeOnTenNote),
                 })
            OnPropertyChanged(name);
    }
}
