import PickupLabCore
import SwiftUI

// MARK: - Batches
//
// A batch is one card in the Library. Its page shows the master, and every pickup with its results and retests.

extension QcVerdict {
    /// PASS / FAIL / INCOMPLETE, as on the Quality Control page.
    var label: String { rawValue.uppercased() }
    var icon: String {
        switch self {
        case .pass: "checkmark.seal.fill"
        case .fail: "xmark.octagon.fill"
        case .incomplete: "questionmark.circle.fill"
        }
    }
    var colour: Color {
        switch self {
        case .pass: Theme.ok
        case .fail: .red
        case .incomplete: .orange
        }
    }
}

extension BatchView {
    /// "12 pickups", or "7 of 12 measured" while some haven't been.
    var countText: String {
        measured < units.count ? "\(measured) of \(units.count) measured" : "\(units.count) pickup\(units.count == 1 ? "" : "s")"
    }
}

/// "11 pass  1 fail", leaving out results nobody has.
struct BatchCounts: View {
    var batch: BatchView
    var body: some View {
        HStack(spacing: 12) {
            ForEach([QcVerdict.pass, .fail, .incomplete], id: \.self) { v in
                let n = batch.count(v)
                if n > 0 {
                    Label("\(n) \(v.rawValue)", systemImage: v.icon).foregroundStyle(v.colour)
                }
            }
            if batch.measured == 0 { Text("Nothing measured yet").foregroundStyle(.secondary) }
        }
        .labelStyle(.titleAndIcon)
        .lineLimit(1)
        .help(Tips.batchCounts)
    }
}

/// One segment per pickup, in serial order, coloured by its result.
struct BatchStrip: View {
    var batch: BatchView
    var body: some View {
        HStack(spacing: batch.units.count > 40 ? 1 : 2) {
            ForEach(batch.units) { u in
                Rectangle().fill(u.verdict?.colour ?? Color.secondary.opacity(0.25))
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: 2))
        .help(Tips.batchStrip)
        .accessibilityHidden(true)
    }
}

struct BatchCard: View {
    var batch: BatchView

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(alignment: .firstTextBaseline) {
                Text(batch.title).font(.headline).lineLimit(1)
                Spacer()
                Text("BATCH")
                    .font(.system(size: 9, weight: .bold))
                    .padding(.horizontal, 5).padding(.vertical, 2)
                    .background(Theme.gold.opacity(0.2), in: RoundedRectangle(cornerRadius: 3))
                    .foregroundStyle(Theme.gold)
            }
            Text("\(batch.countText) · master \(batch.batch.referenceName)")
                .font(.caption).foregroundStyle(.secondary).lineLimit(1)
            BatchStrip(batch: batch).frame(height: 14)
            BatchCounts(batch: batch).font(.caption.weight(.medium))
            Text(Fmt.day(batch.batch.startedAt)).font(.caption2).foregroundStyle(.secondary)
        }
        .padding(12)
        .background(.background.secondary, in: RoundedRectangle(cornerRadius: 10))
        .overlay(RoundedRectangle(cornerRadius: 10).stroke(Theme.gold.opacity(0.45)))
        .contentShape(Rectangle())
    }
}

/// "Include batch pickups" on the Explore pages. Hidden when there are no batches.
struct IncludeBatchToggle: View {
    static let storageKey = "includeBatchPickups"
    @Environment(AppModel.self) private var model
    @AppStorage(IncludeBatchToggle.storageKey) private var include = false
    var body: some View {
        if !model.library.batchOfPickup.isEmpty {
            Toggle("Include batch pickups", isOn: $include).toggleStyle(.checkbox).fixedSize().help(Tips.batchInclude)
        }
    }
}

struct BatchDetailView: View {
    @Environment(AppModel.self) private var model
    var batch: BatchView
    @State private var filter: Filter = .all

    enum Filter: Hashable { case all, verdict(QcVerdict), notMeasured }

    var filters: [(Filter, String)] {
        var out: [(Filter, String)] = [(.all, "All \(batch.units.count)")]
        for (v, name) in [(QcVerdict.pass, "Passed"), (.fail, "Failed"), (.incomplete, "Incomplete")] where batch.count(v) > 0 {
            out.append((.verdict(v), "\(name) \(batch.count(v))"))
        }
        if batch.count(nil) > 0 { out.append((.notMeasured, "Not measured \(batch.count(nil))")) }
        return out
    }

