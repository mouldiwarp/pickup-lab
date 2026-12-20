using System.Text.Json.Nodes;
using Xunit;
using static PickupLab.Core.Tests.TestLibrary;

namespace PickupLab.Core.Tests;

/// shared/golden/analysis.json (GoldenTests.swift `analysis()`), one key per test.
public class AnalysisGoldenTests
{
    static readonly JsonObject G = Shared.GoldenNode("analysis.json").AsObject();
    static readonly Built B = Build();
    static Library Lib => B.Library;
    static List<Capture> Caps => B.Caps.Captures;

    static void Check(string key, JsonNode? actual) => Shared.AssertJsonEqual(G[key], actual, key);

    static JsonObject ByAxis(Func<DnaAxis, double> f)
    {
        var o = new JsonObject();
        foreach (var a in DnaAxes.All) o[a.Id()] = f(a);
        return o;
    }

    static JsonObject Model(DnaModel m, IReadOnlyList<Capture> pool)
    {
        var features = new JsonObject();
        var effective = new JsonObject();
        foreach (var c in pool)
        {
            features[c.Id] = J(DnaModel.Features(c));
            var e = m.Effective(c);
            effective[c.Id] = new JsonObject { ["dna"] = J(e.Dna), ["source"] = e.Source.Id(), ["saturated"] = e.Saturated };
        }
        return new JsonObject
        {
            ["kind"] = m.Kind.Id(), ["samples"] = m.Samples, ["mean"] = Arr(m.Mean), ["std"] = Arr(m.Std),
            ["weights"] = new JsonObject(DnaAxes.All.Select(a => KeyValuePair.Create(a.Id(), (JsonNode?)Arr(m.Weights[a])))),
            ["looMae"] = m.LooMae is { } l ? ByAxis(a => l[a]) : null,
            ["features"] = features, ["effective"] = effective,
        };
    }

    [Fact] public void Heuristic() => Check("heuristic", Model(Lib.Model, Caps));

    [Fact]
    public void Fitted()
    {
        var synth = Synthetic(Caps);
        var m = DnaModel.Fit(synth);
        Assert.Equal(DnaModel.ModelKind.Fitted, m.Kind);
        Check("fitted", Model(m, synth));
    }

    [Fact]
    public void Similar()
    {
        var dna = Lib.DnaById;
        var o = new JsonObject();
        foreach (var c in Caps)
            o[c.Id] = new JsonArray(Similarity.FindSimilar(c, Caps, dna).Select(h => (JsonNode)new JsonObject
            {
                ["id"] = h.Id, ["score"] = h.Score, ["curveRmsDb"] = J(h.CurveRmsDb), ["metricDist"] = h.MetricDist, ["dnaDist"] = J(h.DnaDist),
            }).ToArray());
        Check("similar", o);
    }

    [Fact]
    public void Shapes()
    {
        var o = new JsonObject();
        foreach (var c in Caps) o[c.Id] = J(Similarity.Shape(c));
        Check("shapes", o);
        Check("similarityGrid", Arr(Similarity.Grid));
    }

    [Fact]
    public void Pairing_()
    {
        var cands = Caps.SelectMany(c => new[] { "Neck", "Bridge" }.Select(pos =>
            new Pairing.Candidate($"{c.Id}-{pos}", pos, c.Metrics.InductanceH, Lib.Dna[c.Id].Dna))).ToList();
        var pairs = Pairing.Suggest(cands, limit: 50).Select(p => (JsonNode)new JsonObject
        {
            ["neck"] = p.Neck, ["bridge"] = p.Bridge, ["score"] = p.Score, ["outputRatio"] = p.OutputRatio, ["notes"] = Arr(p.Notes),
        }).ToArray();
        Check("pairing", new JsonArray(pairs));

        var setCands = Caps.SelectMany(c => new[] { "Neck", "Middle", "Bridge" }.Select(pos =>
            new Pairing.Candidate($"{c.Id}-{pos}", pos, c.Metrics.InductanceH, Lib.Dna[c.Id].Dna))).ToList();
        var sets = Pairing.SuggestSets(setCands, limit: 50).Select(p => (JsonNode)new JsonObject
        {
            ["neck"] = p.Neck, ["middle"] = p.Middle, ["bridge"] = p.Bridge, ["score"] = p.Score,
            ["neckRatio"] = p.NeckRatio, ["middleRatio"] = p.MiddleRatio, ["notes"] = Arr(p.Notes),
        }).ToArray();
        Check("pairingSets", new JsonArray(sets));
    }

