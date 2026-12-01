using System;
using System.Collections.Generic;
using JustBad.Core.Atlas;
using JustBad.Core.Terrain;

namespace JustBad.Core.World;

/// <summary>
/// Where Vardessa's trees stand (D34): a pure function of the world, so a tree is in the same place, of the same
/// species, form, size and turn, whichever cell asks (near 3D cells and far impostor cells overlap and must agree).
/// Three layers of world-aligned jittered grids:
/// <list type="bullet">
/// <item><see cref="Layer.Big"/> (24 m): jungle giants, forest pines, big town and meadow trees;</item>
/// <item><see cref="Layer.Mid"/> (11 m): the canopy, palms, mangroves, strand trees, dry-land thorn trees — and the
/// plantations, which grow in rows instead (5 × 6 m, one crop per 160 m block, some blocks open fields);</item>
/// <item><see cref="Layer.Small"/> (6 m): undergrowth, shrubs and ground plants (only drawn near the camera).</item>
/// </list>
/// Each point reads the ground (height, slope, surface weights, region, distance to the coast, nearby sites) and
/// picks a zone — mangrove, beach, strand, jungle, pine forest, meadow, town, plantation, dry, montane or none — then
/// a species by weight from <see cref="Palette"/>. Nothing grows in the sea (except mangroves at the waterline), on
/// cliffs, on volcanic ash, on the airport, in the mine or at industrial and military sites.
/// </summary>
public sealed class VegetationScatter
{
    public enum Layer : byte { Big = 0, Mid = 1, Small = 2 }
    public enum Zone : byte { None, Mangrove, Beach, Strand, Jungle, Pine, Meadow, Town, Plantation, Dry, Montane }

    public readonly record struct Tree(double X, float Y, double Z, int Species, int Form, float Scale, float Yaw, Layer Layer);

    /// <summary>The species the rules use, by id (Game/assets/vegetation/vegetation.json). Index = <see cref="Tree.Species"/>.</summary>
    public static readonly string[] Palette =
    {
        "coconut_palm", "red_mangrove", "buttonwood", "kapok", "cacao", "wild_coffee", "umbrella_thorn", "african_baobab",
        "sickle_bush", "italian_stone_pine", "mountain_pine", "royal_palm", "areca_palm", "canary_date_palm",
        "california_fan_palm", "yang_oil_tree", "tung_tree", "sapele", "obeche", "iroko", "limba", "siamese_rosewood",
        "crape_myrtle", "weeping_fig", "cluster_fig", "chinese_banyan", "tall_stilt_mangrove", "mangrove_apple",
        "mangrove_fan_palm", "african_umbrella_tree", "african_oil_palm", "robusta_coffee", "beach_she_oak",
        "beach_calophyllum", "sea_trumpet", "hala_screw_pine", "tree_heliotrope", "sea_lettuce_tree", "breadfruit", "noni",
        "beach_morning_glory", "beach_spinifex", "birds_nest_fern",
    };

    public static readonly double[] Spacing = { 24, 11, 6 };
    private const double RowSpacing = 6, InRow = 5, Block = 160, BlockMargin = 9;

    private readonly record struct Pick(float Keep, (int Species, float Weight)[] Choices);

    private static int S(string id) => Array.IndexOf(Palette, id) is var i and >= 0 ? i : throw new ArgumentException(id);
    private static Pick P(float keep, params (string Id, float W)[] choices)
    {
        var c = new (int, float)[choices.Length];
        for (int i = 0; i < choices.Length; i++) c[i] = (S(choices[i].Id), choices[i].W);
        return new Pick(keep, c);
    }

