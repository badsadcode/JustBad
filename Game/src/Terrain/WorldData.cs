using System;
using Godot;
using JustBad.Core.Atlas;
using System.Linq;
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

/// <summary>
/// Look of each <see cref="Surface"/> (sRGB albedo, roughness, detail and bump strength) and the terrain material
/// built from it. One table for the shader and the overview map.
/// </summary>
public static class TerrainPalette
{
    public static readonly Color[] Albedo =
    {
        new(0.84f, 0.77f, 0.58f), // Sand
        new(0.30f, 0.42f, 0.17f), // Grass
        new(0.12f, 0.24f, 0.08f), // Jungle
        new(0.44f, 0.42f, 0.39f), // Rock
        new(0.56f, 0.30f, 0.17f), // Laterite
        new(0.24f, 0.23f, 0.23f), // Ash
        new(0.47f, 0.50f, 0.20f), // Fields
        new(0.70f, 0.66f, 0.50f), // Seabed
    };
    private static readonly float[] Roughness = { 0.85f, 0.92f, 0.95f, 0.80f, 0.90f, 0.88f, 0.93f, 0.75f };
    private static readonly float[] DetailStrength = { 0.35f, 0.70f, 0.80f, 0.90f, 0.55f, 0.60f, 0.65f, 0.40f };
    private static readonly float[] BumpStrength = { 0.04f, 0.10f, 0.16f, 0.30f, 0.08f, 0.12f, 0.07f, 0.03f };

    private static ShaderMaterial? _material;

    /// <summary>The shared terrain material (one instance for all tiles).</summary>
    public static ShaderMaterial Material => _material ??= Build();

    private static ShaderMaterial Build()
    {
        var noise = new FastNoiseLite
        {
            NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Seed = 1890, Frequency = 0.02f,
            FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 4,
        };
        var detail = new NoiseTexture2D { Width = 512, Height = 512, Seamless = true, GenerateMipmaps = true, Noise = noise, Normalize = true };
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/terrain.gdshader") };
        m.SetShaderParameter("detail", detail);
        m.SetShaderParameter("albedo", Albedo.Select(c => new Vector3(c.SrgbToLinear().R, c.SrgbToLinear().G, c.SrgbToLinear().B)).ToArray());
        m.SetShaderParameter("roughness", Roughness);
        m.SetShaderParameter("detail_strength", DetailStrength);
        m.SetShaderParameter("bump_strength", BumpStrength);
        return m;
    }

    /// <summary>Flat colour for maps (overview): weighted surface albedo.</summary>
    public static Color Blend(ReadOnlySpan<float> surfaceWeights)
    {
        var c = new Color(0, 0, 0);
        for (int i = 0; i < surfaceWeights.Length; i++) c += Albedo[i] * surfaceWeights[i];
        return c with { A = 1 };
    }
}
