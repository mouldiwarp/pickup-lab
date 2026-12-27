import PickupLabCore
import SwiftUI

// MARK: - Labels
//
// Box labels and certificates. Works like a mail merge: pick a batch (or search), tick the pickups, choose the sheet.

/// The page's choices. The sheet and printer adjustment are saved on this Mac; the rest lasts until the app closes.
@Observable final class LabelsModel {
    var selected = Set<String>()
    /// Serial numbers typed here and not exported yet.
    var serials: [String: String] = [:]
    var batch: String?
    var passedOnly = false
    var search = ""
    var certificates = false
    var construction = false
    var defaultModel = ""
    var first = 1
    var copies = 1
    var outlines = false

    func choose(batch id: String, passedOnly passed: Bool, _ library: Library) {
        (batch, passedOnly, search) = (id, passed, "")
        selected = Set(rows(library).map(\.id))
    }
    func choose(pickup id: String) {
        (batch, passedOnly, search, selected) = (nil, false, "", [id])
    }

    struct Row: Identifiable { var view: PickupView; var verdict: QcVerdict?; var id: String { view.id } }

    /// The user's own pickups. A batch's come in serial order, by their latest measurement.
    func rows(_ library: Library) -> [Row] {
        let q = search.trimmingCharacters(in: .whitespaces)
        let found = q.isEmpty ? nil : Query.compile(q).pred
        let all: [Row]
        if let batch, let b = library.batch(batch) {
            all = b.units.compactMap { u in
                guard let v = u.last?.pickupId.flatMap({ library.view($0) }), !passedOnly || u.verdict == .pass else { return nil }
                return Row(view: v, verdict: u.verdict)
            }
        } else {
            all = library.views.filter { !$0.isSample }.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }.map { Row(view: $0) }
        }
        guard let found else { return all }
        return all.filter { found($0.view) || serial($0.view, library).localizedCaseInsensitiveContains(q) }
    }

    func serial(_ v: PickupView, _ library: Library) -> String { serials[v.id] ?? PickupLabel.suggestedSerial(v, library) }

    /// Every ticked pickup, also those the list isn't showing: the ones shown first, in the list's order.
    func labels(_ library: Library, company: String) -> [PickupLabel] {
        var seen = Set<String>()
        let shown = rows(library).map(\.view)
        let rest = library.views.filter { !$0.isSample }.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        return (shown + rest).filter { selected.contains($0.id) && seen.insert($0.id).inserted }.map { v in
            let s = serial(v, library).trimmingCharacters(in: .whitespaces)
            return PickupLabel(view: v, serial: s.isEmpty ? v.name : s,
                               model: v.pickup.model.isEmpty ? defaultModel.trimmingCharacters(in: .whitespaces) : v.pickup.model,
                               company: company.isEmpty ? v.pickup.maker : company)
        }
    }
}

