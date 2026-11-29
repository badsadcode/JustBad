using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using JustBad.Core.World;

namespace JustBad.Core.Atlas;

/// <summary>Region ids as painted in regions.png (see regions.json). 0 = sea.</summary>
public enum Region : byte
{
    Sea = 0, NorthernReach = 1, CapeMeridian = 2, GreenSpine = 3, PortAurora = 4,
    RedBasin = 5, IslaBrava = 6, SaintOrlan = 7, ForgottenKeys = 8,
}

/// <summary>
/// The world atlas (D8) turned into fields the terrain can sample smoothly anywhere:
///  * signed coast distance in metres (positive on land), so coasts are not pixel stair-steps;
///  * shallow-water strength;
///  * per-region blend weights (blurred over ~1 km) so region rules fade into each other instead of seaming.
/// Built once from the PNG bytes (about a second, multi-threaded); immutable and thread-safe afterwards.
/// </summary>
public sealed class WorldAtlas
{
    public const int RegionCount = 9;            // including Sea
    private const int WeightRes = 512;           // 125 m cells for region weights

    public int Size { get; }
    public double CellSize { get; }               // metres per atlas pixel (31.25)
    public AtlasFeatures Features { get; }

    private readonly float[] _coast;              // signed metres, + land
    private readonly float[] _shallow;            // 0..1
    private readonly byte[] _region;
    private readonly float[][] _weights;          // [region][WeightRes²], normalised over land regions

    public WorldAtlas(byte[] landPng, byte[] shallowsPng, byte[] regionsPng, string featuresJson)
    {
        var land = PngReader.ReadFirstChannel(landPng);
        var shallows = PngReader.ReadFirstChannel(shallowsPng);
        var regions = PngReader.ReadFirstChannel(regionsPng);
        if (land.Width != land.Height || shallows.Width != land.Width || regions.Width != land.Width)
            throw new ArgumentException("Atlas masks must be square and the same size.");

        Size = land.Width;
        CellSize = WorldConst.WorldSize / Size;
        Features = AtlasFeatures.Parse(featuresJson);

        var isLand = new bool[Size * Size];
        for (int i = 0; i < isLand.Length; i++) isLand[i] = land.Pixels[i] >= 128;

        _region = (byte[])regions.Pixels.Clone();
        for (int i = 0; i < _region.Length; i++)
        {
            if (!isLand[i]) _region[i] = 0;
            else if (_region[i] == 0 || _region[i] >= RegionCount) _region[i] = (byte)Region.ForgottenKeys; // unpainted land: safest small-island rules
        }

        _shallow = new float[Size * Size];
        for (int i = 0; i < _shallow.Length; i++) _shallow[i] = shallows.Pixels[i] / 255f;

        _coast = SignedDistance(isLand, Size, (float)CellSize);
        _weights = BuildRegionWeights(_region, Size);
    }

    // ------------------------------------------------------------------ sampling

    /// <summary>Signed distance to the coastline in metres (positive inland), bilinear. Outside the map: open sea.</summary>
    public double CoastDistance(double x, double z) => Bilinear(_coast, Size, x / CellSize - 0.5, z / CellSize - 0.5, -2000f);

    public double Shallow(double x, double z) => Bilinear(_shallow, Size, x / CellSize - 0.5, z / CellSize - 0.5, 0f);

    /// <summary>The painted region at a point (nearest pixel).</summary>
    public Region RegionAt(double x, double z)
    {
        int px = (int)Math.Floor(x / CellSize), pz = (int)Math.Floor(z / CellSize);
        if (px < 0 || pz < 0 || px >= Size || pz >= Size) return Region.Sea;
        return (Region)_region[pz * Size + px];
    }

    /// <summary>Smooth land-region weights (index = Region) summing to 1, or all zero far out at sea.</summary>
    public void RegionWeights(double x, double z, Span<float> weights)
    {
        double scale = (double)WeightRes / WorldConst.WorldSize;
        double fx = x * scale - 0.5, fz = z * scale - 0.5;
        float sum = 0;
        weights[0] = 0;
        for (int r = 1; r < RegionCount; r++)
        {
            float w = (float)Bilinear(_weights[r], WeightRes, fx, fz, 0f);
            weights[r] = w;
            sum += w;
        }
        if (sum > 1e-5f)
            for (int r = 1; r < RegionCount; r++) weights[r] /= sum;
        else
        {
            weights.Clear();
            var nearest = RegionAt(x, z);
            if (nearest != Region.Sea) weights[(int)nearest] = 1;
        }
    }

    private static double Bilinear(float[] f, int n, double fx, double fz, float outside)
    {
        int x0 = (int)Math.Floor(fx), z0 = (int)Math.Floor(fz);
        double tx = fx - x0, tz = fz - z0;
        float S(int x, int z) => x < 0 || z < 0 || x >= n || z >= n ? outside : f[z * n + x];
        double a = S(x0, z0) + (S(x0 + 1, z0) - S(x0, z0)) * tx;
        double b = S(x0, z0 + 1) + (S(x0 + 1, z0 + 1) - S(x0, z0 + 1)) * tx;
        return a + (b - a) * tz;
    }

    // ------------------------------------------------------------------ building

