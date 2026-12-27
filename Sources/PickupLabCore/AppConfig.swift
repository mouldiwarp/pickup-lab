import Foundation

/// App configuration. Kept outside the data folder (because it says where the data folder is),
/// in ~/Library/Application Support/PickupLab/config.json. Every field is editable in Settings.
public struct AppConfig: Codable, Sendable, Hashable {
    // Storage
    public var dataRoot: String = AppConfig.defaultDataRoot
    /// Optional overrides; empty = inside dataRoot.
    public var rawFolder: String = ""
    public var reportsFolder: String = ""
    public var backupsFolder: String = ""
    public var backupsToKeep: Int = 20

    // Device
    /// Host name or IP of the Tonefinder. Empty until set in Settings.
    public var deviceHost: String = ""
    public var devicePort: Int = 80
    public var listTimeoutSeconds: Double = 5
    public var downloadTimeoutSeconds: Double = 15
    public var retries: Int = 1
    public var delayBetweenDownloadsMs: Int = 0

    // Sync
    public var autoSyncMinutes: Int = 10 // 0 = off
    public var syncOnLaunch: Bool = true
    public var notifyOnNewCaptures: Bool = true
    /// Play a sound when a measurement started from the app ends.
    public var measuringSounds: Bool = true
    /// Hours between full checks (every file downloaded and compared by checksum). 0 = off.
    public var fullCheckHours: Int = 24
    /// Hold changed copies of existing captures until the user accepts them.
    public var askBeforeApplyingUpdates: Bool = true

    // Capture rules
    public var inGuitar = InGuitarRule()

    // Reports
    public var companyName: String = ""
    public var reportFooter: String = "Individually measured pickups"
    public var reportSignOff: String = ""
    /// Path to a logo image (PNG/JPEG/PDF); empty = text only.
    public var logoPath: String = ""
    public var paper: Paper = .a4
    public var openPdfAfterExport: Bool = true

    // Appearance
    /// Photo shown faintly behind the app (PNG/JPEG); empty = plain dark atmosphere.
    public var backgroundImagePath: String = ""
    /// 0…1 strength of the background photo.
    public var backgroundOpacity: Double = 0.3
    public var showBackground: Bool = true

    // Load model defaults (Load Simulator and report "In a typical guitar")
    public var load = LoadParams.standard

    public enum Paper: String, Codable, Sendable, CaseIterable, Identifiable {
        case a4, letter
        public var id: String { rawValue }
        public var label: String { self == .a4 ? "A4" : "US Letter" }
        /// Points (1/72 in).
        public var size: CGSize { self == .a4 ? CGSize(width: 595, height: 842) : CGSize(width: 612, height: 792) }
    }

    public init() {}

    public static let defaultDataRoot = "~/Documents/Pickup Lab"

    public var deviceBaseDescription: String {
        deviceHost.isEmpty ? "not set" : (devicePort == 80 ? "http://\(deviceHost)" : "http://\(deviceHost):\(devicePort)")
    }

    // Decode tolerantly so new fields can be added without breaking old config files.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = AppConfig()
        func v<T: Decodable>(_ k: CodingKeys, _ def: T) -> T { (try? c.decodeIfPresent(T.self, forKey: k)) ?? def }
        dataRoot = v(.dataRoot, d.dataRoot)
        rawFolder = v(.rawFolder, d.rawFolder)
        reportsFolder = v(.reportsFolder, d.reportsFolder)
        backupsFolder = v(.backupsFolder, d.backupsFolder)
        backupsToKeep = v(.backupsToKeep, d.backupsToKeep)
        deviceHost = v(.deviceHost, d.deviceHost)
        devicePort = v(.devicePort, d.devicePort)
        listTimeoutSeconds = v(.listTimeoutSeconds, d.listTimeoutSeconds)
        downloadTimeoutSeconds = v(.downloadTimeoutSeconds, d.downloadTimeoutSeconds)
        retries = v(.retries, d.retries)
        delayBetweenDownloadsMs = v(.delayBetweenDownloadsMs, d.delayBetweenDownloadsMs)
        autoSyncMinutes = v(.autoSyncMinutes, d.autoSyncMinutes)
        syncOnLaunch = v(.syncOnLaunch, d.syncOnLaunch)
        notifyOnNewCaptures = v(.notifyOnNewCaptures, d.notifyOnNewCaptures)
        measuringSounds = v(.measuringSounds, d.measuringSounds)
        fullCheckHours = v(.fullCheckHours, d.fullCheckHours)
        askBeforeApplyingUpdates = v(.askBeforeApplyingUpdates, d.askBeforeApplyingUpdates)
        inGuitar = v(.inGuitar, d.inGuitar)
        companyName = v(.companyName, d.companyName)
        reportFooter = v(.reportFooter, d.reportFooter)
        reportSignOff = v(.reportSignOff, d.reportSignOff)
        logoPath = v(.logoPath, d.logoPath)
        paper = v(.paper, d.paper)
        openPdfAfterExport = v(.openPdfAfterExport, d.openPdfAfterExport)
        load = v(.load, d.load)
        backgroundImagePath = v(.backgroundImagePath, d.backgroundImagePath)
        backgroundOpacity = v(.backgroundOpacity, d.backgroundOpacity)
        showBackground = v(.showBackground, d.showBackground)
    }
}

