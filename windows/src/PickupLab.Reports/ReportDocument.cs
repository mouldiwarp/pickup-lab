using System.Globalization;
using PickupLab.Core;
using SkiaSharp;
using static PickupLab.Reports.ReportStyle;

namespace PickupLab.Reports;

/// The printed report: port of ReportDocument.swift (same pages, layout and wording), drawn with SkiaSharp on white
/// paper with brand accents. Pages: cover, one per pickup, comparison (2+ pickups), the modelled guitar load, glossary.
/// The same drawing writes the PDF and the preview images.
public sealed class ReportDocument
{
    public ReportSpec Spec { get; }
    public IReadOnlyList<PickupView> Views { get; }
    public AppConfig Config { get; }
    /// Logo bytes (PNG, JPEG or WebP); null, or a format that can't be drawn, shows the company name instead.
    public byte[]? Logo { get; }
    /// Shared dB scale for measured responses (the library's), so pages match the app.
    public (double Lower, double Upper)? ResponseRange { get; }
    /// Quality Control pages: the reference every other report pickup is checked against (Spec.QcReferenceId).
    public PickupView? QcReference { get; }
    /// A batch pickup's report: its result in the batch, used instead of `QcReference`.
    public QcSheet? BatchSheet { get; }

    /// What one Quality Control page shows. `ReferenceCurve` is null when the reference's curve is gone; the page then
    /// plots the sample alone.
    public sealed record QcSheet(string ReferenceName, string ReferenceNote, List<Curves.Point>? ReferenceCurve, bool ReferenceInGuitar,
                                 PickupView Unit, Capture Capture, QcResult Result, int Index, string TolerancesNote);

    readonly float _pageWidth, _pageHeight;
    float ContentWidth => _pageWidth - 2 * SideMargin;

    const float SideMargin = 40, HeaderHeight = 3, ContentTop = 28, ContentBottom = 8;

    public ReportDocument(ReportSpec spec, IReadOnlyList<PickupView> views, AppConfig config, byte[]? logo = null,
                          (double Lower, double Upper)? responseRange = null, PickupView? qcReference = null,
                          QcSheet? batchSheet = null)
    {
        BatchSheet = batchSheet;
        QcReference = qcReference;
        Spec = spec;
        Views = views;
        Config = config;
        Logo = logo;
        ResponseRange = responseRange;
        var (w, h) = config.Paper.Size();
        (_pageWidth, _pageHeight) = ((float)w, (float)h);
    }

    // MARK: pages

    /// One section's page: blocks from the top, with space between them, and optionally one block kept at the foot
    /// (the sign-off). A section that doesn't fit runs on to further pages.
    sealed record Section(List<Block> Items, float Spacing, Block? Foot = null);

    /// One printed page: blocks with their tops, and the page's foot block.
    sealed record Page(List<(Block Block, float Y)> Placed, (Block Block, float Y)? Foot);

    List<Func<Section>> Sections()
    {
        var pages = new List<Func<Section>>();
        if (Spec.Sections.Cover) pages.Add(Cover);
        if (Spec.Sections.PerPickup)
            for (var i = 0; i < Views.Count; i++) { var idx = i; pages.Add(() => PickupPage(Views[idx], idx)); }
        if (Spec.Sections.Comparison && Views.Count > 1)
        {
            pages.Add(Comparison);
            // More pickups than fit beside the radar: the key figures get a page of their own.
            if (SplitComparison) pages.Add(ComparisonFigures);
        }
        if (Spec.Sections.QualityControl)
            foreach (var sheet in QcSheets) pages.Add(() => QcPage(sheet));
        if (Spec.Sections.LoadModel) pages.Add(LoadPage);
        if (Spec.Sections.Glossary) pages.Add(Glossary);
        return pages;
    }

    /// True when the spec's sections produce no page at all.
    public bool IsEmpty => Sections().Count == 0;

    float FooterHeight => 0.5f + 16 + new Text("0", Small).Height(100) + 16;
    /// The pickup page's response chart is shorter on Letter (50 pt shorter than A4), so the page keeps room to spare
    /// with Segoe UI, whose lines are taller than the Mac's fonts.
    float PickupChartHeight => _pageHeight < 800 ? 210 : 250;
    /// Size of the compact Tone DNA radar on pickup pages.
    const float SmallRadarWidth = 160, SmallRadarHeight = 130;
    float BodyTop => HeaderHeight + ContentTop;
    float BodyBottom => _pageHeight - FooterHeight - ContentBottom;