    /// <summary>Exact Euclidean distance transform (Felzenszwalb-Huttenlocher), both ways, combined into a
    /// signed field: + distance to the sea on land, - distance to land at sea, ±half a pixel at the coast.</summary>
    private static float[] SignedDistance(bool[] isLand, int n, float cell)
    {
        float[] toSea = SquaredEdt(isLand, n, wantInside: true);
        float[] toLand = SquaredEdt(isLand, n, wantInside: false);
        var sdf = new float[n * n];
        for (int i = 0; i < sdf.Length; i++)
            sdf[i] = isLand[i] ? (MathF.Sqrt(toSea[i]) - 0.5f) * cell : -(MathF.Sqrt(toLand[i]) - 0.5f) * cell;
        return sdf;
    }

    /// <summary>Squared distance (in pixels) from each pixel of the chosen kind to the nearest pixel of the other kind.</summary>
    private static float[] SquaredEdt(bool[] isLand, int n, bool wantInside)
    {
        const float Inf = 1e20f;
        var g = new float[n * n];
        for (int i = 0; i < g.Length; i++) g[i] = isLand[i] == wantInside ? Inf : 0;
        Parallel.For(0, n, x => { var col = new float[n]; var outCol = new float[n];
            for (int y = 0; y < n; y++) col[y] = g[y * n + x];
            Edt1D(col, outCol, n);
            for (int y = 0; y < n; y++) g[y * n + x] = outCol[y]; });
        Parallel.For(0, n, y => { var row = new float[n]; var outRow = new float[n];
            Array.Copy(g, y * n, row, 0, n);
            Edt1D(row, outRow, n);
            Array.Copy(outRow, 0, g, y * n, n); });
        return g;
    }

    private static void Edt1D(float[] f, float[] d, int n)
    {
        var v = new int[n];
        var z = new double[n + 1];
        int k = 0;
        v[0] = 0; z[0] = double.NegativeInfinity; z[1] = double.PositiveInfinity;
        for (int q = 1; q < n; q++)
        {
            double s;
            while (true)
            {
                // double: "infinite" cells are 1e20 and q² must not vanish into float rounding
                s = (((double)f[q] + (double)q * q) - ((double)f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                if (s > z[k]) break;
                k--;
            }
            k++; v[k] = q; z[k] = s; z[k + 1] = double.PositiveInfinity;
        }
        k = 0;
        for (int q = 0; q < n; q++)
        {
            while (z[k + 1] < q) k++;
            d[q] = (q - v[k]) * (q - v[k]) + f[v[k]];
        }
    }

    private static float[][] BuildRegionWeights(byte[] region, int n)
    {
        int factor = n / WeightRes;
        var weights = new float[RegionCount][];
        Parallel.For(1, RegionCount, r =>
        {
            var w = new float[WeightRes * WeightRes];
            for (int cz = 0; cz < WeightRes; cz++)
            for (int cx = 0; cx < WeightRes; cx++)
            {
                int count = 0;
                for (int dz = 0; dz < factor; dz++)
                for (int dx = 0; dx < factor; dx++)
                    if (region[(cz * factor + dz) * n + cx * factor + dx] == r) count++;
                w[cz * WeightRes + cx] = count / (float)(factor * factor);
            }
            for (int pass = 0; pass < 3; pass++) BoxBlur(w, WeightRes, radius: 3);   // ≈ gaussian, σ ≈ 0.4 km
            weights[r] = w;
        });
        weights[0] = new float[WeightRes * WeightRes];
        return weights;
    }

    private static void BoxBlur(float[] f, int n, int radius)
    {
        var tmp = new float[f.Length];
        for (int pass = 0; pass < 2; pass++)
        {
            float[] src = pass == 0 ? f : tmp, dst = pass == 0 ? tmp : f;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float s = 0; int c = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int xx = pass == 0 ? x + k : x, yy = pass == 0 ? y : y + k;
                    if (xx < 0 || yy < 0 || xx >= n || yy >= n) continue;
                    s += src[yy * n + xx]; c++;
                }
                dst[y * n + x] = s / c;
            }
        }
    }
}

/// <summary>features.json (hand-authored, km coordinates).</summary>
public sealed class AtlasFeatures
{
    public sealed record Peak(string Id, string Name, double X, double Y, double ElevationM, string Kind);
    public sealed record Site(string Id, string Name, string Kind, double X, double Y, double RadiusKm, double HeadingDeg, string Region);

    public List<Peak> Peaks { get; } = new();
    public List<Site> Settlements { get; } = new();
    public List<Site> Sites { get; } = new();
    public (double X, double Y) SliceIslandCenterKm { get; private set; }

    public static AtlasFeatures Parse(string json)
    {
        var f = new AtlasFeatures();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        static double Num(JsonElement e, string name, double fallback = 0) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;
        static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

        if (root.TryGetProperty("peaks", out var peaks))
            foreach (var p in peaks.EnumerateArray())
                f.Peaks.Add(new Peak(Str(p, "id"), Str(p, "name"), Num(p, "x"), Num(p, "y"), Num(p, "elevation_m"), Str(p, "kind")));
        foreach (var (key, list) in new[] { ("settlements", f.Settlements), ("sites", f.Sites) })
            if (root.TryGetProperty(key, out var arr))
                foreach (var s in arr.EnumerateArray())
                    list.Add(new Site(Str(s, "id"), Str(s, "name"), Str(s, "kind"), Num(s, "x"), Num(s, "y"),
                        Num(s, "radius_km"), Num(s, "heading_deg"), Str(s, "region")));
        if (root.TryGetProperty("vertical_slice", out var vs) && vs.TryGetProperty("island_center", out var c))
            f.SliceIslandCenterKm = (Num(c, "x"), Num(c, "y"));
        return f;
    }

    public Site? Find(string id) => Sites.Find(s => s.Id == id) ?? Settlements.Find(s => s.Id == id);
}
