import AppKit
import PickupLabCore
import SwiftUI

/// Reports: pick up to ten pickups, fill in the customer details, export a branded PDF.
struct ReportsView: View {
    @Environment(AppModel.self) private var model
    @State private var spec = ReportSpec(pickupIds: [])
    @State private var exporting = false
    /// One report for each pickup in a batch: which pickups, whether to add the batch's result, and the one previewed.
    @State private var passedOnly = false
    @State private var batchQc = true
    @State private var previewed = 0
    @State private var progress: (done: Int, total: Int)?
    @State private var exportTask: Task<Void, Never>?
    @State private var history: [ReportSpec] = []
    /// The pickup page's dB range choice, so printed pickup pages look like the app.
    @AppStorage(ResponseScale.storageKey) private var scale: ResponseScale = .standard
    /// Quality Control page settings, shared with the Quality Control section.
    @AppStorage("qc.reference") private var qcReferenceSaved = ""
    @AppStorage("qc.tolerances") private var qcTolerancesJson = ""
    @Environment(\.openSettings) private var openSettings

    var body: some View {
        let batch = model.reportBatch.flatMap { model.library.batch($0) }
        let reports = batch?.reports(model.library, passedOnly: passedOnly) ?? []
        let views = batch == nil ? model.reportIds.compactMap { model.library.view($0) } : []
        HStack(alignment: .top, spacing: 0) {
            Form {
                if let batch {
                    batchSection(batch, count: reports.count)
                } else {
                SwiftUI.Section("Pickups (up to \(AppModel.maxReport))") {
                    // Above the chosen pickups, so the open list doesn't move as they're added.
                    PickupMultiPicker(title: "Add", selected: model.reportIds, limit: AppModel.maxReport,
                                      reportBatch: { model.reportBatch = $0 }) { model.toggleReport($0) }
                        .help(Tips.reportsAdd)
                    ForEach(Array(views.enumerated()), id: \.element.id) { i, v in
                        HStack {
                            Circle().fill(Theme.print[i]).frame(width: 9)
                            Text(v.name)
                            if v.hasInGuitar { InGuitarBadge(compact: true) }
                            Spacer()
                            Button { model.toggleReport(v.id) } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                                .help(Tips.reportsRemove)
                        }
                    }
                }
                }
                SwiftUI.Section("Details") {
                    TextField("Title", text: $spec.title).help(Tips.reportsTitle)
                    TextField("Customer", text: $spec.customer).help(Tips.reportsCustomer)
                    TextField("Build", text: $spec.build).help(Tips.reportsBuild)
                    TextField("Guitar", text: $spec.guitar).help(Tips.reportsGuitar)
                    // One serial number can't be right for a whole batch; each report has its pickup's name.
                    if batch == nil { TextField("Serial", text: $spec.serial).help(Tips.reportsSerial) }
                    LabeledContent("Voicing notes") {
                        TextEditor(text: $spec.voicing).frame(minHeight: 70)
                    }
                    .help(Tips.reportsVoicing)
                }
                SwiftUI.Section("Include") {
                    Toggle("Cover page", isOn: $spec.sections.cover).help(Tips.reportsCover)
                    Toggle("Page per pickup", isOn: $spec.sections.perPickup).help(Tips.reportsPerPickup)
                    Toggle("Tone DNA on pickup pages", isOn: $spec.sections.toneDna).disabled(!spec.sections.perPickup)
                        .padding(.leading, 18).help(Tips.reportsToneDna)
                    if batch == nil {
                    Toggle("Comparison", isOn: $spec.sections.comparison).disabled(views.count < 2).help(Tips.reportsComparison)
                    Picker("Curves", selection: $spec.sections.comparisonUnloaded) {
                        Text("Loaded").tag(false)
                        Text("Unloaded").tag(true)
                    }
                    .pickerStyle(.segmented)
                    .disabled(views.count < 2 || !spec.sections.comparison)
                    .padding(.leading, 18)
                    .help(Tips.reportsComparisonCurves)
                    }
                    Toggle("In a typical guitar (modelled)", isOn: $spec.sections.loadModel).help(Tips.reportsLoadModel)
                    Toggle("Glossary", isOn: $spec.sections.glossary).help(Tips.reportsGlossary)
                    if let batch {
                        Toggle("Quality Control", isOn: $batchQc).help(Tips.reportsBatchQc)
                        if batchQc {
                            Text("Each pickup's result in the batch, against the master \(batch.batch.referenceName).")
                                .font(.caption).foregroundStyle(.secondary).padding(.leading, 18)
                        }
                    } else {
                    Toggle("Quality Control", isOn: $spec.sections.qualityControl).help(Tips.reportsQualityControl)
                    if spec.sections.qualityControl {
                        PickupPicker(title: "Reference", selection: qcReferenceBinding)
                            .padding(.leading, 18).help(Tips.reportsQcReference)
                        Text(qcNote(views))
                            .font(.caption).foregroundStyle(.secondary).padding(.leading, 18)
                    }
                    }
                }
                if model.logo == nil {
                    SwiftUI.Section {
                        HStack(alignment: .firstTextBaseline) {
                            Image(systemName: "photo").foregroundStyle(.secondary)
                            Text("No logo set. Add your company logo in Settings → Reports to show it on the cover.")
                                .font(.callout).foregroundStyle(.secondary)
                            Spacer()
                            Button("Open Settings") {
                                model.settingsTabRequest = "settingsReports"
                                openSettings()
                            }
                            .controlSize(.small).help(Tips.reportsOpenSettings)
                        }
                    }
                }
                SwiftUI.Section {
                    if let batch {
                        batchExportButton(batch, reports)
                    } else {
                        Button {
                            Task { await export(views) }
                        } label: {
                            HStack { if exporting { ProgressView().controlSize(.small) }; Text("Export PDF") }
                        }
                        .buttonStyle(.borderedProminent)
                        .disabled(views.isEmpty || exporting)
                        .help(Tips.reportsExportPdf)
                    }
                    Button("Show reports folder") { model.reveal(model.paths.reports) }
                        .help(Tips.reportsShowFolder)
                }
                if !history.isEmpty {
                    SwiftUI.Section("Previous reports") {
                        ForEach(history.prefix(8)) { h in
                            HStack {
                                VStack(alignment: .leading) {
                                    Text(h.title + (h.customer.isEmpty ? "" : " · \(h.customer)"))
                                    Text(Fmt.date(h.createdAt) + (h.batchId == nil ? "" : " · \(h.pickupIds.count) report\(h.pickupIds.count == 1 ? "" : "s") from a batch"))
                                        .font(.caption).foregroundStyle(.secondary)
                                }
                                Spacer()
                                Button("Load") { load(h) }.disabled(h.batchId.map { model.library.batch($0) == nil } ?? false)
                                    .controlSize(.small)
                                    .help(Tips.reportsLoad)
                                if let pdf = h.pdf {
                                    Button("Open") { NSWorkspace.shared.open(model.paths.reports.appending(path: pdf)) }.controlSize(.small)
                                        .help(Tips.reportsOpen)
                                }
                            }
                        }
                    }
                }
            }
            .formStyle(.grouped)
            .frame(width: 360)
            // Changing these while a batch is exporting would mix two versions in one folder.
            .disabled(progress != nil)
            .overlay(alignment: .bottom) { if let progress { exportProgress(progress) } }
            Divider()
            ScrollView {
                if let batch {
                    batchPreview(batch, reports)
                } else if views.isEmpty {
                    EmptyHint(title: "No pickups chosen", message: "Add up to \(AppModel.maxReport) pickups to build a report.", icon: "doc.richtext")
                        .frame(minHeight: 400)
                } else {
                    ReportPreview(pages: document(spec, views).pages,
                                  size: model.config.paper.size)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(Color(nsColor: .underPageBackgroundColor))
        }
        .navigationTitle("Reports")
        .task { history = await model.store.loadReportSpecs() }
    }

    // MARK: one report for each pickup in a batch

    func batchSection(_ batch: BatchView, count: Int) -> some View {
        SwiftUI.Section("One report for each pickup") {
            HStack {
                Text(batch.title)
                Text("BATCH").font(.system(size: 8, weight: .bold)).foregroundStyle(Theme.gold)
                    .padding(.horizontal, 4).padding(.vertical, 1)
                    .background(Theme.gold.opacity(0.2), in: RoundedRectangle(cornerRadius: 3))
                Spacer()
                Button { model.reportBatch = nil } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                    .help(Tips.reportsBatchRemove)
            }
            Picker("Pickups", selection: $passedOnly) {
                Text("All measured").tag(false)
                Text("Passed only").tag(true)
            }
            .pickerStyle(.segmented).help(Tips.reportsBatchWhich)
            let left = (passedOnly ? batch.count(.pass) : batch.measured) - count
            Text("\(count) PDF\(count == 1 ? "" : "s"), one for each pickup, from its latest measurement."
                 + (left > 0 ? " \(left) left out: deleted from the library." : ""))
                .font(.caption).foregroundStyle(.secondary)
        }
    }

    func batchExportButton(_ batch: BatchView, _ reports: [BatchReport]) -> some View {
        Button {
            exportTask = Task { await export(batch, reports) }
        } label: {
            Text("Export \(reports.count) PDF\(reports.count == 1 ? "" : "s")")
        }
        .buttonStyle(.borderedProminent)
        .disabled(reports.isEmpty || progress != nil)
        .help(Tips.reportsBatchExport)
    }

    func exportProgress(_ p: (done: Int, total: Int)) -> some View {
        HStack(spacing: 10) {
            ProgressView(value: Double(p.done), total: Double(max(p.total, 1)))
            Text("\(p.done) of \(p.total)").font(.caption.monospacedDigit()).fixedSize()
            Button("Stop") { exportTask?.cancel() }.controlSize(.small).help(Tips.reportsBatchStop)
        }
        .padding(10)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 8))
        .padding(12)
    }

