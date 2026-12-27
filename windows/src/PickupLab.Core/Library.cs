// C# counterpart of Sources/PickupLabCore/Library.swift: the derived library snapshot, search query language,
// metric definitions and number formatting.
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace PickupLab.Core;

/// One physical pickup as the UI sees it: its captures, effective construction fields and Tone DNA.
public sealed class PickupView : IEquatable<PickupView>
{
    public required Pickup Pickup { get; init; }
    /// Newest first.
    public required IReadOnlyList<Capture> Captures { get; init; }
    /// Latest bench capture, else latest in-guitar.
    public required Capture Primary { get; init; }
    public Capture? Bench { get; init; }
    public Capture? InGuitar { get; init; }
    public required IReadOnlyList<ResolvedField> Fields { get; init; }
    public required ToneDna Dna { get; init; }
    public required DnaSource DnaSource { get; init; }

    public string Id => Pickup.Id;
    public string Name => Pickup.Name;
    /// Construction fields shown in the app (hidden ones stay in the database).
    public IEnumerable<ResolvedField> VisibleFields => Fields.Where(f => !f.Hidden);
    public string Field(string id) => Fields.FirstOrDefault(f => f.Id == id)?.Value ?? "";
    public bool HasInGuitar => InGuitar is not null;
    public bool HasBench => Bench is not null;

    // Swift compares the pickup's contents; here the pickup's id and update time stand in for them.
    public bool Equals(PickupView? o) => o is not null && Pickup.Id == o.Pickup.Id && Pickup.UpdatedAt == o.Pickup.UpdatedAt
        && Primary.Id == o.Primary.Id && Dna == o.Dna;
    public override bool Equals(object? obj) => Equals(obj as PickupView);
    public override int GetHashCode() => Pickup.Id.GetHashCode(StringComparison.Ordinal);
}

/// Everything loaded from disk plus derived analysis. Immutable snapshot; rebuilt after each change.
public sealed class Library
{
    public IReadOnlyList<Capture> Captures { get; }
    public IReadOnlyList<Pickup> Pickups { get; }
    public OptionsConfig Options { get; }
    public IReadOnlyList<SyncLogEntry> SyncLog { get; }
    public DnaModel Model { get; }
    /// By capture id.
    public IReadOnlyDictionary<string, EffectiveDna> Dna { get; }
    /// Active pickups only: what the library, compare, explore tools and reports use.
    public IReadOnlyList<PickupView> Views { get; }
    /// Every pickup with captures, including hidden and archived ones.
    public IReadOnlyList<PickupView> AllViews { get; }
    /// Newest first.
    public IReadOnlyList<BatchView> Batches { get; }
    /// Pickups measured in a batch, with that batch's id (the latest, if there are several). A batch's master isn't
    /// one of them, even if it was itself measured in an earlier batch.
    public IReadOnlyDictionary<string, string> BatchOfPickup { get; }
    public IReadOnlyList<GroupSuggestion> Suggestions { get; }
    /// Shared dB scale for measured response charts, so every pickup is drawn on the same axis.
    public (double Lower, double Upper) ResponseRange { get; }

    public static readonly Library Empty = new([], [], PickupLab.Core.Options.Defaults, []);

