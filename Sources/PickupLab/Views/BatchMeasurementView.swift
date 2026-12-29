import PickupLabCore
import SwiftUI

// MARK: - Batch Measurement
//
// Setting up a batch, measuring it pickup by pickup, and every batch measured before.

struct BatchMeasurementView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        if let id = model.selectedPickup, let v = model.library.view(id) {
            PickupDetailView(view: v)
                .toolbar {
                    ToolbarItem(placement: .navigation) {
                        Button { model.selectedPickup = nil } label: {
                            Label(model.selectedBatch.flatMap { model.library.batch($0)?.title } ?? "Batch Measurement", systemImage: "chevron.left")
                        }
                        .help(Tips.batchBack)
                    }
                }
        } else if let id = model.selectedBatch, let b = model.library.batch(id) {
            BatchDetailView(batch: b).id(b.id)
                .toolbar {
                    ToolbarItem(placement: .navigation) {
                        Button { model.selectedBatch = nil } label: { Label("Batch Measurement", systemImage: "chevron.left") }
                    }
                }
        } else if let b = model.batchRunner.view {
            BatchRunView(batch: b)
        } else {
            BatchSetupView()
        }
    }
}

// MARK: Setup

struct BatchSetupView: View {
    @Environment(AppModel.self) private var model
    @State private var cleaning = false
    @AppStorage("batch.reference") private var referenceId = ""
    @AppStorage("batch.baseName") private var baseName = "STRAT_"
    @AppStorage("batch.count") private var count = 8
    @AppStorage("batch.details") private var templateJson = ""
    @AppStorage("qc.tolerances") private var tolerancesJson = ""
    @AppStorage("qc.reference") private var qcReference = ""
    @AppStorage("qc.unit") private var qcUnit = ""
    @State private var firstNumber = 1
    @State private var details: [String: String] = [:]

    /// The fields Tonefinder's batch page has.
    static let fields = ["pickupType", "position", "magnetType", "wireAWG"]

    private var reference: PickupView? { model.library.view(referenceId) }
    private var tolerances: [QcTolerance] { QualityControl.saved(tolerancesJson) }
    private var plan: BatchPlan {
        BatchPlan(referenceId: referenceId, baseName: baseName.trimmingCharacters(in: .whitespaces), firstNumber: firstNumber, count: count,
                  details: details.mapValues { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.value.isEmpty }, tolerances: tolerances)
    }

