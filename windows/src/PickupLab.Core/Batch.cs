// C# counterpart of Sources/PickupLabCore/Batch.swift. Pinned for both apps by shared/golden/batch.json.
//
// A batch is a run of the same pickup, each one checked against a master with the same tolerances. Each batch is one
// folder in the data folder, batches/<date>_<name>/, holding batch.json (`Batch`) and reference.txt (a copy of the
// master's capture). Pickups are linked by capture id; their files stay in raw/. The PascalCase keys of Tonefinder's
// own Windows builds (3.0.x) can be read too. Results aren't stored: they're worked out from the saved measurements.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PickupLab.Core;

/// One measurement of one pickup in a batch.
public sealed class BatchRun
{
    /// The capture's name on the analyser, e.g. "STRAT_N005_R2".
    [JsonPropertyName("name"), JsonRequired] public string Name { get; set; } = "";
    [JsonPropertyName("captureId"), JsonRequired] public string CaptureId { get; set; } = "";
    [JsonPropertyName("pickupId"), JsonRequired] public string PickupId { get; set; } = "";
    [JsonPropertyName("measuredAt")] public string? MeasuredAt { get; set; }
    /// A copy, so the result survives if the pickup is later deleted from the library.
    [JsonPropertyName("metrics"), JsonRequired] public Metrics Metrics { get; set; } = new();
}

/// One pickup in a batch: its serial and every measurement of it, oldest first. The last one counts.
public sealed class BatchUnit
{
    [JsonPropertyName("name"), JsonRequired] public string Name { get; set; } = "";
    [JsonPropertyName("runs"), JsonRequired] public List<BatchRun> Runs { get; set; } = [];
}

public sealed partial class BatchPlan
{
    /// Pickup id of the master.
    [JsonPropertyName("referenceId"), JsonRequired] public string ReferenceId { get; set; } = "";
    [JsonPropertyName("baseName"), JsonRequired] public string BaseName { get; set; } = "";
    [JsonPropertyName("firstNumber"), JsonRequired] public int FirstNumber { get; set; } = 1;
    [JsonPropertyName("count"), JsonRequired] public int Count { get; set; }
    /// Construction details given to every pickup in the batch.
    [JsonPropertyName("details"), JsonRequired] public Dictionary<string, string> Details { get; set; } = [];
    [JsonPropertyName("tolerances"), JsonRequired] public List<QcTolerance> Tolerances { get; set; } = [];

    public const int MaxCount = 100;
    /// Leaves room for three digits and "_R2" in the Tonefinder's 20 characters.
    public const int MaxBaseLength = 14;

    /// "STRAT_" and 9 make "STRAT_009".
    [JsonIgnore] public List<string> Names => Enumerable.Range(0, Math.Max(Count, 0))
        .Select(i => BaseName + (FirstNumber + i).ToString("000", CultureInfo.InvariantCulture)).ToList();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+\z")] private static partial Regex AllowedName();

    /// What's wrong with the names, apart from being in use. Null when they're fine.
    public string? NameProblem(InGuitarRule rule)
    {
        if (!AllowedName().IsMatch(BaseName)) return "Use only letters, numbers, underscores or hyphens in the name.";
        if (BaseName.Length > MaxBaseLength) return $"Shorten the name to {MaxBaseLength} characters, so a retest suffix still fits.";
        if (FirstNumber is < 0 or > 999) return "The first number must be from 0 to 999.";
        if (Count is < 1 or > MaxCount) return $"A batch can have 1 to {MaxCount} pickups.";
        if (FirstNumber + Count - 1 > 999) return "The last number would go past 999.";
        if (rule.Matches(Names[0] + ".txt", [])) return "Pickup Lab reads names that start like this as in-guitar captures. Choose another name.";
        return null;
    }

