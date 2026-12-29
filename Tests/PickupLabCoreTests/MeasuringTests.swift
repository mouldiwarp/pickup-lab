import Foundation
import Testing
@testable import PickupLabCore

/// A Tonefinder with the Direct Control firmware, driven by a script of status answers.
actor FakeTonefinder: DirectControlling, DeviceSource {
    var answers: [Result<DirectStatus, Error>]
    var files: [String: Data]
    var startAnswer: Result<Void, Error> = .success(())
    private(set) var starts = 0
    private(set) var acknowledged: [String] = []
    init(_ answers: [Result<DirectStatus, Error>], files: [String: Data] = [:]) { self.answers = answers; self.files = files }

    func set(start: Result<Void, Error>) { startAnswer = start }
    func status() throws -> DirectStatus { try (answers.count > 1 ? answers.removeFirst() : answers[0]).get() }
    func start(_ job: DirectJob) throws -> DirectStatus { starts += 1; try startAnswer.get(); return MeasuringTests.status(.queued, job) }
    func acknowledge(boot: String, id: String) throws -> DirectStatus { acknowledged.append(id); return DirectStatus(boot: boot, state: .idle) }
    func list() throws -> [DeviceFile] { files.map { DeviceFile(name: $0.key, size: $0.value.count) } }
    func download(_ name: String) throws -> Data { try files[name] ?? { throw DeviceError.http(404, name) }() }
}

actor Saved { var files: [String] = []; func add(_ f: String) { files.append(f) } }

