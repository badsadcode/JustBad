using System;
using System.Numerics;

namespace JustBad.Core.Sky;

/// <summary>
/// Where the sun and moon are for a moment of game time (M1.6). Vardessa sits at 14° N in the tropics: days and
/// nights are about 12 hours all year, the sun climbs nearly overhead at noon, twilight is short.
/// Game time is hours since midnight of day 0. Directions point TOWARDS the body, in world axes
/// (x east, y up, z south), unit length.
/// </summary>
public static class SkyClock
{
    public const double LatitudeDeg = 14.0;
    public const int StartDayOfYear = 120;            // early May: dry-season end, dramatic skies
    public const double LunarMonthDays = 29.53;

    public static double HourOfDay(double gameHours) => ((gameHours % 24) + 24) % 24;
    public static int DayOfYear(double gameHours) => (StartDayOfYear + (int)Math.Floor(gameHours / 24)) % 365;

    public static Vector3 SunDirection(double gameHours) =>
        Direction(HourAngleDeg(HourOfDay(gameHours)), SolarDeclinationDeg(DayOfYear(gameHours)));

    /// <summary>Moon: same sky path as the sun, lagging by the lunar phase (new moon rides with the sun,
    /// full moon is opposite it). Phase 0 = new, 0.5 = full.</summary>
    public static Vector3 MoonDirection(double gameHours)
    {
        double lag = MoonPhase(gameHours) * 24;
        return Direction(HourAngleDeg(HourOfDay(gameHours - lag)), SolarDeclinationDeg(DayOfYear(gameHours)) * -0.6);
    }

    public static double MoonPhase(double gameHours) =>
        (((gameHours / 24 + 9.0) / LunarMonthDays) % 1 + 1) % 1;   // starts 9 days in: a waxing gibbous on day 0

    /// <summary>Sun elevation in degrees (negative below the horizon).</summary>
    public static double SunElevationDeg(double gameHours) => Math.Asin(Math.Clamp(SunDirection(gameHours).Y, -1, 1)) * 180 / Math.PI;

    /// <summary>0 at night, 1 in full day, smooth through ~6° below to ~6° above the horizon.</summary>
    public static double Daylight(double gameHours)
    {
        double e = SunElevationDeg(gameHours);
        double t = Math.Clamp((e + 6) / 12, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static double HourAngleDeg(double hourOfDay) => (hourOfDay - 12) * 15;

    private static double SolarDeclinationDeg(int dayOfYear) => -23.44 * Math.Cos(2 * Math.PI * (dayOfYear + 10) / 365.0);

    private static Vector3 Direction(double hourAngleDeg, double declinationDeg)
    {
        double phi = LatitudeDeg * Math.PI / 180, d = declinationDeg * Math.PI / 180, h = hourAngleDeg * Math.PI / 180;
        double east = -Math.Cos(d) * Math.Sin(h);
        double north = Math.Cos(phi) * Math.Sin(d) - Math.Sin(phi) * Math.Cos(d) * Math.Cos(h);
        double up = Math.Sin(phi) * Math.Sin(d) + Math.Cos(phi) * Math.Cos(d) * Math.Cos(h);
        return Vector3.Normalize(new Vector3((float)east, (float)up, (float)-north));
    }
}
