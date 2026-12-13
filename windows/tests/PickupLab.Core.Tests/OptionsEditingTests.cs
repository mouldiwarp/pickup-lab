using System.Text.Json.Nodes;
using Xunit;

namespace PickupLab.Core.Tests;

/// Settings → Dropdowns (the Mac's OptionsEditor in SettingsView.swift) and the options.json contract.
public class OptionsEditingTests
{
    static OptionList List(params OptionItem[] items) => new() { Id = "magnetType", Label = "Magnet", DeviceKey = "magnetType", Items = [.. items] };

    [Theory]
    // Swift's String.capitalized, checked on macOS.
    [InlineData("ALNICO 2", "Alnico 2")]
    [InlineData("P-90", "P-90")]
    [InlineData("P90HB", "P90Hb")]
    [InlineData("SC TELE BRIDGE", "Sc Tele Bridge")]
    [InlineData("humbucker 50 mm", "Humbucker 50 Mm")]
    [InlineData("ceramic/alnico", "Ceramic/Alnico")]
    [InlineData("o'brien", "O'brien")]
    [InlineData("a’b", "A’b")]
    [InlineData("AlNiCo v", "Alnico V")]
    [InlineData("x_y", "X_Y")]
    [InlineData("3rd", "3Rd")]
    [InlineData("ab12cd34ef", "Ab12Cd34Ef")]
    [InlineData("éclair ÉTÉ", "Éclair Été")]
    [InlineData("  a  b", "  A  B")]
    public void CapitalizedMatchesFoundation(string input, string expected) => Assert.Equal(expected, OptionsEditing.Capitalized(input));

    [Fact]
    public void AddValueTrimsAndSkipsDuplicates()
    {
        var l = List(new OptionItem("Alnico 2"));
        Assert.True(OptionsEditing.AddValue(l, "  Alnico 5 "));
        Assert.Equal("Alnico 5", l.Items[^1].Value);
        Assert.Equal("Alnico 5", l.Items[^1].Label);
        Assert.Empty(l.Items[^1].Aliases);
        Assert.Null(l.Items[^1].Archived);
        Assert.False(OptionsEditing.AddValue(l, "ALNICO 2"));
        Assert.False(OptionsEditing.AddValue(l, "   "));
        Assert.Equal(2, l.Items.Count);
    }

    [Fact]
    public void DeviceValueKeepsTheAnalysersSpellingAsAlias()
    {
        var l = List();
        var item = OptionsEditing.AddDeviceValue(l, "CERAMIC 8");
        Assert.Equal("Ceramic 8", item.Value);
        Assert.Equal("Ceramic 8", item.Label);
        Assert.Equal(["CERAMIC 8"], item.Aliases);
        Assert.Same(item, Options.Match(l, "ceramic  8"));
    }

    [Fact]
    public void AliasesAreCommaSeparated()
    {
        Assert.Equal(["A2", "ALNICO II", "AlNiCo 2"], OptionsEditing.ParseAliases(" A2,ALNICO II ,, AlNiCo 2, "));
        Assert.Empty(OptionsEditing.ParseAliases(""));
        Assert.Equal("A2, ALNICO II", OptionsEditing.FormatAliases(["A2", "ALNICO II"]));
    }

    [Fact]
    public void ArchiveAndMove()
    {
        var l = List(new OptionItem("A"), new OptionItem("B"), new OptionItem("C"));
        OptionsEditing.SetArchived(l.Items[1], true);
        Assert.True(l.Items[1].Archived);
        Assert.Equal(2, OptionsEditing.ActiveCount(l));
        OptionsEditing.SetArchived(l.Items[1], false);
        Assert.Null(l.Items[1].Archived); // not written as false
        Assert.True(OptionsEditing.Move(l, 0, 2));
        Assert.Equal(["B", "C", "A"], l.Items.Select(i => i.Value));
        Assert.True(OptionsEditing.Move(l, 2, 0));
        Assert.Equal(["A", "B", "C"], l.Items.Select(i => i.Value));
        Assert.False(OptionsEditing.Move(l, 1, 1));
        Assert.False(OptionsEditing.Move(l, 0, 3));
    }

    [Fact]
    public void VisibleListsLeaveOutHiddenFields()
    {
        var ids = OptionsEditing.VisibleLists(Options.Defaults).Select(l => l.Id).ToList();
        Assert.DoesNotContain("polarity", ids);
        Assert.DoesNotContain("guitarModel", ids);
        Assert.Contains("magnetType", ids);
        Assert.Equal(Options.Defaults.Lists.Count - Options.HiddenFieldIds.Count, ids.Count);
    }

