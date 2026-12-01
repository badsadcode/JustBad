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
    // metres per texture repeat, and how strongly each photo's normal map shows
    private static readonly float[] TexScale = { 4.0f, 3.0f, 3.5f, 9.0f, 4.0f, 2.5f, 5.0f, 5.0f };
    private static readonly float[] NormalStrength = { 0.6f, 0.8f, 0.9f, 1.0f, 0.7f, 0.8f, 0.7f, 0.5f };

    private static ShaderMaterial? _material;
    private static readonly System.Collections.Generic.List<ShaderMaterial> _copies = new();

    /// <summary>The shared terrain material (one instance for all tiles).</summary>
    public static ShaderMaterial Material => _material ??= Build();

    /// <summary>Pixel-art set (default, D22) or the CC0 photo set. Applies to every terrain material.</summary>
    public static bool PixelMode { get; private set; } = true;

    /// <summary>Materials duplicated from <see cref="Material"/> (e.g. the far mesh) that must follow mode changes.</summary>
    public static void Register(ShaderMaterial copy) { _copies.Add(copy); Apply(copy); }

    public static void SetPixelMode(bool on)
    {
        PixelMode = on;
        Apply(Material);
        _copies.RemoveAll(m => !GodotObject.IsInstanceValid(m));
        foreach (var m in _copies) Apply(m);
    }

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
        var caustic = new FastNoiseLite
        {
            NoiseType = FastNoiseLite.NoiseTypeEnum.Cellular, Frequency = 0.02f, Seed = 33,
            CellularDistanceFunction = FastNoiseLite.CellularDistanceFunctionEnum.Euclidean,
            CellularReturnType = FastNoiseLite.CellularReturnTypeEnum.Distance2Sub, CellularJitter = 1.0f,
        };
        m.SetShaderParameter("caustic_tex", new NoiseTexture2D { Width = 256, Height = 256, Seamless = true, Noise = caustic, GenerateMipmaps = true, Normalize = true });
        // the far map (D35): baked by `--lab=terrain --bake-far-map`
        if (ResourceLoader.Exists(FarMap.Dir + "/far_colour.png"))
        {
            m.SetShaderParameter("far_colour", GD.Load<Texture2D>(FarMap.Dir + "/far_colour.png"));
            m.SetShaderParameter("far_normal", GD.Load<Texture2D>(FarMap.Dir + "/far_normal.png"));
            m.SetShaderParameter("far_world", (float)JustBad.Core.World.WorldConst.WorldSize);
            m.SetShaderParameter("far_on", !OS.GetCmdlineUserArgs().Contains("--no-far-map"));
        }
        Apply(m);
        return m;
    }

    private sealed record TextureSet(Texture Albedo, Texture Normals, Vector3[] Tint, float[] Scale, float[] NormalStrength, bool Pixel);
    private static TextureSet? _photo, _pixel;

    private static void Apply(ShaderMaterial m)
    {
        var set = PixelMode ? (_pixel ??= LoadPixel()) : (_photo ??= LoadPhoto());
        m.SetShaderParameter("albedo_rough", set.Albedo);
        m.SetShaderParameter("normals", set.Normals);
        m.SetShaderParameter("tint", set.Tint);
        m.SetShaderParameter("tex_scale", set.Scale);
        m.SetShaderParameter("normal_strength", set.NormalStrength);
        m.SetShaderParameter("pixel_mode", set.Pixel);
    }

    private static TextureSet LoadPhoto()
    {
        // tint each photo so its average colour becomes the palette colour (in linear light)
        var json = Json.ParseString(FileAccess.GetFileAsString("res://assets/textures/terrain/terrain_textures.json")).AsGodotDictionary();
        var avg = json["average_srgb"].AsGodotArray();
        var tint = new Vector3[Albedo.Length];
        for (int i = 0; i < tint.Length; i++)
        {
            var a = avg[i].AsGodotArray();
            var photo = new Color((float)a[0], (float)a[1], (float)a[2]).SrgbToLinear();
            var want = Albedo[i].SrgbToLinear();
            tint[i] = new Vector3(want.R / Math.Max(photo.R, 0.02f), want.G / Math.Max(photo.G, 0.02f), want.B / Math.Max(photo.B, 0.02f));
        }
        return new TextureSet(
            GD.Load<CompressedTexture2DArray>("res://assets/textures/terrain/terrain_albedo_rough.webp"),
            GD.Load<CompressedTexture2DArray>("res://assets/textures/terrain/terrain_normal.webp"),
            tint, TexScale, NormalStrength, false);
    }

    private static TextureSet LoadPixel()
    {
        // the pixel set is authored in final colours (no tint); each slice covers its own metres (4 or 8, at 32 px/m)
        var json = Json.ParseString(FileAccess.GetFileAsString("res://assets/textures/pixel/terrain_pixel.json")).AsGodotDictionary();
        var slices = json["slices"].AsGodotArray();
        var scale = new float[slices.Count];
        for (int i = 0; i < scale.Length; i++) scale[i] = (float)slices[i].AsGodotDictionary()["metres"].AsDouble();
        var tint = Enumerable.Repeat(Vector3.One, scale.Length).ToArray();
        var normalStrength = Enumerable.Repeat(0.9f, scale.Length).ToArray();
        return new TextureSet(
            GD.Load<CompressedTexture2DArray>("res://assets/textures/pixel/terrain_pixel_albedo_rough.png"),
            GD.Load<CompressedTexture2DArray>("res://assets/textures/pixel/terrain_pixel_normal.png"),
            tint, scale, normalStrength, true);
    }

    /// <summary>Flat colour for maps (overview): weighted surface albedo.</summary>
    public static Color Blend(ReadOnlySpan<float> surfaceWeights)
    {
        var c = new Color(0, 0, 0);
        for (int i = 0; i < surfaceWeights.Length; i++) c += Albedo[i] * surfaceWeights[i];
        return c with { A = 1 };
    }
}
