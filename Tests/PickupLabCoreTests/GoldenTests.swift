import Foundation
import Testing
@testable import PickupLabCore

/// Golden outputs shared with the Windows app (`windows/tests/PickupLab.Core.Tests`).
///
/// These tests build results from the fixtures and compare them with `shared/golden/*.json`.
/// The C# tests read the same files, so a behaviour change made only in Swift breaks the Windows build.
/// After an intentional change, regenerate with:
///
///     PICKUPLAB_WRITE_GOLDEN=1 swift test --filter GoldenTests
///
/// and port the change to `windows/` in the same commit.
@Suite struct GoldenTests {
    static let fixtureNames = ["G_PAF.txt", "PAF_BRIDGE.txt", "GIBSON_BURST2_#1.txt", "SEYMOUR_-_JB.txt"]

    static var goldenDir: URL {
        URL(filePath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appending(path: "shared/golden")
    }

    /// Writes (PICKUPLAB_WRITE_GOLDEN=1) or checks one golden file.
    func golden(_ name: String, _ value: Any) throws {
        let data = try JSONSerialization.data(withJSONObject: value, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes])
            + Data("\n".utf8)
        let url = Self.goldenDir.appending(path: name)
        if ProcessInfo.processInfo.environment["PICKUPLAB_WRITE_GOLDEN"] == "1" {
            try FileManager.default.createDirectory(at: Self.goldenDir, withIntermediateDirectories: true)
            try data.write(to: url, options: .atomic)
            return
        }
        let existing = try #require(try? Data(contentsOf: url), "Missing \(name): run PICKUPLAB_WRITE_GOLDEN=1 swift test --filter GoldenTests")
        // Compare parsed JSON so formatting differences don't matter.
        let a = try JSONSerialization.jsonObject(with: existing) as? NSObject
        let b = try JSONSerialization.jsonObject(with: data) as? NSObject
        #expect(a == b, "\(name) is out of date: regenerate it and update the Windows port to match")
    }

    // MARK: - JSON helpers (nil → NSNull so keys are always present)

    func j(_ v: Double?) -> Any { v.map { $0.isFinite ? $0 as Any : NSNull() } ?? NSNull() }
    func j(_ v: String?) -> Any { v ?? NSNull() }
    func j(_ a: [Double?]) -> [Any] { a.map { j($0) } }
    func j(_ d: ToneDna?) -> Any {
        guard let d else { return NSNull() }
        return Dictionary(uniqueKeysWithValues: DnaAxis.allCases.map { ($0.rawValue, d[$0] as Any) })
    }
    func j(_ m: Metrics) -> [String: Any] {
        Dictionary(uniqueKeysWithValues: MetricKey.allCases.map { ($0.rawValue, j(m[$0])) })
    }
    func j(_ f: ResolvedField) -> [String: Any] {
        ["id": f.id, "label": f.label, "value": f.value, "source": f.source.rawValue, "deviceRaw": j(f.deviceRaw),
         "unmapped": f.unmapped, "isList": f.isList, "hidden": f.hidden]
    }

    // MARK: - Library built from the fixtures

    struct Built { var caps: CapturesDb; var picks: PickupsDb; var library: Library }

    func build() throws -> Built {
        var caps = CapturesDb(), picks = PickupsDb()
        let root = tempRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        for f in Self.fixtureNames {
            try Sync.importBytes(try fixture(f), fileName: f, deviceSize: 1, caps: &caps, picks: &picks,
                                 paths: DataPaths(root: root), rule: InGuitarRule())
        }
        return Built(caps: caps, picks: picks,
                     library: Library(captures: caps.captures, pickups: picks.pickups, options: Options.defaults, syncLog: []))
    }

    /// Enough bench captures with device Tone DNA (≥4) for the fitted model, made deterministically from the fixtures.
    func synthetic(_ base: [Capture]) -> [Capture] {
        let bench = base.filter { !$0.inGuitar }
        var out: [Capture] = base
        for (bi, c) in bench.enumerated() {
            for i in 0..<3 {
                var s = c
                s.id = "synth\(bi)\(i)\(String(c.id.prefix(8)))"
                s.pickupId = "synth-\(bi)-\(i)"
                let k = Double(i + 1)
                s.metrics.inductanceH = c.metrics.inductanceH.map { $0 * (1 + 0.07 * k) }
                s.metrics.loadedResonantHz = c.metrics.loadedResonantHz.map { $0 * (1 - 0.05 * k) }
                s.metrics.seriesQ = c.metrics.seriesQ.map { $0 * (1 + 0.03 * k) }
                s.data.loaded = c.data.loaded.map { $0.map { $0 + 0.4 * k } }
                s.deviceDna = ToneDna(brightness: 40 + 7 * k + Double(bi * 5), clarity: 55 - 4 * k + Double(bi * 3),
                                      compression: 45 + 5 * k - Double(bi * 2), attack: 50 + 3 * k, body: 60 - 6 * k + Double(bi * 4))
                out.append(s)
            }
        }
        return out
    }

