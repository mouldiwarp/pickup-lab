import Foundation

// MARK: - Curves

public enum Curves {
    /// Log-spaced frequency grid.
    public static func logGrid(_ fMin: Double, _ fMax: Double, _ n: Int) -> [Double] {
        let a = log10(fMin), b = log10(fMax)
        return (0..<n).map { pow(10, a + (b - a) * Double($0) / Double(n - 1)) }
    }

    /// Linear interpolation of a (possibly gappy) curve at frequency f.
    public static func sample(_ freq: [Double], _ vals: [Double?], at f: Double) -> Double? {
        var lo = -1
        for i in freq.indices {
            guard let v = vals[i] else { continue }
            if freq[i] <= f { lo = i } else {
                guard lo >= 0, let lv = vals[lo] else { return nil }
                let t = (f - freq[lo]) / (freq[i] - freq[lo])
                return lv + t * (v - lv)
            }
        }
        return lo >= 0 && freq[lo] == f ? vals[lo] : nil
    }

    public static func values(_ d: CurveData, _ kind: CurveKind) -> [Double?] { kind == .loaded ? d.loaded : d.unloaded }

    public static func bandMean(_ d: CurveData, _ kind: CurveKind, _ f1: Double, _ f2: Double) -> Double? {
        let v = values(d, kind)
        var s = 0.0, n = 0
        for i in d.freq.indices where d.freq[i] >= f1 && d.freq[i] <= f2 {
            if let x = v[i] { s += x; n += 1 }
        }
        return n > 0 ? s / Double(n) : nil
    }

    public struct Point: Identifiable, Sendable {
        public var f: Double
        public var db: Double
        public var id: Double { f }
        public init(f: Double, db: Double) { self.f = f; self.db = db }
    }

    /// Chart points for one curve, skipping the 0 Hz row and gaps.
    public static func points(_ d: CurveData, _ kind: CurveKind, maxPoints: Int = 400) -> [Point] {
        let v = values(d, kind)
        let step = max(1, Int((Double(d.freq.count) / Double(maxPoints)).rounded(.up)))
        return stride(from: 0, to: d.freq.count, by: step).compactMap { i in
            guard d.freq[i] > 0, let y = v[i] else { return nil }
            return Point(f: d.freq[i], db: y)
        }
    }
}

// MARK: - Tone DNA estimation

public enum DnaSource: String, Sendable { case device, estimated }

public struct EffectiveDna: Sendable, Hashable {
    public var dna: ToneDna
    public var source: DnaSource
    public var saturated: Bool
}

/// Estimated Tone DNA for captures where the Tonefinder left Brightness/Clarity/... blank (or reported a
/// saturated all-100 profile).
///
/// Features use only the LOADED response and electrical parameters, so the same model applies to bench and
/// in-guitar captures: log(loaded resonance), loaded peak dB, log(L), log(R@20C), log(series Q), loaded Q and
/// "body ratio" (mean dB 100–800 Hz minus mean dB 1–4 kHz). A ridge regression per axis is fitted to bench
/// captures that DO carry device DNA, so estimates follow the Tonefinder's own scale. With fewer than four
/// reference captures it falls back to fixed heuristics.
public struct DnaModel: Sendable {
    public enum Kind: String, Sendable { case fitted, heuristic }
    public var kind: Kind
    public var samples: Int
    public var mean: [Double]
    public var std: [Double]
    public var weights: [DnaAxis: [Double]] // [bias, ...w]
    public var looMae: [DnaAxis: Double]? // leave-one-out mean abs error (0–100 scale)

    public static let featureNames = [
        "log loaded resonance", "loaded peak dB", "log inductance", "log DC resistance", "log series Q", "loaded Q", "body ratio",
    ]
    static let lambda = 1.5

