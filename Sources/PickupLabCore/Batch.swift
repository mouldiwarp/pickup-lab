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

    public static let maxCount = 100
    /// Leaves room for three digits and "_R2" in the Tonefinder's 20 characters.
    public static let maxBaseLength = 14

    /// "STRAT_" and 9 make "STRAT_009".
    public var names: [String] { (0..<max(count, 0)).map { baseName + String(format: "%03d", firstNumber + $0) } }

    /// What's wrong with the names, apart from being in use. Nil when they're fine.
    public func nameProblem(_ rule: InGuitarRule) -> String? {
        if baseName.range(of: #"\A[A-Za-z0-9_-]+\z"#, options: .regularExpression) == nil {
            return "Use only letters, numbers, underscores or hyphens in the name."
        }
        if baseName.count > Self.maxBaseLength { return "Shorten the name to \(Self.maxBaseLength) characters, so a retest suffix still fits." }
        if !(0...999).contains(firstNumber) { return "The first number must be from 0 to 999." }
        if !(1...Self.maxCount).contains(count) { return "A batch can have 1 to \(Self.maxCount) pickups." }
        if firstNumber + count - 1 > 999 { return "The last number would go past 999." }
        if rule.matches(fileName: names[0] + ".txt", integrity: []) {
            return "Pickup Lab reads names that start like this as in-guitar captures. Choose another name."
        }
        return nil
    }

    /// Names already used, or no room for the batch on the device. `deviceFiles` is nil before the device has answered.
    public func spaceProblem(deviceFiles: [String]?, libraryFiles: [String]) -> String? {
        func used(_ files: [String]) -> [String] {
            let stems = Set(files.map { $0.lowercased().hasSuffix(".txt") ? $0.lowercased().dropLast(4) : $0.lowercased()[...] })
            return names.filter { stems.contains($0.lowercased()[...]) }
        }
        func few(_ n: [String]) -> String { n.prefix(3).joined(separator: ", ") + (n.count > 3 ? " and \(n.count - 3) more" : "") }
        let there = used(deviceFiles ?? [])
        if !there.isEmpty { return "Already on the Tonefinder: \(few(there)). Change the name or the first number." }
        let here = used(libraryFiles)
        if !here.isEmpty { return "Already in your library: \(few(here)). Change the name or the first number." }
        let room = max(0, DirectControl.deviceCapacity - (deviceFiles?.count ?? 0))
        if count <= room { return nil }
        return "The Tonefinder has room for \(room) more capture\(room == 1 ? "" : "s"), and this batch needs \(count). Free some space on Device Files, or measure fewer pickups."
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
    public static func deviationText(_ row: QcRow) -> String {
        guard let p = row.deviationPercent else { return "no data" }
        var decimals = 1
        if row.status == .fail, let t = row.tolerance, t.kind == .percent, (abs(p) * 10).rounded() / 10 <= t.value { decimals = 2 }
        return (p > 0 ? "+" : p < 0 ? "−" : "") + String(format: "%.\(decimals)f %%", abs(p))
    }
}