    // MARK: - Tests

    @Test func parser() throws {
        var out: [String: Any] = [:]
        for f in Self.fixtureNames {
            let bytes = try fixture(f)
            let p = try TonefinderParser.parse(String(decoding: bytes, as: UTF8.self), fallbackName: "fallback")
            out[f] = [
                "sha256": Sync.sha256(bytes),
                "captureId": Sync.captureId(bytes),
                "name": p.name,
                "measuredAt": j(p.measuredAt),
                "comments": p.comments,
                "metrics": j(p.metrics),
                "integrity": p.integrity,
                "deviceDna": j(p.deviceDna),
                "saturated": TonefinderParser.isSaturated(p.deviceDna),
                "deviceConstruction": p.deviceConstruction,
                "meta": p.meta,
                "freq": p.data.freq,
                "unloaded": j(p.data.unloaded),
                "loaded": j(p.data.loaded),
                "hasUnloaded": p.hasUnloaded,
                "hasLoaded": p.hasLoaded,
                "inGuitarDefaultRule": InGuitarRule().matches(fileName: f, integrity: p.integrity),
                "inGuitarNoFlag": InGuitarRule(prefixes: [], honourDeviceFlag: false).matches(fileName: f, integrity: p.integrity),
            ] as [String: Any]
        }
        try golden("parser.json", out)
    }

    @Test func listing() throws {
        let files = ListingParser.parse(try fixtureText("serverFiles.html"))
        try golden("listing.json", files.map { ["name": $0.name, "size": $0.size] as [String: Any] })
    }

    @Test func options() throws {
        let b = try build()
        var resolved: [String: Any] = [:]
        for c in b.caps.captures {
            resolved[c.fileName] = Options.resolve(Options.defaults, device: c.deviceConstruction, overrides: [:], captureName: c.name).map(j)
        }
        // A user override, and an override that clears back to the device value.
        if let c = b.caps.captures.first(where: { !$0.deviceConstruction.isEmpty }) {
            resolved["override:" + c.fileName] = Options.resolve(Options.defaults, device: c.deviceConstruction,
                                                                 overrides: ["magnetType": "Alnico 2", "turns": "", "coreLength": "52"],
                                                                 captureName: c.name).map(j)
        }
        let names = ["G_PAF.txt", "PAF_BRIDGE", "GIBSON_BURST2_#1", "gibson-burst2-#2.TXT", "TESLA_HB_BRIDGE_v2", "g-jb neck", "Strat Mid"]
        let positions = ["P90 NECK", "TESLA_HB_BRIDGE", "STRAT_MIDDLE", "MIDI", "NECKLACE", "neck_pickup", ""]
        let matches = ["humbucker", " HUMBUCKER   7 ", "a5", "42 AWG / od=63.5", "ENAMEL", "unknown thing", ""]
        // A list saved before "ENAMEL" was an alias, one where the user gave it to another item, and one without the item.
        let ins = Options.defaults.lists.first { $0.id == "insulation" }!
        var old = ins; old.items[0].aliases = ["PLAIN ENAMEL", "PE"]
        var mine = old; mine.items[1].aliases.append("enamel")
        var gone = old; gone.items.removeFirst()
        let saved = ["old": old, "userAlias": mine, "itemRemoved": gone]
        try golden("options.json", [
            "defaults": try JSONSerialization.jsonObject(with: JSONEncoder().encode(Options.defaults)),
            "freeFields": Options.freeFields.map { ["id": $0.id, "label": $0.label, "deviceKey": j($0.deviceKey)] as [String: Any] },
            "hiddenFieldIds": Options.hiddenFieldIds.sorted(),
            "resolved": resolved,
            "baseKey": Dictionary(uniqueKeysWithValues: names.map { ($0, Grouping.baseKey($0)) }),
            "inferPosition": Dictionary(uniqueKeysWithValues: positions.map { ($0, j(Options.inferPosition($0))) }),
            "match": Dictionary(uniqueKeysWithValues: matches.flatMap { m in
                Options.defaults.lists.map { l in ("\(l.id)|\(m)", j(Options.match(l, m)?.value)) }
            }),
            "matchSavedList": Dictionary(uniqueKeysWithValues: saved.map { ($0.key, j(Options.match($0.value, "Enamel")?.value)) }),
            "slug": Dictionary(uniqueKeysWithValues: ["G_PAF", "Seymour - JB!", "  ", "Ünïcode Pickup"].map { ($0, Sync.slug($0)) }),
            "groupSuggestions": b.library.suggestions.map { ["a": $0.a, "b": $0.b, "reason": $0.reason] },
        ] as [String: Any])
    }

