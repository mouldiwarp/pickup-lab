import Foundation

/// Reference captures of well-known pickups from the Tonefinder's makers, built into the app so a new library has
/// something to compare against. They are never written to the data folder: `merged` adds them to what was loaded,
/// so backups, other apps reading the library and the storage format are unchanged. Samples can't be edited, merged,
/// split, re-synced or deleted; they can only be archived (remembered in db/samples.json) and brought back, or all
/// hidden at once.
/// The files are in shared/sample-library; tools/HelpGen embeds them (SampleLibraryData.swift).
public enum SampleLibrary {
    /// Pickup ids of samples start with this. `Sync.slug` never makes a colon, so a user pickup can't collide.
    public static let idPrefix = "sample:"
    /// Tag on every sample pickup (the second tag is its group, e.g. "Strat pickups").
    public static let tag = "Sample"
    /// "Imported" date of every sample (the files carry no usable measurement date).
    public static let date = "2026-01-01T00:00:00.000Z"
    public static let notes = "Sample data from the Tonefinder reference library, built into Pickup Lab. It can't be edited or deleted; archive it to take it out of the library."

    public static func isSample(_ pickupId: String) -> Bool { pickupId.hasPrefix(idPrefix) }

    struct Entry: Sendable {
        let id: String, file: String, name: String, group: String, sha256: String, base64: String
    }

    public struct Item: Sendable {
        public var capture: Capture
        public var pickup: Pickup
        /// The original file's bytes, as delivered.
        public var bytes: Data
    }

    /// Every sample, parsed once.
    public static let items: [Item] = entries.compactMap(make)

    public static var ids: [String] { items.map(\.pickup.id) }

    static func make(_ e: Entry) -> Item? {
        guard let bytes = Data(base64Encoded: e.base64), Sync.sha256(bytes) == e.sha256 else { return nil }
        let stem = e.file.replacingOccurrences(of: #"\.txt$"#, with: "", options: [.regularExpression, .caseInsensitive])
        guard let p = try? TonefinderParser.parse(String(decoding: bytes, as: UTF8.self), fallbackName: stem) else { return nil }
        let cid = String(e.sha256.prefix(16))
        // Integrity flags are left out: the reference files carry source notes ("Info from www") in that column.
        let capture = Capture(
            id: cid, sha256: e.sha256, fileName: e.file, deviceSize: bytes.count, rawPath: "", importedAt: date,
            inGuitar: false, version: 1, previousId: nil, pickupId: e.id, name: e.name, measuredAt: p.measuredAt,
            comments: p.comments, metrics: p.metrics, integrity: [], deviceDna: p.deviceDna,
            deviceConstruction: p.deviceConstruction, meta: p.meta, data: p.data, hasUnloaded: p.hasUnloaded,
            hasLoaded: p.hasLoaded)
        let pickup = Pickup(id: e.id, name: e.name, captureIds: [cid], construction: [:], maker: "", model: "",
                            serial: "", guitar: "", notes: notes, tags: [tag, e.group], createdAt: date, updatedAt: date)
        return Item(capture: capture, pickup: pickup, bytes: bytes)
    }

    /// The library as loaded from disk plus the samples, with archived ones marked. A sample whose file the user has
    /// imported themselves (same capture id) is left out, so their own copy is the only one.
    public static func merged(captures: [Capture], pickups: [Pickup], state: SampleState) -> (captures: [Capture], pickups: [Pickup]) {
        if state.hidden { return (captures, pickups) }
        let have = Set(captures.map(\.id))
        let archived = Set(state.archived)
        var caps = captures, picks = pickups
        for item in items where !have.contains(item.capture.id) {
            var p = item.pickup
            if archived.contains(p.id) { p.status = .archived }
            caps.append(item.capture)
            picks.append(p)
        }
        return (caps, picks)
    }
}

/// Which samples the user has archived, and whether they've hidden all of them ("Hide sample data" on the Library
/// page, which leaves them out of every page while it's on). db/samples.json; missing means none archived, shown.
public struct SampleState: Codable, Sendable, Equatable {
    public var archived: [String]
    public var hidden: Bool
    public init(archived: [String] = [], hidden: Bool = false) { self.archived = archived; self.hidden = hidden }

    enum CodingKeys: String, CodingKey { case archived, hidden }
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        archived = try c.decodeIfPresent([String].self, forKey: .archived) ?? []
        hidden = try c.decodeIfPresent(Bool.self, forKey: .hidden) ?? false
    }
}

public extension Pickup {
    /// A built-in sample (read-only).
    var isSample: Bool { SampleLibrary.isSample(id) }
}

public extension PickupView {
    var isSample: Bool { pickup.isSample }
}
