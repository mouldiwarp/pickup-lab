import PickupLabCore
import SwiftUI

extension Color {
    init(hex: UInt32) {
        self.init(.sRGB, red: Double((hex >> 16) & 0xFF) / 255, green: Double((hex >> 8) & 0xFF) / 255, blue: Double(hex & 0xFF) / 255)
    }
}

enum Theme {
    static let gold = Color(hex: 0xC5A059)
    static let obsidian = Color(hex: 0x121212)
    static let slate = Color(hex: 0x1E1E1E)
    static let steel = Color(hex: 0x8E8E8E)
    static let offwhite = Color(hex: 0xE0E0E0)
    static let inGuitar = Color(hex: 0xF0A020)
    static let ok = Color(hex: 0x6FBF73)

    /// Distinct series colours that read on the dark UI.
    static let series: [Color] = [0xC5A059, 0x4FB3BF, 0xE0736A, 0x9D8CF0, 0x7FBF5F, 0xE38FC4].map { Color(hex: $0) }
    /// Darker variants for the white printed report.
    static let print: [Color] = [0xA8823A, 0x2F8A96, 0xC0574E, 0x7462C8, 0x5A9A3C, 0xB8609A, 0x3B6FB6, 0x8C5A2B, 0x3A3A3A, 0x9A9A2E].map { Color(hex: $0) }

    static func series(_ i: Int) -> Color { series[i % series.count] }
}

struct InGuitarBadge: View {
    var compact = false
    var body: some View {
        Text(compact ? "IN GUITAR" : "IN GUITAR · LOADED")
            .font(.system(size: 9, weight: .bold))
            .padding(.horizontal, 5).padding(.vertical, 2)
            .background(Theme.inGuitar.opacity(0.2), in: RoundedRectangle(cornerRadius: 3))
            .foregroundStyle(Theme.inGuitar)
            .help(Tips.libraryInGuitarBadge)
    }
}

/// Marks a built-in sample pickup (read-only reference data).
struct SampleBadge: View {
    var body: some View {
        Text("SAMPLE")
            .font(.system(size: 9, weight: .bold))
            .padding(.horizontal, 5).padding(.vertical, 2)
            .background(Color.purple.opacity(0.18), in: RoundedRectangle(cornerRadius: 3))
            .foregroundStyle(Color.purple)
            .help(Tips.librarySampleBadge)
    }
}

struct DnaSourceBadge: View {
    var source: DnaSource
    /// Also label ratings that came from the Tonefinder (used where there is room).
    var showDevice = false

    static let estimatedHelp = Tips.libraryDnaEstimated
    static let deviceHelp = Tips.libraryDnaDevice

    var body: some View {
        if source == .estimated {
            chip("est. DNA").help(Self.estimatedHelp)
        } else if showDevice {
            chip("Tonefinder").help(Self.deviceHelp)
        }
    }

    private func chip(_ text: String) -> some View {
        Text(text)
            .font(.system(size: 9, weight: .semibold))
            .padding(.horizontal, 4).padding(.vertical, 1)
            .overlay(RoundedRectangle(cornerRadius: 3).stroke(.secondary.opacity(0.5)))
            .foregroundStyle(.secondary)
    }
}

/// One line saying where Tone DNA ratings came from, for places that show a radar.
struct DnaSourceNote: View {
    var estimated: Bool
    var compare = false
    var body: some View {
        Text(compare
             ? "Dashed: estimated by Pickup Lab from the frequency response, not a Tonefinder rating."
             : estimated
             ? "Estimated by Pickup Lab from the frequency response. The Tonefinder did not rate this capture."
             : "Rated by the Tonefinder.")
            .font(.caption2)
            .foregroundStyle(.secondary)
            .fixedSize(horizontal: false, vertical: true)
    }
}

struct IntegrityChips: View {
    var flags: [String]
    var body: some View {
        FlowLayout(spacing: 4) {
            ForEach(Array(NSOrderedSet(array: flags)) as? [String] ?? flags, id: \.self) { f in
                let good = f.uppercased().hasSuffix(" OK") || f.uppercased().contains("CONF HIGH")
                let warn = f.uppercased().contains("LOW") || f.uppercased().contains("FAIL") || f.uppercased().contains("WARN")
                Text(f)
                    .font(.system(size: 10, design: .monospaced))
                    .padding(.horizontal, 5).padding(.vertical, 2)
                    .background((warn ? Color.orange : good ? Theme.ok : Color.secondary).opacity(0.15), in: RoundedRectangle(cornerRadius: 3))
                    .foregroundStyle(warn ? Color.orange : good ? Theme.ok : Color.secondary)
            }
        }
    }
}

/// Simple wrapping layout for chips.
struct FlowLayout: Layout {
    var spacing: CGFloat = 6
    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let maxW = proposal.width ?? .infinity
        var x: CGFloat = 0, y: CGFloat = 0, rowH: CGFloat = 0, w: CGFloat = 0
        for s in subviews {
            let sz = s.sizeThatFits(.unspecified)
            if x > 0 && x + sz.width > maxW { y += rowH + spacing; x = 0; rowH = 0 }
            x += sz.width + spacing
            rowH = max(rowH, sz.height)
            w = max(w, x - spacing)
        }
        return CGSize(width: min(w, maxW), height: y + rowH)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var x = bounds.minX, y = bounds.minY, rowH: CGFloat = 0
        for s in subviews {
            let sz = s.sizeThatFits(.unspecified)
            if x > bounds.minX && x + sz.width > bounds.maxX { y += rowH + spacing; x = bounds.minX; rowH = 0 }
            s.place(at: CGPoint(x: x, y: y), proposal: ProposedViewSize(sz))
            x += sz.width + spacing
            rowH = max(rowH, sz.height)
        }
    }
}

