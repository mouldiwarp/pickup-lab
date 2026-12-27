import Charts
import PickupLabCore
import SwiftUI

/// One line on a Bode plot.
struct BodeSeries: Identifiable {
    var id: String
    var label: String
    var color: Color
    var dashed = false
    var points: [Curves.Point]
}

extension BodeSeries {
    /// Standard series for a pickup: bench unloaded (dashed), bench loaded, in-guitar (amber).
    static func forView(_ v: PickupView, color: Color, prefix: String = "", includeUnloaded: Bool = true) -> [BodeSeries] {
        var out: [BodeSeries] = []
        if let b = v.bench {
            if includeUnloaded && b.hasUnloaded {
                out.append(BodeSeries(id: prefix + b.id + "u", label: prefix + "Unloaded", color: color.opacity(0.7), dashed: true,
                                      points: Curves.points(b.data, .unloaded)))
            }
            if b.hasLoaded {
                out.append(BodeSeries(id: prefix + b.id + "l", label: prefix + "Loaded", color: color, points: Curves.points(b.data, .loaded)))
            }
        }
        if let g = v.inGuitar {
            out.append(BodeSeries(id: prefix + g.id + "g", label: prefix + "In guitar", color: prefix.isEmpty ? Theme.inGuitar : color,
                                  dashed: !prefix.isEmpty, points: Curves.points(g.data, .loaded)))
        }
        return out
    }
}

/// A labelled point on a Bode plot, e.g. a resonant peak.
struct PeakMarker: Identifiable {
    var id: String
    var f: Double
    var db: Double
    var color: Color
    var label: String? = nil
    /// Labels for an unloaded (dashed) curve get a dashed outline.
    var dashed = false
    /// Modelled peaks get a faint line down to the axis; a curve's own highest point doesn't need one.
    var rule = true
    var text: String { label ?? "\(Fmt.hz(f))  \(Fmt.db(db))" }
}

/// Zoom state for one chart.
@MainActor @Observable
final class ChartZoomState {
    /// Visible frequencies; nil = the whole range.
    var range: ClosedRange<Double>?
    /// The band being dragged out to zoom into, as fractions of the plot width (start, current).
    var selection: (from: Double, to: Double)?
    /// Pointer position across the plot (0 = left edge, 1 = right edge), while it's over the chart.
    @ObservationIgnored var pointer: Double?
    @ObservationIgnored var limits: ClosedRange<Double> = 20...Library.chartMaxHz
    /// Set while a Shift-drag moves a zoomed view along.
    @ObservationIgnored var dragStart: ClosedRange<Double>?
    @ObservationIgnored var pinchStart: ClosedRange<Double>?

    var visible: ClosedRange<Double> { range ?? limits }

    func zoom(by factor: Double, at fraction: Double, from base: ClosedRange<Double>? = nil) {
        range = ChartMath.zoom(base ?? visible, factor: factor, at: fraction, limits: limits)
    }

    /// Zooms to the dragged-out band. A band narrower than a few points is a click, not a selection.
    /// The plot area's width in points, for turning pointer movement into a share of the view.
    @ObservationIgnored var plotWidth: Double = 600
    /// Set while a middle-button drag moves a zoomed view along: where it started, and the view then.
    @ObservationIgnored var middleDrag: (x: Double, range: ClosedRange<Double>)?
    @ObservationIgnored private var monitor: Any?