    @Test func analysis() throws {
        let b = try build()
        let lib = b.library
        let caps = b.caps.captures

        func model(_ m: DnaModel, _ pool: [Capture]) -> [String: Any] {
            [
                "kind": m.kind.rawValue, "samples": m.samples, "mean": m.mean, "std": m.std,
                "weights": Dictionary(uniqueKeysWithValues: DnaAxis.allCases.map { ($0.rawValue, m.weights[$0]!) }),
                "looMae": m.looMae.map { l in Dictionary(uniqueKeysWithValues: DnaAxis.allCases.map { ($0.rawValue, l[$0]!) }) } as Any? ?? NSNull(),
                "features": Dictionary(uniqueKeysWithValues: pool.map { ($0.id, j(DnaModel.features($0))) }),
                "effective": Dictionary(uniqueKeysWithValues: pool.map { c in
                    let e = m.effective(c)
                    return (c.id, ["dna": j(e.dna), "source": e.source.rawValue, "saturated": e.saturated] as [String: Any])
                }),
            ]
        }
        let synth = synthetic(caps)

        let dnaById = lib.dnaById
        var similar: [String: Any] = [:]
        for c in caps {
            similar[c.id] = Similarity.findSimilar(c, pool: caps, dna: dnaById).map {
                ["id": $0.id, "score": $0.score, "curveRmsDb": j($0.curveRmsDb), "metricDist": $0.metricDist, "dnaDist": j($0.dnaDist)] as [String: Any]
            }
        }
        let shapes = Dictionary(uniqueKeysWithValues: caps.map { ($0.id, j(Similarity.shape($0))) })

        // Pairing: every capture as both neck and bridge, with its effective DNA.
        let cands = caps.flatMap { c in ["Neck", "Bridge"].map {
            Pairing.Candidate(id: "\(c.id)-\($0)", position: $0, inductanceH: c.metrics.inductanceH, dna: lib.dna[c.id]!.dna)
        } }
        let pairs = Pairing.suggest(cands, limit: 50).map {
            ["neck": $0.neck, "bridge": $0.bridge, "score": $0.score, "outputRatio": $0.outputRatio, "notes": $0.notes] as [String: Any]
        }
        // Three-pickup sets: every capture in all three positions.
        let setCands = caps.flatMap { c in ["Neck", "Middle", "Bridge"].map {
            Pairing.Candidate(id: "\(c.id)-\($0)", position: $0, inductanceH: c.metrics.inductanceH, dna: lib.dna[c.id]!.dna)
        } }
        let sets = Pairing.suggestSets(setCands, limit: 50).map {
            ["neck": $0.neck, "middle": $0.middle, "bridge": $0.bridge, "score": $0.score,
             "neckRatio": $0.neckRatio, "middleRatio": $0.middleRatio, "notes": $0.notes] as [String: Any]
        }

        // Load model.
        let loads: [String: LoadParams] = [
            "standard": .standard,
            "noTone": LoadParams(cablePf: 300, volumeKohm: 250, toneKohm: 250, toneCapNf: 0, ampInputKohm: 1000),
            "noPots": LoadParams(cablePf: 1000, volumeKohm: 0, toneKohm: 0, toneCapNf: 47, ampInputKohm: 500),
        ]
        var volumes: [String: VolumeSetting] = ["full": .full, "knob5": VolumeSetting(knob: 5)]
        for kind in TrebleBleed.Kind.allCases where kind != .none {
            volumes["knob5-\(kind.rawValue)"] = VolumeSetting(knob: 5, bleed: TrebleBleed.defaults(kind))
        }
        var rlc: [String: Any] = [:]
        for c in caps {
            var per: [String: Any] = [:]
            for (ln, l) in loads { for (vn, v) in volumes {
                guard let r = RlcModel.simulate(c, load: l, volume: v) else { per["\(ln)|\(vn)"] = NSNull(); continue }
                // Every 8th point keeps the file small and still pins the whole curve.
                let some = stride(from: 0, to: r.points.count, by: 8).map { r.points[$0] }
                per["\(ln)|\(vn)"] = ["peakHz": r.peakHz, "peakDb": r.peakDb, "hasPeak": r.hasPeak, "count": r.points.count,
                                      "every8th": ["f": some.map(\.f), "db": some.map(\.db)]] as [String: Any]
            } }
            rlc[c.id] = per
        }
        let bleed = Dictionary(uniqueKeysWithValues: TrebleBleed.Kind.allCases.map { k in
            (k.rawValue, TrebleBleed.presets(k).map { ["name": $0.name, "capPf": $0.bleed.capPf, "seriesKohm": $0.bleed.seriesKohm,
                                                        "parallelKohm": $0.bleed.parallelKohm, "cornerHz": j($0.bleed.cornerHz)] as [String: Any] })
        })
        let knobs = stride(from: 0.0, through: 10.0, by: 0.5).map { $0 }

        // Tone Map default X axis: √L of each visible pickup's primary capture, as % of the library median
        // (ExploreViews.swift).
        let roots = lib.views.compactMap { $0.primary.metrics.inductanceH }.filter { $0 > 0 }.map { $0.squareRoot() }.sorted()
        let median = roots.isEmpty ? 1 : roots[roots.count / 2]
        let toneMap = Dictionary(uniqueKeysWithValues: lib.views.map { v in
            (v.id, j(v.primary.metrics.inductanceH.flatMap { $0 > 0 ? 100 * $0.squareRoot() / median : nil }))
        })

        let views = lib.allViews.map { v in
            ["id": v.id, "name": v.name, "primary": v.primary.id, "bench": j(v.bench?.id), "inGuitar": j(v.inGuitar?.id),
             "captures": v.captures.map(\.id), "dna": j(v.dna), "dnaSource": v.dnaSource.rawValue] as [String: Any]
        }
        let queries = ["paf", "L>5", "R<9k", "fres:2k-3k", "q>=1.5", "bright>60", "body<40", "in-guitar", "bench",
                       "humbucker L>3", "nope=1", "fres:abc", "L=7.5", "peak>0"]
        let query = Dictionary(uniqueKeysWithValues: queries.map { q in
            let (pred, errors) = Query.compile(q)
            return (q, ["matches": lib.allViews.filter(pred).map(\.id), "errors": errors] as [String: Any])
        })
        let points = Dictionary(uniqueKeysWithValues: caps.map { c in
            (c.id, Dictionary(uniqueKeysWithValues: CurveKind.allCases.map { k in
                let p = Curves.points(c.data, k)
                return (k.rawValue, ["f": p.map(\.f), "db": p.map(\.db)])
            }))
        })

        try golden("analysis.json", [
            "heuristic": model(lib.model, caps),
            "fitted": model(DnaModel.fit(synth), synth),
            "similar": similar,
            "shapes": shapes,
            "similarityGrid": Similarity.grid,
            "pairing": pairs,
            "pairingSets": sets,
            "rlc": rlc,
            "trebleBleedPresets": bleed,
            "audioTaper": knobs.map { RlcModel.audioTaper($0) },
            "toneKnobToKohm500": knobs.map { RlcModel.toneKnobToKohm($0, potKohm: 500) },
            "logGrid": Curves.logGrid(20, 20000, 24),
            "responseRange": [lib.responseRange.lowerBound, lib.responseRange.upperBound],
            "toneMapOutputPercent": toneMap,
            "views": views,
            "query": query,
            "points": points,
        ] as [String: Any])
    }

