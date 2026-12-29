import AppKit
import Observation
import PickupLabCore
import SwiftUI
import UserNotifications

enum Section: String, CaseIterable, Identifiable, Hashable {
    case library, bulkEdit, compare, qualityControl, toneMap, similar, soundTarget, loadSim, pairing, reports, labels, directControl, batchMeasurement, updates, deviceFiles, syncLog, hidden
    var id: String { rawValue }
    var title: String {
        switch self {
        case .library: "Library"
        case .bulkEdit: "Bulk Edit"
        case .compare: "Compare"
        case .qualityControl: "Quality Control"
        case .toneMap: "Tone Map"
        case .similar: "Find Similar"
        case .soundTarget: "Sound Target"
        case .loadSim: "Load Simulator"
        case .pairing: "Pickup Pairing"
        case .reports: "Reports"
        case .labels: "Labels"
        case .directControl: "Direct Control"
        case .batchMeasurement: "Batch Measurement"
        case .syncLog: "Sync Log"
        case .hidden: "Hidden & Archived"
        case .deviceFiles: "Device Files"
        case .updates: "Updates"
        }
    }
    var icon: String {
        switch self {
        case .library: "square.grid.2x2"
        case .bulkEdit: "tablecells"
        case .compare: "chart.xyaxis.line"
        case .qualityControl: "checkmark.seal"
        case .toneMap: "circle.grid.cross"
        case .similar: "point.3.connected.trianglepath.dotted"
        case .soundTarget: "slider.horizontal.3"
        case .loadSim: "cable.connector"
        case .pairing: "link"
        case .reports: "doc.richtext"
        case .labels: "qrcode"
        case .directControl: "dot.radiowaves.left.and.right"
        case .batchMeasurement: "square.stack.3d.up"
        case .syncLog: "clock.arrow.circlepath"
        case .hidden: "eye.slash"
        case .deviceFiles: "externaldrive.badge.minus"
        case .updates: "arrow.down.doc"
        }
    }
}

@MainActor @Observable
final class AppModel {
    var config: AppConfig
    private(set) var store: Store
    private(set) var library = Library.empty
    /// "Hide sample data" on the Library page (db/samples.json).
    private(set) var samplesHidden = false
    var loadError: String?
    /// Batch folders that couldn't be read, so the message shows once and not after every change.
    private var unreadableBatches: [String] = []

    /// Kept while it plays.
    @ObservationIgnored var sound: NSSound?

    var section: Section? = .library
    var selectedPickup: String?
    /// The batch summary open in Batch Measurement (under the pickup page, if one was opened from it).
    var selectedBatch: String?
    /// Pickups chosen for Compare (max 6) and Reports (max 3).
    var compareIds: [String] = []
    var reportIds: [String] = []
    /// Set when Reports makes one PDF for each pickup in this batch, instead of one report on `reportIds`.
    var reportBatch: String?
    /// Unsaved Bulk Edit changes, kept while you move around the app.
    var bulkDrafts: [String: Pickup] = [:]
    /// Bulk Edit column sort; kept while the app is open so it survives switching pages.
    var bulkSort: [KeyPathComparator<BulkEditView.Row>] = [KeyPathComparator(\BulkEditView.Row[key: "name"])]

    var syncing = false
    /// When the running sync started, and how far it has got (files checked of those to check, new so far).
    var syncStartedAt: Date?
    var syncProgress: SyncProgress?
    var lastSyncMessage: String?
    /// The Tonefinder's software, asked on every connection, and whether its update message is open or has been shown.
    var firmware = FirmwareState.unknown
    var firmwarePrompt = false
    var firmwareAsked = false
    let updater = FirmwareUpdateRunner()
    @ObservationIgnored private var firmwareDevice: String?
    /// Changed copies of existing captures waiting for the user (see Updates page).
    var pendingUpdates: [PendingUpdate] = []
    var lastFullCheck: Date?
    var nextFullCheck: Date?
    var fullChecking = false
    /// Updates to ask about now ("Data change detected on …"). Nil = no prompt showing.
    var updatePrompt: [PendingUpdate]?
    /// True while the user has unsaved work, so the prompt waits instead of interrupting.
    var busyEditing: Bool { !bulkDrafts.isEmpty }
    /// When the device was last checked (manual or background), and when the next background check is due.
    var lastChecked: Date?
    /// Result of the last Local Network permission check, and whether one is running.
    var localNetwork: LocalNetworkAccess.Status?
    var checkingLocalNetwork = false
    /// True when the last device error looks like macOS Local Network privacy blocking us.
    var localNetworkBlocked: Bool {
        if localNetwork == .denied { return true }
        if localNetwork == .granted { return false }
        let msg = lastSyncMessage ?? library.lastSync?.message ?? ""
        return msg.localizedCaseInsensitiveContains("local network access")
    }

