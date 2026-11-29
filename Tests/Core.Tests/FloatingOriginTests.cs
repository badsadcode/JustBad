using System;
using System.Numerics;
using JustBad.Core.World;
using Xunit;

namespace JustBad.Core.Tests;

public class WorldPosTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(32_000, 32_000)]
    [InlineData(63_999.999, 63_999.999)]
    [InlineData(-500, -700)]          // beyond the map edge: still valid world positions
    public void RoundTripThroughLocalIsMillimetreExact(double x, double z)
    {
        var origin = FloatingOrigin.Snap(new WorldPos(x, 0, z));
        var p = new WorldPos(x + 123.4567, 812.25, z - 987.6543);
        var back = WorldPos.FromLocal(origin, p.ToLocal(origin));
        Assert.True(back.DistanceTo(p) < 0.001, $"{p} -> {back}");
    }

    [Fact]
    public void ConvertingFarFromOriginThrows()
    {
        var p = WorldPos.FromKm(60, 60);
        Assert.Throws<OriginTooFarException>(() => p.ToLocal(WorldPos.Zero));
    }

    [Fact]
    public void WhyWeNeedThis_FloatsAt60kmLoseMillimetres()
    {
        // Documents the problem the floating origin solves: a float at 60 km cannot hold 1 mm.
        float far = 60_000f;
        Assert.Equal(far, far + 0.001f);
        float near = 100f;
        Assert.NotEqual(near, near + 0.001f);
    }

    [Fact]
    public void CellsAreFloorCorrectForNegativeCoordinates()
    {
        Assert.Equal(new WorldCell(-1, -1, 512), WorldCell.At(new WorldPos(-0.5, 0, -0.5), 512));
        Assert.Equal(new WorldCell(0, 0, 512), WorldCell.At(new WorldPos(0, 0, 511.99), 512));
        Assert.Equal(new WorldCell(124, 116, 512), WorldCell.At(WorldPos.FromKm(63.5, 59.4), 512));
    }
}

public class FloatingOriginTests
{
    [Fact]
    public void SnapsToGridAndKeepsHeightZero()
    {
        var o = FloatingOrigin.Snap(new WorldPos(44_321.7, 950, 59_400.2));
        Assert.Equal(new WorldPos(44_288, 0, 59_392), o);
    }

    [Fact]
    public void NoRebaseInsideThresholdOneRebaseOutside()
    {
        var fo = new FloatingOrigin(WorldPos.FromKm(44.3, 59.4));
        Assert.Null(fo.Update(fo.Origin.Offset(1000, 3000, -1000)));
        var r = fo.Update(fo.Origin.Offset(1100, 0, 0));
        Assert.NotNull(r);
        Assert.Equal(1, fo.RebaseCount);
        Assert.Null(fo.Update(fo.Origin.Offset(10, 0, 10)));
    }

    [Fact]
    public void ShiftKeepsEveryObjectStillInTheWorld()
    {
        var fo = new FloatingOrigin(WorldPos.FromKm(60, 60));
        var obj = new WorldPos(60_400.125, 3.5, 59_800.75);
        Vector3 local = obj.ToLocal(fo.Origin);

        var r = fo.MoveTo(obj.Offset(2_000, 0, -1_500))!.Value;
        local += r.Shift;                                   // what the engine does to every node

        Assert.True(WorldPos.FromLocal(fo.Origin, local).DistanceTo(obj) < 0.001);
    }

    [Fact]
    public void ShiftIsExactInFloat()
    {
        // Origins are 64 m multiples inside 64 km, so the shift itself never rounds.
        var r = new Rebase(new WorldPos(63_936, 0, 64), new WorldPos(64, 0, 63_936));
        Assert.Equal(63_872f, r.Shift.X);
        Assert.Equal(-63_872f, r.Shift.Z);
    }

    [Fact]
    public void TenThousandRandomRebasesNeverMoveTheWorld()
    {
        // 50 objects stand still in the world while the focus wanders (and sometimes teleports) within 6 km of them.
        // Only local positions are updated, by the shift alone; their world positions must never change.
        var rng = new Random(1890);
        var home = WorldPos.FromKm(60, 60);                 // far corner: the hard case
        var fo = new FloatingOrigin(home);
        var objects = new WorldPos[50];
        var local = new Vector3[50];
        for (int i = 0; i < objects.Length; i++)
        {
            objects[i] = home.Offset(rng.NextDouble() * 1600 - 800, rng.NextDouble() * 300, rng.NextDouble() * 1600 - 800);
            local[i] = objects[i].ToLocal(fo.Origin);
        }

        var focus = home;
        for (int step = 0; step < 10_000; step++)
        {
            bool teleport = step % 97 == 0;
            focus = teleport
                ? home.Offset(rng.NextDouble() * 12_000 - 6_000, 0, rng.NextDouble() * 12_000 - 6_000)
                : focus.Offset(rng.NextDouble() * 400 - 200, 0, rng.NextDouble() * 400 - 200);
            focus = new WorldPos(Math.Clamp(focus.X, home.X - 6_000, home.X + 6_000), 0,
                                 Math.Clamp(focus.Z, home.Z - 6_000, home.Z + 6_000));
            var r = teleport ? fo.MoveTo(focus) : fo.Update(focus);
            if (r is null) continue;
            for (int i = 0; i < objects.Length; i++) local[i] += r.Value.Shift;
        }

        Assert.True(fo.RebaseCount > 100, $"only {fo.RebaseCount} rebases");
        for (int i = 0; i < objects.Length; i++)
            Assert.True(WorldPos.FromLocal(fo.Origin, local[i]).DistanceTo(objects[i]) < 0.001, $"object {i} drifted");
    }
}