struct EmptyHint: View {
    var title: String
    var message: String
    var icon = "tray"
    var body: some View {
        ContentUnavailableView(title, systemImage: icon, description: Text(message))
    }
}

/// Lets the user pick a pickup from the library.
struct PickupPicker: View {
    @Environment(AppModel.self) private var model
    var title: String
    @Binding var selection: String?
    var body: some View {
        Picker(title, selection: $selection) {
            Text("Choose…").tag(String?.none)
            ForEach(model.library.views) { v in
                Text(v.name + (v.hasInGuitar && !v.hasBench ? "  (in guitar)" : "")).tag(String?.some(v.id))
            }
        }
    }
}

/// A number you can type into (Tab between fields, Return to apply) with a stepper alongside.
/// Typed values are clamped to `range`.
struct NumberField: View {
    @Binding var value: Double
    var range: ClosedRange<Double>
    var step: Double
    var unit: String
    /// Shown next to the field when the value is 0, e.g. "none".
    var zeroNote: String? = nil
    var width: CGFloat = 72

    private var clamped: Binding<Double> {
        Binding(get: { value }, set: { value = min(max($0, range.lowerBound), range.upperBound) })
    }

    var body: some View {
        HStack(spacing: 6) {
            TextField("", value: clamped, format: .number.precision(.fractionLength(0...2)).grouping(.never))
                .labelsHidden()
                .textFieldStyle(.roundedBorder)
                .multilineTextAlignment(.trailing)
                .monospacedDigit()
                .frame(width: width)
            Text(unit).foregroundStyle(.secondary).fixedSize()
            Stepper("", value: clamped, in: range, step: step).labelsHidden()
            if let zeroNote, value == 0 {
                Text(zeroNote).font(.caption).foregroundStyle(.secondary).fixedSize()
            }
        }
    }
}

extension NumberField {
    /// Integer flavour.
    init(int: Binding<Int>, range: ClosedRange<Int>, step: Int = 1, unit: String, zeroNote: String? = nil, width: CGFloat = 72) {
        self.init(value: Binding(get: { Double(int.wrappedValue) }, set: { int.wrappedValue = Int($0.rounded()) }),
                  range: Double(range.lowerBound)...Double(range.upperBound), step: Double(step), unit: unit, zeroNote: zeroNote, width: width)
    }
}

/// Tone capacitor in µF, as guitar builders talk about it, with a menu of common values. The value is kept in
/// nF (`LoadParams.toneCapNf`); only the display is µF. 0 = no tone circuit.
struct ToneCapField: View {
    @Binding var nf: Double
    var width: CGFloat = 72

    private var microfarads: Binding<Double> {
        Binding(get: { nf / 1000 }, set: { nf = min(max($0 * 1000, 0), LoadParams.maxToneCapNf) })
    }

    var body: some View {
        HStack(spacing: 6) {
            TextField("", value: microfarads, format: .number.precision(.fractionLength(0...4)).grouping(.never))
                .labelsHidden()
                .textFieldStyle(.roundedBorder)
                .multilineTextAlignment(.trailing)
                .monospacedDigit()
                .frame(width: width)
            Text("µF").foregroundStyle(.secondary).fixedSize()
            Menu {
                ForEach(LoadParams.commonToneCapsNf, id: \.self) { v in
                    Button("\(LoadParams.microfarads(v)) µF  (\(Int(v)) nF)") { nf = v }
                }
                Divider()
                Button("None (no tone circuit)") { nf = 0 }
            } label: {
                Text("Common")
            }
            .menuStyle(.borderlessButton)
            .fixedSize()
            .help(Tips.loadSimToneCapCommon)
            if nf == 0 {
                Text("none").font(.caption).foregroundStyle(.secondary).fixedSize()
            }
        }
    }
}

/// Window backdrop: a faint photo, two slowly drifting amber glows and a dark vignette.
struct AtmosphereBackground: View {
    var image: NSImage?
    var opacity: Double
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.colorScheme) private var scheme
    @State private var drift = false

    var body: some View {
        GeometryReader { g in
            let w = g.size.width, h = g.size.height
            ZStack {
                (scheme == .dark ? Theme.obsidian : Color(nsColor: .windowBackgroundColor))
                if let image {
                    Image(nsImage: image)
                        .resizable()
                        .aspectRatio(contentMode: .fill)
                        .frame(width: w, height: h)
                        .clipped()
                        .opacity(scheme == .dark ? opacity : opacity * 0.45)
                }
                Circle().fill(Theme.gold.opacity(0.10))
                    .frame(width: 640, height: 640).blur(radius: 140)
                    .position(x: w * 0.3, y: 40)
                    .offset(x: drift ? w * 0.03 : 0, y: drift ? -h * 0.02 : 0)
                    .scaleEffect(drift ? 1.05 : 1)
                Circle().fill(Theme.gold.opacity(0.08))
                    .frame(width: 500, height: 500).blur(radius: 120)
                    .position(x: w * 0.85, y: h * 0.25)
                    .offset(x: drift ? -w * 0.04 : 0, y: drift ? h * 0.03 : 0)
                if scheme == .dark {
                    RadialGradient(colors: [.clear, Theme.obsidian], center: .center,
                                   startRadius: min(w, h) * 0.35, endRadius: max(w, h) * 0.75)
                }
            }
            .frame(width: w, height: h)
        }
        .ignoresSafeArea()
        .allowsHitTesting(false)
        .accessibilityHidden(true)
        .onAppear {
            guard !reduceMotion else { return }
            withAnimation(.easeInOut(duration: 26).repeatForever(autoreverses: true)) { drift = true }
        }
    }
}