    /// Names already used, or no room for the batch on the device. `deviceFiles` is null before the device has answered.
    public string? SpaceProblem(IReadOnlyCollection<string>? deviceFiles, IEnumerable<string> libraryFiles)
    {
        List<string> Used(IEnumerable<string> files)
        {
            var stems = files.Select(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? f[..^4] : f).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Names.Where(stems.Contains).ToList();
        }
        static string Few(List<string> n) => string.Join(", ", n.Take(3)) + (n.Count > 3 ? $" and {n.Count - 3} more" : "");
        if (Used(deviceFiles ?? []) is { Count: > 0 } there) return $"Already on the Tonefinder: {Few(there)}. Change the name or the first number.";
        if (Used(libraryFiles) is { Count: > 0 } here) return $"Already in your library: {Few(here)}. Change the name or the first number.";
        var room = Math.Max(0, DirectControlClient.DeviceCapacity - (deviceFiles?.Count ?? 0));
        return Count <= room ? null : $"The Tonefinder has room for {room} more capture{(room == 1 ? "" : "s")}, and this batch needs {Count}. Free some space on Device Files, or measure fewer pickups.";
    }
}

/// batch.json.
public sealed class Batch
{
    [JsonPropertyName("plan"), JsonRequired] public BatchPlan Plan { get; set; } = new();
    [JsonPropertyName("referenceName"), JsonRequired] public string ReferenceName { get; set; } = "";
    /// Capture id of the master's measurement (not in 3.0.x batches).
    [JsonPropertyName("referenceCaptureId")] public string? ReferenceCaptureId { get; set; }
    /// The master's values when the batch started: later changes to the master don't change the results.
    [JsonPropertyName("referenceMetrics"), JsonRequired] public Metrics ReferenceMetrics { get; set; } = new();
    [JsonPropertyName("startedAt"), JsonRequired] public string StartedAt { get; set; } = "";
    [JsonPropertyName("units"), JsonRequired] public List<BatchUnit> Units { get; set; } = [];
    [JsonPropertyName("finished"), JsonRequired] public bool Finished { get; set; } = true;

    /// "STRAT_N_" is shown as "STRAT_N".
    [JsonIgnore] public string Title => Plan.BaseName.TrimEnd('_', '-') is { Length: > 0 } t ? t : Plan.BaseName;

    /// Measurements made, counting retests. When two copies of a batch differ, the one with more wins.
    [JsonIgnore] public int Measurements => Units.Sum(u => u.Runs.Count);

    /// A new batch, checked against `reference`'s bench measurement.
    public static Batch Start(BatchPlan plan, PickupView reference)
    {
        var c = reference.Bench ?? reference.Primary;
        return new Batch
        {
            Plan = plan, ReferenceName = reference.Name, ReferenceCaptureId = c.Id, ReferenceMetrics = c.Metrics, StartedAt = Iso.Now(),
            Units = plan.Names.Select(n => new BatchUnit { Name = n }).ToList(), Finished = false,
        };
    }

    /// Reads batch.json, with keys as Pickup Lab writes them ("startedAt") or as 3.0.x did ("StartedAt").
    public static Batch Read(string json)
    {
        static JsonNode? Lower(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o:
                    var r = new JsonObject();
                    foreach (var (k, v) in o)
                        r.TryAdd(k.Length == 0 ? k : char.ToLowerInvariant(k[0]) + k[1..], Lower(v));
                    return r;
                case JsonArray a: return new JsonArray(a.Select(Lower).ToArray());
                default: return n?.DeepClone();
            }
        }
        var b = Lower(JsonNode.Parse(json)).Deserialize<Batch>(JsonFile.Options);
        // An explicit null gets past JsonRequired.
        if (b?.Plan?.Tolerances is null || b.Plan.BaseName is null || b.Plan.Details is null || b.Plan.ReferenceId is null
            || b.ReferenceName is null || b.ReferenceMetrics is null || b.StartedAt is null || b.Units is null
            || b.Units.Any(u => u?.Name is null || u.Runs is null
                || u.Runs.Any(x => x?.Name is null || x.CaptureId is null || x.PickupId is null || x.Metrics is null)))
            throw new JsonException("Not a batch");
        return b;
    }

    /// Checks one measurement against the master. Only the measurements with a tolerance are listed.
    public QcResult Check(BatchRun run)
    {
        var r = QualityControl.Compare(ReferenceMetrics, run.Metrics, Plan.Tolerances);
        return r with
        {
            ReferenceCaptureId = ReferenceCaptureId ?? "", UnitCaptureId = run.CaptureId,
            Rows = r.Rows.Where(x => x.Tolerance is not null).ToList(),
        };
    }

    /// Why a measurement didn't pass: "Resistance +5.2 %", "Loaded Q factor no data".
    public static List<string> Reasons(QcResult r) =>
        r.Rows.Where(x => x.Status is QcStatus.Fail or QcStatus.Missing)
            .Select(x => $"{QualityControl.Label(x.Metric)} {DeviationText(x)}").ToList();

    /// "+5.2 %". A failure that would round to exactly its limit gets a second decimal, so it doesn't look like a pass.
    public static string DeviationText(QcRow row)
    {
        if (row.DeviationPercent is not { } p) return "no data";
        var decimals = row is { Status: QcStatus.Fail, Tolerance: { Kind: QcToleranceKind.Percent } t }
            && Math.Round(Math.Abs(p) * 10, MidpointRounding.AwayFromZero) / 10 <= t.Value ? 2 : 1;
        return $"{(p > 0 ? "+" : p < 0 ? "−" : "")}{Fmt.Fixed(Math.Abs(p), decimals)} %";
    }
}

