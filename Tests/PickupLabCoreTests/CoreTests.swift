import Foundation
import Synchronization
import Testing
@testable import PickupLabCore

func fixture(_ name: String) throws -> Data {
    let url = try #require(Bundle.module.url(forResource: name, withExtension: nil, subdirectory: "Fixtures"))
    return try Data(contentsOf: url)
}

func fixtureText(_ name: String) throws -> String { String(decoding: try fixture(name), as: UTF8.self) }

func tempRoot() -> URL {
    let u = FileManager.default.temporaryDirectory.appending(path: "pickuplab-test-\(UUID().uuidString)")
    try? FileManager.default.createDirectory(at: u, withIntermediateDirectories: true)
    return u
}

@Suite struct ParserTests {
    @Test func benchCapture() throws {
        let p = try TonefinderParser.parse(fixtureText("PAF_BRIDGE.txt"))
        #expect(p.name == "PAF_BRIDGE")
        #expect(p.measuredAt == "2026-12-01T22:00:55")
        #expect(p.hasUnloaded && p.hasLoaded)
        #expect(p.data.freq.count > 300)
        #expect(p.metrics.inductanceH != nil)
        #expect(p.deviceConstruction["magnetType"] == "ALNICO 2")
        #expect(!InGuitarRule().matches(fileName: "PAF_BRIDGE.txt", integrity: p.integrity))
    }

    @Test func inGuitarCapture() throws {
        let p = try TonefinderParser.parse(fixtureText("G_PAF.txt"))
        #expect(!p.hasUnloaded)
        #expect(p.hasLoaded)
        #expect(p.integrity.contains("[P2]GUITAR TEST AS LOADED"))
        #expect(InGuitarRule().matches(fileName: "G_PAF.txt", integrity: p.integrity))
        #expect(InGuitarRule(prefixes: [], honourDeviceFlag: true).matches(fileName: "x.txt", integrity: p.integrity))
        #expect(!InGuitarRule(prefixes: [], honourDeviceFlag: false).matches(fileName: "G_PAF.txt", integrity: p.integrity))
    }

    @Test func hashInNameIsBenchNotGuitar() throws {
        let p = try TonefinderParser.parse(fixtureText("GIBSON_BURST2_#1.txt"))
        #expect(p.name == "GIBSON_BURST2_#1")
        #expect(p.hasUnloaded)
        #expect(!InGuitarRule().matches(fileName: "GIBSON_BURST2_#1.txt", integrity: p.integrity))
    }

    @Test func rejectsNonCapture() {
        #expect(throws: ParseError.self) { try TonefinderParser.parse("hello\nworld") }
    }

    @Test func listing() throws {
        let files = ListingParser.parse(try fixtureText("serverFiles.html"))
        #expect(files.count >= 20)
        #expect(files.contains { $0.name == "GIBSON_BURST2_#1.txt" && $0.size > 0 })
        #expect(files.allSatisfy { $0.name.hasSuffix(".txt") })
    }
}

@Suite struct DeviceSafetyTests {
    @Test func allowList() throws {
        try DeviceClient.assertAllowed("/serverFiles")
        try DeviceClient.assertAllowed("/G_PAF.txt")
        try DeviceClient.assertAllowed("/GIBSON_BURST2_#1.txt")
        for bad in ["/", "/serverMenu", "/delete?file=x.txt", "/reset", "/syncDateTime", "/update", "/../x.txt", "/a/b.txt",
                    "/x.txt?delete=1", "/x.txt\r\nX: y", "/serverFiles2"] {
            #expect(throws: DeviceError.self, "should refuse \(bad)") { try DeviceClient.assertAllowed(bad) }
        }
    }

    @Test func cleanHost() {
        #expect(DeviceClient.cleanHost(" http://192.168.1.20/ ") == "192.168.1.20")
        #expect(DeviceClient.cleanHost("192.168.1.20:8080") == "192.168.1.20")
        #expect(DeviceClient.cleanHost("tonefinder.local") == "tonefinder.local")
    }

    @Test func httpParsing() throws {
        let plain = Data("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 5\r\n\r\nhello".utf8)
        #expect(try RawHTTP.parseResponse(plain, label: "x") == Data("hello".utf8))
        let chunked = Data("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n6\r\n world\r\n0\r\n\r\n".utf8)
        #expect(try RawHTTP.parseResponse(chunked, label: "x") == Data("hello world".utf8))
        let notFound = Data("HTTP/1.1 404 Not Found\r\n\r\n".utf8)
        #expect(throws: DeviceError.http(404, "x")) { try RawHTTP.parseResponse(notFound, label: "x") }
    }
}

/// In-memory device double.
final class FakeDevice: DeviceSource, @unchecked Sendable {
    var files: [String: Data]
    var downloads: [String] = []
    var offline = false
    /// Runs while a download is in progress, to change the library mid-sync.
    var duringDownload: (@Sendable (String) async -> Void)?
    init(_ files: [String: Data]) { self.files = files }
    func list() async throws -> [DeviceFile] {
        if offline { throw DeviceError.connection("offline") }
        return files.map { DeviceFile(name: $0.key, size: $0.value.count) }.sorted { $0.name < $1.name }
    }
    func download(_ name: String) async throws -> Data {
        downloads.append(name)
        await duringDownload?(name)
        return files[name]!
    }
}

