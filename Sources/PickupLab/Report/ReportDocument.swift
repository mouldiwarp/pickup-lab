import Charts
import PickupLabCore
import SwiftUI

/// Builds the printed report as fixed-size SwiftUI pages (white paper, brand accents).
struct ReportDocument {
    var spec: ReportSpec
    var views: [PickupView]
    var config: AppConfig
    var logo: NSImage?
    /// dB scale for each pickup page's response: the pickup page's choice, so pages match the app.
    var responseRange: ClosedRange<Double>? = nil
    /// Quality Control pages: the reference every other report pickup is checked against (spec.qcReferenceId).
    var qcReference: PickupView? = nil
    /// A batch pickup's report: its result in the batch, used instead of `qcReference`.
    var batchSheet: QcSheet? = nil

    /// What one Quality Control page shows.
    struct QcSheet {
        var referenceName: String
        var referenceNote: String
        /// Nil when the reference's curve is gone; the page then plots the sample alone.
        var referenceCurve: [Curves.Point]?
        var referenceInGuitar = false
        var unit: PickupView
        var capture: Capture
        var result: QcResult
        var index = 0
        var tolerancesNote: String
    }

    static let ink = Color(hex: 0x1A1A1A)
    static let muted = Color(hex: 0x6B6B6B)
    static let rule = Color(hex: 0xDDDDDD)
    static let accent = Color(hex: 0xA8823A)

    var pages: [AnyView] {
        var bodies: [AnyView] = []
        if spec.sections.cover { bodies.append(AnyView(cover)) }
        if spec.sections.perPickup {
            for (i, v) in views.enumerated() { bodies.append(AnyView(pickupPage(v, i))) }
        }
        if spec.sections.comparison && views.count > 1 {
            bodies.append(AnyView(comparison))
            // More pickups than fit beside the radar: the key figures get a page of their own.
            if splitComparison { bodies.append(AnyView(comparisonFigures)) }
        }
        if spec.sections.qualityControl {
            for s in qcSheets { bodies.append(AnyView(qcPage(s))) }
        }
        if spec.sections.loadModel { bodies.append(AnyView(loadPage)) }
        if spec.sections.glossary { bodies.append(AnyView(glossary)) }
        let total = bodies.count
        return bodies.enumerated().map { i, b in AnyView(ReportPage(number: i + 1, total: total, footer: footerText) { b }) }
    }

