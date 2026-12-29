import AppKit
import PickupLabCore
import SwiftUI

@main
struct PickupLabApp: App {
    @State private var model = AppModel()
    @NSApplicationDelegateAdaptor private var delegate: AppDelegate

    var body: some Scene {
        WindowGroup("Pickup Lab", id: "main") {
            RootView()
                .environment(model)
                .frame(minWidth: 1050, minHeight: 680)
                .task { delegate.model = model; await model.start() }
        }
        .commands {
            CommandGroup(replacing: .appInfo) {
                Button("About Pickup Lab") { AboutWindow.shared.show() }
            }
            CommandGroup(after: .newItem) {
                Button("Sync Device") { Task { await model.sync() } }
                    .keyboardShortcut("r", modifiers: [.command, .shift])
                    .disabled(model.syncing)
                Button("Import Capture Files…") { ImportPanel.run(model) }
                    .keyboardShortcut("i", modifiers: [.command, .shift])
                Divider()
                Button("Export Backup…") { model.exportBackup() }
                    .keyboardShortcut("b", modifiers: [.command, .shift])
                    .disabled(model.backupBusy)
                Button("Import Backup…") { model.chooseBackupToImport() }
                    .disabled(model.backupBusy)
                Divider()
                Button("Show Data Folder in Finder") { model.reveal(model.paths.root) }
            }
            CommandMenu("Go") {
                ForEach(Array(Section.allCases.enumerated()), id: \.element) { i, s in
                    if i < 9 {
                        Button(s.title) { model.goTo(s) }.keyboardShortcut(KeyEquivalent(Character("\(i + 1)")), modifiers: .command)
                    } else {
                        Button(s.title) { model.goTo(s) }
                    }
                }
            }
            CommandGroup(replacing: .help) {
                Button("Pickup Lab Help") { HelpWindow.shared.open(HelpTopics.contents) }
                    .keyboardShortcut("?", modifiers: .command)
                Button("Help for This Page") { if let t = model.helpTopic { HelpWindow.shared.open(t) } }
                    .disabled(model.helpTopic == nil)
                Divider()
                Button("Search Help…") { HelpWindow.shared.openSearch() }
                Button("Release Notes") { HelpWindow.shared.open(HelpTopics.releaseNotes) }
                Button("Troubleshooting") { HelpWindow.shared.open(HelpTopics.troubleshooting) }
                Divider()
                Button("Online Documentation") { NSWorkspace.shared.open(HelpLinks.onlineDocs) }
                Button("Report a Problem…") { NSWorkspace.shared.open(HelpLinks.reportProblem) }
            }
        }

        Settings {
            SettingsView()
                .environment(model)
        }
    }
}

enum ImportPanel {
    @MainActor static func run(_ model: AppModel) {
        let p = NSOpenPanel()
        p.allowsMultipleSelection = true
        p.canChooseDirectories = false
        p.allowedContentTypes = [.plainText]
        p.message = "Choose Tonefinder capture files (.txt) to import"
        if p.runModal() == .OK { Task { await model.importFiles(p.urls) } }
    }
}

