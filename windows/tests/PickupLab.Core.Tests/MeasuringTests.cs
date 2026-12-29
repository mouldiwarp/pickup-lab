using System.Text;
using System.Text.Json.Nodes;
using PickupLab.Reports;
using Xunit;

namespace PickupLab.Core.Tests;

/// Ports of MeasuringTests.swift, the labels golden file, and QR codes checked against the Mac's.
public class MeasuringTests
{
    /// A Tonefinder with the Direct Control firmware, driven by a script of status answers (null = no answer).
    sealed class FakeTonefinder(DirectStatus?[] answers, Dictionary<string, byte[]>? files = null) : IDirectControl, IDeviceSource
    {
        int _next;
        public Exception? StartError;
        public int Starts;
        public List<string> Acknowledged = [];
        public Task<DirectStatus> StatusAsync(CancellationToken ct = default) =>
            Task.FromResult(answers[Math.Min(_next++, answers.Length - 1)] ?? throw DeviceException.Timeout("x"));
        public Task<DirectStatus> StartAsync(DirectJob job) { Starts++; return StartError is { } e ? throw e : Task.FromResult(Status(DirectState.Queued, job)); }
        public Task<DirectStatus> AcknowledgeAsync(string boot, string id) { Acknowledged.Add(id); return Task.FromResult(new DirectStatus(boot, DirectState.Idle)); }
        public Task<List<DeviceFile>> ListAsync(CancellationToken ct = default) => Task.FromResult((files ?? []).Select(f => new DeviceFile(f.Key, f.Value.Length)).ToList());
        public Task<byte[]> DownloadAsync(string name, CancellationToken ct = default) => Task.FromResult((files ?? [])[name]);
    }

    const string Boot = "0123456789abcdef", OtherBoot = "fedcba9876543210";
    static readonly DirectJob Job = new(Boot, new string('a', 32), DirectMode.Pickup, "STRAT_001");
    static DirectStatus Status(DirectState s, DirectJob? j = null, string? boot = null, bool busy = false, string version = Firmware.Required)
    {
        j ??= Job;
        return new(boot ?? j.Boot, s, s == DirectState.Idle ? "" : j.Id, j.Mode, s == DirectState.Completed ? j.Name + ".txt" : "", busy, version);
    }
    static Dictionary<string, byte[]> File1(string fixture) => new() { ["STRAT_001.txt"] = Shared.FixtureBytes(fixture) };

    static async Task<(DirectOutcome, List<string>)> Wait(FakeTonefinder d, DirectJob? j = null, TimeSpan? limit = null, bool fails = false)
    {
        var saved = new List<string>();
        var m = new DirectMeasurement(d, d, TimeSpan.FromMilliseconds(1), limit ?? TimeSpan.FromSeconds(5));
        var o = await m.WaitAsync(j ?? Job, true, (name, _) =>
        {
            if (fails) throw new IOException("full");
            saved.Add(name);
            return Task.CompletedTask;
        });
        return (o, saved);
    }

    [Fact]
    public void StatusAnswers()
    {
        static DirectStatus Read(string s) => DirectStatus.Read(Encoding.UTF8.GetBytes(s));
        var idle = Read("""{"protocol":2,"boot":"0123456789abcdef","state":"idle","id":"","mode":"","file":"","busy":false}""");
        Assert.True(idle is { State: DirectState.Idle, Busy: false });
        var id = new string('a', 32);
        Assert.Equal(DirectMode.Guitar, Read($$"""{"protocol":2,"boot":"0123456789abcdef","state":"completed","id":"{{id}}","mode":"guitar","file":"A.txt","busy":false}""").Mode);
        foreach (var bad in new[]
        {
            "<html>Tonefinder</html>", "[]", "{}",
            """{"protocol":1,"boot":"0123456789abcdef","state":"idle","busy":false}""",
            """{"protocol":2,"boot":"short","state":"idle","busy":false}""",
            """{"protocol":2,"boot":"0123456789abcdef","state":"upgrading","busy":false}""",
            """{"protocol":2,"boot":"0123456789abcdef","state":"running","id":"x","mode":"pickup","file":"","busy":true}""",
            $$"""{"protocol":2,"boot":"0123456789abcdef","state":"completed","id":"{{id}}","mode":"pickup","file":"../x.txt","busy":false}""",
        }) Assert.Throws<DirectControlUnsupportedException>(() => Read(bad));
        Assert.False(DirectControlClient.IsCaptureName("A\n"));
    }

