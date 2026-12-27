import Charts
import PickupLabCore
import SwiftUI

// MARK: - Compare

struct CompareView: View {
    @Environment(AppModel.self) private var model
    @State private var normalise = true
    @State private var delta = false
    @State private var kind: CurveKind = .loaded

    var body: some View {
        let views = model.compareIds.compactMap { model.library.view($0) }
        VStack(spacing: 0) {
            HStack {
                PickupMultiPicker(title: "Add pickups", selected: model.compareIds, limit: AppModel.maxCompare) { model.toggleCompare($0) }.fixedSize()
                    .help(Tips.compareAddPickup)
                Picker("Curve", selection: $kind) { Text("Loaded / in guitar").tag(CurveKind.loaded); Text("Unloaded").tag(CurveKind.unloaded) }
                    .pickerStyle(.segmented).frame(width: 260)
                    .help(Tips.compareCurve)
                Toggle("Normalise at 1 kHz", isOn: $normalise).help(Tips.compareNormalise)
                // On a wrapper so the tooltip still shows while the toggle is disabled.
                HStack { Toggle("Difference vs first", isOn: $delta).disabled(views.count < 2) }
                    .contentShape(Rectangle())
                    .help(Tips.compareDifference)
                Spacer()
                if !views.isEmpty { Button("Clear") { model.compareIds = [] }.help(Tips.compareClear) }
            }
            .controlSize(.small)
            .padding(12)
            Divider()
            if views.isEmpty {
                EmptyHint(title: "Nothing to compare", message: "Add pickups here, or with the Compare button on library cards (up to 6).", icon: "chart.xyaxis.line")
            } else {
                ScrollView {
                    VStack(alignment: .leading, spacing: 16) {
                        legend(views)
                        GroupBox(delta ? "Difference from \(views[0].name)" : "Frequency response") {
                            BodePlot(series: series(views), yLabel: delta ? "Δ dB" : (normalise ? "dB re 1 kHz" : "dB"), showLegend: false, curvePeaks: !delta).frame(height: 340)
                        }
                        HStack(alignment: .top, spacing: 16) {
                            GroupBox("Tone DNA") {
                                VStack(alignment: .leading, spacing: 6) {
                                    DnaRadar(entries: views.enumerated().map { i, v in .init(id: v.id, dna: v.dna, color: Theme.series(i), dashed: v.dnaSource == .estimated) })
                                        .frame(height: 260)
                                    if views.contains(where: { $0.dnaSource == .estimated }) { DnaSourceNote(estimated: true, compare: true) }
                                }
                            }
                            .frame(width: 320)
                            GroupBox("Measurements") { MetricTable(views: views) }
                        }
                    }
                    .padding(16)
                }
            }
        }
        .navigationTitle("Compare")
    }

    func legend(_ views: [PickupView]) -> some View {
        FlowLayout(spacing: 8) {
            ForEach(Array(views.enumerated()), id: \.element.id) { i, v in
                HStack(spacing: 6) {
                    Circle().fill(Theme.series(i)).frame(width: 9, height: 9)
                    Text(v.name).font(.callout.weight(.medium))
                    if usesInGuitar(v) { InGuitarBadge(compact: true) }
                    Button { model.toggleCompare(v.id) } label: { Image(systemName: "xmark") }.buttonStyle(.plain).foregroundStyle(.secondary)
                        .help(Tips.compareRemove)
                }
                .padding(.horizontal, 8).padding(.vertical, 4)
                .background(.quaternary.opacity(0.6), in: Capsule())
                .onTapGesture(count: 2) { model.open(v.id) }
                .help(Tips.compareOpenChip)
            }
        }
    }

    func usesInGuitar(_ v: PickupView) -> Bool { curveCapture(v)?.inGuitar == true }

    /// The capture to draw for the chosen curve kind.
    func curveCapture(_ v: PickupView) -> Capture? {
        if kind == .unloaded { return v.bench?.hasUnloaded == true ? v.bench : nil }
        if let b = v.bench, b.hasLoaded { return b }
        return v.inGuitar
    }

    func series(_ views: [PickupView]) -> [BodeSeries] {
        let grid = Curves.logGrid(20, 20000, 220)
        func curve(_ v: PickupView) -> [Double?]? {
            guard let c = curveCapture(v) else { return nil }
            var ys = grid.map { Curves.sample(c.data.freq, Curves.values(c.data, kind), at: $0) }
            if normalise, let ref = Curves.sample(c.data.freq, Curves.values(c.data, kind), at: 1000) {
                ys = ys.map { $0.map { $0 - ref } }
            }
            return ys
        }
        let base = delta ? views.first.flatMap(curve) : nil
        return views.enumerated().compactMap { i, v in
            guard var ys = curve(v) else { return nil }
            if let base { ys = zip(ys, base).map { a, b in a.flatMap { a in b.map { a - $0 } } } }
            let pts = zip(grid, ys).compactMap { f, y in y.map { Curves.Point(f: f, db: $0) } }
            return BodeSeries(id: v.id, label: v.name, color: Theme.series(i), dashed: usesInGuitar(v), points: pts)
        }
    }
}

