using System;
using JustBad.Core.Water;
using Xunit;
using Xunit.Abstractions;

namespace JustBad.Core.Tests;

public class OceanTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData(0.1)]
    [InlineData(0.5)]
    [InlineData(0.9)]
    public void SignificantHeightIsWhatWeAskedFor(double seaState)
    {
        var sea = new OceanWaves(new SeaConditions(0.7, seaState));
        // sample the surface over a big patch and a while: Hs ≈ 4·σ(height)
        double sum = 0, sum2 = 0; int n = 0;
        for (double t = 0; t < 60; t += 7.3)
        for (double x = 0; x < 2000; x += 37)
        for (double z = 0; z < 2000; z += 41)
        {
            double h = sea.Displacement(x, z, t).Y;
            sum += h; sum2 += h * h; n++;
        }
        double sigma = Math.Sqrt(sum2 / n - (sum / n) * (sum / n));
        double hs = 4 * sigma, want = sea.Conditions.SignificantHeight;
        log.WriteLine($"sea state {seaState}: Hs {hs:0.00} m (asked {want:0.00} m)");
        Assert.InRange(hs, want * 0.8, want * 1.2);
    }

    [Fact]
    public void HeightAtFindsTheSurfacePointAboveUs()
    {
        var sea = new OceanWaves(new SeaConditions(2.0, 0.8));
        var rng = new Random(3);
        for (int i = 0; i < 500; i++)
        {
            double x = 60_000 + rng.NextDouble() * 500, z = 59_000 + rng.NextDouble() * 500, t = rng.NextDouble() * 3600;
            double h = sea.HeightAt(x, z, t);
            // walk the inverse back: the point we found must be displaced onto (x, z)
            double px = x, pz = z;
            for (int it = 0; it < 4; it++) { var d = sea.Displacement(px, pz, t); px = x - d.X; pz = z - d.Z; }
            var dd = sea.Displacement(px, pz, t);
            Assert.True(Math.Abs(px + dd.X - x) < 0.02 && Math.Abs(pz + dd.Z - z) < 0.02, "inverse did not converge");
            Assert.Equal(dd.Y, h, 6);
        }
    }

    [Theory]
    [InlineData(0.75, 1.0)]     // Core default
    [InlineData(0.95, 1.15)]    // the game's choppier sea at its largest amplitude scale (Ocean.Choppiness, D26)
    public void CrestsNeverFoldOverThemselves(double choppiness, double amplitudeScale)
    {
        // Jacobian of the horizontal Gerstner map stays positive: no looping, self-intersecting crests
        var sea = new OceanWaves(new SeaConditions(0.3, 1.0), choppiness: choppiness) { AmplitudeScale = amplitudeScale };
        double worst = double.MaxValue;
        const double e = 0.05;
        for (double x = 0; x < 300; x += 1.7)
        for (double z = 0; z < 300; z += 1.9)
        {
            var a = sea.Displacement(x, z, 10); var bx = sea.Displacement(x + e, z, 10); var bz = sea.Displacement(x, z + e, 10);
            double jxx = 1 + (bx.X - a.X) / e, jzz = 1 + (bz.Z - a.Z) / e, jxz = (bz.X - a.X) / e, jzx = (bx.Z - a.Z) / e;
            worst = Math.Min(worst, jxx * jzz - jxz * jzx);
        }
        log.WriteLine($"min Jacobian in a storm: {worst:0.000}");
        Assert.True(worst > 0.02);
    }

    [Fact]
    public void ShallowWaterCalmsTheSwell()
    {
        var sea = new OceanWaves(new SeaConditions(0, 0.7));
        double deep = 0, shallow = 0;
        for (double x = 0; x < 500; x += 3.1) { deep += Math.Abs(sea.Displacement(x, 0, 5).Y); shallow += Math.Abs(sea.Displacement(x, 0, 5, depth: 1.0).Y); }
        Assert.True(shallow < deep * 0.6, $"shallow {shallow:0} vs deep {deep:0}");
    }

    [Fact]
    public void GpuPhasesMatchTheCpuSumFarFromTheOrigin()
    {
        // what the shader does: k·(dir·local) + phase(origin, t) must equal the CPU phase at world coordinates
        var sea = new OceanWaves(new SeaConditions(1.1, 0.6));
        double ox = 59_904, oz = 59_392, t = 7_200.25;
        Span<float> ph = stackalloc float[OceanWaves.Count];
        sea.GpuPhases(t, ox, oz, ph);
        double lx = 123.5, lz = -321.25;
        double gpuY = 0, cpuY = sea.Displacement(ox + lx, oz + lz, t).Y;
        for (int i = 0; i < OceanWaves.Count; i++)
        {
            float phase = (float)(sea.K[i] * (sea.DirX[i] * lx + sea.DirZ[i] * lz)) + ph[i];   // float maths, like a GPU
            gpuY += sea.Amplitude[i] * MathF.Sin(phase);
        }
        log.WriteLine($"cpu {cpuY:0.0000} m, gpu-style {gpuY:0.0000} m");
        Assert.True(Math.Abs(gpuY - cpuY) < 0.01);
    }
}
