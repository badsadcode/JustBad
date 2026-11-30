using System;
using System.Collections.Generic;

namespace JustBad.Core.Water;

/// <summary>
/// The FFT sea's initial spectrum (D27), ported from Thornwake_Rewrite's "experimental 3" (OceanFft.cs): three square
/// cascades of <see cref="N"/>² wave numbers (tiles of 480, 59 and 7.9 m) of a JONSWAP wind sea plus a long swell.
/// Built on the CPU, deterministic for a seed (the random amplitudes only depend on the seed and the texel, so a new
/// sea state or wind only grows, shrinks or turns the same waves). The GPU (Game/Water/OceanFft.cs) animates and
/// inverse-transforms it every frame; <see cref="Height"/> evaluates cascade 0's long waves here so floating things
/// sit on the sea you see.
/// </summary>
public static class OceanSpectrum
{
    public const int N = 256;
    /// <summary>The sea repeats every Period seconds exactly (frequencies rounded to multiples of 2π/Period).</summary>
    public const double Period = 600;
    public static readonly double[] Sizes = { 480, 59, 7.9 };
    /// <summary>Each cascade carries the wavelengths between the previous one's shortest and its own (no wave twice).</summary>
    public static readonly double[] BandShortest = { 12, 1.6, 0.25 };
    /// <summary>Cascade 0's modes within this many texels of the centre (wavelengths ≥ 480/24 = 20 m) go to the CPU.</summary>
    public const int CpuRadius = 24;
    private const double G = 9.81;

    /// <summary>One wave of the CPU copy: h = h0·e^{i(k·x − ωt)} + conj(h0(−k))·e^{i(k·x + ωt)}.</summary>
    public readonly record struct Mode(double Kx, double Kz, double Omega, double Re, double Im, double ReM, double ImM);

    /// <summary>A built sea: per texel (h0(k), conj(h0(−k))) for the GPU, 3 layers of N², and the CPU modes.</summary>
    public sealed record Sea(double SeaState, double WindAngle, double Choppiness, double WindHs, double SwellHs, float[] H0, Mode[] Modes);

    /// <summary>Wind-sea and swell heights for a sea state: together they make <see cref="SeaConditions.SignificantHeight"/>.</summary>
    public static (double Wind, double Swell) Heights(double seaState)
    {
        double hs = new SeaConditions(0, seaState).SignificantHeight;
        double swell = Math.Min(0.15 + 0.6 * Math.Clamp(seaState, 0, 1), hs * 0.6);   // a low swell from far away
        return (Math.Sqrt(hs * hs - swell * swell), swell);
    }

    /// <summary>Choppiness (horizontal displacement scale): high enough that crests pinch and, in a blow, fold (the
    /// foam field marks the folds). Stylised: steeper than nature, like the reference seas.</summary>
    public static double ChoppinessFor(double seaState) => 0.9 + 0.6 * Math.Clamp(seaState, 0, 1);

    /// <summary>Peak wavelength of the FFT wind sea: shorter than <see cref="SeaConditions.PeakWavelength"/> — a
    /// random-phase sea of the same height reads much gentler than a few coherent Gerstner waves.</summary>
    public static double PeakWavelength(double seaState) => 8 + 32 * Math.Clamp(seaState, 0, 1);

