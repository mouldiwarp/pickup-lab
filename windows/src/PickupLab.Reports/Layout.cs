using SkiaSharp;

namespace PickupLab.Reports;

/// A small page-layout kit for the printed report, drawn with SkiaSharp. The same drawing writes the PDF
/// (SKDocument) and the preview images (SKBitmap), so the preview is the printed page.
///
/// Blocks measure themselves for a width and draw into it. `Measure` returns the natural width (at most the
/// width offered) and the height at the width offered.
public abstract class Block
{
    public abstract SKSize Measure(float width);
    public abstract void Draw(SKCanvas canvas, float x, float y, float width);
    public float Height(float width) => Measure(width).Height;
    /// Draws stretched to a taller height where the block has a background or rules to stretch (table cells).
    public virtual void Draw(SKCanvas canvas, float x, float y, float width, float height) => Draw(canvas, x, y, width);
    /// The part that fits in `height` and the rest, for blocks that can run on to the next page; null if it can't split.
    public virtual (Block First, Block Next)? Split(float width, float height) => null;
}

public enum HAlign { Left, Center, Right }
public enum VAlign { Top, Middle, Bottom }

/// Font choice for a run of text: families in order of preference, size, weight, italic, colour and extras.
public sealed record TextStyle(
    string[] Families,
    float Size = 10,
    int Weight = 400,
    bool Italic = false,
    string Color = ReportStyle.Ink,
    float LetterSpacing = 0,
    float LineHeight = 1)
{
    public TextStyle WithSize(float s) => this with { Size = s };
    public TextStyle Light => this with { Weight = 300 };
    public TextStyle Medium => this with { Weight = 500 };
    public TextStyle SemiBold => this with { Weight = 600 };
    public TextStyle Bold => this with { Weight = 700 };
}

/// Typefaces by family list and style, found once and kept. A family that isn't installed falls through to the
/// next, then to the system default; characters a face lacks are drawn with a face that has them.
static class Fonts
{
    static readonly Dictionary<(string, int, bool), SKTypeface> Cache = [];
    static readonly Dictionary<(int, bool, int), SKTypeface?> Fallback = [];
    static readonly Lock Gate = new();

    static SKFontStyle StyleOf(int weight, bool italic) =>
        new(weight, (int)SKFontStyleWidth.Normal, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);

    public static SKTypeface Face(string[] families, int weight, bool italic)
    {
        var key = (string.Join("|", families), weight, italic);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var face)) return face;
            face = null;
            foreach (var f in families)
            {
                var t = SKTypeface.FromFamilyName(f, StyleOf(weight, italic));
                if (t is not null && string.Equals(t.FamilyName, f, StringComparison.OrdinalIgnoreCase)) { face = t; break; }
            }
            face ??= SKTypeface.FromFamilyName(null, StyleOf(weight, italic)) ?? SKTypeface.Default;
            Cache[key] = face;
            return face;
        }
    }

    public static SKTypeface? ForCharacter(int codepoint, int weight, bool italic)
    {
        var key = (codepoint, italic, weight);
        lock (Gate)
        {
            if (Fallback.TryGetValue(key, out var face)) return face;
            face = SKFontManager.Default.MatchCharacter(null, StyleOf(weight, italic), null, codepoint);
            Fallback[key] = face;
            return face;
        }
    }
}

/// Lays out and draws one style of text: measuring, word wrapping, line clamping and letter spacing.
sealed class TextRun
{
    readonly TextStyle _style;
    readonly SKFont _font;
    readonly SKPaint _paint;

    public TextRun(TextStyle style)
    {
        _style = style;
        _font = new SKFont(Fonts.Face(style.Families, style.Weight, style.Italic), style.Size) { Subpixel = true, Edging = SKFontEdging.Antialias };
        _paint = new SKPaint { Color = SKColor.Parse(style.Color), IsAntialias = true };
    }

    /// Lines are 1.2 × the font size (times the style's own factor), not the font's own metrics, so a page lays out
    /// the same with Segoe UI on Windows (whose metrics are much taller) as with Helvetica Neue on a Mac.
    internal static float NormalLine = 1.2f;