    /// `shared/library-sample/`: a small data folder as the Mac app writes it, for the Windows app's format
    /// round-trip tests. Written only with PICKUPLAB_WRITE_GOLDEN=1 (it holds import times, so it isn't compared).
    /// shared/golden/samples.json: the built-in sample library exactly as each app builds it (curve data left out,
    /// its point count kept), plus each sample's Tone DNA as shown.
    @Test func samples() throws {
        let enc = JSONEncoder()
        func obj<T: Encodable>(_ v: T) throws -> [String: Any] {
            try JSONSerialization.jsonObject(with: try enc.encode(v)) as? [String: Any] ?? [:]
        }
        let lib = Library(captures: SampleLibrary.items.map(\.capture), pickups: SampleLibrary.items.map(\.pickup),
                          options: Options.defaults, syncLog: [])
        let rows: [Any] = try SampleLibrary.items.map { it in
            var c = try obj(it.capture)
            c["data"] = nil
            c["points"] = it.capture.data.freq.count
            let v = try #require(lib.view(it.pickup.id))
            return ["pickup": try obj(it.pickup), "capture": c, "dna": j(v.dna), "dnaSource": v.dnaSource.rawValue] as [String: Any]
        }
        try golden("samples.json", ["count": SampleLibrary.items.count, "outputMedian": lib.outputMedian, "samples": rows])
    }

    @Test func librarySample() throws {
        guard ProcessInfo.processInfo.environment["PICKUPLAB_WRITE_GOLDEN"] == "1" else { return }
        let root = Self.goldenDir.deletingLastPathComponent().appending(path: "library-sample")
        try? FileManager.default.removeItem(at: root)
        let paths = DataPaths(root: root)
        var caps = CapturesDb(), picks = PickupsDb()
        for f in Self.fixtureNames {
            try Sync.importBytes(try fixture(f), fileName: f, deviceSize: try fixture(f).count, caps: &caps, picks: &picks,
                                 paths: paths, rule: InGuitarRule())
        }
        for c in caps.captures { caps.index[c.fileName] = IndexEntry(size: c.deviceSize, captureId: c.id) }
        caps.deletedIds = ["0123456789abcdef"]
        if let i = picks.pickups.firstIndex(where: { $0.id == "paf-bridge" }) {
            picks.pickups[i].construction = ["magnetType": "Alnico 2", "coreLength": "52", "coreWidth": "12.7"]
            picks.pickups[i].maker = "Example Pickups"
            picks.pickups[i].tags = ["vintage", "bright"]
            picks.pickups[i].notes = "Line one\nLine two — with ünïcode and a / slash"
        }
        if let i = picks.pickups.firstIndex(where: { $0.id == "seymour-jb" }) { picks.pickups[i].status = .archived }
        try JSONFile.write(caps, to: paths.captures)
        try JSONFile.write(picks, to: paths.pickups)
        try JSONFile.write(Options.defaults, to: paths.options)
        let log = [SyncLogEntry(at: "2026-12-01T10:00:00.000Z", ok: true, message: "4 new, 0 unchanged", listed: 4,
                                downloaded: Self.fixtureNames, newCaptures: caps.captures.map(\.id), unchanged: 0, errors: [],
                                offline: nil),
                   SyncLogEntry(at: "2026-12-01T09:00:00.000Z", ok: false, message: "Device offline", listed: 0, downloaded: [],
                                newCaptures: [], unchanged: 0, errors: ["timeout"], offline: true, deleted: ["OLD.txt"],
                                pendingUpdates: nil, fullCheck: true)]
        try JSONFile.write(log, to: paths.syncLog)
        var updates = UpdatesDb()
        updates.dismissed = ["G_PAF.txt": ["deadbeef"]]
        updates.lastFullCheckAt = "2026-12-01T10:00:00.000Z"
        try JSONFile.write(updates, to: paths.updates)
    }