/// A batch as the UI sees it: results worked out, and pickups found in the library.
public sealed class BatchView
{
    /// `PickupId`: the pickup that holds this capture now (it may have been merged). Null when it was deleted.
    public sealed record Attempt(BatchRun Run, QcResult Result, string? PickupId);

    public sealed record Unit(string Name, IReadOnlyList<Attempt> Attempts)
    {
        /// The latest measurement: the one that counts.
        public Attempt? Last => Attempts.Count == 0 ? null : Attempts[^1];
        /// Null until it's measured.
        public QcVerdict? Verdict => Last?.Result.Verdict;
    }

    /// Folder name, e.g. "2026-12-14_STRAT_N".
    public string Id { get; }
    public Batch Batch { get; }
    public IReadOnlyList<Unit> Units { get; }
    /// The master, if it's still in the library.
    public string? ReferencePickupId { get; }

    public BatchView(string id, Batch batch, IReadOnlyDictionary<string, string> owner, IReadOnlySet<string> pickupIds)
    {
        Id = id;
        Batch = batch;
        Units = batch.Units.Select(u => new Unit(u.Name,
            u.Runs.Select(r => new Attempt(r, batch.Check(r), owner.GetValueOrDefault(r.CaptureId))).ToList())).ToList();
        ReferencePickupId = (batch.ReferenceCaptureId is { } c ? owner.GetValueOrDefault(c) : null)
            ?? (pickupIds.Contains(batch.Plan.ReferenceId) ? batch.Plan.ReferenceId : null);
    }

    public string Title => Batch.Title;
    public int Measured => Units.Count(u => u.Last is not null);
    public int Count(QcVerdict? v) => Units.Count(u => u.Verdict == v);

    /// "12 pickups", or "7 of 12 measured" while some haven't been.
    public string CountText => Measured < Units.Count ? $"{Measured} of {Units.Count} measured"
        : $"{Units.Count} pickup{(Units.Count == 1 ? "" : "s")}";

    /// How many pickups' latest results are outside the tolerance for one measurement.
    public int Failures(MetricKey m) => Units.Count(u => u.Last?.Result.Rows.Any(r => r.Metric == m && r.Status == QcStatus.Fail) == true);

    /// Mean of the latest results that have a value.
    public double? Mean(MetricKey m)
    {
        var v = Units.Select(u => u.Last?.Run.Metrics[m]).OfType<double>().Where(double.IsFinite).ToList();
        return v.Count == 0 ? null : v.Sum() / v.Count;
    }

    /// Mean and spread of the latest results that have a value. The spread is the relative standard deviation: the
    /// sample standard deviation as a percentage of the mean. Null with fewer than two values.
    public (int Count, double? Mean, double? Rsd) Statistics(MetricKey m, bool passedOnly)
    {
        var v = Units.Select(u => u.Last).OfType<Attempt>().Where(a => !passedOnly || a.Result.Verdict == QcVerdict.Pass)
            .Select(a => a.Run.Metrics[m]).OfType<double>().Where(double.IsFinite).ToList();
        if (v.Count == 0) return (0, null, null);
        var mean = v.Sum() / v.Count;
        if (v.Count == 1 || mean == 0) return (v.Count, mean, null);
        var variance = v.Aggregate(0.0, (s, x) => s + (x - mean) * (x - mean)) / (v.Count - 1);
        return (v.Count, mean, Math.Sqrt(variance) / Math.Abs(mean) * 100);
    }

