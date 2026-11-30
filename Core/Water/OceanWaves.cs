using System;

namespace JustBad.Core.Water;

/// <summary>Weather input for the sea. SeaState 0 = glassy calm, 0.5 = a lively day, 1 = storm.</summary>
public readonly record struct SeaConditions(double WindDirection, double SeaState)
{
    /// <summary>Significant wave height in metres (the "how big are the waves" number sailors use). Stylised (D27):
    /// bigger than real tropical seas, like the reference seas (fair ≈ 2 m, storm ≈ 5.5 m).</summary>
    public double SignificantHeight => 0.3 + 5.2 * Math.Pow(Math.Clamp(SeaState, 0, 1), 1.5);
    /// <summary>Wavelength carrying the most energy, metres. Short, steep, fetch-limited seas between islands
    /// (D26): open-ocean swells are longer and would read as a flat, gently heaving plane at this scale.</summary>
    public double PeakWavelength => 10 + 45 * Math.Clamp(SeaState, 0, 1);
}

/// <summary>
/// The sea surface, on the CPU (M1.5): a sum of Gerstner waves drawn from a wind-sea spectrum, deterministic for a
/// seed and conditions. The ocean shader evaluates EXACTLY this sum with these numbers (handed over each frame by
/// the game), so a floating crate sits on the wave you see. Positions are world metres (x east, z south).
///
/// Precision: phases are computed here in double and handed to the GPU already reduced mod 2π, together with the
/// origin offset, so waves neither jitter far from the origin nor after hours of play.
/// </summary>
public sealed class OceanWaves
{
    public const int Count = 32;
    public const double Gravity = 9.81;

    public SeaConditions Conditions { get; }

    /// <summary>Weather control without rebuilding the wave set (a rebuild would make the sea pop): every
    /// amplitude is multiplied by this. Keep ≤ 1.2 — steepness was budgeted for scale 1.</summary>
    public double AmplitudeScale { get; set; } = 1;
    public readonly double[] K = new double[Count];          // wavenumber 2π/L
    public readonly double[] Amplitude = new double[Count];
    public readonly double[] DirX = new double[Count];
    public readonly double[] DirZ = new double[Count];
    public readonly double[] Omega = new double[Count];      // angular frequency (deep water: √(gk))
    public readonly double[] Phase0 = new double[Count];
    public readonly double[] Steepness = new double[Count];  // Gerstner Q (0 = sine, 1 = sharpest without loops)

    /// <param name="chop">Share of the energy in local wind chop (a second spectral peak at a quarter of the swell's
    /// wavelength): small waves with their own crests riding on the big ones (D26).</param>
    public OceanWaves(SeaConditions c, uint seed = 1890, double choppiness = 0.75, double chop = 0.3)
    {
        Conditions = c;
        double lp = c.PeakWavelength, wp = Math.Sqrt(Gravity * 2 * Math.PI / lp), wc = Math.Sqrt(Gravity * 2 * Math.PI / (lp / 4));
        double lMin = 1.2, lMax = lp * 3.2;
        var swell = new double[Count];
        var wind = new double[Count];
        double sumSwell = 0, sumWind = 0;
        for (int i = 0; i < Count; i++)
        {
            double t = (double)i / (Count - 1);
            double l = lMin * Math.Pow(lMax / lMin, t);
            K[i] = 2 * Math.PI / l;
            Omega[i] = Math.Sqrt(Gravity * K[i]);
            swell[i] = Jonswap(Omega[i], wp); sumSwell += swell[i];
            wind[i] = Jonswap(Omega[i], wc); sumWind += wind[i];

            // directions: around the wind, spread wider for short waves, golden-angle ordering avoids patterns
            double spread = 0.35 + 0.55 * (1 - t);
            double jitter = ((i * 0.618033988749895) % 1.0 - 0.5) * 2 * spread;
            double a = c.WindDirection + jitter;
            DirX[i] = Math.Cos(a);
            DirZ[i] = Math.Sin(a);
            Phase0[i] = Hash01(seed, i) * 2 * Math.PI;
        }

        // mix the two peaks, then scale so the significant height comes out as asked: Hs = 4·√(Σ a²/2)
        var s = new double[Count];
        double variance = 0;
        for (int i = 0; i < Count; i++) { s[i] = (1 - chop) * swell[i] / sumSwell + chop * wind[i] / sumWind; variance += s[i]; }
        double scale = c.SignificantHeight / 4.0 / Math.Sqrt(variance / 2);
        for (int i = 0; i < Count; i++) Amplitude[i] = Math.Sqrt(s[i]) * scale;

        // steepness: the total "fold budget" Σ Q·k·a stays under `choppiness`, so crests get sharp but never loop.
        // Each wave's share grows with √(k·a), not k·a: small steep waves get relatively more, so they pinch into
        // crests of their own instead of riding the big ones as smooth bumps.
        double roots = 0;
        for (int i = 0; i < Count; i++) roots += Math.Sqrt(K[i] * Amplitude[i]);
        for (int i = 0; i < Count; i++)
        {
            double ka = K[i] * Amplitude[i];
            Steepness[i] = ka > 1e-12 ? Math.Min(choppiness / roots / Math.Sqrt(ka), 1.0) : 0;
        }
    }