    [Fact]
    public void UnmappedDeviceValues()
    {
        var l = List(new OptionItem("Alnico 2", aliases: ["A2"]));
        Capture Cap(string? v) => new() { DeviceConstruction = v is null ? [] : new() { ["magnetType"] = v } };
        var caps = new[] { Cap("A2"), Cap("alnico 2"), Cap(" CERAMIC "), Cap("CERAMIC"), Cap("ALNICO 5"), Cap(""), Cap(null) };
        Assert.Equal(["ALNICO 5", "CERAMIC"], OptionsEditing.UnmappedDeviceValues(l, caps));
        l.DeviceKey = null;
        Assert.Empty(OptionsEditing.UnmappedDeviceValues(l, caps));
    }

    [Fact]
    public void CopyIsIndependent()
    {
        var o = Options.Defaults;
        var d = OptionsEditing.Copy(o);
        d.Lists[0].Items[0].Label = "Changed";
        d.Lists[0].Items.Add(new OptionItem("New"));
        Assert.NotEqual("Changed", o.Lists[0].Items[0].Label);
        Assert.Equal(o.Lists[0].Items.Count + 1, d.Lists[0].Items.Count);
    }

    /// Edits the Mac-written sample options.json through the Store and checks the file is what the Mac would write:
    /// same lists and keys, only the edited parts changed, archived written only when true, no nulls.
    [Fact]
    public void EditedOptionsStayMacCompatible()
    {
        using var root = new TempRoot();
        var samplePath = Path.Combine(Shared.LibrarySample, "config", "options.json");
        Directory.CreateDirectory(Path.GetDirectoryName(root.Paths.Options)!);
        File.Copy(samplePath, root.Paths.Options);
        var store = new Store(root.Paths);

        var draft = OptionsEditing.Copy(store.LoadOptions());
        var magnets = draft.Lists.First(l => l.Id == "magnetType");
        var first = magnets.Items[0];
        var originalValue = first.Value;
        first.Label = "Alnico II";                                                    // rename: label only
        first.Aliases = OptionsEditing.ParseAliases(OptionsEditing.FormatAliases(first.Aliases) + ", A-2");
        OptionsEditing.SetArchived(magnets.Items[1], true);
        Assert.True(OptionsEditing.AddValue(magnets, "Samarium cobalt"));
        Assert.True(OptionsEditing.Move(magnets, magnets.Items.Count - 1, 0));
        store.SaveOptions(draft);

        var expected = JsonNode.Parse(File.ReadAllText(samplePath))!;
        var eMagnets = expected["lists"]!.AsArray().First(l => (string?)l!["id"] == "magnetType")!["items"]!.AsArray();
        eMagnets[0]!["label"] = "Alnico II";
        eMagnets[0]!["aliases"]!.AsArray().Add("A-2");
        eMagnets[1]!["archived"] = true;
        eMagnets.Insert(0, new JsonObject { ["aliases"] = new JsonArray(), ["label"] = "Samarium cobalt", ["value"] = "Samarium cobalt" });

        var written = JsonNode.Parse(File.ReadAllText(root.Paths.Options))!;
        Shared.AssertJsonEqual(expected, written);
        Assert.Equal(originalValue, written["lists"]![draft.Lists.IndexOf(magnets)]!["items"]![1]!["value"]!.GetValue<string>()); // value unchanged

        // Every item has exactly the keys Swift's Codable reads (value, label, aliases required; archived optional, true).
        foreach (var list in written["lists"]!.AsArray())
        {
            Assert.NotNull(list!["id"]); Assert.NotNull(list["label"]); Assert.NotNull(list["items"]);
            foreach (var item in list["items"]!.AsArray())
            {
                var keys = item!.AsObject().Select(kv => kv.Key).ToHashSet();
                Assert.Subset(new HashSet<string> { "value", "label", "aliases", "archived" }, keys);
                Assert.Superset(new HashSet<string> { "value", "label", "aliases" }, keys);
                if (item["archived"] is { } a) Assert.True(a.GetValue<bool>());
            }
        }
        Assert.DoesNotContain("null", File.ReadAllText(root.Paths.Options));
        Assert.Single(store.ListBackups()); // a snapshot is taken before the edit, as on the Mac
    }

    [Fact]
    public void UnknownFieldsSurviveASave()
    {
        using var root = new TempRoot();
        Directory.CreateDirectory(Path.GetDirectoryName(root.Paths.Options)!);
        File.WriteAllText(root.Paths.Options, """
            {"lists":[{"id":"x","label":"X","future":1,"items":[{"value":"A","label":"A","aliases":[],"colour":"red"}]}],"version":2}
            """);
        var store = new Store(root.Paths);
        var o = OptionsEditing.Copy(store.LoadOptions());
        OptionsEditing.AddValue(o.Lists[0], "B");
        store.SaveOptions(o);
        var w = JsonNode.Parse(File.ReadAllText(root.Paths.Options))!;
        Assert.Equal(2, w["version"]!.GetValue<int>());
        Assert.Equal(1, w["lists"]![0]!["future"]!.GetValue<int>());
        Assert.Equal("red", w["lists"]![0]!["items"]![0]!["colour"]!.GetValue<string>());
        Assert.Equal("B", w["lists"]![0]!["items"]![1]!["value"]!.GetValue<string>());
    }
}