    public Library(IReadOnlyList<Capture> captures, IReadOnlyList<Pickup> pickups, OptionsConfig options, IReadOnlyList<SyncLogEntry> syncLog,
                   IReadOnlyDictionary<string, Batch>? batches = null)
    {
        Captures = captures;
        Pickups = pickups;
        Options = options;
        SyncLog = syncLog;
        Model = DnaModel.Fit(captures);
        var d = new Dictionary<string, EffectiveDna>();
        foreach (var c in captures) d[c.Id] = Model.Effective(c);
        Dna = d;
        ResponseRange = ComputeResponseRange(captures);
        var owner = new Dictionary<string, string>();
        foreach (var p in pickups) foreach (var id in p.CaptureIds) owner.TryAdd(id, p.Id);
        var pickupIds = pickups.Select(p => p.Id).ToHashSet();
        Batches = (batches ?? new Dictionary<string, Batch>()).Select(kv => new BatchView(kv.Key, kv.Value, owner, pickupIds))
            .OrderByDescending(b => b.Batch.StartedAt, StringComparer.Ordinal).ThenByDescending(b => b.Id, StringComparer.Ordinal).ToList();
        var inBatch = new Dictionary<string, string>();
        foreach (var b in Batches.Reverse())
            foreach (var a in b.Units.SelectMany(u => u.Attempts))
                if (a.PickupId is { } pid) inBatch[pid] = b.Id;
        foreach (var b in Batches) if (b.ReferencePickupId is { } master) inBatch.Remove(master);
        BatchOfPickup = inBatch;
        // Built-in samples are never suggested for merging (they can't be merged). Nor are pickups from a batch: they
        // look alike because they're the same model.
        var visibleIds = pickups.Where(p => p.IsVisible && !p.IsSample && !inBatch.ContainsKey(p.Id)).Select(p => p.Id).ToHashSet();
        Suggestions = Grouping.Suggest(pickups.Where(p => !p.IsSample && !inBatch.ContainsKey(p.Id)).ToList(), captures).Where(s => visibleIds.Contains(s.A) && visibleIds.Contains(s.B)).ToList();

        var byId = new Dictionary<string, Capture>();
        foreach (var c in captures) byId.TryAdd(c.Id, c);
        var output = new List<PickupView>();
        foreach (var p in pickups)
        {
            var caps = p.CaptureIds.Where(byId.ContainsKey).Select(id => byId[id]).Order(NewerFirst).ToList();
            if (caps.Count == 0) continue;
            var bench = caps.FirstOrDefault(c => !c.InGuitar);
            var ig = caps.FirstOrDefault(c => c.InGuitar);
            var primary = bench ?? ig!;
            var device = new Dictionary<string, string>(ig?.DeviceConstruction ?? []);
            foreach (var (k, v) in bench?.DeviceConstruction ?? []) device[k] = v;
            var fields = PickupLab.Core.Options.Resolve(options, device, p.Construction, primary.Name);
            d.TryGetValue(primary.Id, out var e);
            output.Add(new PickupView
            {
                Pickup = p, Captures = caps, Primary = primary, Bench = bench, InGuitar = ig, Fields = fields,
                Dna = e?.Dna ?? ToneDna.Zero, DnaSource = e?.Source ?? DnaSource.Estimated,
            });
        }
        UnifySpelling(output);
        AllViews = output.OrderBy(v => v.Primary, NewerFirst).ToList();
        Views = AllViews.Where(v => v.Pickup.IsVisible).ToList();
    }

    /// Device values that aren't in an option list are shown as the analyser wrote them, and different captures
    /// spell the same thing differently ("single", "Single", "SINGLE"). Show one spelling per field so filters, the
    /// Tone Map legend and search treat them as one value: mixed case first, then the commonest, then ordinal order.
    /// The device value itself (DeviceRaw) is untouched.
    internal static void UnifySpelling(List<PickupView> views)
    {
        static bool Unify(ResolvedField f) => f.Unmapped && f.Source == ResolvedField.SourceKind.Device;
        static string Key(ResolvedField f) => f.Id + "\0" + f.Value.ToLowerInvariant();
        static bool Mixed(string s) => s != s.ToUpperInvariant() && s != s.ToLowerInvariant();
        var counts = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        foreach (var v in views)
            foreach (var f in v.Fields.Where(Unify))
            {
                if (!counts.TryGetValue(Key(f), out var m)) counts[Key(f)] = m = new(StringComparer.Ordinal);
                m[f.Value] = m.GetValueOrDefault(f.Value) + 1;
            }
        var pick = counts.Where(kv => kv.Value.Count > 1).ToDictionary(kv => kv.Key, kv => kv.Value
            .OrderByDescending(e => Mixed(e.Key)).ThenByDescending(e => e.Value).ThenBy(e => e.Key, StringComparer.Ordinal)
            .First().Key, StringComparer.Ordinal);
        if (pick.Count == 0) return;
        foreach (var v in views)
            foreach (var f in v.Fields.Where(Unify))
                if (pick.TryGetValue(Key(f), out var s)) f.Value = s;
    }

    /// Highest frequency on the response charts. The Tonefinder measures to about 22 kHz; the charts show the
    /// audio band, and only where there is data. (Find Similar and Tone DNA still work up to 10 kHz.)
    public const double ChartMaxHz = 20_000;

    /// The pickup page's chart (and its report page) starts here: below 100 Hz every pickup is flat at about 0 dB.
    public const double PickupChartMinHz = 100;
    /// The pickup chart's standard dB range, suggested by the Tonefinder's makers. Curves that fall below it run
    /// along the bottom edge; the "Fit library" choice shows them in full.
    public static readonly (double Lower, double Upper) StandardResponseRange = (-15, 25);

