import AppKit
import CoreImage.CIFilterBuiltins
import PickupLabCore
import SwiftUI

/// A QR code as a grid of squares, so it prints sharp at any size.
struct QrMatrix {
    var size: Int
    private var dark: [Bool]
    subscript(row: Int, column: Int) -> Bool { dark[row * size + column] }

    /// Medium error correction: still reads with about 15 % of it damaged.
    init?(_ text: String) {
        let f = CIFilter.qrCodeGenerator()
        f.message = Data(text.utf8)
        f.correctionLevel = "M"
        guard let image = f.outputImage else { return nil }
        let w = Int(image.extent.width), h = Int(image.extent.height)
        var px = [UInt8](repeating: 255, count: w * h)
        CIContext(options: [.workingColorSpace: NSNull()])
            .render(image, toBitmap: &px, rowBytes: w, bounds: image.extent, format: .R8, colorSpace: nil)
        // Core Image adds a border of its own: keep the code only.
        let rows = (0..<h).filter { r in (0..<w).contains { px[r * w + $0] < 128 } }
        guard let top = rows.first, let bottom = rows.last, let left = (0..<w).first(where: { c in rows.contains { px[$0 * w + c] < 128 } }) else { return nil }
        size = bottom - top + 1
        guard size >= 21, left + size <= w else { return nil }
        dark = []
        for r in 0..<size { for c in 0..<size { dark.append(px[(top + r) * w + left + c] < 128) } }
    }
}

struct QrView: View {
    var text: String
    /// Clear border, in squares. The label around it is white as well.
    static let quiet = 2
    var body: some View {
        if let m = QrMatrix(text) {
            GeometryReader { g in
                let u = min(g.size.width, g.size.height) / CGFloat(m.size + 2 * Self.quiet)
                Path { p in
                    for r in 0..<m.size {
                        var c = 0
                        while c < m.size {
                            let start = c
                            while c < m.size, m[r, c] { c += 1 }
                            if c > start { p.addRect(CGRect(x: CGFloat(start + Self.quiet) * u, y: CGFloat(r + Self.quiet) * u, width: CGFloat(c - start) * u, height: u)) }
                            c += 1
                        }
                    }
                }
                .fill(.black)
            }
            .aspectRatio(1, contentMode: .fit)
        }
    }
}

/// One printed sheet of labels.
struct LabelPage: View {
    var labels: [PickupLabel]
    var layout: LabelLayout
    var logo: NSImage?
    var page: Int
    static let mm = 72 / 25.4

    var body: some View {
        let s = layout.sheet
        ZStack(alignment: .topLeading) {
            Color.white
            ForEach(0..<s.perPage, id: \.self) { place in
                let at = s.position(place)
                ZStack {
                    if let i = layout.label(page: page, place: place, of: labels.count) {
                        LabelCell(label: labels[i], logo: logo, size: CGSize(width: s.width * Self.mm, height: s.height * Self.mm))
                    }
                    if layout.outlines { Rectangle().stroke(ReportDocument.muted, lineWidth: 0.5) }
                }
                .frame(width: s.width * Self.mm, height: s.height * Self.mm)
                .clipped()
                .offset(x: (at.x + layout.offsetX) * Self.mm, y: (at.y + layout.offsetY) * Self.mm)
            }
        }
        .environment(\.colorScheme, .light)
    }

    static func pages(_ labels: [PickupLabel], _ layout: LabelLayout, logo: NSImage?) -> [AnyView] {
        (0..<layout.pageCount(labels.count)).map { AnyView(LabelPage(labels: labels, layout: layout, logo: logo, page: $0)) }
    }
}

/// One label: words on the left as large as they fit, the QR code on the right.
struct LabelCell: View {
    var label: PickupLabel
    var logo: NSImage?
    var size: CGSize

    struct Line { var text: String; var size: CGFloat; var weight: NSFont.Weight; var colour: Color; var rows = 1; var gap: CGFloat }

    var body: some View {
        // Labels an inch tall can't spare a wide border.
        let pad = (size.height < 90 ? 2.5 : 4) * LabelPage.mm
        let qr = min(size.height - 2 * pad, size.width * 0.38)
        let room = CGSize(width: size.width - 2 * pad - qr - 3 * LabelPage.mm, height: size.height - 2 * pad)
        let scale = fit(room)
        HStack(spacing: 3 * LabelPage.mm) {
            VStack(alignment: .leading, spacing: 0) {
                if let logo { Image(nsImage: logo).resizable().scaledToFit().frame(maxWidth: room.width, maxHeight: 18 * scale, alignment: .leading) }
                ForEach(Array(lines(scale).enumerated()), id: \.offset) { _, l in
                    Text(l.text).font(Font(NSFont.systemFont(ofSize: l.size, weight: l.weight) as CTFont)).foregroundStyle(l.colour)
                        .lineLimit(l.rows).minimumScaleFactor(0.5).padding(.top, l.gap)
                }
            }
            .frame(width: room.width, height: room.height, alignment: .leading)
            QrView(text: label.qrText).frame(width: qr, height: qr)
        }
        .padding(pad)
    }

