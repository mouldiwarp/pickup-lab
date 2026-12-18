using System.Text;
using System.Text.Json.Serialization;

namespace PickupLab.Core;

/// Reference captures of well-known pickups from the Tonefinder's makers, built into the app so a new library has
/// something to compare against (SampleLibrary.swift). They are never written to the data folder: <see cref="Merged"/>
/// adds them to what was loaded, so backups, other apps reading the library and the storage format are unchanged.
/// Samples can't be edited, merged, split, re-synced or deleted; they can only be archived (remembered in
/// db/samples.json) and brought back. The files are in shared/sample-library; tools/HelpGen embeds them.
public static partial class SampleLibrary
{
    /// Pickup ids of samples start with this. <see cref="Sync.Slug"/> never makes a colon, so a user pickup can't collide.
    public const string IdPrefix = "sample:";
    /// Tag on every sample pickup (the second tag is its group, e.g. "Strat pickups").
    public const string Tag = "Sample";
    /// "Imported" date of every sample (the files carry no usable measurement date).
    public const string Date = "2026-01-01T00:00:00.000Z";
    public const string Notes = "Sample data from the Tonefinder reference library, built into Pickup Lab. It can't be edited or deleted; archive it to take it out of the library.";

    public static bool IsSample(string pickupId) => pickupId.StartsWith(IdPrefix, StringComparison.Ordinal);

    internal sealed record Entry(string Id, string File, string Name, string Group, string Sha256, string Base64);

    /// One sample. Callers get copies from <see cref="Merged"/>; these instances are shared and never changed.
    public sealed record Item(Capture Capture, Pickup Pickup, byte[] Bytes);

    static readonly Lazy<IReadOnlyList<Item>> items = new(() => Entries.Select(Make).OfType<Item>().ToList());

    /// Every sample, parsed once.
    public static IReadOnlyList<Item> Items => items.Value;

    public static IReadOnlyList<string> Ids => Items.Select(i => i.Pickup.Id).ToList();

    static Item? Make(Entry e)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(e.Base64); } catch (FormatException) { return null; }
        if (Sync.Sha256(bytes) != e.Sha256) return null;
        var stem = Store.TxtSuffix().Replace(e.File, "");
        ParsedCapture p;
        try { p = TonefinderParser.Parse(Encoding.UTF8.GetString(bytes), stem); } catch { return null; }
        var cid = e.Sha256[..16];
        // Integrity flags are left out: the reference files carry source notes ("Info from www") in that column.
        var capture = new Capture
        {
            Id = cid, Sha256 = e.Sha256, FileName = e.File, DeviceSize = bytes.Length, RawPath = "", ImportedAt = Date,
            InGuitar = false, Version = 1, PreviousId = null, PickupId = e.Id, Name = e.Name, MeasuredAt = p.MeasuredAt,
            Comments = p.Comments, Metrics = p.Metrics, Integrity = [], DeviceDna = p.DeviceDna,
            DeviceConstruction = p.DeviceConstruction, Meta = p.Meta, Data = p.Data, HasUnloaded = p.HasUnloaded,
            HasLoaded = p.HasLoaded,
        };
        var pickup = new Pickup
        {
            Id = e.Id, Name = e.Name, CaptureIds = [cid], Notes = Notes, Tags = [Tag, e.Group], CreatedAt = Date, UpdatedAt = Date,
        };
        return new Item(capture, pickup, bytes);
    }

    /// The library as loaded from disk plus the samples, with archived ones marked. A sample whose file the user has
    /// imported themselves (same capture id) is left out, so their own copy is the only one.
    public static (List<Capture> Captures, List<Pickup> Pickups) Merged(IEnumerable<Capture> captures, IEnumerable<Pickup> pickups, SampleState state)
    {
        var caps = captures.ToList();
        var picks = pickups.ToList();
        if (state.Hidden) return (caps, picks);
        var have = caps.Select(c => c.Id).ToHashSet();
        var archived = state.Archived.ToHashSet();
        foreach (var item in Items)
        {
            if (have.Contains(item.Capture.Id)) continue;
            var p = item.Pickup.Copy();
            if (archived.Contains(p.Id)) p.Status = PickupStatus.Archived;
            caps.Add(item.Capture.Copy());
            picks.Add(p);
        }
        return (caps, picks);
    }
}

/// Which samples the user has archived, and whether they've hidden all of them ("Hide sample data" on the Library
/// page, which leaves them out of every page while it's on). db/samples.json; missing means none archived, shown.
public sealed class SampleState
{
    [JsonPropertyName("archived")] public List<string> Archived { get; set; } = [];
    [JsonPropertyName("hidden")] public bool Hidden { get; set; }
}

public static class SampleExtensions
{
    extension(Pickup p)
    {
        /// A built-in sample (read-only).
        public bool IsSample => SampleLibrary.IsSample(p.Id);
    }

    extension(PickupView v)
    {
        public bool IsSample => v.Pickup.IsSample;
    }
}