    /// dB range covering every capture (loaded and unloaded, hidden ones too) up to the chart's top frequency.
    /// Top = largest peak + 25%; bottom = lowest level, rounded down to a 6 dB step.
    public static (double Lower, double Upper) ComputeResponseRange(IEnumerable<Capture> captures, double fMin = 20, double fMax = ChartMaxHz)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (var c in captures)
        {
            foreach (var kind in CurveKinds.All)
            {
                var v = Curves.Values(c.Data, kind);
                for (var i = 0; i < c.Data.Freq.Count; i++)
                {
                    if (c.Data.Freq[i] < fMin || c.Data.Freq[i] > fMax) continue;
                    if (v[i] is not { } x || !double.IsFinite(x)) continue;
                    lo = Math.Min(lo, x); hi = Math.Max(hi, x);
                }
            }
        }
        if (!double.IsFinite(lo) || !double.IsFinite(hi)) return (-30, 20);
        var top = Math.Ceiling(hi > 0 ? hi * 1.25 : hi + Math.Abs(hi) * 0.25 + 1);
        var bottom = Math.Floor(lo / 6) * 6;
        return (bottom, Math.Max(top, bottom + 6));
    }

    internal static bool Newer(Capture a, Capture b)
    {
        string x = a.SortDate, y = b.SortDate;
        return x != y ? string.CompareOrdinal(x, y) > 0 : a.Version > b.Version;
    }

    /// Newest first (a stable sort with this comparer matches Swift's `sorted(by: newer)`).
    internal static readonly IComparer<Capture> NewerFirst =
        Comparer<Capture>.Create((a, b) => Newer(a, b) ? -1 : Newer(b, a) ? 1 : 0);

    public SyncLogEntry? LastSync => SyncLog.Count > 0 ? SyncLog[0] : null;
    public BatchView? Batch(string? id) => id is null ? null : Batches.FirstOrDefault(b => b.Id == id);
    /// The Library's cards and the Explore pages: a batch's pickups are nearly identical, so they'd crowd out the rest.
    public IReadOnlyList<PickupView> ViewsIncluding(bool batchPickups) =>
        batchPickups || BatchOfPickup.Count == 0 ? Views : Views.Where(v => !BatchOfPickup.ContainsKey(v.Id)).ToList();
    public PickupView? View(string id) => AllViews.FirstOrDefault(v => v.Id == id);

    /// The pickup that holds the latest capture of a device file name, if any.
    /// The user's own hidden and archived pickups, for the sidebar's count. Archived built-in samples aren't counted.
    public int HiddenOrArchivedCount => AllViews.Count(v => !v.Pickup.IsVisible && !v.IsSample);
    /// Captures from the data folder (not the built-in samples).
    public IEnumerable<Capture> OwnCaptures => Captures.Where(c => !SampleLibrary.IsSample(c.PickupId));
    /// True when the library holds any of the user's own pickups (not only built-in samples).
    public bool HasOwnPickups => AllViews.Any(v => !v.IsSample);

    /// Median √L (inductance) of the library's pickups: the 100% mark of the Tone Map's Output axis. Uses the user's
    /// own pickups when any have an inductance, so adding or archiving built-in samples doesn't move it; otherwise
    /// the samples. Pickups from a batch only count when there are no others: 50 of one model would drag it to theirs.
    /// 1 when nothing has one.
    public double OutputMedian
    {
        get
        {
            static List<double> Roots(IEnumerable<PickupView> vs) =>
                vs.Select(v => v.Primary.Metrics.InductanceH).OfType<double>().Where(l => l > 0).Select(Math.Sqrt).Order().ToList();
            var own = Views.Where(v => !v.IsSample).ToList();
            var r = Roots(own.Where(v => !BatchOfPickup.ContainsKey(v.Id)));
            if (r.Count == 0) r = Roots(own);
            if (r.Count == 0) r = Roots(Views);
            return r.Count == 0 ? 1 : r[r.Count / 2];
        }
    }

    public PickupView? ViewForDeviceFile(string name, IReadOnlyDictionary<string, IndexEntry> index)
    {
        if (index.TryGetValue(name, out var entry) && ViewForCapture(entry.CaptureId) is { } v) return v;
        return AllViews.FirstOrDefault(v => !v.IsSample && v.Captures.Any(c => c.Name + ".txt" == name || c.FileName == name));
    }

    public Capture? Capture(string id) => Captures.FirstOrDefault(c => c.Id == id);
    public PickupView? ViewForCapture(string id) => AllViews.FirstOrDefault(v => v.Captures.Any(c => c.Id == id));
    public Dictionary<string, ToneDna> DnaById => Dna.ToDictionary(kv => kv.Key, kv => kv.Value.Dna);

    /// Distinct values present for a field, for filter menus.
    public List<string> Values(string fieldId) =>
        Views.Select(v => v.Field(fieldId)).Where(s => s.Length > 0).Distinct().Order(StringComparer.Ordinal).ToList();
}

