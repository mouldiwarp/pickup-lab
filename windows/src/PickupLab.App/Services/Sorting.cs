using System.Globalization;
using PickupLab.App.Interim; // TODO(core-merge): remove; PickupView, Metric come from PickupLab.Core.
using PickupLab.Core;

namespace PickupLab.App.Services;

/// A sortable cell value (port of Sorting.swift). Numbers sort numerically, text in Explorer/Finder order
/// ("Coil 2" before "Coil 10", case ignored), and blanks always go to the bottom whichever way you sort.
public readonly record struct SortValue
{
    public double? Number { get; private init; }
    public string? Text { get; private init; }
    public bool IsBlank => Number is null && Text is null;

    public static readonly SortValue Blank = new();
    public static SortValue Of(double? d) => d is { } x && double.IsFinite(x) ? new SortValue { Number = x } : Blank;
    public static SortValue Of(string? s)
    {
        var t = (s ?? "").Trim();
        return t.Length == 0 || t == "—" ? Blank : new SortValue { Text = t };
    }

    public int CompareTo(SortValue o)
    {
        if (Number is { } a && o.Number is { } b) return a.CompareTo(b);
        if (Text is { } s && o.Text is { } t) return NaturalCompare(s, t);
        if (IsBlank && o.IsBlank) return 0;
        if (IsBlank) return 1;
        if (o.IsBlank) return -1;
        return Number is not null ? -1 : 1; // numbers before text
    }

    /// Case-insensitive compare where runs of digits compare by value.
    public static int NaturalCompare(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                var da = a[si..i].TrimStart('0');
                var db = b[sj..j].TrimStart('0');
                if (da.Length != db.Length) return da.Length.CompareTo(db.Length);
                var c = string.CompareOrdinal(da, db);
                if (c != 0) return c;
                continue;
            }
            var r = string.Compare(a[i].ToString(), b[j].ToString(), CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
            if (r != 0) return r;
            i++; j++;
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}

public static class PickupSorting
{
    /// Sort value for a column or sort key. Keys: name, status, captured, changed, type, captures, maker, model,
    /// serial, guitar, tags, m.&lt;metric id&gt; (from the main capture), dna.&lt;axis&gt;, f.&lt;construction field id&gt;.
    public static SortValue SortValueFor(this PickupView v, string key)
    {
        if (key.StartsWith("m.", StringComparison.Ordinal) && MetricKeys.FromId(key[2..]) is { } k)
            return SortValue.Of(v.Primary.Metrics[k] ?? (k == MetricKey.Resistance20C ? v.Primary.Metrics.Resistance : null));
        if (key.StartsWith("dna.", StringComparison.Ordinal))
            return DnaAxes.FromId(key[4..]) is { } ax ? SortValue.Of(v.Dna[ax]) : SortValue.Blank;
        if (key.StartsWith("f.", StringComparison.Ordinal)) return SortValue.Of(v.Field(key[2..]));
        return key switch
        {
            "name" => SortValue.Of(v.Name),
            "status" => SortValue.Of((double)v.Pickup.EffectiveStatus),
            "captured" => SortValue.Of(v.Primary.SortDate),
            "changed" => SortValue.Of(v.Pickup.UpdatedAt),
            "type" => SortValue.Of(string.Join(" · ", new[] { v.Field("pickupType"), v.Field("position") }.Where(s => s.Length > 0))),
            "captures" => SortValue.Of(string.Join(", ", v.Captures.Select(c => c.FileName))),
            "maker" => SortValue.Of(v.Pickup.Maker),
            "model" => SortValue.Of(v.Pickup.Model),
            "serial" => SortValue.Of(v.Pickup.Serial),
            "guitar" => SortValue.Of(v.Pickup.Guitar),
            "tags" => SortValue.Of(string.Join(", ", v.Pickup.Tags)),
            _ => SortValue.Blank,
        };
    }

    /// Sorts by one key; blanks stay at the bottom in both directions; ties go by name.
    public static List<PickupView> Sorted(IEnumerable<PickupView> views, string key, bool ascending)
    {
        var list = views.ToList();
        list.Sort((x, y) =>
        {
            var a = x.SortValueFor(key);
            var b = y.SortValueFor(key);
            if (a.IsBlank != b.IsBlank) return a.IsBlank ? 1 : -1;
            var r = a.CompareTo(b);
            if (r != 0) return ascending ? r : -r;
            return SortValue.NaturalCompare(x.Name, y.Name);
        });
        return list;
    }
}

/// Sort choices for the card grids, where there are no column headers to click.
public sealed record PickupSortKey(string Id, string Label, bool DescendingByDefault, string? CardLabel = null, string Group = "")
{
    public static readonly IReadOnlyList<PickupSortKey> General =
    [
        new("captured", "Date captured", true),
        new("name", "Name", false),
        new("f.pickupType", "Pickup type", false),
        new("f.position", "Position", false),
        new("f.magnetType", "Magnet", false),
        new("f.wireAWG", "Wire gauge", false),
        new("maker", "Maker", false),
    ];

    public static readonly IReadOnlyList<PickupSortKey> Measured =
    [
        new("m.resistance20C", "DC resistance", true),
        new("m.inductanceH", "Inductance", true),
        new("m.capacitancePf", "Self capacitance", true, "C"),
        new("m.loadedResonantHz", "Loaded resonance", true),
        new("m.loadedResonantPeakDb", "Loaded peak level", true, "Peak"),
        new("m.qLoaded", "Loaded Q", true, "Q"),
        new("m.selfResonantHz", "Unloaded resonance", true, "f unloaded"),
        new("m.qUnloaded", "Unloaded Q", true, "Q unloaded"),
        new("m.gauss", "Magnet strength", true, "Gauss"),
    ];

    public static readonly IReadOnlyList<PickupSortKey> ToneDna =
        new[] { "Brightness", "Clarity", "Compression", "Attack", "Body" }
            .Select(n => new PickupSortKey("dna." + n.ToLowerInvariant(), "Tone DNA: " + n, true, n)).ToList();

    public static readonly IReadOnlyList<PickupSortKey> All = [.. General, .. Measured, .. ToneDna];

    public static PickupSortKey Find(string id) => All.FirstOrDefault(k => k.Id == id) ?? General[0];

    /// The value to show on a card when sorting by this key, if the card doesn't already show it.
    public string? CardValue(PickupView v)
    {
        if (CardLabel is null) return null;
        if (Id.StartsWith("dna.", StringComparison.Ordinal))
        {
            var s = v.SortValueFor(Id);
            return s.Number is { } d ? $"{(int)Math.Round(d)}{(v.DnaSource == DnaSource.Estimated ? " est." : "")}" : "—";
        }
        if (!Id.StartsWith("m.", StringComparison.Ordinal) || MetricKeys.FromId(Id[2..]) is not { } k) return null;
        return Metric.Def(k).Format(v.Primary.Metrics[k]);
    }
}
