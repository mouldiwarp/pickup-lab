// C# counterpart of Sources/PickupLabCore/ChartMath.swift, pinned by shared/golden/chart.json.
namespace PickupLab.Core;

/// Zoom, pan, peak and level-range rules for the response charts.
public static class ChartMath
{
    /// The narrowest zoom: the right edge is at least this many times the left (about a third of an octave).
    public const double MinZoomRatio = 1.25;

    /// Zooms `range` (Hz, log axis) by `factor` (above 1 zooms in) keeping the frequency at `fraction`
    /// (0 = left edge, 1 = right edge) under the pointer. Stays inside `limits`; null means "whole range".
    public static (double Lo, double Hi)? Zoom((double Lo, double Hi) range, double factor, double fraction, (double Lo, double Hi) limits)
    {
        if (!(factor > 0) || !double.IsFinite(factor) || !(range.Lo > 0) || !(limits.Lo > 0)) return range;
        double lo = Math.Log10(range.Lo), hi = Math.Log10(range.Hi);
        double fullLo = Math.Log10(limits.Lo), fullHi = Math.Log10(limits.Hi);
        var t = Math.Min(Math.Max(fraction, 0), 1);
        var anchor = lo + (hi - lo) * t;
        var span = (hi - lo) / factor;
        span = Math.Min(Math.Max(span, Math.Log10(MinZoomRatio)), fullHi - fullLo);
        if (span >= fullHi - fullLo - 1e-9) return null;
        var newLo = anchor - span * t;
        newLo = Math.Min(Math.Max(newLo, fullLo), fullHi - span);
        return (Math.Pow(10, newLo), Math.Pow(10, newLo + span));
    }

    /// The range picked by dragging across the plot from `from` to `to` (fractions of the width, 0 = left edge,
    /// either order) while `range` is shown. Widened about its middle to at least MinZoomRatio and kept inside
    /// `limits`; null means "whole range". Port of ChartMath.select.
    public static (double Lo, double Hi)? Select((double Lo, double Hi) range, double from, double to, (double Lo, double Hi) limits)
    {
        if (range.Lo <= 0 || limits.Lo <= 0) return range;
        double lo = Math.Log10(range.Lo), hi = Math.Log10(range.Hi);
        double fullLo = Math.Log10(limits.Lo), fullHi = Math.Log10(limits.Hi);
        double a = Math.Clamp(Math.Min(from, to), 0, 1), b = Math.Clamp(Math.Max(from, to), 0, 1);
        double newLo = lo + (hi - lo) * a, newHi = lo + (hi - lo) * b;
        var minSpan = Math.Log10(MinZoomRatio);
        if (newHi - newLo < minSpan)
        {
            var mid = (newLo + newHi) / 2;
            newLo = mid - minSpan / 2; newHi = mid + minSpan / 2;
        }
        if (newHi - newLo >= fullHi - fullLo - 1e-9) return null;
        var span = newHi - newLo;
        newLo = Math.Min(Math.Max(newLo, fullLo), fullHi - span);
        return (Math.Pow(10, newLo), Math.Pow(10, newLo + span));
    }

    /// Moves `range` along by `fraction` of its own width (positive = towards higher frequencies), inside `limits`.
    public static (double Lo, double Hi) Pan((double Lo, double Hi) range, double fraction, (double Lo, double Hi) limits)
    {
        if (!(range.Lo > 0) || !(limits.Lo > 0)) return range;
        double lo = Math.Log10(range.Lo), hi = Math.Log10(range.Hi);
        var span = hi - lo;
        double fullLo = Math.Log10(limits.Lo), fullHi = Math.Log10(limits.Hi);
        var newLo = Math.Min(Math.Max(lo + span * fraction, fullLo), fullHi - span);
        return (Math.Pow(10, newLo), Math.Pow(10, newLo + span));
    }

    /// The highest point of a curve between `lo` and `hi` Hz. Null when the highest point is the first or last
    /// point in view: the curve is still rising or falling there, so it isn't a peak.
    public static (double F, double Db)? Peak(IEnumerable<(double F, double? Db)> points, double lo, double hi)
    {
        var inView = new List<(double F, double Db)>();
        foreach (var p in points)
            if (p.F >= lo && p.F <= hi && p.Db is { } db && double.IsFinite(db)) inView.Add((p.F, db));
        if (inView.Count < 3) return null;
        var best = 0;
        for (var i = 1; i < inView.Count; i++) if (inView[best].Db < inView[i].Db) best = i; // first maximum, as Swift's max(by:)
        if (best == 0 || best == inView.Count - 1) return null;
        return inView[best];
    }