@Suite struct SyncTests {
    /// Cancelling keeps what was downloaded, reports progress, and says how many files weren't checked.
    @Test func cancelStopsAndReports() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        let dev = FakeDevice([
            "G_PAF.txt": try fixture("G_PAF.txt"),
            "PAF_BRIDGE.txt": try fixture("PAF_BRIDGE.txt"),
            "GIBSON_BURST2_#1.txt": try fixture("GIBSON_BURST2_#1.txt"),
        ])
        let seen = Mutex<[SyncProgress]>([])
        var opts = SyncOptions()
        opts.progress = { p in
            seen.withLock { $0.append(p) }
            if p.checked == 1 { withUnsafeCurrentTask { $0?.cancel() } }
        }
        let r = await Task { await store.sync(from: dev, options: opts) }.value
        #expect(r.ok)
        #expect(dev.downloads.count == 1)
        #expect(r.message == "Sync cancelled: 1 new, 0 unchanged, 2 not checked")
        #expect(seen.withLock { $0 } == [SyncProgress(checked: 0, total: 3, new: 0), SyncProgress(checked: 1, total: 3, new: 1)])
        #expect(try await store.loadCaptures().captures.count == 1)
    }

    @Test func incrementalAndVersioned() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        let dev = FakeDevice([
            "G_PAF.txt": try fixture("G_PAF.txt"),
            "PAF_BRIDGE.txt": try fixture("PAF_BRIDGE.txt"),
            "GIBSON_BURST2_#1.txt": try fixture("GIBSON_BURST2_#1.txt"),
        ])

        let r1 = await store.sync(from: dev)
        #expect(r1.ok)
        #expect(r1.newCaptures.count == 3)
        #expect(r1.message == "3 new, 0 unchanged")
        let caps = try await store.loadCaptures()
        #expect(caps.captures.count == 3)
        #expect(caps.captures.first { $0.fileName == "G_PAF.txt" }?.inGuitar == true)
        #expect(caps.captures.first { $0.fileName == "GIBSON_BURST2_#1.txt" }?.inGuitar == false)
        for c in caps.captures {
            #expect(FileManager.default.fileExists(atPath: DataPaths(root: root).rawFile(c.rawPath).path))
        }

        // Second sync: nothing downloaded.
        dev.downloads = []
        let r2 = await store.sync(from: dev)
        #expect(dev.downloads.isEmpty)
        #expect(r2.message == "0 new, 3 unchanged")

        // Changed file on the device: one download, new version linked to the old one, same pickup.
        dev.files["PAF_BRIDGE.txt"]! += Data("\n".utf8)
        var direct = SyncOptions()
        direct.askBeforeUpdating = false
        let r3 = await store.sync(from: dev, options: direct)
        #expect(dev.downloads == ["PAF_BRIDGE.txt"])
        #expect(r3.newCaptures.count == 1)
        let after = try await store.loadCaptures()
        let v = after.captures.filter { $0.fileName == "PAF_BRIDGE.txt" }.sorted { $0.version < $1.version }
        #expect(v.count == 2)
        #expect(v[1].version == 2 && v[1].previousId == v[0].id && v[1].pickupId == v[0].pickupId)

        // Offline is reported, not thrown.
        dev.offline = true
        let r4 = await store.sync(from: dev)
        #expect(r4.offline == true && !r4.ok)

        // Backups were taken and the log is newest first.
        #expect(await !store.listBackups().isEmpty)
        let log = try await store.loadSyncLog()
        #expect(log.count == 4 && log[0].offline == true)
    }

    /// Tone DNA filled in on the device after the first sync: the updated file is pulled as a
    /// new version of the same pickup, and the library switches to the Tonefinder's ratings,
    /// keeping the user's own details.
    @Test func toneDnaAddedLaterReplacesEstimate() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        let original = try fixture("PAF_BRIDGE.txt")
        let dev = FakeDevice(["PAF_BRIDGE.txt": original])
        _ = await store.sync(from: dev)

        func library() async throws -> Library {
            Library(captures: try await store.loadCaptures().captures, pickups: try await store.loadPickups().pickups,
                    options: try await store.loadOptions(), syncLog: [])
        }
        let before = try await library()
        #expect(before.allViews.count == 1 && before.allViews[0].dnaSource == .estimated)

        // User details on the pickup must survive the update.
        var picks = try await store.loadPickups()
        picks.pickups[0].notes = "keep me"
        try await store.savePickups(picks)

        var text = String(decoding: original, as: UTF8.self)
        for (k, v) in [("Brightness", 41), ("Clarity", 52), ("Compression", 63), ("Attack", 34), ("Body", 75)] {
            text = text.replacingOccurrences(of: "\n\(k),\r\n", with: "\n\(k),\(v)\r\n")
        }
        dev.files["PAF_BRIDGE.txt"] = Data(text.utf8)
        var direct = SyncOptions()
        direct.askBeforeUpdating = false
        let r = await store.sync(from: dev, options: direct)
        #expect(r.newCaptures.count == 1)

        let after = try await library()
        #expect(after.allViews.count == 1)
        let v = after.allViews[0]
        #expect(v.captures.count == 2)
        #expect(v.primary.version == 2)
        #expect(v.dnaSource == .device)
        #expect(v.dna.brightness == 41 && v.dna.body == 75)
        #expect(v.pickup.notes == "keep me")
    }

    /// Same-size edit: only a full (checksum) check can see it. It's held for the user, not applied.
    @Test func fullCheckStagesSameSizeChangeUntilAccepted() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = DataPaths(root: root)
        let store = Store(paths: paths)
        let original = try fixture("PAF_BRIDGE.txt")
        let dev = FakeDevice(["PAF_BRIDGE.txt": original])
        _ = await store.sync(from: dev)

        // Change one digit of the comments-free resistance line, keeping the size identical.
        var text = String(decoding: original, as: UTF8.self)
        let line = text.components(separatedBy: "\r\n").first { $0.hasPrefix("Temperature,") }!
        let last = line.last!
        let swapped = String(line.dropLast()) + (last == "1" ? "2" : "1")
        text = text.replacingOccurrences(of: line + "\r\n", with: swapped + "\r\n")
        dev.files["PAF_BRIDGE.txt"] = Data(text.utf8)
        #expect(dev.files["PAF_BRIDGE.txt"]!.count == original.count)

        // A quick check doesn't download it (same size).
        dev.downloads = []
        let quick = await store.sync(from: dev)
        #expect(dev.downloads.isEmpty && quick.newCaptures.isEmpty)

        // A full check downloads everything, spots the change and stages it.
        var full = SyncOptions()
        full.fullCheck = true
        let r = await store.sync(from: dev, options: full)
        #expect(r.pendingUpdates == ["PAF_BRIDGE.txt"] && r.newCaptures.isEmpty)
        var u = await store.loadUpdates()
        #expect(u.pending.count == 1 && u.lastFullCheckAt != nil)
        #expect(u.pending[0].changes.map(\.key) == ["Temperature"])
        #expect(try await store.loadCaptures().captures.count == 1)
        #expect(FileManager.default.fileExists(atPath: paths.incoming.appending(path: u.pending[0].stagedFile).path))

        // Running it again doesn't stage a duplicate.
        _ = await store.sync(from: dev, options: full)
        #expect(await store.loadUpdates().pending.count == 1)

        // Rebuilding from raw/ never applies a waiting update.
        _ = try await store.reimportFromRaw(rule: InGuitarRule())
        #expect(try await store.loadCaptures().captures.count == 1)

        // Accepting adds version 2 of the same pickup.
        let n = try await store.acceptUpdates([u.pending[0].id], rule: InGuitarRule())
        #expect(n.applied == 1)
        let caps = try await store.loadCaptures().captures
        #expect(caps.count == 2 && Set(caps.map(\.pickupId)).count == 1 && caps.map(\.version).max() == 2)
        u = await store.loadUpdates()
        #expect(u.pending.isEmpty)

        // Nothing left to find afterwards.
        let again = await store.sync(from: dev, options: full)
        #expect(again.pendingUpdates == nil && again.newCaptures.isEmpty)
    }

    @Test func ignoredUpdateIsNotOfferedAgainButNewFilesStillImport() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        let original = try fixture("PAF_BRIDGE.txt")
        let dev = FakeDevice(["PAF_BRIDGE.txt": original])
        _ = await store.sync(from: dev)

        // Size change: the quick check finds it and, with ask-first on (default), holds it.
        dev.files["PAF_BRIDGE.txt"] = Data((String(decoding: original, as: UTF8.self)
            .replacingOccurrences(of: "\nBrightness,\r\n", with: "\nBrightness,40\r\n")).utf8)
        dev.files["G_PAF.txt"] = try fixture("G_PAF.txt")
        let r = await store.sync(from: dev)
        #expect(r.newCaptures.count == 1) // the new file imports straight away
        #expect(r.pendingUpdates == ["PAF_BRIDGE.txt"])
        #expect(r.message.contains("1 update waiting"))
        let u = await store.loadUpdates()
        #expect(u.pending[0].changes.contains { $0.key == "Brightness" && $0.new == "40" })
        #expect(u.pending[0].curveChanged == false)

        // The next quick check doesn't download it again.
        dev.downloads = []
        _ = await store.sync(from: dev)
        #expect(dev.downloads.isEmpty)

        try await store.dismissUpdates([u.pending[0].id])
        #expect(await store.loadUpdates().pending.isEmpty)
        var full = SyncOptions()
        full.fullCheck = true
        let again = await store.sync(from: dev, options: full)
        #expect(again.pendingUpdates == nil)
        #expect(try await store.loadCaptures().captures.count == 2)
    }

    /// A changed copy of PAF_BRIDGE.txt (one byte longer) waiting on the Updates page, plus a second device file.
    private func waitingUpdate() async throws -> (Store, FakeDevice, PendingUpdate, DataPaths) {
        let root = tempRoot()
        let paths = DataPaths(root: root)
        let store = Store(paths: paths)
        let original = try fixture("PAF_BRIDGE.txt")
        let dev = FakeDevice(["PAF_BRIDGE.txt": original, "G_PAF.txt": try fixture("G_PAF.txt")])
        _ = await store.sync(from: dev)
        dev.files["PAF_BRIDGE.txt"] = original + Data("\n".utf8)
        _ = await store.sync(from: dev)
        let u = try #require(await store.loadUpdates().pending.first)
        return (store, dev, u, paths)
    }

    /// The reported bug: accepting an update while a full check was downloading. The check then saved the library it
    /// had read before, which dropped the accepted version and brought back the update with its waiting copy gone.
    @Test func acceptingDuringASyncIsKept() async throws {
        let (store, dev, u, paths) = try await waitingUpdate()
        defer { try? FileManager.default.removeItem(at: paths.root) }
        dev.duringDownload = { name in
            if name == "G_PAF.txt" { _ = try? await store.acceptUpdates([u.id], rule: InGuitarRule()) }
        }
        var full = SyncOptions()
        full.fullCheck = true
        let r = await store.sync(from: dev, options: full)
        #expect(r.ok && r.pendingUpdates == nil)
        let caps = try await store.loadCaptures().captures
        #expect(caps.contains { $0.id == u.id && $0.version == 2 })
        #expect(await store.loadUpdates().pending.isEmpty)
    }

    /// The same for an edit made while a sync downloads.
    @Test func editingDuringASyncIsKept() async throws {
        let (store, dev, _, paths) = try await waitingUpdate()
        defer { try? FileManager.default.removeItem(at: paths.root) }
        dev.duringDownload = { _ in
            if var p = try? await store.loadPickups().pickups.first {
                p.notes = "edited during sync"
                try? await store.updatePickup(p)
            }
        }
        var full = SyncOptions()
        full.fullCheck = true
        _ = await store.sync(from: dev, options: full)
        #expect(try await store.loadPickups().pickups.contains { $0.notes == "edited during sync" })
    }

    /// The library state the bug left behind: the update is waiting, its copy in incoming/ is gone, but the identical
    /// bytes are in raw/. Accepting uses those.
    @Test func acceptUsesTheRawCopyWhenTheWaitingOneIsMissing() async throws {
        let (store, _, u, paths) = try await waitingUpdate()
        defer { try? FileManager.default.removeItem(at: paths.root) }
        let staged = paths.incoming.appending(path: u.stagedFile)
        let raw = paths.raw.appending(path: "2020-01-01/PAF_BRIDGE__\(u.sha256.prefix(8)).txt")
        try FileManager.default.createDirectory(at: raw.deletingLastPathComponent(), withIntermediateDirectories: true)
        try FileManager.default.moveItem(at: staged, to: raw)

        let r = try await store.acceptUpdates([u.id], rule: InGuitarRule())
        #expect(r == { var x = AcceptResult(); x.applied = 1; return x }())
        let cap = try #require(try await store.loadCaptures().captures.first { $0.id == u.id })
        #expect(cap.rawPath == "raw/2020-01-01/PAF_BRIDGE__\(u.sha256.prefix(8)).txt")
        #expect(await store.loadUpdates().pending.isEmpty)
    }

    /// With no unchanged copy anywhere, the update is cleared rather than failing every time, nothing is added, no
    /// backup is used up, and the next quick sync fetches it and offers it again.
    @Test func acceptWithNoCopyFetchesItAgain() async throws {
        let (store, dev, u, paths) = try await waitingUpdate()
        defer { try? FileManager.default.removeItem(at: paths.root) }
        try Data("tampered".utf8).write(to: paths.incoming.appending(path: u.stagedFile))
        let backups = await store.listBackups().count

        let r = try await store.acceptUpdates([u.id], rule: InGuitarRule())
        #expect(r.applied == 0 && r.fetchAgain == ["PAF_BRIDGE.txt"])
        #expect(try await store.loadCaptures().captures.count == 2)
        #expect(await store.loadUpdates().pending.isEmpty)
        #expect(await store.listBackups().count == backups)

        dev.downloads = []
        let again = await store.sync(from: dev)
        #expect(dev.downloads == ["PAF_BRIDGE.txt"] && again.pendingUpdates == ["PAF_BRIDGE.txt"])
        let fresh = try #require(await store.loadUpdates().pending.first)
        #expect(try await store.acceptUpdates([fresh.id], rule: InGuitarRule()).applied == 1)
    }

    /// An update that's already in the library is cleared, and doesn't stop another accepted with it.
    @Test func acceptClearsOneAlreadyInTheLibrary() async throws {
        let (store, dev, u, paths) = try await waitingUpdate()
        defer { try? FileManager.default.removeItem(at: paths.root) }
        _ = try await store.acceptUpdates([u.id], rule: InGuitarRule())
        // Put the stale entry back, as the bug did, alongside a second real update.
        var stale = await store.loadUpdates()
        stale.pending.append(u)
        try await store.saveUpdates(stale)
        dev.files["G_PAF.txt"] = try fixture("G_PAF.txt") + Data("\n".utf8)
        _ = await store.sync(from: dev)
        // The sync itself already clears the stale one.
        let pending = await store.loadUpdates().pending
        #expect(pending.map(\.fileName) == ["G_PAF.txt"])

        stale = await store.loadUpdates()
        stale.pending.append(u)
        try await store.saveUpdates(stale)
        let r = try await store.acceptUpdates([u.id, pending[0].id], rule: InGuitarRule())
        #expect(r.applied == 1 && r.alreadyInLibrary == 1 && r.fetchAgain.isEmpty)
        #expect(await store.loadUpdates().pending.isEmpty)
    }

    @Test func reimportKeepsGroupingAndMerge() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        let dev = FakeDevice(["G_PAF.txt": try fixture("G_PAF.txt"), "PAF_BRIDGE.txt": try fixture("PAF_BRIDGE.txt")])
        _ = await store.sync(from: dev)
        var picks = try await store.loadPickups()
        #expect(picks.pickups.count == 2)

        let lib = Library(captures: try await store.loadCaptures().captures, pickups: picks.pickups, options: Options.defaults, syncLog: [])
        #expect(lib.suggestions.count == 1)

        try await store.mergePickups(into: "paf-bridge", from: "g-paf")
        picks = try await store.loadPickups()
        #expect(picks.pickups.count == 1 && picks.pickups[0].captureIds.count == 2)

        let r = try await store.reimportFromRaw(rule: InGuitarRule())
        #expect(r.files == 2 && r.captures == 2 && r.errors == 0)
        picks = try await store.loadPickups()
        #expect(picks.pickups.count == 1 && picks.pickups[0].captureIds.count == 2)
        let caps = try await store.loadCaptures()
        #expect(caps.captures.allSatisfy { $0.pickupId == "paf-bridge" })
    }

    @Test func backupRotation() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root), backupsToKeep: 3)
        try await store.saveOptions(Options.defaults)
        for i in 0..<6 { try await store.snapshot(reason: "test \(i)") }
        #expect(await store.listBackups().count == 3)
    }
    // MARK: Re-sync a pickup from the analyser

    /// The edited values go back to the analyser's, the device's changed copy is added as the newest version (earlier
    /// ones kept), a waiting update for it is replaced, the pickup's own details stay, and a backup is taken first.
    @Test func resyncReplacesEditsWithTheAnalyser() async throws {
        let (store, dev, u, paths) = try await waitingUpdate()
        defer { try? FileManager.default.removeItem(at: paths.root) }
        var p = try #require(await store.loadPickups().pickups.first { $0.captureIds.contains(u.previousCaptureId!) })
        p.construction = ["magnetType": "Alnico 2", "turns": "9000", "coreLength": ""]
        p.notes = "kept"
        try await store.updatePickup(p)
        let backups = await store.listBackups().count

        let r = await store.resyncPickup(p.id, from: dev, rule: InGuitarRule())
        #expect(r.ok && r.error == nil)
        #expect(r.added == [u.id])
        #expect(r.clearedFields == ["magnetType", "turns"])
        let after = try #require(await store.loadPickups().pickups.first { $0.id == p.id })
        #expect(after.construction.isEmpty && after.notes == "kept")
        #expect(after.captureIds == [u.previousCaptureId!, u.id])
        #expect(await store.loadUpdates().pending.isEmpty)
        #expect(!FileManager.default.fileExists(atPath: paths.incoming.appending(path: u.stagedFile).path))
        #expect(await store.listBackups().count == backups + 1)
        #expect(try await store.loadSyncLog().first?.message.hasPrefix("Re-synced") == true)

        // Again: nothing new, nothing to clear.
        let again = await store.resyncPickup(p.id, from: dev, rule: InGuitarRule())
        #expect(again.ok && again.added.isEmpty && again.unchanged == ["PAF_BRIDGE.txt"] && again.clearedFields.isEmpty)
    }

    /// Offline, or a file that can't be downloaded: nothing changes, edits included.
    @Test func resyncChangesNothingWhenItCantFetch() async throws {
        let (store, dev, u, paths) = try await waitingUpdate()
        defer { try? FileManager.default.removeItem(at: paths.root) }
        var p = try #require(await store.loadPickups().pickups.first { $0.captureIds.contains(u.previousCaptureId!) })
        p.construction = ["turns": "9000"]
        try await store.updatePickup(p)
        dev.offline = true
        let r = await store.resyncPickup(p.id, from: dev, rule: InGuitarRule())
        #expect(!r.ok && r.error != nil)
        dev.offline = false
        dev.files["PAF_BRIDGE.txt"] = nil
        let gone = await store.resyncPickup(p.id, from: dev, rule: InGuitarRule())
        #expect(!gone.ok && gone.notOnDevice == ["PAF_BRIDGE.txt"])
        #expect(try await store.loadPickups().pickups.first { $0.id == p.id }?.construction == ["turns": "9000"])
        #expect(await store.loadUpdates().pending.count == 1)
    }

    /// After a split the newest version can sit in another pickup: re-syncing the original files the analyser's new
    /// copy under the pickup asked for, and the pickup page offers the other one for merging back.
    @Test func resyncAfterASplitAndSameFileLinks() async throws {
        let (store, dev, u, paths) = try await waitingUpdate()
        defer { try? FileManager.default.removeItem(at: paths.root) }
        try await store.acceptUpdates([u.id], rule: InGuitarRule())
        let original = try #require(await store.loadPickups().pickups.first { $0.captureIds.contains(u.id) })
        let splitId = try #require(try await store.splitCapture(u.id))
        var caps = try await store.loadCaptures().captures
        var picks = try await store.loadPickups().pickups
        #expect(Grouping.sameFile(original.id, picks, caps) == [SameFileLink(pickupId: splitId, fileNames: ["PAF_BRIDGE.txt"], versions: [2])])
        #expect(Grouping.sameFile(splitId, picks, caps).map(\.pickupId) == [original.id])
        #expect(Grouping.sameFile(picks.first { $0.id != original.id && $0.id != splitId }!.id, picks, caps).isEmpty)

        // The analyser's copy is the split-off version: reported, not moved.
        let r = await store.resyncPickup(original.id, from: dev, rule: InGuitarRule())
        #expect(r.ok && r.added.isEmpty && r.elsewhere == ["PAF_BRIDGE.txt": splitId])

        // A newer save on the analyser lands in the pickup that was re-synced.
        dev.files["PAF_BRIDGE.txt"] = try fixture("PAF_BRIDGE.txt") + Data("\n\n".utf8)
        let r2 = await store.resyncPickup(original.id, from: dev, rule: InGuitarRule())
        let added = try #require(r2.added.first)
        caps = try await store.loadCaptures().captures
        picks = try await store.loadPickups().pickups
        #expect(caps.first { $0.id == added }?.pickupId == original.id)
        #expect(caps.first { $0.id == added }?.version == 3)
        #expect(picks.first { $0.id == original.id }?.captureIds.contains(added) == true)
        #expect(picks.first { $0.id == splitId }?.captureIds == [u.id])
    }
}