struct MetricTable: View {
    var views: [PickupView]
    static let keys: [MetricKey] = [.resistance20C, .inductanceH, .capacitancePf, .selfResonantHz, .selfResonantPeakDb, .loadedResonantHz,
                                    .loadedResonantPeakDb, .qUnloaded, .qLoaded, .loadedPeakLossDb, .temperatureC]
    var body: some View {
        Grid(alignment: .leading, horizontalSpacing: 16, verticalSpacing: 6) {
            GridRow {
                Text("")
                ForEach(Array(views.enumerated()), id: \.element.id) { i, v in
                    Text(v.name).font(.caption.weight(.semibold)).foregroundStyle(Theme.series(i)).lineLimit(1)
                }
            }
            Divider()
            ForEach(Self.keys, id: \.self) { k in
                let d = Metric.def(k)
                let vals = views.map { $0.primary.metrics[k] }
                let present = vals.compactMap { $0 }
                if !present.isEmpty {
                    GridRow {
                        Text(d.label).font(.caption).foregroundStyle(.secondary).help(d.help)
                        // Highest and lowest are marked with arrows, not colour: colours here
                        // belong to the pickups (the column headings and chart lines).
                        let maxText = present.max().map { d.format($0) }
                        let minText = present.min().map { d.format($0) }
                        let spread = present.count > 1 && maxText != minText
                        ForEach(Array(vals.enumerated()), id: \.offset) { _, v in
                            let text = d.format(v)
                            let hi = spread && v != nil && text == maxText
                            let lo = spread && v != nil && text == minText
                            HStack(spacing: 3) {
                                Text(text).font(.caption.monospacedDigit())
                                if hi || lo {
                                    Image(systemName: hi ? "arrow.up" : "arrow.down")
                                        .font(.caption.weight(.heavy)).foregroundStyle(.primary)
                                        .help(hi ? Tips.compareHighest : Tips.compareLowest)
                                }
                            }
                        }
                    }
                }
            }
            if views.count > 1 {
                GridRow {
                    (Text(Image(systemName: "arrow.up")) + Text(" highest   ") + Text(Image(systemName: "arrow.down")) + Text(" lowest of the pickups compared"))
                        .font(.caption2).foregroundStyle(.secondary)
                        .gridCellColumns(views.count + 1)
                        .padding(.top, 4)
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

// MARK: - Tone Map

struct ToneMapView: View {
    @Environment(AppModel.self) private var model
    /// X axis: "output", "metric:<MetricKey>" or "dna:<DnaAxis>". Output is the default.
    @AppStorage("toneMap.xAxis") private var xAxis = "output"
    @AppStorage("toneMap.y") private var yKey: MetricKey = .loadedResonantHz
    @AppStorage(IncludeBatchToggle.storageKey) private var includeBatches = false
    @AppStorage("toneMap.colour") private var colourField = "pickupType"
    @State private var hovered: String?

    struct Pt: Identifiable { var id: String; var name: String; var x: Double; var y: Double; var group: String; var inGuitar: Bool }

    var body: some View {
        // Output: open-circuit voltage scales with turns and L ∝ turns², so √L tracks output
        // (the same proxy Pickup Pairing uses). Shown as % of the library's median pickup.
        let median = model.library.outputMedian
        let xKey = xAxis.hasPrefix("metric:") ? MetricKey(rawValue: String(xAxis.dropFirst(7))) : nil
        let dnaAxisX = xAxis.hasPrefix("dna:") ? DnaAxis(rawValue: String(xAxis.dropFirst(4))) : nil
        let pts = model.library.views(includingBatchPickups: includeBatches).compactMap { v -> Pt? in
            let x: Double? = if let xKey { v.primary.metrics[xKey] }
                else if let dnaAxisX { v.dna[dnaAxisX] }
                else { v.primary.metrics.inductanceH.flatMap { $0 > 0 ? 100 * $0.squareRoot() / median : nil } }
            guard let x, let y = v.primary.metrics[yKey] else { return nil }
            let g = v.field(colourField)
            return Pt(id: v.id, name: v.name, x: x, y: y, group: g.isEmpty ? "Unknown" : g, inGuitar: v.primary.inGuitar)
        }
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Picker("X", selection: $xAxis) {
                    Text("Output").tag("output")
                    Divider()
                    ForEach(Metric.all) { (m: MetricDef) in Text(m.label).tag("metric:" + m.key.rawValue) }
                    Divider()
                    ForEach(DnaAxis.allCases) { (a: DnaAxis) in Text("Tone DNA: " + a.label).tag("dna:" + a.rawValue) }
                }
                .frame(width: 230)
                .help(Tips.toneMapXAxis)
                metricPicker("Y", $yKey)
                    .help(Tips.toneMapYAxis)
                Picker("Colour by", selection: $colourField) {
                    ForEach(model.library.options.lists.filter { ["pickupType", "position", "magnetType", "wireAWG", "magnetShape"].contains($0.id) }) {
                        Text($0.label).tag($0.id)
                    }
                }
                .frame(width: 200)
                .help(Tips.toneMapColourBy)
                IncludeBatchToggle()
                Spacer()
            }
            .controlSize(.small).padding(12)
            Divider()
            if pts.isEmpty {
                EmptyHint(title: "Nothing to plot", message: toneMapEmptyMessage, icon: "circle.grid.cross")
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
            Chart(pts) { p in
                PointMark(x: .value("X", p.x), y: .value("Y", p.y))
                    .foregroundStyle(by: .value("Group", p.group))
                    .symbol(p.inGuitar ? .triangle : .circle)
                    .symbolSize(hovered == p.id ? 160 : 80)
            }
            .chartXAxisLabel(xKey.map { Metric.def($0).label + unit($0) } ?? dnaAxisX?.label ?? "Output (% of library median, from inductance)")
            .chartYAxisLabel(Metric.def(yKey).label + unit(yKey))
            .chartXScale(domain: .automatic(includesZero: false), type: xKey.map { [.loadedResonantHz, .selfResonantHz, .inductanceResonanceHz].contains($0) } == true ? .log : .linear)
            .chartYScale(type: [.loadedResonantHz, .selfResonantHz, .inductanceResonanceHz].contains(yKey) ? .log : .linear)
            .chartOverlay { proxy in
                GeometryReader { geo in
                    // Point names placed by PointLabels (shared with Windows): above, below, right or left of each
                    // point, never over another point or name; the hovered point's name always shows (UAT IN-04).
                    if let frame = proxy.plotFrame {
                        ForEach(labelPlacements(pts, proxy, plot: geo[frame]), id: \.id) { l in
                            Text(l.name).font(.system(size: 9)).foregroundStyle(l.id == hovered ? .primary : .secondary)
                                .fixedSize().position(l.center).allowsHitTesting(false)
                        }
                    }
                    Rectangle().fill(.clear).contentShape(Rectangle())
                        .onContinuousHover { phase in
                            guard case .active(let loc) = phase, let frame = proxy.plotFrame else { hovered = nil; return }
                            let o = geo[frame].origin
                            hovered = pts.min { a, b in dist(proxy, a, loc, o) < dist(proxy, b, loc, o) }.flatMap { dist(proxy, $0, loc, o) < 20 ? $0.id : nil }
                        }
                        .onTapGesture { if let h = hovered { model.open(h) } }
                }
            }
            .padding(20)
            }
            Text("Triangles are in-guitar captures. Click a point to open the pickup.").font(.caption).foregroundStyle(.secondary)
                .help(Tips.toneMapPoints)
                .padding([.horizontal, .bottom], 14)
        }
        .navigationTitle("Tone Map")
    }

    /// Shown instead of an empty chart (Windows: ToneMapViewModel.EmptyMessage).
    var toneMapEmptyMessage: String {
        if !model.library.views.isEmpty { return "No pickup has values for both of these axes. Choose others above." }
        return "The library is empty." + (model.samplesHidden ? " Untick Hide sample data on the Library page to see the built-in sample pickups." : "")
    }

    struct LabelPlacement { var id: String; var name: String; var center: CGPoint }

    func labelPlacements(_ pts: [Pt], _ proxy: ChartProxy, plot: CGRect) -> [LabelPlacement] {
        let font = NSFont.systemFont(ofSize: 9)
        var names: [String: String] = [:]
        let items: [PointLabels.Item] = pts.compactMap { p in
            guard let pos = proxy.position(for: (x: p.x, y: p.y)) else { return nil }
            names[p.id] = p.name
            let size = (p.name as NSString).size(withAttributes: [.font: font])
            // symbolSize is the marker's area in points²: 80 is about 9 pt across, 160 (hovered) about 13.
            let radius = (hovered == p.id ? 160.0 : 80.0).squareRoot() / 2
            return .init(id: p.id, x: pos.x + plot.minX, y: pos.y + plot.minY, radius: radius,
                         width: size.width + 2, height: size.height)
        }
        return PointLabels.place(items, bounds: (plot.minX, plot.minY, plot.maxX, plot.maxY), first: hovered)
            .map { LabelPlacement(id: $0.id, name: names[$0.id] ?? "", center: CGPoint(x: $0.x, y: $0.y)) }
    }

    func dist(_ proxy: ChartProxy, _ p: Pt, _ loc: CGPoint, _ o: CGPoint) -> CGFloat {
        guard let pos = proxy.position(for: (x: p.x, y: p.y)) else { return .infinity }
        return hypot(pos.x + o.x - loc.x, pos.y + o.y - loc.y)
    }

    func unit(_ k: MetricKey) -> String { let u = Metric.def(k).unit; return u.isEmpty ? "" : " (\(u))" }

    func metricPicker(_ title: String, _ b: Binding<MetricKey>) -> some View {
        Picker(title, selection: b) { ForEach(Metric.all) { Text($0.label).tag($0.key) } }.frame(width: 230)
    }
}

// MARK: - Find Similar

struct SimilarView: View {
    @MainActor static var pending: String?
    @Environment(AppModel.self) private var model
    @State private var target: String?
    @State private var includeInGuitar = true
    @AppStorage(IncludeBatchToggle.storageKey) private var includeBatches = false
    /// The match shown in the detail pane. nil = the best match.
    @State private var chosen: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                PickupPicker(title: "Closest to", selection: $target).frame(maxWidth: 320, alignment: .leading)
                    .help(Tips.similarReference)
                Toggle("Include in-guitar captures", isOn: $includeInGuitar)
                    .help(Tips.similarIncludeInGuitar)
                IncludeBatchToggle()
                Spacer()
            }
            .controlSize(.small).padding(12)
            Divider()
            if let t = target.flatMap({ model.library.view($0) }) {
                let pool = model.library.views(includingBatchPickups: includeBatches).filter { $0.id != t.id }.map(\.primary).filter { includeInGuitar || !$0.inGuitar }
                let hits = Similarity.findSimilar(t.primary, pool: pool, dna: model.library.dnaById, limit: 12)
                let selected = hits.first(where: { $0.id == chosen }) ?? hits.first
                HStack(spacing: 0) {
                    List(selection: Binding(get: { selected?.id }, set: { chosen = $0 })) {
                        ForEach(Array(hits.enumerated()), id: \.element.id) { i, h in
                            if let v = model.library.viewForCapture(h.id) {
                                row(i, h, v, reference: t, isSelected: h.id == selected?.id).tag(h.id)
                            }
                        }
                    }
                    .frame(minWidth: 380)
                    Divider()
                    if let h = selected, let v = model.library.viewForCapture(h.id) {
                        SimilarDetail(reference: t, match: v, hit: h).frame(width: 420)
                    }
                }
            } else {
                EmptyHint(title: "Pick a pickup", message: "Ranks every other pickup by how close its loaded response, measurements and Tone DNA are.", icon: "point.3.connected.trianglepath.dotted")
            }
        }
        .navigationTitle("Find Similar")
        .onAppear { if let p = Self.pending { target = p; Self.pending = nil } }
        .onChange(of: target) { chosen = nil }
        .onChange(of: includeInGuitar) { chosen = nil }
        .onChange(of: includeBatches) { chosen = nil }
    }

