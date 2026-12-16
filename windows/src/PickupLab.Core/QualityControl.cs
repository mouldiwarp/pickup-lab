using System.Text.Json.Serialization;

namespace PickupLab.Core;

// Quality control (QualityControl.swift): compares a pickup ("unit") with a reference pickup, metric by metric,
// against tolerances. Scaffolding: the defaults and rules are placeholders until they are matched to the
// Tonefinder's own Quality Control screen. Pinned for both apps by shared/golden/qc.json.

/// How a tolerance is measured: a percentage of the reference value, or an absolute amount in the metric's own unit.
[JsonConverter(typeof(JsonStringEnumConverter<QcToleranceKind>))]
public enum QcToleranceKind
{
    [JsonStringEnumMemberName("percent")] Percent,
    [JsonStringEnumMemberName("absolute")] Absolute,
}

/// ± tolerance for one metric. Value is in percent, or in the metric's stored unit (ohms, H, pF, Hz, dB…).
public sealed record QcTolerance(MetricKey Metric, QcToleranceKind Kind, double Value);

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
                           QcTolerance? Tolerance, QcStatus Status);

public sealed record QcResult(string ReferenceCaptureId, string UnitCaptureId, bool MixedSetups, IReadOnlyList<QcRow> Rows,
                              QcVerdict Verdict)
{
    public int Passed => Rows.Count(r => r.Status == QcStatus.Pass);
    public int Failed => Rows.Count(r => r.Status == QcStatus.Fail);
    public int Checked => Rows.Count(r => r.Tolerance is not null);
}

public static class QualityControl
{
    /// Placeholder tolerances until they are matched to the Tonefinder's defaults. Metrics left out are shown for information.
    public static readonly IReadOnlyList<QcTolerance> DefaultTolerances =
    [
        new(MetricKey.Resistance20C, QcToleranceKind.Percent, 5),
        new(MetricKey.InductanceH, QcToleranceKind.Percent, 5),
        new(MetricKey.CapacitancePf, QcToleranceKind.Percent, 10),
        new(MetricKey.SelfResonantHz, QcToleranceKind.Percent, 5),
        new(MetricKey.SelfResonantPeakDb, QcToleranceKind.Absolute, 1),
        new(MetricKey.LoadedResonantHz, QcToleranceKind.Percent, 5),
        new(MetricKey.LoadedResonantPeakDb, QcToleranceKind.Absolute, 1),
        new(MetricKey.QUnloaded, QcToleranceKind.Percent, 10),
        new(MetricKey.QLoaded, QcToleranceKind.Percent, 10),
        new(MetricKey.SeriesQ, QcToleranceKind.Percent, 10),
        new(MetricKey.Gauss, QcToleranceKind.Percent, 10),
    ];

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

    /// Compares two captures. Rows follow Metric.All, leaving out unloaded-only metrics when either capture is in-guitar.
    public static QcResult Compare(Capture reference, Capture unit, IReadOnlyList<QcTolerance> tolerances)
    {
        var inGuitar = reference.InGuitar || unit.InGuitar;
        var rows = Metric.All.Where(d => !(inGuitar && d.UnloadedOnly)).Select(def =>
        {
            var r = reference.Metrics[def.Key];
            var m = unit.Metrics[def.Key];
            var t = tolerances.FirstOrDefault(x => x.Metric == def.Key);
            double? d = r is { } rv && m is { } mv && double.IsFinite(rv) && double.IsFinite(mv) ? mv - rv : null;
            double? pct = d is { } dv && r is { } rr && rr != 0 ? dv / rr * 100 : null;
            return new QcRow(def.Key, r, m, d, pct, t, Status(r, m, t));
        }).ToList();
        var verdict = rows.Any(x => x.Status == QcStatus.Fail) ? QcVerdict.Fail
            : rows.Any(x => x.Status == QcStatus.Missing) ? QcVerdict.Incomplete : QcVerdict.Pass;
        return new QcResult(reference.Id, unit.Id, reference.InGuitar != unit.InGuitar, rows, verdict);
    }

    public static QcResult Compare(PickupView reference, PickupView unit, IReadOnlyList<QcTolerance> tolerances)
    {
        var (r, u) = Captures(reference, unit);
        return Compare(r, u, tolerances);
    }
}
