import PickupLabCore
import SwiftUI

/// A sortable cell value. Numbers sort numerically, text in Finder order ("Coil 2" before "Coil 10",
/// case ignored), and blanks always go to the bottom whichever way you sort, like a spreadsheet.
nonisolated enum SortValue: Comparable, Sendable {
    case number(Double)
    case text(String)
    case blank

    init(_ d: Double?) { self = d.map { $0.isFinite ? .number($0) : .blank } ?? .blank }

    init(_ s: String?) {
        let t = (s ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        self = t.isEmpty || t == "—" ? .blank : .text(t)
    }

    var isBlank: Bool { if case .blank = self { true } else { false } }

    func compare(_ o: SortValue) -> ComparisonResult {
        switch (self, o) {
        case let (.number(a), .number(b)): a < b ? .orderedAscending : a > b ? .orderedDescending : .orderedSame
        case let (.text(a), .text(b)): a.localizedStandardCompare(b)
        case (.number, .text): .orderedAscending
        case (.text, .number): .orderedDescending
        case (.blank, .blank): .orderedSame
        case (.blank, _): .orderedDescending
        case (_, .blank): .orderedAscending
        }
    }

    static func < (a: SortValue, b: SortValue) -> Bool { a.compare(b) == .orderedAscending }
}

extension Array {
    /// Sorts by a table's sort order (first comparator wins, later ones break ties, like Excel's
    /// "then by"). Blanks stay at the bottom in both directions; `tieBreak` settles the rest.
    func sorted(using order: [KeyPathComparator<Element>], tieBreak: (Element, Element) -> Bool) -> [Element] {
        sorted { x, y in
            for c in order {
                guard let a = x[keyPath: c.keyPath] as? SortValue, let b = y[keyPath: c.keyPath] as? SortValue else { continue }
                if a.isBlank != b.isBlank { return b.isBlank }
                let r = a.compare(b)
                if r == .orderedSame { continue }
                return (r == .orderedAscending) == (c.order == .forward)
            }
            return tieBreak(x, y)
        }
    }
}

extension PickupView {
    /// Sort value for a column or sort key. Keys:
    /// name, status, captured, changed, type, captures, maker, model, serial, guitar, tags,
    /// m.<MetricKey> (from the pickup's main capture), dna.<axis>, f.<construction field id>.
    nonisolated subscript(sortKey key: String) -> SortValue {
        if key.hasPrefix("m."), let k = MetricKey(rawValue: String(key.dropFirst(2))) {
            return SortValue(primary.metrics[k] ?? (k == .resistance20C ? primary.metrics.resistance : nil))
        }
        if key.hasPrefix("dna.") {
            switch key.dropFirst(4) {
            case "brightness": return SortValue(dna.brightness)
            case "clarity": return SortValue(dna.clarity)
            case "compression": return SortValue(dna.compression)
            case "attack": return SortValue(dna.attack)
            case "body": return SortValue(dna.body)
            default: return .blank
            }
        }
        if key.hasPrefix("f.") { return SortValue(field(String(key.dropFirst(2)))) }
        switch key {
        case "name": return SortValue(name)
        case "status": return .number(Double(PickupStatus.allCases.firstIndex(of: pickup.effectiveStatus) ?? 0))
        case "captured": return SortValue(primary.sortDate)
        case "changed": return SortValue(pickup.updatedAt)
        case "type": return SortValue([field("pickupType"), field("position")].filter { !$0.isEmpty }.joined(separator: " · "))
        case "captures": return SortValue(captures.map(\.fileName).joined(separator: ", "))
        case "maker": return SortValue(pickup.maker)
        case "model": return SortValue(pickup.model)
        case "serial": return SortValue(pickup.serial)
        case "guitar": return SortValue(pickup.guitar)
        case "tags": return SortValue(pickup.tags.joined(separator: ", "))
        default: return .blank
        }
    }
}

/// Sort choices for the card grids (Library), where there are no column headers to click.
struct PickupSortKey: Identifiable, Hashable {
    var id: String
    var label: String
    /// Sort highest/newest first when this key is picked.
    var descendingByDefault: Bool
    /// Value shown on cards when sorting by this key, if the card doesn't already show it.
    var cardLabel: String? = nil

    static let general: [PickupSortKey] = [
        .init(id: "captured", label: "Date captured", descendingByDefault: true),
        .init(id: "name", label: "Name", descendingByDefault: false),
        .init(id: "f.pickupType", label: "Pickup type", descendingByDefault: false),
        .init(id: "f.position", label: "Position", descendingByDefault: false),
        .init(id: "f.magnetType", label: "Magnet", descendingByDefault: false),
        .init(id: "f.wireAWG", label: "Wire gauge", descendingByDefault: false),
        .init(id: "maker", label: "Maker", descendingByDefault: false),
    ]

    static let measured: [PickupSortKey] = [
        .init(id: "m.resistance20C", label: "DC resistance", descendingByDefault: true),
        .init(id: "m.inductanceH", label: "Inductance", descendingByDefault: true),
        .init(id: "m.capacitancePf", label: "Self capacitance", descendingByDefault: true, cardLabel: "C"),
        .init(id: "m.loadedResonantHz", label: "Loaded resonance", descendingByDefault: true),
        .init(id: "m.loadedResonantPeakDb", label: "Loaded peak level", descendingByDefault: true, cardLabel: "Peak"),
        .init(id: "m.qLoaded", label: "Loaded Q", descendingByDefault: true, cardLabel: "Q"),
        .init(id: "m.selfResonantHz", label: "Unloaded resonance", descendingByDefault: true, cardLabel: "f unloaded"),
        .init(id: "m.qUnloaded", label: "Unloaded Q", descendingByDefault: true, cardLabel: "Q unloaded"),
        .init(id: "m.gauss", label: "Magnet strength", descendingByDefault: true, cardLabel: "Gauss"),
    ]

    static let toneDna: [PickupSortKey] = ["Brightness", "Clarity", "Compression", "Attack", "Body"].map {
        .init(id: "dna.\($0.lowercased())", label: $0, descendingByDefault: true, cardLabel: $0)
    }

    static let all = general + measured + toneDna
    static func find(_ id: String) -> PickupSortKey { all.first { $0.id == id } ?? general[0] }

    /// The value to show on a card when sorting by this key.
    func cardValue(_ v: PickupView) -> String? {
        guard let cardLabel else { return nil }
        if id.hasPrefix("dna.") {
            guard case let .number(d) = v[sortKey: id] else { return "—" }
            return "\(Int(d.rounded()))\(v.dnaSource == .estimated ? " est." : "")"
        }
        guard id.hasPrefix("m."), let k = MetricKey(rawValue: String(id.dropFirst(2))) else { return nil }
        let value = v.primary.metrics[k]
        return value == nil ? "—" : Metric.def(k).format(value)
    }
}

/// Column header-style sort control for card grids: pick a key, then flip the direction.
struct PickupSortMenu: View {
    @Binding var key: String
    @Binding var ascending: Bool

    var body: some View {
        HStack(spacing: 2) {
            Menu {
                Picker("Sort by", selection: Binding(get: { key }, set: { new in
                    key = new
                    ascending = !PickupSortKey.find(new).descendingByDefault
                })) {
                    ForEach(PickupSortKey.general) { Text($0.label).tag($0.id) }
                    Divider()
                    ForEach(PickupSortKey.measured) { Text($0.label).tag($0.id) }
                    Divider()
                    ForEach(PickupSortKey.toneDna) { Text("Tone DNA: \($0.label)").tag($0.id) }
                }
                .pickerStyle(.inline)
            } label: {
                Label("Sort: \(PickupSortKey.find(key).label)", systemImage: "arrow.up.arrow.down")
                    .labelStyle(.titleAndIcon)
            }
            .fixedSize()
            .help(Tips.librarySort)
            Button { ascending.toggle() } label: {
                Image(systemName: ascending ? "arrow.up" : "arrow.down")
            }
            .help(ascending ? Tips.librarySortAscending : Tips.librarySortDescending)
        }
    }
}
