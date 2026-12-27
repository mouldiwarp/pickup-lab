import Foundation

// MARK: - Batches
//
// A batch is a run of the same pickup, each one checked against a master with the same tolerances. Each batch is one
// folder in the data folder, `batches/<date>_<name>/`, holding `batch.json` (this file's `Batch`) and `reference.txt`
// (a copy of the master's capture). Pickups are linked by capture id; their files stay in `raw/`.
// The shape follows the batch state of Tonefinder's own Windows builds (3.0.x), whose PascalCase keys can be read too.
// Results aren't stored: they're worked out from the saved measurements, so both apps always agree.
// Pinned for both apps by shared/golden/batch.json.

/// One measurement of one pickup in a batch.
public struct BatchRun: Codable, Sendable, Hashable {
    /// The capture's name on the analyser, e.g. "STRAT_N005_R2".
    public var name: String
    public var captureId: String
    public var pickupId: String
    public var measuredAt: String?
    /// A copy, so the result survives if the pickup is later deleted from the library.
    public var metrics: Metrics
    public init(name: String, captureId: String, pickupId: String, measuredAt: String?, metrics: Metrics) {
        self.name = name; self.captureId = captureId; self.pickupId = pickupId
        self.measuredAt = measuredAt; self.metrics = metrics
    }
}

/// One pickup in a batch: its serial and every measurement of it, oldest first. The last one counts.
public struct BatchUnit: Codable, Sendable, Hashable {
    public var name: String
    public var runs: [BatchRun]
    public init(name: String, runs: [BatchRun] = []) { self.name = name; self.runs = runs }
}

public struct BatchPlan: Codable, Sendable, Hashable {
    /// Pickup id of the master.
    public var referenceId: String
    public var baseName: String
    public var firstNumber: Int
    public var count: Int
    /// Construction details given to every pickup in the batch.
    public var details: [String: String]
    public var tolerances: [QcTolerance]
    public init(referenceId: String, baseName: String, firstNumber: Int = 1, count: Int,
                details: [String: String] = [:], tolerances: [QcTolerance] = QualityControl.defaultTolerances) {
        self.referenceId = referenceId; self.baseName = baseName; self.firstNumber = firstNumber
        self.count = count; self.details = details; self.tolerances = tolerances
    }
}

/// `batch.json`.
public struct Batch: Codable, Sendable, Hashable {
    public var plan: BatchPlan
    public var referenceName: String
    /// Capture id of the master's measurement (not in 3.0.x batches).
    public var referenceCaptureId: String?
    /// The master's values when the batch started: later changes to the master don't change the results.
    public var referenceMetrics: Metrics
    public var startedAt: String
    public var units: [BatchUnit]
    public var finished: Bool

    public init(plan: BatchPlan, referenceName: String, referenceCaptureId: String?, referenceMetrics: Metrics,
                startedAt: String, units: [BatchUnit], finished: Bool = true) {
        self.plan = plan; self.referenceName = referenceName; self.referenceCaptureId = referenceCaptureId
        self.referenceMetrics = referenceMetrics; self.startedAt = startedAt; self.units = units; self.finished = finished
    }

    /// "STRAT_N_" is shown as "STRAT_N".
    public var title: String {
        var s = plan.baseName
        while let c = s.last, c == "_" || c == "-" { s.removeLast() }
        return s.isEmpty ? plan.baseName : s
    }

    /// Measurements made, counting retests. When two copies of a batch differ, the one with more wins.
    public var measurements: Int { units.reduce(0) { $0 + $1.runs.count } }

    /// Reads `batch.json`, with keys as Pickup Lab writes them ("startedAt") or as 3.0.x did ("StartedAt").
    public static func read(_ data: Data) throws -> Batch {
        func lower(_ v: Any) -> Any {
            if let d = v as? [String: Any] {
                return Dictionary(d.map { ($0.key.prefix(1).lowercased() + $0.key.dropFirst(), lower($0.value)) }, uniquingKeysWith: { a, _ in a })
            }
            return (v as? [Any])?.map(lower) ?? v
        }
        let json = try JSONSerialization.data(withJSONObject: lower(JSONSerialization.jsonObject(with: data)))
        return try JSONDecoder().decode(Batch.self, from: json)
    }

    /// Checks one measurement against the master. Only the measurements with a tolerance are listed.
    public func check(_ run: BatchRun) -> QcResult {
        var r = QualityControl.compare(reference: referenceMetrics, unit: run.metrics, tolerances: plan.tolerances)
        r.referenceCaptureId = referenceCaptureId ?? ""
        r.unitCaptureId = run.captureId
        r.rows.removeAll { $0.tolerance == nil }
        return r
    }