    // [layer][zone]
    private static readonly Dictionary<(Layer, Zone), Pick> Rules = new()
    {
        [(Layer.Big, Zone.Jungle)] = P(0.6f, ("kapok", 2), ("yang_oil_tree", 2), ("tung_tree", 1.5f), ("sapele", 1.5f), ("obeche", 1.5f), ("chinese_banyan", 0.5f)),
        [(Layer.Big, Zone.Pine)] = P(0.25f, ("italian_stone_pine", 3), ("beach_she_oak", 1), ("siamese_rosewood", 1)),
        [(Layer.Big, Zone.Town)] = P(0.08f, ("chinese_banyan", 2), ("weeping_fig", 2), ("crape_myrtle", 1)),
        [(Layer.Big, Zone.Meadow)] = P(0.1f, ("kapok", 1), ("chinese_banyan", 1), ("breadfruit", 1)),
        [(Layer.Big, Zone.Dry)] = P(0.04f, ("african_baobab", 1)),

        [(Layer.Mid, Zone.Jungle)] = P(0.75f, ("iroko", 2), ("limba", 2), ("cluster_fig", 1.5f), ("siamese_rosewood", 1), ("breadfruit", 0.7f),
            ("african_umbrella_tree", 1.2f), ("african_oil_palm", 0.8f), ("royal_palm", 0.4f)),
        [(Layer.Mid, Zone.Mangrove)] = P(0.8f, ("red_mangrove", 3), ("tall_stilt_mangrove", 2), ("mangrove_apple", 1), ("buttonwood", 0.7f)),
        [(Layer.Mid, Zone.Beach)] = P(0.28f, ("coconut_palm", 6), ("hala_screw_pine", 2)),
        [(Layer.Mid, Zone.Strand)] = P(0.45f, ("beach_she_oak", 2), ("beach_calophyllum", 2), ("sea_trumpet", 1.5f), ("tree_heliotrope", 1),
            ("coconut_palm", 2), ("buttonwood", 1)),
        [(Layer.Mid, Zone.Pine)] = P(0.6f, ("italian_stone_pine", 4), ("beach_she_oak", 1.5f), ("crape_myrtle", 0.7f), ("siamese_rosewood", 0.8f)),
        [(Layer.Mid, Zone.Town)] = P(0.12f, ("royal_palm", 2), ("canary_date_palm", 1.5f), ("california_fan_palm", 1.5f), ("coconut_palm", 1.5f),
            ("weeping_fig", 0.5f), ("areca_palm", 1)),
        [(Layer.Mid, Zone.Dry)] = P(0.22f, ("umbrella_thorn", 3), ("sickle_bush", 2), ("tree_heliotrope", 0.5f)),
        [(Layer.Mid, Zone.Meadow)] = P(0.16f, ("coconut_palm", 1), ("breadfruit", 1), ("african_umbrella_tree", 1), ("royal_palm", 0.5f), ("weeping_fig", 0.5f)),
        [(Layer.Mid, Zone.Montane)] = P(0.35f, ("mountain_pine", 1)),

        [(Layer.Small, Zone.Jungle)] = P(0.4f, ("cacao", 1.5f), ("wild_coffee", 2), ("robusta_coffee", 1.5f), ("noni", 1), ("areca_palm", 1),
            ("birds_nest_fern", 2), ("mangrove_fan_palm", 0.5f)),
        [(Layer.Small, Zone.Beach)] = P(0.25f, ("beach_morning_glory", 3), ("beach_spinifex", 2), ("sea_lettuce_tree", 1)),
        [(Layer.Small, Zone.Strand)] = P(0.15f, ("sea_lettuce_tree", 2), ("beach_spinifex", 1)),
        [(Layer.Small, Zone.Mangrove)] = P(0.15f, ("mangrove_fan_palm", 1)),
        [(Layer.Small, Zone.Montane)] = P(0.2f, ("beach_spinifex", 1), ("mountain_pine", 1)),
        [(Layer.Small, Zone.Dry)] = P(0.05f, ("sickle_bush", 1)),
        [(Layer.Small, Zone.Meadow)] = P(0.05f, ("sea_lettuce_tree", 1), ("areca_palm", 1)),
        [(Layer.Small, Zone.Town)] = P(0.02f, ("areca_palm", 1)),
    };