    @Test func formatting() throws {
        let values: [Double?] = [nil, 0, 0.123456, 1, 7.89, 1234.5, 12345.678, -3.25]
        let metrics = Dictionary(uniqueKeysWithValues: MetricKey.allCases.map { k in (k.rawValue, values.map { Fmt.metric(k, $0) }) })
        let defs = Metric.all.map {
            ["key": $0.key.rawValue, "label": $0.label, "short": $0.short, "unit": $0.unit, "scale": $0.scale,
             "unloadedOnly": $0.unloadedOnly, "help": $0.help] as [String: Any]
        }
        try golden("format.json", [
            "metric": metrics,
            "hzTick": [20.0, 50, 100, 500, 1000, 2000, 5000, 10000, 20000].map { Fmt.hzTick($0) },
            "metricDefs": defs,
            "queryHelp": Query.help,
            "dnaAxes": DnaAxis.allCases.map { ["id": $0.rawValue, "label": $0.label, "help": $0.help] },
            "reportFileSlugTitle": ["Pickup measurement report", "  --Hello, World!--  ", "", String(repeating: "abc ", count: 30)]
                .map { t -> String in
                    let s = String(ReportSpec(pickupIds: [], title: t).fileSlug.split(separator: "_", maxSplits: 2).last ?? "")
                    return s
                },
        ] as [String: Any])
    }

    /// Quality Control: every fixture pickup against every other as reference, with default and tight tolerances.
    @Test func qc() throws {
        let lib = try build().library
        func tol(_ t: QcTolerance) -> [String: Any] { ["metric": t.metric.rawValue, "kind": t.kind.rawValue, "value": t.value] }
        let tight = [QcTolerance(metric: .resistance20C, kind: .absolute, value: 50),
                     QcTolerance(metric: .inductanceH, kind: .percent, value: 1),
                     QcTolerance(metric: .loadedResonantHz, kind: .absolute, value: 0),
                     QcTolerance(metric: .temperatureC, kind: .absolute, value: 2)]
        var pairs: [[String: Any]] = []
        for r in lib.views.sorted(by: { $0.id < $1.id }) {
            for u in lib.views.sorted(by: { $0.id < $1.id }) {
                for (name, set) in [("default", QualityControl.defaultTolerances), ("tight", tight)] {
                    let q = QualityControl.compare(reference: r, unit: u, tolerances: set)
                    pairs.append([
                        "reference": r.id, "unit": u.id, "tolerances": name,
                        "referenceCapture": q.referenceCaptureId, "unitCapture": q.unitCaptureId,
                        "mixedSetups": q.mixedSetups, "verdict": q.verdict.rawValue,
                        "rows": q.rows.map { row in
                            ["metric": row.metric.rawValue, "label": QualityControl.label(row.metric), "reference": j(row.reference), "measured": j(row.measured),
                             "deviation": j(row.deviation), "deviationPercent": j(row.deviationPercent),
                             "status": row.status.rawValue, "deviationText": QualityControl.deviationText(row),
                             "toleranceText": row.tolerance.map(QualityControl.toleranceText) ?? ""] as [String: Any]
                        },
                    ])
                }
            }
        }
        // Edge cases for a single value: limits, zero reference, missing values.
        let edges: [(Double?, Double?, QcTolerance?)] = [
            (100, 105, QcTolerance(metric: .inductanceH, kind: .percent, value: 5)),
            (100, 105.0001, QcTolerance(metric: .inductanceH, kind: .percent, value: 5)),
            (100, 95, QcTolerance(metric: .inductanceH, kind: .percent, value: 5)),
            (3.2, 4.2, QcTolerance(metric: .loadedResonantPeakDb, kind: .absolute, value: 1)),
            (3.2, 2.1, QcTolerance(metric: .loadedResonantPeakDb, kind: .absolute, value: 1)),
            (0, 0, QcTolerance(metric: .gauss, kind: .percent, value: 10)),
            (0, 1, QcTolerance(metric: .gauss, kind: .percent, value: 10)),
            (nil, 1, QcTolerance(metric: .gauss, kind: .percent, value: 10)),
            (1, nil, QcTolerance(metric: .gauss, kind: .absolute, value: 10)),
            (1, 2, nil),
        ]
        try golden("qc.json", [
            "defaults": QualityControl.defaultTolerances.map(tol),
            "tight": tight.map(tol),
            "pairs": pairs,
            "status": edges.map { e in
                ["reference": j(e.0), "measured": j(e.1), "tolerance": e.2.map(tol) as Any? ?? NSNull(),
                 "status": QualityControl.status(reference: e.0, measured: e.1, tolerance: e.2).rawValue] as [String: Any]
            },
        ] as [String: Any])
    }