    /// Watches for what SwiftUI's gestures don't report, while the chart is on screen: ⌘-scroll zooms around the
    /// pointer, a sideways scroll (two-finger swipe) moves a zoomed chart along, and so does a middle-button drag.
    /// Only over the chart; other scrolling passes through, so the page scrolls as usual.
    func startMonitoring() {
        guard monitor == nil else { return }
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.scrollWheel, .otherMouseDown, .otherMouseDragged, .otherMouseUp]) { [weak self] event in
            // Local monitors run on the main thread.
            nonisolated(unsafe) let e = event
            return MainActor.assumeIsolated { self?.handles(e) ?? false } ? nil : event
        }
    }

    func stopMonitoring() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        middleDrag = nil
    }

    /// True when the event was used here and shouldn't go on to the page.
    private func handles(_ e: NSEvent) -> Bool {
        switch e.type {
        case .scrollWheel:
            guard let at = pointer else { return false }
            // Wheel mice report lines, trackpads and Magic Mice points.
            let scale = e.hasPreciseScrollingDeltas ? 1.0 : 10.0
            let dx = Double(e.scrollingDeltaX) * scale, dy = Double(e.scrollingDeltaY) * scale
            if e.modifierFlags.contains(.command) {
                if dy != 0 { zoom(by: pow(1.01, dy), at: at) }
                return true
            }
            if range != nil, dx != 0, abs(dx) > abs(dy) {
                range = ChartMath.pan(visible, by: -dx / max(plotWidth, 1), limits: limits)
                return true
            }
            return false
        case .otherMouseDown:
            guard e.buttonNumber == 2, pointer != nil, range != nil else { return false }
            middleDrag = (Double(e.locationInWindow.x), visible)
            return true
        case .otherMouseDragged:
            guard let d = middleDrag else { return false }
            range = ChartMath.pan(d.range, by: -(Double(e.locationInWindow.x) - d.x) / max(plotWidth, 1), limits: limits)
            return true
        case .otherMouseUp:
            guard middleDrag != nil else { return false }
            middleDrag = nil
            return true
        default:
            return false
        }
    }

    func finishSelection(plotWidth: Double) {
        defer { selection = nil }
        guard let sel = selection, abs(sel.to - sel.from) * plotWidth >= 6 else { return }
        range = ChartMath.select(visible, from: sel.from, to: sel.to, limits: limits)
    }
}

/// Magnitude response on a log-frequency axis.
/// Interactive charts zoom into a band dragged across the plot (or a trackpad pinch around the pointer), move along
/// with a Shift-drag, and go back to the whole range on a double-click. Each curve's highest point in view is labelled unless `peaks` are given.
struct BodePlot: View {
    var series: [BodeSeries]
    var yLabel = "dB"
    var fMin: Double = 20
    var fMax: Double = Library.chartMaxHz
    var showLegend = true
    var compact = false
    var peaks: [PeakMarker] = []
    /// Fixed dB range. nil = scale to the data. While zoomed in, the range follows the visible curves instead.
    var yDomain: ClosedRange<Double>? = nil
    /// Label each curve's highest point (when `peaks` is empty).
    var curvePeaks = true
    /// Off for printed reports.
    var zoomable = true

    @State private var zoom = ChartZoomState()
    /// The chart's width, for spacing peak labels (a label is about 100 points wide).
    @State private var width: Double = 600

    private var interactive: Bool { zoomable && !compact }
    private var lo: Double { interactive ? max(zoom.visible.lowerBound, fMin) : fMin }
    private var hi: Double { interactive ? min(zoom.visible.upperBound, fMax) : fMax }
    private var zoomed: Bool { interactive && zoom.range != nil }

    /// Points to draw: those in view plus one either side, so lines run to the edges (the plot is clipped).
    private func visiblePoints(_ pts: [Curves.Point]) -> [Curves.Point] {
        guard let first = pts.firstIndex(where: { $0.f >= lo }) else { return [] }
        let last = pts.lastIndex(where: { $0.f <= hi }) ?? first
        return Array(pts[max(0, first - 1)...min(pts.count - 1, max(first, last) + 1)])
    }

    private var drawn: [(series: BodeSeries, points: [Curves.Point])] {
        series.map { ($0, visiblePoints($0.points)) }
    }

    /// The level range in use: fitted to what's in view while zoomed, else the fixed one (if any).
    private var domain: ClosedRange<Double>? {
        guard zoomed else { return yDomain }
        var values = series.flatMap { $0.points.filter { $0.f >= lo && $0.f <= hi }.map(\.db) }
        values += allPeaks.map(\.db)
        return ChartMath.fittedRange(values) ?? yDomain
    }

