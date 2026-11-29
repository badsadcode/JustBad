using System;
using System.Numerics;

namespace JustBad.Core.World;

/// <summary>
/// The floating-origin bookkeeping, without any engine. The engine keeps every object at
/// <c>local = world - Origin</c> in single-precision floats; when the focus (camera/player) wanders more than
/// <see cref="WorldConst.RebaseDistance"/> away, the origin jumps to a snapped point near the focus and every
/// local position moves by <see cref="Rebase.Shift"/>. Height is never rebased (Y origin stays 0): the archipelago
/// is ~2.5 km tall and aircraft fly a few km up, well inside float precision.
/// </summary>
public sealed class FloatingOrigin
{
    public WorldPos Origin { get; private set; }
    public long RebaseCount { get; private set; }

    public FloatingOrigin(WorldPos initial = default) => Origin = Snap(initial);

    /// <summary>The origin a focus position would get: snapped to the 64 m grid horizontally, Y = 0.</summary>
    public static WorldPos Snap(WorldPos p) => new(
        Math.Floor(p.X / WorldConst.OriginSnap) * WorldConst.OriginSnap,
        0,
        Math.Floor(p.Z / WorldConst.OriginSnap) * WorldConst.OriginSnap);

    /// <summary>True when the focus is far enough from the origin that a rebase is due.</summary>
    public bool NeedsRebase(WorldPos focus) =>
        Math.Abs(focus.X - Origin.X) > WorldConst.RebaseDistance ||
        Math.Abs(focus.Z - Origin.Z) > WorldConst.RebaseDistance;

    /// <summary>Rebase if needed. Returns null when nothing changes.</summary>
    public Rebase? Update(WorldPos focus) => NeedsRebase(focus) ? MoveTo(focus) : null;

    /// <summary>Unconditionally move the origin to the snapped point near <paramref name="target"/>
    /// (teleports, labs). Returns null if the snapped origin is unchanged.</summary>
    public Rebase? MoveTo(WorldPos target)
    {
        WorldPos next = Snap(target);
        if (next == Origin) return null;
        var rebase = new Rebase(Origin, next);
        Origin = next;
        RebaseCount++;
        return rebase;
    }
}

/// <summary>One origin move. Add <see cref="Shift"/> to every engine-local position to keep the world still.</summary>
public readonly record struct Rebase(WorldPos From, WorldPos To)
{
    /// <summary>Exact in float: both origins are multiples of 64 m within the 64 km world.</summary>
    public Vector3 Shift => new((float)(From.X - To.X), (float)(From.Y - To.Y), (float)(From.Z - To.Z));
}
