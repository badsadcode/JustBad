using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using JustBad.Core.Atlas;
using JustBad.Core.Terrain;
using JustBad.Core.World;
using JustBad.World;

namespace JustBad.Terrain;

/// <summary>
/// First-pass terrain streaming (M1.3/M1.4 groundwork): 512 m tiles in LOD rings around the focus, built on
/// worker threads, uploaded on the main thread within a time budget, plus one coarse mesh of the whole
/// archipelago for the horizon, built ONCE; the hole under the detailed rings is cut in its shader (a per-frame
/// uniform), because rebuilding a 390k-vertex mesh every 1.5 km hitched the frame (M1.8 benchmark, D21).
/// Must be a child of WorldRoot.
/// Visuals only: collision lives in <see cref="TerrainCollision"/>. Material: <see cref="TerrainPalette.Material"/>
/// with per-vertex surface weights from Core's <see cref="TerrainSurface"/>.
/// Not yet: geomorphing between LODs (skirts hide the cracks), vegetation.
/// </summary>
public partial class TerrainField : Node3D
{
    public const double TileSize = 512;
    public const double DetailRadius = 6000;      // detailed tiles stay inside the 8 km float guard
    private const double FarSpacing = 128;
    private const double RecentreDistance = 400;

    private readonly Dictionary<TileKey, MeshInstance3D> _tiles = new();
    private readonly ConcurrentQueue<(int Gen, TileKey Key, MeshData Data)> _ready = new();
    private readonly HashSet<TileKey> _pending = new();
    private ShaderMaterial _material = null!;
    private OriginService _origin = null!;
    private TerrainSampler _terrain = null!;
    private WorldPos _centre = new(double.NaN, 0, double.NaN);
    private int _generation;
    private MeshInstance3D? _far;
    private ShaderMaterial? _farMaterial;
    /// <summary>Radius of the far mesh's hole around the detailed rings (shrunk so the rings overlap it a little).</summary>
    private const double FarHoleRadius = DetailRadius - TileSize - 600;
    private Task<MeshData>? _farTask;

    public Node3D? Focus { get; set; }
    public int TileCount => _tiles.Count;
    public int PendingCount => _pending.Count;
    public bool IsSettled => _pending.Count == 0 && _farTask is null && _far is not null;

    public readonly record struct TileKey(long X, long Z, int Spacing);

    /// <summary>Plain arrays built off the main thread.</summary>
    public sealed class MeshData
    {
        public Vector3[] Vertices = Array.Empty<Vector3>();
        public Vector3[] Normals = Array.Empty<Vector3>();
        public byte[] Splat0 = Array.Empty<byte>();   // RGBA8: sand, grass, jungle, rock
        public byte[] Splat1 = Array.Empty<byte>();   // RGBA8: laterite, ash, fields, seabed
        public int[] Indices = Array.Empty<int>();
        /// <summary>World position the vertices are relative to.</summary>
        public WorldPos Corner;
    }

    public override void _Ready()
    {
        _origin = OriginService.Instance;
        _terrain = WorldData.Terrain;
        _material = TerrainPalette.Material;
    }

    public override void _Process(double delta)
    {
        if (Focus is null) return;
        var focus = _origin.WorldPositionOf(Focus);
        if (double.IsNaN(_centre.X) || focus.HorizontalDistanceTo(_centre) > RecentreDistance)
            Recentre(new WorldPos(focus.X, 0, focus.Z));

        // upload finished tiles, at most ~6 ms per frame
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalMilliseconds < 6 && _ready.TryDequeue(out var item))
        {
            _pending.Remove(item.Key);
            if (item.Gen != _generation || !Wanted(item.Key)) continue;
            foreach (int spacing in new[] { 4, 8, 16, 32 })     // replaces this tile at any older LOD
                if (_tiles.Remove(item.Key with { Spacing = spacing }, out var old)) old.QueueFree();
            var mi = new MeshInstance3D { Mesh = BuildMesh(item.Data), MaterialOverride = _material, Name = $"T{item.Key.X}_{item.Key.Z}_{item.Key.Spacing}" };
            AddChild(mi);
            mi.GlobalPosition = _origin.ToLocal(new WorldPos(item.Key.X * TileSize, 0, item.Key.Z * TileSize));
            _tiles[item.Key] = mi;
        }
        if (_farTask is { IsCompleted: true })
        {
            var data = _farTask.Result;
            _farTask = null;
            if (_farMaterial is null) { _farMaterial = (ShaderMaterial)_material.Duplicate(); TerrainPalette.Register(_farMaterial); }
            _far ??= new MeshInstance3D { Name = "FarLand", MaterialOverride = _farMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            if (_far.GetParent() is null) AddChild(_far);
            _far.Mesh = BuildMesh(data);
            _far.GlobalPosition = _origin.ToLocalUnchecked(data.Corner.Offset(0, -6, 0));   // far geometry: unchecked on purpose
        }
        if (_farMaterial is not null && !double.IsNaN(_centre.X))
        {
            var c = _origin.ToLocalUnchecked(_centre);
            _farMaterial.SetShaderParameter("hole_center", new Vector2(c.X, c.Z));
            _farMaterial.SetShaderParameter("hole_radius", (float)FarHoleRadius);
        }
    }