    func row(_ i: Int, _ h: SimilarHit, _ v: PickupView, reference t: PickupView, isSelected: Bool) -> some View {
        HStack(spacing: 14) {
            Text("\(i + 1)").font(.title3.monospacedDigit()).foregroundStyle(.secondary).frame(width: 26)
            ScoreRing(score: h.score, highlighted: isSelected)
            VStack(alignment: .leading, spacing: 2) {
                HStack { Text(v.name).font(.headline); if v.primary.inGuitar { InGuitarBadge(compact: true) } }
                Text("Curve shape within \(String(format: "%.1f", h.curveRmsDb)) dB RMS · metrics distance \(String(format: "%.2f", h.metricDist))"
                     + (h.dnaDist.map { " · DNA distance \(Int($0))" } ?? ""))
                    .font(.caption).foregroundStyle(.secondary)
                    .help(Tips.similarDetails)
            }
            Spacer()
            BodePlot(series: [
                BodeSeries(id: "t", label: t.name, color: .secondary, dashed: true, points: Curves.points(t.primary.data, t.primary.primaryKind, maxPoints: 120)),
                BodeSeries(id: "h", label: v.name, color: Theme.gold, points: Curves.points(v.primary.data, v.primary.primaryKind, maxPoints: 120)),
            ], fMin: 50, showLegend: false, compact: true).chartYAxis(.hidden).frame(width: 200, height: 54)
        }
        .padding(.vertical, 4)
        .contentShape(Rectangle())
        .help(Tips.similarRow)
    }
}

