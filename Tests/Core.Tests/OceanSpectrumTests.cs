using System;
using System.Linq;
using JustBad.Core.Water;
using Xunit;
using Xunit.Abstractions;

namespace JustBad.Core.Tests;

public class OceanSpectrumTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData(0.3)]
    [InlineData(0.6)]
    [InlineData(1.0)]
    public void TotalEnergyGivesTheSignificantHeight(double seaState)
    {
        // Σ over texels of |h0(k)|² (each wave's mirror carries the same again) = (Hs/4)²/2
        var sea = OceanSpectrum.Build(seaState, 0.6);
        double e = 0;
        for (int i = 0; i < sea.H0.Length; i += 4) e += sea.H0[i] * (double)sea.H0[i] + sea.H0[i + 1] * (double)sea.H0[i + 1];
        double hs = 4 * Math.Sqrt(2 * e), want = new SeaConditions(0, seaState).SignificantHeight;
        log.WriteLine($"sea state {seaState}: Hs {hs:0.00} m (asked {want:0.00} m), wind {sea.WindHs:0.00} m, swell {sea.SwellHs:0.00} m, cpu modes {sea.Modes.Length}");
        Assert.InRange(hs, want * 0.9, want * 1.1);
    }

    [Fact]
    public void SameSeedSameSea()
    {
        var a = OceanSpectrum.Build(0.5, 1.0);
        var b = OceanSpectrum.Build(0.5, 1.0);
        Assert.True(a.H0.AsSpan().SequenceEqual(b.H0));
        Assert.False(a.H0.AsSpan().SequenceEqual(OceanSpectrum.Build(0.5, 1.0, seed: 7).H0));
    }

    [Fact]
    public void TheCpuCarriesMostOfTheHeight()
    {
        // boats and crates feel cascade 0's long waves: they should be most of the sea's height variance
        var sea = OceanSpectrum.Build(0.7, 0.3);
        double sum = 0, sum2 = 0; int n = 0;
        for (double t = 0; t < 120; t += 9.7)
        for (double x = 0; x < 960; x += 23)
        for (double z = 0; z < 960; z += 29)
        {
            double y = OceanSpectrum.Displacement(sea, x, z, t).Y;
            sum += y; sum2 += y * y; n++;
        }
        double hs = 4 * Math.Sqrt(sum2 / n - (sum / n) * (sum / n)), want = new SeaConditions(0, 0.7).SignificantHeight;
        log.WriteLine($"cpu Hs {hs:0.00} m of {want:0.00} m");
        Assert.InRange(hs, want * 0.7, want * 1.1);
    }

    [Fact]
    public void TheSeaLoopsExactly()
    {
        var sea = OceanSpectrum.Build(0.6, 0.2);
        for (int i = 0; i < 20; i++)
        {
            double x = 41_000 + i * 37.3, z = 62_000 - i * 11.1, t = 123.4 + i * 17;
            Assert.Equal(OceanSpectrum.Height(sea, x, z, t), OceanSpectrum.Height(sea, x, z, t + OceanSpectrum.Period * 7), 6);
        }
    }

    [Fact]
    public void HeightFindsTheWaterAboveThePoint()
    {
        var sea = OceanSpectrum.Build(0.9, 0.2);
        var rng = new Random(5);
        double worst = 0;
        for (int i = 0; i < 300; i++)
        {
            double x = 40_000 + rng.NextDouble() * 2000, z = 60_000 + rng.NextDouble() * 2000, t = rng.NextDouble() * 600;
            double h = OceanSpectrum.Height(sea, x, z, t);
            // find the rest point whose displaced position lands on (x, z) the slow way, and compare heights
            double px = x, pz = z;
            for (int it = 0; it < 30; it++)
            {
                var d = OceanSpectrum.Displacement(sea, px, pz, OceanSpectrum.Loop(t));
                px = x - sea.Choppiness * d.X; pz = z - sea.Choppiness * d.Z;
            }
            worst = Math.Max(worst, Math.Abs(OceanSpectrum.Displacement(sea, px, pz, OceanSpectrum.Loop(t)).Y - h));
        }
        log.WriteLine($"worst height error {worst * 100:0.0} cm");
        Assert.True(worst < 0.10, $"{worst:0.000} m");
    }

    [Fact]
    public void TileOffsetsAreTheOriginModuloTheTile()
    {
        var (x, z) = OceanSpectrum.TileOffset(1, 59_904, -118.5);
        Assert.InRange(x, 0, 59); Assert.InRange(z, 0, 59);
        Assert.Equal(0, Math.IEEERemainder(59_904 - x, 59), 6);
        Assert.Equal(0, Math.IEEERemainder(-118.5 - z, 59), 6);
    }
}