    public float LineHeight => _style.Size * NormalLine * _style.LineHeight;

    /// Baseline offset that centres the face's ascent + descent in the line.
    float Ascent
    {
        get
        {
            var m = _font.Metrics;
            return -m.Ascent + (LineHeight - (-m.Ascent + m.Descent)) / 2;
        }
    }

    /// The text split into pieces that one face can draw (the style's own, or a fallback for missing glyphs).
    IEnumerable<(string Text, SKFont Font)> Pieces(string text)
    {
        if (_font.ContainsGlyphs(text)) { yield return (text, _font); yield break; }
        var start = 0;
        SKFont? current = null;
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            var el = (string)e.Current;
            var f = _font.ContainsGlyphs(el) ? _font : FallbackFont(char.ConvertToUtf32(el, 0));
            if (current is not null && !ReferenceEquals(f, current))
            {
                yield return (text[start..e.ElementIndex], current);
                start = e.ElementIndex;
            }
            current = f;
        }
        if (current is not null) yield return (text[start..], current);
    }

    readonly Dictionary<SKTypeface, SKFont> _fallbacks = [];

    SKFont FallbackFont(int codepoint)
    {
        var face = Fonts.ForCharacter(codepoint, _style.Weight, _style.Italic);
        if (face is null) return _font;
        if (!_fallbacks.TryGetValue(face, out var f))
            _fallbacks[face] = f = new SKFont(face, _style.Size) { Subpixel = true, Edging = SKFontEdging.Antialias };
        return f;
    }

    public float Width(string text)
    {
        var w = 0f;
        foreach (var (t, f) in Pieces(text)) w += f.MeasureText(t);
        if (_style.LetterSpacing != 0) w += _style.LetterSpacing * _style.Size * Math.Max(0, new System.Globalization.StringInfo(text).LengthInTextElements - 1);
        return w;
    }

    /// Word wrap to the width; words wider than a line are broken between characters.
    public List<string> Wrap(string text, float width, int maxLines = int.MaxValue)
    {
        // A block drawn at its own measured width gets that width back with rounding; don't let that wrap it.
        width += 0.05f;
        var lines = new List<string>();
        foreach (var para in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = "";
            foreach (var word in para.Split(' '))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (Width(candidate) <= width || line.Length == 0 && Width(word) <= width) { line = candidate; continue; }
                if (line.Length > 0) lines.Add(line);
                line = word;
                while (line.Length > 1 && Width(line) > width)
                {
                    var n = line.Length - 1;
                    while (n > 1 && Width(line[..n]) > width) n--;
                    lines.Add(line[..n]);
                    line = line[n..];
                }
            }
            lines.Add(line);
        }
        if (lines.Count > maxLines)
        {
            lines = lines.Take(maxLines).ToList();
            lines[^1] = Ellipsize(lines[^1] + "…", width);
        }
        else if (maxLines == 1 && lines.Count == 1 && Width(lines[0]) > width) lines[0] = Ellipsize(lines[0], width);
        return lines;
    }

    string Ellipsize(string s, float width)
    {
        if (Width(s) <= width) return s;
        var body = s.TrimEnd('…');
        while (body.Length > 0 && Width(body + "…") > width) body = body[..^1];
        return body.TrimEnd() + "…";
    }

    /// Draws one line with its top at y.
    public void DrawLine(SKCanvas canvas, string text, float x, float y)
    {
        var baseline = y + Ascent;
        if (_style.LetterSpacing == 0)
        {
            foreach (var (t, f) in Pieces(text))
            {
                canvas.DrawText(t, x, baseline, SKTextAlign.Left, f, _paint);
                x += f.MeasureText(t);
            }
            return;
        }
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            var el = (string)e.Current;
            foreach (var (t, f) in Pieces(el))
            {
                canvas.DrawText(t, x, baseline, SKTextAlign.Left, f, _paint);
                x += f.MeasureText(t);
            }
            x += _style.LetterSpacing * _style.Size;
        }
    }
}

