import AppKit
import PickupLabCore
import SwiftUI
import UniformTypeIdentifiers

/// A backup file opened for import, with the comparison and the user's choices.
struct BackupImportSession: Identifiable {
    let id = UUID()
    var backup: BackupContents
    var plan: BackupMergePlan
}

extension AppModel {
    static var appVersion: String { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "dev" }

    /// Save a date-and-time-stamped backup zip where the user chooses (the backups folder by default).
    func exportBackup() {
        let p = NSSavePanel()
        p.nameFieldStringValue = Store.backupFileName()
        p.allowedContentTypes = [.zip]
        p.canCreateDirectories = true
        try? FileManager.default.createDirectory(at: paths.backups, withIntermediateDirectories: true)
        p.directoryURL = paths.backups
        p.message = "Save a backup of the library database, batches, settings lists and raw capture files"
        guard p.runModal() == .OK, let url = p.url else { return }
        backupBusy = true
        Task {
            defer { backupBusy = false }
            do {
                let m = try await store.exportBackup(to: url, appVersion: Self.appVersion)
                toast = "Backup saved: \(url.lastPathComponent) (\(m.pickups) pickups, \(m.captures) captures)"
                NSWorkspace.shared.activateFileViewerSelecting([url])
            } catch { toast = "Backup failed: \(error.localizedDescription)" }
        }
    }

    /// Pick a backup zip, unzip it and compare it with the library. Opens the review sheet; nothing changes yet.
    func chooseBackupToImport() {
        let p = NSOpenPanel()
        p.allowedContentTypes = [.zip]
        p.allowsMultipleSelection = false
        p.directoryURL = paths.backups
        p.message = "Choose a Pickup Lab backup (.zip) to compare with your library"
        guard p.runModal() == .OK, let url = p.url else { return }
        openBackupForImport(url)
    }

    func openBackupForImport(_ url: URL) {
        backupBusy = true
        Task {
            defer { backupBusy = false }
            do {
                let b = try await Task.detached { try Store.openBackup(url) }.value
                do {
                    let plan = try await store.planImport(b)
                    if plan.isEmpty {
                        Store.discard(b)
                        toast = "Nothing to import: your library already has everything in \(url.lastPathComponent)"
                    } else {
                        section = section ?? .library
                        backupImport = BackupImportSession(backup: b, plan: plan)
                    }
                } catch { Store.discard(b); throw error }
            } catch { toast = "Couldn't open the backup: \(error.localizedDescription)" }
        }
    }

    func applyBackupImport(_ s: BackupImportSession, choices: [String: MergeChoice], restore: Set<String>) async {
        backupBusy = true
        defer { backupBusy = false; Store.discard(s.backup); backupImport = nil }
        do {
            let r = try await store.applyBackup(s.backup, choices: choices, restore: restore)
            toast = "Imported \(s.backup.fileName): \(r.summary)"
            await reload()
        } catch { toast = "Import failed, nothing was changed after the safety backup: \(error.localizedDescription)" }
    }

    func cancelBackupImport() {
        if let s = backupImport { Store.discard(s.backup) }
        backupImport = nil
    }
}

struct ImportBackupSheet: View {
    @Environment(AppModel.self) private var model
    let session: BackupImportSession
    @State private var choices: [String: MergeChoice] = [:]
    @State private var restore: Set<String> = []
    @State private var expanded: Set<String> = []

