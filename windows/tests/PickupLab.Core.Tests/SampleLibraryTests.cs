using System.Text.Json.Nodes;
using Xunit;
using static PickupLab.Core.Tests.TestLibrary;

namespace PickupLab.Core.Tests;

/// The built-in Tonefinder reference library (Swift: SampleLibraryTests, GoldenTests `samples()`).
public class BuiltInSampleTests
{
    static Library Lib(List<Capture> caps, List<Pickup> picks) => new(caps, picks, Options.Defaults, []);

    [Fact]
    public void AllSamplesLoad()
    {
        Assert.Equal(54, SampleLibrary.Items.Count);
        Assert.Equal(54, SampleLibrary.Ids.Distinct().Count());
        foreach (var it in SampleLibrary.Items)
        {
            Assert.True(it.Pickup.IsSample);
            Assert.Contains(SampleLibrary.Tag, it.Pickup.Tags);
            Assert.Equal(it.Pickup.Id, it.Capture.PickupId);
            Assert.False(it.Capture.InGuitar);
        }
    }

    /// The reference files spell an unlisted type three ways ("single", "Single", "SINGLE"): the library shows one,
    /// and keeps the analyser's own text as the device value.
    [Fact]
    public void UnlistedValuesShareOneSpelling()
    {
        var items = SampleLibrary.Items;
        var lib = Lib(items.Select(i => i.Capture).ToList(), items.Select(i => i.Pickup).ToList());
        var types = lib.Views.Select(v => v.Field("pickupType")).Distinct().ToList();
        Assert.Contains("Single", types);
        Assert.DoesNotContain("single", types);
        Assert.DoesNotContain("SINGLE", types);
        var raws = lib.Views.Select(v => v.Fields.FirstOrDefault(f => f.Id == "pickupType" && f.Value == "Single")?.DeviceRaw)
            .OfType<string>().ToHashSet();
        Assert.Equal(new HashSet<string> { "single", "Single", "SINGLE" }, raws);
    }

    /// Each sample, built exactly as the Mac app builds it.
    [Fact]
    public void MatchesGolden()
    {
        var g = Shared.GoldenNode("samples.json").AsObject();
        var items = SampleLibrary.Items;
        var lib = Lib(items.Select(i => i.Capture).ToList(), items.Select(i => i.Pickup).ToList());
        var rows = new JsonArray();
        foreach (var it in items)
        {
            var c = Shared.ToNode(it.Capture)!.AsObject();
            c.Remove("data");
            c["points"] = it.Capture.Data.Freq.Count;
            var v = lib.View(it.Pickup.Id)!;
            rows.Add(new JsonObject
            {
                ["pickup"] = Shared.ToNode(it.Pickup), ["capture"] = c, ["dna"] = J(v.Dna), ["dnaSource"] = v.DnaSource.Id(),
            });
        }
        Shared.AssertJsonEqual(g, new JsonObject { ["count"] = items.Count, ["outputMedian"] = lib.OutputMedian, ["samples"] = rows });
    }

    /// A fresh data folder shows the samples, and nothing about them is written to it.
    [Fact]
    public void MergedNotWritten()
    {
        using var root = new TempRoot();
        var (caps, picks) = new Store(root.Paths).LoadWithSamples();
        Assert.Equal(54, picks.Pickups.Count);
        Assert.Equal(54, caps.Captures.Count);
        Assert.False(File.Exists(root.Paths.Pickups));
        Assert.False(File.Exists(root.Paths.Samples));
    }

