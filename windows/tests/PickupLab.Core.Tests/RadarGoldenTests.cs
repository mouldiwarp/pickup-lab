using System.Text.Json.Nodes;
using Xunit;

namespace PickupLab.Core.Tests;

/// shared/golden/radar.json (GoldenTests.swift `radar()`): Sound Target radar dragging and Find Similar ring style.
public class RadarGoldenTests
{
    static readonly JsonObject G = Shared.GoldenNode("radar.json").AsObject();
    static double D(JsonNode? n) => n!.GetValue<double>();

    [Fact]
    public void Value()
    {
        foreach (var z in G["value"]!.AsArray())
            Assert.Equal(D(z!["result"]), RadarMath.Value(D(z["dx"]), D(z["dy"]), (int)D(z["axis"]), 5, D(z["radius"])));
    }

    [Fact]
    public void Handle()
    {
        foreach (var z in G["handle"]!.AsArray())
        {
            var values = z!["values"]!.AsArray().Select(D).ToList();
            var i = (int)D(z["axis"]);
            var (x, y) = RadarMath.Handle(values[i], i, values.Count, D(z["radius"]));
            Assert.Equal(D(z["x"]), x, 9);
            Assert.Equal(D(z["y"]), y, 9);
        }
    }

    [Fact]
    public void Nearest()
    {
        foreach (var z in G["nearest"]!.AsArray())
        {
            var values = z!["values"]!.AsArray().Select(D).ToList();
            var got = RadarMath.NearestHandle(D(z["dx"]), D(z["dy"]), values, D(z["radius"]), D(z["reach"]));
            int? want = z["result"] is { } r ? (int)D(r) : null;
            Assert.True(want == got, z.ToJsonString());
        }
    }

    [Fact]
    public void Ring()
    {
        foreach (var z in G["ring"]!.AsArray())
        {
            var score = (int)D(z!["score"]);
            Assert.Equal(D(z["opacity"]), ScoreRingStyle.Opacity(score));
            Assert.Equal(z["spoken"]!.GetValue<string>(), ScoreRingStyle.Spoken(score));
        }
    }
}
