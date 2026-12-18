import Foundation

public enum ParseError: Error, LocalizedError {
    case noData
    public var errorDescription: String? { "No # DATA rows found. Is this a Tonefinder capture?" }
}

/// Parser for Tonefinder capture files: a "# META" block of `key,value` lines, then "# DATA"
/// rows of `freq,unloaded_dB,loaded_dB`.
public enum TonefinderParser {
    /// META keys that describe pickup construction (as entered on the device).
    public static let deviceConstructionKeys = [
        "polarity", "magnetType", "magnetShape", "pickup_class", "turns", "wireAWG", "insulation",
        "wireTension", "windingMode", "fillingFactor", "heightCoil", "materialCoil",
    ]

    static let dnaKeys: [DnaAxis: String] = [
        .brightness: "Brightness", .clarity: "Clarity", .compression: "Compression", .attack: "Attack", .body: "Body",
    ]

    /// A measurement, or nil (no value: shown as "—" and left out of every calculation) for text such as "n.a." or
    /// "Pending". Not 0, which would read as a real measurement.
    static func num(_ v: Substring?) -> Double? {
        guard let v else { return nil }
        let t = v.trimmingCharacters(in: .whitespaces)
        if t.isEmpty || t.lowercased() == "nan" { return nil }
        guard let n = Double(t), n.isFinite else { return nil }
        return n
    }

    static func num(_ v: String?) -> Double? { num(v.map { Substring($0) }) }