struct RootView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        NavigationSplitView {
            // Choosing Library in the sidebar always shows the library, not the pickup left open there.
            List(selection: Binding(get: { model.section }, set: { if let s = $0 { model.goTo(s) } })) {
                SwiftUI.Section("Pickups") {
                    ForEach([Section.library, .bulkEdit, .compare, .qualityControl, .hidden]) { s in
                        // .tag must be the outermost modifier or List selection ignores the row.
                        Label(s.title, systemImage: s.icon)
                            .badge(s == .compare ? model.compareIds.count : s == .hidden ? model.library.hiddenOrArchivedCount : 0)
                            // Clicking Library while it's already selected doesn't change the selection, so the
                            // row catches the click itself. Only that row: on the others the gesture would
                            // swallow the click and stop them being selected.
                            .simultaneousGesture(TapGesture().onEnded { model.goTo(.library) },
                                                 including: s == .library ? .all : .subviews)
                            .tag(s)
                    }
                }
                SwiftUI.Section("Explore") {
                    ForEach([Section.toneMap, .similar, .soundTarget, .loadSim, .pairing]) { s in
                        Label(s.title, systemImage: s.icon).tag(s)
                    }
                }
                // Making documents from the pickups, apart from working with the pickups themselves.
                SwiftUI.Section("Paperwork") {
                    Label(Section.reports.title, systemImage: Section.reports.icon).badge(model.reportIds.count).tag(Section.reports)
                    Label(Section.labels.title, systemImage: Section.labels.icon).tag(Section.labels)
                }
                SwiftUI.Section("Device") {
                    // Greyed out until the Tonefinder has said its software is new enough; the pages say what to do.
                    Label(Section.directControl.title, systemImage: Section.directControl.icon)
                        .opacity(model.firmware.isCurrent ? 1 : 0.4)
                        .tag(Section.directControl)
                    Label(Section.batchMeasurement.title, systemImage: Section.batchMeasurement.icon)
                        .opacity(model.firmware.isCurrent ? 1 : 0.4)
                        // As for Library: a click while it's selected goes back to its first page.
                        .simultaneousGesture(TapGesture().onEnded { model.goTo(.batchMeasurement) })
                        .tag(Section.batchMeasurement)
                    Label(Section.updates.title, systemImage: Section.updates.icon)
                        .badge(model.pendingUpdates.count)
                        .tag(Section.updates)
                    Label(Section.deviceFiles.title, systemImage: Section.deviceFiles.icon).tag(Section.deviceFiles)
                    Label(Section.syncLog.title, systemImage: Section.syncLog.icon).tag(Section.syncLog)
                }
            }
            .navigationSplitViewColumnWidth(min: 200, ideal: 220)
            .safeAreaInset(edge: .top, spacing: 0) { AppNameHeader() }
            .safeAreaInset(edge: .bottom) { SyncStatusPanel().padding(10) }
        } detail: {
            ZStack {
            if model.config.showBackground {
                AtmosphereBackground(image: model.backgroundImage, opacity: model.config.backgroundOpacity)
            }
            Group {
                if let err = model.loadError {
                    EmptyHint(title: "Data folder problem", message: err, icon: "exclamationmark.triangle")
                } else {
                    switch model.section ?? .library {
                    case .library: LibraryView()
                    case .compare: CompareView()
                    case .qualityControl: QualityControlView()
                    case .toneMap: ToneMapView()
                    case .similar: SimilarView()
                    case .soundTarget: SoundTargetView()
                    case .loadSim: LoadSimView()
                    case .pairing: PairingView()
                    case .reports: ReportsView()
                    case .labels: LabelsView()
                    case .directControl: DirectControlView()
                    case .batchMeasurement: BatchMeasurementView()
                    case .syncLog: SyncLogView()
                    case .hidden: HiddenArchivedView()
                    case .bulkEdit: BulkEditView()
                    case .deviceFiles: DeviceFilesView()
                    case .updates: UpdatesView()
                    }
                }
            }
            // Let the atmosphere show through lists, forms and tables.
            .scrollContentBackground(model.config.showBackground ? .hidden : .automatic)
            }
            // One ? for every page: the section's help, or the pickup page's.
            .toolbar {
                ToolbarItem(placement: .primaryAction) { HelpButton(topic: model.helpTopic) }
            }
        }
        .tint(Theme.gold)
        .overlay(alignment: .bottom) {
            if let t = model.toast {
                Text(t)
                    .padding(.horizontal, 14).padding(.vertical, 8)
                    .background(.regularMaterial, in: Capsule())
                    .padding(.bottom, 18)
                    .transition(.move(edge: .bottom).combined(with: .opacity))
                    .task(id: t) {
                        try? await Task.sleep(for: .seconds(4))
                        if model.toast == t { withAnimation { model.toast = nil } }
                    }
            }
        }
        .animation(.default, value: model.toast)
        .sheet(isPresented: $model.firmwarePrompt, onDismiss: {
            if model.updatePrompt == nil, !model.pendingUpdates.isEmpty, model.section != .updates { model.offerUpdates(model.pendingUpdates) }
        }) { FirmwareUpdateSheet() }
        .sheet(item: $model.backupImport) { session in ImportBackupSheet(session: session) }
        .alert(updateTitle, isPresented: Binding(get: { model.updatePrompt != nil }, set: { if !$0 { model.updatePrompt = nil } }),
               presenting: model.updatePrompt) { us in
            Button("Accept update\(us.count == 1 ? "" : "s")") { Task { await model.acceptUpdates(us.map(\.id)) } }
            Button("Review…") { model.section = .updates }
            Button("Later", role: .cancel) {}
        } message: { us in
            Text(updateMessage(us))
        }
        // Offer updates that were held back while Bulk Edit had unsaved changes.
        .onChange(of: model.busyEditing) { _, busy in
            if !busy, model.updatePrompt == nil, !model.pendingUpdates.isEmpty, model.section != .updates {
                model.offerUpdates(model.pendingUpdates)
            }
        }
    }

    var updateTitle: String {
        "Data change detected on \(AppModel.fileList(model.updatePrompt ?? [])). Accept update?"
    }

    func updateMessage(_ us: [PendingUpdate]) -> String {
        var lines = ["The Tonefinder has a changed copy of a capture already in your library. Accepting adds it as a new version of the same pickup and keeps your notes and details. Nothing changes until you accept."]
        if us.count == 1, let u = us.first {
            let shown = u.changes.prefix(4).map { "\($0.key): \($0.old.isEmpty ? "blank" : $0.old) → \($0.new.isEmpty ? "blank" : $0.new)" }
            if !shown.isEmpty { lines.append(shown.joined(separator: "\n") + (u.changes.count > 4 ? "\n…and \(u.changes.count - 4) more" : "")) }
            if u.curveChanged { lines.append("The measured response curve has changed too.") }
        }
        return lines.joined(separator: "\n\n")
    }
}

