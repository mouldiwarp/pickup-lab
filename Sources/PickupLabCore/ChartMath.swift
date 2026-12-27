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
    /// First axis straight up.
    public static let topStart = -Double.pi / 2
    /// First axis to the right, as on the Tonefinder's Tone DNA screen. Every Tone DNA radar uses this.
    public static let tonefinderStart = 0.0

    /// Direction of axis `index` of `count`, in radians, clockwise from `start`.
    public static func angle(_ index: Int, count: Int, start: Double = topStart) -> Double {
        start + Double(index) * 2 * .pi / Double(max(count, 1))
    }

    /// The centre of an axis name, measured from the radar's centre, so the whole name clears the outer ring.
    public static func labelCentre(_ index: Int, count: Int, radius: Double, halfWidth: Double, halfHeight: Double,
                                   gap: Double, start: Double) -> (x: Double, y: Double) {
        let a = angle(index, count: count, start: start)
        return (cos(a) * (radius + halfWidth + gap), sin(a) * (radius + halfHeight + gap))
    }

    /// The largest radar whose axis names (`halfWidths`, one per axis) fit in `width` × `height`: its centre and radius.
    /// The names differ in length, so the centre can be off the middle sideways.
    public static func fit(width: Double, height: Double, halfWidths: [Double], halfHeight: Double, gap: Double,
                           start: Double) -> (x: Double, y: Double, radius: Double) {
        var left = 0.0, right = 0.0, leftReach = 0.0, rightReach = 0.0, r = Double.infinity
        for (i, half) in halfWidths.enumerated() {
            let a = angle(i, count: halfWidths.count, start: start)
            let c = cos(a), s = abs(sin(a))
            let extra = abs(c) * (half + gap) + half
            if c < 0 { left = max(left, extra); leftReach = max(leftReach, -c) } else { right = max(right, extra); rightReach = max(rightReach, c) }
            if s > 0.01 { r = min(r, (height / 2 - s * (halfHeight + gap) - halfHeight - 1) / s) }
        }
        let reach = leftReach + rightReach
        if reach > 0 { r = min(r, (width - left - right) / reach) }
        r = max(4, r.isFinite ? r : 4)
        return ((width - left - right - r * reach) / 2 + left + r * leftReach, height / 2, r)
    }

    /// The value (0–100, whole numbers) a pointer at (`dx`, `dy`) sets on axis `index`: how far along that axis it
    /// lies, as a share of the radius. Pointers beyond the end or behind the centre are clamped.
    public static func value(dx: Double, dy: Double, axis index: Int, count: Int, radius: Double,
                             start: Double = topStart) -> Double {
        guard radius > 0, dx.isFinite, dy.isFinite else { return 0 }
        let a = angle(index, count: count, start: start)
        let along = (dx * cos(a) + dy * sin(a)) / radius * 100
        return min(max(along, 0), 100).rounded()
    }

    /// Where the handle for axis `index` sits when it has `value` (0–100).
    public static func handle(value: Double, axis index: Int, count: Int, radius: Double,
                              start: Double = topStart) -> (x: Double, y: Double) {
        let a = angle(index, count: count, start: start)
        let v = min(max(value, 0), 100) / 100 * radius
        return (cos(a) * v, sin(a) * v)
    }

    /// The axis whose handle is nearest the pointer, if one is within `reach` points. The first wins a tie.
    public static func nearestHandle(dx: Double, dy: Double, values: [Double], radius: Double, reach: Double,
                                     start: Double = topStart) -> Int? {
        var best: Int?, bestDist = Double.infinity
        for (i, v) in values.enumerated() {
            let h = handle(value: v, axis: i, count: values.count, radius: radius, start: start)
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

/// Where the Tone Map puts its point names (UAT IN-04). Each name goes above its point if there's room, else below,
/// right or left. A name never covers another point or another name and stays inside the plot. Names that can't be
/// placed are left out; the point's name still shows on hover. Screen units, origin top left, y down. The Windows
/// port is `PointLabels` in ChartMath.cs; both are pinned by `shared/golden/chart.json`.
public enum PointLabels {
    /// A point to label: its centre, the radius of its marker and the size of its name.
    public struct Item: Sendable, Equatable {
        public var id: String, x: Double, y: Double, radius: Double, width: Double, height: Double
        public init(id: String, x: Double, y: Double, radius: Double, width: Double, height: Double) {
            self.id = id; self.x = x; self.y = y; self.radius = radius; self.width = width; self.height = height
        }
    }

    public enum Side: String, Sendable, CaseIterable { case above, below, right, left }

    /// A placed name: the centre of its text.
    public struct Placed: Sendable, Equatable {
        public var id: String, side: Side, x: Double, y: Double
    }

    /// Space between a marker and its name.
    public static let gap = 3.0

    /// Places names in order, with `first` (the hovered point) placed before the rest. `first` always gets a name,
    /// above its point if nothing fits. `bounds` is the plot area: (left, top, right, bottom).
    public static func place(_ items: [Item], bounds: (left: Double, top: Double, right: Double, bottom: Double),
                             first: String? = nil) -> [Placed] {
        typealias Box = (l: Double, t: Double, r: Double, b: Double)
        func overlaps(_ a: Box, _ b: Box) -> Bool { a.l < b.r && b.l < a.r && a.t < b.b && b.t < a.b }
        let markers: [(id: String, box: Box)] = items.map {
            let s = $0.radius + 1
            return ($0.id, (l: $0.x - s, t: $0.y - s, r: $0.x + s, b: $0.y + s))
        }
        let ordered = items.filter { $0.id == first } + items.filter { $0.id != first }
        var placed: [Box] = [], out: [Placed] = []
        for p in ordered {
            var chosen: (Side, Double, Double)?
            for side in Side.allCases {
                let (cx, cy) = centre(p, side)
                let box: Box = (l: cx - p.width / 2, t: cy - p.height / 2, r: cx + p.width / 2, b: cy + p.height / 2)
                guard box.l >= bounds.left, box.r <= bounds.right, box.t >= bounds.top, box.b <= bounds.bottom else { continue }
                if placed.contains(where: { overlaps($0, box) }) { continue }
                if markers.contains(where: { $0.id != p.id && overlaps($0.box, box) }) { continue }
                chosen = (side, cx, cy)
                break
            }
            if chosen == nil, p.id == first {
                let (cx, cy) = centre(p, .above)
                chosen = (.above, cx, cy)
            }
            guard let (side, cx, cy) = chosen else { continue }
            placed.append((l: cx - p.width / 2, t: cy - p.height / 2, r: cx + p.width / 2, b: cy + p.height / 2))
            out.append(Placed(id: p.id, side: side, x: cx, y: cy))
        }
        return out
    }

    static func centre(_ p: Item, _ side: Side) -> (Double, Double) {
        switch side {
        case .above: (p.x, p.y - p.radius - gap - p.height / 2)
        case .below: (p.x, p.y + p.radius + gap + p.height / 2)
        case .right: (p.x + p.radius + gap + p.width / 2, p.y)
        case .left: (p.x - p.radius - gap - p.width / 2, p.y)
        }
    }
}
