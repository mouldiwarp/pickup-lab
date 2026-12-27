import Foundation

// MARK: - Tone DNA

public enum DnaAxis: String, CaseIterable, Codable, Sendable, Identifiable {
    case brightness, clarity, compression, attack, body
    public var id: String { rawValue }
    public var label: String { rawValue.capitalized }
    public var help: String {
        switch self {
        case .brightness: "How much upper-mid and treble sparkle the pickup delivers."
        case .clarity: "Note separation and definition in chords, especially with drive."
        case .compression: "How much the pickup evens out picking dynamics. Higher feels smoother, lower feels more touch-sensitive."
        case .attack: "How fast and pronounced the front edge of each note is."
        case .body: "Low-mid weight and warmth."
        }
    }
}

public struct ToneDna: Codable, Sendable, Hashable {
    public var brightness: Double
    public var clarity: Double
    public var compression: Double
    public var attack: Double
    public var body: Double

    public init(brightness: Double, clarity: Double, compression: Double, attack: Double, body: Double) {
        self.brightness = brightness
        self.clarity = clarity
        self.compression = compression
        self.attack = attack
        self.body = body
    }

    public static let zero = ToneDna(brightness: 0, clarity: 0, compression: 0, attack: 0, body: 0)
    public static let neutral = ToneDna(brightness: 50, clarity: 50, compression: 50, attack: 50, body: 50)

    public subscript(axis: DnaAxis) -> Double {
        get {
            switch axis {
            case .brightness: brightness
            case .clarity: clarity
            case .compression: compression
            case .attack: attack
            case .body: body
            }
        }
        set {
            switch axis {
            case .brightness: brightness = newValue
            case .clarity: clarity = newValue
            case .compression: compression = newValue
            case .attack: attack = newValue
            case .body: body = newValue
            }
        }
    }

    /// RMS distance across the five axes (0–100 scale).
    public func distance(to o: ToneDna) -> Double {
        (DnaAxis.allCases.reduce(0) { $0 + pow(self[$1] - o[$1], 2) } / Double(DnaAxis.allCases.count)).squareRoot()
    }
}

// MARK: - Measurements

public enum MetricKey: String, CaseIterable, Codable, Sendable, Identifiable {
    case resistance, resistance20C, capacitancePf, inductanceH, temperatureC
    case selfResonantHz, selfResonantPeakDb, loadedResonantHz, loadedResonantPeakDb
    case qUnloaded, qLoaded, inductanceResonanceHz, loadedPeakLossDb, seriesQ
    case calculatedLoadedResonantHz, gauss
    public var id: String { rawValue }
}

/// Numeric measurements from a capture's META block. nil = blank / nan on the device.
public struct Metrics: Codable, Sendable, Hashable {
    public var resistance: Double?
    public var resistance20C: Double?
    public var capacitancePf: Double?
    public var inductanceH: Double?
    public var temperatureC: Double?
    public var selfResonantHz: Double?
    public var selfResonantPeakDb: Double?
    public var loadedResonantHz: Double?
    public var loadedResonantPeakDb: Double?
    public var qUnloaded: Double?
    public var qLoaded: Double?
    public var inductanceResonanceHz: Double?
    public var loadedPeakLossDb: Double?
    public var seriesQ: Double?
    public var calculatedLoadedResonantHz: Double?
    public var gauss: Double?

    public init() {}