struct SyncStatusPanel: View {
    @Environment(AppModel.self) private var model
    @State private var editingAddress = false

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Circle().fill(statusColor).frame(width: 8, height: 8).help(Tips.sidebarStatusLight)
                Button { editingAddress = true } label: {
                    HStack(spacing: 4) {
                        Text(model.deviceConfigured ? model.config.deviceBaseDescription.replacingOccurrences(of: "http://", with: "") : "No device set")
                            .font(.caption.weight(.medium)).lineLimit(1)
                        Image(systemName: "pencil").font(.caption2).foregroundStyle(.secondary)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help(Tips.sidebarEditAddress)
                .popover(isPresented: $editingAddress, arrowEdge: .trailing) { DeviceAddressEditor() }
                Spacer()
            }
            if model.deviceConfigured, let software = model.firmware.label {
                Text(software).font(.caption2).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    .textSelection(.enabled).help(Tips.sidebarDeviceSoftware)
            }
            // Always with the date and time of the last sync, also after a sync in this session (UAT DV-06).
            if let msg = model.lastSyncMessage ?? model.library.lastSync?.message,
               case let s = model.library.lastSync.map({ "\(msg) · \(Fmt.date($0.at))" }) ?? msg {
                Text(s).font(.caption2).foregroundStyle(.secondary).lineLimit(4).fixedSize(horizontal: false, vertical: true).help(s)
            }
            if model.localNetworkBlocked {
                HStack(spacing: 6) {
                    Button {
                        Task { await model.requestLocalNetwork() }
                    } label: {
                        if model.checkingLocalNetwork {
                            HStack(spacing: 4) { ProgressView().controlSize(.mini); Text("Waiting for macOS…") }
                        } else {
                            Label("Allow network access…", systemImage: "network").fixedSize()
                        }
                    }
                    .disabled(model.checkingLocalNetwork)
                    .help(Tips.sidebarNetworkAccessMac)
                    Button { LocalNetworkAccess.openSystemSettings() } label: { Image(systemName: "gearshape") }
                        .help(Tips.sidebarNetworkSettingsMac)
                }
                .controlSize(.small)
            }
            if !model.pendingUpdates.isEmpty {
                Button {
                    model.section = .updates
                } label: {
                    Label("\(model.pendingUpdates.count) update\(model.pendingUpdates.count == 1 ? "" : "s") waiting", systemImage: "arrow.down.doc")
                        .fixedSize()
                }
                .controlSize(.small)
                .tint(Theme.gold)
                .help(Tips.sidebarUpdatesWaiting)
            }
            if model.measuring {
                Text("Tonefinder in use: syncing waits until it's free.").font(.caption2).foregroundStyle(Theme.gold)
                    .fixedSize(horizontal: false, vertical: true)
            }
            if model.fullChecking {
                Text("Full check: comparing every file…").font(.caption2).foregroundStyle(Theme.gold)
            }
            if model.syncing, let start = model.syncStartedAt {
                TimelineView(.periodic(from: start, by: 1)) { ctx in
                    Text(syncProgressText(since: start, now: ctx.date)).font(.caption2.monospacedDigit()).foregroundStyle(Theme.gold)
                }
            }
            if let t = model.lastChecked {
                Text("Checked \(t.formatted(date: .omitted, time: .shortened))" + (model.nextCheck.map { " · next \($0.formatted(date: .omitted, time: .shortened))" } ?? ""))
                    .font(.caption2).foregroundStyle(.secondary)
            }
            HStack {
                if model.deviceConfigured {
                    if model.syncing {
                        ProgressView().controlSize(.small)
                        Button("Cancel") { model.cancelSync() }
                            .controlSize(.small)
                            .help(Tips.sidebarCancelSync)
                    } else {
                        Button {
                            Task { await model.sync() }
                        } label: {
                            Label("Sync now", systemImage: "arrow.triangle.2.circlepath").fixedSize()
                        }
                        .controlSize(.small)
                        .help(Tips.sidebarSyncNow)
                    }
                } else {
                    Button("Set up device…") { editingAddress = true }
                        .help(Tips.sidebarSetUpDevice)
                }
                Spacer()
                Text("\(model.library.ownCaptures.count) captures").font(.caption2).foregroundStyle(.secondary).lineLimit(1).fixedSize()
            }
            .controlSize(.small)
        }
        .padding(10)
        .background(.quaternary.opacity(0.5), in: RoundedRectangle(cornerRadius: 8))
    }

    /// "Syncing · 12 s · 3 of 8 checked · 1 new" while a sync runs.
    func syncProgressText(since start: Date, now: Date) -> String {
        var parts = ["Syncing", "\(max(0, Int(now.timeIntervalSince(start)))) s"]
        if let p = model.syncProgress, p.total > 0 {
            parts.append("\(p.checked) of \(p.total) checked")
            if p.new > 0 { parts.append("\(p.new) new") }
        }
        return parts.joined(separator: " · ")
    }

    var statusColor: Color {
        guard model.deviceConfigured else { return .gray }
        if model.syncing { return Theme.gold }
        guard let last = model.library.lastSync else { return .gray }
        return last.ok ? Theme.ok : (last.offline == true ? .orange : .red)
    }
}