    /// Lays the sections out on pages. Text that doesn't fit runs on to the next page; any other block that doesn't
    /// fit moves there whole (and one taller than a whole page is cut off at its foot).
    List<Page> Paginate()
    {
        var pages = new List<Page>();
        var width = ContentWidth;
        foreach (var make in Sections())
        {
            var section = make();
            var placed = new List<(Block, float)>();
            var y = BodyTop;
            var queue = new Queue<Block>(section.Items);
            while (queue.TryDequeue(out var block))
            {
                var h = block.Height(width);
                if (y + h > BodyBottom)
                {
                    // Text runs on to the next page; anything else moves there whole.
                    if (block.Split(width, BodyBottom - y) is { } parts)
                    {
                        placed.Add((parts.First, y));
                        pages.Add(new Page(placed, null));
                        (placed, y) = ([], BodyTop);
                        queue = new Queue<Block>([parts.Next, .. queue]);
                        continue;
                    }
                    if (placed.Count > 0)
                    {
                        pages.Add(new Page(placed, null));
                        (placed, y) = ([], BodyTop);
                        if (y + h > BodyBottom && block.Split(width, BodyBottom - y) is not null)
                        {
                            queue = new Queue<Block>([block, .. queue]);
                            continue;
                        }
                    }
                }
                placed.Add((block, y));
                y += h + section.Spacing;
            }
            (Block, float)? foot = null;
            if (section.Foot is { } f)
            {
                var h = f.Height(width);
                if (placed.Count > 0 && y - section.Spacing + h > BodyBottom)
                {
                    pages.Add(new Page(placed, null));
                    placed = [];
                }
                foot = (f, BodyBottom - h);
            }
            pages.Add(new Page(placed, foot));
        }
        return pages;
    }

    void DrawPage(SKCanvas canvas, Page page, int number, int total)
    {
        canvas.Clear(SKColors.White);
        using (var gold = new SKPaint { Color = SKColor.Parse(Gold) })
            canvas.DrawRect(0, 0, _pageWidth, HeaderHeight, gold);

        canvas.Save();
        canvas.ClipRect(SKRect.Create(0, BodyTop, _pageWidth, BodyBottom - BodyTop));
        foreach (var (block, y) in page.Placed) block.Draw(canvas, SideMargin, y, ContentWidth);
        if (page.Foot is { } foot) foot.Block.Draw(canvas, SideMargin, foot.Y, ContentWidth);
        canvas.Restore();

        var footer = new Column(0,
            new Box(0.5f, Rule),
            new Frame(new Row(8, VAlign.Top,
                (new Sizing.Relative(), new Text(FooterText, Small, maxLines: 1)),
                (new Sizing.Auto(), new Text($"{number} / {total}", Small)))) { Top = 16, Bottom = 16 });
        footer.Draw(canvas, SideMargin, _pageHeight - FooterHeight, ContentWidth);
    }

    static TextStyle Small => Sans(8, Muted);

    public string FooterText =>
        string.Join("  ·  ", new[] { Config.CompanyName, Config.ReportFooter, Spec.Serial.Length == 0 ? "" : $"Serial {Spec.Serial}" }
            .Where(s => s.Length > 0));

    // MARK: output

    /// Writes the PDF.
    public void GeneratePdf(string path)
    {
        var pages = Paginate();
        using var stream = File.Create(path);
        var metadata = new SKDocumentPdfMetadata
        {
            Title = Spec.Title,
            Author = Config.CompanyName.Length > 0 ? Config.CompanyName : "Pickup Lab",
            Creator = "Pickup Lab",
            Producer = "Pickup Lab",
            Creation = DateTime.Now,
            Modified = DateTime.Now,
            RasterDpi = 300,
            EncodingQuality = 101,
        };
        using var doc = SKDocument.CreatePdf(stream, metadata);
        for (var i = 0; i < pages.Count; i++)
        {
            var canvas = doc.BeginPage(_pageWidth, _pageHeight);
            DrawPage(canvas, pages[i], i + 1, pages.Count);
            doc.EndPage();
        }
        doc.Close();
    }