    var body: some View {
        let run = model.batchRunner
        let plan = plan
        let names = plan.nameProblem(model.config.inGuitar)
            ?? plan.spaceProblem(deviceFiles: run.deviceFiles, libraryFiles: model.library.captures.map(\.fileName))
        let problem = reference == nil ? "Choose a reference pickup." : reference?.hasBench == false ? "The reference needs a bench measurement, not only one in a guitar."
            : tolerances.isEmpty ? "Give at least one parameter a tolerance." : nil
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                VStack(alignment: .leading, spacing: 4) {
                    Text("Batch Measurement").font(.largeTitle.weight(.semibold))
                    Text("Measure a run of pickups and check each one against a reference.").foregroundStyle(.secondary)
                }
                FirmwareNotice()
                ViewThatFits(in: .horizontal) {
                    HStack(alignment: .top, spacing: 16) { check(plan, names).frame(minWidth: 340); detail.frame(minWidth: 340) }
                    VStack(spacing: 16) { check(plan, names); detail }
                }
                .firmwareLocked(!model.firmware.isCurrent)
                HStack(spacing: 12) {
                    Button("Start batch") { if let reference { Task { await run.start(plan, reference: reference) } } }
                        .buttonStyle(.borderedProminent).controlSize(.large)
                        .disabled(names != nil || problem != nil || !run.deviceReady || run.checkingDevice || !model.firmware.isCurrent).help(Tips.batchStart)
                    if run.checkingDevice { ProgressView().controlSize(.small) }
                    else { Circle().fill(run.deviceReady ? Theme.ok : .orange).frame(width: 8, height: 8) }
                    Text(run.deviceText).foregroundStyle(.secondary).lineLimit(2)
                    Spacer()
                    Button("Check Tonefinder") { Task { await run.checkDevice() } }.disabled(run.checkingDevice).help(Tips.batchCheckDevice)
                }
                if let problem, model.firmware.isCurrent { Text(problem).font(.callout).foregroundStyle(.orange) }
                if !model.library.batches.isEmpty { previous }
            }
            .padding(20).frame(maxWidth: 1000).frame(maxWidth: .infinity)
        }
        .navigationTitle("Batch Measurement")
        .task {
            details = (try? JSONDecoder().decode([String: String].self, from: Data(templateJson.utf8))) ?? [:]
            firstNumber = nextNumber
            await run.checkDevice()
        }
        .onChange(of: baseName) { firstNumber = nextNumber }
    }

    /// Carries on from the highest number already used with this name.
    private var nextNumber: Int {
        let base = baseName.lowercased()
        let used = model.library.captures.compactMap { c -> Int? in
            let n = c.fileName.lowercased()
            return n.hasPrefix(base) ? Int(n.dropFirst(base.count).prefix(3)) : nil
        }
        return min((used.max() ?? 0) + 1, 999)
    }

    func check(_ plan: BatchPlan, _ problem: String?) -> some View {
        Panel(title: "What to check against") {
            PickupPicker(title: "Reference pickup", selection: Binding(get: { referenceId.isEmpty ? nil : referenceId }, set: { referenceId = $0 ?? "" }))
                .help(Tips.batchReference)
            HStack(alignment: .top) {
                Text(toleranceText).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                Spacer()
                Button("Edit tolerances") {
                    if !referenceId.isEmpty { qcReference = referenceId; if qcUnit.isEmpty { qcUnit = referenceId } }
                    model.goTo(.qualityControl)
                }
                .controlSize(.small).help(Tips.batchEditTolerances)
            }
            Divider()
            Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 6) {
                GridRow { Text("Name starts with"); Text("First number"); Text("Pickups") }.font(.caption).foregroundStyle(.secondary)
                GridRow {
                    TextField("Name", text: $baseName).help(Tips.batchBaseName)
                    TextField("First", value: $firstNumber, format: .number.grouping(.never)).frame(width: 70).help(Tips.batchFirstNumber)
                    TextField("Pickups", value: $count, format: .number.grouping(.never)).frame(width: 60).help(Tips.batchPickups)
                }
                .textFieldStyle(.roundedBorder).labelsHidden()
            }
            if let problem { Text(problem).font(.callout).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true) }
            else {
                Text(plan.count == 1 ? plan.names[0] : "\(plan.names[0]) to \(plan.names[plan.count - 1])").font(.headline.monospaced())
                Text(model.batchRunner.deviceFiles == nil ? "They will be checked against the Tonefinder's files when it answers." : "None of these names is in use.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    private var toleranceText: String {
        var out: [(String, [String])] = []
        for t in QualityControl.rowOrder.compactMap({ m in tolerances.first { $0.metric == m } }) {
            let k = QualityControl.toleranceText(t)
            if let i = out.firstIndex(where: { $0.0 == k }) { out[i].1.append(QualityControl.label(t.metric)) } else { out.append((k, [QualityControl.label(t.metric)])) }
        }
        return out.isEmpty ? "No parameter has a tolerance yet." : out.map { "\($0.0): \($0.1.joined(separator: ", "))" }.joined(separator: "\n")
    }

    var detail: some View {
        Panel(title: "Details for every pickup") {
            Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 8) {
                ForEach(Self.fields, id: \.self) { f in
                    if let list = model.library.options.lists.first(where: { $0.id == f }) {
                        GridRow {
                            Text(list.label)
                            Picker(list.label, selection: field(f)) {
                                Text("Not set").tag("")
                                ForEach(list.items.filter { !$0.isArchived || $0.value == details[f] }) { Text($0.label).tag($0.value) }
                                // From the reference, but not one of the list's choices.
                                if let v = details[f], !v.isEmpty, !list.items.contains(where: { $0.value == v }) { Text(v).tag(v) }
                            }
                            .labelsHidden()
                        }
                    }
                }
                GridRow { Text("Turns"); TextField("Turns", text: field("turns")).textFieldStyle(.roundedBorder).labelsHidden() }
            }
            .help(Tips.batchDetails)
            HStack {
                Button("Copy from reference") {
                    guard let reference else { return }
                    for f in Self.fields + ["turns"] { details[f] = reference.field(f) }
                }
                .disabled(reference == nil).help(Tips.batchCopyReference)
                Button("Save as template") {
                    templateJson = (try? String(decoding: JSONEncoder().encode(plan.details), as: UTF8.self)) ?? ""
                    model.toast = "Saved. New batches will start with these details."
                }
                .help(Tips.batchSaveTemplate)
            }
            .controlSize(.small)
        }
    }
    private func field(_ f: String) -> Binding<String> { Binding(get: { details[f] ?? "" }, set: { details[f] = $0 }) }

    var previous: some View {
        Panel(title: "Previous batches") {
            HStack {
                Text("Every batch is kept in your data folder with its measurements.").font(.callout).foregroundStyle(.secondary)
                Spacer()
                Button { cleaning = true } label: { Label("Clean up…", systemImage: "trash") }.controlSize(.small).help(Tips.batchCleanup)
            }
            .sheet(isPresented: $cleaning) { BatchCleanupSheet(batches: model.library.batches) }
            LazyVStack(spacing: 0) {
                ForEach(model.library.batches) { b in
                    HStack(spacing: 14) {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(b.title).font(.body.weight(.medium)).lineLimit(1)
                            Text(Fmt.date(b.batch.startedAt)).font(.caption).foregroundStyle(.secondary)
                        }
                        .frame(width: 170, alignment: .leading)
                        BatchStrip(batch: b).frame(minWidth: 60, maxWidth: 160).frame(height: 12)
                        BatchCounts(batch: b).font(.callout)
                        Spacer(minLength: 0)
                        Text("against \(b.batch.referenceName)").font(.caption).foregroundStyle(.secondary).lineLimit(1)
                        Button("Open") { model.selectedBatch = b.id }.help(Tips.batchOpen)
                        Button("PDF report") { model.openBatchReport(b) }.disabled(b.measured == 0).help(Tips.batchOpenPdf)
                    }
                    .controlSize(.small)
                    .padding(.vertical, 9)
                    .contentShape(Rectangle())
                    .onTapGesture { model.selectedBatch = b.id }
                    Divider()
                }
            }
        }
    }
}