    /// Label sheets, and what a label and its QR code say.
    @Test func labels() throws {
        let views = try build().library.views.filter { !$0.isSample }.sorted { $0.id < $1.id }
        let texts = views.map { PickupLabel(view: $0, serial: "SN-1", model: "", company: "Example Pickups") }
            + [PickupLabel(view: views[0], serial: views[0].name, model: String(repeating: "Long model Ω ", count: 12), company: String(repeating: "Company ", count: 12))]
        try golden("labels.json", [
            "sheets": LabelSheet.all.map { s in
                ["id": s.id, "name": s.name, "paper": s.paper.rawValue, "width": s.width, "height": s.height, "perPage": s.perPage,
                 "positions": [0, 1, s.columns, s.perPage - 1].map { [s.position($0).x, s.position($0).y] }] as [String: Any]
            },
            "layouts": [(1, 1, 5), (20, 2, 2), (21, 5, 9)].map { f, c, n in
                let l = LabelLayout(sheet: .find("63x38"), first: f, copies: c)
                return ["first": f, "copies": c, "labels": n, "pages": l.pageCount(n), "firstPage": (0..<21).map { l.label(page: 0, place: $0, of: n) ?? -1 }] as [String: Any]
            },
            "labels": texts.map { l in
                ["pickup": l.view.id, "serial": l.serial, "model": l.model, "company": l.company, "title": l.title, "resistance": j(l.resistance),
                 "inductance": j(l.inductance), "loadedPeak": j(l.loadedPeak), "date": l.date, "qr": l.qrText] as [String: Any]
            },
            "names": ["STRAT_001", "a-b", "", "A B", "A.txt", "con", "COM1", "COMET"].map { ["name": $0, "ok": DirectControl.isCaptureName($0)] as [String: Any] },
        ] as [String: Any])
    }

    /// A batch as batch.json holds it, and the results both apps should work out from it.
    @Test func batch() throws {
        let b = BatchTests.sample()
        let v = BatchTests.view(b)
        try golden("batch.json", [
            "batch": try JSONSerialization.jsonObject(with: JSONEncoder().encode(b)),
            "title": v.title,
            "measured": v.measured,
            "counts": ["pass": v.count(.pass), "fail": v.count(.fail), "incomplete": v.count(.incomplete), "notMeasured": v.count(nil)],
            "units": v.units.map { u in
                ["name": u.name, "verdict": j(u.verdict?.rawValue),
                 "attempts": u.attempts.map { ["verdict": $0.result.verdict.rawValue, "reasons": Batch.reasons($0.result)] as [String: Any] }] as [String: Any]
            },
            "metrics": b.plan.tolerances.map { ["metric": $0.metric.rawValue, "mean": j(v.mean($0.metric)), "failures": v.failures($0.metric)] as [String: Any] },
            "statistics": b.plan.tolerances.flatMap { t in [false, true].map { passed in
                let r = v.statistics(t.metric, passedOnly: passed)
                return ["metric": t.metric.rawValue, "passedOnly": passed, "count": r.count, "mean": j(r.mean), "rsd": j(r.rsd)] as [String: Any]
            } },
            "commonFailures": v.commonFailuresText,
            "spreads": v.spreads.map { s in
                ["metric": s.metric.rawValue, "mean": j(s.mean), "low": s.low, "high": s.high,
                 "points": s.points.map { ["name": $0.name, "value": $0.value, "position": $0.position, "failed": $0.failed] as [String: Any] }] as [String: Any]
            },
            "chartExtent": BatchView.chartExtent(v.spreads),
            "search": ["", "strat", "golden 2026-12", "STRAT_002_R2", "tele", "strat L>2"].map { ["query": $0, "matches": v.matches($0)] as [String: Any] },
        ] as [String: Any])
    }