    /// Level range for a zoomed view: the visible curves plus 10% headroom (at least 1 dB) above and below,
    /// rounded out to whole 3 dB steps.
    public static (double Lo, double Hi)? FittedRange(IEnumerable<double> values)
    {
        var v = values.Where(double.IsFinite).ToList();
        if (v.Count == 0) return null;
        double lo = v.Min(), hi = v.Max();
        var pad = Math.Max((hi - lo) * 0.1, 1);
        var bottom = Math.Floor((lo - pad) / 3) * 3;
        var top = Math.Ceiling((hi + pad) / 3) * 3;
        return (bottom, Math.Max(top, bottom + 3));
    }

    /// The share of the plot's width a peak label takes (labels are about `label` wide, the axes about 60), so
    /// peaks closer than that stack their labels. Times the decades in view, it's the stacking distance.
    /// dB between ticks on a fixed (not zoomed) range, counted from its bottom. Ranges starting on a whole 5 dB that
    /// isn't a 6 dB step (the standard −15 to +25 dB) count in 5s, so 0 dB gets a tick; others in 6s.
    /// Steps double for ranges over 50 dB. Pinned by shared/golden/chart.json.
    public static double FixedTickStep(double lower, double upper)
    {
        var step = lower % 5 == 0 && lower % 6 != 0 ? 5.0 : 6.0;
        return upper - lower > 50 ? step * 2 : step;
    }

    public static double LabelSpan(double width, double label = 100) => Math.Min(0.5, label / Math.Max(width - 60, 1));
}

/// Tone DNA radar geometry (RadarMath in ChartMath.swift). Pinned by shared/golden/radar.json and radar-axes.json.
/// Positions are offsets from the radar's centre, x to the right and y downwards; the axes follow clockwise from `start`.
public static class RadarMath
{
    /// First axis straight up.
    public const double TopStart = -Math.PI / 2;
    /// First axis to the right, as on the Tonefinder's Tone DNA screen. Every Tone DNA radar uses this.
    public const double TonefinderStart = 0;

    /// Direction of axis `index` of `count`, in radians, clockwise from `start`.
    public static double Angle(int index, int count, double start = TopStart) => start + index * 2 * Math.PI / Math.Max(count, 1);

    /// The centre of an axis name, measured from the radar's centre, so the whole name clears the outer ring.
    public static (double X, double Y) LabelCentre(int index, int count, double radius, double halfWidth, double halfHeight,
                                                   double gap, double start)
    {
        var a = Angle(index, count, start);
        return (Math.Cos(a) * (radius + halfWidth + gap), Math.Sin(a) * (radius + halfHeight + gap));
    }

    /// The largest radar whose axis names (`halfWidths`, one per axis) fit in `width` × `height`: its centre and radius.
    /// The names differ in length, so the centre can be off the middle sideways.
    public static (double X, double Y, double Radius) Fit(double width, double height, IReadOnlyList<double> halfWidths,
                                                          double halfHeight, double gap, double start)
    {
        double left = 0, right = 0, leftReach = 0, rightReach = 0, r = double.PositiveInfinity;
        for (var i = 0; i < halfWidths.Count; i++)
        {
            var a = Angle(i, halfWidths.Count, start);
            double c = Math.Cos(a), s = Math.Abs(Math.Sin(a));
            var extra = Math.Abs(c) * (halfWidths[i] + gap) + halfWidths[i];
            if (c < 0) { left = Math.Max(left, extra); leftReach = Math.Max(leftReach, -c); }
            else { right = Math.Max(right, extra); rightReach = Math.Max(rightReach, c); }
            if (s > 0.01) r = Math.Min(r, (height / 2 - s * (halfHeight + gap) - halfHeight - 1) / s);
        }
        var reach = leftReach + rightReach;
        if (reach > 0) r = Math.Min(r, (width - left - right) / reach);
        r = Math.Max(4, double.IsFinite(r) ? r : 4);
        return ((width - left - right - r * reach) / 2 + left + r * leftReach, height / 2, r);
    }

    /// The value (0–100, whole numbers) a pointer at (dx, dy) sets on axis `index`: how far along that axis it lies,
    /// as a share of the radius. Pointers beyond the end or behind the centre are clamped.
    public static double Value(double dx, double dy, int index, int count, double radius, double start = TopStart)
    {
        if (!(radius > 0) || !double.IsFinite(dx) || !double.IsFinite(dy)) return 0;
        var a = Angle(index, count, start);
        var along = (dx * Math.Cos(a) + dy * Math.Sin(a)) / radius * 100;
        return Math.Round(Math.Min(Math.Max(along, 0), 100), MidpointRounding.AwayFromZero);
    }

