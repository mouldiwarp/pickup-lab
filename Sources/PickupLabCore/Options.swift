import Foundation

/// Standardised dropdown lists for construction details, and how device values map onto them.
public enum Options {
    static func o(_ v: String, _ aliases: [String] = []) -> OptionItem { OptionItem(value: v, aliases: aliases) }

    /// Seed lists. Written to config/options.json on first run; edited in the app after that.
    public static let defaults = OptionsConfig(lists: [
        OptionList(id: "pickupType", label: "Pickup type", deviceKey: "pickup_class", items: [
            o("Humbucker", ["HUMBUCKER", "HB", "HUMBUCKER 50 MM", "HUMBUCKER 7"]),
            o("Wide Range", ["WIDERANGE", "WIDE RANGE", "WIDERANGE CUSTOM"]),
            o("Mini Humbucker", ["MINI HUMBUCKER", "MINI HB"]),
            o("P90", ["P90", "P-90", "P90 NECK", "P90 BRIDGE"]),
            o("P90 (Humbucker size)", ["P90HB", "P90 HB"]),
            o("Tele Bridge", ["TELE BRIDGE", "SC TELE BRIDGE"]),
            o("Tele Neck", ["TELE NECK", "SC TELE NECK"]),
            o("Strat Single Coil", ["SC", "SINGLE COIL", "STRAT"]),
            o("Filtertron", ["FILTERTRON"]),
            o("Gold Foil", ["GOLD FOIL", "GOLDFOIL"]),
            o("Jazzmaster", ["JAZZMASTER", "JM"]),
            o("Lipstick", ["LIPSTICK"]),
        ]),
        OptionList(id: "position", label: "Position", deviceKey: nil, items: [
            o("Neck", ["NECK", "N"]), o("Middle", ["MIDDLE", "MID", "M"]), o("Bridge", ["BRIDGE", "B"]),
        ]),
        OptionList(id: "magnetType", label: "Magnet", deviceKey: "magnetType", items: [
            o("Alnico 2", ["ALNICO 2", "ALNICO2", "A2"]), o("Alnico 3", ["ALNICO 3", "ALNICO3", "A3"]),
            o("Alnico 4", ["ALNICO 4", "ALNICO4", "A4"]), o("Alnico 5", ["ALNICO 5", "ALNICO5", "A5"]),
            o("Alnico 8", ["ALNICO 8", "ALNICO8", "A8"]), o("Ceramic", ["CERAMIC", "C8"]),
            o("Neodymium", ["NEO", "NEODYMIUM"]), o("Cunife", ["CUNIFE"]),
        ]),
        OptionList(id: "magnetShape", label: "Magnet shape", deviceKey: "magnetShape", items: [
            o("Bar", ["BAR"]), o("Rod / slug", ["ROD", "SLUG"]), o("Rough-cast bar", ["ROUGH CAST"]),
        ]),
        OptionList(id: "polarity", label: "Polarity", deviceKey: "polarity", items: [
            o("North up", ["NORTH", "N"]), o("South up", ["SOUTH", "S"]),
        ]),
        OptionList(id: "wireAWG", label: "Wire gauge", deviceKey: "wireAWG", items: [
            o("41 AWG", ["41", "41 AWG"]), o("42 AWG", ["42", "42 AWG", "42 AWG / od=63.5"]),
            o("43 AWG", ["43", "43 AWG", "43 AWG / od=56.6"]), o("44 AWG", ["44", "44 AWG", "44 AWG / od=50.3"]),
        ]),
        OptionList(id: "insulation", label: "Wire insulation", deviceKey: "insulation", items: [
            o("Plain enamel", ["PLAIN ENAMEL", "ENAMEL", "PE"]), o("Poly", ["POLY", "POLYURETHANE", "POLYSOL"]),
            o("Heavy Formvar", ["FORMVAR", "HEAVY FORMVAR", "HF"]),
        ]),
        OptionList(id: "windingMode", label: "Winding", deviceKey: "windingMode", items: [
            o("Scatter", ["SCATTER"]), o("Machine (constant traverse)", ["CONSTANT MODE", "CONSTANT", "MACHINE"]),
            o("Hand guided", ["HAND"]),
        ]),
        OptionList(id: "cover", label: "Cover", deviceKey: "materialCoil", items: [
            o("None", ["NONE", "OPEN"]), o("Nickel silver", ["NICKEL", "NICKEL COVER", "NICKEL SILVER"]),
            o("Chrome", ["CHROME"]), o("Gold", ["GOLD"]), o("Brass", ["BRASS"]), o("Plastic", ["PLASTIC"]),
        ]),
        OptionList(id: "baseplate", label: "Baseplate", deviceKey: nil, items: [
            o("None"), o("Nickel silver"), o("Brass", ["BRASS BACK PLATE"]), o("Steel"), o("Copper-plated steel"),
        ]),
        OptionList(id: "bobbin", label: "Bobbin", deviceKey: nil, items: [o("Butyrate"), o("ABS"), o("Forbon / flatwork"), o("3D printed")]),
        OptionList(id: "potting", label: "Potting", deviceKey: nil, items: [o("Unpotted"), o("Wax"), o("Lacquer"), o("Epoxy")]),
        OptionList(id: "guitarModel", label: "Guitar model", deviceKey: nil, items: [
            o("Single cut"), o("Double cut"), o("T-style"), o("S-style"), o("Offset"), o("Test rig"),
        ]),
    ])

