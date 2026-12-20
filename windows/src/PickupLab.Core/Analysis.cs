// C# counterpart of Sources/PickupLabCore/Analysis.swift: curves, Tone DNA estimation, similarity, RLC load model.
// The arithmetic follows the Swift code step by step (same order of operations) so results match the golden files.
using System.Text.Json.Serialization;

namespace PickupLab.Core;

// MARK: - Curves

public static class Curves
{
    /// Log-spaced frequency grid.
    public static double[] LogGrid(double fMin, double fMax, int n)
    {
        double a = Math.Log10(fMin), b = Math.Log10(fMax);
        return Enumerable.Range(0, n).Select(i => Math.Pow(10, a + (b - a) * i / (n - 1))).ToArray();
    }

    /// Linear interpolation of a (possibly gappy) curve at frequency f.
    public static double? Sample(IReadOnlyList<double> freq, IReadOnlyList<double?> vals, double f)
    {
        var lo = -1;
        for (var i = 0; i < freq.Count; i++)
        {
            if (vals[i] is not { } v) continue;
            if (freq[i] <= f) lo = i;
            else
            {
                if (lo < 0 || vals[lo] is not { } lv) return null;
                var t = (f - freq[lo]) / (freq[i] - freq[lo]);
                return lv + t * (v - lv);
            }
        }
        return lo >= 0 && freq[lo] == f ? vals[lo] : null;
    }

    public static List<double?> Values(CurveData d, CurveKind kind) => kind == CurveKind.Loaded ? d.Loaded : d.Unloaded;

    public static double? BandMean(CurveData d, CurveKind kind, double f1, double f2)
    {
        var v = Values(d, kind);
        double s = 0; var n = 0;
        for (var i = 0; i < d.Freq.Count; i++)
        {
            if (d.Freq[i] < f1 || d.Freq[i] > f2) continue;
            if (v[i] is { } x) { s += x; n++; }
        }
        return n > 0 ? s / n : null;
    }

    public readonly record struct Point(double F, double Db)
    {
        public double Id => F;
    }

    /// Chart points for one curve, skipping the 0 Hz row and gaps.
    public static List<Point> Points(CurveData d, CurveKind kind, int maxPoints = 400)
    {
        var v = Values(d, kind);
        var step = Math.Max(1, (int)Math.Ceiling((double)d.Freq.Count / maxPoints));
        var output = new List<Point>();
        for (var i = 0; i < d.Freq.Count; i += step)
            if (d.Freq[i] > 0 && v[i] is { } y) output.Add(new(d.Freq[i], y));
        return output;
    }
}

public static class CurveKinds
{
    public static readonly CurveKind[] All = [CurveKind.Loaded, CurveKind.Unloaded];
    /// Raw value as in Swift ("loaded", "unloaded").
    public static string Id(this CurveKind k) => k == CurveKind.Loaded ? "loaded" : "unloaded";
}

// MARK: - Tone DNA estimation

public enum DnaSource { Device, Estimated }

public static class DnaSourceExtensions
{
    /// Raw value as in Swift ("device", "estimated").
    public static string Id(this DnaSource s) => s == DnaSource.Device ? "device" : "estimated";
}

public sealed record EffectiveDna(ToneDna Dna, DnaSource Source, bool Saturated);

/// Estimated Tone DNA for captures where the Tonefinder left Brightness/Clarity/... blank (or reported a
/// saturated all-100 profile).
///
/// Features use only the LOADED response and electrical parameters, so the same model applies to bench and
/// in-guitar captures: log(loaded resonance), loaded peak dB, log(L), log(R@20C), log(series Q), loaded Q and
/// "body ratio" (mean dB 100–800 Hz minus mean dB 1–4 kHz). A ridge regression per axis is fitted to bench
/// captures that DO carry device DNA, so estimates follow the Tonefinder's own scale. With fewer than four
/// reference captures it falls back to fixed heuristics.
public sealed class DnaModel
{
    public enum ModelKind { Fitted, Heuristic }

    public ModelKind Kind { get; init; }
    public int Samples { get; init; }
    public double[] Mean { get; init; } = [];
    public double[] Std { get; init; } = [];
    /// [bias, ...w] per axis.
    public IReadOnlyDictionary<DnaAxis, double[]> Weights { get; init; } = new Dictionary<DnaAxis, double[]>();
    /// Leave-one-out mean abs error (0–100 scale); null for the heuristic model.
    public IReadOnlyDictionary<DnaAxis, double>? LooMae { get; init; }

