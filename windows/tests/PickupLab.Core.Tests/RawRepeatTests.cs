using Xunit;

namespace PickupLab.Core.Tests;

/// Ports of the raw file name tests in CoreTests.swift.
public class RawRepeatTests
{
    static byte[] Variant(int n) => [.. Shared.FixtureBytes("PAF_BRIDGE.txt"), .. Enumerable.Repeat((byte)10, n)];

    static void Put(DataPaths paths, string rel, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(paths.RawFile(rel))!);
        File.WriteAllBytes(paths.RawFile(rel), bytes);
    }

    /// 2.0.0 saved repeats as "NAME (2).txt": they're still found, and new repeats are numbered after them.
    [Fact]
    public void NumbersCountBothStyles()
    {
        using var root = new TempRoot();
        var paths = root.Paths;
        string Save(int n) => Sync.SaveRaw(Variant(n), Sync.Sha256(Variant(n)), "G_PAF", "2026-12-27", paths);
        Assert.Equal("raw/2026-12-27/G_PAF.txt", Save(1));
        Put(paths, "raw/2026-12-27/G_PAF (2).txt", Variant(2));
        Assert.Equal("raw/2026-12-27/versions/3/G_PAF.txt", Save(3));
        Assert.Equal("raw/2026-12-27/G_PAF (2).txt", Save(2));
        Assert.Equal("raw/2026-12-27/versions/3/G_PAF.txt", Save(3));
    }

    [Theory]
    [InlineData("AAA", "old")] [InlineData("AAA", "new")] [InlineData("AAA", "mixed")]
    [InlineData("xyz", "old")] [InlineData("xyz", "new")] [InlineData("xyz", "mixed")]
    public void RebuildKeepsRepeatsInOrder(string stem, string style)
    {
        using var root = new TempRoot();
        var want = new List<string>();
        for (var n = 1; n <= 11; n++)
        {
            var old = style == "old" || (style == "mixed" && n < 6);
            var rel = n == 1 ? $"raw/2026-12-27/{stem}.txt" : old ? $"raw/2026-12-27/{stem} ({n}).txt" : $"raw/2026-12-27/versions/{n}/{stem}.txt";
            Put(root.Paths, rel, Variant(n));
            want.Add(rel);
        }
        var store = new Store(root.Paths);
        var r = store.ReimportFromRaw(new InGuitarRule());
        Assert.Equal((11, 0), (r.Captures, r.Errors));
        Assert.Single(store.LoadPickups().Pickups);
        Assert.Equal(want, store.LoadCaptures().Captures.OrderBy(c => c.Version).Select(c => c.RawPath));
    }

    /// A device file whose own name looks like a pre-0.4.0 raw copy keeps it.
    [Fact]
    public void TidyLeavesRealNamesAlone()
    {
        using var root = new TempRoot();
        var caps = new CapturesDb();
        var picks = new PickupsDb();
        var cap = Sync.ImportBytes(Shared.FixtureBytes("G_PAF.txt"), "X__1a2b3c4d.txt", 1, caps, picks, root.Paths, new InGuitarRule())!;
        var store = new Store(root.Paths);
        store.SaveCaptures(caps);
        store.SavePickups(picks);
        Assert.Equal(0, store.TidyRawNames());
        Assert.True(File.Exists(root.Paths.RawFile(cap.RawPath)));
    }

    /// The first sync after importing a file by hand has nothing to add, so it takes no library backup.
    [Fact]
    public async Task SyncAfterManualImportTakesNoBackup()
    {
        using var root = new TempRoot();
        var bytes = Shared.FixtureBytes("PAF_BRIDGE.txt");
        var file = Path.Combine(root.Path, "AAA.txt");
        File.WriteAllBytes(file, bytes);
        var store = new Store(root.Paths);
        Assert.Equal(1, store.ImportFiles([file], new InGuitarRule()).Added);
        var before = store.ListBackups();
        var r = await store.SyncAsync(new FakeDevice(new Dictionary<string, byte[]> { ["AAA.txt"] = bytes }));
        Assert.True(r.Ok && r.NewCaptures.Count == 0 && r.Unchanged == 1);
        Assert.Equal(before, store.ListBackups());
        Assert.Equal(bytes.Length, store.LoadCaptures().Index["AAA.txt"].Size);
    }
}
