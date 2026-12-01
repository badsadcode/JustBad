using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using JustBad.Core.Atlas;
using JustBad.Core.Terrain;
using JustBad.Core.World;
using JustBad.World;

namespace JustBad.Terrain;

/// <summary>
/// The far map (D35; Tom: "how is Just Cause doing that? They don't have bald spots in the distance"): the whole
/// archipelago painted once, as big open-world games do, so distant land reads as forest, rock and farmland where the
/// tiling materials only mipmap to one flat green and no trees are drawn any more.
/// <list type="bullet">
/// <item>far_colour.png (RGBA, sRGB): what the ground materials average out to (each pixel-art slice's recorded average,
/// by Core's surface weights) with the forest canopy painted over it where <see cref="VegetationScatter"/> grows trees —
/// the zone's own leaf colours (averaged from the species' pixel-art leaves), crown-shaded, blotchy, by the zone's
/// canopy cover; alpha = canopy cover (the terrain shader shades the ground under the forest with it);</item>
/// <item>far_normal.png (RGB): the terrain's world normal from heights 31 m apart, with a lumpy canopy where forest
/// grows — ridges and gullies keep their light on the far mesh (128 m between vertices).</item>
/// </list>
/// 2048² over the 64 km world (31.25 m a pixel). Baked offline (`--lab=terrain --bake-far-map`, headless, ~1 min) into
/// Game/world/far; re-bake when the terrain or the scatter rules change.
/// </summary>
public static class FarMap
{
    public const int Size = 2048;
    public const string Dir = "res://world/far";

