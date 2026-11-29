using System;
using System.Collections.Generic;
using System.Text.Json;

namespace JustBad.Core.Assets;

/// <summary>What JUST BAD treats an asset as, whatever its generator called it.</summary>
public enum AssetKind { Unknown, Prop, Weapon, Vehicle, Building, Character, Animal, Vegetation, Level }

public enum IssueLevel { Info, Warning, Error }

public readonly record struct AssetIssue(IssueLevel Level, string Field, string Message)
{
    public override string ToString() => $"{Level} {Field}: {Message}";
}

/// <summary>
/// One point of interest inside an asset: a Noor marker (socket, door, seat, vehicle.wheel...), or the equivalent
/// from a generator's own schema, normalised. <see cref="NodeName"/> is how the game finds the node after import.
/// </summary>
public sealed record AssetMarker(int Node, string NodeName, string NodePath, string Kind, string Id, string PropsJson)
{
    public JsonElement Props => JsonDocument.Parse(string.IsNullOrEmpty(PropsJson) ? "{}" : PropsJson).RootElement;
}

/// <summary>
/// Everything JUST BAD needs to know about a generated asset, normalised from Noor Interchange v0.2–v0.4,
/// BadChopShop/BadGun's v0.5 drafts and the BadCharacters / BadZoo schemas (M1.7, D19). Problems are reported as
/// <see cref="Issues"/> on the field concerned, never as exceptions (NoorEngine importer behaviour).
/// </summary>
public sealed class AssetDescription
{
    public string Name { get; init; } = "";
    public string Id { get; init; } = "";
    public AssetKind Kind { get; init; }
    public string Tool { get; init; } = "";
    public string Interchange { get; init; } = "";        // "0.4", "0.2", "badcharacters/1", ...
    public string? SubKind { get; init; }                  // weapon archetype, vehicle class, species...
    public List<AssetMarker> Markers { get; } = new();
    public List<(int Node, string NodeName, string Part)> Parts { get; } = new();
    public List<(int Node, string NodeName, string Shape)> Collision { get; } = new();
    public List<string> LodFiles { get; } = new();
    public List<string> Animations { get; } = new();
    public int SkinJoints { get; init; }
    public int NodeCount { get; init; }
    /// <summary>The tool-specific block (vehicle physics, weapon stats...) as raw JSON, if any.</summary>
    public Dictionary<string, string> Blocks { get; } = new();
    public List<AssetIssue> Issues { get; } = new();

    public bool HasErrors => Issues.Exists(i => i.Level == IssueLevel.Error);
    public IEnumerable<AssetMarker> MarkersOf(string kind) => Markers.FindAll(m => m.Kind == kind);
    public override string ToString() => $"{Kind} '{Name}' ({Tool}, {Interchange}): {Markers.Count} markers, {Issues.Count} issues";
}