/// The selected Find Similar match: both curves, both Tone DNA profiles and the parts of the score.
struct SimilarDetail: View {
    @Environment(AppModel.self) private var model
    var reference: PickupView
    var match: PickupView
    var hit: SimilarHit

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                HStack(spacing: 12) {
                    ScoreRing(score: hit.score, highlighted: true, size: 54)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(match.name).font(.title3.weight(.semibold)).lineLimit(2)
                        Text("\(hit.score)% match with \(reference.name)").font(.callout).foregroundStyle(.secondary)
                    }
                }
                Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 4) {
                    part("Curve shape", String(format: "%.1f dB RMS", hit.curveRmsDb), Tips.similarPartCurve)
                    part("Measurements", String(format: "distance %.2f", hit.metricDist), Tips.similarPartMetrics)
                    part("Tone DNA", hit.dnaDist.map { "distance \(Int($0))" } ?? "not available", Tips.similarPartDna)
                }
                GroupBox("Frequency response") {
                    BodePlot(series: [
                        BodeSeries(id: "t", label: reference.name, color: .secondary, dashed: true,
                                   points: Curves.points(reference.primary.data, reference.primary.primaryKind)),
                        BodeSeries(id: "h", label: match.name, color: Theme.gold, points: Curves.points(match.primary.data, match.primary.primaryKind)),
                    ])
                    .frame(height: 230)
                    .help(Tips.similarDetailChart)
                }
                GroupBox("Tone DNA") {
                    DnaRadar(entries: [.init(id: "t", dna: reference.dna, color: .secondary, dashed: true),
                                       .init(id: "h", dna: match.dna, color: Theme.gold, dashed: match.dnaSource == .estimated)])
                        .frame(height: 210)
                        .frame(maxWidth: .infinity)
                        .help(Tips.similarDetailRadar)
                }
                HStack {
                    Button("Open") { model.open(match.id) }.help(Tips.similarOpen)
                    Button("Compare") { model.compareIds = [reference.id, match.id]; model.section = .compare }
                        .help(Tips.similarCompare)
                }
            }
            .padding(16)
        }
    }

    func part(_ label: String, _ value: String, _ help: String) -> some View {
        GridRow {
            Text(label).font(.callout).foregroundStyle(.secondary)
            Text(value).font(.callout.monospacedDigit())
        }
        .help(help)
    }
}

struct ScoreRing: View {
    var score: Int
    /// The selected match: a bright outline and slightly larger.
    var highlighted = false
    var size: CGFloat = 38
    var help = Tips.similarScore
    var body: some View {
        ZStack {
            Circle().stroke(.secondary.opacity(0.2), lineWidth: 4)
            Circle().trim(from: 0, to: CGFloat(score) / 100)
                .stroke(Theme.gold.opacity(ScoreRingStyle.opacity(score)), style: StrokeStyle(lineWidth: 4, lineCap: .round))
                .rotationEffect(.degrees(-90))
            if highlighted { Circle().stroke(Theme.gold, lineWidth: 1.5).padding(-5) }
            Text("\(score)%").font(.system(size: size * 0.26, weight: .semibold).monospacedDigit()).minimumScaleFactor(0.6).padding(5)
        }
        .frame(width: size, height: size)
        .scaleEffect(highlighted && size < 50 ? 1.1 : 1)
        .animation(.easeOut(duration: 0.15), value: highlighted)
        .help(help)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(ScoreRingStyle.spoken(score))
    }
}

// MARK: - Sound Target

struct SoundTargetView: View {
    @Environment(AppModel.self) private var model
    @State private var target = SoundTargetView.neutral
    @State private var matchFrom: String?
    @State private var selected: String?
    @State private var hovered: String?