    /// Asks macOS for Local Network access (shows its prompt the first time). If it's allowed, syncs straight away;
    /// if it's blocked, opens the right System Settings page.
    func requestLocalNetwork() async {
        checkingLocalNetwork = true
        let s = await LocalNetworkAccess.request()
        checkingLocalNetwork = false
        localNetwork = s
        switch s {
        case .granted:
            toast = "Local network access allowed"
            if deviceConfigured { await sync() }
        case .denied:
            toast = "macOS is blocking local network access. Turn on Pickup Lab in the Local Network list."
            LocalNetworkAccess.openSystemSettings()
        case .undetermined:
            toast = "Couldn't confirm local network access. Check System Settings > Privacy & Security > Local Network."
        }
    }
    var nextCheck: Date?
    var toast: String?
    /// A Settings tab to open on ("settingsReports"); taken and cleared by SettingsView.
    var settingsTabRequest: String?
    /// A backup file opened for import, waiting for the user to review it.
    var backupImport: BackupImportSession?
    var backupBusy = false
    var connectionTest: String?

    private var autoSyncTask: Task<Void, Never>?
    private var syncTask: Task<Void, Never>?
    /// The device address the running sync is talking to, so changing it can stop that sync.
    private var syncingHost: String?
    private var fullCheckTask: Task<Void, Never>?
    private var fullCheckRetryAt: Date?

    /// Measurements started from the app. Nothing else uses the device while one is going.
    let direct = DirectRunner()
    let batchRunner = BatchRunner()
    /// The Tonefinder is measuring or being updated: nothing else may talk to it.
    var measuring: Bool { direct.active || batchRunner.active || updater.running }
    /// The Labels page's choices, kept while you move around the app.
    let labels = LabelsModel()

    static let maxCompare = 6
    static let maxReport = 10

    init() {
        let cfg = AppConfigStore.load()
        config = cfg
        store = Store(paths: DataPaths(cfg), backupsToKeep: cfg.backupsToKeep)
        direct.model = self
        batchRunner.model = self
    }

    var paths: DataPaths { DataPaths(config) }
    var deviceConfigured: Bool { !DeviceClient.cleanHost(config.deviceHost).isEmpty }

    // MARK: lifecycle

