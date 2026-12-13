using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Controls;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// One Tone DNA slider of the target sound (0–100).
public sealed partial class TargetAxis(DnaAxis axis, Action changed) : ObservableObject
{
    public DnaAxis Axis { get; } = axis;
    public string Label => Axis.Label();
    public string Help => Axis.Help();
    [ObservableProperty] private double _value = 50;
    public string ValueText => ((int)Value).ToString(System.Globalization.CultureInfo.CurrentCulture);
    partial void OnValueChanged(double value)
    {
        OnPropertyChanged(nameof(ValueText));
        changed();
    }
}

public sealed record TargetRow(string Id, int Rank, IReadOnlyList<RadarEntry> Radar, string Name, bool Estimated, bool InGuitar,
                               string Caption, string Distance, ICommand Open);

/// Sound Target: describe a sound with Tone DNA sliders and get the closest pickups (SoundTargetView in ExploreViews.swift).
public sealed partial class SoundTargetViewModel : PageViewModel
{
    public string EstimatedHelp => Explore.EstimatedHelp;
    public IReadOnlyList<TargetAxis> Axes { get; }
    [ObservableProperty] private IReadOnlyList<ChoiceItem> _choices = [];
    /// "Start from": sets the sliders to that pickup's Tone DNA.
    [ObservableProperty] private string? _startFromId = "";
    [ObservableProperty] private IReadOnlyList<RadarEntry> _targetRadar = [];
    [ObservableProperty] private IReadOnlyList<TargetRow> _rows = [];
    /// The target as a profile with handles, for dragging on the radar.
    [ObservableProperty] private ToneDna? _handleDna;
    /// The row picked in the list; its Tone DNA is drawn over the target on the radar.
    [ObservableProperty] private TargetRow? _selectedRow;
    /// The name of the pickup drawn over the target, or "".
    [ObservableProperty] private string _overlayName = "";
    [ObservableProperty] private bool _hasOverlay;

    bool _setting;
    bool _refreshing;
    string? _selectedId;
    string? _hoveredId;

    public IRelayCommand ResetCommand { get; }

    public SoundTargetViewModel(AppViewModel app) : base(app, AppSection.SoundTarget)
    {
        Axes = DnaAxes.All.Select(a => new TargetAxis(a, Refresh)).ToList();
        ResetCommand = new RelayCommand(Reset);
        Choices = Explore.PickupChoices(app.Library);
        Refresh();
    }

    public override void OnLibraryChanged()
    {
        Choices = Explore.PickupChoices(App.Library);
        Refresh();
    }

    partial void OnStartFromIdChanged(string? value)
    {
        if (string.IsNullOrEmpty(value) || App.Library.View(value) is not { } v) return;
        _setting = true;
        foreach (var a in Axes) a.Value = v.Dna[a.Axis];
        _setting = false;
        Refresh();
    }

    /// Back to 50 on every axis.
    void Reset()
    {
        _setting = true;
        foreach (var a in Axes) a.Value = 50;
        StartFromId = "";
        _setting = false;
        Refresh();
    }

    /// A handle on the radar was dragged.
    public void SetAxis(DnaAxis axis, double value)
    {
        if (Axes.FirstOrDefault(a => a.Axis == axis) is { } a) a.Value = Math.Clamp(Math.Round(value), 0, 100);
    }

    /// The pointer is over a row (or left it: null). Hovering previews that pickup on the radar.
    public void Hover(TargetRow? row)
    {
        _hoveredId = row?.Id;
        UpdateOverlay();
    }

    partial void OnSelectedRowChanged(TargetRow? value)
    {
        if (_refreshing) return;
        _selectedId = value?.Id;
        UpdateOverlay();
    }

    void UpdateOverlay()
    {
        var target = Target();
        var id = _hoveredId ?? _selectedId;
        if (id is not null && App.Library.View(id) is { } v)
        {
            TargetRadar = [new RadarEntry(v.Dna, ThemeColors.SeriesAt(1)), new RadarEntry(target, ThemeColors.Gold, Dashed: true)];
            OverlayName = v.Name;
            HasOverlay = true;
        }
        else
        {
            TargetRadar = [new RadarEntry(target, ThemeColors.Gold)];
            OverlayName = "";
            HasOverlay = false;
        }
        HandleDna = target;
    }

    ToneDna Target()
    {
        var t = ToneDna.Neutral;
        foreach (var a in Axes) t[a.Axis] = a.Value;
        return t;
    }

    void Refresh()
    {
        if (_setting) return;
        var target = Target();
        var lib = App.Library;
        var ranked = Similarity.RankByDna(target, lib.Views.GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First().Dna));
        var rows = new List<TargetRow>();
        foreach (var (r, i) in ranked.Take(15).Select((r, i) => (r, i)))
        {
            if (lib.View(r.Id) is not { } v) continue;
            var caption = string.Join("  ", DnaAxes.All.Select(a => $"{a.Label()[..Math.Min(3, a.Label().Length)]} {(int)v.Dna[a]}"));
            var id = v.Id;
            rows.Add(new TargetRow(id, i + 1,
                [new RadarEntry(target, ThemeColors.Steel, Dashed: true), new RadarEntry(v.Dna, ThemeColors.Gold)],
                v.Name, v.DnaSource == DnaSource.Estimated, v.Primary.InGuitar, caption, $"Δ {(int)r.Distance}",
                new RelayCommand(() => App.OpenPickup(id))));
        }
        _refreshing = true;
        Rows = rows;
        SelectedRow = rows.FirstOrDefault(r => r.Id == _selectedId);
        _refreshing = false;
        if (_selectedId is not null && SelectedRow is null) _selectedId = null;
        UpdateOverlay();
    }
}