    public static func features(_ c: Capture) -> [Double?] {
        let m = c.metrics
        func lg(_ v: Double?) -> Double? { if let v, v > 0 { return log(v) } else { return nil } }
        let low = Curves.bandMean(c.data, .loaded, 100, 800)
        let mid = Curves.bandMean(c.data, .loaded, 1000, 4000)
        return [
            lg(m.loadedResonantHz), m.loadedResonantPeakDb, lg(m.inductanceH), lg(m.resistance20C ?? m.resistance),
            lg(m.seriesQ), m.qLoaded, (low != nil && mid != nil) ? low! - mid! : nil,
        ]
    }

    public static func isReference(_ c: Capture) -> Bool {
        !c.inGuitar && c.deviceDna != nil && !TonefinderParser.isSaturated(c.deviceDna)
    }

    public static func fit(_ captures: [Capture]) -> DnaModel {
        let ref = captures.filter(isReference)
        let rows = ref.map(features)
        // The fixed formula scales each feature against the built-in samples, a set that never changes, so its
        // estimates don't move when pickups (or the samples themselves) are hidden, archived or added.
        if ref.count < 4 { return heuristic(sampleFeatures) }
        let (mean, std) = standardise(rows)
        let X = rows.map { z($0, mean, std) }
        var weights: [DnaAxis: [Double]] = [:]
        var mae: [DnaAxis: Double] = [:]
        for axis in DnaAxis.allCases {
            let y = ref.map { $0.deviceDna![axis] }
            weights[axis] = ridge(X, y)
            var err = 0.0
            for k in X.indices {
                var Xk = X, yk = y
                Xk.remove(at: k); yk.remove(at: k)
                let w = ridge(Xk, yk)
                err += abs(clamp(dot(w, X[k])) - y[k])
            }
            mae[axis] = err / Double(X.count)
        }
        return DnaModel(kind: .fitted, samples: ref.count, mean: mean, std: std, weights: weights, looMae: mae)
    }

    static let sampleFeatures = SampleLibrary.items.map { features($0.capture) }

    static func heuristic(_ rows: [[Double?]]) -> DnaModel {
        let (mean, std) = standardise(rows.isEmpty ? [featureNames.map { _ in 0 }] : rows)
        //                       lres  pkdB  logL  logR logSQ  Ql  body
        let w: [DnaAxis: [Double]] = [
            .brightness: [50, 12, 3, -6, -4, 8, 2, -4],
            .clarity: [50, 4, 8, -4, -4, 4, 8, -2],
            .compression: [50, -4, -4, 6, 10, -6, -4, 2],
            .attack: [50, 2, 10, 0, 2, 2, 6, 0],
            .body: [50, -10, -2, 6, 4, -4, -2, 10],
        ]
        return DnaModel(kind: .heuristic, samples: 0, mean: mean, std: std, weights: w, looMae: nil)
    }

    public func estimate(_ c: Capture) -> ToneDna {
        let x = Self.z(Self.features(c), mean, std)
        var d = ToneDna.zero
        for a in DnaAxis.allCases { d[a] = Self.clamp(Self.dot(weights[a]!, x)).rounded() }
        return d
    }

    /// Device DNA when trustworthy, otherwise the model estimate.
    public func effective(_ c: Capture) -> EffectiveDna {
        let sat = TonefinderParser.isSaturated(c.deviceDna)
        if let d = c.deviceDna, !sat { return EffectiveDna(dna: d, source: .device, saturated: false) }
        return EffectiveDna(dna: estimate(c), source: .estimated, saturated: sat)
    }

    // math helpers
    static func clamp(_ v: Double) -> Double { max(0, min(100, v)) }
    static func dot(_ w: [Double], _ x: [Double]) -> Double { w[0] + zip(x, w.dropFirst()).reduce(0) { $0 + $1.0 * $1.1 } }
    static func z(_ r: [Double?], _ mean: [Double], _ std: [Double]) -> [Double] {
        r.enumerated().map { j, v in v.map { ($0 - mean[j]) / std[j] } ?? 0 }
    }

