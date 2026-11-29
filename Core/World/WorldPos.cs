using System;
using System.Numerics;

namespace JustBad.Core.World;

/// <summary>World-wide constants. Metres; +X east, +Y up, +Z south (glTF/Godot convention, matches the atlas).</summary>
public static class WorldConst
{
    /// <summary>The archipelago is 64 x 64 km; the world origin (0,0) is its north-west corner.</summary>
    public const double WorldSize = 64_000;

    /// <summary>Origin positions are snapped to this grid so shader patterns and tile edges stay aligned.</summary>
    public const double OriginSnap = 64;

    /// <summary>Rebase when the focus is this far (horizontally) from the origin.</summary>
    public const double RebaseDistance = 1_024;

    /// <summary>Nothing may be converted to engine floats further than this from the origin (Thornwake's rule).
    /// At 8 km a float still resolves ~1 mm; beyond, precision bugs must fail loudly instead of jittering.</summary>
    public const double MaxLocalDistance = 8_192;
}

/// <summary>A position in the world, in double precision. The only kind of position that is saved or simulated.</summary>
public readonly record struct WorldPos(double X, double Y, double Z)
{
    public static readonly WorldPos Zero = new(0, 0, 0);

    public static WorldPos FromKm(double xKm, double zKm, double y = 0) => new(xKm * 1000, y, zKm * 1000);

    public WorldPos Offset(double dx, double dy, double dz) => new(X + dx, Y + dy, Z + dz);

    /// <summary>Horizontal distance (ignores height).</summary>
    public double HorizontalDistanceTo(WorldPos o) => Math.Sqrt((X - o.X) * (X - o.X) + (Z - o.Z) * (Z - o.Z));

    public double DistanceTo(WorldPos o) =>
        Math.Sqrt((X - o.X) * (X - o.X) + (Y - o.Y) * (Y - o.Y) + (Z - o.Z) * (Z - o.Z));

    /// <summary>Engine-local float position relative to <paramref name="origin"/>. Subtracts in double FIRST, then
    /// converts. Throws if the result would be too far from the origin to be precise.</summary>
    public Vector3 ToLocal(WorldPos origin)
    {
        double x = X - origin.X, y = Y - origin.Y, z = Z - origin.Z;
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
            throw new ArgumentOutOfRangeException(nameof(origin), "Non-finite world position.");
        if (Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z))) > WorldConst.MaxLocalDistance)
            throw new OriginTooFarException(this, origin);
        return new Vector3((float)x, (float)y, (float)z);
    }

    /// <summary>World position of an engine-local point under <paramref name="origin"/>.</summary>
    public static WorldPos FromLocal(WorldPos origin, Vector3 local) =>
        new(origin.X + local.X, origin.Y + local.Y, origin.Z + local.Z);

    public override string ToString() => FormattableString.Invariant($"({X:0.###}, {Y:0.###}, {Z:0.###})");
}

public sealed class OriginTooFarException(WorldPos position, WorldPos origin)
    : InvalidOperationException($"{position} is more than {WorldConst.MaxLocalDistance} m from origin {origin}: rebase first.")
{
    public WorldPos Position { get; } = position;
    public WorldPos Origin { get; } = origin;
}
