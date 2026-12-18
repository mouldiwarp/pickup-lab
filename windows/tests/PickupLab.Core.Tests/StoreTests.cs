// Ports of SyncTests, HousekeepingTests, PollingTests and LibraryDeleteTests in Tests/PickupLabCoreTests/CoreTests.swift.
// Swift tests that go through `Library` check the same facts on the stored records here (Library.cs is ported separately).
using Xunit;

namespace PickupLab.Core.Tests;

public class SyncTests
{
    [Fact]
    public async Task IncrementalAndVersioned()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        var dev = new FakeDevice("G_PAF.txt", "PAF_BRIDGE.txt", "GIBSON_BURST2_#1.txt");

        var r1 = await store.SyncAsync(dev);
        Assert.True(r1.Ok);
        Assert.Equal(3, r1.NewCaptures.Count);
        Assert.Equal("3 new, 0 unchanged", r1.Message);
        var caps = store.LoadCaptures();
        Assert.Equal(3, caps.Captures.Count);
        Assert.True(caps.Captures.First(c => c.FileName == "G_PAF.txt").InGuitar);
        Assert.False(caps.Captures.First(c => c.FileName == "GIBSON_BURST2_#1.txt").InGuitar);
        foreach (var c in caps.Captures)
        {
            Assert.Matches(@"^raw/\d{4}-\d{2}-\d{2}/[^/\\]+__[0-9a-f]{8}\.txt$", c.RawPath);
            Assert.True(File.Exists(root.Paths.RawFile(c.RawPath)));
            Assert.Equal(c.Sha256, Sync.Sha256(File.ReadAllBytes(root.Paths.RawFile(c.RawPath))));
        }

        // Second sync: nothing downloaded.
        dev.Downloads = [];
        var r2 = await store.SyncAsync(dev);
        Assert.Empty(dev.Downloads);
        Assert.Equal("0 new, 3 unchanged", r2.Message);

        // Changed file on the device: one download, new version linked to the old one, same pickup.
        dev.Files["PAF_BRIDGE.txt"] = [.. dev.Files["PAF_BRIDGE.txt"], .. Bytes.Of("\n")];
        var r3 = await store.SyncAsync(dev, new SyncOptions { AskBeforeUpdating = false });
        Assert.Equal(["PAF_BRIDGE.txt"], dev.Downloads);
        Assert.Single(r3.NewCaptures);
        var v = store.LoadCaptures().Captures.Where(c => c.FileName == "PAF_BRIDGE.txt").OrderBy(c => c.Version).ToList();
        Assert.Equal(2, v.Count);
        Assert.True(v[1].Version == 2 && v[1].PreviousId == v[0].Id && v[1].PickupId == v[0].PickupId);

        // Offline is reported, not thrown.
        dev.Offline = true;
        var r4 = await store.SyncAsync(dev);
        Assert.True(r4.Offline == true && !r4.Ok);
        Assert.Equal("Device not reachable. offline", r4.Message);

