import PickupLabCore
import SwiftUI

// MARK: - Quality Control
//
// Checks one pickup against a reference pickup with a ± tolerance per measurement, laid out like the Tonefinder's
// own Quality Control screen (parameters, names, column order). Tolerances are saved on this Mac (not in the data folder).

extension QualityControl {
    /// The tolerances saved by the Quality Control page ("qc.tolerances"); empty or unreadable = the starting values.
    static func saved(_ json: String) -> [QcTolerance] {
        guard !json.isEmpty, let d = json.data(using: .utf8),
              let t = try? JSONDecoder().decode([QcTolerance].self, from: d) else { return defaultTolerances }
        return t
    }
}

struct QualityControlView: View {
    @Environment(AppModel.self) private var model
    @AppStorage("qc.reference") private var referenceId = ""
    @AppStorage("qc.unit") private var unitId = ""
    /// JSON array of QcTolerance. Empty = Pickup Lab's starting values.
    @AppStorage("qc.tolerances") private var tolerancesJson = ""

    private var tolerances: [QcTolerance] { QualityControl.saved(tolerancesJson) }

    private func save(_ t: [QcTolerance]) {
        tolerancesJson = (try? String(decoding: JSONEncoder().encode(t), as: UTF8.self)) ?? ""
    }

    private func binding(_ id: Binding<String>) -> Binding<String?> {
        Binding(get: { id.wrappedValue.isEmpty ? nil : id.wrappedValue }, set: { id.wrappedValue = $0 ?? "" })
    }

    var body: some View {
        let reference = model.library.view(referenceId)
        let unit = model.library.view(unitId)
        VStack(spacing: 0) {
            HStack {
                PickupPicker(title: "Reference", selection: binding($referenceId)).frame(maxWidth: 280)
                    .help(Tips.qcReference)
                Button { (referenceId, unitId) = (unitId, referenceId) } label: { Image(systemName: "arrow.left.arrow.right") }
                    .disabled(referenceId.isEmpty && unitId.isEmpty)
                    .help(Tips.qcSwap)
                PickupPicker(title: "Check", selection: binding($unitId)).frame(maxWidth: 280)
                    .help(Tips.qcUnit)
                Spacer()
                Button("Default tolerances") { tolerancesJson = "" }
                    .disabled(tolerancesJson.isEmpty)
                    .help(Tips.qcResetTolerances)
            }
            .controlSize(.small)
            .padding(12)
            Divider()
            if let reference, let unit {
                let result = QualityControl.compare(reference: reference, unit: unit, tolerances: tolerances)
                ScrollView {
                    VStack(alignment: .leading, spacing: 14) {
                        verdict(result, reference: reference, unit: unit)
                        table(result)
                    }
                    .padding(16)
                    .frame(maxWidth: 980, alignment: .leading)
                }
            } else {
                EmptyHint(title: "Choose a reference and a pickup to check",
                          message: "Quality Control compares a pickup with a reference pickup, measurement by measurement, and shows whether each is within its tolerance.",
                          icon: Section.qualityControl.icon)
            }
        }
        .navigationTitle("Quality Control")
    }

    // MARK: Verdict