    var footerText: String {
        [config.companyName, config.reportFooter, spec.serial.isEmpty ? nil : "Serial \(spec.serial)"]
            .compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: "  ·  ")
    }

    func color(_ i: Int) -> Color { Theme.print[i % Theme.print.count] }

    // MARK: cover

    var cover: some View {
        VStack(alignment: .leading, spacing: 0) {
            ZStack {
                Color(hex: 0x121212)
                VStack(spacing: 14) {
                    if let logo {
                        Image(nsImage: logo).resizable().scaledToFit().frame(maxWidth: 300, maxHeight: 150)
                    } else if !config.companyName.isEmpty {
                        Text(config.companyName.uppercased()).font(.system(size: 30, weight: .light, design: .serif)).tracking(6).foregroundStyle(Theme.gold)
                    }
                    Rectangle().fill(Theme.gold).frame(width: 60, height: 1.5)
                    Text(spec.title).font(.system(size: 20, weight: .regular, design: .serif)).foregroundStyle(Theme.offwhite)
                }
                .padding(30)
            }
            .frame(height: 330)
            VStack(alignment: .leading, spacing: 18) {
                Grid(alignment: .leading, horizontalSpacing: 26, verticalSpacing: 9) {
                    row("Prepared for", spec.customer)
                    row("Build", spec.build)
                    row("Guitar", spec.guitar)
                    row("Serial", spec.serial)
                    row("Date", Fmt.day(spec.createdAt))
                    row("Pickups", views.map(\.name).joined(separator: ", "))
                }
                if !spec.voicing.isEmpty {
                    VStack(alignment: .leading, spacing: 6) {
                        SectionTitle("Voicing")
                        Text(spec.voicing).font(.system(size: 11)).foregroundStyle(Self.ink).lineSpacing(3)
                    }
                }
                Spacer()
                if !config.reportSignOff.isEmpty {
                    Text(config.reportSignOff).font(.system(size: 11, design: .serif)).italic().foregroundStyle(Self.muted)
                }
            }
            .padding(.top, 28)
        }
    }

    @ViewBuilder func row(_ k: String, _ v: String) -> some View {
        if !v.isEmpty {
            GridRow {
                Text(k.uppercased()).font(.system(size: 8.5, weight: .semibold)).tracking(1).foregroundStyle(Self.muted)
                Text(v).font(.system(size: 12)).foregroundStyle(Self.ink)
            }
        }
    }

    // MARK: per pickup

    func pickupPage(_ v: PickupView, _ i: Int) -> some View {
        let c = v.bench ?? v.primary
        return VStack(alignment: .leading, spacing: 14) {
            HStack(alignment: .firstTextBaseline) {
                Circle().fill(color(i)).frame(width: 10, height: 10)
                Text(v.name).font(.system(size: 22, weight: .semibold, design: .serif)).foregroundStyle(Self.ink)
                if v.hasInGuitar && !v.hasBench { InGuitarBadge() }
                Spacer()
                Text(Fmt.day(c.sortDate)).font(.system(size: 10)).foregroundStyle(Self.muted)
            }
            let sub = [v.field("pickupType"), v.field("position"), v.pickup.maker, v.pickup.model].filter { !$0.isEmpty }
            if !sub.isEmpty { Text(sub.joined(separator: " · ")).font(.system(size: 11)).foregroundStyle(Self.muted) }

            VStack(alignment: .leading, spacing: 6) {
                SectionTitle("Frequency response")
                BodePlot(series: printSeries(v, i), fMin: Library.pickupChartMinHz, showLegend: true, yDomain: responseRange, zoomable: false)
                    .frame(height: pickupChartHeight)
                    .environment(\.colorScheme, .light)
            }
            VStack(alignment: .leading, spacing: 6) {
                SectionTitle("Key figures")
                KeyFiguresTable(view: v)
            }
            VStack(alignment: .leading, spacing: 6) {
                SectionTitle("Other measurements")
                SpecTable(rows: measurementRows(v), columns: 2)
            }
            HStack(alignment: .top, spacing: 18) {
                let construction = v.visibleFields.filter { !$0.value.isEmpty }.map { ($0.label, $0.value) }
                    + (v.pickup.serial.isEmpty ? [] : [("Serial", v.pickup.serial)])
                VStack(alignment: .leading, spacing: 6) {
                    SectionTitle("Construction")
                    SpecTable(rows: construction, columns: spec.sections.toneDna ? 1 : 2)
                }
                if spec.sections.toneDna {
                    VStack(alignment: .leading, spacing: 4) {
                        SectionTitle("Tone DNA" + (v.dnaSource == .estimated ? " (estimated)" : ""))
                        DnaRadar(entries: [.init(id: v.id, dna: v.dna, color: color(i), dashed: v.dnaSource == .estimated)],
                                 labels: .compact, labelColor: Self.muted)
                            .frame(width: Self.smallRadar.width, height: Self.smallRadar.height)
                        Text(v.dnaSource == .estimated
                             ? "Estimated by Pickup Lab from the measured response; not rated by the Tonefinder."
                             : "Rated by the Tonefinder analyser.")
                            .font(.system(size: 7)).foregroundStyle(Self.muted)
                            .frame(width: Self.smallRadar.width, alignment: .leading).fixedSize(horizontal: false, vertical: true)
                    }
                }
            }
            if !v.pickup.notes.isEmpty {
                Text(v.pickup.notes).font(.system(size: 10)).foregroundStyle(Self.ink)
            }
            Spacer(minLength: 0)
        }
    }

    /// The response chart leads the pickup page; shorter on US Letter, which is 50 pt shorter than A4.
    var pickupChartHeight: CGFloat { config.paper == .letter ? 220 : 260 }
    /// Size of the compact Tone DNA radar on pickup pages.
    static let smallRadar = CGSize(width: 160, height: 130)

    func printSeries(_ v: PickupView, _ i: Int) -> [BodeSeries] {
        BodeSeries.forView(v, color: color(i)).map { s in
            var s = s
            if s.label == "In guitar" { s.color = Color(hex: 0xD08400) }
            return s
        }
    }

    static let keyFigureKeys: Set<MetricKey> = [.resistance, .resistance20C, .inductanceH, .selfResonantHz, .selfResonantPeakDb,
                                                .loadedResonantHz, .loadedResonantPeakDb, .qUnloaded, .qLoaded]

    func measurementRows(_ v: PickupView) -> [(String, String)] {
        var rows: [(String, String)] = []
        for c in [v.bench, v.inGuitar].compactMap({ $0 }) {
            let tag = (v.bench != nil && v.inGuitar != nil) ? (c.inGuitar ? " (in guitar)" : " (bench)") : ""
            for d in Metric.applicable(to: c) where c.metrics[d.key] != nil && d.key != .gauss {
                // Already in the Key figures table.
                if Self.keyFigureKeys.contains(d.key) { continue }
                if c.inGuitar && v.bench != nil { continue }
                rows.append((d.label + tag, d.format(c.metrics[d.key])))
            }
        }
        return rows
    }

    // MARK: quality control

    static let pass = Color(hex: 0x3F8F48)
    static let fail = Color(hex: 0xC0574E)
    static let warn = Color(hex: 0xB07A10)

    /// Each report pickup other than the reference, checked against it.
    var qcSheets: [QcSheet] {
        if let batchSheet { return [batchSheet] }
        guard let r = qcReference else { return [] }
        return views.enumerated().filter { $0.element.id != r.id }.map { i, v in
            let c = QualityControl.captures(reference: r, unit: v)
            return QcSheet(referenceName: r.name, referenceNote: Self.setup(c.reference),
                           referenceCurve: Curves.points(c.reference.data, .loaded), referenceInGuitar: c.reference.inGuitar,
                           unit: v, capture: c.unit, result: QualityControl.compare(reference: c.reference, unit: c.unit, tolerances: qcTolerances),
                           index: i, tolerancesNote: "Tolerances were set by \(maker)")
        }
    }

    var maker: String { config.companyName.isEmpty ? "the maker" : config.companyName }

    static func setup(_ c: Capture) -> String { "\(c.inGuitar ? "in guitar" : "bench"), measured \(Fmt.day(c.sortDate))" }

    var qcTolerances: [QcTolerance] { spec.qcTolerances ?? QualityControl.defaultTolerances }

    func qcPage(_ s: QcSheet) -> some View {
        let r = s.result
        let (word, tint): (String, Color) = switch r.verdict {
        case .pass: ("PASS", Self.pass)
        case .fail: ("FAIL", Self.fail)
        case .incomplete: ("INCOMPLETE", Self.warn)
        }
        return VStack(alignment: .leading, spacing: 14) {
            PageTitle("Quality Control")
            Grid(alignment: .leading, horizontalSpacing: 14, verticalSpacing: 5) {
                GridRow {
                    Text("SAMPLE").font(.system(size: 8.5, weight: .semibold)).tracking(1).foregroundStyle(Self.muted)
                    HStack(spacing: 6) { Circle().fill(color(s.index)).frame(width: 9); Text(s.unit.name).font(.system(size: 13, weight: .semibold)) }
                    Text(Self.setup(s.capture)).font(.system(size: 9.5)).foregroundStyle(Self.muted)
                }
                GridRow {
                    Text("REFERENCE").font(.system(size: 8.5, weight: .semibold)).tracking(1).foregroundStyle(Self.muted)
                    HStack(spacing: 6) { Circle().fill(Self.muted).frame(width: 9); Text(s.referenceName).font(.system(size: 13, weight: .semibold)) }
                    Text(s.referenceNote).font(.system(size: 9.5)).foregroundStyle(Self.muted)
                }
            }
            .foregroundStyle(Self.ink)
            HStack(spacing: 16) {
                VStack(alignment: .leading, spacing: 1) {
                    Text("QUALITY GLOBAL RESULT").font(.system(size: 7.5, weight: .semibold)).tracking(1).foregroundStyle(Self.muted)
                    Text(word).font(.system(size: 24, weight: .bold)).tracking(2).foregroundStyle(tint)
                }
                VStack(alignment: .leading, spacing: 3) {
                    Text("\(r.passed) of \(r.checked) checked parameters within tolerance").font(.system(size: 11)).foregroundStyle(Self.ink)
                    if r.mixedSetups {
                        Text("One capture is on the bench and the other in a guitar, so the two are not like for like.")
                            .font(.system(size: 9)).foregroundStyle(Self.warn)
                    }
                }
                Spacer(minLength: 0)
            }
            .padding(12)
            .overlay(RoundedRectangle(cornerRadius: 6).stroke(tint, lineWidth: 1.2))
            VStack(alignment: .leading, spacing: 6) {
                SectionTitle("Parameters")
                qcTable(r)
            }
            VStack(alignment: .leading, spacing: 6) {
                SectionTitle(s.capture.inGuitar || s.referenceInGuitar ? "Response (loaded / in guitar)" : "Loaded response")
                BodePlot(series: (s.referenceCurve.map {
                    [BodeSeries(id: "ref", label: s.referenceName + " (reference)", color: Self.muted, dashed: true, points: $0)]
                } ?? []) + [
                    BodeSeries(id: "unit", label: s.unit.name, color: color(s.index), points: Curves.points(s.capture.data, .loaded)),
                ], fMin: Library.pickupChartMinHz, showLegend: true, yDomain: responseRange, zoomable: false)
                .frame(height: config.paper == .letter ? 150 : 190)
                .environment(\.colorScheme, .light)
            }
            Text("Deviation is the sample value minus the reference value, with its percentage of the reference. "
                 + s.tolerancesNote + (r.rows.contains { $0.tolerance == nil } ? "; parameters without one are shown for information." : "."))
                .font(.system(size: 8)).foregroundStyle(Self.muted).fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
        }
    }

    func qcTable(_ r: QcResult) -> some View {
        Grid(alignment: .leading, horizontalSpacing: 14, verticalSpacing: 3) {
            GridRow {
                ForEach(["Parameter", "Reference", "Tolerance", "Sample", "Deviation", "Acceptance"], id: \.self) {
                    Text($0.uppercased()).font(.system(size: 7.5, weight: .semibold)).tracking(0.8).foregroundStyle(Self.muted)
                }
            }
            ForEach(r.rows) { row in
                let d = Metric.def(row.metric)
                let checked = row.tolerance != nil
                let (word, tint): (String, Color) = switch row.status {
                case .pass: ("PASS", Self.pass)
                case .fail: ("FAIL", Self.fail)
                case .missing: ("No data", Self.warn)
                case .info: ("—", Self.muted)
                }
                Rectangle().fill(Self.rule).frame(height: 0.5).gridCellUnsizedAxes(.horizontal)
                GridRow {
                    Text(QualityControl.label(row.metric)).font(.system(size: 9)).foregroundStyle(checked ? Self.ink : Self.muted)
                    Text(d.format(row.reference)).font(.system(size: 9.5).monospacedDigit())
                    Text(row.tolerance.map(QualityControl.toleranceText) ?? "not checked")
                        .font(.system(size: 9.5)).foregroundStyle(checked ? Self.ink : Self.muted)
                    Text(d.format(row.measured)).font(.system(size: 9.5).monospacedDigit())
                    Text(QualityControl.deviationText(row)).font(.system(size: 9.5).monospacedDigit())
                        .foregroundStyle(row.status == .fail ? Self.fail : Self.ink)
                    Text(word).font(.system(size: 9.5, weight: .semibold)).foregroundStyle(tint)
                }
                .foregroundStyle(checked ? Self.ink : Self.muted)
            }
        }
    }

    // MARK: comparison

    /// Up to four pickups fit one comparison page; more (up to ten) split it over two.
    var splitComparison: Bool { views.count > 4 }

    /// The capture whose curve the comparison plots: the bench capture when it has that curve, else the primary.
    /// Nil when the pickup has no such curve (an in-guitar capture has no unloaded response).
    func comparisonCapture(_ v: PickupView, _ kind: CurveKind) -> Capture? {
        let has: (Capture) -> Bool = { kind == .loaded ? $0.hasLoaded : $0.hasUnloaded }
        if let b = v.bench, has(b) { return b }
        if has(v.primary) { return v.primary }
        return nil
    }

    /// Above this many curves the comparison chart's peak labels pile up unreadably, so it leaves them off.
    static let maxComparisonPeakLabels = 5

    var comparison: some View {
        let kind: CurveKind = spec.sections.comparisonUnloaded ? .unloaded : .loaded
        let missing = views.filter { comparisonCapture($0, kind) == nil }.map(\.name)
        let labelPeaks = views.count - missing.count <= Self.maxComparisonPeakLabels
        return VStack(alignment: .leading, spacing: 16) {
            PageTitle("Comparison")
            legend
            VStack(alignment: .leading, spacing: 6) {
                SectionTitle(kind == .unloaded ? "Unloaded response, normalised at 1 kHz" : "Loaded response, normalised at 1 kHz")
                BodePlot(series: views.enumerated().compactMap { i, v in
                    guard let c = comparisonCapture(v, kind) else { return nil }
                    let ref = Curves.sample(c.data.freq, kind == .loaded ? c.data.loaded : c.data.unloaded, at: 1000) ?? 0
                    return BodeSeries(id: v.id, label: v.name, color: color(i), dashed: c.inGuitar,
                                      points: Curves.points(c.data, kind).map { Curves.Point(f: $0.f, db: $0.db - ref) })
                }, yLabel: "dB re 1 kHz", showLegend: false, curvePeaks: labelPeaks, zoomable: false)
                .frame(height: 250)
                if !missing.isEmpty {
                    Text("Not shown: \(missing.joined(separator: ", ")), measured only in the guitar, so there is no unloaded curve.")
                        .font(.system(size: 7.5)).foregroundStyle(Self.muted).fixedSize(horizontal: false, vertical: true)
                }
                if !labelPeaks {
                    Text("With more than \(Self.maxComparisonPeakLabels) pickups the peaks aren't labelled here: see the key figures.")
                        .font(.system(size: 7.5)).foregroundStyle(Self.muted).fixedSize(horizontal: false, vertical: true)
                }
            }
            HStack(alignment: .top, spacing: 20) {
                VStack(alignment: .leading, spacing: 6) {
                    SectionTitle("Tone DNA")
                    DnaRadar(entries: views.enumerated().map { i, v in .init(id: v.id, dna: v.dna, color: color(i), dashed: v.dnaSource == .estimated) },
                             labelColor: Self.muted)
                        .frame(width: 210, height: 170)
                    if views.contains(where: { $0.dnaSource == .estimated }) {
                        Text("Dashed: estimated by Pickup Lab from the measured response; not rated by the Tonefinder.")
                            .font(.system(size: 7.5)).foregroundStyle(Self.muted)
                            .frame(width: 210, alignment: .leading).fixedSize(horizontal: false, vertical: true)
                    }
                }
                if !splitComparison {
                    VStack(alignment: .leading, spacing: 6) {
                        SectionTitle("Key figures")
                        compareTable
                    }
                }
            }
            Spacer(minLength: 0)
        }
    }

    var comparisonFigures: some View {
        VStack(alignment: .leading, spacing: 16) {
            PageTitle("Comparison: key figures")
            compareTable
            Spacer(minLength: 0)
        }
    }

    /// Pickup names with their colours, five to a line.
    var legend: some View {
        let all = Array(views.enumerated())
        return VStack(alignment: .leading, spacing: 5) {
            ForEach(Array(stride(from: 0, to: all.count, by: 5)), id: \.self) { start in
                HStack(spacing: 16) {
                    ForEach(all[start..<min(start + 5, all.count)], id: \.offset) { i, v in
                        HStack(spacing: 5) { Circle().fill(color(i)).frame(width: 8); Text(v.name).font(.system(size: 10.5, weight: .medium)).foregroundStyle(Self.ink).lineLimit(2) }
                    }
                }
            }
        }
    }

    /// Pickups per key-figures table: more than this and the names and row labels no longer fit, so the table
    /// carries on in another block underneath.
    static let compareTableColumns = 5

    var compareTable: some View {
        let all = Array(views.enumerated())
        let chunks = stride(from: 0, to: all.count, by: Self.compareTableColumns).map { Array(all[$0..<min($0 + Self.compareTableColumns, all.count)]) }
        return VStack(alignment: .leading, spacing: 18) {
            ForEach(chunks.indices, id: \.self) { n in compareTable(chunks[n]) }
        }
    }

    private func compareTable(_ chunk: [(offset: Int, element: PickupView)]) -> some View {
        let keys: [MetricKey] = [.resistance20C, .inductanceH, .capacitancePf, .selfResonantHz, .loadedResonantHz, .loadedResonantPeakDb, .qLoaded]
        return Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 5) {
            GridRow {
                Text("")
                ForEach(chunk, id: \.offset) { i, v in
                    Text(v.name).font(.system(size: 8.5, weight: .semibold)).foregroundStyle(color(i)).lineLimit(2)
                }
            }
            ForEach(keys, id: \.self) { k in
                let d = Metric.def(k)
                GridRow {
                    Text(d.label).font(.system(size: 9)).foregroundStyle(Self.muted).fixedSize()
                    ForEach(chunk, id: \.offset) { _, v in Text(d.format(v.primary.metrics[k])).font(.system(size: 9.5).monospacedDigit()).foregroundStyle(Self.ink) }
                }
            }
            ForEach(DnaAxis.allCases) { a in
                GridRow {
                    Text(a.label).font(.system(size: 9)).foregroundStyle(Self.muted).fixedSize()
                    ForEach(chunk, id: \.offset) { _, v in Text("\(Int(v.dna[a]))").font(.system(size: 9.5).monospacedDigit()).foregroundStyle(Self.ink) }
                }
            }
        }
    }

    // MARK: load model

    var loadPage: some View {
        let l = config.load
        let toneDown = LoadParams(cablePf: l.cablePf, volumeKohm: l.volumeKohm, toneKohm: RlcModel.toneKnobToKohm(5, potKohm: l.toneKohm),
                                  toneCapNf: l.toneCapNf, ampInputKohm: l.ampInputKohm)
        return VStack(alignment: .leading, spacing: 14) {
            PageTitle("In a typical guitar")
            Text("Modelled from each pickup's measured resistance, inductance and capacitance with \(Int(l.cablePf)) pF of cable, \(Int(l.volumeKohm)) kΩ volume and \(Int(l.toneKohm)) kΩ tone pots, a \(LoadParams.microfarads(l.toneCapNf)) µF tone capacitor and a \(Int(l.ampInputKohm)) kΩ amp input. Solid lines: tone on 10. Dashed: tone on 5.")
                .font(.system(size: 10)).foregroundStyle(Self.muted).fixedSize(horizontal: false, vertical: true)
            legend
            let sims = views.enumerated().flatMap { i, v -> [BodeSeries] in
                let c = v.bench ?? v.primary
                var out: [BodeSeries] = []
                if let a = RlcModel.simulate(c, load: l) { out.append(BodeSeries(id: v.id + "10", label: v.name, color: color(i), points: a.points)) }
                if let b = RlcModel.simulate(c, load: toneDown) { out.append(BodeSeries(id: v.id + "5", label: v.name + " (tone 5)", color: color(i), dashed: true, points: b.points)) }
                return out
            }
            BodePlot(series: sims, yLabel: "dB (modelled)", showLegend: false, zoomable: false).frame(height: 300)
            Grid(alignment: .leading, horizontalSpacing: 20, verticalSpacing: 5) {
                GridRow {
                    Text("Pickup"); Text("Peak, tone 10"); Text("Peak, tone 5")
                }
                .font(.system(size: 9, weight: .semibold)).foregroundStyle(Self.muted)
                ForEach(Array(views.enumerated()), id: \.offset) { i, v in
                    let c = v.bench ?? v.primary
                    let a = RlcModel.simulate(c, load: l), b = RlcModel.simulate(c, load: toneDown)
                    GridRow {
                        Text(v.name).foregroundStyle(color(i))
                        Text(a.map { "\(Fmt.hz($0.peakHz))  \(Fmt.db($0.peakDb))" } ?? "—")
                        Text(b.map { "\(Fmt.hz($0.peakHz))  \(Fmt.db($0.peakDb))" } ?? "—")
                    }
                    .font(.system(size: 10).monospacedDigit())
                }
            }
            .foregroundStyle(Self.ink)
            Spacer(minLength: 0)
        }
    }

    // MARK: glossary

    var glossary: some View {
        VStack(alignment: .leading, spacing: 10) {
            PageTitle("Reading this report")
            ForEach(Self.terms, id: \.0) { t, d in
                VStack(alignment: .leading, spacing: 2) {
                    Text(t).font(.system(size: 10.5, weight: .semibold)).foregroundStyle(Self.ink)
                    Text(d).font(.system(size: 9.5)).foregroundStyle(Self.muted).fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: 0)
            if !config.reportSignOff.isEmpty {
                Text(config.reportSignOff).font(.system(size: 11, design: .serif)).italic().foregroundStyle(Self.muted)
            }
        }
    }

    static let terms: [(String, String)] = [
        ("DC resistance", "Resistance of the coil, corrected to 20 °C. A rough guide to output and wire length, but it depends on wire gauge, so compare it alongside inductance."),
        ("Inductance (L)", "The main driver of output and of where the resonant peak sits. Higher inductance usually means more output, more mids and a lower, warmer peak."),
        ("Capacitance (C)", "The coil's own winding capacitance. Together with inductance it sets the natural resonance."),
        ("Resonant frequency", "The frequency where the response peaks. Unloaded is the pickup on its own. Loaded includes a cable and amp style load, and is closest to what you hear. A lower peak sounds warmer; a higher one sounds brighter and more open."),
        ("Peak (dB) and Q", "How tall and narrow the resonant peak is. A pronounced peak adds presence and bite; a flatter one sounds smoother."),
        ("In-guitar capture", "Measured with the pickup installed in the guitar, through its own pots and wiring. Always loaded, so no unloaded curve is shown."),
        ("Tone DNA", "Five 0–100 ratings from the Tonefinder analyser: Brightness, Clarity, Compression, Attack and Body. Where the Tonefinder left them blank, Pickup Lab estimates them from the measured response. Estimates are marked as such, drawn dashed, and are not Tonefinder ratings."),
        ("Test integrity", "Self-checks recorded by the analyser during the measurement, such as fit confidence and signal level."),
    ]
}

