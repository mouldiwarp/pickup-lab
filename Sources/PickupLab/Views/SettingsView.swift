import PickupLabCore
import SwiftUI
import UniformTypeIdentifiers

struct SettingsView: View {
    @Environment(AppModel.self) private var model

    /// The selected tab's help topic key (HelpTopics.byKey).
    @State private var tab = "settingsStorage"

    var body: some View {
        VStack(spacing: 0) {
            TabView(selection: $tab) {
                StorageSettings().tabItem { Label("Storage", systemImage: "externaldrive") }.tag("settingsStorage")
                DeviceSettings().tabItem { Label("Device", systemImage: "antenna.radiowaves.left.and.right") }.tag("settingsDevice")
                CaptureRuleSettings().tabItem { Label("Captures", systemImage: "guitars") }.tag("settingsCaptures")
                ReportSettings().tabItem { Label("Reports", systemImage: "doc.richtext") }.tag("settingsReports")
                LoadSettings().tabItem { Label("Load model", systemImage: "cable.connector") }.tag("settingsLoadModel")
                OptionsEditor().tabItem { Label("Dropdowns", systemImage: "list.bullet.rectangle") }.tag("settingsDropdowns")
                MaintenanceSettings().tabItem { Label("Maintenance", systemImage: "wrench.and.screwdriver") }.tag("settingsMaintenance")
            }
            // Help for the tab that's showing.
            HStack {
                HelpLink { HelpWindow.shared.open(HelpTopics.byKey[tab] ?? HelpTopics.settings) }
                    .controlSize(.small)
                    .help(Tips.helpSettingsButton)
                Spacer()
            }
            .padding(.top, 6)
        }
        // The Tonefinder serves one connection at a time, and Settings can test or change it: stop any running sync.
        .onAppear { model.cancelSync(); takeTabRequest() }
        .onChange(of: model.settingsTabRequest) { _, _ in takeTabRequest() }
        .frame(width: 720, height: 560)
        .scenePadding()
    }

    /// Opens on the tab another page asked for (the Reports page's "Open Settings").
    func takeTabRequest() {
        if let t = model.settingsTabRequest { tab = t; model.settingsTabRequest = nil }
    }
}

/// Edits a copy of the config and saves it on commit, so typing doesn't restart sync or move folders per keystroke.
struct ConfigForm<Content: View>: View {
    @Environment(AppModel.self) private var model
    @State private var draft = AppConfig()
    @State private var loaded = false
    var footer: String?
    @ViewBuilder var content: (Binding<AppConfig>) -> Content

    var body: some View {
        VStack(spacing: 0) {
            Form { content($draft) }
                .formStyle(.grouped)
            HStack {
                if let footer { Text(footer).font(.caption).foregroundStyle(.secondary) }
                Spacer()
                Button("Revert") { draft = model.config }.disabled(draft == model.config)
                Button("Apply") { model.config = draft; model.saveConfig() }
                    .keyboardShortcut(.defaultAction)
                    .disabled(draft == model.config)
            }
            .padding(.top, 8)
        }
        .onAppear { if !loaded { draft = model.config; loaded = true } }
        .onChange(of: model.config) { _, new in draft = new }
    }
}

struct FolderField: View {
    var title: String
    @Binding var path: String
    var placeholder: String
    var body: some View {
        LabeledContent(title) {
            HStack {
                TextField("", text: $path, prompt: Text(placeholder)).textFieldStyle(.roundedBorder)
                Button("Choose…") {
                    let p = NSOpenPanel()
                    p.canChooseFiles = false
                    p.canChooseDirectories = true
                    p.canCreateDirectories = true
                    if p.runModal() == .OK, let u = p.url { path = (u.path as NSString).abbreviatingWithTildeInPath }
                }
                if !path.isEmpty && path != placeholder {
                    Button { path = "" } label: { Image(systemName: "arrow.uturn.backward") }.help(Tips.settingsUseDefault).buttonStyle(.borderless)
                }
            }
        }
    }
}