// MARK: - Search query language

/// Mini query language for the library search bar, e.g. `humbucker L>5 R<9k fres:2k-3k bright>=50 alnico`.
/// Bare words match name, type, magnet, maker, tags, notes, etc.
public static partial class Query
{
    static readonly Dictionary<string, MetricKey> MetricAliases = new()
    {
        ["l"] = MetricKey.InductanceH, ["r"] = MetricKey.Resistance20C, ["c"] = MetricKey.CapacitancePf,
        ["fres"] = MetricKey.LoadedResonantHz, ["lrf"] = MetricKey.LoadedResonantHz, ["f"] = MetricKey.LoadedResonantHz,
        ["srf"] = MetricKey.SelfResonantHz, ["f0"] = MetricKey.SelfResonantHz, ["peak"] = MetricKey.LoadedResonantPeakDb,
        ["q"] = MetricKey.QLoaded, ["q0"] = MetricKey.QUnloaded, ["sq"] = MetricKey.SeriesQ, ["g"] = MetricKey.Gauss,
        ["gauss"] = MetricKey.Gauss,
    };

    static readonly Dictionary<string, DnaAxis> DnaAliases = new()
    {
        ["bright"] = DnaAxis.Brightness, ["brightness"] = DnaAxis.Brightness, ["clarity"] = DnaAxis.Clarity,
        ["comp"] = DnaAxis.Compression, ["compression"] = DnaAxis.Compression, ["attack"] = DnaAxis.Attack, ["body"] = DnaAxis.Body,
    };

    public const string Help =
        "Words match names, construction, tags and notes. Comparisons: L>5  R<9k  fres:2k-3k  q>=1.5  bright>60  body<40. " +
        "Fields: L (H), R (Ω), C (pF), fres (loaded resonance Hz), f0 (unloaded), peak (dB), q, q0, sq, gauss, " +
        "bright, clarity, comp, attack, body. Suffix k = ×1000, m = ÷1000.";

    [GeneratedRegex(@"^(-?[\d.]+)\s*([kKmM])?\z")] private static partial Regex ValueRe();
    [GeneratedRegex(@"^([a-zA-Z0-9]+)(>=|<=|>|<|=|:)(.+)\z")] private static partial Regex ComparisonRe();

    internal static double? Value(string s)
    {
        var m = ValueRe().Match(TonefinderParser.TrimWs(s));
        if (!m.Success) return null;
        if (!double.TryParse(m.Groups[1].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var n)) return null;
        return m.Groups[2].Success ? m.Groups[2].Value.ToLowerInvariant() switch { "k" => n * 1000, _ => n / 1000 } : n;
    }

    public static (Func<PickupView, bool> Pred, List<string> Errors) Compile(string q)
    {
        var preds = new List<Func<PickupView, bool>>();
        var errors = new List<string>();
        foreach (var tok in SplitWhitespace(q))
        {
            var m = ComparisonRe().Match(tok);
            if (m.Success)
            {
                var key = m.Groups[1].Value.ToLowerInvariant();
                Func<PickupView, double?> get;
                if (MetricAliases.TryGetValue(key, out var mk)) get = v => v.Primary.Metrics[mk];
                else if (DnaAliases.TryGetValue(key, out var ax)) get = v => v.Dna[ax];
                else { errors.Add($"Unknown field \"{m.Groups[1].Value}\""); continue; }
                var op = m.Groups[2].Value;
                var rhs = m.Groups[3].Value;
                var dash = rhs.Length > 1 ? rhs.IndexOf('-', 1) : -1;
                if (op == ":" && dash >= 0)
                {
                    if (Value(rhs[..dash]) is not { } a || Value(rhs[(dash + 1)..]) is not { } b)
                    {
                        errors.Add($"Bad range \"{tok}\""); continue;
                    }
                    preds.Add(v => get(v) is { } x && x >= a && x <= b);
                    continue;
                }
                if (Value(rhs) is not { } n) { errors.Add($"Bad number \"{tok}\""); continue; }
                preds.Add(v =>
                {
                    if (get(v) is not { } x) return false;
                    return op switch
                    {
                        ">" => x > n,
                        "<" => x < n,
                        ">=" => x >= n,
                        "<=" => x <= n,
                        _ => Math.Abs(x - n) / Math.Abs(n == 0 ? 1 : n) < 0.05,
                    };
                });
                continue;
            }
            var word = tok.ToLowerInvariant();
            preds.Add(v => Haystack(v).Contains(word, StringComparison.Ordinal));
        }
        return (v => preds.All(p => p(v)), errors);
    }

