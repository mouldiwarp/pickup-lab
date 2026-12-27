// C# counterpart of Sources/PickupLabCore/Labels.swift. Pinned for both apps by shared/golden/labels.json.
//
// Box labels with a QR code on printed label sheets, one per pickup, and what a measurement certificate shows.
using System.Text;

namespace PickupLab.Core;

/// A sheet of labels, in millimetres. The grid is centred on the page, as on every sheet listed here.
/// `Id` is kept in the app's settings, so it never changes. `Product` is Avery's product number; many other makers print
/// it on their packs as "compatible with". `Gap` is the space between columns; rows always touch.
public sealed record LabelSheet(string Id, string Product, Paper Paper, double Width, double Height, int Columns, int Rows, double Gap)
{
    public int PerPage => Columns * Rows;
    public double PageWidth => Paper == Paper.A4 ? 210 : 215.9;
    public double PageHeight => Paper == Paper.A4 ? 297 : 279.4;

    /// "63.5 × 38.1 mm", or "2⅝ × 1 in" on US Letter.
    public string Size => Paper == Paper.A4 ? $"{Short(Width)} × {Short(Height)} mm" : $"{Inches(Width)} × {Inches(Height)} in";
    /// "Avery L7160: 63.5 × 38.1 mm, 21 per sheet"
    public string Name => $"Avery {Product}: {Size}, {PerPage} per sheet";

    /// The top left corner of a label, counting along each row from 0.
    public (double X, double Y) Position(int i) =>
        ((PageWidth - Columns * Width - (Columns - 1) * Gap) / 2 + i % Columns * (Width + Gap),
         (PageHeight - Rows * Height) / 2 + i / Columns * Height);

    static LabelSheet A4(string id, string product, double w, double h, int c, int r, double gap) => new(id, product, Paper.A4, w, h, c, r, gap);
    static LabelSheet Letter(string product, double w, double h, int c, int r, double gap) =>
        new($"avery-{product}", product, Paper.Letter, w * 25.4, h * 25.4, c, r, gap * 25.4);

    /// The A4 ids are the ones Tonefinder's 3.0.x builds save. Smallest labels first.
    public static readonly IReadOnlyList<LabelSheet> All =
    [
        A4("63x34", "L7159", 63.5, 33.9, 3, 8, 2.54),
        A4("63x38", "L7160", 63.5, 38.1, 3, 7, 2.54),
        A4("70x37", "3474", 70, 37, 3, 8, 0),
        A4("63x47", "L7161", 63.5, 46.6, 3, 6, 2.54),
        A4("99x34", "L7162", 99.1, 33.9, 2, 8, 2.5),
        A4("99x38", "L7163", 99.1, 38.1, 2, 7, 2.5),
        A4("99x57", "L7173", 99.1, 57, 2, 5, 2.5),
        A4("105x57", "3425", 105, 57, 2, 5, 0),
        A4("99x67", "L7165", 99.1, 67.7, 2, 4, 2.5),
        Letter("5160", 2.625, 1, 3, 10, 0.125),
        Letter("5161", 4, 1, 2, 10, 0.1875),
        Letter("5162", 4, 4.0 / 3, 2, 7, 0.1875),
        Letter("5163", 4, 2, 2, 5, 0.1875),
        Letter("5164", 4, 10.0 / 3, 2, 3, 0.1875),
    ];
    public static LabelSheet Standard(Paper paper) => Find(paper == Paper.A4 ? "63x38" : "avery-5163");
    public static LabelSheet Find(string? id) => All.FirstOrDefault(s => s.Id == id) ?? All[1];

    static string Short(double v) => Fmt.Fixed(v, v == Math.Round(v) ? 0 : 1);
    static string Inches(double mm)
    {
        var inches = mm / 25.4;
        var whole = (int)(inches + 0.001);
        var fraction = new[] { (0.0, ""), (1.0 / 3, "⅓"), (0.625, "⅝") }.MinBy(f => Math.Abs(f.Item1 - (inches - whole))).Item2;
        return $"{whole}{fraction}";
    }
}