        // Backups were taken and the log is newest first.
        Assert.NotEmpty(store.ListBackups());
        var log = store.LoadSyncLog();
        Assert.Equal(4, log.Count);
        Assert.True(log[0].Offline);
    }

    /// Swift: toneDnaAddedLaterReplacesEstimate, minus the Library view checks.
    [Fact]
    public async Task ToneDnaAddedLaterIsANewVersionAndKeepsUserDetails()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        var original = Shared.FixtureBytes("PAF_BRIDGE.txt");
        var dev = new FakeDevice(new Dictionary<string, byte[]> { ["PAF_BRIDGE.txt"] = original });
        await store.SyncAsync(dev);
        Assert.Null(store.LoadCaptures().Captures[0].DeviceDna);

        var picks = store.LoadPickups();
        picks.Pickups[0].Notes = "keep me";
        store.SavePickups(picks);

        var text = Bytes.Text(original);
        foreach (var (k, val) in new[] { ("Brightness", 41), ("Clarity", 52), ("Compression", 63), ("Attack", 34), ("Body", 75) })
            text = text.Replace($"\n{k},\r\n", $"\n{k},{val}\r\n");
        dev.Files["PAF_BRIDGE.txt"] = Bytes.Of(text);
        var r = await store.SyncAsync(dev, new SyncOptions { AskBeforeUpdating = false });
        Assert.Single(r.NewCaptures);

        var p = Assert.Single(store.LoadPickups().Pickups);
        Assert.Equal(2, p.CaptureIds.Count);
        Assert.Equal("keep me", p.Notes);
        var v2 = store.LoadCaptures().Captures.Single(c => c.Version == 2);
        Assert.Equal(41, v2.DeviceDna!.Brightness);
        Assert.Equal(75, v2.DeviceDna.Body);
    }

    /// Same-size edit: only a full (checksum) check can see it. It's held for the user, not applied.
    [Fact]
    public async Task FullCheckStagesSameSizeChangeUntilAccepted()
    {
        using var root = new TempRoot();
        var paths = root.Paths;
        var store = new Store(paths);
        var original = Shared.FixtureBytes("PAF_BRIDGE.txt");
        var dev = new FakeDevice(new Dictionary<string, byte[]> { ["PAF_BRIDGE.txt"] = original });
        await store.SyncAsync(dev);

        var text = Bytes.Text(original);
        var line = text.Split("\r\n").First(l => l.StartsWith("Temperature,", StringComparison.Ordinal));
        var swapped = line[..^1] + (line[^1] == '1' ? "2" : "1");
        text = text.Replace(line + "\r\n", swapped + "\r\n");
        dev.Files["PAF_BRIDGE.txt"] = Bytes.Of(text);
        Assert.Equal(original.Length, dev.Files["PAF_BRIDGE.txt"].Length);

        // A quick check doesn't download it (same size).
        dev.Downloads = [];
        var quick = await store.SyncAsync(dev);
        Assert.True(dev.Downloads.Count == 0 && quick.NewCaptures.Count == 0);

        // A full check downloads everything, spots the change and stages it.
        var full = new SyncOptions { FullCheck = true };
        var r = await store.SyncAsync(dev, full);
        Assert.Equal(["PAF_BRIDGE.txt"], r.PendingUpdates!);
        Assert.Empty(r.NewCaptures);
        Assert.StartsWith("Full check: 0 new, 0 unchanged, 1 update waiting", r.Message);
        var u = store.LoadUpdates();
        Assert.Single(u.Pending);
        Assert.NotNull(u.LastFullCheckAt);
        Assert.Equal(["Temperature"], u.Pending[0].Changes.Select(c => c.Key));
        Assert.Single(store.LoadCaptures().Captures);
        Assert.True(File.Exists(Path.Combine(paths.Incoming, u.Pending[0].StagedFile)));

        // Running it again doesn't stage a duplicate.
        await store.SyncAsync(dev, full);
        Assert.Single(store.LoadUpdates().Pending);

        // Rebuilding from raw/ never applies a waiting update.
        store.ReimportFromRaw(new InGuitarRule());
        Assert.Single(store.LoadCaptures().Captures);

        // Accepting adds version 2 of the same pickup.
        Assert.Equal(1, store.AcceptUpdates([u.Pending[0].Id], new InGuitarRule()).Applied);
        var caps = store.LoadCaptures().Captures;
        Assert.Equal(2, caps.Count);
        Assert.Single(caps.Select(c => c.PickupId).Distinct());
        Assert.Equal(2, caps.Max(c => c.Version));
        Assert.Empty(store.LoadUpdates().Pending);
        Assert.False(File.Exists(Path.Combine(paths.Incoming, u.Pending[0].StagedFile)));

        // Nothing left to find afterwards.
        var again = await store.SyncAsync(dev, full);
        Assert.True(again.PendingUpdates is null && again.NewCaptures.Count == 0);
    }

    /// A changed copy of PAF_BRIDGE.txt (one byte longer) waiting on the Updates page, plus a second device file.
    internal static async Task<(Store Store, FakeDevice Dev, PendingUpdate U)> WaitingUpdate(TempRoot root)
    {
        var store = new Store(root.Paths);
        var original = Shared.FixtureBytes("PAF_BRIDGE.txt");
        var dev = new FakeDevice(new Dictionary<string, byte[]> { ["PAF_BRIDGE.txt"] = original, ["G_PAF.txt"] = Shared.FixtureBytes("G_PAF.txt") });
        await store.SyncAsync(dev);
        dev.Files["PAF_BRIDGE.txt"] = [.. original, .. Bytes.Of("\n")];
        await store.SyncAsync(dev);
        return (store, dev, store.LoadUpdates().Pending.Single());
    }

    /// The reported bug: accepting an update while a full check was downloading. The check then saved the library it
    /// had read before, which dropped the accepted version and brought back the update with its waiting copy gone.
    [Fact]
    public async Task AcceptingDuringASyncIsKept()
    {
        using var root = new TempRoot();
        var (store, dev, u) = await WaitingUpdate(root);
        dev.DuringDownload = name =>
        {
            if (name == "G_PAF.txt") store.AcceptUpdates([u.Id], new InGuitarRule());
            return Task.CompletedTask;
        };
        var r = await store.SyncAsync(dev, new SyncOptions { FullCheck = true });
        Assert.True(r.Ok && r.PendingUpdates is null);
        Assert.Contains(store.LoadCaptures().Captures, c => c.Id == u.Id && c.Version == 2);
        Assert.Empty(store.LoadUpdates().Pending);
    }

    [Fact]
    public async Task EditingDuringASyncIsKept()
    {
        using var root = new TempRoot();
        var (store, dev, _) = await WaitingUpdate(root);
        dev.DuringDownload = _ =>
        {
            var p = store.LoadPickups().Pickups[0];
            p.Notes = "edited during sync";
            store.UpdatePickup(p);
            return Task.CompletedTask;
        };
        await store.SyncAsync(dev, new SyncOptions { FullCheck = true });
        Assert.Contains(store.LoadPickups().Pickups, p => p.Notes == "edited during sync");
    }

    /// The state the bug left behind: the waiting copy is gone, but the identical bytes are in raw/. Accepting uses those.
    [Fact]
    public async Task AcceptUsesTheRawCopyWhenTheWaitingOneIsMissing()
    {
        using var root = new TempRoot();
        var (store, _, u) = await WaitingUpdate(root);
        var raw = Path.Combine(root.Paths.Raw, "2020-01-01", $"PAF_BRIDGE__{u.Sha256[..8]}.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(raw)!);
        File.Move(Path.Combine(root.Paths.Incoming, u.StagedFile), raw);

        var r = store.AcceptUpdates([u.Id], new InGuitarRule());
        Assert.Equal(new AcceptResult { Applied = 1, FetchAgain = r.FetchAgain }, r);
        Assert.Empty(r.FetchAgain);
        Assert.Equal($"raw/2020-01-01/PAF_BRIDGE__{u.Sha256[..8]}.txt", store.LoadCaptures().Captures.Single(c => c.Id == u.Id).RawPath);
        Assert.Empty(store.LoadUpdates().Pending);
    }

    /// With no unchanged copy anywhere, the update is cleared rather than failing every time, nothing is added, no
    /// backup is used up, and the next quick sync fetches it and offers it again.
    [Fact]
    public async Task AcceptWithNoCopyFetchesItAgain()
    {
        using var root = new TempRoot();
        var (store, dev, u) = await WaitingUpdate(root);
        File.WriteAllText(Path.Combine(root.Paths.Incoming, u.StagedFile), "tampered");
        var backups = store.ListBackups().Count;

        var r = store.AcceptUpdates([u.Id], new InGuitarRule());
        Assert.Equal(0, r.Applied);
        Assert.Equal(["PAF_BRIDGE.txt"], r.FetchAgain);
        Assert.Equal(2, store.LoadCaptures().Captures.Count);
        Assert.Empty(store.LoadUpdates().Pending);
        Assert.Equal(backups, store.ListBackups().Count);

        dev.Downloads = [];
        var again = await store.SyncAsync(dev);
        Assert.Equal(["PAF_BRIDGE.txt"], dev.Downloads);
        Assert.Equal(["PAF_BRIDGE.txt"], again.PendingUpdates!);
        Assert.Equal(1, store.AcceptUpdates([store.LoadUpdates().Pending.Single().Id], new InGuitarRule()).Applied);
    }

    /// An update already in the library is cleared (by the next sync, or by accepting it), and doesn't stop another.
    [Fact]
    public async Task AcceptClearsOneAlreadyInTheLibrary()
    {
        using var root = new TempRoot();
        var (store, dev, u) = await WaitingUpdate(root);
        store.AcceptUpdates([u.Id], new InGuitarRule());
        var stale = store.LoadUpdates();
        stale.Pending.Add(u);
        store.SaveUpdates(stale);
        dev.Files["G_PAF.txt"] = [.. Shared.FixtureBytes("G_PAF.txt"), .. Bytes.Of("\n")];
        await store.SyncAsync(dev);
        var pending = store.LoadUpdates().Pending;
        Assert.Equal(["G_PAF.txt"], pending.Select(p => p.FileName));

        stale = store.LoadUpdates();
        stale.Pending.Add(u);
        store.SaveUpdates(stale);
        var r = store.AcceptUpdates([u.Id, pending[0].Id], new InGuitarRule());
        Assert.True(r.Applied == 1 && r.AlreadyInLibrary == 1 && r.FetchAgain.Count == 0);
        Assert.Empty(store.LoadUpdates().Pending);
    }

    [Fact]
    public async Task IgnoredUpdateIsNotOfferedAgainButNewFilesStillImport()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        var original = Shared.FixtureBytes("PAF_BRIDGE.txt");
        var dev = new FakeDevice(new Dictionary<string, byte[]> { ["PAF_BRIDGE.txt"] = original });
        await store.SyncAsync(dev);

        dev.Files["PAF_BRIDGE.txt"] = Bytes.Of(Bytes.Text(original).Replace("\nBrightness,\r\n", "\nBrightness,40\r\n"));
        dev.Files["G_PAF.txt"] = Shared.FixtureBytes("G_PAF.txt");
        var r = await store.SyncAsync(dev);
        Assert.Single(r.NewCaptures); // the new file imports straight away
        Assert.Equal(["PAF_BRIDGE.txt"], r.PendingUpdates!);
        Assert.Contains("1 update waiting", r.Message);
        var u = store.LoadUpdates();
        Assert.Contains(u.Pending[0].Changes, c => c.Key == "Brightness" && c.New == "40");
        Assert.False(u.Pending[0].CurveChanged);

        // The next quick check doesn't download it again.
        dev.Downloads = [];
        await store.SyncAsync(dev);
        Assert.Empty(dev.Downloads);

        store.DismissUpdates([u.Pending[0].Id]);
        Assert.Empty(store.LoadUpdates().Pending);
        var again = await store.SyncAsync(dev, new SyncOptions { FullCheck = true });
        Assert.Null(again.PendingUpdates);
        Assert.Equal(2, store.LoadCaptures().Captures.Count);
    }

    [Fact]
    public async Task ReimportKeepsGroupingAndMerge()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        await store.SyncAsync(new FakeDevice("G_PAF.txt", "PAF_BRIDGE.txt"));
        Assert.Equal(2, store.LoadPickups().Pickups.Count);

        store.MergePickups("paf-bridge", "g-paf");
        var picks = store.LoadPickups();
        Assert.True(picks.Pickups.Count == 1 && picks.Pickups[0].CaptureIds.Count == 2);

        var r = store.ReimportFromRaw(new InGuitarRule());
        Assert.Equal((2, 2, 0), r);
        picks = store.LoadPickups();
        Assert.True(picks.Pickups.Count == 1 && picks.Pickups[0].CaptureIds.Count == 2);
        Assert.All(store.LoadCaptures().Captures, c => Assert.Equal("paf-bridge", c.PickupId));
    }

    [Fact]
    public async Task SplitCaptureMakesANewPickup()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        await store.SyncAsync(new FakeDevice("G_PAF.txt", "PAF_BRIDGE.txt"));
        store.MergePickups("paf-bridge", "g-paf");
        var gpaf = store.LoadCaptures().Captures.First(c => c.FileName == "G_PAF.txt");
        Assert.Equal("g-paf", store.SplitCapture(gpaf.Id));
        Assert.Null(store.SplitCapture(gpaf.Id)); // now alone in its pickup
        Assert.Equal("g-paf", store.LoadCaptures().Captures.First(c => c.Id == gpaf.Id).PickupId);
    }

    [Fact]
    public void BackupRotation()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths, backupsToKeep: 3);
        store.SaveOptions(Options.Defaults);
        for (var i = 0; i < 6; i++) store.Snapshot($"test {i}");
        Assert.Equal(3, store.ListBackups().Count);
        Assert.Equal("test 5", store.BackupReason(store.ListBackups()[0]));
    }

    [Fact]
    public void RestoreBackupSnapshotsFirst()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        store.SavePickups(new PickupsDb { Pickups = [Sync.NewPickup("One", [])] });
        var snap = store.Snapshot("one pickup")!;
        store.SavePickups(new PickupsDb());
        store.RestoreBackup(Path.GetFileName(snap));
        Assert.Single(store.LoadPickups().Pickups);
        Assert.Equal($"before restoring {Path.GetFileName(snap)}", store.BackupReason(store.ListBackups()[0]));
    }
}