    /// "Outside tolerance most often: Inductance (3), Resistance (1)." Empty when nothing failed.
    public string CommonFailuresText
    {
        get
        {
            var f = QualityControl.RowOrder.Select(m => (Metric: m, Count: Failures(m))).Where(x => x.Count > 0).OrderByDescending(x => x.Count).ToList();
            return f.Count == 0 ? "" : "Outside tolerance most often: " + string.Join(", ", f.Select(x => $"{QualityControl.Label(x.Metric)} ({x.Count})")) + ".";
        }
    }

    /// One pickup's latest value within a tolerance: position 0 is the master, ±1 the limits.
    public sealed record SpreadPoint(string Name, double Value, double Position, bool Failed);

    /// Where every pickup's latest value sits within one tolerance, in serial order, for the batch summary's chart.
    /// Mean is the average's position, null when no position is a finite number.
    public sealed record Spread(MetricKey Metric, IReadOnlyList<SpreadPoint> Points, double? Mean, double Low, double High);

    /// One for each tolerance that has values, in the Quality Control page's order.
    public List<Spread> Spreads()
    {
        var all = new List<Spread>();
        foreach (var m in QualityControl.RowOrder)
        {
            var points = new List<SpreadPoint>();
            foreach (var u in Units)
                if (u.Last?.Result.Rows.FirstOrDefault(r => r.Metric == m) is { Measured: { } v, Position: { } p } row && double.IsFinite(v))
                    points.Add(new SpreadPoint(u.Name, v, p, row.Status == QcStatus.Fail));
            if (points.Count == 0) continue;
            var finite = points.Select(x => x.Position).Where(double.IsFinite).ToList();
            all.Add(new Spread(m, points, finite.Count == 0 ? null : finite.Sum() / finite.Count, points.Min(x => x.Value), points.Max(x => x.Value)));
        }
        return all;
    }

    /// How many tolerances the chart shows on each side: enough for every value, but from 2 to 8. Values beyond sit at the edge.
    public static double ChartExtent(IEnumerable<Spread> spreads) =>
        Math.Clamp(Math.Ceiling(spreads.SelectMany(s => s.Points).Select(p => Math.Abs(p.Position)).Where(double.IsFinite).DefaultIfEmpty(0).Max()), 2, 8);

    /// Library search: every word is in the batch's name, date, master or pickup names. A search with a measurement
    /// comparison (L>5) is about single pickups, so it never matches a batch.
    public bool Matches(string query)
    {
        var words = query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.IndexOfAny([':', '<', '>', '=']) >= 0)) return false;
        var hay = string.Join(' ', new[] { Id, Batch.Plan.BaseName, Batch.ReferenceName, "batch" }
            .Concat(Batch.Units.Select(u => u.Name)).Concat(Batch.Units.SelectMany(u => u.Runs.Select(r => r.Name)))).ToLowerInvariant();
        return words.All(w => hay.Contains(w, StringComparison.Ordinal));
    }

    /// One report per pickup, in serial order, from its latest measurement. Pickups not measured yet, or deleted from
    /// the library, are left out.
    public List<BatchReport> Reports(Library library, bool passedOnly = false)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new List<BatchReport>();
        foreach (var u in Units)
        {
            if (u.Last is not { } a || (passedOnly && a.Result.Verdict != QcVerdict.Pass)
                || a.PickupId is not { } pid || library.View(pid) is not { } pickup || library.Capture(a.Run.CaptureId) is not { } c) continue;
            library.Dna.TryGetValue(c.Id, out var dna);
            var p = pickup.Pickup;
            // A retest is its own capture, "STRAT_002_R2", but the buyer's pickup is STRAT_002. A name the user gave stays.
            if (p.Name == a.Run.Name) { p = p.Copy(); p.Name = u.Name; }
            var view = new PickupView
            {
                Pickup = p, Captures = [c], Primary = c, Bench = c.InGuitar ? null : c, InGuitar = c.InGuitar ? c : null,
                Fields = pickup.Fields, Dna = dna?.Dna ?? pickup.Dna, DnaSource = dna?.Source ?? pickup.DnaSource,
            };
            var stem = SafeFileName(u.Name);
            var name = stem;
            for (var n = 2; !used.Add(name); n++) name = $"{stem}-{n}";
            output.Add(new BatchReport(view, c, a.Result, name));
        }
        return output;
    }

    /// Leaves out what a file name can't hold on the Mac or Windows.
    public static string SafeFileName(string s)
    {
        var t = string.Concat(s.Select(ch => char.IsControl(ch) || "/\\:*?\"<>|".Contains(ch) ? '-' : ch)).Trim('.', ' ');
        return t.Length == 0 ? "pickup" : t;
    }
}

