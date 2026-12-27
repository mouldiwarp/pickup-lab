import Foundation

// MARK: - Backup files (export / import with merge)

/// Describes a backup file. Stored as manifest.json at the top of the zip.
public struct BackupManifest: Codable, Sendable, Hashable {
    public var format = 1
    public var app = "Pickup Lab"
    public var appVersion: String
    public var createdAt: String
    public var pickups: Int
    public var captures: Int
    public var rawFiles: Int
}

/// An opened (unzipped) backup file, ready to compare with the library.
public struct BackupContents: Sendable {
    public var fileName: String
    public var manifest: BackupManifest
    /// The unzipped backup folder (holds db/, config/, batches/, raw/, reports/specs/). Deleted after import or cancel.
    public var folder: URL
    public var captures: CapturesDb
    public var pickups: PickupsDb
    public var options: OptionsConfig?
    public var batches = BatchFolder.empty
}

/// One changed value in a pickup that exists in both the library and the backup.
public struct BackupFieldChange: Sendable, Hashable, Identifiable {
    public var field: String
    public var mine: String
    public var backup: String
    public var id: String { field }
}

/// A pickup that was edited differently in the library and in the backup.
public struct PickupConflict: Sendable, Hashable, Identifiable {
    public var mine: Pickup
    public var backup: Pickup
    public var changes: [BackupFieldChange]
    public var id: String { mine.id }
    /// The backup's copy was changed more recently than the library's.
    public var backupIsNewer: Bool { backup.updatedAt > mine.updatedAt }
}

public enum MergeChoice: String, Sendable, Hashable, CaseIterable {
    case keepMine, useBackup
    public var label: String { self == .keepMine ? "Keep mine" : "Use backup" }
}

/// What importing a backup would change. Nothing is written until `Store.applyBackup` is called.
public struct BackupMergePlan: Sendable {
    /// Pickups only in the backup (added as they are).
    public var newPickups: [Pickup] = []
    /// Captures only in the backup.
    public var newCaptures: [Capture] = []
    /// Captures in the backup that were deleted from this library. Only restored if chosen.
    public var deletedHere: [Capture] = []
    /// Pickups that differ: the user chooses which copy wins.
    public var conflicts: [PickupConflict] = []
    public var identicalPickups = 0
    /// Pickups in the library that aren't in the backup (always kept).
    public var onlyInLibrary = 0
    public var newDropdownValues = 0
    public var newReportSpecs = 0
    /// Batches (folder names) only in the backup.
    public var newBatches: [String] = []
    /// Batches in both, where the backup's copy has more measurements and so replaces the library's.
    public var updatedBatches: [String] = []
    public var isEmpty: Bool { newPickups.isEmpty && newCaptures.isEmpty && deletedHere.isEmpty && conflicts.isEmpty && newDropdownValues == 0 && newReportSpecs == 0
        && newBatches.isEmpty && updatedBatches.isEmpty }
}

public struct BackupImportResult: Sendable {
    public var pickupsAdded = 0
    public var capturesAdded = 0
    public var capturesRestored = 0
    public var conflictsFromBackup = 0
    public var conflictsKept = 0
    public var rawFilesCopied = 0
    public var dropdownValuesAdded = 0
    public var reportSpecsAdded = 0
    public var batchesAdded = 0
    public var batchesUpdated = 0
    public var summary: String {
        var parts: [String] = []
        if pickupsAdded > 0 { parts.append("\(pickupsAdded) pickup\(pickupsAdded == 1 ? "" : "s") added") }
        if capturesAdded > 0 { parts.append("\(capturesAdded) capture\(capturesAdded == 1 ? "" : "s") added") }
        if capturesRestored > 0 { parts.append("\(capturesRestored) restored") }
        if conflictsFromBackup > 0 { parts.append("\(conflictsFromBackup) updated from the backup") }
        if conflictsKept > 0 { parts.append("\(conflictsKept) kept as they were") }
        if dropdownValuesAdded > 0 { parts.append("\(dropdownValuesAdded) dropdown value\(dropdownValuesAdded == 1 ? "" : "s") added") }
        if reportSpecsAdded > 0 { parts.append("\(reportSpecsAdded) report record\(reportSpecsAdded == 1 ? "" : "s") added") }
        if batchesAdded > 0 { parts.append("\(batchesAdded) batch\(batchesAdded == 1 ? "" : "es") added") }
        if batchesUpdated > 0 { parts.append("\(batchesUpdated) batch\(batchesUpdated == 1 ? "" : "es") updated") }
        return parts.isEmpty ? "Nothing to change: the library already has everything in the backup" : parts.joined(separator: ", ")
    }
}

