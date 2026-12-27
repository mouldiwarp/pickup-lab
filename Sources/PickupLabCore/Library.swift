import Foundation

/// One physical pickup as the UI sees it: its captures, effective construction fields and Tone DNA.
public struct PickupView: Sendable, Identifiable, Hashable {
    public var pickup: Pickup
    public var captures: [Capture] // newest first
    public var primary: Capture // latest bench capture, else latest in-guitar
    public var bench: Capture?
    public var inGuitar: Capture?
    public var fields: [ResolvedField]
    public var dna: ToneDna
    public var dnaSource: DnaSource

    public var id: String { pickup.id }
    public var name: String { pickup.name }
    /// Construction fields shown in the app (hidden ones stay in the database).
    public var visibleFields: [ResolvedField] { fields.filter { !$0.hidden } }
    public func field(_ id: String) -> String { fields.first { $0.id == id }?.value ?? "" }
    public var hasInGuitar: Bool { inGuitar != nil }
    public var hasBench: Bool { bench != nil }

    public static func == (a: PickupView, b: PickupView) -> Bool { a.pickup == b.pickup && a.primary.id == b.primary.id && a.dna == b.dna }
    public func hash(into h: inout Hasher) { h.combine(pickup.id) }
}

/// Everything loaded from disk plus derived analysis. Immutable snapshot; rebuilt after each change.
public struct Library: Sendable {
    public var captures: [Capture]
    public var pickups: [Pickup]
    public var options: OptionsConfig
    public var syncLog: [SyncLogEntry]
    public var model: DnaModel
    public var dna: [String: EffectiveDna] // by capture id
    /// Active pickups only: what the library, compare, explore tools and reports use.
    public var views: [PickupView]
    /// Every pickup with captures, including hidden and archived ones.
    public var allViews: [PickupView]
    /// Newest first.
    public var batches: [BatchView]
    /// Pickups measured in a batch, with that batch's id (the latest, if there are several). A batch's master isn't
    /// one of them, even if it was itself measured in an earlier batch.
    public var batchOfPickup: [String: String]
    public var suggestions: [GroupSuggestion]
    /// Shared dB scale for measured response charts, so every pickup is drawn on the same axis.
    public var responseRange: ClosedRange<Double>

    public static let empty = Library(captures: [], pickups: [], options: Options.defaults, syncLog: [])

