using PickupLab.Core;
using SkiaSharp;
using static PickupLab.Reports.ReportDocument;
using static PickupLab.Reports.ReportStyle;

namespace PickupLab.Reports;

/// Box labels on sheets (LabelPages.swift). The page has the sheet's own size.
public sealed class LabelSheetDocument(IReadOnlyList<PickupLabel> labels, LabelLayout layout, byte[]? logo, string company = "")
    : PrintedDocument("Labels", company, layout.Sheet.Paper)
{
    const float Mm = 72 / 25.4f;
    public override int PageCount => layout.PageCount(labels.Count);

    protected override void DrawPage(SKCanvas canvas, int page)
    {
        canvas.Clear(SKColors.White);
        var s = layout.Sheet;
        float w = (float)s.Width * Mm, h = (float)s.Height * Mm;
        using var line = new SKPaint { Color = SKColor.Parse(Muted), Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f, IsAntialias = true };
        for (var place = 0; place < s.PerPage; place++)
        {
            var at = s.Position(place);
            var box = SKRect.Create((float)(at.X + layout.OffsetX) * Mm, (float)(at.Y + layout.OffsetY) * Mm, w, h);
            if (layout.Label(page, place, labels.Count) is { } i)
            {
                canvas.Save();
                canvas.ClipRect(box);
                DrawLabel(canvas, labels[i], box);
                canvas.Restore();
            }
            if (layout.Outlines) canvas.DrawRect(box, line);
        }
    }

    sealed record Line(string Text, TextStyle Style, float Gap, int Rows = 1);

    /// Words on the left as large as they fit, the QR code on the right.
    void DrawLabel(SKCanvas canvas, PickupLabel label, SKRect box)
    {
        // Labels an inch tall can't spare a wide border.
        var pad = (box.Height < 90 ? 2.5f : 4) * Mm;
        var qr = Math.Min(box.Height - 2 * pad, box.Width * 0.38f);
        var width = box.Width - 2 * pad - qr - 3 * Mm;
        var room = box.Height - 2 * pad;
        // The largest text that fits, from 1.7 times normal down to 0.6.
        Block words = Words(label, width, 0.6f).Block;
        for (var step = 34; step > 12; step--)
        {
            var (block, fits) = Words(label, width, step / 20f);
            if (!fits || block.Height(width) > room) continue;
            words = block;
            break;
        }
        words.Draw(canvas, box.Left + pad, box.Top + pad + Math.Max(0, (room - words.Height(width)) / 2), width);
        new QrBlock(label.QrText, qr).Draw(canvas, box.Right - pad - qr, box.Top + (box.Height - qr) / 2, qr);
    }

    (Block Block, bool Fits) Words(PickupLabel label, float width, float s)
    {
        var picture = LogoOrNull(logo, width, 18 * s);
        var lines = new List<Line>();
        void Add(string? t, TextStyle style, float gap = 0, int rows = 1)
        {
            if (!string.IsNullOrEmpty(t)) lines.Add(new(t, style.WithSize(style.Size * s), lines.Count == 0 && picture is null ? 0 : gap * s, rows));
        }
        if (picture is null) Add(label.Company.ToUpperInvariant(), Sans(6.5f, Accent).Bold);
        Add(label.Title, Sans(8.5f).SemiBold, 2, 2);
        Add("SERIAL", Sans(5, Muted).SemiBold, 2);
        Add(label.Serial, Sans(11).Bold);
        Add(string.Join("  ·  ", new[] { label.Resistance, label.Inductance }.OfType<string>()), Sans(7), 2);
        Add(label.LoadedPeak is { } p ? "Loaded peak " + p : null, Sans(7));
        Add(label.Date.Length == 0 ? null : "Measured " + label.Date, Sans(6, Muted));
        var fits = lines.All(l => WidthOf(l.Text, l.Style) <= width * l.Rows * (l.Rows > 1 ? 0.9f : 1));
        Block Draw(Line l) => new Frame(l.Rows > 1 ? new Text(l.Text, l.Style, maxLines: l.Rows) : Fitted(l.Text, l.Style, width)) { Top = l.Gap };
        return (new Column(0, new Block?[] { picture }.Concat(lines.Select(Draw))), fits);
    }
}

/// Measurement certificates: one page for each pickup, to go in its box.
public sealed class CertificateDocument(IReadOnlyList<PickupLabel> labels, AppConfig config, byte[]? logo, (double Lower, double Upper)? range, bool construction)
    : PrintedDocument("Measurement certificates", config.CompanyName, config.Paper)
{
    public override int PageCount => labels.Count;

    protected override void DrawPage(SKCanvas canvas, int page)
    {
        var label = labels[page];
        var v = label.View;
        // Each certificate goes in its own box, so it isn't numbered within the file.
        DrawFrame(canvas, Joined(config.CompanyName, config.ReportFooter, $"Serial {label.Serial}"), "");

        Block[] Fact(string k, string value) =>
        [
            new Frame(new Text(k.ToUpperInvariant(), Sans(8.5f, Muted).SemiBold with { LetterSpacing = 1f / 8.5f })) { Bottom = 7, VAlign = VAlign.Bottom },
            new Frame(new Text(value, Sans(12))) { Bottom = 7 },
        ];
        var chart = PageHeight < 800 ? 210 : 250;
        var rows = construction ? v.VisibleFields.Where(f => f.Value.Length > 0).Select(f => (f.Label, f.Value)).ToList() : [];
        var body = new Column(18,
            new Row(16, VAlign.Top,
                (new Sizing.Relative(), new Column(14,
                    LogoOrNull(logo, 190, 54) ?? (label.Company.Length == 0 ? null
                        : new Text(label.Company.ToUpperInvariant(), Serif(15, Accent).Light with { LetterSpacing = 3f / 15 })),
                    PageTitle("Measurement certificate"),
                    new Table([new Sizing.Fixed(90), new Sizing.Relative()],
                        [Fact("Serial", label.Serial), Fact("Pickup", label.Title), Fact("Measured", Fmt.Day(label.Measured.SortDate) + (label.Measured.InGuitar ? ", in the guitar" : ", on the bench"))]))),
                (new Sizing.Fixed(104), new Column(4, new QrBlock(label.QrText, 104), new Text("Scan for these figures", Sans(7, Muted), HAlign.Center)))),
            new Column(6, SectionTitle("Frequency response"),
                Picture.Png(ReportCharts.Bode(PrintSeries(v, PickupColor(0)), ContentWidth, chart, showLegend: true, yDomain: range, fMin: Library.PickupChartMinHz), chart)),
            new Column(6, SectionTitle("Key figures"), KeyFigures(v)),
            rows.Count == 0 ? null : new Column(6, SectionTitle("Construction"), SpecTable(rows, columns: 2)));
        body.Draw(canvas, SideMargin, BodyTop, ContentWidth);
        if (config.ReportSignOff.Length == 0) return;
        var foot = new Text(config.ReportSignOff, Serif(11, Muted) with { Italic = true });
        foot.Draw(canvas, SideMargin, BodyBottom - foot.Height(ContentWidth), ContentWidth);
    }
}