    // plantation crops (one per block)
    private static readonly (int Species, float Weight)[] Crops =
    {
        (S("cacao"), 3), (S("robusta_coffee"), 2), (S("african_oil_palm"), 2), (S("coconut_palm"), 2), (S("breadfruit"), 1),
    };

    private readonly TerrainSampler _terrain;
    private readonly (double X, double Z, double R)[] _keepOut;
    private readonly (double X, double Z, double R)[] _towns;
    private readonly uint _seed;

    public VegetationScatter(TerrainSampler terrain, uint seed = 1890)
    {
        _terrain = terrain;
        _seed = seed;
        var keep = new List<(double, double, double)>();
        foreach (var s in terrain.Atlas.Features.Sites)
        {
            double r = s.Kind switch
            {
                "airport" => 2200, "mine" => (s.RadiusKm > 0 ? s.RadiusKm : 2.5) * 1000 + 250, "industrial" => 600,
                "military" or "comms" or "corporate" => 350, "port" => 900, _ => 0,
            };
            if (r > 0) keep.Add((s.X * 1000, s.Y * 1000, r));
        }
        _keepOut = keep.ToArray();
        var towns = new List<(double, double, double)>();
        foreach (var s in terrain.Atlas.Features.Settlements)
            towns.Add((s.X * 1000, s.Y * 1000, s.Kind switch { "capital" => 2600, "town" => 1100, _ => 550 }));
        foreach (var s in terrain.Atlas.Features.Sites)
            if (s.Kind == "resort") towns.Add((s.X * 1000, s.Y * 1000, 900));
        _towns = towns.ToArray();
    }

    /// <summary>The trees of the given layers whose roots lie in [x0, x0 + size) × [z0, z0 + size).</summary>
    public List<Tree> In(double x0, double z0, double size, bool big = true, bool mid = true, bool small = true)
    {
        var trees = new List<Tree>();
        if (big) Grid(trees, Layer.Big, x0, z0, size);
        if (mid) { Grid(trees, Layer.Mid, x0, z0, size); Plantations(trees, x0, z0, size); }
        if (small) Grid(trees, Layer.Small, x0, z0, size);
        return trees;
    }

    private void Grid(List<Tree> trees, Layer layer, double x0, double z0, double size)
    {
        double sp = Spacing[(int)layer];
        uint salt = _seed + 7919u * (uint)(layer + 1);
        long i0 = (long)Math.Floor(x0 / sp), i1 = (long)Math.Floor((x0 + size) / sp);
        long j0 = (long)Math.Floor(z0 / sp), j1 = (long)Math.Floor((z0 + size) / sp);
        for (long j = j0; j <= j1; j++)
            for (long i = i0; i <= i1; i++)
            {
                uint h = Noise.Hash((int)i, (int)j, salt);
                double x = (i + 0.1 + 0.8 * R(h, 1)) * sp, z = (j + 0.1 + 0.8 * R(h, 2)) * sp;
                if (x < x0 || x >= x0 + size || z < z0 || z >= z0 + size) continue;   // each point belongs to one cell
                float keep = R(h, 3);
                if (keep > 0.8f) continue;   // no rule keeps more than 80 %: skip before reading the ground
                var (zone, y) = ZoneAt(x, z);
                if (zone == Zone.None || zone == Zone.Plantation) continue;
                if (!Rules.TryGetValue((layer, zone), out var pick) || keep >= pick.Keep) continue;
                trees.Add(Make(x, y, z, Choose(pick.Choices, R(h, 4)), h, layer));
            }
    }

