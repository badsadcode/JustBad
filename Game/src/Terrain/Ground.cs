using System;
using Godot;
using JustBad.Core.Atlas;
using JustBad.Core.Terrain;
using JustBad.Core.World;

namespace JustBad.Terrain;

/// <summary>
/// Questions anyone may ask about the ground, anywhere, any time — no collision or streaming required.
/// Answers come straight from Core's terrain sampler, so they match the collision and the visuals.
/// </summary>
public static class Ground
{
    public static double HeightAt(double x, double z) => WorldData.Terrain.Height(x, z);
    public static double HeightAt(WorldPos p) => HeightAt(p.X, p.Z);

    /// <summary>Height of whatever you'd stand on: the ground, or the sea surface above it.</summary>
    public static double SurfaceHeightAt(double x, double z) => Math.Max(HeightAt(x, z), TerrainSampler.SeaLevel);

    public static Region RegionAt(double x, double z) => WorldData.Atlas.RegionAt(x, z);

    /// <summary>The dominant surface material (footsteps, tyre grip, dust).</summary>
    public static Surface SurfaceAt(double x, double z)
    {
        var t = WorldData.Terrain;
        var s = t.Sample(x, z);
        const double e = 1.0;
        double dx = t.Height(x + e, z) - t.Height(x - e, z), dz = t.Height(x, z + e) - t.Height(x, z - e);
        double ny = 2 * e / Math.Sqrt(dx * dx + dz * dz + 4 * e * e);
        Span<float> r = stackalloc float[WorldAtlas.RegionCount];
        Span<float> w = stackalloc float[TerrainSurface.Count];
        t.Atlas.RegionWeights(x, z, r);
        TerrainSurface.Weights(s, ny, r, x, z, w);
        return TerrainSurface.Dominant(w);
    }

    /// <summary>First point where a segment hits the ground (ray-marched on the sampler: works even where no
    /// collision is loaded). Null if it doesn't.</summary>
    public static WorldPos? Raycast(WorldPos from, WorldPos to, double step = 2)
    {
        double len = from.DistanceTo(to);
        if (len < 1e-6) return null;
        int n = Math.Max(1, (int)Math.Ceiling(len / step));
        double prevT = 0, prevAbove = from.Y - HeightAt(from);
        if (prevAbove < 0) return from;
        for (int i = 1; i <= n; i++)
        {
            double t = (double)i / n;
            var p = new WorldPos(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t, from.Z + (to.Z - from.Z) * t);
            double above = p.Y - HeightAt(p);
            if (above <= 0)
            {
                double hit = prevT + (t - prevT) * prevAbove / (prevAbove - above);   // refine linearly
                return new WorldPos(from.X + (to.X - from.X) * hit, from.Y + (to.Y - from.Y) * hit, from.Z + (to.Z - from.Z) * hit);
            }
            prevT = t; prevAbove = above;
        }
        return null;
    }
}