    /// The pages as PNG images at the given resolution, for the on-screen preview.
    public IReadOnlyList<byte[]> GenerateImages(int dpi)
    {
        var pages = Paginate();
        var scale = dpi / 72f;
        var images = new List<byte[]>();
        for (var i = 0; i < pages.Count; i++)
        {
            using var bitmap = new SKBitmap((int)Math.Ceiling(_pageWidth * scale), (int)Math.Ceiling(_pageHeight * scale));
            using var canvas = new SKCanvas(bitmap);
            canvas.Scale(scale);
            DrawPage(canvas, pages[i], i + 1, pages.Count);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            images.Add(data.ToArray());
        }
        return images;
    }

    // MARK: cover

    Section Cover()
    {
        Block brand;
        if (Logo is { Length: > 0 } bytes && Picture.TryDecode(bytes, 300, 150) is { } logo) brand = new Center(logo);
        else if (Config.CompanyName.Length > 0)
            brand = new Text(Config.CompanyName.ToUpperInvariant(), Serif(30, Gold).Light with { LetterSpacing = 6f / 30 }, HAlign.Center);
        else brand = new Gap(0);
        var banner = new Frame(new Column(14,
            brand,
            new Center(new Box(1.5f, Gold, 60)),
            new Text(Spec.Title, Serif(20, OffWhite), HAlign.Center)))
        {
            Background = CoverBackground, FixedHeight = 330, Fill = true, VAlign = VAlign.Middle,
        }.Pad(30);

        var rows = new (string, string)[]
        {
            ("Prepared for", Spec.Customer), ("Build", Spec.Build), ("Guitar", Spec.Guitar), ("Serial", Spec.Serial),
            ("Date", Fmt.Day(Spec.CreatedAt)), ("Pickups", string.Join(", ", Views.Select(v => v.Name))),
        }.Where(r => r.Item2.Length > 0).ToList();
        var table = new Table([new Sizing.Fixed(110), new Sizing.Relative()],
            rows.Select(r => new Block[]
            {
                new Frame(new Text(r.Item1.ToUpperInvariant(), Sans(8.5f, Muted).SemiBold with { LetterSpacing = 1f / 8.5f }))
                    { Bottom = 9, Right = 26, VAlign = VAlign.Bottom },
                new Frame(new Text(r.Item2, Sans(12))) { Bottom = 9 },
            }).ToList());
        Block? voicing = Spec.Voicing.Length > 0
            ? new Column(6, SectionTitle("Voicing"), new Text(Spec.Voicing, Sans(11) with { LineHeight = 1.3f }))
            : null;
        var body = new Frame(new Column(18, table, voicing)) { Top = 28 };
        return new Section([banner, body], 0, SignOff());
    }

    Block? SignOff() => Config.ReportSignOff.Length == 0
        ? null
        : new Text(Config.ReportSignOff, Serif(11, Muted) with { Italic = true });

    // MARK: per pickup

