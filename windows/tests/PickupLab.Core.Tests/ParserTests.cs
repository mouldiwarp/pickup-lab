using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Xunit;

namespace PickupLab.Core.Tests;

public class ParserTests
{
    [Fact]
    public void ParserMatchesGolden()
    {
        var golden = Shared.GoldenNode("parser.json").AsObject();
        Assert.Equal(Shared.FixtureNames.OrderBy(x => x), golden.Select(kv => kv.Key).OrderBy(x => x));
        foreach (var f in Shared.FixtureNames)
        {
            var bytes = Shared.FixtureBytes(f);
            var p = TonefinderParser.Parse(System.Text.Encoding.UTF8.GetString(bytes), "fallback");
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var actual = new JsonObject
            {
                ["sha256"] = sha,
                ["captureId"] = sha[..16],
                ["name"] = p.Name,
                ["measuredAt"] = p.MeasuredAt,
                ["comments"] = p.Comments,
                ["metrics"] = Shared.ToNode(p.Metrics),
                ["integrity"] = Shared.ToNode(p.Integrity),
                ["deviceDna"] = Shared.ToNode(p.DeviceDna),
                ["saturated"] = TonefinderParser.IsSaturated(p.DeviceDna),
                ["deviceConstruction"] = Shared.ToNode(p.DeviceConstruction),
                ["meta"] = Shared.ToNode(p.Meta),
                ["freq"] = Shared.ToNode(p.Data.Freq),
                ["unloaded"] = Shared.ToNode(p.Data.Unloaded),
                ["loaded"] = Shared.ToNode(p.Data.Loaded),
                ["hasUnloaded"] = p.HasUnloaded,
                ["hasLoaded"] = p.HasLoaded,
                ["inGuitarDefaultRule"] = new InGuitarRule().Matches(f, p.Integrity),
                ["inGuitarNoFlag"] = new InGuitarRule { Prefixes = [], HonourDeviceFlag = false }.Matches(f, p.Integrity),
            };
            Shared.AssertJsonEqual(golden[f], actual, f);
        }
    }

    [Fact]
    public void ListingMatchesGolden()
    {
        var files = ListingParser.Parse(Shared.FixtureText("serverFiles.html"));
        var actual = new JsonArray(files.Select(x => (JsonNode)new JsonObject { ["name"] = x.Name, ["size"] = x.Size }).ToArray());
        Shared.AssertJsonEqual(Shared.GoldenNode("listing.json"), actual);
    }

    [Fact]
    public void NoDataThrows() => Assert.Throws<ParseException>(() => TonefinderParser.Parse("# META\nfoo,bar\n"));

    [Fact]
    public void ZeroQIsMissingAndNanIsNull()
    {
        var p = TonefinderParser.Parse("# META\r\nQ_natural_unloaded,0.00000000\r\nSeriesQ, 3.5 \r\n# DATA\r\n100,nan,-1.5\r\n200,,\r\n");
        Assert.Null(p.Metrics.QUnloaded);
        Assert.Equal(3.5, p.Metrics.SeriesQ);
        Assert.Equal(new double[] { 100, 200 }, p.Data.Freq);
        Assert.Equal(new double?[] { null, null }, p.Data.Unloaded);
        Assert.Equal(new double?[] { -1.5, null }, p.Data.Loaded);
        Assert.False(p.HasUnloaded);
        Assert.True(p.HasLoaded);
        Assert.Null(p.DeviceDna);
    }

    [Fact]
    public void AllHundredsIsSaturated()
    {
        Assert.True(TonefinderParser.IsSaturated(new ToneDna(100, 100, 100, 100, 100)));
        Assert.False(TonefinderParser.IsSaturated(new ToneDna(100, 100, 99, 100, 100)));
        Assert.False(TonefinderParser.IsSaturated(null));
    }
}