    /// Archiving a sample goes to samples.json only; it isn't counted as the user's archived pickup.
    [Fact]
    public void ArchiveRoundTrip()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        var id = SampleLibrary.Ids[0];
        store.SetStatus(PickupStatus.Archived, [id]);
        Assert.Equal([id], store.LoadSampleState().Archived);
        Assert.False(File.Exists(root.Paths.Pickups));
        var (caps, picks) = store.LoadWithSamples();
        Assert.Equal(PickupStatus.Archived, picks.Pickups.First(p => p.Id == id).EffectiveStatus);
        var lib = Lib(caps.Captures, picks.Pickups);
        Assert.Equal(53, lib.Views.Count);
        Assert.Equal(0, lib.HiddenOrArchivedCount);
        Assert.False(lib.HasOwnPickups);
        // Hiding a sample archives it; restoring clears the state.
        store.SetStatus(PickupStatus.Hidden, [SampleLibrary.Ids[1]]);
        Assert.Equal(2, store.LoadSampleState().Archived.Count);
        store.SetStatus(PickupStatus.Active, SampleLibrary.Ids.Take(2).ToList());
        Assert.Empty(store.LoadSampleState().Archived);
        (caps, picks) = store.LoadWithSamples();
        Assert.Equal(54, Lib(caps.Captures, picks.Pickups).Views.Count);
    }

    /// A user capture with the same file contents replaces the sample.
    [Fact]
    public void UserCopyWins()
    {
        var s = SampleLibrary.Items[0];
        var cap = s.Capture.Copy();
        cap.PickupId = "my-pickup";
        var m = SampleLibrary.Merged([cap], [], new SampleState());
        Assert.Equal(53, m.Pickups.Count);
        Assert.DoesNotContain(m.Pickups, p => p.Id == s.Pickup.Id);
    }

    /// "Hide sample data" leaves every sample out and keeps the archived list.
    [Fact]
    public void HiddenRoundTrip()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        store.SetStatus(PickupStatus.Archived, [SampleLibrary.Ids[0]]);
        store.SetSamplesHidden(true);
        var st = store.LoadSampleState();
        Assert.True(st.Hidden);
        Assert.Equal([SampleLibrary.Ids[0]], st.Archived);
        Assert.Empty(store.LoadWithSamples().Pickups.Pickups);
        store.SetStatus(PickupStatus.Archived, [SampleLibrary.Ids[1]]);
        st = store.LoadSampleState();
        Assert.True(st.Hidden);
        Assert.Equal(2, st.Archived.Count);
        store.SetSamplesHidden(false);
        var picks = store.LoadWithSamples().Pickups.Pickups;
        Assert.Equal(54, picks.Count);
        Assert.Equal(2, picks.Count(p => p.EffectiveStatus == PickupStatus.Archived));
        var old = System.Text.Json.JsonSerializer.Deserialize<SampleState>("""{"archived":["x"]}""")!;
        Assert.Equal(["x"], old.Archived);
        Assert.False(old.Hidden);
    }

    /// Corrections to the supplied files (shared/sample-library/README.md).
    [Fact]
    public void Corrections()
    {
        var bb = SampleLibrary.Items.First(i => i.Capture.FileName.StartsWith("36_BURSTBUCKER_BRIDGE"));
        Assert.Equal(5.097, bb.Capture.Metrics.InductanceH);
        var fr = SampleLibrary.Items.First(i => i.Capture.FileName.StartsWith("59_P90_LINDYFRALIN_BRIDGE"));
        Assert.Equal(2150, fr.Capture.Metrics.LoadedResonantHz);
        // Files with no measurements (Burns Trisonic, Charlie Christian) are left out: every sample has a curve and a peak.
        Assert.All(SampleLibrary.Items, i =>
        {
            Assert.NotNull(i.Capture.Metrics.LoadedResonantHz);
            Assert.Contains(i.Capture.Data.Loaded, v => (v ?? 0) != 0);
        });
        Assert.All(SampleLibrary.Items, i => Assert.All(i.Capture.Integrity, f => Assert.True(TonefinderParser.IsIntegrityFlag(f))));
    }

    /// Text in a device field that isn't a value reads as not set, never as 0.
    [Fact]
    public void DeviceTextPlaceholders()
    {
        Assert.Null(Options.DeviceValue(" n.a. "));
        Assert.Null(Options.DeviceValue("N.A."));
        Assert.Null(Options.DeviceValue("Pending"));
        Assert.Null(Options.DeviceValue("by hand", numeric: true));
        Assert.Equal("by hand", Options.DeviceValue("by hand"));
        Assert.Equal("18 grams", Options.DeviceValue("18 grams", numeric: true));
        var r = Options.Resolve(Options.Defaults,
            new Dictionary<string, string> { ["fillingFactor"] = "by hand", ["turns"] = "n.a.", ["windingMode"] = "N.A." },
            new Dictionary<string, string>());
        foreach (var id in new[] { "fillingFactor", "turns", "windingMode" })
        {
            var f = r.First(x => x.Id == id);
            Assert.Equal("", f.Value);
            Assert.Equal(ResolvedField.SourceKind.None, f.Source);
            Assert.Null(f.DeviceRaw);
        }
        Assert.True(TonefinderParser.IsIntegrityFlag("[P1]Q FULL BW"));
        Assert.False(TonefinderParser.IsIntegrityFlag("Info from www.example.com"));
        Assert.False(TonefinderParser.IsIntegrityFlag("n.a."));
        Assert.False(TonefinderParser.IsIntegrityFlag("0"));
    }

    /// Delete never removes a sample.
    [Fact]
    public void DeleteIgnoresSamples()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        try { store.DeleteFromLibrary(SampleLibrary.Ids.Take(3).ToList()); } catch { }
        Assert.Equal(54, store.LoadWithSamples().Pickups.Pickups.Count);
    }
}
