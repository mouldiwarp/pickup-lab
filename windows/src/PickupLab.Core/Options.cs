// C# counterpart of the logic in Sources/PickupLabCore/Options.swift (matching, resolving, grouping and pairing).
// The seed lists are in OptionsData.cs.
using System.Text.RegularExpressions;

namespace PickupLab.Core;

public static partial class Options
{
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"(^|[^A-Z])NECK([^A-Z]|$)")] private static partial Regex NeckWord();
    [GeneratedRegex(@"(^|[^A-Z])BRIDGE([^A-Z]|$)")] private static partial Regex BridgeWord();
    [GeneratedRegex(@"(^|[^A-Z])(MID|MIDDLE)([^A-Z]|$)")] private static partial Regex MiddleWord();

    internal static string Norm(string s) => Spaces().Replace(TonefinderParser.TrimWs(s).ToUpperInvariant(), " ");

    static readonly OptionsConfig BuiltIn = Defaults;

    /// Exact (case/space-insensitive) match against value, label or alias. A library keeps the lists saved when it was
    /// made, so built-in aliases added since (such as "ENAMEL" for Plain enamel) also count, for an item the saved
    /// list still has. The saved list is checked first, so the user's own aliases win. Port of Options.match.
    public static OptionItem? Match(OptionList list, string? raw)
    {
        if (raw is null || TonefinderParser.TrimWs(raw).Length == 0) return null;
        var n = Norm(raw);
        OptionItem? Find(OptionList l) =>
            l.Items.FirstOrDefault(i => Norm(i.Value) == n || Norm(i.Label) == n || i.Aliases.Any(a => Norm(a) == n));
        if (Find(list) is { } m) return m;
        if (BuiltIn.Lists.FirstOrDefault(l => l.Id == list.Id) is not { } builtIn || Find(builtIn) is not { } d) return null;
        return list.Items.FirstOrDefault(i => Norm(i.Value) == Norm(d.Value));
    }

    /// Infer position from a device pickup_class string or a capture name (e.g. "P90 NECK", "TESLA_HB_BRIDGE").
    public static string? InferPosition(params string?[] sources)
    {
        foreach (var s in sources)
        {
            if (s is null) continue;
            var t = s.ToUpperInvariant();
            if (NeckWord().IsMatch(t)) return "Neck";
            if (BridgeWord().IsMatch(t)) return "Bridge";
            if (MiddleWord().IsMatch(t)) return "Middle";
        }
        return null;
    }

    /// Text that means "no value" in a device field ("n.a.", "Pending" …), compared lower-case.
    static readonly HashSet<string> Placeholders = ["n.a.", "n.a", "na", "n/a", "n.v.", "pending", "-", "--", "?", "unknown", "nan"];
    /// Free fields that hold a number (with or without a unit, e.g. "18 grams" or "5500 x 2 coils").
    public static readonly HashSet<string> NumericFreeFieldIds = ["turns", "wireTension", "fillingFactor", "heightCoil", "coreLength", "coreWidth"];

    /// A device value as the app uses it: null (not set) when it's empty, a placeholder, or text with no number in a
    /// field that holds a number (e.g. "by hand" as a fill factor). The capture keeps the original text.
    public static string? DeviceValue(string? raw, bool numeric = false)
    {
        if (raw is null) return null;
        var t = TonefinderParser.TrimWs(raw);
        if (t.Length == 0 || Placeholders.Contains(t.ToLowerInvariant())) return null;
        if (numeric && !t.Any(char.IsNumber)) return null;
        return t;
    }

    /// Combine device values (normalised through option aliases) with user overrides.
    public static List<ResolvedField> Resolve(OptionsConfig options, IReadOnlyDictionary<string, string> device,
                                              IReadOnlyDictionary<string, string> overrides, string captureName = "")
    {
        static string? Get(IReadOnlyDictionary<string, string> d, string? k) => k is not null && d.TryGetValue(k, out var v) ? v : null;
        var output = new List<ResolvedField>();
        foreach (var list in options.Lists)
        {
            var user = Get(overrides, list.Id) ?? "";
            var deviceRaw = DeviceValue(Get(device, list.DeviceKey));
            if (user.Length > 0)
                output.Add(new(list.Id, list.Label, user, ResolvedField.SourceKind.User, deviceRaw, isList: true));
            else if (!string.IsNullOrEmpty(deviceRaw))
            {
                var m = Match(list, deviceRaw);
                output.Add(new(list.Id, list.Label, m?.Value ?? deviceRaw, ResolvedField.SourceKind.Device, deviceRaw,
                    unmapped: m is null, isList: true));
            }
            else if (list.Id == "position" && InferPosition(DeviceValue(Get(device, "pickup_class")), captureName) is { } p)
                output.Add(new(list.Id, list.Label, p, ResolvedField.SourceKind.Inferred, isList: true));
            else
                output.Add(new(list.Id, list.Label, "", ResolvedField.SourceKind.None, isList: true));
        }
        foreach (var f in FreeFields)
        {
            var user = Get(overrides, f.Id) ?? "";
            var deviceRaw = DeviceValue(Get(device, f.DeviceKey), NumericFreeFieldIds.Contains(f.Id));
            if (user.Length > 0) output.Add(new(f.Id, f.Label, user, ResolvedField.SourceKind.User, deviceRaw));
            else if (!string.IsNullOrEmpty(deviceRaw)) output.Add(new(f.Id, f.Label, deviceRaw, ResolvedField.SourceKind.Device, deviceRaw));
            else output.Add(new(f.Id, f.Label, "", ResolvedField.SourceKind.None));
        }
        // On humbuckers the Tonefinder reads polarity on the slug (screw) coil, so say so.
        var type = output.FirstOrDefault(x => x.Id == "pickupType")?.Value.ToLowerInvariant() ?? "";
        if (type.Contains("humbucker", StringComparison.Ordinal) && output.FirstOrDefault(x => x.Id == "polarity") is { } pol)
            pol.Label = "Polarity (slug coil)";
        return output;
    }
}