struct StorageSettings: View {
    @Environment(AppModel.self) private var model
    var body: some View {
        ConfigForm(footer: "Settings file: \((AppConfigStore.url.path as NSString).abbreviatingWithTildeInPath)") { $c in
            SwiftUI.Section {
                FolderField(title: "Data folder", path: $c.dataRoot, placeholder: AppConfig.defaultDataRoot)
                    .help(Tips.settingsDataFolder)
            } header: { Text("Library") } footer: {
                Text("Holds db/ (captures, pickups, sync log) and config/ (dropdown lists). Changing it switches library; it does not move existing files.")
            }
            SwiftUI.Section {
                FolderField(title: "Raw captures", path: $c.rawFolder, placeholder: "Data folder/raw")
                FolderField(title: "Reports (PDF)", path: $c.reportsFolder, placeholder: "Data folder/reports")
                FolderField(title: "Backups", path: $c.backupsFolder, placeholder: "Data folder/backups")
                LabeledContent("Backups to keep") { NumberField(int: $c.backupsToKeep, range: 1...500, unit: "") }
                    .help(Tips.settingsBackupsToKeep)
            } header: { Text("Locations (optional overrides)") } footer: {
                Text("Raw captures are the untouched files from the device, filed by date, and are never overwritten. A snapshot of db/ and config/ is taken before every change.")
            }
            SwiftUI.Section {
                HStack {
                    Button("Show data folder") { model.reveal(DataPaths(c).root) }
                    Button("Show raw captures") { model.reveal(DataPaths(c).raw) }
                    Button("Show reports") { model.reveal(DataPaths(c).reports) }
                }
            }
        }
    }
}

