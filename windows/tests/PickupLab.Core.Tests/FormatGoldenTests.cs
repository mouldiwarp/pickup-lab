using System.Text.Json.Nodes;
using Xunit;
using static PickupLab.Core.Tests.TestLibrary;

namespace PickupLab.Core.Tests;

/// shared/golden/format.json (GoldenTests.swift `formatting()`). Strings must match exactly.
public class FormatGoldenTests
{
    static readonly JsonObject G = Shared.GoldenNode("format.json").AsObject();

    static void Check(string key, JsonNode? actual) => Shared.AssertJsonEqual(G[key], actual, key);

    [Fact]
    public void Metric_()
    {
        double?[] values = [null, 0, 0.123456, 1, 7.89, 1234.5, 12345.678, -3.25];
        var o = new JsonObject();
        foreach (var k in MetricKeys.All) o[k.Id()] = Arr(values.Select(v => Fmt.Metric(k, v)));
        Check("metric", o);
    }

    [Fact]
    public void HzTick() => Check("hzTick", Arr(new double[] { 20, 50, 100, 500, 1000, 2000, 5000, 10000, 20000 }.Select(Fmt.HzTick)));

    [Fact]
    public void MetricDefs()
    {
        var defs = Metric.All.Select(d => (JsonNode)new JsonObject
        {
            ["key"] = d.Key.Id(), ["label"] = d.Label, ["short"] = d.Short, ["unit"] = d.Unit, ["scale"] = d.Scale,
            ["unloadedOnly"] = d.UnloadedOnly, ["help"] = d.Help,
        }).ToArray();
        Check("metricDefs", new JsonArray(defs));
    }

    [Fact] public void QueryHelp() => Check("queryHelp", JsonValue.Create(Query.Help));

    [Fact]
    public void DnaAxes_() => Check("dnaAxes", new JsonArray(DnaAxes.All.Select(a => (JsonNode)new JsonObject
        { ["id"] = a.Id(), ["label"] = a.Label(), ["help"] = a.Help() }).ToArray()));

    [Fact]
    public void ReportFileSlugTitle()
    {
        string[] titles = ["Pickup measurement report", "  --Hello, World!--  ", "", string.Concat(Enumerable.Repeat("abc ", 30))];
        // Swift: fileSlug.split(separator: "_", maxSplits: 2).last; the stamp is "yyyy-MM-dd_HHmm", so that's the part after it.
        Check("reportFileSlugTitle", Arr(titles.Select(t =>
        {
            var parts = ReportSpec.Create([], t).FileSlug.Split('_', 3);
            return parts[^1];
        })));
    }

    [Fact]
    public void FixedMatchesPrintf()
    {
        Assert.Equal("1234", Fmt.Fixed(1234.5, 0)); // ties to even on the exact binary value
        Assert.Equal("1236", Fmt.Fixed(1235.5, 0));
        Assert.Equal("0.12", Fmt.Fixed(0.125, 2));
        Assert.Equal("0.30", Fmt.Fixed(0.3, 2));
        Assert.Equal("-0.00", Fmt.Fixed(-0.001, 2));
        Assert.Equal("-0.0", Fmt.Fixed(-0.0, 1));
        Assert.Equal("1.01", Fmt.Fixed(1.005000000000001, 2));
        Assert.Equal("100000000000000000000", Fmt.Fixed(1e20, 0));
        Assert.Equal("0.000", Fmt.Fixed(double.Epsilon, 3));
        Assert.Equal("2.7k", Fmt.HzTick(2700));
    }
}