struct LabelsView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openSettings) private var openSettings
    /// Empty until the user picks a sheet: then the usual one for the paper size in Settings.
    @AppStorage("labels.sheet") private var sheetId = ""
    @AppStorage("labels.offsetX") private var offsetX = 0.0
    @AppStorage("labels.offsetY") private var offsetY = 0.0
    @AppStorage(ResponseScale.storageKey) private var scale: ResponseScale = .standard
    @State private var exporting = false

    private var sheet: LabelSheet { sheetId.isEmpty ? .standard(model.config.paper) : .find(sheetId) }

    var body: some View {
        @Bindable var l = model.labels
        let rows = l.rows(model.library)
        let labels = l.labels(model.library, company: model.config.companyName)
        let layout = LabelLayout(sheet: sheet, first: l.first, copies: l.copies, offsetX: offsetX, offsetY: offsetY, outlines: l.outlines)
        HStack(alignment: .top, spacing: 0) {
            VStack(spacing: 0) {
                Picker("Kind", selection: $l.certificates) {
                    Text("Labels").tag(false)
                    Text("Certificates").tag(true)
                }
                .pickerStyle(.segmented).labelsHidden().help(Tips.labelsKind)
                .padding(12)
                Divider()
                pickups(rows)
                Divider()
                Form { options(layout) }.formStyle(.grouped).frame(height: l.certificates ? 185 : 275)
                Divider()
                exportBar(labels, layout)
            }
            .frame(width: 420)
            Divider()
            preview(labels, layout)
        }
        .navigationTitle("Labels")
        .onChange(of: sheetId) { l.first = min(l.first, sheet.perPage) }
    }

    // MARK: pickups

    @ViewBuilder func pickups(_ rows: [LabelsModel.Row]) -> some View {
        @Bindable var l = model.labels
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Picker("Show", selection: $l.batch) {
                    Text("All pickups").tag(String?.none)
                    if !model.library.batches.isEmpty {
                        Divider()
                        ForEach(model.library.batches) { b in
                            Text("Batch \(b.title), \(Fmt.day(b.batch.startedAt))").tag(String?.some(b.id))
                        }
                    }
                }
                .help(Tips.labelsShow)
                if l.batch != nil { Toggle("Passed only", isOn: $l.passedOnly).toggleStyle(.checkbox).fixedSize().help(Tips.labelsPassedOnly) }
            }
            HStack {
                TextField("Search", text: $l.search, prompt: Text("Search")).textFieldStyle(.roundedBorder).help(Tips.labelsSearch)
                Button("Select shown") { l.selected.formUnion(rows.map(\.id)) }.disabled(rows.isEmpty).help(Tips.labelsSelectShown)
                Button("Clear") { l.selected = [] }.disabled(l.selected.isEmpty).help(Tips.labelsClear)
            }
        }
        .controlSize(.small)
        .padding(12)
        if rows.isEmpty {
            EmptyHint(title: "No pickups here", message: "Sync or measure some pickups first, or change the search.", icon: "qrcode")
        } else {
            List(rows) { r in
                HStack(spacing: 8) {
                    Toggle(isOn: Binding(get: { l.selected.contains(r.id) }, set: { if $0 { l.selected.insert(r.id) } else { l.selected.remove(r.id) } })) {
                        Text(r.view.name).lineLimit(1)
                    }
                    .toggleStyle(.checkbox)
                    if let v = r.verdict { Image(systemName: v.icon).foregroundStyle(v.colour).help(v.label) }
                    Spacer(minLength: 6)
                    TextField("Serial number", text: Binding(get: { l.serial(r.view, model.library) }, set: { l.serials[r.id] = $0 }))
                        .textFieldStyle(.roundedBorder).labelsHidden().frame(width: 150).help(Tips.labelsSerial)
                }
                .controlSize(.small)
            }
            .listStyle(.plain)
            .scrollContentBackground(.hidden)
        }
    }

    // MARK: options

    @ViewBuilder func options(_ layout: LabelLayout) -> some View {
        @Bindable var l = model.labels
        SwiftUI.Section {
            TextField("Model if not set", text: $l.defaultModel, prompt: Text("Type and position")).help(Tips.labelsModel)
            if l.certificates {
                Toggle("Include construction details", isOn: $l.construction).help(Tips.labelsConstruction)
            } else {
                Picker("Sheet", selection: Binding(get: { sheet.id }, set: { sheetId = $0 })) {
                    ForEach(AppConfig.Paper.allCases) { p in
                        SwiftUI.Section(p.label) { ForEach(LabelSheet.all.filter { $0.paper == p }) { Text($0.name).tag($0.id) } }
                    }
                }
                .help(Tips.labelsSheet)
                LabeledContent("Start at label") {
                    Stepper(value: $l.first, in: 1...sheet.perPage) { Text("\(layout.first) of \(sheet.perPage)").monospacedDigit() }
                }
                .help(Tips.labelsFirst)
                Picker("Copies of each", selection: $l.copies) { ForEach(1...LabelLayout.maxCopies, id: \.self) { Text("\($0)").tag($0) } }
                    .help(Tips.labelsCopies)
                LabeledContent("Move right / down") {
                    HStack {
                        NumberField(value: $offsetX, range: -LabelLayout.maxOffset...LabelLayout.maxOffset, step: 0.5, unit: "mm", width: 44)
                        NumberField(value: $offsetY, range: -LabelLayout.maxOffset...LabelLayout.maxOffset, step: 0.5, unit: "mm", width: 44)
                    }
                }
                .help(Tips.labelsOffset)
                Toggle("Outlines, for a test print", isOn: $l.outlines).help(Tips.labelsOutlines)
            }
        }
    }

    // MARK: export

    func exportBar(_ labels: [PickupLabel], _ layout: LabelLayout) -> some View {
        let l = model.labels
        let pages = l.certificates ? labels.count : layout.pageCount(labels.count)
        let repeated = Dictionary(grouping: labels, by: { $0.serial.lowercased() }).values.filter { $0.count > 1 }.map { $0[0].serial }.sorted()
        return VStack(alignment: .leading, spacing: 8) {
            if !repeated.isEmpty {
                Label("More than one pickup has the serial \(repeated.prefix(3).joined(separator: ", "))\(repeated.count > 3 ? "…" : "").", systemImage: "exclamationmark.triangle")
                    .font(.caption).foregroundStyle(.orange)
            }
            if model.config.companyName.isEmpty && model.config.logoPath.isEmpty {
                HStack {
                    Text("No logo or company name set.").font(.caption).foregroundStyle(.secondary)
                    Button("Open Settings") { model.settingsTabRequest = "settingsReports"; openSettings() }.controlSize(.small).help(Tips.reportsOpenSettings)
                }
            }
            HStack {
                Text(labels.isEmpty ? "No pickups ticked" : "\(labels.count) pickup\(labels.count == 1 ? "" : "s"), \(pages) \(l.certificates ? "page" : "sheet")\(pages == 1 ? "" : "s")")
                    .font(.callout).foregroundStyle(.secondary)
                Spacer()
                Button(l.certificates ? "Export certificates" : "Export labels") { Task { await export(labels, layout) } }
                    .buttonStyle(.borderedProminent).disabled(labels.isEmpty || exporting).help(Tips.labelsExport)
            }
            Text("Serial numbers are saved with each pickup when you export.").font(.caption).foregroundStyle(.secondary)
        }
        .padding(12)
    }

    private func pages(_ labels: [PickupLabel], _ layout: LabelLayout) -> ([AnyView], CGSize) {
        model.labels.certificates
            ? (CertificatePage.pages(labels, model.config, logo: model.logo, range: scale.range(model.library), construction: model.labels.construction), model.config.paper.size)
            : (LabelPage.pages(labels, layout, logo: model.logo), layout.sheet.paper.size)
    }

    func export(_ labels: [PickupLabel], _ layout: LabelLayout) async {
        exporting = true
        defer { exporting = false }
        // The serials first, in one go (with a backup): a printed label must match the library.
        let changed = labels.compactMap { l -> Pickup? in
            guard var p = model.library.view(l.id)?.pickup, p.serial != l.serial else { return nil }
            p.serial = l.serial
            return p
        }
        guard await model.saveMany(changed) else { return }
        for l in labels { model.labels.serials[l.id] = nil }
        do {
            let url = try model.newReportFile("\(model.labels.certificates ? "certificates" : "labels")_\(ISO.fileStamp(Date()))")
            let (pages, size) = pages(labels, layout)
            try PdfRenderer.render(pages: pages, size: size, to: url)
            model.toast = "Saved \(url.lastPathComponent)"
            model.showReport(url)
        } catch { model.toast = "PDF export failed: \(error.localizedDescription)" }
    }

    // MARK: preview

    /// Drawing hundreds of certificates would stall the page, so the preview stops after a few.
    static let previewPages = 3

    func preview(_ labels: [PickupLabel], _ layout: LabelLayout) -> some View {
        let shown = model.labels.certificates ? Array(labels.prefix(Self.previewPages)) : labels
        let (all, size) = pages(shown, layout)
        let more = (model.labels.certificates ? labels.count : all.count) - Self.previewPages
        return ScrollView {
            if labels.isEmpty {
                EmptyHint(title: "Tick the pickups to print", message: "Choose a batch under Show and press Select shown for one label per pickup, or tick pickups one by one.", icon: "qrcode")
                    .frame(minHeight: 400)
            } else {
                ReportPreview(pages: Array(all.prefix(Self.previewPages)), size: size)
                if more > 0 { Text("And \(more) more \(model.labels.certificates ? "certificate" : "sheet")\(more == 1 ? "" : "s").").foregroundStyle(.secondary).padding(.bottom, 20) }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color(nsColor: .underPageBackgroundColor))
    }
}
