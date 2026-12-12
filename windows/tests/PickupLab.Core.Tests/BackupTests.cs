// Ports of BackupTests (CoreTests.swift), plus zip-format checks against the Mac app's `ditto --keepParent` layout.
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace PickupLab.Core.Tests;

public class BackupTests
{
    static async Task<Store> Library(TempRoot root, params string[] files)
    {
        var store = new Store(root.Paths);
        await store.SyncAsync(new FakeDevice(files));
        return store;
    }

    static Pickup PickupNamed(Store store, string name) => store.LoadPickups().Pickups.First(p => p.Name == name);

    [Fact]
    public async Task ExportImportMergesAndResolvesConflicts()
    {
        using var rootA = new TempRoot();
        using var rootB = new TempRoot();
        var a = await Library(rootA, "G_PAF.txt", "PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt");
        var b = await Library(rootB, "G_PAF.txt", "GIBSON_BURST2_#1.txt");

        var pa = PickupNamed(a, "G_PAF"); pa.Maker = "Maker A"; pa.Notes = "from A";
        a.UpdatePickup(pa);
        var pb = PickupNamed(b, "G_PAF"); pb.Maker = "Maker B";
        b.UpdatePickup(pb);

        var zip = Path.Combine(rootA.Path, "out", Store.BackupFileName());
        var m = a.ExportBackup(zip, "test");
        Assert.True(m.Pickups == 3 && m.Captures == 3 && m.RawFiles == 3);
        Assert.True(File.Exists(zip));

        var backup = Store.OpenBackup(zip);
        try
        {
            var plan = b.PlanImport(backup);
            Assert.Equal(["PAF_BRIDGE", "SEYMOUR_-_JB"], plan.NewPickups.Select(p => p.Name).Order(StringComparer.Ordinal));
            Assert.Equal(2, plan.NewCaptures.Count);
            Assert.Equal(1, plan.OnlyInLibrary);
            var conflict = Assert.Single(plan.Conflicts);
            Assert.Equal("G_PAF", conflict.Mine.Name);
            Assert.Equal(["Maker", "Notes"], conflict.Changes.Select(c => c.Field));

            var r = b.ApplyBackup(backup, new Dictionary<string, MergeChoice> { [conflict.Id] = MergeChoice.UseBackup });
            Assert.True(r.PickupsAdded == 2 && r.CapturesAdded == 2 && r.ConflictsFromBackup == 1 && r.RawFilesCopied == 2);
            Assert.Equal("2 pickups added, 2 captures added, 1 updated from the backup", r.Summary);
            var after = b.LoadPickups().Pickups;
            Assert.Equal(4, after.Count);
            Assert.Equal("Maker A", after.First(p => p.Name == "G_PAF").Maker);
            // Every capture belongs to exactly one pickup, and raw files are in place.
            var caps = b.LoadCaptures().Captures;
            Assert.Equal(4, caps.Count);
            foreach (var c in caps)
            {
                Assert.Equal([c.PickupId], after.Where(p => p.CaptureIds.Contains(c.Id)).Select(p => p.Id));
                Assert.True(File.Exists(b.Paths.RawFile(c.RawPath)));
            }
            // Importing the same backup again finds nothing to do.
            Assert.True(b.PlanImport(backup).IsEmpty);
        }
        finally
        {
            Store.Discard(backup);
        }
        Assert.False(Directory.Exists(backup.Folder));
    }