    public static readonly string[] FeatureNames =
    [
        "log loaded resonance", "loaded peak dB", "log inductance", "log DC resistance", "log series Q", "loaded Q", "body ratio",
    ];
    const double Lambda = 1.5;

    public static double?[] Features(Capture c)
    {
        var m = c.Metrics;
        static double? Lg(double? v) => v is { } x && x > 0 ? Math.Log(x) : null;
        var low = Curves.BandMean(c.Data, CurveKind.Loaded, 100, 800);
        var mid = Curves.BandMean(c.Data, CurveKind.Loaded, 1000, 4000);
        return
        [
            Lg(m.LoadedResonantHz), m.LoadedResonantPeakDb, Lg(m.InductanceH), Lg(m.Resistance20C ?? m.Resistance),
            Lg(m.SeriesQ), m.QLoaded, low is { } l && mid is { } h ? l - h : null,
        ];
    }

    public static bool IsReference(Capture c) => !c.InGuitar && c.DeviceDna is not null && !TonefinderParser.IsSaturated(c.DeviceDna);

    public static DnaModel Fit(IReadOnlyList<Capture> captures)
    {
        var refs = captures.Where(IsReference).ToList();
        var rows = refs.Select(Features).ToList();
        // The fixed formula scales each feature against the built-in samples, a set that never changes, so its
        // estimates don't move when pickups (or the samples themselves) are hidden, archived or added.
        if (refs.Count < 4) return Heuristic(SampleFeatures.Value);
        var (mean, std) = Standardise(rows);
        var x = rows.Select(r => Z(r, mean, std)).ToList();
        var weights = new Dictionary<DnaAxis, double[]>();
        var mae = new Dictionary<DnaAxis, double>();
        foreach (var axis in DnaAxes.All)
        {
            var y = refs.Select(c => c.DeviceDna![axis]).ToList();
            weights[axis] = Ridge(x, y);
            var err = 0.0;
            for (var k = 0; k < x.Count; k++)
            {
                var xk = new List<double[]>(x); var yk = new List<double>(y);
                xk.RemoveAt(k); yk.RemoveAt(k);
                var w = Ridge(xk, yk);
                err += Math.Abs(Clamp(Dot(w, x[k])) - y[k]);
            }
            mae[axis] = err / x.Count;
        }
        return new DnaModel { Kind = ModelKind.Fitted, Samples = refs.Count, Mean = mean, Std = std, Weights = weights, LooMae = mae };
    }

    static readonly Lazy<List<double?[]>> SampleFeatures = new(() => SampleLibrary.Items.Select(i => Features(i.Capture)).ToList());

    internal static DnaModel Heuristic(IReadOnlyList<double?[]> rows)
    {
        var (mean, std) = Standardise(rows.Count == 0 ? [FeatureNames.Select(_ => (double?)0).ToArray()] : rows);
        //                              lres  pkdB  logL  logR logSQ  Ql  body
        var w = new Dictionary<DnaAxis, double[]>
        {
            [DnaAxis.Brightness] = [50, 12, 3, -6, -4, 8, 2, -4],
            [DnaAxis.Clarity] = [50, 4, 8, -4, -4, 4, 8, -2],
            [DnaAxis.Compression] = [50, -4, -4, 6, 10, -6, -4, 2],
            [DnaAxis.Attack] = [50, 2, 10, 0, 2, 2, 6, 0],
            [DnaAxis.Body] = [50, -10, -2, 6, 4, -4, -2, 10],
        };
        return new DnaModel { Kind = ModelKind.Heuristic, Samples = 0, Mean = mean, Std = std, Weights = w, LooMae = null };
    }

    public ToneDna Estimate(Capture c)
    {
        var x = Z(Features(c), Mean, Std);
        var d = ToneDna.Zero;
        foreach (var a in DnaAxes.All) d[a] = Math.Round(Clamp(Dot(Weights[a], x)), MidpointRounding.AwayFromZero);
        return d;
    }

    /// Device DNA when trustworthy, otherwise the model estimate.
    public EffectiveDna Effective(Capture c)
    {
        var sat = TonefinderParser.IsSaturated(c.DeviceDna);
        if (c.DeviceDna is { } d && !sat) return new(d, DnaSource.Device, false);
        return new(Estimate(c), DnaSource.Estimated, sat);
    }

    // math helpers
    internal static double Clamp(double v) => Math.Max(0, Math.Min(100, v));