    Section PickupPage(PickupView v, int i)
    {
        var c = v.Bench ?? v.Primary;
        var color = PickupColor(i);
        var items = new List<Block>();

        var title = new List<(Sizing, Block)>
        {
            (new Sizing.Auto(), new Box(10, color, 10, cornerRadius: 5)),
            (new Sizing.Auto(), new Text(v.Name, Serif(22).SemiBold)),
        };
        if (v.HasInGuitar && !v.HasBench) title.Add((new Sizing.Auto(), InGuitarBadge()));
        title.Add((new Sizing.Relative(), new Text(Fmt.Day(c.SortDate), Sans(10, Muted), HAlign.Right)));
        items.Add(new Row(8, VAlign.Middle, title.ToArray()));

        var sub = new[] { v.Field("pickupType"), v.Field("position"), v.Pickup.Maker, v.Pickup.Model }.Where(s => s.Length > 0).ToList();
        if (sub.Count > 0) items.Add(new Frame(new Text(string.Join(" · ", sub), Sans(11, Muted))) { Top = -6 });

        items.Add(new Column(6, SectionTitle("Frequency response"),
            Picture.Png(ReportCharts.Bode(PrintSeries(v, color), ContentWidth, PickupChartHeight, showLegend: true, yDomain: ResponseRange,
                fMin: Library.PickupChartMinHz), PickupChartHeight)));
        items.Add(new Column(6, SectionTitle("Key figures"), KeyFigures(v)));
        items.Add(new Column(6, SectionTitle("Other measurements"), SpecTable(MeasurementRows(v), columns: 2)));

        var rows = v.VisibleFields.Where(f => f.Value.Length > 0).Select(f => (f.Label, f.Value)).ToList();
        if (v.Pickup.Serial.Length > 0) rows.Add(("Serial", v.Pickup.Serial));
        if (Spec.Sections.ToneDna)
        {
            var estimated = v.DnaSource == DnaSource.Estimated;
            items.Add(new Row(18,
                (new Sizing.Relative(), new Column(6, SectionTitle("Construction"), SpecTable(rows))),
                (new Sizing.Fixed(SmallRadarWidth), new Column(4,
                    SectionTitle("Tone DNA" + (estimated ? " (estimated)" : "")),
                    Picture.Png(ReportCharts.Radar([new RadarEntry(v.Dna, color, estimated)], SmallRadarWidth, SmallRadarHeight, compact: true), SmallRadarHeight, SmallRadarWidth),
                    new Text(estimated
                            ? "Estimated by Pickup Lab from the measured response; not rated by the Tonefinder."
                            : "Rated by the Tonefinder analyser.",
                        Sans(7, Muted))))));
        }
        else items.Add(new Column(6, SectionTitle("Construction"), SpecTable(rows, columns: 2)));
        if (v.Pickup.Notes.Length > 0) items.Add(new Text(v.Pickup.Notes, Sans(10)));
        return new Section(items, 14);
    }

    static Block InGuitarBadge() =>
        new Frame(new Text("IN GUITAR · LOADED", Sans(9, ReportStyle.InGuitar).Bold))
        {
            Background = ReportStyle.InGuitar, BackgroundOpacity = 0.2f, CornerRadius = 3,
        }.Pad(5, 2);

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
    static Block KeyFigures(PickupView view)
    {
        var cols = new List<(string Title, double? Hz, double? Db, double? Q)>();
        if (view.Bench is { } b)
        {
            cols.Add(("Unloaded", b.Metrics.SelfResonantHz, b.Metrics.SelfResonantPeakDb, b.Metrics.QUnloaded));
            cols.Add(("Loaded", b.Metrics.LoadedResonantHz, b.Metrics.LoadedResonantPeakDb, b.Metrics.QLoaded));
        }
        if (view.InGuitar is { } g) cols.Add(("In guitar", g.Metrics.LoadedResonantHz, g.Metrics.LoadedResonantPeakDb, g.Metrics.QLoaded));
        var m = (view.Bench ?? view.Primary).Metrics;

        Block? table = null;
        if (cols.Count > 0)
        {
            var sizing = new List<Sizing> { new Sizing.Fixed(100) };
            sizing.AddRange(cols.Select(_ => new Sizing.Fixed(100)));
            sizing.Add(new Sizing.Relative());
            var rows = new List<Block[]>();
            var head = new List<Block> { Empty() };
            head.AddRange(cols.Select(c => new Frame(new Text(c.Title.ToUpperInvariant(), Sans(8, Muted).Bold with { LetterSpacing = 1f / 8 })) { Bottom = 4 }));
            head.Add(Empty());
            rows.Add(head.ToArray());
            void Line(string label, IEnumerable<string> values)
            {
                var row = new List<Block> { RuleCell(new Text(label, Sans(9, Muted))) };
                row.AddRange(values.Select(s => RuleCell(new Text(s, Sans(10).Medium))));
                row.Add(RuleCell(Empty()));
                rows.Add(row.ToArray());
            }
            Line("Resonant peak", cols.Select(c => KeyFmt(MetricKey.LoadedResonantHz, c.Hz)));
            Line("Peak boost", cols.Select(c => KeyFmt(MetricKey.LoadedResonantPeakDb, c.Db)));
            Line("Q", cols.Select(c => KeyFmt(MetricKey.QLoaded, c.Q)));
            table = new Table(sizing.ToArray(), rows);
        }
        var figures = new List<(Sizing, Block)>
        {
            (new Sizing.Auto(), Figure("DC resistance", KeyFmt(MetricKey.Resistance, m.Resistance))),
        };
        if (m.Resistance20C is not null) figures.Add((new Sizing.Auto(), Figure("DC at 20 °C", KeyFmt(MetricKey.Resistance20C, m.Resistance20C))));
        figures.Add((new Sizing.Auto(), Figure("Inductance", KeyFmt(MetricKey.InductanceH, m.InductanceH))));
        return new Column(8, table, new Row(22, figures.ToArray()));
    }

