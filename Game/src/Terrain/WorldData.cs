using System;
using Godot;
using JustBad.Core.Atlas;
using JustBad.Core.Terrain;

namespace JustBad.Terrain;

/// <summary>Loads the world atlas from res://world/atlas once and hands out the shared terrain sampler.</summary>
public static class WorldData
{
    private static readonly Lazy<TerrainSampler> _terrain = new(Load);

    public static TerrainSampler Terrain => _terrain.Value;
    public static WorldAtlas Atlas => Terrain.Atlas;

    private static TerrainSampler Load()
    {
        var t0 = Time.GetTicksMsec();
        static byte[] Bytes(string file)
        {
            var bytes = FileAccess.GetFileAsBytes($"res://world/atlas/{file}");
            if (bytes.Length == 0) throw new InvalidOperationException($"Missing atlas file res://world/atlas/{file}");
            return bytes;
        }
        var atlas = new WorldAtlas(Bytes("land.png"), Bytes("shallows.png"), Bytes("regions.png"),
            System.Text.Encoding.UTF8.GetString(Bytes("features.json")));
        GD.Print($"WorldData: atlas {atlas.Size}² loaded in {Time.GetTicksMsec() - t0} ms");
        return new TerrainSampler(atlas);
    }
}

/// <summary>Placeholder terrain colours until real materials (M1.4): region, height, slope and wetness.</summary>
public static class TerrainPalette
{
    private static readonly Color Sand = new(0.86f, 0.80f, 0.62f);
    private static readonly Color WetSand = new(0.66f, 0.60f, 0.45f);
    private static readonly Color Seabed = new(0.78f, 0.74f, 0.58f);
    private static readonly Color Rock = new(0.43f, 0.41f, 0.38f);
    private static readonly Color RedRock = new(0.56f, 0.31f, 0.19f);
    private static readonly Color Ash = new(0.30f, 0.29f, 0.29f);

    private static readonly Color[] Ground =
    {
        new(0, 0, 0),
        new(0.19f, 0.31f, 0.14f), // Northern Reach: forest
        new(0.26f, 0.37f, 0.19f), // Cape Meridian
        new(0.13f, 0.27f, 0.08f), // Green Spine: jungle
        new(0.36f, 0.39f, 0.27f), // Port Aurora: scrub and town
        new(0.55f, 0.33f, 0.19f), // Red Basin: laterite
        new(0.44f, 0.50f, 0.20f), // Isla Brava: fields
        new(0.28f, 0.44f, 0.17f), // Saint Orlan: lush gardens
        new(0.30f, 0.43f, 0.19f), // Forgotten Keys
    };

    public static Color For(TerrainSample s, float normalY, ReadOnlySpan<float> regionWeights, double x, double z)
    {
        if (s.Height < -0.3)
        {
            float d = (float)Math.Clamp(-s.Height / 40.0, 0, 1);
            return Seabed.Lerp(new Color(0.35f, 0.42f, 0.40f), d);
        }

        var ground = new Color(0, 0, 0);
        for (int r = 1; r < regionWeights.Length; r++) ground += Ground[r] * regionWeights[r];
        if (ground.R + ground.G + ground.B < 0.01f) ground = Ground[(int)Region.ForgottenKeys];
        float variation = (float)(0.88 + 0.24 * (0.5 + 0.5 * JustBad.Core.Terrain.Noise.Fbm(x, z, 180, 3, 99)));
        ground = new Color(ground.R * variation, ground.G * variation, ground.B * variation);

        Color c = ground;
        float rockiness = Mathf.SmoothStep(0.86f, 0.70f, normalY);
        Color rock = regionWeights[(int)Region.RedBasin] > 0.5f ? RedRock : Rock;
        if (s.Height > 1500) rock = rock.Lerp(Ash, Mathf.SmoothStep(1500f, 2100f, (float)s.Height));
        c = c.Lerp(rock, rockiness);
        c = c.Lerp(Ash, Mathf.SmoothStep(1750f, 2150f, (float)s.Height));

        // beaches: sand near the waterline unless it's a cliff
        float beach = Mathf.SmoothStep(3.6f, 2.2f, (float)s.Height) * Mathf.SmoothStep(160f, 60f, (float)s.CoastDistance);
        c = c.Lerp(Sand, beach * (1 - rockiness));
        c = c.Lerp(WetSand, Mathf.SmoothStep(0.9f, 0.3f, (float)s.Height));
        return c;
    }
}
