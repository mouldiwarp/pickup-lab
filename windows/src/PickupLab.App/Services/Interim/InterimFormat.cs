// TODO(core-merge): replace with Core-A's Fmt, MetricDef/Metric and Query (Library.cs). Port of Library.swift.
using System.Globalization;
using System.Text.RegularExpressions;
using PickupLab.Core;

namespace PickupLab.App.Interim;

public static class Fmt
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const string Dash = "—";

    static string F(double? v, int d) => v is { } x && double.IsFinite(x) ? x.ToString("F" + d, Inv) : Dash;

    public static string Ohm(double? v) => v is { } x ? $"{F(x / 1000, 2)} kΩ" : Dash;
    public static string Henry(double? v) => v is { } x ? $"{F(x, 2)} H" : Dash;
    public static string Pf(double? v) => v is { } x ? $"{F(x, 0)} pF" : Dash;
    public static string Hz(double? v) => v is not { } x ? Dash : x >= 1000 ? $"{F(x / 1000, 2)} kHz" : $"{F(x, 0)} Hz";
    public static string Db(double? v) => v is { } x ? $"{(x > 0 ? "+" : "")}{F(x, 1)} dB" : Dash;
    public static string Num(double? v, int d = 2) => F(v, d);

    public static string HzTick(double v)
    {
        if (v >= 1000)
        {
            var k = v / 1000;
            return k == Math.Round(k) ? $"{(int)k}k" : k.ToString("F1", Inv) + "k";
        }
        return ((int)Math.Round(v)).ToString(Inv);
    }

    public static string Metric(MetricKey k, double? v) => k switch
    {
        MetricKey.Resistance or MetricKey.Resistance20C => Ohm(v),
        MetricKey.InductanceH => Henry(v),
        MetricKey.CapacitancePf => Pf(v),
        MetricKey.SelfResonantHz or MetricKey.LoadedResonantHz or MetricKey.InductanceResonanceHz or MetricKey.CalculatedLoadedResonantHz => Hz(v),
        MetricKey.SelfResonantPeakDb or MetricKey.LoadedResonantPeakDb or MetricKey.LoadedPeakLossDb => Db(v),
        MetricKey.QUnloaded or MetricKey.QLoaded => Num(v),
        MetricKey.SeriesQ => Num(v, 1),
        MetricKey.TemperatureC => v is { } x ? x.ToString("F1", Inv) + " °C" : Dash,
        MetricKey.Gauss => Num(v, 0),
        _ => Num(v),
    };

    /// Local date and short time, in the user's regional format.
    public static string Date(string? iso) =>
        Iso.Date(iso) is { } d ? d.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture) : Dash;

    public static string Day(string? iso) =>
        Iso.Date(iso) is { } d ? d.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) : Dash;
}

public sealed record MetricDef(MetricKey Key, string Label, string Short, string Unit, string Help, double Scale = 1, bool UnloadedOnly = false)
{
    public string Format(double? v) => Fmt.Metric(Key, v);
}

public static class Metric
{
    public static readonly IReadOnlyList<MetricDef> All =
    [
        new(MetricKey.Resistance20C, "DC resistance @20 °C", "R", "kΩ",
            "Coil DC resistance normalised to 20 °C. A proxy for wire length; more is not necessarily louder.", Scale: 1e-3),
        new(MetricKey.InductanceH, "Inductance", "L", "H",
            "Scales with turns². The best single indicator of output and how 'thick' a pickup sounds."),
        new(MetricKey.CapacitancePf, "Self capacitance", "C", "pF",
            "Capacitance between the coil's windings. Higher values pull the resonant peak down."),
        new(MetricKey.SelfResonantHz, "Unloaded resonance", "f₀", "Hz",
            "Resonant frequency of the pickup alone, with no cable or controls.", UnloadedOnly: true),
        new(MetricKey.SelfResonantPeakDb, "Unloaded peak", "f₀ dB", "dB", "Height of the unloaded resonant peak.", UnloadedOnly: true),
        new(MetricKey.LoadedResonantHz, "Loaded resonance", "fᵣ", "Hz",
            "Resonant frequency under load (cable + controls, or in the guitar). The main brightness indicator."),
        new(MetricKey.LoadedResonantPeakDb, "Loaded peak", "fᵣ dB", "dB",
            "Height of the loaded resonant peak. Higher means more 'presence' and sparkle."),
        new(MetricKey.QUnloaded, "Q (unloaded)", "Q₀", "", "Sharpness of the unloaded resonance.", UnloadedOnly: true),
        new(MetricKey.QLoaded, "Q (loaded)", "Q", "",
            "Sharpness of the loaded resonance. Higher sounds more focused and vocal; lower sounds smoother."),
        new(MetricKey.SeriesQ, "Series Q", "Qs", "", "Coil reactance relative to its resistance (ωL/R)."),
        new(MetricKey.LoadedPeakLossDb, "Peak loss under load", "Δpk", "dB",
            "How much of the resonant peak is lost when the pickup is loaded.", UnloadedOnly: true),
        new(MetricKey.TemperatureC, "Temperature", "T", "°C", "Coil temperature during the test."),
        new(MetricKey.Gauss, "Magnet (loadGS)", "G", "G", "Magnetic field reading recorded by the Tonefinder (loadGS)."),
    ];