public sealed class ResolvedField : IEquatable<ResolvedField>
{
    public enum SourceKind { User, Device, Inferred, None }

    public string Id { get; set; }
    public string Label { get; set; }
    /// Effective value ("" when unknown).
    public string Value { get; set; }
    public SourceKind Source { get; set; }
    public string? DeviceRaw { get; set; }
    /// Device value present but not in the option list.
    public bool Unmapped { get; set; }
    public bool IsList { get; set; }

    /// Kept in the database but not shown (see Options.HiddenFieldIds).
    public bool Hidden => Options.HiddenFieldIds.Contains(Id);

    public ResolvedField(string id, string label, string value, SourceKind source, string? deviceRaw = null,
                         bool unmapped = false, bool isList = false)
    {
        Id = id; Label = label; Value = value; Source = source; DeviceRaw = deviceRaw; Unmapped = unmapped; IsList = isList;
    }

    public bool Equals(ResolvedField? o) => o is not null && Id == o.Id && Label == o.Label && Value == o.Value && Source == o.Source
        && DeviceRaw == o.DeviceRaw && Unmapped == o.Unmapped && IsList == o.IsList;
    public override bool Equals(object? obj) => Equals(obj as ResolvedField);
    public override int GetHashCode() => HashCode.Combine(Id, Label, Value, Source, DeviceRaw, Unmapped, IsList);
}

public static class ResolvedSourceExtensions
{
    /// Raw value as in Swift ("user", "device", "inferred", "none").
    public static string Id(this ResolvedField.SourceKind s) => s.ToString().ToLowerInvariant();
}

// MARK: - Grouping and pairing

public sealed record GroupSuggestion(string A, string B, string Reason)
{
    public string Id => A + "|" + B;
}

/// Another pickup holding versions of one of this pickup's analyser files (after a split, say).
public sealed record SameFileLink(string PickupId, List<string> FileNames, List<int> Versions)
{
    public bool Equals(SameFileLink? o) => o is not null && PickupId == o.PickupId
        && FileNames.SequenceEqual(o.FileNames) && Versions.SequenceEqual(o.Versions);
    public override int GetHashCode() => PickupId.GetHashCode();
}

public static partial class Grouping
{
    /// Other pickups that hold versions of the same analyser files as `pickupId`, so they can be merged back.
    public static List<SameFileLink> SameFile(string pickupId, IEnumerable<Pickup> pickups, IReadOnlyList<Capture> captures)
    {
        var mine = captures.Where(c => c.PickupId == pickupId).Select(c => c.FileName.ToLowerInvariant()).ToHashSet();
        if (mine.Count == 0) return [];
        var out_ = new List<SameFileLink>();
        foreach (var p in pickups.Where(p => p.Id != pickupId))
        {
            var shared = captures.Where(c => c.PickupId == p.Id && mine.Contains(c.FileName.ToLowerInvariant())).ToList();
            if (shared.Count == 0) continue;
            out_.Add(new SameFileLink(p.Id, shared.Select(c => c.FileName).Distinct().Order(StringComparer.Ordinal).ToList(),
                                      shared.Select(c => c.Version).Order().ToList()));
        }
        return out_;
    }

