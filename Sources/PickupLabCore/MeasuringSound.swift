import Foundation

/// The sounds played when a measurement started from the app ends. They're made here, not shipped as files, so both
/// apps sound the same (MeasuringSound.cs).
public enum MeasuringSound: String, Sendable, CaseIterable {
    /// Within tolerance: two rising notes.
    case pass
    /// Out of tolerance, or values are missing: two falling notes.
    case fail
    /// Direct Control, where nothing is judged: one note.
    case done
    /// No result: three low notes.
    case problem

    /// Nil when the measurement gave no result.
    public init(verdict: QcVerdict?) {
        self = switch verdict { case nil: .problem; case .pass: .pass; case .fail, .incomplete: .fail }
    }

    /// Frequency in Hz and length in seconds.
    var notes: [(hz: Double, seconds: Double)] {
        switch self {
        case .pass: [(880, 0.15), (1320, 0.4)]
        case .fail: [(660, 0.2), (440, 0.5)]
        case .done: [(880, 0.5)]
        case .problem: [(392, 0.2), (392, 0.2), (392, 0.35)]
        }
    }

    static let rate = 44_100

    /// A WAV file: mono, 16 bits.
    public var wav: Data {
        var samples: [Int16] = []
        for note in notes {
            let count = Int((note.seconds * Double(Self.rate)).rounded())
            for i in 0..<count {
                let t = Double(i) / Double(Self.rate), left = note.seconds - t
                // Quick in, fading like a bell, and silent at the end so nothing clicks.
                let level = min(1, t / 0.005) * min(1, left / 0.02) * exp(-3 * t / note.seconds)
                let wave = sin(2 * .pi * note.hz * t) + 0.3 * sin(4 * .pi * note.hz * t)
                samples.append(Int16(wave / 1.3 * level * 0.6 * 32_767))
            }
        }
        var d = Data()
        func put<T: FixedWidthInteger>(_ v: T) { withUnsafeBytes(of: v.littleEndian) { d.append(contentsOf: $0) } }
        let bytes = samples.count * 2
        d.append(contentsOf: Array("RIFF".utf8)); put(UInt32(36 + bytes)); d.append(contentsOf: Array("WAVEfmt ".utf8))
        put(UInt32(16)); put(UInt16(1)); put(UInt16(1)); put(UInt32(Self.rate)); put(UInt32(Self.rate * 2)); put(UInt16(2)); put(UInt16(16))
        d.append(contentsOf: Array("data".utf8)); put(UInt32(bytes))
        samples.forEach(put)
        return d
    }
}
