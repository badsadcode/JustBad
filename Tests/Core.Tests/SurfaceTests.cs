using System;
using JustBad.Core.Atlas;
using JustBad.Core.Terrain;
using Xunit;

namespace JustBad.Core.Tests;

public class SurfaceTests(AtlasFixture fx) : IClassFixture<AtlasFixture>
{
    private Surface At(double xKm, double zKm, double normalY = 1)
    {
        double x = xKm * 1000, z = zKm * 1000;
        var s = fx.Terrain.Sample(x, z);
        Span<float> r = stackalloc float[WorldAtlas.RegionCount];
        Span<float> w = stackalloc float[TerrainSurface.Count];
        fx.Atlas.RegionWeights(x, z, r);
        TerrainSurface.Weights(s, normalY, r, x, z, w);
        float sum = 0;
        foreach (float v in w) { Assert.InRange(v, -1e-4f, 1.0001f); sum += v; }
        Assert.InRange(sum, 0.999f, 1.001f);
        return TerrainSurface.Dominant(w);
    }

    [Fact] public void OpenSeaIsSeabed() => Assert.Equal(Surface.Seabed, At(1, 63.5));
    [Fact] public void CalderaRimIsAsh() => Assert.Equal(Surface.Ash, At(30.1 + 0.48, 14.4));
    [Fact] public void SteepGroundIsRock() => Assert.Equal(Surface.Rock, At(30.1 + 4, 14.4, normalY: 0.55));
    [Fact] public void RedBasinIsLaterite() => Assert.Equal(Surface.Laterite, At(14, 38));
    [Fact] public void IslaBravaPlantationsAreFields() => Assert.Equal(Surface.Fields, At(26.25, 43.75));

    [Fact]
    public void SliceIslandHasABeach()
    {
        // walk from open water inland along a line through the island; we must cross sand before grass/jungle
        bool sawSand = false;
        for (double xKm = 39.5; xKm < 44.3; xKm += 0.005)
        {
            var s = At(xKm, 59.4);
            if (s == Surface.Sand) sawSand = true;
            if (sawSand && s is Surface.Grass or Surface.Jungle) return;
        }
        Assert.Fail("no sand-then-vegetation transition found on the slice island's west side");
    }
}
