using System.Text.Json.Nodes;
using Xunit;
using static PickupLab.Core.Tests.TestLibrary;

namespace PickupLab.Core.Tests;

/// shared/golden/chart.json (GoldenTests.swift `chart()`): zoom, band select, pan, peak labels and fitted level range.
public class ChartGoldenTests
{
    static readonly JsonObject G = Shared.GoldenNode("chart.json").AsObject();
    static readonly (double Lo, double Hi) Limits = (20, Library.ChartMaxHz);

    static JsonNode? R((double Lo, double Hi)? r) => r is { } x ? new JsonArray(x.Lo, x.Hi) : null;
    static (double, double) Range(JsonNode n) => (n[0]!.GetValue<double>(), n[1]!.GetValue<double>());

    [Fact] public void LimitsMatch() => Shared.AssertJsonEqual(G["limits"], R(Limits), "limits");

    [Fact]
    public void Peaks()
    {
        var b = Build();
        (double, double)[] windows = [Limits, (1000, 8000), (3000, 6000), (20, 200)];
        var arr = new JsonArray();
        foreach (var c in b.Caps.Captures.OrderBy(c => c.Name, StringComparer.Ordinal))
            foreach (var kind in CurveKinds.All)
            {
                var pts = Curves.Points(c.Data, kind).Select(p => (p.F, (double?)p.Db)).ToList();
                foreach (var w in windows)
                {
                    var p = ChartMath.Peak(pts, w.Item1, w.Item2);
                    arr.Add(new JsonObject
                    {
                        ["capture"] = c.Name, ["kind"] = kind.Id(), ["lo"] = w.Item1, ["hi"] = w.Item2,
                        ["f"] = p?.F, ["db"] = p?.Db,
                    });
                }
            }
        Shared.AssertJsonEqual(G["peaks"], arr, "peaks");
    }

    [Fact]
    public void Zoom()
    {
        foreach (var z in G["zoom"]!.AsArray())
        {
            var got = ChartMath.Zoom(Range(z!["range"]!), z["factor"]!.GetValue<double>(), z["at"]!.GetValue<double>(), Limits);
            Shared.AssertJsonEqual(z["result"], R(got), z.ToJsonString());
        }
    }

    [Fact]
    public void PointLabelPlacement()
    {
        foreach (var c in G["pointLabels"]!.AsArray())
        {
            var b = c!["bounds"]!.AsArray().Select(v => v!.GetValue<double>()).ToArray();
            var items = c["items"]!.AsArray().Select(i => new PointLabels.Item(i!["id"]!.GetValue<string>(),
                i["x"]!.GetValue<double>(), i["y"]!.GetValue<double>(), i["radius"]!.GetValue<double>(),
                i["width"]!.GetValue<double>(), i["height"]!.GetValue<double>())).ToList();
            var got = PointLabels.Place(items, (b[0], b[1], b[2], b[3]), c["first"]?.GetValue<string>());
            var arr = new JsonArray();
            foreach (var p in got)
                arr.Add(new JsonObject { ["id"] = p.Id, ["side"] = p.Side.ToString().ToLowerInvariant(), ["x"] = p.X, ["y"] = p.Y });
            Shared.AssertJsonEqual(c["result"], arr, c["name"]!.GetValue<string>());
        }
    }

    [Fact]
    public void Pan()
    {
        foreach (var z in G["pan"]!.AsArray())
            Shared.AssertJsonEqual(z!["result"], R(ChartMath.Pan(Range(z["range"]!), z["by"]!.GetValue<double>(), Limits)), z.ToJsonString());
    }

    [Fact]
    public void Select()
    {
        foreach (var z in G["select"]!.AsArray())
        {
            var got = ChartMath.Select(Range(z!["range"]!), z["from"]!.GetValue<double>(), z["to"]!.GetValue<double>(), Limits);
            Shared.AssertJsonEqual(z["result"], R(got), z.ToJsonString());
        }
    }

    [Fact]
    public void Fitted()
    {
        foreach (var z in G["fitted"]!.AsArray())
        {
            var values = z!["values"]!.AsArray().Select(v => v!.GetValue<double>());
            Shared.AssertJsonEqual(z["result"], R(ChartMath.FittedRange(values)), z.ToJsonString());
        }
    }

    [Fact]
    public void LabelSpan()
    {
        foreach (var z in G["labelSpan"]!.AsArray())
            Assert.Equal(z!["result"]!.GetValue<double>(), ChartMath.LabelSpan(z["width"]!.GetValue<double>()), 12);
    }

    [Fact]
    public void FixedTickStep()
    {
        var cases = G["fixedTickStep"]!.AsArray();
        Assert.NotEmpty(cases);
        foreach (var z in cases)
            Assert.Equal(z!["result"]!.GetValue<double>(),
                ChartMath.FixedTickStep(z["lower"]!.GetValue<double>(), z["upper"]!.GetValue<double>()));
    }
}