@Suite struct AnalysisTests {
    func captures() throws -> [Capture] {
        var caps = CapturesDb(), picks = PickupsDb()
        let paths = DataPaths(root: tempRoot())
        for f in ["G_PAF.txt", "PAF_BRIDGE.txt", "GIBSON_BURST2_#1.txt", "SEYMOUR_-_JB.txt"] {
            try Sync.importBytes(try fixture(f), fileName: f, deviceSize: 1, caps: &caps, picks: &picks, paths: paths, rule: InGuitarRule())
        }
        return caps.captures
    }

    @Test func responseRangeCoversAllCurvesToChartTop() throws {
        let caps = try captures()
        var hi = -Double.infinity, lo = Double.infinity
        for c in caps { for k in CurveKind.allCases {
            let v = Curves.values(c.data, k)
            for i in c.data.freq.indices where c.data.freq[i] >= 20 && c.data.freq[i] <= Library.chartMaxHz {
                if let x = v[i] { hi = max(hi, x); lo = min(lo, x) }
            }
        } }
        let r = Library.responseRange(caps)
        #expect(r.upperBound == (hi * 1.25).rounded(.up))
        #expect(r.lowerBound <= lo && r.lowerBound > lo - 6)
        #expect(Library(captures: caps, pickups: [], options: Options.defaults, syncLog: []).responseRange == r)
    }