    public subscript(key: MetricKey) -> Double? {
        get {
            switch key {
            case .resistance: resistance
            case .resistance20C: resistance20C
            case .capacitancePf: capacitancePf
            case .inductanceH: inductanceH
            case .temperatureC: temperatureC
            case .selfResonantHz: selfResonantHz
            case .selfResonantPeakDb: selfResonantPeakDb
            case .loadedResonantHz: loadedResonantHz
            case .loadedResonantPeakDb: loadedResonantPeakDb
            case .qUnloaded: qUnloaded
            case .qLoaded: qLoaded
            case .inductanceResonanceHz: inductanceResonanceHz
            case .loadedPeakLossDb: loadedPeakLossDb
            case .seriesQ: seriesQ
            case .calculatedLoadedResonantHz: calculatedLoadedResonantHz
            case .gauss: gauss
            }
        }
        set {
            switch key {
            case .resistance: resistance = newValue
            case .resistance20C: resistance20C = newValue
            case .capacitancePf: capacitancePf = newValue
            case .inductanceH: inductanceH = newValue
            case .temperatureC: temperatureC = newValue
            case .selfResonantHz: selfResonantHz = newValue
            case .selfResonantPeakDb: selfResonantPeakDb = newValue
            case .loadedResonantHz: loadedResonantHz = newValue
            case .loadedResonantPeakDb: loadedResonantPeakDb = newValue
            case .qUnloaded: qUnloaded = newValue
            case .qLoaded: qLoaded = newValue
            case .inductanceResonanceHz: inductanceResonanceHz = newValue
            case .loadedPeakLossDb: loadedPeakLossDb = newValue
            case .seriesQ: seriesQ = newValue
            case .calculatedLoadedResonantHz: calculatedLoadedResonantHz = newValue
            case .gauss: gauss = newValue
            }
        }
    }
}

/// Bode magnitude data: frequency (Hz), unloaded dB, loaded dB.
public struct CurveData: Codable, Sendable, Hashable {
    public var freq: [Double]
    public var unloaded: [Double?]
    public var loaded: [Double?]
    public init(freq: [Double] = [], unloaded: [Double?] = [], loaded: [Double?] = []) {
        self.freq = freq
        self.unloaded = unloaded
        self.loaded = loaded
    }
}

public enum CurveKind: String, Sendable, CaseIterable {
    case loaded, unloaded
}

public struct ParsedCapture: Sendable {
    public var name: String
    public var measuredAt: String?
    public var comments: String
    public var metrics: Metrics
    public var integrity: [String]
    public var deviceDna: ToneDna?
    public var deviceConstruction: [String: String]
    public var meta: [String: String]
    public var data: CurveData
    public var hasUnloaded: Bool
    public var hasLoaded: Bool
}

/// One imported capture file. JSON layout matches db/captures.json.
public struct Capture: Codable, Sendable, Identifiable, Hashable {
    public var id: String // first 16 hex chars of sha256
    public var sha256: String
    public var fileName: String // name on the device, e.g. "G_PAF.txt"
    public var deviceSize: Int
    public var rawPath: String // "raw/<day>/<file>": relative to the raw folder's parent
    public var importedAt: String
    public var inGuitar: Bool
    public var version: Int
    public var previousId: String?
    public var pickupId: String

    public var name: String
    public var measuredAt: String?
    public var comments: String
    public var metrics: Metrics
    public var integrity: [String]
    public var deviceDna: ToneDna?
    public var deviceConstruction: [String: String]
    public var meta: [String: String]
    public var data: CurveData
    public var hasUnloaded: Bool
    public var hasLoaded: Bool

    public static func == (a: Capture, b: Capture) -> Bool { a.id == b.id && a.pickupId == b.pickupId && a.inGuitar == b.inGuitar }
    public func hash(into h: inout Hasher) { h.combine(id) }

    /// Loaded curve where present (always for in-guitar captures), otherwise unloaded.
    public var primaryKind: CurveKind { hasLoaded ? .loaded : .unloaded }
    public var sortDate: String { measuredAt ?? importedAt }
}

/// A physical pickup: groups bench and in-guitar captures and holds user-entered details.
public struct Pickup: Codable, Sendable, Identifiable, Hashable {
    public var id: String
    public var name: String
    public var captureIds: [String]
    /// User-chosen construction values (keys are option list ids or free-field ids). Override device values.
    public var construction: [String: String]
    public var maker: String
    public var model: String
    public var serial: String
    public var guitar: String
    public var notes: String
    public var tags: [String]
    public var createdAt: String
    public var updatedAt: String
    /// nil / "active" = shown everywhere; "hidden" or "archived" = only on the Hidden & Archived page.
    public var status: PickupStatus? = nil

    public var effectiveStatus: PickupStatus { status ?? .active }
    public var isVisible: Bool { effectiveStatus == .active }
}