    static func standardise(_ rows: [[Double?]]) -> ([Double], [Double]) {
        let p = rows.first?.count ?? featureNames.count
        var mean: [Double] = [], std: [Double] = []
        for j in 0..<p {
            let v = rows.compactMap { $0[j] }
            let m = v.isEmpty ? 0 : v.reduce(0, +) / Double(v.count)
            let s = v.count > 1 ? (v.reduce(0) { $0 + pow($1 - m, 2) } / Double(v.count - 1)).squareRoot() : 1
            mean.append(m)
            std.append(s == 0 ? 1 : s)
        }
        return (mean, std)
    }

    static func ridge(_ X: [[Double]], _ y: [Double]) -> [Double] {
        let p = X[0].count
        let ym = y.reduce(0, +) / Double(y.count)
        var A = [[Double]](repeating: [Double](repeating: 0, count: p), count: p)
        var b = [Double](repeating: 0, count: p)
        for i in 0..<p {
            for j in 0..<p { A[i][j] = X.reduce(0) { $0 + $1[i] * $1[j] } + (i == j ? lambda : 0) }
            b[i] = zip(X, y).reduce(0) { $0 + $1.0[i] * ($1.1 - ym) }
        }
        return [ym] + solve(A, b)
    }

    static func solve(_ A: [[Double]], _ b: [Double]) -> [Double] {
        let n = b.count
        var M = A.enumerated().map { $1 + [b[$0]] }
        for c in 0..<n {
            var p = c
            for r in (c + 1)..<max(c + 1, n) where abs(M[r][c]) > abs(M[p][c]) { p = r }
            M.swapAt(c, p)
            let d = M[c][c] == 0 ? 1e-12 : M[c][c]
            for r in 0..<n where r != c {
                let f = M[r][c] / d
                for k in c...n { M[r][k] -= f * M[c][k] }
            }
        }
        return (0..<n).map { i -> Double in
            let d: Double = M[i][i] == 0 ? 1e-12 : M[i][i]
            return M[i][n] / d
        }
    }
}

// MARK: - Similarity

public struct SimilarHit: Sendable, Identifiable {
    public var id: String
    public var score: Int // 0..100, higher = more similar
    public var curveRmsDb: Double
    public var metricDist: Double
    public var dnaDist: Double?
}

public enum Similarity {
    public static let grid = Curves.logGrid(100, 10000, 60)

    /// Curve normalised to 0 dB mean over the first 18 grid points (≈100–400 Hz) so level offsets don't dominate.
    public static func shape(_ c: Capture, _ kind: CurveKind? = nil) -> [Double?] {
        let vals = Curves.values(c.data, kind ?? c.primaryKind)
        let v = grid.map { Curves.sample(c.data.freq, vals, at: $0) }
        let ref = v.prefix(18).compactMap { $0 }
        let off = ref.isEmpty ? 0 : ref.reduce(0, +) / Double(ref.count)
        return v.map { $0.map { $0 - off } }
    }

    public static func rms(_ a: [Double?], _ b: [Double?]) -> Double {
        var s = 0.0, n = 0
        for (x, y) in zip(a, b) { if let x, let y { s += (x - y) * (x - y); n += 1 } }
        return n > 0 ? (s / Double(n)).squareRoot() : .infinity
    }

    static let metricKeys: [MetricKey] = [.inductanceH, .resistance20C, .loadedResonantHz, .loadedResonantPeakDb, .seriesQ]

    /// Relative (log-ratio) distance on key electrical parameters.
    static func metricDistance(_ a: Capture, _ b: Capture) -> Double {
        var s = 0.0, n = 0
        for k in metricKeys {
            guard let x = a.metrics[k], let y = b.metrics[k] else { continue }
            let d = k == .loadedResonantPeakDb ? (x - y) / 6 : log(abs(x) / abs(y == 0 ? 1e-9 : y))
            s += d * d
            n += 1
        }
        return n > 0 ? (s / Double(n)).squareRoot() : 1
    }