    public init(captures: [Capture], pickups: [Pickup], options: OptionsConfig, syncLog: [SyncLogEntry], batches: [String: Batch] = [:]) {
        self.captures = captures
        self.pickups = pickups
        self.options = options
        self.syncLog = syncLog
        model = DnaModel.fit(captures)
        var d: [String: EffectiveDna] = [:]
        for c in captures { d[c.id] = model.effective(c) }
        dna = d
        responseRange = Library.responseRange(captures)
        let owner = Dictionary(pickups.flatMap { p in p.captureIds.map { ($0, p.id) } }, uniquingKeysWith: { a, _ in a })
        let pickupIds = Set(pickups.map(\.id))
        let batchViews = batches.map { BatchView(id: $0.key, batch: $0.value, owner: owner, pickupIds: pickupIds) }
            .sorted { ($0.batch.startedAt, $0.id) > ($1.batch.startedAt, $1.id) }
        var inBatch: [String: String] = [:]
        for b in batchViews.reversed() { for u in b.units { for a in u.attempts { if let p = a.pickupId { inBatch[p] = b.id } } } }
        for b in batchViews { if let r = b.referencePickupId { inBatch[r] = nil } }
        self.batches = batchViews
        batchOfPickup = inBatch
        // Built-in samples are never suggested for merging (they can't be merged). Nor are pickups from a batch: they
        // look alike because they're the same model.
        let visibleIds = Set(pickups.filter { $0.isVisible && !$0.isSample && inBatch[$0.id] == nil }.map(\.id))
        suggestions = Grouping.suggest(pickups.filter { !$0.isSample && inBatch[$0.id] == nil }, captures).filter { visibleIds.contains($0.a) && visibleIds.contains($0.b) }

        let byId = Dictionary(captures.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        var out: [PickupView] = []
        for p in pickups {
            let caps = p.captureIds.compactMap { byId[$0] }.sorted(by: Library.newer)
            guard !caps.isEmpty else { continue }
            let bench = caps.first { !$0.inGuitar }
            let ig = caps.first { $0.inGuitar }
            let primary = bench ?? ig!
            var device = ig?.deviceConstruction ?? [:]
            for (k, v) in bench?.deviceConstruction ?? [:] { device[k] = v }
            let fields = Options.resolve(options, device: device, overrides: p.construction, captureName: primary.name)
            let e = d[primary.id]
            out.append(PickupView(pickup: p, captures: caps, primary: primary, bench: bench, inGuitar: ig, fields: fields,
                                  dna: e?.dna ?? .zero, dnaSource: e?.source ?? .estimated))
        }
        Library.unifySpelling(&out)
        allViews = out.sorted { Library.newer($0.primary, $1.primary) }
        views = allViews.filter { $0.pickup.isVisible }
    }

    /// Highest frequency on the response charts. The Tonefinder measures to about 22 kHz; the charts show the
    /// audio band, and only where there is data. (Find Similar and Tone DNA still work up to 10 kHz.)
    public static let chartMaxHz: Double = 20_000

    /// The pickup page's chart (and its report page) starts here: below 100 Hz every pickup is flat at about 0 dB.
    public static let pickupChartMinHz: Double = 100
    /// The pickup chart's standard dB range, suggested by the Tonefinder's makers. Curves that fall below it run
    /// along the bottom edge; the "Fit library" choice shows them in full.
    public static let standardResponseRange: ClosedRange<Double> = -15...25

    /// dB range covering every capture (loaded and unloaded, hidden ones too) up to the chart's top frequency.
    /// Top = largest peak + 25%; bottom = lowest level, rounded down to a 6 dB step.
    public static func responseRange(_ captures: [Capture], fMin: Double = 20, fMax: Double = chartMaxHz) -> ClosedRange<Double> {
        var lo = Double.infinity, hi = -Double.infinity
        for c in captures {
            for kind in CurveKind.allCases {
                let v = Curves.values(c.data, kind)
                for i in c.data.freq.indices where c.data.freq[i] >= fMin && c.data.freq[i] <= fMax {
                    guard let x = v[i], x.isFinite else { continue }
                    lo = min(lo, x); hi = max(hi, x)
                }
            }
        }
        guard lo.isFinite, hi.isFinite else { return -30...20 }
        let top = (hi > 0 ? hi * 1.25 : hi + abs(hi) * 0.25 + 1).rounded(.up)
        let bottom = (lo / 6).rounded(.down) * 6
        return bottom...max(top, bottom + 6)
    }

    static func newer(_ a: Capture, _ b: Capture) -> Bool {
        let x = a.sortDate, y = b.sortDate
        return x != y ? x > y : a.version > b.version
    }

    /// The user's own hidden and archived pickups, for the sidebar's count. Archived built-in samples aren't counted.
    public var hiddenOrArchivedCount: Int { allViews.filter { !$0.pickup.isVisible && !$0.isSample }.count }
    /// Captures from the data folder (not the built-in samples).
    public var ownCaptures: [Capture] { captures.filter { !SampleLibrary.isSample($0.pickupId) } }
    /// True when the library holds any of the user's own pickups (not only built-in samples).
    public var hasOwnPickups: Bool { allViews.contains { !$0.isSample } }

    /// Median √L (inductance) of the library's pickups: the 100% mark of the Tone Map's Output axis. Uses the user's
    /// own pickups when any have an inductance, so adding or archiving built-in samples doesn't move it; otherwise
    /// the samples. Pickups from a batch only count when there are no others: 50 of one model would drag it to theirs.
    /// 1 when nothing has one.
    public var outputMedian: Double {
        func roots(_ vs: [PickupView]) -> [Double] {
            vs.compactMap(\.primary.metrics.inductanceH).filter { $0 > 0 }.map { $0.squareRoot() }.sorted()
        }
        let own = views.filter { !$0.isSample }
        let r = [own.filter { batchOfPickup[$0.id] == nil }, own, views].lazy.map(roots).first { !$0.isEmpty } ?? []
        return r.isEmpty ? 1 : r[r.count / 2]
    }

    public var lastSync: SyncLogEntry? { syncLog.first }
    public func batch(_ id: String) -> BatchView? { batches.first { $0.id == id } }
    /// The Library's cards and the Explore pages: a batch's pickups are nearly identical, so they'd crowd out the rest.
    public func views(includingBatchPickups: Bool) -> [PickupView] {
        includingBatchPickups || batchOfPickup.isEmpty ? views : views.filter { batchOfPickup[$0.id] == nil }
    }
    public func view(_ id: String) -> PickupView? { allViews.first { $0.id == id } }
    /// The pickup that holds the latest capture of a device file name, if any.
    public func viewForDeviceFile(_ name: String, index: [String: IndexEntry]) -> PickupView? {
        if let id = index[name]?.captureId, let v = viewForCapture(id) { return v }
        return allViews.first { v in !v.isSample && v.captures.contains { $0.name + ".txt" == name || $0.fileName == name } }
    }
    public func capture(_ id: String) -> Capture? { captures.first { $0.id == id } }
    public func viewForCapture(_ id: String) -> PickupView? { allViews.first { v in v.captures.contains { $0.id == id } } }
    public var dnaById: [String: ToneDna] { dna.mapValues(\.dna) }

    /// Device values that aren't in an option list are shown as the analyser wrote them, and different captures
    /// spell the same thing differently ("single", "Single", "SINGLE"). Show one spelling per field so filters, the
    /// Tone Map legend and search treat them as one value: mixed case first, then the commonest, then ordinal order.
    /// The device value itself (`deviceRaw`) is untouched.
    static func unifySpelling(_ views: inout [PickupView]) {
        var counts: [String: [String: Int]] = [:] // "field\u{0}lowercased" -> spelling -> count
        for v in views { for f in v.fields where f.unmapped && f.source == .device {
            counts[f.id + "\u{0}" + f.value.lowercased(), default: [:]][f.value, default: 0] += 1
        } }
        func mixed(_ s: String) -> Bool { s != s.uppercased() && s != s.lowercased() }
        var pick: [String: String] = [:]
        for (k, spellings) in counts where spellings.count > 1 {
            pick[k] = spellings.min { a, b in
                if mixed(a.key) != mixed(b.key) { return mixed(a.key) }
                if a.value != b.value { return a.value > b.value }
                return a.key.utf8.lexicographicallyPrecedes(b.key.utf8)
            }!.key
        }
        guard !pick.isEmpty else { return }
        for i in views.indices { for j in views[i].fields.indices {
            let f = views[i].fields[j]
            guard f.unmapped, f.source == .device, let s = pick[f.id + "\u{0}" + f.value.lowercased()] else { continue }
            views[i].fields[j].value = s
        } }
    }

    /// Distinct values present for a field, for filter menus.
    public func values(for fieldId: String) -> [String] {
        Array(Set(views.map { $0.field(fieldId) }.filter { !$0.isEmpty })).sorted()
    }
}

// MARK: - Search query language

/// Mini query language for the library search bar, e.g. `humbucker L>5 R<9k fres:2k-3k bright>=50 alnico`.
/// Bare words match name, type, magnet, maker, tags, notes, etc.
public enum Query {
    static let metricAliases: [String: MetricKey] = [
        "l": .inductanceH, "r": .resistance20C, "c": .capacitancePf, "fres": .loadedResonantHz, "lrf": .loadedResonantHz,
        "f": .loadedResonantHz, "srf": .selfResonantHz, "f0": .selfResonantHz, "peak": .loadedResonantPeakDb, "q": .qLoaded,
        "q0": .qUnloaded, "sq": .seriesQ, "g": .gauss, "gauss": .gauss,
    ]
    static let dnaAliases: [String: DnaAxis] = [
        "bright": .brightness, "brightness": .brightness, "clarity": .clarity, "comp": .compression,
        "compression": .compression, "attack": .attack, "body": .body,
    ]

