using PickupLab.Core;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace PickupLab.Reports;

/// Builds and writes report PDFs (ReportViews.swift's export steps), and renders page previews.
public static class ReportExporter
{
    static int _configured;

    /// QuestPDF Community licence (free for individuals, open source and companies under $1M revenue).
    /// Missing fonts or glyphs fall back instead of failing the export.
    public static void Configure()
    {
        if (Interlocked.Exchange(ref _configured, 1) == 1) return;
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.ThrowOnMissingFontFamilies = false;
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
    }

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

    /// The pickups of a spec that still exist, in the spec's order (at most three).
    public static List<PickupView> ViewsFor(ReportSpec spec, Library library) =>
        spec.PickupIds.Select(library.View).OfType<PickupView>().Take(3).ToList();

    public static ReportDocument Build(ReportSpec spec, Library library, AppConfig config, byte[]? logo = null) =>
        new(spec, ViewsFor(spec, library), config, logo ?? LoadLogo(config), library.ResponseRange);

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
    public static string Export(Store store, ReportSpec spec, Library library, AppConfig config, byte[]? logo = null)
    {
        Configure();
        spec.CreatedAt = Iso.Now();
        var doc = Build(spec, library, config, logo);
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

    /// Page images (PNG) for an on-screen preview. Empty when no page would be printed.
    public static IReadOnlyList<byte[]> Preview(ReportDocument doc, int dpi = 72)
    {
        Configure();
        if (doc.IsEmpty) return [];
        return doc.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dpi }).ToList();
    }
}