    static IEnumerable<string> SplitWhitespace(string q)
    {
        var sb = new StringBuilder();
        foreach (var ch in q)
        {
            if (char.IsWhiteSpace(ch)) { if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); } }
            else sb.Append(ch);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    internal static string Haystack(PickupView v)
    {
        var p = v.Pickup;
        var parts = new List<string> { p.Name, p.Maker, p.Model, p.Serial, p.Guitar, p.Notes };
        parts.AddRange(p.Tags);
        parts.AddRange(v.Fields.Select(f => f.Value));
        parts.AddRange(v.Captures.Select(c => $"{c.FileName} {c.Comments}"));
        if (v.HasInGuitar) parts.Add("in-guitar guitar loaded");
        if (v.HasBench) parts.Add("bench");
        return string.Join(" ", parts).ToLowerInvariant();
    }
}

// MARK: - Metric definitions and formatting

public sealed record MetricDef(MetricKey Key, string Label, string Short, string Unit, string Help,
                               double Scale = 1, bool UnloadedOnly = false)
{
    // Scale: display scale for charts (e.g. ohms → kΩ).
    public MetricKey Id => Key;
    public string Format(double? v) => Fmt.Metric(Key, v);
}

public static class Metric
{
    public static readonly IReadOnlyList<MetricDef> All =
    [
        new(MetricKey.Resistance20C, "DC resistance @20 °C", "R", "kΩ", Scale: 1e-3,
            Help: "Coil DC resistance normalised to 20 °C. A proxy for wire length; more is not necessarily louder."),
        new(MetricKey.InductanceH, "Inductance", "L", "H",
            Help: "Scales with turns². The best single indicator of output and how 'thick' a pickup sounds."),
        new(MetricKey.CapacitancePf, "Self capacitance", "C", "pF",
            Help: "Capacitance between the coil's windings. Higher values pull the resonant peak down."),
        new(MetricKey.SelfResonantHz, "Unloaded resonance", "f₀", "Hz", UnloadedOnly: true,
            Help: "Resonant frequency of the pickup alone, with no cable or controls."),
        new(MetricKey.SelfResonantPeakDb, "Unloaded peak", "f₀ dB", "dB", UnloadedOnly: true,
            Help: "Height of the unloaded resonant peak."),
        new(MetricKey.LoadedResonantHz, "Loaded resonance", "fᵣ", "Hz",
            Help: "Resonant frequency under load (cable + controls, or in the guitar). The main brightness indicator."),
        new(MetricKey.LoadedResonantPeakDb, "Loaded peak", "fᵣ dB", "dB",
            Help: "Height of the loaded resonant peak. Higher means more 'presence' and sparkle."),
        new(MetricKey.QUnloaded, "Q (unloaded)", "Q₀", "", UnloadedOnly: true,
            Help: "Sharpness of the unloaded resonance."),
        new(MetricKey.QLoaded, "Q (loaded)", "Q", "",
            Help: "Sharpness of the loaded resonance. Higher sounds more focused and vocal; lower sounds smoother."),
        new(MetricKey.SeriesQ, "Series Q", "Qs", "", Help: "Coil reactance relative to its resistance (ωL/R)."),
        new(MetricKey.LoadedPeakLossDb, "Peak loss under load", "Δpk", "dB", UnloadedOnly: true,
            Help: "How much of the resonant peak is lost when the pickup is loaded."),
        new(MetricKey.TemperatureC, "Temperature", "T", "°C", Help: "Coil temperature during the test."),
        new(MetricKey.Gauss, "Magnet (loadGS)", "G", "G",
            Help: "Magnetic field reading recorded by the Tonefinder (loadGS)."),
    ];