    /// Where the handle for axis `index` sits when it has `value` (0–100).
    public static (double X, double Y) Handle(double value, int index, int count, double radius, double start = TopStart)
    {
        var a = Angle(index, count, start);
        var v = Math.Min(Math.Max(value, 0), 100) / 100 * radius;
        return (Math.Cos(a) * v, Math.Sin(a) * v);
    }

    /// The axis whose handle is nearest the pointer, if one is within `reach`. The first wins a tie.
    public static int? NearestHandle(double dx, double dy, IReadOnlyList<double> values, double radius, double reach, double start = TopStart)
    {
        int? best = null;
        var bestDist = double.PositiveInfinity;
        for (var i = 0; i < values.Count; i++)
        {
            var (x, y) = Handle(values[i], i, values.Count, radius, start);
            var d = Math.Sqrt((dx - x) * (dx - x) + (dy - y) * (dy - y));
            if (d < bestDist) { best = i; bestDist = d; }
        }
        return bestDist <= reach ? best : null;
    }
}

/// How a similarity score ring is drawn (ScoreRingStyle in ChartMath.swift). Gold only: weaker matches fade.
public static class ScoreRingStyle
{
    /// Arc opacity: 1 for 75 and above, 0.75 from 50, 0.5 below.
    public static double Opacity(int score) => score >= 75 ? 1 : score >= 50 ? 0.75 : 0.5;

    /// What screen readers say for a ring.
    public static string Spoken(int score) => $"{score.ToString(System.Globalization.CultureInfo.InvariantCulture)} percent match";
}

/// Where the Tone Map puts its point names (UAT IN-04): C# counterpart of `PointLabels` in ChartMath.swift, pinned
/// by shared/golden/chart.json. Each name goes above its point if there's room, else below, right or left. A name
/// never covers another point or another name and stays inside the plot. Names that can't be placed are left out;
/// the point's name still shows on hover. Screen units, origin top left, y down.
public static class PointLabels
{
    /// A point to label: its centre, the radius of its marker and the size of its name.
    public sealed record Item(string Id, double X, double Y, double Radius, double Width, double Height);

    public enum Side { Above, Below, Right, Left }

    /// A placed name: the centre of its text.
    public sealed record Placed(string Id, Side Side, double X, double Y);

    /// Space between a marker and its name.
    public const double Gap = 3;

    readonly record struct Box(double L, double T, double R, double B)
    {
        public bool Overlaps(Box o) => L < o.R && o.L < R && T < o.B && o.T < B;
    }

    /// Places names in order, with `first` (the hovered point) placed before the rest. `first` always gets a name,
    /// above its point if nothing fits. `bounds` is the plot area.
    public static List<Placed> Place(IReadOnlyList<Item> items, (double Left, double Top, double Right, double Bottom) bounds, string? first = null)
    {
        var markers = items.Select(p => (p.Id, Box: new Box(p.X - p.Radius - 1, p.Y - p.Radius - 1, p.X + p.Radius + 1, p.Y + p.Radius + 1))).ToList();
        var ordered = items.Where(p => p.Id == first).Concat(items.Where(p => p.Id != first));
        var placed = new List<Box>();
        var output = new List<Placed>();
        foreach (var p in ordered)
        {
            (Side Side, double X, double Y)? chosen = null;
            foreach (var side in new[] { Side.Above, Side.Below, Side.Right, Side.Left })
            {
                var (cx, cy) = Centre(p, side);
                var box = new Box(cx - p.Width / 2, cy - p.Height / 2, cx + p.Width / 2, cy + p.Height / 2);
                if (box.L < bounds.Left || box.R > bounds.Right || box.T < bounds.Top || box.B > bounds.Bottom) continue;
                if (placed.Any(b => b.Overlaps(box))) continue;
                if (markers.Any(m => m.Id != p.Id && m.Box.Overlaps(box))) continue;
                chosen = (side, cx, cy);
                break;
            }
            if (chosen is null && p.Id == first)
            {
                var (cx, cy) = Centre(p, Side.Above);
                chosen = (Side.Above, cx, cy);
            }
            if (chosen is not { } c) continue;
            placed.Add(new Box(c.X - p.Width / 2, c.Y - p.Height / 2, c.X + p.Width / 2, c.Y + p.Height / 2));
            output.Add(new Placed(p.Id, c.Side, c.X, c.Y));
        }
        return output;
    }

    static (double X, double Y) Centre(Item p, Side side) => side switch
    {
        Side.Above => (p.X, p.Y - p.Radius - Gap - p.Height / 2),
        Side.Below => (p.X, p.Y + p.Radius + Gap + p.Height / 2),
        Side.Right => (p.X + p.Radius + Gap + p.Width / 2, p.Y),
        _ => (p.X - p.Radius - Gap - p.Width / 2, p.Y),
    };
}
