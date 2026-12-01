using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using JustBad.Core.Terrain;
using JustBad.Core.World;
using JustBad.Terrain;

namespace JustBad.World;

/// <summary>
/// Ground cover around the camera (D37, Tom: "ground cover, because I believe this will eat up a lot of frames"; ported
/// from Baltic Drive's GrassField, which has it from Thornwake), on a budget:
/// <list type="bullet">
/// <item>only within <see cref="Range"/> (60 m) of the camera, and only when it is within 30 m of the ground, in 24 m
/// cells built on worker threads, two uploads a frame;</item>
/// <item>two tiny meshes drawn as MultiMeshes, no shadows: a grass clump (14 bent blades, 42 triangles) and a fern
/// (7 arching fronds of leaflets, 84 triangles); the grass comes in four kinds by colour and height — lush, lawn, dune,
/// dry;</item>
/// <item>density by the scatter's own zones (<see cref="VegetationScatter.ZoneAt"/>, read on a 4 m grid): meadows thick
/// grass, the jungle floor ferns, pine forest grass and some ferns, plantations short grass between the rows, beaches
/// sparse dune grass, dry land and highlands straw; none on rock, ash, mud or the waterline;</item>
/// <item>clumps stand on the rendered ground: heights from the same 4 m triangles as the terrain mesh;</item>
/// <item>the far part of the range thins out clump by clump in the shader, so there is no edge.</item>
/// </list>
/// G toggles it; <c>--no-cover</c> starts without it.
/// </summary>
public sealed partial class GroundCover : Node3D
{
    public const double CellSize = 24, Node = 4;
    public const float Range = 60f;
    private const float GrassSpacing = 0.45f, FernSpacing = 0.95f;
    private const int Stride = 16;   // transform 12 + custom 4 (x kind, y random, z dryness)
    private enum Kind { Lush = 0, Lawn = 1, Dune = 2, Dry = 3, Fern = 4 }

    public bool On = true;
    public Node3D? Focus { get; set; }
    public long Instances { get; private set; }
    public int Pending => _jobs.Count;

    private VegetationScatter _scatter = null!;
    private TerrainSampler _terrain = null!;
    private OriginService _origin = null!;
    private Mesh _grass = null!, _fern = null!;
    private ShaderMaterial _material = null!;
    private long _revision;
    private readonly Dictionary<(long X, long Z), (Node3D Node, int Count)> _cells = new();
    private readonly Dictionary<(long X, long Z), Task<CellData>> _jobs = new();
    private readonly int _maxJobs = Math.Max(2, System.Environment.ProcessorCount / 4);

    private sealed class CellData { public float[] Grass = Array.Empty<float>(), Fern = Array.Empty<float>(); public int GrassCount, FernCount; }

    public GroundCover() { Name = "GroundCover"; }

    public override void _Ready()
    {
        _origin = OriginService.Instance;
        _terrain = WorldData.Terrain;
        _scatter = new VegetationScatter(_terrain);
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/ground_cover.gdshader") };
        _material.SetShaderParameter("range", Range);
        // start from the terrain's own colours (the pixel-art set's recorded averages), so blades and ground agree
        var slices = Json.ParseString(FileAccess.GetFileAsString("res://assets/textures/pixel/terrain_pixel.json")).AsGodotDictionary()["slices"].AsGodotArray();
        Color Avg(int i) { var a = slices[i].AsGodotDictionary()["average_srgb"].AsGodotArray(); return new Color((float)a[0], (float)a[1], (float)a[2]); }
        var grassAvg = Avg((int)Surface.Grass);
        _material.SetShaderParameter("lush", grassAvg);
        _material.SetShaderParameter("lawn", grassAvg.Lightened(0.06f));
        // (ferns are their own fresh green: the jungle ground's average is mostly leaf litter, and they came out grey)
        _grass = MakeGrass(_material);
        _fern = MakeFern(_material);
        if (OS.GetCmdlineUserArgs().Contains("--no-cover")) On = false;
    }