/// App name and Tonewinder's logo at the top of the sidebar, so it's identifiable in full screen where there's no title bar.
struct AppNameHeader: View {
    /// Shown next to the name, so a screenshot or a bug report always says which version it was.
    static let version: String = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "dev"
    static let versionDetail: String = {
        let b = Bundle.main.infoDictionary?["CFBundleVersion"] as? String
        return b.map { "Version \(version) (build \($0))" } ?? "Version \(version)"
    }()

    var body: some View {
        HStack(spacing: 9) {
            Image(nsImage: NSApp.applicationIconImage)
                .resizable()
                .frame(width: 34, height: 34) // any bigger and a preview's version number is cut off
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                HStack(alignment: .firstTextBaseline, spacing: 5) {
                    Text("Pickup Lab")
                        .font(.system(size: 15, weight: .semibold))
                        .lineLimit(1)
                        .layoutPriority(1)
                    Text(Self.version)
                        .font(.system(size: 10.5).monospacedDigit())
                        .lineLimit(1)
                        .minimumScaleFactor(0.6)
                        .foregroundStyle(.secondary)
                        .help("\(Self.versionDetail). \(Tips.sidebarAppVersion)")
                }
                Text("Built for the Tonefinder")
                    .font(.system(size: 10.5))
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
                    .foregroundStyle(.secondary)
                PartnerLogo(width: 118).padding(.top, 2)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 14)
        .padding(.top, 4)
        .padding(.bottom, 8)
    }
}

