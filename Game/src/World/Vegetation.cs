using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace JustBad.World;

/// <summary>
/// The tree palette (D32): 43 tropical species picked from Tom's vegetation packs and imported by
/// tools/vegetation/import_vegetation.py into Game/assets/vegetation (geometry-only GLBs, each species' bark and leaf
/// textures once, original and pixel-art, and vegetation.json). Loads a species' meshes (forms A/B, LOD 0/1) and gives
/// them the game's own materials: vegetation_bark / vegetation_leaves, one pair per species, shared by every instance.
/// <see cref="SetPixelMode"/> follows the terrain's F4 (pixel art or the packs' smooth originals).
/// </summary>
public static class Vegetation
{
    public const string Root = "res://assets/vegetation";

    public sealed record Material(string Slot, bool AlphaMask, float AlphaCutoff, float Roughness, bool VertexColors, string Texture, string TexturePixel);
    public sealed record Form(float HeightM, int TrianglesLod0, int TrianglesLod1);
    public sealed record Species(string Id, string CommonName, string ScientificName, string Pack, string[] Zones,
        IReadOnlyDictionary<string, Form> Forms, IReadOnlyList<Material> Materials)
    {
        public float Height => Forms.Values.Max(f => f.HeightM);
        public string PrimaryZone => Zones.Length > 0 ? Zones[0] : "";
    }

    private static List<Species>? _all;
    private static readonly Dictionary<string, Dictionary<string, ShaderMaterial>> _materials = new();
    private static readonly Dictionary<(string, string, int), Mesh> _meshes = new();
    public static bool PixelMode { get; private set; } = true;

    public static IReadOnlyList<Species> All => _all ??= LoadManifest();

    public static Species Get(string id) => All.First(s => s.Id == id);

    private static List<Species> LoadManifest()
    {
        using var f = FileAccess.Open($"{Root}/vegetation.json", FileAccess.ModeFlags.Read)
            ?? throw new InvalidOperationException($"{Root}/vegetation.json missing: run tools/vegetation/import_vegetation.py");
        using var doc = JsonDocument.Parse(f.GetAsText());
        var list = new List<Species>();
        foreach (var s in doc.RootElement.GetProperty("species").EnumerateArray())
        {
            var forms = new Dictionary<string, Form>();
            foreach (var fe in s.GetProperty("forms").EnumerateObject())
                forms[fe.Name] = new Form((float)fe.Value.GetProperty("height_m").GetDouble(),
                    fe.Value.GetProperty("triangles_lod0").GetInt32(), fe.Value.GetProperty("triangles_lod1").GetInt32());
            var mats = s.GetProperty("materials").EnumerateArray().Select(m => new Material(
                m.GetProperty("slot").GetString()!, m.GetProperty("alpha_mask").GetBoolean(),
                m.GetProperty("alpha_cutoff").ValueKind == JsonValueKind.Number ? (float)m.GetProperty("alpha_cutoff").GetDouble() : 0.5f,
                (float)m.GetProperty("roughness").GetDouble(), m.GetProperty("vertex_colors").GetBoolean(),
                m.GetProperty("texture").GetString()!, m.GetProperty("texture_pixel").GetString()!)).ToList();
            list.Add(new Species(s.GetProperty("id").GetString()!, s.GetProperty("common_name").GetString()!,
                s.GetProperty("scientific_name").GetString()!, s.GetProperty("pack").GetString()!,
                s.GetProperty("zones").EnumerateArray().Select(z => z.GetString()!).ToArray(), forms, mats));
        }
        return list;
    }

    /// <summary>The mesh of one form ("A"/"B") at one LOD (0 near, 1 far), with the species' materials on its surfaces.</summary>
    public static Mesh Mesh(Species s, string form, int lod)
    {
        if (_meshes.TryGetValue((s.Id, form, lod), out var cached)) return cached;
        var scene = GD.Load<PackedScene>($"{Root}/{s.Id}/{s.Id}_{form}_lod{lod}.glb");
        var root = scene.Instantiate();
        var mi = root.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().First();
        var mesh = (Mesh)mi.Mesh.Duplicate();
        root.Free();
        var mats = Materials(s);
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
        {
            string name = mesh.SurfaceGetMaterial(i)?.ResourceName ?? "";
            string slot = (name.Contains('|') ? name[(name.LastIndexOf('|') + 1)..] : name).Trim().ToLowerInvariant().Replace(' ', '_');
            if (mats.TryGetValue(slot, out var m))
            {
                mesh.SurfaceSetMaterial(i, m);
                if (lod == 0 && m.Shader.ResourcePath.EndsWith("leaves.gdshader") && !m.HasMeta("crown")) MeasureCrown(m, mesh, i);
            }
            else GD.PushWarning($"Vegetation: {s.Id} {form} lod{lod}: surface '{name}' has no material slot");
        }
        _meshes[(s.Id, form, lod)] = mesh;
        return mesh;
    }

    /// <summary>The leaf mass's middle and half size, from the first near mesh loaded (D33): the leaves' crown shading.</summary>
    private static void MeasureCrown(ShaderMaterial m, Mesh mesh, int surface)
    {
        var verts = (Vector3[])mesh.SurfaceGetArrays(surface)[(int)Godot.Mesh.ArrayType.Vertex];
        if (verts.Length == 0) return;
        Vector3 lo = verts[0], hi = verts[0];
        foreach (var v in verts) { lo = lo.Min(v); hi = hi.Max(v); }
        m.SetShaderParameter("crown_centre", (lo + hi) * 0.5f);
        m.SetShaderParameter("crown_extent", ((hi - lo) * 0.5f).Max(new Vector3(0.2f, 0.2f, 0.2f)));
        m.SetMeta("crown", true);
    }

    /// <summary>The species' materials by slot ("wood", "foliage", ...), built once.</summary>
    public static IReadOnlyDictionary<string, ShaderMaterial> Materials(Species s)
    {
        if (_materials.TryGetValue(s.Id, out var have)) return have;
        var bark = GD.Load<Shader>("res://shaders/vegetation_bark.gdshader");
        var leaves = GD.Load<Shader>("res://shaders/vegetation_leaves.gdshader");
        var dict = new Dictionary<string, ShaderMaterial>();
        foreach (var m in s.Materials)
        {
            var mat = new ShaderMaterial { Shader = m.AlphaMask ? leaves : bark };
            mat.SetShaderParameter("height", s.Height);
            mat.SetShaderParameter("roughness", m.Roughness);
            mat.SetShaderParameter("use_vertex_color", m.VertexColors);
            if (m.AlphaMask) mat.SetShaderParameter("alpha_cutoff", m.AlphaCutoff);
            mat.SetMeta("veg_tex", $"{Root}/{s.Id}/{m.Texture}");
            mat.SetMeta("veg_tex_px", $"{Root}/{s.Id}/{m.TexturePixel}");
            Apply(mat);
            dict[m.Slot] = mat;
        }
        _materials[s.Id] = dict;
        return dict;
    }

    /// <summary>Pixel-art textures (default) or the packs' smooth originals, on every species already loaded.</summary>
    public static void SetPixelMode(bool on)
    {
        PixelMode = on;
        foreach (var set in _materials.Values)
            foreach (var m in set.Values) Apply(m);
    }

    private static void Apply(ShaderMaterial m)
    {
        m.SetShaderParameter("pixel_mode", PixelMode);
        m.SetShaderParameter("albedo_tex", GD.Load<Texture2D>((string)m.GetMeta(PixelMode ? "veg_tex_px" : "veg_tex")));
    }
}