struct DeviceSettings: View {
    @Environment(AppModel.self) private var model
    var body: some View {
        ConfigForm(footer: nil) { $c in
            SwiftUI.Section {
                TextField("Address", text: $c.deviceHost, prompt: Text("e.g. 192.168.1.50 or tonefinder.local"))
                    .help(Tips.settingsDeviceAddress)
                TextField("Port", value: $c.devicePort, format: .number.grouping(.never))
                    .help(Tips.settingsDevicePort)
                HStack {
                    Button("Test connection") {
                        let saved = model.config
                        model.config = c
                        Task { await model.testConnection(); model.config = saved }
                    }
                    .disabled(DeviceClient.cleanHost(c.deviceHost).isEmpty)
                    .help(Tips.settingsTestConnection)
                    if let t = model.connectionTest {
                        Text(t).font(.caption).foregroundStyle(t.hasPrefix("Connected") ? Theme.ok : t.hasPrefix("Failed") ? .orange : .secondary)
                    }
                }
            } header: { Text("Tonefinder") } footer: {
                Text("Syncing only reads: the file list (/serverFiles) and individual .txt captures. Files are deleted from the device only when you do it on the Device Files page. The device's reset and clock pages are never called, its upgrade page only when you press Update device, and no password is needed (the device login is only a browser-side check).")
            }
            SwiftUI.Section {
                LabeledContent("Local network access") {
                    HStack {
                        if model.checkingLocalNetwork {
                            ProgressView().controlSize(.small)
                            Text("Waiting for macOS…").foregroundStyle(.secondary)
                        } else if let s = model.localNetwork {
                            Text(s.label).foregroundStyle(s == .granted ? Theme.ok : .orange)
                        }
                        Button("Check / ask macOS") { Task { await model.requestLocalNetwork() } }
                            .disabled(model.checkingLocalNetwork)
                            .help(Tips.sidebarNetworkAccessMac)
                        Button("Open System Settings") { LocalNetworkAccess.openSystemSettings() }
                            .help(Tips.sidebarNetworkSettingsMac)
                    }
                }
            } header: { Text("macOS permission") } footer: {
                Text("macOS asks once whether Pickup Lab may reach devices on your network. If you clicked Don't Allow, or a rebuilt copy lost the permission, switch Pickup Lab on in System Settings > Privacy & Security > Local Network.")
            }
            SwiftUI.Section("Timing") {
                LabeledContent("List timeout") { NumberField(value: $c.listTimeoutSeconds, range: 1...60, step: 1, unit: "s") }
                    .help(Tips.settingsListTimeout)
                LabeledContent("Download timeout") { NumberField(value: $c.downloadTimeoutSeconds, range: 2...120, step: 1, unit: "s") }
                    .help(Tips.settingsDownloadTimeout)
                LabeledContent("Retries per file") { NumberField(int: $c.retries, range: 0...5, unit: "") }
                    .help(Tips.settingsRetries)
                LabeledContent("Pause between downloads") { NumberField(int: $c.delayBetweenDownloadsMs, range: 0...5000, step: 100, unit: "ms") }
                    .help(Tips.settingsPauseBetweenDownloads)
            }
            SwiftUI.Section("Sync") {
                Picker("Check for new files", selection: $c.autoSyncMinutes) {
                    Text("Off").tag(0)
                    ForEach([1, 2, 5, 10, 15, 30, 60], id: \.self) { Text("Every \($0) min").tag($0) }
                }
                .help(Tips.settingsAutoSync)
                Text("While Pickup Lab is open it checks the analyser's file list and downloads only files it hasn't got. Checks that find nothing new aren't written to the Sync Log.")
                    .font(.caption).foregroundStyle(.secondary)
                Toggle("Sync when the app opens", isOn: $c.syncOnLaunch)
                Toggle("Notify when new captures arrive", isOn: $c.notifyOnNewCaptures)
            }
            SwiftUI.Section("Measuring") {
                Toggle("Play a sound when a measurement ends", isOn: $c.measuringSounds)
                    .help(Tips.settingsMeasuringSounds)
            }
            SwiftUI.Section {
                Picker("Full check", selection: $c.fullCheckHours) {
                    Text("Off").tag(0)
                    ForEach([6, 12, 24, 48, 168], id: \.self) { h in
                        Text(h == 168 ? "Every week" : h == 24 ? "Every day" : h == 48 ? "Every 2 days" : "Every \(h) hours").tag(h)
                    }
                }
                .help(Tips.settingsFullCheck)
                Toggle("Ask before applying changed files", isOn: $c.askBeforeApplyingUpdates)
                    .help(Tips.settingsAskBeforeApplying)
                LabeledContent("Last full check") {
                    HStack {
                        Text(model.lastFullCheck.map { $0.formatted(date: .abbreviated, time: .shortened) } ?? "Never")
                            .foregroundStyle(.secondary)
                        Button("Full check now") { Task { await model.sync(full: true) } }
                            .disabled(model.syncing || !model.deviceConfigured)
                            .help(Tips.settingsFullCheckNow)
                    }
                }
            } header: { Text("Changed files") } footer: {
                Text("The regular check compares file sizes. A full check downloads every file and compares checksums, so it also catches edits that kept the same size. It only reads from the device, waits for any sync in progress, and doesn't run in the first 2 minutes after opening. With \"Ask\" on, a changed copy of a capture you already have is held on the Updates page with a \"Data change detected\" prompt; nothing in your library changes until you accept it. If you're in the middle of Bulk Edit, the prompt waits until you've saved or discarded.")
            }
        }
    }
}

struct CaptureRuleSettings: View {
    @Environment(AppModel.self) private var model
    var body: some View {
        ConfigForm(footer: nil) { $c in
            SwiftUI.Section {
                TextField("Name prefixes", text: Binding(
                    get: { c.inGuitar.prefixes.joined(separator: ", ") },
                    set: { $c.inGuitar.prefixes.wrappedValue = $0.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty } }),
                    prompt: Text("G_, G-"))
                    .help(Tips.settingsNamePrefixes)
                Toggle("Also use the device's GUITAR TEST flag", isOn: $c.inGuitar.honourDeviceFlag)
                    .help(Tips.settingsGuitarTestFlag)
                Button("Re-apply rule to existing captures") { Task { await model.reapplyInGuitar() } }
                    .help(Tips.settingsReapplyRule)
            } header: { Text("In-guitar captures") } footer: {
                Text("Captures whose file name starts with one of these prefixes (case-insensitive) are treated as measured inside a guitar: always loaded, no unloaded sweep, highlighted in amber. Apply first, then re-apply to update existing captures.")
            }
        }
    }
}