    [Fact]
    public void SoftwareVersion()
    {
        Assert.All(["3.0.2", "3.0.10", "3.1", "4", "3.0.2.1"], v => Assert.True(Firmware.IsEnough(v), v));
        Assert.All(["", "3.0.1", "3.0", "2.9.9", "TF_43", "3.0.2-beta", "3..2", "-3.0.2", "3.0.2 "], v => Assert.False(Firmware.IsEnough(v), v));
        static FirmwareState Read(string s) => FirmwareState.Read(Encoding.UTF8.GetBytes(s));
        const string now = """{"protocol":2,"boot":"0123456789abcdef","state":"idle","id":"","mode":"","file":"","busy":false,"firmware":"TF_43","version":"3.0.2","build":"Dec 29 2026 16:32:22"}""";
        Assert.True(Read(now) is { IsCurrent: true, IsOutdated: false, Version: "3.0.2", Main: "TF_43", Name: "TF_43 (Direct Control 3.0.2)" });
        Assert.Equal((Firmware.Name, "Direct Control 3.0.2", null), ("TF_43 (Direct Control 3.0.2)", Read("""{"version":"3.0.2","firmware":"<b>"}""").Name, new FirmwareState("").Name));
        Assert.Equal((Firmware.Name, null, "Older software (no version given)"), (Read(now).Label, FirmwareState.Unknown.Label, new FirmwareState("").Label));
        Assert.Equal("3.0.2", DirectStatus.Read(Encoding.UTF8.GetBytes(now)).Version);
        // 3.0.1 answers without a version.
        Assert.True(Read("""{"protocol":2,"boot":"0123456789abcdef","state":"idle","id":"","mode":"","file":"","busy":false}""") is { IsOutdated: true, Version: "" });
        Assert.True(Read("""{"version":"3.0.1"}""") is { IsOutdated: true, Version: "3.0.1" });
        Assert.All(["<html>Tonefinder</html>", "", "[]", """{"version":302}"""], s => Assert.Equal(new FirmwareState(""), Read(s)));
        Assert.False(FirmwareState.Unknown.IsCurrent || FirmwareState.Unknown.IsOutdated);
    }

    [Theory]
    [InlineData("")]
    [InlineData("3.0.1")]
    public async Task OldSoftwareIsNeverStarted(string version)
    {
        var d = new FakeTonefinder([Status(DirectState.Idle, version: version)]);
        Assert.Equal(new DirectReady(Problem: Firmware.Short), await new DirectMeasurement(d, d).PrepareAsync("STRAT_001"));
    }