    public static let help = """
    Words match names, construction, tags and notes. Comparisons: L>5  R<9k  fres:2k-3k  q>=1.5  bright>60  body<40. \
    Fields: L (H), R (Ω), C (pF), fres (loaded resonance Hz), f0 (unloaded), peak (dB), q, q0, sq, gauss, \
    bright, clarity, comp, attack, body. Suffix k = ×1000, m = ÷1000.
    """

    static func value(_ s: Substring) -> Double? {
        guard let m = s.trimmingCharacters(in: .whitespaces).wholeMatch(of: /(-?[\d.]+)\s*([kKmM])?/), let n = Double(m.1) else { return nil }
        switch m.2?.lowercased() {
        case "k": return n * 1000
        case "m": return n / 1000
        default: return n
        }
    }

    public typealias Pred = @Sendable (PickupView) -> Bool

    public static func compile(_ q: String) -> (pred: Pred, errors: [String]) {
        var preds: [Pred] = []
        var errors: [String] = []
        for tok in q.split(whereSeparator: \.isWhitespace) {
            if let m = tok.wholeMatch(of: /([a-zA-Z0-9]+)(>=|<=|>|<|=|:)(.+)/) {
                let key = m.1.lowercased()
                let get: @Sendable (PickupView) -> Double?
                if let mk = metricAliases[key] { get = { $0.primary.metrics[mk] } }
                else if let ax = dnaAliases[key] { get = { $0.dna[ax] } }
                else { errors.append("Unknown field \"\(m.1)\""); continue }
                let op = String(m.2)
                let rhs = m.3
                if op == ":", let dash = rhs.dropFirst().firstIndex(of: "-") {
                    guard let a = value(rhs[..<dash]), let b = value(rhs[rhs.index(after: dash)...]) else {
                        errors.append("Bad range \"\(tok)\""); continue
                    }
                    preds.append { v in get(v).map { $0 >= a && $0 <= b } ?? false }
                    continue
                }
                guard let n = value(rhs) else { errors.append("Bad number \"\(tok)\""); continue }
                preds.append { v in
                    guard let x = get(v) else { return false }
                    switch op {
                    case ">": return x > n
                    case "<": return x < n
                    case ">=": return x >= n
                    case "<=": return x <= n
                    default: return abs(x - n) / abs(n == 0 ? 1 : n) < 0.05
                    }
                }
                continue
            }
            let word = tok.lowercased()
            preds.append { haystack($0).contains(word) }
        }
        let all = preds
        return ({ v in all.allSatisfy { $0(v) } }, errors)
    }