    [Fact]
    public async Task KeepMineAndDeletedPickupsStayDeletedUnlessRestored()
    {
        using var rootA = new TempRoot();
        using var rootB = new TempRoot();
        var a = await Library(rootA, "G_PAF.txt", "PAF_BRIDGE.txt");
        var b = await Library(rootB, "G_PAF.txt", "PAF_BRIDGE.txt");
        var pa = PickupNamed(a, "G_PAF"); pa.Tags = ["a"]; a.UpdatePickup(pa);
        var pb = PickupNamed(b, "G_PAF"); pb.Tags = ["b"]; b.UpdatePickup(pb);
        b.DeleteFromLibrary([PickupNamed(b, "PAF_BRIDGE").Id]);

        var zip = Path.Combine(rootA.Path, "backup.zip");
        a.ExportBackup(zip, "test");
        var backup = Store.OpenBackup(zip);
        try
        {
            var plan = b.PlanImport(backup);
            Assert.True(plan.NewPickups.Count == 0 && plan.DeletedHere.Count == 1 && plan.Conflicts.Count == 1);

            b.ApplyBackup(backup, new Dictionary<string, MergeChoice>()); // default keeps mine, no restore
            Assert.Equal(["b"], PickupNamed(b, "G_PAF").Tags);
            Assert.Single(b.LoadPickups().Pickups);

            var r = b.ApplyBackup(backup, new Dictionary<string, MergeChoice>(), plan.DeletedHere.Select(c => c.Id).ToHashSet());
            Assert.True(r.CapturesRestored == 1 && r.PickupsAdded == 1);
            Assert.Equal(2, b.LoadPickups().Pickups.Count);
            Assert.Null(b.LoadCaptures().DeletedIds);
        }
        finally
        {
            Store.Discard(backup);
        }
    }

