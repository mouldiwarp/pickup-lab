namespace PickupLab.Reports;

/// Placing peak labels on a ScottPlot chart (screen and print). ScottPlot has nothing like Swift Charts' annotation
/// overflow resolution, so this does the two parts the Mac chart gets for free: stacking labels of nearby peaks,
/// and keeping labels inside the plot.
public static class PeakLabels
{
    /// Stack level for each peak (0 = just above its point), given frequencies in ascending order: a peak closer than
    /// `nearDecades` to one already placed takes the lowest level not used by those neighbours.
    public static int[] Levels(IReadOnlyList<double> hz, double nearDecades)
    {
        var levels = new int[hz.Count];
        for (var i = 0; i < hz.Count; i++)
        {
            var taken = new HashSet<int>();
            for (var j = 0; j < i; j++)
                if (Math.Abs(Math.Log10(hz[j] / hz[i])) < nearDecades) taken.Add(levels[j]);
            while (taken.Contains(levels[i])) levels[i]++;
        }
        return levels;
    }

    /// For a range that scales to the data: the top of the level range raised (to a whole dB) so every label fits
    /// above its point. `above` is each label's height plus gap above its point, in the same units as `plotHeight`.
    public static double Top(IEnumerable<(double Y, double Above)> labels, double yMin, double yMax, double plotHeight)
    {
        var top = yMax;
        foreach (var (y, above) in labels)
        {
            if (above >= plotHeight * 0.6) continue; // no room however high the range goes
            top = Math.Max(top, (y * plotHeight - above * yMin) / (plotHeight - above));
        }
        return Math.Ceiling(top - 1e-9);
    }

    /// Where to anchor a label so it stays inside a fixed range: its point, or lower if it would run off the top.
    public static double Anchor(double y, double above, double yMin, double yMax, double plotHeight) =>
        Math.Min(y, yMax - above * (yMax - yMin) / Math.Max(plotHeight, 1));
}
