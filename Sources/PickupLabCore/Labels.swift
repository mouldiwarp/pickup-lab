import Foundation

// MARK: - Labels
//
// Box labels with a QR code on printed label sheets, one per pickup, and what a measurement certificate shows.
// Sheet positions, label text and QR text are pinned for both apps by shared/golden/labels.json.

/// A sheet of labels, in millimetres. The grid is centred on the page, as on every sheet listed here.
public struct LabelSheet: Sendable, Hashable, Identifiable {
    /// Kept in the app's settings, so it never changes.
    public var id: String
    /// Avery's product number. Many other makers print it on their packs as "compatible with".
    public var product: String
    public var paper: AppConfig.Paper
    public var width: Double
    public var height: Double
    public var columns: Int
    public var rows: Int
    /// Space between columns. Rows always touch.
    public var gap: Double

    public var perPage: Int { columns * rows }
    public var pageWidth: Double { paper == .a4 ? 210 : 215.9 }
    public var pageHeight: Double { paper == .a4 ? 297 : 279.4 }

    /// "63.5 × 38.1 mm", or "2⅝ × 1 in" on US Letter.
    public var size: String {
        paper == .a4 ? "\(Self.short(width)) × \(Self.short(height)) mm" : "\(Self.inches(width)) × \(Self.inches(height)) in"
    }
    /// "Avery L7160: 63.5 × 38.1 mm, 21 per sheet"
    public var name: String { "Avery \(product): \(size), \(perPage) per sheet" }

    /// The top left corner of a label, counting along each row from 0.
    public func position(_ i: Int) -> (x: Double, y: Double) {
        ((pageWidth - Double(columns) * width - Double(columns - 1) * gap) / 2 + Double(i % columns) * (width + gap),
         (pageHeight - Double(rows) * height) / 2 + Double(i / columns) * height)
    }

    static func a4(_ id: String, _ product: String, _ w: Double, _ h: Double, _ c: Int, _ r: Int, _ gap: Double) -> LabelSheet {
        LabelSheet(id: id, product: product, paper: .a4, width: w, height: h, columns: c, rows: r, gap: gap)
    }
    static func letter(_ product: String, _ w: Double, _ h: Double, _ c: Int, _ r: Int, _ gap: Double) -> LabelSheet {
        LabelSheet(id: "avery-\(product)", product: product, paper: .letter, width: w * 25.4, height: h * 25.4, columns: c, rows: r, gap: gap * 25.4)
    }

    /// The A4 ids are the ones Tonefinder's 3.0.x builds save. Smallest labels first.
    public static let all: [LabelSheet] = [
        a4("63x34", "L7159", 63.5, 33.9, 3, 8, 2.54),
        a4("63x38", "L7160", 63.5, 38.1, 3, 7, 2.54),
        a4("70x37", "3474", 70, 37, 3, 8, 0),
        a4("63x47", "L7161", 63.5, 46.6, 3, 6, 2.54),
        a4("99x34", "L7162", 99.1, 33.9, 2, 8, 2.5),
        a4("99x38", "L7163", 99.1, 38.1, 2, 7, 2.5),
        a4("99x57", "L7173", 99.1, 57, 2, 5, 2.5),
        a4("105x57", "3425", 105, 57, 2, 5, 0),
        a4("99x67", "L7165", 99.1, 67.7, 2, 4, 2.5),
        letter("5160", 2.625, 1, 3, 10, 0.125),
        letter("5161", 4, 1, 2, 10, 0.1875),
        letter("5162", 4, 4.0 / 3, 2, 7, 0.1875),
        letter("5163", 4, 2, 2, 5, 0.1875),
        letter("5164", 4, 10.0 / 3, 2, 3, 0.1875),
    ]
    public static func standard(_ paper: AppConfig.Paper) -> LabelSheet { find(paper == .a4 ? "63x38" : "avery-5163") }
    public static func find(_ id: String) -> LabelSheet { all.first { $0.id == id } ?? all[1] }

    static func short(_ v: Double) -> String { v == v.rounded() ? String(Int(v)) : String(format: "%.1f", v) }
    static func inches(_ mm: Double) -> String {
        let eighths = mm / 25.4
        let whole = Int(eighths + 0.001)
        let part = eighths - Double(whole)
        let fraction = [(0.0, ""), (1.0 / 3, "⅓"), (0.625, "⅝")].min { abs($0.0 - part) < abs($1.0 - part) }!.1
        return "\(whole)\(fraction)"
    }
}