/// One pickup's report from a batch: the pickup as it was measured in the batch, and its result there.
/// `View` holds the batch's own measurement even if the pickup was measured again since; `FileName` is the PDF's name
/// without the extension, unique in the batch.
public sealed record BatchReport(PickupView View, Capture Capture, QcResult Result, string FileName);

/// The batches in a data folder (or an opened backup), by folder name.
public sealed class BatchFolder
{
    public Dictionary<string, Batch> Batches { get; } = new(StringComparer.Ordinal);
    /// Folders whose batch.json couldn't be read. Left alone.
    public List<string> Unreadable { get; } = [];

    /// The only files a batch folder holds.
    internal static readonly string[] Files = ["batch.json", "reference.txt"];

    public static BatchFolder Load(string folder)
    {
        var r = new BatchFolder();
        IEnumerable<string> names;
        try { names = Directory.Exists(folder) ? Directory.EnumerateDirectories(folder).Select(d => Path.GetFileName(d)!).Order(StringComparer.Ordinal).ToList() : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return r; }
        foreach (var name in names)
        {
            var file = Path.Combine(folder, name, "batch.json");
            if (!File.Exists(file)) continue;
            try { r.Batches[name] = Batch.Read(File.ReadAllText(file)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or FormatException)
            { r.Unreadable.Add(name); }
        }
        return r;
    }
}

public sealed partial class Store
{
    public BatchFolder LoadBatches() { lock (_gate) return BatchFolder.Load(Paths.Batches); }

    /// The folder a new batch gets: "2026-12-27_STRAT", with "-2" if there is one already.
    public string NewBatchId(Batch b)
    {
        lock (_gate)
        {
            var day = Iso.Date(b.StartedAt) is { } d ? Iso.FileStamp(d)[..10] : b.StartedAt[..Math.Min(10, b.StartedAt.Length)];
            var root = $"{day}_{b.Title}";
            var id = root;
            for (var n = 2; Path.Exists(Path.Combine(Paths.Batches, id)); n++) id = $"{root}-{n}";
            return id;
        }
    }