    /// Keeps lines inside a fixed range so very quiet settings run along the floor instead of off the chart.
    private func y(_ db: Double) -> Double {
        guard let d = domain, !zoomed else { return db }
        return min(max(db, d.lowerBound), d.upperBound)
    }

    private var allPeaks: [PeakMarker] {
        if !peaks.isEmpty || compact || !curvePeaks { return peaks }
        return series.compactMap { s in
            guard let p = ChartMath.peak(s.points.map { (f: $0.f, db: Optional($0.db)) }, lo: lo, hi: hi) else { return nil }
            return PeakMarker(id: "peak-" + s.id, f: p.f, db: p.db, color: s.color, dashed: s.dashed, rule: false)
        }
    }

    /// Stacks labels of peaks that sit close together so they don't overlap.
    private var peakLayout: [(marker: PeakMarker, level: Int)] {
        // Peaks closer than a label's width (in decades at this size) stack instead of overlapping.
        let near = ChartMath.labelSpan(width: width) * log10(hi / lo)
        var out: [(marker: PeakMarker, level: Int)] = []
        for m in allPeaks.filter({ $0.f >= lo && $0.f <= hi && $0.f.isFinite && $0.db.isFinite }).sorted(by: { $0.f < $1.f }) {
            let taken = out.filter { abs(log10($0.marker.f / m.f)) < near }.map(\.level)
            var level = 0
            while taken.contains(level) { level += 1 }
            out.append((m, level))
        }
        return out
    }

    private var yTicks: [Double]? {
        guard let d = domain else { return nil }
        let span = d.upperBound - d.lowerBound
        let step: Double = zoomed ? (span > 36 ? 6 : 3) : ChartMath.fixedTickStep(d)
        // Ticks on whole steps from the bottom; the top keeps its exact headroom.
        return Array(stride(from: d.lowerBound, through: d.upperBound, by: step))
    }

    private static let ticks: [Double] = [20, 30, 50, 100, 200, 300, 500, 1000, 2000, 3000, 5000, 10000, 20000]

    /// Frequency ticks for the visible range: the usual 1-2-5 steps, with 3s added when zoomed in close.
    private var xTicks: [Double] {
        if compact { return [100, 1000, 10000].filter { $0 >= lo && $0 <= hi } }
        let base = Self.ticks.filter { $0 >= lo && $0 <= hi && !(String(Int($0)).hasPrefix("3")) }
        if base.count >= 4 { return base }
        var fine: [Double] = []
        var decade = pow(10, floor(log10(lo)))
        while decade <= hi {
            for m in [1.0, 1.5, 2, 3, 4, 5, 6, 7, 8] where decade * m >= lo && decade * m <= hi { fine.append(decade * m) }
            decade *= 10
        }
        return fine
    }

