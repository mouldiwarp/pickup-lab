using PickupLab.Core;

namespace PickupLab.Reports;

/// Builds and writes report PDFs (ReportViews.swift's export steps), and renders page previews.
public static class ReportExporter
{
    /// The logo bytes from Settings → Reports, or null when there is none or it can't be read.
    public static byte[]? LoadLogo(AppConfig config)
    {
        if (config.LogoPath.Length == 0) return null;
        try
        {
            var path = DataPaths.Resolve(config.LogoPath);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch { return null; }
    }

    /// Most pickups one report covers (each gets its own colour on the Comparison page).
    public const int MaxPickups = 10;

    /// The pickups of a spec that still exist, in the spec's order (at most <see cref="MaxPickups"/>).
    public static List<PickupView> ViewsFor(ReportSpec spec, Library library) =>
        spec.PickupIds.Select(library.View).OfType<PickupView>().Take(MaxPickups).ToList();

    /// `responseRange` is the pickup pages' dB range (the app's pickup page choice); null = the library's range.
    public static ReportDocument Build(ReportSpec spec, Library library, AppConfig config, byte[]? logo = null,
                                       (double Lower, double Upper)? responseRange = null) =>
        new(spec, ViewsFor(spec, library), config, logo ?? LoadLogo(config), responseRange ?? library.ResponseRange,
            spec.Sections.QualityControl && spec.QcReferenceId is { } r ? library.View(r) : null);

    /// "<slug>.pdf", or "<slug>-2.pdf", "-3"… if that name is taken.
    public static string UniqueFileName(string folder, string slug)
    {
        var name = slug + ".pdf";
        var n = 2;
        while (File.Exists(Path.Combine(folder, name))) { name = $"{slug}-{n}.pdf"; n++; }
        return name;
    }

    /// Writes the PDF to the reports folder, records it on the spec (`Pdf`) and saves the spec, as the Mac does.
    /// Returns the full path of the PDF. `spec.CreatedAt` is set to now first.
    public static string Export(Store store, ReportSpec spec, Library library, AppConfig config, byte[]? logo = null,
                                (double Lower, double Upper)? responseRange = null)
    {
        spec.CreatedAt = Iso.Now();
        var doc = Build(spec, library, config, logo, responseRange);
        if (doc.IsEmpty) throw new InvalidOperationException("Choose at least one section to include.");
        var folder = store.Paths.Reports;
        Directory.CreateDirectory(folder);
        var name = UniqueFileName(folder, spec.FileSlug);
        var path = Path.Combine(folder, name);
        doc.GeneratePdf(path);
        spec.Pdf = name;
        store.SaveReportSpec(spec);
        return path;
    }

    // MARK: one report for each pickup in a batch

    /// The master's loaded curve: from the library, else the copy kept with the batch. Null when neither is there.
    public static List<Curves.Point>? MasterCurve(Store store, BatchView batch, Library library)
    {
        if (batch.Batch.ReferenceCaptureId is { } id && library.Capture(id) is { } c) return Curves.Points(c.Data, CurveKind.Loaded);
        try
        {
            var copy = Path.Combine(store.Paths.Batches, batch.Id, "reference.txt");
            return File.Exists(copy) ? Curves.Points(TonefinderParser.Parse(File.ReadAllText(copy)).Data, CurveKind.Loaded) : null;
        }
        catch (Exception) { return null; }
    }

    /// One pickup's report. Its Quality Control page has the batch's own master values and tolerances, not today's.
    public static ReportDocument BuildForBatch(ReportSpec spec, BatchReport report, BatchView batch, List<Curves.Point>? master,
                                               AppConfig config, byte[]? logo = null, (double Lower, double Upper)? responseRange = null)
    {
        var s = JsonFile.Deserialize<ReportSpec>(JsonFile.Serialize(spec))!;
        // One serial number can't be right for a whole batch, and there's nothing to compare with.
        s.Serial = "";
        s.Sections.Comparison = false;
        s.QcReferenceId = null;
        s.QcTolerances = batch.Batch.Plan.Tolerances;
        var sheet = new ReportDocument.QcSheet(batch.Batch.ReferenceName, $"master, batch of {Fmt.Day(batch.Batch.StartedAt)}", master, false,
            report.View, report.Capture, report.Result, 0, ReportDocument.TolerancesSetBy(config));
        return new ReportDocument(s, [report.View], config, logo ?? LoadLogo(config), responseRange, batchSheet: sheet);
    }

    /// Writes one PDF per pickup into a new folder, "reports/<date_time>_<batch>/", and one record for them all.
    /// Cancelling keeps the PDFs made so far. Returns the folder and how many were made; null when none were.
    /// If a PDF fails, the ones before it are kept and recorded, and `error` says why it stopped.
    public static (string Folder, int Made)? ExportBatch(Store store, ReportSpec spec, BatchView batch, Library library, AppConfig config,
                                                          bool passedOnly, out string? error, byte[]? logo = null,
                                                          (double Lower, double Upper)? responseRange = null, Action<int>? progress = null,
                                                          CancellationToken cancel = default)
    {
        error = null;
        spec.CreatedAt = Iso.Now();
        spec.Serial = "";
        logo ??= LoadLogo(config);
        var master = MasterCurve(store, batch, library);
        var when = Iso.Date(spec.CreatedAt);
        var stem = $"{(when is { } d ? Iso.FileStamp(d) : spec.CreatedAt[..10])}_{BatchView.SafeFileName(batch.Title)}";
        var name = stem;
        for (var n = 2; Directory.Exists(Path.Combine(store.Paths.Reports, name)); n++) name = $"{stem}-{n}";
        var folder = Path.Combine(store.Paths.Reports, name);
        var made = new List<string>();
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var r in batch.Reports(library, passedOnly))
            {
                if (cancel.IsCancellationRequested) break;
                var doc = BuildForBatch(spec, r, batch, master, config, logo, responseRange);
                if (doc.IsEmpty) throw new InvalidOperationException("Choose at least one section to include.");
                doc.GeneratePdf(Path.Combine(folder, r.FileName + ".pdf"));
                made.Add(r.View.Id);
                progress?.Invoke(made.Count);
            }
        }
        catch (Exception e) { error = e.Message; }
        if (made.Count == 0)
        {
            try { Directory.Delete(folder, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return null;
        }
        spec.PickupIds = made;
        spec.BatchId = batch.Id;
        spec.BatchPassedOnly = passedOnly;
        spec.QcReferenceId = null;
        spec.QcTolerances = null;
        spec.Pdf = name;
        try { store.SaveReportSpec(spec); }
        catch (Exception e) { error ??= "The reports were saved, but not their record: " + e.Message; }
        return (folder, made.Count);
    }

    // MARK: labels, certificates and batch reports

    /// Writes the PDF into the reports folder under a free name ("name.pdf", then "name-2.pdf"…). Returns its path.
    public static string Write(Store store, PrintedDocument doc, string name)
    {
        Directory.CreateDirectory(store.Paths.Reports);
        var path = Path.Combine(store.Paths.Reports, UniqueFileName(store.Paths.Reports, name));
        doc.GeneratePdf(path);
        return path;
    }

    static string BatchReportName(BatchView b) => BatchView.SafeFileName(b.Id) + "_batch-report";

    public static string ExportBatchReport(Store store, BatchView b, AppConfig config) =>
        Write(store, new BatchReportDocument(b, config, LoadLogo(config)), BatchReportName(b));

    /// The newest report on a batch made since its results last changed, or null.
    public static string? LatestBatchReport(Store store, BatchView b)
    {
        if (!Directory.Exists(store.Paths.Reports)) return null;
        var newest = Directory.EnumerateFiles(store.Paths.Reports, BatchReportName(b) + "*.pdf").MaxBy(File.GetLastWriteTimeUtc);
        return newest is not null && File.GetLastWriteTimeUtc(newest) > File.GetLastWriteTimeUtc(Path.Combine(store.Paths.Batches, b.Id, "batch.json")) ? newest : null;
    }

    /// Page images (PNG) for an on-screen preview. Empty when no page would be printed.
    public static IReadOnlyList<byte[]> Preview(ReportDocument doc, int dpi = 72)
    {
        if (doc.IsEmpty) return [];
        return doc.GenerateImages(dpi);
    }
}