    @ViewBuilder func batchPreview(_ batch: BatchView, _ reports: [BatchReport]) -> some View {
        if reports.isEmpty {
            EmptyHint(title: "No reports to make", message: passedOnly ? "No pickup in this batch has passed." : "No pickup in this batch has been measured.",
                      icon: "doc.richtext").frame(minHeight: 400)
        } else {
            let i = min(previewed, reports.count - 1)
            HStack(spacing: 10) {
                Button { previewed = i - 1 } label: { Image(systemName: "chevron.left") }.disabled(i == 0).help(Tips.reportsBatchPrevious)
                Text("\(reports[i].view.name) · \(i + 1) of \(reports.count)").font(.callout.monospacedDigit())
                Button { previewed = i + 1 } label: { Image(systemName: "chevron.right") }.disabled(i == reports.count - 1).help(Tips.reportsBatchNext)
                Label(reports[i].result.verdict.label, systemImage: reports[i].result.verdict.icon)
                    .font(.caption.weight(.medium)).foregroundStyle(reports[i].result.verdict.colour)
            }
            .padding(.top, 14)
            ReportPreview(pages: document(spec, reports[i], batch, master: masterCurve(batch)).pages, size: model.config.paper.size)
        }
    }

    /// The master's loaded curve: from the library, else the copy kept with the batch.
    func masterCurve(_ batch: BatchView) -> [Curves.Point]? {
        if let c = batch.batch.referenceCaptureId.flatMap({ model.library.capture($0) }) { return Curves.points(c.data, .loaded) }
        let copy = model.paths.batches.appending(path: "\(batch.id)/reference.txt")
        guard let text = try? Data(contentsOf: copy), let p = try? TonefinderParser.parse(String(decoding: text, as: UTF8.self)) else { return nil }
        return Curves.points(p.data, .loaded)
    }