    public struct FreeField: Sendable, Identifiable {
        public var id: String
        public var label: String
        public var deviceKey: String?
    }

    /// Free-text construction fields (device value shown when not overridden).
    public static let freeFields = [
        FreeField(id: "turns", label: "Turns", deviceKey: "turns"),
        FreeField(id: "wireTension", label: "Wire tension", deviceKey: "wireTension"),
        FreeField(id: "fillingFactor", label: "Fill factor", deviceKey: "fillingFactor"),
        FreeField(id: "heightCoil", label: "Coil height", deviceKey: "heightCoil"),
        // The size of the core the wire is wound on (one coil's, on a humbucker). The Tonefinder doesn't
        // record it; Pickup Designer uses it to work out the length of each turn.
        FreeField(id: "coreLength", label: "Core length (mm)", deviceKey: nil),
        FreeField(id: "coreWidth", label: "Core width (mm)", deviceKey: nil),
    ]

    /// Fields kept in the database (they mirror what the Tonefinder records) but not shown in the app.
    /// Polarity says little on a humbucker, and guitar model duplicates "Installed in".
    public static let hiddenFieldIds: Set<String> = ["polarity", "guitarModel"]

    static func norm(_ s: String) -> String {
        s.trimmingCharacters(in: .whitespaces).uppercased().replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression)
    }

    /// Exact (case/space-insensitive) match against value, label or alias. A library keeps the lists saved when it was
    /// made, so built-in aliases added since (such as "ENAMEL" for Plain enamel) also count, for an item the saved
    /// list still has. The saved list is checked first, so the user's own aliases win.
    public static func match(_ list: OptionList, _ raw: String?) -> OptionItem? {
        guard let raw, !raw.trimmingCharacters(in: .whitespaces).isEmpty else { return nil }
        let n = norm(raw)
        func find(_ l: OptionList) -> OptionItem? {
            l.items.first { norm($0.value) == n || norm($0.label) == n || $0.aliases.contains { norm($0) == n } }
        }
        if let m = find(list) { return m }
        guard let builtIn = defaults.lists.first(where: { $0.id == list.id }), let d = find(builtIn) else { return nil }
        return list.items.first { norm($0.value) == norm(d.value) }
    }

    /// Infer position from a device pickup_class string or a capture name (e.g. "P90 NECK", "TESLA_HB_BRIDGE").
    public static func inferPosition(_ sources: String?...) -> String? {
        for s in sources {
            guard let t = s?.uppercased() else { continue }
            if t.range(of: #"(^|[^A-Z])NECK([^A-Z]|$)"#, options: .regularExpression) != nil { return "Neck" }
            if t.range(of: #"(^|[^A-Z])BRIDGE([^A-Z]|$)"#, options: .regularExpression) != nil { return "Bridge" }
            if t.range(of: #"(^|[^A-Z])(MID|MIDDLE)([^A-Z]|$)"#, options: .regularExpression) != nil { return "Middle" }
        }
        return nil
    }

    /// Combine device values (normalised through option aliases) with user overrides.
    /// Text that means "no value" in a device field ("n.a.", "Pending" …), compared lower-case.
    static let placeholders: Set<String> = ["n.a.", "n.a", "na", "n/a", "n.v.", "pending", "-", "--", "?", "unknown", "nan"]
    /// Free fields that hold a number (with or without a unit, e.g. "18 grams" or "5500 x 2 coils").
    public static let numericFreeFieldIds: Set<String> = ["turns", "wireTension", "fillingFactor", "heightCoil", "coreLength", "coreWidth"]

    /// A device value as the app uses it: nil (not set) when it's empty, a placeholder, or text with no number in a
    /// field that holds a number (e.g. "by hand" as a fill factor). The capture keeps the original text.
    public static func deviceValue(_ raw: String?, numeric: Bool = false) -> String? {
        guard let t = raw?.trimmingCharacters(in: .whitespaces), !t.isEmpty else { return nil }
        if placeholders.contains(t.lowercased()) { return nil }
        if numeric && !t.contains(where: \.isNumber) { return nil }
        return t
    }

    public static func resolve(_ options: OptionsConfig, device: [String: String], overrides: [String: String],
                               captureName: String = "") -> [ResolvedField] {
        var out: [ResolvedField] = []
        for list in options.lists {
            let user = overrides[list.id] ?? ""
            let deviceRaw = deviceValue(list.deviceKey.flatMap { device[$0] })
            if !user.isEmpty {
                out.append(ResolvedField(id: list.id, label: list.label, value: user, source: .user, deviceRaw: deviceRaw, isList: true))
            } else if let deviceRaw, !deviceRaw.isEmpty {
                let m = match(list, deviceRaw)
                out.append(ResolvedField(id: list.id, label: list.label, value: m?.value ?? deviceRaw, source: .device,
                                         deviceRaw: deviceRaw, unmapped: m == nil, isList: true))
            } else if list.id == "position", let p = inferPosition(deviceValue(device["pickup_class"]), captureName) {
                out.append(ResolvedField(id: list.id, label: list.label, value: p, source: .inferred, isList: true))
            } else {
                out.append(ResolvedField(id: list.id, label: list.label, value: "", source: .none, isList: true))
            }
        }
        for f in freeFields {
            let user = overrides[f.id] ?? ""
            let deviceRaw = deviceValue(f.deviceKey.flatMap { device[$0] }, numeric: numericFreeFieldIds.contains(f.id))
            if !user.isEmpty {
                out.append(ResolvedField(id: f.id, label: f.label, value: user, source: .user, deviceRaw: deviceRaw))
            } else if let deviceRaw, !deviceRaw.isEmpty {
                out.append(ResolvedField(id: f.id, label: f.label, value: deviceRaw, source: .device, deviceRaw: deviceRaw))
            } else {
                out.append(ResolvedField(id: f.id, label: f.label, value: "", source: .none))
            }
        }
        // On humbuckers the Tonefinder reads polarity on the slug (screw) coil, so say so.
        let type = out.first { $0.id == "pickupType" }?.value.lowercased() ?? ""
        if type.contains("humbucker"), let i = out.firstIndex(where: { $0.id == "polarity" }) {
            out[i].label = "Polarity (slug coil)"
        }
        return out
    }
}

public struct ResolvedField: Sendable, Hashable, Identifiable {
    public enum Source: String, Sendable { case user, device, inferred, none }
    /// Kept in the database but not shown (see `Options.hiddenFieldIds`).
    public var hidden: Bool { Options.hiddenFieldIds.contains(id) }
    public var id: String
    public var label: String
    public var value: String // effective value ("" when unknown)
    public var source: Source
    public var deviceRaw: String?
    public var unmapped = false // device value present but not in the option list
    public var isList = false
}

// MARK: - Grouping and pairing

public struct GroupSuggestion: Sendable, Hashable, Identifiable {
    public var a: String
    public var b: String
    public var reason: String
    public var id: String { a + "|" + b }
}

/// Another pickup holding versions of one of this pickup's analyser files (after a split, say).
public struct SameFileLink: Sendable, Hashable, Identifiable {
    public var pickupId: String
    public var fileNames: [String]
    public var versions: [Int]
    public var id: String { pickupId }
}

public enum Grouping {
    /// Other pickups that hold versions of the same analyser files as `pickupId`, so they can be merged back.
    public static func sameFile(_ pickupId: String, _ pickups: [Pickup], _ captures: [Capture]) -> [SameFileLink] {
        let mine = Set(captures.filter { $0.pickupId == pickupId }.map { $0.fileName.lowercased() })
        guard !mine.isEmpty else { return [] }
        return pickups.filter { $0.id != pickupId }.compactMap { p in
            let shared = captures.filter { $0.pickupId == p.id && mine.contains($0.fileName.lowercased()) }
            guard !shared.isEmpty else { return nil }
            return SameFileLink(pickupId: p.id, fileNames: Array(Set(shared.map(\.fileName))).sorted(),
                                versions: shared.map(\.version).sorted())
        }
    }

    /// Normalised identity key: drops in-guitar "G_" prefix, version suffixes, "#n" repeats.
    public static func baseKey(_ name: String) -> String {
        var s = name.uppercased()
        for (p, r) in [(#"\.TXT$"#, ""), (#"^G[_-]"#, ""), (#"[_-]?#\d+$"#, ""), (#"[_-]V\d+$"#, ""), (#"[^A-Z0-9]+"#, " ")] {
            s = s.replacingOccurrences(of: p, with: r, options: .regularExpression)
        }
        return s.trimmingCharacters(in: .whitespaces)
    }

    /// Suggest pickups that are probably the same physical unit, e.g. "G_PAF" (in guitar) and "PAF_BRIDGE" (bench),
    /// or "GIBSON_BURST2_#1" and "#2".
    public static func suggest(_ pickups: [Pickup], _ captures: [Capture]) -> [GroupSuggestion] {
        let byId = Dictionary(captures.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        struct Info { var p: Pickup; var key: String; var loose: String; var inGuitar: Bool; var bench: Bool; var repeat_: Bool }
        let info = pickups.map { p -> Info in
            let caps = p.captureIds.compactMap { byId[$0] }
            let key = baseKey(p.name)
            let loose = key.replacingOccurrences(of: #"\b(NECK|BRIDGE|MIDDLE|MID)\b"#, with: "", options: .regularExpression)
                .replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression).trimmingCharacters(in: .whitespaces)
            return Info(p: p, key: key, loose: loose, inGuitar: caps.contains { $0.inGuitar }, bench: caps.contains { !$0.inGuitar },
                        repeat_: p.name.range(of: #"#\d+$"#, options: .regularExpression) != nil)
        }
        var out: [GroupSuggestion] = []
        for i in info.indices {
            for j in info.indices where j > i {
                let A = info[i], B = info[j]
                let mixed = (A.inGuitar && B.bench && !A.bench) || (B.inGuitar && A.bench && !B.bench)
                if A.key == B.key && (mixed || A.repeat_ || B.repeat_) {
                    out.append(GroupSuggestion(a: A.p.id, b: B.p.id, reason: mixed ? "Same name: bench + in-guitar" : "Repeat measurements"))
                } else if mixed && !A.loose.isEmpty && A.loose == B.loose {
                    out.append(GroupSuggestion(a: A.p.id, b: B.p.id, reason: "Same pickup name (bench vs in-guitar)"))
                }
            }
        }
        return out
    }
}

public struct PairSuggestion: Sendable, Identifiable {
    public var neck: String
    public var bridge: String
    public var score: Int
    public var outputRatio: Double
    public var notes: [String]
    public var id: String { neck + "|" + bridge }
}

/// A neck / middle / bridge set (three-pickup guitars such as a Stratocaster).
public struct SetSuggestion: Sendable, Identifiable {
    public var neck: String
    public var middle: String
    public var bridge: String
    public var score: Int
    /// Neck output ÷ bridge output.
    public var neckRatio: Double
    /// Middle output ÷ bridge output.
    public var middleRatio: Double
    public var notes: [String]
    public var id: String { neck + "|" + middle + "|" + bridge }
}

public enum Pairing {
    public struct Candidate: Sendable {
        public var id: String
        public var position: String
        public var inductanceH: Double?
        public var dna: ToneDna
        public init(id: String, position: String, inductanceH: Double?, dna: ToneDna) {
            self.id = id
            self.position = position
            self.inductanceH = inductanceH
            self.dna = dna
        }
    }

    /// Output proxy: open-circuit voltage scales with turns and L ∝ turns², so sqrt(L) tracks relative output.
    /// The neck sits where strings move more, so a balanced set winds it lower: target neck/bridge ratio ≈ 0.88.
    public static func suggest(_ cands: [Candidate], limit: Int = 12) -> [PairSuggestion] {
        func out(_ c: Candidate) -> Double? { c.inductanceH.flatMap { $0 > 0 ? $0.squareRoot() : nil } }
        var res: [PairSuggestion] = []
        for n in cands where n.position == "Neck" {
            for b in cands where b.position == "Bridge" {
                guard let on = out(n), let ob = out(b) else { continue }
                let ratio = on / ob
                let balance = exp(-pow((ratio - 0.88) / 0.08, 2))
                // Complementary: bridge brighter, neck more body; similar compression keeps the set cohesive.
                let comp = 1 - abs(n.dna.compression - b.dna.compression) / 100
                let voice = (max(0, b.dna.brightness - n.dna.brightness) + max(0, n.dna.body - b.dna.body)) / 60
                let score = Int((100 * (0.55 * balance + 0.25 * comp + 0.2 * min(1, voice))).rounded())
                var notes: [String] = []
                if ratio > 0.97 { notes.append("Neck may sound louder than bridge") }
                else if ratio < 0.78 { notes.append("Neck noticeably weaker than bridge") }
                else { notes.append("Balanced output") }
                if b.dna.brightness < n.dna.brightness { notes.append("Bridge darker than neck") }
                if abs(n.dna.compression - b.dna.compression) > 20 { notes.append("Different compression feel") }
                res.append(PairSuggestion(neck: n.id, bridge: b.id, score: score, outputRatio: ratio, notes: notes))
            }
        }
        return Array(res.sorted { $0.score > $1.score }.prefix(limit))
    }

    /// Three-pickup sets, scored like pairs. Output steps down evenly from bridge to neck: neck ≈ 0.88 × bridge as
    /// for a pair, middle about halfway (≈ 0.94 × bridge, and the neck ≈ 0.94 × the middle). Brightness should rise
    /// and body fall from neck to middle to bridge; similar compression across all three keeps the set cohesive.
    public static func suggestSets(_ cands: [Candidate], limit: Int = 12) -> [SetSuggestion] {
        func out(_ c: Candidate) -> Double? { c.inductanceH.flatMap { $0 > 0 ? $0.squareRoot() : nil } }
        func near(_ x: Double, _ target: Double, _ width: Double) -> Double { exp(-pow((x - target) / width, 2)) }
        var res: [SetSuggestion] = []
        for n in cands where n.position == "Neck" {
            guard let on = out(n) else { continue }
            for m in cands where m.position == "Middle" {
                guard let om = out(m) else { continue }
                for b in cands where b.position == "Bridge" {
                    guard let ob = out(b) else { continue }
                    let nb = on / ob, mb = om / ob, nm = on / om
                    let balance = (near(nb, 0.88, 0.08) + near(mb, 0.94, 0.06) + near(nm, 0.94, 0.06)) / 3
                    let comps = [n.dna.compression, m.dna.compression, b.dna.compression]
                    let spread = comps.max()! - comps.min()!
                    let comp = 1 - spread / 100
                    let voice = (max(0, m.dna.brightness - n.dna.brightness) + max(0, b.dna.brightness - m.dna.brightness)
                                 + max(0, n.dna.body - m.dna.body) + max(0, m.dna.body - b.dna.body)) / 60
                    let score = Int((100 * (0.55 * balance + 0.25 * comp + 0.2 * min(1, voice))).rounded())
                    var notes: [String] = []
                    if nb > 0.97 { notes.append("Neck may sound louder than bridge") }
                    else if nb < 0.78 { notes.append("Neck noticeably weaker than bridge") }
                    if mb > 1.03 { notes.append("Middle louder than bridge") }
                    else if nm > 1.03 { notes.append("Middle weaker than neck") }
                    if notes.isEmpty { notes.append("Balanced output") }
                    if b.dna.brightness < n.dna.brightness { notes.append("Bridge darker than neck") }
                    else if m.dna.brightness < n.dna.brightness || m.dna.brightness > b.dna.brightness {
                        notes.append("Middle not between neck and bridge in brightness")
                    }
                    if spread > 20 { notes.append("Different compression feel") }
                    res.append(SetSuggestion(neck: n.id, middle: m.id, bridge: b.id, score: score,
                                             neckRatio: nb, middleRatio: mb, notes: notes))
                }
            }
        }
        return Array(res.sorted { $0.score > $1.score }.prefix(limit))
    }
}
