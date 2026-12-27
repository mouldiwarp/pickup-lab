import Foundation

// MARK: - Cleaning up batches

/// What can be tidied away for some batches: their files on the Tonefinder, and their pickups in the library.
/// Working this out changes nothing.
public struct BatchCleanup: Sendable {
    /// What happens in the library. The Tonefinder's files are a separate choice.
    public enum LibraryChoice: String, Sendable, CaseIterable { case leave, pickups, everything }

    public struct Kept: Sendable, Hashable {
        public var name: String
        public var reason: String
    }

    public var batchIds: [String]
    /// Every measurement in the batches, retests included.
    public var captureIds: Set<String>
    /// The batches' pickups that can be deleted, in batch order.
    public var pickups: [PickupView]
    /// Pickups that stay whatever is chosen, and why.
    public var kept: [Kept]

    /// A pickup stays when it also holds a measurement from outside these batches (it was merged, say), or when it's
    /// the master of a batch that isn't being cleaned up. A batch's own master isn't one of its pickups.
    public init(_ ids: Set<String>, in library: Library) {
        let chosen = library.batches.filter { ids.contains($0.id) }
        batchIds = chosen.map(\.id)
        let captures = Set(chosen.flatMap { $0.units.flatMap { $0.attempts.map(\.run.captureId) } })
        captureIds = captures
        pickups = []
        kept = []
        var seen = Set<String>()
        for id in chosen.flatMap({ $0.units.flatMap { $0.attempts.compactMap(\.pickupId) } }) where seen.insert(id).inserted {
            guard let v = library.view(id), !v.isSample else { continue }
            if let b = library.batches.first(where: { !ids.contains($0.id) && $0.referencePickupId == id }) {
                kept.append(.init(name: v.name, reason: "it's the master of \(b.title)"))
            } else if v.captures.contains(where: { !captures.contains($0.id) }) {
                kept.append(.init(name: v.name, reason: "it also has other measurements"))
            } else {
                pickups.append(v)
            }
        }
    }
}

extension Store {
    /// Which of the Tonefinder's files are these captures: those with a verified copy here, which can be deleted, and
    /// the names of those without one, which can't.
    public func deviceFiles(of captureIds: Set<String>, in listing: [DeviceFile]) -> (verified: [DeviceFile], unverified: [String]) {
        guard let db = try? loadCaptures() else { return ([], []) }
        let mine = listing.filter { f in db.index[f.name].map { captureIds.contains($0.captureId) } ?? false }
        let ok = mine.filter { hasVerifiedBackup($0.name, size: $0.size, in: db) }
        return (ok, mine.filter { !ok.contains($0) }.map(\.name))
    }
}