    public static func parse(_ text: String, fallbackName: String = "") throws -> ParsedCapture {
        var meta: [String: String] = [:]
        var data = CurveData()
        enum Section { case none, meta, data }
        var section = Section.none

        for raw in text.split(omittingEmptySubsequences: true, whereSeparator: { $0 == "\n" || $0 == "\r\n" || $0 == "\r" }) {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.isEmpty { continue }
            if line.range(of: #"^#\s*META"#, options: [.regularExpression, .caseInsensitive]) != nil { section = .meta; continue }
            if line.range(of: #"^#\s*DATA"#, options: [.regularExpression, .caseInsensitive]) != nil { section = .data; continue }
            switch section {
            case .meta:
                guard let i = line.firstIndex(of: ",") else { continue }
                meta[line[..<i].trimmingCharacters(in: .whitespaces)] = line[line.index(after: i)...].trimmingCharacters(in: .whitespaces)
            case .data:
                let parts = line.split(separator: ",", omittingEmptySubsequences: false)
                guard let f = num(parts.first) else { continue }
                data.freq.append(f)
                data.unloaded.append(parts.count > 1 ? num(parts[1]) : nil)
                data.loaded.append(parts.count > 2 ? num(parts[2]) : nil)
            case .none:
                continue
            }
        }
        if data.freq.isEmpty { throw ParseError.noData }

        var m = Metrics()
        m.resistance = num(meta["RfinalMetadata"])
        m.resistance20C = num(meta["ResistanceAt20C"])
        m.capacitancePf = num(meta["ParasiticCapacitanceFromScan_pF"])
        m.inductanceH = num(meta["InductancefromScan"])
        m.temperatureC = num(meta["Temperature"])
        m.selfResonantHz = num(meta["SelfResonantFreq"])
        m.selfResonantPeakDb = num(meta["SelfResonantPeak_dB"])
        m.loadedResonantHz = num(meta["LoadedResonantFreq"])
        m.loadedResonantPeakDb = num(meta["LoadedResonantPeak_dB"])
        // The device writes 0.00000000 when it could not fit a Q.
        m.qUnloaded = nonZero(num(meta["Q_natural_unloaded"]))
        m.qLoaded = nonZero(num(meta["Q_natural_loaded"]))
        m.inductanceResonanceHz = num(meta["ResonanceFreqForInductance"])
        m.loadedPeakLossDb = num(meta["LoadedPeakLoss_dB"])
        m.seriesQ = num(meta["SeriesQ"])
        m.calculatedLoadedResonantHz = num(meta["CalculatedLoadedResonantFreq"])
        m.gauss = num(meta["loadGS"])

        var dna = ToneDna.zero
        var complete = true
        for axis in DnaAxis.allCases {
            if let v = num(meta[dnaKeys[axis]!]) { dna[axis] = v } else { complete = false }
        }

        var construction: [String: String] = [:]
        for k in deviceConstructionKeys { if let v = meta[k], !v.isEmpty { construction[k] = v } }

        let integrity = (meta["TestIntegrity"] ?? "").split(separator: "|")
            .map { $0.trimmingCharacters(in: .whitespaces) }.filter(isIntegrityFlag)

        var measuredAt: String?
        if let date = meta["date"]?.trimmingCharacters(in: .whitespaces),
           date.range(of: #"^\d{4}-\d{2}-\d{2}$"#, options: .regularExpression) != nil {
            let hour = meta["hour"]?.trimmingCharacters(in: .whitespaces) ?? ""
            let okHour = hour.range(of: #"^\d{1,2}:\d{2}"#, options: .regularExpression) != nil
            measuredAt = "\(date)T\(okHour ? hour : "00:00:00")"
        }

        let name = meta["fileName1"]?.trimmingCharacters(in: .whitespaces) ?? ""
        return ParsedCapture(
            name: name.isEmpty ? fallbackName : name,
            measuredAt: measuredAt,
            comments: meta["comments"] ?? "",
            metrics: m,
            integrity: integrity,
            deviceDna: complete ? dna : nil,
            deviceConstruction: construction,
            meta: meta,
            data: data,
            hasUnloaded: data.unloaded.contains { $0 != nil },
            hasLoaded: data.loaded.contains { $0 != nil }
        )
    }

    /// The analyser writes its self-checks in capitals ("[P1]Q FULL BW"). Anything else in that column ("n.a.",
    /// "0", a note such as "Info from www") isn't a check, so it's left out.
    static func isIntegrityFlag(_ s: String) -> Bool {
        s.contains(where: \.isLetter) && !s.contains(where: \.isLowercase)
    }

    static func nonZero(_ v: Double?) -> Double? { v == 0 ? nil : v }

    /// The device sometimes reports all-100 Tone DNA for in-guitar captures; treat as saturated/unreliable.
    public static func isSaturated(_ dna: ToneDna?) -> Bool {
        guard let dna else { return false }
        return DnaAxis.allCases.allSatisfy { dna[$0] >= 100 }
    }
}

/// Rules for deciding whether a capture was taken in a guitar (always loaded). Configurable in Settings.
public struct InGuitarRule: Codable, Sendable, Hashable {
    /// File-name prefixes, matched case-insensitively. Default "G_" and "G-".
    public var prefixes: [String]
    /// Also treat captures as in-guitar when the device flagged a GUITAR TEST.
    public var honourDeviceFlag: Bool

    public init(prefixes: [String] = ["G_", "G-"], honourDeviceFlag: Bool = true) {
        self.prefixes = prefixes
        self.honourDeviceFlag = honourDeviceFlag
    }

    public func matches(fileName: String, integrity: [String]) -> Bool {
        let base = (fileName as NSString).lastPathComponent.lowercased()
        if prefixes.contains(where: { !$0.isEmpty && base.hasPrefix($0.lowercased()) }) { return true }
        return honourDeviceFlag && integrity.contains { $0.range(of: "GUITAR TEST", options: .caseInsensitive) != nil }
    }
}

/// One file entry from the device's `/serverFiles` page.
public struct DeviceFile: Sendable, Hashable {
    public var name: String // may contain '#'
    public var size: Int // "Size bits" on the device page is actually bytes
}

public enum ListingParser {
    /// Parses `<a href='/NAME.txt' download>NAME.txt&nbsp&nbspSize bits = 10709</a>`.
    public static func parse(_ html: String) -> [DeviceFile] {
        let re = /<a\s+href='\/([^']+)'\s+download>[^<]*?Size\s+bits\s*=\s*(\d+)\s*<\/a>/.ignoresCase()
        return html.matches(of: re).compactMap { m in
            let name = String(m.1)
            guard name.lowercased().hasSuffix(".txt"), !name.contains("/"), !name.contains(".."), let size = Int(m.2) else { return nil }
            return DeviceFile(name: name, size: size)
        }
    }
}