struct ReportSettings: View {
    var body: some View {
        ConfigForm(footer: nil) { $c in
            SwiftUI.Section("Branding") {
                TextField("Company name", text: $c.companyName, prompt: Text("Shown on the cover and footer"))
                    .help(Tips.settingsCompanyName)
                LabeledContent("Logo") {
                    HStack {
                        TextField("", text: $c.logoPath, prompt: Text("PNG, JPEG or PDF")).textFieldStyle(.roundedBorder)
                            .help(Tips.settingsLogo)
                        Button("Choose…") {
                            let p = NSOpenPanel()
                            p.allowedContentTypes = [.png, .jpeg, .pdf, .tiff]
                            if p.runModal() == .OK, let u = p.url { $c.logoPath.wrappedValue = (u.path as NSString).abbreviatingWithTildeInPath }
                        }
                    }
                }
                if let img = c.logoPath.isEmpty ? nil : NSImage(contentsOf: DataPaths.resolve(c.logoPath)) {
                    Image(nsImage: img).resizable().scaledToFit().frame(height: 60)
                        .padding(8).background(Color(hex: 0x121212), in: RoundedRectangle(cornerRadius: 6))
                }
                TextField("Footer text", text: $c.reportFooter)
                TextField("Sign-off line", text: $c.reportSignOff, prompt: Text("e.g. Measured and voiced by …"))
                    .help(Tips.settingsSignOff)
            }
            SwiftUI.Section("Window background") {
                Toggle("Show background", isOn: $c.showBackground)
                LabeledContent("Photo") {
                    HStack {
                        TextField("", text: $c.backgroundImagePath, prompt: Text("Optional PNG or JPEG")).textFieldStyle(.roundedBorder)
                            .help(Tips.settingsBackgroundPhoto)
                        Button("Choose…") {
                            let p = NSOpenPanel()
                            p.allowedContentTypes = [.png, .jpeg, .heic, .tiff]
                            if p.runModal() == .OK, let u = p.url { $c.backgroundImagePath.wrappedValue = (u.path as NSString).abbreviatingWithTildeInPath }
                        }
                    }
                }
                .disabled(!c.showBackground)
                LabeledContent("Photo strength \(Int(c.backgroundOpacity * 100))%") {
                    Slider(value: $c.backgroundOpacity, in: 0...0.8)
                        .help(Tips.settingsPhotoStrength)
                }
                .disabled(!c.showBackground || c.backgroundImagePath.isEmpty)
            }
            SwiftUI.Section("Output") {
                Picker("Paper", selection: $c.paper) { ForEach(AppConfig.Paper.allCases) { Text($0.label).tag($0) } }
                Toggle("Open the PDF after export", isOn: $c.openPdfAfterExport)
            }
        }
    }
}

struct LoadSettings: View {
    var body: some View {
        ConfigForm(footer: "Used by the Load Simulator and the report's \"In a typical guitar\" page.") { $c in
            SwiftUI.Section("Standard guitar load") {
                LabeledContent("Cable capacitance") { NumberField(value: $c.load.cablePf, range: 0...3000, step: 50, unit: "pF") }
                    .help(Tips.settingsCableCapacitance)
                LabeledContent("Volume pot") { NumberField(value: $c.load.volumeKohm, range: 0...1000, step: 50, unit: "kΩ", zeroNote: "none") }
                    .help(Tips.settingsVolumePot)
                LabeledContent("Tone pot") { NumberField(value: $c.load.toneKohm, range: 0...1000, step: 50, unit: "kΩ") }
                    .help(Tips.settingsTonePot)
                LabeledContent("Tone capacitor") { ToneCapField(nf: $c.load.toneCapNf) }
                    .help(Tips.settingsToneCapacitor)
                LabeledContent("Amp input impedance") { NumberField(value: $c.load.ampInputKohm, range: 100...10000, step: 100, unit: "kΩ") }
                    .help(Tips.settingsAmpInput)
                Button("Restore standard values") { $c.load.wrappedValue = .standard }
                    .help(Tips.settingsRestoreLoad)
            }
        }
    }
}