    /// Weighted blend of curve shape RMS (dB), electrical-parameter log distance and DNA distance.
    public static func findSimilar(_ target: Capture, pool: [Capture], dna: [String: ToneDna], limit: Int = 10) -> [SimilarHit] {
        let tv = shape(target)
        return pool.filter { $0.id != target.id }.map { c in
            let r = rms(tv, shape(c))
            let md = metricDistance(target, c)
            var dd: Double?
            if let da = dna[target.id], let db = dna[c.id] { dd = da.distance(to: db) }
            let combined = r / 3 + md * 2 + (dd ?? 20) / 25
            return SimilarHit(id: c.id, score: Int((100 * exp(-combined / 2)).rounded()), curveRmsDb: r, metricDist: md, dnaDist: dd)
        }
        .sorted { $0.score > $1.score }
        .prefix(limit).map { $0 }
    }

    public static func rankByDna(_ target: ToneDna, dna: [String: ToneDna]) -> [(id: String, distance: Double)] {
        dna.map { (id: $0.key, distance: $0.value.distance(to: target)) }.sorted { $0.distance < $1.distance }
    }
}

// MARK: - RLC load model

/// Guitar load: cable capacitance, volume pot, tone pot + cap, amp input.
public struct LoadParams: Codable, Sendable, Hashable {
    public var cablePf: Double
    public var volumeKohm: Double // 0 = no pot
    public var toneKohm: Double // tone pot in circuit
    public var toneCapNf: Double // 0 = no tone circuit
    public var ampInputKohm: Double

    public init(cablePf: Double, volumeKohm: Double, toneKohm: Double, toneCapNf: Double, ampInputKohm: Double) {
        self.cablePf = cablePf
        self.volumeKohm = volumeKohm
        self.toneKohm = toneKohm
        self.toneCapNf = toneCapNf
        self.ampInputKohm = ampInputKohm
    }

    public static let standard = LoadParams(cablePf: 470, volumeKohm: 500, toneKohm: 500, toneCapNf: 22, ampInputKohm: 1000)

    /// Tone capacitors builders reach for, in nF (shown in µF: 0.01 … 0.22 µF).
    public static let commonToneCapsNf: [Double] = [10, 15, 22, 33, 47, 50, 68, 100, 220]
    /// Largest tone cap the editors accept, in nF (0.47 µF).
    public static let maxToneCapNf: Double = 470

    /// A tone cap value in µF as builders write it, e.g. 22 nF → "0.022".
    public static func microfarads(_ nf: Double) -> String {
        let f = NumberFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.minimumIntegerDigits = 1
        f.maximumFractionDigits = 4
        return f.string(from: NSNumber(value: nf / 1000)) ?? "\(nf / 1000)"
    }
}

/// A treble bleed network fitted across the volume pot's input lug (3) and wiper (2).
/// Typical values from published builds; all are starting points to tune by ear.
public struct TrebleBleed: Codable, Sendable, Hashable {
    public enum Kind: String, CaseIterable, Codable, Sendable, Identifiable {
        case none, capOnly, seriesRC, seriesRCParallel
        public var id: String { rawValue }
        public var label: String {
            switch self {
            case .none: "None"
            case .capOnly: "Capacitor only"
            case .seriesRC: "Capacitor + resistor in series"
            case .seriesRCParallel: "Series resistor + capacitor ‖ resistor"
            }
        }
        public var short: String {
            switch self {
            case .none: "no bleed"
            case .capOnly: "cap only"
            case .seriesRC: "series RC"
            case .seriesRCParallel: "series R + C‖R"
            }
        }
    }

    public var kind: Kind
    public var capPf: Double
    /// Resistor in series with the capacitor (series types).
    public var seriesKohm: Double
    /// Resistor across the capacitor (third type only).
    public var parallelKohm: Double

    public init(kind: Kind, capPf: Double, seriesKohm: Double = 0, parallelKohm: Double = 0) {
        self.kind = kind; self.capPf = capPf; self.seriesKohm = seriesKohm; self.parallelKohm = parallelKohm
    }

    public static let none = TrebleBleed(kind: .none, capPf: 1000)

    public struct Preset: Identifiable, Sendable {
        public var name: String
        public var bleed: TrebleBleed
        public var id: String { name }
    }

