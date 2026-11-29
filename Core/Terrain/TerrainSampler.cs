using System;
using JustBad.Core.Atlas;

namespace JustBad.Core.Terrain;

/// <summary>What the terrain is at one point.</summary>
public readonly record struct TerrainSample(double Height, Region Region, double CoastDistance, double Shallow);

/// <summary>
/// The shape of Vardessa: height as a pure function of world position (x east, z south, metres) and seed (M1.3).
/// No state, no caches: thread-safe, and any point can be asked for in any order — streaming, physics, AI and
/// the map screen all agree.
///
/// Recipe, in order:
///  1. Coast: signed distance to the traced coastline, warped by noise so coasts aren't 31 m pixel steps.
///  2. Land: a beach, then each region's rules (rise inland, hills, ridged mountains, cliffs), blended by smooth
///     region weights so there are no seams where regions meet.
///  3. Features from features.json carve and lift: Mount Caldera's cone and crater, the Red Basin pit,
///     flat plantations, a level airport.
///  4. Sea: a shelf that deepens away from the coast, lifted to a couple of metres where the atlas says shallow.
/// Generator changes bump <see cref="Revision"/> (fingerprint tests freeze each revision, Thornwake rule).
/// </summary>
public sealed class TerrainSampler
{
    public const int Revision = 1;   // still unreleased: revision 1 is whatever ships first
    public const double SeaLevel = 0;

    private readonly WorldAtlas _atlas;
    private readonly uint _seed;
    private readonly RegionRules[] _rules = RegionRules.Table();
    private readonly (double X, double Z, double Peak)[] _volcanoes;
    private readonly AtlasFeatures.Site? _pit, _fields, _airport;

    public WorldAtlas Atlas => _atlas;

    public TerrainSampler(WorldAtlas atlas, uint seed = 1890)
    {
        _atlas = atlas;
        _seed = seed;
        _volcanoes = atlas.Features.Peaks.FindAll(p => p.Kind == "volcano")
            .ConvertAll(p => (p.X * 1000, p.Y * 1000, p.ElevationM)).ToArray();
        _pit = atlas.Features.Find("basin_pit");
        _fields = atlas.Features.Find("brava_fields");
        _airport = atlas.Features.Find("aurora_airport");
    }

    public double Height(double x, double z) => Sample(x, z).Height;

    public TerrainSample Sample(double x, double z)
    {
        // 1. coast, with ±70 m of wander and a little fine wiggle
        double wx = x + 70 * Noise.Fbm(x, z, 900, 3, _seed + 11) + 12 * Noise.Gradient(x / 90, z / 90, _seed + 12);
        double wz = z + 70 * Noise.Fbm(x + 5000, z - 3000, 900, 3, _seed + 13) + 12 * Noise.Gradient(x / 90 + 50, z / 90, _seed + 14);
        double coast = _atlas.CoastDistance(wx, wz);
        double shallow = _atlas.Shallow(x, z);

        Span<float> w = stackalloc float[WorldAtlas.RegionCount];
        _atlas.RegionWeights(x, z, w);
        Region dominant = _atlas.RegionAt(wx, wz);

        double h = coast >= 0 ? Land(x, z, coast, w) : Sea(x, z, -coast, shallow);
        h = Features(x, z, h, coast);
        return new TerrainSample(h, coast >= 0 ? (dominant == Region.Sea ? Region.ForgottenKeys : dominant) : Region.Sea, coast, shallow);
    }

    // ------------------------------------------------------------------ land

    private double Land(double x, double z, double inland, ReadOnlySpan<float> w)
    {
        // shared beach: 0.4 m at the waterline, ~3 m after the first stretch of sand
        double beach = 0.4 + 2.6 * Noise.SmoothStep(0, 70, inland);

        double relief = 0;
        for (int r = 1; r < WorldAtlas.RegionCount; r++)
        {
            if (w[r] < 0.001f) continue;
            var R = _rules[r];
            double rise = R.Rise * Math.Pow(Noise.SmoothStep(0, R.Reach, inland), R.RiseShape);
            double hillMask = Noise.SmoothStep(20, R.HillFade, inland);
            double hill = R.Hills * (0.5 + 0.5 * Noise.Fbm(x, z, R.HillWavelength, 5, _seed + (uint)r * 101)) * hillMask;
            double ridgeMask = Noise.SmoothStep(R.RidgeStart, R.RidgeStart + R.Reach, inland);
            double ridge = R.Ridges * Noise.Ridged(x, z, R.RidgeWavelength, 6, _seed + (uint)r * 211) * ridgeMask;
            // cliffs: a steep step right behind the shore where the region has them, broken up by noise
            double cliffMask = Noise.SmoothStep(-0.2, 0.4, Noise.Fbm(x, z, 1500, 2, _seed + (uint)r * 307));
            double cliff = R.Cliff * Noise.SmoothStep(8, 8 + R.CliffWidth, inland) * cliffMask;
            relief += w[r] * (rise + hill + ridge + cliff);
        }
        return beach + relief;
    }

    // ------------------------------------------------------------------ sea

    private double Sea(double x, double z, double offshore, double shallow)
    {
        // continental shelf: gentle near shore, then dropping to deep water a few km out
        double depth = 0.4 + 2.2 * Noise.SmoothStep(0, 60, offshore)
                     + offshore * 0.03
                     + Math.Max(0, offshore - 1200) * 0.09;
        depth = Math.Min(depth, 650);
        // reefs, lagoons, sandbanks: the atlas says shallow → 1–3 m, with sandy ripples
        double s = Math.Pow(Math.Clamp(shallow * 1.3, 0, 1), 0.8);
        double lagoon = 1.2 + 2.0 * (0.5 + 0.5 * Noise.Fbm(x, z, 140, 3, _seed + 41));
        depth = depth + (lagoon - depth) * s;
        depth += 4 * Noise.Fbm(x, z, 600, 3, _seed + 43) * Noise.SmoothStep(30, 400, offshore);
        return -Math.Max(depth, 0.3);
    }