    [Fact]
    public void RejectsZipsThatAreNotBackups()
    {
        using var root = new TempRoot();
        var src = Path.Combine(root.Path, "junk");
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "a.txt"), "hi");
        var zip = Path.Combine(root.Path, "junk.zip");
        Zip.CreateKeepingParent(src, zip);
        var e = Assert.Throws<BackupException>(() => Store.OpenBackup(zip));
        Assert.Equal(BackupErrorKind.NotABackup, e.Kind);
        Assert.Null(Store.SafeRelative("raw/../../etc/passwd"));
        Assert.Equal("2026-12-01/A.txt", Store.SafeRelative("raw/2026-12-01/A.txt"));

        // Not a zip at all.
        var notZip = Path.Combine(root.Path, "x.zip");
        File.WriteAllText(notZip, "hello");
        Assert.Equal(BackupErrorKind.ZipFailed, Assert.Throws<BackupException>(() => Store.OpenBackup(notZip)).Kind);
    }

    [Fact]
    public void NewerFormatIsRefused()
    {
        using var root = new TempRoot();
        var top = Path.Combine(root.Path, "PickupLab-Backup-future");
        Directory.CreateDirectory(Path.Combine(top, "db"));
        File.WriteAllText(Path.Combine(top, "manifest.json"), """{"app":"Pickup Lab","appVersion":"9","captures":0,"createdAt":"","format":2,"pickups":0,"rawFiles":0}""");
        File.WriteAllText(Path.Combine(top, "db", "pickups.json"), """{"pickups":[]}""");
        var zip = Path.Combine(root.Path, "future.zip");
        Zip.CreateKeepingParent(top, zip);
        var e = Assert.Throws<BackupException>(() => Store.OpenBackup(zip));
        Assert.Equal("This backup was made by a newer version of Pickup Lab (format 2). Update the app to import it.", e.Message);
    }

    [Fact]
    public void ZipEntriesEscapingTheFolderAreRefused()
    {
        using var root = new TempRoot();
        var zip = Path.Combine(root.Path, "evil.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(z.CreateEntry("top/../../evil.txt").Open());
            w.Write("x");
        }
        Assert.Equal(BackupErrorKind.ZipFailed, Assert.Throws<BackupException>(() => Store.OpenBackup(zip)).Kind);
        Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "evil.txt")));
    }

    // MARK: The shared sample library

    static string CopyOfSample(TempRoot root)
    {
        var dst = Path.Combine(root.Path, "library");
        FileUtil.CopyDirectory(Shared.LibrarySample, dst);
        return dst;
    }

    /// A backup of shared/library-sample (a folder the Mac app wrote) carries every file byte for byte
    /// and imports into an empty library as the same records.
    [Fact]
    public void SampleLibraryRoundTripsThroughABackup()
    {
        using var root = new TempRoot();
        var lib = CopyOfSample(root);
        var store = new Store(new DataPaths(lib));
        var zip = Path.Combine(root.Path, "PickupLab-Backup-2026-12-12_1200.zip");
        var m = store.ExportBackup(zip, "test");
        Assert.True(m.Format == 1 && m.App == "Pickup Lab" && m.Pickups == 4 && m.Captures == 4 && m.RawFiles == 4);

        // Layout: one top folder named after the zip, forward slashes, the Mac app's folders under it.
        using (var z = ZipFile.OpenRead(zip))
        {
            var names = z.Entries.Select(e => e.FullName).ToList();
            Assert.All(names, n => Assert.StartsWith("PickupLab-Backup-2026-12-12_1200/", n));
            Assert.All(names, n => Assert.DoesNotContain('\\', n));
            foreach (var want in new[] { "manifest.json", "db/captures.json", "db/pickups.json", "config/options.json",
                                         "raw/2026-12-02/GIBSON_BURST2_#1__a2f869ca.txt" })
                Assert.Contains($"PickupLab-Backup-2026-12-12_1200/{want}", names);
        }

        var backup = Store.OpenBackup(zip);
        try
        {
            Assert.Equal("PickupLab-Backup-2026-12-12_1200", Path.GetFileName(backup.Folder));
            foreach (var rel in new[] { "db/captures.json", "db/pickups.json", "db/sync-log.json", "db/updates.json", "config/options.json",
                                        "raw/2026-12-01/G_PAF__6837916d.txt", "raw/2026-12-02/SEYMOUR_-_JB__bfede4cd.txt" })
                Assert.Equal(File.ReadAllBytes(Path.Combine(Shared.LibrarySample, rel)), File.ReadAllBytes(Path.Combine(backup.Folder, rel)));

            using var empty = new TempRoot();
            var target = new Store(empty.Paths);
            var plan = target.PlanImport(backup);
            Assert.Equal(4, plan.NewPickups.Count);
            Assert.Equal(["G_PAF", "GIBSON_BURST2_#1", "PAF_BRIDGE", "SEYMOUR_-_JB"], plan.NewPickups.Select(p => p.Name));
            var r = target.ApplyBackup(backup, new Dictionary<string, MergeChoice>());
            Assert.True(r.PickupsAdded == 4 && r.CapturesAdded == 4 && r.RawFilesCopied == 4);
            // Added in name order, so compare by id.
            var samplePickups = JsonFile.Read<PickupsDb>(Path.Combine(Shared.LibrarySample, "db", "pickups.json"))!.Pickups;
            Shared.AssertJsonEqual(Shared.ToNode(samplePickups.OrderBy(p => p.Id, StringComparer.Ordinal).ToList()),
                                   Shared.ToNode(target.LoadPickups().Pickups.OrderBy(p => p.Id, StringComparer.Ordinal).ToList()));
            var sample = JsonFile.Read<CapturesDb>(Path.Combine(Shared.LibrarySample, "db", "captures.json"))!;
            var got = target.LoadCaptures();
            Shared.AssertJsonEqual(Shared.ToNode(sample.Captures.OrderBy(c => c.Id, StringComparer.Ordinal).ToList()),
                                   Shared.ToNode(got.Captures.OrderBy(c => c.Id, StringComparer.Ordinal).ToList()));
            Shared.AssertJsonEqual(Shared.ToNode(sample.Index), Shared.ToNode(got.Index));
            foreach (var c in got.Captures)
                Assert.Equal(c.Sha256, Sync.Sha256(File.ReadAllBytes(target.Paths.RawFile(c.RawPath))));
        }
        finally
        {
            Store.Discard(backup);
        }
    }

    /// A zip laid out the way `ditto -c -k --sequesterRsrc --keepParent` writes it: directory entries, the backup
    /// folder on top, and AppleDouble `._*` files under `__MACOSX/` (and loose, from older tools).
    [Fact]
    public void DittoStyleZipOpens()
    {
        using var root = new TempRoot();
        var lib = CopyOfSample(root);
        var zip = Path.Combine(root.Path, "PickupLab-Backup-2026-12-01_0900.zip");
        const string top = "PickupLab-Backup-2026-12-01_0900";
        var manifest = """{"app":"Pickup Lab","appVersion":"0.1.9","captures":4,"createdAt":"2026-12-01T09:00:00.000Z","format":1,"pickups":4,"rawFiles":4}""";
        using (var z = new ZipArchive(File.Create(zip), ZipArchiveMode.Create, false, Encoding.UTF8))
        {
            void Add(string name, byte[] data)
            {
                using var s = z.CreateEntry(name).Open();
                s.Write(data);
            }
            z.CreateEntry($"{top}/");
            Add($"{top}/manifest.json", Bytes.Of(manifest));
            foreach (var dir in new[] { "db", "config", "raw", "raw/2026-12-01", "raw/2026-12-02" }) z.CreateEntry($"{top}/{dir}/");
            foreach (var f in Directory.EnumerateFiles(lib, "*", SearchOption.AllDirectories))
                Add($"{top}/{Path.GetRelativePath(lib, f).Replace('\\', '/')}", File.ReadAllBytes(f));
            var appleDouble = new byte[] { 0x00, 0x05, 0x16, 0x07, 0, 2, 0, 0 };
            z.CreateEntry("__MACOSX/");
            z.CreateEntry($"__MACOSX/{top}/");
            Add($"__MACOSX/{top}/._manifest.json", appleDouble);
            Add($"__MACOSX/{top}/db/._pickups.json", appleDouble);
            Add($"{top}/raw/2026-12-01/._G_PAF__6837916d.txt", appleDouble);
            Add($"{top}/.DS_Store", appleDouble);
        }

        var backup = Store.OpenBackup(zip);
        try
        {
            Assert.Equal(1, backup.Manifest.Format);
            Assert.Equal("0.1.9", backup.Manifest.AppVersion);
            Assert.Equal(4, backup.Pickups.Pickups.Count);
            Assert.Equal(4, backup.Captures.Captures.Count);
            Assert.NotNull(backup.Options);
            var extracted = Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(backup.Folder)!, "*", SearchOption.AllDirectories)
                .Select(Path.GetFileName).ToList();
            Assert.DoesNotContain("__MACOSX", extracted);
            Assert.DoesNotContain(extracted, n => n!.StartsWith("._", StringComparison.Ordinal) || n == ".DS_Store");
        }
        finally
        {
            Store.Discard(backup);
        }
    }

    static bool HasDitto => OperatingSystem.IsMacOS() && File.Exists("/usr/bin/ditto");

    static void Ditto(params string[] args)
    {
        var p = Process.Start(new ProcessStartInfo("/usr/bin/ditto", args) { RedirectStandardError = true })!;
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, p.StandardError.ReadToEnd());
    }

    /// On a Mac, a zip made by the real `ditto` (as the Mac app does) opens, and ours unpacks with `ditto -x -k`.
    [Fact]
    public void InteroperatesWithRealDittoOnMac()
    {
        if (!HasDitto) return;
        using var root = new TempRoot();
        var lib = CopyOfSample(root);
        var top = Path.Combine(root.Path, "stage", "PickupLab-Backup-ditto");
        Directory.CreateDirectory(Path.GetDirectoryName(top)!);
        FileUtil.CopyDirectory(lib, top);
        File.WriteAllText(Path.Combine(top, "manifest.json"),
            """{"app":"Pickup Lab","appVersion":"mac","captures":4,"createdAt":"2026-12-01T09:00:00.000Z","format":1,"pickups":4,"rawFiles":4}""");
        // An extended attribute makes ditto add an AppleDouble entry under __MACOSX/.
        Process.Start("/usr/bin/xattr", ["-w", "com.example.test", "1", Path.Combine(top, "manifest.json")])!.WaitForExit();
        var macZip = Path.Combine(root.Path, "mac.zip");
        Ditto("-c", "-k", "--sequesterRsrc", "--keepParent", top, macZip);
        using (var z = ZipFile.OpenRead(macZip)) Assert.Contains(z.Entries, e => e.FullName.StartsWith("__MACOSX/", StringComparison.Ordinal));

        var backup = Store.OpenBackup(macZip);
        try
        {
            Assert.Equal("mac", backup.Manifest.AppVersion);
            Assert.Equal(4, backup.Pickups.Pickups.Count);
        }
        finally
        {
            Store.Discard(backup);
        }

        // The other way: a zip from this code, unpacked by ditto, has the backup folder on top.
        var ours = Path.Combine(root.Path, "PickupLab-Backup-ours.zip");
        new Store(new DataPaths(lib)).ExportBackup(ours, "win");
        var outDir = Path.Combine(root.Path, "unzipped");
        Ditto("-x", "-k", ours, outDir);
        Assert.Equal(["PickupLab-Backup-ours"], Directory.GetFileSystemEntries(outDir).Select(Path.GetFileName));
        Assert.Equal(File.ReadAllBytes(Path.Combine(lib, "db", "pickups.json")),
                     File.ReadAllBytes(Path.Combine(outDir, "PickupLab-Backup-ours", "db", "pickups.json")));
    }
}