public enum PickupStatus: String, Codable, Sendable, CaseIterable, Identifiable {
    case active, hidden, archived
    public var id: String { rawValue }
    public var label: String { rawValue.capitalized }
}

// MARK: - Dropdown options

public struct OptionItem: Codable, Sendable, Hashable, Identifiable {
    public var value: String
    public var label: String
    public var aliases: [String]
    public var archived: Bool?
    public var id: String { value }
    public init(value: String, label: String? = nil, aliases: [String] = [], archived: Bool? = nil) {
        self.value = value
        self.label = label ?? value
        self.aliases = aliases
        self.archived = archived
    }
    public var isArchived: Bool { archived ?? false }
}

public struct OptionList: Codable, Sendable, Hashable, Identifiable {
    public var id: String
    public var label: String
    /// Device META key that feeds this list, if any.
    public var deviceKey: String?
    public var items: [OptionItem]
}

public struct OptionsConfig: Codable, Sendable, Hashable {
    public var lists: [OptionList]
    public init(lists: [OptionList]) { self.lists = lists }
}

// MARK: - Databases

/// Result of deleting one file from the device.
public struct DeviceDeleteResult: Sendable, Hashable {
    public var name: String
    public var ok: Bool
    public var message: String
    public init(name: String, ok: Bool, message: String) { self.name = name; self.ok = ok; self.message = message }
}

public struct SyncLogEntry: Codable, Sendable, Hashable, Identifiable {
    public var at: String
    public var ok: Bool
    public var message: String
    public var listed: Int
    public var downloaded: [String]
    public var newCaptures: [String]
    public var unchanged: Int
    public var errors: [String]
    public var offline: Bool?
    /// Files deleted from the device by the Device Files page.
    public var deleted: [String]? = nil
    /// Changed files held for the user to accept (file names).
    public var pendingUpdates: [String]? = nil
    /// True for a full check (every file downloaded and compared by checksum).
    public var fullCheck: Bool? = nil
    public var id: String { at + message }
}

/// One META value that differs between the stored capture and the updated file on the device.
public struct FieldChange: Codable, Sendable, Hashable {
    public var key: String
    public var old: String
    public var new: String
}

/// A changed copy of a capture the library already has, held until the user accepts or ignores it.
/// Nothing in the library changes until it's accepted.
public struct PendingUpdate: Codable, Sendable, Hashable, Identifiable {
    public var id: String // first 16 hex chars of the new file's sha256
    public var sha256: String
    public var fileName: String
    public var size: Int
    public var detectedAt: String
    /// "sync" (size changed) or "full check" (checksum changed).
    public var via: String
    /// File name inside the data folder's incoming/ folder.
    public var stagedFile: String
    public var previousCaptureId: String?
    public var pickupId: String?
    public var changes: [FieldChange]
    public var curveChanged: Bool
}

/// db/updates.json: updates waiting for the user, ones they chose to ignore, and when the last full check ran.
public struct UpdatesDb: Codable, Sendable, Hashable {
    public var pending: [PendingUpdate] = []
    /// fileName -> sha256 values the user chose to ignore, so they aren't offered again.
    public var dismissed: [String: [String]] = [:]
    public var lastFullCheckAt: String?
    public init() {}
}

public struct IndexEntry: Codable, Sendable, Hashable {
    public var size: Int
    public var captureId: String
}

public struct CapturesDb: Codable, Sendable {
    public var captures: [Capture]
    /// fileName -> size + capture id of the last version seen on the device.
    public var index: [String: IndexEntry]
    /// Captures deleted from the library. Syncs and "rebuild from raw" skip them so they don't come back.
    public var deletedIds: [String]? = nil
    public init(captures: [Capture] = [], index: [String: IndexEntry] = [:], deletedIds: [String]? = nil) {
        self.captures = captures
        self.index = index
        self.deletedIds = deletedIds
    }
}

public struct PickupsDb: Codable, Sendable {
    public var pickups: [Pickup]
    public init(pickups: [Pickup] = []) { self.pickups = pickups }
}

// MARK: - Reports