    /// Writes a batch's results, with a copy of the master's capture file the first time.
    public void SaveBatch(Batch b, string id)
    {
        lock (_gate)
        {
            var dir = Path.Combine(Paths.Batches, id);
            JsonFile.Write(b, Path.Combine(dir, "batch.json"));
            var copy = Path.Combine(dir, "reference.txt");
            if (File.Exists(copy) || b.ReferenceCaptureId is not { } r
                || LoadWithSamples().Captures.Captures.FirstOrDefault(c => c.Id == r) is not { } reference) return;
            try { File.Copy(Paths.RawFile(reference.RawPath), copy); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// Adds a measurement this app started. A backup is made first when `backupReason` is given. `details` fill in
    /// construction fields the user hasn't set. Measuring again after a crash finds the capture that's already there.
    public Capture ImportMeasured(byte[] bytes, string fileName, InGuitarRule rule, IReadOnlyDictionary<string, string>? details = null, string? backupReason = null)
    {
        lock (_gate)
        {
            var caps = LoadCaptures();
            var picks = LoadPickups();
            if (backupReason is not null) Snapshot(backupReason);
            var id = Sync.CaptureId(bytes);
            caps.DeletedIds?.RemoveAll(x => x == id);
            var capture = Sync.ImportBytes(bytes, fileName, bytes.Length, caps, picks, Paths, rule) ?? caps.Captures.First(c => c.Id == id);
            if (picks.Pickups.FirstOrDefault(p => p.Id == capture.PickupId) is { } pickup)
                foreach (var (k, v) in details ?? new Dictionary<string, string>())
                    if (v.Length > 0 && string.IsNullOrEmpty(pickup.Construction.GetValueOrDefault(k))) pickup.Construction[k] = v;
            SaveCaptures(caps);
            SavePickups(picks);
            return capture;
        }
    }

    /// Tonefinder's 3.0.x builds kept batches beside the settings file, one JSON file each. Copies the ones with pickups
    /// from this library into batches/, once: a batch already here, or opened before and since removed, is left alone.
    /// The old files stay where they are.
    public int CopyOldBatches(string folder)
    {
        lock (_gate)
        {
            if (!Directory.Exists(folder)) return 0;
            var done = Path.Combine(folder, "copied-to-library.txt");
            var known = File.Exists(done) ? File.ReadAllLines(done).ToHashSet() : [];
            var files = Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal).ToList();
            if (files.All(f => known.Contains(Path.GetFileName(f)))) return 0;
            var here = LoadBatches().Batches.Values.Select(b => (b.StartedAt, b.Plan.BaseName)).ToHashSet();
            var captures = LoadCaptures().Captures.ToDictionary(c => c.Id);
            var copied = 0;
            foreach (var f in files.Where(f => !known.Contains(Path.GetFileName(f))))
            {
                try
                {
                    var b = Batch.Read(File.ReadAllText(f));
                    if (!b.Units.Any(u => u.Runs.Any(r => captures.ContainsKey(r.CaptureId)))) continue;
                    if (here.Add((b.StartedAt, b.Plan.BaseName)))
                    {
                        b.Finished = true;
                        SaveBatch(b, NewBatchId(b));
                        copied++;
                    }
                    File.AppendAllLines(done, [Path.GetFileName(f)]);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or FormatException) { }
            }
            return copied;
        }
    }
}

// MARK: - A batch being measured

/// The batch being measured on this computer, kept beside config.json as `batch-job.json` so it can carry on after a
/// restart. The results themselves go into the data folder, from the first one.
public sealed class BatchJob
{
    /// The data folder it belongs to. If the app is pointed at another one, this job is left alone.
    [JsonPropertyName("dataRoot"), JsonRequired] public string DataRoot { get; set; } = "";
    /// The batch's folder name.
    [JsonPropertyName("id"), JsonRequired] public string Id { get; set; } = "";
    [JsonPropertyName("batch"), JsonRequired] public Batch Batch { get; set; } = new();
    /// Which pickup is on the bench.
    [JsonPropertyName("current"), JsonRequired] public int Current { get; set; }
    /// The measurement whose result hasn't arrived.
    [JsonPropertyName("pending")] public DirectJob? Pending { get; set; }
    /// The last measurement whose result was saved.
    [JsonPropertyName("finishedJob")] public string? FinishedJob { get; set; }
    /// The library was backed up before the batch's first result.
    [JsonPropertyName("backedUp")] public bool BackedUp { get; set; }
    /// Names that can't be used: taken on the device, or a measurement without complete curves.
    [JsonPropertyName("skipped")] public List<string> Skipped { get; set; } = [];

    public static BatchJob Create(string dataRoot, string id, Batch batch)
    {
        var j = new BatchJob { DataRoot = dataRoot, Id = id, Batch = batch };
        j.Current = Math.Max(0, j.NextUnmeasured ?? 0);
        return j;
    }

    public static string FilePath => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(AppConfigStore.Path))!, "batch-job.json");

