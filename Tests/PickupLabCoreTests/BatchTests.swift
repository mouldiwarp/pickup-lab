import Foundation
import Testing
@testable import PickupLabCore

@Suite struct BatchTests {
    /// A batch of four checked against a master of 6000 Ω / 2.5 H, ±5 %: a pass, a retest that passes, a failure and
    /// one not measured yet.
    static func sample(started: String = "2026-12-14T09:00:00.000Z") -> Batch {
        func m(_ r: Double, _ l: Double?) -> Metrics { var m = Metrics(); m.resistance20C = r; m.inductanceH = l; return m }
        func run(_ n: String, _ r: Double, _ l: Double?) -> BatchRun {
            BatchRun(name: n, captureId: "c-" + n, pickupId: "p-" + n, measuredAt: "2026-12-14T09:10:00", metrics: m(r, l))
        }
        let plan = BatchPlan(referenceId: "p-master", baseName: "STRAT_", count: 5,
                             tolerances: [QcTolerance(metric: .resistance20C, kind: .percent, value: 5),
                                          QcTolerance(metric: .inductanceH, kind: .percent, value: 5)])
        return Batch(plan: plan, referenceName: "GOLDEN", referenceCaptureId: "c-master", referenceMetrics: m(6000, 2.5),
                     startedAt: started, units: [
                        BatchUnit(name: "STRAT_001", runs: [run("STRAT_001", 6060, 2.48)]),
                        BatchUnit(name: "STRAT_002", runs: [run("STRAT_002", 6540, 2.5), run("STRAT_002_R2", 6030, 2.5)]),
                        BatchUnit(name: "STRAT_003", runs: [run("STRAT_003", 6301, 2.5)]),
                        BatchUnit(name: "STRAT_004", runs: [run("STRAT_004", 6000, nil)]),
                        BatchUnit(name: "STRAT_005"),
                     ], finished: false)
    }

    static func view(_ b: Batch, owner: [String: String] = [:]) -> BatchView {
        BatchView(id: "2026-12-14_STRAT", batch: b, owner: owner, pickupIds: [])
    }

    @Test func latestMeasurementCounts() {
        let v = Self.view(Self.sample())
        #expect(v.title == "STRAT")
        #expect(v.units.map(\.verdict) == [.pass, .pass, .fail, .incomplete, nil])
        #expect(v.units[1].attempts.map(\.result.verdict) == [.fail, .pass])
        #expect(v.measured == 4 && v.count(.pass) == 2 && v.count(nil) == 1)
        #expect(v.failures(.resistance20C) == 1 && v.failures(.inductanceH) == 0)
        #expect(v.mean(.resistance20C) == 6097.75)
        // 5.02 % would round to its own limit, so it gets a second decimal.
        #expect(Batch.reasons(v.units[2].last!.result) == ["Resistance +5.02 %"])
        #expect(Batch.reasons(v.units[1].attempts[0].result) == ["Resistance +9.0 %"])
        #expect(Batch.reasons(v.units[3].last!.result) == ["Inductance no data"])
    }

    @Test func chartReachesTheFurthestValueWithinLimits() {
        func extent(_ positions: [Double]) -> Double {
            BatchView.chartExtent([.init(metric: .inductanceH, points: positions.map { .init(name: "a", value: 1, position: $0, failed: false) }, mean: nil, low: 1, high: 1)])
        }
        #expect(extent([]) == 2)
        #expect(extent([0.2, -0.9]) == 2)
        #expect(extent([0.2, -5.97]) == 6)
        #expect(extent([40, -1]) == 8)
        #expect(extent([.infinity, 1]) == 2)
    }