public enum AppConfigStore {
    /// `PICKUPLAB_CONFIG=/path/config.json` points the app at a different settings file
    /// (used for demo data and documentation screenshots).
    public static var url: URL {
        if let custom = ProcessInfo.processInfo.environment["PICKUPLAB_CONFIG"], !custom.isEmpty {
            return URL(fileURLWithPath: (custom as NSString).expandingTildeInPath)
        }
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return base.appending(path: "PickupLab/config.json")
    }

    public static func load(from url: URL = AppConfigStore.url) -> AppConfig {
        guard let data = try? Data(contentsOf: url) else { return AppConfig() }
        return (try? JSONDecoder().decode(AppConfig.self, from: data)) ?? AppConfig()
    }

    public static func save(_ cfg: AppConfig, to url: URL = AppConfigStore.url) throws {
        try JSONFile.write(cfg, to: url)
    }
}

/// Resolved folder locations for a config.
public struct DataPaths: Sendable, Hashable {
    public var root: URL
    public var raw: URL
    public var reports: URL
    public var backups: URL

    public init(_ cfg: AppConfig) {
        root = DataPaths.resolve(cfg.dataRoot)
        raw = cfg.rawFolder.isEmpty ? root.appending(path: "raw") : DataPaths.resolve(cfg.rawFolder)
        reports = cfg.reportsFolder.isEmpty ? root.appending(path: "reports") : DataPaths.resolve(cfg.reportsFolder)
        backups = cfg.backupsFolder.isEmpty ? root.appending(path: "backups") : DataPaths.resolve(cfg.backupsFolder)
    }

    public init(root: URL) {
        self.root = root
        raw = root.appending(path: "raw")
        reports = root.appending(path: "reports")
        backups = root.appending(path: "backups")
    }

    public static func resolve(_ p: String) -> URL {
        URL(filePath: (p as NSString).expandingTildeInPath).standardizedFileURL
    }

    public var db: URL { root.appending(path: "db") }
    public var config: URL { root.appending(path: "config") }
    public var captures: URL { db.appending(path: "captures.json") }
    public var pickups: URL { db.appending(path: "pickups.json") }
    public var syncLog: URL { db.appending(path: "sync-log.json") }
    public var updates: URL { db.appending(path: "updates.json") }
    /// Which built-in samples are archived (SampleState).
    public var samples: URL { db.appending(path: "samples.json") }
    /// Changed files from the device waiting to be accepted (kept out of raw/ so a rebuild never applies them).
    public var incoming: URL { root.appending(path: "incoming") }
    public var options: URL { config.appending(path: "options.json") }
    /// One folder per batch: batch.json and a copy of the master's capture.
    public var batches: URL { root.appending(path: "batches") }
    public var specs: URL { reports.appending(path: "specs") }

    /// Capture.rawPath is stored as "raw/<day>/<file>" for compatibility. Map it to the configured raw folder.
    public func rawFile(_ rawPath: String) -> URL {
        let rel = rawPath.hasPrefix("raw/") ? String(rawPath.dropFirst(4)) : rawPath
        return raw.appending(path: rel)
    }
}

/// JSON helpers: pretty, stable key order, atomic writes.
public enum JSONFile {
    public static func read<T: Decodable>(_ type: T.Type, from url: URL) throws -> T? {
        guard FileManager.default.fileExists(atPath: url.path) else { return nil }
        return try JSONDecoder().decode(T.self, from: Data(contentsOf: url))
    }

    public static func write<T: Encodable>(_ value: T, to url: URL) throws {
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        let enc = JSONEncoder()
        enc.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        // Data.write(.atomic) writes a temp file and renames it into place.
        try enc.encode(value).write(to: url, options: .atomic)
    }
}
