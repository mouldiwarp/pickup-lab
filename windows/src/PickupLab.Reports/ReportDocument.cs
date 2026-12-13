using System.Globalization;
using PickupLab.Core;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static PickupLab.Reports.ReportStyle;

namespace PickupLab.Reports;

/// The printed report: port of ReportDocument.swift (same pages, layout and wording), drawn with QuestPDF on white
/// paper with brand accents. Pages: cover, one per pickup, comparison (2+ pickups), the modelled guitar load, glossary.
public sealed class ReportDocument : IDocument
{
    public ReportSpec Spec { get; }
    public IReadOnlyList<PickupView> Views { get; }
    public AppConfig Config { get; }
    /// Logo bytes (PNG, JPEG, WebP, …) or SVG text; null shows the company name instead.
    public byte[]? Logo { get; }
    /// Shared dB scale for measured responses (the library's), so pages match the app.
    public (double Lower, double Upper)? ResponseRange { get; }

    readonly float _pageWidth, _pageHeight;
    float ContentWidth => _pageWidth - 80;

    public ReportDocument(ReportSpec spec, IReadOnlyList<PickupView> views, AppConfig config, byte[]? logo = null,
                          (double Lower, double Upper)? responseRange = null)
    {
        Spec = spec;
        Views = views;
        Config = config;
        Logo = logo;
        ResponseRange = responseRange;
        var (w, h) = config.Paper.Size();
        (_pageWidth, _pageHeight) = ((float)w, (float)h);
    }

    public DocumentMetadata GetMetadata() => new()
    {
        Title = Spec.Title,
        Author = Config.CompanyName.Length > 0 ? Config.CompanyName : "Pickup Lab",
        Creator = "Pickup Lab",
        Producer = "Pickup Lab",
    };

    public DocumentSettings GetSettings() => new() { CompressDocument = true };

    /// Page bodies in order. Footer numbering counts these (an overflowing page adds to the total, as it should).
    List<Action<IContainer>> Pages()
    {
        var pages = new List<Action<IContainer>>();
        if (Spec.Sections.Cover) pages.Add(Cover);
        if (Spec.Sections.PerPickup)
            for (var i = 0; i < Views.Count; i++) { var idx = i; pages.Add(c => PickupPage(c, Views[idx], idx)); }
        if (Spec.Sections.Comparison && Views.Count > 1) pages.Add(Comparison);
        if (Spec.Sections.LoadModel) pages.Add(LoadPage);
        if (Spec.Sections.Glossary) pages.Add(Glossary);
        return pages;
    }

    /// True when the spec's sections produce no page at all (QuestPDF can't write an empty document).
    public bool IsEmpty => Pages().Count == 0;