    [Fact]
    public void Rlc()
    {
        var loads = new Dictionary<string, LoadParams>
        {
            ["standard"] = LoadParams.Standard,
            ["noTone"] = new(300, 250, 250, 0, 1000),
            ["noPots"] = new(1000, 0, 0, 47, 500),
        };
        var volumes = new Dictionary<string, VolumeSetting> { ["full"] = VolumeSetting.Full, ["knob5"] = new(5) };
        foreach (var kind in TrebleBleedKinds.All.Where(k => k != TrebleBleedKind.None))
            volumes[$"knob5-{kind.Id()}"] = new(5, TrebleBleed.Defaults(kind));
        var rlc = new JsonObject();
        foreach (var c in Caps)
        {
            var per = new JsonObject();
            foreach (var (ln, l) in loads)
                foreach (var (vn, v) in volumes)
                {
                    if (RlcModel.Simulate(c, l, v) is not { } r) { per[$"{ln}|{vn}"] = null; continue; }
                    var some = Enumerable.Range(0, r.Points.Count).Where(i => i % 8 == 0).Select(i => r.Points[i]).ToList();
                    per[$"{ln}|{vn}"] = new JsonObject
                    {
                        ["peakHz"] = r.PeakHz, ["peakDb"] = r.PeakDb, ["hasPeak"] = r.HasPeak, ["count"] = r.Points.Count,
                        ["every8th"] = new JsonObject { ["f"] = Arr(some.Select(p => p.F)), ["db"] = Arr(some.Select(p => p.Db)) },
                    };
                }
            rlc[c.Id] = per;
        }
        Check("rlc", rlc);
    }

    [Fact]
    public void SmallTables()
    {
        var bleed = new JsonObject();
        foreach (var k in TrebleBleedKinds.All)
            bleed[k.Id()] = new JsonArray(TrebleBleed.Presets(k).Select(p => (JsonNode)new JsonObject
            {
                ["name"] = p.Name, ["capPf"] = p.Bleed.CapPf, ["seriesKohm"] = p.Bleed.SeriesKohm,
                ["parallelKohm"] = p.Bleed.ParallelKohm, ["cornerHz"] = J(p.Bleed.CornerHz),
            }).ToArray());
        Check("trebleBleedPresets", bleed);
        var knobs = Enumerable.Range(0, 21).Select(i => i * 0.5).ToList();
        Check("audioTaper", Arr(knobs.Select(RlcModel.AudioTaper)));
        Check("toneKnobToKohm500", Arr(knobs.Select(k => RlcModel.ToneKnobToKohm(k, 500))));
        Check("logGrid", Arr(Curves.LogGrid(20, 20000, 24)));
        Check("responseRange", Arr([Lib.ResponseRange.Lower, Lib.ResponseRange.Upper]));
    }

    /// Tone Map default X axis: √L of each visible pickup's primary capture, as % of the library median.
    [Fact]
    public void ToneMapOutputPercent()
    {
        var roots = Lib.Views.Select(v => v.Primary.Metrics.InductanceH).Where(l => l is > 0).Select(l => Math.Sqrt(l!.Value)).Order().ToList();
        var median = roots.Count == 0 ? 1 : roots[roots.Count / 2];
        var o = new JsonObject();
        foreach (var v in Lib.Views)
            o[v.Id] = J(v.Primary.Metrics.InductanceH is { } l && l > 0 ? 100 * Math.Sqrt(l) / median : null);
        Check("toneMapOutputPercent", o);
    }

    [Fact]
    public void Views()
    {
        var views = Lib.AllViews.Select(v => (JsonNode)new JsonObject
        {
            ["id"] = v.Id, ["name"] = v.Name, ["primary"] = v.Primary.Id, ["bench"] = J(v.Bench?.Id), ["inGuitar"] = J(v.InGuitar?.Id),
            ["captures"] = Arr(v.Captures.Select(c => c.Id)), ["dna"] = J(v.Dna), ["dnaSource"] = v.DnaSource.Id(),
        }).ToArray();
        Check("views", new JsonArray(views));
    }

    [Fact]
    public void Query_()
    {
        string[] queries = ["paf", "L>5", "R<9k", "fres:2k-3k", "q>=1.5", "bright>60", "body<40", "in-guitar", "bench",
                            "humbucker L>3", "nope=1", "fres:abc", "L=7.5", "peak>0"];
        var o = new JsonObject();
        foreach (var q in queries)
        {
            var (pred, errors) = Query.Compile(q);
            o[q] = new JsonObject { ["matches"] = Arr(Lib.AllViews.Where(pred).Select(v => v.Id)), ["errors"] = Arr(errors) };
        }
        Check("query", o);
    }

    [Fact]
    public void Points()
    {
        var o = new JsonObject();
        foreach (var c in Caps)
        {
            var per = new JsonObject();
            foreach (var k in CurveKinds.All)
            {
                var p = Curves.Points(c.Data, k);
                per[k.Id()] = new JsonObject { ["f"] = Arr(p.Select(x => x.F)), ["db"] = Arr(p.Select(x => x.Db)) };
            }
            o[c.Id] = per;
        }
        Check("points", o);
    }

    [Fact]
    public void EveryGoldenKeyIsCovered()
    {
        string[] covered = ["heuristic", "fitted", "similar", "shapes", "similarityGrid", "pairing", "pairingSets", "rlc", "trebleBleedPresets",
                            "audioTaper", "toneKnobToKohm500", "logGrid", "responseRange", "toneMapOutputPercent", "views", "query", "points"];
        Assert.Equal(G.Select(kv => kv.Key).Order(StringComparer.Ordinal), covered.Order(StringComparer.Ordinal));
    }
}