@Suite struct MeasuringTests {
    static let boot = "0123456789abcdef", otherBoot = "fedcba9876543210"
    static let job = DirectJob(boot: boot, id: String(repeating: "a", count: 32), mode: .pickup, name: "STRAT_001")
    static func status(_ s: DirectStatus.State, _ j: DirectJob = job, boot: String? = nil, busy: Bool = false, version: String = Firmware.required) -> DirectStatus {
        DirectStatus(boot: boot ?? j.boot, state: s, id: s == .idle ? "" : j.id, mode: j.mode, file: s == .completed ? j.name + ".txt" : "", busy: busy, version: version)
    }
    static func fixture(_ n: String) throws -> Data {
        try Data(contentsOf: #require(Bundle.module.url(forResource: "Fixtures", withExtension: nil)).appending(path: n))
    }
    static let silent: Result<DirectStatus, Error> = .failure(DeviceError.timeout("x"))

    /// Waits on `d` with no delays and returns the outcome and the files saved.
    func wait(_ d: FakeTonefinder, _ j: DirectJob = job, limit: Duration = .seconds(5), fails: Bool = false) async throws -> (DirectOutcome, [String]) {
        let saved = Saved()
        let o = try await DirectMeasurement(control: d, files: d, poll: .milliseconds(1), limit: limit).wait(j, justStarted: true) { name, _ in
            if fails { throw CocoaError(.fileWriteOutOfSpace) }
            await saved.add(name)
        }
        return (o, await saved.files)
    }

    @Test func statusAnswers() throws {
        func read(_ s: String) throws -> DirectStatus { try DirectStatus.read(Data(s.utf8)) }
        let idle = try read(#"{"protocol":2,"boot":"0123456789abcdef","state":"idle","id":"","mode":"","file":"","busy":false}"#)
        #expect(idle.state == .idle && !idle.busy)
        let id = String(repeating: "a", count: 32)
        #expect(try read(#"{"protocol":2,"boot":"0123456789abcdef","state":"completed","id":"\#(id)","mode":"guitar","file":"A.txt","busy":false}"#).mode == .guitar)
        for bad in [
            "<html>Tonefinder</html>",
            #"{"protocol":1,"boot":"0123456789abcdef","state":"idle","busy":false}"#,
            #"{"protocol":2,"boot":"short","state":"idle","busy":false}"#,
            #"{"protocol":2,"boot":"0123456789abcdef","state":"upgrading","busy":false}"#,
            #"{"protocol":2,"boot":"0123456789abcdef","state":"running","id":"x","mode":"pickup","file":"","busy":true}"#,
            #"{"protocol":2,"boot":"0123456789abcdef","state":"completed","id":"\#(id)","mode":"pickup","file":"../x.txt","busy":false}"#,
        ] { #expect(throws: DirectControlError.unsupported, "\(bad)") { try read(bad) } }
        for (n, ok) in [("STRAT_001", true), ("a-b", true), ("", false), ("A B", false), ("A.txt", false), ("con", false), ("COM1", false),
                        (String(repeating: "x", count: 20), true), (String(repeating: "x", count: 21), false), ("A\n", false)] {
            #expect(DirectControl.isCaptureName(n) == ok, "\(n)")
        }
    }

    @Test func softwareVersion() throws {
        #expect(["3.0.2", "3.0.10", "3.1", "4", "3.0.2.1"].allSatisfy(Firmware.isEnough))
        for old in ["", "3.0.1", "3.0", "2.9.9", "TF_43", "3.0.2-beta", "3..2", "-3.0.2", "3.0.2 "] { #expect(!Firmware.isEnough(old), "\(old)") }
        func read(_ s: String) -> FirmwareState { .read(Data(s.utf8)) }
        let new = #"{"protocol":2,"boot":"0123456789abcdef","state":"idle","id":"","mode":"","file":"","busy":false,"firmware":"TF_43","version":"3.0.2","build":"Dec 29 2026 16:32:22"}"#
        #expect(read(new) == .current("3.0.2", main: "TF_43") && read(new).name == Firmware.name && Firmware.name == "TF_43 (Direct Control 3.0.2)")
        #expect(read(#"{"version":"3.0.2","firmware":"<b>"}"#).name == "Direct Control 3.0.2" && FirmwareState.outdated("").name == nil)
        #expect(read(new).label == Firmware.name && FirmwareState.unknown.label == nil && FirmwareState.outdated("").label == "Older software (no version given)")
        // Only a confirmed version unlocks the pages.
        #expect(read(new).isCurrent && !FirmwareState.unknown.isCurrent && !FirmwareState.outdated("").isCurrent)
        #expect(try DirectStatus.read(Data(new.utf8)).version == "3.0.2")
        // 3.0.1 answers without a version.
        #expect(read(#"{"protocol":2,"boot":"0123456789abcdef","state":"idle","id":"","mode":"","file":"","busy":false}"#) == .outdated(""))
        #expect(read(#"{"version":"3.0.1"}"#) == .outdated("3.0.1"))
        for other in ["<html>Tonefinder</html>", "", "[]", #"{"version":302}"#] { #expect(read(other) == .outdated("")) }
    }

    @Test func oldSoftwareIsNeverStarted() async throws {
        for v in ["", "3.0.1"] {
            let d = FakeTonefinder([.success(Self.status(.idle, version: v))])
            #expect(try await DirectMeasurement(control: d, files: d).prepare(name: "STRAT_001") == .problem(Firmware.short))
        }
    }

    /// shared/firmware.json is what the release check reads.
    @Test func firmwareFileMatches() throws {
        let url = GoldenTests.goldenDir.deletingLastPathComponent().appending(path: "firmware.json")
        let o = try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: String])
        #expect(o["name"] == Firmware.name && o["version"] == Firmware.required && o["url"] == Firmware.download.absoluteString && o["file"] == Firmware.fileName)
        #expect(o["sha256"] == Firmware.sha256 && o["size"] == "\(Firmware.size)" && Set((o["updatesFrom"] ?? "").split(separator: " ").map(String.init)) == Firmware.updatesFrom)
    }

    @Test func resultIsSavedThenAcknowledged() async throws {
        let d = FakeTonefinder([Self.silent, .success(Self.status(.running, busy: true)), .success(Self.status(.completed))],
                               files: ["STRAT_001.txt": try Self.fixture("PAF_BRIDGE.txt")])
        let (o, files) = try await wait(d)
        #expect(o == .completed && files == ["STRAT_001.txt"])
        #expect(await d.acknowledged == [Self.job.id])
    }

    @Test func aFailedImportIsNotAcknowledged() async throws {
        let d = FakeTonefinder([.success(Self.status(.completed))], files: ["STRAT_001.txt": try Self.fixture("PAF_BRIDGE.txt")])
        await #expect(throws: CocoaError.self) { try await wait(d, fails: true) }
        #expect(await d.acknowledged.isEmpty)
    }

    @Test func otherEndings() async throws {
        let failed = FakeTonefinder([.success(Self.status(.failed))])
        #expect(try await wait(failed).0 == .stopped)
        #expect(await failed.acknowledged.count == 1)
        #expect(try await wait(FakeTonefinder([Self.silent]), limit: .zero).0 == .waiting)
        // Restarted without saving anything.
        #expect(try await wait(FakeTonefinder([.success(Self.status(.idle, boot: Self.otherBoot))])).0 == .notRecorded)
        // Restarted, but the file is there.
        let restarted = FakeTonefinder([.success(Self.status(.idle, boot: Self.otherBoot))], files: ["STRAT_001.txt": try Self.fixture("PAF_BRIDGE.txt")])
        #expect(try await wait(restarted) == (.completed, ["STRAT_001.txt"]))
        #expect(await restarted.acknowledged.isEmpty)
        // A guitar test has no unloaded curve, so it doesn't do for a pickup.
        let guitar = try Self.fixture("G_PAF.txt")
        #expect(try await wait(FakeTonefinder([.success(Self.status(.completed))], files: ["STRAT_001.txt": guitar])).0 == .unusable)
        var j = Self.job
        j.mode = .guitar
        #expect(try await wait(FakeTonefinder([.success(Self.status(.completed, j))], files: ["STRAT_001.txt": guitar]), j).0 == .completed)
    }

    @Test func startIsSentOnce() async throws {
        let d = FakeTonefinder([.success(Self.status(.idle))])
        let m = DirectMeasurement(control: d, files: d)
        await d.set(start: .failure(DirectControlError.refused("Connect the exciter before measuring.")))
        #expect(await m.start(Self.job) == "The Tonefinder didn't start. It says: Connect the exciter before measuring.")
        await d.set(start: .failure(DeviceError.timeout("x")))
        #expect(await m.start(Self.job) == nil)
        #expect(await d.starts == 2)
    }

    @Test func readsWhyAStartWasRefused() {
        func reason(_ body: String) -> String? { DirectControl.reason(Data("HTTP/1.0 409 Conflict\r\nContent-Type: text/plain\r\n\r\n\(body)".utf8)) }
        #expect(reason("Connect the exciter before measuring.\n") == "Connect the exciter before measuring.")
        for other in ["", "{}", "<html>No</html>", "Two\nlines", String(repeating: "a", count: 121)] { #expect(reason(other) == nil) }
    }

    @Test func checksBeforeStarting() async throws {
        func prepare(_ s: DirectStatus, files: [String: Data] = [:], finished: String? = nil) async throws -> DirectMeasurement.Ready {
            let d = FakeTonefinder([.success(s)], files: files)
            return try await DirectMeasurement(control: d, files: d).prepare(name: "STRAT_001", finishedJob: finished)
        }
        #expect(try await prepare(Self.status(.idle)) == .ready(boot: Self.boot))
        #expect(try await prepare(Self.status(.idle), files: ["strat_001.TXT": Data()]) == .nameTaken)
        // Our own last job, whose acknowledgement was lost, is cleared; anyone else's isn't.
        #expect(try await prepare(Self.status(.completed), finished: Self.job.id) == .ready(boot: Self.boot))
        for s in [Self.status(.completed), Self.status(.running), Self.status(.idle, busy: true)] {
            guard case .problem = try await prepare(s) else { Issue.record("\(s)"); continue }
        }
        guard case .problem = try await prepare(Self.status(.idle), files: Dictionary(uniqueKeysWithValues: (0..<100).map { ("F\($0).txt", Data()) }))
        else { Issue.record("full"); return }
    }

    // MARK: Batches

    @Test func batchNames() {
        let rule = InGuitarRule()
        func p(_ b: String, _ f: Int = 9, _ c: Int = 8) -> BatchPlan { BatchPlan(referenceId: "", baseName: b, firstNumber: f, count: c) }
        #expect(p("STRAT_").names.first == "STRAT_009" && p("STRAT_").names.last == "STRAT_016")
        #expect(p("STRAT_").nameProblem(rule) == nil)
        for bad in [p(""), p("A B"), p("FIFTEEN_LETTERS"), p("G_STRAT_"), p("S", -1), p("S", 1, 0), p("S", 1, 101), p("S", 995)] { #expect(bad.nameProblem(rule) != nil, "\(bad)") }
        #expect(p("STRAT_").spaceProblem(deviceFiles: ["STRAT_008.txt"], libraryFiles: ["OTHER.txt"]) == nil)
        #expect(p("STRAT_").spaceProblem(deviceFiles: ["strat_010.txt"], libraryFiles: [])?.hasPrefix("Already on the Tonefinder: STRAT_010.") == true)
        #expect(p("STRAT_").spaceProblem(deviceFiles: nil, libraryFiles: ["STRAT_009.txt"])?.hasPrefix("Already in your library") == true)
        #expect(p("STRAT_").spaceProblem(deviceFiles: (0..<95).map { "F\($0).txt" }, libraryFiles: [])?.contains("room for 5 more captures") == true)
    }

    @Test func aBatchFromStartToFinish() async throws {
        let root = FileManager.default.temporaryDirectory.appending(path: "pl-job-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: root) }
        let s = Store(paths: DataPaths(root: root))
        let dir = try #require(Bundle.module.url(forResource: "Fixtures", withExtension: nil))
        _ = try await s.importFiles([dir.appending(path: "PAF_BRIDGE.txt")], rule: InGuitarRule())
        func library() async throws -> Library {
            Library(captures: try await s.loadCaptures().captures, pickups: try await s.loadPickups().pickups, options: Options.defaults,
                    syncLog: [], batches: await s.loadBatches().batches)
        }
        let master = try #require(try await library().views.first)
        let plan = BatchPlan(referenceId: master.id, baseName: "JB_", count: 2, details: ["position": "Neck"])
        let batch = Batch.start(plan, reference: master)
        var job = BatchJob(dataRoot: root.path, id: await s.newBatchId(batch), batch: batch)
        #expect(job.nextName == "JB_001")
        job.skipped.append("JB_001")
        #expect(job.nextName == "JB_001_R2")
        job.pending = DirectJob(boot: Self.boot, mode: .pickup, name: "JB_001_R2")

        let bytes = try Self.fixture("SEYMOUR_-_JB.txt")
        let backups = await s.listBackups().count
        let c = try await s.importMeasured(bytes, fileName: "JB_001_R2.txt", rule: InGuitarRule(), details: plan.details, backupReason: "before batch")
        // The same bytes again, as after a crash before the job was saved.
        let again = try await s.importMeasured(bytes, fileName: "JB_001_R2.txt", rule: InGuitarRule(), details: ["position": "Bridge"])
        #expect(again.id == c.id)
        #expect(await s.listBackups().count == backups + 1)
        job.record(c, name: "JB_001_R2")
        #expect(job.pending == nil && job.finishedJob != nil && job.nextName == "JB_001_R3" && job.nextUnmeasured == 1)
        try await s.saveBatch(job.batch, id: job.id)
        #expect(await s.newBatchId(batch) == job.id + "-2")

        let lib = try await library()
        let v = try #require(lib.batches.first)
        #expect(v.measured == 1 && v.referencePickupId == master.id && !v.batch.finished)
        let measured = try #require(lib.view(c.pickupId))
        #expect(measured.field("position") == "Neck")
        #expect(PickupLabel.suggestedSerial(measured, lib) == "JB_001")
        #expect(FileManager.default.fileExists(atPath: s.paths.batches.appending(path: "\(job.id)/reference.txt").path))

        let file = root.appending(path: "batch-job.json")
        try job.save(to: file)
        #expect(BatchJob.load(dataRoot: root.path, from: file) == job)
        #expect(BatchJob.load(dataRoot: "/elsewhere", from: file) == nil)
    }

    // MARK: Labels

    @Test func labelsFitTheirSheets() {
        for s in LabelSheet.all {
            let (x, y) = s.position(s.perPage - 1)
            let (x0, y0) = s.position(0)
            #expect(x0 >= -0.01 && y0 >= -0.01, "\(s.name)")
            #expect(x + s.width <= s.pageWidth + 0.01 && y + s.height <= s.pageHeight + 0.01, "\(s.name)")
        }
        #expect(Set(LabelSheet.all.map(\.id)).count == LabelSheet.all.count)
        let l = LabelLayout(sheet: .find("63x38"), first: 20, copies: 2)
        #expect(l.pageCount(2) == 2 && l.pageCount(0) == 0)
        #expect(l.label(page: 0, place: 18, of: 2) == nil && l.label(page: 0, place: 20, of: 2) == 0)
        #expect(l.label(page: 1, place: 1, of: 2) == 1 && l.label(page: 1, place: 2, of: 2) == nil)
    }

    @Test func sounds() {
        // The same lengths as MeasuringTests.cs.
        let sizes = Dictionary(uniqueKeysWithValues: MeasuringSound.allCases.map { ($0, $0.wav.count) })
        #expect(sizes == [.pass: 48554, .fail: 61784, .done: 44144, .problem: 66194])
        #expect(MeasuringSound.pass.wav.prefix(4) == Data("RIFF".utf8))
        #expect(MeasuringSound(verdict: .pass) == .pass && MeasuringSound(verdict: .fail) == .fail)
        #expect(MeasuringSound(verdict: .incomplete) == .fail && MeasuringSound(verdict: nil) == .problem)
    }
}
