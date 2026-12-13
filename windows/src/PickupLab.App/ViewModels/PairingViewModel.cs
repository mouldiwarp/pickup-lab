using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Controls;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

public sealed record PairRow(int Score, string Neck, string Bridge, string Notes, IReadOnlyList<RadarEntry> Radar,
                             string Output, ICommand Compare);

/// Neck / Bridge Pairing: suggested sets from pickups with Position set (PairingView in ExploreViews.swift).
public sealed partial class PairingViewModel : PageViewModel
{
    [ObservableProperty] private IReadOnlyList<PairRow> _rows = [];
    [ObservableProperty] private bool _isEmpty = true;

    public PairingViewModel(AppViewModel app) : base(app, AppSection.Pairing) => Refresh();

    public override void OnLibraryChanged() => Refresh();

    void Refresh()
    {
        var lib = App.Library;
        var cands = lib.Views
            .Where(v => v.Field("position").Length > 0)
            .Select(v => new Pairing.Candidate(v.Id, v.Field("position"), v.Primary.Metrics.InductanceH, v.Dna))
            .ToList();
        var rows = new List<PairRow>();
        foreach (var p in Pairing.Suggest(cands, 20))
        {
            if (lib.View(p.Neck) is not { } n || lib.View(p.Bridge) is not { } b) continue;
            var (nid, bid) = (n.Id, b.Id);
            rows.Add(new PairRow(p.Score, n.Name, b.Name, string.Join(" · ", p.Notes),
                [new RadarEntry(n.Dna, ThemeColors.SeriesAt(1)), new RadarEntry(b.Dna, ThemeColors.Gold)],
                $"Output {Fmt.Fixed(p.OutputRatio, 2)}×",
                new RelayCommand(() =>
                {
                    App.CompareIds.Clear();
                    App.CompareIds.Add(nid);
                    App.CompareIds.Add(bid);
                    App.Section = AppSection.Compare;
                })));
        }
        Rows = rows;
        IsEmpty = rows.Count == 0;
    }
}