    /// Tone Map name placement cases (PointLabels): free space, plot edges, close points, a crowd, hover.
    var pointLabelCases: [(name: String, bounds: (Double, Double, Double, Double), first: String?, items: [PointLabels.Item])] {
        func it(_ id: String, _ x: Double, _ y: Double, w: Double = 60) -> PointLabels.Item {
            .init(id: id, x: x, y: y, radius: 4.5, width: w, height: 12)
        }
        let plot = (0.0, 0.0, 400.0, 300.0)
        let crowd = [it("a", 200, 150), it("b", 206, 146), it("c", 196, 160), it("d", 212, 156, w: 90), it("e", 200, 136), it("f", 230, 150)]
        return [
            ("alone", plot, nil, [it("a", 100, 100)]),
            ("top edge", plot, nil, [it("a", 100, 8)]),
            ("right edge", plot, nil, [it("a", 395, 150)]),
            ("stacked", plot, nil, [it("a", 100, 100), it("b", 100, 90)]),
            ("crowd", plot, nil, crowd),
            ("crowd, hovering f", plot, "f", crowd),
            ("no room", (0, 0, 20, 20), nil, [it("a", 10, 10)]),
            ("no room, hovered", (0, 0, 20, 20), "a", [it("a", 10, 10)]),
        ]
    }

    /// Chart zoom, pan, peak labels and zoomed level ranges (ChartMath).
    @Test func chart() throws {
        let b = try build()
        let limits = 20.0...Library.chartMaxHz
        let windows: [ClosedRange<Double>] = [limits, 1000...8000, 3000...6000, 20...200]
        var peaks: [[String: Any]] = []
        for c in b.caps.captures.sorted(by: { $0.name < $1.name }) {
            for kind in CurveKind.allCases {
                let pts = Curves.points(c.data, kind).map { (f: $0.f, db: Optional($0.db)) }
                for w in windows {
                    let p = ChartMath.peak(pts, lo: w.lowerBound, hi: w.upperBound)
                    peaks.append(["capture": c.name, "kind": kind.rawValue, "lo": w.lowerBound, "hi": w.upperBound,
                                  "f": j(p?.f), "db": j(p?.db)])
                }
            }
        }
        func r(_ x: ClosedRange<Double>?) -> Any { x.map { [$0.lowerBound, $0.upperBound] } ?? NSNull() }
        let zooms: [(ClosedRange<Double>, Double, Double)] = [
            (limits, 1.25, 0.5), (limits, 2, 0), (limits, 2, 1), (limits, 0.5, 0.5), (1000...8000, 1 / 1.25, 0.3),
            (1000...8000, 1000, 0.5), (3000...6000, 0.1, 0.9), (20...200, 1.5, 0.25),
        ]
        let pans: [(ClosedRange<Double>, Double)] = [(1000...8000, 0.25), (1000...8000, -0.5), (1000...8000, 5), (20...200, -1), (limits, 0.3)]
        let selects: [(ClosedRange<Double>, Double, Double)] = [
            (limits, 0.2, 0.6), (limits, 0.6, 0.2), (1000...8000, 0.5, 0.52), (limits, -0.2, 1.3), (limits, 0.99, 1.2), (20...200, 0, 0.5),
        ]
        try golden("chart.json", [
            "limits": [limits.lowerBound, limits.upperBound],
            "peaks": peaks,
            "zoom": zooms.map { ["range": r($0.0), "factor": $0.1, "at": $0.2, "result": r(ChartMath.zoom($0.0, factor: $0.1, at: $0.2, limits: limits))] },
            "pan": pans.map { ["range": r($0.0), "by": $0.1, "result": r(ChartMath.pan($0.0, by: $0.1, limits: limits))] },
            "fitted": [[], [3.0], [-12.5, 4.2], [-40, -2, 7.9], [0.5, 0.6]].map { ["values": $0, "result": r(ChartMath.fittedRange($0))] },
            "select": selects.map { ["range": r($0.0), "from": $0.1, "to": $0.2, "result": r(ChartMath.select($0.0, from: $0.1, to: $0.2, limits: limits))] },
            "labelSpan": [0.0, 120, 260, 660, 1200].map { ["width": $0, "result": ChartMath.labelSpan(width: $0)] },
            "fixedTickStep": [(-15.0, 25.0), (-48, 12), (-72, 24), (-30, 20), (-24, 24), (-20, 40), (-60, 25)].map {
                ["lower": $0.0, "upper": $0.1, "result": ChartMath.fixedTickStep($0.0...$0.1)]
            },
            "pointLabels": pointLabelCases.map { c in
                [
                    "name": c.name, "bounds": [c.bounds.0, c.bounds.1, c.bounds.2, c.bounds.3], "first": c.first as Any,
                    "items": c.items.map { ["id": $0.id, "x": $0.x, "y": $0.y, "radius": $0.radius, "width": $0.width, "height": $0.height] },
                    "result": PointLabels.place(c.items, bounds: c.bounds, first: c.first)
                        .map { ["id": $0.id, "side": $0.side.rawValue, "x": $0.x, "y": $0.y] },
                ] as [String: Any]
            },
        ] as [String: Any])
    }

