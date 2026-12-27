import Foundation

// MARK: - Quality control
//
// Compares a pickup ("unit") with a reference pickup, metric by metric, against tolerances.
// Follows the Tonefinder's own Quality Control (user manual rev 4, sections 19 and 25): the same nine parameters,
// in the same order and with the same names, each checked against a ± percentage of the reference.
// Pickup Lab adds a deviation column, fixed-amount tolerances, the other measurements (unchecked unless given a
// tolerance) and an "incomplete" result when a checked value is missing. Pinned for both apps by shared/golden/qc.json.

/// How a tolerance is measured: a percentage of the reference value, or an absolute amount in the metric's own unit.
public enum QcToleranceKind: String, Codable, Sendable, CaseIterable {
    case percent, absolute
}

/// ± tolerance for one metric. `value` is in percent, or in the metric's stored unit (ohms, H, pF, Hz, dB…).
public struct QcTolerance: Codable, Sendable, Hashable, Identifiable {
    public var metric: MetricKey
    public var kind: QcToleranceKind
    public var value: Double
    public var id: MetricKey { metric }
    public init(metric: MetricKey, kind: QcToleranceKind, value: Double) {
        self.metric = metric; self.kind = kind; self.value = value
    }
}

public enum QcStatus: String, Codable, Sendable {
    /// Within tolerance.
    case pass
    /// Outside tolerance.
    case fail
    /// A tolerance is set but the reference or the unit has no value.
    case missing
    /// No tolerance set: the deviation is shown for information only.
    case info
}

public enum QcVerdict: String, Codable, Sendable {
    /// Every metric with a tolerance is within it.
    case pass
    /// At least one metric is outside its tolerance.
    case fail
    /// Nothing failed, but at least one metric with a tolerance couldn't be checked.
    case incomplete
}

public struct QcRow: Sendable, Identifiable {
    public var metric: MetricKey
    public var reference: Double?
    public var measured: Double?
    /// measured − reference, in the metric's stored unit.
    public var deviation: Double?
    /// Deviation as a percentage of the reference (nil when the reference is 0 or missing).
    public var deviationPercent: Double?
    public var tolerance: QcTolerance?
    public var status: QcStatus
    public var id: MetricKey { metric }
}

public struct QcResult: Sendable {
    public var referenceCaptureId: String
    public var unitCaptureId: String
    /// One is a bench capture and the other in-guitar, so the numbers aren't like for like.
    public var mixedSetups: Bool
    public var rows: [QcRow]
    public var verdict: QcVerdict
    public var passed: Int { rows.filter { $0.status == .pass }.count }
    public var failed: Int { rows.filter { $0.status == .fail }.count }
    public var checked: Int { rows.filter { $0.tolerance != nil }.count }
}

public enum QualityControl {
    /// The nine parameters the Tonefinder checks, in the order of its Quality Control screen.
    public static let deviceParameters: [MetricKey] = [
        .resistance20C, .inductanceH, .capacitancePf,
        .selfResonantHz, .selfResonantPeakDb, .qUnloaded,
        .loadedResonantHz, .loadedResonantPeakDb, .qLoaded,
    ]

    /// Row order: the device's nine first, then Pickup Lab's other measurements.
    public static let rowOrder: [MetricKey] = deviceParameters + Metric.all.map(\.key).filter { !deviceParameters.contains($0) }

    /// The Tonefinder's tolerances as shown in the manual's Quality Control screen (figure 56): all ± % of the reference.
    public static let defaultTolerances: [QcTolerance] = zip(deviceParameters, [5.0, 5, 10, 5, 10, 10, 5, 10, 10]).map {
        QcTolerance(metric: $0, kind: .percent, value: $1)
    }

    /// Row names as on the Tonefinder's Quality Control screen; Pickup Lab's own label for the other measurements.
    public static func label(_ metric: MetricKey) -> String {
        switch metric {
        case .resistance20C: "Resistance"
        case .inductanceH: "Inductance"
        case .capacitancePf: "Capacitance"
        case .selfResonantHz: "Unloaded res. freq."
        case .selfResonantPeakDb: "Unloaded gain peak"
        case .qUnloaded: "Unloaded Q factor"
        case .loadedResonantHz: "Loaded res. freq."
        case .loadedResonantPeakDb: "Loaded gain peak"
        case .qLoaded: "Loaded Q factor"
        default: Metric.def(metric).label
        }
    }

    /// Small allowance so a value exactly on the limit passes despite floating-point noise.
    static let epsilon = 1e-9