    func start() async {
        await reload()
        batchRunner.resume()
        // For demos and testing: PICKUPLAB_OPEN_BACKUP=/path/backup.zip opens the import review on launch.
        if let b = ProcessInfo.processInfo.environment["PICKUPLAB_OPEN_BACKUP"], !b.isEmpty {
            openBackupForImport(URL(filePath: b))
        }
        // For testing: PICKUPLAB_OPEN_PICKUP=<pickup id> opens that pickup's page on launch.
        if let id = ProcessInfo.processInfo.environment["PICKUPLAB_OPEN_PICKUP"], library.view(id) != nil {
            section = .library
            selectedPickup = id
        }
        // For testing: PICKUPLAB_OPEN_BATCH=<folder name> opens that batch's page on launch.
        if let id = ProcessInfo.processInfo.environment["PICKUPLAB_OPEN_BATCH"], library.batch(id) != nil {
            openBatch(id)
        }
        // For testing: PICKUPLAB_SECTION=<Section raw value> opens that section.
        if let raw = ProcessInfo.processInfo.environment["PICKUPLAB_SECTION"], let sec = Section(rawValue: raw) { section = sec }
        // For testing: PICKUPLAB_SIMILAR=<pickup id> opens Find Similar with that pickup as the reference.
        if let id = ProcessInfo.processInfo.environment["PICKUPLAB_SIMILAR"], library.view(id) != nil {
            SimilarView.pending = id; section = .similar
        }
        // For testing: PICKUPLAB_COMPARE=<id>,<id> opens Compare with those pickups.
        if let ids = ProcessInfo.processInfo.environment["PICKUPLAB_COMPARE"], !ids.isEmpty {
            compareIds = ids.split(separator: ",").map(String.init).filter { library.view($0) != nil }
            section = .compare
        }
        // For testing: PICKUPLAB_REPORT=<id>,<id> opens Reports with those pickups.
        if let ids = ProcessInfo.processInfo.environment["PICKUPLAB_REPORT"], !ids.isEmpty {
            reportIds = Array(ids.split(separator: ",").map(String.init).filter { library.view($0) != nil }.prefix(Self.maxReport))
            section = .reports
        }
        // For testing: PICKUPLAB_REPORT_BATCH=<folder name> opens Reports with one report for each of its pickups.
        if let id = ProcessInfo.processInfo.environment["PICKUPLAB_REPORT_BATCH"], library.batch(id) != nil { openBatchReports(id) }
        // For testing: PICKUPLAB_LABELS_BATCH=<folder name> opens Labels with the pickups that passed in a batch.
        if let id = ProcessInfo.processInfo.environment["PICKUPLAB_LABELS_BATCH"], library.batch(id) != nil { openLabels(batch: id) }
        // For documentation screenshots: PICKUPLAB_WINDOW_SIZE=1440x900 sizes the window on launch.
        let env = ProcessInfo.processInfo.environment
        if let spec = env["PICKUPLAB_WINDOW_SIZE"] ?? (env["PICKUPLAB_SNAPSHOT"] != nil ? "1440x900" : nil) {
            let parts = spec.split(separator: "x").compactMap { Double($0) }
            if parts.count == 2 {
                Task { @MainActor in
                    try? await Task.sleep(for: .seconds(1))
                    if let w = NSApp.windows.first(where: { $0.isVisible && $0.contentView != nil }) {
                        w.setFrame(NSRect(x: 40, y: 40, width: parts[0], height: parts[1]), display: true)
                    }
                }
            }
        }
        // For checking a screen without screen-recording access: PICKUPLAB_SNAPSHOT=/path/shot.png draws the
        // window into that PNG a few seconds after launch (PICKUPLAB_SNAPSHOT_DELAY seconds, default 4) and quits.
        // Blurred backgrounds don't come out right, so documentation screenshots use screencapture instead.
        if let out = env["PICKUPLAB_SNAPSHOT"], !out.isEmpty {
            Task { @MainActor in
                try? await Task.sleep(for: .seconds(Double(env["PICKUPLAB_SNAPSHOT_DELAY"] ?? "") ?? 4))
                if let w = NSApp.windows.first(where: { $0.isVisible && $0.contentView != nil }),
                   let view = w.contentView?.superview ?? w.contentView,
                   let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) {
                    view.cacheDisplay(in: view.bounds, to: rep)
                    try? rep.representation(using: .png, properties: [:])?.write(to: URL(filePath: out))
                }
                NSApp.terminate(nil)
            }
            return
        }
        firmwareDevice = deviceKey
        if config.syncOnLaunch && deviceConfigured { await sync() } else { await checkFirmwareIfFree() }
        scheduleAutoSync()
        scheduleFullCheck()
        if config.notifyOnNewCaptures {
            _ = try? await UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound])
        }
    }

    func reload() async {
        do {
            // Older libraries' raw file names are brought in line with new ones (once per launch, and after a restore).
            do { try await store.tidyRawNames() } catch { toast = "Could not rename raw files: \(error.localizedDescription)" }
            let (caps, picks) = try await store.loadWithSamples()
            let opts = try await store.loadOptions()
            let log = (try? await store.loadSyncLog()) ?? []
            let folder = await store.loadBatches()
            let lib = await Task.detached {
                Library(captures: caps.captures, pickups: picks.pickups, options: opts, syncLog: log, batches: folder.batches)
            }.value
            library = lib
            if folder.unreadable != unreadableBatches {
                unreadableBatches = folder.unreadable
                if !unreadableBatches.isEmpty { toast = "Couldn't read these batches: \(unreadableBatches.joined(separator: ", "))" }
            }
            if let b = selectedBatch, lib.batch(b) == nil { selectedBatch = nil }
            if let b = reportBatch, lib.batch(b) == nil { reportBatch = nil }
            samplesHidden = (try? await store.loadSampleState().hidden) ?? false
            loadError = nil
            let u = await store.loadUpdates()
            pendingUpdates = u.pending.sorted { $0.detectedAt > $1.detectedAt }
            lastFullCheck = ISO.date(u.lastFullCheckAt)
            compareIds.removeAll { lib.view($0) == nil }
            reportIds.removeAll { lib.view($0) == nil }
        } catch {
            loadError = "Could not read the data folder: \(error.localizedDescription)"
        }
    }

    /// Persist config. Rebuilds the store if folders changed, and reschedules auto-sync.
    func saveConfig() {
        if syncing, let h = syncingHost, h != "\(config.deviceHost):\(config.devicePort)" { cancelSync() }
        if firmwareDevice != deviceKey {
            // Another address may be another Tonefinder. "Save and Sync" asks as part of the sync.
            firmwareDevice = deviceKey
            (firmware, firmwareAsked, firmwarePrompt) = (.unknown, false, false)
            Task { try? await Task.sleep(for: .milliseconds(300)); await checkFirmwareIfFree() }
        }
        do { try AppConfigStore.save(config) } catch { toast = "Could not save settings: \(error.localizedDescription)" }
        if store.paths != DataPaths(config) {
            store = Store(paths: DataPaths(config), backupsToKeep: config.backupsToKeep)
            Task { await reload(); batchRunner.resume() }
        } else {
            let n = config.backupsToKeep
            Task { await store.setBackupsToKeep(n) }
        }
        scheduleAutoSync()
        scheduleFullCheck()
    }

    // MARK: sync

    func scheduleAutoSync() {
        autoSyncTask?.cancel()
        let minutes = config.autoSyncMinutes
        nextCheck = nil
        guard minutes > 0 else { return }
        autoSyncTask = Task { [weak self] in
            while !Task.isCancelled {
                self?.nextCheck = Date().addingTimeInterval(Double(minutes) * 60)
                try? await Task.sleep(for: .seconds(Double(minutes) * 60))
                if Task.isCancelled { return }
                guard let self, self.deviceConfigured else { continue }
                await self.sync(background: true)
            }
        }
    }

    /// Full checks download every file and compare checksums, so they run hours apart (Settings > Device).
    /// A due check waits for any sync in progress, and never runs within 2 minutes of launch.
    func scheduleFullCheck() {
        fullCheckTask?.cancel()
        nextFullCheck = nil
        let hours = config.fullCheckHours
        guard hours > 0 else { return }
        fullCheckTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(120))
            while !Task.isCancelled {
                guard let self else { return }
                let interval = Double(hours) * 3600
                let due = max((self.lastFullCheck?.addingTimeInterval(interval)) ?? Date(), self.fullCheckRetryAt ?? .distantPast)
                self.nextFullCheck = max(due, Date())
                let wait = due.timeIntervalSinceNow
                if wait > 0 {
                    // Sleep in chunks so a sleeping Mac or a manual full check is picked up.
                    try? await Task.sleep(for: .seconds(min(wait, 900)))
                    continue
                }
                if Task.isCancelled { return }
                if self.syncing || !self.deviceConfigured {
                    try? await Task.sleep(for: .seconds(60))
                    continue
                }
                await self.sync(background: true, full: true)
                // Device off or unreachable: try again in an hour rather than straight away.
                let ran = self.lastFullCheck.map { $0.timeIntervalSinceNow > -300 } ?? false
                self.fullCheckRetryAt = ran ? nil : Date().addingTimeInterval(3600)
            }
        }
    }

    /// Checks the device and downloads anything new. Background checks only log when something happens.
    /// A full check downloads every file and compares checksums, to catch changes that kept the same size.
    func sync(background: Bool = false, full: Bool = false) async {
        guard !syncing, resyncingPickup == nil else { return }
        // The Tonefinder's Wi-Fi is off while it measures, and it takes one connection at a time. The next sync catches up.
        guard !measuring else { if !background { toast = Self.measuringNote }; return }
        guard deviceConfigured else {
            lastSyncMessage = "Set the device address in Settings > Device"
            return
        }
        syncing = true
        syncStartedAt = Date()
        syncProgress = nil
        syncingHost = "\(config.deviceHost):\(config.devicePort)"
        fullChecking = full
        let task = Task { await runSync(background: background, full: full) }
        syncTask = task
        await task.value
        syncTask = nil
        syncingHost = nil
        syncStartedAt = nil
        syncProgress = nil
        fullChecking = false
        syncing = false
    }

    static let measuringNote = "The Tonefinder is busy with a measurement or an update. Try again when it has finished."

    /// Stops the running sync after the file it's on. What it has downloaded so far is kept.
    func cancelSync() {
        syncTask?.cancel()
    }

    private func runSync(background: Bool, full: Bool) async {
        // First of all: is its software new enough? No answer is left for the sync itself to report.
        try? await checkFirmware(timeout: config.listTimeoutSeconds)
        let client = DeviceClient(config: config)
        var opts = SyncOptions(delayBetweenDownloadsMs: config.delayBetweenDownloadsMs, inGuitar: config.inGuitar)
        opts.quiet = background
        opts.fullCheck = full
        opts.askBeforeUpdating = config.askBeforeApplyingUpdates
        opts.progress = { [weak self] p in Task { @MainActor in if self?.syncing == true { self?.syncProgress = p } } }
        let r = await store.sync(from: client, options: opts)
        lastSyncMessage = r.message
        lastChecked = Date()
        await reload()
        if section == .deviceFiles { await refreshDeviceFiles() }
        if !r.newCaptures.isEmpty && config.notifyOnNewCaptures { notify(r) }
        if let names = r.pendingUpdates, !names.isEmpty {
            let fresh = pendingUpdates.filter { names.contains($0.fileName) }
            if config.notifyOnNewCaptures { notifyUpdates(fresh) }
            offerUpdates(fresh)
        }
    }

    /// Ask about new updates, unless the user is mid-edit: then the sidebar shows them and the prompt waits.
    func offerUpdates(_ us: [PendingUpdate]) {
        guard !us.isEmpty else { return }
        if busyEditing {
            toast = "Data change detected on \(Self.fileList(us)). Review it on the Updates page when you're ready."
        } else {
            // One question at a time: the update message offers these when it closes.
            if !firmwarePrompt { updatePrompt = us }
        }
    }

    static func fileList(_ us: [PendingUpdate]) -> String {
        let names = us.map { $0.fileName.replacingOccurrences(of: ".txt", with: "") }
        return names.count <= 2 ? names.joined(separator: " and ") : "\(names.count) files"
    }

    func acceptUpdates(_ ids: [String]) async {
        guard !ids.isEmpty else { return }
        do {
            let r = try await store.acceptUpdates(ids, rule: config.inGuitar)
            await reload()
            toast = Self.acceptMessage(r)
            // A copy that went missing is fetched from the device again and offered again.
            if !r.fetchAgain.isEmpty, !syncing { Task { await sync(background: true) } }
        } catch {
            toast = "Couldn't apply the update: \(error.localizedDescription)"
            await reload()
        }
    }

    static func acceptMessage(_ r: AcceptResult) -> String {
        var parts: [String] = []
        if r.applied > 0 || (r.alreadyInLibrary == 0 && r.fetchAgain.isEmpty) {
            parts.append("Applied \(r.applied) update\(r.applied == 1 ? "" : "s") as new capture versions")
        }
        if r.alreadyInLibrary > 0 {
            parts.append("\(r.alreadyInLibrary) \(r.alreadyInLibrary == 1 ? "was" : "were") already in the library")
        }
        if !r.fetchAgain.isEmpty {
            let names = r.fetchAgain.map { $0.replacingOccurrences(of: ".txt", with: "") }
            let list = names.count <= 2 ? names.joined(separator: " and ") : "\(names.count) files"
            parts.append("The downloaded copy of \(list) was missing, so it will be fetched from the device again")
        }
        return parts.joined(separator: ". ")
    }

    func dismissUpdates(_ ids: [String]) async {
        guard !ids.isEmpty else { return }
        do {
            try await store.dismissUpdates(ids)
            await reload()
            toast = "Ignored. The library is unchanged"
        } catch { toast = error.localizedDescription }
    }

    private func notifyUpdates(_ us: [PendingUpdate]) {
        guard !us.isEmpty else { return }
        let c = UNMutableNotificationContent()
        c.title = "Pickup Lab"
        c.body = "Data change detected on \(Self.fileList(us)). Open Pickup Lab to accept or ignore."
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: "updates-" + ISO.now(), content: c, trigger: nil))
    }

    func testConnection() async {
        guard !measuring else { connectionTest = Self.measuringNote; return }
        connectionTest = "Testing…"
        connectionTest = await Self.testConnection(config)
    }

    private func notify(_ r: SyncLogEntry) {
        let c = UNMutableNotificationContent()
        c.title = "Pickup Lab"
        let names = r.newCaptures.compactMap { library.capture($0)?.name }
        c.body = "\(r.newCaptures.count) new capture\(r.newCaptures.count == 1 ? "" : "s"): " + names.prefix(4).joined(separator: ", ")
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: r.at, content: c, trigger: nil))
    }

    // MARK: edits

    func save(_ p: Pickup) async {
        await saveMany([p])
    }

    /// Save several edited pickups at once. Measurements and capture lists are protected by the store.
    @discardableResult
    func saveMany(_ ps: [Pickup]) async -> Bool {
        let ps = ps.filter { !$0.isSample } // built-in samples are read-only
        guard !ps.isEmpty else { return true }
        do {
            try await store.updatePickups(ps)
            await reload()
            if ps.count > 1 {
                toast = "Saved changes to \(ps.count) pickups"
            }
            return true
        } catch { toast = error.localizedDescription; return false }
    }

    /// The pickup being re-synced from the analyser, if any (the device serves one connection at a time).
    var resyncingPickup: String?

    /// Download a pickup's files again and replace its edited values with the analyser's. The page asks first.
    func resync(_ pickupId: String) async {
        guard deviceConfigured else { toast = "Set the device address in Settings > Device"; return }
        guard !syncing, resyncingPickup == nil else { toast = "Wait for the sync to finish, then try again"; return }
        guard !measuring else { toast = Self.measuringNote; return }
        resyncingPickup = pickupId
        defer { resyncingPickup = nil }
        let r = await store.resyncPickup(pickupId, from: DeviceClient(config: config), rule: config.inGuitar)
        await reload()
        toast = Self.resyncMessage(r, name: { [library] in library.view($0)?.name ?? $0 })
    }

    static func resyncMessage(_ r: ResyncResult, name: (String) -> String) -> String {
        if let e = r.error { return "Not re-synced. " + e }
        var parts = [r.added.isEmpty ? "Re-synced: the analyser's copy was already in the library"
                                     : "Re-synced: added the analyser's copy as the newest version"]
        if !r.clearedFields.isEmpty {
            parts.append("\(r.clearedFields.count) edited value\(r.clearedFields.count == 1 ? "" : "s") went back to the analyser's")
        }
        for (f, p) in r.elsewhere.sorted(by: { $0.key < $1.key }) {
            parts.append("the copy of \(f.replacingOccurrences(of: ".txt", with: "")) is in \(name(p)); merge it from this page to bring it here")
        }
        if !r.notOnDevice.isEmpty { parts.append("not on the analyser any more: " + r.notOnDevice.joined(separator: ", ")) }
        return parts.joined(separator: ". ")
    }

    func merge(into target: String, from source: String) async {
        guard !SampleLibrary.isSample(target), !SampleLibrary.isSample(source) else { return }
        do { try await store.mergePickups(into: target, from: source); await reload() } catch { toast = error.localizedDescription }
        if selectedPickup == source { selectedPickup = target }
    }

    // MARK: hide / archive

    func setStatus(_ status: PickupStatus, _ ids: [String]) async {
        guard !ids.isEmpty else { return }
        do {
            try await store.setStatus(status, for: ids)
            if status != .active {
                compareIds.removeAll { ids.contains($0) }
                reportIds.removeAll { ids.contains($0) }
                if let s = selectedPickup, ids.contains(s), section == .library || section == .batchMeasurement { selectedPickup = nil }
            }
            await reload()
            let n = ids.count == 1 ? (library.view(ids[0])?.name ?? "1 pickup") : "\(ids.count) pickups"
            toast = status == .active ? "Restored \(n) to the library" : "\(status.label): \(n)"
        } catch { toast = error.localizedDescription }
    }

    func setSamplesHidden(_ hidden: Bool) async {
        do {
            try await store.setSamplesHidden(hidden)
            await reload()
            if hidden, let s = selectedPickup, SampleLibrary.isSample(s) { selectedPickup = nil }
            compareIds.removeAll { library.view($0) == nil }
            reportIds.removeAll { library.view($0) == nil }
        } catch { toast = error.localizedDescription }
    }

    func deleteFromLibrary(_ ids: [String], trashRaw: Bool) async {
        let ids = ids.filter { !SampleLibrary.isSample($0) } // built-in samples can be archived, never deleted
        guard !ids.isEmpty else { return }
        do {
            let r = try await store.deleteFromLibrary(ids, trashRaw: trashRaw)
            compareIds.removeAll { ids.contains($0) }
            reportIds.removeAll { ids.contains($0) }
            if let s = selectedPickup, ids.contains(s) { selectedPickup = nil }
            await reload()
            toast = "Deleted \(r.pickups) pickup\(r.pickups == 1 ? "" : "s") from the library"
                + (trashRaw ? " (\(r.rawTrashed) raw file\(r.rawTrashed == 1 ? "" : "s") moved to Trash)" : "")
        } catch { toast = error.localizedDescription }
    }

    // MARK: device files

    var deviceFiles: [DeviceFile] = []
    var deviceFilesError: String?
    var deviceBusy = false
    var deviceIndex: [String: IndexEntry] = [:]
    var verifiedBackups: Set<String> = []

    func refreshDeviceFiles() async {
        guard deviceConfigured else { deviceFilesError = "Set the device address in Settings > Device"; return }
        guard !measuring else { deviceFilesError = Self.measuringNote; return }
        deviceBusy = true
        defer { deviceBusy = false }
        do {
            let files = try await DeviceClient(config: config).list()
            deviceFiles = files.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
            deviceFilesError = nil
        } catch {
            deviceFilesError = error.localizedDescription
        }
        await refreshBackupStatus()
    }

    func refreshBackupStatus() async {
        deviceIndex = (try? await store.loadCaptures().index) ?? [:]
        var ok: Set<String> = []
        for f in deviceFiles where await store.hasVerifiedBackup(f.name, size: f.size) { ok.insert(f.name) }
        verifiedBackups = ok
    }

    /// Deletes the given files from the Tonefinder (only those with a verified local backup).
    func deleteFromDevice(_ files: [DeviceFile], thenMark status: PickupStatus?) async -> [DeviceDeleteResult] {
        guard !measuring else { toast = Self.measuringNote; return [] }
        deviceBusy = true
        let results = await store.deleteFromDevice(files, device: DeviceClient(config: config))
        deviceBusy = false
        if let status {
            let deleted = Set(results.filter(\.ok).map(\.name))
            let ids = Set(files.filter { deleted.contains($0.name) }.compactMap { library.viewForDeviceFile($0.name, index: deviceIndex)?.id })
            if !ids.isEmpty { await setStatus(status, Array(ids)) }
        }
        await reload()
        await refreshDeviceFiles()
        let ok = results.filter(\.ok).count, bad = results.count - ok
        toast = "Deleted \(ok) file\(ok == 1 ? "" : "s") from the device" + (bad > 0 ? ", \(bad) not deleted" : "")
        return results
    }

    /// The Tonefinder's files, or an error that says why they can't be listed.
    func listDevice() async throws -> [DeviceFile] {
        struct Problem: LocalizedError { var errorDescription: String? }
        guard deviceConfigured else { throw Problem(errorDescription: "Set the device address in Settings > Device") }
        guard !measuring else { throw Problem(errorDescription: Self.measuringNote) }
        return try await DeviceClient(config: config).list()
    }

    /// Cleans up batches. The Tonefinder comes first: its files can only be deleted while the library still has their
    /// copies, so if one fails the library is left alone. Returns the files that weren't deleted.
    func cleanUp(_ plan: BatchCleanup, files: [DeviceFile], choice: BatchCleanup.LibraryChoice, trashRaw: Bool) async -> [DeviceDeleteResult] {
        guard !measuring else { return [.init(name: "Tonefinder", ok: false, message: Self.measuringNote)] }
        var done: [String] = []
        if !files.isEmpty {
            let failed = await deleteFromDevice(files, thenMark: nil).filter { !$0.ok }
            guard failed.isEmpty else { return failed }
            done.append("\(files.count) file\(files.count == 1 ? "" : "s") from the Tonefinder")
        }
        if choice != .leave {
            let ids = plan.pickups.map(\.id)
            let batches = choice == .everything ? plan.batchIds : []
            do {
                let r = try await store.deleteFromLibrary(ids, trashRaw: trashRaw, batches: batches)
                compareIds.removeAll { ids.contains($0) }
                reportIds.removeAll { ids.contains($0) }
                if let s = selectedPickup, ids.contains(s) { selectedPickup = nil }
                await reload()
                if r.pickups > 0 { done.append("\(r.pickups) pickup\(r.pickups == 1 ? "" : "s") from the library") }
                if !batches.isEmpty { done.append("\(batches.count) batch\(batches.count == 1 ? "" : "es")") }
            } catch {
                await reload()
                toast = "Couldn't clean up the library: \(error.localizedDescription)"
                return []
            }
        }
        toast = "Deleted " + done.joined(separator: ", ")
        return []
    }

    func split(_ captureId: String) async {
        do {
            if let id = try await store.splitCapture(captureId) { await reload(); toast = "Split into new pickup \(id)" }
        } catch { toast = error.localizedDescription }
    }

    func saveOptions(_ o: OptionsConfig) async {
        do { try await store.saveOptions(o); await reload() } catch { toast = error.localizedDescription }
    }

    func importFiles(_ urls: [URL]) async {
        do {
            let r = try await store.importFiles(urls, rule: config.inGuitar)
            toast = "Imported \(r.added), already known \(r.skipped)" + (r.errors.isEmpty ? "" : ", \(r.errors.count) failed")
            await reload()
        } catch { toast = error.localizedDescription }
    }

    func reimport() async {
        do {
            let r = try await store.reimportFromRaw(rule: config.inGuitar)
            toast = "Rebuilt \(r.captures) captures from \(r.files) raw files" + (r.errors > 0 ? " (\(r.errors) errors)" : "")
            await reload()
        } catch { toast = error.localizedDescription }
    }

    func reapplyInGuitar() async {
        do {
            let n = try await store.reapplyInGuitar(config.inGuitar)
            toast = "\(n) capture\(n == 1 ? "" : "s") changed"
            await reload()
        } catch { toast = error.localizedDescription }
    }

    func restore(_ backup: String) async {
        do { try await store.restoreBackup(backup); toast = "Restored \(backup)"; await reload() } catch { toast = error.localizedDescription }
    }

    // MARK: selections

    func toggleCompare(_ id: String) {
        if let i = compareIds.firstIndex(of: id) { compareIds.remove(at: i) }
        else if compareIds.count < Self.maxCompare { compareIds.append(id) }
        else { toast = "Compare holds up to \(Self.maxCompare) pickups" }
    }

    func toggleReport(_ id: String) {
        if let i = reportIds.firstIndex(of: id) { reportIds.remove(at: i) }
        else if reportIds.count < Self.maxReport { reportIds.append(id) }
        else { toast = "A report covers up to \(Self.maxReport) pickups" }
    }

    /// The help page for what's on screen: the pickup page, or the sidebar section's topic.
    var helpTopic: String? {
        let s = section ?? .library
        if s == .library || s == .batchMeasurement, let id = selectedPickup, library.view(id) != nil { return HelpTopics.pickup }
        if s == .batchMeasurement, selectedBatch != nil { return HelpTopics.batch }
        return HelpTopics.byKey[s.rawValue]
    }

    /// The sidebar and the Go menu: Library and Batch Measurement open at their first page, not a pickup left open there.
    func goTo(_ s: Section) {
        if s == .library || s == .batchMeasurement { selectedPickup = nil; selectedBatch = nil }
        section = s
    }

    func open(_ pickupId: String) {
        section = .library
        selectedPickup = pickupId
        selectedBatch = nil
    }

    func openBatch(_ id: String) {
        section = .batchMeasurement
        selectedPickup = nil
        selectedBatch = id
    }

    /// Opens Reports, set to make one PDF for each pickup in a batch.
    func openBatchReports(_ id: String) {
        reportBatch = id
        section = .reports
    }

    /// Opens Labels with a batch's pickups ticked: by default the ones that passed.
    func openLabels(batch id: String) {
        labels.choose(batch: id, passedOnly: true, library)
        section = .labels
    }

    func openLabels(pickup id: String) {
        labels.choose(pickup: id)
        section = .labels
    }

    func reveal(_ url: URL) {
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        NSWorkspace.shared.activateFileViewerSelecting([url])
    }

    // MARK: branding

    /// Cached so the window background isn't re-read from disk on every redraw.
    @ObservationIgnored private var bgCache: (path: String, image: NSImage?)?
    var backgroundImage: NSImage? {
        let p = config.backgroundImagePath
        guard !p.isEmpty else { return nil }
        if let c = bgCache, c.path == p { return c.image }
        let img = NSImage(contentsOf: DataPaths.resolve(p))
        bgCache = (p, img)
        return img
    }

    var logo: NSImage? {
        guard !config.logoPath.isEmpty else { return nil }
        return NSImage(contentsOf: DataPaths.resolve(config.logoPath))
    }
}