// MARK: Measuring

struct BatchRunView: View {
    @Environment(AppModel.self) private var model
    var batch: BatchView
    @State private var ending = false

    var body: some View {
        let run = model.batchRunner
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                HStack(alignment: .firstTextBaseline) {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(batch.title).font(.largeTitle.weight(.semibold))
                        Text("Reference \(batch.batch.referenceName)").foregroundStyle(.secondary)
                    }
                    Spacer()
                    BatchCounts(batch: batch).font(.title3.weight(.medium))
                    Text("\(batch.count(nil)) to go").foregroundStyle(.secondary)
                    Button("End batch") { if run.phase == .problem { ending = true } else { run.finish() } }.disabled(run.working).help(Tips.batchEnd)
                }
                if model.firmware.isOutdated { FirmwareNotice() }
                units
                ViewThatFits(in: .horizontal) {
                    HStack(alignment: .top, spacing: 16) { stage.frame(width: 330); values.frame(minWidth: 540) }
                    VStack(spacing: 16) { stage; values }
                }
            }
            .padding(20).frame(maxWidth: 1100).frame(maxWidth: .infinity)
        }
        .navigationTitle("Batch Measurement")
        .confirmationDialog("End the batch without this result?", isPresented: $ending, titleVisibility: .visible) {
            Button("End batch") { run.finish() }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("The result of \(run.job?.pending?.name ?? "this pickup") hasn't arrived. If the Tonefinder saves it, Sync now brings it to your library, but it won't count in this batch.")
        }
    }

    var units: some View {
        let run = model.batchRunner
        return FlowLayout(spacing: 6) {
            ForEach(Array(batch.units.enumerated()), id: \.offset) { i, u in
                let current = i == run.job?.current
                Button { run.shown = current && run.phase == .result ? nil : i } label: {
                    Text("\(batch.batch.plan.firstNumber + i)").font(.callout.monospacedDigit().weight(.medium)).frame(minWidth: 26)
                        .padding(.horizontal, 5).padding(.vertical, 5)
                        .foregroundStyle(u.verdict == nil ? Color.secondary : .black)
                        .background(u.verdict?.colour ?? Color.secondary.opacity(0.15), in: RoundedRectangle(cornerRadius: 5))
                        .overlay(RoundedRectangle(cornerRadius: 5).stroke(run.shown == i ? Color.primary : current ? Theme.gold : .clear, lineWidth: 2))
                }
                .buttonStyle(.plain).disabled(u.last == nil).focusable(false)
                .accessibilityLabel("\(u.name), \(u.verdict?.label ?? "not measured")")
            }
        }
        .help(Tips.batchUnit)
    }

    private var result: BatchView.Attempt? { model.batchRunner.job.flatMap { batch.units[$0.current].last } }

    var stage: some View {
        let run = model.batchRunner
        let job = run.job
        return Panel(title: "") {
            VStack(alignment: .leading, spacing: 4) {
                Text("Pickup \((job?.current ?? 0) + 1) of \(batch.units.count)").foregroundStyle(.secondary)
                Text(job?.pending?.name ?? (run.phase == .result ? result?.run.name : job?.nextName) ?? job?.unit.name ?? "").font(.title.weight(.semibold).monospaced())
                    .lineLimit(1).minimumScaleFactor(0.6)
            }
            switch run.phase {
            case .ready:
                Text("Place the pickup and the exciter").font(.headline)
                Text("Keep both still until the result appears.").foregroundStyle(.secondary)
            case .checking:
                HStack { ProgressView().controlSize(.small); Text("Asking the Tonefinder…") }
            case .measuring:
                HStack { ProgressView().controlSize(.small); Text("Measuring…").font(.headline); Spacer(); if let t = run.startedAt { ElapsedTime(since: t).font(.title2) } }
                Text("Don't move the pickup.")
                Text("The Tonefinder turns its Wi-Fi off while it measures, so progress can't be shown here. To stop, use its touchscreen.")
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                Button("Stop waiting") { run.stopWaiting() }.controlSize(.small).help(Tips.batchStopWaiting)
            case .problem:
                Label("No result from the Tonefinder yet", systemImage: "questionmark.circle").font(.headline).foregroundStyle(.orange)
                Text("It may still be measuring. Look at its screen, then check again. Nothing will be measured twice.")
                    .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            case .result:
                if let r = result?.result { verdict(r) }
            }
            if !run.notice.isEmpty { Text(run.notice).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true) }
            if !run.working {
                Button { run.primary() } label: { Text(primaryText).frame(maxWidth: .infinity) }
                    .buttonStyle(.borderedProminent).controlSize(.large).keyboardShortcut(.space, modifiers: []).disabled(run.needsUpdate).help(Tips.batchMeasure)
                if run.phase == .result { Button { run.measureAgain() } label: { Text("Measure again").frame(maxWidth: .infinity) }.disabled(model.firmware.isOutdated).help(Tips.batchMeasureAgain) }
                Text(run.phase == .result ? (result?.result.verdict == .pass ? "Remove this pickup first. The space bar continues." : "Set this pickup aside if you keep it. The space bar continues.")
                     : "Or press the space bar.").font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    private var primaryText: String {
        switch model.batchRunner.phase {
        case .problem: return "Check again"
        case .result:
            if batch.count(nil) == 0 { return "See batch summary" }
            return switch result?.result.verdict { case .fail: "Keep as FAIL and continue"; case .incomplete: "Keep and continue"; default: "Next pickup" }
        default: return "Measure"
        }
    }

    @ViewBuilder func verdict(_ r: QcResult) -> some View {
        Label(r.verdict.label, systemImage: r.verdict.icon).font(.title.weight(.bold)).foregroundStyle(r.verdict.colour)
        switch r.verdict {
        case .pass: Text(r.checked == 1 ? "The checked parameter is within tolerance." : "All \(r.checked) parameters are within tolerance.")
        case .fail: Text("Outside tolerance:")
        case .incomplete: Text("Some values are missing, so it can't be passed:")
        }
        if r.verdict != .pass { Text(Batch.reasons(r).joined(separator: "\n")).font(.callout.weight(.medium)).fixedSize(horizontal: false, vertical: true) }
    }

    var values: some View {
        let run = model.batchRunner
        let shown = run.shown.flatMap { batch.units.indices.contains($0) ? batch.units[$0].last : nil }
        let attempt = shown ?? (run.phase == .result ? result : nil)
        // Before the first result, the reference and tolerances with nothing beside them.
        let rows = attempt?.result.rows ?? batch.batch.check(BatchRun(name: "", captureId: "", pickupId: "", measuredAt: nil, metrics: Metrics())).rows
        return Panel(title: "") {
            HStack {
                Text(shown.map { "\($0.run.name) (earlier result)" } ?? (attempt == nil ? "Measurements will appear here" : "Measurements")).font(.headline)
                Spacer()
                if shown != nil { Button("Back to current") { run.shown = nil }.controlSize(.small).focusable(false) }
            }
            Grid(alignment: .leading, horizontalSpacing: 14, verticalSpacing: 9) {
                GridRow { Text("Parameter"); Text("Reference"); Text("Sample"); Text("Deviation"); Text("Within tolerance"); Text("Tolerance") }
                    .font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                ForEach(rows) { r in
                    GridRow {
                        Text(QualityControl.label(r.metric)).help(Metric.def(r.metric).help)
                        Text(Fmt.metric(r.metric, r.reference))
                        Text(attempt == nil ? "—" : Fmt.metric(r.metric, r.measured))
                        Text(attempt == nil ? "—" : Batch.deviationText(r)).foregroundStyle(r.status == .fail ? Color.red : .primary)
                        ToleranceBar(row: r, empty: attempt == nil).frame(width: 90, height: 12)
                        Text(r.tolerance.map(QualityControl.toleranceText) ?? "").foregroundStyle(.secondary)
                    }
                    .font(.callout.monospacedDigit()).lineLimit(1)
                }
            }
        }
    }
}

/// Where a value sits within its tolerance: middle = the reference, ends = the limits.
struct ToleranceBar: View {
    var row: QcRow
    var empty: Bool
    var body: some View {
        GeometryReader { g in
            let mid = g.size.width / 2
            Capsule().fill(.secondary.opacity(0.25)).frame(height: 4).position(x: mid, y: g.size.height / 2)
            Rectangle().fill(.secondary.opacity(0.6)).frame(width: 1).position(x: mid, y: g.size.height / 2)
            if !empty, let p = row.position {
                Circle().fill(row.status == .fail ? Color.red : Theme.ok).frame(width: 9, height: 9)
                    .position(x: mid + min(max(p, -1), 1) * (mid - 5), y: g.size.height / 2)
            }
        }
        .help(Tips.batchPosition).accessibilityHidden(true)
    }
}