    func lines(_ s: CGFloat) -> [Line] {
        var out: [Line] = []
        func add(_ t: String?, _ size: CGFloat, _ w: NSFont.Weight = .regular, _ c: Color = ReportDocument.ink, rows: Int = 1, gap: CGFloat = 0) {
            if let t, !t.isEmpty { out.append(Line(text: t, size: size * s, weight: w, colour: c, rows: rows, gap: out.isEmpty && logo == nil ? 0 : gap * s)) }
        }
        if logo == nil { add(label.company.uppercased(), 6.5, .bold, ReportDocument.accent) }
        add(label.title, 8.5, .semibold, rows: 2, gap: 2)
        add("SERIAL", 5, .semibold, ReportDocument.muted, gap: 2)
        add(label.serial, 11, .bold)
        add([label.resistance, label.inductance].compactMap { $0 }.joined(separator: "  ·  "), 7, gap: 2)
        add(label.loadedPeak.map { "Loaded peak \($0)" }, 7)
        add(label.date.isEmpty ? nil : "Measured \(label.date)", 6, .regular, ReportDocument.muted)
        return out
    }

    /// The largest text that fits, from 1.7 times normal down to 0.6.
    func fit(_ room: CGSize) -> CGFloat {
        for step in stride(from: 34, to: 12, by: -1) {
            let s = CGFloat(step) / 20
            var height = logo == nil ? 0 : 18 * s
            var fits = true
            for l in lines(s) {
                let font = NSFont.systemFont(ofSize: l.size, weight: l.weight)
                let wide = (l.text as NSString).size(withAttributes: [.font: font])
                let rows = min(l.rows, Int((wide.width / room.width).rounded(.up)))
                if wide.width > room.width * CGFloat(l.rows) * (l.rows > 1 ? 0.9 : 1) { fits = false }
                height += l.gap + CGFloat(max(rows, 1)) * wide.height
            }
            if fits, height <= room.height { return s }
        }
        return 0.6
    }
}

/// A measurement certificate: one page for one pickup, to go in its box.
struct CertificatePage: View {
    var label: PickupLabel
    var config: AppConfig
    var logo: NSImage?
    var range: ClosedRange<Double>?
    var construction: Bool

    var body: some View {
        let v = label.view
        let doc = ReportDocument(spec: ReportSpec(pickupIds: []), views: [v], config: config)
        VStack(alignment: .leading, spacing: 18) {
            HStack(alignment: .top) {
                VStack(alignment: .leading, spacing: 14) {
                    if let logo { Image(nsImage: logo).resizable().scaledToFit().frame(maxWidth: 190, maxHeight: 54, alignment: .leading) }
                    else if !label.company.isEmpty {
                        Text(label.company.uppercased()).font(.system(size: 15, weight: .light, design: .serif)).tracking(3).foregroundStyle(ReportDocument.accent)
                    }
                    PageTitle("Measurement certificate")
                    Grid(alignment: .leading, horizontalSpacing: 22, verticalSpacing: 7) {
                        doc.row("Serial", label.serial)
                        doc.row("Pickup", label.title)
                        doc.row("Measured", Fmt.day(label.measured.sortDate) + (label.measured.inGuitar ? ", in the guitar" : ", on the bench"))
                    }
                }
                Spacer()
                VStack(spacing: 4) {
                    QrView(text: label.qrText).frame(width: 104, height: 104)
                    Text("Scan for these figures").font(.system(size: 7)).foregroundStyle(ReportDocument.muted)
                }
            }
            VStack(alignment: .leading, spacing: 6) {
                SectionTitle("Frequency response")
                BodePlot(series: doc.printSeries(v, 0), fMin: Library.pickupChartMinHz, showLegend: true, yDomain: range, zoomable: false)
                    .frame(height: doc.pickupChartHeight).environment(\.colorScheme, .light)
            }
            VStack(alignment: .leading, spacing: 6) {
                SectionTitle("Key figures")
                KeyFiguresTable(view: v)
            }
            if construction {
                let rows = v.visibleFields.filter { !$0.value.isEmpty }.map { ($0.label, $0.value) }
                if !rows.isEmpty {
                    VStack(alignment: .leading, spacing: 6) { SectionTitle("Construction"); SpecTable(rows: rows, columns: 2) }
                }
            }
            Spacer(minLength: 0)
            if !config.reportSignOff.isEmpty {
                Text(config.reportSignOff).font(.system(size: 11, design: .serif)).italic().foregroundStyle(ReportDocument.muted)
            }
        }
        .padding(.bottom, 14)
    }

    static func pages(_ labels: [PickupLabel], _ config: AppConfig, logo: NSImage?, range: ClosedRange<Double>?, construction: Bool) -> [AnyView] {
        labels.map { l in
            let footer = [config.companyName, config.reportFooter, "Serial \(l.serial)"].filter { !$0.isEmpty }.joined(separator: "  ·  ")
            // Each certificate goes in its own box, so it isn't numbered within the file.
            return AnyView(ReportPage(number: 1, total: 0, footer: footer) {
                CertificatePage(label: l, config: config, logo: logo, range: range, construction: construction)
            })
        }
    }
}
