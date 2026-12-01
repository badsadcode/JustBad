using System;
using System.Numerics;

namespace JustBad.Core.Sky;

/// <summary>
/// The light of a moment (D31), after Dead Recon's TimeOfDay ("Valheim's lesson: simple models, beautiful light"):
/// <list type="bullet">
/// <item>the moon is a second sun, not decoration: placed opposite the sun and rising as it sets (8° up at sunset, lighting from 5° before), cold
/// silver-blue, a little over a quarter of the sun's strength, casting shadows — so at dusk there is warm afterglow on one side and
/// silver moonlight on the other. Its phase still shows, subtly: a new moon gives 60% of a full moon's light;</item>
/// <item>nights are blue and readable, not black (the sky, ambient and exposure);</item>
/// <item>sun colour, strength, ambient and exposure come from hand-picked moments keyed by the sun's elevation, with
/// mornings and evenings keyed apart (pinker dawns, more orange sunsets);</item>
/// <item>a grade per moment: cool shadows and warm highlights always, warmer at golden hour, bluer and much less
/// saturated at night (night vision), flatter and greyer in rain.</item>
/// </list>
/// Pure: the game layer (Atmosphere.cs) applies it to the lights, the sky and a colour lookup table.
/// </summary>
public static class LightModel
{
    public readonly record struct Grade(
        Vector3 ShadowTint,     // multiplies the dark tones (luma kept roughly)
        Vector3 HighlightTint,  // multiplies the bright tones
        float Saturation, float Contrast, float Lift);

    public readonly record struct Light(
        Vector3 MoonDirection,  // towards the (stylised) moon, world axes as SkyClock
        Vector3 SunColor, float SunEnergy,
        Vector3 MoonColor, float MoonEnergy,
        float Ambient,          // the environment's ambient energy (sky light)
        float Exposure,
        float Night,            // 0 day .. 1 deep night
        Grade Grade);

    public static readonly Vector3 MoonColor = new(0.62f, 0.72f, 1.0f);

    private readonly record struct Key(float Elev, Vector3 Sun, float Energy, float Ambient, float Exposure);

    // Evening, from noon down into the night (elevation in degrees, descending). Noon matches the light before D31.
    private static readonly Key[] Evening =
    {
        new(60,  new(1.00f, 0.96f, 0.91f), 1.50f, 1.00f, 1.00f),
        new(25,  new(1.00f, 0.90f, 0.76f), 1.45f, 0.98f, 1.00f),
        new(10,  new(1.00f, 0.74f, 0.47f), 1.30f, 0.90f, 1.02f),
        new(2,   new(1.00f, 0.52f, 0.28f), 0.70f, 0.72f, 1.06f),
        new(-3,  new(0.80f, 0.42f, 0.40f), 0.00f, 0.48f, 1.10f),
        new(-10, new(0.60f, 0.48f, 0.58f), 0.00f, 0.32f, 1.16f),
        new(-90, new(0.60f, 0.48f, 0.58f), 0.00f, 0.28f, 1.20f),
    };
    // Morning, from the night up to noon (keyed the same way, descending): a pinker, softer dawn.
    private static readonly Key[] Morning =
    {
        new(60,  new(1.00f, 0.96f, 0.91f), 1.50f, 1.00f, 1.00f),
        new(25,  new(1.00f, 0.92f, 0.80f), 1.45f, 0.98f, 1.00f),
        new(10,  new(1.00f, 0.80f, 0.58f), 1.30f, 0.92f, 1.02f),
        new(2,   new(1.00f, 0.62f, 0.42f), 0.65f, 0.75f, 1.06f),
        new(-3,  new(0.75f, 0.50f, 0.62f), 0.00f, 0.48f, 1.10f),
        new(-10, new(0.60f, 0.48f, 0.58f), 0.00f, 0.32f, 1.16f),
        new(-90, new(0.60f, 0.48f, 0.58f), 0.00f, 0.28f, 1.20f),
    };

    /// <param name="overcast">0 clear .. 1 a dark full deck (cover × darkness, as Atmosphere computes it).</param>
    /// <param name="rain">0 .. 1.</param>
    public static Light At(double gameHours, double overcast, double rain)
    {
        var sun = SkyClock.SunDirection(gameHours);
        float elev = (float)SkyClock.SunElevationDeg(gameHours);
        bool evening = SkyClock.HourOfDay(gameHours) >= 12;
        var k = Sample(evening ? Evening : Morning, elev);
        float oc = (float)Math.Clamp(overcast, 0, 1), wet = (float)Math.Clamp(rain * 1.3, 0, 1);

        // the moon: opposite the sun's azimuth, 8° up when the sun sets, highest at midnight
        var flat = new Vector2(sun.X, sun.Z);
        flat = flat.LengthSquared() < 1e-8f ? new Vector2(1, 0) : Vector2.Normalize(flat);
        float alt = Math.Clamp(8 - elev, -80, 82) * MathF.PI / 180;
        var moon = Vector3.Normalize(new Vector3(-flat.X * MathF.Cos(alt), MathF.Sin(alt), -flat.Y * MathF.Cos(alt)));
        double phase = SkyClock.MoonPhase(gameHours);
        float full = (float)(0.5 - 0.5 * Math.Cos(phase * 2 * Math.PI));          // 0 new .. 1 full
        float moonUp = SmoothStep(-5, 5, -elev);                                 // rises as the sun goes down: both light at dusk
        float moonEnergy = 0.4f * (0.6f + 0.4f * full) * moonUp * (1 - 0.7f * oc);

        float night = SmoothStep(2, -12, elev);
        float golden = SmoothStep(25, 6, elev) * SmoothStep(-4, 1, elev);
        float sunEnergy = k.Energy * (1 - 0.8f * oc);

        // the grade (Dead Recon's numbers): cool shadows / warm light by day, warmer at golden hour, blue at night, flat in rain
        var shadow = Vector3.Lerp(new(0.94f, 1.00f, 1.07f), new(0.84f, 0.95f, 1.22f), night);
        var high = Vector3.Lerp(new(1.04f, 1.00f, 0.93f), new(1.10f, 0.99f, 0.82f), golden * (1 - night));
        high = Vector3.Lerp(high, new(0.93f, 1.00f, 1.10f), night);
        var grade = new Grade(
            Vector3.Lerp(shadow, new(0.98f, 1.00f, 1.02f), wet),
            Vector3.Lerp(high, Vector3.One, wet),
            Lerp(1.12f, 0.55f, night) * Lerp(1, 0.86f, wet) * Lerp(1, 0.92f, oc),
            Lerp(1.07f, 1.02f, wet),
            0.012f * (1 - night * 0.7f));

        return new Light(moon, k.Sun, sunEnergy, MoonColor, moonEnergy,
            k.Ambient * (1 + 0.7f * oc) * (1 - 0.12f * wet), k.Exposure * (1 + 0.1f * wet), night, grade);
    }

    private static Key Sample(Key[] keys, float elev)
    {
        if (elev >= keys[0].Elev) return keys[0];
        for (int i = 0; i < keys.Length - 1; i++)
        {
            var a = keys[i]; var b = keys[i + 1];
            if (elev < b.Elev) continue;
            float t = SmoothStep(0, 1, (a.Elev - elev) / (a.Elev - b.Elev));
            return new Key(elev, Vector3.Lerp(a.Sun, b.Sun, t), Lerp(a.Energy, b.Energy, t),
                Lerp(a.Ambient, b.Ambient, t), Lerp(a.Exposure, b.Exposure, t));
        }
        return keys[^1];
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
    private static float SmoothStep(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