public enum BackupError: LocalizedError {
    case notABackup, zipFailed(String), newerFormat(Int)
    public var errorDescription: String? {
        switch self {
        case .notABackup: "This file isn't a Pickup Lab backup (no manifest.json or database inside)."
        case .zipFailed(let m): "Couldn't read or write the zip file: \(m)"
        case .newerFormat(let f): "This backup was made by a newer version of Pickup Lab (format \(f)). Update the app to import it."
        }
    }
}

enum Zip {
    static func run(_ args: [String]) throws {
        let p = Process()
        p.executableURL = URL(filePath: "/usr/bin/ditto")
        p.arguments = args
        let err = Pipe()
        p.standardError = err
        p.standardOutput = FileHandle.nullDevice
        try p.run()
        p.waitUntilExit()
        guard p.terminationStatus == 0 else {
            let m = String(decoding: err.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
            throw BackupError.zipFailed(m.trimmingCharacters(in: .whitespacesAndNewlines))
        }
    }
}

extension Store {
    /// "PickupLab-Backup-2026-12-02_1834.zip"
    public nonisolated static func backupFileName(_ d: Date = Date()) -> String { "PickupLab-Backup-\(ISO.fileStamp(d)).zip" }

    /// Writes one zip holding the database, config (dropdowns, logo, background), batches, report records and every raw
    /// capture file the library uses. Reads only; the library isn't changed.
    @discardableResult
    public func exportBackup(to zip: URL, appVersion: String) throws -> BackupManifest {
        let fm = FileManager.default
        let caps = try loadCaptures()
        let picks = try loadPickups()
        let stage = fm.temporaryDirectory.appending(path: "pickuplab-export-\(UUID().uuidString)")
        let top = stage.appending(path: zip.deletingPathExtension().lastPathComponent)
        defer { try? fm.removeItem(at: stage) }
        try fm.createDirectory(at: top, withIntermediateDirectories: true)
        if fm.fileExists(atPath: paths.db.path) { try fm.copyItem(at: paths.db, to: top.appending(path: "db")) }
        if fm.fileExists(atPath: paths.config.path) { try fm.copyItem(at: paths.config, to: top.appending(path: "config")) }
        if fm.fileExists(atPath: paths.specs.path) {
            try fm.createDirectory(at: top.appending(path: "reports"), withIntermediateDirectories: true)
            try fm.copyItem(at: paths.specs, to: top.appending(path: "reports/specs"))
        }
        if fm.fileExists(atPath: paths.batches.path) { try fm.copyItem(at: paths.batches, to: top.appending(path: "batches")) }
        var rawCount = 0
        for c in caps.captures {
            let src = paths.rawFile(c.rawPath)
            guard let rel = Self.safeRelative(c.rawPath), fm.fileExists(atPath: src.path) else { continue }
            let dst = top.appending(path: "raw").appending(path: rel)
            guard !fm.fileExists(atPath: dst.path) else { continue }
            try fm.createDirectory(at: dst.deletingLastPathComponent(), withIntermediateDirectories: true)
            try fm.copyItem(at: src, to: dst)
            rawCount += 1
        }
        let manifest = BackupManifest(appVersion: appVersion, createdAt: ISO.now(), pickups: picks.pickups.count,
                                      captures: caps.captures.count, rawFiles: rawCount)
        try JSONFile.write(manifest, to: top.appending(path: "manifest.json"))
        if fm.fileExists(atPath: zip.path) { try fm.removeItem(at: zip) }
        try fm.createDirectory(at: zip.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Zip.run(["-c", "-k", "--sequesterRsrc", "--keepParent", top.path, zip.path])
        return manifest
    }

    /// "raw/2026-12-01/X.txt" -> "2026-12-01/X.txt". Nil for anything that could point outside the folder.
    nonisolated static func safeRelative(_ rawPath: String) -> String? {
        let rel = rawPath.hasPrefix("raw/") ? String(rawPath.dropFirst(4)) : rawPath
        let parts = rel.split(separator: "/")
        guard !rel.isEmpty, !rel.hasPrefix("/"), !parts.contains(where: { $0 == ".." || $0 == "." }) else { return nil }
        return rel
    }

    /// Unzips a backup to a temporary folder and reads it. Nothing in the library changes.
    public nonisolated static func openBackup(_ zip: URL) throws -> BackupContents {
        let fm = FileManager.default
        let dest = fm.temporaryDirectory.appending(path: "pickuplab-import-\(UUID().uuidString)")
        try fm.createDirectory(at: dest, withIntermediateDirectories: true)
        do {
            try Zip.run(["-x", "-k", zip.path, dest.path])
            // The manifest is at the top, or one folder down (zips made with --keepParent).
            var folder: URL?
            if fm.fileExists(atPath: dest.appending(path: "manifest.json").path) { folder = dest }
            else {
                let subs = (try? fm.contentsOfDirectory(at: dest, includingPropertiesForKeys: nil)) ?? []
                folder = subs.first { fm.fileExists(atPath: $0.appending(path: "manifest.json").path) }
            }
            guard let folder, let manifest = try JSONFile.read(BackupManifest.self, from: folder.appending(path: "manifest.json")),
                  let picks = try JSONFile.read(PickupsDb.self, from: folder.appending(path: "db/pickups.json"))
            else { throw BackupError.notABackup }
            guard manifest.format <= 1 else { throw BackupError.newerFormat(manifest.format) }
            let caps = try JSONFile.read(CapturesDb.self, from: folder.appending(path: "db/captures.json")) ?? CapturesDb()
            let opts = try? JSONFile.read(OptionsConfig.self, from: folder.appending(path: "config/options.json"))
            return BackupContents(fileName: zip.lastPathComponent, manifest: manifest, folder: folder,
                                  captures: caps, pickups: picks, options: opts,
                                  batches: BatchFolder(folder.appending(path: "batches")))
        } catch {
            try? fm.removeItem(at: dest)
            throw error
        }
    }

    /// Removes the temporary folder an opened backup was unzipped to.
    public nonisolated static func discard(_ b: BackupContents) {
        let tmp = FileManager.default.temporaryDirectory.standardizedFileURL.path
        var dir = b.folder.standardizedFileURL
        if dir.deletingLastPathComponent().lastPathComponent.hasPrefix("pickuplab-import-") { dir = dir.deletingLastPathComponent() }
        guard dir.path.hasPrefix(tmp), dir.lastPathComponent.hasPrefix("pickuplab-import-") else { return }
        try? FileManager.default.removeItem(at: dir)
    }

    // MARK: Compare

    /// Compares a backup with the library. Read only.
    public func planImport(_ b: BackupContents) throws -> BackupMergePlan {
        let caps = try loadCaptures()
        let picks = try loadPickups()
        let localCaps = Set(caps.captures.map(\.id))
        let deleted = Set(caps.deletedIds ?? [])
        var plan = BackupMergePlan()
        for c in b.captures.captures where !localCaps.contains(c.id) {
            if deleted.contains(c.id) { plan.deletedHere.append(c) } else { plan.newCaptures.append(c) }
        }
        let local = Dictionary(picks.pickups.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        let backupIds = Set(b.pickups.pickups.map(\.id))
        let deletedHereIds = Set(plan.deletedHere.map(\.id))
        for p in b.pickups.pickups {
            if let mine = local[p.id] {
                let changes = Self.differences(mine, p, captureNames: Dictionary((caps.captures + b.captures.captures).map { ($0.id, $0.name) }, uniquingKeysWith: { a, _ in a }))
                if changes.isEmpty { plan.identicalPickups += 1 } else { plan.conflicts.append(PickupConflict(mine: mine, backup: p, changes: changes)) }
            } else if !p.captureIds.isEmpty, p.captureIds.allSatisfy({ deletedHereIds.contains($0) }) {
                continue // a pickup deleted here: offered through `deletedHere`
            } else {
                plan.newPickups.append(p)
            }
        }
        plan.onlyInLibrary = picks.pickups.filter { !backupIds.contains($0.id) }.count
        if let o = b.options { plan.newDropdownValues = Self.mergeOptions(try loadOptions(), o).added }
        plan.newReportSpecs = newSpecFiles(in: b).count
        let mine = loadBatches()
        for (name, batch) in b.batches.batches.sorted(by: { $0.key < $1.key }) where !mine.unreadable.contains(name) {
            if let have = mine.batches[name] {
                if batch.measurements > have.measurements { plan.updatedBatches.append(name) }
            } else { plan.newBatches.append(name) }
        }
        plan.conflicts.sort { $0.mine.name.localizedStandardCompare($1.mine.name) == .orderedAscending }
        plan.newPickups.sort { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        return plan
    }

    nonisolated static func differences(_ a: Pickup, _ b: Pickup, captureNames: [String: String]) -> [BackupFieldChange] {
        var out: [BackupFieldChange] = []
        func add(_ f: String, _ x: String, _ y: String) { if x != y { out.append(BackupFieldChange(field: f, mine: x, backup: y)) } }
        add("Name", a.name, b.name)
        add("Status", a.effectiveStatus.label, b.effectiveStatus.label)
        add("Maker", a.maker, b.maker)
        add("Model", a.model, b.model)
        add("Serial", a.serial, b.serial)
        add("Installed in", a.guitar, b.guitar)
        add("Tags", a.tags.joined(separator: ", "), b.tags.joined(separator: ", "))
        add("Notes", a.notes, b.notes)
        for k in Set(a.construction.keys).union(b.construction.keys).sorted() {
            add(k, a.construction[k] ?? "", b.construction[k] ?? "")
        }
        func caps(_ p: Pickup) -> String { p.captureIds.map { captureNames[$0] ?? $0 }.sorted().joined(separator: ", ") }
        if Set(a.captureIds) != Set(b.captureIds) { add("Captures", caps(a), caps(b)) }
        return out
    }

    nonisolated static func mergeOptions(_ mine: OptionsConfig, _ theirs: OptionsConfig) -> (merged: OptionsConfig, added: Int) {
        var out = mine
        var added = 0
        for list in theirs.lists {
            guard let li = out.lists.firstIndex(where: { $0.id == list.id }) else { continue }
            for item in list.items {
                if let ii = out.lists[li].items.firstIndex(where: { $0.value.caseInsensitiveCompare(item.value) == .orderedSame }) {
                    let known = Set(out.lists[li].items[ii].aliases.map { $0.lowercased() })
                    let extra = item.aliases.filter { !known.contains($0.lowercased()) }
                    out.lists[li].items[ii].aliases += extra
                } else {
                    out.lists[li].items.append(item)
                    added += 1
                }
            }
        }
        return (out, added)
    }

    func newSpecFiles(in b: BackupContents) -> [URL] {
        let fm = FileManager.default
        let files = (try? fm.contentsOfDirectory(at: b.folder.appending(path: "reports/specs"), includingPropertiesForKeys: nil)) ?? []
        return files.filter { $0.pathExtension == "json" && !fm.fileExists(atPath: paths.specs.appending(path: $0.lastPathComponent).path) }
    }

    // MARK: Apply

    /// Merges a backup into the library. A snapshot is taken first, so Settings > Maintenance > Restore undoes it.
    /// - Pickups and captures only in the backup are added; anything only in the library is kept.
    /// - Each conflict takes the copy chosen in `choices` (missing entries keep the library's copy).
    /// - Captures deleted here come back only if their id is in `restore`.
    /// - Batches only in the backup are added; when both have one, the copy with more measurements is kept.
    /// - Dropdown values are merged; logo, background and report records are added only if missing.
    /// - The device index is never moved backwards, so a sync won't re-download or skip files because of the import.
    @discardableResult
    public func applyBackup(_ b: BackupContents, choices: [String: MergeChoice], restore: Set<String> = []) throws -> BackupImportResult {
        let fm = FileManager.default
        let plan = try planImport(b)
        try snapshot(reason: "before importing backup \(b.fileName)")
        var caps = try loadCaptures()
        var picks = try loadPickups()
        var result = BackupImportResult()
        let previouslyEmpty = Set(picks.pickups.filter(\.captureIds.isEmpty).map(\.id))

        // Captures (same id = same bytes, so a capture in both is never a conflict).
        let restoring = plan.deletedHere.filter { restore.contains($0.id) }
        for c in plan.newCaptures + restoring {
            caps.captures.append(c)
            if let rel = Self.safeRelative(c.rawPath) {
                let src = b.folder.appending(path: "raw").appending(path: rel)
                let dst = paths.rawFile(c.rawPath)
                if !fm.fileExists(atPath: dst.path), fm.fileExists(atPath: src.path) {
                    try fm.createDirectory(at: dst.deletingLastPathComponent(), withIntermediateDirectories: true)
                    try fm.copyItem(at: src, to: dst)
                    result.rawFilesCopied += 1
                }
            }
        }
        result.capturesAdded = plan.newCaptures.count
        result.capturesRestored = restoring.count
        if !restoring.isEmpty {
            let r = Set(restoring.map(\.id))
            caps.deletedIds = (caps.deletedIds ?? []).filter { !r.contains($0) }
            if caps.deletedIds?.isEmpty == true { caps.deletedIds = nil }
        }
        for (name, entry) in b.captures.index where caps.index[name] == nil { caps.index[name] = entry }

        // Pickups.
        var preferred = Set<String>() // pickups whose capture grouping wins
        for conflict in plan.conflicts {
            guard let i = picks.pickups.firstIndex(where: { $0.id == conflict.id }) else { continue }
            if choices[conflict.id] == .useBackup {
                picks.pickups[i] = conflict.backup
                preferred.insert(conflict.id)
                result.conflictsFromBackup += 1
            } else {
                result.conflictsKept += 1
            }
        }
        let restoringIds = Set(restoring.map(\.id))
        let localIds = Set(picks.pickups.map(\.id))
        var added = plan.newPickups
        // Bring back pickups whose captures are being restored.
        for p in b.pickups.pickups where !localIds.contains(p.id) && !added.contains(where: { $0.id == p.id })
            && p.captureIds.contains(where: { restoringIds.contains($0) }) { added.append(p) }
        for p in added { picks.pickups.append(p); preferred.insert(p.id) }
        result.pickupsAdded = added.count

        // Each capture belongs to exactly one pickup: chosen/added pickups claim first, then the library's.
        let allCaps = Set(caps.captures.map(\.id))
        var owner: [String: String] = [:]
        let order = picks.pickups.indices.sorted { (preferred.contains(picks.pickups[$0].id) ? 0 : 1) < (preferred.contains(picks.pickups[$1].id) ? 0 : 1) }
        for i in order {
            picks.pickups[i].captureIds = picks.pickups[i].captureIds.filter { id in
                guard allCaps.contains(id), owner[id] == nil else { return false }
                owner[id] = picks.pickups[i].id
                return true
            }
        }
        // Captures nobody claimed go back to the pickup they name, or a new one.
        for ci in caps.captures.indices where owner[caps.captures[ci].id] == nil {
            let c = caps.captures[ci]
            if let pi = picks.pickups.firstIndex(where: { $0.id == c.pickupId }) {
                picks.pickups[pi].captureIds.append(c.id)
                owner[c.id] = c.pickupId
            } else {
                var np = Sync.newPickup(name: c.name, existing: picks.pickups)
                np.captureIds = [c.id]
                picks.pickups.append(np)
                owner[c.id] = np.id
            }
        }
        for ci in caps.captures.indices { caps.captures[ci].pickupId = owner[caps.captures[ci].id] ?? caps.captures[ci].pickupId }
        picks.pickups.removeAll { $0.captureIds.isEmpty && !previouslyEmpty.contains($0.id) }

        try saveCaptures(caps)
        try savePickups(picks)

        // Dropdowns, branding images, report records.
        if let o = b.options {
            let current = try loadOptions()
            let m = Self.mergeOptions(current, o)
            if m.merged != current { try JSONFile.write(m.merged, to: paths.options) }
            result.dropdownValuesAdded = m.added
        }
        let cfg = b.folder.appending(path: "config")
        for f in (try? fm.contentsOfDirectory(at: cfg, includingPropertiesForKeys: nil)) ?? [] where f.lastPathComponent != "options.json" {
            let dst = paths.config.appending(path: f.lastPathComponent)
            if !fm.fileExists(atPath: dst.path) {
                try fm.createDirectory(at: paths.config, withIntermediateDirectories: true)
                try? fm.copyItem(at: f, to: dst)
            }
        }
        let specs = newSpecFiles(in: b)
        if !specs.isEmpty { try fm.createDirectory(at: paths.specs, withIntermediateDirectories: true) }
        for f in specs { try fm.copyItem(at: f, to: paths.specs.appending(path: f.lastPathComponent)) }
        result.reportSpecsAdded = specs.count

        for name in plan.newBatches + plan.updatedBatches {
            let from = b.folder.appending(path: "batches").appending(path: name)
            let to = paths.batches.appending(path: name)
            try fm.createDirectory(at: to, withIntermediateDirectories: true)
            for f in BatchFolder.files where fm.fileExists(atPath: from.appending(path: f).path) {
                try Data(contentsOf: from.appending(path: f)).write(to: to.appending(path: f), options: .atomic)
            }
        }
        result.batchesAdded = plan.newBatches.count
        result.batchesUpdated = plan.updatedBatches.count
        return result
    }
}
