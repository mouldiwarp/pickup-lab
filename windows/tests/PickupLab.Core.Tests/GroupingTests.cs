// Store.MergePickups / Store.SplitCapture (Swift: Store.mergePickups(into:from:) and Store.splitCapture(_:)),
// checked on the JSON files written, since the Mac app reads the same folder.
using System.Text.Json.Nodes;
using Xunit;

namespace PickupLab.Core.Tests;

public class GroupingTests
{
    static async Task<(TempRoot Root, Store Store)> TwoPickups()
    {
        var root = new TempRoot();
        var store = new Store(root.Paths);
        await store.SyncAsync(new FakeDevice("G_PAF.txt", "PAF_BRIDGE.txt"));
        return (root, store);
    }

    static JsonObject ReadJson(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    static JsonObject PickupJson(DataPaths paths, string id) =>
        ReadJson(paths.Pickups)["pickups"]!.AsArray().Select(n => n!.AsObject()).Single(p => (string?)p["id"] == id);

    static Dictionary<string, string> PickupIdsByCapture(DataPaths paths) =>
        ReadJson(paths.Captures)["captures"]!.AsArray().ToDictionary(c => (string)c!["id"]!, c => (string)c!["pickupId"]!);

    /// Adds construction keys straight into pickups.json, as a newer app version or Pickup Designer might.
    static void AddConstructionInFile(DataPaths paths, string id, Dictionary<string, string> values)
    {
        var db = ReadJson(paths.Pickups);
        var p = db["pickups"]!.AsArray().Select(n => n!.AsObject()).Single(p => (string?)p["id"] == id);
        var c = p["construction"]!.AsObject();
        foreach (var (k, v) in values) c[k] = v;
        File.WriteAllText(paths.Pickups, db.ToJsonString());
    }

    [Fact]
    public async Task MergeMovesCapturesAndKeepsTargetConstruction()
    {
        var (root, store) = await TwoPickups();
        using var _ = root;
        var caps = store.LoadCaptures().Captures;
        var gpaf = caps.Single(c => c.FileName == "G_PAF.txt").Id;
        var bridge = caps.Single(c => c.FileName == "PAF_BRIDGE.txt").Id;
        AddConstructionInFile(root.Paths, "paf-bridge", new() { ["magnetType"] = "Alnico 5", ["notAKnownField"] = "target's" });
        AddConstructionInFile(root.Paths, "g-paf", new()
        {
            ["magnetType"] = "Ceramic", ["notAKnownField"] = "source's", ["coreLength"] = "62", ["futureKey"] = "kept",
        });
        var before = store.ListBackups().Count;

        store.MergePickups("paf-bridge", "g-paf");

        Assert.Equal(before + 1, store.ListBackups().Count);
        Assert.Equal("before merging g-paf into paf-bridge", store.BackupReason(store.ListBackups()[0]));
        var all = ReadJson(root.Paths.Pickups)["pickups"]!.AsArray();
        Assert.Single(all);
        var p = PickupJson(root.Paths, "paf-bridge");
        Assert.Equal([bridge, gpaf], p["captureIds"]!.AsArray().Select(n => (string)n!).ToList());
        var construction = p["construction"]!.AsObject();
        Assert.Equal("Alnico 5", (string?)construction["magnetType"]);       // target keeps its own value
        Assert.Equal("target's", (string?)construction["notAKnownField"]);
        Assert.Equal("62", (string?)construction["coreLength"]);              // missing ones come from the source
        Assert.Equal("kept", (string?)construction["futureKey"]);
        Assert.All(PickupIdsByCapture(root.Paths).Values, id => Assert.Equal("paf-bridge", id));
    }

    [Fact]
    public async Task MergeDoesNotDuplicateCaptureIds()
    {
        var (root, store) = await TwoPickups();
        using var _ = root;
        var gpaf = store.LoadCaptures().Captures.Single(c => c.FileName == "G_PAF.txt").Id;
        // A target that already lists one of the source's captures (e.g. after a hand edit or a merged backup).
        var picks = store.LoadPickups();
        picks.Pickups.Single(p => p.Id == "paf-bridge").CaptureIds.Add(gpaf);
        store.SavePickups(picks);

        store.MergePickups("paf-bridge", "g-paf");

        var ids = store.LoadPickups().Pickups.Single().CaptureIds;
        Assert.Equal(2, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public async Task MergeIgnoresSameOrMissingIds()
    {
        var (root, store) = await TwoPickups();
        using var _ = root;
        var before = File.ReadAllText(root.Paths.Pickups);
        var backups = store.ListBackups().Count;

        store.MergePickups("g-paf", "g-paf");
        store.MergePickups("g-paf", "nope");
        store.MergePickups("nope", "g-paf");

        Assert.Equal(before, File.ReadAllText(root.Paths.Pickups));
        Assert.Equal(backups, store.ListBackups().Count); // no snapshot when nothing happens
    }

    [Fact]
    public async Task SplitMakesANewPickupWithAFreeId()
    {
        var (root, store) = await TwoPickups();
        using var _ = root;
        var caps = store.LoadCaptures().Captures;
        var gpaf = caps.Single(c => c.FileName == "G_PAF.txt");
        var bridge = caps.Single(c => c.FileName == "PAF_BRIDGE.txt").Id;
        AddConstructionInFile(root.Paths, "paf-bridge", new() { ["futureKey"] = "kept" });
        // Keep the id "g-paf" taken, so the split pickup has to be "g-paf-2".
        store.MergePickups("g-paf", "paf-bridge");

        var id = store.SplitCapture(bridge);

        Assert.Equal("paf-bridge", id); // free again after the merge removed it
        Assert.Equal($"before splitting {bridge}", store.BackupReason(store.ListBackups()[0]));

        store.MergePickups("g-paf", "paf-bridge");
        var id2 = store.SplitCapture(gpaf.Id);
        Assert.Equal("g-paf-2", id2);
        var np = PickupJson(root.Paths, "g-paf-2");
        Assert.Equal(gpaf.Name, (string?)np["name"]);
        Assert.Equal([gpaf.Id], np["captureIds"]!.AsArray().Select(n => (string)n!).ToList());
        Assert.Empty(np["construction"]!.AsObject());
        Assert.False(string.IsNullOrEmpty((string?)np["createdAt"]));
        var owner = PickupJson(root.Paths, "g-paf");
        Assert.Equal([bridge], owner["captureIds"]!.AsArray().Select(n => (string)n!).ToList());
        Assert.Equal("kept", (string?)owner["construction"]!["futureKey"]); // merged in, and untouched by the split
        var byCapture = PickupIdsByCapture(root.Paths);
        Assert.Equal("g-paf-2", byCapture[gpaf.Id]);
        Assert.Equal("g-paf", byCapture[bridge]);
    }

    [Fact]
    public async Task SplitRefusesAnOnlyCapture()
    {
        var (root, store) = await TwoPickups();
        using var _ = root;
        var gpaf = store.LoadCaptures().Captures.Single(c => c.FileName == "G_PAF.txt").Id;
        var before = File.ReadAllText(root.Paths.Pickups);
        var backups = store.ListBackups().Count;

        Assert.Null(store.SplitCapture(gpaf));
        Assert.Null(store.SplitCapture("no-such-capture"));

        Assert.Equal(before, File.ReadAllText(root.Paths.Pickups));
        Assert.Equal(backups, store.ListBackups().Count);
    }
}
