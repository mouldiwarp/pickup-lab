using PickupLab.Core;
using SkiaSharp;
using static PickupLab.Reports.ReportStyle;

namespace PickupLab.Reports;

/// Writes drawn pages as a PDF or as preview images.
static class PageWriter
{
    public static void Pdf(string path, string title, string author, float width, float height, int pages, Action<SKCanvas, int> draw)
    {
        using var stream = File.Create(path);
        var metadata = new SKDocumentPdfMetadata
        {
            Title = title,
            Author = author.Length > 0 ? author : "Pickup Lab",
            Creator = "Pickup Lab",
            Producer = "Pickup Lab",
            Creation = DateTime.Now,
            Modified = DateTime.Now,
            RasterDpi = 300,
            EncodingQuality = 101,
        };
        using var doc = SKDocument.CreatePdf(stream, metadata);
        for (var i = 0; i < pages; i++)
        {
            draw(doc.BeginPage(width, height), i);
            doc.EndPage();
        }
        doc.Close();
    }

    public static List<byte[]> Images(int dpi, float width, float height, int pages, Action<SKCanvas, int> draw)
    {
        var scale = dpi / 72f;
        var images = new List<byte[]>();
        for (var i = 0; i < pages; i++)
        {
            using var bitmap = new SKBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale));
            using var canvas = new SKCanvas(bitmap);
            canvas.Scale(scale);
            draw(canvas, i);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            images.Add(data.ToArray());
        }
        return images;
    }
}

/// A document apart from the pickup report: labels, certificates or a batch's report.
public abstract class PrintedDocument(string title, string author, Paper paper)
{
    protected float PageWidth { get; } = (float)paper.Size().Width;
    protected float PageHeight { get; } = (float)paper.Size().Height;
    protected const float SideMargin = 40, BodyTop = 31;
    protected float ContentWidth => PageWidth - 2 * SideMargin;
    static TextStyle Small => ReportDocument.Sans(8, Muted);
    float FooterHeight => 0.5f + 16 + new Text("0", Small).Height(100) + 16;
    protected float BodyBottom => PageHeight - FooterHeight - 8;

    public abstract int PageCount { get; }
    protected abstract void DrawPage(SKCanvas canvas, int page);

    public void GeneratePdf(string path) => PageWriter.Pdf(path, title, author, PageWidth, PageHeight, PageCount, DrawPage);
    /// The first pages as PNG images, for the on-screen preview.
    public IReadOnlyList<byte[]> GenerateImages(int dpi, int maxPages = int.MaxValue) =>
        PageWriter.Images(dpi, PageWidth, PageHeight, Math.Min(PageCount, maxPages), DrawPage);

    /// The gold edge and the footer of a report page. `number` is empty on pages that go out one by one.
    protected void DrawFrame(SKCanvas canvas, string footer, string number)
    {
        canvas.Clear(SKColors.White);
        using (var gold = new SKPaint { Color = SKColor.Parse(Gold) }) canvas.DrawRect(0, 0, PageWidth, 3, gold);
        new Column(0, new Box(0.5f, Rule), new Frame(new Row(8, VAlign.Top,
                (new Sizing.Relative(), new Text(footer, Small, maxLines: 1)),
                (new Sizing.Auto(), new Text(number, Small)))) { Top = 16 })
            .Draw(canvas, SideMargin, PageHeight - FooterHeight, ContentWidth);
    }

    protected static string Joined(params string[] parts) => string.Join("  ·  ", parts.Where(p => p.Length > 0));

    protected static float WidthOf(string s, TextStyle style) => new Text(s, style, maxLines: 1).Measure(100_000).Width;

    /// One line of text, made smaller (down to 60 %) if it's too wide.
    protected static Text Fitted(string s, TextStyle style, float width)
    {
        var w = WidthOf(s, style);
        return new Text(s, w <= width ? style : style.WithSize(style.Size * Math.Max(0.6f, width / w * 0.99f)), maxLines: 1);
    }

    protected static Block? LogoOrNull(byte[]? logo, float maxWidth, float maxHeight) =>
        logo is { Length: > 0 } ? Picture.TryDecode(logo, maxWidth, maxHeight) : null;
}

/// A QR code, drawn as squares so it's sharp at any size. White border included (the standard asks for 4 squares).
sealed class QrBlock(string text, float side) : Block
{
    public override SKSize Measure(float width) => new(side, side);
    public override void Draw(SKCanvas canvas, float x, float y, float width)
    {
        if (QrCode.Encode(text) is not { } code) return;
        // The paper around the code is white as well, so half of the border comes from the label's own margin.
        var module = side / (code.Size + 4);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        for (var r = 0; r < code.Size; r++)
            for (var c = 0; c < code.Size; c++)
            {
                if (!code[r, c]) continue;
                var end = c + 1;
                while (end < code.Size && code[r, end]) end++;
                canvas.DrawRect(SKRect.Create(x + (c + 2) * module, y + (r + 2) * module, (end - c) * module, module), paint);
                c = end;
            }
    }
}
