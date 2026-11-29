using System;

namespace JustBad.Core.Terrain;

/// <summary>
/// Deterministic 2D gradient noise. Integer hashing and polynomials only — no Math.Sin/Cos/Pow — so the same seed
/// gives the same world on every machine (Thornwake learned that the hard way, see its D-records on Linux drift).
/// Output of <see cref="Gradient"/> is roughly in [-1, 1].
/// </summary>
public static class Noise
{
    // 16 unit-ish gradient directions (no trig needed)
    private static readonly double[] GX = { 1, 0.9239, 0.7071, 0.3827, 0, -0.3827, -0.7071, -0.9239, -1, -0.9239, -0.7071, -0.3827, 0, 0.3827, 0.7071, 0.9239 };
    private static readonly double[] GY = { 0, 0.3827, 0.7071, 0.9239, 1, 0.9239, 0.7071, 0.3827, 0, -0.3827, -0.7071, -0.9239, -1, -0.9239, -0.7071, -0.3827 };

    public static uint Hash(int x, int y, uint seed)
    {
        unchecked
        {
            uint h = seed ^ 0x9E3779B9u;
            h ^= (uint)x * 0x85EBCA6Bu; h = (h << 13) | (h >> 19); h *= 0xC2B2AE35u;
            h ^= (uint)y * 0x27D4EB2Fu; h = (h << 15) | (h >> 17); h *= 0x165667B1u;
            h ^= h >> 16; h *= 0x85EBCA6Bu; h ^= h >> 13;
            return h;
        }
    }

    private static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);

    public static double Gradient(double x, double y, uint seed)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double fx = x - x0, fy = y - y0;
        double Dot(int ix, int iy, double dx, double dy)
        {
            uint h = Hash(ix, iy, seed) & 15;
            return GX[h] * dx + GY[h] * dy;
        }
        double n00 = Dot(x0, y0, fx, fy), n10 = Dot(x0 + 1, y0, fx - 1, fy);
        double n01 = Dot(x0, y0 + 1, fx, fy - 1), n11 = Dot(x0 + 1, y0 + 1, fx - 1, fy - 1);
        double u = Fade(fx), v = Fade(fy);
        double a = n00 + (n10 - n00) * u, b = n01 + (n11 - n01) * u;
        return (a + (b - a) * v) * 1.41;
    }

    /// <summary>Fractal sum, normalised to about [-1, 1]. <paramref name="wavelength"/> in metres.</summary>
    public static double Fbm(double x, double z, double wavelength, int octaves, uint seed, double gain = 0.5)
    {
        double sum = 0, amp = 1, norm = 0, f = 1 / wavelength;
        for (int i = 0; i < octaves; i++)
        {
            // rotate each octave a little (fixed matrix) so grid artefacts don't line up
            double rx = x * 0.8 - z * 0.6, rz = x * 0.6 + z * 0.8;
            sum += amp * Gradient(rx * f, rz * f, seed + (uint)i * 1013);
            norm += amp; amp *= gain; f *= 2.03;
            x = rx; z = rz;
        }
        return sum / norm;
    }

    /// <summary>Ridged fractal in [0, 1]: sharp crests, rounded valleys — mountain ranges and gullies.</summary>
    public static double Ridged(double x, double z, double wavelength, int octaves, uint seed)
    {
        double sum = 0, amp = 1, norm = 0, f = 1 / wavelength, weight = 1;
        for (int i = 0; i < octaves; i++)
        {
            double rx = x * 0.8 - z * 0.6, rz = x * 0.6 + z * 0.8;
            double n = 1 - Math.Abs(Gradient(rx * f, rz * f, seed + (uint)i * 7919));
            n *= n;
            n *= weight;
            weight = Math.Clamp(n * 1.6, 0, 1);
            sum += n * amp; norm += amp; amp *= 0.5; f *= 2.07;
            x = rx; z = rz;
        }
        return sum / norm;
    }

    public static double SmoothStep(double e0, double e1, double x)
    {
        double t = Math.Clamp((x - e0) / (e1 - e0), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