    static Block Empty() => new Text("", Sans(10));

    static Frame RuleCell(Block b) => new(b) { RuleTop = (0.5f, Rule), Top = 3, Bottom = 3, Fill = true };

    static Block Figure(string label, string value) => new Column(1,
        new Text(label.ToUpperInvariant(), Sans(7.5f, Muted).SemiBold with { LetterSpacing = 1f / 7.5f }),
        new Text(value, Sans(11).SemiBold));

    // MARK: quality control

    const string PassColor = "#3F8F48", FailColor = "#C0574E", WarnColor = "#B07A10";

    /// Each report pickup other than the reference, checked against it.
    List<QcSheet> QcSheets
    {
        get
        {
            if (BatchSheet is { } b) return [b];
            if (QcReference is not { } r) return [];
            return Views.Select((v, i) => (v, i)).Where(p => p.v.Id != r.Id).Select(p =>
            {
                var (rc, uc) = QualityControl.Captures(r, p.v);
                return new QcSheet(r.Name, Setup(rc), Curves.Points(rc.Data, CurveKind.Loaded), rc.InGuitar, p.v, uc,
                    QualityControl.Compare(rc, uc, QcTolerances), p.i, TolerancesSetBy(Config));
            }).ToList();
        }
    }

    internal static string TolerancesSetBy(AppConfig config) =>
        $"Tolerances were set by {(config.CompanyName.Length > 0 ? config.CompanyName : "the maker")}";

    static string Setup(Capture c) => $"{(c.InGuitar ? "in guitar" : "bench")}, measured {Fmt.Day(c.SortDate)}";

    IReadOnlyList<QcTolerance> QcTolerances => Spec.QcTolerances ?? [.. QualityControl.DefaultTolerances];

    Section QcPage(QcSheet s)
    {
        var r = s.Result;
        var (word, tint) = r.Verdict switch
        {
            QcVerdict.Pass => ("PASS", PassColor),
            QcVerdict.Fail => ("FAIL", FailColor),
            _ => ("INCOMPLETE", WarnColor),
        };
        Block[] Who(string label, string name, string dot, string note) =>
        [
            new Frame(new Text(label, Sans(8.5f, Muted).SemiBold with { LetterSpacing = 1f / 8.5f })) { Right = 14, Bottom = 5, VAlign = VAlign.Middle },
            new Frame(new Row(6, VAlign.Middle,
                (new Sizing.Auto(), new Box(9, dot, 9, cornerRadius: 4.5f)),
                (new Sizing.Auto(), new Text(name, Sans(13).SemiBold)))) { Right = 14, Bottom = 5 },
            new Frame(new Text(note, Sans(9.5f, Muted))) { Bottom = 5, VAlign = VAlign.Middle },
        ];
        var who = new Table([new Sizing.Fixed(80), new Sizing.Relative(1.2f), new Sizing.Relative()],
            [Who("SAMPLE", s.Unit.Name, PickupColor(s.Index), Setup(s.Capture)), Who("REFERENCE", s.ReferenceName, Muted, s.ReferenceNote)]);

        Block? mixed = r.MixedSetups
            ? new Text("One capture is on the bench and the other in a guitar, so the two are not like for like.", Sans(9, WarnColor))
            : null;
        var verdict = new Frame(new Row(16, VAlign.Middle,
            (new Sizing.Auto(), new Column(1,
                new Text("QUALITY GLOBAL RESULT", Sans(7.5f, Muted).SemiBold with { LetterSpacing = 1f / 7.5f }),
                new Text(word, Sans(24, tint).Bold with { LetterSpacing = 2f / 24 }))),
            (new Sizing.Relative(), new Column(3,
                new Text($"{r.Passed} of {r.Checked} checked parameters within tolerance", Sans(11)), mixed))))
        {
            Border = (1.2f, tint), CornerRadius = 6, Fill = true,
        }.Pad(12);

        var series = new List<ReportSeries>();
        if (s.ReferenceCurve is { } curve) series.Add(new(s.ReferenceName + " (reference)", Muted, curve, Dashed: true));
        series.Add(new(s.Unit.Name, PickupColor(s.Index), Curves.Points(s.Capture.Data, CurveKind.Loaded)));
        var chartHeight = _pageHeight < 800 ? 150f : 190f;
        return new Section(
        [
            PageTitle("Quality Control"),
            who,
            verdict,
            new Column(6, SectionTitle("Parameters"), QcTable(r)),
            new Column(6, SectionTitle(s.Capture.InGuitar || s.ReferenceInGuitar ? "Response (loaded / in guitar)" : "Loaded response"),
                Picture.Png(ReportCharts.Bode(series, ContentWidth, chartHeight, showLegend: true, yDomain: ResponseRange,
                    fMin: Library.PickupChartMinHz), chartHeight)),
            new Text("Deviation is the sample value minus the reference value, with its percentage of the reference. "
                     + s.TolerancesNote + (r.Rows.Any(x => x.Tolerance is null) ? "; parameters without one are shown for information." : "."), Sans(8, Muted)),
        ], 14);
    }