struct ReportPage<Content: View>: View {
    var number: Int
    /// 0 leaves out the page number.
    var total: Int
    var footer: String
    @ViewBuilder var content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Rectangle().fill(Theme.gold).frame(height: 3)
            content
                .padding(.horizontal, 40)
                .padding(.top, 28)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            HStack {
                Text(footer).lineLimit(1)
                Spacer()
                if total > 0 { Text("\(number) / \(total)").monospacedDigit() }
            }
            .font(.system(size: 8))
            .foregroundStyle(ReportDocument.muted)
            .padding(.horizontal, 40)
            .padding(.vertical, 16)
            .overlay(alignment: .top) { Rectangle().fill(ReportDocument.rule).frame(height: 0.5).padding(.horizontal, 40) }
        }
        .background(.white)
        .environment(\.colorScheme, .light)
    }
}

struct PageTitle: View {
    var text: String
    init(_ t: String) { text = t }
    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(text).font(.system(size: 22, weight: .semibold, design: .serif)).foregroundStyle(ReportDocument.ink)
            Rectangle().fill(Theme.gold).frame(width: 40, height: 1.5)
        }
    }
}

struct SectionTitle: View {
    var text: String
    init(_ t: String) { text = t }
    var body: some View {
        Text(text.uppercased()).font(.system(size: 8.5, weight: .bold)).tracking(1.2).foregroundStyle(ReportDocument.accent)
    }
}

