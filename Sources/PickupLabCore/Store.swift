import CryptoKit
import Foundation

/// Protocol for anything that can list and fetch captures (the real device, or a test double).
public protocol DeviceSource: Sendable {
    func list() async throws -> [DeviceFile]
    func download(_ name: String) async throws -> Data
}

extension DeviceClient: DeviceSource {}

/// A device that can also delete files (the real Tonefinder, or a test double).
public protocol DeletingDeviceSource: DeviceSource {
    func deleteFile(_ name: String) async throws
}

extension DeviceClient: DeletingDeviceSource {}

public struct SyncOptions: Sendable {
    /// Background polls set this so checks that find nothing new (or a device that's switched off)
    /// don't fill the sync log.
    public var quiet = false
    /// Download every file and compare checksums, instead of only files whose size changed.
    public var fullCheck = false
    /// Hold changed copies of existing captures for the user to accept (true) or import them straight away (false).
    public var askBeforeUpdating = true
    public var delayBetweenDownloadsMs: Int = 0
    public var inGuitar = InGuitarRule()
    /// Called after each file is checked, with (files checked, files to check, new captures so far).
    public var progress: (@Sendable (SyncProgress) -> Void)?
    public init(delayBetweenDownloadsMs: Int = 0, inGuitar: InGuitarRule = InGuitarRule()) {
        self.delayBetweenDownloadsMs = delayBetweenDownloadsMs
        self.inGuitar = inGuitar
    }
}

/// How far a sync has got, for the sidebar.
public struct SyncProgress: Sendable, Equatable {
    public var checked: Int
    public var total: Int
    public var new: Int
    public init(checked: Int, total: Int, new: Int) { self.checked = checked; self.total = total; self.new = new }
}