    private void Plantations(List<Tree> trees, double x0, double z0, double size)
    {
        long i0 = (long)Math.Floor(x0 / InRow), i1 = (long)Math.Floor((x0 + size) / InRow);
        long j0 = (long)Math.Floor(z0 / RowSpacing), j1 = (long)Math.Floor((z0 + size) / RowSpacing);
        for (long j = j0; j <= j1; j++)
            for (long i = i0; i <= i1; i++)
            {
                double x = (i + 0.5) * InRow, z = (j + 0.5) * RowSpacing;
                if (x < x0 || x >= x0 + size || z < z0 || z >= z0 + size) continue;
                // the block: one crop each, a quarter left as open fields, tracks along the edges
                long bx = (long)Math.Floor(x / Block), bz = (long)Math.Floor(z / Block);
                double fx = x - bx * Block, fz = z - bz * Block;
                if (fx < BlockMargin || fz < BlockMargin) continue;
                uint hb = Noise.Hash((int)bx, (int)bz, _seed + 31337);
                if (R(hb, 1) < 0.25f) continue;
                uint h = Noise.Hash((int)i, (int)j, _seed + 4243);
                if (R(h, 3) < 0.06f) continue;   // a gap here and there
                // a little wobble in the rows, nothing else: plantations are planted
                double jx = x + (R(h, 1) - 0.5) * 0.6, jz = z + (R(h, 2) - 0.5) * 0.6;
                var (zone, y) = ZoneAt(jx, jz, flat: true);
                if (zone != Zone.Plantation) continue;
                int species = Choose(Crops, R(hb, 2));
                trees.Add(Make(jx, y, jz, species, h, Layer.Mid, scaleSpread: 0.15f));
            }
    }

    private Tree Make(double x, double y, double z, int species, uint h, Layer layer, float scaleSpread = 0.4f) =>
        new(x, (float)y - 0.15f, z, species, (int)(Noise.Hash((int)h, 5, _seed) & 1),
            1 - scaleSpread / 2 + scaleSpread * R(h, 6), R(h, 7) * MathF.Tau, layer);

    /// <summary>How much of the ground a zone's canopy covers seen from far away (D35: the far map paints the forest
    /// where trees are no longer drawn). Matches the densities of the scatter rules by eye.</summary>
    public static float CanopyCover(Zone zone) => zone switch
    {
        Zone.Jungle => 0.92f, Zone.Mangrove => 0.85f, Zone.Plantation => 0.7f, Zone.Pine => 0.62f, Zone.Strand => 0.45f,
        Zone.Montane => 0.3f, Zone.Meadow => 0.2f, Zone.Dry => 0.18f, Zone.Beach => 0.12f, Zone.Town => 0.1f, _ => 0f,
    };

    /// <summary>The trees that make up a zone's canopy (big and mid layers, weighted by how many stand per m²;
    /// plantations: the crops).</summary>
    public static List<(int Species, float Weight)> ZoneTrees(Zone zone)
    {
        var list = new List<(int, float)>();
        if (zone == Zone.Plantation) { list.AddRange(Crops); return list; }
        foreach (var layer in new[] { Layer.Big, Layer.Mid })
            if (Rules.TryGetValue((layer, zone), out var pick))
                foreach (var c in pick.Choices) list.Add((c.Species, c.Weight * pick.Keep / (float)(Spacing[(int)layer] * Spacing[(int)layer])));
        return list;
    }

    /// <summary>A plantation point is an open field or a track (no crop) here.</summary>
    public bool PlantationOpen(double x, double z)
    {
        long bx = (long)Math.Floor(x / Block), bz = (long)Math.Floor(z / Block);
        double fx = x - bx * Block, fz = z - bz * Block;
        return fx < BlockMargin || fz < BlockMargin || R(Noise.Hash((int)bx, (int)bz, _seed + 31337), 1) < 0.25f;
    }