    @Test func logGrid() {
        let g = Curves.logGrid(100, 10000, 3)
        #expect(abs(g[0] - 100) < 1e-9 && abs(g[1] - 1000) < 1e-6 && abs(g[2] - 10000) < 1e-6)
    }

    @Test func dnaAndSimilarity() throws {
        let caps = try captures()
        let model = DnaModel.fit(caps)
        #expect(model.kind == .heuristic) // fewer than 4 reference captures here
        for c in caps {
            let e = model.effective(c)
            for a in DnaAxis.allCases { #expect((0...100).contains(e.dna[a])) }
        }
        let dna = Dictionary(uniqueKeysWithValues: caps.map { ($0.id, model.effective($0).dna) })
        let gpaf = caps.first { $0.fileName == "G_PAF.txt" }!
        let hits = Similarity.findSimilar(gpaf, pool: caps, dna: dna)
        #expect(hits.count == 3)
        #expect(hits.allSatisfy { (0...100).contains($0.score) })
    }

    @Test func rlc() {
        let r = RlcModel.simulate(r: 8000, l: 4.5, cPf: 120, load: .standard)
        #expect(r.peakHz > 2000 && r.peakHz < 8000)
        let darker = RlcModel.simulate(r: 8000, l: 4.5, cPf: 120,
                                       load: LoadParams(cablePf: 1000, volumeKohm: 250, toneKohm: 250, toneCapNf: 22, ampInputKohm: 1000))
        #expect(darker.peakHz < r.peakHz)
        #expect(RlcModel.toneKnobToKohm(10, potKohm: 500) == 500)
        #expect(RlcModel.toneKnobToKohm(0, potKohm: 500) == 0.1)
    }

    @Test func queryLanguage() throws {
        let caps = try captures()
        var picks: [Pickup] = []
        for c in caps {
            var p = Sync.newPickup(name: c.name, existing: picks)
            p.captureIds = [c.id]
            picks.append(p)
        }
        let fixed = caps.enumerated().map { i, c -> Capture in var c = c; c.pickupId = picks[i].id; return c }
        let lib = Library(captures: fixed, pickups: picks, options: Options.defaults, syncLog: [])
        #expect(lib.views.count == 4)
        #expect(lib.views.filter(Query.compile("in-guitar").pred).count == 1)
        #expect(lib.views.filter(Query.compile("alnico").pred).count == 4)
        #expect(lib.views.filter(Query.compile("L>0 R:1k-50k").pred).count == 4)
        #expect(Query.compile("zz>3").errors.count == 1)
        #expect(Query.compile("fres:abc-def").errors.count == 1)
        let jb = lib.views.first { $0.name == "SEYMOUR_-_JB" }!
        #expect(jb.field("magnetType") == "Alnico 5")
        #expect(jb.field("wireAWG") == "44 AWG")
        #expect(jb.field("pickupType") == "Humbucker")
    }

    @Test func positionInference() {
        #expect(Options.inferPosition("P90 NECK") == "Neck")
        #expect(Options.inferPosition(nil, "TESLA_HB_BRIDGE") == "Bridge")
        #expect(Options.inferPosition("NECKLACE") == nil)
    }

    @Test func pairing() {
        let n = Pairing.Candidate(id: "n", position: "Neck", inductanceH: 3.5, dna: ToneDna(brightness: 40, clarity: 50, compression: 50, attack: 50, body: 70))
        let b = Pairing.Candidate(id: "b", position: "Bridge", inductanceH: 4.5, dna: ToneDna(brightness: 65, clarity: 50, compression: 55, attack: 60, body: 45))
        let s = Pairing.suggest([n, b])
        #expect(s.count == 1 && s[0].score > 70 && s[0].notes.contains("Balanced output"))
    }

    @Test func configRoundTripAndPaths() throws {
        var cfg = AppConfig()
        cfg.deviceHost = "10.0.0.5"
        cfg.rawFolder = "/tmp/rawx"
        let url = tempRoot().appending(path: "config.json")
        try AppConfigStore.save(cfg, to: url)
        let back = AppConfigStore.load(from: url)
        #expect(back == cfg)
        let p = DataPaths(back)
        #expect(p.rawFile("raw/2026-01-01/x__abc.txt").path == "/tmp/rawx/2026-01-01/x__abc.txt")
        // Missing keys fall back to defaults.
        try Data(#"{"deviceHost":"1.2.3.4"}"#.utf8).write(to: url)
        let partial = AppConfigStore.load(from: url)
        #expect(partial.deviceHost == "1.2.3.4" && partial.autoSyncMinutes == 10)
    }
}

/// Device double that can delete.
final class FakeDeletingDevice: DeletingDeviceSource, @unchecked Sendable {
    let inner: FakeDevice
    var deleted: [String] = []
    init(_ inner: FakeDevice) { self.inner = inner }
    func list() async throws -> [DeviceFile] { try await inner.list() }
    func download(_ name: String) async throws -> Data { try await inner.download(name) }
    func deleteFile(_ name: String) async throws {
        deleted.append(name)
        inner.files[name] = nil
    }
}

@Suite struct HousekeepingTests {
    @Test func formEncodingOfHashNames() {
        #expect(DeviceClient.formEncode("GIBSON_BURST2_#1.txt") == "GIBSON_BURST2_%231.txt")
        #expect(DeviceClient.formEncode("SEYMOUR - JB.txt") == "SEYMOUR+-+JB.txt")
    }

    @Test func deleteOnlyWithVerifiedBackup() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        let base = FakeDevice(["G_PAF.txt": try fixture("G_PAF.txt"), "PAF_BRIDGE.txt": try fixture("PAF_BRIDGE.txt")])
        _ = await store.sync(from: base)
        // A file that appears after the sync has no local copy.
        base.files["SEYMOUR_-_JB.txt"] = try fixture("SEYMOUR_-_JB.txt")
        let dev = FakeDeletingDevice(base)
        let listing = try await dev.list()

        let results = await store.deleteFromDevice(listing, device: dev)
        #expect(dev.deleted.sorted() == ["G_PAF.txt", "PAF_BRIDGE.txt"])
        #expect(results.first { $0.name == "SEYMOUR_-_JB.txt" }?.ok == false)
        #expect(results.filter(\.ok).count == 2)
        // Local data untouched.
        #expect(try await store.loadCaptures().captures.count == 2)
        #expect(try await store.loadSyncLog().first?.deleted?.sorted() == ["G_PAF.txt", "PAF_BRIDGE.txt"])

        // A corrupted local copy blocks deletion too.
        _ = await store.sync(from: base)
        let caps = try await store.loadCaptures()
        let jb = try #require(caps.captures.first { $0.fileName == "SEYMOUR_-_JB.txt" })
        try Data("tampered".utf8).write(to: DataPaths(root: root).rawFile(jb.rawPath))
        let r2 = await store.deleteFromDevice(try await dev.list(), device: dev)
        #expect(r2.first?.ok == false)
        #expect(!dev.deleted.contains("SEYMOUR_-_JB.txt"))
    }

    @Test func hideArchiveRestore() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        _ = await store.sync(from: FakeDevice(["G_PAF.txt": try fixture("G_PAF.txt"), "SEYMOUR_-_JB.txt": try fixture("SEYMOUR_-_JB.txt")]))
        func lib() async throws -> Library {
            Library(captures: try await store.loadCaptures().captures, pickups: try await store.loadPickups().pickups,
                    options: Options.defaults, syncLog: [])
        }
        let id = try #require(try await lib().views.first { $0.name.contains("SEYMOUR") }?.id)
        try await store.setStatus(.hidden, for: [id])
        var l = try await lib()
        #expect(l.views.count == 1 && l.allViews.count == 2)
        #expect(l.view(id)?.pickup.effectiveStatus == .hidden)
        try await store.setStatus(.archived, for: [id])
        #expect(try await lib().view(id)?.pickup.effectiveStatus == .archived)
        try await store.setStatus(.active, for: [id])
        l = try await lib()
        #expect(l.views.count == 2)
        #expect(try await store.loadPickups().pickups.first { $0.id == id }?.status == nil)
    }