public class SampleLibraryTests
{
    [Fact]
    public void SlugMatchesGolden()
    {
        var golden = Shared.GoldenNode("options.json")["slug"]!.AsObject();
        Assert.NotEmpty(golden);
        foreach (var (input, expected) in golden)
            Assert.Equal(expected!.GetValue<string>(), Sync.Slug(input));
    }

    static readonly string[] ImportOrder = ["G_PAF.txt", "PAF_BRIDGE.txt", "GIBSON_BURST2_#1.txt", "SEYMOUR_-_JB.txt"];

    /// Importing the fixtures as the Mac app did gives the records in shared/library-sample/db
    /// (timestamps and the user edits the generator added aside), and the same raw files.
    [Fact]
    public void ImportingTheFixturesMatchesTheMacLibrary()
    {
        using var root = new TempRoot();
        var paths = root.Paths;
        var caps = new CapturesDb();
        var picks = new PickupsDb();
        foreach (var f in ImportOrder)
        {
            var bytes = Shared.FixtureBytes(f);
            Assert.NotNull(Sync.ImportBytes(bytes, f, bytes.Length, caps, picks, paths, new InGuitarRule()));
        }
        foreach (var c in caps.Captures) caps.Index[c.FileName] = new IndexEntry { Size = c.DeviceSize, CaptureId = c.Id };

        var sampleCaps = JsonFile.Read<CapturesDb>(Path.Combine(Shared.LibrarySample, "db", "captures.json"))!;
        var samplePicks = JsonFile.Read<PickupsDb>(Path.Combine(Shared.LibrarySample, "db", "pickups.json"))!;

        Assert.Equal(sampleCaps.Captures.Select(c => (c.Id, c.RawPath, c.PickupId, c.Version, c.InGuitar, c.FileName, c.DeviceSize)),
                     caps.Captures.Select(c => (c.Id, c.RawPath, c.PickupId, c.Version, c.InGuitar, c.FileName, c.DeviceSize)));
        Assert.Equal(["g-paf", "paf-bridge", "gibson-burst2-1", "seymour-jb"], picks.Pickups.Select(p => p.Id));
        Shared.AssertJsonEqual(Shared.ToNode(sampleCaps.Index), Shared.ToNode(caps.Index));

        // Whole records, minus timestamps (captures) and minus timestamps and the generator's edits (pickups).
        var expC = Shared.ToNode(sampleCaps.Captures)!.AsArray();
        var gotC = Shared.ToNode(caps.Captures)!.AsArray();
        foreach (var n in expC.Concat(gotC)) n!.AsObject().Remove("importedAt");
        Shared.AssertJsonEqual(expC, gotC);

        var expP = Shared.ToNode(samplePicks.Pickups)!.AsArray();
        var gotP = Shared.ToNode(picks.Pickups)!.AsArray();
        foreach (var n in expP.Concat(gotP))
            foreach (var k in new[] { "createdAt", "updatedAt", "construction", "maker", "tags", "notes", "status" })
                n!.AsObject().Remove(k);
        Shared.AssertJsonEqual(expP, gotP);

        // Same raw files, byte for byte, at the same relative paths.
        foreach (var c in caps.Captures)
            Assert.Equal(File.ReadAllBytes(new DataPaths(Shared.LibrarySample).RawFile(c.RawPath)), File.ReadAllBytes(paths.RawFile(c.RawPath)));
        var ours = Directory.EnumerateFiles(paths.Raw, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(paths.Raw, f).Replace('\\', '/')).Order(StringComparer.Ordinal);
        var theirs = Directory.EnumerateFiles(Path.Combine(Shared.LibrarySample, "raw"), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Path.Combine(Shared.LibrarySample, "raw"), f).Replace('\\', '/')).Order(StringComparer.Ordinal);
        Assert.Equal(theirs, ours);

