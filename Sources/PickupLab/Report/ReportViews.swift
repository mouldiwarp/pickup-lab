import AppKit
import PickupLabCore
import SwiftUI

/// Reports: pick up to ten pickups, fill in the customer details, export a branded PDF.
struct ReportsView: View {
    @Environment(AppModel.self) private var model
    @State private var spec = ReportSpec(pickupIds: [])
    @State private var adding: String?
    @State private var exporting = false
    @State private var history: [ReportSpec] = []
    /// The pickup page's dB range choice, so printed pickup pages look like the app.
    @AppStorage(ResponseScale.storageKey) private var scale: ResponseScale = .standard
    /// Quality Control page settings, shared with the Quality Control section.
    @AppStorage("qc.reference") private var qcReferenceSaved = ""
    @AppStorage("qc.tolerances") private var qcTolerancesJson = ""
    @Environment(\.openSettings) private var openSettings

    var body: some View {
        let views = model.reportIds.compactMap { model.library.view($0) }
        HStack(alignment: .top, spacing: 0) {
            Form {
                SwiftUI.Section("Pickups (up to \(AppModel.maxReport))") {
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
                    if views.count < AppModel.maxReport {
                        PickupPicker(title: "Add", selection: $adding)
                            .onChange(of: adding) { _, id in if let id { model.toggleReport(id); adding = nil } }
                            .help(Tips.reportsAdd)
                    }
                }
                SwiftUI.Section("Details") {
                    TextField("Title", text: $spec.title).help(Tips.reportsTitle)
                    TextField("Customer", text: $spec.customer).help(Tips.reportsCustomer)
                    TextField("Build", text: $spec.build).help(Tips.reportsBuild)
                    TextField("Guitar", text: $spec.guitar).help(Tips.reportsGuitar)
                    TextField("Serial", text: $spec.serial).help(Tips.reportsSerial)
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
                    Toggle("Comparison", isOn: $spec.sections.comparison).disabled(views.count < 2).help(Tips.reportsComparison)
                    Picker("Curves", selection: $spec.sections.comparisonUnloaded) {
                        Text("Loaded").tag(false)
                        Text("Unloaded").tag(true)
                    }
                    .pickerStyle(.segmented)
                    .disabled(views.count < 2 || !spec.sections.comparison)
                    .padding(.leading, 18)
                    .help(Tips.reportsComparisonCurves)
                    Toggle("In a typical guitar (modelled)", isOn: $spec.sections.loadModel).help(Tips.reportsLoadModel)
                    Toggle("Glossary", isOn: $spec.sections.glossary).help(Tips.reportsGlossary)
                    Toggle("Quality Control", isOn: $spec.sections.qualityControl).help(Tips.reportsQualityControl)
                    if spec.sections.qualityControl {
                        PickupPicker(title: "Reference", selection: qcReferenceBinding)
                            .padding(.leading, 18).help(Tips.reportsQcReference)
                        Text(qcNote(views))
                            .font(.caption).foregroundStyle(.secondary).padding(.leading, 18)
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
                    Button {
                        Task { await export(views) }
                    } label: {
                        HStack { if exporting { ProgressView().controlSize(.small) }; Text("Export PDF") }
                    }
                    .buttonStyle(.borderedProminent)
                    .disabled(views.isEmpty || exporting)
                    .help(Tips.reportsExportPdf)
                    Button("Show reports folder") { model.reveal(model.paths.reports) }
                        .help(Tips.reportsShowFolder)
                }
                if !history.isEmpty {
                    SwiftUI.Section("Previous reports") {
                        ForEach(history.prefix(8)) { h in
                            HStack {
                                VStack(alignment: .leading) {
                                    Text(h.title + (h.customer.isEmpty ? "" : " · \(h.customer)"))
                                    Text(Fmt.date(h.createdAt)).font(.caption).foregroundStyle(.secondary)
                                }
                                Spacer()
                                Button("Load") { spec = h; spec.id = ReportSpec(pickupIds: []).id; spec.createdAt = ISO.now(); model.reportIds = h.pickupIds.filter { model.library.view($0) != nil } }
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
            Divider()
            ScrollView {
                if views.isEmpty {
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
