// TODO(core-merge): this whole folder is a stand-in for Core-A's Library.cs / Options.cs / Analysis.cs.
// The types here deliberately have the names and shapes the Core ports will have (Library, PickupView,
// ResolvedField, FieldSource, DnaSource, Fmt, Query, Metric, MetricDef), mirroring Sources/PickupLabCore.
// When Core-A lands: delete Services/Interim/, replace `using PickupLab.App.Interim;` with nothing (the Core
// types live in PickupLab.Core), and fix whatever member names differ. Nothing here writes to disk.
using PickupLab.Core;

namespace PickupLab.App.Interim;

public enum DnaSource { Device, Estimated }

/// Where a construction field's value came from.
public enum FieldSource { User, Device, Inferred, None }

public sealed record ResolvedField
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    /// Effective value ("" when unknown).
    public string Value { get; init; } = "";
    public FieldSource Source { get; init; } = FieldSource.None;
    public string? DeviceRaw { get; init; }
    /// Device value present but not in the option list.
    public bool Unmapped { get; init; }
    public bool IsList { get; init; }
    /// Kept in the database but not shown (see Options.HiddenFieldIds).
    public bool Hidden => Options.HiddenFieldIds.Contains(Id);
}

/// One physical pickup as the UI sees it: its captures, effective construction fields and Tone DNA.
public sealed class PickupView
{
    public required Pickup Pickup { get; init; }
    /// Newest first.
    public required IReadOnlyList<Capture> Captures { get; init; }
    /// Latest bench capture, else latest in-guitar.
    public required Capture Primary { get; init; }
    public Capture? Bench { get; init; }
    public Capture? InGuitar { get; init; }
    public required IReadOnlyList<ResolvedField> Fields { get; init; }
    public ToneDna Dna { get; init; } = ToneDna.Zero;
    public DnaSource DnaSource { get; init; } = DnaSource.Estimated;

    public string Id => Pickup.Id;
    public string Name => Pickup.Name;
    public IEnumerable<ResolvedField> VisibleFields => Fields.Where(f => !f.Hidden);
    public string Field(string id) => Fields.FirstOrDefault(f => f.Id == id)?.Value ?? "";
    public bool HasInGuitar => InGuitar is not null;
    public bool HasBench => Bench is not null;
}

/// Everything loaded from disk plus derived data. Immutable snapshot; rebuilt after each change.
public sealed class Library
{
    public IReadOnlyList<Capture> Captures { get; }
    public IReadOnlyList<Pickup> Pickups { get; }
    public OptionsConfig Options { get; }
    public IReadOnlyList<SyncLogEntry> SyncLog { get; }
    /// Active pickups only: what the library, compare, explore tools and reports use.
    public IReadOnlyList<PickupView> Views { get; }
    /// Every pickup with captures, including hidden and archived ones.
    public IReadOnlyList<PickupView> AllViews { get; }
    /// Shared dB scale for response charts, so every pickup is drawn on the same axis.
    public (double Lo, double Hi) ResponseRange { get; }

    public static readonly Library Empty = new([], [], PickupLab.Core.Options.Defaults, []);

    /// Highest frequency worth charting.
    public const double ChartMaxHz = 10_000;

    public Library(IReadOnlyList<Capture> captures, IReadOnlyList<Pickup> pickups, OptionsConfig options, IReadOnlyList<SyncLogEntry> syncLog)
    {
        Captures = captures;
        Pickups = pickups;
        Options = options;
        SyncLog = syncLog;
        ResponseRange = ComputeResponseRange(captures);

        var byId = new Dictionary<string, Capture>();
        foreach (var c in captures) byId.TryAdd(c.Id, c);
        var outList = new List<PickupView>();
        foreach (var p in pickups)
        {
            var caps = p.CaptureIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            if (caps.Count == 0) continue;
            caps.Sort(NewerFirst);
            var bench = caps.FirstOrDefault(c => !c.InGuitar);
            var ig = caps.FirstOrDefault(c => c.InGuitar);
            var primary = bench ?? ig!;
            var device = new Dictionary<string, string>(ig?.DeviceConstruction ?? []);
            foreach (var (k, v) in bench?.DeviceConstruction ?? []) device[k] = v;
            var fields = InterimOptions.Resolve(options, device, p.Construction, primary.Name);
            // TODO(core-merge): DnaModel.Fit / Effective gives an estimate when the device didn't rate the capture.
            // Until then only real device ratings are shown; all-100s means "not rated" (Parser.swift).
            var deviceDna = primary.DeviceDna is { } d && !TonefinderParser.IsSaturated(d) ? d : null;
            outList.Add(new PickupView
            {
                Pickup = p, Captures = caps, Primary = primary, Bench = bench, InGuitar = ig, Fields = fields,
                Dna = deviceDna ?? ToneDna.Zero, DnaSource = deviceDna is null ? DnaSource.Estimated : DnaSource.Device,
            });
        }
        outList.Sort((a, b) => NewerFirst(a.Primary, b.Primary));
        AllViews = outList;
        Views = outList.Where(v => v.Pickup.IsVisible).ToList();
    }

    /// Newest first: by measured (or imported) date, then version.
    static int NewerFirst(Capture a, Capture b)
    {
        var c = string.CompareOrdinal(b.SortDate, a.SortDate);
        return c != 0 ? c : b.Version.CompareTo(a.Version);
    }

    /// dB range covering every capture up to 10 kHz. Top = largest peak + 25%; bottom rounded down to 6 dB.
    public static (double Lo, double Hi) ComputeResponseRange(IEnumerable<Capture> captures, double fMin = 20, double fMax = ChartMaxHz)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (var c in captures)
        {
            foreach (var vals in new[] { c.Data.Loaded, c.Data.Unloaded })
            {
                for (var i = 0; i < c.Data.Freq.Count && i < vals.Count; i++)
                {
                    var f = c.Data.Freq[i];
                    if (f < fMin || f > fMax || vals[i] is not { } x || !double.IsFinite(x)) continue;
                    lo = Math.Min(lo, x); hi = Math.Max(hi, x);
                }
            }
        }
        if (!double.IsFinite(lo) || !double.IsFinite(hi)) return (-30, 20);
        var top = Math.Ceiling(hi > 0 ? hi * 1.25 : hi + Math.Abs(hi) * 0.25 + 1);
        var bottom = Math.Floor(lo / 6) * 6;
        return (bottom, Math.Max(top, bottom + 6));
    }

    public SyncLogEntry? LastSync => SyncLog.Count > 0 ? SyncLog[0] : null;
    public PickupView? View(string id) => AllViews.FirstOrDefault(v => v.Id == id);
    public Capture? CaptureById(string id) => Captures.FirstOrDefault(c => c.Id == id);

    /// Distinct values present for a field, for filter menus.
    public IReadOnlyList<string> Values(string fieldId) =>
        Views.Select(v => v.Field(fieldId)).Where(s => s.Length > 0).Distinct().Order(StringComparer.Ordinal).ToList();
}