    /// <summary>Drop everything and rebuild around a new place (teleports).</summary>
    public void Reset()
    {
        foreach (var t in _tiles.Values) t.QueueFree();
        _tiles.Clear();
        _pending.Clear();
        _generation++;
        _centre = new WorldPos(double.NaN, 0, double.NaN);
    }

    private HashSet<TileKey> _wanted = new();
    private bool Wanted(TileKey k) => _wanted.Contains(k);

    private void Recentre(WorldPos centre)
    {
        _centre = centre;
        int gen = _generation;
        _wanted = DesiredTiles(centre);

        foreach (var key in new List<TileKey>(_tiles.Keys))
            if (!_wanted.Contains(key))
            {
                // keep the old tile until its replacement at the new LOD arrives (no holes while moving)
                bool replaced = false;
                foreach (var spacing in new[] { 4, 8, 16, 32 })
                    if (spacing != key.Spacing && _wanted.Contains(key with { Spacing = spacing }) && !_tiles.ContainsKey(key with { Spacing = spacing }))
                        replaced = true;
                if (!replaced) { _tiles[key].QueueFree(); _tiles.Remove(key); }
            }

        // nearest first
        var todo = new List<TileKey>();
        foreach (var key in _wanted)
            if (!_tiles.ContainsKey(key) && !_pending.Contains(key)) todo.Add(key);
        todo.Sort((a, b) => TileDistance(a, centre).CompareTo(TileDistance(b, centre)));
        foreach (var key in todo)
        {
            _pending.Add(key);
            var k = key;
            Task.Run(() => _ready.Enqueue((gen, k, BuildTile(k))));
        }

        if (_far is null && _farTask is null) _farTask = Task.Run(BuildFar);   // once, ever
    }

    private static double TileDistance(TileKey k, WorldPos c) =>
        new WorldPos((k.X + 0.5) * TileSize, 0, (k.Z + 0.5) * TileSize).HorizontalDistanceTo(c);

    private static HashSet<TileKey> DesiredTiles(WorldPos c)
    {
        var set = new HashSet<TileKey>();
        int r = (int)Math.Ceiling(DetailRadius / TileSize);
        long cx = (long)Math.Floor(c.X / TileSize), cz = (long)Math.Floor(c.Z / TileSize);
        for (long z = cz - r; z <= cz + r; z++)
        for (long x = cx - r; x <= cx + r; x++)
        {
            // distance from the focus to the nearest point of the tile
            double nx = Math.Clamp(c.X, x * TileSize, (x + 1) * TileSize), nz = Math.Clamp(c.Z, z * TileSize, (z + 1) * TileSize);
            double d = Math.Sqrt((nx - c.X) * (nx - c.X) + (nz - c.Z) * (nz - c.Z));
            if (d > DetailRadius - TileSize) continue;
            int spacing = d < 700 ? 4 : d < 1800 ? 8 : d < 3500 ? 16 : 32;
            set.Add(new TileKey(x, z, spacing));
        }
        return set;
    }

    // ------------------------------------------------------------------ mesh building (worker threads)

    private MeshData BuildTile(TileKey key)
    {
        double s = key.Spacing;
        int n = (int)(TileSize / s) + 1;
        return BuildGrid(key.X * TileSize, key.Z * TileSize, s, n, n, skirt: 3 + s * 1.5, hole: null);
    }

    private MeshData BuildFar()
    {
        const double margin = 8000;
        int n = (int)((WorldConst.WorldSize + 2 * margin) / FarSpacing) + 1;
        // hole where detailed tiles will be (shrunk so the rings overlap the far mesh a little)
        return BuildGrid(-margin, -margin, FarSpacing, n, n, skirt: 0, hole: null);
    }

