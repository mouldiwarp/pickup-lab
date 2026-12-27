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

    /// shared/golden/radar-axes.json (GoldenTests.swift `radarAxes()`): Brightness to the right, as on the Tonefinder.
    [Fact]
    public void Axes()
    {
        var g = Shared.GoldenNode("radar-axes.json").AsObject();
        var start = RadarMath.TonefinderStart;
        Assert.Equal(D(g["start"]), start);
        for (var i = 0; i < 5; i++) Assert.Equal(D(g["angle"]![i]), RadarMath.Angle(i, 5, start), 9);
        foreach (var z in g["value"]!.AsArray())
            Assert.Equal(D(z!["result"]), RadarMath.Value(D(z["dx"]), D(z["dy"]), (int)D(z["axis"]), 5, D(z["radius"]), start));
        foreach (var z in g["handle"]!.AsArray())
        {
            var i = (int)D(z!["axis"]);
            var (x, y) = RadarMath.Handle(D(z["values"]![i]), i, 5, D(z["radius"]), start);
            Assert.Equal(D(z["x"]), x, 9);
            Assert.Equal(D(z["y"]), y, 9);
        }
        foreach (var z in g["nearest"]!.AsArray())
        {
            var values = z!["values"]!.AsArray().Select(D).ToList();
            int? want = z["result"] is { } r ? (int)D(r) : null;
            Assert.True(want == RadarMath.NearestHandle(D(z["dx"]), D(z["dy"]), values, D(z["radius"]), D(z["reach"]), start), z.ToJsonString());
        }
        foreach (var z in g["labelCentre"]!.AsArray())
        {
            var (x, y) = RadarMath.LabelCentre((int)D(z!["axis"]), 5, D(z["radius"]), D(z["halfWidth"]), D(z["halfHeight"]), D(z["gap"]), start);
            Assert.Equal(D(z["x"]), x, 9);
            Assert.Equal(D(z["y"]), y, 9);
        }
    }

    /// Axis names never leave the space a radar is given.
    [Theory]
    [InlineData(280, 180)] [InlineData(102, 88)] [InlineData(96, 80)] [InlineData(160, 130)] [InlineData(210, 170)] [InlineData(300, 260)]
    public void Fits(double w, double h)
    {
        double[] half = w < 110 ? [7, 7, 9, 7, 9] : w < 170 ? [19, 13, 23, 12, 9] : [25, 17, 30, 16, 12];
        const double hh = 6, gap = 4;
        var f = RadarMath.Fit(w, h, half, hh, gap, 0);
        Assert.True(f.Radius > 15);
        for (var i = 0; i < half.Length; i++)
        {
            var (x, y) = RadarMath.LabelCentre(i, 5, f.Radius, half[i], hh, gap, 0);
            Assert.True(f.X + x - half[i] >= -0.001 && f.X + x + half[i] <= w + 0.001);
            Assert.True(f.Y + y - hh >= 0 && f.Y + y + hh <= h);
        }
    }
}
