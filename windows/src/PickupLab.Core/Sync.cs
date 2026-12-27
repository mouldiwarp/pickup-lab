// C# counterpart of `enum Sync` in Sources/PickupLabCore/Store.swift.
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PickupLab.Core;

public static partial class Sync
{
    public static string Sha256(byte[] d) => Convert.ToHexStringLower(SHA256.HashData(d));

    public static string CaptureId(byte[] d) => Sha256(d)[..16];

    /// Curve equality that treats missing (nan) points as equal.
    public static bool SameCurves(CurveData a, CurveData b)
    {
        static bool Eq(IReadOnlyList<double?> x, IReadOnlyList<double?> y)
        {
            if (x.Count != y.Count) return false;
            for (var i = 0; i < x.Count; i++)
            {
                var (p, q) = (x[i], y[i]);
                if (p is null && q is null) continue;
                if (p is null || q is null) return false;
                if (!((double.IsNaN(p.Value) && double.IsNaN(q.Value)) || p.Value == q.Value)) return false;
            }
            return true;
        }
        return Eq(a.Freq.Select(f => (double?)f).ToList(), b.Freq.Select(f => (double?)f).ToList())
            && Eq(a.Unloaded, b.Unloaded) && Eq(a.Loaded, b.Loaded);
    }

    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex NonSlug();

    public static string Slug(string s)
    {
        var t = NonSlug().Replace(s.ToLowerInvariant(), "-").Trim('-');
        return t.Length == 0 ? "pickup" : t;
    }

    public static Pickup NewPickup(string name, IReadOnlyList<Pickup> existing)
    {
        var b = Slug(name);
        var id = b;
        var i = 2;
        while (existing.Any(p => p.Id == id)) { id = $"{b}-{i}"; i++; }
        var now = Iso.Now();
        return new Pickup
        {
            Id = id, Name = name, CaptureIds = [], Construction = [], Maker = "", Model = "", Serial = "", Guitar = "",
            Notes = "", Tags = [], CreatedAt = now, UpdatedAt = now,
        };
    }

    /// The highest version of `fileName` (the first one found on a tie, like Swift's `max(by:)`).
    internal static Capture? LatestVersion(IEnumerable<Capture> captures, string fileName)
    {
        Capture? best = null;
        foreach (var c in captures)
            if (c.FileName == fileName && (best is null || best.Version < c.Version)) best = c;
        return best;
    }

    /// Keep a capture file in raw/<day measured>/ under the name it had on the Tonefinder. If that day already holds a
    /// different file by the same name (re-measured), this one goes in versions/2/, versions/3/…; an identical copy is
    /// reused. Libraries from 2.0.0 also hold repeats named "NAME (2).txt", and those from before 0.4.0 names ending
    /// "__<8 hex>.txt"; all are read.
    internal static string SaveRaw(byte[] bytes, string hash, string stem, string day, DataPaths paths)
    {
        var safe = Store.UnsafeChars().Replace(stem, "_");
        var (rel, exists) = RawSpot(hash, safe, $"raw/{day}", paths);
        if (!exists)
        {
            var abs = paths.RawFile(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(abs)!);
            FileUtil.WriteNew(abs, bytes);
        }
        return rel;
    }

    /// Where a raw file named `stem`.txt belongs in `dir` ("raw/<day>"): an identical copy that's already there, or the
    /// first free place. A number is taken if either style of repeat uses it, so old and new repeats stay in one order.
    internal static (string Rel, bool Exists) RawSpot(string hash, string stem, string dir, DataPaths paths)
    {
        for (var n = 1; ; n++)
        {
            string[] places = n == 1 ? [$"{dir}/{stem}.txt"] : [$"{dir}/versions/{n}/{stem}.txt", $"{dir}/{stem} ({n}).txt"];
            var taken = places.Where(p => File.Exists(paths.RawFile(p))).ToList();
            if (taken.Count == 0) return (places[0], false);
            foreach (var rel in taken)
                try { if (Sha256(File.ReadAllBytes(paths.RawFile(rel))) == hash) return (rel, true); } catch { }
        }
    }