    static Block QcTable(QcResult r)
    {
        static Block Cell(Block b) => new Frame(b) { RuleTop = (0.5f, Rule), Top = 3, Bottom = 3, Right = 14, Fill = true };
        var rows = new List<Block[]>
        {
            new[] { "Parameter", "Reference", "Tolerance", "Sample", "Deviation", "Acceptance" }
                .Select(h => (Block)new Frame(new Text(h.ToUpperInvariant(), Sans(7.5f, Muted).SemiBold with { LetterSpacing = 0.8f / 7.5f }))
                    { Bottom = 3, Right = 14 }).ToArray(),
        };
        foreach (var row in r.Rows)
        {
            var d = Metric.Def(row.Metric);
            var on = row.Tolerance is not null;
            var (word, tint) = row.Status switch
            {
                QcStatus.Pass => ("PASS", PassColor),
                QcStatus.Fail => ("FAIL", FailColor),
                QcStatus.Missing => ("No data", WarnColor),
                _ => ("—", Muted),
            };
            var ink = on ? Ink : Muted;
            rows.Add(
            [
                Cell(new Text(QualityControl.Label(row.Metric), Sans(9, ink))),
                Cell(new Text(d.Format(row.Reference), Sans(9.5f, ink))),
                Cell(new Text(row.Tolerance is { } t ? QualityControl.ToleranceText(t) : "not checked", Sans(9.5f, ink))),
                Cell(new Text(d.Format(row.Measured), Sans(9.5f, ink))),
                Cell(new Text(QualityControl.DeviationText(row), Sans(9.5f, row.Status == QcStatus.Fail ? FailColor : ink))),
                Cell(new Text(word, Sans(9.5f, tint).SemiBold)),
            ]);
        }
        return new Table([new Sizing.Relative(1.6f), new Sizing.Relative(), new Sizing.Relative(0.9f), new Sizing.Relative(),
                          new Sizing.Relative(1.4f), new Sizing.Relative(1.0f)], rows);
    }

    // MARK: comparison

    /// Up to four pickups fit one comparison page; more (up to ten) split it over two.
    bool SplitComparison => Views.Count > 4;

    /// The capture whose curve the comparison plots: the bench capture when it has that curve, else the primary.
    /// Null when the pickup has no such curve (an in-guitar capture has no unloaded response).
    static Capture? ComparisonCapture(PickupView v, CurveKind kind)
    {
        bool Has(Capture c) => kind == CurveKind.Loaded ? c.HasLoaded : c.HasUnloaded;
        if (v.Bench is { } b && Has(b)) return b;
        return Has(v.Primary) ? v.Primary : null;
    }