    /// The captures to compare: like for like (both bench, else both in-guitar), otherwise the primary captures.
    public static func captures(reference: PickupView, unit: PickupView) -> (reference: Capture, unit: Capture) {
        if let r = reference.bench, let u = unit.bench { return (r, u) }
        if let r = reference.inGuitar, let u = unit.inGuitar { return (r, u) }
        return (reference.primary, unit.primary)
    }

    public static func status(reference: Double?, measured: Double?, tolerance: QcTolerance?) -> QcStatus {
        guard let t = tolerance else { return .info }
        guard let r = reference, let m = measured, r.isFinite, m.isFinite else { return .missing }
        let d = m - r
        switch t.kind {
        case .absolute:
            return abs(d) <= t.value + epsilon ? .pass : .fail
        case .percent:
            guard r != 0 else { return d == 0 ? .pass : .fail }
            return abs(d / r * 100) <= t.value + epsilon ? .pass : .fail
        }
    }

    /// Compares two captures. Rows follow `rowOrder`, leaving out unloaded-only metrics when either capture is in-guitar.
    public static func compare(reference: Capture, unit: Capture, tolerances: [QcTolerance]) -> QcResult {
        var r = compare(reference: reference.metrics, unit: unit.metrics, tolerances: tolerances,
                        inGuitar: reference.inGuitar || unit.inGuitar)
        r.referenceCaptureId = reference.id
        r.unitCaptureId = unit.id
        r.mixedSetups = reference.inGuitar != unit.inGuitar
        return r
    }

    /// Compares two sets of measurements (a batch keeps a copy of its master's, not the capture).
    static func compare(reference: Metrics, unit: Metrics, tolerances: [QcTolerance], inGuitar: Bool = false) -> QcResult {
        let rows = rowOrder.map(Metric.def).filter { !(inGuitar && $0.unloadedOnly) }.map { def -> QcRow in
            let r = reference[def.key], m = unit[def.key]
            let t = tolerances.first { $0.metric == def.key }
            let d: Double? = if let r, let m, r.isFinite, m.isFinite { m - r } else { nil }
            let pct: Double? = if let d, let r, r != 0 { d / abs(r) * 100 } else { nil }
            return QcRow(metric: def.key, reference: r, measured: m, deviation: d, deviationPercent: pct,
                         tolerance: t, status: status(reference: r, measured: m, tolerance: t))
        }
        let verdict: QcVerdict = rows.contains { $0.status == .fail } ? .fail
            : rows.contains { $0.status == .missing } ? .incomplete : .pass
        return QcResult(referenceCaptureId: "", unitCaptureId: "", mixedSetups: false, rows: rows, verdict: verdict)
    }

    public static func compare(reference: PickupView, unit: PickupView, tolerances: [QcTolerance]) -> QcResult {
        let c = captures(reference: reference, unit: unit)
        return compare(reference: c.reference, unit: c.unit, tolerances: tolerances)
    }

    // MARK: Text (pinned by qc.json, shared by the app pages and the PDF)

    /// Unit and display factor of an absolute tolerance: the metric's own (resistance in kΩ); "abs" when it has none.
    public static func absoluteUnit(_ metric: MetricKey) -> (scale: Double, unit: String) {
        let d = Metric.def(metric)
        return (d.scale, d.unit.isEmpty ? "abs" : d.unit)
    }

    /// "±5 %", "±0.5 kΩ", "±1 dB"; up to 3 decimals, trailing zeros dropped.
    public static func toleranceText(_ t: QcTolerance) -> String {
        if t.kind == .percent { return "±" + trimmed(t.value) + " %" }
        let (scale, unit) = absoluteUnit(t.metric)
        return "±" + trimmed(t.value * scale) + (unit == "abs" ? "" : " " + unit)
    }

    /// Signed deviation in the metric's format, with the percentage of the reference: "+0.12 H  (+3.1 %)".
    public static func deviationText(_ row: QcRow) -> String {
        guard let d = row.deviation else { return "—" }
        let sign = d > 0 ? "+" : d < 0 ? "−" : "±"
        let amount = sign + Metric.def(row.metric).format(abs(d)).replacingOccurrences(of: "+", with: "")
        guard let p = row.deviationPercent else { return amount }
        return amount + String(format: "  (%@%.1f %%)", p > 0 ? "+" : p < 0 ? "−" : "", abs(p))
    }

    static func trimmed(_ v: Double) -> String {
        var s = String(format: "%.3f", v)
        while s.hasSuffix("0") { s.removeLast() }
        if s.hasSuffix(".") { s.removeLast() }
        return s == "-0" ? "0" : s
    }
}