    public void Reset()
    {
        _revision++;
        foreach (var c in _cells.Values) { RemoveChild(c.Node); c.Node.QueueFree(); }
        _cells.Clear();
        Instances = 0;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.G }) On = !On;
    }

    public override void _Process(double delta)
    {
        if (Focus is null) return;
        Visible = On;
        var focus = _origin.WorldPositionOf(Focus);
        double cx = focus.X, cz = focus.Z;
        float above = (float)(focus.Y - _terrain.Height(cx, cz));
        var desired = new HashSet<(long, long)>();
        if (On && above < 30f)   // from higher up the blades are specks: not worth building
        {
            double reach = Range + CellSize * 0.71;
            long x0 = (long)Math.Floor((cx - reach) / CellSize), x1 = (long)Math.Floor((cx + reach) / CellSize);
            long z0 = (long)Math.Floor((cz - reach) / CellSize), z1 = (long)Math.Floor((cz + reach) / CellSize);
            for (long z = z0; z <= z1; z++)
                for (long x = x0; x <= x1; x++)
                {
                    double dx = (x + 0.5) * CellSize - cx, dz = (z + 0.5) * CellSize - cz;
                    if (Math.Sqrt(dx * dx + dz * dz) < reach) desired.Add((x, z));
                }
        }
        int commits = 0;
        long rev = _revision;
        foreach (var key in _jobs.Where(j => j.Value.IsCompleted).Select(j => j.Key).ToList())
        {
            var task = _jobs[key];
            _jobs.Remove(key);
            if (task.IsFaulted) { GD.PushError(task.Exception?.InnerException?.Message ?? "ground cover cell failed"); continue; }
            if (!desired.Contains(key) || commits >= 2) continue;   // a cell is a few hundred KB: two a frame
            Commit(key, task.Result);
            commits++;
        }
        foreach (var key in _cells.Keys.Where(k => !desired.Contains(k)).ToList())
        {
            var c = _cells[key];
            Instances -= c.Count;
            RemoveChild(c.Node); c.Node.QueueFree(); _cells.Remove(key);
        }
        if (_jobs.Count >= _maxJobs) return;
        foreach (var key in desired.Where(k => !_cells.ContainsKey(k) && !_jobs.ContainsKey(k))
                     .OrderBy(k => Math.Abs((k.Item1 + 0.5) * CellSize - cx) + Math.Abs((k.Item2 + 0.5) * CellSize - cz))
                     .Take(_maxJobs - _jobs.Count))
        {
            var k = key;
            _jobs[key] = Task.Run(() => Build(k));
        }
    }

    private void Commit((long X, long Z) key, CellData data)
    {
        var node = new Node3D { Name = $"G{key.X}_{key.Z}" };
        AddChild(node);
        node.GlobalPosition = _origin.ToLocal(new WorldPos(key.X * CellSize, 0, key.Z * CellSize));
        foreach (var (mesh, buffer, count) in new[] { (_grass, data.Grass, data.GrassCount), (_fern, data.Fern, data.FernCount) })
        {
            if (count == 0) continue;
            var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh };
            multi.InstanceCount = count;
            multi.Buffer = buffer;
            node.AddChild(new MultiMeshInstance3D
            {
                Multimesh = multi, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = Range + (float)CellSize,
            });
        }
        int total = data.GrassCount + data.FernCount;
        _cells[key] = (node, total);
        Instances += total;
    }

    /// <summary>How thick each kind grows in a zone (grass kind and density, fern density).</summary>
    private static (Kind Grass, float Density, float Fern) Cover(VegetationScatter.Zone zone) => zone switch
    {
        VegetationScatter.Zone.Meadow => (Kind.Lush, 1f, 0.03f),
        VegetationScatter.Zone.Town => (Kind.Lawn, 0.6f, 0f),
        VegetationScatter.Zone.Pine => (Kind.Lush, 0.6f, 0.12f),
        VegetationScatter.Zone.Strand => (Kind.Lush, 0.5f, 0.05f),
        VegetationScatter.Zone.Beach => (Kind.Dune, 0.16f, 0f),
        VegetationScatter.Zone.Jungle => (Kind.Lush, 0.07f, 0.65f),
        VegetationScatter.Zone.Plantation => (Kind.Lawn, 0.55f, 0f),
        VegetationScatter.Zone.Dry => (Kind.Dry, 0.4f, 0f),
        VegetationScatter.Zone.Montane => (Kind.Dry, 0.3f, 0f),
        _ => (Kind.Lush, 0f, 0f),   // mangrove mud, rock, ash, the waterline, keep-outs
    };

    /// <summary>Worker thread: the clumps of one cell, positions relative to its corner.</summary>
    private CellData Build((long X, long Z) key)
    {
        double ox = key.X * CellSize, oz = key.Z * CellSize;
        int n = (int)(CellSize / Node) + 1;
        var zone = new VegetationScatter.Zone[n * n];
        var height = new float[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                var (zn, h) = _scatter.ZoneAt(ox + i * Node, oz + j * Node);
                // grass on the dry beach only: not on the wet sand at the waterline
                if (zn == VegetationScatter.Zone.Beach && h < 1.6) zn = VegetationScatter.Zone.None;
                zone[j * n + i] = zn;
                height[j * n + i] = (float)h;
            }
        // the ground under a point, from the same triangles as the terrain mesh (4 m quads split b–c)
        float Ground(float lx, float lz)
        {
            int i = Math.Clamp((int)(lx / Node), 0, n - 2), j = Math.Clamp((int)(lz / Node), 0, n - 2);
            float u = lx / (float)Node - i, v = lz / (float)Node - j;
            float a = height[j * n + i], b = height[j * n + i + 1], c = height[(j + 1) * n + i], d = height[(j + 1) * n + i + 1];
            return u + v <= 1 ? a + (b - a) * u + (c - a) * v : d + (c - d) * (1 - u) + (b - d) * (1 - v);
        }
        // the zone at a point: one of the four surrounding nodes, picked by its bilinear weight (dithered borders)
        VegetationScatter.Zone ZoneAt(float lx, float lz, float r)
        {
            int i = Math.Clamp((int)(lx / Node), 0, n - 2), j = Math.Clamp((int)(lz / Node), 0, n - 2);
            float u = lx / (float)Node - i, v = lz / (float)Node - j;
            float w00 = (1 - u) * (1 - v), w10 = u * (1 - v), w01 = (1 - u) * v;
            if (r < w00) return zone[j * n + i];
            if (r < w00 + w10) return zone[j * n + i + 1];
            if (r < w00 + w10 + w01) return zone[(j + 1) * n + i];
            return zone[(j + 1) * n + i + 1];
        }

        var data = new CellData();
        var grass = new List<float>(4096);
        var fern = new List<float>(512);
        uint seed = Core.Terrain.Noise.Hash((int)key.X, (int)key.Z, 4711);
        foreach (bool isFern in new[] { false, true })
        {
            float sp = isFern ? FernSpacing : GrassSpacing;
            int m = (int)(CellSize / sp);
            var buf = isFern ? fern : grass;
            for (int j = 0; j < m; j++)
                for (int i = 0; i < m; i++)
                {
                    uint h = Core.Terrain.Noise.Hash(i, j, seed + (isFern ? 17u : 3u));
                    float lx = (i + F(h, 1)) * sp, lz = (j + F(h, 2)) * sp;
                    var (kind, dens, fernDens) = Cover(ZoneAt(lx, lz, F(h, 3)));
                    float want = isFern ? fernDens : dens;
                    // patches: thick and thin over a few metres, so it isn't an even carpet
                    float patch = (float)Core.Terrain.Noise.Fbm(ox + lx, oz + lz, 9, 2, 991) * 0.5f + 0.5f;
                    if (F(h, 4) > want * (0.45f + 0.9f * patch)) continue;
                    float yaw = F(h, 5) * Mathf.Tau;
                    float scale = 0.75f + 0.55f * F(h, 6);
                    if (isFern) scale *= 1.35f;   // jungle ferns are big
                    float tall = isFern ? scale * (0.8f + 0.5f * F(h, 7)) : scale * kind switch
                    {
                        Kind.Lush => 1.15f + 0.6f * patch, Kind.Lawn => 0.55f, Kind.Dune => 1.6f, Kind.Dry => 1.0f + 0.5f * patch, _ => 1f,
                    };
                    var basis = new Basis(Vector3.Up, yaw).Scaled(new Vector3(scale, tall, scale));
                    float y = Ground(lx, lz) - 0.04f;
                    buf.Add(basis.X.X); buf.Add(basis.Y.X); buf.Add(basis.Z.X); buf.Add(lx);
                    buf.Add(basis.X.Y); buf.Add(basis.Y.Y); buf.Add(basis.Z.Y); buf.Add(y);
                    buf.Add(basis.X.Z); buf.Add(basis.Y.Z); buf.Add(basis.Z.Z); buf.Add(lz);
                    buf.Add(isFern ? (float)Kind.Fern : (float)kind); buf.Add(F(h, 8)); buf.Add(F(h, 9) * (1.1f - want)); buf.Add(0);
                }
        }
        data.Grass = grass.ToArray(); data.GrassCount = grass.Count / Stride;
        data.Fern = fern.ToArray(); data.FernCount = fern.Count / Stride;
        return data;
    }

    private static float F(uint h, int channel) => (Core.Terrain.Noise.Hash((int)h, channel, 0x51ED27u) & 0xFFFFFF) / 16777216f;

    /// <summary>A grass clump: 14 blades leaning out from a 25 cm patch, each two bent segments (a quad and a tip), about
    /// 35 cm tall at scale 1; vertex colour R = height along the blade (0 root, 1 tip). (Baltic Drive's.)</summary>
    private static Mesh MakeGrass(Material material)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var rng = new Random(5);
        for (int b = 0; b < 14; b++)
        {
            float a = b * 2.39996f + (float)rng.NextDouble() * 0.4f;
            var outv = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            var side = new Vector3(-outv.Z, 0, outv.X);
            var root = outv * (0.03f + 0.2f * (float)rng.NextDouble());
            float h = 0.2f + 0.18f * (float)rng.NextDouble(), lean = 0.06f + 0.14f * (float)rng.NextDouble(), w = 0.024f + 0.014f * (float)rng.NextDouble();
            var mid = root + outv * lean * 0.35f + Vector3.Up * h * 0.55f;
            var tip = root + outv * lean + Vector3.Up * h;
            var nrm = (Vector3.Up * 0.6f + outv).Normalized();
            void V(Vector3 p, float t) { st.SetColor(new Color(t, 0, 0)); st.SetNormal(nrm); st.AddVertex(p); }
            V(root - side * w, 0); V(root + side * w, 0); V(mid + side * w * 0.6f, 0.55f);
            V(root - side * w, 0); V(mid + side * w * 0.6f, 0.55f); V(mid - side * w * 0.6f, 0.55f);
            V(mid - side * w * 0.6f, 0.55f); V(mid + side * w * 0.6f, 0.55f); V(tip, 1);
        }
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    /// <summary>A fern: 7 fronds arching out and down from the middle, each a spine with 8 pairs of overlapping leaflets
    /// (one triangle each, 112 triangles), ~0.4 m tall and ~0.9 m across at scale 1; vertex colour R = how far along the frond (0 centre, 1 tip),
    /// G = 1 (fern).</summary>
    private static Mesh MakeFern(Material material)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var rng = new Random(11);
        for (int f = 0; f < 7; f++)
        {
            float a = f * 0.8976f + (float)rng.NextDouble() * 0.5f;
            var outv = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            var side = new Vector3(-outv.Z, 0, outv.X);
            float len = 0.38f + 0.14f * (float)rng.NextDouble(), rise = 0.32f + 0.12f * (float)rng.NextDouble();
            Vector3 Spine(float t) => outv * len * t + Vector3.Up * rise * (4 * t * (1 - t) * 0.85f + 0.15f * (1 - t));   // an arch
            for (int k = 0; k < 8; k++)
            {
                float t0 = (k + 0.3f) / 8.3f, t1 = (k + 1.5f) / 8.3f;
                var p0 = Spine(t0); var p1 = Spine(Math.Min(t1, 1));
                float leaf = 0.17f * (1 - t0 * 0.75f);
                var nrm = (Vector3.Up + outv * 0.3f).Normalized();
                foreach (float s in new[] { -1f, 1f })
                {
                    var tip = p0 + (p1 - p0) * 0.4f + side * s * leaf - Vector3.Up * leaf * 0.35f;
                    void V(Vector3 p, float t) { st.SetColor(new Color(t, 1, 0)); st.SetNormal(nrm); st.AddVertex(p); }
                    V(p0, t0); V(p1, t1); V(tip, (t0 + t1) / 2);
                }
            }
        }
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }
}