    /// Why a measurement didn't pass: "Resistance +5.2 %", "Loaded Q factor no data".
    public static func reasons(_ r: QcResult) -> [String] {
        r.rows.filter { $0.status == .fail || $0.status == .missing }.map { "\(QualityControl.label($0.metric)) \(deviationText($0))" }
    }

    /// "+5.2 %". A failure that would round to exactly its limit gets a second decimal, so it doesn't look like a pass.
    static func deviationText(_ row: QcRow) -> String {
        guard let p = row.deviationPercent else { return "no data" }
        var decimals = 1
        if row.status == .fail, let t = row.tolerance, t.kind == .percent, (abs(p) * 10).rounded() / 10 <= t.value { decimals = 2 }
        return (p > 0 ? "+" : p < 0 ? "−" : "") + String(format: "%.\(decimals)f %%", abs(p))
    }
}

/// A batch as the UI sees it: results worked out, and pickups found in the library.
public struct BatchView: Sendable, Identifiable {
    public struct Attempt: Sendable, Identifiable {
        public var run: BatchRun
        public var result: QcResult
        /// The pickup that holds this capture now (it may have been merged). Nil when it was deleted from the library.
        public var pickupId: String?
        public var id: String { run.captureId }
    }
    public struct Unit: Sendable, Identifiable {
        public var name: String
        public var attempts: [Attempt]
        public var id: String { name }
        /// The latest measurement: the one that counts.
        public var last: Attempt? { attempts.last }
        /// Nil until it's measured.
        public var verdict: QcVerdict? { last?.result.verdict }
    }

    /// Folder name, e.g. "2026-12-14_STRAT_N".
    public var id: String
    public var batch: Batch
    public var units: [Unit]
    /// The master, if it's still in the library.
    public var referencePickupId: String?

    public var title: String { batch.title }
    public var measured: Int { units.filter { $0.last != nil }.count }
    public func count(_ v: QcVerdict?) -> Int { units.filter { $0.verdict == v }.count }

    /// How many pickups' latest results are outside the tolerance for one measurement.
    public func failures(_ m: MetricKey) -> Int {
        units.filter { $0.last?.result.rows.contains { $0.metric == m && $0.status == .fail } == true }.count
    }

    /// Mean of the latest results that have a value.
    public func mean(_ m: MetricKey) -> Double? {
        let v = units.compactMap { $0.last?.run.metrics[m] }.filter(\.isFinite)
        return v.isEmpty ? nil : v.reduce(0, +) / Double(v.count)
    }

    /// Library search: every word is in the batch's name, date, master or pickup names. A search with a measurement
    /// comparison (L>5) is about single pickups, so it never matches a batch.
    public func matches(_ query: String) -> Bool {
        let words = query.lowercased().split(whereSeparator: \.isWhitespace)
        guard !words.contains(where: { $0.contains { ":<>=".contains($0) } }) else { return false }
        let hay = ([id, batch.plan.baseName, batch.referenceName, "batch"] + batch.units.map(\.name)
                   + batch.units.flatMap { $0.runs.map(\.name) }).joined(separator: " ").lowercased()
        return words.allSatisfy { hay.contains($0) }
    }

    init(id: String, batch: Batch, owner: [String: String], pickupIds: Set<String>) {
        self.id = id
        self.batch = batch
        units = batch.units.map { u in
            Unit(name: u.name, attempts: u.runs.map { Attempt(run: $0, result: batch.check($0), pickupId: owner[$0.captureId]) })
        }
        referencePickupId = batch.referenceCaptureId.flatMap { owner[$0] }
            ?? (pickupIds.contains(batch.plan.referenceId) ? batch.plan.referenceId : nil)
    }
}

/// The batches in a data folder (or an opened backup), by folder name.
public struct BatchFolder: Sendable {
    public var batches: [String: Batch] = [:]
    /// Folders whose batch.json couldn't be read. Left alone.
    public var unreadable: [String] = []

    public static let empty = BatchFolder()
    /// The only files a batch folder holds.
    static let files = ["batch.json", "reference.txt"]

    public init() {}

    public init(_ folder: URL) {
        let fm = FileManager.default
        for name in ((try? fm.contentsOfDirectory(atPath: folder.path)) ?? []).sorted() {
            let file = folder.appending(path: name).appending(path: "batch.json")
            guard fm.fileExists(atPath: file.path) else { continue }
            if let data = try? Data(contentsOf: file), let b = try? Batch.read(data) { batches[name] = b } else { unreadable.append(name) }
        }
    }
}

extension Store {
    public func loadBatches() -> BatchFolder { BatchFolder(paths.batches) }
}

// MARK: - Choosing a pickup