    Section Comparison()
    {
        var kind = Spec.Sections.ComparisonUnloaded ? CurveKind.Unloaded : CurveKind.Loaded;
        var series = new List<ReportSeries>();
        var missing = new List<string>();
        for (var i = 0; i < Views.Count; i++)
        {
            var v = Views[i];
            if (ComparisonCapture(v, kind) is not { } c) { missing.Add(v.Name); continue; }
            var refDb = Curves.Sample(c.Data.Freq, kind == CurveKind.Loaded ? c.Data.Loaded : c.Data.Unloaded, 1000) ?? 0;
            series.Add(new ReportSeries(v.Name, PickupColor(i),
                Curves.Points(c.Data, kind).Select(p => new Curves.Point(p.F, p.Db - refDb)).ToList(), Dashed: c.InGuitar));
        }
        var entries = Views.Select((v, i) => new RadarEntry(v.Dna, PickupColor(i), v.DnaSource == DnaSource.Estimated)).ToList();
        Block? estimatedNote = Views.Any(v => v.DnaSource == DnaSource.Estimated)
            ? new Text("Dashed: estimated by Pickup Lab from the measured response; not rated by the Tonefinder.", Sans(7.5f, Muted))
            : null;
        Block? missingNote = missing.Count > 0
            ? new Text($"Not shown: {string.Join(", ", missing)}, measured only in the guitar, so there is no unloaded curve.", Sans(7.5f, Muted))
            : null;
        var labelPeaks = series.Count <= MaxComparisonPeakLabels;
        Block? peaksNote = labelPeaks ? null
            : new Text($"With more than {MaxComparisonPeakLabels} pickups the peaks aren't labelled here: see the key figures.", Sans(7.5f, Muted));
        var radar = new Column(6, SectionTitle("Tone DNA"), Picture.Png(ReportCharts.Radar(entries, 210, 170), 170, 210), estimatedNote);
        return new Section(
        [
            PageTitle("Comparison"),
            Legend(),
            new Column(6, SectionTitle(kind == CurveKind.Unloaded ? "Unloaded response, normalised at 1 kHz" : "Loaded response, normalised at 1 kHz"),
                Picture.Png(ReportCharts.Bode(series, ContentWidth, 250, yLabel: "dB re 1 kHz", showLegend: false, peakLabels: labelPeaks), 250),
                missingNote, peaksNote),
            SplitComparison
                ? new Row(20, (new Sizing.Fixed(210), radar))
                : new Row(20,
                    (new Sizing.Fixed(210), radar),
                    (new Sizing.Relative(), new Column(6, SectionTitle("Key figures"), CompareTable()))),
        ], 16);
    }

    /// Above this many curves the comparison chart's peak labels pile up unreadably, so it leaves them off.
    public const int MaxComparisonPeakLabels = 5;

    Section ComparisonFigures() => new([PageTitle("Comparison: key figures"), CompareTable()], 16);

    /// Pickup names with their colours, five to a line.
    // Five to a line. A full line gives each name an equal share, so a long one is cut short instead of running off
    // the page (as on the Mac); a short legend keeps its names whole.
    Block Legend()
    {
        var shared = Views.Count >= 5;
        Sizing Size() => shared ? new Sizing.Relative() : new Sizing.Auto();
        return new Column(5, Views.Select((v, i) => (v, i)).Chunk(5).Select(line => (Block?)new Row(16, line.Select(x => (Size(), (Block)new Row(5, VAlign.Middle,
            (new Sizing.Auto(), new Box(8, PickupColor(x.i), 8, cornerRadius: 4)),
            (Size(), new Text(x.v.Name, Sans(10.5f).Medium, maxLines: 2))))).Concat(Enumerable.Range(0, shared ? 5 - line.Length : 0)
            .Select(_ => (Size(), Empty()))).ToArray())).ToArray());
    }

    /// Pickups per key-figures table: more than this and the names and row labels no longer fit, so the table
    /// carries on in another block underneath.
    public const int CompareTableColumns = 5;

    Block CompareTable() => new Column(18, Views.Select((v, i) => (v, i)).Chunk(CompareTableColumns)
        .Select(chunk => (Block?)CompareTable(chunk)).ToArray());