/// A paragraph: wrapped to the width (or clamped to some lines, with an ellipsis), aligned in it.
public sealed class Text(string text, TextStyle style, HAlign align = HAlign.Left, int maxLines = int.MaxValue) : Block
{
    readonly TextRun _run = new(style);

    public override (Block First, Block Next)? Split(float width, float height)
    {
        var lines = _run.Wrap(text, width, maxLines);
        var fit = (int)Math.Floor(height / _run.LineHeight);
        if (fit < 1 || fit >= lines.Count) return null;
        return (new Text(string.Join("\n", lines.Take(fit)), style, align),
                new Text(string.Join("\n", lines.Skip(fit)), style, align));
    }

    public override SKSize Measure(float width)
    {
        if (text.Length == 0) return new SKSize(0, _run.LineHeight);
        var lines = _run.Wrap(text, width, maxLines);
        return new SKSize(Math.Min(width, lines.Max(_run.Width)), lines.Count * _run.LineHeight);
    }

    public override void Draw(SKCanvas canvas, float x, float y, float width)
    {
        if (text.Length == 0) return;
        foreach (var line in _run.Wrap(text, width, maxLines))
        {
            var w = _run.Width(line);
            var lx = align switch { HAlign.Center => x + (width - w) / 2, HAlign.Right => x + width - w, _ => x };
            _run.DrawLine(canvas, line, lx, y);
            y += _run.LineHeight;
        }
    }
}

/// A filled rectangle (a rule, a bar, a dot) of a fixed height, and a fixed width or the full width.
public sealed class Box(float height, string color, float? width = null, float cornerRadius = 0, float opacity = 1) : Block
{
    public override SKSize Measure(float w) => new(width ?? w, height);

    public override void Draw(SKCanvas canvas, float x, float y, float w)
    {
        using var paint = new SKPaint { Color = SKColor.Parse(color).WithAlpha((byte)Math.Round(255 * opacity)), IsAntialias = true };
        var rect = SKRect.Create(x, y, width ?? w, height);
        if (cornerRadius > 0) canvas.DrawRoundRect(rect, cornerRadius, cornerRadius, paint);
        else canvas.DrawRect(rect, paint);
    }
}

/// Blank space.
public sealed class Gap(float height) : Block
{
    public override SKSize Measure(float width) => new(0, height);
    public override void Draw(SKCanvas canvas, float x, float y, float width) { }
}

/// An image (PNG, JPEG, WebP) scaled to fit a box, keeping its shape, centred in it.
public sealed class Picture : Block
{
    readonly SKImage _image;
    readonly float? _width;
    readonly float _height;

    Picture(SKImage image, float? width, float height) => (_image, _width, _height) = (image, width, height);

    public static Picture Png(byte[] bytes, float height, float? width = null) =>
        new(SKImage.FromEncodedData(bytes) ?? throw new ArgumentException("Can't decode the image."), width, height);

    /// The image if it decodes, else null.
    public static Picture? TryDecode(byte[] bytes, float maxWidth, float maxHeight)
    {
        var image = SKImage.FromEncodedData(bytes);
        if (image is null) return null;
        var scale = Math.Min(maxWidth / image.Width, maxHeight / image.Height);
        return new Picture(image, image.Width * scale, image.Height * scale);
    }

    public override SKSize Measure(float width) => new(Math.Min(width, _width ?? width), _height);

    public override void Draw(SKCanvas canvas, float x, float y, float width)
    {
        var boxW = Math.Min(width, _width ?? width);
        var scale = Math.Min(boxW / _image.Width, _height / _image.Height);
        var (w, h) = (_image.Width * scale, _image.Height * scale);
        var dest = SKRect.Create(x + (boxW - w) / 2, y + (_height - h) / 2, w, h);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(_image, dest, new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
    }
}

/// Blocks one under another.
public sealed class Column(float spacing, IEnumerable<Block?> items) : Block
{
    readonly List<Block> _items = items.OfType<Block>().ToList();

    public Column(float spacing, params Block?[] items) : this(spacing, items.AsEnumerable()) { }