/// All file-backed data. One actor so syncs and edits never interleave writes.
/// JSON formats match the original Pickup Lab web app exactly, so either can open the same folder.
public actor Store {
    public nonisolated let paths: DataPaths
    public var backupsToKeep: Int
    /// The raw folder has been checked for names from before 0.4.0 since this store was opened.
    var rawNamesTidied = false

    public init(paths: DataPaths, backupsToKeep: Int = 20) {
        self.paths = paths
        self.backupsToKeep = backupsToKeep
    }

    public func setBackupsToKeep(_ n: Int) { backupsToKeep = max(1, n) }

    // MARK: Load / save

    public func loadCaptures() throws -> CapturesDb { try JSONFile.read(CapturesDb.self, from: paths.captures) ?? CapturesDb() }
    public func saveCaptures(_ db: CapturesDb) throws { try JSONFile.write(db, to: paths.captures) }

    public func loadPickups() throws -> PickupsDb { try JSONFile.read(PickupsDb.self, from: paths.pickups) ?? PickupsDb() }
    public func savePickups(_ db: PickupsDb) throws { try JSONFile.write(db, to: paths.pickups) }

    public func loadOptions() throws -> OptionsConfig {
        if let o = try JSONFile.read(OptionsConfig.self, from: paths.options) { return o }
        try JSONFile.write(Options.defaults, to: paths.options)
        return Options.defaults
    }
    public func saveOptions(_ o: OptionsConfig) throws {
        try snapshot(reason: "before options edit")
        try JSONFile.write(o, to: paths.options)
    }

    public func loadSyncLog() throws -> [SyncLogEntry] { try JSONFile.read([SyncLogEntry].self, from: paths.syncLog) ?? [] }
    func appendSyncLog(_ e: SyncLogEntry) throws {
        var log = try loadSyncLog()
        log.insert(e, at: 0)
        try JSONFile.write(Array(log.prefix(200)), to: paths.syncLog)
    }

    // MARK: Pickup edits

    public func loadSampleState() throws -> SampleState { try JSONFile.read(SampleState.self, from: paths.samples) ?? SampleState() }

    /// The library as the app shows it: the data folder plus the built-in samples (never written back).
    public func loadWithSamples() throws -> (captures: CapturesDb, pickups: PickupsDb) {
        var caps = try loadCaptures()
        var picks = try loadPickups()
        let m = SampleLibrary.merged(captures: caps.captures, pickups: picks.pickups, state: try loadSampleState())
        caps.captures = m.captures
        picks.pickups = m.pickups
        return (caps, picks)
    }

    /// "Hide sample data": leaves every built-in sample out of the library (archived ones stay archived).
    public func setSamplesHidden(_ hidden: Bool) throws {
        var st = try loadSampleState()
        guard st.hidden != hidden else { return }
        st.hidden = hidden
        try JSONFile.write(st, to: paths.samples)
    }

    /// Hide, archive or restore pickups. Captures and raw files are untouched.
    /// Built-in samples can only be archived or restored: hiding one archives it.
    public func setStatus(_ status: PickupStatus, for ids: [String]) throws {
        let sampleIds = ids.filter(SampleLibrary.isSample)
        if !sampleIds.isEmpty {
            var st = try loadSampleState()
            var set = Set(st.archived)
            if status == .active { set.subtract(sampleIds) } else { set.formUnion(sampleIds) }
            let next = SampleState(archived: set.sorted(), hidden: st.hidden)
            if next != st { st = next; try JSONFile.write(st, to: paths.samples) }
        }
        var db = try loadPickups()
        let set = Set(ids.filter { !SampleLibrary.isSample($0) })
        guard db.pickups.contains(where: { set.contains($0.id) }) else { return }
        try snapshot(reason: "before marking \(ids.count) pickup(s) \(status.rawValue)")
        let now = ISO.now()
        for i in db.pickups.indices where set.contains(db.pickups[i].id) {
            db.pickups[i].status = status == .active ? nil : status
            db.pickups[i].updatedAt = now
        }
        try savePickups(db)
    }

    /// Permanently removes pickups and their captures from the library. A backup snapshot is taken first,
    /// so Settings > Maintenance > Restore can undo it. Raw files are kept unless `trashRaw` is set, in which
    /// case they are moved to the macOS Trash (still recoverable). Deleted captures are remembered so a later
    /// sync or rebuild doesn't bring them back. Nothing on the device is touched.
    /// `batches` are batch folders to move to the Trash as well, with their results; the snapshot has a copy of them.
    @discardableResult
    public func deleteFromLibrary(_ ids: [String], trashRaw: Bool = false, batches: [String] = []) throws -> (pickups: Int, captures: Int, rawTrashed: Int) {
        var picks = try loadPickups()
        var caps = try loadCaptures()
        let set = Set(ids)
        let gone = picks.pickups.filter { set.contains($0.id) }
        let known = loadBatches().batches
        let folders = batches.filter { known[$0] != nil }
        guard !gone.isEmpty || !folders.isEmpty else { return (0, 0, 0) }
        try snapshot(reason: "before deleting \(gone.count) pickup(s)" + (folders.isEmpty ? "" : " and \(folders.count) batch(es)") + " from the library")
        // First, so that if one can't be moved the pickups are still there.
        for f in folders { try FileManager.default.trashItem(at: paths.batches.appending(path: f), resultingItemURL: nil) }
        let capIds = Set(gone.flatMap(\.captureIds)).union(caps.captures.filter { set.contains($0.pickupId) }.map(\.id))
        var trashed = 0
        if trashRaw {
            for c in caps.captures where capIds.contains(c.id) {
                let u = paths.rawFile(c.rawPath)
                // Another capture can share a raw file only if it has the same hash, i.e. the same id, so this is safe.
                if FileManager.default.fileExists(atPath: u.path), (try? FileManager.default.trashItem(at: u, resultingItemURL: nil)) != nil {
                    trashed += 1
                }
            }
        }
        caps.captures.removeAll { capIds.contains($0.id) }
        caps.deletedIds = Array(Set(caps.deletedIds ?? []).union(capIds)).sorted()
        picks.pickups.removeAll { set.contains($0.id) }
        try saveCaptures(caps)
        try savePickups(picks)
        return (gone.count, capIds.count, trashed)
    }

    /// True when the device file `name` of `size` bytes has a byte-identical copy in the raw folder.
    public func hasVerifiedBackup(_ name: String, size: Int) -> Bool {
        guard let db = try? loadCaptures() else { return false }
        return hasVerifiedBackup(name, size: size, in: db)
    }

    func hasVerifiedBackup(_ name: String, size: Int, in db: CapturesDb) -> Bool {
        guard let entry = db.index[name], entry.size == size,
              let cap = db.captures.first(where: { $0.id == entry.captureId }) else { return false }
        let url = paths.rawFile(cap.rawPath)
        guard let data = try? Data(contentsOf: url), data.count == size else { return false }
        return Sync.sha256(data) == cap.sha256
    }

    /// Deletes files from the device, one at a time, but only those with a verified local backup.
    /// Re-lists the device afterwards to confirm each file is gone. Local records are not changed.
    public func deleteFromDevice(_ files: [DeviceFile], device: any DeletingDeviceSource) async -> [DeviceDeleteResult] {
        var out: [DeviceDeleteResult] = []
        for f in files {
            guard hasVerifiedBackup(f.name, size: f.size) else {
                out.append(.init(name: f.name, ok: false, message: "Skipped: no verified local backup. Sync first."))
                continue
            }
            do {
                try await device.deleteFile(f.name)
                out.append(.init(name: f.name, ok: true, message: "Deleted"))
            } catch {
                out.append(.init(name: f.name, ok: false, message: error.localizedDescription))
            }
            try? await Task.sleep(for: .milliseconds(400)) // the ESP32 handles one connection at a time
        }
        if let still = try? await device.list() {
            let names = Set(still.map(\.name))
            for i in out.indices where out[i].ok && names.contains(out[i].name) {
                out[i].ok = false
                out[i].message = "The device still lists this file"
            }
        }
        let ok = out.filter(\.ok).map(\.name)
        let failed = out.filter { !$0.ok }.map { "\($0.name): \($0.message)" }
        try? appendSyncLog(SyncLogEntry(at: ISO.now(), ok: failed.isEmpty,
                                        message: "Deleted \(ok.count) file\(ok.count == 1 ? "" : "s") from device" + (failed.isEmpty ? "" : ", \(failed.count) failed"),
                                        listed: 0, downloaded: [], newCaptures: [], unchanged: 0,
                                        errors: failed, offline: nil, deleted: ok))
        return out
    }

    public func updatePickup(_ p: Pickup) throws {
        try updatePickups([p])
    }

    /// Save edited pickup records. Measurements live on the captures, which are never touched here,
    /// and the capture list can't change. Construction fields are all editable: the analyser only
    /// records what was typed into it, so a value set here overrides it (the device value is kept).
    public func updatePickups(_ edits: [Pickup]) throws {
        guard !edits.isEmpty else { return }
        var db = try loadPickups()
        var changed = false
        let now = ISO.now()
        for e in edits {
            guard let i = db.pickups.firstIndex(where: { $0.id == e.id }) else { continue }
            let old = db.pickups[i]
            var n = e
            n.captureIds = old.captureIds
            n.createdAt = old.createdAt
            n.updatedAt = old.updatedAt
            guard n != old else { continue }
            if !changed { try snapshot(reason: edits.count == 1 ? "before editing \(e.id)" : "before bulk edit of \(edits.count) pickups") }
            changed = true
            n.updatedAt = now
            db.pickups[i] = n
        }
        if changed { try savePickups(db) }
    }

    /// Move all captures of `sourceId` into `targetId` and delete the source pickup record (captures are kept).
    public func mergePickups(into targetId: String, from sourceId: String) throws {
        guard targetId != sourceId else { return }
        var picks = try loadPickups()
        var caps = try loadCaptures()
        guard let ti = picks.pickups.firstIndex(where: { $0.id == targetId }),
              let si = picks.pickups.firstIndex(where: { $0.id == sourceId }) else { return }
        try snapshot(reason: "before merging \(sourceId) into \(targetId)")
        let moved = picks.pickups[si].captureIds
        picks.pickups[ti].captureIds.append(contentsOf: moved.filter { !picks.pickups[ti].captureIds.contains($0) })
        for (k, v) in picks.pickups[si].construction where picks.pickups[ti].construction[k] == nil {
            picks.pickups[ti].construction[k] = v
        }
        picks.pickups[ti].updatedAt = ISO.now()
        for i in caps.captures.indices where moved.contains(caps.captures[i].id) { caps.captures[i].pickupId = targetId }
        picks.pickups.remove(at: si)
        try saveCaptures(caps)
        try savePickups(picks)
    }

    /// Make a pickup match the analyser again: download its files, add any copy that differs from the library as the
    /// newest version, and clear the construction values edited in the app so the analyser's show. Earlier versions,
    /// raw files and the pickup's own details (name, maker, notes, tags…) are kept. All or nothing: if the device can't
    /// be reached or a file can't be downloaded, nothing changes. Never modifies the device.
    public func resyncPickup(_ pickupId: String, from device: any DeviceSource, rule: InGuitarRule) async -> ResyncResult {
        var r = ResyncResult()
        let at = ISO.now()
        guard let before = try? loadPickups().pickups.first(where: { $0.id == pickupId }),
              let caps0 = try? loadCaptures() else { r.error = "This pickup is no longer in the library."; return r }
        let files = Array(Set(caps0.captures.filter { $0.pickupId == pickupId }.map(\.fileName))).sorted()
        let listing: [DeviceFile]
        do { listing = try await device.list() } catch { r.error = Self.offlineMessage(error); return r }
        var fetched: [(file: DeviceFile, bytes: Data)] = []
        for name in files {
            guard let f = listing.first(where: { $0.name == name }) else { r.notOnDevice.append(name); continue }
            do { fetched.append((f, try await device.download(name))) } catch {
                r.error = "Couldn't download \(name): \(error.localizedDescription). Nothing was changed."
                return r
            }
        }
        guard !fetched.isEmpty else {
            r.error = "The analyser doesn't have \(files.joined(separator: ", ")) any more. Nothing was changed."
            return r
        }

        // No await from here to the saves (see sync).
        do {
            var caps = try loadCaptures()
            var picks = try loadPickups()
            var updates = loadUpdates()
            guard let pi = picks.pickups.firstIndex(where: { $0.id == pickupId }) else {
                r.error = "This pickup is no longer in the library."; return r
            }
            try snapshot(reason: "before re-syncing \(before.name) from the device")
            for (f, bytes) in fetched {
                let id = Sync.captureId(bytes)
                caps.deletedIds?.removeAll { $0 == id } // asked for explicitly, so a deleted copy comes back
                if let have = caps.captures.first(where: { $0.id == id }) {
                    if have.pickupId == pickupId { r.unchanged.append(f.name) }
                    else { r.elsewhere[f.name] = have.pickupId }
                } else if var cap = try Sync.importBytes(bytes, fileName: f.name, deviceSize: f.size, caps: &caps,
                                                         picks: &picks, paths: paths, rule: rule) {
                    // importBytes files it with the newest earlier version, which may be in another pickup.
                    if cap.pickupId != pickupId, let oi = picks.pickups.firstIndex(where: { $0.id == cap.pickupId }) {
                        picks.pickups[oi].captureIds.removeAll { $0 == cap.id }
                        cap.pickupId = pickupId
                        if let ci = caps.captures.firstIndex(where: { $0.id == cap.id }) { caps.captures[ci].pickupId = pickupId }
                        picks.pickups[pi].captureIds.append(cap.id)
                    }
                    r.added.append(cap.id)
                }
                caps.index[f.name] = IndexEntry(size: f.size, captureId: id)
                r.replacedUpdates += updates.pending.filter { $0.fileName == f.name }.map(\.stagedFile)
                updates.pending.removeAll { $0.fileName == f.name }
            }
            r.clearedFields = picks.pickups[pi].construction.filter { !$0.value.isEmpty }.keys.sorted()
            picks.pickups[pi].construction = [:]
            picks.pickups[pi].updatedAt = ISO.now()
            try saveCaptures(caps)
            try savePickups(picks)
            try saveUpdates(updates)
            for s in r.replacedUpdates { try? FileManager.default.removeItem(at: paths.incoming.appending(path: s)) }
            r.ok = true
            try? appendSyncLog(SyncLogEntry(at: at, ok: true, message: "Re-synced \(before.name) from the device: " + r.summary,
                                            listed: listing.count, downloaded: fetched.map(\.file.name),
                                            newCaptures: r.added, unchanged: r.unchanged.count, errors: [], offline: nil))
        } catch {
            r.error = error.localizedDescription
        }
        return r
    }

    /// Split one capture out into its own new pickup.
    public func splitCapture(_ captureId: String) throws -> String? {
        var picks = try loadPickups()
        var caps = try loadCaptures()
        guard let ci = caps.captures.firstIndex(where: { $0.id == captureId }),
              let pi = picks.pickups.firstIndex(where: { $0.id == caps.captures[ci].pickupId }),
              picks.pickups[pi].captureIds.count > 1 else { return nil }
        try snapshot(reason: "before splitting \(captureId)")
        picks.pickups[pi].captureIds.removeAll { $0 == captureId }
        var np = Sync.newPickup(name: caps.captures[ci].name, existing: picks.pickups)
        np.captureIds = [captureId]
        picks.pickups.append(np)
        caps.captures[ci].pickupId = np.id
        try saveCaptures(caps)
        try savePickups(picks)
        return np.id
    }

    // MARK: Reports

    public func saveReportSpec(_ s: ReportSpec) throws {
        try JSONFile.write(s, to: paths.specs.appending(path: "\(s.id).json"))
    }

    public func loadReportSpecs() -> [ReportSpec] {
        let fm = FileManager.default
        let files = (try? fm.contentsOfDirectory(at: paths.specs, includingPropertiesForKeys: nil)) ?? []
        return files.filter { $0.pathExtension == "json" }
            .compactMap { try? JSONFile.read(ReportSpec.self, from: $0) }
            .sorted { $0.createdAt > $1.createdAt }
    }

    // MARK: Backups

    /// Copy db/ + config/ + batches/ into backups/db-<timestamp>/ and keep the newest N. Raw captures are never deleted.
    @discardableResult
    public func snapshot(reason: String) throws -> URL? {
        let fm = FileManager.default
        let hasDb = fm.fileExists(atPath: paths.db.path)
        let hasCfg = fm.fileExists(atPath: paths.config.path)
        guard hasDb || hasCfg else { return nil }
        let stamp = ISO.now().replacingOccurrences(of: ":", with: "-").replacingOccurrences(of: ".", with: "-")
        var dir = paths.backups.appending(path: "db-\(stamp)")
        var n = 2
        while fm.fileExists(atPath: dir.path) { dir = paths.backups.appending(path: "db-\(stamp)-\(n)"); n += 1 }
        try fm.createDirectory(at: dir, withIntermediateDirectories: true)
        if hasDb { try fm.copyItem(at: paths.db, to: dir.appending(path: "db")) }
        if hasCfg { try fm.copyItem(at: paths.config, to: dir.appending(path: "config")) }
        // Always there, even empty, so a restore can tell "no batches yet" from a snapshot made before 3.1.0.
        let batches = dir.appending(path: "batches")
        if fm.fileExists(atPath: paths.batches.path) { try fm.copyItem(at: paths.batches, to: batches) }
        else { try fm.createDirectory(at: batches, withIntermediateDirectories: true) }
        try Data("\(reason)\n\(ISO.now())\n".utf8).write(to: dir.appending(path: "REASON.txt"))
        let all = listBackups().reversed() as [String] // oldest first
        for old in all.prefix(max(0, all.count - backupsToKeep)) {
            try? fm.removeItem(at: paths.backups.appending(path: old))
        }
        return dir
    }

    /// Newest first.
    public func listBackups() -> [String] {
        let names = (try? FileManager.default.contentsOfDirectory(atPath: paths.backups.path)) ?? []
        return names.filter { $0.hasPrefix("db-") }.sorted().reversed()
    }

    public func backupReason(_ name: String) -> String {
        (try? String(contentsOf: paths.backups.appending(path: "\(name)/REASON.txt"), encoding: .utf8))?
            .split(separator: "\n").first.map(String.init) ?? ""
    }

    /// Restore db/, config/ and batches/ from a snapshot (the current state is snapshotted first).
    public func restoreBackup(_ name: String) throws {
        let fm = FileManager.default
        let src = paths.backups.appending(path: name)
        guard fm.fileExists(atPath: src.path) else { return }
        try snapshot(reason: "before restoring \(name)")
        for sub in ["db", "config", "batches"] {
            let from = src.appending(path: sub)
            guard fm.fileExists(atPath: from.path) else { continue }
            let to = paths.root.appending(path: sub)
            if fm.fileExists(atPath: to.path) { try fm.removeItem(at: to) }
            try fm.copyItem(at: from, to: to)
        }
    }

    // MARK: Sync

    /// Pull only new or changed captures from the device. Never modifies the device.
    static func offlineMessage(_ error: Error) -> String {
        if case DeviceError.connection(let m) = error { return "Device not reachable. \(m)" }
        return "Device not reachable: \(error.localizedDescription)"
    }

    public func sync(from device: any DeviceSource, options: SyncOptions = SyncOptions()) async -> SyncLogEntry {
        let at = ISO.now()
        let listing: [DeviceFile]
        do {
            listing = try await device.list()
        } catch {
            if Task.isCancelled {
                let r = SyncLogEntry(at: at, ok: true, message: "Sync cancelled", listed: 0, downloaded: [], newCaptures: [],
                                     unchanged: 0, errors: [], offline: nil)
                if !options.quiet { try? appendSyncLog(r) }
                return r
            }
            let r = SyncLogEntry(at: at, ok: false, message: Self.offlineMessage(error), listed: 0,
                                 downloaded: [], newCaptures: [], unchanged: 0, errors: [], offline: true)
            if !options.quiet { try? appendSyncLog(r) }
            return r
        }

        var result = SyncLogEntry(at: at, ok: true, message: "", listed: listing.count, downloaded: [], newCaptures: [],
                                  unchanged: 0, errors: [], offline: nil)
        if options.fullCheck { result.fullCheck = true }
        var staged: [String] = []
        var notChecked = 0
        do {
            // Download first, then apply everything in one step against a fresh read of the library. The store is an
            // actor, so other calls (accepting an update, edits, splits) run while a download is awaited; applying to a
            // copy read before the downloads would save over them, and once brought back an accepted update whose
            // waiting copy was already gone.
            let before = try loadCaptures()
            // Quick check: only files that are new or whose size changed. Full check: every file.
            let todo = options.fullCheck ? listing : listing.filter { before.index[$0.name]?.size != $0.size }
            let knownIds = Set(before.captures.map(\.id))
            var fetched: [(file: DeviceFile, bytes: Data)] = []
            var newSoFar = 0

            // Sequential: the device serves one connection at a time.
            options.progress?(SyncProgress(checked: 0, total: todo.count, new: 0))
            for (i, f) in todo.enumerated() {
                if i > 0, options.delayBetweenDownloadsMs > 0 { try? await Task.sleep(for: .milliseconds(options.delayBetweenDownloadsMs)) }
                // Cancelled: keep what's been downloaded so far and stop.
                if Task.isCancelled { notChecked = todo.count - i; break }
                defer { options.progress?(SyncProgress(checked: i + 1, total: todo.count, new: newSoFar)) }
                do {
                    let bytes = try await device.download(f.name)
                    result.downloaded.append(f.name)
                    fetched.append((f, bytes))
                    if before.index[f.name] == nil, !knownIds.contains(Sync.captureId(bytes)) { newSoFar += 1 }
                } catch {
                    if Task.isCancelled { notChecked = todo.count - i; break }
                    result.errors.append("\(f.name): \(error.localizedDescription)")
                }
            }

            // From here to the saves there's no await, so nothing else can change the library in between.
            var caps = try loadCaptures()
            var picks = try loadPickups()
            var updates = loadUpdates()
            var snapshotTaken = false
            // An update that reached the library some other way isn't waiting any more.
            let applied = updates.pending.filter { p in caps.captures.contains { $0.id == p.id } }
            updates.pending.removeAll { p in applied.contains { $0.id == p.id } }
            for (f, bytes) in fetched {
                do {
                    let id = Sync.captureId(bytes)
                    let known = caps.index[f.name]
                    if known?.captureId == id || caps.captures.contains(where: { $0.id == id }) {
                        // Same bytes as a capture we already have, even if this file name is new to the index (a file
                        // imported by hand): nothing to add, so no library backup either.
                        caps.index[f.name] = IndexEntry(size: f.size, captureId: id)
                        continue
                    }
                    if let known, options.askBeforeUpdating {
                        // A changed copy of a capture we already have: hold it for the user.
                        if try stageUpdate(bytes, fileName: f.name, size: f.size, via: options.fullCheck ? "full check" : "sync",
                                           caps: caps, updates: &updates) {
                            staged.append(f.name)
                        }
                        // Remember the new size so quick checks don't download it again; keep the current capture.
                        caps.index[f.name] = IndexEntry(size: f.size, captureId: known.captureId)
                        continue
                    }
                    if !snapshotTaken { try snapshot(reason: "before sync \(at)"); snapshotTaken = true }
                    let cap = try Sync.importBytes(bytes, fileName: f.name, deviceSize: f.size, caps: &caps, picks: &picks,
                                                   paths: paths, rule: options.inGuitar)
                    caps.index[f.name] = IndexEntry(size: f.size, captureId: cap?.id ?? id)
                    if let cap { result.newCaptures.append(cap.id) }
                } catch {
                    result.errors.append("\(f.name): \(error.localizedDescription)")
                }
            }
            result.unchanged = listing.count - result.newCaptures.count - staged.count - result.errors.count - notChecked
            if options.fullCheck { updates.lastFullCheckAt = at }
            if !fetched.isEmpty {
                try saveCaptures(caps)
                try savePickups(picks)
            }
            if options.fullCheck || !staged.isEmpty || !applied.isEmpty { try saveUpdates(updates) }
        } catch {
            result.errors.append(error.localizedDescription)
        }
        if !staged.isEmpty { result.pendingUpdates = staged }
        result.ok = result.errors.isEmpty
        result.message = (notChecked > 0 ? "Sync cancelled: " : options.fullCheck ? "Full check: " : "")
            + "\(result.newCaptures.count) new, \(result.unchanged) unchanged"
            + (staged.isEmpty ? "" : ", \(staged.count) update\(staged.count == 1 ? "" : "s") waiting")
            + (result.errors.isEmpty ? "" : ", \(result.errors.count) failed")
            + (notChecked > 0 ? ", \(notChecked) not checked" : "")
        if !options.quiet || options.fullCheck || !result.newCaptures.isEmpty || !staged.isEmpty || !result.errors.isEmpty {
            try? appendSyncLog(result)
        }
        return result
    }

    // MARK: Updates to existing captures

    public func loadUpdates() -> UpdatesDb { ((try? JSONFile.read(UpdatesDb.self, from: paths.updates)) ?? nil) ?? UpdatesDb() }
    func saveUpdates(_ u: UpdatesDb) throws { try JSONFile.write(u, to: paths.updates) }

    /// Save a changed copy of an existing capture to incoming/ and add it to the pending list.
    /// Returns false if it's already pending, was ignored before, or was deleted from the library.
    func stageUpdate(_ bytes: Data, fileName: String, size: Int, via: String, caps: CapturesDb, updates: inout UpdatesDb) throws -> Bool {
        let hash = Sync.sha256(bytes)
        let id = String(hash.prefix(16))
        if updates.pending.contains(where: { $0.id == id }) { return false }
        if updates.dismissed[fileName]?.contains(hash) == true { return false }
        if caps.deletedIds?.contains(id) == true { return false }

        let stem = fileName.replacingOccurrences(of: #"\.txt$"#, with: "", options: [.regularExpression, .caseInsensitive])
        let parsed = try TonefinderParser.parse(String(decoding: bytes, as: UTF8.self), fallbackName: stem)
        let previous = caps.captures.filter { $0.fileName == fileName }.max { $0.version < $1.version }
        var changes: [FieldChange] = []
        if let previous {
            for k in Set(previous.meta.keys).union(parsed.meta.keys).sorted() {
                let o = previous.meta[k] ?? "", n = parsed.meta[k] ?? ""
                if o.trimmingCharacters(in: .whitespaces) != n.trimmingCharacters(in: .whitespaces) {
                    changes.append(FieldChange(key: k, old: o, new: n))
                }
            }
        }
        let curveChanged = previous.map { !Sync.sameCurves($0.data, parsed.data) } ?? true

        try FileManager.default.createDirectory(at: paths.incoming, withIntermediateDirectories: true)
        let safe = stem.replacingOccurrences(of: #"[/\\:]"#, with: "_", options: .regularExpression)
        let staged = "\(safe)__\(hash.prefix(8)).txt"
        let url = paths.incoming.appending(path: staged)
        // A copy already there with other contents (changed on disk) is replaced, or accepting it would fail again.
        if (try? Data(contentsOf: url)).map(Sync.sha256) != hash { try bytes.write(to: url, options: .atomic) }

        // A newer change to the same file replaces an older one that's still waiting (its file stays in incoming/).
        updates.pending.removeAll { $0.fileName == fileName }
        updates.pending.append(PendingUpdate(
            id: id, sha256: hash, fileName: fileName, size: size, detectedAt: ISO.now(), via: via, stagedFile: staged,
            previousCaptureId: previous?.id, pickupId: previous?.pickupId, changes: changes, curveChanged: curveChanged))
        return true
    }

    /// Add accepted updates to the library as new versions of their pickups. One update that can't be applied doesn't
    /// stop the others: one already in the library is just cleared, and one whose downloaded copy is missing or has
    /// changed (with no identical copy in raw/ either) is cleared and fetched again at the next sync, to be offered again.
    @discardableResult
    public func acceptUpdates(_ ids: [String], rule: InGuitarRule) throws -> AcceptResult {
        var updates = loadUpdates()
        let chosen = updates.pending.filter { ids.contains($0.id) }
        var result = AcceptResult()
        guard !chosen.isEmpty else { return result }
        var caps = try loadCaptures()
        var picks = try loadPickups()

        // Find every update's bytes first, so a backup is only taken when something will be added.
        var ready: [(update: PendingUpdate, bytes: Data, rawPath: String?)] = []
        var done: [PendingUpdate] = []
        for u in chosen {
            if caps.captures.contains(where: { $0.id == u.id }) {
                result.alreadyInLibrary += 1
                done.append(u)
            } else if let found = updateBytes(u) {
                ready.append((u, found.bytes, found.rawPath))
            } else {
                result.fetchAgain.append(u.fileName)
                // A size that matches no device file makes the next quick check download it and offer it again.
                if let known = caps.index[u.fileName] { caps.index[u.fileName] = IndexEntry(size: -1, captureId: known.captureId) }
            }
        }
        if !ready.isEmpty { try snapshot(reason: "before accepting \(ready.count) update\(ready.count == 1 ? "" : "s")") }
        for r in ready {
            let cap = try Sync.importBytes(r.bytes, fileName: r.update.fileName, deviceSize: r.update.size, caps: &caps,
                                           picks: &picks, paths: paths, rule: rule, existingRawPath: r.rawPath)
            caps.index[r.update.fileName] = IndexEntry(size: r.update.size, captureId: cap?.id ?? r.update.id)
            if cap != nil { result.applied += 1 }
            done.append(r.update)
        }
        updates.pending.removeAll { p in chosen.contains { $0.id == p.id } }
        try saveCaptures(caps)
        try savePickups(picks)
        try saveUpdates(updates)
        // Only once the library is saved: the copies are in raw/ now, so the waiting ones aren't needed.
        for u in done { try? FileManager.default.removeItem(at: paths.incoming.appending(path: u.stagedFile)) }
        return result
    }

    /// An update's downloaded bytes: its waiting copy in incoming/, or else an identical copy already in raw/ (with its
    /// path there). Nil when neither exists unchanged.
    func updateBytes(_ u: PendingUpdate) -> (bytes: Data, rawPath: String?)? {
        if let b = try? Data(contentsOf: paths.incoming.appending(path: u.stagedFile)), Sync.sha256(b) == u.sha256 {
            return (b, nil)
        }
        let base = paths.raw.standardizedFileURL.path
        guard let en = FileManager.default.enumerator(at: paths.raw, includingPropertiesForKeys: nil) else { return nil }
        // Raw copies keep the device's file name ("NAME.txt", "NAME (2).txt"), or older ones "NAME__<8 hex>.txt".
        for case let url as URL in en where Sync.deviceFileName(fromRaw: url.lastPathComponent) == u.fileName
            || url.lastPathComponent.hasSuffix("__\(u.sha256.prefix(8)).txt") {
            if let b = try? Data(contentsOf: url), Sync.sha256(b) == u.sha256 {
                return (b, "raw/" + String(url.standardizedFileURL.path.dropFirst(base.count + 1)))
            }
        }
        return nil
    }

    /// Ignore updates: the library is unchanged and the same file isn't offered again. The staged copy is kept in incoming/.
    public func dismissUpdates(_ ids: [String]) throws {
        var updates = loadUpdates()
        for u in updates.pending where ids.contains(u.id) {
            updates.dismissed[u.fileName, default: []].append(u.sha256)
        }
        updates.pending.removeAll { ids.contains($0.id) }
        try saveUpdates(updates)
    }

    /// Libraries from before 0.4.0 named raw copies "NAME__<8 hex>.txt". Rename every such file in raw/ to the name new
    /// captures get ("NAME.txt", or "versions/2/NAME.txt" when a different file has that name, oldest first) and point the
    /// library at the new names. A capture whose own device name ends that way is left alone. An identical copy already under the new name is used and the duplicate removed.
    /// Takes a backup first; if anything fails, the files are moved back. Returns how many files were renamed.
    @discardableResult
    public func tidyRawNames() throws -> Int {
        let old = #"__[0-9a-f]{8}\.txt$"#
        var caps = try loadCaptures()
        if rawNamesTidied && !caps.captures.contains(where: { $0.rawPath.range(of: old, options: .regularExpression) != nil }) {
            return 0
        }
        rawNamesTidied = true
        let fm = FileManager.default
        let base = paths.raw.standardizedFileURL.path
        var files: [(rel: String, date: Date)] = []
        if let en = fm.enumerator(at: paths.raw, includingPropertiesForKeys: [.contentModificationDateKey]) {
            for case let u as URL in en where u.lastPathComponent.range(of: old, options: .regularExpression) != nil {
                let date = (try? u.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
                let rel = "raw/" + String(u.standardizedFileURL.path.dropFirst(base.count + 1))
                if caps.captures.contains(where: { $0.rawPath == rel && $0.fileName == u.lastPathComponent }) { continue }
                files.append((rel, date))
            }
        }
        guard !files.isEmpty else { return 0 }
        files.sort { ($0.date, $0.rel) < ($1.date, $1.rel) }
        try snapshot(reason: "before renaming raw files")

        var moved: [(from: URL, to: URL)] = [], duplicates: [URL] = [], renamed: [String: String] = [:]
        do {
            for f in files {
                let from = paths.rawFile(f.rel)
                let dir = f.rel.split(separator: "/").dropLast().joined(separator: "/")
                let stem = Sync.deviceFileName(fromRaw: from.lastPathComponent).replacingOccurrences(of: #"\.txt$"#, with: "", options: .regularExpression)
                let hash = Sync.sha256(try Data(contentsOf: from))
                let spot = Sync.rawSpot(hash: hash, stem: stem, dir: dir, paths: paths)
                if spot.exists {
                    duplicates.append(from)
                } else {
                    let to = paths.rawFile(spot.rel)
                    try fm.createDirectory(at: to.deletingLastPathComponent(), withIntermediateDirectories: true)
                    try fm.moveItem(at: from, to: to)
                    moved.append((from, to))
                }
                renamed[f.rel] = spot.rel
            }
            for i in caps.captures.indices {
                if let r = renamed[caps.captures[i].rawPath] { caps.captures[i].rawPath = r }
            }
            try saveCaptures(caps)
        } catch {
            for m in moved.reversed() { try? fm.moveItem(at: m.to, to: m.from) }
            throw error
        }
        for d in duplicates { try? fm.removeItem(at: d) }
        return moved.count + duplicates.count
    }

    /// Import capture files picked by hand (e.g. copied off the device another way).
    public func importFiles(_ urls: [URL], rule: InGuitarRule) throws -> (added: Int, skipped: Int, errors: [String]) {
        var caps = try loadCaptures()
        var picks = try loadPickups()
        try snapshot(reason: "before manual import")
        var added = 0, skipped = 0
        var errors: [String] = []
        for u in urls {
            do {
                let bytes = try Data(contentsOf: u)
                // Importing a file by hand brings back a capture that was deleted from the library.
                caps.deletedIds?.removeAll { $0 == Sync.captureId(bytes) }
                if try Sync.importBytes(bytes, fileName: u.lastPathComponent, deviceSize: bytes.count, caps: &caps, picks: &picks,
                                        paths: paths, rule: rule) != nil { added += 1 } else { skipped += 1 }
            } catch {
                errors.append("\(u.lastPathComponent): \(error.localizedDescription)")
            }
        }
        try saveCaptures(caps)
        try savePickups(picks)
        return (added, skipped, errors)
    }

    /// Rebuild captures.json from the raw archive (e.g. after a parser change). Keeps the user's pickup grouping.
    public func reimportFromRaw(rule: InGuitarRule) throws -> (files: Int, captures: Int, errors: Int) {
        try snapshot(reason: "before reimport from raw")
        let old = try loadCaptures()
        var picks = try loadPickups()
        let byId = Dictionary(old.captures.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })

        var files: [URL] = []
        if let en = FileManager.default.enumerator(at: paths.raw, includingPropertiesForKeys: nil) {
            for case let u as URL in en where u.pathExtension.lowercased() == "txt" { files.append(u) }
        }
        // Oldest raw folders first, and repeats in the order they were saved, so versions are numbered in order.
        files = files.map { (key: Sync.rawOrder($0.path), url: $0) }.sorted { $0.key < $1.key }.map(\.url)

        var fresh = CapturesDb(captures: [], index: old.index, deletedIds: old.deletedIds)
        for i in picks.pickups.indices { picks.pickups[i].captureIds = [] }
        var errors = 0
        let rawBase = paths.raw.standardizedFileURL.path
        for u in files {
            do {
                let bytes = try Data(contentsOf: u)
                let id = Sync.captureId(bytes)
                let prev = byId[id]
                let rel = "raw/" + String(u.standardizedFileURL.path.dropFirst(rawBase.count + 1))
                let fileName = prev?.fileName ?? Sync.deviceFileName(fromRaw: u.lastPathComponent)
                if var cap = try Sync.importBytes(bytes, fileName: fileName, deviceSize: prev?.deviceSize ?? bytes.count,
                                                  caps: &fresh, picks: &picks, paths: paths, rule: rule, existingRawPath: rel),
                   let prev, prev.pickupId != cap.pickupId,
                   let keep = picks.pickups.firstIndex(where: { $0.id == prev.pickupId }) {
                    // keep the user's grouping
                    if let wrong = picks.pickups.firstIndex(where: { $0.id == cap.pickupId }) {
                        picks.pickups[wrong].captureIds.removeAll { $0 == cap.id }
                    }
                    cap.pickupId = prev.pickupId
                    picks.pickups[keep].captureIds.append(cap.id)
                    if let ci = fresh.captures.firstIndex(where: { $0.id == cap.id }) { fresh.captures[ci].pickupId = prev.pickupId }
                }
            } catch {
                errors += 1
            }
        }
        picks.pickups.removeAll { $0.captureIds.isEmpty }
        try saveCaptures(fresh)
        try savePickups(picks)
        return (files.count, fresh.captures.count, errors)
    }

    /// Re-apply the in-guitar rule to every capture (after changing it in Settings).
    public func reapplyInGuitar(_ rule: InGuitarRule) throws -> Int {
        var caps = try loadCaptures()
        var changed = 0
        for i in caps.captures.indices {
            let v = rule.matches(fileName: caps.captures[i].fileName, integrity: caps.captures[i].integrity)
            if v != caps.captures[i].inGuitar { caps.captures[i].inGuitar = v; changed += 1 }
        }
        if changed > 0 {
            try snapshot(reason: "before re-applying in-guitar rule")
            try saveCaptures(caps)
        }
        return changed
    }
}

public enum Sync {
    public static func sha256(_ d: Data) -> String {
        SHA256.hash(data: d).map { String(format: "%02x", $0) }.joined()
    }

    public static func captureId(_ d: Data) -> String { String(sha256(d).prefix(16)) }

    /// Curve equality that treats missing (nan) points as equal.
    public static func sameCurves(_ a: CurveData, _ b: CurveData) -> Bool {
        func eq(_ x: [Double?], _ y: [Double?]) -> Bool {
            x.count == y.count && zip(x, y).allSatisfy { p, q in
                switch (p, q) {
                case (nil, nil): true
                case let (p?, q?): (p.isNaN && q.isNaN) || p == q
                default: false
                }
            }
        }
        return eq(a.freq.map { Optional($0) }, b.freq.map { Optional($0) }) && eq(a.unloaded, b.unloaded) && eq(a.loaded, b.loaded)
    }

    public static func slug(_ s: String) -> String {
        let t = s.lowercased().replacingOccurrences(of: "[^a-z0-9]+", with: "-", options: .regularExpression)
            .trimmingCharacters(in: CharacterSet(charactersIn: "-"))
        return t.isEmpty ? "pickup" : t
    }

    public static func newPickup(name: String, existing: [Pickup]) -> Pickup {
        let base = slug(name)
        var id = base
        var i = 2
        while existing.contains(where: { $0.id == id }) { id = "\(base)-\(i)"; i += 1 }
        let now = ISO.now()
        return Pickup(id: id, name: name, captureIds: [], construction: [:], maker: "", model: "", serial: "", guitar: "",
                      notes: "", tags: [], createdAt: now, updatedAt: now)
    }

    /// Store raw bytes (never overwritten), parse, and add to the in-memory DBs.
    /// Returns the capture, or nil if those exact bytes are already known.
    @discardableResult
    /// Keep a capture file in raw/<day measured>/ under the name it had on the Tonefinder. If that day already holds a
    /// different file by the same name (re-measured), this one goes in versions/2/, versions/3/…; an identical copy is
    /// reused. Libraries from 2.0.0 also hold repeats named "NAME (2).txt", and those from before 0.4.0 names ending
    /// "__<8 hex>.txt"; all are read.
    static func saveRaw(_ bytes: Data, hash: String, stem: String, day: String, paths: DataPaths) throws -> String {
        let safe = stem.replacingOccurrences(of: #"[/\\:]"#, with: "_", options: .regularExpression)
        let spot = rawSpot(hash: hash, stem: safe, dir: "raw/\(day)", paths: paths)
        if !spot.exists {
            let abs = paths.rawFile(spot.rel)
            try FileManager.default.createDirectory(at: abs.deletingLastPathComponent(), withIntermediateDirectories: true)
            try bytes.write(to: abs, options: .withoutOverwriting)
        }
        return spot.rel
    }

    /// Where a raw file named `stem`.txt belongs in `dir` ("raw/<day>"): an identical copy that's already there, or the
    /// first free place. A number is taken if either style of repeat uses it, so old and new repeats stay in one order.
    static func rawSpot(hash: String, stem: String, dir: String, paths: DataPaths) -> (rel: String, exists: Bool) {
        var n = 1
        while true {
            let places = n == 1 ? ["\(dir)/\(stem).txt"] : ["\(dir)/versions/\(n)/\(stem).txt", "\(dir)/\(stem) (\(n)).txt"]
            let taken = places.filter { FileManager.default.fileExists(atPath: paths.rawFile($0).path) }
            if taken.isEmpty { return (places[0], false) }
            for rel in taken {
                if let b = try? Data(contentsOf: paths.rawFile(rel)), sha256(b) == hash { return (rel, true) }
            }
            n += 1
        }
    }

    /// Sort key for raw files: folder, device file name, then repeat number, whichever way the repeat was saved
    /// ("versions/2/NAME.txt" or "NAME (2).txt"). The path itself settles ties.
    static func rawOrder(_ path: String) -> RawOrder {
        var dirs = path.split(separator: "/").map(String.init)
        let file = dirs.popLast() ?? ""
        var number = 1
        if dirs.count >= 2, dirs[dirs.count - 2] == "versions", let n = Int(dirs[dirs.count - 1]) {
            number = n
            dirs.removeLast(2)
        } else if let r = file.range(of: #" \([0-9]+\)\.txt$"#, options: .regularExpression) {
            number = Int(file[r].filter { $0.isASCII && $0.isNumber }) ?? 1
        }
        return RawOrder(dir: dirs.joined(separator: "/"), name: deviceFileName(fromRaw: file), number: number, path: path)
    }

    struct RawOrder: Comparable {
        var dir: String, name: String, number: Int, path: String
        static func < (a: RawOrder, b: RawOrder) -> Bool {
            (a.dir, a.name, a.number, a.path) < (b.dir, b.name, b.number, b.path)
        }
    }

    /// The device file name a raw copy was saved under: "NAME.txt" from "NAME (2).txt" or an older "NAME__1a2b3c4d.txt".
    public static func deviceFileName(fromRaw name: String) -> String {
        name.replacingOccurrences(of: #"(__[0-9a-f]{8}| \([0-9]+\))\.txt$"#, with: ".txt", options: .regularExpression)
    }

    public static func importBytes(_ bytes: Data, fileName: String, deviceSize: Int, caps: inout CapturesDb, picks: inout PickupsDb,
                                   paths: DataPaths, rule: InGuitarRule, existingRawPath: String? = nil) throws -> Capture? {
        let hash = sha256(bytes)
        let id = String(hash.prefix(16))
        if caps.captures.contains(where: { $0.id == id }) { return nil }
        if caps.deletedIds?.contains(id) == true { return nil }

        let stem = fileName.replacingOccurrences(of: #"\.txt$"#, with: "", options: [.regularExpression, .caseInsensitive])
        let parsed = try TonefinderParser.parse(String(decoding: bytes, as: UTF8.self), fallbackName: stem)
        let now = ISO.now()

        var rawPath = existingRawPath
        if rawPath == nil {
            let day = parsed.measuredAt.map { String($0.prefix(10)) } ?? String(now.prefix(10))
            rawPath = try saveRaw(bytes, hash: hash, stem: stem, day: day, paths: paths)
        }

        let previous = caps.captures.filter { $0.fileName == fileName }.max { $0.version < $1.version }
        var pi = previous.flatMap { prev in picks.pickups.firstIndex { $0.id == prev.pickupId } }
        if pi == nil {
            picks.pickups.append(newPickup(name: parsed.name, existing: picks.pickups))
            pi = picks.pickups.count - 1
        }
        let pIndex = pi!

        let capture = Capture(
            id: id, sha256: hash, fileName: fileName, deviceSize: deviceSize, rawPath: rawPath!, importedAt: now,
            inGuitar: rule.matches(fileName: fileName, integrity: parsed.integrity),
            version: (previous?.version ?? 0) + 1, previousId: previous?.id, pickupId: picks.pickups[pIndex].id,
            name: parsed.name, measuredAt: parsed.measuredAt, comments: parsed.comments, metrics: parsed.metrics,
            integrity: parsed.integrity, deviceDna: parsed.deviceDna, deviceConstruction: parsed.deviceConstruction,
            meta: parsed.meta, data: parsed.data, hasUnloaded: parsed.hasUnloaded, hasLoaded: parsed.hasLoaded
        )
        caps.captures.append(capture)
        picks.pickups[pIndex].captureIds.append(id)
        picks.pickups[pIndex].updatedAt = now
        return capture
    }
}

/// What re-syncing a pickup from the analyser did.
public struct ResyncResult: Sendable, Equatable {
    public var ok = false
    /// Why nothing was changed.
    public var error: String?
    /// Capture ids added as new versions.
    public var added: [String] = []
    /// Files whose analyser copy was already in this pickup.
    public var unchanged: [String] = []
    /// Files whose analyser copy is in another pickup (file name → pickup id).
    public var elsewhere: [String: String] = [:]
    /// Files the analyser no longer has.
    public var notOnDevice: [String] = []
    /// Construction values cleared back to the analyser's (field ids).
    public var clearedFields: [String] = []
    /// Waiting updates for these files, replaced (their incoming/ copies).
    public var replacedUpdates: [String] = []
    public init() {}

    public var summary: String {
        var parts: [String] = []
        parts.append(added.isEmpty ? "no new version" : "\(added.count) new version\(added.count == 1 ? "" : "s")")
        parts.append(clearedFields.isEmpty ? "no edited values" : "\(clearedFields.count) edited value\(clearedFields.count == 1 ? "" : "s") cleared")
        if !elsewhere.isEmpty { parts.append("\(elsewhere.count) already in another pickup") }
        if !notOnDevice.isEmpty { parts.append("\(notOnDevice.count) no longer on the device") }
        return parts.joined(separator: ", ")
    }
}

/// What accepting updates did.
public struct AcceptResult: Sendable, Equatable {
    /// Added to the library as new capture versions.
    public var applied = 0
    /// Already in the library (accepted earlier), so only cleared from the list.
    public var alreadyInLibrary = 0
    /// Device file names whose downloaded copy was missing or had changed: cleared, and fetched again at the next sync.
    public var fetchAgain: [String] = []
    public init() {}
}
