using System.Text.Json.Nodes;
using PickupLab.Reports;
using Xunit;
using static PickupLab.Core.Tests.TestLibrary;

namespace PickupLab.Core.Tests;

/// Ports of BatchTests.swift, with the sample batch and its results read from shared/golden/batch.json.
public class BatchTests
{
    static readonly JsonObject G = Shared.GoldenNode("batch.json").AsObject();
    static Batch Sample() => Batch.Read(G["batch"]!.ToJsonString());
    static BatchView View(Batch b) => new("2026-12-14_STRAT", b, new Dictionary<string, string>(), new HashSet<string>());

    [Theory]
    [InlineData(2, new double[0])]
    [InlineData(2, new[] { 0.2, -0.9 })]
    [InlineData(6, new[] { 0.2, -5.97 })]
    [InlineData(8, new[] { 40.0, -1 })]
    [InlineData(2, new[] { double.PositiveInfinity, 1 })]
    public void ChartReachesTheFurthestValueWithinLimits(double extent, double[] positions) =>
        Assert.Equal(extent, BatchView.ChartExtent([new(MetricKey.InductanceH, positions.Select(p => new BatchView.SpreadPoint("a", 1, p, false)).ToList(), null, 1, 1)]));

    [Fact]
    public void Golden()
    {
        var b = Sample();
        var v = View(b);
        Shared.AssertJsonEqual(G["batch"], Shared.ToNode(b));
        Shared.AssertJsonEqual(G, new JsonObject
        {
            ["batch"] = Shared.ToNode(b),
            ["title"] = v.Title,
            ["measured"] = v.Measured,
            ["counts"] = new JsonObject
            {
                ["pass"] = v.Count(QcVerdict.Pass), ["fail"] = v.Count(QcVerdict.Fail),
                ["incomplete"] = v.Count(QcVerdict.Incomplete), ["notMeasured"] = v.Count(null),
            },
            ["units"] = new JsonArray(v.Units.Select(u => (JsonNode)new JsonObject
            {
                ["name"] = u.Name, ["verdict"] = J(u.Verdict?.Id()),
                ["attempts"] = new JsonArray(u.Attempts.Select(a => (JsonNode)new JsonObject
                {
                    ["verdict"] = a.Result.Verdict.Id(), ["reasons"] = Arr(Batch.Reasons(a.Result)),
                }).ToArray()),
            }).ToArray()),
            ["metrics"] = new JsonArray(b.Plan.Tolerances.Select(t => (JsonNode)new JsonObject
            {
                ["metric"] = t.Metric.Id(), ["mean"] = J(v.Mean(t.Metric)), ["failures"] = v.Failures(t.Metric),
            }).ToArray()),
            ["statistics"] = new JsonArray(b.Plan.Tolerances.SelectMany(t => new[] { false, true }.Select(passed =>
            {
                var r = v.Statistics(t.Metric, passed);
                return (JsonNode)new JsonObject { ["metric"] = t.Metric.Id(), ["passedOnly"] = passed, ["count"] = r.Count, ["mean"] = J(r.Mean), ["rsd"] = J(r.Rsd) };
            })).ToArray()),
            ["commonFailures"] = v.CommonFailuresText,
            ["spreads"] = new JsonArray(v.Spreads().Select(s => (JsonNode)new JsonObject
            {
                ["metric"] = s.Metric.Id(), ["mean"] = J(s.Mean), ["low"] = J(s.Low), ["high"] = J(s.High),
                ["points"] = new JsonArray(s.Points.Select(p => (JsonNode)new JsonObject
                {
                    ["name"] = p.Name, ["value"] = J(p.Value), ["position"] = J(p.Position), ["failed"] = p.Failed,
                }).ToArray()),
            }).ToArray()),
            ["chartExtent"] = J(BatchView.ChartExtent(v.Spreads())),
            ["search"] = new JsonArray(G["search"]!.AsArray().Select(q => (JsonNode)new JsonObject
            {
                ["query"] = q!["query"]!.GetValue<string>(), ["matches"] = v.Matches(q["query"]!.GetValue<string>()),
            }).ToArray()),
        });
    }