    @AppStorage(IncludeBatchToggle.storageKey) private var includeBatches = false

    static let neutral = ToneDna(brightness: 50, clarity: 50, compression: 50, attack: 50, body: 50)

    var body: some View {
        let ranked = Similarity.rankByDna(target, dna: Dictionary(uniqueKeysWithValues: model.library.views(includingBatchPickups: includeBatches).map { ($0.id, $0.dna) }))
        let shownId = hovered ?? selected
        let shown = shownId.flatMap { model.library.view($0) }
        HStack(alignment: .top, spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    Text("Describe the sound you want").font(.headline)
                    TargetRadar(target: $target, match: shown)
                        .frame(height: 250)
                    if let shown {
                        HStack(spacing: 6) {
                            Circle().fill(Theme.series(1)).frame(width: 8, height: 8)
                            Text(shown.name).font(.caption).lineLimit(1)
                            Spacer()
                            Text("dashed: your target").font(.caption).foregroundStyle(.secondary)
                        }
                    }
                    ForEach(DnaAxis.allCases) { a in
                        VStack(alignment: .leading, spacing: 2) {
                            HStack { Text(a.label).help(a.help); Spacer(); Text("\(Int(target[a]))").monospacedDigit().foregroundStyle(.secondary) }
                            Slider(value: Binding(get: { target[a] }, set: { target[a] = $0.rounded() }), in: 0...100)
                        }
                    }
                    HStack {
                        Button("Reset") { target = Self.neutral; matchFrom = nil }.help(Tips.soundTargetReset)
                        Spacer()
                    }
                    IncludeBatchToggle().controlSize(.small)
                    Divider()
                    PickupPicker(title: "Start from", selection: $matchFrom)
                        .help(Tips.soundTargetStartFrom)
                        .onChange(of: matchFrom) { _, id in if let v = id.flatMap({ model.library.view($0) }) { target = v.dna } }
                }
                .padding(18)
            }
            .frame(width: 330)
            Divider()
            List(selection: $selected) {
                ForEach(Array(ranked.prefix(15).enumerated()), id: \.element.id) { i, r in
                    if let v = model.library.view(r.id) {
                        HStack(spacing: 12) {
                            Text("\(i + 1)").foregroundStyle(.secondary).monospacedDigit().frame(width: 22)
                            DnaRadar(entries: [.init(id: "t", dna: target, color: .secondary, dashed: true),
                                               .init(id: v.id, dna: v.dna, color: Theme.gold)], labels: .short).frame(width: 96, height: 80)
                            VStack(alignment: .leading) {
                                HStack { Text(v.name).font(.headline); DnaSourceBadge(source: v.dnaSource); if v.primary.inGuitar { InGuitarBadge(compact: true) } }
                                Text(DnaAxis.allCases.map { "\($0.label.prefix(3)) \(Int(v.dna[$0]))" }.joined(separator: "  "))
                                    .font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                                    .help(Tips.soundTargetRowDna)
                            }
                            Spacer()
                            Text("Δ \(Int(r.distance))").font(.callout.monospacedDigit()).foregroundStyle(.secondary)
                                .help(Tips.soundTargetDistance)
                            Button("Open") { model.open(v.id) }.controlSize(.small).help(Tips.soundTargetOpen)
                        }
                        .contentShape(Rectangle())
                        .onHover { inside in if inside { hovered = v.id } else if hovered == v.id { hovered = nil } }
                        .help(Tips.soundTargetRow)
                        .tag(v.id)
                    }
                }
            }
        }
        .navigationTitle("Sound Target")
    }
}

/// The Sound Target radar: the target (gold) with a handle on each axis to drag, and the selected match drawn over it.
struct TargetRadar: View {
    @Binding var target: ToneDna
    var match: PickupView?
    @State private var dragging: Int?
    @State private var hoverHandle: Int?

    var body: some View {
        GeometryReader { geo in
            let size = geo.size
            let (centre, radius) = DnaRadar.layout(size)
            let start = DnaRadar.start
            let values = DnaAxis.allCases.map { target[$0] }
            ZStack {
                DnaRadar(entries: entries)
                Canvas { ctx, _ in
                    for (i, v) in values.enumerated() {
                        let h = RadarMath.handle(value: v, axis: i, count: values.count, radius: radius, start: start)
                        let active = i == dragging || i == hoverHandle
                        let r: CGFloat = active ? 6.5 : 4.5
                        let rect = CGRect(x: centre.x + h.x - r, y: centre.y + h.y - r, width: 2 * r, height: 2 * r)
                        ctx.fill(Path(ellipseIn: rect), with: .color(Theme.gold))
                        ctx.stroke(Path(ellipseIn: rect), with: .color(.black.opacity(0.5)), lineWidth: 1)
                    }
                }
                .allowsHitTesting(false)
            }
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { g in
                        if dragging == nil {
                            dragging = RadarMath.nearestHandle(dx: g.startLocation.x - centre.x, dy: g.startLocation.y - centre.y,
                                                               values: values, radius: radius, reach: 18, start: start)
                        }
                        guard let i = dragging else { return }
                        let a = DnaAxis.allCases[i]
                        target[a] = RadarMath.value(dx: g.location.x - centre.x, dy: g.location.y - centre.y,
                                                    axis: i, count: values.count, radius: radius, start: start)
                    }
                    .onEnded { _ in dragging = nil }
            )
            .onContinuousHover { phase in
                if case .active(let p) = phase {
                    hoverHandle = RadarMath.nearestHandle(dx: p.x - centre.x, dy: p.y - centre.y, values: values, radius: radius,
                                                          reach: 18, start: start)
                } else { hoverHandle = nil }
            }
        }
        .help(Tips.soundTargetRadar)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Target Tone DNA")
        .accessibilityValue(DnaAxis.allCases.map { "\($0.label) \(Int(target[$0]))" }.joined(separator: ", "))
    }

    var entries: [DnaRadar.Entry] {
        var e: [DnaRadar.Entry] = []
        if let match { e.append(.init(id: "m", dna: match.dna, color: Theme.series(1), dashed: false)) }
        e.append(.init(id: "t", dna: target, color: Theme.gold, dashed: match != nil))
        return e
    }
}