    // ------------------------------------------------------------------ features

    private double Features(double x, double z, double h, double coast)
    {
        foreach (var (vx, vz, peak) in _volcanoes)
        {
            double r = Math.Sqrt((x - vx) * (x - vx) + (z - vz) * (z - vz));
            const double radius = 7500, crater = 420, craterDepth = 320;
            if (r < radius && coast > 0)
            {
                // concave flanks that steepen towards the summit; scaled so the crater RIM reaches the peak height
                static double Shape(double t) => t * t * (1.6 - 0.6 * t);
                double t = 1 - r / radius, tRim = 1 - crater * 1.15 / radius;
                double cone = peak * Math.Min(Shape(t) / Shape(tRim), 1.0 + (t - tRim) * 0.2);
                // erosion gullies on the flanks only (not at the foot, not on the rim)
                double flank = Noise.SmoothStep(0.12, 0.5, t) * Noise.SmoothStep(0.97, 0.85, t);
                cone *= 1 - 0.16 * Noise.Ridged(x, z, 700, 4, _seed + 71) * flank;
                if (r < crater * 1.25)                                         // crater inside the rim
                {
                    double c = Noise.SmoothStep(crater * 1.25, crater * 0.45, r);
                    cone -= craterDepth * c;
                }
                double blend = Noise.SmoothStep(radius, radius * 0.55, r);
                h = Math.Max(h, h + (cone - h) * blend);
            }
        }

        if (_pit is not null && coast > 0)
        {
            double r = Dist(x, z, _pit), R = (_pit.RadiusKm > 0 ? _pit.RadiusKm : 2.5) * 1000;
            if (r < R)
            {
                double t = 1 - r / R;
                // open-pit mine: steep benched walls, flat floor over the inner half
                double bowl = 260 * Noise.SmoothStep(0, 0.5, t);
                double bench = 15, k = Math.Floor(bowl / bench), frac = bowl / bench - k;
                double terraced = k * bench + bench * Noise.SmoothStep(0.7, 1.0, frac);   // flat benches, steep risers
                double rim = Noise.SmoothStep(0, 0.06, t);                                  // soften the lip
                h = Math.Max(h - terraced * rim, 18);
            }
        }

        if (_fields is not null && coast > 0)
        {
            double r = Dist(x, z, _fields), R = (_fields.RadiusKm > 0 ? _fields.RadiusKm : 2.5) * 1000;
            double flat = Noise.SmoothStep(R, R * 0.6, r);
            double target = 22 + 6 * Noise.Fbm(x, z, 2500, 2, _seed + 81);
            h += (target - h) * flat * 0.85;
        }

        if (_airport is not null && coast > 0)
        {
            // runway along the site's heading: 3.4 km x 450 m levelled at 9 m
            double dx = x - _airport.X * 1000, dz = z - _airport.Y * 1000;
            double a = _airport.HeadingDeg * Math.PI / 180;
            double ca = Math.Cos(a), sa = Math.Sin(a);   // runway orientation only; not part of noise, determinism irrelevant
            double along = dx * sa + dz * -ca, across = dx * ca + dz * sa;
            double m = Noise.SmoothStep(2000, 1700, Math.Abs(along)) * Noise.SmoothStep(450, 225, Math.Abs(across));
            h += (9 - h) * m;
        }
        return h;
    }

    private static double Dist(double x, double z, AtlasFeatures.Site s) =>
        Math.Sqrt((x - s.X * 1000) * (x - s.X * 1000) + (z - s.Y * 1000) * (z - s.Y * 1000));
}

/// <summary>Per-region shaping numbers (metres). Tune here; bump TerrainSampler.Revision when you do.</summary>
public sealed record RegionRules(
    double Rise, double Reach, double RiseShape,
    double Hills, double HillWavelength, double HillFade,
    double Ridges, double RidgeWavelength, double RidgeStart,
    double Cliff, double CliffWidth)
{
    public static RegionRules[] Table()
    {
        var t = new RegionRules[WorldAtlas.RegionCount];
        t[0] = new(0, 1, 1, 0, 1, 1, 0, 1, 0, 0, 1);
        //                                  rise  reach  shape  hills  wl    fade   ridges  wl    start  cliff  width
        t[(int)Region.NorthernReach] = new(380,  3000,  0.8,   110,   900,  600,   260,   2200,  300,   85,    110);
        t[(int)Region.CapeMeridian]  = new(220,  2500,  1.0,    80,   800,  500,   130,   1800,  300,   35,     90);
        t[(int)Region.GreenSpine]    = new(650,  6000,  1.1,   140,  1100,  700,   620,   3200,  500,    0,      1);
        t[(int)Region.PortAurora]    = new( 45,  2500,  1.3,    35,   900,  700,    70,   1800, 1200,    0,      1);
        t[(int)Region.RedBasin]      = new(200,  3000,  1.0,    70,  1000,  600,    90,   2000,  600,   12,     80);
        t[(int)Region.IslaBrava]     = new( 70,  3500,  1.2,    40,  1300,  800,    35,   2000,  800,    0,      1);
        t[(int)Region.SaintOrlan]    = new(170,  2000,  1.1,    70,   800,  500,    95,   1600,  350,    6,     60);
        t[(int)Region.ForgottenKeys] = new( 55,   900,  0.9,    28,   500,  250,    45,    900,  150,   22,     50);
        return t;
    }
}