    public override SKSize Measure(float width)
    {
        if (_items.Count == 0) return SKSize.Empty;
        var sizes = _items.Select(i => i.Measure(width)).ToList();
        return new SKSize(sizes.Max(s => s.Width), sizes.Sum(s => s.Height) + spacing * (sizes.Count - 1));
    }

    public override void Draw(SKCanvas canvas, float x, float y, float width)
    {
        foreach (var item in _items)
        {
            item.Draw(canvas, x, y, width);
            y += item.Height(width) + spacing;
        }
    }
}

/// How a Row item takes its width.
public abstract record Sizing
{
    public sealed record Auto : Sizing;
    public sealed record Fixed(float Width) : Sizing;
    public sealed record Relative(float Weight = 1) : Sizing;
}

/// Blocks side by side. Fixed and auto (natural width) items first, relative ones share what's left.
public sealed class Row(float spacing, VAlign valign, params (Sizing Size, Block Block)[] items) : Block
{
    public Row(float spacing, params (Sizing, Block)[] items) : this(spacing, VAlign.Top, items) { }

    float[] Widths(float width)
    {
        var widths = new float[items.Length];
        var left = width - spacing * Math.Max(0, items.Length - 1);
        for (var i = 0; i < items.Length; i++)
            widths[i] = items[i].Size switch
            {
                Sizing.Fixed f => f.Width,
                Sizing.Auto => items[i].Block.Measure(Math.Max(0, left)).Width,
                _ => 0,
            };
        left -= widths.Sum();
        var weights = items.Sum(i => i.Size is Sizing.Relative r ? r.Weight : 0);
        for (var i = 0; i < items.Length; i++)
            if (items[i].Size is Sizing.Relative r) widths[i] = Math.Max(0, left) * r.Weight / weights;
        return widths;
    }

    public override SKSize Measure(float width)
    {
        if (items.Length == 0) return SKSize.Empty;
        var widths = Widths(width);
        var h = items.Select((it, i) => it.Block.Height(widths[i])).Max();
        var hasRelative = items.Any(i => i.Size is Sizing.Relative);
        var natural = widths.Sum() + spacing * (items.Length - 1);
        return new SKSize(hasRelative ? width : Math.Min(width, natural), h);
    }

    public override void Draw(SKCanvas canvas, float x, float y, float width)
    {
        var widths = Widths(width);
        var heights = items.Select((it, i) => it.Block.Height(widths[i])).ToArray();
        var rowH = heights.Max();
        for (var i = 0; i < items.Length; i++)
        {
            var dy = valign switch { VAlign.Middle => (rowH - heights[i]) / 2, VAlign.Bottom => rowH - heights[i], _ => 0 };
            items[i].Block.Draw(canvas, x, y + dy, widths[i]);
            x += widths[i] + spacing;
        }
    }
}

/// Padding, a background, a top or bottom rule, a fixed height or width, and alignment around one block.
public sealed class Frame(Block child) : Block
{
    public float Left, Top, Right, Bottom;
    public string? Background;
    public float CornerRadius;
    public float BackgroundOpacity = 1;
    public (float Width, string Color)? RuleTop, RuleBottom;
    /// An outline round the whole frame (rounded by CornerRadius).
    public (float Width, string Color)? Border;
    public float? FixedHeight, FixedWidth;
    public HAlign Align = HAlign.Left;
    public VAlign VAlign = VAlign.Top;
    /// Take the whole width offered, even when the child is narrower (for backgrounds and alignment).
    public bool Fill;

    public Frame Pad(float all) { Left = Top = Right = Bottom = all; return this; }
    public Frame Pad(float h, float v) { Left = Right = h; Top = Bottom = v; return this; }

    float Inner(float width) => Math.Max(0, (FixedWidth ?? width) - Left - Right);

    public override SKSize Measure(float width)
    {
        var s = child.Measure(Inner(width));
        var w = FixedWidth ?? (Fill ? width : Math.Min(width, s.Width + Left + Right));
        return new SKSize(w, FixedHeight ?? s.Height + Top + Bottom);
    }

    public override void Draw(SKCanvas canvas, float x, float y, float width) => Draw(canvas, x, y, width, 0);