    @Test func bulkEditCanOverrideConstructionButNotMeasurements() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        _ = await store.sync(from: FakeDevice(["G_PAF.txt": try fixture("G_PAF.txt"), "SEYMOUR_-_JB.txt": try fixture("SEYMOUR_-_JB.txt")]))
        let capsBefore = try Data(contentsOf: DataPaths(root: root).captures)
        var edits: [Pickup] = []
        for p in try await store.loadPickups().pickups {
            var e = p
            e.construction["turns"] = "5000"         // device-supplied: now editable
            e.construction["fillingFactor"] = "0.62"
            e.construction["potting"] = "Wax"
            e.maker = "Test maker"
            e.captureIds = []                        // never allowed here
            edits.append(e)
        }
        try await store.updatePickups(edits)
        for p in try await store.loadPickups().pickups {
            #expect(p.construction["turns"] == "5000" && p.construction["fillingFactor"] == "0.62")
            #expect(p.construction["potting"] == "Wax" && p.maker == "Test maker")
            #expect(!p.captureIds.isEmpty)
        }
        // Measurements and the device's own construction values stay untouched on the captures.
        #expect(try Data(contentsOf: DataPaths(root: root).captures) == capsBefore)
    }

    @Test func hiddenFieldsStayInData() {
        let f = Options.resolve(Options.defaults, device: ["pickup_class": "HUMBUCKER", "polarity": "NORTH"], overrides: ["guitarModel": "x"])
        #expect(f.contains { $0.id == "polarity" && $0.hidden })
        #expect(f.contains { $0.id == "guitarModel" && $0.hidden && $0.value == "x" })
    }

    @Test func humbuckerPolarityIsSlugCoil() {
        let hb = Options.resolve(Options.defaults, device: ["pickup_class": "HUMBUCKER", "polarity": "NORTH"], overrides: [:])
        #expect(hb.first { $0.id == "polarity" }?.label == "Polarity (slug coil)")
        let sc = Options.resolve(Options.defaults, device: ["pickup_class": "P90", "polarity": "NORTH"], overrides: [:])
        #expect(sc.first { $0.id == "polarity" }?.label == "Polarity")
    }

    @Test func reportSpecsSavedBeforeQualityControlStillLoad() throws {
        let old = #"{"cover":true,"perPickup":false,"comparison":true,"loadModel":true,"glossary":false}"#
        let s = try JSONDecoder().decode(ReportSections.self, from: Data(old.utf8))
        #expect(s.toneDna && !s.qualityControl && !s.perPickup && !s.glossary)
        #expect(!s.comparisonUnloaded)
        var unloaded = ReportSections(); unloaded.comparisonUnloaded = true
        #expect(try JSONDecoder().decode(ReportSections.self, from: JSONEncoder().encode(unloaded)).comparisonUnloaded)
        var spec = ReportSpec(pickupIds: ["a", "b"])
        spec.qcReferenceId = "a"
        spec.qcTolerances = [QcTolerance(metric: .inductanceH, kind: .percent, value: 5)]
        let data = try JSONEncoder().encode(spec)
        #expect(String(decoding: data, as: UTF8.self).contains(#""metric":"inductanceH""#))
        let back = try JSONDecoder().decode(ReportSpec.self, from: data)
        #expect(back.qcReferenceId == "a" && back.qcTolerances == spec.qcTolerances)
    }

    @Test func reportNamesIncludeTime() {
        var s = ReportSpec(pickupIds: [])
        s.title = "Pickup report"
        s.createdAt = "2026-12-02T15:30:10.000Z"
        #expect(s.fileSlug.hasPrefix("2026-12-02_"))
        #expect(s.fileSlug.hasSuffix("_pickup-report"))
        #expect(s.fileSlug.count == "2026-12-02_1530_pickup-report".count)
    }
}

@Suite struct TrebleBleedTests {
    let load = LoadParams(cablePf: 470, volumeKohm: 500, toneKohm: 500, toneCapNf: 22, ampInputKohm: 1000)
    func at(_ r: RlcModel.Result, _ f: Double) -> Double { r.points.min { abs(log($0.f / f)) < abs(log($1.f / f)) }!.db }
    func sim(_ knob: Double, _ b: TrebleBleed) -> RlcModel.Result {
        RlcModel.simulate(r: 8000, l: 4.5, cPf: 120, load: load, volume: VolumeSetting(knob: knob, bleed: b))
    }

    @Test func fullVolumeMatchesOriginalModelAndIgnoresBleed() {
        let plain = RlcModel.simulate(r: 8000, l: 4.5, cPf: 120, load: load)
        for kind in TrebleBleed.Kind.allCases {
            let r = sim(10, TrebleBleed.defaults(kind))
            #expect(abs(at(r, 3000) - at(plain, 3000)) < 1e-9)
        }
    }

    @Test func volumeDownLosesTrebleAndBleedsRestoreIt() {
        let none = sim(5, .none)
        let tilt = { (r: RlcModel.Result) in at(r, 3000) - at(r, 200) }
        // Turning down the pot alone darkens the sound...
        #expect(tilt(none) < tilt(sim(10, .none)))
        // ...and every bleed type gives back treble, the plain cap most of all.
        let cap = sim(5, TrebleBleed.defaults(.capOnly))
        let series = sim(5, TrebleBleed.defaults(.seriesRC))
        let hybrid = sim(5, TrebleBleed.defaults(.seriesRCParallel))
        #expect(tilt(cap) > tilt(none))
        #expect(tilt(series) > tilt(none))
        #expect(tilt(hybrid) > tilt(none))
        #expect(tilt(cap) > tilt(series))
        // Volume down is quieter than full volume at low frequencies.
        #expect(at(none, 200) < at(sim(10, .none), 200) - 6)
    }

    @Test func cornerFrequency() {
        let k = TrebleBleed(kind: .seriesRC, capPf: 1200, seriesKohm: 130)
        #expect(abs(k.cornerHz! - 1020) < 5)
        #expect(TrebleBleed(kind: .capOnly, capPf: 1000).cornerHz == nil)
    }
}

@Suite struct PollingTests {
    @Test func quietPollsOnlyLogChanges() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        let dev = FakeDevice(["G_PAF.txt": try fixture("G_PAF.txt")])
        var quiet = SyncOptions(); quiet.quiet = true
        _ = await store.sync(from: dev, options: quiet)        // new file: logged
        _ = await store.sync(from: dev, options: quiet)        // nothing new: not logged
        dev.offline = true
        _ = await store.sync(from: dev, options: quiet)        // device off: not logged
        dev.offline = false
        dev.files["PAF_BRIDGE.txt"] = try fixture("PAF_BRIDGE.txt")
        let r = await store.sync(from: dev, options: quiet)    // new file: logged, only it downloaded
        #expect(r.downloaded == ["PAF_BRIDGE.txt"])
        #expect(try await store.loadSyncLog().count == 2)
        _ = await store.sync(from: dev)                        // manual sync always logged
        #expect(try await store.loadSyncLog().count == 3)
    }
}

