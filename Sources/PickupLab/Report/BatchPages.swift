import AppKit
import PickupLabCore
import SwiftUI

/// The report on a whole batch: every pickup's result, then every checked value with the average and spread.
struct BatchDocument {
    var batch: BatchView
    var config: AppConfig
    var logo: NSImage?

    static let columns: [(String, CGFloat)] = [("Pickup", 96), ("Result", 66), ("Resistance", 62), ("Inductance", 58), ("Loaded res. freq.", 62)]
    static let gap: CGFloat = 8
    /// Measurements across a page of values.
    static let metricsPerPage = 9

    /// Not inlined: the Swift 6.4.4 optimiser crashes when it folds this into `width` (release builds only).
    @inline(never) private var size: CGSize { config.paper.size }
    private var width: CGFloat { size.width - 80 }
    private var reasonWidth: CGFloat { width - Self.columns.reduce(0) { $0 + $1.1 + Self.gap } }
    /// What's left for content under the page's own top edge and above its footer.
    private var height: CGFloat { size.height - 78 }

    var pages: [AnyView] {
        var bodies: [AnyView] = []
        // The first page has the totals above the table, so it holds fewer rows.
        var rows = batch.units[...]
        repeat {
            var left = height - (bodies.isEmpty ? headerHeight : 90)
            var here: [BatchView.Unit] = []
            while let u = rows.first, here.isEmpty || rowHeight(u) <= left {
                left -= rowHeight(u)
                here.append(u)
                rows.removeFirst()
            }
            bodies.append(AnyView(results(here, first: bodies.isEmpty)))
        } while !rows.isEmpty
        let metrics = QualityControl.rowOrder.filter { m in batch.batch.plan.tolerances.contains { $0.metric == m } }
        let measured = batch.units.filter { $0.last != nil }
        let perPage = Int((height - 90 - 8 * 14) / 14)
        for m in chunks(metrics, Self.metricsPerPage) {
            let parts = chunks(measured, perPage)
            for (i, p) in parts.enumerated() { bodies.append(AnyView(values(m, p, last: i == parts.count - 1, continued: i > 0))) }
        }
        let footer = [config.companyName, "\(batch.title) batch report"].filter { !$0.isEmpty }.joined(separator: "  ·  ")
        return bodies.enumerated().map { i, b in AnyView(ReportPage(number: i + 1, total: bodies.count, footer: footer) { b }) }
    }

    private func chunks<T>(_ a: [T], _ n: Int) -> [[T]] { stride(from: 0, to: a.count, by: n).map { Array(a[$0..<min($0 + n, a.count)]) } }

    // MARK: results

    private var details: [(String, String)] {
        let labels = Dictionary(uniqueKeysWithValues: Options.defaults.lists.map { ($0.id, $0.label) } + Options.freeFields.map { ($0.id, $0.label) })
        return batch.batch.plan.details.filter { !$0.value.isEmpty }.map { (labels[$0.key] ?? $0.key, $0.value) }.sorted { $0.0 < $1.0 }
    }
    private var tolerances: [(String, String)] {
        let all = QualityControl.rowOrder.compactMap { m in batch.batch.plan.tolerances.first { $0.metric == m } }
        var out: [(String, String)] = []
        for t in all {
            let text = QualityControl.toleranceText(t), name = QualityControl.label(t.metric)
            if let i = out.firstIndex(where: { $0.0 == text }) { out[i].1 += ", " + name } else { out.append((text, name)) }
        }
        return out
    }

    private func textHeight(_ s: String, _ size: CGFloat, _ width: CGFloat) -> CGFloat {
        (s as NSString).boundingRect(with: CGSize(width: width, height: 10_000), options: [.usesLineFragmentOrigin],
                                     attributes: [.font: NSFont.systemFont(ofSize: size)]).height.rounded(.up)
    }
    private var headerHeight: CGFloat {
        let info = tolerances.reduce(0) { $0 + textHeight($1.1, 9, width - 90) + 4 } + (details.isEmpty ? 0 : textHeight(detailText, 9, width - 90) + 4)
        return 215 + (logo == nil ? 0 : 58) + info + textHeight(batch.commonFailuresText, 9, width)
    }
    private var detailText: String { details.map { "\($0.0): \($0.1)" }.joined(separator: "  ·  ") }

    private func reason(_ u: BatchView.Unit) -> String { u.last.map { Batch.reasons($0.result).joined(separator: "; ") } ?? "" }
    private func note(_ u: BatchView.Unit) -> String { u.attempts.count > 1 ? "Measured \(u.attempts.count) times; the last one counts." : "" }
    private func rowHeight(_ u: BatchView.Unit) -> CGFloat {
        let r = reason(u), n = note(u)
        return max(12, (r.isEmpty ? 0 : textHeight(r, 8, reasonWidth)) + (n.isEmpty ? 0 : textHeight(n, 7, reasonWidth))) + 9
    }

