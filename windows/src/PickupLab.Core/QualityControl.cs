using System.Text.Json.Serialization;

namespace PickupLab.Core;

// Quality control (QualityControl.swift): compares a pickup ("unit") with a reference pickup, metric by metric,
// against tolerances. Follows the Tonefinder's own Quality Control (user manual rev 4, sections 19 and 25): the same
// nine parameters, order and names, each checked against a ± percentage of the reference. Pickup Lab adds a deviation
// column, fixed-amount tolerances, the other measurements (unchecked unless given a tolerance) and an "incomplete"
// result when a checked value is missing. Pinned for both apps by shared/golden/qc.json.

/// How a tolerance is measured: a percentage of the reference value, or an absolute amount in the metric's own unit.
[JsonConverter(typeof(JsonStringEnumConverter<QcToleranceKind>))]
public enum QcToleranceKind
{
    [JsonStringEnumMemberName("percent")] Percent,
    [JsonStringEnumMemberName("absolute")] Absolute,
}

/// ± tolerance for one metric. Value is in percent, or in the metric's stored unit (ohms, H, pF, Hz, dB…).
public sealed record QcTolerance(
    [property: JsonPropertyName("metric"), JsonConverter(typeof(MetricKeyIdConverter))] MetricKey Metric,
    [property: JsonPropertyName("kind")] QcToleranceKind Kind,
    [property: JsonPropertyName("value")] double Value);

/// Writes a MetricKey as its Swift id ("inductanceH"), as in report specs saved by the Mac app.
public sealed class MetricKeyIdConverter : JsonConverter<MetricKey>
{
    public override MetricKey Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options) =>
        MetricKeys.FromId(reader.GetString() ?? "") ?? throw new System.Text.Json.JsonException("Unknown metric");
    public override void Write(System.Text.Json.Utf8JsonWriter writer, MetricKey value, System.Text.Json.JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Id());
}

public enum QcStatus { Pass, Fail, Missing, Info }

public enum QcVerdict { Pass, Fail, Incomplete }

public static class QcNames
{
    public static string Id(this QcStatus s) => s switch
    {
        QcStatus.Pass => "pass", QcStatus.Fail => "fail", QcStatus.Missing => "missing", _ => "info",
    };
    public static string Id(this QcVerdict v) => v switch { QcVerdict.Pass => "pass", QcVerdict.Fail => "fail", _ => "incomplete" };
    public static string Id(this QcToleranceKind k) => k == QcToleranceKind.Percent ? "percent" : "absolute";
}

public sealed record QcRow(MetricKey Metric, double? Reference, double? Measured, double? Deviation, double? DeviationPercent,
                           QcTolerance? Tolerance, QcStatus Status)
{
    /// The deviation as a share of the tolerance: 0 is the reference, ±1 the limits. Null without a value or a tolerance.
    public double? Position
    {
        get
        {
            if (Deviation is not { } d || Tolerance is not { } t) return null;
            var limit = t.Kind == QcToleranceKind.Percent ? t.Value * Math.Abs(Reference ?? 0) / 100 : t.Value;
            return d == 0 ? 0 : limit > 0 ? d / limit : d < 0 ? double.NegativeInfinity : double.PositiveInfinity;
        }
    }
}

public sealed record QcResult(string ReferenceCaptureId, string UnitCaptureId, bool MixedSetups, IReadOnlyList<QcRow> Rows,
                              QcVerdict Verdict)
{
    public int Passed => Rows.Count(r => r.Status == QcStatus.Pass);
    public int Failed => Rows.Count(r => r.Status == QcStatus.Fail);
    public int Checked => Rows.Count(r => r.Tolerance is not null);
}

public static class QualityControl
{
    /// The nine parameters the Tonefinder checks, in the order of its Quality Control screen.
    public static readonly IReadOnlyList<MetricKey> DeviceParameters =
    [
        MetricKey.Resistance20C, MetricKey.InductanceH, MetricKey.CapacitancePf,
        MetricKey.SelfResonantHz, MetricKey.SelfResonantPeakDb, MetricKey.QUnloaded,
        MetricKey.LoadedResonantHz, MetricKey.LoadedResonantPeakDb, MetricKey.QLoaded,
    ];

    /// Row order: the device's nine first, then Pickup Lab's other measurements.
    public static readonly IReadOnlyList<MetricKey> RowOrder =
        [.. DeviceParameters, .. Metric.All.Select(d => d.Key).Where(k => !DeviceParameters.Contains(k))];

    /// The Tonefinder's tolerances as shown in the manual's Quality Control screen (figure 56): all ± % of the reference.
    public static readonly IReadOnlyList<QcTolerance> DefaultTolerances =
        DeviceParameters.Zip(new double[] { 5, 5, 10, 5, 10, 10, 5, 10, 10 }, (k, v) => new QcTolerance(k, QcToleranceKind.Percent, v)).ToList();

    /// Row names as on the Tonefinder's Quality Control screen; Pickup Lab's own label for the other measurements.
    public static string Label(MetricKey metric) => metric switch
    {
        MetricKey.Resistance20C => "Resistance",
        MetricKey.InductanceH => "Inductance",
        MetricKey.CapacitancePf => "Capacitance",
        MetricKey.SelfResonantHz => "Unloaded res. freq.",
        MetricKey.SelfResonantPeakDb => "Unloaded gain peak",
        MetricKey.QUnloaded => "Unloaded Q factor",
        MetricKey.LoadedResonantHz => "Loaded res. freq.",
        MetricKey.LoadedResonantPeakDb => "Loaded gain peak",
        MetricKey.QLoaded => "Loaded Q factor",
        _ => Metric.Def(metric).Label,
    };