public class HousekeepingTests
{
    [Fact]
    public async Task DeleteOnlyWithVerifiedBackup()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths) { DeleteDelayMs = 0 };
        var baseDev = new FakeDevice("G_PAF.txt", "PAF_BRIDGE.txt");
        await store.SyncAsync(baseDev);
        // A file that appears after the sync has no local copy.
        baseDev.Files["SEYMOUR_-_JB.txt"] = Shared.FixtureBytes("SEYMOUR_-_JB.txt");
        var dev = new FakeDeletingDevice(baseDev);
        var listing = await dev.ListAsync();

        var results = await store.DeleteFromDeviceAsync(listing, dev);
        Assert.Equal(["G_PAF.txt", "PAF_BRIDGE.txt"], dev.Deleted.Order(StringComparer.Ordinal));
        var jbResult = results.First(x => x.Name == "SEYMOUR_-_JB.txt");
        Assert.False(jbResult.Ok);
        Assert.Equal("Skipped: no verified local backup. Sync first.", jbResult.Message);
        Assert.Equal(2, results.Count(x => x.Ok));
        // Local data untouched.
        Assert.Equal(2, store.LoadCaptures().Captures.Count);
        var entry = store.LoadSyncLog()[0];
        Assert.Equal(["G_PAF.txt", "PAF_BRIDGE.txt"], entry.Deleted!.Order(StringComparer.Ordinal));
        Assert.Equal("Deleted 2 files from device, 1 failed", entry.Message);

        // A corrupted local copy blocks deletion too.
        await store.SyncAsync(baseDev);
        var jb = store.LoadCaptures().Captures.First(c => c.FileName == "SEYMOUR_-_JB.txt");
        File.WriteAllText(root.Paths.RawFile(jb.RawPath), "tampered");
        var r2 = await store.DeleteFromDeviceAsync(await dev.ListAsync(), dev);
        Assert.False(r2[0].Ok);
        Assert.DoesNotContain("SEYMOUR_-_JB.txt", dev.Deleted);
    }

    /// The device acknowledged but still lists the file.
    [Fact]
    public async Task DeleteIsConfirmedByRelisting()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths) { DeleteDelayMs = 0 };
        var baseDev = new FakeDevice("G_PAF.txt");
        await store.SyncAsync(baseDev);
        var stubborn = new StubbornDevice(baseDev);
        var r = await store.DeleteFromDeviceAsync(await baseDev.ListAsync(), stubborn);
        Assert.Equal(new DeviceDeleteResult("G_PAF.txt", false, "The device still lists this file"), r.Single());
        Assert.Equal("Deleted 0 files from device, 1 failed", store.LoadSyncLog()[0].Message);
    }

    sealed class StubbornDevice(FakeDevice inner) : IDeletingDeviceSource
    {
        public Task<List<DeviceFile>> ListAsync(CancellationToken ct = default) => inner.ListAsync(ct);
        public Task<byte[]> DownloadAsync(string name, CancellationToken ct = default) => inner.DownloadAsync(name, ct);
        public Task DeleteFileAsync(string name, CancellationToken ct = default) => Task.CompletedTask;
    }

    /// Swift: hideArchiveRestore, checked on the pickup records instead of Library views.
    [Fact]
    public async Task HideArchiveRestore()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        await store.SyncAsync(new FakeDevice("G_PAF.txt", "SEYMOUR_-_JB.txt"));
        var id = store.LoadPickups().Pickups.First(p => p.Name.Contains("SEYMOUR")).Id;
        PickupStatus Status() => store.LoadPickups().Pickups.First(p => p.Id == id).EffectiveStatus;

        store.SetStatus(PickupStatus.Hidden, [id]);
        Assert.Equal(PickupStatus.Hidden, Status());
        Assert.Equal(1, store.LoadPickups().Pickups.Count(p => p.EffectiveStatus == PickupStatus.Active));
        Assert.Equal("before marking 1 pickup(s) hidden", store.BackupReason(store.ListBackups()[0]));
        store.SetStatus(PickupStatus.Archived, [id]);
        Assert.Equal(PickupStatus.Archived, Status());
        store.SetStatus(PickupStatus.Active, [id]);
        Assert.Null(store.LoadPickups().Pickups.First(p => p.Id == id).Status);
        Assert.DoesNotContain("\"status\"", File.ReadAllText(root.Paths.Pickups));
    }

    [Fact]
    public async Task BulkEditCanOverrideConstructionButNotMeasurements()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        await store.SyncAsync(new FakeDevice("G_PAF.txt", "SEYMOUR_-_JB.txt"));
        var capsBefore = File.ReadAllBytes(root.Paths.Captures);
        var edits = new List<Pickup>();
        foreach (var p in store.LoadPickups().Pickups)
        {
            var e = p.Copy();
            e.Construction["turns"] = "5000";         // device-supplied: now editable
            e.Construction["fillingFactor"] = "0.62";
            e.Construction["potting"] = "Wax";
            e.Maker = "Test maker";
            e.CaptureIds = [];                         // never allowed here
            edits.Add(e);
        }
        store.UpdatePickups(edits);
        Assert.Equal("before bulk edit of 2 pickups", store.BackupReason(store.ListBackups()[0]));
        foreach (var p in store.LoadPickups().Pickups)
        {
            Assert.True(p.Construction["turns"] == "5000" && p.Construction["fillingFactor"] == "0.62");
            Assert.True(p.Construction["potting"] == "Wax" && p.Maker == "Test maker");
            Assert.NotEmpty(p.CaptureIds);
        }
        // Measurements and the device's own construction values stay untouched on the captures.
        Assert.Equal(capsBefore, File.ReadAllBytes(root.Paths.Captures));

        // An edit that changes nothing doesn't save or snapshot.
        var backups = store.ListBackups().Count;
        var before = File.ReadAllBytes(root.Paths.Pickups);
        store.UpdatePickups(store.LoadPickups().Pickups);
        Assert.Equal(backups, store.ListBackups().Count);
        Assert.Equal(before, File.ReadAllBytes(root.Paths.Pickups));
    }
}