    var body: some View {
        let chart = Chart {
            ForEach(drawn, id: \.series.id) { item in
                ForEach(item.points) { p in
                    LineMark(x: .value("Hz", p.f), y: .value(yLabel, y(p.db)), series: .value("Series", item.series.id))
                        .foregroundStyle(item.series.color)
                        .lineStyle(StrokeStyle(lineWidth: compact ? 1.2 : 1.8, dash: item.series.dashed ? [5, 3] : []))
                        .interpolationMethod(.monotone)
                }
            }
            ForEach(peakLayout, id: \.marker.id) { item in
                if item.marker.rule {
                    RuleMark(x: .value("Hz", item.marker.f))
                        .foregroundStyle(item.marker.color.opacity(0.35))
                        .lineStyle(StrokeStyle(lineWidth: 1, dash: [3, 3]))
                }
                PointMark(x: .value("Hz", item.marker.f), y: .value(yLabel, y(item.marker.db)))
                    .foregroundStyle(item.marker.color)
                    .symbolSize(compact ? 18 : (item.marker.rule ? 45 : 28))
                    .annotation(position: .top, spacing: 6 + CGFloat(item.level) * 20,
                                overflowResolution: .init(x: .fit(to: .chart), y: .fit(to: .chart))) {
                        if !compact {
                            Text(item.marker.text)
                                .font(.caption2.weight(.semibold).monospacedDigit())
                                .foregroundStyle(item.marker.color)
                                .padding(.horizontal, 5).padding(.vertical, 2)
                                .background(.background.opacity(0.85), in: RoundedRectangle(cornerRadius: 4))
                                .overlay(RoundedRectangle(cornerRadius: 4)
                                    .stroke(item.marker.color.opacity(0.6), style: StrokeStyle(lineWidth: 0.75, dash: item.marker.dashed ? [3, 2] : [])))
                        }
                    }
            }
        }
        .chartXScale(domain: lo...hi, type: .log)
        .chartXAxis {
            AxisMarks(values: xTicks) { v in
                AxisGridLine().foregroundStyle(.secondary.opacity(0.2))
                AxisValueLabel { if let d = v.as(Double.self) { Text(Fmt.hzTick(d)) } }
            }
        }
        .chartYAxis {
            if let ticks = yTicks {
                AxisMarks(position: .leading, values: ticks) { _ in
                    AxisGridLine().foregroundStyle(.secondary.opacity(0.2))
                    AxisValueLabel()
                }
            } else {
                AxisMarks(position: .leading) { _ in
                    AxisGridLine().foregroundStyle(.secondary.opacity(0.2))
                    AxisValueLabel()
                }
            }
        }
        .chartYAxisLabel(compact ? "" : yLabel, position: .leading)
        .chartXAxisLabel(compact ? "" : "Frequency", alignment: .center)
        .chartLegend(.hidden)
        .chartPlotStyle { $0.clipped() }
        .modifier(FixedYDomain(domain: domain))
        // Bottom left, inside the axes: peak labels sit at the top, and curves fall away to the bottom right.
        .onGeometryChange(for: Double.self) { $0.size.width } action: { width = $0 }
        .overlay(alignment: .bottomLeading) {
            if showLegend && !compact { legend.padding(.leading, 46).padding(.bottom, 46) }
        }

        if interactive {
            chart
                .chartOverlay { proxy in
                    GeometryReader { geo in
                        let plot = proxy.plotFrame.map { geo[$0] } ?? CGRect(origin: .zero, size: geo.size)
                        if let sel = zoom.selection {
                            let a = plot.minX + CGFloat(min(sel.from, sel.to)) * plot.width
                            let b = plot.minX + CGFloat(max(sel.from, sel.to)) * plot.width
                            Rectangle()
                                .fill(Color.accentColor.opacity(0.15))
                                .overlay(Rectangle().stroke(Color.accentColor.opacity(0.6), lineWidth: 1))
                                .frame(width: max(b - a, 1), height: plot.height)
                                .position(x: (a + b) / 2, y: plot.midY)
                                .allowsHitTesting(false)
                        }
                        Rectangle().fill(.clear).contentShape(Rectangle())
                            .onContinuousHover { phase in
                                switch phase {
                                case .active(let p) where plot.contains(p):
                                    zoom.pointer = Double((p.x - plot.minX) / max(plot.width, 1))
                                    zoom.plotWidth = Double(plot.width)
                                default:
                                    zoom.pointer = nil
                                }
                            }
                            .gesture(
                                DragGesture(minimumDistance: 3)
                                    .onChanged { g in
                                        let w = Double(max(plot.width, 1))
                                        let x = { (v: CGFloat) in min(max(Double(v - plot.minX) / w, 0), 1) }
                                        if zoom.dragStart == nil && zoom.selection == nil {
                                            // Shift-drag moves a zoomed view along; a plain drag picks a band.
                                            if zoom.range != nil && NSEvent.modifierFlags.contains(.shift) {
                                                zoom.dragStart = zoom.visible
                                            } else {
                                                zoom.selection = (x(g.startLocation.x), x(g.startLocation.x))
                                            }
                                        }
                                        if let start = zoom.dragStart {
                                            zoom.range = ChartMath.pan(start, by: -Double(g.translation.width) / w, limits: zoom.limits)
                                        } else if let sel = zoom.selection {
                                            zoom.selection = (sel.from, x(g.location.x))
                                        }
                                    }
                                    .onEnded { _ in
                                        zoom.dragStart = nil
                                        zoom.finishSelection(plotWidth: Double(plot.width))
                                    }
                            )
                            .simultaneousGesture(
                                MagnifyGesture()
                                    .onChanged { g in
                                        let start = zoom.pinchStart ?? zoom.visible
                                        zoom.pinchStart = start
                                        zoom.zoom(by: g.magnification, at: zoom.pointer ?? 0.5, from: start)
                                    }
                                    .onEnded { _ in zoom.pinchStart = nil }
                            )
                            .onTapGesture(count: 2) { zoom.range = nil }
                    }
                }
                .overlay(alignment: .bottomTrailing) {
                    if zoomed {
                        Button("Reset zoom") { zoom.range = nil }
                            .controlSize(.mini)
                            .padding(.trailing, 6).padding(.bottom, 46)
                    }
                }
                .contextMenu {
                    Button("Reset zoom") { zoom.range = nil }.disabled(!zoomed)
                }
                .help(Tips.chartZoomMac)
                .onAppear { zoom.limits = fMin...fMax; zoom.startMonitoring() }
                .onDisappear { zoom.stopMonitoring() }
                .onChange(of: fMin...fMax) { _, r in zoom.limits = r; zoom.range = nil }
        } else {
            chart
        }
    }

