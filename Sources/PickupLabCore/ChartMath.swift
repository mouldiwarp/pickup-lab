import Foundation

/// Zoom, pan, peak and level-range rules for the response charts. Pure functions so both apps behave the same
/// (pinned by `shared/golden/chart.json`; the Windows port is `ChartMath.cs`).
public enum ChartMath {
    /// The narrowest zoom: the right edge is at least this many times the left (about a third of an octave).
    public static let minZoomRatio = 1.25

    /// Zooms `range` (Hz, log axis) by `factor` (above 1 zooms in) keeping the frequency at `fraction`
    /// (0 = left edge, 1 = right edge) under the pointer. Stays inside `limits`; nil means "whole range".
    public static func zoom(_ range: ClosedRange<Double>, factor: Double, at fraction: Double,
                            limits: ClosedRange<Double>) -> ClosedRange<Double>? {
        guard factor > 0, factor.isFinite, range.lowerBound > 0, limits.lowerBound > 0 else { return range }
        let lo = log10(range.lowerBound), hi = log10(range.upperBound)
        let fullLo = log10(limits.lowerBound), fullHi = log10(limits.upperBound)
        let t = min(max(fraction, 0), 1)
        let anchor = lo + (hi - lo) * t
        var span = (hi - lo) / factor
        span = min(max(span, log10(minZoomRatio)), fullHi - fullLo)
        if span >= fullHi - fullLo - 1e-9 { return nil }
        var newLo = anchor - span * t
        newLo = min(max(newLo, fullLo), fullHi - span)
        return pow(10, newLo)...pow(10, newLo + span)
    }

    /// The range picked by dragging across the plot from `from` to `to` (fractions of the width, 0 = left edge,
    /// either order) while `range` is shown. Widened about its middle to at least `minZoomRatio` and kept inside
    /// `limits`; nil means "whole range".
    public static func select(_ range: ClosedRange<Double>, from: Double, to: Double,
                              limits: ClosedRange<Double>) -> ClosedRange<Double>? {
        guard range.lowerBound > 0, limits.lowerBound > 0 else { return range }
        let lo = log10(range.lowerBound), hi = log10(range.upperBound)
        let fullLo = log10(limits.lowerBound), fullHi = log10(limits.upperBound)
        let a = min(max(min(from, to), 0), 1), b = min(max(max(from, to), 0), 1)
        var newLo = lo + (hi - lo) * a, newHi = lo + (hi - lo) * b
        let minSpan = log10(minZoomRatio)
        if newHi - newLo < minSpan {
            let mid = (newLo + newHi) / 2
            newLo = mid - minSpan / 2; newHi = mid + minSpan / 2
        }
        if newHi - newLo >= fullHi - fullLo - 1e-9 { return nil }
        let span = newHi - newLo
        newLo = min(max(newLo, fullLo), fullHi - span)
        return pow(10, newLo)...pow(10, newLo + span)
    }

    /// Moves `range` along by `fraction` of its own width (positive = towards higher frequencies), inside `limits`.
    public static func pan(_ range: ClosedRange<Double>, by fraction: Double, limits: ClosedRange<Double>) -> ClosedRange<Double> {
        guard range.lowerBound > 0, limits.lowerBound > 0 else { return range }
        let lo = log10(range.lowerBound), hi = log10(range.upperBound)
        let span = hi - lo
        let fullLo = log10(limits.lowerBound), fullHi = log10(limits.upperBound)
        let newLo = min(max(lo + span * fraction, fullLo), fullHi - span)
        return pow(10, newLo)...pow(10, newLo + span)
    }

    /// The highest point of a curve between `lo` and `hi` Hz. Nil when the highest point is the first or last
    /// point in view: the curve is still rising or falling there, so it isn't a peak.
    public static func peak(_ points: [(f: Double, db: Double?)], lo: Double, hi: Double) -> (f: Double, db: Double)? {
        let inView = points.compactMap { p -> (f: Double, db: Double)? in
            guard p.f >= lo, p.f <= hi, let db = p.db, db.isFinite else { return nil }
            return (p.f, db)
        }
        guard inView.count >= 3, let i = inView.indices.max(by: { inView[$0].db < inView[$1].db }),
              i > 0, i < inView.count - 1 else { return nil }
        return inView[i]
    }

    /// Level range for a zoomed view: the visible curves plus 10% headroom (at least 1 dB) above and below,
    /// rounded out to whole 3 dB steps.
    public static func fittedRange(_ values: [Double]) -> ClosedRange<Double>? {
        let v = values.filter(\.isFinite)
        guard let lo = v.min(), let hi = v.max() else { return nil }
        let pad = max((hi - lo) * 0.1, 1)
        let bottom = ((lo - pad) / 3).rounded(.down) * 3
        let top = ((hi + pad) / 3).rounded(.up) * 3
        return bottom...max(top, bottom + 3)
    }

    /// The share of the plot's width a peak label takes (labels are about `label` wide, the axes about 60), so
    /// peaks closer than that stack their labels. Times the decades in view, it's the stacking distance.
    public static func labelSpan(width: Double, label: Double = 100) -> Double {
        min(0.5, label / max(width - 60, 1))
    }
}
