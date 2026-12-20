using PickupLab.Reports;
using Xunit;

namespace PickupLab.Core.Tests;

/// The printed report, built from shared/library-sample (a folder the Mac app wrote) in a temporary copy.
public class ReportTests
{
    static (Store Store, Library Library) SampleLibrary(TempRoot root)
    {
        var dst = Path.Combine(root.Path, "library");
        FileUtil.CopyDirectory(Shared.LibrarySample, dst);
        var store = new Store(new DataPaths(dst));
        var options = JsonFile.Read<OptionsConfig>(store.Paths.Options) ?? Options.Defaults;
        var lib = new Library(store.LoadCaptures().Captures, store.LoadPickups().Pickups, options, store.LoadSyncLog());
        return (store, lib);
    }

    static void AssertPdf(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 10_000, $"PDF is only {bytes.Length} bytes");
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(bytes, 0, 5));
        var tail = System.Text.Encoding.ASCII.GetString(bytes, Math.Max(0, bytes.Length - 64), Math.Min(64, bytes.Length));
        Assert.Contains("%%EOF", tail);
    }

    [Fact]
    public void ExportsAFullReportFromTheSampleLibrary()
    {
        using var root = new TempRoot();
        var (store, lib) = SampleLibrary(root);
        Assert.True(lib.Views.Count >= 3);
        var spec = ReportSpec.Create(lib.Views.Take(3).Select(v => v.Id));
        spec.Customer = "Test customer";
        spec.Serial = "123";
        spec.Voicing = "Warm neck, bright bridge.";
        var config = new AppConfig { CompanyName = "Test Pickups", ReportSignOff = "Wound by hand" };

        var path = ReportExporter.Export(store, spec, lib, config);

        Assert.Equal(store.Paths.Reports, Path.GetDirectoryName(path));
        AssertPdf(path);
        var saved = Assert.Single(store.LoadReportSpecs());
        Assert.Equal(Path.GetFileName(path), saved.Pdf);
        Assert.Equal(spec.PickupIds, saved.PickupIds);

        // Exporting the same spec again gets its own file name.
        var again = ReportExporter.Export(store, spec, lib, config);
        AssertPdf(again);
        Assert.NotEqual(path, again);
    }

    [Fact]
    public void QualityControlPagesExportAndTheirSettingsRoundTrip()
    {
        using var root = new TempRoot();
        var (store, lib) = SampleLibrary(root);
        var ids = lib.Views.Take(3).Select(v => v.Id).ToList();
        var spec = ReportSpec.Create(ids);
        spec.Sections.QualityControl = true;
        spec.Sections.ToneDna = false;
        spec.QcReferenceId = ids[0];
        spec.QcTolerances = [new QcTolerance(MetricKey.InductanceH, QcToleranceKind.Percent, 5)];

        var doc = ReportExporter.Build(spec, lib, new AppConfig());
        Assert.NotNull(doc.QcReference);
        var path = ReportExporter.Export(store, spec, lib, new AppConfig());
        AssertPdf(path);

        // Saved with the metric's id, and read back the same (on the Mac too: ReportSpec in Models.swift).
        var json = JsonFile.Serialize(spec);
        Assert.Contains("\"metric\": \"inductanceH\"", json);
        var back = JsonFile.Deserialize<ReportSpec>(json)!;
        Assert.Equal(spec.QcTolerances, back.QcTolerances);
        Assert.Equal(ids[0], back.QcReferenceId);
        Assert.False(back.Sections.ToneDna);
        Assert.True(back.Sections.QualityControl);

        // Specs saved before these options have Tone DNA on and no Quality Control.
        var old = JsonFile.Deserialize<ReportSections>("""{"cover":true,"perPickup":true,"comparison":true,"loadModel":true,"glossary":true}""")!;
        Assert.True(old.ToneDna);
        Assert.False(old.QualityControl);
    }

    [Fact]
    public void SinglePickupLetterReportAndPreview()
    {
        using var root = new TempRoot();
        var (store, lib) = SampleLibrary(root);
        var spec = ReportSpec.Create([lib.Views[0].Id]);
        var config = new AppConfig { Paper = Paper.Letter };
        AssertPdf(ReportExporter.Export(store, spec, lib, config));

        var doc = ReportExporter.Build(spec, lib, config);
        // Cover, pickup, load model, glossary (no comparison for one pickup).
        Assert.Equal(4, ReportExporter.Preview(doc, dpi: 36).Count);

        spec.Sections = new ReportSections { Cover = false, PerPickup = false, Comparison = false, LoadModel = false, Glossary = false };
        Assert.Empty(ReportExporter.Preview(ReportExporter.Build(spec, lib, config)));
        Assert.Throws<InvalidOperationException>(() => ReportExporter.Export(store, spec, lib, config));
    }

    [Fact]
    public void ComparisonTakesTenPickupsAndEitherCurve()
    {
        using var root = new TempRoot();
        var (store, own) = SampleLibrary(root);
        // The test library has three pickups; the built-in samples make up the ten.
        var (caps, picks) = PickupLab.Core.SampleLibrary.Merged(store.LoadCaptures().Captures, store.LoadPickups().Pickups, new SampleState());
        var lib = new Library(caps, picks, Options.Defaults, store.LoadSyncLog());
        var ids = lib.Views.Take(10).Select(v => v.Id).ToList();
        Assert.Equal(10, ids.Count);
        var config = new AppConfig();
        var spec = ReportSpec.Create(ids);
        spec.Sections = new ReportSections { Cover = false, PerPickup = false, Comparison = true, LoadModel = false, Glossary = false };
        // More than four pickups: the key figures move to a second page.
        Assert.Equal(2, ReportExporter.Preview(ReportExporter.Build(spec, lib, config), dpi: 36).Count);
        spec.Sections.ComparisonUnloaded = true;
        Assert.Equal(2, ReportExporter.Preview(ReportExporter.Build(spec, lib, config), dpi: 36).Count);
        AssertPdf(ReportExporter.Export(store, spec, lib, config));
        config.Paper = Paper.Letter;
        Assert.Equal(2, ReportExporter.Preview(ReportExporter.Build(spec, lib, config), dpi: 36).Count);

        spec = ReportSpec.Create(ids.Take(3).ToList());
        spec.Sections = new ReportSections { Cover = false, PerPickup = false, Comparison = true, LoadModel = false, Glossary = false, ComparisonUnloaded = true };
        Assert.Single(ReportExporter.Preview(ReportExporter.Build(spec, lib, config), dpi: 36));

        // Saved specs from before the option plot loaded curves.
        Assert.False(JsonFile.Deserialize<ReportSections>("""{"comparison":true}""")!.ComparisonUnloaded);
    }

    [Fact]
    public void LongNotesRunOnToAnotherPage()
    {
        using var root = new TempRoot();
        var (store, lib) = SampleLibrary(root);
        var spec = ReportSpec.Create([lib.Views[0].Id]);
        spec.Sections = new ReportSections { Cover = false, PerPickup = true, Comparison = false, LoadModel = false, Glossary = false };
        var config = new AppConfig();
        Assert.Single(ReportExporter.Preview(ReportExporter.Build(spec, lib, config), dpi: 36));

        lib.Views[0].Pickup.Notes = string.Join(" ", Enumerable.Repeat("Wound a little hotter than the neck to balance the output.", 60));
        Assert.Equal(2, ReportExporter.Preview(ReportExporter.Build(spec, lib, config), dpi: 36).Count);

        // Notes longer than a page aren't cut off: they carry on over the following pages.
        lib.Views[0].Pickup.Notes = string.Join("\n", Enumerable.Repeat("Wound a little hotter than the neck to balance the output.", 200));
        Assert.True(ReportExporter.Preview(ReportExporter.Build(spec, lib, config), dpi: 36).Count >= 4);
        AssertPdf(ReportExporter.Export(store, spec, lib, config));
    }

    [Fact]
    public void UniqueFileNameCountsUp()
    {
        using var root = new TempRoot();
        Assert.Equal("a.pdf", ReportExporter.UniqueFileName(root.Path, "a"));
        File.WriteAllText(Path.Combine(root.Path, "a.pdf"), "");
        File.WriteAllText(Path.Combine(root.Path, "a-2.pdf"), "");
        Assert.Equal("a-3.pdf", ReportExporter.UniqueFileName(root.Path, "a"));
    }
}