/// How labels are placed on their sheets. `First` is the first free label on a part-used sheet, from 1. The offsets are
/// a printer adjustment in millimetres: right and down.
public sealed record LabelLayout
{
    public const int MaxCopies = 5;
    public const double MaxOffset = 20;
    public LabelSheet Sheet { get; }
    public int First { get; }
    public int Copies { get; }
    public double OffsetX { get; }
    public double OffsetY { get; }
    public bool Outlines { get; }

    public LabelLayout(LabelSheet sheet, int first = 1, int copies = 1, double offsetX = 0, double offsetY = 0, bool outlines = false)
    {
        Sheet = sheet;
        First = Math.Clamp(first, 1, sheet.PerPage);
        Copies = Math.Clamp(copies, 1, MaxCopies);
        (OffsetX, OffsetY, Outlines) = (offsetX, offsetY, outlines);
    }

    public int PageCount(int labels) => labels == 0 ? 0 : (First - 1 + labels * Copies + Sheet.PerPage - 1) / Sheet.PerPage;

    /// Which label goes in a place on a page (both from 0). Null where the sheet stays empty.
    public int? Label(int page, int place, int labels)
    {
        var n = page * Sheet.PerPage + place - (First - 1);
        return n >= 0 && n < labels * Copies ? n / Copies : null;
    }
}

/// What one pickup's label says.
public sealed record PickupLabel(PickupView View, string Serial, string Model, string Company)
{
    public string Id => View.Id;
    /// The bench measurement when there is one.
    public Capture Measured => View.Bench ?? View.Primary;

    /// The model, else type and position, else the pickup's name. Empty when that would repeat the serial number.
    public string Title
    {
        get
        {
            if (Model.Length > 0) return Model;
            var t = string.Join(" · ", new[] { View.Field("pickupType"), View.Field("position") }.Where(x => x.Length > 0));
            return t.Length > 0 ? t : View.Name == Serial ? "" : View.Name;
        }
    }
    public string? Resistance => Value(Measured.Metrics.Resistance20C ?? Measured.Metrics.Resistance, MetricKey.Resistance20C);
    public string? Inductance => Value(Measured.Metrics.InductanceH, MetricKey.InductanceH);
    public string? LoadedPeak => Value(Measured.Metrics.LoadedResonantHz, MetricKey.LoadedResonantHz);
    /// "2026-12-23", local time.
    public string Date => Iso.Date(Measured.SortDate) is { } d ? Iso.FileStamp(d)[..10] : "";

    /// The most a version 10 code holds with medium error correction. Bigger codes get too fine for a small label.
    public const int MaxQrBytes = 213;

    /// Plain text, one line each, so any phone shows it without an app or a website.
    public string QrText
    {
        get
        {
            static string Clip(string s)
            {
                var e = System.Globalization.StringInfo.ParseCombiningCharacters(s);
                return e.Length > 60 ? s[..e[60]] : s;
            }
            static string Plain(string s) => s.Replace("Ω", "Ohm").Replace("−", "-").Replace('\u00a0', ' ').Replace('\u202f', ' ');
            var lines = new[]
            {
                "Serial number " + Clip(Serial), Clip(Title), Clip(Company),
                Resistance is { } r ? "Resistance " + Plain(r) : "", Inductance is { } l ? "Inductance " + Plain(l) : "",
                LoadedPeak is { } p ? "Loaded peak " + Plain(p) : "", Date.Length == 0 ? "" : "Measured " + Date,
            }.Where(x => x.Length > 0).ToList();
            while (lines.Count > 1 && Encoding.UTF8.GetByteCount(string.Join('\n', lines)) > MaxQrBytes) lines.RemoveAt(lines.Count - 1);
            return string.Join('\n', lines);
        }
    }

    static string? Value(double? v, MetricKey k) => v is null ? null : Metric.Def(k).Format(v);

    /// The serial number suggested for a pickup: its own, else its place in a batch ("STRAT_002", also when a retest
    /// "STRAT_002_R2" was the measurement that counted), else its name.
    public static string SuggestedSerial(PickupView v, Library library)
    {
        if (v.Pickup.Serial.Length > 0) return v.Pickup.Serial;
        var batch = library.BatchOfPickup.TryGetValue(v.Id, out var b) ? library.Batch(b) : null;
        return batch?.Units.FirstOrDefault(u => u.Last?.PickupId == v.Id)?.Name ?? v.Name;
    }
}