public class PollingTests
{
    [Fact]
    public async Task QuietPollsOnlyLogChanges()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        var dev = new FakeDevice("G_PAF.txt");
        var quiet = new SyncOptions { Quiet = true };
        await store.SyncAsync(dev, quiet);        // new file: logged
        await store.SyncAsync(dev, quiet);        // nothing new: not logged
        dev.Offline = true;
        await store.SyncAsync(dev, quiet);        // device off: not logged
        dev.Offline = false;
        dev.Files["PAF_BRIDGE.txt"] = Shared.FixtureBytes("PAF_BRIDGE.txt");
        var r = await store.SyncAsync(dev, quiet); // new file: logged, only it downloaded
        Assert.Equal(["PAF_BRIDGE.txt"], r.Downloaded);
        Assert.Equal(2, store.LoadSyncLog().Count);
        await store.SyncAsync(dev);                // manual sync always logged
        Assert.Equal(3, store.LoadSyncLog().Count);
    }
}

public class LibraryDeleteTests
{
    [Fact]
    public async Task DeletedPickupsStayGoneAfterSyncAndRebuild()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        var dev = new FakeDevice("G_PAF.txt", "PAF_BRIDGE.txt");
        await store.SyncAsync(dev);
        var before = store.LoadPickups().Pickups;
        var target = before.First(p => p.Name == "G_PAF");
        var r = store.DeleteFromLibrary([target.Id]);
        Assert.Equal((1, 1, 0), r);
        Assert.Equal(before.Count - 1, store.LoadPickups().Pickups.Count);
        // Raw file kept; sync and rebuild don't resurrect it.
        await store.SyncAsync(dev);
        store.ReimportFromRaw(new InGuitarRule());
        Assert.Equal(before.Count - 1, store.LoadPickups().Pickups.Count);
        Assert.DoesNotContain(store.LoadCaptures().Captures, c => c.PickupId == target.Id);
        // Manual import brings it back.
        var raw = Directory.GetDirectories(root.Paths.Raw).SelectMany(Directory.GetFiles).ToList();
        store.ImportFiles(raw, new InGuitarRule());
        Assert.Equal(before.Count, store.LoadPickups().Pickups.Count);
    }

    sealed class RecordingTrash : ITrash
    {
        public List<string> Moved { get; } = [];
        public void MoveToTrash(string path) { Moved.Add(path); File.Delete(path); }
    }

    [Fact]
    public async Task TrashRawUsesTheSuppliedRecycleBinAndNeverDeletesByDefault()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        await store.SyncAsync(new FakeDevice("G_PAF.txt", "PAF_BRIDGE.txt"));
        var caps = store.LoadCaptures().Captures;

        // No recycle bin supplied: nothing is deleted and nothing is counted.
        var gpaf = caps.First(c => c.FileName == "G_PAF.txt");
        Assert.Equal((1, 1, 0), store.DeleteFromLibrary(["g-paf"], trashRaw: true));
        Assert.True(File.Exists(root.Paths.RawFile(gpaf.RawPath)));

        var trash = new RecordingTrash();
        store.Trash = trash;
        var bridge = caps.First(c => c.FileName == "PAF_BRIDGE.txt");
        Assert.Equal((1, 1, 1), store.DeleteFromLibrary(["paf-bridge"], trashRaw: true));
        Assert.Equal([root.Paths.RawFile(bridge.RawPath)], trash.Moved);
        // deletedIds is stored sorted.
        Assert.Equal(new[] { bridge.Id, gpaf.Id }.Order(StringComparer.Ordinal), store.LoadCaptures().DeletedIds!);
    }
}

