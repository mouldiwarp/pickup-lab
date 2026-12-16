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

    /// dB between ticks on a fixed (not zoomed) range, counted from its bottom. Ranges starting on a whole 5 dB that
    /// isn't a 6 dB step (the standard −15 to +25 dB) count in 5s, so 0 dB gets a tick; others in 6s.
    /// Steps double for ranges over 50 dB. Pinned by shared/golden/chart.json.
    public static func fixedTickStep(_ range: ClosedRange<Double>) -> Double {
        let lo = range.lowerBound
        let fives = lo.truncatingRemainder(dividingBy: 5) == 0 && lo.truncatingRemainder(dividingBy: 6) != 0
        let step: Double = fives ? 5 : 6
        return range.upperBound - lo > 50 ? step * 2 : step
    }

    /// The share of the plot's width a peak label takes (labels are about `label` wide, the axes about 60), so
    /// peaks closer than that stack their labels. Times the decades in view, it's the stacking distance.
    public static func labelSpan(width: Double, label: Double = 100) -> Double {
        min(0.5, label / max(width - 60, 1))
    }
}

/// Geometry for dragging the Tone DNA radar on Sound Target. Pinned by shared/golden/radar.json.
///
/// Positions are offsets from the radar's centre in points, x to the right and y downwards. The first axis points
/// straight up and the rest follow clockwise, as the radar draws them.
public enum RadarMath {
    /// Direction of axis `index` of `count`, in radians.
    public static func angle(_ index: Int, count: Int) -> Double {
        -Double.pi / 2 + Double(index) * 2 * .pi / Double(max(count, 1))
    }

    /// The value (0–100, whole numbers) a pointer at (`dx`, `dy`) sets on axis `index`: how far along that axis it
    /// lies, as a share of the radius. Pointers beyond the end or behind the centre are clamped.
    public static func value(dx: Double, dy: Double, axis index: Int, count: Int, radius: Double) -> Double {
        guard radius > 0, dx.isFinite, dy.isFinite else { return 0 }
        let a = angle(index, count: count)
        let along = (dx * cos(a) + dy * sin(a)) / radius * 100
        return min(max(along, 0), 100).rounded()
    }

    /// Where the handle for axis `index` sits when it has `value` (0–100).
    public static func handle(value: Double, axis index: Int, count: Int, radius: Double) -> (x: Double, y: Double) {
        let a = angle(index, count: count)
        let v = min(max(value, 0), 100) / 100 * radius
        return (cos(a) * v, sin(a) * v)
    }

    /// The axis whose handle is nearest the pointer, if one is within `reach` points. The first wins a tie.
    public static func nearestHandle(dx: Double, dy: Double, values: [Double], radius: Double, reach: Double) -> Int? {
        var best: Int?, bestDist = Double.infinity
        for (i, v) in values.enumerated() {
            let h = handle(value: v, axis: i, count: values.count, radius: radius)
            let d = hypot(dx - h.x, dy - h.y)
            if d < bestDist { best = i; bestDist = d }
        }
        return bestDist <= reach ? best : nil
    }
}

/// How a similarity score ring is drawn (Find Similar). Gold only: gold and teal are the pickups' own colours, so
/// weaker matches fade rather than change colour.
public enum ScoreRingStyle {
    /// Arc opacity: 1 for 75 and above, 0.75 from 50, 0.5 below.
    public static func opacity(_ score: Int) -> Double { score >= 75 ? 1 : score >= 50 ? 0.75 : 0.5 }

    /// What screen readers say for a ring.
    public static func spoken(_ score: Int) -> String { "\(score) percent match" }
}
