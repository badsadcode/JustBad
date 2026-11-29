using System;

namespace JustBad.Core.World;

/// <summary>Integer address of a square cell of the world grid (terrain tiles, streaming). Floor-correct for
/// negative coordinates, so cells left/above the world still have stable addresses (sea beyond the map edge).</summary>
public readonly record struct WorldCell(long X, long Z, double Size)
{
    public static WorldCell At(WorldPos p, double size)
    {
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        return new WorldCell((long)Math.Floor(p.X / size), (long)Math.Floor(p.Z / size), size);
    }

    /// <summary>North-west corner (minimum X and Z) at sea level.</summary>
    public WorldPos Corner => new(X * Size, 0, Z * Size);

    public WorldPos Center => new((X + 0.5) * Size, 0, (Z + 0.5) * Size);

    public override string ToString() => $"cell[{X},{Z}]@{Size}m";
}
