import PickupLabCore
import SwiftUI

struct PickupDetailView: View {
    @Environment(AppModel.self) private var model
    var view: PickupView
    @State private var draft: Pickup?
    @State private var showUnloaded = true
    @AppStorage(ResponseScale.storageKey) private var scale: ResponseScale = .standard
    @AppStorage("pickup.toneDnaExpanded") private var dnaExpanded = true
    @State private var askingStatus = false
    @State private var askingResync = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                header
                if view.isSample { sampleBanner }
                // Measured data first; Tone DNA is a smaller, collapsible section after the measurements.
                GroupBox("Frequency response") {
                    VStack(alignment: .leading) {
                        BodePlot(series: BodeSeries.forView(view, color: Theme.gold, includeUnloaded: showUnloaded),
                                 fMin: Library.pickupChartMinHz, yDomain: scale.range(model.library))
                            .frame(height: 300)
                        // On a wrapper so the tooltip still shows while the toggle is disabled.
                        HStack {
                            HStack { Toggle("Show unloaded", isOn: $showUnloaded).controlSize(.small).disabled(view.bench?.hasUnloaded != true) }
                                .contentShape(Rectangle())
                                .help(Tips.pickupShowUnloaded)
                            Spacer()
                            HStack(spacing: 6) {
                                Text("dB range").font(.system(size: NSFont.smallSystemFontSize))
                                Picker("dB range", selection: $scale) { ForEach(ResponseScale.allCases) { Text($0.label).tag($0) } }
                                    .labelsHidden().pickerStyle(.menu).controlSize(.small).fixedSize()
                            }
                            .help(Tips.pickupDbRange)
                        }
                    }
                }
                captureSections
                toneDna
                ConstructionEditor(view: view)
                history
            }
            .padding(20)
        }
        .navigationTitle(view.name)
        .toolbar {
            ToolbarItemGroup {
                Button { model.toggleCompare(view.id) } label: {
                    Label(model.compareIds.contains(view.id) ? "In Compare" : "Add to Compare", systemImage: "chart.xyaxis.line")
                }
                .help(Tips.libraryCompareToggle)
                Button { model.toggleReport(view.id) } label: {
                    Label(model.reportIds.contains(view.id) ? "In Report" : "Add to Report", systemImage: "doc.richtext")
                }
                .help(Tips.libraryReportToggle)
                Button { model.section = .similar; SimilarView.pending = view.id } label: {
                    Label("Find similar", systemImage: "point.3.connected.trianglepath.dotted")
                }
                .help(Tips.pickupFindSimilar)
                if !view.isSample {
                    Button { model.openLabels(pickup: view.id) } label: { Label("Label", systemImage: "qrcode") }.help(Tips.labelsFromPickup)
                }
                if view.isSample {
                    Button { setStatus(view.pickup.isVisible ? .archived : .active) } label: {
                        Label(view.pickup.isVisible ? "Archive" : "Unarchive", systemImage: "archivebox")
                    }
                    .help(view.pickup.isVisible ? Tips.pickupSampleArchive : Tips.pickupSampleUnarchive)
                } else {
                    Button { askingStatus = true } label: {
                        Label(view.pickup.isVisible ? "Hide or archive" : view.pickup.effectiveStatus.label, systemImage: "eye.slash")
                    }
                    .help(view.pickup.isVisible ? Tips.pickupArchiveMenu : Tips.pickupStatusMenu)
                }
            }
        }
        .confirmationDialog(statusTitle, isPresented: $askingStatus, titleVisibility: .visible) {
            let s = view.pickup.effectiveStatus
            if s != .archived { Button("Archive") { setStatus(.archived) } }
            if s != .hidden { Button("Hide from library") { setStatus(.hidden) } }
            if s != .active { Button(s == .archived ? "Unarchive (back to library)" : "Unhide (back to library)") { setStatus(.active) } }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("Archive retires a pickup for good, for example one you've re-tested under a new name. Hide puts it aside for now. "
                 + "Either way it leaves the library, Compare, the explore tools and reports, its captures and raw files are kept, "
                 + "and a later sync won't bring it back. You can undo it from Hidden & Archived.")
        }
    }

    private var statusTitle: String {
        view.pickup.isVisible ? "Archive or hide \(view.name)?" : "\(view.name) is \(view.pickup.effectiveStatus.label.lowercased())"
    }

    private func setStatus(_ s: PickupStatus) {
        Task { await model.setStatus(s, [view.id]) }
    }

    var header: some View {
        HStack(alignment: .top) {
            VStack(alignment: .leading, spacing: 4) {
                HStack {
                    Text(view.name).font(.largeTitle.weight(.semibold))
                    if view.isSample { SampleBadge() }
                    if view.hasInGuitar { InGuitarBadge() }
                }
                let sub = [view.field("pickupType"), view.field("position"), view.field("magnetType"), view.field("wireAWG"),
                           view.pickup.maker, view.pickup.model].filter { !$0.isEmpty }
                Text(sub.joined(separator: " · ")).foregroundStyle(.secondary)
                if let b = model.library.batchOfPickup[view.id].flatMap({ model.library.batch($0) }) {
                    Button { model.openBatch(b.id) } label: {
                        Label("Batch \(b.title), \(Fmt.day(b.batch.startedAt))", systemImage: "square.stack.3d.up")
                    }
                    .buttonStyle(.link)
                    .help(Tips.batchFromPickup)
                }
            }
            Spacer()
            if view.isSample {
                Button { setStatus(view.pickup.isVisible ? .archived : .active) } label: {
                    Label(view.pickup.isVisible ? "Archive" : "Unarchive (back to library)", systemImage: "archivebox")
                }
                .help(view.pickup.isVisible ? Tips.pickupSampleArchive : Tips.pickupSampleUnarchive)
            } else if view.pickup.isVisible {
                Button { askingStatus = true } label: { Label("Hide or archive…", systemImage: "archivebox") }
                    .help(Tips.pickupArchiveMenu)
            } else {
                Button { askingStatus = true } label: { Label(view.pickup.effectiveStatus.label + "…", systemImage: "eye.slash") }
                    .help(Tips.pickupStatusMenu)
            }
        }
    }

    var sampleBanner: some View {
        Label {
            Text("Sample data").bold()
                + Text(" from the Tonefinder reference library, built into Pickup Lab. It's read-only: compare against it, "
                       + "find similar pickups and add it to reports, or archive it to take it out of your library.")
        } icon: {
            Image(systemName: "books.vertical").foregroundStyle(Color.purple)
        }
        .font(.callout)
        .padding(10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Color.purple.opacity(0.08), in: RoundedRectangle(cornerRadius: 8))
    }

    /// Tone DNA, compact and collapsible: radar and bars side by side. Collapsed, it keeps a one-line summary.
    var toneDna: some View {
        // Not a GroupBox label: collapsed, the heading stands alone with no empty box under it.
        VStack(alignment: .leading, spacing: 6) {
            Button { withAnimation(.snappy(duration: 0.2)) { dnaExpanded.toggle() } } label: {
                HStack(spacing: 6) {
                    Image(systemName: "chevron.right")
                        .font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                        .rotationEffect(.degrees(dnaExpanded ? 90 : 0))
                    Text("Tone DNA").font(.headline)
                    DnaSourceBadge(source: view.dnaSource, showDevice: true)
                    if !dnaExpanded {
                        Text(DnaAxis.allCases.map { "\($0.label) \(Int(view.dna[$0].rounded()))" }.joined(separator: " · "))
                            .font(.caption.monospacedDigit()).foregroundStyle(.secondary).lineLimit(1)
                    }
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(Tips.pickupToneDnaToggle)
            .padding(.leading, 4)
            if dnaExpanded {
                GroupBox {
                    HStack(alignment: .center, spacing: 20) {
                        DnaRadar(entries: [.init(id: view.id, dna: view.dna, color: Theme.gold, dashed: view.dnaSource == .estimated)])
                            .frame(width: 280, height: 180)
                        VStack(alignment: .leading, spacing: 8) {
                            DnaBars(dna: view.dna)
                            DnaSourceNote(estimated: view.dnaSource == .estimated)
                        }
                        .frame(maxWidth: 340)
                        Spacer(minLength: 0)
                    }
                }
            }
        }
    }

    @ViewBuilder var captureSections: some View {
        ForEach([view.bench, view.inGuitar].compactMap { $0 }) { c in
            GroupBox {
                VStack(alignment: .leading, spacing: 10) {
                    MetricsGrid(capture: c)
                    if !c.integrity.isEmpty { IntegrityChips(flags: c.integrity) }
                    if !c.comments.isEmpty { Text(c.comments).font(.callout).foregroundStyle(.secondary) }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            } label: {
                HStack {
                    Text(c.inGuitar ? "In-guitar capture" : "Bench capture").font(.headline)
                    if c.inGuitar { InGuitarBadge(compact: true) }
                    Text("\(c.fileName) · \(Fmt.date(c.sortDate))").font(.caption).foregroundStyle(.secondary)
                    Spacer()
                    if !view.isSample {
                        Button("Show raw file") { model.reveal(model.paths.rawFile(c.rawPath)) }.controlSize(.small)
                            .help(Tips.pickupShowRawFile)
                    }
                }
            }
        }
    }

    /// Values edited in the app, which a re-sync clears (field label, your value, the analyser's).
    private var editedFields: [(label: String, mine: String, device: String)] {
        let labels = Dictionary(view.fields.map { ($0.id, $0.label) }, uniquingKeysWith: { a, _ in a })
        let device = Dictionary(view.fields.map { ($0.id, $0.deviceRaw ?? "") }, uniquingKeysWith: { a, _ in a })
        return view.pickup.construction.filter { !$0.value.isEmpty }.sorted { $0.key < $1.key }.map {
            (labels[$0.key] ?? $0.key, $0.value, (device[$0.key] ?? "").isEmpty ? "Not set" : device[$0.key]!)
        }
    }

    private var resyncMessage: String {
        let files = Array(Set(view.captures.map(\.fileName))).sorted().joined(separator: ", ")
        var s = "Downloads \(files) from the analyser again and makes this pickup match it. This can't be undone here; "
            + "a backup is taken first (Settings > Backups).\n\n"
        let edited = editedFields
        if edited.isEmpty {
            s += "You haven't edited any construction values on this pickup."
        } else {
            s += "These values you entered will be replaced by what the analyser recorded:\n"
                + edited.map { "• \($0.label): \($0.mine) → \($0.device)" }.joined(separator: "\n")
        }
        s += "\n\nChanges on this page you haven't saved are lost too. If the analyser's copy differs from the library's, it's "
            + "added as the newest version. Earlier versions, raw files, and the name, maker, model, serial, guitar, notes "
            + "and tags are kept."
        return s
    }

    private var sameFileLinks: [SameFileLink] {
        if view.isSample { return [] }
        return Grouping.sameFile(view.id, model.library.pickups, model.library.captures)
    }

    private func mergeBackRow(_ link: SameFileLink) -> some View {
        let files: String = link.fileNames.map { $0.replacingOccurrences(of: ".txt", with: "") }.joined(separator: ", ")
        let versions: String = link.versions.map { "v\($0)" }.joined(separator: ", ")
        let other: String = model.library.view(link.pickupId)?.name ?? link.pickupId
        return HStack {
            Image(systemName: "arrow.triangle.merge").foregroundStyle(Theme.gold).frame(width: 18)
            Text("Other versions of \(files) (\(versions)) are in **\(other)**")
            Spacer()
            Button("Merge into this pickup") { Task { await model.merge(into: view.id, from: link.pickupId) } }
                .controlSize(.small)
                .help(Tips.pickupMergeBack)
        }
        .font(.callout)
    }

    var history: some View {
        GroupBox {
            VStack(alignment: .leading, spacing: 6) {
                ForEach(sameFileLinks) { link in mergeBackRow(link) }
                ForEach(view.captures) { c in
                    HStack {
                        Image(systemName: c.inGuitar ? "guitars" : "waveform").foregroundStyle(c.inGuitar ? Theme.inGuitar : .secondary).frame(width: 18)
                        Text(c.fileName).font(.callout.monospaced())
                        if c.version > 1 { Text("v\(c.version)").font(.caption).foregroundStyle(Theme.gold) }
                        Text(Fmt.date(c.sortDate)).font(.caption).foregroundStyle(.secondary)
                        Spacer()
                        Text(c.id).font(.caption2.monospaced()).foregroundStyle(.tertiary)
                        if view.captures.count > 1 && !view.isSample {
                            Button("Split off") { Task { await model.split(c.id) } }
                                .controlSize(.small)
                                .help(Tips.pickupSplit)
                        }
                    }
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        } label: {
            HStack {
                Text("Captures and versions").font(.headline)
                Spacer()
                if !view.isSample {
                    if model.resyncingPickup == view.id { ProgressView().controlSize(.small) }
                    Button("Re-sync from Analyser…") { askingResync = true }
                        .controlSize(.small)
                        .disabled(!model.deviceConfigured || model.syncing || model.resyncingPickup != nil)
                        .help(Tips.pickupResync)
                }
            }
        }
        .confirmationDialog("Replace \(view.name)'s edited values with the analyser's?", isPresented: $askingResync,
                            titleVisibility: .visible) {
            Button("Re-sync and Replace", role: .destructive) { Task { await model.resync(view.id) } }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text(resyncMessage)
        }
    }
}

struct MetricsGrid: View {
    var capture: Capture
    var body: some View {
        let defs = Metric.applicable(to: capture).filter { capture.metrics[$0.key] != nil }
        LazyVGrid(columns: [GridItem(.adaptive(minimum: 150), alignment: .leading)], alignment: .leading, spacing: 10) {
            ForEach(defs) { d in
                VStack(alignment: .leading, spacing: 1) {
                    Text(d.label).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    Text(d.format(capture.metrics[d.key])).font(.body.monospacedDigit().weight(.medium))
                }
                .help(d.help)
            }
        }
    }
}

/// Construction fields: standard dropdowns plus free text. Device values show until overridden.
struct ConstructionEditor: View {
    @Environment(AppModel.self) private var model
    var view: PickupView
    @State private var p: Pickup

    init(view: PickupView) {
        self.view = view
        _p = State(initialValue: view.pickup)
    }

    var dirty: Bool { p != view.pickup }

    var body: some View {
        GroupBox {
            VStack(alignment: .leading, spacing: 12) {
                Group {
                    Grid(alignment: .leading, horizontalSpacing: 14, verticalSpacing: 8) {
                        GridRow {
                            labelled("Name") { TextField("Name", text: $p.name) }
                            labelled("Maker") { TextField("Maker", text: $p.maker) }
                            labelled("Model") { TextField("Model", text: $p.model) }
                        }
                        GridRow {
                            labelled("Serial / build no.") { TextField("Serial", text: $p.serial) }
                            labelled("Installed in") { TextField("Guitar", text: $p.guitar) }
                            Color.clear.frame(height: 1)
                        }
                    }
                    Divider()
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 220), alignment: .leading)], alignment: .leading, spacing: 10) {
                        ForEach(view.visibleFields) { f in fieldEditor(f) }
                    }
                    labelled("Notes") {
                        TextEditor(text: $p.notes).font(.body).frame(minHeight: 60)
                            .overlay(RoundedRectangle(cornerRadius: 4).stroke(.secondary.opacity(0.3)))
                    }
                }
                .disabled(view.isSample)
                if view.isSample {
                    Text("Sample data can't be edited.").font(.caption).foregroundStyle(.secondary)
                } else {
                    HStack {
                        Spacer()
                        Button("Revert") { p = view.pickup }.disabled(!dirty).help(Tips.pickupRevert)
                        Button("Save changes") {
                            Task { await model.save(p) }
                        }
                        .keyboardShortcut("s", modifiers: .command)
                        .buttonStyle(.borderedProminent)
                        .disabled(!dirty)
                        .help(Tips.pickupSave)
                    }
                }
            }
        } label: {
            Text("Construction and details").font(.headline)
        }
        .onChange(of: view.pickup) { _, new in p = new }
    }

    @ViewBuilder func fieldEditor(_ f: ResolvedField) -> some View {
        let binding = Binding<String>(
            get: { p.construction[f.id] ?? "" },
            set: { p.construction[f.id] = $0.isEmpty ? nil : $0 }
        )
        VStack(alignment: .leading, spacing: 3) {
            HStack(spacing: 4) {
                Text(f.label).font(.caption).foregroundStyle(.secondary)
                if !(f.deviceRaw ?? "").isEmpty {
                    Image(systemName: "waveform.badge.magnifyingglass").font(.caption2).foregroundStyle(.secondary)
                        .help(f.source == .user ? "Your value. The analyser recorded \"\(f.deviceRaw ?? "")\"; clear this to go back to it." : Tips.pickupDeviceValue)
                }
                if f.unmapped {
                    Image(systemName: "exclamationmark.triangle.fill").font(.caption2).foregroundStyle(.orange)
                        .help("Device value \"\(f.deviceRaw ?? "")\" is not in the \(f.label) list. Add it as an alias in Settings > Dropdowns.")
                }
                if !binding.wrappedValue.isEmpty {
                    Button { binding.wrappedValue = "" } label: {
                        Image(systemName: "arrow.uturn.backward.circle").font(.caption)
                    }
                    .buttonStyle(.borderless)
                    .help(Tips.pickupClearOverride)
                }
            }
            if f.isList, let list = model.library.options.lists.first(where: { $0.id == f.id }) {
                Picker("", selection: binding) {
                    Text(placeholder(f)).tag("")
                    ForEach(list.items.filter { $0.archived != true || $0.value == binding.wrappedValue }) { Text($0.label).tag($0.value) }
                }
                .labelsHidden()
            } else {
                TextField(placeholder(f), text: binding)
            }
        }
    }

    func displayLabel(_ f: ResolvedField) -> String {
        model.library.options.lists.first { $0.id == f.id }?.items.first { $0.value == f.value }?.label ?? f.value
    }

    func placeholder(_ f: ResolvedField) -> String {
        switch f.source {
        case .device: "Device: \(f.value)"
        case .inferred: "Inferred: \(f.value)"
        default: f.deviceRaw.map { "Device: \($0)" } ?? "Not set"
        }
    }

    func labelled<C: View>(_ label: String, @ViewBuilder _ content: () -> C) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            content()
        }
    }
}