    public static BatchJob? Load(string dataRoot, string? path = null)
    {
        try
        {
            return JsonFile.Read<BatchJob>(path ?? FilePath) is { Batch.Units: not null, Skipped: not null } j
                && j.DataRoot == dataRoot && j.Current >= 0 && j.Current < j.Batch.Units.Count ? j : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
    public void Save(string? path = null) => JsonFile.Write(this, path ?? FilePath);

    [JsonIgnore] public BatchUnit Unit => Batch.Units[Current];
    /// The name for the current pickup's next measurement: "STRAT_009", then "STRAT_009_R2", "_R3"…
    /// Null when it no longer fits the device's 20 characters.
    [JsonIgnore]
    public string? NextName
    {
        get
        {
            var used = Unit.Runs.Select(r => r.Name).Concat(Skipped).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var name = Unit.Name;
            for (var n = 2; used.Contains(name); n++) name = $"{Unit.Name}_R{n}";
            return DirectControlClient.IsCaptureName(name) ? name : null;
        }
    }
    /// The next pickup without a measurement.
    [JsonIgnore] public int? NextUnmeasured => Batch.Units.FindIndex(u => u.Runs.Count == 0) is >= 0 and var i ? i : null;

    public void Record(Capture c, string name)
    {
        Unit.Runs.Add(new BatchRun { Name = name, CaptureId = c.Id, PickupId = c.PickupId, MeasuredAt = c.MeasuredAt, Metrics = c.Metrics });
        FinishedJob = Pending?.Id ?? FinishedJob;
        Pending = null;
        BackedUp = true;
    }
}

// MARK: - Choosing a pickup

public enum PickupGroupKind { Pickups, Batch, Samples }

/// What a pickup is within its batch.
public enum BatchRole { Master, Latest, Earlier }

/// The pickup chooser's list: the user's own pickups, one group per batch, then the built-in samples.
/// `Id` is "pickups", "samples" or the batch's folder name; `StartedAt` is the day a batch started, null for the others.
public sealed record PickupGroup(string Id, PickupGroupKind Kind, string Title, string? StartedAt, IReadOnlyList<PickupGroup.Row> Rows)
{
    /// `Verdict` is the result in this batch: null for the master, and outside batches (where `Role` is null too).
    public sealed record Row(PickupView View, QcVerdict? Verdict = null, BatchRole? Role = null)
    {
        public string Id => View.Id;
    }

    /// The size shown beside the title. A batch's master and earlier measurements aren't extra pickups.
    public int PickupCount => Kind == PickupGroupKind.Batch ? Rows.Count(r => r.Role == BatchRole.Latest) : Rows.Count;

    /// Every visible pickup, in groups. A batch lists its master, then its pickups in serial order; a retested pickup's
    /// latest measurement comes first, with the earlier ones under it. The master is also among the user's own pickups.
    /// A batch whose own details match the search keeps all its pickups; otherwise only matching pickups are kept.
    public static List<PickupGroup> List(Library library, string query = "")
    {
        query = query.Trim();
        var found = query.Length == 0 ? library.Views : library.Views.Where(Query.Compile(query).Pred).ToList();
        var foundIds = found.Select(v => v.Id).ToHashSet();
        var visible = new Dictionary<string, PickupView>();
        foreach (var v in library.Views) visible.TryAdd(v.Id, v);

        var output = new List<PickupGroup>
        {
            new("pickups", PickupGroupKind.Pickups, "Pickups", null,
                found.Where(v => !v.IsSample && !library.BatchOfPickup.ContainsKey(v.Id)).Select(v => new Row(v)).ToList()),
        };
        foreach (var b in library.Batches)
        {
            var rows = new List<Row>();
            var seen = new HashSet<string>();
            void Add(string? id, QcVerdict? verdict, BatchRole role)
            {
                if (id is not null && visible.TryGetValue(id, out var v) && seen.Add(id)) rows.Add(new Row(v, verdict, role));
            }
            Add(b.ReferencePickupId, null, BatchRole.Master);
            foreach (var u in b.Units)
                for (var i = u.Attempts.Count - 1; i >= 0; i--)
                    Add(u.Attempts[i].PickupId, u.Attempts[i].Result.Verdict, i == u.Attempts.Count - 1 ? BatchRole.Latest : BatchRole.Earlier);
            if (query.Length > 0 && !b.Title.Contains(query, StringComparison.OrdinalIgnoreCase)) rows.RemoveAll(r => !foundIds.Contains(r.Id));
            output.Add(new PickupGroup(b.Id, PickupGroupKind.Batch, b.Title, b.Batch.StartedAt, rows));
        }
        output.Add(new PickupGroup("samples", PickupGroupKind.Samples, "Samples", null, found.Where(v => v.IsSample).Select(v => new Row(v)).ToList()));
        return output.Where(g => g.Rows.Count > 0).ToList();
    }
}