/// The Tonefinder's address, editable from the sidebar's status tile: on a home network the
/// router can hand the device a new IP, so this needs to be quick to change.
struct DeviceAddressEditor: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var host = ""
    @State private var port = 80
    @State private var result: String?
    @State private var testing = false

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Tonefinder address").font(.headline)
            HStack {
                TextField("Address", text: $host, prompt: Text("e.g. 192.168.1.50"))
                    .frame(width: 180)
                    .help(Tips.settingsDeviceAddress)
                    .onSubmit { save(sync: true) }
                Text(":").foregroundStyle(.secondary)
                TextField("Port", value: $port, format: .number.grouping(.never)).frame(width: 50)
                    .help(Tips.settingsDevicePort)
            }
            Text("The IP the Tonefinder shows on its screen or in your router's list of devices. It can change when the router restarts.")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            if let r = result {
                Text(r).font(.caption).foregroundStyle(r.hasPrefix("Connected") ? Theme.ok : r.hasPrefix("Failed") ? .orange : .secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            HStack {
                Button("Test") { Task { await test() } }
                    .disabled(clean.isEmpty || testing)
                    .help(Tips.sidebarTestAddress)
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }
                Button("Save") { save(sync: false) }.disabled(clean.isEmpty)
                Button("Save and Sync") { save(sync: true) }
                    .keyboardShortcut(.defaultAction)
                    .disabled(clean.isEmpty)
                    .help(Tips.sidebarSaveAndSync)
            }
            .controlSize(.small)
        }
        .padding(14)
        .frame(width: 330)
        .onAppear {
            host = model.config.deviceHost
            port = model.config.devicePort
        }
    }

    private var clean: String { DeviceClient.cleanHost(host) }

    /// "192.168.1.50:8080" or a pasted "http://…" URL also sets the port.
    private func parsed() -> (String, Int) {
        var h = host.trimmingCharacters(in: .whitespacesAndNewlines)
        if let r = h.range(of: "://") { h = String(h[r.upperBound...]) }
        if let i = h.firstIndex(of: "/") { h = String(h[..<i]) }
        if h.filter({ $0 == ":" }).count == 1, let i = h.lastIndex(of: ":"), let p = Int(h[h.index(after: i)...]), (1...65535).contains(p) {
            return (String(h[..<i]), p)
        }
        return (DeviceClient.cleanHost(h), port)
    }

    private func test() async {
        testing = true
        defer { testing = false }
        result = "Testing…"
        let (h, p) = parsed()
        var c = model.config
        c.deviceHost = h
        c.devicePort = p
        result = await AppModel.testConnection(c)
    }

    private func save(sync: Bool) {
        let (h, p) = parsed()
        guard !h.isEmpty else { return }
        model.config.deviceHost = h
        model.config.devicePort = p
        model.saveConfig()
        dismiss()
        if sync { Task { await model.sync() } }
    }
}