    internal static double Dot(double[] w, double[] x)
    {
        var s = 0.0;
        for (var i = 0; i < Math.Min(x.Length, w.Length - 1); i++) s += x[i] * w[i + 1];
        return w[0] + s;
    }

    internal static double[] Z(double?[] r, double[] mean, double[] std) =>
        r.Select((v, j) => v is { } x ? (x - mean[j]) / std[j] : 0).ToArray();

    internal static (double[] Mean, double[] Std) Standardise(IReadOnlyList<double?[]> rows)
    {
        var p = rows.Count > 0 ? rows[0].Length : FeatureNames.Length;
        var mean = new double[p];
        var std = new double[p];
        for (var j = 0; j < p; j++)
        {
            var v = rows.Where(r => r[j].HasValue).Select(r => r[j]!.Value).ToList();
            var m = 0.0;
            if (v.Count > 0) { foreach (var x in v) m += x; m /= v.Count; }
            var s = 1.0;
            if (v.Count > 1)
            {
                var ss = 0.0;
                foreach (var x in v) ss += Math.Pow(x - m, 2);
                s = Math.Sqrt(ss / (v.Count - 1));
            }
            mean[j] = m;
            std[j] = s == 0 ? 1 : s;
        }
        return (mean, std);
    }

    internal static double[] Ridge(IReadOnlyList<double[]> x, IReadOnlyList<double> y)
    {
        var p = x[0].Length;
        var ym = 0.0;
        foreach (var v in y) ym += v;
        ym /= y.Count;
        var a = new double[p][];
        var b = new double[p];
        for (var i = 0; i < p; i++)
        {
            a[i] = new double[p];
            for (var j = 0; j < p; j++)
            {
                var s = 0.0;
                foreach (var row in x) s += row[i] * row[j];
                a[i][j] = s + (i == j ? Lambda : 0);
            }
            var t = 0.0;
            for (var k = 0; k < Math.Min(x.Count, y.Count); k++) t += x[k][i] * (y[k] - ym);
            b[i] = t;
        }
        return [ym, .. Solve(a, b)];
    }

    internal static double[] Solve(double[][] a, double[] b)
    {
        var n = b.Length;
        var m = a.Select((row, i) => (double[])[.. row, b[i]]).ToArray();
        for (var c = 0; c < n; c++)
        {
            var p = c;
            for (var r = c + 1; r < Math.Max(c + 1, n); r++) if (Math.Abs(m[r][c]) > Math.Abs(m[p][c])) p = r;
            (m[c], m[p]) = (m[p], m[c]);
            var d = m[c][c] == 0 ? 1e-12 : m[c][c];
            for (var r = 0; r < n; r++)
            {
                if (r == c) continue;
                var f = m[r][c] / d;
                for (var k = c; k <= n; k++) m[r][k] -= f * m[c][k];
            }
        }
        return Enumerable.Range(0, n).Select(i => m[i][n] / (m[i][i] == 0 ? 1e-12 : m[i][i])).ToArray();
    }
}

public static class DnaModelKindExtensions
{
    /// Raw value as in Swift ("fitted", "heuristic").
    public static string Id(this DnaModel.ModelKind k) => k == DnaModel.ModelKind.Fitted ? "fitted" : "heuristic";
}

// MARK: - Similarity

public sealed record SimilarHit(string Id, int Score, double CurveRmsDb, double MetricDist, double? DnaDist);

public static class Similarity
{
    public static readonly double[] Grid = Curves.LogGrid(100, 10000, 60);

    /// Curve normalised to 0 dB mean over the first 18 grid points (≈100–400 Hz) so level offsets don't dominate.
    public static double?[] Shape(Capture c, CurveKind? kind = null)
    {
        var vals = Curves.Values(c.Data, kind ?? c.PrimaryKind);
        var v = Grid.Select(f => Curves.Sample(c.Data.Freq, vals, f)).ToArray();
        var refs = v.Take(18).Where(x => x.HasValue).Select(x => x!.Value).ToList();
        var off = 0.0;
        if (refs.Count > 0) { foreach (var x in refs) off += x; off /= refs.Count; }
        return v.Select(x => x - off).ToArray();
    }

    public static double Rms(IReadOnlyList<double?> a, IReadOnlyList<double?> b)
    {
        double s = 0; var n = 0;
        for (var i = 0; i < Math.Min(a.Count, b.Count); i++)
            if (a[i] is { } x && b[i] is { } y) { s += (x - y) * (x - y); n++; }
        return n > 0 ? Math.Sqrt(s / n) : double.PositiveInfinity;
    }