public class SyncCancelTests
{
    /// Port of cancelStopsAndReports (CoreTests.swift).
    [Fact]
    public async Task CancelStopsAndReports()
    {
        using var root = new TempRoot();
        var store = new Store(root.Paths);
        var dev = new FakeDevice("G_PAF.txt", "PAF_BRIDGE.txt", "GIBSON_BURST2_#1.txt");
        using var cts = new CancellationTokenSource();
        var seen = new List<SyncProgress>();
        var opts = new SyncOptions
        {
            Progress = p => { seen.Add(p); if (p.Checked == 1) cts.Cancel(); },
        };
        var r = await store.SyncAsync(dev, opts, cts.Token);
        Assert.True(r.Ok);
        Assert.Single(dev.Downloads);
        Assert.Equal("Sync cancelled: 1 new, 0 unchanged, 2 not checked", r.Message);
        Assert.Equal([new SyncProgress(0, 3, 0), new SyncProgress(1, 3, 1)], seen);
        Assert.Single(store.LoadCaptures().Captures);
    }
}

public class ResyncTests
{
    // Re-sync a pickup from the analyser (Swift: SyncTests.resync…).

    [Fact]
    public async Task ResyncReplacesEditsWithTheAnalyser()
    {
        using var root = new TempRoot();
        var (store, dev, u) = await SyncTests.WaitingUpdate(root);
        var p = store.LoadPickups().Pickups.Single(x => x.CaptureIds.Contains(u.PreviousCaptureId!));
        p.Construction = new() { ["magnetType"] = "Alnico 2", ["turns"] = "9000", ["coreLength"] = "" };
        p.Notes = "kept";
        store.UpdatePickup(p);
        var backups = store.ListBackups().Count;

        var r = await store.ResyncPickupAsync(p.Id, dev, new InGuitarRule());
        Assert.True(r.Ok && r.Error is null);
        Assert.Equal([u.Id], r.Added);
        Assert.Equal(["magnetType", "turns"], r.ClearedFields);
        var after = store.LoadPickups().Pickups.Single(x => x.Id == p.Id);
        Assert.Empty(after.Construction);
        Assert.Equal("kept", after.Notes);
        Assert.Equal([u.PreviousCaptureId!, u.Id], after.CaptureIds);
        Assert.Empty(store.LoadUpdates().Pending);
        Assert.False(File.Exists(Path.Combine(root.Paths.Incoming, u.StagedFile)));
        Assert.Equal(backups + 1, store.ListBackups().Count);
        Assert.Contains(store.LoadSyncLog(), e => e.Message.StartsWith("Re-synced", StringComparison.Ordinal));

        var again = await store.ResyncPickupAsync(p.Id, dev, new InGuitarRule());
        Assert.True(again.Ok);
        Assert.Empty(again.Added);
        Assert.Equal(["PAF_BRIDGE.txt"], again.Unchanged);
        Assert.Empty(again.ClearedFields);
    }

