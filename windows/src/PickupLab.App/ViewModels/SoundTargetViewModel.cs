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

public sealed record TargetRow(int Rank, IReadOnlyList<RadarEntry> Radar, string Name, bool Estimated, bool InGuitar,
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

    bool _setting;

    public SoundTargetViewModel(AppViewModel app) : base(app, AppSection.SoundTarget)
    {
        Axes = DnaAxes.All.Select(a => new TargetAxis(a, Refresh)).ToList();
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
        TargetRadar = [new RadarEntry(target, ThemeColors.Gold)];
        var lib = App.Library;
        var ranked = Similarity.RankByDna(target, lib.Views.GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First().Dna));
        var rows = new List<TargetRow>();
        foreach (var (r, i) in ranked.Take(15).Select((r, i) => (r, i)))
        {
            if (lib.View(r.Id) is not { } v) continue;
            var caption = string.Join("  ", DnaAxes.All.Select(a => $"{a.Label()[..Math.Min(3, a.Label().Length)]} {(int)v.Dna[a]}"));
            var id = v.Id;
            rows.Add(new TargetRow(i + 1,
                [new RadarEntry(target, ThemeColors.Steel, Dashed: true), new RadarEntry(v.Dna, ThemeColors.Gold)],
                v.Name, v.DnaSource == DnaSource.Estimated, v.Primary.InGuitar, caption, $"Δ {(int)r.Distance}",
                new RelayCommand(() => App.OpenPickup(id))));
        }
        Rows = rows;
    }
}
