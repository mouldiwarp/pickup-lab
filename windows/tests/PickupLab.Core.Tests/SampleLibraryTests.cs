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
        Assert.Equal(59, SampleLibrary.Items.Count);
        Assert.Equal(59, SampleLibrary.Ids.Distinct().Count());
        foreach (var it in SampleLibrary.Items)
        {
            Assert.True(it.Pickup.IsSample);
            Assert.Contains(SampleLibrary.Tag, it.Pickup.Tags);
            Assert.Equal(it.Pickup.Id, it.Capture.PickupId);
            Assert.False(it.Capture.InGuitar);
        }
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
        Assert.Equal(59, picks.Pickups.Count);
        Assert.Equal(59, caps.Captures.Count);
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
        Assert.Equal(58, lib.Views.Count);
        Assert.Equal(0, lib.HiddenOrArchivedCount);
        Assert.False(lib.HasOwnPickups);
        // Hiding a sample archives it; restoring clears the state.
        store.SetStatus(PickupStatus.Hidden, [SampleLibrary.Ids[1]]);
        Assert.Equal(2, store.LoadSampleState().Archived.Count);
        store.SetStatus(PickupStatus.Active, SampleLibrary.Ids.Take(2).ToList());
        Assert.Empty(store.LoadSampleState().Archived);
        (caps, picks) = store.LoadWithSamples();
        Assert.Equal(59, Lib(caps.Captures, picks.Pickups).Views.Count);
    }

    /// A user capture with the same file contents replaces the sample.
    [Fact]
    public void UserCopyWins()
    {
        var s = SampleLibrary.Items[0];
        var cap = s.Capture.Copy();
        cap.PickupId = "my-pickup";
        var m = SampleLibrary.Merged([cap], [], new SampleState());
        Assert.Equal(58, m.Pickups.Count);
        Assert.DoesNotContain(m.Pickups, p => p.Id == s.Pickup.Id);
    }

    /// Delete never removes a sample.
    [Fact]
    public void DeleteIgnoresSamples()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        try { store.DeleteFromLibrary(SampleLibrary.Ids.Take(3).ToList()); } catch { }
        Assert.Equal(59, store.LoadWithSamples().Pickups.Pickups.Count);
    }
}
