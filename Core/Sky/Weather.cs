using System;

namespace JustBad.Core.Sky;

public enum WeatherKind { Clear = 0, Fair = 1, Overcast = 2, Rain = 3, Storm = 4 }

/// <summary>Everything the world needs to know about the weather at one moment. All values smooth in time.</summary>
public readonly record struct WeatherSample(
    WeatherKind Kind,
    double CloudCover,      // 0 clear .. 1 solid deck
    double CloudDarkness,   // 0 white fluffy .. 1 slate grey
    double Rain,            // 0 .. 1
    double WindSpeed,       // m/s
    double WindDirection,   // radians, direction the wind blows TOWARDS (x east, z south)
    double SeaState,        // 0 .. 1, feeds the ocean
    double Haze,            // 0 .. 1, fog/murk
    double Wetness,         // 0 dry .. 1 soaked ground (lags the rain, dries in sun)
    double Lightning);      // 0 .. 1 chance-per-second scale for flashes

/// <summary>
/// Vardessa's weather as a pure function of game time and seed (M1.6): a chain of 2–6 hour spells drawn from
/// tropical odds, blended smoothly over the last 90 minutes of each spell. Stateless, so a save only needs the clock,
/// and every system asking about the same moment gets the same answer. Wetness integrates the last 8 hours.
/// </summary>
public sealed class Weather
{
    private readonly uint _seed;
    private readonly double[] _spellStart;   // hours, spell i covers [start[i], start[i+1])
    private readonly WeatherKind[] _spellKind;
    private const double BlendHours = 1.5;

    /// <summary>Lab/debug override: when set, this kind wins (the game layer smooths the change).</summary>
    public WeatherKind? Forced { get; set; }

    public Weather(uint seed = 1890, double horizonHours = 24 * 400)
    {
        _seed = seed;
        var starts = new System.Collections.Generic.List<double>();
        var kinds = new System.Collections.Generic.List<WeatherKind>();
        double t = -24;
        int i = 0;
        var prev = WeatherKind.Fair;
        while (t < horizonHours)
        {
            starts.Add(t);
            var k = Pick(prev, Hash01(i, 1));
            kinds.Add(k);
            prev = k;
            t += 2 + 4 * Hash01(i, 2);
            i++;
        }
        starts.Add(t);
        _spellStart = starts.ToArray();
        _spellKind = kinds.ToArray();
    }

    public WeatherKind KindAt(double hours) => Forced ?? _spellKind[SpellIndex(hours)];

    public WeatherSample Sample(double hours)
    {
        var p = Blend(hours);
        double wet = 0;
        // ground wetness: rain soaks quickly, sun and wind dry slowly (integrated over the last 8 h, 5-min steps)
        for (double t = hours - 8; t <= hours; t += 1.0 / 12)
        {
            var q = Blend(t);
            double sun = SkyClock.Daylight(t) * (1 - q.CloudCover * 0.7);
            wet += q.Rain * 0.9 / 12;                                   // ~1 hour of rain to soak
            wet -= (0.08 + 0.25 * sun + 0.01 * q.WindSpeed) / 12;       // hours to dry
            wet = Math.Clamp(wet, 0, 1);
        }
        return p with { Wetness = wet };
    }

    private WeatherSample Blend(double hours)
    {
        if (Forced is { } f) return Params(f, hours);
        int i = SpellIndex(hours);
        var a = Params(_spellKind[i], hours);
        double end = _spellStart[i + 1];
        double t = Math.Clamp((hours - (end - BlendHours)) / BlendHours, 0, 1);
        if (t <= 0 || i + 1 >= _spellKind.Length) return a;
        var b = Params(_spellKind[i + 1], hours);
        t = t * t * (3 - 2 * t);
        return new WeatherSample(t < 0.5 ? a.Kind : b.Kind,
            Lerp(a.CloudCover, b.CloudCover, t), Lerp(a.CloudDarkness, b.CloudDarkness, t), Lerp(a.Rain, b.Rain, t),
            Lerp(a.WindSpeed, b.WindSpeed, t), LerpAngle(a.WindDirection, b.WindDirection, t),
            Lerp(a.SeaState, b.SeaState, t), Lerp(a.Haze, b.Haze, t), 0, Lerp(a.Lightning, b.Lightning, t));
    }

    private WeatherSample Params(WeatherKind k, double hours)
    {
        // the trade wind blows from the east-north-east and wanders slowly over the day
        double wind = Math.PI + 0.35 + 0.4 * Math.Sin(hours * 2 * Math.PI / 31.0 + _seed % 7);
        return k switch
        {
            WeatherKind.Clear => new(k, 0.12, 0.00, 0.0, 4, wind, 0.38, 0.10, 0, 0),
            WeatherKind.Fair => new(k, 0.40, 0.10, 0.0, 6, wind, 0.50, 0.15, 0, 0),
            WeatherKind.Overcast => new(k, 0.85, 0.45, 0.0, 8, wind, 0.60, 0.35, 0, 0),
            WeatherKind.Rain => new(k, 0.95, 0.65, 0.55, 10, wind, 0.70, 0.55, 0, 0),
            _ => new(k, 1.00, 0.90, 1.0, 17, wind, 1.00, 0.70, 0, 1),
        };
    }

    private static WeatherKind Pick(WeatherKind prev, double r)
    {
        // tropical odds, with some memory: storms come out of rain, rain out of cloud
        double[] odds = prev switch
        {
            WeatherKind.Clear => new[] { .45, .40, .10, .05, .00 },
            WeatherKind.Fair => new[] { .30, .35, .20, .12, .03 },
            WeatherKind.Overcast => new[] { .10, .30, .25, .27, .08 },
            WeatherKind.Rain => new[] { .05, .30, .30, .20, .15 },
            _ => new[] { .05, .20, .30, .40, .05 },
        };
        for (int i = 0; i < odds.Length; i++) { if (r < odds[i]) return (WeatherKind)i; r -= odds[i]; }
        return WeatherKind.Fair;
    }

    private int SpellIndex(double hours)
    {
        int lo = 0, hi = _spellKind.Length - 1;
        if (hours < _spellStart[0]) return 0;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_spellStart[mid] <= hours) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    private double Hash01(int i, int salt)
    {
        unchecked
        {
            uint h = _seed * 0x9E3779B1u ^ (uint)i * 0x85EBCA77u ^ (uint)salt * 0xC2B2AE3Du;
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
            return h / 4294967296.0;
        }
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
    private static double LerpAngle(double a, double b, double t)
    {
        double d = Math.IEEERemainder(b - a, 2 * Math.PI);
        return a + d * t;
    }
}