/// How labels are placed on their sheets.
public struct LabelLayout: Sendable, Hashable {
    public var sheet: LabelSheet
    /// The first free label on a part-used sheet, from 1.
    public var first: Int
    public var copies: Int
    /// Printer adjustment in millimetres: right and down.
    public var offsetX: Double
    public var offsetY: Double
    public var outlines: Bool
    public static let maxCopies = 5
    public static let maxOffset = 20.0

    public init(sheet: LabelSheet, first: Int = 1, copies: Int = 1, offsetX: Double = 0, offsetY: Double = 0, outlines: Bool = false) {
        self.sheet = sheet
        self.first = min(max(first, 1), sheet.perPage)
        self.copies = min(max(copies, 1), Self.maxCopies)
        self.offsetX = offsetX; self.offsetY = offsetY; self.outlines = outlines
    }

    public func pageCount(_ labels: Int) -> Int {
        labels == 0 ? 0 : (first - 1 + labels * copies + sheet.perPage - 1) / sheet.perPage
    }
    /// Which label goes in a place on a page (both from 0). Nil where the sheet stays empty.
    public func label(page: Int, place: Int, of labels: Int) -> Int? {
        let n = page * sheet.perPage + place - (first - 1)
        return n >= 0 && n < labels * copies ? n / copies : nil
    }
}

/// What one pickup's label says.
public struct PickupLabel: Sendable, Identifiable {
    public var view: PickupView
    public var serial: String
    public var model: String
    public var company: String
    public var id: String { view.id }

    public init(view: PickupView, serial: String, model: String, company: String) {
        self.view = view; self.serial = serial; self.model = model; self.company = company
    }

    /// The bench measurement when there is one.
    public var measured: Capture { view.bench ?? view.primary }

    /// The model, else type and position, else the pickup's name. Empty when that would repeat the serial number.
    public var title: String {
        if !model.isEmpty { return model }
        let t = [view.field("pickupType"), view.field("position")].filter { !$0.isEmpty }.joined(separator: " · ")
        if !t.isEmpty { return t }
        return view.name == serial ? "" : view.name
    }
    public var resistance: String? { value(measured.metrics.resistance20C ?? measured.metrics.resistance, .resistance20C) }
    public var inductance: String? { value(measured.metrics.inductanceH, .inductanceH) }
    public var loadedPeak: String? { value(measured.metrics.loadedResonantHz, .loadedResonantHz) }
    /// "2026-12-23", local time.
    public var date: String { ISO.date(measured.sortDate).map { String(ISO.fileStamp($0).prefix(10)) } ?? "" }

    /// The most a version 10 code holds with medium error correction. Bigger codes get too fine for a small label.
    public static let maxQrBytes = 213

    /// Plain text, one line each, so any phone shows it without an app or a website.
    public var qrText: String {
        func clip(_ s: String) -> String { String(s.prefix(60)) }
        func plain(_ s: String) -> String {
            s.replacingOccurrences(of: "Ω", with: "Ohm").replacingOccurrences(of: "−", with: "-")
                .replacingOccurrences(of: "\u{a0}", with: " ").replacingOccurrences(of: "\u{202f}", with: " ")
        }
        var lines = ["Serial number " + clip(serial), clip(title), clip(company),
                     resistance.map { "Resistance " + plain($0) } ?? "", inductance.map { "Inductance " + plain($0) } ?? "",
                     loadedPeak.map { "Loaded peak " + plain($0) } ?? "", date.isEmpty ? "" : "Measured " + date].filter { !$0.isEmpty }
        while lines.count > 1, lines.joined(separator: "\n").utf8.count > Self.maxQrBytes { lines.removeLast() }
        return lines.joined(separator: "\n")
    }

    private func value(_ v: Double?, _ k: MetricKey) -> String? { v == nil ? nil : Metric.def(k).format(v) }

    /// The serial number suggested for a pickup: its own, else its place in a batch ("STRAT_002", also when a retest
    /// "STRAT_002_R2" was the measurement that counted), else its name.
    public static func suggestedSerial(_ v: PickupView, _ library: Library) -> String {
        if !v.pickup.serial.isEmpty { return v.pickup.serial }
        let batch = library.batchOfPickup[v.id].flatMap { library.batch($0) }
        return batch?.units.first { $0.last?.pickupId == v.id }?.name ?? v.name
    }
}