@Suite struct LibraryDeleteTests {
    @Test func deletedPickupsStayGoneAfterSyncAndRebuild() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        let dev = FakeDevice(["G_PAF.txt": try fixture("G_PAF.txt"), "PAF_BRIDGE.txt": try fixture("PAF_BRIDGE.txt")])
        _ = await store.sync(from: dev)
        let before = try await store.loadPickups().pickups
        let target = try #require(before.first { $0.name.contains("G_PAF") || $0.name == "G_PAF" } ?? before.first)
        let r = try await store.deleteFromLibrary([target.id])
        #expect(r.pickups == 1 && r.captures >= 1 && r.rawTrashed == 0)
        #expect(try await store.loadPickups().pickups.count == before.count - 1)
        // Raw file kept; sync and rebuild don't resurrect it.
        _ = await store.sync(from: dev)
        _ = try await store.reimportFromRaw(rule: InGuitarRule())
        #expect(try await store.loadPickups().pickups.count == before.count - 1)
        #expect(!(try await store.loadCaptures().captures.contains { $0.pickupId == target.id }))
        // Manual import brings it back.
        let raw = try FileManager.default.contentsOfDirectory(at: DataPaths(root: root).raw, includingPropertiesForKeys: nil)
            .flatMap { try FileManager.default.contentsOfDirectory(at: $0, includingPropertiesForKeys: nil) }
        _ = try await store.importFiles(raw, rule: InGuitarRule())
        #expect(try await store.loadPickups().pickups.count == before.count)
    }
}

@Suite struct BackupTests {
    func library(_ files: [String]) async throws -> (Store, URL) {
        let root = tempRoot()
        let store = Store(paths: DataPaths(root: root))
        var dev: [String: Data] = [:]
        for f in files { dev[f] = try fixture(f) }
        _ = await store.sync(from: FakeDevice(dev))
        return (store, root)
    }

    func pickup(_ store: Store, _ name: String) async throws -> Pickup {
        try #require(try await store.loadPickups().pickups.first { $0.name == name })
    }

    @Test func exportImportMergesAndResolvesConflicts() async throws {
        let (a, rootA) = try await library(["G_PAF.txt", "PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt"])
        let (b, rootB) = try await library(["G_PAF.txt", "GIBSON_BURST2_#1.txt"])
        defer { try? FileManager.default.removeItem(at: rootA); try? FileManager.default.removeItem(at: rootB) }

        var pa = try await pickup(a, "G_PAF"); pa.maker = "Maker A"; pa.notes = "from A"
        try await a.updatePickup(pa)
        var pb = try await pickup(b, "G_PAF"); pb.maker = "Maker B"
        try await b.updatePickup(pb)

        let zip = rootA.appending(path: "out/\(Store.backupFileName())")
        let m = try await a.exportBackup(to: zip, appVersion: "test")
        #expect(m.pickups == 3 && m.captures == 3 && m.rawFiles == 3)
        #expect(FileManager.default.fileExists(atPath: zip.path))

        let backup = try Store.openBackup(zip)
        defer { Store.discard(backup) }
        let plan = try await b.planImport(backup)
        #expect(plan.newPickups.map(\.name).sorted() == ["PAF_BRIDGE", "SEYMOUR_-_JB"])
        #expect(plan.newCaptures.count == 2)
        #expect(plan.onlyInLibrary == 1)
        let conflict = try #require(plan.conflicts.first)
        #expect(plan.conflicts.count == 1 && conflict.mine.name == "G_PAF")
        #expect(conflict.changes.map(\.field) == ["Maker", "Notes"])

        let r = try await b.applyBackup(backup, choices: [conflict.id: .useBackup])
        #expect(r.pickupsAdded == 2 && r.capturesAdded == 2 && r.conflictsFromBackup == 1 && r.rawFilesCopied == 2)
        let after = try await b.loadPickups().pickups
        #expect(after.count == 4)
        #expect(after.first { $0.name == "G_PAF" }?.maker == "Maker A")
        // Every capture belongs to exactly one pickup, and raw files are in place.
        let caps = try await b.loadCaptures().captures
        #expect(caps.count == 4)
        for c in caps {
            #expect(after.filter { $0.captureIds.contains(c.id) }.map(\.id) == [c.pickupId])
            #expect(FileManager.default.fileExists(atPath: b.paths.rawFile(c.rawPath).path))
        }
        // Importing the same backup again finds nothing to do.
        #expect(try await b.planImport(backup).isEmpty)
    }

    @Test func keepMineAndDeletedPickupsStayDeletedUnlessRestored() async throws {
        let (a, rootA) = try await library(["G_PAF.txt", "PAF_BRIDGE.txt"])
        let (b, rootB) = try await library(["G_PAF.txt", "PAF_BRIDGE.txt"])
        defer { try? FileManager.default.removeItem(at: rootA); try? FileManager.default.removeItem(at: rootB) }
        var pa = try await pickup(a, "G_PAF"); pa.tags = ["a"]; try await a.updatePickup(pa)
        var pb = try await pickup(b, "G_PAF"); pb.tags = ["b"]; try await b.updatePickup(pb)
        let gone = try await pickup(b, "PAF_BRIDGE")
        try await b.deleteFromLibrary([gone.id])

        let zip = rootA.appending(path: "backup.zip")
        try await a.exportBackup(to: zip, appVersion: "test")
        let backup = try Store.openBackup(zip)
        defer { Store.discard(backup) }
        let plan = try await b.planImport(backup)
        #expect(plan.newPickups.isEmpty && plan.deletedHere.count == 1 && plan.conflicts.count == 1)

        _ = try await b.applyBackup(backup, choices: [:]) // default keeps mine, no restore
        #expect(try await pickup(b, "G_PAF").tags == ["b"])
        #expect(try await b.loadPickups().pickups.count == 1)

        let r = try await b.applyBackup(backup, choices: [:], restore: Set(plan.deletedHere.map(\.id)))
        #expect(r.capturesRestored == 1 && r.pickupsAdded == 1)
        #expect(try await b.loadPickups().pickups.count == 2)
        #expect(try await b.loadCaptures().deletedIds == nil)
    }

    @Test func rejectsZipsThatAreNotBackups() throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let src = root.appending(path: "junk")
        try FileManager.default.createDirectory(at: src, withIntermediateDirectories: true)
        try Data("hi".utf8).write(to: src.appending(path: "a.txt"))
        let zip = root.appending(path: "junk.zip")
        try Zip.run(["-c", "-k", "--keepParent", src.path, zip.path])
        #expect(throws: BackupError.self) { try Store.openBackup(zip) }
        #expect(Store.safeRelative("raw/../../etc/passwd") == nil)
        #expect(Store.safeRelative("raw/2026-12-01/A.txt") == "2026-12-01/A.txt")
    }

    @Test func responseCompleteAtContentLength() {
        func d(_ s: String) -> Data { Data(s.utf8) }
        #expect(RawHTTP.completeLength(d("HTTP/1.0 200 OK\r\nContent-Length: 5\r\n")) == nil)
        #expect(RawHTTP.completeLength(d("HTTP/1.0 200 OK\r\nContent-Length: 5\r\n\r\nab")) == 43)
        #expect(RawHTTP.completeLength(d("HTTP/1.0 200 OK\r\ncontent-length:0\r\n\r\n")) == 37)
        #expect(RawHTTP.completeLength(d("HTTP/1.0 200 OK\r\nTransfer-Encoding: chunked\r\nContent-Length: 5\r\n\r\n")) == nil)
        #expect(RawHTTP.completeLength(d("HTTP/1.0 200 OK\r\nServer: x\r\n\r\nabc")) == nil)
    }
}

/// Text in a device field that isn't a value reads as not set, never as 0.
@Suite struct DeviceTextTests {
    @Test func placeholders() {
        #expect(Options.deviceValue(" n.a. ") == nil)
        #expect(Options.deviceValue("N.A.") == nil)
        #expect(Options.deviceValue("Pending") == nil)
        #expect(Options.deviceValue("") == nil)
        #expect(Options.deviceValue("by hand", numeric: true) == nil)
        #expect(Options.deviceValue("by hand") == "by hand")
        #expect(Options.deviceValue("18 grams", numeric: true) == "18 grams")
        let r = Options.resolve(Options.defaults, device: ["fillingFactor": "by hand", "turns": "n.a.", "windingMode": "N.A."],
                                overrides: [:])
        for id in ["fillingFactor", "turns", "windingMode"] {
            let f = r.first { $0.id == id }
            #expect(f?.value == "" && f?.source == ResolvedField.Source.none && f?.deviceRaw == nil)
        }
    }