    public void Compose(IDocumentContainer container)
    {
        foreach (var body in Pages())
        {
            container.Page(page =>
            {
                page.Size(_pageWidth, _pageHeight, Unit.Point);
                page.Margin(0);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(t => t.FontFamily(Sans).FontSize(10).FontColor(Ink));
                page.Header().Height(3).Background(Gold);
                page.Content().PaddingHorizontal(40).PaddingTop(28).PaddingBottom(8).Element(body);
                page.Footer().PaddingHorizontal(40).Column(col =>
                {
                    col.Item().LineHorizontal(0.5f).LineColor(Rule);
                    col.Item().PaddingVertical(16).Row(row =>
                    {
                        row.RelativeItem().Text(FooterText).FontSize(8).FontColor(Muted).ClampLines(1);
                        row.AutoItem().Text(t =>
                        {
                            t.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted).EnableFontFeature("tnum"));
                            t.CurrentPageNumber();
                            t.Span(" / ");
                            t.TotalPages();
                        });
                    });
                });
            });
        }
    }

    public string FooterText =>
        string.Join("  ·  ", new[] { Config.CompanyName, Config.ReportFooter, Spec.Serial.Length == 0 ? "" : $"Serial {Spec.Serial}" }
            .Where(s => s.Length > 0));

    // MARK: cover

    void Cover(IContainer container) => container.Column(col =>
    {
        col.Item().Height(330).Background(CoverBackground).AlignCenter().AlignMiddle().Padding(30).Column(inner =>
        {
            inner.Spacing(14);
            if (LogoElement() is { } logo) inner.Item().AlignCenter().MaxWidth(300).MaxHeight(150).Element(logo);
            else if (Config.CompanyName.Length > 0)
                inner.Item().AlignCenter().Text(Config.CompanyName.ToUpperInvariant())
                    .FontFamily(Serif).FontSize(30).Light().LetterSpacing(6f / 30).FontColor(Gold);
            inner.Item().AlignCenter().Width(60).Height(1.5f).Background(Gold);
            inner.Item().AlignCenter().Text(Spec.Title).FontFamily(Serif).FontSize(20).FontColor(OffWhite);
        });
        col.Item().PaddingTop(28).Column(body =>
        {
            body.Spacing(18);
            var rows = new (string, string)[]
            {
                ("Prepared for", Spec.Customer), ("Build", Spec.Build), ("Guitar", Spec.Guitar), ("Serial", Spec.Serial),
                ("Date", Fmt.Day(Spec.CreatedAt)), ("Pickups", string.Join(", ", Views.Select(v => v.Name))),
            }.Where(r => r.Item2.Length > 0).ToList();
            body.Item().Table(t =>
            {
                t.ColumnsDefinition(c => { c.ConstantColumn(110); c.RelativeColumn(); });
                foreach (var (k, v) in rows)
                {
                    t.Cell().PaddingBottom(9).PaddingRight(26).AlignBottom()
                        .Text(k.ToUpperInvariant()).FontSize(8.5f).SemiBold().LetterSpacing(1f / 8.5f).FontColor(Muted);
                    t.Cell().PaddingBottom(9).Text(v).FontSize(12).FontColor(Ink);
                }
            });
            if (Spec.Voicing.Length > 0)
                body.Item().Column(v =>
                {
                    v.Spacing(6);
                    v.Item().Element(c => SectionTitle(c, "Voicing"));
                    v.Item().Text(Spec.Voicing).FontSize(11).FontColor(Ink).LineHeight(1.3f);
                });
        });
        SignOff(col);
    });

    /// The logo as an element, or null when there is none or it can't be decoded.
    Action<IContainer>? LogoElement()
    {
        if (Logo is not { Length: > 0 } bytes) return null;
        try
        {
            var head = System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 512)).TrimStart('﻿', ' ', '\r', '\n', '\t');
            if (head.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) || (head.StartsWith("<?xml", StringComparison.Ordinal) && head.Contains("<svg", StringComparison.Ordinal)))
            {
                var svg = SvgImage.FromText(System.Text.Encoding.UTF8.GetString(bytes));
                return c => c.Svg(svg).FitArea();
            }
            var image = Image.FromBinaryData(bytes);
            return c => c.Image(image).FitArea();
        }
        catch
        {
            return null;
        }
    }

    void SignOff(ColumnDescriptor col)
    {
        // The last item takes the space left, so the sign-off sits at the foot of the page (Spacer() in SwiftUI).
        if (Config.ReportSignOff.Length == 0) return;
        col.Item().ExtendVertical().AlignBottom()
            .Text(Config.ReportSignOff).FontFamily(Serif).FontSize(11).Italic().FontColor(Muted);
    }

    // MARK: per pickup

    void PickupPage(IContainer container, PickupView v, int i)
    {
        var c = v.Bench ?? v.Primary;
        var color = PickupColor(i);
        container.Column(col =>
        {
            col.Spacing(14);
            col.Item().Row(row =>
            {
                row.Spacing(8);
                row.AutoItem().AlignMiddle().Width(10).Height(10).CornerRadius(5).Background(color);
                row.AutoItem().AlignMiddle().Text(v.Name).FontFamily(Serif).FontSize(22).SemiBold().FontColor(Ink);
                if (v.HasInGuitar && !v.HasBench) row.AutoItem().AlignMiddle().Element(InGuitarBadge);
                row.RelativeItem().AlignRight().AlignMiddle().Text(Fmt.Day(c.SortDate)).FontSize(10).FontColor(Muted);
            });
            var sub = new[] { v.Field("pickupType"), v.Field("position"), v.Pickup.Maker, v.Pickup.Model }.Where(s => s.Length > 0).ToList();
            if (sub.Count > 0) col.Item().PaddingTop(-6).Text(string.Join(" · ", sub)).FontSize(11).FontColor(Muted);

            col.Item().Row(row =>
            {
                row.Spacing(18);
                row.RelativeItem().Column(k =>
                {
                    k.Spacing(6);
                    k.Item().Element(x => SectionTitle(x, "Construction"));
                    var rows = v.VisibleFields.Where(f => f.Value.Length > 0).Select(f => (f.Label, f.Value)).ToList();
                    if (v.Pickup.Serial.Length > 0) rows.Add(("Serial", v.Pickup.Serial));
                    k.Item().Element(x => SpecTable(x, rows));
                });
                row.ConstantItem(190).Column(k =>
                {
                    var estimated = v.DnaSource == DnaSource.Estimated;
                    k.Spacing(6);
                    k.Item().Element(x => SectionTitle(x, "Tone DNA" + (estimated ? " (estimated)" : "")));
                    k.Item().Width(190).Height(190).Image(ReportCharts.Radar([new RadarEntry(v.Dna, color, estimated)], 190)).FitArea();
                    k.Item().Text(estimated
                            ? "Estimated by Pickup Lab from the measured response; not rated by the Tonefinder."
                            : "Rated by the Tonefinder analyser.")
                        .FontSize(7.5f).FontColor(Muted);
                });
            });
            col.Item().Column(k =>
            {
                k.Spacing(6);
                k.Item().Element(x => SectionTitle(x, "Key figures"));
                k.Item().Element(x => KeyFigures(x, v));
            });
            col.Item().Column(k =>
            {
                k.Spacing(6);
                k.Item().Element(x => SectionTitle(x, "Frequency response"));
                k.Item().Height(190).Image(ReportCharts.Bode(PrintSeries(v, color), ContentWidth, 190, showLegend: true, yDomain: ResponseRange)).FitArea();
            });
            var measurements = MeasurementRows(v);
            col.Item().Column(k =>
            {
                k.Spacing(6);
                k.Item().Element(x => SectionTitle(x, "Other measurements"));
                k.Item().Element(x => SpecTable(x, measurements, columns: 2));
            });
            if (v.Pickup.Notes.Length > 0) col.Item().Text(v.Pickup.Notes).FontSize(10).FontColor(Ink);
        });
    }

    static void InGuitarBadge(IContainer c) =>
        c.Background(Color.FromHex(ReportStyle.InGuitar).WithAlpha(0.2f)).CornerRadius(3).PaddingHorizontal(5).PaddingVertical(2)
            .Text("IN GUITAR · LOADED").FontSize(9).Bold().FontColor(ReportStyle.InGuitar);

    /// BodeSeries.forView with the in-guitar curve in the darker print amber.
    public static List<ReportSeries> PrintSeries(PickupView v, string color)
    {
        var output = new List<ReportSeries>();
        if (v.Bench is { } b)
        {
            if (b.HasUnloaded) output.Add(new ReportSeries("Unloaded", color, Curves.Points(b.Data, CurveKind.Unloaded), Dashed: true, Opacity: 0.7));
            if (b.HasLoaded) output.Add(new ReportSeries("Loaded", color, Curves.Points(b.Data, CurveKind.Loaded)));
        }
        if (v.InGuitar is { } g) output.Add(new ReportSeries("In guitar", InGuitarPrint, Curves.Points(g.Data, CurveKind.Loaded)));
        return output;
    }

    static readonly HashSet<MetricKey> KeyFigureKeys =
    [
        MetricKey.Resistance, MetricKey.Resistance20C, MetricKey.InductanceH, MetricKey.SelfResonantHz, MetricKey.SelfResonantPeakDb,
        MetricKey.LoadedResonantHz, MetricKey.LoadedResonantPeakDb, MetricKey.QUnloaded, MetricKey.QLoaded,
    ];

    public static List<(string, string)> MeasurementRows(PickupView v)
    {
        var rows = new List<(string, string)>();
        foreach (var c in new[] { v.Bench, v.InGuitar }.OfType<Capture>())
        {
            var tag = v.Bench is not null && v.InGuitar is not null ? (c.InGuitar ? " (in guitar)" : " (bench)") : "";
            foreach (var d in Metric.Applicable(c))
            {
                if (c.Metrics[d.Key] is null || d.Key == MetricKey.Gauss) continue;
                // Already in the Key figures table.
                if (KeyFigureKeys.Contains(d.Key)) continue;
                if (c.InGuitar && v.Bench is not null) continue;
                rows.Add((d.Label + tag, d.Format(c.Metrics[d.Key])));
            }
        }
        return rows;
    }

    /// The measured DC value has no metric definition of its own, so it borrows the 20 °C one (same unit).
    static string KeyFmt(MetricKey k, double? v) =>
        v is null ? "—" : Metric.Def(k == MetricKey.Resistance ? MetricKey.Resistance20C : k).Format(v);

    /// Resonance, peak boost and Q for the unloaded and loaded bench response (and in-guitar, if captured),
    /// with DC resistance and inductance underneath.
    static void KeyFigures(IContainer container, PickupView view)
    {
        var cols = new List<(string Title, double? Hz, double? Db, double? Q)>();
        if (view.Bench is { } b)
        {
            cols.Add(("Unloaded", b.Metrics.SelfResonantHz, b.Metrics.SelfResonantPeakDb, b.Metrics.QUnloaded));
            cols.Add(("Loaded", b.Metrics.LoadedResonantHz, b.Metrics.LoadedResonantPeakDb, b.Metrics.QLoaded));
        }
        if (view.InGuitar is { } g) cols.Add(("In guitar", g.Metrics.LoadedResonantHz, g.Metrics.LoadedResonantPeakDb, g.Metrics.QLoaded));
        var m = (view.Bench ?? view.Primary).Metrics;

        container.Column(col =>
        {
            col.Spacing(8);
            if (cols.Count > 0)
            {
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(100);
                        foreach (var _ in cols) c.ConstantColumn(100);
                        c.RelativeColumn();
                    });
                    t.Cell().Text("");
                    foreach (var c in cols)
                        t.Cell().PaddingBottom(4).Text(c.Title.ToUpperInvariant()).FontSize(8).Bold().LetterSpacing(1f / 8).FontColor(Muted);
                    t.Cell().Text("");
                    void Line(string label, IEnumerable<string> values)
                    {
                        t.Cell().Element(RuleCell).Text(label).FontSize(9).FontColor(Muted);
                        foreach (var s in values) t.Cell().Element(RuleCell).Text(s).FontSize(10).Medium().FontColor(Ink).EnableFontFeature("tnum");
                        t.Cell().Element(RuleCell);
                    }
                    Line("Resonant peak", cols.Select(c => KeyFmt(MetricKey.LoadedResonantHz, c.Hz)));
                    Line("Peak boost", cols.Select(c => KeyFmt(MetricKey.LoadedResonantPeakDb, c.Db)));
                    Line("Q", cols.Select(c => KeyFmt(MetricKey.QLoaded, c.Q)));
                });
            }
            col.Item().Row(row =>
            {
                row.Spacing(22);
                row.AutoItem().Element(x => Figure(x, "DC resistance", KeyFmt(MetricKey.Resistance, m.Resistance)));
                if (m.Resistance20C is not null) row.AutoItem().Element(x => Figure(x, "DC at 20 °C", KeyFmt(MetricKey.Resistance20C, m.Resistance20C)));
                row.AutoItem().Element(x => Figure(x, "Inductance", KeyFmt(MetricKey.InductanceH, m.InductanceH)));
            });
        });
    }

    static IContainer RuleCell(IContainer c) => c.BorderTop(0.5f).BorderColor(Rule).PaddingVertical(3);

    static void Figure(IContainer c, string label, string value) => c.Column(col =>
    {
        col.Spacing(1);
        col.Item().Text(label.ToUpperInvariant()).FontSize(7.5f).SemiBold().LetterSpacing(1f / 7.5f).FontColor(Muted);
        col.Item().Text(value).FontSize(11).SemiBold().FontColor(Ink).EnableFontFeature("tnum");
    });

    // MARK: comparison

    void Comparison(IContainer container) => container.Column(col =>
    {
        col.Spacing(16);
        col.Item().Element(c => PageTitle(c, "Comparison"));
        col.Item().Element(Legend);
        var series = new List<ReportSeries>();
        for (var i = 0; i < Views.Count; i++)
        {
            var v = Views[i];
            var c = v.Bench is { HasLoaded: true } b ? b : v.Primary;
            var refDb = Curves.Sample(c.Data.Freq, c.Data.Loaded, 1000) ?? 0;
            series.Add(new ReportSeries(v.Name, PickupColor(i),
                Curves.Points(c.Data, CurveKind.Loaded).Select(p => new Curves.Point(p.F, p.Db - refDb)).ToList(), Dashed: c.InGuitar));
        }
        col.Item().Column(k =>
        {
            k.Spacing(6);
            k.Item().Element(x => SectionTitle(x, "Loaded response, normalised at 1 kHz"));
            k.Item().Height(250).Image(ReportCharts.Bode(series, ContentWidth, 250, yLabel: "dB re 1 kHz", showLegend: false)).FitArea();
        });
        col.Item().Row(row =>
        {
            row.Spacing(20);
            row.ConstantItem(210).Column(k =>
            {
                k.Spacing(6);
                k.Item().Element(x => SectionTitle(x, "Tone DNA"));
                var entries = Views.Select((v, i) => new RadarEntry(v.Dna, PickupColor(i), v.DnaSource == DnaSource.Estimated)).ToList();
                k.Item().Width(210).Height(210).Image(ReportCharts.Radar(entries, 210)).FitArea();
                if (Views.Any(v => v.DnaSource == DnaSource.Estimated))
                    k.Item().Text("Dashed: estimated by Pickup Lab from the measured response; not rated by the Tonefinder.")
                        .FontSize(7.5f).FontColor(Muted);
            });
            row.RelativeItem().Column(k =>
            {
                k.Spacing(6);
                k.Item().Element(x => SectionTitle(x, "Key figures"));
                k.Item().Element(CompareTable);
            });
        });
    });

    void Legend(IContainer container) => container.Row(row =>
    {
        row.Spacing(16);
        for (var i = 0; i < Views.Count; i++)
        {
            var (name, color) = (Views[i].Name, PickupColor(i));
            row.AutoItem().Row(r =>
            {
                r.Spacing(5);
                r.AutoItem().AlignMiddle().Width(8).Height(8).CornerRadius(4).Background(color);
                r.AutoItem().AlignMiddle().Text(name).FontSize(10.5f).Medium().FontColor(Ink);
            });
        }
    });

    void CompareTable(IContainer container)
    {
        MetricKey[] keys = [MetricKey.Resistance20C, MetricKey.InductanceH, MetricKey.CapacitancePf, MetricKey.SelfResonantHz,
                            MetricKey.LoadedResonantHz, MetricKey.LoadedResonantPeakDb, MetricKey.QLoaded];
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.RelativeColumn(2.2f);
                foreach (var _ in Views) c.RelativeColumn();
            });
            t.Cell().Text("");
            for (var i = 0; i < Views.Count; i++)
                t.Cell().PaddingBottom(5).PaddingRight(12).Text(Views[i].Name).FontSize(8.5f).SemiBold().FontColor(PickupColor(i)).ClampLines(1);
            void Line(string label, IEnumerable<string> values)
            {
                t.Cell().PaddingBottom(5).PaddingRight(12).Text(label).FontSize(9).FontColor(Muted);
                foreach (var s in values) t.Cell().PaddingBottom(5).PaddingRight(12).Text(s).FontSize(9.5f).FontColor(Ink).EnableFontFeature("tnum");
            }
            foreach (var k in keys)
            {
                var d = Metric.Def(k);
                Line(d.Label, Views.Select(v => d.Format(v.Primary.Metrics[k])));
            }
            foreach (var a in DnaAxes.All)
                Line(a.Label(), Views.Select(v => ((int)v.Dna[a]).ToString(CultureInfo.InvariantCulture)));
        });
    }

    // MARK: load model

    void LoadPage(IContainer container)
    {
        var l = Config.Load;
        var toneDown = l with { ToneKohm = RlcModel.ToneKnobToKohm(5, l.ToneKohm) };
        var inv = CultureInfo.InvariantCulture;
        var text = $"Modelled from each pickup's measured resistance, inductance and capacitance with {(int)l.CablePf} pF of cable, "
                 + $"{(int)l.VolumeKohm} kΩ volume and {(int)l.ToneKohm} kΩ tone pots, a {LoadParams.Microfarads(l.ToneCapNf)} µF tone capacitor "
                 + $"and a {(int)l.AmpInputKohm} kΩ amp input. Solid lines: tone on 10. Dashed: tone on 5.";
        var sims = new List<ReportSeries>();
        var peaks = new List<(string Name, string Color, string Ten, string Five)>();
        static string Peak(RlcModel.Result? r) => r is null ? "—" : $"{Fmt.Hz(r.PeakHz)}  {Fmt.Db(r.PeakDb)}";
        for (var i = 0; i < Views.Count; i++)
        {
            var v = Views[i];
            var c = v.Bench ?? v.Primary;
            var a = RlcModel.Simulate(c, l);
            var b = RlcModel.Simulate(c, toneDown);
            if (a is not null) sims.Add(new ReportSeries(v.Name, PickupColor(i), a.Points));
            if (b is not null) sims.Add(new ReportSeries(v.Name + " (tone 5)", PickupColor(i), b.Points, Dashed: true));
            peaks.Add((v.Name, PickupColor(i), Peak(a), Peak(b)));
        }

        container.Column(col =>
        {
            col.Spacing(14);
            col.Item().Element(c => PageTitle(c, "In a typical guitar"));
            col.Item().Text(text).FontSize(10).FontColor(Muted);
            col.Item().Element(Legend);
            col.Item().Height(300).Image(ReportCharts.Bode(sims, ContentWidth, 300, yLabel: "dB (modelled)", showLegend: false)).FitArea();
            col.Item().Table(t =>
            {
                t.ColumnsDefinition(c => { c.RelativeColumn(1.4f); c.RelativeColumn(); c.RelativeColumn(); });
                foreach (var h in new[] { "Pickup", "Peak, tone 10", "Peak, tone 5" })
                    t.Cell().PaddingBottom(5).PaddingRight(20).Text(h).FontSize(9).SemiBold().FontColor(Muted);
                foreach (var p in peaks)
                {
                    t.Cell().PaddingBottom(5).PaddingRight(20).Text(p.Name).FontSize(10).FontColor(p.Color);
                    t.Cell().PaddingBottom(5).PaddingRight(20).Text(p.Ten).FontSize(10).FontColor(Ink).EnableFontFeature("tnum");
                    t.Cell().PaddingBottom(5).PaddingRight(20).Text(p.Five).FontSize(10).FontColor(Ink).EnableFontFeature("tnum");
                }
            });
        });
    }

    // MARK: glossary

    void Glossary(IContainer container) => container.Column(col =>
    {
        col.Spacing(10);
        col.Item().Element(c => PageTitle(c, "Reading this report"));
        foreach (var (term, desc) in Terms)
            col.Item().Column(k =>
            {
                k.Spacing(2);
                k.Item().Text(term).FontSize(10.5f).SemiBold().FontColor(Ink);
                k.Item().Text(desc).FontSize(9.5f).FontColor(Muted);
            });
        SignOff(col);
    });

    public static readonly (string, string)[] Terms =
    [
        ("DC resistance", "Resistance of the coil, corrected to 20 °C. A rough guide to output and wire length, but it depends on wire gauge, so compare it alongside inductance."),
        ("Inductance (L)", "The main driver of output and of where the resonant peak sits. Higher inductance usually means more output, more mids and a lower, warmer peak."),
        ("Capacitance (C)", "The coil's own winding capacitance. Together with inductance it sets the natural resonance."),
        ("Resonant frequency", "The frequency where the response peaks. Unloaded is the pickup on its own. Loaded includes a cable and amp style load, and is closest to what you hear. A lower peak sounds warmer; a higher one sounds brighter and more open."),
        ("Peak (dB) and Q", "How tall and narrow the resonant peak is. A pronounced peak adds presence and bite; a flatter one sounds smoother."),
        ("In-guitar capture", "Measured with the pickup installed in the guitar, through its own pots and wiring. Always loaded, so no unloaded curve is shown."),
        ("Tone DNA", "Five 0–100 ratings from the Tonefinder analyser: Brightness, Clarity, Compression, Attack and Body. Where the Tonefinder left them blank, Pickup Lab estimates them from the measured response. Estimates are marked as such, drawn dashed, and are not Tonefinder ratings."),
        ("Test integrity", "Self-checks recorded by the analyser during the measurement, such as fit confidence and signal level."),
    ];

    // MARK: shared pieces

    static void PageTitle(IContainer c, string text) => c.Column(col =>
    {
        col.Spacing(6);
        col.Item().Text(text).FontFamily(Serif).FontSize(22).SemiBold().FontColor(Ink);
        col.Item().Width(40).Height(1.5f).Background(Gold);
    });

    static void SectionTitle(IContainer c, string text) =>
        c.Text(text.ToUpperInvariant()).FontSize(8.5f).Bold().LetterSpacing(1.2f / 8.5f).FontColor(Accent);

    static void SpecTable(IContainer container, IReadOnlyList<(string Label, string Value)> rows, int columns = 1)
    {
        var per = (int)Math.Ceiling(rows.Count / (double)columns);
        container.Row(row =>
        {
            row.Spacing(24);
            for (var col = 0; col < columns; col++)
            {
                var part = rows.Skip(col * per).Take(per).ToList();
                row.RelativeItem().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(1.2f); c.RelativeColumn(); });
                    foreach (var (label, value) in part)
                    {
                        t.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(2).PaddingRight(12).Text(label).FontSize(9).FontColor(Muted);
                        t.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(2)
                            .Text(value).FontSize(9.5f).Medium().FontColor(Ink).EnableFontFeature("tnum");
                    }
                });
            }
        });
    }
}
