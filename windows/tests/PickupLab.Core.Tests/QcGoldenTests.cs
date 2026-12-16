using System.Text.Json.Nodes;
using Xunit;
using static PickupLab.Core.Tests.TestLibrary;

namespace PickupLab.Core.Tests;

/// shared/golden/qc.json (GoldenTests.swift `qc()`): Quality Control comparisons, tolerance checks and defaults.
public class QcGoldenTests
{
    static readonly JsonObject G = Shared.GoldenNode("qc.json").AsObject();

    static JsonObject Tol(QcTolerance t) => new() { ["metric"] = t.Metric.Id(), ["kind"] = t.Kind.Id(), ["value"] = t.Value };

    static QcTolerance? ParseTol(JsonNode? n) => n is null ? null
        : new QcTolerance(MetricKeys.FromId(n["metric"]!.GetValue<string>())!.Value,
                          n["kind"]!.GetValue<string>() == "percent" ? QcToleranceKind.Percent : QcToleranceKind.Absolute,
                          n["value"]!.GetValue<double>());

    [Fact]
    public void Defaults() =>
        Shared.AssertJsonEqual(G["defaults"], new JsonArray(QualityControl.DefaultTolerances.Select(t => (JsonNode)Tol(t)).ToArray()));

    [Fact]
    public void Pairs()
    {
        var lib = Build().Library;
        var tight = G["tight"]!.AsArray().Select(n => ParseTol(n)!).ToList();
        var views = lib.Views.OrderBy(v => v.Id, StringComparer.Ordinal).ToList();
        var pairs = new JsonArray();
        foreach (var r in views)
        foreach (var u in views)
        foreach (var (name, set) in new[] { ("default", QualityControl.DefaultTolerances), ("tight", (IReadOnlyList<QcTolerance>)tight) })
        {
            var q = QualityControl.Compare(r, u, set);
            pairs.Add(new JsonObject
            {
                ["reference"] = r.Id, ["unit"] = u.Id, ["tolerances"] = name,
                ["referenceCapture"] = q.ReferenceCaptureId, ["unitCapture"] = q.UnitCaptureId,
                ["mixedSetups"] = q.MixedSetups, ["verdict"] = q.Verdict.Id(),
                ["rows"] = new JsonArray(q.Rows.Select(row => (JsonNode)new JsonObject
                {
                    ["metric"] = row.Metric.Id(), ["label"] = QualityControl.Label(row.Metric), ["reference"] = J(row.Reference), ["measured"] = J(row.Measured),
                    ["deviation"] = J(row.Deviation), ["deviationPercent"] = J(row.DeviationPercent), ["status"] = row.Status.Id(), ["deviationText"] = QualityControl.DeviationText(row),
                    ["toleranceText"] = row.Tolerance is { } tt ? QualityControl.ToleranceText(tt) : "",
                }).ToArray()),
            });
        }
        Shared.AssertJsonEqual(G["pairs"], pairs);
    }

    [Fact]
    public void Status()
    {
        foreach (var z in G["status"]!.AsArray())
        {
            double? r = z!["reference"]?.GetValue<double>(), m = z["measured"]?.GetValue<double>();
            Assert.Equal(z["status"]!.GetValue<string>(), QualityControl.Status(r, m, ParseTol(z["tolerance"])).Id());
        }
    }
}