    /// One pickup's report. Its Quality Control page has the batch's own master values and tolerances, not today's.
    func document(_ s: ReportSpec, _ r: BatchReport, _ batch: BatchView, master: [Curves.Point]?) -> ReportDocument {
        var s = s
        s.serial = ""
        s.sections.comparison = false
        s.sections.qualityControl = batchQc
        s.qcTolerances = batch.batch.plan.tolerances
        let sheet = ReportDocument.QcSheet(referenceName: batch.batch.referenceName, referenceNote: "master, batch of \(Fmt.day(batch.batch.startedAt))",
                                           referenceCurve: master, unit: r.view, capture: r.capture, result: r.result,
                                           tolerancesNote: "Tolerances were set by \(model.config.companyName.isEmpty ? "the maker" : model.config.companyName)")
        return ReportDocument(spec: s, views: [r.view], config: model.config, logo: model.logo,
                              responseRange: scale.range(model.library), batchSheet: sheet)
    }

    /// Writes one PDF per pickup into a new folder, and one record for them all.
    func export(_ batch: BatchView, _ reports: [BatchReport]) async {
        progress = (0, reports.count)
        defer { progress = nil; exportTask = nil }
        var s = spec
        s.createdAt = ISO.now()
        s.serial = ""
        let fm = FileManager.default
        let stamp = ISO.date(s.createdAt).map { ISO.fileStamp($0) } ?? String(s.createdAt.prefix(10))
        let base = "\(stamp)_\(BatchView.safeFileName(batch.title))"
        var name = base
        var n = 2
        while fm.fileExists(atPath: model.paths.reports.appending(path: name).path) { name = "\(base)-\(n)"; n += 1 }
        let folder = model.paths.reports.appending(path: name)
        let master = masterCurve(batch)
        var made: [String] = []
        do {
            try fm.createDirectory(at: folder, withIntermediateDirectories: true)
            for r in reports {
                // Lets the progress bar and the Stop button work between reports.
                try? await Task.sleep(for: .milliseconds(10))
                if Task.isCancelled { break }
                try PdfRenderer.render(pages: document(s, r, batch, master: master).pages, size: model.config.paper.size,
                                       to: folder.appending(path: r.fileName + ".pdf"))
                made.append(r.view.id)
                progress = (made.count, reports.count)
            }
        } catch {
            model.toast = "PDF export failed after \(made.count) of \(reports.count): \(error.localizedDescription)"
        }
        guard !made.isEmpty else {
            try? fm.removeItem(at: folder)
            return
        }
        s.pickupIds = made
        s.batchId = batch.id
        s.batchPassedOnly = passedOnly
        s.sections.qualityControl = batchQc
        s.qcReferenceId = nil
        s.qcTolerances = nil
        s.pdf = name
        do { try await model.store.saveReportSpec(s) } catch { model.toast = "The reports were saved, but not their record: \(error.localizedDescription)" }
        history = await model.store.loadReportSpecs()
        spec.id = ReportSpec(pickupIds: []).id
        if made.count == reports.count { model.toast = "Saved \(made.count) report\(made.count == 1 ? "" : "s") in \(name)" }
        else if Task.isCancelled { model.toast = "Stopped after \(made.count) of \(reports.count) reports" }
        model.reveal(folder)
    }

