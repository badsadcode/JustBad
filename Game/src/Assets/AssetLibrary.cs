using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using JustBad.Core.Assets;

namespace JustBad.Assets;

/// <summary>An asset ready to place: the instantiated scene, its description, and its markers resolved to nodes.</summary>
public sealed class LoadedAsset
{
    public required string Path { get; init; }
    public required AssetDescription Description { get; init; }
    public required Node3D Root { get; init; }
    public Dictionary<AssetMarker, Node3D> Markers { get; } = new();
    public List<AssetMarker> Unresolved { get; } = new();

    /// <summary>Local-space bounds of everything visible in the asset.</summary>
    public Aabb Bounds()
    {
        Aabb? box = null;
        var inv = Root.GlobalTransform.AffineInverse();
        foreach (var vi in Root.FindChildren("*", "VisualInstance3D", true, false).OfType<VisualInstance3D>())
        {
            if (vi is Label3D) continue;
            var b = (inv * vi.GlobalTransform) * vi.GetAabb();
            box = box is null ? b : box.Value.Merge(b);
        }
        return box ?? new Aabb();
    }
}

/// <summary>
/// Loads generated assets (M1.7): the visual comes from Godot's own glTF import of the .glb (meshes, skins,
/// animations, -colonly collision), the meaning comes from Core's <see cref="AssetReader"/> reading the same .glb
/// and its .noor.json. Markers are matched to imported nodes by name. Asset front is +Z (Noor), which is Godot's
/// <c>Vector3.ModelFront</c>.
/// </summary>
public static class AssetLibrary
{
    public const string GeneratedRoot = "res://assets/generated";

    /// <summary>Every main .glb under assets/generated (LOD files excluded).</summary>
    public static List<string> FindAll()
    {
        var found = new List<string>();
        using var root = DirAccess.Open(GeneratedRoot);
        if (root is null) return found;
        foreach (var tool in root.GetDirectories())
            foreach (var f in DirAccess.GetFilesAt($"{GeneratedRoot}/{tool}"))
                if (f.EndsWith(".glb") && !f.Contains(".lod")) found.Add($"{GeneratedRoot}/{tool}/{f}");
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    public static LoadedAsset Load(string glbPath)
    {
        string baseName = glbPath.GetFile().GetBaseName();
        string manifestPath = glbPath.GetBaseDir() + "/" + baseName + ".noor.json";
        var bytes = FileAccess.GetFileAsBytes(glbPath);
        if (bytes.Length == 0) throw new InvalidOperationException($"cannot read {glbPath}");
        string? manifest = FileAccess.FileExists(manifestPath) ? FileAccess.GetFileAsString(manifestPath) : null;
        var desc = AssetReader.Read(bytes, manifest, baseName);

        var scene = GD.Load<PackedScene>(glbPath) ?? throw new InvalidOperationException($"{glbPath} is not imported (run Godot --import)");
        var root = scene.Instantiate<Node3D>();
        root.Name = baseName;
        var asset = new LoadedAsset { Path = glbPath, Description = desc, Root = root };
        foreach (var m in desc.Markers)
        {
            var node = root.FindChild(m.NodeName, true, false) as Node3D
                       ?? root.FindChild(m.NodeName.Replace('.', '_'), true, false) as Node3D;   // importer sanitising
            if (node is null) asset.Unresolved.Add(m); else asset.Markers[m] = node;
        }
        return asset;
    }
}