    /// Sound Target radar dragging (RadarMath) and Find Similar ring style (ScoreRingStyle).
    @Test func radar() throws {
        let points: [(Double, Double)] = [(0, -80), (0, -200), (0, 40), (76, -25), (47, 65), (-47, 65), (-76, -25), (10, -10),
                                          (30.5, -60.25), (-0.4, -50.5), (0, -50.5), (0, 0), (120, 0)]
        var values: [[String: Any]] = []
        for (dx, dy) in points {
            for axis in 0..<5 {
                values.append(["dx": dx, "dy": dy, "axis": axis, "radius": 100.0,
                               "result": RadarMath.value(dx: dx, dy: dy, axis: axis, count: 5, radius: 100)])
            }
        }
        let handles: [[Double]] = [[50, 50, 50, 50, 50], [0, 100, 25, 75, 10], [100, 0, 0, 0, 100]]
        var handleOut: [[String: Any]] = []
        for v in handles {
            for i in 0..<5 {
                let h = RadarMath.handle(value: v[i], axis: i, count: 5, radius: 120)
                handleOut.append(["values": v, "axis": i, "radius": 120.0, "x": h.x, "y": h.y])
            }
        }
        var nearest: [[String: Any]] = []
        for v in handles {
            for (dx, dy) in points {
                let n = RadarMath.nearestHandle(dx: dx, dy: dy, values: v, radius: 100, reach: 14)
                nearest.append(["values": v, "dx": dx, "dy": dy, "radius": 100.0, "reach": 14.0, "result": n.map { $0 as Any } ?? NSNull()])
            }
        }
        try golden("radar.json", [
            "value": values,
            "handle": handleOut,
            "nearest": nearest,
            "ring": [0, 49, 50, 74, 75, 100].map { ["score": $0, "opacity": ScoreRingStyle.opacity($0), "spoken": ScoreRingStyle.spoken($0)] },
        ] as [String: Any])
    }

    /// Tone DNA radars with Brightness to the right, as on the Tonefinder (RadarMath with a start angle).
    @Test func radarAxes() throws {
        let start = RadarMath.tonefinderStart
        let points: [(Double, Double)] = [(80, 0), (200, 0), (-40, 0), (25, 76), (-65, 47), (-65, -47), (25, -76), (10, -10), (0, 0)]
        let sets: [[Double]] = [[50, 50, 50, 50, 50], [0, 100, 25, 75, 10], [100, 0, 0, 0, 100]]
        let axes = 0..<5
        try golden("radar-axes.json", [
            "start": start,
            "angle": axes.map { RadarMath.angle($0, count: 5, start: start) },
            "value": points.flatMap { p in axes.map { a in
                ["dx": p.0, "dy": p.1, "axis": a, "radius": 100.0,
                 "result": RadarMath.value(dx: p.0, dy: p.1, axis: a, count: 5, radius: 100, start: start)] as [String: Any]
            } },
            "handle": sets.flatMap { v in axes.map { a -> [String: Any] in
                let h = RadarMath.handle(value: v[a], axis: a, count: 5, radius: 120, start: start)
                return ["values": v, "axis": a, "radius": 120.0, "x": h.x, "y": h.y]
            } },
            "nearest": sets.flatMap { v in points.map { p -> [String: Any] in
                let n = RadarMath.nearestHandle(dx: p.0, dy: p.1, values: v, radius: 100, reach: 14, start: start)
                return ["values": v, "dx": p.0, "dy": p.1, "radius": 100.0, "reach": 14.0, "result": n.map { $0 as Any } ?? NSNull()]
            } },
            "labelCentre": axes.map { a -> [String: Any] in
                let l = RadarMath.labelCentre(a, count: 5, radius: 70, halfWidth: 25, halfHeight: 6, gap: 4, start: start)
                return ["axis": a, "radius": 70.0, "halfWidth": 25.0, "halfHeight": 6.0, "gap": 4.0, "x": l.x, "y": l.y]
            },
        ] as [String: Any])
    }

    /// Axis names never leave the space a radar is given.
    @Test(arguments: [(280.0, 180.0), (102, 88), (96, 80), (160, 130), (210, 170), (300, 260)])
    func radarFits(size: (Double, Double)) {
        let half = size.0 < 110 ? [7.0, 7, 9, 7, 9] : size.0 < 170 ? [19.0, 13, 23, 12, 9] : [25.0, 17, 30, 16, 12]
        let hh = 6.0, gap = 4.0
        let f = RadarMath.fit(width: size.0, height: size.1, halfWidths: half, halfHeight: hh, gap: gap, start: 0)
        #expect(f.radius > 15)
        for i in half.indices {
            let l = RadarMath.labelCentre(i, count: 5, radius: f.radius, halfWidth: half[i], halfHeight: hh, gap: gap, start: 0)
            #expect(f.x + l.x - half[i] >= -0.001 && f.x + l.x + half[i] <= size.0 + 0.001)
            #expect(f.y + l.y - hh >= 0 && f.y + l.y + hh <= size.1)
        }
    }
}
