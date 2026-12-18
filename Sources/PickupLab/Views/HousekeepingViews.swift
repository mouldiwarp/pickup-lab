import PickupLabCore
import SwiftUI

// MARK: - Hidden & Archived

/// Pickups taken out of the library. Hidden = put aside for now; Archived = retired for good.
/// Nothing here deletes data: captures and raw files are always kept.
struct HiddenArchivedView: View {
    @Environment(AppModel.self) private var model
    @State private var filter: Filter = .all
    @State private var selection = Set<String>()
    @State private var deleting: [PickupView] = []
    @State private var sortOrder = [KeyPathComparator(\PickupView[sortKey: "name"])]

    enum Filter: String, CaseIterable, Identifiable {
        case all, hidden, archived
        var id: String { rawValue }
        var label: String { self == .all ? "All" : rawValue.capitalized }
    }

    var rows: [PickupView] {
        model.library.allViews.filter { v in
            switch filter {
            case .all: !v.pickup.isVisible
            case .hidden: v.pickup.effectiveStatus == .hidden
            case .archived: v.pickup.effectiveStatus == .archived
            }
        }
        .sorted(using: sortOrder) { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    var body: some View {
        let rows = rows
        VStack(spacing: 0) {
            HStack {
                Picker("Show", selection: $filter) { ForEach(Filter.allCases) { Text($0.label).tag($0) } }
                    .pickerStyle(.segmented).labelsHidden().frame(width: 260)
                samplesMenu
                Spacer()
                let ids = Array(selection.filter { id in rows.contains { $0.id == id } })
                // Built-in samples can't be hidden or deleted: those actions apply to the user's own pickups only.
                let own = ids.filter { !SampleLibrary.isSample($0) }
                Button("Back to library") { act(.active, ids) }.disabled(ids.isEmpty).help(Tips.hiddenUnhide)
                Button("Hide") { act(.hidden, own) }.disabled(own.isEmpty).help(Tips.hiddenHide)
                Button("Archive") { act(.archived, ids) }.disabled(ids.isEmpty).help(Tips.hiddenArchive)
                Button(role: .destructive) {
                    deleting = rows.filter { own.contains($0.id) }
                } label: { Label("Delete from library…", systemImage: "trash") }
                    .disabled(own.isEmpty)
                    .help(Tips.hiddenDelete)
            }
            .padding(12)
            Divider()
            if rows.isEmpty {
                EmptyHint(title: filter == .all ? "Nothing hidden or archived" : "No \(filter.rawValue) pickups",
                          message: "Hide or archive pickups from a library card's right-click menu, the pickup page, or the Device Files page. They come back here.",
                          icon: "eye.slash")
            } else {
                Table(rows, selection: $selection, sortOrder: $sortOrder) {
                    TableColumn("Pickup", value: \PickupView[sortKey: "name"]) { v in
                        HStack(spacing: 6) {
                            Text(v.name).fontWeight(.medium)
                            if v.isSample { SampleBadge().help(Tips.hiddenSampleRow) }
                            if v.hasInGuitar { InGuitarBadge(compact: true) }
                        }
                    }
                    TableColumn("Status", value: \PickupView[sortKey: "status"]) { v in StatusChip(status: v.pickup.effectiveStatus) }.width(90)
                    TableColumn("Type", value: \PickupView[sortKey: "type"]) { v in Text([v.field("pickupType"), v.field("position")].filter { !$0.isEmpty }.joined(separator: " · ")) }
                    TableColumn("Captures", value: \PickupView[sortKey: "captures"]) { v in Text(v.captures.map(\.fileName).joined(separator: ", ")).lineLimit(1).help(v.captures.map(\.fileName).joined(separator: "\n")) }
                    TableColumn("Changed", value: \PickupView[sortKey: "changed"]) { v in Text(Fmt.date(v.pickup.updatedAt)) }.width(140)
                    TableColumn("") { v in
                        HStack {
                            Button("Open") { model.section = .library; model.selectedPickup = v.id }
                            Menu("Set") {
                                Button(v.pickup.effectiveStatus == .archived ? "Unarchive (back to library)" : "Unhide (back to library)") { act(.active, [v.id]) }
                                if !v.isSample {
                                    Button("Hide") { act(.hidden, [v.id]) }.disabled(v.pickup.effectiveStatus == .hidden)
                                    Button("Archive") { act(.archived, [v.id]) }.disabled(v.pickup.effectiveStatus == .archived)
                                    Divider()
                                    Button("Delete from library…", role: .destructive) { deleting = [v] }
                                }
                            }
                            .fixedSize()
                            .help(Tips.hiddenSet)
                        }
                        .controlSize(.small)
                    }
                    .width(130)
                }
                .contextMenu(forSelectionType: String.self) { ids in
                    let own = ids.filter { !SampleLibrary.isSample($0) }
                    Button("Back to library") { act(.active, Array(ids)) }
                    Button("Hide") { act(.hidden, Array(own)) }.disabled(own.isEmpty)
                    Button("Archive") { act(.archived, Array(ids)) }
                    Divider()
                    Button("Delete from library…", role: .destructive) { deleting = rows.filter { own.contains($0.id) } }.disabled(own.isEmpty)
                } primaryAction: { ids in
                    if let id = ids.first { model.section = .library; model.selectedPickup = id }
                }
            }
            Divider()
            Text("Hidden and archived pickups are left out of the library, compare, explore tools and reports. Their captures and raw backups are kept, and a later sync will not bring them back. To remove a pickup for good, hide it first, then use Delete from library. Built-in samples can be archived and brought back, but not deleted, and archived samples aren't counted on the sidebar.")
                .font(.caption).foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(10)
        }
        .navigationTitle("Hidden & Archived")
        .sheet(isPresented: Binding(get: { !deleting.isEmpty }, set: { if !$0 { deleting = [] } })) {
            LibraryDeleteSheet(pickups: deleting) { trashRaw in
                let ids = deleting.map(\.id)
                deleting = []
                Task { await model.deleteFromLibrary(ids, trashRaw: trashRaw); selection.subtract(ids) }
            } cancel: { deleting = [] }
        }
    }

    /// Archive or bring back every built-in sample at once.
    @ViewBuilder var samplesMenu: some View {
        let samples = model.library.allViews.filter(\.isSample)
        let active = samples.filter(\.pickup.isVisible).map(\.id)
        let archived = samples.filter { !$0.pickup.isVisible }.map(\.id)
        if !samples.isEmpty {
            Menu("Samples") {
                Button("Archive all samples (\(active.count))") { act(.archived, active) }
                    .disabled(active.isEmpty).help(Tips.hiddenArchiveSamples)
                Button("Restore samples (\(archived.count))") { act(.active, archived) }
                    .disabled(archived.isEmpty).help(Tips.hiddenRestoreSamples)
            }
            .fixedSize()
            .help(Tips.hiddenArchiveSamples)
        }
    }

    func act(_ s: PickupStatus, _ ids: [String]) {
        Task { await model.setStatus(s, ids); selection.subtract(ids) }
    }
}

struct LibraryDeleteSheet: View {
    var pickups: [PickupView]
    var confirm: (Bool) -> Void
    var cancel: () -> Void
    @State private var trashRaw = false

    var body: some View {
        let captures = pickups.reduce(0) { $0 + $1.captures.count }
        VStack(alignment: .leading, spacing: 12) {
            Label("Delete \(pickups.count) pickup\(pickups.count == 1 ? "" : "s") from the library?", systemImage: "trash")
                .font(.headline)
            Text("Removes \(pickups.count == 1 ? "this pickup" : "these pickups"), \(captures) capture\(captures == 1 ? "" : "s"), notes and construction details from Pickup Lab. A backup is taken first, so you can undo this from Settings > Maintenance > Restore. Files on the Tonefinder are not touched, and a later sync won't bring these back.")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(pickups) { v in
                        Text("\(v.name)  ·  " + v.captures.map(\.fileName).joined(separator: ", ")).font(.callout.monospaced())
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(maxHeight: 160)
            Toggle("Also move the raw backup files to the Trash", isOn: $trashRaw)
                .help(Tips.hiddenRemoveRawFiles)
            Text(trashRaw ? "The raw .txt files go to the macOS Trash and can be put back until you empty it."
                          : "Raw backup files stay in the data folder (recommended), so Import can bring a capture back later.")
                .font(.caption).foregroundStyle(.secondary)
            HStack {
                Spacer()
                Button("Cancel", role: .cancel, action: cancel).keyboardShortcut(.cancelAction)
                Button("Delete from library", role: .destructive) { confirm(trashRaw) }
            }
        }
        .padding(20)
        .frame(width: 480)
    }
}

struct StatusChip: View {
    var status: PickupStatus
    var body: some View {
        Text(status.label)
            .font(.caption2.weight(.semibold))
            .padding(.horizontal, 6).padding(.vertical, 2)
            .foregroundStyle(status == .archived ? Color.secondary : Theme.gold)
            .background((status == .archived ? Color.secondary : Theme.gold).opacity(0.15), in: Capsule())
    }
}

/// Right-click menu items for a pickup (library cards, pickup page).
struct PickupStatusMenu: View {
    @Environment(AppModel.self) private var model
    var view: PickupView
    var body: some View {
        let s = view.pickup.effectiveStatus
        if view.isSample {
            // Built-in samples can only be archived or brought back.
            if s == .active { Button("Archive") { Task { await model.setStatus(.archived, [view.id]) } } }
            else { Button("Unarchive (back to library)") { Task { await model.setStatus(.active, [view.id]) } } }
        } else {
            if s != .active { Button(s == .archived ? "Unarchive (back to library)" : "Unhide (back to library)") { Task { await model.setStatus(.active, [view.id]) } } }
            if s != .hidden { Button("Hide from library") { Task { await model.setStatus(.hidden, [view.id]) } } }
            if s != .archived { Button("Archive") { Task { await model.setStatus(.archived, [view.id]) } } }
        }
    }
}

// MARK: - Device files

/// Files on the Tonefinder, with local backup status. Lets you delete files from the device
/// (only once a verified local copy exists) and hide or archive the matching records.
struct DeviceFilesView: View {
    @Environment(AppModel.self) private var model
    @State private var selection = Set<String>()
    @State private var confirming: [DeviceFile] = []
    @State private var markAfter: MarkAfter = .hidden
    @State private var results: [DeviceDeleteResult] = []
    @State private var sortOrder = [KeyPathComparator(\Row[key: "name"])]

    enum MarkAfter: String, CaseIterable, Identifiable {
        case none, hidden, archived
        var id: String { rawValue }
        var label: String { self == .none ? "Leave in library" : self == .hidden ? "Hide in library" : "Archive in library" }
        var status: PickupStatus? { self == .none ? nil : self == .hidden ? .hidden : .archived }
    }

    struct Row: Identifiable {
        var file: DeviceFile
        var backedUp: Bool
        var view: PickupView?
        var id: String { file.name }

        nonisolated subscript(key key: String) -> SortValue {
            switch key {
            case "size": .number(Double(file.size))
            case "backup": .number(backedUp ? 1 : 0)
            case "record": SortValue(view?.name)
            default: SortValue(file.name)
            }
        }
    }

    var rows: [Row] {
        model.deviceFiles.map { f in
            Row(file: f, backedUp: model.verifiedBackups.contains(f.name),
                view: model.library.viewForDeviceFile(f.name, index: model.deviceIndex))
        }
        .sorted(using: sortOrder) { $0.file.name.localizedStandardCompare($1.file.name) == .orderedAscending }
    }

    var body: some View {
        let rows = rows
        let chosen = rows.filter { selection.contains($0.id) }
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                Text(model.deviceConfigured ? model.config.deviceBaseDescription : "No device set").font(.callout.weight(.medium))
                if model.deviceBusy { ProgressView().controlSize(.small) }
                Text("\(rows.count) files").foregroundStyle(.secondary).font(.caption)
                Spacer()
                Button { Task { await model.refreshDeviceFiles() } } label: { Label("Refresh", systemImage: "arrow.clockwise") }
                    .disabled(model.deviceBusy)
                    .help(Tips.deviceFilesRefresh)
                Button("Hide records") { mark(.hidden, chosen) }.disabled(chosen.allSatisfy { $0.view == nil })
                    .help(Tips.deviceFilesHideRecords)
                Button("Archive records") { mark(.archived, chosen) }.disabled(chosen.allSatisfy { $0.view == nil })
                    .help(Tips.deviceFilesArchiveRecords)
                Button(role: .destructive) {
                    confirming = chosen.map(\.file)
                } label: { Label("Delete from device…", systemImage: "trash") }
                    .disabled(chosen.isEmpty || model.deviceBusy)
                    .help(Tips.deviceFilesDelete)
            }
            .padding(12)
            Divider()
            if let err = model.deviceFilesError {
                EmptyHint(title: "Device not reachable", message: err, icon: "wifi.slash")
            } else if rows.isEmpty && !model.deviceBusy {
                EmptyHint(title: "No files on the device", message: "Press Refresh to list the Tonefinder's captures.", icon: "externaldrive")
            } else {
                Table(rows, selection: $selection, sortOrder: $sortOrder) {
                    TableColumn("File on device", value: \Row[key: "name"]) { r in Text(r.file.name).fontWeight(.medium) }
                    TableColumn("Size", value: \Row[key: "size"]) { r in Text("\(r.file.size) B").monospacedDigit().foregroundStyle(.secondary) }.width(70)
                    TableColumn("Local backup", value: \Row[key: "backup"]) { r in
                        if r.backedUp {
                            Label("Verified", systemImage: "checkmark.seal.fill").foregroundStyle(Theme.ok)
                                .help(Tips.deviceFilesVerified)
                        } else {
                            Label("Not synced", systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
                                .help(Tips.deviceFilesNotSynced)
                        }
                    }
                    .width(110)
                    TableColumn("Pickup record", value: \Row[key: "record"]) { r in
                        if let v = r.view {
                            HStack(spacing: 6) {
                                Text(v.name)
                                if v.pickup.effectiveStatus != .active { StatusChip(status: v.pickup.effectiveStatus) }
                            }
                        } else {
                            Text("—").foregroundStyle(.secondary)
                        }
                    }
                }
            }
            if !results.isEmpty {
                Divider()
                VStack(alignment: .leading, spacing: 3) {
                    ForEach(results, id: \.name) { r in
                        Label("\(r.name): \(r.message)", systemImage: r.ok ? "checkmark.circle" : "xmark.octagon")
                            .foregroundStyle(r.ok ? Color.primary : Color.orange).font(.caption)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(10)
            }
            Divider()
            Text("Deleting removes the file from the Tonefinder only. Your raw backup, the processed capture and any notes stay on this Mac. A file is only deleted once its local copy has been checked byte for byte.")
                .font(.caption).foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(10)
        }
        .navigationTitle("Device Files")
        .task { await model.refreshDeviceFiles() }
        .sheet(isPresented: Binding(get: { !confirming.isEmpty }, set: { if !$0 { confirming = [] } })) {
            DeleteConfirmSheet(files: confirming, backedUp: model.verifiedBackups, markAfter: $markAfter) {
                let files = confirming.filter { model.verifiedBackups.contains($0.name) }
                confirming = []
                Task {
                    results = await model.deleteFromDevice(files, thenMark: markAfter.status)
                    selection.removeAll()
                }
            } cancel: { confirming = [] }
        }
    }

    func mark(_ s: PickupStatus, _ chosen: [Row]) {
        let ids = Array(Set(chosen.compactMap { $0.view?.id }))
        Task { await model.setStatus(s, ids) }
    }
}

struct DeleteConfirmSheet: View {
    var files: [DeviceFile]
    var backedUp: Set<String>
    @Binding var markAfter: DeviceFilesView.MarkAfter
    var confirm: () -> Void
    var cancel: () -> Void

    var body: some View {
        let ok = files.filter { backedUp.contains($0.name) }
        let skipped = files.filter { !backedUp.contains($0.name) }
        VStack(alignment: .leading, spacing: 12) {
            Label("Delete \(ok.count) file\(ok.count == 1 ? "" : "s") from the Tonefinder?", systemImage: "trash")
                .font(.headline)
            Text("This can't be undone on the device. Local backups are kept, so the captures stay in Pickup Lab.")
                .font(.callout).foregroundStyle(.secondary)
            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(ok, id: \.name) { Text($0.name).font(.callout.monospaced()) }
                    ForEach(skipped, id: \.name) { f in
                        Text("\(f.name)  (skipped: no verified backup)").font(.callout.monospaced()).foregroundStyle(.orange)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(maxHeight: 180)
            Picker("Then", selection: $markAfter) { ForEach(DeviceFilesView.MarkAfter.allCases) { Text($0.label).tag($0) } }
                .frame(width: 280)
                .help(Tips.deviceFilesThen)
            HStack {
                Spacer()
                Button("Cancel", role: .cancel, action: cancel).keyboardShortcut(.cancelAction)
                Button("Delete from device", role: .destructive, action: confirm).disabled(ok.isEmpty)
            }
        }
        .padding(20)
        .frame(width: 460)
    }
}