    public static void Bake()
    {
        ulong t0 = Time.GetTicksMsec();
        var terrain = WorldData.Terrain;
        var scatter = new VegetationScatter(terrain);
        double cell = WorldConst.WorldSize / Size;

        // the ground materials' average colours (linear), as the pixel-art set records them
        var json = Json.ParseString(FileAccess.GetFileAsString("res://assets/textures/pixel/terrain_pixel.json")).AsGodotDictionary();
        var slices = json["slices"].AsGodotArray();
        var ground = new Vector3[TerrainSurface.Count];
        for (int i = 0; i < ground.Length; i++)
        {
            var a = slices[i].AsGodotDictionary()["average_srgb"].AsGodotArray();
            var c = new Color((float)a[0], (float)a[1], (float)a[2]).SrgbToLinear();
            ground[i] = new Vector3(c.R, c.G, c.B);
        }
        // each zone's canopy colour: its trees' leaves averaged (by how many of each stand), crown-shaded
        var zones = Enum.GetValues<VegetationScatter.Zone>();
        var canopy = new Vector3[zones.Length];
        var leaf = new Vector3[VegetationScatter.Palette.Length];
        for (int s = 0; s < leaf.Length; s++) leaf[s] = LeafColour(VegetationScatter.Palette[s]);
        foreach (var z in zones)
        {
            var trees = VegetationScatter.ZoneTrees(z);
            float total = trees.Sum(t => t.Weight);
            var sum = Vector3.Zero;
            foreach (var (sp, w) in trees) sum += leaf[sp] * w;
            canopy[(int)z] = total > 0 ? sum / total * 0.72f : Vector3.Zero;   // 0.72: the crown's shade inside
        }

        // heights on the pixel grid (one row/column of border for the normals)
        int n = Size, b = n + 2;
        var heights = new float[b * b];
        var samples = new TerrainSample[n * n];
        Parallel.For(0, b, j =>
        {
            for (int i = 0; i < b; i++)
            {
                var s = terrain.Sample((i - 0.5) * cell, (j - 0.5) * cell);
                heights[j * b + i] = (float)s.Height;
                if (i >= 1 && j >= 1 && i <= n && j <= n) samples[(j - 1) * n + (i - 1)] = s;
            }
        });

        var colour = new byte[n * n * 4];
        var normal = new byte[n * n * 3];
        Parallel.For(0, n, j =>
        {
            Span<float> rw = stackalloc float[WorldAtlas.RegionCount];
            Span<float> sw = stackalloc float[TerrainSurface.Count];
            for (int i = 0; i < n; i++)
            {
                double x = (i + 0.5) * cell, z = (j + 0.5) * cell;
                int h = (j + 1) * b + (i + 1);
                var nrm = new Vector3(heights[h - 1] - heights[h + 1], (float)(2 * cell), heights[h - b] - heights[h + b]).Normalized();
                var s = samples[j * n + i];
                terrain.Atlas.RegionWeights(x, z, rw);
                TerrainSurface.Weights(s, nrm.Y, rw, x, z, sw);
                var col = Vector3.Zero;
                for (int m = 0; m < TerrainSurface.Count; m++) col += ground[m] * sw[m];

                // the canopy: the zone's cover, blotchy (clumps and gaps ~60–200 m), the zone's leaf colour, lighter and
                // darker crowns
                var zone = scatter.ZoneFrom(x, z, s, nrm.Y);
                float cover = VegetationScatter.CanopyCover(zone);
                if (zone == VegetationScatter.Zone.Plantation && scatter.PlantationOpen(x, z)) cover = 0.05f;
                float clump = (float)Core.Terrain.Noise.Fbm(x, z, 140, 3, 6061);
                cover = Math.Clamp(cover * (1 + 0.6f * clump), 0, 1);
                if (cover > 0)
                {
                    float crowns = (float)Core.Terrain.Noise.Fbm(x, z, 45, 2, 6062);
                    var leafCol = canopy[(int)zone] * (0.85f + 0.3f * crowns);
                    col = col.Lerp(leafCol, cover);
                    // a lumpy canopy in the normal: crowns catch the light, gaps don't
                    float gx = (float)(Core.Terrain.Noise.Fbm(x + 6, z, 30, 2, 6063) - Core.Terrain.Noise.Fbm(x - 6, z, 30, 2, 6063));
                    float gz = (float)(Core.Terrain.Noise.Fbm(x, z + 6, 30, 2, 6063) - Core.Terrain.Noise.Fbm(x, z - 6, 30, 2, 6063));
                    nrm = (nrm + new Vector3(-gx, 0, -gz) * 1.2f * cover).Normalized();
                }
                var srgb = new Color(col.X, col.Y, col.Z).LinearToSrgb();
                int o = (j * n + i) * 4;
                colour[o] = (byte)Math.Clamp(srgb.R * 255 + 0.5f, 0, 255);
                colour[o + 1] = (byte)Math.Clamp(srgb.G * 255 + 0.5f, 0, 255);
                colour[o + 2] = (byte)Math.Clamp(srgb.B * 255 + 0.5f, 0, 255);
                colour[o + 3] = (byte)Math.Clamp(cover * 255 + 0.5f, 0, 255);
                int q = (j * n + i) * 3;
                normal[q] = (byte)Math.Clamp((nrm.X * 0.5f + 0.5f) * 255 + 0.5f, 0, 255);
                normal[q + 1] = (byte)Math.Clamp((nrm.Y * 0.5f + 0.5f) * 255 + 0.5f, 0, 255);
                normal[q + 2] = (byte)Math.Clamp((nrm.Z * 0.5f + 0.5f) * 255 + 0.5f, 0, 255);
            }
        });
        string dir = ProjectSettings.GlobalizePath(Dir);
        DirAccess.MakeDirRecursiveAbsolute(dir);
        Image.CreateFromData(n, n, false, Image.Format.Rgba8, colour).SavePng($"{dir}/far_colour.png");
        Image.CreateFromData(n, n, false, Image.Format.Rgb8, normal).SavePng($"{dir}/far_normal.png");
        GD.Print($"FarMap: baked {n}² ({cell:0.##} m a pixel) into {dir} in {(Time.GetTicksMsec() - t0) / 1000.0:0.0} s");
    }

    /// <summary>A species' leaves, averaged over the opaque texels of its pixel-art leaf texture (linear).</summary>
    private static Vector3 LeafColour(string id)
    {
        var sp = Vegetation.Get(id);
        var mat = sp.Materials.FirstOrDefault(m => m.AlphaMask) ?? sp.Materials[0];
        var img = Image.LoadFromFile(ProjectSettings.GlobalizePath($"{Vegetation.Root}/{id}/{mat.TexturePixel}"));
        img.Convert(Image.Format.Rgba8);
        var data = img.GetData();
        double r = 0, g = 0, bl = 0; int count = 0;
        for (int k = 0; k < data.Length; k += 4)
        {
            if (data[k + 3] < 128) continue;
            var c = new Color(data[k] / 255f, data[k + 1] / 255f, data[k + 2] / 255f).SrgbToLinear();
            r += c.R; g += c.G; bl += c.B; count++;
        }
        return count == 0 ? new Vector3(0.05f, 0.1f, 0.03f) : new Vector3((float)(r / count), (float)(g / count), (float)(bl / count));
    }
}