    /// Copies an earlier report's details into a new one.
    func load(_ h: ReportSpec) {
        spec = h
        spec.id = ReportSpec(pickupIds: []).id
        spec.createdAt = ISO.now()
        spec.pdf = nil
        spec.batchId = nil
        spec.batchPassedOnly = nil
        model.reportBatch = h.batchId
        if h.batchId != nil {
            passedOnly = h.batchPassedOnly ?? false
            batchQc = h.sections.qualityControl
            spec.sections.qualityControl = false
        } else {
            model.reportIds = h.pickupIds.filter { model.library.view($0) != nil }
        }
    }

    /// The Quality Control reference: this report's choice, else the Quality Control page's.
    var qcReferenceBinding: Binding<String?> {
        Binding(get: { spec.qcReferenceId ?? (qcReferenceSaved.isEmpty ? nil : qcReferenceSaved) },
                set: { spec.qcReferenceId = $0 })
    }

    func qcNote(_ views: [PickupView]) -> String {
        guard let ref = qcReferenceBinding.wrappedValue.flatMap({ model.library.view($0) }) else {
            return "Choose the reference pickup the others are checked against."
        }
        let n = views.filter { $0.id != ref.id }.count
        if n == 0 { return "Add a pickup other than the reference to check it." }
        return "\(n) pickup\(n == 1 ? "" : "s") checked against \(ref.name), with the tolerances from the Quality Control page."
    }