    var body: some View {
        // A filter can lose its last pickup while the page is open (a backup import), so fall back to all.
        let current = filters.contains { $0.0 == filter } ? filter : .all
        let units = batch.units.filter { u in
            switch current {
            case .all: true
            case .verdict(let v): u.verdict == v
            case .notMeasured: u.verdict == nil
            }
        }
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                header
                GroupBox { master.padding(6) }
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Text("Pickups").font(.headline)
                        Spacer()
                        Picker("Show", selection: Binding(get: { current }, set: { filter = $0 })) {
                            ForEach(filters, id: \.0) { Text($0.1).tag($0.0) }
                        }
                        .pickerStyle(.segmented).labelsHidden().fixedSize()
                        .help(Tips.batchFilter)
                    }
                    LazyVStack(spacing: 0) {
                        ForEach(units) { u in
                            BatchUnitRow(unit: u)
                            Divider()
                        }
                    }
                }
            }
            .padding(20)
            .frame(maxWidth: 1000, alignment: .leading)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .navigationTitle(batch.title)
    }

    var header: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(alignment: .firstTextBaseline) {
                Text(batch.title).font(.largeTitle.weight(.semibold))
                Spacer()
                Button { model.openBatchReports(batch.id) } label: { Label("Report for each pickup…", systemImage: "doc.on.doc") }
                    .disabled(batch.measured == 0).help(Tips.reportsBatchEach)
            }
            Text("Batch · \(Fmt.date(batch.batch.startedAt)) · \(batch.countText)").foregroundStyle(.secondary)
            BatchCounts(batch: batch).font(.callout.weight(.medium))
            BatchStrip(batch: batch).frame(height: 18).padding(.top, 4)
        }
    }

    var master: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Master").font(.headline)
                Text(batch.batch.referenceName)
                Spacer()
                if let id = batch.referencePickupId, model.library.view(id) != nil {
                    Button("Open master") { model.selectedPickup = id }.controlSize(.small).help(Tips.batchOpenMaster)
                } else {
                    Text("No longer in the library").font(.caption).foregroundStyle(.secondary)
                }
            }
            Grid(alignment: .leading, horizontalSpacing: 24, verticalSpacing: 6) {
                GridRow {
                    Text("Parameter"); Text("Master"); Text("Tolerance"); Text("Batch average"); Text("Out of tolerance")
                }
                .font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                ForEach(rows, id: \.metric) { t in
                    let failed = batch.failures(t.metric)
                    GridRow {
                        Text(QualityControl.label(t.metric)).help(Metric.def(t.metric).help)
                        Text(Fmt.metric(t.metric, batch.batch.referenceMetrics[t.metric]))
                        Text(QualityControl.toleranceText(t)).foregroundStyle(.secondary)
                        Text(Fmt.metric(t.metric, batch.mean(t.metric)))
                        Text(failed == 0 ? "—" : "\(failed)").foregroundStyle(failed == 0 ? Color.secondary : .red)
                    }
                    .font(.callout.monospacedDigit())
                }
            }
            Text("These are the master's values and the tolerances from when the batch started. Later changes to the master don't change the results. The average uses each pickup's latest measurement.")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    /// The batch's tolerances in the Quality Control page's order.
    var rows: [QcTolerance] {
        QualityControl.rowOrder.compactMap { m in batch.batch.plan.tolerances.first { $0.metric == m } }
    }
}

/// One pickup: its latest result, and each measurement when it was retested.
struct BatchUnitRow: View {
    @Environment(AppModel.self) private var model
    var unit: BatchView.Unit

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            if let last = unit.last {
                line(last, name: unit.name, latest: true)
                if unit.attempts.count > 1 {
                    ForEach(Array(unit.attempts.enumerated()), id: \.element.id) { i, a in
                        line(a, name: "Measurement \(i + 1)", latest: false)
                    }
                }
            } else {
                HStack {
                    Text(unit.name).font(.body.weight(.medium)).frame(width: 170, alignment: .leading)
                    Text("Not measured").foregroundStyle(.secondary)
                }
            }
        }
        .padding(.vertical, 7)
    }

    func line(_ a: BatchView.Attempt, name: String, latest: Bool) -> some View {
        let v = a.result.verdict
        let pickup = a.pickupId.flatMap { model.library.view($0) }
        let reasons = Batch.reasons(a.result).joined(separator: " · ")
        return HStack(spacing: 10) {
            Text(name).font(latest ? .body.weight(.medium) : .caption)
                .foregroundStyle(latest ? .primary : .secondary)
                .padding(.leading, latest ? 0 : 14)
                .frame(width: 170, alignment: .leading)
            Label(v.label, systemImage: v.icon).foregroundStyle(v.colour)
                .font(latest ? .callout.weight(.medium) : .caption)
                .frame(width: 125, alignment: .leading)
            Text(latest && unit.attempts.count > 1 && reasons.isEmpty ? "Passed on measurement \(unit.attempts.count)" : reasons)
                .font(latest ? .callout : .caption).foregroundStyle(.secondary).lineLimit(2)
            Spacer(minLength: 8)
            Text(Fmt.date(a.run.measuredAt)).font(.caption).foregroundStyle(.secondary).lineLimit(1).fixedSize()
            Group {
                if pickup != nil { Image(systemName: "chevron.right").foregroundStyle(.secondary) }
                else { Image(systemName: "minus.circle").foregroundStyle(.tertiary).help(Tips.batchPickupGone) }
            }
            .font(.caption).frame(width: 16)
        }
        .contentShape(Rectangle())
        .onTapGesture { if let pickup { model.selectedPickup = pickup.id } }
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(pickup == nil ? [] : .isButton)
        .contextMenu {
            if let pickup {
                Button("Open") { model.selectedPickup = pickup.id }
                Button(model.compareIds.contains(pickup.id) ? "Remove from Compare" : "Add to Compare") { model.toggleCompare(pickup.id) }
                Button(model.reportIds.contains(pickup.id) ? "Remove from Report" : "Add to Report") { model.toggleReport(pickup.id) }
            }
        }
    }
}