    private var legend: some View {
        VStack(alignment: .leading, spacing: 2) {
            ForEach(series) { s in
                HStack(spacing: 5) {
                    Path { p in p.move(to: CGPoint(x: 0, y: 4)); p.addLine(to: CGPoint(x: 18, y: 4)) }
                        .stroke(s.color, style: StrokeStyle(lineWidth: 2, dash: s.dashed ? [4, 2] : []))
                        .frame(width: 18, height: 8)
                    Text(s.label).font(.caption2)
                }
            }
        }
        .padding(6)
        .background(.background.opacity(0.75), in: RoundedRectangle(cornerRadius: 5))
    }
}

/// Five-axis Tone DNA radar.
struct DnaRadar: View {
    struct Entry: Identifiable {
        var id: String
        var dna: ToneDna
        var color: Color
        var dashed = false
    }

    /// How the axes are named.
    enum Labels {
        /// Full names.
        case full
        /// Full names in smaller type, for report pickup pages.
        case compact
        /// The first three letters, for list rows and library cards.
        case short

        var fontSize: CGFloat { switch self { case .full: 10; case .compact: 7.5; case .short: 8.5 } }
        var gap: Double { self == .short ? 2 : 4 }
        func text(_ a: DnaAxis) -> String { self == .short ? String(a.label.prefix(3)) : a.label }

        /// Half the width of each axis name. Measured once: radars are drawn on every library card.
        var halfWidths: [Double] { switch self { case .full: Self.fullWidths; case .compact: Self.compactWidths; case .short: Self.shortWidths } }
        private static let fullWidths = measure(.full), compactWidths = measure(.compact), shortWidths = measure(.short)
        private static func measure(_ l: Labels) -> [Double] {
            let font = NSFont.systemFont(ofSize: l.fontSize, weight: .medium)
            return DnaAxis.allCases.map { Double((l.text($0) as NSString).size(withAttributes: [.font: font]).width) / 2 }
        }
    }

    var entries: [Entry]
    var labels: Labels = .full
    var labelColor: Color = .secondary

    /// Brightness points right, then clockwise, as on the Tonefinder.
    nonisolated static let start = RadarMath.tonefinderStart

    /// Centre and outer radius of a radar drawn at `size`.
    static func layout(_ size: CGSize, labels: Labels = .full) -> (centre: CGPoint, radius: CGFloat) {
        let f = RadarMath.fit(width: size.width, height: size.height, halfWidths: labels.halfWidths,
                              halfHeight: labels.fontSize * 0.6, gap: labels.gap, start: start)
        return (CGPoint(x: f.x, y: f.y), f.radius)
    }