    /// <param name="windAngle">Heading the wind (and the wind sea) runs towards, radians (x east, z south).</param>
    public static Sea Build(double seaState, double windAngle, uint seed = 1890)
    {
        double s = Math.Clamp(seaState, 0, 1);
        var (windHs, swellHs) = Heights(s);
        double peak = PeakWavelength(s);
        // directional spread cos^2s(Δθ/2): confused in a storm, orderly in a breeze; the swell narrow, ~40° off the wind
        double spreadWind = 10 - 6 * s, spreadSwell = 30, swellAngle = windAngle + 0.7, swellPeak = 120;
        int texels = 3 * N * N;
        var wind = new double[texels];
        var swell = new double[texels];
        double sumWind = 0, sumSwell = 0;
        for (int c = 0; c < 3; c++)
        {
            double dk = 2 * Math.PI / Sizes[c];
            double kMin = c == 0 ? 0 : 2 * Math.PI / BandShortest[c - 1], kMax = 2 * Math.PI / BandShortest[c];
            for (int y = 1; y < N; y++)
            for (int x = 1; x < N; x++)
            {
                double kx = (x - N / 2) * dk, kz = (y - N / 2) * dk, k = Math.Sqrt(kx * kx + kz * kz);
                if (k <= kMin || k > kMax || k < 1e-9) continue;
                double theta = Math.Atan2(kz, kx);
                int i = (c * N + y) * N + x;
                wind[i] = Energy(k, theta, peak, windAngle, spreadWind) * dk * dk;
                swell[i] = Energy(k, theta, swellPeak, swellAngle, spreadSwell) * dk * dk;
                sumWind += wind[i]; sumSwell += swell[i];
            }
        }
        // height variance Σ 2|h0|² (h0 and its mirror) = (Hs/4)² for each part
        double scaleWind = sumWind > 0 ? windHs * windHs / 16 / (2 * sumWind) : 0;
        double scaleSwell = sumSwell > 0 ? swellHs * swellHs / 16 / (2 * sumSwell) : 0;
        var amp = new double[texels * 2];
        for (int i = 0; i < texels; i++)
        {
            double e = wind[i] * scaleWind + swell[i] * scaleSwell;
            if (e <= 0) continue;
            int c = i / (N * N), y = i / N % N, x = i % N;
            var (g1, g2) = Gauss(seed, c, x, y);
            double a = Math.Sqrt(e / 2);
            amp[2 * i] = g1 * a; amp[2 * i + 1] = g2 * a;
        }
        var h0 = new float[texels * 4];
        var modes = new List<Mode>();
        for (int c = 0; c < 3; c++)
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            int i = (c * N + y) * N + x;
            int mx = (N - x) % N, my = (N - y) % N, m = (c * N + my) * N + mx;   // −k
            double re = amp[2 * i], im = amp[2 * i + 1], reM = amp[2 * m], imM = -amp[2 * m + 1];   // conj(h0(−k))
            h0[4 * i] = (float)re; h0[4 * i + 1] = (float)im; h0[4 * i + 2] = (float)reM; h0[4 * i + 3] = (float)imM;
            if (c == 0 && Math.Abs(x - N / 2) <= CpuRadius && Math.Abs(y - N / 2) <= CpuRadius && re * re + im * im + reM * reM + imM * imM > 1e-10)
            {
                double dk = 2 * Math.PI / Sizes[0], kx = (x - N / 2) * dk, kz = (y - N / 2) * dk;
                modes.Add(new Mode(kx, kz, Omega(Math.Sqrt(kx * kx + kz * kz)), re, im, reM, imM));
            }
        }
        return new Sea(s, windAngle, ChoppinessFor(s), windHs, swellHs, h0, Strongest(modes));
    }

    /// <summary>
    /// The CPU copy is evaluated per floater point per physics tick: keep only the strongest modes that carry
    /// <see cref="CpuEnergyShare"/> of cascade 0's long-wave energy (at most <see cref="CpuMaxModes"/>).
    /// </summary>
    public const double CpuEnergyShare = 0.95;
    public const int CpuMaxModes = 512;

    private static Mode[] Strongest(List<Mode> modes)
    {
        static double E(Mode m) => m.Re * m.Re + m.Im * m.Im + m.ReM * m.ReM + m.ImM * m.ImM;
        modes.Sort((a, b) => E(b).CompareTo(E(a)));
        double total = 0, sum = 0;
        foreach (var m in modes) total += E(m);
        int n = 0;
        while (n < modes.Count && n < CpuMaxModes && sum < total * CpuEnergyShare) sum += E(modes[n++]);
        return modes.GetRange(0, n).ToArray();
    }

    /// <summary>Deep-water frequency rounded down to a whole multiple of 2π/Period (exactly as the GPU does).</summary>
    public static double Omega(double k)
    {
        double b = 2 * Math.PI / Period;
        return Math.Floor(Math.Sqrt(G * k) / b) * b;
    }

    /// <summary>Time on the sea's loop.</summary>
    public static double Loop(double t) => t - Math.Floor(t / Period) * Period;

    /// <summary>
    /// Sea surface height (m) of cascade 0's long waves at a world point, choppy displacement undone (a few
    /// fixed-point steps: which water ends up above this point). Before the shader's shallow-water weight.
    /// </summary>
    public static double Height(Sea sea, double worldX, double worldZ, double time)
    {
        double t = Loop(time), chop = sea.Choppiness, x = worldX, z = worldZ, y = 0;
        for (int iter = 0; iter < 4; iter++)
        {
            var (dx, dy, dz) = Displacement(sea, x, z, t);
            y = dy;
            x = worldX - chop * dx; z = worldZ - chop * dz;
        }
        return y;
    }

    /// <summary>Displacement of the rest point (x, z) by cascade 0's long waves: (Dx, Dy, Dz), Dx/Dz before choppiness.</summary>
    public static (double X, double Y, double Z) Displacement(Sea sea, double x, double z, double loopedTime)
    {
        double dx = 0, dz = 0, y = 0;
        foreach (var m in sea.Modes)
        {
            // phases kept small: k·x mod 2π in double (world coordinates are up to 64 km)
            double a = m.Kx * x + m.Kz * z, p1 = a - m.Omega * loopedTime, p2 = a + m.Omega * loopedTime;
            double c1 = Math.Cos(p1), s1 = Math.Sin(p1), c2 = Math.Cos(p2), s2 = Math.Sin(p2);
            double re = m.Re * c1 - m.Im * s1 + m.ReM * c2 - m.ImM * s2;
            double im = m.Re * s1 + m.Im * c1 + m.ReM * s2 + m.ImM * c2;
            y += re;
            double kl = Math.Sqrt(m.Kx * m.Kx + m.Kz * m.Kz);   // D = +i k/|k| h → real part −(k/|k|)·Im(h)
            dx -= m.Kx / kl * im; dz -= m.Kz / kl * im;
        }
        return (dx, y, dz);
    }

    /// <summary>The world origin modulo each tile, in double: the shader's texture offsets (world-anchored waves).</summary>
    public static (double X, double Z) TileOffset(int cascade, double originX, double originZ)
    {
        double l = Sizes[cascade];
        return (originX - Math.Floor(originX / l) * l, originZ - Math.Floor(originZ / l) * l);
    }

    /// <summary>JONSWAP (γ 3.3) in wavenumber space with a cos^2s(Δθ/2) spread (unnormalised).</summary>
    private static double Energy(double k, double theta, double peakWavelength, double heading, double spread)
    {
        double omega = Math.Sqrt(G * k), omegaPeak = Math.Sqrt(G * 2 * Math.PI / peakWavelength);
        double sigma = omega <= omegaPeak ? 0.07 : 0.09;
        double r = (omega - omegaPeak) / (sigma * omegaPeak);
        double jonswap = Math.Pow(omega, -5) * Math.Exp(-1.25 * Math.Pow(omegaPeak / omega, 4)) * Math.Pow(3.3, Math.Exp(-0.5 * r * r));
        double sk = jonswap * G / (2 * omega) / k;   // S(ω)·dω/dk, per k dk dθ
        double d = Math.Pow(Math.Abs(Math.Cos(0.5 * Math.IEEERemainder(theta - heading, 2 * Math.PI))), 2 * spread);
        return sk * d * Math.Exp(-k * k * 1e-4);   // ripples under a few cm dropped
    }

    private static (double, double) Gauss(uint seed, int c, int x, int y)
    {
        double u1 = Math.Max(Hash(seed, c, x, y, 1), 1e-12), u2 = Hash(seed, c, x, y, 2);
        double r = Math.Sqrt(-2 * Math.Log(u1));
        return (r * Math.Cos(2 * Math.PI * u2), r * Math.Sin(2 * Math.PI * u2));
    }

    private static double Hash(uint seed, int c, int x, int y, int salt)
    {
        unchecked
        {
            ulong h = seed * 0x9E3779B97F4A7C15UL ^ (ulong)(c * 73856093 ^ x * 19349663 ^ y * 83492791 ^ salt * (int)2654435761u);
            h ^= h >> 33; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33; h *= 0xc4ceb9fe1a85ec53UL; h ^= h >> 33;
            return (h >> 11) * (1.0 / (1UL << 53));
        }
    }
}