    public static MetricDef Def(MetricKey k) => All.First(d => d.Key == k);

    /// Metrics that make sense for a capture (in-guitar captures have no unloaded measurements).
    public static IEnumerable<MetricDef> Applicable(PickupLab.Core.Capture c) => All.Where(d => !(c.InGuitar && d.UnloadedOnly));
}

/// Library search: words plus comparisons such as `L>5 R<9k fres:2k-3k bright>=50`.
public static partial class Query
{
    static readonly Dictionary<string, MetricKey> MetricAliases = new()
    {
        ["l"] = MetricKey.InductanceH, ["r"] = MetricKey.Resistance20C, ["c"] = MetricKey.CapacitancePf,
        ["fres"] = MetricKey.LoadedResonantHz, ["lrf"] = MetricKey.LoadedResonantHz, ["f"] = MetricKey.LoadedResonantHz,
        ["srf"] = MetricKey.SelfResonantHz, ["f0"] = MetricKey.SelfResonantHz, ["peak"] = MetricKey.LoadedResonantPeakDb,
        ["q"] = MetricKey.QLoaded, ["q0"] = MetricKey.QUnloaded, ["sq"] = MetricKey.SeriesQ, ["g"] = MetricKey.Gauss, ["gauss"] = MetricKey.Gauss,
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

    [GeneratedRegex(@"^([a-zA-Z0-9]+)(>=|<=|>|<|=|:)(.+)$")]
    private static partial Regex Token();

    [GeneratedRegex(@"^(-?[\d.]+)\s*([kKmM])?$")]
    private static partial Regex Number();

    static double? Value(string s)
    {
        var m = Number().Match(s.Trim());
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
        return m.Groups[2].Value.ToLowerInvariant() switch { "k" => n * 1000, "m" => n / 1000, _ => n };
    }

    public static (Func<PickupView, bool> Pred, List<string> Errors) Compile(string q)
    {
        var preds = new List<Func<PickupView, bool>>();
        var errors = new List<string>();
        foreach (var tok in q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var m = Token().Match(tok);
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
                if (op == ":" && dash > 0)
                {
                    if (Value(rhs[..dash]) is not { } a || Value(rhs[(dash + 1)..]) is not { } b) { errors.Add($"Bad range \"{tok}\""); continue; }
                    preds.Add(v => get(v) is { } x && x >= a && x <= b);
                    continue;
                }
                if (Value(rhs) is not { } n) { errors.Add($"Bad number \"{tok}\""); continue; }
                preds.Add(v => get(v) is { } x && op switch
                {
                    ">" => x > n,
                    "<" => x < n,
                    ">=" => x >= n,
                    "<=" => x <= n,
                    _ => Math.Abs(x - n) / Math.Abs(n == 0 ? 1 : n) < 0.05,
                });
                continue;
            }
            var word = tok.ToLowerInvariant();
            preds.Add(v => Haystack(v).Contains(word, StringComparison.Ordinal));
        }
        return (v => preds.All(p => p(v)), errors);
    }

    static string Haystack(PickupView v)
    {
        var p = v.Pickup;
        var parts = new List<string> { p.Name, p.Maker, p.Model, p.Serial, p.Guitar, p.Notes };
        parts.AddRange(p.Tags);
        parts.AddRange(v.Fields.Select(f => f.Value));
        parts.AddRange(v.Captures.Select(c => $"{c.FileName} {c.Comments}"));
        if (v.HasInGuitar) parts.Add("in-guitar guitar loaded");
        if (v.HasBench) parts.Add("bench");
        return string.Join(' ', parts).ToLowerInvariant();
    }
}