    var body: some View {
        Canvas { ctx, size in
            let axes = DnaAxis.allCases
            let (c, r) = Self.layout(size, labels: labels)
            func pt(_ i: Int, _ v: Double) -> CGPoint {
                let h = RadarMath.handle(value: v, axis: i, count: axes.count, radius: r, start: Self.start)
                return CGPoint(x: c.x + h.x, y: c.y + h.y)
            }
            for ring in [25.0, 50, 75, 100] {
                var p = Path()
                for i in axes.indices { i == 0 ? p.move(to: pt(i, ring)) : p.addLine(to: pt(i, ring)) }
                p.closeSubpath()
                ctx.stroke(p, with: .color(.gray.opacity(ring == 100 ? 0.45 : 0.2)), lineWidth: 0.7)
            }
            for i in axes.indices {
                var p = Path(); p.move(to: c); p.addLine(to: pt(i, 100))
                ctx.stroke(p, with: .color(.gray.opacity(0.7)), style: StrokeStyle(lineWidth: 0.7, dash: [2.5, 2.5]))
            }
            for e in entries {
                var p = Path()
                for (i, a) in axes.enumerated() { i == 0 ? p.move(to: pt(i, e.dna[a])) : p.addLine(to: pt(i, e.dna[a])) }
                p.closeSubpath()
                ctx.fill(p, with: .color(e.color.opacity(0.18)))
                ctx.stroke(p, with: .color(e.color), style: StrokeStyle(lineWidth: 1.8, dash: e.dashed ? [4, 3] : []))
            }
            let half = labels.halfWidths
            for (i, a) in axes.enumerated() {
                let l = RadarMath.labelCentre(i, count: axes.count, radius: r, halfWidth: half[i], halfHeight: labels.fontSize * 0.6,
                                              gap: labels.gap, start: Self.start)
                ctx.draw(Text(labels.text(a)).font(.system(size: labels.fontSize, weight: .medium)).foregroundStyle(labelColor),
                         at: CGPoint(x: c.x + l.x, y: c.y + l.y))
            }
        }
    }
}

/// Bars for one DNA profile, with numbers.
struct DnaBars: View {
    var dna: ToneDna
    var color: Color = Theme.gold
    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            ForEach(DnaAxis.allCases) { a in
                HStack(spacing: 8) {
                    Text(a.label).font(.caption).frame(width: 82, alignment: .leading).help(a.help)
                    GeometryReader { g in
                        ZStack(alignment: .leading) {
                            Capsule().fill(.secondary.opacity(0.15))
                            Capsule().fill(color).frame(width: g.size.width * CGFloat(dna[a] / 100))
                        }
                    }
                    .frame(height: 6)
                    Text("\(Int(dna[a].rounded()))").font(.caption.monospacedDigit()).frame(width: 26, alignment: .trailing)
                }
            }
        }
    }
}

/// Small sparkline-style Bode for library cards.
struct MiniBode: View {
    @Environment(AppModel.self) private var model
    var view: PickupView
    var body: some View {
        BodePlot(series: BodeSeries.forView(view, color: Theme.gold), fMin: 50, showLegend: false, compact: true,
                 yDomain: model.library.responseRange)
            .chartYAxis(.hidden)
            .chartXAxis(.hidden)
    }
}

/// Applies a fixed Y scale only when one is given.
private struct FixedYDomain: ViewModifier {
    var domain: ClosedRange<Double>?
    func body(content: Content) -> some View {
        if let domain { content.chartYScale(domain: domain) } else { content }
    }
}

/// The pickup page's dB range, saved as @AppStorage(ResponseScale.storageKey). Its report page follows it.
enum ResponseScale: String, CaseIterable, Identifiable {
    /// −15 to +25 dB, as the Tonefinder's makers suggested.
    case standard
    /// One range covering every capture in the library, so the whole roll-off shows.
    case library

    static let storageKey = "pickupChart.dbRange"
    var id: String { rawValue }
    var label: String {
        switch self {
        case .standard: "−15 to +25 dB"  // Library.standardResponseRange
        case .library: "Fit library"
        }
    }
    func range(_ library: Library) -> ClosedRange<Double> {
        self == .standard ? Library.standardResponseRange : library.responseRange
    }
}