    /// Typical published values for each type.
    public static func presets(_ kind: Kind) -> [Preset] {
        switch kind {
        case .none: []
        case .capOnly: [
            Preset(name: "1000 pF (1960s Fender Telecaster)", bleed: .init(kind: .capOnly, capPf: 1000)),
            Preset(name: "680 pF", bleed: .init(kind: .capOnly, capPf: 680)),
            Preset(name: "470 pF (common starting point)", bleed: .init(kind: .capOnly, capPf: 470)),
            Preset(name: "220 pF (subtle)", bleed: .init(kind: .capOnly, capPf: 220)),
        ]
        case .seriesRC: [
            Preset(name: "1.2 nF + 130 kΩ (Kinman)", bleed: .init(kind: .seriesRC, capPf: 1200, seriesKohm: 130)),
            Preset(name: "1 nF + 100 kΩ", bleed: .init(kind: .seriesRC, capPf: 1000, seriesKohm: 100)),
            Preset(name: "1.2 nF + 120 kΩ", bleed: .init(kind: .seriesRC, capPf: 1200, seriesKohm: 120)),
        ]
        case .seriesRCParallel: [
            Preset(name: "1.2 nF ‖ 130 kΩ + 20 kΩ (Fender American Professional)", bleed: .init(kind: .seriesRCParallel, capPf: 1200, seriesKohm: 20, parallelKohm: 130)),
            Preset(name: "1.2 nF ‖ 150 kΩ + 20 kΩ (Parrish, alt. value)", bleed: .init(kind: .seriesRCParallel, capPf: 1200, seriesKohm: 20, parallelKohm: 150)),
        ]
        }
    }

    public static func defaults(_ kind: Kind) -> TrebleBleed { presets(kind).first?.bleed ?? .none }

    /// Network impedance at angular frequency w, or nil when there is no bleed.
    func impedance(_ w: Double) -> RlcModel.C? {
        let c = max(capPf, 1) * 1e-12
        let zc = RlcModel.C(re: 0, im: -1 / (w * c))
        switch kind {
        case .none: return nil
        case .capOnly: return zc
        case .seriesRC: return RlcModel.add(zc, RlcModel.C(re: seriesKohm * 1e3, im: 0))
        case .seriesRCParallel:
            var zcp = zc
            if parallelKohm > 0 {
                zcp = RlcModel.inv(RlcModel.add(RlcModel.inv(zc), RlcModel.C(re: 1 / (parallelKohm * 1e3), im: 0)))
            }
            return RlcModel.add(zcp, RlcModel.C(re: seriesKohm * 1e3, im: 0))
        }
    }

    /// Corner frequency of the RC pair (series types), for display.
    public var cornerHz: Double? {
        let r = kind == .seriesRC ? seriesKohm : kind == .seriesRCParallel ? parallelKohm : 0
        guard r > 0, capPf > 0 else { return nil }
        return 1 / (2 * Double.pi * r * 1e3 * capPf * 1e-12)
    }
}

/// Where the volume knob is and what is fitted across it.
public struct VolumeSetting: Sendable, Hashable {
    /// 0–10, audio taper.
    public var knob: Double
    public var bleed: TrebleBleed
    public init(knob: Double = 10, bleed: TrebleBleed = .none) { self.knob = knob; self.bleed = bleed }
    public static let full = VolumeSetting()
}

/// Lumped pickup model: series R + L with the coil's self-capacitance C across its output.
/// The pickup drives the tone circuit (pot + cap to ground) and the volume pot, wired as a divider:
/// the top section (lug 3 to wiper) with any treble bleed across it, the bottom section (wiper to ground)
/// in parallel with the cable capacitance and the amp input.
public enum RlcModel {
    public struct Result: Sendable {
        public var points: [Curves.Point]
        public var peakHz: Double
        public var peakDb: Double
        /// False when the curve has no resonant bump, only a maximum at the edge of the range.
        public var hasPeak: Bool {
            guard let first = points.first, let last = points.last else { return false }
            return peakHz > first.f * 1.05 && peakHz < last.f / 1.05
        }
    }

