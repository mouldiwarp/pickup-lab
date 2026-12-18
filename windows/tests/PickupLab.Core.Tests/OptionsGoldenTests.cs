using System.Text.Json.Nodes;
using Xunit;
using static PickupLab.Core.Tests.TestLibrary;

namespace PickupLab.Core.Tests;

/// shared/golden/options.json (GoldenTests.swift `options()`). defaults/freeFields/hiddenFieldIds are in FormatTests;
/// slug belongs to the Store/Sync port.
public class OptionsGoldenTests
{
    static readonly JsonObject G = Shared.GoldenNode("options.json").AsObject();

    [Fact]
    public void Resolved()
    {
        var b = Build();
        var resolved = new JsonObject();
        var none = new Dictionary<string, string>();
        foreach (var c in b.Caps.Captures)
            resolved[c.FileName] = new JsonArray(Options.Resolve(Options.Defaults, c.DeviceConstruction, none, c.Name).Select(f => (JsonNode)J(f)).ToArray());
        // A user override, and an override that clears back to the device value.
        if (b.Caps.Captures.FirstOrDefault(c => c.DeviceConstruction.Count > 0) is { } cc)
        {
            var overrides = new Dictionary<string, string> { ["magnetType"] = "Alnico 2", ["turns"] = "", ["coreLength"] = "52" };
            resolved["override:" + cc.FileName] = new JsonArray(Options.Resolve(Options.Defaults, cc.DeviceConstruction, overrides, cc.Name)
                .Select(f => (JsonNode)J(f)).ToArray());
        }
        Shared.AssertJsonEqual(G["resolved"], resolved, "resolved");
    }

    [Fact]
    public void BaseKey()
    {
        string[] names = ["G_PAF.txt", "PAF_BRIDGE", "GIBSON_BURST2_#1", "gibson-burst2-#2.TXT", "TESLA_HB_BRIDGE_v2", "g-jb neck", "Strat Mid"];
        var o = new JsonObject();
        foreach (var n in names) o[n] = Grouping.BaseKey(n);
        Shared.AssertJsonEqual(G["baseKey"], o, "baseKey");
    }

    [Fact]
    public void InferPosition()
    {
        string[] positions = ["P90 NECK", "TESLA_HB_BRIDGE", "STRAT_MIDDLE", "MIDI", "NECKLACE", "neck_pickup", ""];
        var o = new JsonObject();
        foreach (var p in positions) o[p] = J(Options.InferPosition(p));
        Shared.AssertJsonEqual(G["inferPosition"], o, "inferPosition");
        Assert.Equal(7, G["inferPosition"]!.AsObject().Count);
    }

    [Fact]
    public void Match()
    {
        string[] matches = ["humbucker", " HUMBUCKER   7 ", "a5", "42 AWG / od=63.5", "ENAMEL", "unknown thing", ""];
        var o = new JsonObject();
        foreach (var m in matches)
            foreach (var l in Options.Defaults.Lists)
                o[$"{l.Id}|{m}"] = J(Options.Match(l, m)?.Value);
        Assert.Equal(G["match"]!.AsObject().Count, o.Count);
        Shared.AssertJsonEqual(G["match"], o, "match");
    }

    /// Built-in aliases added after a library saved its lists still match, unless the user's own list says otherwise.
    [Fact]
    public void MatchSavedList()
    {
        OptionList Ins() => Options.Defaults.Lists.First(l => l.Id == "insulation");
        var old = Ins(); old.Items[0].Aliases = ["PLAIN ENAMEL", "PE"];
        var mine = Ins(); mine.Items[0].Aliases = ["PLAIN ENAMEL", "PE"]; mine.Items[1].Aliases = [.. mine.Items[1].Aliases, "enamel"];
        var gone = Ins(); gone.Items.RemoveAt(0);
        var o = new JsonObject
        {
            ["old"] = J(Options.Match(old, "Enamel")?.Value),
            ["userAlias"] = J(Options.Match(mine, "Enamel")?.Value),
            ["itemRemoved"] = J(Options.Match(gone, "Enamel")?.Value),
        };
        Shared.AssertJsonEqual(G["matchSavedList"], o, "matchSavedList");
    }

    [Fact]
    public void GroupSuggestions()
    {
        var b = Build();
        var a = new JsonArray(b.Library.Suggestions.Select(s => (JsonNode)new JsonObject { ["a"] = s.A, ["b"] = s.B, ["reason"] = s.Reason }).ToArray());
        Shared.AssertJsonEqual(G["groupSuggestions"], a, "groupSuggestions");
    }

    [Fact]
    public void ResolveHumbuckerPolarityLabelAndHidden()
    {
        var device = new Dictionary<string, string> { ["pickup_class"] = "HB", ["polarity"] = "N", ["magnetType"] = "weird" };
        var f = Options.Resolve(Options.Defaults, device, new Dictionary<string, string>(), "X_NECK");
        Assert.Equal("Polarity (slug coil)", f.First(x => x.Id == "polarity").Label);
        Assert.True(f.First(x => x.Id == "polarity").Hidden);
        Assert.True(f.First(x => x.Id == "magnetType").Unmapped);
        var pos = f.First(x => x.Id == "position");
        Assert.Equal(("Neck", ResolvedField.SourceKind.Inferred), (pos.Value, pos.Source));
    }
}
