import Foundation

/// The Tonefinder software Direct Control and Batch Measurement need. `shared/firmware.json` holds the same values for
/// both apps and the release check (scripts/check-firmware.sh); the tests keep them in step.
public enum Firmware {
    /// The number that is compared: the device's own `version`, which counts Direct Control releases.
    public static let required = "3.0.2"
    /// Tonewinder's name for the software itself, as the Tonefinder reports it in `firmware`.
    public static let main = "TF_43"
    /// What users see: both of Tonewinder's names, never the number alone.
    public static let name = name(main, required)
    static func name(_ main: String, _ version: String) -> String { version.isEmpty ? main : main.isEmpty ? "Direct Control \(version)" : "\(main) (Direct Control \(version))" }
    public static let download = URL(string: "https://github.com/mouldiwarp/pickup-lab/releases/download/tonefinder-3.0.2/Tonefinder_43_DirectControl_302.ino.bin")!
    /// The only file Pickup Lab will install (FirmwareUpdate.swift). Built in, so a changed download is never used.
    public static let sha256 = "1572fdeac26650852b0b53bbd1c035dbcda4363aee51fe7b8c0fde69826b64ff"
    public static let size = 1_318_944
    /// The software Pickup Lab can install it over: versions whose own update code has been read.
    static let updatesFrom: Set = ["TF_42", "TF_43_DIRECT_CONTROL_3_0_1"]
    /// Shown with the update.
    public static let touchscreenNote = "Although the instructions expect the .bin and TFT versions to be the same, this is NOT required for this release"
    public static var fileName: String { download.lastPathComponent }

    public static let title = "The Tonefinder software requires an update to unlock the latest features"
    public static let short = "Direct Control and Batch Measurement need Tonefinder software \(name) or later."

    public static let waitingTitle = "Connect to your Tonefinder to use this page"
    public static let waiting = "Pickup Lab first asks the Tonefinder which software it has. It hasn't answered yet. Check that it's on and that its address is right."

    /// "3.0.2" as numbers, or nil if it isn't a version number.
    static func numbers(_ version: String) -> [Int]? {
        let parts = version.split(separator: ".", omittingEmptySubsequences: false).map { p in
            !p.isEmpty && p.count <= 6 && p.utf8.allSatisfy { (48...57).contains($0) } ? Int(p) : nil
        }
        return (1...4).contains(parts.count) && !parts.contains(nil) ? parts.compactMap(\.self) : nil
    }

    /// Whether a Tonefinder reporting `version` is new enough. Software from before 3.0.2 reports none.
    public static func isEnough(_ version: String) -> Bool {
        guard let have = numbers(version), let need = numbers(required) else { return false }
        for i in 0..<max(have.count, need.count) {
            let a = i < have.count ? have[i] : 0, b = i < need.count ? need[i] : 0
            if a != b { return a > b }
        }
        return true
    }
}

/// What is known about the software on the Tonefinder.
public enum FirmwareState: Sendable, Equatable {
    /// It hasn't answered yet.
    case unknown
    /// Too old for Direct Control. The version is empty when it doesn't report one.
    case outdated(String, main: String = "")
    /// `main` is Tonewinder's name for the software, "TF_43", or empty when it doesn't say.
    case current(String, main: String = "")

    public init(version: String, main: String = "") { self = Firmware.isEnough(version) ? .current(version, main: main) : .outdated(version, main: main) }

    /// Reads the version from the body of a status answer. Anything that doesn't give one is older software.
    public static func read(_ body: Data) -> FirmwareState {
        let o = (try? JSONSerialization.jsonObject(with: body)) as? [String: Any]
        let main = o?["firmware"] as? String ?? ""
        return FirmwareState(version: o?["version"] as? String ?? "", main: main.wholeMatch(of: /TF_[0-9]{1,4}/) == nil ? "" : main)
    }

    /// Only this unlocks Direct Control and Batch Measurement: they stay greyed out until the Tonefinder has said so.
    public var isCurrent: Bool { if case .current = self { true } else { false } }
    public var isOutdated: Bool { if case .outdated = self { true } else { false } }

    /// The software's name, when the Tonefinder has given a version.
    public var name: String? {
        switch self {
        case .unknown, .outdated("", main: ""): nil
        case .outdated(let v, let main), .current(let v, let main): Firmware.name(main, v)
        }
    }

    /// The line in the connection box, for support. Nil until the Tonefinder has answered.
    public var label: String? { self == .unknown ? nil : name ?? "Older software (no version given)" }

    /// Which software the Tonefinder has, for the update message and the connection test.
    public var text: String {
        switch self {
        case .unknown: "The Tonefinder hasn't answered yet."
        case .outdated("", main: ""): "Your Tonefinder has older software, which doesn't report its version."
        case .outdated: "Your Tonefinder has software \(name ?? "")."
        case .current: "Tonefinder software \(name ?? "")."
        }
    }
}