    [Fact]
    public void ReadsTonefindersKeysAndRefusesHalfAFile()
    {
        var t = Batch.Read("""
            {"Plan":{"ReferenceId":"p-1","BaseName":"PAF_","FirstNumber":1,"Count":1,"Details":{"wireAWG":"42"},
              "Tolerances":[{"metric":"resistance20C","kind":"percent","value":5}]},
             "ReferenceName":"PAF","ReferenceMetrics":{"resistance20C":8000},"StartedAt":"2026-12-01T10:00:00.000Z",
             "Units":[{"Name":"PAF_001","Runs":[{"Name":"PAF_001","CaptureId":"c","PickupId":"p","Metrics":{"resistance20C":8100}}],
             "UsedNames":["PAF_001"]}],"Current":0,"BackedUp":true,"Finished":true,"Exported":false}
            """);
        Assert.Equal("PAF", t.Title);
        Assert.Equal("42", t.Plan.Details["wireAWG"]);
        Assert.Null(t.ReferenceCaptureId);
        Assert.Equal(QcVerdict.Pass, View(t).Units[0].Verdict);
        foreach (var bad in new[] { "{", "{}", "null", "[]", "{\"plan\":null}" })
            Assert.ThrowsAny<Exception>(() => Batch.Read(bad));
    }

    // Library, snapshots and backup files

    static Store NewStore(TempRoot root, params string[] files)
    {
        var s = new Store(root.Paths);
        s.ImportFiles(files.Select(f => Path.Combine(Shared.Fixtures, f)), new InGuitarRule());
        return s;
    }

    /// A batch whose master is `master` and whose pickups are `units` (one measurement each).
    static Batch NewBatch(Store s, string master, string[] units, string started = "2026-12-14T09:00:00.000Z")
    {
        var caps = s.LoadCaptures().Captures;
        Capture Cap(string n) => caps.First(c => c.Name == n);
        var m = Cap(master);
        return new Batch
        {
            Plan = new BatchPlan { ReferenceId = m.PickupId, BaseName = "STRAT_", Count = units.Length, Tolerances = QualityControl.DefaultTolerances.ToList() },
            ReferenceName = m.Name, ReferenceCaptureId = m.Id, ReferenceMetrics = m.Metrics, StartedAt = started,
            Units = units.Select(Cap).Select(c => new BatchUnit
            {
                Name = c.Name,
                Runs = [new BatchRun { Name = c.Name, CaptureId = c.Id, PickupId = c.PickupId, MeasuredAt = c.MeasuredAt, Metrics = c.Metrics }],
            }).ToList(),
        };
    }

    static void Write(Batch b, Store s, string name)
    {
        JsonFile.Write(b, Path.Combine(s.Paths.Batches, name, "batch.json"));
        File.WriteAllText(Path.Combine(s.Paths.Batches, name, "reference.txt"), "copy");
    }

    static Library Lib(Store s) =>
        new(s.LoadCaptures().Captures, s.LoadPickups().Pickups, Options.Defaults, [], s.LoadBatches().Batches);

    static string Json(Batch b) => JsonFile.Serialize(b);
    static Dictionary<string, string> Saved(Store s) => s.LoadBatches().Batches.ToDictionary(kv => kv.Key, kv => Json(kv.Value));

    sealed class FolderTrash : ITrash
    {
        public List<string> Moved { get; } = [];
        public void MoveToTrash(string path) { Moved.Add(path); if (Directory.Exists(path)) Directory.Delete(path, true); else File.Delete(path); }
    }

