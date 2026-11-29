using System;
using System.Diagnostics;
using System.IO;
using JustBad.Core.Atlas;
using JustBad.Core.Terrain;
using Xunit;
using Xunit.Abstractions;

namespace JustBad.Core.Tests;

/// <summary>Loads the real atlas once for all terrain tests (about a second).</summary>
public sealed class AtlasFixture
{
    public WorldAtlas Atlas { get; }
    public TerrainSampler Terrain { get; }

    public AtlasFixture()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "JustBad.sln"))) dir = Path.GetDirectoryName(dir) ?? throw new FileNotFoundException("repo root");
        string atlas = Path.Combine(dir, "Game", "world", "atlas");
        Atlas = new WorldAtlas(
            File.ReadAllBytes(Path.Combine(atlas, "land.png")),
            File.ReadAllBytes(Path.Combine(atlas, "shallows.png")),
            File.ReadAllBytes(Path.Combine(atlas, "regions.png")),
            File.ReadAllText(Path.Combine(atlas, "features.json")));
        Terrain = new TerrainSampler(Atlas);
    }
}

public class TerrainTests(AtlasFixture fx, ITestOutputHelper log) : IClassFixture<AtlasFixture>
{
    private static (double X, double Z) Km(double x, double z) => (x * 1000, z * 1000);

    [Fact]
    public void AtlasLoadsAtFullResolution()
    {
        Assert.Equal(2048, fx.Atlas.Size);
        Assert.Equal(31.25, fx.Atlas.CellSize);
    }

    [Fact]
    public void OpenSeaIsDeepAndMountCalderaIsInland()
    {
        var (sx, sz) = Km(1, 63.5);                     // south-west corner: open ocean
        Assert.True(fx.Atlas.CoastDistance(sx, sz) < -500);
        Assert.True(fx.Terrain.Height(sx, sz) < -20);

        var (cx, cz) = Km(30.1, 14.4);
        Assert.True(fx.Atlas.CoastDistance(cx, cz) > 3000);
        Assert.Equal(Region.GreenSpine, fx.Atlas.RegionAt(cx, cz));
    }

    [Fact]
    public void MountCalderaReachesItsPeakHeightWithACrater()
    {
        var (cx, cz) = Km(30.1, 14.4);
        double max = double.MinValue;
        for (double dz = -1200; dz <= 1200; dz += 20)
        for (double dx = -1200; dx <= 1200; dx += 20)
            max = Math.Max(max, fx.Terrain.Height(cx + dx, cz + dz));
        double centre = fx.Terrain.Height(cx, cz);
        log.WriteLine($"Caldera rim max {max:0} m, crater floor {centre:0} m");
        Assert.InRange(max, 2350, 2600);
        Assert.True(centre < max - 100, "crater should be a hollow");
    }

    [Fact]
    public void SliceIslandIsAnIslandWithBeachesAndModestHills()
    {
        var (cx, cz) = Km(44.3, 59.4);
        double max = double.MinValue, landCount = 0, n = 0;
        for (double dz = -2400; dz <= 2400; dz += 50)
        for (double dx = -4100; dx <= 4100; dx += 50)
        {
            double h = fx.Terrain.Height(cx + dx, cz + dz);
            max = Math.Max(max, h);
            if (h > 0) landCount++;
            n++;
        }
        log.WriteLine($"slice island: max {max:0.0} m, land fraction {landCount / n:P0}");
        Assert.InRange(max, 25, 250);
        Assert.InRange(landCount / n, 0.15, 0.85);
    }

    [Fact]
    public void SameInputSameHeight_AcrossInstances()
    {
        var other = new TerrainSampler(fx.Atlas);
        var rng = new Random(7);
        for (int i = 0; i < 2000; i++)
        {
            double x = rng.NextDouble() * 64_000, z = rng.NextDouble() * 64_000;
            Assert.Equal(fx.Terrain.Height(x, z), other.Height(x, z));
        }
    }

    [Fact]
    public void DifferentSeedsGiveDifferentDetailButTheSameCountry()
    {
        var other = new TerrainSampler(fx.Atlas, seed: 42);
        var (cx, cz) = Km(30.1, 14.4);
        Assert.NotEqual(fx.Terrain.Height(10_000, 30_000), other.Height(10_000, 30_000));
        Assert.True(other.Height(cx + 800, cz) > 1500);     // the volcano is the map's, not the seed's
    }

    [Fact]
    public void NoCliffsOutOfNowhere_WalkingAcrossTheSliceIsland()
    {
        var (cx, cz) = Km(44.3, 59.4);
        double worst = 0, prev = fx.Terrain.Height(cx - 4500, cz);
        for (double x = cx - 4499; x <= cx + 4500; x += 1)
        {
            double h = fx.Terrain.Height(x, cz);
            worst = Math.Max(worst, Math.Abs(h - prev));
            prev = h;
        }
        log.WriteLine($"steepest metre: {worst:0.00} m");
        Assert.True(worst < 2.5, $"a {worst:0.00} m step in one metre is a wall, not terrain");
    }

    [Fact]
    public void FastEnoughToStream()
    {
        var sw = Stopwatch.StartNew();
        double sink = 0;
        for (int i = 0; i < 100_000; i++) sink += fx.Terrain.Height(40_000 + i % 317 * 3.1, 50_000 + i / 317 * 3.1);
        sw.Stop();
        double us = sw.Elapsed.TotalMilliseconds * 1000 / 100_000;
        log.WriteLine($"{us:0.00} µs per sample (single thread) {sink:0}");
        Assert.True(us < 15, $"{us:0.0} µs per sample is too slow for streaming");
    }
}