    @Test func integrityFlags() {
        #expect(TonefinderParser.isIntegrityFlag("[P1]Q FULL BW"))
        #expect(!TonefinderParser.isIntegrityFlag("Info from www.example.com"))
        #expect(!TonefinderParser.isIntegrityFlag("n.a."))
        #expect(!TonefinderParser.isIntegrityFlag("0"))
    }
}

@Suite struct SampleLibraryTests {
    /// Every bundled file parses and its bytes match the recorded checksum.
    @Test func allSamplesLoad() {
        #expect(SampleLibrary.entries.count == 54)
        #expect(SampleLibrary.items.count == SampleLibrary.entries.count)
        #expect(Set(SampleLibrary.ids).count == SampleLibrary.ids.count)
        for it in SampleLibrary.items {
            #expect(it.pickup.isSample)
            #expect(it.pickup.tags.contains(SampleLibrary.tag))
            #expect(it.capture.pickupId == it.pickup.id)
            #expect(!it.capture.inGuitar)
        }
    }

    /// The reference files spell an unlisted type three ways ("single", "Single", "SINGLE"): the library shows one,
    /// and keeps the analyser's own text as the device value.
    @Test func unlistedValuesShareOneSpelling() {
        let items = SampleLibrary.items
        let lib = Library(captures: items.map(\.capture), pickups: items.map(\.pickup), options: Options.defaults, syncLog: [])
        let types = lib.values(for: "pickupType")
        #expect(types.contains("Single"))
        #expect(!types.contains("single") && !types.contains("SINGLE"))
        let raws = Set(lib.views.compactMap { v in v.fields.first { $0.id == "pickupType" && $0.value == "Single" }?.deviceRaw })
        #expect(raws == ["single", "Single", "SINGLE"])
    }

    /// A fresh data folder shows the samples, and nothing about them is written to it.
    @Test func mergedNotWritten() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = DataPaths(root: root)
        let store = Store(paths: paths)
        let (caps, picks) = try await store.loadWithSamples()
        #expect(picks.pickups.count == 54 && caps.captures.count == 54)
        #expect(!FileManager.default.fileExists(atPath: paths.pickups.path))
        #expect(!FileManager.default.fileExists(atPath: paths.samples.path))
    }

    /// Archiving a sample goes to samples.json only; it isn't counted as the user's archived pickup.
    @Test func archiveRoundTrip() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = DataPaths(root: root)
        let store = Store(paths: paths)
        let id = try #require(SampleLibrary.ids.first)
        try await store.setStatus(.archived, for: [id])
        #expect(try await store.loadSampleState().archived == [id])
        #expect(!FileManager.default.fileExists(atPath: paths.pickups.path))
        var (caps, picks) = try await store.loadWithSamples()
        #expect(picks.pickups.first { $0.id == id }?.effectiveStatus == .archived)
        let lib = Library(captures: caps.captures, pickups: picks.pickups, options: Options.defaults, syncLog: [])
        #expect(lib.views.count == 53)
        #expect(lib.hiddenOrArchivedCount == 0)
        #expect(!lib.hasOwnPickups)
        // Hiding a sample archives it; restoring clears the state.
        try await store.setStatus(.hidden, for: [SampleLibrary.ids[1]])
        #expect(try await store.loadSampleState().archived.count == 2)
        try await store.setStatus(.active, for: Array(SampleLibrary.ids.prefix(2)))
        #expect(try await store.loadSampleState().archived.isEmpty)
        (caps, picks) = try await store.loadWithSamples()
        #expect(Library(captures: caps.captures, pickups: picks.pickups, options: Options.defaults, syncLog: []).views.count == 54)
    }

    /// A user capture with the same file contents replaces the sample.
    @Test func userCopyWins() throws {
        let s = try #require(SampleLibrary.items.first)
        var cap = s.capture
        cap.pickupId = "my-pickup"
        let m = SampleLibrary.merged(captures: [cap], pickups: [], state: SampleState())
        #expect(m.pickups.count == 53)
        #expect(!m.pickups.contains { $0.id == s.pickup.id })
    }

    /// "Hide sample data" leaves every sample out and keeps the archived list.
    @Test func hiddenRoundTrip() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        try await store.setStatus(.archived, for: [SampleLibrary.ids[0]])
        try await store.setSamplesHidden(true)
        var st = try await store.loadSampleState()
        #expect(st.hidden && st.archived == [SampleLibrary.ids[0]])
        #expect(try await store.loadWithSamples().pickups.pickups.isEmpty)
        // Archiving while hidden keeps the flag.
        try await store.setStatus(.archived, for: [SampleLibrary.ids[1]])
        st = try await store.loadSampleState()
        #expect(st.hidden && st.archived.count == 2)
        try await store.setSamplesHidden(false)
        let picks = try await store.loadWithSamples().pickups.pickups
        #expect(picks.count == 54)
        #expect(picks.filter { $0.effectiveStatus == .archived }.count == 2)
        // An older samples.json without "hidden" still reads.
        let old = try JSONDecoder().decode(SampleState.self, from: Data(#"{"archived":["x"]}"#.utf8))
        #expect(old.archived == ["x"] && !old.hidden)
    }

    /// Corrections to the supplied files (shared/sample-library/README.md).
    @Test func corrections() throws {
        let bb = try #require(SampleLibrary.items.first { $0.capture.fileName.hasPrefix("36_BURSTBUCKER_BRIDGE") })
        #expect(bb.capture.metrics.inductanceH == 5.097)
        let fr = try #require(SampleLibrary.items.first { $0.capture.fileName.hasPrefix("59_P90_LINDYFRALIN_BRIDGE") })
        #expect(fr.capture.metrics.loadedResonantHz == 2150)
        // Files with no measurements (Burns Trisonic, Charlie Christian) are left out: every sample has a curve and a peak.
        #expect(SampleLibrary.items.allSatisfy { item in
            item.capture.metrics.loadedResonantHz != nil && item.capture.data.loaded.contains { ($0 ?? 0) != 0 }
        })
        // The source notes in the integrity column aren't analyser checks.
        #expect(SampleLibrary.items.allSatisfy { $0.capture.integrity.allSatisfy(TonefinderParser.isIntegrityFlag) })
    }

    /// Delete never removes a sample.
    @Test func deleteIgnoresSamples() async throws {
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = Store(paths: DataPaths(root: root))
        _ = try? await store.deleteFromLibrary(Array(SampleLibrary.ids.prefix(3)), trashRaw: false)
        #expect(try await store.loadWithSamples().pickups.pickups.count == 54)
    }
}