    /// Only the chosen batches' own pickups and files go. Masters, merged pickups and other files stay.
    [Fact]
    public async Task CleaningUpBatches()
    {
        using var root = new TempRoot();
        var s = new Store(root.Paths);
        var fake = new FakeDevice("PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt", "GIBSON_BURST2_#1.txt");
        await s.SyncAsync(fake);
        Write(NewBatch(s, "PAF_BRIDGE", ["SEYMOUR_-_JB", "GIBSON_BURST2_#1"]), s, "A");
        Write(NewBatch(s, "GIBSON_BURST2_#1", ["PAF_BRIDGE"], "2026-12-01T09:00:00.000Z"), s, "B");

        // GIBSON is the master of B, which isn't chosen. With both chosen, nothing holds it back.
        var lib = Lib(s);
        var a = new BatchCleanup(new HashSet<string> { "A" }, lib);
        Assert.Equal(["SEYMOUR_-_JB"], a.Pickups.Select(v => v.Name));
        Assert.Equal(["GIBSON_BURST2_#1"], a.Kept.Select(k => k.Name));
        Assert.Equal(3, new BatchCleanup(new HashSet<string> { "A", "B" }, lib).Pickups.Count);
        Assert.Empty(new BatchCleanup(new HashSet<string>(), lib).CaptureIds);

        // The device's files are found by what was synced, and only verified ones can go.
        var listing = await fake.ListAsync();
        Assert.Equal(["GIBSON_BURST2_#1.txt", "SEYMOUR_-_JB.txt"], s.DeviceFilesOf(a.CaptureIds, listing).Verified.Select(f => f.Name));
        var r = s.DeviceFilesOf(a.CaptureIds, listing.Select(f => new DeviceFile(f.Name, f.Size + 1)).ToList());
        Assert.Empty(r.Verified);
        Assert.Equal(2, r.Unverified.Count);

        // Merged with the user's own pickup: it stays.
        string Id(string n) => lib.AllViews.First(v => v.Name == n).Id;
        s.MergePickups(Id("SEYMOUR_-_JB"), Id("PAF_BRIDGE"));
        var merged = new BatchCleanup(new HashSet<string> { "A" }, Lib(s));
        Assert.Empty(merged.Pickups);
        Assert.Equal(2, merged.Kept.Count);
    }

    /// The results outlive the pickups, and a deleted batch comes back with the snapshot taken first.
    [Fact]
    public void DeletingBatchPickupsAndRecords()
    {
        using var root = new TempRoot();
        var s = NewStore(root, "PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt");
        var trash = new FolderTrash();
        Write(NewBatch(s, "PAF_BRIDGE", ["SEYMOUR_-_JB"]), s, "A");
        var plan = new BatchCleanup(new HashSet<string> { "A" }, Lib(s));
        // No Recycle Bin: it fails before anything is changed.
        Assert.ThrowsAny<Exception>(() => s.DeleteFromLibrary(plan.Pickups.Select(v => v.Id).ToList(), batches: ["A"]));
        Assert.Equal(2, Lib(s).AllViews.Count);
        s.Trash = trash;
        Assert.Equal(1, s.DeleteFromLibrary(plan.Pickups.Select(v => v.Id).ToList()).Pickups);
        Assert.Equal(["PAF_BRIDGE"], Lib(s).AllViews.Select(v => v.Name));
        Assert.Equal(1, Lib(s).Batches[0].Measured);

        // Unknown names, including ones that point elsewhere, do nothing.
        var before = s.ListBackups().Count;
        s.DeleteFromLibrary([], batches: ["nope", "..", "../db"]);
        Assert.Equal(before, s.ListBackups().Count);
        Assert.Empty(trash.Moved);

        s.DeleteFromLibrary([], batches: ["A"]);
        Assert.Empty(Lib(s).Batches);
        Assert.Single(Lib(s).AllViews);
        Assert.Single(trash.Moved);
        s.RestoreBackup(s.ListBackups()[0]);
        Assert.Single(s.LoadBatches().Batches);
    }

    [Fact]
    public void OneReportPerPickup()
    {
        using var root = new TempRoot();
        var s = NewStore(root, "PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt", "GIBSON_BURST2_#1.txt");
        var b = NewBatch(s, "PAF_BRIDGE", ["SEYMOUR_-_JB", "GIBSON_BURST2_#1"]);
        // One pickup measured twice, listed under its serial name, and one not measured.
        b.Units = [new() { Name = "A/1", Runs = [b.Units[0].Runs[0], b.Units[1].Runs[0]] }, new() { Name = "A2" }];
        Write(b, s, "2026-12-14_STRAT");
        var lib = Lib(s);
        var all = lib.Batches[0].Reports(lib);
        var r = Assert.Single(all);
        Assert.Equal("A-1", r.FileName);
        Assert.Equal("GIBSON_BURST2_#1", r.Capture.Name);
        Assert.Equal(r.Capture.Id, r.View.Primary.Id);
        Assert.Equal("A/1", r.View.Name);
        // The library's own pickup keeps its name.
        Assert.Equal("GIBSON_BURST2_#1", lib.View(r.View.Id)!.Name);
        Assert.Equal(lib.Batches[0].Units[0].Verdict, r.Result.Verdict);
        Assert.Equal(lib.Batches[0].Count(QcVerdict.Pass), lib.Batches[0].Reports(lib, passedOnly: true).Count);
        Assert.Equal("a-b", BatchView.SafeFileName(" a:b. "));
        Assert.Equal("pickup", BatchView.SafeFileName(".."));
    }

