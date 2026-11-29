using System;
using System.Linq;
using JustBad.Core.Sky;
using Xunit;
using Xunit.Abstractions;

namespace JustBad.Core.Tests;

public class SkyTests(ITestOutputHelper log)
{
    [Fact]
    public void TropicalDay_HighNoonSunAndTwelveHourNights()
    {
        double noon = SkyClock.SunElevationDeg(12), midnight = SkyClock.SunElevationDeg(0);
        log.WriteLine($"noon {noon:0.0}°, midnight {midnight:0.0}°");
        Assert.InRange(noon, 75, 90);
        Assert.True(midnight < -60);

        // sunrise: first hour the sun clears the horizon
        double rise = Enumerable.Range(0, 24 * 60).Select(m => m / 60.0).First(h => SkyClock.SunElevationDeg(h) > 0);
        double set = Enumerable.Range(12 * 60, 12 * 60).Select(m => m / 60.0).First(h => SkyClock.SunElevationDeg(h) < 0);
        log.WriteLine($"sunrise {rise:0.00} h, sunset {set:0.00} h");
        Assert.InRange(rise, 5.3, 6.2);
        Assert.InRange(set, 17.8, 18.7);
    }

    [Fact]
    public void SunRisesInTheEastSetsInTheWest()
    {
        Assert.True(SkyClock.SunDirection(7).X > 0.5);    // +x is east
        Assert.True(SkyClock.SunDirection(17).X < -0.5);
    }

    [Fact]
    public void DaylightIsSmooth()
    {
        double prev = SkyClock.Daylight(0);
        for (double h = 0; h < 48; h += 1.0 / 60)
        {
            double d = SkyClock.Daylight(h);
            Assert.True(Math.Abs(d - prev) < 0.05, $"daylight jumped at {h:0.00} h");
            prev = d;
        }
    }

    [Fact]
    public void WeatherIsDeterministicAndContinuous()
    {
        var a = new Weather(7); var b = new Weather(7);
        WeatherSample prev = a.Sample(0);
        double maxJump = 0;
        for (double h = 0; h < 24 * 20; h += 1.0 / 30)
        {
            var s = a.Sample(h);
            Assert.Equal(s, b.Sample(h));
            maxJump = Math.Max(maxJump, Math.Abs(s.CloudCover - prev.CloudCover) + Math.Abs(s.Rain - prev.Rain));
            prev = s;
        }
        log.WriteLine($"largest change in 2 game minutes: {maxJump:0.000}");
        Assert.True(maxJump < 0.08);
    }

    [Fact]
    public void AllWeatherHappensOverAMonth()
    {
        var w = new Weather(1890);
        var seen = Enumerable.Range(0, 24 * 30).Select(h => w.KindAt(h)).Distinct().ToList();
        log.WriteLine("seen: " + string.Join(", ", seen));
        Assert.Equal(5, seen.Count);
    }

    [Fact]
    public void RainSoaksTheGroundAndTheSunDriesIt()
    {
        var w = new Weather { Forced = WeatherKind.Storm };
        Assert.True(w.Sample(14).Wetness > 0.9);
        w.Forced = WeatherKind.Clear;
        Assert.True(w.Sample(14).Wetness < 0.05);
    }
}