    func verdict(_ r: QcResult, reference: PickupView, unit: PickupView) -> some View {
        let (label, icon, colour): (String, String, Color) = switch r.verdict {
        case .pass: ("PASS", "checkmark.seal.fill", Theme.ok)
        case .fail: ("FAIL", "xmark.octagon.fill", .red)
        case .incomplete: ("INCOMPLETE", "questionmark.circle.fill", .orange)
        }
        return HStack(alignment: .center, spacing: 14) {
            Image(systemName: icon).font(.system(size: 34)).foregroundStyle(colour)
            VStack(alignment: .leading, spacing: 3) {
                Text("Quality global result").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                Text(label).font(.title2.weight(.semibold)).foregroundStyle(colour)
                Text("\(unit.name) against \(reference.name): \(r.passed) of \(r.checked) checked parameters within tolerance")
                    .font(.callout).foregroundStyle(.secondary)
                if r.mixedSetups {
                    Label("One capture is on the bench and the other in a guitar: not like for like.", systemImage: "exclamationmark.triangle")
                        .font(.caption).foregroundStyle(.orange)
                        .help(Tips.qcMixedSetups)
                }
            }
            Spacer()
        }
        .padding(12)
        .background(colour.opacity(0.08), in: RoundedRectangle(cornerRadius: 8))
        .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(colour.opacity(0.35)))
        .help(Tips.qcVerdict)
    }

    // MARK: Table

    func table(_ r: QcResult) -> some View {
        Grid(alignment: .leading, horizontalSpacing: 18, verticalSpacing: 8) {
            GridRow {
                Text("Parameter"); Text("Reference"); Text("Tolerance (±)"); Text("Sample"); Text("Deviation"); Text("Acceptance")
            }
            .font(.caption.weight(.semibold)).foregroundStyle(.secondary)
            Divider()
            ForEach(r.rows) { row in
                let def = Metric.def(row.metric)
                GridRow {
                    Text(QualityControl.label(row.metric)).help(def.help)
                    Text(def.format(row.reference)).monospacedDigit()
                    toleranceEditor(def)
                    Text(def.format(row.measured)).monospacedDigit()
                    Text(QualityControl.deviationText(row)).monospacedDigit()
                        .foregroundStyle(row.status == .fail ? Color.red : .primary)
                    status(row.status)
                }
            }
        }
    }

    /// Display factor and unit for an absolute tolerance (resistance is entered in kΩ, the others in their own unit).
    func absoluteUnit(_ def: MetricDef) -> (scale: Double, unit: String) { QualityControl.absoluteUnit(def.key) }

    @ViewBuilder func toleranceEditor(_ def: MetricDef) -> some View {
        let all = tolerances
        let current = all.first { $0.metric == def.key }
        HStack(spacing: 6) {
            Toggle("", isOn: Binding(get: { current != nil }, set: { on in
                var t = all.filter { $0.metric != def.key }
                if on {
                    t.append(QualityControl.defaultTolerances.first { $0.metric == def.key }
                             ?? QcTolerance(metric: def.key, kind: .percent, value: 5))
                }
                save(t)
            }))
            .toggleStyle(.checkbox).labelsHidden()
            .help(Tips.qcToleranceOn)
            if let current {
                let (scale, unit) = absoluteUnit(def)
                let factor = current.kind == .absolute ? scale : 1
                NumberField(value: Binding(get: { current.value * factor }, set: { v in
                    save(all.map { $0.metric == def.key ? QcTolerance(metric: def.key, kind: current.kind, value: v / factor) : $0 })
                }), range: 0...1_000_000, step: current.kind == .percent ? 1 : 0.1, unit: "", width: 60)
                .help(Tips.qcTolerance)
                Picker("", selection: Binding(get: { current.kind }, set: { k in
                    save(all.map { $0.metric == def.key ? QcTolerance(metric: def.key, kind: k, value: current.value) : $0 })
                })) {
                    Text("%").tag(QcToleranceKind.percent)
                    Text(unit).tag(QcToleranceKind.absolute)
                }
                .labelsHidden().fixedSize()
                .help(Tips.qcToleranceKind)
            } else {
                Text("not checked").font(.caption).foregroundStyle(.tertiary)
            }
        }
        .controlSize(.small)
    }

    func status(_ s: QcStatus) -> some View {
        Group {
            switch s {
            case .pass: Label("PASS", systemImage: "checkmark.circle.fill").foregroundStyle(Theme.ok)
            case .fail: Label("FAIL", systemImage: "xmark.circle.fill").foregroundStyle(.red)
            case .missing: Label("No data", systemImage: "questionmark.circle").foregroundStyle(.orange)
            case .info: Text("—").foregroundStyle(.tertiary)
            }
        }
        .font(.callout.weight(.medium))
    }
}
