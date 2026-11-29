using System;
using JustBad.Core.Atlas;

namespace JustBad.Core.Terrain;

/// <summary>What the ground is made of. Drives the terrain shader's material blend, footsteps, tyre grip and dust.</summary>
public enum Surface : byte { Sand = 0, Grass = 1, Jungle = 2, Rock = 3, Laterite = 4, Ash = 5, Fields = 6, Seabed = 7 }

/// <summary>
/// Turns a terrain sample into surface blend weights (8, summing to 1). One rule set for the renderer
/// (vertex splat weights) and for gameplay (<see cref="Dominant"/>), so what you see is what your tyres feel.
/// </summary>
public static class TerrainSurface
{
    public const int Count = 8;

    // base ground cover per region (Sand, Grass, Jungle, Rock, Laterite, Ash, Fields, Seabed)
    private static readonly float[][] RegionCover =
    {
        new float[] { 0, 1, 0, 0, 0, 0, 0, 0 },          // sea (unused on land)
        new float[] { 0, .55f, .45f, 0, 0, 0, 0, 0 },    // Northern Reach: forest and meadow
        new float[] { 0, .70f, .30f, 0, 0, 0, 0, 0 },    // Cape Meridian
        new float[] { 0, .15f, .85f, 0, 0, 0, 0, 0 },    // Green Spine: jungle
        new float[] { .05f, .70f, .05f, 0, .20f, 0, 0, 0 }, // Port Aurora: scrub and bare earth
        new float[] { 0, .20f, 0, 0, .80f, 0, 0, 0 },    // Red Basin: laterite
        new float[] { 0, .30f, 0, 0, 0, 0, .70f, 0 },    // Isla Brava: fields
        new float[] { 0, .60f, .40f, 0, 0, 0, 0, 0 },    // Saint Orlan: gardens
        new float[] { .05f, .60f, .35f, 0, 0, 0, 0, 0 }, // Forgotten Keys
    };

    /// <param name="normalY">Up component of the surface normal (1 = flat).</param>
    public static void Weights(TerrainSample s, double normalY, ReadOnlySpan<float> regionWeights, double x, double z, Span<float> w)
    {
        w.Clear();
        if (s.Height < -0.4)
        {
            w[(int)Surface.Seabed] = 1;
            return;
        }

        for (int r = 1; r < regionWeights.Length && r < RegionCover.Length; r++)
        {
            if (regionWeights[r] <= 0) continue;
            for (int m = 0; m < Count; m++) w[m] += RegionCover[r][m] * regionWeights[r];
        }
        float total = 0;
        foreach (float v in w) total += v;
        if (total < 1e-4f) w[(int)Surface.Grass] = total = 1;
        for (int m = 0; m < Count; m++) w[m] /= total;

        // break up big uniform areas: patches of grass in jungle, jungle in grass (deterministic noise)
        float patch = (float)Noise.Fbm(x, z, 260, 3, 5151);
        float swap = Math.Clamp(patch * 0.6f, -0.3f, 0.3f);
        float g = w[(int)Surface.Grass], j = w[(int)Surface.Jungle];
        float moved = Math.Clamp(swap, -g, j);              // positive: jungle -> grass
        w[(int)Surface.Grass] += moved; w[(int)Surface.Jungle] -= moved;

        // overrides, strongest last
        float ash = (float)Noise.SmoothStep(1550, 2050, s.Height);
        Override(w, Surface.Ash, ash);
        float rock = (float)Noise.SmoothStep(0.86, 0.70, normalY);
        Override(w, Surface.Rock, rock);
        float beach = (float)(Noise.SmoothStep(3.8, 2.2, s.Height) * Noise.SmoothStep(180, 60, s.CoastDistance)) * (1 - rock);
        Override(w, Surface.Sand, beach);
        Override(w, Surface.Sand, (float)Noise.SmoothStep(0.6, -0.4, s.Height));   // wet sand / waterline
    }

    /// <summary>The material that wins at this point (gameplay: footsteps, grip).</summary>
    public static Surface Dominant(ReadOnlySpan<float> w)
    {
        int best = 0;
        for (int m = 1; m < Count; m++) if (w[m] > w[best]) best = m;
        return (Surface)best;
    }

    private static void Override(Span<float> w, Surface s, float amount)
    {
        if (amount <= 0) return;
        amount = Math.Min(amount, 1);
        for (int m = 0; m < Count; m++) w[m] *= 1 - amount;
        w[(int)s] += amount;
    }
}