        // Importing the same bytes again is a no-op.
        Assert.Null(Sync.ImportBytes(Shared.FixtureBytes("G_PAF.txt"), "G_PAF.txt", 1, caps, picks, paths, new InGuitarRule()));
    }

    /// A Store opened on the Mac app's folder reads it, and a rebuild from raw/ keeps every id, path and grouping.
    [Fact]
    public void StoreReadsAndRebuildsTheMacLibrary()
    {
        using var root = new TempRoot();
        var lib = Path.Combine(root.Path, "library");
        FileUtil.CopyDirectory(Shared.LibrarySample, lib);
        var store = new Store(new DataPaths(lib));
        Assert.Equal(4, store.LoadCaptures().Captures.Count);
        Assert.Equal(["0123456789abcdef"], store.LoadCaptures().DeletedIds!);
        Assert.Equal(PickupStatus.Archived, store.LoadPickups().Pickups.First(p => p.Id == "seymour-jb").Status);
        var updates = store.LoadUpdates();
        Assert.Equal(["deadbeef"], updates.Dismissed["G_PAF.txt"]);
        Assert.Equal(2, store.LoadSyncLog().Count);

        foreach (var c in store.LoadCaptures().Captures)
            Assert.True(store.HasVerifiedBackup(c.FileName, c.DeviceSize));

        var before = store.LoadCaptures();
        var r = store.ReimportFromRaw(new InGuitarRule());
        Assert.Equal((4, 4, 0), r);
        var after = store.LoadCaptures();
        Assert.Equal(before.Captures.Select(c => (c.Id, c.RawPath, c.PickupId, c.FileName)).Order(),
                     after.Captures.Select(c => (c.Id, c.RawPath, c.PickupId, c.FileName)).Order());
        Assert.Equal("Example Pickups", store.LoadPickups().Pickups.First(p => p.Id == "paf-bridge").Maker);
        // Raw files are never touched.
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Shared.LibrarySample, "raw"), "*", SearchOption.AllDirectories))
            Assert.Equal(File.ReadAllBytes(f), File.ReadAllBytes(Path.Combine(lib, "raw", Path.GetRelativePath(Path.Combine(Shared.LibrarySample, "raw"), f))));
    }
}

public class StandardCompareTests
{
    /// The order Swift's `localizedStandardCompare` gives on macOS for the same list (checked with swift on a Mac).
    [Fact]
    public void MatchesFoundationOrder()
    {
        string[] expected = ["a b", "a_b", "a-b", "a01", "A1", "ab", "eclair", "Eclair", "éclair", "G_PAF", "GIBSON_BURST2_#1", "PAF_BRIDGE",
                             "Pickup 9", "pickup 10", "SEYMOUR_-_JB", "Uni", "Ünï", "x.2", "x(1)", "x#1", "x1", "Zeta"];
        var shuffled = expected.Reverse().ToList();
        Assert.Equal(expected, shuffled.Order(StandardComparer.Instance));
    }
}