    /// One PDF per pickup in a new folder, one record for them all, and what was made is kept when it's stopped.
    [Fact]
    public void ExportsABatchIntoItsOwnFolder()
    {
        using var root = new TempRoot();
        var s = NewStore(root, "PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt", "GIBSON_BURST2_#1.txt");
        Write(NewBatch(s, "PAF_BRIDGE", ["SEYMOUR_-_JB", "GIBSON_BURST2_#1"]), s, "2026-12-14_STRAT");
        var lib = Lib(s);
        var b = lib.Batches[0];
        var spec = ReportSpec.Create([]);
        spec.Sections = new ReportSections { Cover = false, Comparison = false, LoadModel = false, Glossary = false, QualityControl = true };

        // The page about the batch follows the pickup's page, with the master's curve from the library.
        Assert.NotNull(ReportExporter.MasterCurve(s, b, lib));
        var doc = ReportExporter.BuildForBatch(spec, b.Reports(lib)[0], b, null, new AppConfig());
        Assert.Equal(2, ReportExporter.Preview(doc, dpi: 36).Count);

        var steps = new List<int>();
        var all = ReportExporter.ExportBatch(s, spec, b, lib, new AppConfig(), false, out var error, progress: steps.Add);
        Assert.Null(error);
        Assert.Equal(2, all!.Value.Made);
        Assert.Equal([1, 2], steps);
        Assert.Equal(["GIBSON_BURST2_#1.pdf", "SEYMOUR_-_JB.pdf"], Directory.GetFiles(all.Value.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var saved = Assert.Single(s.LoadReportSpecs());
        Assert.Equal(b.Id, saved.BatchId);
        Assert.Equal(Path.GetFileName(all.Value.Folder), saved.Pdf);
        Assert.Equal(2, saved.PickupIds.Count);

        using var stop = new CancellationTokenSource();
        var second = ReportExporter.ExportBatch(s, ReportSpec.Create([]), b, lib, new AppConfig(), false, out _, progress: _ => stop.Cancel(), cancel: stop.Token);
        Assert.Equal(1, second!.Value.Made);
        Assert.NotEqual(all.Value.Folder, second.Value.Folder);
        // Stopped before the first: no empty folder is left behind.
        var folders = Directory.GetDirectories(s.Paths.Reports).Length;
        Assert.Null(ReportExporter.ExportBatch(s, ReportSpec.Create([]), b, lib, new AppConfig(), false, out _, cancel: stop.Token));
        Assert.Equal(folders, Directory.GetDirectories(s.Paths.Reports).Length);
    }

    [Fact]
    public void BatchPickupsStayBehindTheirCard()
    {
        using var root = new TempRoot();
        var s = NewStore(root, "PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt", "GIBSON_BURST2_#1.txt");
        Write(NewBatch(s, "PAF_BRIDGE", ["SEYMOUR_-_JB"]), s, "2026-12-14_STRAT");
        // The first batch's master was measured in an earlier batch: it stays a card of its own.
        Write(NewBatch(s, "GIBSON_BURST2_#1", ["PAF_BRIDGE"], "2026-12-01T09:00:00.000Z"), s, "2026-12-01_OLD");
        Directory.CreateDirectory(Path.Combine(s.Paths.Batches, "broken"));
        File.WriteAllText(Path.Combine(s.Paths.Batches, "broken", "batch.json"), "{");

        Assert.Equal(["broken"], s.LoadBatches().Unreadable);
        var lib = Lib(s);
        Assert.Equal(["2026-12-14_STRAT", "2026-12-01_OLD"], lib.Batches.Select(b => b.Id));
        Assert.Equal(["GIBSON_BURST2_#1", "PAF_BRIDGE"], lib.ViewsIncluding(false).Select(v => v.Name).Order(StringComparer.Ordinal));
        Assert.Equal(3, lib.ViewsIncluding(true).Count);
        Assert.NotNull(lib.Batches[0].ReferencePickupId);

        // The chooser: a master is in its batch and among the user's own pickups, a batch's pickups only in the batch.
        var groups = PickupGroup.List(lib);
        Assert.Equal(["pickups", "2026-12-14_STRAT", "2026-12-01_OLD"], groups.Select(g => g.Id));
        Assert.Equal(["GIBSON_BURST2_#1", "PAF_BRIDGE"], groups[0].Rows.Select(r => r.View.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["PAF_BRIDGE", "SEYMOUR_-_JB"], groups[1].Rows.Select(r => r.View.Name));
        Assert.Equal(1, groups[1].PickupCount);
        Assert.Equal([BatchRole.Master, BatchRole.Latest], groups[1].Rows.Select(r => r.Role!.Value));
        Assert.Null(groups[1].Rows[0].Verdict);
        Assert.Equal(lib.Batches[0].Units[0].Verdict, groups[1].Rows[1].Verdict);
        Assert.Equal(["2026-12-14_STRAT"], PickupGroup.List(lib, "seymour").Select(g => g.Id));
        Assert.Empty(PickupGroup.List(lib, "no such pickup"));

        // A deleted pickup keeps its result in the batch.
        var gone = lib.Batches[0].Units[0].Last!;
        s.DeleteFromLibrary([gone.PickupId!]);
        lib = Lib(s);
        Assert.Null(lib.Batches[0].Units[0].Last!.PickupId);
        Assert.Equal(gone.Result.Verdict, lib.Batches[0].Units[0].Verdict);
    }

    [Fact]
    public void BackupFilesCarryBatchesAndMoreMeasurementsWin()
    {
        using var rootA = new TempRoot();
        using var rootB = new TempRoot();
        var a = NewStore(rootA, "PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt");
        var b = NewStore(rootB, "PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt");
        var full = NewBatch(a, "PAF_BRIDGE", ["SEYMOUR_-_JB"]);
        var empty = Batch.Read(Json(full));
        empty.Units[0].Runs = [];
        Write(full, a, "one"); Write(full, a, "two"); Write(empty, a, "three");
        Write(empty, b, "two"); Write(full, b, "three");

        var zip = Path.Combine(rootA.Path, "backup.zip");
        a.ExportBackup(zip, "test");
        var backup = Store.OpenBackup(zip);
        try
        {
            var plan = b.PlanImport(backup);
            Assert.Equal(["one"], plan.NewBatches);
            Assert.Equal(["two"], plan.UpdatedBatches);
            Assert.False(plan.IsEmpty);

            var r = b.ApplyBackup(backup, new Dictionary<string, MergeChoice>());
            Assert.Equal((1, 1), (r.BatchesAdded, r.BatchesUpdated));
            Assert.Equal(new Dictionary<string, string> { ["one"] = Json(full), ["two"] = Json(full), ["three"] = Json(full) }, Saved(b));
            Assert.Equal(["batch.json", "reference.txt"], Directory.GetFiles(Path.Combine(b.Paths.Batches, "one")).Select(Path.GetFileName).Order());
            Assert.True(b.PlanImport(backup).IsEmpty);

            // The snapshot taken before the import undoes it, batches included.
            b.RestoreBackup(b.ListBackups()[0]);
            Assert.Equal(new Dictionary<string, string> { ["two"] = Json(empty), ["three"] = Json(full) }, Saved(b));
        }
        finally { Store.Discard(backup); }
    }

    [Fact]
    public void RestoringAnOlderSnapshot()
    {
        using var root = new TempRoot();
        var s = NewStore(root, "PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt");
        var none = s.Snapshot("no batches yet")!;
        Write(NewBatch(s, "PAF_BRIDGE", ["SEYMOUR_-_JB"]), s, "one");
        // Made before 3.1.0, so it says nothing about batches: they stay.
        Directory.Move(Path.Combine(none, "batches"), Path.Combine(root.Path, "aside"));
        s.RestoreBackup(Path.GetFileName(none));
        Assert.Single(s.LoadBatches().Batches);
        // Made with none yet: they go, as the pickups added since do.
        Directory.Move(Path.Combine(root.Path, "aside"), Path.Combine(none, "batches"));
        s.RestoreBackup(Path.GetFileName(none));
        Assert.Empty(s.LoadBatches().Batches);
    }
}