    static readonly MetricKey[] MetricKeys =
        [MetricKey.InductanceH, MetricKey.Resistance20C, MetricKey.LoadedResonantHz, MetricKey.LoadedResonantPeakDb, MetricKey.SeriesQ];

    /// Relative (log-ratio) distance on key electrical parameters.
    internal static double MetricDistance(Capture a, Capture b)
    {
        double s = 0; var n = 0;
        foreach (var k in MetricKeys)
        {
            if (a.Metrics[k] is not { } x || b.Metrics[k] is not { } y) continue;
            var d = k == MetricKey.LoadedResonantPeakDb ? (x - y) / 6 : Math.Log(Math.Abs(x) / Math.Abs(y == 0 ? 1e-9 : y));
            s += d * d;
            n++;
        }
        return n > 0 ? Math.Sqrt(s / n) : 1;
    }

    /// Weighted blend of curve shape RMS (dB), electrical-parameter log distance and DNA distance.
    public static List<SimilarHit> FindSimilar(Capture target, IReadOnlyList<Capture> pool, IReadOnlyDictionary<string, ToneDna> dna, int limit = 10)
    {
        var tv = Shape(target);
        return pool.Where(c => c.Id != target.Id).Select(c =>
        {
            var r = Rms(tv, Shape(c));
            var md = MetricDistance(target, c);
            double? dd = null;
            if (dna.TryGetValue(target.Id, out var da) && dna.TryGetValue(c.Id, out var db)) dd = da.DistanceTo(db);
            var combined = r / 3 + md * 2 + (dd ?? 20) / 25;
            return new SimilarHit(c.Id, (int)Math.Round(100 * Math.Exp(-combined / 2), MidpointRounding.AwayFromZero), r, md, dd);
        })
        .OrderByDescending(h => h.Score)
        .Take(limit).ToList();
    }

    public static List<(string Id, double Distance)> RankByDna(ToneDna target, IReadOnlyDictionary<string, ToneDna> dna) =>
        dna.Select(kv => (Id: kv.Key, Distance: kv.Value.DistanceTo(target))).OrderBy(x => x.Distance).ToList();
}

// MARK: - RLC load model

[JsonConverter(typeof(JsonStringEnumConverter<TrebleBleedKind>))]
public enum TrebleBleedKind
{
    [JsonStringEnumMemberName("none")] None,
    [JsonStringEnumMemberName("capOnly")] CapOnly,
    [JsonStringEnumMemberName("seriesRC")] SeriesRC,
    [JsonStringEnumMemberName("seriesRCParallel")] SeriesRCParallel,
}

public static class TrebleBleedKinds
{
    public static readonly TrebleBleedKind[] All = [TrebleBleedKind.None, TrebleBleedKind.CapOnly, TrebleBleedKind.SeriesRC, TrebleBleedKind.SeriesRCParallel];

    /// Raw value as in Swift ("none", "capOnly", "seriesRC", "seriesRCParallel").
    public static string Id(this TrebleBleedKind k) => k switch
    {
        TrebleBleedKind.None => "none", TrebleBleedKind.CapOnly => "capOnly", TrebleBleedKind.SeriesRC => "seriesRC", _ => "seriesRCParallel",
    };

    public static string Label(this TrebleBleedKind k) => k switch
    {
        TrebleBleedKind.None => "None",
        TrebleBleedKind.CapOnly => "Capacitor only",
        TrebleBleedKind.SeriesRC => "Capacitor + resistor in series",
        _ => "Series resistor + capacitor ‖ resistor",
    };

    public static string Short(this TrebleBleedKind k) => k switch
    {
        TrebleBleedKind.None => "no bleed",
        TrebleBleedKind.CapOnly => "cap only",
        TrebleBleedKind.SeriesRC => "series RC",
        _ => "series R + C‖R",
    };
}

/// A treble bleed network fitted across the volume pot's input lug (3) and wiper (2).
/// Typical values from published builds; all are starting points to tune by ear.
public sealed record TrebleBleed
{
    [JsonPropertyName("kind")] public TrebleBleedKind Kind { get; init; }
    [JsonPropertyName("capPf")] public double CapPf { get; init; }
    /// Resistor in series with the capacitor (series types).
    [JsonPropertyName("seriesKohm")] public double SeriesKohm { get; init; }
    /// Resistor across the capacitor (third type only).
    [JsonPropertyName("parallelKohm")] public double ParallelKohm { get; init; }

