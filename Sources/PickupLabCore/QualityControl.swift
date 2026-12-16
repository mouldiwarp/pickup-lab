import Foundation

// MARK: - Quality control
//
// Compares a pickup ("unit") with a reference pickup, metric by metric, against tolerances.
// Scaffolding: the tolerance defaults and the rules below are placeholders until they are matched to the
// Tonefinder's own Quality Control screen. Pinned for both apps by shared/golden/qc.json.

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
    /// Placeholder tolerances until they are matched to the Tonefinder's defaults. Metrics left out are shown for information.
    public static let defaultTolerances: [QcTolerance] = [
        QcTolerance(metric: .resistance20C, kind: .percent, value: 5),
        QcTolerance(metric: .inductanceH, kind: .percent, value: 5),
        QcTolerance(metric: .capacitancePf, kind: .percent, value: 10),
        QcTolerance(metric: .selfResonantHz, kind: .percent, value: 5),
        QcTolerance(metric: .selfResonantPeakDb, kind: .absolute, value: 1),
        QcTolerance(metric: .loadedResonantHz, kind: .percent, value: 5),
        QcTolerance(metric: .loadedResonantPeakDb, kind: .absolute, value: 1),
        QcTolerance(metric: .qUnloaded, kind: .percent, value: 10),
        QcTolerance(metric: .qLoaded, kind: .percent, value: 10),
        QcTolerance(metric: .seriesQ, kind: .percent, value: 10),
        QcTolerance(metric: .gauss, kind: .percent, value: 10),
    ]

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

    /// Compares two captures. Rows follow `Metric.all`, leaving out unloaded-only metrics when either capture is in-guitar.
    public static func compare(reference: Capture, unit: Capture, tolerances: [QcTolerance]) -> QcResult {
        let inGuitar = reference.inGuitar || unit.inGuitar
        let rows = Metric.all.filter { !(inGuitar && $0.unloadedOnly) }.map { def -> QcRow in
            let r = reference.metrics[def.key], m = unit.metrics[def.key]
            let t = tolerances.first { $0.metric == def.key }
            let d: Double? = if let r, let m, r.isFinite, m.isFinite { m - r } else { nil }
            let pct: Double? = if let d, let r, r != 0 { d / r * 100 } else { nil }
            return QcRow(metric: def.key, reference: r, measured: m, deviation: d, deviationPercent: pct,
                         tolerance: t, status: status(reference: r, measured: m, tolerance: t))
        }
        let verdict: QcVerdict = rows.contains { $0.status == .fail } ? .fail
            : rows.contains { $0.status == .missing } ? .incomplete : .pass
        return QcResult(referenceCaptureId: reference.id, unitCaptureId: unit.id,
                        mixedSetups: reference.inGuitar != unit.inGuitar, rows: rows, verdict: verdict)
    }

    public static func compare(reference: PickupView, unit: PickupView, tolerances: [QcTolerance]) -> QcResult {
        let c = captures(reference: reference, unit: unit)
        return compare(reference: c.reference, unit: c.unit, tolerances: tolerances)
    }
}