    /// Orders raw files (paths with forward slashes) by folder, device file name, then repeat number, whichever way the
    /// repeat was saved ("versions/2/NAME.txt" or "NAME (2).txt"). The path itself settles ties.
    internal static IEnumerable<string> InRawOrder(IEnumerable<string> files) => files
        .Select(path =>
        {
            var dirs = path.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
            var file = dirs.Count == 0 ? "" : dirs[^1];
            if (dirs.Count > 0) dirs.RemoveAt(dirs.Count - 1);
            var number = 1L;
            if (dirs.Count >= 2 && dirs[^2] == "versions" && long.TryParse(dirs[^1], out var n))
            {
                number = n;
                dirs.RemoveRange(dirs.Count - 2, 2);
            }
            else if (RepeatSuffix().Match(file) is { Success: true } m && long.TryParse(m.Groups[1].Value, out var k)) number = k;
            return (Path: path, Dir: string.Join('/', dirs), Name: DeviceFileName(file), Number: number);
        })
        .OrderBy(f => f.Dir, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal)
        .ThenBy(f => f.Number).ThenBy(f => f.Path, StringComparer.Ordinal)
        .Select(f => f.Path);

    [GeneratedRegex(@" \(([0-9]+)\)\.txt$")] private static partial Regex RepeatSuffix();

    /// The device file name a raw copy was saved under: "NAME.txt" from "NAME (2).txt" or an older "NAME__1a2b3c4d.txt".
    public static string DeviceFileName(string rawName) => RawSuffix().Replace(rawName, ".txt");

    [GeneratedRegex(@"(__[0-9a-f]{8}| \([0-9]+\))\.txt$")] private static partial Regex RawSuffix();

    /// Store raw bytes (never overwritten), parse, and add to the in-memory DBs.
    /// Returns the capture, or null if those exact bytes are already known (or were deleted from the library).
    public static Capture? ImportBytes(byte[] bytes, string fileName, int deviceSize, CapturesDb caps, PickupsDb picks,
                                       DataPaths paths, InGuitarRule rule, string? existingRawPath = null)
    {
        var hash = Sha256(bytes);
        var id = hash[..16];
        if (caps.Captures.Any(c => c.Id == id)) return null;
        if (caps.DeletedIds?.Contains(id) == true) return null;

        var stem = Store.TxtSuffix().Replace(fileName, "");
        var parsed = TonefinderParser.Parse(Encoding.UTF8.GetString(bytes), stem);
        var now = Iso.Now();

        var rawPath = existingRawPath;
        if (rawPath is null)
        {
            var day = Prefix(parsed.MeasuredAt ?? now, 10);
            rawPath = SaveRaw(bytes, hash, stem, day, paths);
        }

        var previous = LatestVersion(caps.Captures, fileName);
        var pickup = previous is null ? null : picks.Pickups.FirstOrDefault(p => p.Id == previous.PickupId);
        if (pickup is null)
        {
            pickup = NewPickup(parsed.Name, picks.Pickups);
            picks.Pickups.Add(pickup);
        }

        var capture = new Capture
        {
            Id = id, Sha256 = hash, FileName = fileName, DeviceSize = deviceSize, RawPath = rawPath, ImportedAt = now,
            InGuitar = rule.Matches(fileName, parsed.Integrity),
            Version = (previous?.Version ?? 0) + 1, PreviousId = previous?.Id, PickupId = pickup.Id,
            Name = parsed.Name, MeasuredAt = parsed.MeasuredAt, Comments = parsed.Comments, Metrics = parsed.Metrics,
            Integrity = parsed.Integrity, DeviceDna = parsed.DeviceDna, DeviceConstruction = parsed.DeviceConstruction,
            Meta = parsed.Meta, Data = parsed.Data, HasUnloaded = parsed.HasUnloaded, HasLoaded = parsed.HasLoaded,
        };
        caps.Captures.Add(capture);
        pickup.CaptureIds.Add(id);
        pickup.UpdatedAt = now;
        return capture;
    }

    static string Prefix(string s, int n) => s.Length > n ? s[..n] : s;
}