    public TrebleBleed() { }
    public TrebleBleed(TrebleBleedKind kind, double capPf, double seriesKohm = 0, double parallelKohm = 0)
    {
        Kind = kind; CapPf = capPf; SeriesKohm = seriesKohm; ParallelKohm = parallelKohm;
    }

    public static readonly TrebleBleed None = new(TrebleBleedKind.None, 1000);

    public sealed record Preset(string Name, TrebleBleed Bleed)
    {
        public string Id => Name;
    }

    /// Typical published values for each type.
    public static List<Preset> Presets(TrebleBleedKind kind) => kind switch
    {
        TrebleBleedKind.None => [],
        TrebleBleedKind.CapOnly =>
        [
            new("1000 pF (1960s Fender Telecaster)", new(TrebleBleedKind.CapOnly, 1000)),
            new("680 pF", new(TrebleBleedKind.CapOnly, 680)),
            new("470 pF (common starting point)", new(TrebleBleedKind.CapOnly, 470)),
            new("220 pF (subtle)", new(TrebleBleedKind.CapOnly, 220)),
        ],
        TrebleBleedKind.SeriesRC =>
        [
            new("1.2 nF + 130 kΩ (Kinman)", new(TrebleBleedKind.SeriesRC, 1200, seriesKohm: 130)),
            new("1 nF + 100 kΩ", new(TrebleBleedKind.SeriesRC, 1000, seriesKohm: 100)),
            new("1.2 nF + 120 kΩ", new(TrebleBleedKind.SeriesRC, 1200, seriesKohm: 120)),
        ],
        _ =>
        [
            new("1.2 nF ‖ 130 kΩ + 20 kΩ (Fender American Professional)", new(TrebleBleedKind.SeriesRCParallel, 1200, seriesKohm: 20, parallelKohm: 130)),
            new("1.2 nF ‖ 150 kΩ + 20 kΩ (Parrish, alt. value)", new(TrebleBleedKind.SeriesRCParallel, 1200, seriesKohm: 20, parallelKohm: 150)),
        ],
    };

    public static TrebleBleed Defaults(TrebleBleedKind kind) => Presets(kind).FirstOrDefault()?.Bleed ?? None;

    /// Network impedance at angular frequency w, or null when there is no bleed.
    internal RlcModel.C? Impedance(double w)
    {
        var c = Math.Max(CapPf, 1) * 1e-12;
        var zc = new RlcModel.C(0, -1 / (w * c));
        switch (Kind)
        {
            case TrebleBleedKind.None: return null;
            case TrebleBleedKind.CapOnly: return zc;
            case TrebleBleedKind.SeriesRC: return RlcModel.Add(zc, new(SeriesKohm * 1e3, 0));
            default:
                var zcp = zc;
                if (ParallelKohm > 0) zcp = RlcModel.Inv(RlcModel.Add(RlcModel.Inv(zc), new(1 / (ParallelKohm * 1e3), 0)));
                return RlcModel.Add(zcp, new(SeriesKohm * 1e3, 0));
        }
    }

    /// Corner frequency of the RC pair (series types), for display.
    [JsonIgnore]
    public double? CornerHz
    {
        get
        {
            var r = Kind == TrebleBleedKind.SeriesRC ? SeriesKohm : Kind == TrebleBleedKind.SeriesRCParallel ? ParallelKohm : 0;
            if (!(r > 0 && CapPf > 0)) return null;
            return 1 / (2 * Math.PI * r * 1e3 * CapPf * 1e-12);
        }
    }
}

/// Where the volume knob is and what is fitted across it.
public sealed record VolumeSetting
{
    /// 0–10, audio taper.
    public double Knob { get; init; } = 10;
    public TrebleBleed Bleed { get; init; } = TrebleBleed.None;

    public VolumeSetting() { }
    public VolumeSetting(double knob = 10, TrebleBleed? bleed = null) { Knob = knob; Bleed = bleed ?? TrebleBleed.None; }

    public static readonly VolumeSetting Full = new();
}

/// Lumped pickup model: series R + L with the coil's self-capacitance C across its output.
/// The pickup drives the tone circuit (pot + cap to ground) and the volume pot, wired as a divider:
/// the top section (lug 3 to wiper) with any treble bleed across it, the bottom section (wiper to ground)
/// in parallel with the cable capacitance and the amp input.
public static class RlcModel
{
    public sealed record Result(IReadOnlyList<Curves.Point> Points, double PeakHz, double PeakDb)
    {
        /// False when the curve has no resonant bump, only a maximum at the edge of the range.
        public bool HasPeak => Points.Count > 0 && PeakHz > Points[0].F * 1.05 && PeakHz < Points[^1].F / 1.05;
    }