    static func style(_ v: QcVerdict) -> Color {
        switch v { case .pass: ReportDocument.pass; case .fail: ReportDocument.fail; case .incomplete: ReportDocument.warn }
    }

    func results(_ rows: [BatchView.Unit], first: Bool) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            if first {
                if let logo { Image(nsImage: logo).resizable().scaledToFit().frame(maxWidth: 180, maxHeight: 46, alignment: .leading) }
                PageTitle("\(batch.title) batch report")
                Text("Checked against \(batch.batch.referenceName)  ·  started \(Fmt.day(batch.batch.startedAt))")
                    .font(.system(size: 10)).foregroundStyle(ReportDocument.muted)
                HStack(spacing: 34) {
                    total(batch.measured, "measured", ReportDocument.ink)
                    total(batch.count(.pass), "pass", ReportDocument.pass)
                    total(batch.count(.fail), "fail", ReportDocument.fail)
                    if batch.count(.incomplete) > 0 { total(batch.count(.incomplete), "incomplete", ReportDocument.warn) }
                    if batch.count(nil) > 0 { total(batch.count(nil), "not measured", ReportDocument.muted) }
                }
                Grid(alignment: .topLeading, horizontalSpacing: 14, verticalSpacing: 4) {
                    ForEach(tolerances, id: \.0) { info($0.0, $0.1) }
                    if !details.isEmpty { info("Details", detailText) }
                }
                if !batch.commonFailuresText.isEmpty {
                    Text(batch.commonFailuresText).font(.system(size: 9)).foregroundStyle(ReportDocument.ink).fixedSize(horizontal: false, vertical: true)
                }
            } else { PageTitle("Results, continued") }
            VStack(alignment: .leading, spacing: 0) {
                HStack(alignment: .bottom, spacing: Self.gap) {
                    ForEach(Self.columns, id: \.0) { head($0.0).frame(width: $0.1, alignment: .leading) }
                    head("Outside tolerance")
                }
                .padding(.bottom, 5)
                ForEach(rows) { u in
                    Rectangle().fill(ReportDocument.rule).frame(height: 0.5)
                    row(u).frame(height: rowHeight(u) - 0.5, alignment: .leading)
                }
            }
            Spacer(minLength: 0)
        }
    }

    private func info(_ k: String, _ v: String) -> some View {
        GridRow(alignment: .top) {
            Text(k).font(.system(size: 9, weight: .semibold)).foregroundStyle(ReportDocument.muted).frame(width: 76, alignment: .leading)
            Text(v).font(.system(size: 9)).foregroundStyle(ReportDocument.ink).fixedSize(horizontal: false, vertical: true)
        }
    }
    private func total(_ n: Int, _ what: String, _ c: Color) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            Text("\(n)").font(.system(size: 26, weight: .semibold).monospacedDigit()).foregroundStyle(c)
            Text(what).font(.system(size: 9)).foregroundStyle(ReportDocument.muted)
        }
    }
    private func head(_ s: String) -> some View {
        Text(s.uppercased()).font(.system(size: 7, weight: .semibold)).tracking(0.5).foregroundStyle(ReportDocument.muted).lineLimit(2)
    }

    private func row(_ u: BatchView.Unit) -> some View {
        let m = u.last?.run.metrics
        func cell(_ s: String, _ i: Int, _ c: Color = ReportDocument.ink, bold: Bool = false) -> some View {
            Text(s).font(.system(size: 9, weight: bold ? .semibold : .regular).monospacedDigit()).foregroundStyle(c)
                .lineLimit(1).minimumScaleFactor(0.7).frame(width: Self.columns[i].1, alignment: .leading)
        }
        return HStack(spacing: Self.gap) {
            cell(u.name, 0, bold: true)
            cell(u.verdict?.label ?? "Not measured", 1, u.verdict.map(Self.style) ?? ReportDocument.muted, bold: u.verdict != nil)
            ForEach(Array([MetricKey.resistance20C, .inductanceH, .loadedResonantHz].enumerated()), id: \.offset) { i, k in
                cell(m == nil ? "" : Fmt.metric(k, m?[k]), i + 2)
            }
            VStack(alignment: .leading, spacing: 0) {
                if !reason(u).isEmpty { Text(reason(u)).font(.system(size: 8)).foregroundStyle(ReportDocument.ink) }
                if !note(u).isEmpty { Text(note(u)).font(.system(size: 7)).foregroundStyle(ReportDocument.muted) }
            }
            .fixedSize(horizontal: false, vertical: true)
            .frame(width: reasonWidth, alignment: .leading)
        }
    }

    // MARK: values

    func values(_ metrics: [MetricKey], _ units: [BatchView.Unit], last: Bool, continued: Bool) -> some View {
        let name: CGFloat = 92
        let w = (width - name) / CGFloat(Self.metricsPerPage)
        func line(_ title: String, bold: Bool = false, _ value: @escaping (MetricKey) -> (String, Color)) -> some View {
            HStack(spacing: 0) {
                Text(title).font(.system(size: 8, weight: bold ? .semibold : .regular)).lineLimit(1).minimumScaleFactor(0.7).frame(width: name, alignment: .leading)
                ForEach(metrics, id: \.self) { m in
                    let v = value(m)
                    Text(v.0).font(.system(size: 8, weight: bold ? .semibold : .regular).monospacedDigit()).foregroundStyle(v.1)
                        .lineLimit(1).minimumScaleFactor(0.7).frame(width: w, alignment: .leading)
                }
                Spacer(minLength: 0)
            }
            .foregroundStyle(ReportDocument.ink)
            .frame(height: 13.5)
            .overlay(alignment: .top) { Rectangle().fill(ReportDocument.rule).frame(height: 0.5) }
        }
        let b = batch.batch
        return VStack(alignment: .leading, spacing: 12) {
            PageTitle("Measurements" + (continued ? ", continued" : ""))
            VStack(alignment: .leading, spacing: 0) {
                HStack(alignment: .bottom, spacing: 0) {
                    head("Pickup").frame(width: name, alignment: .leading)
                    ForEach(metrics, id: \.self) { m in
                        Text(QualityControl.label(m)).font(.system(size: 6.5, weight: .semibold)).foregroundStyle(ReportDocument.muted)
                            .lineLimit(3).padding(.trailing, 4).frame(width: w, alignment: .leading)
                    }
                    Spacer(minLength: 0)
                }
                .padding(.bottom, 4)
                line("Reference", bold: true) { (Fmt.metric($0, b.referenceMetrics[$0]), ReportDocument.ink) }
                line("Tolerance") { m in (b.plan.tolerances.first { $0.metric == m }.map(QualityControl.toleranceText) ?? "", ReportDocument.muted) }
                ForEach(units) { u in
                    line(u.name) { m in
                        let failed = u.last?.result.rows.contains { $0.metric == m && $0.status == .fail } == true
                        return (Fmt.metric(m, u.last?.run.metrics[m]), failed ? ReportDocument.fail : ReportDocument.ink)
                    }
                }
                if last {
                    ForEach([false, true], id: \.self) { passed in
                        let who = passed ? "Passed" : "All"
                        line("\(who): average", bold: true) { (Fmt.metric($0, batch.statistics($0, passedOnly: passed).mean), ReportDocument.ink) }
                        line("\(who): spread") { m in (batch.statistics(m, passedOnly: passed).rsd.map { String(format: "%.1f %%", $0) } ?? "—", ReportDocument.ink) }
                    }
                }
            }
            if last {
                Text("Each pickup's latest measurement. Values outside tolerance are red. Spread is the relative standard deviation: how much the pickups differ from each other, as a percentage of the average.")
                    .font(.system(size: 8)).foregroundStyle(ReportDocument.muted).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
        }
    }
}