    /// <summary>The zone at a point, and the ground height there. <paramref name="flat"/>: skip the slope (four more
    /// terrain samples) and take the ground as level — the plantation rows, ~33 000 points per km², use it (fields are
    /// flat farmland; one terrain sample instead of five made far cells build ~4× faster).</summary>
    public (Zone Zone, double Height) ZoneAt(double x, double z, bool flat = false)
    {
        var s = _terrain.Sample(x, z);
        if (s.Height < -0.9) return (Zone.None, s.Height);
        // slope from four nearby heights
        double normalY = 1;
        if (!flat)
        {
            const double d = 2.5;
            double hx = _terrain.Height(x + d, z) - _terrain.Height(x - d, z);
            double hz = _terrain.Height(x, z + d) - _terrain.Height(x, z - d);
            normalY = 2 * d / Math.Sqrt(hx * hx + hz * hz + 4 * d * d);
        }
        return (ZoneFrom(x, z, s, normalY), s.Height);
    }

    /// <summary>The zone for a terrain sample already taken and its slope (normalY: up component of the normal).</summary>
    public Zone ZoneFrom(double x, double z, TerrainSample s, double normalY)
    {
        double hgt = s.Height;
        if (hgt < -0.9) return Zone.None;
        foreach (var (kx, kz, r) in _keepOut)
            if ((x - kx) * (x - kx) + (z - kz) * (z - kz) < r * r) return Zone.None;

        // mangroves: flat, sheltered waterline in the Keys, Saint Orlan, Isla Brava and Green Spine, in patches
        if (hgt < 1.0 && normalY > 0.97 && s.CoastDistance > -70 && s.CoastDistance < 45
            && (s.Region is Region.ForgottenKeys or Region.SaintOrlan or Region.IslaBrava or Region.GreenSpine or Region.Sea)
            && Noise.Fbm(x, z, 420, 3, _seed + 91) > 0.05)
            return Zone.Mangrove;
        if (hgt < 0.6 || normalY < 0.72) return Zone.None;   // the sea, the wet sand, cliffs

        Span<float> rw = stackalloc float[WorldAtlas.RegionCount];
        Span<float> sw = stackalloc float[TerrainSurface.Count];
        _terrain.Atlas.RegionWeights(x, z, rw);
        TerrainSurface.Weights(s, normalY, rw, x, z, sw);
        float sand = sw[(int)Surface.Sand], jungle = sw[(int)Surface.Jungle], rock = sw[(int)Surface.Rock];
        float laterite = sw[(int)Surface.Laterite], ash = sw[(int)Surface.Ash], fields = sw[(int)Surface.Fields];
        if (rock > 0.5f || ash > 0.4f) return Zone.None;
        if (hgt > 950) return Zone.Montane;
        foreach (var (tx, tz, r) in _towns)
            if ((x - tx) * (x - tx) + (z - tz) * (z - tz) < r * r) return sand > 0.5f ? Zone.Beach : Zone.Town;
        if (sand > 0.5f) return Zone.Beach;
        if (s.CoastDistance < 220 && hgt < 14) return Zone.Strand;
        if (fields > 0.4f) return Zone.Plantation;
        if (laterite > 0.4f) return Zone.Dry;
        // the jungle thins out up the volcano's flanks
        if (jungle > 0.45f && (hgt < 650 || Noise.Fbm(x, z, 300, 2, _seed + 17) > (hgt - 650) / 300 - 0.5)) return Zone.Jungle;
        if (s.Region is Region.NorthernReach or Region.CapeMeridian)
            return Noise.Fbm(x, z, 700, 3, _seed + 23) > -0.05 ? Zone.Pine : Zone.Meadow;
        if (s.Region == Region.PortAurora) return Zone.Dry;
        return Zone.Meadow;
    }

    private static int Choose((int Species, float Weight)[] choices, float r)
    {
        float total = 0;
        foreach (var c in choices) total += c.Weight;
        float t = r * total;
        foreach (var c in choices) { t -= c.Weight; if (t < 0) return c.Species; }
        return choices[^1].Species;
    }

    /// <summary>An independent number in [0, 1) per (hash, channel).</summary>
    private static float R(uint h, int channel) => (Noise.Hash((int)h, channel, 0x9E3779B9u) & 0xFFFFFF) / 16777216f;
}
