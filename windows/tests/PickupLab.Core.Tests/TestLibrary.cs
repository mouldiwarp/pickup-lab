using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PickupLab.Core.Tests;

/// Builds the same in-memory library as GoldenTests.swift's `build()` and `synthetic()`, without the Store/Sync port:
/// captures and pickups are made the way Swift's `Sync.importBytes` makes them (no files are written).
public static class TestLibrary
{
    /// Import order used by GoldenTests.swift (it decides pickup and capture order).
    public static readonly string[] SwiftFixtureOrder = ["G_PAF.txt", "PAF_BRIDGE.txt", "GIBSON_BURST2_#1.txt", "SEYMOUR_-_JB.txt"];

    public sealed record Built(CapturesDb Caps, PickupsDb Picks, Library Library);

    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// Sync.slug.
    public static string Slug(string s)
    {
        var t = Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return t.Length == 0 ? "pickup" : t;
    }

    const string Now = "2026-12-10T12:00:00.000Z";

    /// Sync.importBytes without the raw-file write.
    public static Capture? Import(byte[] bytes, string fileName, int deviceSize, CapturesDb caps, PickupsDb picks, InGuitarRule rule)
    {
        var hash = Sha256(bytes);
        var id = hash[..16];
        if (caps.Captures.Any(c => c.Id == id) || caps.DeletedIds?.Contains(id) == true) return null;
        var stem = Regex.Replace(fileName, @"\.txt$", "", RegexOptions.IgnoreCase);
        var parsed = TonefinderParser.Parse(System.Text.Encoding.UTF8.GetString(bytes), stem);
        var day = parsed.MeasuredAt is { } m ? m[..Math.Min(10, m.Length)] : Now[..10];
        var safe = Regex.Replace(stem, @"[/\\:]", "_");
        var rawPath = $"raw/{day}/{safe}__{hash[..8]}.txt";

        var previous = caps.Captures.Where(c => c.FileName == fileName).MaxBy(c => c.Version);
        var pi = previous is null ? -1 : picks.Pickups.FindIndex(p => p.Id == previous.PickupId);
        if (pi < 0)
        {
            var baseId = Slug(parsed.Name);
            var pid = baseId;
            for (var i = 2; picks.Pickups.Any(p => p.Id == pid); i++) pid = $"{baseId}-{i}";
            picks.Pickups.Add(new Pickup { Id = pid, Name = parsed.Name, CreatedAt = Now, UpdatedAt = Now });
            pi = picks.Pickups.Count - 1;
        }
        var capture = new Capture
        {
            Id = id, Sha256 = hash, FileName = fileName, DeviceSize = deviceSize, RawPath = rawPath, ImportedAt = Now,
            InGuitar = rule.Matches(fileName, parsed.Integrity), Version = (previous?.Version ?? 0) + 1, PreviousId = previous?.Id,
            PickupId = picks.Pickups[pi].Id, Name = parsed.Name, MeasuredAt = parsed.MeasuredAt, Comments = parsed.Comments,
            Metrics = parsed.Metrics, Integrity = parsed.Integrity, DeviceDna = parsed.DeviceDna,
            DeviceConstruction = parsed.DeviceConstruction, Meta = parsed.Meta, Data = parsed.Data,
            HasUnloaded = parsed.HasUnloaded, HasLoaded = parsed.HasLoaded,
        };
        caps.Captures.Add(capture);
        picks.Pickups[pi].CaptureIds.Add(id);
        picks.Pickups[pi].UpdatedAt = Now;
        return capture;
    }

    public static Built Build()
    {
        var caps = new CapturesDb();
        var picks = new PickupsDb();
        foreach (var f in SwiftFixtureOrder) Import(Shared.FixtureBytes(f), f, 1, caps, picks, new InGuitarRule());
        return new(caps, picks, new Library(caps.Captures, picks.Pickups, Options.Defaults, []));
    }

    /// Enough bench captures with device Tone DNA (≥4) for the fitted model, made deterministically from the fixtures.
    public static List<Capture> Synthetic(IReadOnlyList<Capture> baseCaps)
    {
        var bench = baseCaps.Where(c => !c.InGuitar).ToList();
        var output = new List<Capture>(baseCaps);
        for (var bi = 0; bi < bench.Count; bi++)
        {
            var c = bench[bi];
            for (var i = 0; i < 3; i++)
            {
                var s = c.Copy();
                s.Id = $"synth{bi}{i}{c.Id[..Math.Min(8, c.Id.Length)]}";
                s.PickupId = $"synth-{bi}-{i}";
                double k = i + 1;
                s.Metrics.InductanceH = c.Metrics.InductanceH * (1 + 0.07 * k);
                s.Metrics.LoadedResonantHz = c.Metrics.LoadedResonantHz * (1 - 0.05 * k);
                s.Metrics.SeriesQ = c.Metrics.SeriesQ * (1 + 0.03 * k);
                s.Data.Loaded = c.Data.Loaded.Select(x => x + 0.4 * k).ToList();
                s.DeviceDna = new ToneDna(40 + 7 * k + bi * 5, 55 - 4 * k + bi * 3, 45 + 5 * k - bi * 2, 50 + 3 * k, 60 - 6 * k + bi * 4);
                output.Add(s);
            }
        }
        return output;
    }

    // MARK: - JSON helpers matching GoldenTests.swift's j(...) (nil and non-finite → null)

    public static JsonNode? J(double? v) => v is { } x && double.IsFinite(x) ? JsonValue.Create(x) : null;
    public static JsonNode? J(string? v) => v is null ? null : JsonValue.Create(v);
    public static JsonArray J(IEnumerable<double?> a) => new(a.Select(J).ToArray());
    public static JsonArray Arr(IEnumerable<double> a) => new(a.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
    public static JsonArray Arr(IEnumerable<string> a) => new(a.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());

    public static JsonNode? J(ToneDna? d)
    {
        if (d is null) return null;
        var o = new JsonObject();
        foreach (var a in DnaAxes.All) o[a.Id()] = d[a];
        return o;
    }

    public static JsonObject J(ResolvedField f) => new()
    {
        ["id"] = f.Id, ["label"] = f.Label, ["value"] = f.Value, ["source"] = f.Source.Id(), ["deviceRaw"] = J(f.DeviceRaw),
        ["unmapped"] = f.Unmapped, ["isList"] = f.IsList, ["hidden"] = f.Hidden,
    };
}
