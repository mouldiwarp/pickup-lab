using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace PickupLab.Core.Tests;

/// Paths to the shared fixtures and golden files, and a JSON comparison that allows for floating-point noise.
public static class Shared
{
    public static readonly string RepoRoot = FindRoot();

    static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Package.swift"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Repo root (Package.swift) not found above " + AppContext.BaseDirectory);
    }

    public static string Fixtures => Path.Combine(RepoRoot, "Tests", "PickupLabCoreTests", "Fixtures");
    public static string Golden => Path.Combine(RepoRoot, "shared", "golden");
    public static string LibrarySample => Path.Combine(RepoRoot, "shared", "library-sample");

    public static readonly string[] FixtureNames = ["G_PAF.txt", "GIBSON_BURST2_#1.txt", "PAF_BRIDGE.txt", "SEYMOUR_-_JB.txt"];

    public static byte[] FixtureBytes(string name) => File.ReadAllBytes(Path.Combine(Fixtures, name));
    public static string FixtureText(string name) => System.Text.Encoding.UTF8.GetString(FixtureBytes(name));
    public static JsonNode GoldenNode(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Golden, name)))!;

    public static JsonNode? ToNode<T>(T value) => JsonNode.Parse(JsonFile.Serialize(value));

    /// Asserts two JSON trees are equal; numbers may differ by a relative 1e-9 (or absolute 1e-9 near zero).
    public static void AssertJsonEqual(JsonNode? expected, JsonNode? actual, string path = "$", double tol = 1e-9)
    {
        var diffs = new List<string>();
        Compare(expected, actual, path, tol, diffs);
        Assert.True(diffs.Count == 0, string.Join("\n", diffs.Take(20)) + (diffs.Count > 20 ? $"\n… {diffs.Count - 20} more" : ""));
    }

    static double Num(JsonValue v) => double.Parse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);

    static void Compare(JsonNode? e, JsonNode? a, string path, double tol, List<string> diffs)
    {
        if (e is null || a is null)
        {
            if (!(e is null && a is null)) diffs.Add($"{path}: expected {e?.ToJsonString() ?? "null"}, got {a?.ToJsonString() ?? "null"}");
            return;
        }
        switch (e)
        {
            case JsonObject eo when a is JsonObject ao:
                foreach (var k in eo.Select(kv => kv.Key).Union(ao.Select(kv => kv.Key)))
                {
                    var hasE = eo.TryGetPropertyValue(k, out var ev);
                    var hasA = ao.TryGetPropertyValue(k, out var av);
                    // A missing key and an explicit null mean the same (Swift omits nil optionals; the goldens write null).
                    if ((!hasE || ev is null) && (!hasA || av is null)) continue;
                    if (!hasE) diffs.Add($"{path}.{k}: unexpected {av?.ToJsonString()}");
                    else if (!hasA) diffs.Add($"{path}.{k}: missing (expected {ev?.ToJsonString()})");
                    else Compare(ev, av, $"{path}.{k}", tol, diffs);
                }
                break;
            case JsonArray ea when a is JsonArray aa:
                if (ea.Count != aa.Count) { diffs.Add($"{path}: expected {ea.Count} items, got {aa.Count}"); break; }
                for (var i = 0; i < ea.Count; i++) Compare(ea[i], aa[i], $"{path}[{i}]", tol, diffs);
                break;
            case JsonValue ev when a is JsonValue av:
                if (ev.GetValueKind() == JsonValueKind.Number && av.GetValueKind() == JsonValueKind.Number)
                {
                    double x = Num(ev), y = Num(av);
                    if (Math.Abs(x - y) > tol * Math.Max(1, Math.Max(Math.Abs(x), Math.Abs(y))))
                        diffs.Add($"{path}: expected {x:R}, got {y:R}");
                }
                else if (ev.ToJsonString() != av.ToJsonString())
                    diffs.Add($"{path}: expected {ev.ToJsonString()}, got {av.ToJsonString()}");
                break;
            default:
                diffs.Add($"{path}: expected {e.ToJsonString()}, got {a.ToJsonString()}");
                break;
        }
    }
}