struct MaintenanceSettings: View {
    @Environment(AppModel.self) private var model
    @State private var backups: [(String, String)] = []
    @State private var confirmRestore: String?
    @State private var confirmReimport = false

    var body: some View {
        Form {
            SwiftUI.Section {
                Button("Import capture files…") { ImportPanel.run(model) }
                    .help(Tips.settingsImportCaptures)
                Button("Rebuild library from raw files…") { confirmReimport = true }
                    .help(Tips.settingsRebuildLibrary)
            } header: { Text("Data") } footer: {
                Text("Rebuilding re-parses every raw file (useful after an app update). Pickup groupings, construction details and notes are kept. A backup is taken first.")
            }
            SwiftUI.Section {
                HStack {
                    Button("Export backup…") { model.exportBackup() }
                        .help(Tips.settingsExportBackup)
                    Button("Import backup…") { model.chooseBackupToImport() }
                        .help(Tips.settingsImportBackup)
                    if model.backupBusy { ProgressView().controlSize(.small) }
                }
                .disabled(model.backupBusy)
            } header: { Text("Backup files") } footer: {
                Text("Export saves one date-and-time-stamped .zip with your library database, dropdown lists, report records, logo, background and every raw capture file. Import compares a backup with your library and lets you choose, pickup by pickup, which copy to keep before anything changes.")
            }
            SwiftUI.Section("Automatic snapshots") {
                if backups.isEmpty { Text("No backups yet").foregroundStyle(.secondary) }
                ForEach(backups, id: \.0) { name, reason in
                    HStack {
                        VStack(alignment: .leading) {
                            Text(name).font(.callout.monospaced())
                            Text(reason).font(.caption).foregroundStyle(.secondary)
                        }
                        Spacer()
                        Button("Restore…") { confirmRestore = name }.controlSize(.small)
                            .help(Tips.settingsRestoreSnapshot)
                    }
                }
                Button("Show backups folder") { model.reveal(model.paths.backups) }
            }
        }
        .formStyle(.grouped)
        .task(id: model.library.captures.count) { await refresh() }
        .confirmationDialog("Restore \(confirmRestore ?? "")?", isPresented: Binding(get: { confirmRestore != nil }, set: { if !$0 { confirmRestore = nil } })) {
            Button("Restore") { if let n = confirmRestore { Task { await model.restore(n); await refresh() } } }
        } message: {
            Text("Replaces the current library database and dropdown lists with this snapshot. The current state is backed up first, and raw files are untouched.")
        }
        .confirmationDialog("Rebuild the library from raw files?", isPresented: $confirmReimport) {
            Button("Rebuild") { Task { await model.reimport(); await refresh() } }
        }
    }

    func refresh() async {
        let s = model.store
        let names = await s.listBackups()
        var out: [(String, String)] = []
        for n in names { out.append((n, await s.backupReason(n))) }
        backups = out
    }
}

// MARK: - Dropdown options editor

struct OptionsEditor: View {
    @Environment(AppModel.self) private var model
    @State private var draft: OptionsConfig?
    @State private var listId: String?
    @State private var newValue = ""