    [GeneratedRegex(@"\.TXT$")] private static partial Regex TxtSuffix();
    [GeneratedRegex(@"^G[_-]")] private static partial Regex GPrefix();
    [GeneratedRegex(@"[_-]?#\d+$")] private static partial Regex RepeatSuffix();
    [GeneratedRegex(@"[_-]V\d+$")] private static partial Regex VersionSuffix();
    [GeneratedRegex(@"[^A-Z0-9]+")] private static partial Regex NonAlnum();
    [GeneratedRegex(@"\b(NECK|BRIDGE|MIDDLE|MID)\b")] private static partial Regex PositionWord();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"#\d+$")] private static partial Regex RepeatMark();

    /// Normalised identity key: drops in-guitar "G_" prefix, version suffixes, "#n" repeats.
    public static string BaseKey(string name)
    {
        var s = name.ToUpperInvariant();
        s = TxtSuffix().Replace(s, "");
        s = GPrefix().Replace(s, "");
        s = RepeatSuffix().Replace(s, "");
        s = VersionSuffix().Replace(s, "");
        s = NonAlnum().Replace(s, " ");
        return TonefinderParser.TrimWs(s);
    }

    sealed record Info(Pickup P, string Key, string Loose, bool InGuitar, bool Bench, bool Repeat);

    /// Suggest pickups that are probably the same physical unit, e.g. "G_PAF" (in guitar) and "PAF_BRIDGE" (bench),
    /// or "GIBSON_BURST2_#1" and "#2".
    public static List<GroupSuggestion> Suggest(IReadOnlyList<Pickup> pickups, IReadOnlyList<Capture> captures)
    {
        var byId = new Dictionary<string, Capture>();
        foreach (var c in captures) byId.TryAdd(c.Id, c);
        var info = pickups.Select(p =>
        {
            var caps = p.CaptureIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            var key = BaseKey(p.Name);
            var loose = TonefinderParser.TrimWs(Spaces().Replace(PositionWord().Replace(key, ""), " "));
            return new Info(p, key, loose, caps.Any(c => c.InGuitar), caps.Any(c => !c.InGuitar), RepeatMark().IsMatch(p.Name));
        }).ToList();
        var output = new List<GroupSuggestion>();
        for (var i = 0; i < info.Count; i++)
        {
            for (var j = i + 1; j < info.Count; j++)
            {
                Info a = info[i], b = info[j];
                var mixed = (a.InGuitar && b.Bench && !a.Bench) || (b.InGuitar && a.Bench && !b.Bench);
                if (a.Key == b.Key && (mixed || a.Repeat || b.Repeat))
                    output.Add(new(a.P.Id, b.P.Id, mixed ? "Same name: bench + in-guitar" : "Repeat measurements"));
                else if (mixed && a.Loose.Length > 0 && a.Loose == b.Loose)
                    output.Add(new(a.P.Id, b.P.Id, "Same pickup name (bench vs in-guitar)"));
            }
        }
        return output;
    }
}

public sealed record PairSuggestion(string Neck, string Bridge, int Score, double OutputRatio, IReadOnlyList<string> Notes)
{
    public string Id => Neck + "|" + Bridge;
}

/// A neck / middle / bridge set (three-pickup guitars such as a Stratocaster). NeckRatio = neck ÷ bridge output,
/// MiddleRatio = middle ÷ bridge output.
public sealed record SetSuggestion(string Neck, string Middle, string Bridge, int Score, double NeckRatio, double MiddleRatio, IReadOnlyList<string> Notes)
{
    public string Id => Neck + "|" + Middle + "|" + Bridge;
}

public static class Pairing
{
    public sealed record Candidate(string Id, string Position, double? InductanceH, ToneDna Dna);