    public override void Draw(SKCanvas canvas, float x, float y, float width, float height)
    {
        var outer = Measure(width);
        if (height > outer.Height) outer.Height = height;
        var boxW = FixedWidth ?? (Fill ? width : outer.Width);
        var bx = Align switch { HAlign.Center => x + (width - boxW) / 2, HAlign.Right => x + width - boxW, _ => x };
        if (Background is { } bg)
        {
            using var paint = new SKPaint { Color = SKColor.Parse(bg).WithAlpha((byte)Math.Round(255 * BackgroundOpacity)), IsAntialias = true };
            var rect = SKRect.Create(bx, y, boxW, outer.Height);
            if (CornerRadius > 0) canvas.DrawRoundRect(rect, CornerRadius, CornerRadius, paint); else canvas.DrawRect(rect, paint);
        }
        if (Border is { } bd)
        {
            using var paint = new SKPaint { Color = SKColor.Parse(bd.Color), StrokeWidth = bd.Width, IsAntialias = true, Style = SKPaintStyle.Stroke };
            var rect = SKRect.Create(bx + bd.Width / 2, y + bd.Width / 2, boxW - bd.Width, outer.Height - bd.Width);
            if (CornerRadius > 0) canvas.DrawRoundRect(rect, CornerRadius, CornerRadius, paint); else canvas.DrawRect(rect, paint);
        }
        if (RuleTop is { } t) Rule(canvas, bx, y + t.Width / 2, boxW, t);
        if (RuleBottom is { } b) Rule(canvas, bx, y + outer.Height - b.Width / 2, boxW, b);

        var inner = Inner(boxW);
        var cs = child.Measure(inner);
        var space = outer.Height - Top - Bottom;
        var cy = y + Top + VAlign switch { VAlign.Middle => (space - cs.Height) / 2, VAlign.Bottom => space - cs.Height, _ => 0 };
        child.Draw(canvas, bx + Left, cy, inner);
    }

    static void Rule(SKCanvas canvas, float x, float y, float w, (float Width, string Color) r)
    {
        using var paint = new SKPaint { Color = SKColor.Parse(r.Color), StrokeWidth = r.Width, IsAntialias = true };
        canvas.DrawLine(x, y, x + w, y, paint);
    }
}

/// A block centred in the width it's given, at its natural width.
public sealed class Center(Block child) : Block
{
    public override SKSize Measure(float width) => new(width, child.Height(width));

    public override void Draw(SKCanvas canvas, float x, float y, float width)
    {
        var w = child.Measure(width).Width;
        child.Draw(canvas, x + (width - w) / 2, y, w);
    }
}

/// A grid with fixed and relative columns; each row is as tall as its tallest cell.
public sealed class Table(Sizing[] columns, IReadOnlyList<Block[]> rows) : Block
{
    float[] Widths(float width)
    {
        var widths = columns.Select(c => c is Sizing.Fixed f ? f.Width : 0f).ToArray();
        var left = Math.Max(0, width - widths.Sum());
        var weights = columns.Sum(c => c is Sizing.Relative r ? r.Weight : 0);
        for (var i = 0; i < columns.Length; i++)
            if (columns[i] is Sizing.Relative r) widths[i] = left * r.Weight / weights;
        return widths;
    }

    float RowHeight(Block[] row, float[] widths) => row.Select((c, i) => c.Height(widths[i])).DefaultIfEmpty(0).Max();

    public override SKSize Measure(float width)
    {
        var widths = Widths(width);
        var natural = columns.Any(c => c is Sizing.Relative) ? width : Math.Min(width, widths.Sum());
        return new SKSize(natural, rows.Sum(r => RowHeight(r, widths)));
    }

    public override void Draw(SKCanvas canvas, float x, float y, float width)
    {
        var widths = Widths(width);
        foreach (var row in rows)
        {
            var h = RowHeight(row, widths);
            var cx = x;
            for (var i = 0; i < row.Length && i < widths.Length; i++)
            {
                // Cells stretch to the row's height, so rules under cells line up.
                row[i].Draw(canvas, cx, y, widths[i], h);
                cx += widths[i];
            }
            y += h;
        }
    }
}