    Block CompareTable(IReadOnlyList<(PickupView V, int I)> chunk)
    {
        MetricKey[] keys = [MetricKey.Resistance20C, MetricKey.InductanceH, MetricKey.CapacitancePf, MetricKey.SelfResonantHz,
                            MetricKey.LoadedResonantHz, MetricKey.LoadedResonantPeakDb, MetricKey.QLoaded];
        static Block Cell(Block b) => new Frame(b) { Bottom = 5, Right = 12 };
        var sizing = new List<Sizing> { new Sizing.Relative(1.6f) };
        sizing.AddRange(chunk.Select(_ => new Sizing.Relative()));
        // A short last block keeps the full blocks' column widths.
        for (var n = chunk.Count; n < CompareTableColumns && Views.Count > CompareTableColumns; n++) sizing.Add(new Sizing.Relative());
        var rows = new List<Block[]>();
        var head = new List<Block> { Empty() };
        head.AddRange(chunk.Select(x => Cell(new Text(x.V.Name, Sans(8.5f, PickupColor(x.I)).SemiBold, maxLines: 2))));
        while (head.Count < sizing.Count) head.Add(Empty());
        rows.Add(head.ToArray());
        void Line(string label, IEnumerable<string> values)
        {
            var row = new List<Block> { Cell(new Text(label, Sans(9, Muted))) };
            row.AddRange(values.Select(s => Cell(new Text(s, Sans(9.5f)))));
            while (row.Count < sizing.Count) row.Add(Empty());
            rows.Add(row.ToArray());
        }
        foreach (var k in keys)
        {
            var d = Metric.Def(k);
            Line(d.Label, chunk.Select(x => d.Format(x.V.Primary.Metrics[k])));
        }
        foreach (var a in DnaAxes.All)
            Line(a.Label(), chunk.Select(x => ((int)x.V.Dna[a]).ToString(CultureInfo.InvariantCulture)));
        return new Table(sizing.ToArray(), rows);
    }

    // MARK: load model

    Section LoadPage()
    {
        var l = Config.Load;
        var toneDown = l with { ToneKohm = RlcModel.ToneKnobToKohm(5, l.ToneKohm) };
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

        static Block Cell(Block b) => new Frame(b) { Bottom = 5, Right = 20 };
        var rows = new List<Block[]>
        {
            new[] { "Pickup", "Peak, tone 10", "Peak, tone 5" }.Select(h => Cell(new Text(h, Sans(9, Muted).SemiBold))).ToArray(),
        };
        rows.AddRange(peaks.Select(p => new[]
        {
            Cell(new Text(p.Name, Sans(10, p.Color))), Cell(new Text(p.Ten, Sans(10))), Cell(new Text(p.Five, Sans(10))),
        }));
        return new Section(
        [
            PageTitle("In a typical guitar"),
            new Text(text, Sans(10, Muted)),
            Legend(),
            Picture.Png(ReportCharts.Bode(sims, ContentWidth, 300, yLabel: "dB (modelled)", showLegend: false), 300),
            new Table([new Sizing.Relative(1.4f), new Sizing.Relative(), new Sizing.Relative()], rows),
        ], 14);
    }

    // MARK: glossary

    Section Glossary()
    {
        var items = new List<Block> { PageTitle("Reading this report") };
        items.AddRange(Terms.Select(t => new Column(2, new Text(t.Item1, Sans(10.5f).SemiBold), new Text(t.Item2, Sans(9.5f, Muted)))));
        return new Section(items, 10, SignOff());
    }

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

    static TextStyle Sans(float size, string color = Ink) => new(ReportStyle.Sans, size, Color: color);
    static TextStyle Serif(float size, string color = Ink) => new(ReportStyle.Serif, size, Color: color);

    static Block PageTitle(string text) => new Column(6, new Text(text, Serif(22).SemiBold), new Box(1.5f, Gold, 40));

    static Block SectionTitle(string text) =>
        new Text(text.ToUpperInvariant(), Sans(8.5f, Accent).Bold with { LetterSpacing = 1.2f / 8.5f });

    static Block SpecTable(IReadOnlyList<(string Label, string Value)> rows, int columns = 1)
    {
        var per = (int)Math.Ceiling(rows.Count / (double)columns);
        var tables = new List<(Sizing, Block)>();
        for (var col = 0; col < columns; col++)
        {
            var part = rows.Skip(col * per).Take(per).ToList();
            tables.Add((new Sizing.Relative(), new Table([new Sizing.Relative(1.2f), new Sizing.Relative()],
                part.Select(r => new Block[]
                {
                    new Frame(new Text(r.Label, Sans(9, Muted))) { RuleBottom = (0.5f, Rule), Top = 2, Bottom = 2, Right = 12, Fill = true },
                    new Frame(new Text(r.Value, Sans(9.5f).Medium)) { RuleBottom = (0.5f, Rule), Top = 2, Bottom = 2, Fill = true },
                }).ToList())));
        }
        return new Row(24, tables.ToArray());
    }
}