    /// Output proxy: open-circuit voltage scales with turns and L ∝ turns², so sqrt(L) tracks relative output.
    /// The neck sits where strings move more, so a balanced set winds it lower: target neck/bridge ratio ≈ 0.88.
    public static List<PairSuggestion> Suggest(IReadOnlyList<Candidate> cands, int limit = 12)
    {
        static double? Out(Candidate c) => c.InductanceH is { } l && l > 0 ? Math.Sqrt(l) : null;
        var res = new List<PairSuggestion>();
        foreach (var n in cands.Where(c => c.Position == "Neck"))
        {
            foreach (var b in cands.Where(c => c.Position == "Bridge"))
            {
                if (Out(n) is not { } on || Out(b) is not { } ob) continue;
                var ratio = on / ob;
                var balance = Math.Exp(-Math.Pow((ratio - 0.88) / 0.08, 2));
                // Complementary: bridge brighter, neck more body; similar compression keeps the set cohesive.
                var comp = 1 - Math.Abs(n.Dna.Compression - b.Dna.Compression) / 100;
                var voice = (Math.Max(0, b.Dna.Brightness - n.Dna.Brightness) + Math.Max(0, n.Dna.Body - b.Dna.Body)) / 60;
                var score = (int)Math.Round(100 * (0.55 * balance + 0.25 * comp + 0.2 * Math.Min(1, voice)), MidpointRounding.AwayFromZero);
                var notes = new List<string>();
                if (ratio > 0.97) notes.Add("Neck may sound louder than bridge");
                else if (ratio < 0.78) notes.Add("Neck noticeably weaker than bridge");
                else notes.Add("Balanced output");
                if (b.Dna.Brightness < n.Dna.Brightness) notes.Add("Bridge darker than neck");
                if (Math.Abs(n.Dna.Compression - b.Dna.Compression) > 20) notes.Add("Different compression feel");
                res.Add(new(n.Id, b.Id, score, ratio, notes));
            }
        }
        return res.OrderByDescending(r => r.Score).Take(limit).ToList();
    }

    /// Three-pickup sets, scored like pairs. Output steps down evenly from bridge to neck: neck ≈ 0.88 × bridge as
    /// for a pair, middle about halfway (≈ 0.94 × bridge, and the neck ≈ 0.94 × the middle). Brightness should rise
    /// and body fall from neck to middle to bridge; similar compression across all three keeps the set cohesive.
    public static List<SetSuggestion> SuggestSets(IReadOnlyList<Candidate> cands, int limit = 12)
    {
        static double? Out(Candidate c) => c.InductanceH is { } l && l > 0 ? Math.Sqrt(l) : null;
        static double Near(double x, double target, double width) => Math.Exp(-Math.Pow((x - target) / width, 2));
        var res = new List<SetSuggestion>();
        foreach (var n in cands.Where(c => c.Position == "Neck"))
        {
            if (Out(n) is not { } on) continue;
            foreach (var m in cands.Where(c => c.Position == "Middle"))
            {
                if (Out(m) is not { } om) continue;
                foreach (var b in cands.Where(c => c.Position == "Bridge"))
                {
                    if (Out(b) is not { } ob) continue;
                    double nb = on / ob, mb = om / ob, nm = on / om;
                    var balance = (Near(nb, 0.88, 0.08) + Near(mb, 0.94, 0.06) + Near(nm, 0.94, 0.06)) / 3;
                    var spread = Math.Max(n.Dna.Compression, Math.Max(m.Dna.Compression, b.Dna.Compression))
                               - Math.Min(n.Dna.Compression, Math.Min(m.Dna.Compression, b.Dna.Compression));
                    var comp = 1 - spread / 100;
                    var voice = (Math.Max(0, m.Dna.Brightness - n.Dna.Brightness) + Math.Max(0, b.Dna.Brightness - m.Dna.Brightness)
                               + Math.Max(0, n.Dna.Body - m.Dna.Body) + Math.Max(0, m.Dna.Body - b.Dna.Body)) / 60;
                    var score = (int)Math.Round(100 * (0.55 * balance + 0.25 * comp + 0.2 * Math.Min(1, voice)), MidpointRounding.AwayFromZero);
                    var notes = new List<string>();
                    if (nb > 0.97) notes.Add("Neck may sound louder than bridge");
                    else if (nb < 0.78) notes.Add("Neck noticeably weaker than bridge");
                    if (mb > 1.03) notes.Add("Middle louder than bridge");
                    else if (nm > 1.03) notes.Add("Middle weaker than neck");
                    if (notes.Count == 0) notes.Add("Balanced output");
                    if (b.Dna.Brightness < n.Dna.Brightness) notes.Add("Bridge darker than neck");
                    else if (m.Dna.Brightness < n.Dna.Brightness || m.Dna.Brightness > b.Dna.Brightness)
                        notes.Add("Middle not between neck and bridge in brightness");
                    if (spread > 20) notes.Add("Different compression feel");
                    res.Add(new(n.Id, m.Id, b.Id, score, nb, mb, notes));
                }
            }
        }
        return res.OrderByDescending(r => r.Score).Take(limit).ToList();
    }
}