struct SpecTable: View {
    var rows: [(String, String)]
    var columns = 1
    var body: some View {
        let per = Int((Double(rows.count) / Double(columns)).rounded(.up))
        HStack(alignment: .top, spacing: 24) {
            ForEach(0..<columns, id: \.self) { col in
                Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 4) {
                    ForEach(Array(rows.dropFirst(col * per).prefix(per).enumerated()), id: \.offset) { _, r in
                        GridRow {
                            Text(r.0).font(.system(size: 9)).foregroundStyle(ReportDocument.muted)
                            Text(r.1).font(.system(size: 9.5, weight: .medium).monospacedDigit()).foregroundStyle(ReportDocument.ink)
                        }
                        Rectangle().fill(ReportDocument.rule).frame(height: 0.5).gridCellUnsizedAxes(.horizontal)
                    }
                }
            }
        }
    }
}

/// Resonance, peak boost and Q for the unloaded and loaded bench response (and in-guitar, if captured),
/// with DC resistance and inductance underneath.
struct KeyFiguresTable: View {
    var view: PickupView

    struct Column { var title: String; var hz: Double?; var db: Double?; var q: Double? }

    var columns: [Column] {
        var cols: [Column] = []
        if let b = view.bench {
            cols.append(Column(title: "Unloaded", hz: b.metrics.selfResonantHz, db: b.metrics.selfResonantPeakDb, q: b.metrics.qUnloaded))
            cols.append(Column(title: "Loaded", hz: b.metrics.loadedResonantHz, db: b.metrics.loadedResonantPeakDb, q: b.metrics.qLoaded))
        }
        if let g = view.inGuitar {
            cols.append(Column(title: "In guitar", hz: g.metrics.loadedResonantHz, db: g.metrics.loadedResonantPeakDb, q: g.metrics.qLoaded))
        }
        return cols
    }