    @Test func searchFindsBatchesByNameNotByMeasurement() {
        let v = Self.view(Self.sample())
        for q in ["", "strat", "golden 2026-12", "STRAT_002_R2", "batch"] { #expect(v.matches(q), "\(q)") }
        for q in ["tele", "strat L>2", "fres:2k-3k"] { #expect(!v.matches(q), "\(q)") }
    }

    @Test func readsOurKeysAndTonefinders() throws {
        let b = Self.sample()
        #expect(try Batch.read(JSONEncoder().encode(b)) == b)
        let theirs = """
        {"Plan":{"ReferenceId":"p-1","BaseName":"PAF_","FirstNumber":1,"Count":1,"Details":{"wireAWG":"42"},
          "Tolerances":[{"metric":"resistance20C","kind":"percent","value":5}]},
         "ReferenceName":"PAF","ReferenceMetrics":{"resistance20C":8000},"StartedAt":"2026-12-01T10:00:00.000Z",
         "Units":[{"Name":"PAF_001","Runs":[{"Name":"PAF_001","CaptureId":"c","PickupId":"p","Metrics":{"resistance20C":8100}}],
         "UsedNames":["PAF_001"]}],"Current":0,"BackedUp":true,"Finished":true,"Exported":false}
        """
        let t = try Batch.read(Data(theirs.utf8))
        #expect(t.title == "PAF" && t.plan.details == ["wireAWG": "42"] && t.referenceCaptureId == nil)
        #expect(Self.view(t).units.first?.verdict == .pass)
    }

    // MARK: Library, snapshots and backup files

    func store(_ files: [String]) async throws -> (Store, URL) {
        let root = FileManager.default.temporaryDirectory.appending(path: "pl-batch-\(UUID().uuidString)")
        let s = Store(paths: DataPaths(root: root))
        let dir = try #require(Bundle.module.url(forResource: "Fixtures", withExtension: nil))
        _ = try await s.importFiles(files.map { dir.appending(path: $0) }, rule: InGuitarRule())
        return (s, root)
    }

    /// A batch whose master is `master` and whose pickups are `units` (one measurement each).
    func batch(_ s: Store, master: String, units: [String], started: String = "2026-12-14T09:00:00.000Z") async throws -> Batch {
        let caps = try await s.loadCaptures().captures
        func cap(_ n: String) throws -> Capture { try #require(caps.first { $0.name == n }) }
        let m = try cap(master)
        return Batch(plan: BatchPlan(referenceId: m.pickupId, baseName: "STRAT_", count: units.count), referenceName: m.name,
                     referenceCaptureId: m.id, referenceMetrics: m.metrics, startedAt: started, units: try units.map {
            let c = try cap($0)
            return BatchUnit(name: c.name, runs: [BatchRun(name: c.name, captureId: c.id, pickupId: c.pickupId, measuredAt: c.measuredAt, metrics: c.metrics)])
        })
    }

    func write(_ b: Batch, _ s: Store, _ name: String) throws {
        try JSONFile.write(b, to: s.paths.batches.appending(path: "\(name)/batch.json"))
        try Data("copy".utf8).write(to: s.paths.batches.appending(path: "\(name)/reference.txt"))
    }

    func library(_ s: Store) async throws -> Library {
        Library(captures: try await s.loadCaptures().captures, pickups: try await s.loadPickups().pickups,
                options: Options.defaults, syncLog: [], batches: await s.loadBatches().batches)
    }

    @Test func oneReportPerPickup() async throws {
        let (s, root) = try await store(["PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt", "GIBSON_BURST2_#1.txt"])
        defer { try? FileManager.default.removeItem(at: root) }
        var b = try await batch(s, master: "PAF_BRIDGE", units: ["SEYMOUR_-_JB", "GIBSON_BURST2_#1"])
        // One pickup measured twice, listed under its serial name, and one not measured.
        b.units = [BatchUnit(name: "A/1", runs: [b.units[0].runs[0], b.units[1].runs[0]]), BatchUnit(name: "A2")]
        try write(b, s, "2026-12-14_STRAT")
        let lib = try await library(s)
        let all = lib.batches[0].reports(lib)
        #expect(all.count == 1)
        #expect(all[0].fileName == "A-1")
        #expect(all[0].capture.name == "GIBSON_BURST2_#1" && all[0].view.primary.id == all[0].capture.id)
        #expect(all[0].view.name == (lib.view(all[0].view.id)?.name == b.units[0].runs[1].name ? "A/1" : lib.view(all[0].view.id)?.name))
        #expect(all[0].result.verdict == lib.batches[0].units[0].verdict)
        #expect(lib.batches[0].reports(lib, passedOnly: true).count == lib.batches[0].count(.pass))
        #expect(BatchView.safeFileName(" a:b. ") == "a-b" && BatchView.safeFileName("..") == "pickup")
    }

    /// Only the chosen batches' own pickups and files go. Masters, merged pickups and other files stay.
    @Test func cleaningUpBatches() async throws {
        let names = ["PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt", "GIBSON_BURST2_#1.txt"]
        let (s, root) = try await store([])
        defer { try? FileManager.default.removeItem(at: root) }
        let dir = try #require(Bundle.module.url(forResource: "Fixtures", withExtension: nil))
        let fake = FakeDevice(try Dictionary(uniqueKeysWithValues: names.map { ($0, try Data(contentsOf: dir.appending(path: $0))) }))
        _ = await s.sync(from: fake)
        try write(try await batch(s, master: "PAF_BRIDGE", units: ["SEYMOUR_-_JB", "GIBSON_BURST2_#1"]), s, "A")
        try write(try await batch(s, master: "GIBSON_BURST2_#1", units: ["PAF_BRIDGE"], started: "2026-12-01T09:00:00.000Z"), s, "B")

        // GIBSON is the master of B, which isn't chosen. With both chosen, nothing holds it back.
        var lib = try await library(s)
        let a = BatchCleanup(["A"], in: lib)
        #expect(a.pickups.map(\.name) == ["SEYMOUR_-_JB"])
        #expect(a.kept.map(\.name) == ["GIBSON_BURST2_#1"])
        #expect(BatchCleanup(["A", "B"], in: lib).pickups.count == 3)
        #expect(BatchCleanup([], in: lib).captureIds.isEmpty)

        // The device's files are found by what was synced, and only verified ones can go.
        let listing = try await fake.list()
        #expect(await s.deviceFiles(of: a.captureIds, in: listing).verified.map(\.name) == ["GIBSON_BURST2_#1.txt", "SEYMOUR_-_JB.txt"])
        let changed = listing.map { DeviceFile(name: $0.name, size: $0.size + 1) }
        let r = await s.deviceFiles(of: a.captureIds, in: changed)
        #expect(r.verified.isEmpty && r.unverified.count == 2)

        // Merged with the user's own pickup: it stays.
        let id = { (n: String) in try #require(lib.allViews.first { $0.name == n }).id }
        try await s.mergePickups(into: try id("SEYMOUR_-_JB"), from: try id("PAF_BRIDGE"))
        lib = try await library(s)
        #expect(BatchCleanup(["A"], in: lib).pickups.isEmpty)
        #expect(BatchCleanup(["A"], in: lib).kept.count == 2)
    }

    /// The results outlive the pickups, and a deleted batch comes back with the snapshot taken first.
    @Test func deletingBatchPickupsAndRecords() async throws {
        let (s, root) = try await store(["PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt"])
        defer { try? FileManager.default.removeItem(at: root) }
        let name = "pl-test-\(UUID().uuidString)"
        try write(try await batch(s, master: "PAF_BRIDGE", units: ["SEYMOUR_-_JB"]), s, name)
        let plan = BatchCleanup([name], in: try await library(s))
        let r = try await s.deleteFromLibrary(plan.pickups.map(\.id))
        #expect(r.pickups == 1)
        var lib = try await library(s)
        #expect(lib.allViews.map(\.name) == ["PAF_BRIDGE"])
        #expect(lib.batches.first?.measured == 1)

        // Unknown names, including ones that point elsewhere, do nothing.
        let before = await s.listBackups().count
        try await s.deleteFromLibrary([], batches: ["nope", "..", "../db"])
        #expect(await s.listBackups().count == before)

        try await s.deleteFromLibrary([], batches: [name])
        lib = try await library(s)
        #expect(lib.batches.isEmpty)
        #expect(lib.allViews.count == 1)
        try await s.restoreBackup(try #require(await s.listBackups().first))
        #expect(await s.loadBatches().batches.count == 1)
        // The test's own folder, not left in the Trash.
        if let t = FileManager.default.urls(for: .trashDirectory, in: .userDomainMask).first { try? FileManager.default.removeItem(at: t.appending(path: name)) }
    }

    @Test func batchPickupsStayBehindTheirCard() async throws {
        let (s, root) = try await store(["PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt", "GIBSON_BURST2_#1.txt"])
        defer { try? FileManager.default.removeItem(at: root) }
        try write(try await batch(s, master: "PAF_BRIDGE", units: ["SEYMOUR_-_JB"]), s, "2026-12-14_STRAT")
        // The first batch's master was measured in an earlier batch: it stays a card of its own.
        try write(try await batch(s, master: "GIBSON_BURST2_#1", units: ["PAF_BRIDGE"], started: "2026-12-01T09:00:00.000Z"), s, "2026-12-01_OLD")
        try FileManager.default.createDirectory(at: s.paths.batches.appending(path: "broken"), withIntermediateDirectories: true)
        try Data("{".utf8).write(to: s.paths.batches.appending(path: "broken/batch.json"))

        #expect(await s.loadBatches().unreadable == ["broken"])
        var lib = try await library(s)
        #expect(lib.batches.map(\.id) == ["2026-12-14_STRAT", "2026-12-01_OLD"])
        #expect(lib.views(includingBatchPickups: false).map(\.name).sorted() == ["GIBSON_BURST2_#1", "PAF_BRIDGE"])
        #expect(lib.views(includingBatchPickups: true).count == 3)
        #expect(lib.batches[0].referencePickupId != nil)

        // The chooser: a master is in its batch and among the user's own pickups, a batch's pickups only in the batch.
        let groups = PickupGroup.list(lib)
        #expect(groups.map(\.id) == ["pickups", "2026-12-14_STRAT", "2026-12-01_OLD"])
        #expect(groups[0].rows.map(\.view.name).sorted() == ["GIBSON_BURST2_#1", "PAF_BRIDGE"])
        #expect(groups[1].rows.map(\.view.name) == ["PAF_BRIDGE", "SEYMOUR_-_JB"])
        #expect(groups[1].pickupCount == 1)
        #expect(groups[1].rows.map(\.role) == [.master, .latest])
        #expect(groups[1].rows[0].verdict == nil && groups[1].rows[1].verdict == lib.batches[0].units[0].verdict)
        #expect(PickupGroup.list(lib, query: "seymour").map(\.id) == ["2026-12-14_STRAT"])
        #expect(PickupGroup.list(lib, query: "no such pickup").isEmpty)

        // A deleted pickup keeps its result in the batch.
        let gone = try #require(lib.batches[0].units[0].last)
        try await s.deleteFromLibrary([try #require(gone.pickupId)])
        lib = try await library(s)
        #expect(lib.batches[0].units[0].last?.pickupId == nil)
        #expect(lib.batches[0].units[0].verdict == gone.result.verdict)
    }

    @Test func backupFilesCarryBatchesAndMoreMeasurementsWin() async throws {
        let (a, rootA) = try await store(["PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt"])
        let (b, rootB) = try await store(["PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt"])
        defer { for r in [rootA, rootB] { try? FileManager.default.removeItem(at: r) } }
        let full = try await batch(a, master: "PAF_BRIDGE", units: ["SEYMOUR_-_JB"])
        var empty = full
        empty.units[0].runs = []
        try write(full, a, "one"); try write(full, a, "two"); try write(empty, a, "three")
        try write(empty, b, "two"); try write(full, b, "three")

        let zip = rootA.appending(path: "backup.zip")
        try await a.exportBackup(to: zip, appVersion: "test")
        let backup = try Store.openBackup(zip)
        defer { Store.discard(backup) }
        let plan = try await b.planImport(backup)
        #expect(plan.newBatches == ["one"] && plan.updatedBatches == ["two"] && !plan.isEmpty)

        let r = try await b.applyBackup(backup, choices: [:])
        #expect(r.batchesAdded == 1 && r.batchesUpdated == 1)
        #expect(await b.loadBatches().batches == ["one": full, "two": full, "three": full])
        #expect(FileManager.default.fileExists(atPath: b.paths.batches.appending(path: "one/reference.txt").path))
        #expect(try await b.planImport(backup).isEmpty)

        // The snapshot taken before the import undoes it, batches included.
        let before = try #require(await b.listBackups().first)
        try await b.restoreBackup(before)
        #expect(await b.loadBatches().batches == ["two": empty, "three": full])
    }

    @Test func restoringAnOlderSnapshot() async throws {
        let (s, root) = try await store(["PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt"])
        defer { try? FileManager.default.removeItem(at: root) }
        let none = try #require(try await s.snapshot(reason: "no batches yet"))
        try write(try await batch(s, master: "PAF_BRIDGE", units: ["SEYMOUR_-_JB"]), s, "one")
        // Made before 3.1.0, so it says nothing about batches: they stay.
        try FileManager.default.moveItem(at: none.appending(path: "batches"), to: root.appending(path: "aside"))
        try await s.restoreBackup(none.lastPathComponent)
        #expect(await s.loadBatches().batches.count == 1)
        // Made with none yet: they go, as the pickups added since do.
        try FileManager.default.moveItem(at: root.appending(path: "aside"), to: none.appending(path: "batches"))
        try await s.restoreBackup(none.lastPathComponent)
        #expect(await s.loadBatches().batches.isEmpty)
    }
}