    public static MetricDef Def(MetricKey k) => All.First(d => d.Key == k);

    /// Metrics that make sense for a capture (in-guitar captures have no unloaded measurements).
    public static IEnumerable<MetricDef> Applicable(Capture c) => All.Where(d => !(c.InGuitar && d.UnloadedOnly));
}

public static class Fmt
{
    /// C's `%.{digits}f`: the exact binary value rounded half-to-even, sign kept for negative values that round to zero.
    /// (.NET's "F" format rounds ties away from zero, so 1234.5 would give "1235" where Swift gives "1234".)
    public static string Fixed(double v, int digits)
    {
        if (double.IsNaN(v)) return "nan";
        if (double.IsInfinity(v)) return v > 0 ? "inf" : "-inf";
        var negative = double.IsNegative(v);
        long bits = BitConverter.DoubleToInt64Bits(Math.Abs(v));
        var exp = (int)((bits >> 52) & 0x7FF);
        var mant = bits & 0xFFFFFFFFFFFFFL;
        if (exp == 0) exp = 1; else mant |= 1L << 52;
        exp -= 1075; // |v| = mant * 2^exp
        var num = new BigInteger(mant) * BigInteger.Pow(10, digits);
        BigInteger q;
        if (exp >= 0) q = num << exp;
        else
        {
            var den = BigInteger.One << -exp;
            q = BigInteger.DivRem(num, den, out var rem);
            var c = (rem * 2).CompareTo(den);
            if (c > 0 || (c == 0 && !q.IsEven)) q += 1;
        }
        var s = q.ToString(CultureInfo.InvariantCulture).PadLeft(digits + 1, '0');
        if (digits > 0) s = s[..^digits] + "." + s[^digits..];
        return negative ? "-" + s : s;
    }

    static string F(double? v, int d) => v is { } x && double.IsFinite(x) ? Fixed(x, d) : "—";

    public static string Ohm(double? v) => v is { } x ? $"{F(x / 1000, 2)} kΩ" : "—";
    public static string Henry(double? v) => v is { } x ? $"{F(x, 2)} H" : "—";
    public static string Pf(double? v) => v is { } x ? $"{F(x, 0)} pF" : "—";
    public static string Hz(double? v)
    {
        if (v is not { } x) return "—";
        return x >= 1000 ? $"{F(x / 1000, 2)} kHz" : $"{F(x, 0)} Hz";
    }
    public static string Db(double? v) => v is { } x ? $"{(x > 0 ? "+" : "")}{F(x, 1)} dB" : "—";
    public static string Num(double? v, int d = 2) => F(v, d);

    public static string HzTick(double v)
    {
        if (v >= 1000)
        {
            var k = v / 1000;
            return k == Math.Round(k, MidpointRounding.AwayFromZero) ? $"{(long)k}k" : Fixed(k, 1) + "k";
        }
        return ((long)Math.Round(v, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);
    }

    public static string Metric(MetricKey k, double? v) => k switch
    {
        MetricKey.Resistance or MetricKey.Resistance20C => Ohm(v),
        MetricKey.InductanceH => Henry(v),
        MetricKey.CapacitancePf => Pf(v),
        MetricKey.SelfResonantHz or MetricKey.LoadedResonantHz or MetricKey.InductanceResonanceHz
            or MetricKey.CalculatedLoadedResonantHz => Hz(v),
        MetricKey.SelfResonantPeakDb or MetricKey.LoadedResonantPeakDb or MetricKey.LoadedPeakLossDb => Db(v),
        MetricKey.QUnloaded or MetricKey.QLoaded => Num(v),
        MetricKey.SeriesQ => Num(v, 1),
        MetricKey.TemperatureC => v is { } x ? Fixed(x, 1) + " °C" : "—",
        _ => Num(v, 0),
    };

    /// Date and time in the user's locale (abbreviated date, short time), like Swift's `.abbreviated` / `.shortened`.
    public static string Date(string? iso)
    {
        if (Iso.Date(iso) is not { } d) return "—";
        var local = d.ToLocalTime();
        var c = CultureInfo.CurrentCulture;
        return $"{local.ToString("d MMM yyyy", c)}, {local.ToString(c.DateTimeFormat.ShortTimePattern, c)}";
    }

    /// Date only, in the user's locale.
    public static string Day(string? iso) =>
        Iso.Date(iso) is { } d ? d.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) : "—";
}