extension AppModel {
    /// A free name in the reports folder: "name.pdf", then "name-2.pdf"…
    func newReportFile(_ name: String) throws -> URL {
        try FileManager.default.createDirectory(at: paths.reports, withIntermediateDirectories: true)
        var url = paths.reports.appending(path: "\(name).pdf")
        var n = 2
        while FileManager.default.fileExists(atPath: url.path) { url = paths.reports.appending(path: "\(name)-\(n).pdf"); n += 1 }
        return url
    }

    func showReport(_ url: URL) { if config.openPdfAfterExport { NSWorkspace.shared.open(url) } else { reveal(url) } }

    private func batchReportName(_ b: BatchView) -> String { "\(BatchView.safeFileName(b.id))_batch-report" }

    /// Makes a new PDF report on a whole batch, and opens it.
    func exportBatchReport(_ b: BatchView) {
        do {
            let url = try newReportFile(batchReportName(b))
            try PdfRenderer.render(pages: BatchDocument(batch: b, config: config, logo: logo).pages, size: config.paper.size, to: url)
            toast = "Saved \(url.lastPathComponent)"
            showReport(url)
        } catch { toast = "PDF export failed: \(error.localizedDescription)" }
    }

    /// Opens the newest report made since the batch last changed, or makes one.
    func openBatchReport(_ b: BatchView) {
        func changed(_ u: URL) -> Date { (try? u.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast }
        let made = ((try? FileManager.default.contentsOfDirectory(at: paths.reports, includingPropertiesForKeys: [.contentModificationDateKey])) ?? [])
            .filter { $0.pathExtension == "pdf" && $0.lastPathComponent.hasPrefix(batchReportName(b)) }.max { changed($0) < changed($1) }
        if let made, changed(made) > changed(paths.batches.appending(path: "\(b.id)/batch.json")) { NSWorkspace.shared.open(made) }
        else { exportBatchReport(b) }
    }
}
