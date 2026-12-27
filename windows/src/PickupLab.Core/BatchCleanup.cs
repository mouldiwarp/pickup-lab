namespace PickupLab.Core;

/// What happens in the library when batches are cleaned up. The Tonefinder's files are a separate choice.
public enum BatchLibraryChoice { Leave, Pickups, Everything }

/// What can be tidied away for some batches: their files on the Tonefinder, and their pickups in the library.
/// Working this out changes nothing. Swift: BatchCleanup.
public sealed class BatchCleanup
{
    public sealed record KeptPickup(string Name, string Reason);

    public IReadOnlyList<string> BatchIds { get; }
    /// Every measurement in the batches, retests included.
    public IReadOnlySet<string> CaptureIds { get; }
    /// The batches' pickups that can be deleted, in batch order.
    public IReadOnlyList<PickupView> Pickups { get; }
    /// Pickups that stay whatever is chosen, and why.
    public IReadOnlyList<KeptPickup> Kept { get; }

    /// A pickup stays when it also holds a measurement from outside these batches (it was merged, say), or when it's
    /// the master of a batch that isn't being cleaned up. A batch's own master isn't one of its pickups.
    public BatchCleanup(IReadOnlySet<string> ids, Library library)
    {
        var chosen = library.Batches.Where(b => ids.Contains(b.Id)).ToList();
        BatchIds = chosen.Select(b => b.Id).ToList();
        var attempts = chosen.SelectMany(b => b.Units).SelectMany(u => u.Attempts).ToList();
        var captures = attempts.Select(a => a.Run.CaptureId).ToHashSet();
        CaptureIds = captures;
        var pickups = new List<PickupView>();
        var kept = new List<KeptPickup>();
        foreach (var id in attempts.Select(a => a.PickupId).OfType<string>().Distinct())
        {
            if (library.View(id) is not { IsSample: false } v) continue;
            if (library.Batches.FirstOrDefault(b => !ids.Contains(b.Id) && b.ReferencePickupId == id) is { } b)
                kept.Add(new(v.Name, $"it's the master of {b.Title}"));
            else if (v.Captures.Any(c => !captures.Contains(c.Id))) kept.Add(new(v.Name, "it also has other measurements"));
            else pickups.Add(v);
        }
        Pickups = pickups;
        Kept = kept;
    }
}

public sealed partial class Store
{
    /// Which of the Tonefinder's files are these captures: those with a verified copy here, which can be deleted, and
    /// the names of those without one, which can't.
    public (List<DeviceFile> Verified, List<string> Unverified) DeviceFilesOf(IReadOnlySet<string> captureIds, IReadOnlyList<DeviceFile> listing)
    {
        lock (_gate)
        {
            CapturesDb db;
            try { db = LoadCaptures(); } catch { return ([], []); }
            var ok = new List<DeviceFile>();
            var not = new List<string>();
            foreach (var f in listing)
            {
                if (!db.Index.TryGetValue(f.Name, out var e) || !captureIds.Contains(e.CaptureId)) continue;
                if (HasVerifiedBackup(f.Name, f.Size, db)) ok.Add(f); else not.Add(f.Name);
            }
            return (ok, not);
        }
    }
}