// MARK: - Load Simulator

struct LoadSimView: View {
    @Environment(AppModel.self) private var model
    @State private var load: LoadParams?
    @State private var volumeKnob = 10.0
    @State private var toneKnob = 10.0
    @State private var bleed = TrebleBleed.none
    @State private var showWithoutBleed = true
    @State private var yRange: YRange = .standard

    enum YRange: String, CaseIterable, Identifiable {
        case tight, standard, wide
        var id: String { rawValue }
        var label: String { switch self { case .tight: "−24 to +24 dB"; case .standard: "−48 to +24 dB"; case .wide: "−72 to +24 dB" } }
        var domain: ClosedRange<Double> { switch self { case .tight: -24...24; case .standard: -48...24; case .wide: -72...24 } }
    }

    var body: some View {
        let base = load ?? model.config.load
        let eff = LoadParams(cablePf: base.cablePf, volumeKohm: base.volumeKohm,
                             toneKohm: RlcModel.toneKnobToKohm(toneKnob, potKohm: base.toneKohm),
                             toneCapNf: base.toneCapNf, ampInputKohm: base.ampInputKohm)
        let vol = VolumeSetting(knob: volumeKnob, bleed: bleed)
        let bleedActive = bleed.kind != .none && base.volumeKohm > 0
        let views = (model.compareIds.isEmpty ? Array(model.library.views(includingBatchPickups: false).prefix(3)) : model.compareIds.compactMap { model.library.view($0) })
        let sims = views.enumerated().compactMap { i, v -> Sim? in
            guard let c = v.bench ?? v.inGuitar, let r = RlcModel.simulate(c, load: eff, volume: vol) else { return nil }
            let ref = bleedActive ? RlcModel.simulate(c, load: eff, volume: VolumeSetting(knob: volumeKnob)) : nil
            return Sim(view: v, result: r, noBleed: ref, index: i)
        }
        HStack(alignment: .top, spacing: 0) {
            Form {
                SwiftUI.Section("Guitar circuit") {
                    LabeledContent("Cable") { NumberField(value: bind(\.cablePf, base), range: 0...3000, step: 50, unit: "pF") }
                        .help(Tips.loadSimCable)
                    LabeledContent("Volume pot") { NumberField(value: bind(\.volumeKohm, base), range: 0...1000, step: 50, unit: "kΩ", zeroNote: "none") }
                        .help(Tips.loadSimVolumePot)
                    LabeledContent("Tone pot") { NumberField(value: bind(\.toneKohm, base), range: 0...1000, step: 50, unit: "kΩ") }
                        .help(Tips.loadSimTonePot)
                    LabeledContent("Tone cap") { ToneCapField(nf: bind(\.toneCapNf, base)) }
                        .help(Tips.loadSimToneCap)
                    LabeledContent("Amp input") { NumberField(value: bind(\.ampInputKohm, base), range: 100...10000, step: 100, unit: "kΩ") }
                        .help(Tips.loadSimAmpInput)
                }
                SwiftUI.Section("Knobs") {
                    LabeledContent("Volume \(String(format: "%.1f", volumeKnob))") { Slider(value: $volumeKnob, in: 0...10) }.disabled(base.volumeKohm == 0)
                        .help(Tips.loadSimVolumeKnob)
                    LabeledContent("Tone \(String(format: "%.1f", toneKnob))") { Slider(value: $toneKnob, in: 0...10) }.disabled(base.toneCapNf == 0)
                        .help(Tips.loadSimToneKnob)
                    if toneKnob < 2 && base.toneCapNf > 0 {
                        Text("Near 0 the tone cap sits almost directly across the pickup and resonates with its inductance, so a lower, broader bump appears (the \u{201C}woman tone\u{201D} effect). This is real circuit behaviour, not a glitch.")
                            .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    }
                }
                BleedSection(bleed: $bleed, showWithoutBleed: $showWithoutBleed, volumeKnob: volumeKnob, hasVolume: base.volumeKohm > 0)
                SwiftUI.Section("Chart") {
                    Picker("Y axis", selection: $yRange) { ForEach(YRange.allCases) { Text($0.label).tag($0) } }
                        .help(Tips.loadSimYAxis)
                }
                SwiftUI.Section {
                    Button("Reset to defaults from Settings") { load = nil; volumeKnob = 10; toneKnob = 10; bleed = .none }
                        .help(Tips.loadSimReset)
                    Text("Pickups come from Compare (or the first three in the library). Curves are modelled from each pickup's measured R, L and C, so pickups captured under different loads can be compared fairly. The volume pot is modelled as an audio-taper divider with the tone circuit on its input lug.")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            .formStyle(.grouped)
            .frame(width: 350)
            Divider()
            VStack(alignment: .leading) {
                HStack {
                    PickupMultiPicker(title: "Add pickups", selected: model.compareIds, limit: AppModel.maxCompare) { model.toggleCompare($0) }.fixedSize()
                        .help(Tips.loadSimAddPickup)
                    Spacer()
                    if bleedActive {
                        Text("Solid: with \(bleed.kind.short)" + (showWithoutBleed ? " · dashed: no bleed" : ""))
                            .font(.caption).foregroundStyle(.secondary)
                    }
                }
                BodePlot(series: series(sims, bleedActive: bleedActive),
                         yLabel: "dB (modelled)",
                         peaks: sims.filter(\.result.hasPeak).map { PeakMarker(id: $0.view.id, f: $0.result.peakHz, db: $0.result.peakDb, color: Theme.series($0.index)) },
                         yDomain: yRange.domain)
                    .frame(minHeight: 320)
                Grid(alignment: .leading, horizontalSpacing: 18, verticalSpacing: 4) {
                    GridRow {
                        Text("Pickup"); Text("Modelled peak").help(Tips.loadSimModelledPeak); Text("Peak level").help(Tips.loadSimPeakLevel)
                        if bleedActive { Text("At 3 kHz vs no bleed").help(Tips.loadSimAt3k) }
                    }
                    .font(.caption).foregroundStyle(.secondary)
                    ForEach(sims, id: \.view.id) { s in
                        GridRow {
                            HStack { Circle().fill(Theme.series(s.index)).frame(width: 8); Text(s.view.name) }
                            Text(s.result.hasPeak ? Fmt.hz(s.result.peakHz) : "no peak").monospacedDigit()
                            Text(s.result.hasPeak ? Fmt.db(s.result.peakDb) : "—").monospacedDigit()
                            if let ref = s.noBleed {
                                Text(Fmt.db(level(s.result.points, at: 3000) - level(ref.points, at: 3000))).monospacedDigit()
                            }
                        }
                    }
                }
            }
            .padding(16)
        }
        .navigationTitle("Load Simulator")
    }

    struct Sim {
        var view: PickupView
        var result: RlcModel.Result
        var noBleed: RlcModel.Result?
        var index: Int
    }

    func series(_ sims: [Sim], bleedActive: Bool) -> [BodeSeries] {
        var out: [BodeSeries] = []
        for s in sims {
            out.append(BodeSeries(id: s.view.id, label: s.view.name, color: Theme.series(s.index), points: s.result.points))
            if bleedActive, showWithoutBleed, let ref = s.noBleed {
                out.append(BodeSeries(id: s.view.id + "-nobleed", label: s.view.name + " (no bleed)",
                                      color: Theme.series(s.index).opacity(0.55), dashed: true, points: ref.points))
            }
        }
        return out
    }

    func level(_ pts: [Curves.Point], at f: Double) -> Double {
        pts.min { abs(log($0.f / f)) < abs(log($1.f / f)) }?.db ?? 0
    }

    func bind(_ kp: WritableKeyPath<LoadParams, Double>, _ base: LoadParams) -> Binding<Double> {
        Binding(get: { base[keyPath: kp] }, set: { var b = base; b[keyPath: kp] = $0; load = b })
    }
}

/// Treble bleed type, typical values and the component fields for the chosen type.
struct BleedSection: View {
    @Binding var bleed: TrebleBleed
    @Binding var showWithoutBleed: Bool
    var volumeKnob: Double
    var hasVolume: Bool

    var body: some View {
        SwiftUI.Section {
            Picker("Type", selection: Binding(get: { bleed.kind }, set: { bleed = TrebleBleed.defaults($0) })) {
                ForEach(TrebleBleed.Kind.allCases) { Text($0.label).tag($0) }
            }
            .help(Tips.loadSimBleedType)
            if bleed.kind != .none {
                Menu("Typical values") {
                    ForEach(TrebleBleed.presets(bleed.kind)) { p in Button(p.name) { bleed = p.bleed } }
                }
                .help(Tips.loadSimBleedPresets)
                LabeledContent("Capacitor") { NumberField(value: $bleed.capPf, range: 10...10000, step: 10, unit: "pF") }
                    .help(Tips.loadSimBleedCap)
                if bleed.kind != .capOnly {
                    LabeledContent("Series resistor") { NumberField(value: $bleed.seriesKohm, range: 0...1000, step: 5, unit: "kΩ") }
                        .help(Tips.loadSimBleedSeries)
                }
                if bleed.kind == .seriesRCParallel {
                    LabeledContent("Resistor across cap") { NumberField(value: $bleed.parallelKohm, range: 0...1000, step: 5, unit: "kΩ") }
                        .help(Tips.loadSimBleedParallel)
                }
                if let fc = bleed.cornerHz {
                    LabeledContent("RC corner") { Text(Fmt.hz(fc)).monospacedDigit().foregroundStyle(.secondary) }
                    .help(Tips.loadSimRcCorner)
                }
                Toggle("Also show without bleed (dashed)", isOn: $showWithoutBleed)
                    .help(Tips.loadSimShowWithoutBleed)
                if !hasVolume {
                    Text("Needs a volume pot.").font(.caption).foregroundStyle(.orange)
                } else if volumeKnob >= 10 {
                    Text("A bleed does nothing with the volume on 10. Turn the volume down to hear it.")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
        } header: {
            Text("Treble bleed")
        } footer: {
            Text("Fitted between the volume pot's input lug and wiper. Cap only passes treble round the pot as you turn down; a series resistor tames the brightness and keeps the sweep more even; adding a resistor across the cap lets some full-range signal through too.")
                .font(.caption).foregroundStyle(.secondary)
        }
    }
}

// MARK: - Pairing

struct PairingView: View {
    @Environment(AppModel.self) private var model
    /// Three-pickup sets (neck / middle / bridge) instead of neck / bridge pairs.
    @AppStorage("pairingThree") private var three = false
    @AppStorage(IncludeBatchToggle.storageKey) private var includeBatches = false

    var body: some View {
        let cands = model.library.views(includingBatchPickups: includeBatches).compactMap { v -> Pairing.Candidate? in
            let pos = v.field("position")
            guard !pos.isEmpty else { return nil }
            return Pairing.Candidate(id: v.id, position: pos, inductanceH: v.primary.metrics.inductanceH, dna: v.dna)
        }
        Group {
            if three { sets(Pairing.suggestSets(cands, limit: 20)) } else { pairs(Pairing.suggest(cands, limit: 20)) }
        }
        .navigationTitle(three ? "Pairing: Neck / Middle / Bridge" : "Pairing: Neck / Bridge")
        .toolbar {
            IncludeBatchToggle().padding(.trailing, 10)
            Picker("Pickups", selection: $three) {
                Text("Two pickups").tag(false)
                Text("Three pickups").tag(true)
            }
            .pickerStyle(.segmented)
            .help(Tips.pairingPickups)
        }
    }

    @ViewBuilder func pairs(_ pairs: [PairSuggestion]) -> some View {
        if pairs.isEmpty {
            EmptyHint(title: "No neck/bridge pairs yet",
                      message: "Pairing needs pickups with Position set to Neck and Bridge. Set it on the pickup page (it's inferred from names like _NECK / _BRIDGE).",
                      icon: "link")
        } else {
            List(pairs) { p in
                if let n = model.library.view(p.neck), let b = model.library.view(p.bridge) {
                    row(score: p.score, members: [(n, "neck"), (b, "bridge")], notes: p.notes,
                        output: String(format: "Output %.2f×", p.outputRatio), outputHelp: Tips.pairingOutputRatio)
                }
            }
        }
    }

    @ViewBuilder func sets(_ sets: [SetSuggestion]) -> some View {
        if sets.isEmpty {
            EmptyHint(title: "No neck/middle/bridge sets yet",
                      message: "Three-pickup sets need pickups with Position set to Neck, Middle and Bridge. Set it on the pickup page (it's inferred from names like _NECK / _MID / _BRIDGE).",
                      icon: "link")
        } else {
            List(sets) { s in
                if let n = model.library.view(s.neck), let m = model.library.view(s.middle), let b = model.library.view(s.bridge) {
                    row(score: s.score, members: [(n, "neck"), (m, "middle"), (b, "bridge")], notes: s.notes,
                        output: String(format: "Output N %.2f× · M %.2f×", s.neckRatio, s.middleRatio), outputHelp: Tips.pairingSetOutputRatio)
                }
            }
        }
    }

    func row(score: Int, members: [(PickupView, String)], notes: [String], output: String, outputHelp: String) -> some View {
        // Neck teal, middle coral, bridge gold, as on the radar.
        let colors = members.count == 3 ? [Theme.series(1), Theme.series(2), Theme.gold] : [Theme.series(1), Theme.gold]
        return HStack(spacing: 14) {
            ScoreRing(score: score, help: Tips.pairingScore)
            VStack(alignment: .leading, spacing: 3) {
                HStack {
                    ForEach(Array(members.enumerated()), id: \.offset) { i, member in
                        if i > 0 { Image(systemName: "plus").foregroundStyle(.secondary) }
                        Text(member.0.name).font(.headline)
                        Text(member.1).font(.caption).foregroundStyle(.secondary)
                    }
                }
                Text(notes.joined(separator: " · ")).font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
            DnaRadar(entries: members.enumerated().map { i, member in .init(id: "\(i)", dna: member.0.dna, color: colors[i]) }, labels: .short)
                .frame(width: 96, height: 80)
            Text(output).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                .help(outputHelp)
            Button("Compare") { model.compareIds = members.map(\.0.id); model.section = .compare }
                .help(Tips.pairingCompare)
        }
        .padding(.vertical, 4)
    }
}

// MARK: - Sync log

struct SyncLogView: View {
    @Environment(AppModel.self) private var model
    var body: some View {
        Group {
            if model.library.syncLog.isEmpty {
                EmptyHint(title: "No syncs yet", message: "Each sync lists the device and downloads only files it hasn't seen.", icon: "clock.arrow.circlepath")
            } else {
                Table(model.library.syncLog) {
                    TableColumn("When") { e in Text(Fmt.date(e.at)) }.width(150)
                    TableColumn("Result") { e in
                        Label(e.message, systemImage: e.ok ? "checkmark.circle" : e.offline == true ? "wifi.slash" : "exclamationmark.triangle")
                            .foregroundStyle(e.ok ? .primary : e.offline == true ? Color.secondary : Color.orange)
                    }
                    TableColumn("Listed") { e in Text("\(e.listed)").monospacedDigit() }.width(60)
                    TableColumn("Downloaded") { e in Text("\(e.downloaded.count)").monospacedDigit() }.width(80)
                    TableColumn("Files") { e in
                        let text = e.deleted.map { "Deleted: " + $0.joined(separator: ", ") }
                            ?? e.newCaptures.compactMap { model.library.capture($0)?.fileName }.joined(separator: ", ")
                        Text(text).lineLimit(1).help(text)
                    }
                    TableColumn("Errors") { e in Text(e.errors.joined(separator: "; ")).foregroundStyle(.orange).lineLimit(1) }
                }
            }
        }
        .navigationTitle("Sync Log")
        .toolbar {
            Button { model.reveal(model.paths.raw) } label: { Label("Show raw files", systemImage: "folder") }
                .help(Tips.syncLogShowRawFiles)
        }
    }
}