/// The pickup chooser's list: the user's own pickups, one group per batch, then the built-in samples.
public struct PickupGroup: Sendable, Identifiable {
    public enum Kind: Sendable { case pickups, batch, samples }
    /// What a pickup is within its batch.
    public enum Role: Sendable { case master, latest, earlier }
    public struct Row: Sendable, Identifiable {
        public var view: PickupView
        /// The result in this batch. Nil for the master, and outside batches.
        public var verdict: QcVerdict?
        /// Nil outside batches.
        public var role: Role?
        public var id: String { view.id }
    }

    /// "pickups", "samples" or the batch's folder name.
    public var id: String
    public var kind: Kind
    public var title: String
    /// The day a batch started. Nil for the other groups.
    public var startedAt: String?
    public var rows: [Row]
    /// The size shown beside the title. A batch's master and earlier measurements aren't extra pickups.
    public var pickupCount: Int { kind == .batch ? rows.count { $0.role == .latest } : rows.count }

    /// Every visible pickup, in groups. A batch lists its master, then its pickups in serial order; a retested pickup's
    /// latest measurement comes first, with the earlier ones under it. The master is also among the user's own pickups.
    /// A batch whose own details match the search keeps all its pickups; otherwise only matching pickups are kept.
    public static func list(_ library: Library, query: String = "") -> [PickupGroup] {
        let query = query.trimmingCharacters(in: .whitespaces)
        let found = query.isEmpty ? library.views : library.views.filter(Query.compile(query).pred)
        let foundIds = Set(found.map(\.id))
        let visible = Dictionary(library.views.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })

        let own = found.filter { !$0.isSample && library.batchOfPickup[$0.id] == nil }.map { Row(view: $0) }
        var out = [PickupGroup(id: "pickups", kind: .pickups, title: "Pickups", rows: own)]
        for b in library.batches {
            var rows: [Row] = []
            var seen = Set<String>()
            func add(_ id: String?, _ verdict: QcVerdict?, _ role: Role) {
                guard let id, let v = visible[id], seen.insert(id).inserted else { return }
                rows.append(Row(view: v, verdict: verdict, role: role))
            }
            add(b.referencePickupId, nil, .master)
            for u in b.units {
                for (i, a) in u.attempts.reversed().enumerated() { add(a.pickupId, a.result.verdict, i == 0 ? .latest : .earlier) }
            }
            if !query.isEmpty, !b.title.lowercased().contains(query.lowercased()) { rows.removeAll { !foundIds.contains($0.id) } }
            out.append(PickupGroup(id: b.id, kind: .batch, title: b.title, startedAt: b.batch.startedAt, rows: rows))
        }
        out.append(PickupGroup(id: "samples", kind: .samples, title: "Samples", rows: found.filter(\.isSample).map { Row(view: $0) }))
        return out.filter { !$0.rows.isEmpty }
    }
}

// MARK: - One report per pickup

/// One pickup's report from a batch: the pickup as it was measured in the batch, and its result there.
public struct BatchReport: Sendable, Identifiable {
    /// The pickup, holding the batch's own measurement even if it was measured again since.
    public var view: PickupView
    public var capture: Capture
    public var result: QcResult
    /// The PDF's name without the extension, unique in the batch.
    public var fileName: String
    public var id: String { fileName }
}

extension BatchView {
    /// One report per pickup, in serial order, from its latest measurement. Pickups not measured yet, or deleted from
    /// the library, are left out.
    public func reports(_ library: Library, passedOnly: Bool = false) -> [BatchReport] {
        var used = Set<String>()
        return units.compactMap { u in
            guard let a = u.last, !passedOnly || a.result.verdict == .pass,
                  let pickup = a.pickupId.flatMap({ library.view($0) }), let c = library.capture(a.run.captureId) else { return nil }
            var v = pickup
            v.captures = [c]
            v.primary = c
            v.bench = c.inGuitar ? nil : c
            v.inGuitar = c.inGuitar ? c : nil
            if let d = library.dna[c.id] { v.dna = d.dna; v.dnaSource = d.source }
            // A retest is its own capture, "STRAT_002_R2", but the buyer's pickup is STRAT_002. A name the user gave stays.
            if v.pickup.name == a.run.name { v.pickup.name = u.name }
            let base = BatchView.safeFileName(u.name)
            var name = base
            var n = 2
            while !used.insert(name.lowercased()).inserted { name = "\(base)-\(n)"; n += 1 }
            return BatchReport(view: v, capture: c, result: a.result, fileName: name)
        }
    }

    /// Leaves out what a file name can't hold on the Mac or Windows.
    public static func safeFileName(_ s: String) -> String {
        let bad = CharacterSet(charactersIn: "/\\:*?\"<>|").union(.controlCharacters)
        let t = s.components(separatedBy: bad).joined(separator: "-").trimmingCharacters(in: CharacterSet(charactersIn: ". "))
        return t.isEmpty ? "pickup" : t
    }
}
