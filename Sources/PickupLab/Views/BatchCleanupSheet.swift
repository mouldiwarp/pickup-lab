import PickupLabCore
import SwiftUI

/// Tidies away batches that are finished with: their files on the Tonefinder, their pickups in the library, or both.
/// Opened for one batch from its summary, or for several from Previous batches.
struct BatchCleanupSheet: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    /// The batches to choose from. With only one there's no list.
    var batches: [BatchView]

    @State private var chosen: Set<String> = []
    @State private var listing: [DeviceFile]?
    @State private var deviceProblem: String?
    /// The files found, and the batches they were found for: they're never used for another choice of batches.
    @State private var found: (ids: Set<String>, verified: [DeviceFile], unverified: [String]) = ([], [], [])
    @State private var fromDevice = true
    @State private var choice = BatchCleanup.LibraryChoice.leave
    @State private var trashRaw = false
    @State private var working = false
    @State private var failures: [DeviceDeleteResult] = []

    var ids: Set<String> { batches.count == 1 ? Set(batches.map(\.id)) : chosen }
    var files: (verified: [DeviceFile], unverified: [String]) { found.ids == ids ? (found.verified, found.unverified) : ([], []) }

    /// Still finding out what's on the Tonefinder. Deleting pickups now could leave their files stuck there.
    var looking: Bool { deviceProblem == nil && (listing == nil || found.ids != ids) }

    var body: some View {
        let plan = BatchCleanup(ids, in: model.library)
        let deletesFiles = fromDevice && !files.verified.isEmpty
        let deletesLibrary = choice == .everything ? !plan.batchIds.isEmpty : choice == .pickups && !plan.pickups.isEmpty
        VStack(alignment: .leading, spacing: 14) {
            Label(batches.count == 1 ? "Clean up \(batches[0].title)" : "Clean up batches", systemImage: "trash").font(.headline)
            if batches.count > 1 { batchList }
            device(plan)
            library(plan)
            if deletesFiles || deletesLibrary { names(plan, files: deletesFiles, library: deletesLibrary) }
            if !failures.isEmpty {
                VStack(alignment: .leading, spacing: 3) {
                    Text("Some files weren't deleted from the Tonefinder, so nothing in your library was changed. You can try again.")
                    ForEach(failures.prefix(4), id: \.name) { Text("\($0.name): \($0.message)").font(.caption) }
                }
                .foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true)
            }
            HStack {
                if working { ProgressView().controlSize(.small); Text(deletesFiles ? "Deleting. Keep the Tonefinder on…" : "Deleting…").font(.callout).foregroundStyle(.secondary) }
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Clean up", role: .destructive) { run(plan, files: deletesFiles ? files.verified : []) }
                    .disabled(!(deletesFiles || deletesLibrary) || looking || model.measuring)
            }
            .disabled(working)
        }
        .padding(20)
        .frame(width: 540)
        .interactiveDismissDisabled(working)
        .task { await look() }
        .task(id: chosen) { await match() }
    }

    var batchList: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text("Batches").font(.callout.weight(.semibold))
                Spacer()
                Button(chosen.count == batches.count ? "Select none" : "Select all") {
                    chosen = chosen.count == batches.count ? [] : Set(batches.map(\.id))
                }
                .controlSize(.small)
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 5) {
                    ForEach(batches) { b in
                        Toggle(isOn: Binding(get: { chosen.contains(b.id) }, set: { if $0 { chosen.insert(b.id) } else { chosen.remove(b.id) } })) {
                            Text(b.title) + Text("   \(Fmt.date(b.batch.startedAt)) · \(b.countText)").foregroundStyle(.secondary)
                        }
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(maxHeight: 130)
            .fixedSize(horizontal: false, vertical: batches.count < 6)
        }
        .disabled(working)
    }

    func device(_ plan: BatchCleanup) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("On the Tonefinder").font(.callout.weight(.semibold))
            if let deviceProblem {
                HStack {
                    Text(deviceProblem).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true)
                    Spacer()
                    Button("Try again") { Task { await look() } }.controlSize(.small)
                }
            } else if looking {
                HStack { ProgressView().controlSize(.small); Text("Looking for the files…").foregroundStyle(.secondary) }
            } else if files.verified.isEmpty && files.unverified.isEmpty {
                Text(plan.batchIds.isEmpty ? "Choose a batch." : "None of its files are there.").foregroundStyle(.secondary)
            } else {
                Toggle("Delete \(files.verified.count) file\(files.verified.count == 1 ? "" : "s")", isOn: $fromDevice)
                    .disabled(files.verified.isEmpty).help(Tips.batchCleanupDevice)
                if !files.unverified.isEmpty {
                    caption("\(files.unverified.count) more will stay: there's no verified copy of \(files.unverified.count == 1 ? "it" : "them") in your library.", warn: true)
                }
            }
        }
        .font(.callout)
        .disabled(working)
    }

    func library(_ plan: BatchCleanup) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("In your library").font(.callout.weight(.semibold))
            Picker("In your library", selection: $choice) {
                Text("Leave everything").tag(BatchCleanup.LibraryChoice.leave)
                Text("Delete the pickups (\(plan.pickups.count)), keep the results").tag(BatchCleanup.LibraryChoice.pickups)
                Text("Delete the pickups (\(plan.pickups.count)) and the results").tag(BatchCleanup.LibraryChoice.everything)
            }
            .pickerStyle(.radioGroup).labelsHidden().help(Tips.batchCleanupLibrary)
            if choice != .leave {
                Toggle("Also move the raw backup files to the Trash", isOn: $trashRaw).help(Tips.hiddenRemoveRawFiles).padding(.top, 4)
                caption("Your library is backed up first, so you can undo this from Settings > Maintenance > Restore"
                        + (trashRaw ? ", as long as the raw files are still in the Trash to put back." : "."))
                if !fromDevice || deviceProblem != nil, files.verified.count > 0 || deviceProblem != nil {
                    caption("Any files left on the Tonefinder can't be deleted from Pickup Lab once their pickups are gone.", warn: true)
                }
                if !plan.kept.isEmpty {
                    caption("Staying in your library: " + plan.kept.prefix(4).map { "\($0.name) (\($0.reason))" }.joined(separator: ", ")
                            + (plan.kept.count > 4 ? " and \(plan.kept.count - 4) more" : "") + ".", warn: true)
                }
            }
        }
        .font(.callout)
        .disabled(working)
    }

    /// Exactly what goes, by name.
    func names(_ plan: BatchCleanup, files deletesFiles: Bool, library deletesLibrary: Bool) -> some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 2) {
                if deletesFiles { ForEach(files.verified, id: \.name) { Text("Tonefinder  \($0.name)") } }
                if deletesLibrary {
                    ForEach(plan.pickups) { Text("Library     \($0.name)") }
                    if choice == .everything { ForEach(plan.batchIds, id: \.self) { Text("Results     \($0)") } }
                }
            }
            .font(.callout.monospaced())
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(8)
        }
        .frame(height: 120)
        .background(.secondary.opacity(0.08), in: RoundedRectangle(cornerRadius: 6))
    }

    func caption(_ s: String, warn: Bool = false) -> some View {
        Text(s).font(.caption).foregroundStyle(warn ? Color.orange : .secondary).fixedSize(horizontal: false, vertical: true)
    }

    func look() async {
        listing = nil
        deviceProblem = nil
        do { listing = try await model.listDevice() } catch { deviceProblem = "Couldn't look on the Tonefinder: \(error.localizedDescription)" }
        await match()
    }

    func match() async {
        let ids = ids
        let f = await model.store.deviceFiles(of: BatchCleanup(ids, in: model.library).captureIds, in: listing ?? [])
        if !Task.isCancelled { found = (ids, f.verified, f.unverified) }
    }

    func run(_ plan: BatchCleanup, files: [DeviceFile]) {
        working = true
        failures = []
        Task {
            failures = await model.cleanUp(plan, files: files, choice: choice, trashRaw: choice != .leave && trashRaw)
            working = false
            if failures.isEmpty { dismiss() } else { await look() }
        }
    }
}