    /// The spec with the Quality Control reference and the current tolerances filled in (recorded with the export).
    func prepared(_ s: ReportSpec) -> ReportSpec {
        var s = s
        if s.sections.qualityControl {
            s.qcReferenceId = qcReferenceBinding.wrappedValue
            s.qcTolerances = QualityControl.saved(qcTolerancesJson)
        } else {
            s.qcReferenceId = nil
            s.qcTolerances = nil
        }
        return s
    }

    func document(_ s: ReportSpec, _ views: [PickupView]) -> ReportDocument {
        let s = prepared(s)
        return ReportDocument(spec: s, views: views, config: model.config, logo: model.logo, responseRange: scale.range(model.library),
                              qcReference: s.qcReferenceId.flatMap { model.library.view($0) })
    }

    func export(_ views: [PickupView]) async {
        exporting = true
        defer { exporting = false }
        var s = spec
        s.pickupIds = views.map(\.id)
        s.createdAt = ISO.now()
        s = prepared(s)
        let doc = document(s, views)
        // Never overwrite an earlier report: add -2, -3… if the name is taken.
        var name = s.fileSlug + ".pdf"
        var n = 2
        while FileManager.default.fileExists(atPath: model.paths.reports.appending(path: name).path) {
            name = s.fileSlug + "-\(n).pdf"; n += 1
        }
        let url = model.paths.reports.appending(path: name)
        do {
            try FileManager.default.createDirectory(at: model.paths.reports, withIntermediateDirectories: true)
            try PdfRenderer.render(pages: doc.pages, size: model.config.paper.size, to: url)
            s.pdf = name
            try await model.store.saveReportSpec(s)
            history = await model.store.loadReportSpecs()
            spec.id = ReportSpec(pickupIds: []).id
            model.toast = "Saved \(name)"
            if model.config.openPdfAfterExport { NSWorkspace.shared.open(url) } else { model.reveal(url) }
        } catch {
            model.toast = "PDF export failed: \(error.localizedDescription)"
        }
    }
}

/// Scaled on-screen preview of the report pages.
struct ReportPreview: View {
    var pages: [AnyView]
    var size: CGSize
    var scale: CGFloat = 0.8

    var body: some View {
        VStack(spacing: 18) {
            ForEach(pages.indices, id: \.self) { i in
                PreviewPage(page: pages[i], size: size, scale: scale)
            }
        }
        .padding(20)
        .frame(maxWidth: .infinity)
    }
}

struct PreviewPage: View {
    var page: AnyView
    var size: CGSize
    var scale: CGFloat

    var body: some View {
        page
            .frame(width: size.width, height: size.height)
            .scaleEffect(scale)
            .frame(width: size.width * scale, height: size.height * scale)
            .compositingGroup() // or every word on the page gets a shadow of its own
            .shadow(radius: 4)
    }
}

enum PdfRenderer {
    @MainActor static func render(pages: [AnyView], size: CGSize, to url: URL) throws {
        var box = CGRect(origin: .zero, size: size)
        guard let ctx = CGContext(url as CFURL, mediaBox: &box, [kCGPDFContextCreator: "Pickup Lab"] as CFDictionary) else {
            throw CocoaError(.fileWriteUnknown)
        }
        for page in pages {
            let r = ImageRenderer(content: page.frame(width: size.width, height: size.height).environment(\.colorScheme, .light))
            r.proposedSize = ProposedViewSize(size)
            ctx.beginPDFPage(nil)
            r.render { _, draw in draw(ctx) }
            ctx.endPDFPage()
        }
        ctx.closePDF()
    }
}