extension QcRow {
    /// The deviation as a share of the tolerance: 0 is the reference, ±1 the limits. Nil without a value or a tolerance.
    public var position: Double? {
        guard let d = deviation, let t = tolerance else { return nil }
        let limit = t.kind == .percent ? t.value * abs(reference ?? 0) / 100 : t.value
        return d == 0 ? 0 : limit > 0 ? d / limit : d.sign == .minus ? -.infinity : .infinity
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

    /// Mean and spread of the latest results that have a value. The spread is the relative standard deviation: the
    /// sample standard deviation as a percentage of the mean. Nil with fewer than two values.
    public func statistics(_ m: MetricKey, passedOnly: Bool) -> (count: Int, mean: Double?, rsd: Double?) {
        let v = units.compactMap(\.last).filter { !passedOnly || $0.result.verdict == .pass }.compactMap { $0.run.metrics[m] }.filter(\.isFinite)
        guard !v.isEmpty else { return (0, nil, nil) }
        let mean = v.reduce(0, +) / Double(v.count)
        guard v.count > 1, mean != 0 else { return (v.count, mean, nil) }
        let variance = v.reduce(0) { $0 + ($1 - mean) * ($1 - mean) } / Double(v.count - 1)
        return (v.count, mean, variance.squareRoot() / abs(mean) * 100)
    }

    /// Measurements that were out of tolerance, the most frequent first.
    public var commonFailures: [(metric: MetricKey, count: Int)] {
        QualityControl.rowOrder.map { ($0, failures($0)) }.filter { $0.1 > 0 }.enumerated()
            .sorted { ($1.element.1, $0.offset) < ($0.element.1, $1.offset) }.map { (metric: $0.element.0, count: $0.element.1) }
    }
    /// "Outside tolerance most often: Inductance (3), Resistance (1)." Empty when nothing failed.
    public var commonFailuresText: String {
        let f = commonFailures
        return f.isEmpty ? "" : "Outside tolerance most often: " + f.map { "\(QualityControl.label($0.metric)) (\($0.count))" }.joined(separator: ", ") + "."
    }

    /// Where every pickup's latest value sits within one tolerance, for the batch summary's chart.
    public struct Spread: Sendable, Identifiable {
        public struct Point: Sendable, Identifiable {
            public var name: String
            public var value: Double
            /// 0 is the master, ±1 the limits.
            public var position: Double
            public var failed: Bool
            public var id: String { name }
        }
        public var metric: MetricKey
        /// In serial order.
        public var points: [Point]
        /// The average's position. Nil when no position is a finite number.
        public var mean: Double?
        public var low: Double
        public var high: Double
        public var id: MetricKey { metric }
    }

    /// One for each tolerance that has values, in the Quality Control page's order.
    public var spreads: [Spread] {
        QualityControl.rowOrder.compactMap { m in
            let points = units.compactMap { u -> Spread.Point? in
                guard let r = u.last?.result.rows.first(where: { $0.metric == m }), let v = r.measured, v.isFinite, let p = r.position else { return nil }
                return .init(name: u.name, value: v, position: p, failed: r.status == .fail)
            }
            guard let low = points.map(\.value).min(), let high = points.map(\.value).max() else { return nil }
            let finite = points.map(\.position).filter(\.isFinite)
            return Spread(metric: m, points: points, mean: finite.isEmpty ? nil : finite.reduce(0, +) / Double(finite.count), low: low, high: high)
        }
    }

    /// How many tolerances the chart shows on each side: enough for every value, but from 2 to 8. Values beyond sit at the edge.
    public static func chartExtent(_ spreads: [Spread]) -> Double {
        let far = spreads.flatMap(\.points).map { abs($0.position) }.filter(\.isFinite).max() ?? 0
        return min(max(far.rounded(.up), 2), 8)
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

    public init(id: String, batch: Batch, owner: [String: String], pickupIds: Set<String>) {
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

    /// The folder a new batch gets: "2026-12-27_STRAT", with "-2" if there is one already.
    public func newBatchId(_ b: Batch) -> String {
        let day = ISO.date(b.startedAt).map { String(ISO.fileStamp($0).prefix(10)) } ?? String(b.startedAt.prefix(10))
        let base = "\(day)_\(b.title)"
        var id = base
        var n = 2
        while FileManager.default.fileExists(atPath: paths.batches.appending(path: id).path) { id = "\(base)-\(n)"; n += 1 }
        return id
    }

    /// Writes a batch's results, with a copy of the master's capture file the first time.
    public func saveBatch(_ b: Batch, id: String) throws {
        let dir = paths.batches.appending(path: id)
        try JSONFile.write(b, to: dir.appending(path: "batch.json"))
        let copy = dir.appending(path: "reference.txt")
        guard !FileManager.default.fileExists(atPath: copy.path), let r = b.referenceCaptureId,
              let c = try loadWithSamples().captures.captures.first(where: { $0.id == r }) else { return }
        try? FileManager.default.copyItem(at: paths.rawFile(c.rawPath), to: copy)
    }

    /// Adds a measurement this app started. A backup is made first when `backupReason` is given. `details` fill in
    /// construction fields the user hasn't set. Measuring again after a crash finds the capture that's already there.
    public func importMeasured(_ bytes: Data, fileName: String, rule: InGuitarRule, details: [String: String] = [:],
                               backupReason: String? = nil) throws -> Capture {
        var caps = try loadCaptures()
        var picks = try loadPickups()
        if let backupReason { try snapshot(reason: backupReason) }
        let id = Sync.captureId(bytes)
        caps.deletedIds?.removeAll { $0 == id }
        let new = try Sync.importBytes(bytes, fileName: fileName, deviceSize: bytes.count, caps: &caps, picks: &picks, paths: paths, rule: rule)
        guard let capture = new ?? caps.captures.first(where: { $0.id == id }) else { throw CocoaError(.fileReadCorruptFile) }
        if let i = picks.pickups.firstIndex(where: { $0.id == capture.pickupId }) {
            for (k, v) in details where !v.isEmpty && (picks.pickups[i].construction[k] ?? "").isEmpty { picks.pickups[i].construction[k] = v }
        }
        try saveCaptures(caps)
        try savePickups(picks)
        return capture
    }
}

// MARK: - A batch being measured

/// The batch being measured on this computer, kept beside config.json as `batch-job.json` so it can carry on after a
/// restart. The results themselves go into the data folder, from the first one.
public struct BatchJob: Codable, Sendable, Equatable {
    /// The data folder it belongs to. If the app is pointed at another one, this job is left alone.
    public var dataRoot: String
    /// The batch's folder name.
    public var id: String
    public var batch: Batch
    /// Which pickup is on the bench.
    public var current: Int
    /// The measurement whose result hasn't arrived.
    public var pending: DirectJob?
    /// The last measurement whose result was saved.
    public var finishedJob: String?
    /// The library was backed up before the batch's first result.
    public var backedUp = false
    /// Names that can't be used: taken on the device, or a measurement without complete curves.
    public var skipped: [String] = []

    public init(dataRoot: String, id: String, batch: Batch) {
        self.dataRoot = dataRoot; self.id = id; self.batch = batch
        current = batch.units.firstIndex { $0.runs.isEmpty } ?? 0
    }

    public static var url: URL { AppConfigStore.url.deletingLastPathComponent().appending(path: "batch-job.json") }

    public static func load(dataRoot: String, from url: URL = BatchJob.url) -> BatchJob? {
        guard let j = try? JSONFile.read(BatchJob.self, from: url), j.dataRoot == dataRoot, j.batch.units.indices.contains(j.current) else { return nil }
        return j
    }
    public func save(to url: URL = BatchJob.url) throws { try JSONFile.write(self, to: url) }

    public var unit: BatchUnit { batch.units[current] }
    /// The name for the current pickup's next measurement: "STRAT_009", then "STRAT_009_R2", "_R3"…
    /// Nil when it no longer fits the device's 20 characters.
    public var nextName: String? {
        let used = Set((unit.runs.map(\.name) + skipped).map { $0.lowercased() })
        var name = unit.name
        var n = 2
        while used.contains(name.lowercased()) { name = "\(unit.name)_R\(n)"; n += 1 }
        return DirectControl.isCaptureName(name) ? name : nil
    }
    /// The next pickup without a measurement.
    public var nextUnmeasured: Int? { batch.units.firstIndex { $0.runs.isEmpty } }

    public mutating func record(_ c: Capture, name: String) {
        batch.units[current].runs.append(BatchRun(name: name, captureId: c.id, pickupId: c.pickupId, measuredAt: c.measuredAt, metrics: c.metrics))
        finishedJob = pending?.id ?? finishedJob
        pending = nil
        backedUp = true
    }
}

extension Batch {
    /// A new batch, checked against `reference`'s bench measurement.
    public static func start(_ plan: BatchPlan, reference: PickupView) -> Batch {
        let c = reference.bench ?? reference.primary
        return Batch(plan: plan, referenceName: reference.name, referenceCaptureId: c.id, referenceMetrics: c.metrics,
                     startedAt: ISO.now(), units: plan.names.map { BatchUnit(name: $0) }, finished: false)
    }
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
