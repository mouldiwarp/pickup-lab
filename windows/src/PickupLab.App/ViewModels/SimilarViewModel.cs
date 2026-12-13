using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Controls;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

public sealed record SimilarRow(int Rank, int Score, string Name, bool InGuitar, string Caption,
                                IReadOnlyList<BodeSeries> Mini, ICommand Compare);

/// Find Similar: every other pickup ranked by how close its response, measurements and Tone DNA are
/// (SimilarView in ExploreViews.swift).
public sealed partial class SimilarViewModel : PageViewModel
{
    /// Set by "Find Similar" on a pickup page; taken when this page is shown (SimilarView.pending on the Mac).
    public static string? Pending { get; set; }

    [ObservableProperty] private IReadOnlyList<ChoiceItem> _choices = [];
    [ObservableProperty] private string? _targetId = "";
    [ObservableProperty] private bool _includeInGuitar = true;
    [ObservableProperty] private bool _hasTarget;
    [ObservableProperty] private IReadOnlyList<SimilarRow> _rows = [];

    public SimilarViewModel(AppViewModel app) : base(app, AppSection.Similar)
    {
        Choices = Explore.PickupChoices(app.Library);
        Refresh();
    }

    public override void OnLibraryChanged()
    {
        Choices = Explore.PickupChoices(App.Library);
        Refresh();
    }

    public override void OnShown()
    {
        if (Pending is { } p)
        {
            Pending = null;
            TargetId = p;
        }
    }

    partial void OnTargetIdChanged(string? value) => Refresh();
    partial void OnIncludeInGuitarChanged(bool value) => Refresh();

    static List<(double, double?)> Mini(Capture c) =>
        Curves.Points(c.Data, c.PrimaryKind, 120).Select(p => (p.F, (double?)p.Db)).ToList();

    void Refresh()
    {
        var lib = App.Library;
        if (string.IsNullOrEmpty(TargetId) || lib.View(TargetId) is not { } t)
        {
            HasTarget = false;
            Rows = [];
            return;
        }
        HasTarget = true;
        var pool = lib.Views.Where(v => v.Id != t.Id).Select(v => v.Primary).Where(c => IncludeInGuitar || !c.InGuitar).ToList();
        var hits = Similarity.FindSimilar(t.Primary, pool, lib.DnaById, 12);
        var target = new BodeSeries(t.Name, ThemeColors.Steel, Mini(t.Primary), Dashed: true);
        var rows = new List<SimilarRow>();
        foreach (var (h, i) in hits.Select((h, i) => (h, i)))
        {
            if (lib.ViewForCapture(h.Id) is not { } v) continue;
            var caption = $"Curve shape within {Fmt.Fixed(h.CurveRmsDb, 1)} dB RMS · metrics distance {Fmt.Fixed(h.MetricDist, 2)}"
                          + (h.DnaDist is { } d ? $" · DNA distance {(int)d}" : "");
            var (tid, vid) = (t.Id, v.Id);
            rows.Add(new SimilarRow(i + 1, h.Score, v.Name, v.Primary.InGuitar, caption,
                [target, new BodeSeries(v.Name, ThemeColors.Gold, Mini(v.Primary))],
                new RelayCommand(() =>
                {
                    App.CompareIds.Clear();
                    App.CompareIds.Add(tid);
                    App.CompareIds.Add(vid);
                    App.Section = AppSection.Compare;
                })));
        }
        Rows = rows;
    }
}