    static func haystack(_ v: PickupView) -> String {
        let p = v.pickup
        var parts = [p.name, p.maker, p.model, p.serial, p.guitar, p.notes] + p.tags + v.fields.map(\.value)
        parts += v.captures.map { "\($0.fileName) \($0.comments)" }
        if v.hasInGuitar { parts.append("in-guitar guitar loaded") }
        if v.hasBench { parts.append("bench") }
        return parts.joined(separator: " ").lowercased()
    }
}

// MARK: - Metric definitions and formatting

public struct MetricDef: Sendable, Identifiable {
    public var key: MetricKey
    public var label: String
    public var short: String
    public var unit: String
    public var scale: Double = 1 // display scale for charts (e.g. ohms → kΩ)
    public var unloadedOnly = false
    public var help: String
    public var id: MetricKey { key }
    public func format(_ v: Double?) -> String { Fmt.metric(key, v) }
}

public enum Metric {
    public static let all: [MetricDef] = [
        MetricDef(key: .resistance20C, label: "DC resistance @20 °C", short: "R", unit: "kΩ", scale: 1e-3,
                  help: "Coil DC resistance normalised to 20 °C. A proxy for wire length; more is not necessarily louder."),
        MetricDef(key: .inductanceH, label: "Inductance", short: "L", unit: "H",
                  help: "Scales with turns². The best single indicator of output and how 'thick' a pickup sounds."),
        MetricDef(key: .capacitancePf, label: "Self capacitance", short: "C", unit: "pF",
                  help: "Capacitance between the coil's windings. Higher values pull the resonant peak down."),
        MetricDef(key: .selfResonantHz, label: "Unloaded resonance", short: "f₀", unit: "Hz", unloadedOnly: true,
                  help: "Resonant frequency of the pickup alone, with no cable or controls."),
        MetricDef(key: .selfResonantPeakDb, label: "Unloaded peak", short: "f₀ dB", unit: "dB", unloadedOnly: true,
                  help: "Height of the unloaded resonant peak."),
        MetricDef(key: .loadedResonantHz, label: "Loaded resonance", short: "fᵣ", unit: "Hz",
                  help: "Resonant frequency under load (cable + controls, or in the guitar). The main brightness indicator."),
        MetricDef(key: .loadedResonantPeakDb, label: "Loaded peak", short: "fᵣ dB", unit: "dB",
                  help: "Height of the loaded resonant peak. Higher means more 'presence' and sparkle."),
        MetricDef(key: .qUnloaded, label: "Q (unloaded)", short: "Q₀", unit: "", unloadedOnly: true,
                  help: "Sharpness of the unloaded resonance."),
        MetricDef(key: .qLoaded, label: "Q (loaded)", short: "Q", unit: "",
                  help: "Sharpness of the loaded resonance. Higher sounds more focused and vocal; lower sounds smoother."),
        MetricDef(key: .seriesQ, label: "Series Q", short: "Qs", unit: "", help: "Coil reactance relative to its resistance (ωL/R)."),
        MetricDef(key: .loadedPeakLossDb, label: "Peak loss under load", short: "Δpk", unit: "dB", unloadedOnly: true,
                  help: "How much of the resonant peak is lost when the pickup is loaded."),
        MetricDef(key: .temperatureC, label: "Temperature", short: "T", unit: "°C", help: "Coil temperature during the test."),
        MetricDef(key: .gauss, label: "Magnet (loadGS)", short: "G", unit: "G",
                  help: "Magnetic field reading recorded by the Tonefinder (loadGS)."),
    ]

