using System;
using System.Numerics;
using JustBad.Core.Sky;
using Xunit;

namespace JustBad.Core.Tests;

public class LightModelTests
{
    // the first evening moment (from noon, in minutes) when the sun's elevation drops below e degrees
    private static double EveningWhen(double e)
    {
        for (double h = 12; h < 24; h += 1 / 60.0)
            if (SkyClock.SunElevationDeg(h) < e) return h;
        throw new InvalidOperationException();
    }

    [Fact]
    public void NightsAreMoonlitWhateverThePhase()
    {
        // two weeks of midnights: new moon and full moon both light the night, a new moon at 60% or more of a full one
        float lo = float.MaxValue, hi = 0;
        for (int day = 0; day < 30; day++)
        {
            var l = LightModel.At(day * 24 + 0.0, 0, 0);
            Assert.True(l.MoonDirection.Y > 0.8f, $"day {day}: moon only {l.MoonDirection.Y:0.00} up at midnight");
            Assert.Equal(0, l.SunEnergy, 3);
            lo = Math.Min(lo, l.MoonEnergy); hi = Math.Max(hi, l.MoonEnergy);
        }
        Assert.InRange(lo, 0.2f, 0.4f);
        Assert.InRange(lo / hi, 0.58f, 0.7f);
    }

    [Fact]
    public void AtDuskTheSunAndTheMoonLightTogether()
    {
        // just after sunset: warm sunlight still on, the moon rising on the other side
        var l = LightModel.At(EveningWhen(-0.5), 0, 0);
        Assert.True(l.SunEnergy > 0.1f && l.MoonEnergy > 0.01f, $"sun {l.SunEnergy:0.00}, moon {l.MoonEnergy:0.000}");
        Assert.True(l.SunColor.Z < 0.5f * l.SunColor.X, "the sunset light is warm");
        var sun = SkyClock.SunDirection(EveningWhen(-0.5));
        Assert.True(Vector2.Dot(Vector2.Normalize(new(sun.X, sun.Z)), Vector2.Normalize(new(l.MoonDirection.X, l.MoonDirection.Z))) < -0.99f,
            "the moon stands opposite the sun");
        Assert.True(l.MoonDirection.Y > 0.1f, "and is already up");
    }

    [Fact]
    public void NoonIsTheLightBeforeTheLightModel()
    {
        var l = LightModel.At(12, 0, 0);
        Assert.Equal(1.5f, l.SunEnergy, 2);
        Assert.Equal(0, l.MoonEnergy, 3);
        Assert.Equal(1.0f, l.Exposure, 2);
    }

    [Fact]
    public void NothingJumpsThroughADay()
    {
        var prev = LightModel.At(0, 0.2, 0);
        for (double h = 1 / 60.0; h <= 48; h += 1 / 60.0)
        {
            var l = LightModel.At(h, 0.2, 0);
            Assert.True(Math.Abs(l.SunEnergy - prev.SunEnergy) < 0.05f, $"sun energy jumps at {h:0.00} h");
            Assert.True(Math.Abs(l.MoonEnergy - prev.MoonEnergy) < 0.02f, $"moon energy jumps at {h:0.00} h");
            Assert.True(Vector3.Distance(l.SunColor, prev.SunColor) < 0.05f, $"sun colour jumps at {h:0.00} h");
            Assert.True(Math.Abs(l.Exposure - prev.Exposure) < 0.01f, $"exposure jumps at {h:0.00} h");
            Assert.True(Vector3.Distance(l.Grade.HighlightTint, prev.Grade.HighlightTint) < 0.02f, $"grade jumps at {h:0.00} h");
            prev = l;
        }
    }

    [Fact]
    public void RainFlattensTheGrade()
    {
        var dry = LightModel.At(17, 0, 0).Grade;
        var wet = LightModel.At(17, 0.9, 1).Grade;
        Assert.True(wet.Saturation < dry.Saturation - 0.15f);
        Assert.True(Vector3.Distance(wet.HighlightTint, Vector3.One) < 0.01f);
    }
}