    var body: some View {
        let opts = draft ?? model.library.options
        HSplitView {
            List(opts.lists.filter { !Options.hiddenFieldIds.contains($0.id) }, selection: $listId) { l in
                HStack {
                    Text(l.label)
                    Spacer()
                    Text("\(l.items.filter { $0.archived != true }.count)").foregroundStyle(.secondary).font(.caption)
                }
                .tag(l.id)
            }
            .frame(minWidth: 180, maxWidth: 220)
            VStack(alignment: .leading, spacing: 8) {
                if let i = opts.lists.firstIndex(where: { $0.id == listId }) {
                    let list = opts.lists[i]
                    HStack {
                        Text(list.label).font(.headline)
                        if let k = list.deviceKey { Text("device field: \(k)").font(.caption).foregroundStyle(.secondary) }
                    }
                    let unmapped = unmappedValues(list)
                    if !unmapped.isEmpty {
                        HStack {
                            Text("Device values not in this list:").font(.caption).foregroundStyle(.orange)
                            ForEach(unmapped, id: \.self) { u in
                                Button("+ \(u)") { edit { $0.lists[i].items.append(OptionItem(value: u.capitalized, aliases: [u])) } }.controlSize(.small)
                                    .help(Tips.settingsAddDeviceValue)
                            }
                        }
                    }
                    List {
                        ForEach(Array(list.items.enumerated()), id: \.element.id) { j, item in
                            HStack {
                                TextField("Label", text: Binding(get: { item.label }, set: { v in edit { $0.lists[i].items[j].label = v } }))
                                    .frame(width: 170)
                                TextField("Aliases", text: Binding(
                                    get: { item.aliases.joined(separator: ", ") },
                                    set: { v in edit { $0.lists[i].items[j].aliases = v.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty } } }),
                                    prompt: Text("aliases, comma separated"))
                                    .help(Tips.settingsOptionAliases)
                                Toggle("Archived", isOn: Binding(get: { item.archived == true }, set: { v in edit { $0.lists[i].items[j].archived = v ? true : nil } }))
                                    .toggleStyle(.checkbox)
                                    .help(Tips.settingsOptionArchived)
                            }
                            .opacity(item.archived == true ? 0.5 : 1)
                        }
                        .onMove { from, to in edit { $0.lists[i].items.move(fromOffsets: from, toOffset: to) } }
                    }
                    HStack {
                        TextField("New value", text: $newValue).onSubmit(add)
                        Button("Add", action: add).disabled(newValue.trimmingCharacters(in: .whitespaces).isEmpty)
                    }
                } else {
                    EmptyHint(title: "Choose a list", message: "Values are matched case-insensitively against device readings and their aliases, so 'ALNICO 2' and 'Alnico II' both map to one value.", icon: "list.bullet")
                }
                HStack {
                    Text("Drag rows to reorder. Values are never deleted, only archived.").font(.caption).foregroundStyle(.secondary)
                    Spacer()
                    Button("Discard") { draft = nil }.disabled(draft == nil)
                    Button("Save lists") { if let d = draft { Task { await model.saveOptions(d); draft = nil } } }
                        .keyboardShortcut(.defaultAction).disabled(draft == nil)
                }
            }
            .padding(.leading, 10)
        }
        .onAppear { if listId == nil { listId = model.library.options.lists.first?.id } }
    }

    func edit(_ f: (inout OptionsConfig) -> Void) {
        var d = draft ?? model.library.options
        f(&d)
        draft = d
    }

    func add() {
        let v = newValue.trimmingCharacters(in: .whitespaces)
        guard !v.isEmpty, let id = listId else { return }
        edit { o in
            guard let i = o.lists.firstIndex(where: { $0.id == id }), !o.lists[i].items.contains(where: { $0.value.caseInsensitiveCompare(v) == .orderedSame }) else { return }
            o.lists[i].items.append(OptionItem(value: v))
        }
        newValue = ""
    }

    func unmappedValues(_ list: OptionList) -> [String] {
        guard let key = list.deviceKey else { return [] }
        // The user's own captures: values in the built-in samples aren't theirs to map.
        let raws = Set(model.library.ownCaptures.compactMap { Options.deviceValue($0.deviceConstruction[key]) })
        return raws.filter { Options.match(list, $0) == nil }.sorted()
    }
}
