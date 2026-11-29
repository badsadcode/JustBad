using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace JustBad.Core.Assets;

/// <summary>
/// Reads a generated asset — the GLB plus, if present, its <c>.noor.json</c> manifest — into an
/// <see cref="AssetDescription"/>. Pure C#: no engine, so the game, tests and tools all agree.
/// Tolerant by design: unknown fields are ignored, missing optional ones are reported as issues.
/// </summary>
public static class AssetReader
{
    public static AssetDescription Read(byte[] glb, string? manifestJson = null, string name = "")
    {
        using var gltf = JsonDocument.Parse(GlbJson(glb));
        JsonDocument? manifest = manifestJson is null ? null : JsonDocument.Parse(manifestJson);
        try { return Build(gltf.RootElement, manifest?.RootElement, name); }
        finally { manifest?.Dispose(); }
    }

    /// <summary>The JSON chunk of a binary glTF.</summary>
    public static string GlbJson(byte[] glb)
    {
        if (glb.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(glb) != 0x46546C67) throw new FormatException("Not a GLB file.");
        int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
        if (BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(16)) != 0x4E4F534A) throw new FormatException("GLB's first chunk is not JSON.");
        return Encoding.UTF8.GetString(glb, 20, len);
    }

    private static AssetDescription Build(JsonElement g, JsonElement? m, string fallbackName)
    {
        var nodes = g.TryGetProperty("nodes", out var n) ? n.EnumerateArray().ToArray() : Array.Empty<JsonElement>();
        var parent = new int[nodes.Length];
        Array.Fill(parent, -1);
        for (int i = 0; i < nodes.Length; i++)
            if (nodes[i].TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) parent[c.GetInt32()] = i;
        string NodeName(int i) => nodes[i].TryGetProperty("name", out var nm) ? nm.GetString() ?? $"node{i}" : $"node{i}";
        string PathOf(int i) { var parts = new List<string>(); for (int k = i; k >= 0; k = parent[k]) parts.Add(NodeName(k)); parts.Reverse(); return string.Join("/", parts); }

        JsonElement sceneExtras = default;
        if (g.TryGetProperty("scenes", out var scenes) && scenes.GetArrayLength() > 0)
        {
            int si = g.TryGetProperty("scene", out var s) ? s.GetInt32() : 0;
            scenes[si].TryGetProperty("extras", out sceneExtras);
        }

        // which schema?
        string tool = "", interchange = "";
        AssetKind kind = AssetKind.Unknown;
        string? sub = null;
        var issues = new List<AssetIssue>();
        var blocks = new Dictionary<string, string>();
        var lodFiles = new List<string>();
        if (m is { } man)
        {
            interchange = Str(man, "noor_interchange");
            tool = man.TryGetProperty("generator", out var gen) ? Str(gen, "tool") : "";
            kind = KindOf(Str(man, "kind"));
            foreach (var p in man.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Object && p.Name is "vehicle" or "badgun" or "badchopshop" or "badbuilding" or "space" or "bounds")
                    blocks[p.Name] = p.Value.GetRawText();
            if (man.TryGetProperty("space", out var space))
            {
                if (Str(space, "up") is { Length: > 0 } up && up != "+Y") issues.Add(new(IssueLevel.Error, "space.up", $"is {up}; JUST BAD needs +Y"));
                if (Str(space, "forward") is { Length: > 0 } fw && fw != "+Z") issues.Add(new(IssueLevel.Error, "space.forward", $"is {fw}; Noor front is +Z"));
                if (Str(space, "units") is { Length: > 0 } u && u is not ("meters" or "metres" or "m")) issues.Add(new(IssueLevel.Error, "space.units", $"is {u}"));
            }
            else issues.Add(new(IssueLevel.Warning, "space", "missing; assuming +Y up, +Z front, metres"));
            if (interchange is not ("0.2" or "0.3" or "0.4" or "0.5")) issues.Add(new(IssueLevel.Warning, "noor_interchange", $"unknown version '{interchange}'"));
            if (man.TryGetProperty("badgun", out var bg))   // v0.4 has no weapon kind (BadGun's proposal): it says prop
            {
                kind = AssetKind.Weapon;
                sub = bg.TryGetProperty("weapon", out var wp) ? Str(wp, "family") : Str(bg, "kind");
            }
            if (man.TryGetProperty("vehicle", out var veh)) sub = Str(veh, "class");
            if (man.TryGetProperty("lods", out var lods))
                foreach (var l in lods.EnumerateArray())
                    if (Str(l, "file") is { Length: > 0 } f) lodFiles.Add(f);
            if (man.TryGetProperty("files", out var files))
                foreach (var f in files.EnumerateArray())
                    if (Str(f, "role") == "lod" && Str(f, "path") is { Length: > 0 } p) lodFiles.Add(p);
        }
        else if (sceneExtras.ValueKind == JsonValueKind.Object)
        {
            if (sceneExtras.TryGetProperty("badcharacters", out var bc)) { tool = "BadCharacters"; interchange = Str(bc, "schema"); kind = AssetKind.Character; blocks["badcharacters"] = bc.GetRawText(); }
            else if (sceneExtras.TryGetProperty("badzoo", out var bz)) { tool = "BadZoo"; interchange = Str(bz, "schema"); kind = AssetKind.Animal; blocks["badzoo"] = bz.GetRawText();
                if (bz.TryGetProperty("recipe", out var r)) sub = Str(r, "species"); }
            issues.Add(new(IssueLevel.Info, "manifest", $"no .noor.json; read {tool}'s own scene extras ({interchange})"));
        }
        else issues.Add(new(IssueLevel.Warning, "manifest", "no manifest and no known scene extras"));

        var desc = new AssetDescription
        {
            Name = m is { } mm && Str(mm, "name") is { Length: > 0 } nm2 ? nm2 : fallbackName,
            Id = m is { } m2 ? Str(m2, "id") : "",
            Kind = kind, Tool = tool, Interchange = interchange, SubKind = sub,
            NodeCount = nodes.Length,
            SkinJoints = g.TryGetProperty("skins", out var skins) && skins.GetArrayLength() > 0 && skins[0].TryGetProperty("joints", out var j) ? j.GetArrayLength() : 0,
        };
        desc.Issues.AddRange(issues);
        foreach (var (k, v) in blocks) desc.Blocks[k] = v;
        desc.LodFiles.AddRange(lodFiles.Distinct());
        if (g.TryGetProperty("animations", out var anims))
            foreach (var a in anims.EnumerateArray()) desc.Animations.Add(Str(a, "name"));

        // markers, parts and collision from node extras, whatever the schema
        for (int i = 0; i < nodes.Length; i++)
        {
            string name = NodeName(i);
            if (!nodes[i].TryGetProperty("extras", out var ex) || ex.ValueKind != JsonValueKind.Object)
            {
                if (name.StartsWith("SOCKET_", StringComparison.Ordinal))
                    desc.Markers.Add(new(i, name, PathOf(i), "socket", name["SOCKET_".Length..], "{}"));
                if (name.EndsWith("-colonly") || name.EndsWith("-convcolonly"))
                    desc.Collision.Add((i, name, name.EndsWith("-convcolonly") ? "convex" : "mesh"));
                continue;
            }
            if (ex.TryGetProperty("noor", out var noor) && noor.ValueKind == JsonValueKind.Object)
            {
                if (Str(noor, "marker") is { Length: > 0 } mk)
                    desc.Markers.Add(new(i, name, PathOf(i), mk, Str(noor, "id") is { Length: > 0 } id ? id : name,
                        noor.TryGetProperty("props", out var pr) ? pr.GetRawText() : MarkerFields(noor)));
                if (Str(noor, "part") is { Length: > 0 } part) desc.Parts.Add((i, name, part));
                if (Str(noor, "collision") is { Length: > 0 } col) desc.Collision.Add((i, name, col));
            }
            foreach (var schema in new[] { "badcharacters", "badzoo" })
                if (ex.TryGetProperty(schema, out var own) && own.ValueKind == JsonValueKind.Object && own.TryGetProperty("socket", out var sock))
                {
                    // BadCharacters / BadZoo: {"socket": true} on a node named Socket_<Where>, or {"socket": "<id>"}
                    string id = sock.ValueKind == JsonValueKind.String ? sock.GetString()!
                        : name.StartsWith("Socket_", StringComparison.Ordinal) ? name["Socket_".Length..] : name;
                    desc.Markers.Add(new(i, name, PathOf(i), "socket", id, own.GetRawText()));
                }
            if (!ex.TryGetProperty("noor", out _) && name.StartsWith("SOCKET_", StringComparison.Ordinal))
                desc.Markers.Add(new(i, name, PathOf(i), "socket", name["SOCKET_".Length..], "{}"));
        }
        if (desc.Kind == AssetKind.Unknown) desc.Issues.Add(new(IssueLevel.Warning, "kind", "could not tell what this asset is"));
        return desc;
    }

    /// <summary>Some generators put marker fields directly beside "marker" instead of under "props".</summary>
    private static string MarkerFields(JsonElement noor)
    {
        var sb = new StringBuilder("{");
        bool first = true;
        foreach (var p in noor.EnumerateObject())
        {
            if (p.Name is "v" or "marker" or "id" or "tags") continue;
            if (!first) sb.Append(',');
            sb.Append(JsonSerializer.Serialize(p.Name)).Append(':').Append(p.Value.GetRawText());
            first = false;
        }
        return sb.Append('}').ToString();
    }

    private static AssetKind KindOf(string k) => k.Split('.')[0] switch
    {
        "prop" => AssetKind.Prop, "weapon" => AssetKind.Weapon, "vehicle" => AssetKind.Vehicle, "building" => AssetKind.Building,
        "character" => AssetKind.Character, "animal" => AssetKind.Animal, "vegetation" => AssetKind.Vegetation, "level" => AssetKind.Level,
        _ => AssetKind.Unknown,
    };

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
