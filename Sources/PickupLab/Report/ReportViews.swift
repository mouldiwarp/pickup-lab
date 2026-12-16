import AppKit
import PickupLabCore
import SwiftUI

/// Reports: pick up to three pickups, fill in the customer details, export a branded PDF.
struct ReportsView: View {
    @Environment(AppModel.self) private var model
    @State private var spec = ReportSpec(pickupIds: [])
    @State private var adding: String?
    @State private var exporting = false
    @State private var history: [ReportSpec] = []
    /// The pickup page's dB range choice, so printed pickup pages look like the app.
    @AppStorage(ResponseScale.storageKey) private var scale: ResponseScale = .standard

    var body: some View {
        let views = model.reportIds.compactMap { model.library.view($0) }
        HStack(alignment: .top, spacing: 0) {
            Form {
                SwiftUI.Section("Pickups (up to 3)") {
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
                    Toggle("Comparison", isOn: $spec.sections.comparison).disabled(views.count < 2).help(Tips.reportsComparison)
                    Toggle("In a typical guitar (modelled)", isOn: $spec.sections.loadModel).help(Tips.reportsLoadModel)
                    Toggle("Glossary", isOn: $spec.sections.glossary).help(Tips.reportsGlossary)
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
                    EmptyHint(title: "No pickups chosen", message: "Add up to three pickups to build a report.", icon: "doc.richtext")
                        .frame(minHeight: 400)
                } else {
                    ReportPreview(pages: ReportDocument(spec: spec, views: views, config: model.config, logo: model.logo, responseRange: scale.range(model.library)).pages,
                                  size: model.config.paper.size)
                }
            }
            .background(Color(nsColor: .underPageBackgroundColor))
        }
        .navigationTitle("Reports")
        .task { history = await model.store.loadReportSpecs() }
    }

    func export(_ views: [PickupView]) async {
        exporting = true
        defer { exporting = false }
        var s = spec
        s.pickupIds = views.map(\.id)
        s.createdAt = ISO.now()
        let doc = ReportDocument(spec: s, views: views, config: model.config, logo: model.logo, responseRange: scale.range(model.library))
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