    /// Small allowance so a value exactly on the limit passes despite floating-point noise.
    const double Epsilon = 1e-9;

    /// The captures to compare: like for like (both bench, else both in-guitar), otherwise the primary captures.
    public static (Capture Reference, Capture Unit) Captures(PickupView reference, PickupView unit)
    {
        if (reference.Bench is { } rb && unit.Bench is { } ub) return (rb, ub);
        if (reference.InGuitar is { } rg && unit.InGuitar is { } ug) return (rg, ug);
        return (reference.Primary, unit.Primary);
    }

    public static QcStatus Status(double? reference, double? measured, QcTolerance? tolerance)
    {
        if (tolerance is null) return QcStatus.Info;
        if (reference is not { } r || measured is not { } m || !double.IsFinite(r) || !double.IsFinite(m)) return QcStatus.Missing;
        var d = m - r;
        if (tolerance.Kind == QcToleranceKind.Absolute) return Math.Abs(d) <= tolerance.Value + Epsilon ? QcStatus.Pass : QcStatus.Fail;
        if (r == 0) return d == 0 ? QcStatus.Pass : QcStatus.Fail;
        return Math.Abs(d / r * 100) <= tolerance.Value + Epsilon ? QcStatus.Pass : QcStatus.Fail;
    }

    /// Compares two captures. Rows follow RowOrder, leaving out unloaded-only metrics when either capture is in-guitar.
    public static QcResult Compare(Capture reference, Capture unit, IReadOnlyList<QcTolerance> tolerances)
    {
        var r = Compare(reference.Metrics, unit.Metrics, tolerances, reference.InGuitar || unit.InGuitar);
        return r with { ReferenceCaptureId = reference.Id, UnitCaptureId = unit.Id, MixedSetups = reference.InGuitar != unit.InGuitar };
    }

    /// Compares two sets of measurements (a batch keeps a copy of its master's, not the capture).
    internal static QcResult Compare(Metrics reference, Metrics unit, IReadOnlyList<QcTolerance> tolerances, bool inGuitar = false)
    {
        var rows = RowOrder.Select(Metric.Def).Where(d => !(inGuitar && d.UnloadedOnly)).Select(def =>
        {
            var r = reference[def.Key];
            var m = unit[def.Key];
            var t = tolerances.FirstOrDefault(x => x.Metric == def.Key);
            double? d = r is { } rv && m is { } mv && double.IsFinite(rv) && double.IsFinite(mv) ? mv - rv : null;
            double? pct = d is { } dv && r is { } rr && rr != 0 ? dv / Math.Abs(rr) * 100 : null;
            return new QcRow(def.Key, r, m, d, pct, t, Status(r, m, t));
        }).ToList();
        var verdict = rows.Any(x => x.Status == QcStatus.Fail) ? QcVerdict.Fail
            : rows.Any(x => x.Status == QcStatus.Missing) ? QcVerdict.Incomplete : QcVerdict.Pass;
        return new QcResult("", "", false, rows, verdict);
    }

    public static QcResult Compare(PickupView reference, PickupView unit, IReadOnlyList<QcTolerance> tolerances)
    {
        var (r, u) = Captures(reference, unit);
        return Compare(r, u, tolerances);
    }

    // Text (pinned by qc.json, shared by the app pages and the PDF)

    /// Unit and display factor of an absolute tolerance: the metric's own (resistance in kΩ); "abs" when it has none.
    public static (double Scale, string Unit) AbsoluteUnit(MetricKey metric)
    {
        var d = Metric.Def(metric);
        return (d.Scale, d.Unit.Length == 0 ? "abs" : d.Unit);
    }

    /// "±5 %", "±0.5 kΩ", "±1 dB"; up to 3 decimals, trailing zeros dropped.
    public static string ToleranceText(QcTolerance t)
    {
        if (t.Kind == QcToleranceKind.Percent) return "±" + Trimmed(t.Value) + " %";
        var (scale, unit) = AbsoluteUnit(t.Metric);
        return "±" + Trimmed(t.Value * scale) + (unit == "abs" ? "" : " " + unit);
    }

    /// Signed deviation in the metric's format, with the percentage of the reference: "+0.12 H  (+3.1 %)".
    public static string DeviationText(QcRow row)
    {
        if (row.Deviation is not { } d) return "—";
        var sign = d > 0 ? "+" : d < 0 ? "−" : "±";
        var amount = sign + Metric.Def(row.Metric).Format(Math.Abs(d)).Replace("+", "");
        if (row.DeviationPercent is not { } p) return amount;
        return $"{amount}  ({(p > 0 ? "+" : p < 0 ? "−" : "")}{Fmt.Fixed(Math.Abs(p), 1)} %)";
    }

    static string Trimmed(double v)
    {
        var s = Fmt.Fixed(v, 3).TrimEnd('0').TrimEnd('.');
        return s == "-0" ? "0" : s;
    }
}