public struct ReportSections: Codable, Sendable, Hashable {
    public var cover = true
    public var perPickup = true
    public var comparison = true
    public var loadModel = true
    public var glossary = true
    /// Tone DNA radar on each pickup page.
    public var toneDna = true
    /// Quality Control page: each other pickup checked against `ReportSpec.qcReferenceId`.
    public var qualityControl = false
    /// Comparison page: plot the unloaded (pickup on its own) responses instead of the loaded ones.
    public var comparisonUnloaded = false
    public init() {}

    enum CodingKeys: String, CodingKey { case cover, perPickup, comparison, loadModel, glossary, toneDna, qualityControl, comparisonUnloaded }

    /// Reports saved before a section existed get its default.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = ReportSections()
        cover = try c.decodeIfPresent(Bool.self, forKey: .cover) ?? d.cover
        perPickup = try c.decodeIfPresent(Bool.self, forKey: .perPickup) ?? d.perPickup
        comparison = try c.decodeIfPresent(Bool.self, forKey: .comparison) ?? d.comparison
        loadModel = try c.decodeIfPresent(Bool.self, forKey: .loadModel) ?? d.loadModel
        glossary = try c.decodeIfPresent(Bool.self, forKey: .glossary) ?? d.glossary
        toneDna = try c.decodeIfPresent(Bool.self, forKey: .toneDna) ?? d.toneDna
        qualityControl = try c.decodeIfPresent(Bool.self, forKey: .qualityControl) ?? d.qualityControl
        comparisonUnloaded = try c.decodeIfPresent(Bool.self, forKey: .comparisonUnloaded) ?? d.comparisonUnloaded
    }
}

public struct ReportSpec: Codable, Sendable, Hashable, Identifiable {
    public var id: String
    public var createdAt: String
    public var pickupIds: [String]
    public var title: String
    public var customer: String
    public var build: String
    public var serial: String
    public var guitar: String
    public var voicing: String
    public var sections: ReportSections
    /// Quality Control page: the reference pickup, and the tolerances used (recorded at export).
    public var qcReferenceId: String?
    public var qcTolerances: [QcTolerance]?
    /// The exported file's name in the reports folder. For a batch, the folder holding one PDF per pickup.
    public var pdf: String?
    /// One report for each pickup in this batch (its folder name), instead of one report on `pickupIds`.
    public var batchId: String?
    /// With `batchId`: only the pickups that passed.
    public var batchPassedOnly: Bool?

    public init(pickupIds: [String], title: String = "Pickup measurement report") {
        id = String(UUID().uuidString.lowercased().prefix(8))
        createdAt = ISO.now()
        self.pickupIds = pickupIds
        self.title = title
        customer = ""
        build = ""
        serial = ""
        guitar = ""
        voicing = ""
        sections = ReportSections()
    }

    public var fileSlug: String {
        var t = title.lowercased().replacingOccurrences(of: "[^a-z0-9]+", with: "-", options: .regularExpression)
        t = t.trimmingCharacters(in: CharacterSet(charactersIn: "-"))
        // Date and time (local) so every export gets its own file.
        let stamp = ISO.date(createdAt).map { ISO.fileStamp($0) } ?? String(createdAt.prefix(10))
        return "\(stamp)_\(t.isEmpty ? "report" : String(t.prefix(60)))"
    }
}

// MARK: - Helpers

public enum ISO {
    public static func now() -> String {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return f.string(from: Date())
    }

    /// "2026-12-02_1530" in local time, for file names.
    public static func fileStamp(_ d: Date) -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = .current
        f.dateFormat = "yyyy-MM-dd_HHmm"
        return f.string(from: d)
    }

    /// Parses both "2026-12-02T14:17:28.914Z" and the device's local "2026-12-01T21:13:05".
    public static func date(_ s: String?) -> Date? {
        guard let s, !s.isEmpty else { return nil }
        if let d = try? Date(s, strategy: .iso8601.year().month().day().time(includingFractionalSeconds: true).timeZone(separator: .omitted)) { return d }
        if let d = try? Date(s, strategy: .iso8601) { return d }
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = .current
        f.dateFormat = s.count > 16 ? "yyyy-MM-dd'T'HH:mm:ss" : "yyyy-MM-dd'T'HH:mm"
        return f.date(from: s)
    }
}
