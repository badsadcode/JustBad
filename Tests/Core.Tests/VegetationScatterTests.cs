using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using JustBad.Core.Atlas;
using JustBad.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace JustBad.Core.Tests;

public class VegetationScatterTests(AtlasFixture fx, ITestOutputHelper log) : IClassFixture<AtlasFixture>
{
    private VegetationScatter Scatter => _scatter ??= new VegetationScatter(fx.Terrain);
    private static VegetationScatter? _scatter;

    [Fact]
    public void EveryPaletteSpeciesWasImported()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "JustBad.sln"))) dir = Path.GetDirectoryName(dir)!;
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "Game", "assets", "vegetation", "vegetation.json")));
        var ids = doc.RootElement.GetProperty("species").EnumerateArray().Select(s => s.GetProperty("id").GetString()).ToHashSet();
        Assert.DoesNotContain(VegetationScatter.Palette, p => !ids.Contains(p));
    }

    [Fact]
    public void TheSameTreesWhicheverCellAsks()
    {
        // a 256 m square and its four 128 m quarters must hold exactly the same trees (near and far cells overlap)
        var (x0, z0) = JungleSpot();
        log.WriteLine($"jungle square at {x0 / 1000:0.000}, {z0 / 1000:0.000} km, ground {fx.Terrain.Height(x0 + 128, z0 + 128):0} m");
        var whole = Key(Scatter.In(x0, z0, 256));
        var parts = new List<string>();
        foreach (var (dx, dz) in new[] { (0, 0), (128, 0), (0, 128), (128, 128) }) parts.AddRange(Key(Scatter.In(x0 + dx, z0 + dz, 128)));
        Assert.True(whole.Count > 50, $"only {whole.Count} trees in a jungle square");
        Assert.Equal(whole.OrderBy(s => s), parts.OrderBy(s => s));
        Assert.Equal(whole, Key(new VegetationScatter(fx.Terrain).In(x0, z0, 256)));
    }

    [Fact]
    public void EachRegionGrowsItsOwnForest()
    {
        // many random land points per region: which zones do they fall in?
        var rng = new Random(3);
        var byRegion = new Dictionary<Region, Dictionary<VegetationScatter.Zone, int>>();
        for (int i = 0; i < 6000; i++)
        {
            double x = rng.NextDouble() * 64000, z = rng.NextDouble() * 64000;
            var s = fx.Terrain.Sample(x, z);
            if (s.Height < 1) continue;
            var (zone, _) = Scatter.ZoneAt(x, z);
            if (!byRegion.TryGetValue(s.Region, out var d)) byRegion[s.Region] = d = new();
            d[zone] = d.GetValueOrDefault(zone) + 1;
        }
        foreach (var (r, d) in byRegion.OrderBy(p => p.Key))
            log.WriteLine($"{r,-14} " + string.Join("  ", d.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {100.0 * p.Value / d.Values.Sum():0}%")));
        VegetationScatter.Zone Top(Region r) => byRegion[r].OrderByDescending(p => p.Value).First().Key;
        Assert.Equal(VegetationScatter.Zone.Jungle, Top(Region.GreenSpine));
        Assert.True(byRegion[Region.IslaBrava].GetValueOrDefault(VegetationScatter.Zone.Plantation) > 0, "no plantations on Isla Brava");
        Assert.True(byRegion[Region.RedBasin].GetValueOrDefault(VegetationScatter.Zone.Dry) > 0, "no dry land in the Red Basin");
        Assert.True(byRegion[Region.NorthernReach].GetValueOrDefault(VegetationScatter.Zone.Pine) > 0, "no pine forest in the Northern Reach");
    }

    [Fact]
    public void NothingOnTheAirportOrInTheSea()
    {
        var airport = fx.Atlas.Features.Sites.First(s => s.Kind == "airport");
        Assert.Empty(Scatter.In(airport.X * 1000 - 300, airport.Y * 1000 - 300, 600));
        Assert.Empty(Scatter.In(30000, 62000, 512));   // open sea west of the Keys
        // nothing under water except mangroves at the waterline
        var (x0, z0) = JungleSpot();
        var mangroves = new HashSet<int> { Array.IndexOf(VegetationScatter.Palette, "red_mangrove"), Array.IndexOf(VegetationScatter.Palette, "tall_stilt_mangrove"),
            Array.IndexOf(VegetationScatter.Palette, "mangrove_apple"), Array.IndexOf(VegetationScatter.Palette, "buttonwood"), Array.IndexOf(VegetationScatter.Palette, "mangrove_fan_palm") };
        foreach (var t in Scatter.In(x0 - 2000, z0 - 2000, 4000, small: false))
            if (t.Y < 0.3f) Assert.Contains(t.Species, mangroves);
    }

    [Fact]
    public void ACellIsQuickToFill()
    {
        var (x0, z0) = JungleSpot();
        Scatter.In(x0, z0, 128);   // warm-up
        var sw = Stopwatch.StartNew();
        var trees = Scatter.In(x0 + 128, z0, 128);
        double near = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        var far = Scatter.In(x0 - 512, z0 - 512, 1024, small: false);
        double farMs = sw.Elapsed.TotalMilliseconds;
        log.WriteLine($"near cell 128 m: {trees.Count} trees in {near:0.0} ms (big {trees.Count(t => t.Layer == VegetationScatter.Layer.Big)}, mid {trees.Count(t => t.Layer == VegetationScatter.Layer.Mid)}, small {trees.Count(t => t.Layer == VegetationScatter.Layer.Small)}); far cell 1 km: {far.Count} trees in {farMs:0} ms");
        // the plantations (Isla Brava): dense rows, the most points per km²
        var farm = fx.Atlas.Features.Sites.First(s => s.Kind == "agriculture");
        sw.Restart();
        var rows = Scatter.In(farm.X * 1000 - 512, farm.Y * 1000 - 512, 1024, small: false);
        double farmMs = sw.Elapsed.TotalMilliseconds;
        log.WriteLine($"plantation cell 1 km: {rows.Count} trees in {farmMs:0} ms");
        Assert.True(rows.Count > 5000, $"only {rows.Count} plantation trees");
        Assert.True(farmMs < 1500, $"{farmMs:0} ms");
        Assert.True(near < 150, $"{near:0} ms");
        Assert.True(farMs < 3000, $"{farMs:0} ms");
    }

    // the first 256 m square in the Green Spine that is mostly jungle
    private (double X, double Z) JungleSpot()
    {
        for (double z = 14000; z < 40000; z += 1000)
            for (double x = 20000; x < 45000; x += 1000)
            {
                int jungle = 0;
                for (int k = 0; k < 9; k++)
                    if (Scatter.ZoneAt(x + 32 + 96 * (k % 3), z + 32 + 96 * (k / 3)).Zone == VegetationScatter.Zone.Jungle) jungle++;
                if (jungle >= 8) return (x, z);
            }
        throw new InvalidOperationException("no jungle found");
    }

    private static List<string> Key(List<VegetationScatter.Tree> trees) =>
        trees.Select(t => $"{t.Layer}:{t.X:0.000}:{t.Z:0.000}:{t.Species}:{t.Form}").ToList();
}