    /// <summary>Grid of samples starting at world (x0, z0); vertices relative to that corner.</summary>
    private MeshData BuildGrid(double x0, double z0, double s, int nx, int nz, double skirt, (WorldPos C, double R)? hole)
    {
        // heights with a 1-sample border for normals
        int bw = nx + 2, bh = nz + 2;
        var h = new float[bw * bh];
        var samples = new TerrainSample[nx * nz];
        for (int j = 0; j < bh; j++)
        for (int i = 0; i < bw; i++)
        {
            double x = x0 + (i - 1) * s, z = z0 + (j - 1) * s;
            var ts = _terrain.Sample(x, z);
            h[j * bw + i] = (float)ts.Height;
            if (i >= 1 && j >= 1 && i <= nx && j <= nz) samples[(j - 1) * nx + (i - 1)] = ts;
        }

        bool hasSkirt = skirt > 0;
        int edge = hasSkirt ? 2 * (nx + nz) : 0;
        var data = new MeshData
        {
            Vertices = new Vector3[nx * nz + edge],
            Normals = new Vector3[nx * nz + edge],
            Splat0 = new byte[(nx * nz + edge) * 4],
            Splat1 = new byte[(nx * nz + edge) * 4],
        };
        Span<float> w = stackalloc float[WorldAtlas.RegionCount];
        Span<float> sw = stackalloc float[TerrainSurface.Count];
        for (int j = 0; j < nz; j++)
        for (int i = 0; i < nx; i++)
        {
            int v = j * nx + i, b = (j + 1) * bw + (i + 1);
            var nrm = new Vector3(h[b - 1] - h[b + 1], (float)(2 * s), h[b - bw] - h[b + bw]).Normalized();
            double x = x0 + i * s, z = z0 + j * s;
            data.Vertices[v] = new Vector3((float)(i * s), h[b], (float)(j * s));
            data.Normals[v] = nrm;
            _terrain.Atlas.RegionWeights(x, z, w);
            TerrainSurface.Weights(samples[v], nrm.Y, w, x, z, sw);
            for (int m = 0; m < 4; m++)
            {
                data.Splat0[v * 4 + m] = (byte)Math.Clamp(sw[m] * 255 + 0.5f, 0, 255);
                data.Splat1[v * 4 + m] = (byte)Math.Clamp(sw[m + 4] * 255 + 0.5f, 0, 255);
            }
        }

        var idx = new List<int>(6 * (nx - 1) * (nz - 1) + (hasSkirt ? 6 * edge : 0));
        for (int j = 0; j < nz - 1; j++)
        for (int i = 0; i < nx - 1; i++)
        {
            if (hole is { } ho)
            {
                double cx = x0 + (i + 0.5) * s - ho.C.X, cz = z0 + (j + 0.5) * s - ho.C.Z;
                if (cx * cx + cz * cz < ho.R * ho.R) continue;
            }
            int a = j * nx + i, b = a + 1, c = a + nx, d = c + 1;
            idx.Add(a); idx.Add(b); idx.Add(c);
            idx.Add(b); idx.Add(d); idx.Add(c);
        }

        if (hasSkirt)
        {
            // a curtain hanging down from every edge hides cracks between tiles of different LOD
            int k = nx * nz;
            void Curtain(int from, int step, int count, bool flip)
            {
                int start = k;
                for (int t = 0; t < count; t++)
                {
                    int src = from + t * step;
                    data.Vertices[k] = data.Vertices[src] - new Vector3(0, (float)skirt, 0);
                    data.Normals[k] = data.Normals[src];
                    Array.Copy(data.Splat0, src * 4, data.Splat0, k * 4, 4);
                    Array.Copy(data.Splat1, src * 4, data.Splat1, k * 4, 4);
                    k++;
                }
                for (int t = 0; t < count - 1; t++)
                {
                    int top0 = from + t * step, top1 = from + (t + 1) * step, bot0 = start + t, bot1 = start + t + 1;
                    if (flip) { idx.Add(top0); idx.Add(bot0); idx.Add(top1); idx.Add(top1); idx.Add(bot0); idx.Add(bot1); }
                    else { idx.Add(top0); idx.Add(top1); idx.Add(bot0); idx.Add(top1); idx.Add(bot1); idx.Add(bot0); }
                }
            }
            Curtain(0, 1, nx, false);                    // north edge
            Curtain((nz - 1) * nx, 1, nx, true);         // south edge
            Curtain(0, nx, nz, true);                    // west edge
            Curtain(nx - 1, nx, nz, false);              // east edge
        }
        data.Indices = idx.ToArray();
        data.Corner = new WorldPos(x0, 0, z0);
        return data;
    }

    private static ArrayMesh BuildMesh(MeshData d)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = d.Vertices;
        arrays[(int)Mesh.ArrayType.Normal] = d.Normals;
        arrays[(int)Mesh.ArrayType.Custom0] = d.Splat0;
        arrays[(int)Mesh.ArrayType.Custom1] = d.Splat1;
        arrays[(int)Mesh.ArrayType.Index] = d.Indices;
        var flags = (Mesh.ArrayFormat)(((long)Mesh.ArrayCustomFormat.Rgba8Unorm << (int)Mesh.ArrayFormat.FormatCustom0Shift)
                                     | ((long)Mesh.ArrayCustomFormat.Rgba8Unorm << (int)Mesh.ArrayFormat.FormatCustom1Shift));
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, flags);
        return mesh;
    }
}