    struct C { var re: Double; var im: Double }
    static func add(_ a: C, _ b: C) -> C { C(re: a.re + b.re, im: a.im + b.im) }
    static func mul(_ a: C, _ b: C) -> C { C(re: a.re * b.re - a.im * b.im, im: a.re * b.im + a.im * b.re) }
    static func div(_ a: C, _ b: C) -> C {
        let d = b.re * b.re + b.im * b.im
        return C(re: (a.re * b.re + a.im * b.im) / d, im: (a.im * b.re - a.re * b.im) / d)
    }
    static func inv(_ a: C) -> C { div(C(re: 1, im: 0), a) }

    public static let defaultGrid = Curves.logGrid(20, 20000, 240)

    /// Fraction of an audio-taper pot between wiper and ground at a knob setting (0–10).
    public static func audioTaper(_ knob: Double) -> Double {
        let k = min(max(knob, 0), 10)
        return (pow(10, k / 10) - 1) / 9
    }

    public static func simulate(r: Double, l: Double, cPf: Double, load: LoadParams,
                                volume: VolumeSetting = .full, freqs: [Double] = defaultGrid) -> Result {
        let pts = freqs.map { f -> Curves.Point in
            let w = 2 * Double.pi * f
            let zs = C(re: r, im: w * l)
            // Output side of the volume pot: cable + amp (+ bottom of the pot).
            var yOut = C(re: 0, im: w * load.cablePf * 1e-12)
            if load.ampInputKohm > 0 { yOut = add(yOut, C(re: 1 / (load.ampInputKohm * 1e3), im: 0)) }
            var zTop: C? = nil
            if load.volumeKohm > 0 {
                let pot = load.volumeKohm * 1e3
                let rBottom = max(10, pot * audioTaper(volume.knob))
                let rTop = pot - rBottom
                yOut = add(yOut, C(re: 1 / rBottom, im: 0))
                if rTop > 1 {
                    var yTop = C(re: 1 / rTop, im: 0)
                    if let zb = volume.bleed.impedance(w) { yTop = add(yTop, inv(zb)) }
                    zTop = inv(yTop)
                }
            }
            let zOut = inv(yOut)
            let zChain = zTop.map { add($0, zOut) } ?? zOut
            // Pickup output node: coil capacitance ‖ tone circuit ‖ volume chain.
            var yA = add(C(re: 0, im: w * cPf * 1e-12), inv(zChain))
            if load.toneCapNf > 0, load.toneKohm.isFinite {
                yA = add(yA, inv(C(re: load.toneKohm * 1e3, im: -1 / (w * load.toneCapNf * 1e-9))))
            }
            let zA = inv(yA)
            var h = div(zA, add(zs, zA))
            if zTop != nil { h = mul(h, div(zOut, zChain)) }
            return Curves.Point(f: f, db: 20 * log10((h.re * h.re + h.im * h.im).squareRoot()))
        }
        let peak = pts.max { $0.db < $1.db } ?? Curves.Point(f: 0, db: 0)
        return Result(points: pts, peakHz: peak.f, peakDb: peak.db)
    }

    /// Model for a capture, if it has R, L and C.
    public static func simulate(_ c: Capture, load: LoadParams, volume: VolumeSetting = .full) -> Result? {
        guard let r = c.metrics.resistance20C ?? c.metrics.resistance, let l = c.metrics.inductanceH,
              let cp = c.metrics.capacitancePf, l > 0 else { return nil }
        return simulate(r: r, l: l, cPf: cp, load: load, volume: volume)
    }

    /// Rough mapping from "tone knob 0–10" (audio taper) to resistance in circuit.
    public static func toneKnobToKohm(_ knob: Double, potKohm: Double) -> Double {
        if knob >= 10 { return potKohm }
        let frac = (pow(10, knob / 10) - 1) / 9
        return max(0.1, potKohm * frac)
    }
}