    /// shared/firmware.json is what the release check reads.
    [Fact]
    public void FirmwareFileMatches()
    {
        var o = JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(Shared.RepoRoot, "shared", "firmware.json")))!;
        Assert.Equal(Firmware.Name, (string)o["name"]!);
        Assert.Equal((Firmware.Required, Firmware.Download, Firmware.FileName), ((string)o["version"]!, (string)o["url"]!, (string)o["file"]!));
        Assert.Equal((Firmware.Sha256, Firmware.Size.ToString(), string.Join(" ", Firmware.UpdatesFrom)), ((string)o["sha256"]!, (string)o["size"]!, (string)o["updatesFrom"]!));
    }

    [Fact]
    public async Task ResultIsSavedThenAcknowledged()
    {
        var d = new FakeTonefinder([null, Status(DirectState.Running, busy: true), Status(DirectState.Completed)], File1("PAF_BRIDGE.txt"));
        var (o, files) = await Wait(d);
        Assert.Equal(DirectOutcome.Completed, o);
        Assert.Equal(["STRAT_001.txt"], files);
        Assert.Equal([Job.Id], d.Acknowledged);
    }

    [Fact]
    public async Task AFailedImportIsNotAcknowledged()
    {
        var d = new FakeTonefinder([Status(DirectState.Completed)], File1("PAF_BRIDGE.txt"));
        await Assert.ThrowsAsync<IOException>(() => Wait(d, fails: true));
        Assert.Empty(d.Acknowledged);
    }

    [Fact]
    public async Task OtherEndings()
    {
        var failed = new FakeTonefinder([Status(DirectState.Failed)]);
        Assert.Equal(DirectOutcome.Stopped, (await Wait(failed)).Item1);
        Assert.Single(failed.Acknowledged);
        Assert.Equal(DirectOutcome.Waiting, (await Wait(new([null]), limit: TimeSpan.Zero)).Item1);
        // Restarted without saving anything.
        Assert.Equal(DirectOutcome.NotRecorded, (await Wait(new([Status(DirectState.Idle, boot: OtherBoot)]))).Item1);
        // Restarted, but the file is there.
        var restarted = new FakeTonefinder([Status(DirectState.Idle, boot: OtherBoot)], File1("PAF_BRIDGE.txt"));
        Assert.Equal(DirectOutcome.Completed, (await Wait(restarted)).Item1);
        Assert.Empty(restarted.Acknowledged);
        // A guitar test has no unloaded curve, so it doesn't do for a pickup.
        Assert.Equal(DirectOutcome.Unusable, (await Wait(new([Status(DirectState.Completed)], File1("G_PAF.txt")))).Item1);
        var j = Job with { Mode = DirectMode.Guitar };
        Assert.Equal(DirectOutcome.Completed, (await Wait(new([Status(DirectState.Completed, j)], File1("G_PAF.txt")), j)).Item1);
    }

    [Fact]
    public async Task StopWaitingCancels()
    {
        using var cts = new CancellationTokenSource(50);
        var d = new FakeTonefinder([null]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new DirectMeasurement(d, d, TimeSpan.FromMilliseconds(5)).WaitAsync(Job, true, (_, _) => Task.CompletedTask, cts.Token));
    }

    [Fact]
    public async Task StartIsSentOnce()
    {
        var d = new FakeTonefinder([Status(DirectState.Idle)]);
        var m = new DirectMeasurement(d, d);
        d.StartError = new DirectControlRefusedException("Connect the exciter before measuring.");
        Assert.Equal("The Tonefinder didn't start. It says: Connect the exciter before measuring.", await m.StartAsync(Job));
        d.StartError = DeviceException.Timeout("x");
        Assert.Null(await m.StartAsync(Job));
        Assert.Equal(2, d.Starts);
    }

    [Theory]
    [InlineData("Connect the exciter before measuring.\n", "Connect the exciter before measuring.")]
    [InlineData("", null)]
    [InlineData("{}", null)]
    [InlineData("<html>No</html>", null)]
    [InlineData("Two\nlines", null)]
    public void ReadsWhyAStartWasRefused(string body, string? reason) =>
        Assert.Equal(reason, DirectControlClient.Reason(System.Text.Encoding.UTF8.GetBytes("HTTP/1.0 409 Conflict\r\nContent-Type: text/plain\r\n\r\n" + body)));

    [Fact]
    public async Task ChecksBeforeStarting()
    {
        static Task<DirectReady> Prepare(DirectStatus s, Dictionary<string, byte[]>? files = null, string? finished = null)
        {
            var d = new FakeTonefinder([s], files);
            return new DirectMeasurement(d, d).PrepareAsync("STRAT_001", finished);
        }
        Assert.Equal(Boot, (await Prepare(Status(DirectState.Idle))).Boot);
        Assert.True((await Prepare(Status(DirectState.Idle), new() { ["strat_001.TXT"] = [] })).NameTaken);
        // Our own last job, whose acknowledgement was lost, is cleared; anyone else's isn't.
        Assert.Equal(Boot, (await Prepare(Status(DirectState.Completed), finished: Job.Id)).Boot);
        foreach (var s in new[] { Status(DirectState.Completed), Status(DirectState.Failed), Status(DirectState.Running), Status(DirectState.Idle, busy: true) })
            Assert.NotNull((await Prepare(s, finished: "other")).Problem);
        Assert.NotNull((await Prepare(Status(DirectState.Running), finished: Job.Id)).Problem);
        Assert.NotNull((await Prepare(Status(DirectState.Idle), Enumerable.Range(0, 100).ToDictionary(i => $"F{i}.txt", _ => Array.Empty<byte>()))).Problem);
    }

    // Batches

    [Fact]
    public void BatchNames()
    {
        var rule = new InGuitarRule();
        static BatchPlan P(string b, int f = 9, int c = 8) => new() { BaseName = b, FirstNumber = f, Count = c };
        Assert.Equal(("STRAT_009", "STRAT_016"), (P("STRAT_").Names[0], P("STRAT_").Names[^1]));
        Assert.Null(P("STRAT_").NameProblem(rule));
        foreach (var bad in new[] { P(""), P("A B"), P("FIFTEEN_LETTERS"), P("G_STRAT_"), P("S", -1), P("S", 1, 0), P("S", 1, 101), P("S", 995) })
            Assert.NotNull(bad.NameProblem(rule));
        Assert.Null(P("STRAT_").SpaceProblem(["STRAT_008.txt"], ["OTHER.txt"]));
        Assert.StartsWith("Already on the Tonefinder: STRAT_010.", P("STRAT_").SpaceProblem(["strat_010.txt"], []));
        Assert.StartsWith("Already in your library", P("STRAT_").SpaceProblem(null, ["STRAT_009.txt"]));
        Assert.Contains("room for 5 more captures", P("STRAT_").SpaceProblem(Enumerable.Range(0, 95).Select(i => $"F{i}.txt").ToList(), []));
    }

    static Library Lib(Store s) => new(s.LoadCaptures().Captures, s.LoadPickups().Pickups, Options.Defaults, [], s.LoadBatches().Batches);

    [Fact]
    public void ABatchFromStartToFinish()
    {
        using var root = new TempRoot();
        var s = new Store(root.Paths);
        s.ImportFiles([Path.Combine(Shared.Fixtures, "PAF_BRIDGE.txt")], new InGuitarRule());
        var master = Lib(s).Views[0];
        var plan = new BatchPlan { ReferenceId = master.Id, BaseName = "JB_", Count = 2, Details = new() { ["position"] = "Neck" }, Tolerances = QualityControl.DefaultTolerances.ToList() };
        var batch = Batch.Start(plan, master);
        var job = BatchJob.Create(root.Paths.Root, s.NewBatchId(batch), batch);
        Assert.Equal("JB_001", job.NextName);
        job.Skipped.Add("JB_001");
        Assert.Equal("JB_001_R2", job.NextName);
        job.Pending = new(Boot, DirectJob.NewId(), DirectMode.Pickup, "JB_001_R2");

        var bytes = Shared.FixtureBytes("SEYMOUR_-_JB.txt");
        var backups = s.ListBackups().Count;
        var c = s.ImportMeasured(bytes, "JB_001_R2.txt", new InGuitarRule(), plan.Details, "before batch");
        // The same bytes again, as after a crash before the job was saved.
        Assert.Equal(c.Id, s.ImportMeasured(bytes, "JB_001_R2.txt", new InGuitarRule(), new Dictionary<string, string> { ["position"] = "Bridge" }).Id);
        Assert.Equal(backups + 1, s.ListBackups().Count);
        job.Record(c, "JB_001_R2");
        Assert.True(job is { Pending: null, FinishedJob: not null, NextName: "JB_001_R3", NextUnmeasured: 1 });
        s.SaveBatch(job.Batch, job.Id);
        Assert.Equal(job.Id + "-2", s.NewBatchId(batch));

        var lib = Lib(s);
        var v = lib.Batches[0];
        Assert.True(v.Measured == 1 && v.ReferencePickupId == master.Id && !v.Batch.Finished);
        var measured = lib.View(c.PickupId)!;
        Assert.Equal("Neck", measured.Field("position"));
        Assert.Equal("JB_001", PickupLabel.SuggestedSerial(measured, lib));
        Assert.True(File.Exists(Path.Combine(s.Paths.Batches, job.Id, "reference.txt")));

        var file = Path.Combine(root.Paths.Root, "batch-job.json");
        job.Pending = Job;
        job.Save(file);
        Assert.Equal(JsonFile.Serialize(job), JsonFile.Serialize(BatchJob.Load(root.Paths.Root, file)));
        Assert.Contains("\"mode\": \"pickup\"", File.ReadAllText(file));
        Assert.Null(BatchJob.Load("/elsewhere", file));
        File.WriteAllText(file, "{");
        Assert.Null(BatchJob.Load(root.Paths.Root, file));
    }

    /// 3.0.x kept its batches beside the settings file.
    [Fact]
    public void CopiesOldBatchesOnce()
    {
        using var root = new TempRoot();
        var s = new Store(root.Paths);
        s.ImportFiles([Path.Combine(Shared.Fixtures, "PAF_BRIDGE.txt")], new InGuitarRule());
        var c = s.LoadCaptures().Captures[0];
        string Old(string capture, string started) => """
            {"Plan":{"ReferenceId":"p","BaseName":"PAF_","FirstNumber":1,"Count":1,"Details":{},"Tolerances":[{"metric":"resistance20C","kind":"percent","value":5}]},
             "ReferenceName":"PAF","ReferenceMetrics":{"resistance20C":8000},"StartedAt":"STARTED",
             "Units":[{"Name":"PAF_001","Runs":[{"Name":"PAF_001","CaptureId":"CAPTURE","PickupId":"PICKUP","Metrics":{"resistance20C":8100}}]}],"Current":0,"Finished":true}
            """.Replace("STARTED", started).Replace("CAPTURE", capture).Replace("PICKUP", c.PickupId);
        var old = Directory.CreateDirectory(Path.Combine(root.Paths.Root, "old")).FullName;
        File.WriteAllText(Path.Combine(old, "a.json"), Old(c.Id, "2026-12-01T10:00:00.000Z"));
        File.WriteAllText(Path.Combine(old, "b.json"), Old("someone-elses", "2026-12-02T10:00:00.000Z"));
        File.WriteAllText(Path.Combine(old, "c.json"), "{");
        Assert.Equal(1, s.CopyOldBatches(old));
        Assert.Equal(0, s.CopyOldBatches(old));
        var b = Assert.Single(Lib(s).Batches);
        Assert.Equal(c.PickupId, b.Units[0].Last!.PickupId);
        // Deleted from the library since: it doesn't come back.
        Directory.Delete(Path.Combine(s.Paths.Batches, b.Id), true);
        Assert.Equal(0, s.CopyOldBatches(old));
        Assert.Equal(0, s.CopyOldBatches(Path.Combine(old, "missing")));
    }

    // Labels

    [Fact]
    public void LabelsGolden()
    {
        var g = Shared.GoldenNode("labels.json").AsObject();
        var lib = TestLibrary.Build().Library;
        Shared.AssertJsonEqual(g, new JsonObject
        {
            ["sheets"] = new JsonArray(LabelSheet.All.Select(s => (JsonNode)new JsonObject
            {
                ["id"] = s.Id, ["name"] = s.Name, ["paper"] = Shared.ToNode(s.Paper), ["width"] = s.Width, ["height"] = s.Height, ["perPage"] = s.PerPage,
                ["positions"] = new JsonArray(new[] { 0, 1, s.Columns, s.PerPage - 1 }.Select(i => (JsonNode)new JsonArray(s.Position(i).X, s.Position(i).Y)).ToArray()),
            }).ToArray()),
            ["layouts"] = new JsonArray(g["layouts"]!.AsArray().Select(x =>
            {
                int f = x!["first"]!.GetValue<int>(), c = x["copies"]!.GetValue<int>(), n = x["labels"]!.GetValue<int>();
                var l = new LabelLayout(LabelSheet.Find("63x38"), f, c);
                return (JsonNode)new JsonObject
                {
                    ["first"] = f, ["copies"] = c, ["labels"] = n, ["pages"] = l.PageCount(n),
                    ["firstPage"] = new JsonArray(Enumerable.Range(0, 21).Select(p => (JsonNode)JsonValue.Create(l.Label(0, p, n) ?? -1)).ToArray()),
                };
            }).ToArray()),
            ["labels"] = new JsonArray(g["labels"]!.AsArray().Select(x =>
            {
                string T(string k) => x![k]!.GetValue<string>();
                var l = new PickupLabel(lib.View(T("pickup"))!, T("serial"), T("model"), T("company"));
                return (JsonNode)new JsonObject
                {
                    ["pickup"] = l.Id, ["serial"] = l.Serial, ["model"] = l.Model, ["company"] = l.Company, ["title"] = l.Title,
                    ["resistance"] = l.Resistance, ["inductance"] = l.Inductance, ["loadedPeak"] = l.LoadedPeak, ["date"] = l.Date, ["qr"] = l.QrText,
                };
            }).ToArray()),
            ["names"] = new JsonArray(g["names"]!.AsArray().Select(x =>
            {
                var n = x!["name"]!.GetValue<string>();
                return (JsonNode)new JsonObject { ["name"] = n, ["ok"] = DirectControlClient.IsCaptureName(n) };
            }).ToArray()),
        });
    }

    /// The same squares as macOS makes for the same text (qr-core-image.json). The mask may differ, so all eight are
    /// tried. The texts have no long run of digits or capitals, which macOS packs in a shorter mode (just as readable).
    [Fact]
    public void QrCodesMatchTheMacs()
    {
        foreach (var x in JsonNode.Parse(File.ReadAllText(Path.Combine(Shared.RepoRoot, "windows/tests/PickupLab.Core.Tests/qr-core-image.json")))!.AsArray())
        {
            var rows = x!["rows"]!.AsArray().Select(r => r!.GetValue<string>()).ToList();
            static List<string> Draw(QrCode q) => Enumerable.Range(0, q.Size).Select(r => string.Concat(Enumerable.Range(0, q.Size).Select(c => q[r, c] ? '#' : '.'))).ToList();
            Assert.Contains(Enumerable.Range(0, 8), m => Draw(QrCode.Encode(x["text"]!.GetValue<string>(), m)!).SequenceEqual(rows));
        }
        Assert.NotNull(QrCode.Encode(new string('x', PickupLabel.MaxQrBytes)));
        Assert.Null(QrCode.Encode(new string('x', PickupLabel.MaxQrBytes + 1)));
    }

    /// Every sheet, a certificate and a long batch's report. PICKUPLAB_TEST_PDFS=<folder> keeps the files to look at.
    [Fact]
    public void PrintsLabelsCertificatesAndBatchReports()
    {
        using var root = new TempRoot();
        var output = Environment.GetEnvironmentVariable("PICKUPLAB_TEST_PDFS") ?? root.Paths.Root;
        Directory.CreateDirectory(output);
        var lib = TestLibrary.Build().Library;
        var config = new AppConfig { CompanyName = "Example Pickups", ReportSignOff = "Wound by hand." };
        var labels = lib.Views.Where(v => !v.IsSample).Select(v => new PickupLabel(v, v.Name, "", config.CompanyName)).ToList();
        labels[0] = labels[0] with { Model = "A long model name that needs two lines", Serial = "SERIAL-NUMBER-WITH-MANY-LETTERS" };
        void Save(PrintedDocument d, string name, int pages)
        {
            Assert.Equal(pages, d.PageCount);
            var path = Path.Combine(output, name + ".pdf");
            d.GeneratePdf(path);
            Assert.True(new FileInfo(path).Length > 2000);
        }
        foreach (var s in LabelSheet.All) Save(new LabelSheetDocument(labels, new LabelLayout(s, 2, 1, outlines: true), null), "labels-" + s.Id, 1);
        Save(new CertificateDocument(labels, config, null, lib.ResponseRange, true), "certificates", labels.Count);
        Assert.Equal(2, new CertificateDocument(labels, config, null, null, false).GenerateImages(40, 2).Count);

        var b = Batch.Read(Shared.GoldenNode("batch.json")["batch"]!.ToJsonString());
        b.Units = Enumerable.Range(0, 100).Select(i => new BatchUnit { Name = $"STRAT_{i + 1:000}", Runs = b.Units[i % b.Units.Count].Runs }).ToList();
        var v = new BatchView("2026-12-14_STRAT", b, new Dictionary<string, string>(), new HashSet<string>());
        var report = new BatchReportDocument(v, config, null);
        Assert.InRange(report.PageCount, 5, 8);
        Save(report, "batch", report.PageCount);
        // Nothing measured yet: the results page only.
        foreach (var u in b.Units) u.Runs = [];
        Assert.InRange(new BatchReportDocument(new BatchView("x", b, new Dictionary<string, string>(), new HashSet<string>()), config, null).PageCount, 2, 4);
    }

    [Fact]
    public void Sounds()
    {
        // The same lengths as MeasuringTests.swift.
        Assert.Equal([48554, 61784, 44144, 66194], Enum.GetValues<MeasuringSound>().Select(s => MeasuringSounds.Wav(s).Length));
        Assert.Equal("RIFF"u8.ToArray(), MeasuringSounds.Wav(MeasuringSound.Pass)[..4]);
        Assert.Equal([MeasuringSound.Pass, MeasuringSound.Fail, MeasuringSound.Fail, MeasuringSound.Problem],
            new QcVerdict?[] { QcVerdict.Pass, QcVerdict.Fail, QcVerdict.Incomplete, null }.Select(MeasuringSounds.For));
    }
}
