using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Controls;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// One pickup of a suggested pair or set, with its position ("neck", "middle" or "bridge").
public sealed record PairMember(string Name, string Position, bool First);

public sealed record PairRow(int Score, IReadOnlyList<PairMember> Members, string Notes, IReadOnlyList<RadarEntry> Radar,
                             string Output, string OutputHelp, ICommand Compare);

/// Pickup Pairing: suggested neck / bridge pairs or neck / middle / bridge sets from pickups with Position set
/// (PairingView in ExploreViews.swift).
public sealed partial class PairingViewModel : PageViewModel
{
    [ObservableProperty] private IReadOnlyList<PairRow> _rows = [];
    [ObservableProperty] private bool _isEmpty = true;

    public PairingViewModel(AppViewModel app) : base(app, AppSection.Pairing) => Refresh();

    public override void OnLibraryChanged() => Refresh();

    /// Three-pickup sets instead of pairs, saved for next time.
    public bool Three
    {
        get => App.Ui.PairingThree;
        set
        {
            if (value == App.Ui.PairingThree) return;
            App.Ui.PairingThree = value;
            App.Ui.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Two));
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(EmptyTitle));
            OnPropertyChanged(nameof(EmptyMessage));
            Refresh();
        }
    }

    public bool Two { get => !Three; set { if (value) Three = false; } }

    public string Title => Three ? "Pairing: Neck / Middle / Bridge" : "Pairing: Neck / Bridge";
    public string EmptyTitle => Three ? "No neck/middle/bridge sets yet" : "No neck/bridge pairs yet";
    public string EmptyMessage => Three
        ? "Three-pickup sets need pickups with Position set to Neck, Middle and Bridge. Set it on the pickup page (it's inferred from names like _NECK / _MID / _BRIDGE)."
        : "Pairing needs pickups with Position set to Neck and Bridge. Set it on the pickup page (it's inferred from names like _NECK / _BRIDGE).";

    void Refresh()
    {
        var lib = App.Library;
        var cands = App.ExploreViews
            .Where(v => v.Field("position").Length > 0)
            .Select(v => new Pairing.Candidate(v.Id, v.Field("position"), v.Primary.Metrics.InductanceH, v.Dna))
            .ToList();
        var rows = new List<PairRow>();
        if (Three)
        {
            foreach (var s in Pairing.SuggestSets(cands, 20))
            {
                if (lib.View(s.Neck) is not { } n || lib.View(s.Middle) is not { } m || lib.View(s.Bridge) is not { } b) continue;
                rows.Add(Row(s.Score, [(n, "neck"), (m, "middle"), (b, "bridge")], s.Notes,
                    $"Output N {Fmt.Fixed(s.NeckRatio, 2)}× · M {Fmt.Fixed(s.MiddleRatio, 2)}×", Tips.PairingSetOutputRatio));
            }
        }
        else
        {
            foreach (var p in Pairing.Suggest(cands, 20))
            {
                if (lib.View(p.Neck) is not { } n || lib.View(p.Bridge) is not { } b) continue;
                rows.Add(Row(p.Score, [(n, "neck"), (b, "bridge")], p.Notes, $"Output {Fmt.Fixed(p.OutputRatio, 2)}×", Tips.PairingOutputRatio));
            }
        }
        Rows = rows;
        IsEmpty = rows.Count == 0;
    }

    PairRow Row(int score, (PickupView View, string Position)[] members, IReadOnlyList<string> notes, string output, string outputHelp)
    {
        // Neck teal, middle coral, bridge gold, as on the radar.
        string[] colors = members.Length == 3 ? [ThemeColors.SeriesAt(1), ThemeColors.SeriesAt(2), ThemeColors.Gold] : [ThemeColors.SeriesAt(1), ThemeColors.Gold];
        var ids = members.Select(x => x.View.Id).ToList();
        return new PairRow(score,
            members.Select((x, i) => new PairMember(x.View.Name, x.Position, i == 0)).ToList(),
            string.Join(" · ", notes),
            members.Select((x, i) => new RadarEntry(x.View.Dna, colors[i])).ToList(),
            output, outputHelp,
            new RelayCommand(() =>
            {
                App.CompareIds.Clear();
                foreach (var id in ids) App.CompareIds.Add(id);
                App.Section = AppSection.Compare;
            }));
    }
}