/// Raw copies keep the Tonefinder's file name, in a folder for the day they were measured (UAT feedback: no hash suffix).
@Suite struct RawFileNameTests {
    @Test func rawCopiesKeepTheDeviceName() throws {
        var caps = CapturesDb(), picks = PickupsDb()
        let paths = DataPaths(root: tempRoot())
        defer { try? FileManager.default.removeItem(at: paths.root) }
        let a = try fixture("G_PAF.txt")
        let cap = try #require(try Sync.importBytes(a, fileName: "G_PAF.txt", deviceSize: 1, caps: &caps, picks: &picks,
                                                    paths: paths, rule: InGuitarRule()))
        let day = cap.rawPath.split(separator: "/")[1]
        #expect(cap.rawPath == "raw/\(day)/G_PAF.txt")

        // A changed file with the same name, measured the same day, goes in versions/2/; the first is untouched.
        let b = try fixture("PAF_BRIDGE.txt")
        let path2 = try Sync.saveRaw(b, hash: Sync.sha256(b), stem: "G_PAF", day: String(day), paths: paths)
        #expect(path2 == "raw/\(day)/versions/2/G_PAF.txt")
        #expect(try Data(contentsOf: paths.rawFile(cap.rawPath)) == a)
        // The same bytes again reuse their copy.
        #expect(try Sync.saveRaw(b, hash: Sync.sha256(b), stem: "G_PAF", day: String(day), paths: paths) == path2)
    }

    /// A library from before 0.4.0: its raw files are renamed, the library follows, and it still reads.
    @Test func olderRawNamesAreTidied() async throws {
        let paths = DataPaths(root: tempRoot())
        defer { try? FileManager.default.removeItem(at: paths.root) }
        var caps = CapturesDb(), picks = PickupsDb()
        let fm = FileManager.default
        // Two versions of G_PAF measured the same day and an unreferenced old copy, all under the old names.
        let a = try fixture("G_PAF.txt"), b = try fixture("PAF_BRIDGE.txt")
        let dir = paths.raw.appending(path: "2026-12-01")
        try fm.createDirectory(at: dir, withIntermediateDirectories: true)
        var rels: [String] = []
        for (i, bytes) in [a, b].enumerated() {
            let name = "G_PAF__\(Sync.sha256(bytes).prefix(8)).txt"
            try bytes.write(to: dir.appending(path: name))
            try fm.setAttributes([.modificationDate: Date(timeIntervalSince1970: Double(1000 + i))], ofItemAtPath: dir.appending(path: name).path)
            rels.append("raw/2026-12-01/\(name)")
            try Sync.importBytes(bytes, fileName: "G_PAF.txt", deviceSize: 1, caps: &caps, picks: &picks, paths: paths,
                                 rule: InGuitarRule(), existingRawPath: rels[i])
        }
        try Data("orphan".utf8).write(to: dir.appending(path: "OLD__0123abcd.txt"))
        let store = Store(paths: paths)
        try await store.saveCaptures(caps)
        try await store.savePickups(picks)

        #expect(try await store.tidyRawNames() == 3)
        let after = try await store.loadCaptures().captures.sorted { $0.version < $1.version }
        #expect(after.map(\.rawPath) == ["raw/2026-12-01/G_PAF.txt", "raw/2026-12-01/versions/2/G_PAF.txt"])
        #expect(try Data(contentsOf: paths.rawFile(after[0].rawPath)) == a)
        #expect(try Data(contentsOf: paths.rawFile(after[1].rawPath)) == b)
        #expect(fm.fileExists(atPath: dir.appending(path: "OLD.txt").path))
        #expect(try fm.contentsOfDirectory(atPath: dir.path).sorted() == ["G_PAF.txt", "OLD.txt", "versions"])
        #expect(try await store.tidyRawNames() == 0)
        // Rebuilding from raw keeps the device file names.
        _ = try await store.reimportFromRaw(rule: InGuitarRule())
        #expect(try await store.loadCaptures().captures.allSatisfy { $0.fileName == "G_PAF.txt" })
    }

    /// A library with 2.0.0's "NAME (2).txt": it stays, the next repeat is version 3, and identical bytes reuse it.
    @Test func bothStylesOfRepeatShareOneNumbering() throws {
        let paths = DataPaths(root: tempRoot())
        defer { try? FileManager.default.removeItem(at: paths.root) }
        let base = try fixture("G_PAF.txt")
        func bytes(_ n: Int) -> Data { base + Data(repeating: 10, count: n) }
        func save(_ n: Int) throws -> String {
            try Sync.saveRaw(bytes(n), hash: Sync.sha256(bytes(n)), stem: "G_PAF", day: "2026-12-27", paths: paths)
        }
        #expect(try save(1) == "raw/2026-12-27/G_PAF.txt")
        try bytes(2).write(to: paths.rawFile("raw/2026-12-27/G_PAF (2).txt"))
        #expect(try save(3) == "raw/2026-12-27/versions/3/G_PAF.txt")
        #expect(try save(2) == "raw/2026-12-27/G_PAF (2).txt")
        #expect(try save(3) == "raw/2026-12-27/versions/3/G_PAF.txt")
    }

    /// Rebuilding numbers repeats in the order they were saved, past 9 and for names after "versions" in the alphabet.
    @Test(arguments: ["AAA", "xyz"], ["old", "new", "mixed"])
    func rebuildKeepsRepeatsInOrder(stem: String, style: String) async throws {
        let paths = DataPaths(root: tempRoot())
        defer { try? FileManager.default.removeItem(at: paths.root) }
        let base = try fixture("PAF_BRIDGE.txt")
        var want: [String] = []
        for n in 1...11 {
            let old = style == "old" || (style == "mixed" && n < 6)
            let rel = n == 1 ? "raw/2026-12-27/\(stem).txt"
                : old ? "raw/2026-12-27/\(stem) (\(n)).txt" : "raw/2026-12-27/versions/\(n)/\(stem).txt"
            let url = paths.rawFile(rel)
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try (base + Data(repeating: 10, count: n)).write(to: url)
            want.append(rel)
        }
        let store = Store(paths: paths)
        let r = try await store.reimportFromRaw(rule: InGuitarRule())
        #expect(r.captures == 11 && r.errors == 0)
        #expect(try await store.loadPickups().pickups.count == 1)
        #expect(try await store.loadCaptures().captures.sorted { $0.version < $1.version }.map(\.rawPath) == want)
    }

    /// A device file whose own name looks like a pre-0.4.0 raw copy keeps it.
    @Test func tidyLeavesRealNamesAlone() async throws {
        let paths = DataPaths(root: tempRoot())
        defer { try? FileManager.default.removeItem(at: paths.root) }
        var caps = CapturesDb(), picks = PickupsDb()
        let cap = try #require(try Sync.importBytes(try fixture("G_PAF.txt"), fileName: "X__1a2b3c4d.txt", deviceSize: 1, caps: &caps,
                                                    picks: &picks, paths: paths, rule: InGuitarRule()))
        let store = Store(paths: paths)
        try await store.saveCaptures(caps)
        try await store.savePickups(picks)
        #expect(try await store.tidyRawNames() == 0)
        #expect(FileManager.default.fileExists(atPath: paths.rawFile(cap.rawPath).path))
    }

    /// The first sync after importing a file by hand has nothing to add, so it takes no library backup.
    @Test func syncAfterManualImportTakesNoBackup() async throws {
        struct Device: DeviceSource {
            var bytes: Data
            func list() async throws -> [DeviceFile] { [DeviceFile(name: "AAA.txt", size: bytes.count)] }
            func download(_ name: String) async throws -> Data { bytes }
        }
        let paths = DataPaths(root: tempRoot())
        defer { try? FileManager.default.removeItem(at: paths.root) }
        let bytes = try fixture("PAF_BRIDGE.txt")
        let file = paths.root.appending(path: "AAA.txt")
        try FileManager.default.createDirectory(at: paths.root, withIntermediateDirectories: true)
        try bytes.write(to: file)
        let store = Store(paths: paths)
        #expect(try await store.importFiles([file], rule: InGuitarRule()).added == 1)
        let before = await store.listBackups()
        let r = await store.sync(from: Device(bytes: bytes))
        #expect(r.ok && r.newCaptures.isEmpty && r.unchanged == 1)
        #expect(await store.listBackups() == before)
        #expect(try await store.loadCaptures().index["AAA.txt"]?.size == bytes.count)
    }

    @Test func deviceNameFromRawName() {
        #expect(Sync.deviceFileName(fromRaw: "G_PAF.txt") == "G_PAF.txt")
        #expect(Sync.deviceFileName(fromRaw: "G_PAF (2).txt") == "G_PAF.txt")
        #expect(Sync.deviceFileName(fromRaw: "GIBSON_BURST2_#1__a2f869ca.txt") == "GIBSON_BURST2_#1.txt")
    }
}

/// UAT feedback: estimated Tone DNA changed when the samples were shown or hidden.
@Suite struct EstimateStabilityTests {
    func own() throws -> (captures: [Capture], pickups: [Pickup]) {
        var caps = CapturesDb(), picks = PickupsDb()
        let paths = DataPaths(root: tempRoot())
        defer { try? FileManager.default.removeItem(at: paths.root) }
        for f in ["G_PAF.txt", "PAF_BRIDGE.txt", "GIBSON_BURST2_#1.txt", "SEYMOUR_-_JB.txt"] {
            try Sync.importBytes(try fixture(f), fileName: f, deviceSize: 1, caps: &caps, picks: &picks, paths: paths, rule: InGuitarRule())
        }
        // No analyser ratings, so every pickup is estimated with the fixed formula.
        return (caps.captures.map { var c = $0; c.deviceDna = nil; return c }, picks.pickups)
    }

    @Test func estimatesDontDependOnTheSamples() throws {
        let (caps, picks) = try own()
        let shown = SampleLibrary.merged(captures: caps, pickups: picks, state: SampleState())
        let archived = SampleLibrary.merged(captures: caps, pickups: picks, state: SampleState(archived: SampleLibrary.ids))
        let hidden = SampleLibrary.merged(captures: caps, pickups: picks, state: SampleState(hidden: true))
        let libs = [shown, archived, hidden].map { Library(captures: $0.captures, pickups: $0.pickups, options: Options.defaults, syncLog: []) }
        // ...nor on the rest of the library: one pickup alone gets the same estimate.
        let alone = Library(captures: [caps[0]], pickups: picks, options: Options.defaults, syncLog: [])
        for c in caps {
            let want = libs[0].dna[c.id]?.dna
            #expect(want != nil)
            for l in libs.dropFirst() { #expect(l.dna[c.id]?.dna == want) }
            if c.id == caps[0].id { #expect(alone.dna[c.id]?.dna == want) }
        }
    }
}