    public static func def(_ k: MetricKey) -> MetricDef { all.first { $0.key == k }! }

    /// Metrics that make sense for a capture (in-guitar captures have no unloaded measurements).
    public static func applicable(to c: Capture) -> [MetricDef] { all.filter { !(c.inGuitar && $0.unloadedOnly) } }
}

public enum Fmt {
    static func f(_ v: Double?, _ d: Int) -> String {
        guard let v, v.isFinite else { return "—" }
        return String(format: "%.\(d)f", v)
    }
    public static func ohm(_ v: Double?) -> String { v.map { "\(f($0 / 1000, 2)) kΩ" } ?? "—" }
    public static func henry(_ v: Double?) -> String { v.map { "\(f($0, 2)) H" } ?? "—" }
    public static func pf(_ v: Double?) -> String { v.map { "\(f($0, 0)) pF" } ?? "—" }
    public static func hz(_ v: Double?) -> String {
        guard let v else { return "—" }
        return v >= 1000 ? "\(f(v / 1000, 2)) kHz" : "\(f(v, 0)) Hz"
    }
    public static func db(_ v: Double?) -> String { v.map { "\($0 > 0 ? "+" : "")\(f($0, 1)) dB" } ?? "—" }
    public static func num(_ v: Double?, _ d: Int = 2) -> String { f(v, d) }
    public static func hzTick(_ v: Double) -> String {
        if v >= 1000 {
            let k = v / 1000
            return k == k.rounded() ? "\(Int(k))k" : String(format: "%.1fk", k)
        }
        return "\(Int(v.rounded()))"
    }

    public static func metric(_ k: MetricKey, _ v: Double?) -> String {
        switch k {
        case .resistance, .resistance20C: ohm(v)
        case .inductanceH: henry(v)
        case .capacitancePf: pf(v)
        case .selfResonantHz, .loadedResonantHz, .inductanceResonanceHz, .calculatedLoadedResonantHz: hz(v)
        case .selfResonantPeakDb, .loadedResonantPeakDb, .loadedPeakLossDb: db(v)
        case .qUnloaded, .qLoaded: num(v)
        case .seriesQ: num(v, 1)
        case .temperatureC: v.map { String(format: "%.1f °C", $0) } ?? "—"
        case .gauss: num(v, 0)
        }
    }

    public static func date(_ iso: String?) -> String {
        guard let d = ISO.date(iso) else { return "—" }
        return d.formatted(date: .abbreviated, time: .shortened)
    }

    public static func day(_ iso: String?) -> String {
        guard let d = ISO.date(iso) else { return "—" }
        return d.formatted(date: .abbreviated, time: .omitted)
    }
}