    /// <summary>JONSWAP-shaped energy per component (log-spaced, so weighted by ω for the bin width).</summary>
    private static double Jonswap(double w, double wp)
    {
        double sigma = w <= wp ? 0.07 : 0.09;
        double r = Math.Exp(-(w - wp) * (w - wp) / (2 * sigma * sigma * wp * wp));
        return Math.Pow(w, -5) * Math.Exp(-1.25 * Math.Pow(wp / w, 4)) * Math.Pow(3.3, r) * w;
    }

    /// <summary>How much of each wave survives in water this deep (long waves feel the bottom first).</summary>
    public static double ShallowFactor(double k, double depth) => depth >= 200 ? 1 : Math.Sqrt(Math.Tanh(k * Math.Max(depth, 0.05)));

    /// <summary>Gerstner displacement of the undisturbed surface point (x, z) at time t.</summary>
    public (double X, double Y, double Z) Displacement(double x, double z, double t, double depth = 1000)
    {
        double dx = 0, dy = 0, dz = 0;
        for (int i = 0; i < Count; i++)
        {
            double a = Amplitude[i] * AmplitudeScale * ShallowFactor(K[i], depth);
            double ph = K[i] * (DirX[i] * x + DirZ[i] * z) - Omega[i] * t + Phase0[i];
            double c = Math.Cos(ph), sn = Math.Sin(ph);
            double qa = Steepness[i] * a;
            dx += qa * DirX[i] * c;
            dz += qa * DirZ[i] * c;
            dy += a * sn;
        }
        return (dx, dy, dz);
    }

    /// <summary>Sea surface height above sea level at the world point (x, z): inverts the horizontal Gerstner
    /// motion by fixed-point iteration (the surface point that ends up above (x, z)).</summary>
    public double HeightAt(double x, double z, double t, double depth = 1000)
    {
        double px = x, pz = z;
        for (int it = 0; it < 4; it++)
        {
            var d = Displacement(px, pz, t, depth);
            px = x - d.X;
            pz = z - d.Z;
        }
        return Displacement(px, pz, t, depth).Y;
    }

    /// <summary>Per-wave phase handed to the GPU: everything that depends on time and on the origin, reduced
    /// mod 2π in double. The shader then only adds k·(dir·local).</summary>
    public void GpuPhases(double t, double originX, double originZ, Span<float> phases)
    {
        for (int i = 0; i < Count; i++)
        {
            double ph = K[i] * (DirX[i] * originX + DirZ[i] * originZ) - Omega[i] * t + Phase0[i];
            ph %= 2 * Math.PI;
            if (ph < 0) ph += 2 * Math.PI;
            phases[i] = (float)ph;
        }
    }

    private static double Hash01(uint seed, int i)
    {
        unchecked
        {
            uint h = seed * 0x9E3779B1u ^ (uint)i * 0x85EBCA77u;
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
            return h / 4294967296.0;
        }
    }
}