    var plan: BackupMergePlan { session.plan }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            header.padding(18)
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    summary
                    if !plan.conflicts.isEmpty { conflicts }
                    if !plan.deletedHere.isEmpty { deleted }
                    if !plan.newPickups.isEmpty { newPickups }
                }
                .padding(18)
            }
            Divider()
            footer.padding(14)
        }
        .frame(width: 760, height: 620)
        .onAppear {
            for c in plan.conflicts { choices[c.id] = c.backupIsNewer ? .useBackup : .keepMine }
        }
    }

    var header: some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: "externaldrive.badge.timemachine").font(.system(size: 30)).foregroundStyle(Theme.gold)
            VStack(alignment: .leading, spacing: 3) {
                Text("Import backup").font(.title2.weight(.semibold))
                Text(session.backup.fileName).font(.callout.monospaced())
                let m = session.backup.manifest
                Text("Made \(Fmt.date(m.createdAt)) by Pickup Lab \(m.appVersion) · \(m.pickups) pickups, \(m.captures) captures, \(m.rawFiles) raw files")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    var summary: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("What will change").font(.headline)
            row("plus.circle.fill", .green, plan.newPickups.count, "new pickup", "added from the backup")
            row("waveform.badge.plus", .green, plan.newCaptures.count, "new capture", "added, with their raw files")
            row("square.stack.3d.up", .green, plan.newBatches.count, "new batch", "added, with its results", plural: "es")
            row("square.stack.3d.up", .green, plan.updatedBatches.count, "batch", "replaced: the backup has more measurements", plural: "es")
            row("exclamationmark.triangle.fill", .orange, plan.conflicts.count, "pickup", "edited differently: choose below")
            row("trash.circle", .secondary, plan.deletedHere.count, "capture", "you deleted here: stays deleted unless you tick Restore")
            row("list.bullet", .secondary, plan.newDropdownValues, "dropdown value", "added to your lists")
            row("doc.text", .secondary, plan.newReportSpecs, "report record", "added")
            row("checkmark.circle", .secondary, plan.identicalPickups, "pickup", "already identical: no change")
            row("lock.circle", .secondary, plan.onlyInLibrary, "pickup", "only in your library: kept")
        }
    }

    @ViewBuilder func row(_ icon: String, _ color: Color, _ n: Int, _ noun: String, _ text: String, plural: String = "s") -> some View {
        if n > 0 {
            Label {
                Text("**\(n)** \(noun)\(n == 1 ? "" : plural) \(text)")
            } icon: { Image(systemName: icon).foregroundStyle(color) }
            .font(.callout)
        }
    }

    var conflicts: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Conflicts").font(.headline)
                Spacer()
                Text("Set all:").font(.caption).foregroundStyle(.secondary)
                Button("Keep mine") { for c in plan.conflicts { choices[c.id] = .keepMine } }
                    .help(Tips.backupsKeepAllMine)
                Button("Use backup") { for c in plan.conflicts { choices[c.id] = .useBackup } }
                    .help(Tips.backupsUseAllBackup)
                Button("Newest wins") { for c in plan.conflicts { choices[c.id] = c.backupIsNewer ? .useBackup : .keepMine } }
                    .help(Tips.backupsNewestWins)
            }
            .controlSize(.small)
            Text("The same pickup was edited in both places. Measured values can't differ, so these are your own details. The whole pickup record comes from the copy you choose.")
                .font(.caption).foregroundStyle(.secondary)
            ForEach(plan.conflicts) { c in conflictCard(c) }
        }
    }

    func conflictCard(_ c: PickupConflict) -> some View {
        let choice = choices[c.id] ?? .keepMine
        let open = expanded.contains(c.id) || plan.conflicts.count <= 3
        return VStack(alignment: .leading, spacing: 8) {
            HStack {
                Button {
                    if expanded.contains(c.id) { expanded.remove(c.id) } else { expanded.insert(c.id) }
                } label: {
                    Image(systemName: open ? "chevron.down" : "chevron.right").frame(width: 12)
                }
                .buttonStyle(.plain)
                .disabled(plan.conflicts.count <= 3)
                .help(Tips.backupsExpand)
                Text(c.mine.name).fontWeight(.semibold)
                Text("· \(c.changes.count) difference\(c.changes.count == 1 ? "" : "s")").font(.caption).foregroundStyle(.secondary)
                Text(c.backupIsNewer ? "backup is newer" : "yours is newer")
                    .font(.caption2.weight(.medium))
                    .padding(.horizontal, 6).padding(.vertical, 2)
                    .background(.quaternary, in: Capsule())
                Spacer()
                Picker("", selection: Binding(get: { choice }, set: { choices[c.id] = $0 })) {
                    ForEach(MergeChoice.allCases, id: \.self) { Text($0.label).tag($0) }
                }
                .pickerStyle(.segmented).labelsHidden().frame(width: 200)
                .help(Tips.backupsConflictChoice)
            }
            if open {
                Grid(alignment: .leading, horizontalSpacing: 14, verticalSpacing: 4) {
                    GridRow {
                        Text("").gridColumnAlignment(.leading)
                        Text("Your library (changed \(Fmt.date(c.mine.updatedAt)))").font(.caption2).foregroundStyle(.secondary)
                        Text("Backup (changed \(Fmt.date(c.backup.updatedAt)))").font(.caption2).foregroundStyle(.secondary)
                    }
                    ForEach(c.changes) { ch in
                        GridRow {
                            Text(fieldLabel(ch.field)).font(.caption).foregroundStyle(.secondary)
                            value(ch.mine, chosen: choice == .keepMine)
                            value(ch.backup, chosen: choice == .useBackup)
                        }
                    }
                }
                .padding(.leading, 20)
            }
        }
        .padding(10)
        .background(.background.secondary, in: RoundedRectangle(cornerRadius: 8))
    }

    func value(_ s: String, chosen: Bool) -> some View {
        Text(s.isEmpty ? "(blank)" : s)
            .font(.caption)
            .lineLimit(3)
            .foregroundStyle(chosen ? Theme.gold : .secondary)
            .fontWeight(chosen ? .medium : .regular)
            .strikethrough(!chosen, color: .secondary.opacity(0.5))
            .frame(maxWidth: 260, alignment: .leading)
    }

    func fieldLabel(_ id: String) -> String {
        model.library.options.lists.first { $0.id == id }?.label ?? id
    }

    var deleted: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text("Deleted from this library").font(.headline)
                Spacer()
                Button(restore.count == plan.deletedHere.count ? "Restore none" : "Restore all") {
                    restore = restore.count == plan.deletedHere.count ? [] : Set(plan.deletedHere.map(\.id))
                }
                .controlSize(.small)
                .help(Tips.backupsRestoreAll)
            }
            Text("These captures are in the backup but you deleted them here. They stay deleted unless you tick them.")
                .font(.caption).foregroundStyle(.secondary)
            ForEach(plan.deletedHere) { c in
                Toggle(isOn: Binding(get: { restore.contains(c.id) }, set: { if $0 { restore.insert(c.id) } else { restore.remove(c.id) } })) {
                    Text("Restore **\(c.name)**").font(.callout)
                    + Text("  \(c.fileName) · v\(c.version)").font(.caption).foregroundStyle(.secondary)
                }
                .toggleStyle(.checkbox)
                .help(Tips.backupsRestore)
            }
        }
    }

    var newPickups: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("New pickups").font(.headline)
            Text(plan.newPickups.map(\.name).joined(separator: ", ")).font(.callout).foregroundStyle(.secondary)
        }
    }

    var footer: some View {
        HStack {
            Label("A snapshot of your library is taken first, so Settings → Maintenance → Restore can undo this.", systemImage: "clock.arrow.circlepath")
                .font(.caption).foregroundStyle(.secondary)
            Spacer()
            Button("Cancel", role: .cancel) { model.cancelBackupImport() }
                .keyboardShortcut(.cancelAction)
            Button("Import") { Task { await model.applyBackupImport(session, choices: choices, restore: restore) } }
                .keyboardShortcut(.defaultAction)
                .disabled(model.backupBusy)
                .help(Tips.backupsImport)
        }
    }
}