    // Own complex arithmetic (not System.Numerics.Complex) so division rounds exactly as in Swift.
    internal readonly record struct C(double Re, double Im);
    internal static C Add(C a, C b) => new(a.Re + b.Re, a.Im + b.Im);
    internal static C Mul(C a, C b) => new(a.Re * b.Re - a.Im * b.Im, a.Re * b.Im + a.Im * b.Re);
    internal static C Div(C a, C b)
    {
        var d = b.Re * b.Re + b.Im * b.Im;
        return new((a.Re * b.Re + a.Im * b.Im) / d, (a.Im * b.Re - a.Re * b.Im) / d);
    }
    internal static C Inv(C a) => Div(new(1, 0), a);

    public static readonly double[] DefaultGrid = Curves.LogGrid(20, 20000, 240);

    /// Fraction of an audio-taper pot between wiper and ground at a knob setting (0–10).
    public static double AudioTaper(double knob)
    {
        var k = Math.Min(Math.Max(knob, 0), 10);
        return (Math.Pow(10, k / 10) - 1) / 9;
    }

    public static Result Simulate(double r, double l, double cPf, LoadParams load, VolumeSetting? volume = null, IReadOnlyList<double>? freqs = null)
    {
        volume ??= VolumeSetting.Full;
        freqs ??= DefaultGrid;
        var pts = freqs.Select(f =>
        {
            var w = 2 * Math.PI * f;
            var zs = new C(r, w * l);
            // Output side of the volume pot: cable + amp (+ bottom of the pot).
            var yOut = new C(0, w * load.CablePf * 1e-12);
            if (load.AmpInputKohm > 0) yOut = Add(yOut, new(1 / (load.AmpInputKohm * 1e3), 0));
            C? zTop = null;
            if (load.VolumeKohm > 0)
            {
                var pot = load.VolumeKohm * 1e3;
                var rBottom = Math.Max(10, pot * AudioTaper(volume.Knob));
                var rTop = pot - rBottom;
                yOut = Add(yOut, new(1 / rBottom, 0));
                if (rTop > 1)
                {
                    var yTop = new C(1 / rTop, 0);
                    if (volume.Bleed.Impedance(w) is { } zb) yTop = Add(yTop, Inv(zb));
                    zTop = Inv(yTop);
                }
            }
            var zOut = Inv(yOut);
            var zChain = zTop is { } zt ? Add(zt, zOut) : zOut;
            // Pickup output node: coil capacitance ‖ tone circuit ‖ volume chain.
            var yA = Add(new(0, w * cPf * 1e-12), Inv(zChain));
            if (load.ToneCapNf > 0 && double.IsFinite(load.ToneKohm))
                yA = Add(yA, Inv(new(load.ToneKohm * 1e3, -1 / (w * load.ToneCapNf * 1e-9))));
            var zA = Inv(yA);
            var h = Div(zA, Add(zs, zA));
            if (zTop is not null) h = Mul(h, Div(zOut, zChain));
            return new Curves.Point(f, 20 * Math.Log10(Math.Sqrt(h.Re * h.Re + h.Im * h.Im)));
        }).ToList();
        var peak = new Curves.Point(0, 0);
        if (pts.Count > 0)
        {
            peak = pts[0];
            foreach (var p in pts) if (peak.Db < p.Db) peak = p; // first maximum, like Swift's max(by:)
        }
        return new Result(pts, peak.F, peak.Db);
    }

    /// Model for a capture, if it has R, L and C.
    public static Result? Simulate(Capture c, LoadParams load, VolumeSetting? volume = null)
    {
        if ((c.Metrics.Resistance20C ?? c.Metrics.Resistance) is not { } r ||c.Metrics.InductanceH is not { } l
            || c.Metrics.CapacitancePf is not { } cp || !(l > 0)) return null;
        return Simulate(r, l, cp, load, volume);
    }

    /// Rough mapping from "tone knob 0–10" (audio taper) to resistance in circuit.
    public static double ToneKnobToKohm(double knob, double potKohm)
    {
        if (knob >= 10) return potKohm;
        var frac = (Math.Pow(10, knob / 10) - 1) / 9;
        return Math.Max(0.1, potKohm * frac);
    }
}