    /// DC and inductance come from the bench capture when there is one.
    var source: Capture { view.bench ?? view.primary }

    /// The measured DC value has no metric definition of its own, so it borrows the 20 °C one (same unit).
    func fmt(_ k: MetricKey, _ v: Double?) -> String {
        guard v != nil else { return "—" }
        return Metric.def(k == .resistance ? .resistance20C : k).format(v)
    }

    var body: some View {
        let cols = columns
        let m = source.metrics
        VStack(alignment: .leading, spacing: 8) {
            Grid(alignment: .leading, horizontalSpacing: 22, verticalSpacing: 4) {
                GridRow {
                    Text("")
                    ForEach(cols.indices, id: \.self) { i in
                        Text(cols[i].title.uppercased()).font(.system(size: 8, weight: .bold)).tracking(1).foregroundStyle(ReportDocument.muted)
                    }
                }
                rule
                line("Resonant peak", cols.map { fmt(.loadedResonantHz, $0.hz) })
                rule
                line("Peak boost", cols.map { fmt(.loadedResonantPeakDb, $0.db) })
                rule
                line("Q", cols.map { fmt(.qLoaded, $0.q) })
                rule
            }
            HStack(spacing: 22) {
                figure("DC resistance", fmt(.resistance, m.resistance))
                if m.resistance20C != nil { figure("DC at 20 °C", fmt(.resistance20C, m.resistance20C)) }
                figure("Inductance", fmt(.inductanceH, m.inductanceH))
            }
        }
    }

    var rule: some View { Rectangle().fill(ReportDocument.rule).frame(height: 0.5).gridCellUnsizedAxes(.horizontal) }

    func line(_ label: String, _ values: [String]) -> some View {
        GridRow {
            Text(label).font(.system(size: 9)).foregroundStyle(ReportDocument.muted)
            ForEach(values.indices, id: \.self) { i in
                Text(values[i]).font(.system(size: 10, weight: .medium).monospacedDigit()).foregroundStyle(ReportDocument.ink)
            }
        }
    }

    func figure(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 1) {
            Text(label.uppercased()).font(.system(size: 7.5, weight: .semibold)).tracking(1).foregroundStyle(ReportDocument.muted)
            Text(value).font(.system(size: 11, weight: .semibold).monospacedDigit()).foregroundStyle(ReportDocument.ink)
        }
    }
}