    [Fact]
    public async Task ResyncChangesNothingWhenItCantFetch()
    {
        using var root = new TempRoot();
        var (store, dev, u) = await SyncTests.WaitingUpdate(root);
        var p = store.LoadPickups().Pickups.Single(x => x.CaptureIds.Contains(u.PreviousCaptureId!));
        p.Construction = new() { ["turns"] = "9000" };
        store.UpdatePickup(p);
        dev.Offline = true;
        var r = await store.ResyncPickupAsync(p.Id, dev, new InGuitarRule());
        Assert.False(r.Ok);
        Assert.NotNull(r.Error);
        dev.Offline = false;
        dev.Files.Remove("PAF_BRIDGE.txt");
        var gone = await store.ResyncPickupAsync(p.Id, dev, new InGuitarRule());
        Assert.False(gone.Ok);
        Assert.Equal(["PAF_BRIDGE.txt"], gone.NotOnDevice);
        Assert.Equal(new Dictionary<string, string> { ["turns"] = "9000" }, store.LoadPickups().Pickups.Single(x => x.Id == p.Id).Construction);
        Assert.Single(store.LoadUpdates().Pending);
    }

    [Fact]
    public async Task ResyncAfterASplitAndSameFileLinks()
    {
        using var root = new TempRoot();
        var (store, dev, u) = await SyncTests.WaitingUpdate(root);
        store.AcceptUpdates([u.Id], new InGuitarRule());
        var original = store.LoadPickups().Pickups.Single(x => x.CaptureIds.Contains(u.Id));
        var splitId = store.SplitCapture(u.Id)!;
        var caps = store.LoadCaptures().Captures;
        var picks = store.LoadPickups().Pickups;
        Assert.Equal([new SameFileLink(splitId, ["PAF_BRIDGE.txt"], [2])], Grouping.SameFile(original.Id, picks, caps));
        Assert.Equal([original.Id], Grouping.SameFile(splitId, picks, caps).Select(l => l.PickupId));
        Assert.Empty(Grouping.SameFile(picks.First(x => x.Id != original.Id && x.Id != splitId).Id, picks, caps));

        var r = await store.ResyncPickupAsync(original.Id, dev, new InGuitarRule());
        Assert.True(r.Ok);
        Assert.Empty(r.Added);
        Assert.Equal(new Dictionary<string, string> { ["PAF_BRIDGE.txt"] = splitId }, r.Elsewhere);

        dev.Files["PAF_BRIDGE.txt"] = [.. Shared.FixtureBytes("PAF_BRIDGE.txt"), .. Bytes.Of("\n\n")];
        var r2 = await store.ResyncPickupAsync(original.Id, dev, new InGuitarRule());
        var added = Assert.Single(r2.Added);
        caps = store.LoadCaptures().Captures;
        picks = store.LoadPickups().Pickups;
        Assert.Equal(original.Id, caps.Single(c => c.Id == added).PickupId);
        Assert.Equal(3, caps.Single(c => c.Id == added).Version);
        Assert.Contains(added, picks.Single(x => x.Id == original.Id).CaptureIds);
        Assert.Equal([u.Id], picks.Single(x => x.Id == splitId).CaptureIds);
    }
}
