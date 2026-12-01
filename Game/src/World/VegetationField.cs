using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using JustBad.Core.World;
using JustBad.Terrain;

namespace JustBad.World;

/// <summary>
/// Vardessa's trees around the camera (D34; Baltic Drive's TreeField from Thornwake, on our placement): world-aligned
/// cells under the world root (so the floating origin carries them).
/// <list type="bullet">
/// <item>near cells (128 m): 3D trees, one MultiMesh per species, form and model. Close cells carry the detailed model
/// (shadows); the shaders hand over to the lighter model across a dithered band at <see cref="NearRange"/>. Shrubs
/// and ground plants only here, fading out at <see cref="ShrubRange"/>. Trunks get collision within ~150 m;</item>
/// <item>far cells (1024 m): the same trees as impostors (<see cref="VegetationImpostors"/>), out to
/// <see cref="ImpostorRange"/>, taking over from the 3D trees at <see cref="DetailRange"/>.</item>
/// </list>
/// Trees come from Core's <see cref="VegetationScatter"/> on worker threads: the same tree whichever cell asks.
/// </summary>
public sealed partial class VegetationField : Node3D
{
    private const double NearCell = 128, FarCell = 1024;
    // narrow hand-over bands: without temporal anti-aliasing the dither reads as a checkerboard ring (Tom's dump)
    private const float Fade = 10, LodBand = 6, CollisionRange = 150;
    private const int Stride = 16;   // floats per instance: transform 12 + custom 4 (x role, y shrub, z species)

    public float NearRange = 110, ShrubRange = 170, DetailRange = 450, ImpostorRange = 3000;
    public Node3D? Focus { get; set; }
    public int Pending => _jobs.Count;
    public int Missing { get; private set; }
    public long Instances3D { get; private set; }
    public long ImpostorInstances { get; private set; }
    public bool IsSettled => _impostors.Ready && _warmFrames >= 4 && Missing == 0 && _jobs.Count == 0;

    private readonly VegetationImpostors _impostors = new();
    private VegetationScatter _scatter = null!;
    private OriginService _origin = null!;
    private long _revision;
    private readonly Dictionary<(bool Far, long X, long Z), Cell> _cells = new();
    private readonly Dictionary<(bool Far, long X, long Z), (Task<CellData> Task, long Revision)> _jobs = new();
    private readonly HashSet<(bool Far, long X, long Z)> _desired = new();
    private readonly Dictionary<(int Species, int Form, int Lod), Mesh> _meshes = new();
    private readonly float[] _trunk = new float[VegetationScatter.Palette.Length], _height = new float[VegetationScatter.Palette.Length];
    // near and far cells have their own workers: a 1 km impostor cell takes ~0.1–0.5 s, and with one shared pool the
    // cells under the camera waited behind them — impostors handed over to 3D trees that weren't there yet, an empty
    // ring under the camera (Tom's dump)
    private readonly int _maxNearJobs = Math.Max(2, System.Environment.ProcessorCount / 4), _maxFarJobs = Math.Max(1, System.Environment.ProcessorCount / 6);

    private sealed class Cell { public required Node3D Node; public bool Near, Collide; public long Revision; public long Count; }

    private sealed class CellData
    {
        public (bool Far, long X, long Z) Key;
        public bool Near, Collide;
        public WorldPos Centre;
        public List<(int Species, int Form, int Lod, bool Shrub, float[] Buffer, int Count)> Batches = new();
        public float[]? Impostors;
        public int ImpostorCount;
        public long Trees;
        public List<Vector4>? Trunks;   // x, base y, z relative to the cell centre; w = radius
    }

    public VegetationField() { Name = "Vegetation"; }

    public override void _Ready()
    {
        _origin = OriginService.Instance;
        _scatter = new VegetationScatter(WorldData.Terrain);
        var palette = VegetationScatter.Palette;
        for (int s = 0; s < palette.Length; s++)
        {
            var sp = Vegetation.Get(palette[s]);
            for (int form = 0; form < 2; form++)
                for (int lod = 0; lod < 2; lod++)
                    _meshes[(s, form, lod)] = Vegetation.Mesh(sp, form == 0 ? "A" : "B", lod);
            _height[s] = sp.Height;
            // trunk radius from the height: a palm's slim, a kapok's stout; shrubs get none
            _trunk[s] = sp.Height < 4 ? 0 : Math.Clamp(0.1f + 0.014f * sp.Height, 0.15f, 0.8f);
        }
        _impostors.Bake(this);
        RenderingServer.GlobalShaderParameterSet("tree_ranges", new Vector4(DetailRange, ImpostorRange, Fade, 1));
        RenderingServer.GlobalShaderParameterSet("tree_lod", new Vector4(NearRange, LodBand, ShrubRange, 0));
    }

    public override void _ExitTree()
    {
        RenderingServer.GlobalShaderParameterSet("tree_ranges", new Vector4(0, 0, 1, 0));
        RenderingServer.GlobalShaderParameterSet("tree_ready_frame", new Vector4(0, 0, 128, 0));
    }

    // debug (D36): never build 3D cells — the impostors must then cover everything, right under the camera too
    private static readonly bool No3D = OS.GetCmdlineUserArgs().Contains("--no-3d-trees");

    /// <summary>Drop everything (teleports).</summary>
    public void Reset()
    {
        _revision++;
        foreach (var c in _cells.Values) { RemoveChild(c.Node); c.Node.QueueFree(); }
        _cells.Clear();
        _desired.Clear();
        Instances3D = ImpostorInstances = 0;
    }

    private static double Size(bool far) => far ? FarCell : NearCell;

    private static double Dist((bool Far, long X, long Z) k, double px, double pz)
    {
        double s = Size(k.Far), cx = (k.X + 0.5) * s, cz = (k.Z + 0.5) * s;
        double dx = Math.Max(0, Math.Abs(cx - px) - s / 2), dz = Math.Max(0, Math.Abs(cz - pz) - s / 2);
        return Math.Sqrt(dx * dx + dz * dz);
    }

    public override void _Process(double delta)
    {
        if (Focus is null) return;
        var cam = GetViewport().GetCamera3D();
        var camLocal = cam?.GlobalPosition ?? Focus.GlobalPosition;
        RenderingServer.GlobalShaderParameterSet("tree_camera", new Vector4(camLocal.X, camLocal.Y, camLocal.Z, 0));
        var focus = _origin.WorldPositionOf(Focus);
        double px = focus.X, pz = focus.Z;
        if (!_impostors.Ready) return;
        if (!Warm(cam)) return;
        UpdateReadyMap(px, pz);
        _desired.Clear();
        AddCells(false, px, pz, 0, DetailRange + Fade);
        AddCells(true, px, pz, DetailRange - Fade, ImpostorRange + Fade);

        var timer = Stopwatch.StartNew();
        foreach (var key in _jobs.Where(j => j.Value.Task.IsCompleted).Select(j => j.Key).OrderBy(k => Dist(k, px, pz)).ToList())
        {
            if (timer.Elapsed.TotalMilliseconds > 4) break;
            var (task, revision) = _jobs[key];
            _jobs.Remove(key);
            if (task.IsFaulted) { GD.PushError(task.Exception?.ToString() ?? "tree cell failed"); continue; }
            if (revision != _revision || !_desired.Contains(key)) continue;
            Commit(task.Result, revision);
        }

        double nearRange = Math.Max(ShrubRange, CollisionRange) + Fade + NearCell;
        var missing = _desired.Where(k => (k.Far || !No3D) && (!_cells.TryGetValue(k, out var c) || c.Revision != _revision
            || (!k.Far && !c.Near && Dist(k, px, pz) < nearRange - NearCell)
            || (!k.Far && !c.Collide && Dist(k, px, pz) < CollisionRange))).ToList();
        Missing = missing.Count;
        foreach (bool far in new[] { false, true })
        {
            int running = _jobs.Keys.Count(k => k.Far == far), max = far ? _maxFarJobs : _maxNearJobs;
            if (running >= max) continue;
            long rev = _revision;
            foreach (var key in missing.Where(k => k.Far == far && !_jobs.ContainsKey(k)).OrderBy(k => Dist(k, px, pz)).Take(max - running))
            {
                bool near = !key.Far && Dist(key, px, pz) < nearRange;
                // trunks only right around the player: every collision shape costs the physics step when it arrives
                bool collide = !key.Far && Dist(key, px, pz) < CollisionRange + NearCell * 0.5;
                var k = key;
                _jobs[key] = (Task.Run(() => Build(k, near, collide)), rev);
            }
        }

        // cells nobody wants any more go: at once when well outside their ring, the rest once nothing is missing (no
        // holes while the replacements stream in). Waiting for "nothing missing" alone let a fast flight pile up
        // 175 000 3D trees and 800 000 impostors behind the camera (Tom's dump)
        foreach (var key in _cells.Keys.Where(k => !_desired.Contains(k)
                     && (Missing == 0 || Dist(k, px, pz) > (k.Far ? ImpostorRange : DetailRange) + Size(k.Far))).ToList())
            {
                var c = _cells[key];
                if (key.Far) ImpostorInstances -= c.Count; else Instances3D -= c.Count;
                RemoveChild(c.Node); c.Node.QueueFree(); _cells.Remove(key);
            }
    }

    private void AddCells(bool far, double px, double pz, double inner, double outer)
    {
        double size = Size(far);
        long x0 = (long)Math.Floor((px - outer) / size), x1 = (long)Math.Floor((px + outer) / size);
        long z0 = (long)Math.Floor((pz - outer) / size), z1 = (long)Math.Floor((pz + outer) / size);
        for (long z = z0; z <= z1; z++)
            for (long x = x0; x <= x1; x++)
            {
                var key = (far, x, z);
                double cx = (x + 0.5) * size, cz = (z + 0.5) * size;
                double farthest = Math.Sqrt(Math.Pow(Math.Abs(cx - px) + size / 2, 2) + Math.Pow(Math.Abs(cz - pz) + size / 2, 2));
                if (Dist(key, px, pz) <= outer && farthest >= inner) _desired.Add(key);
            }
    }

    // which 128 m cells around the camera have their 3D trees in (D36): the impostors only step aside there, so a cell
    // whose 3D trees are still being built keeps its impostors — no hole under the camera at any speed
    private const int ReadyN = 16;
    private readonly byte[] _ready = new byte[ReadyN * ReadyN], _readyShown = new byte[ReadyN * ReadyN];
    private ImageTexture? _readyTex;
    private (long X, long Z) _readyOrigin = (long.MinValue, 0);

    private void UpdateReadyMap(double px, double pz)
    {
        long ox = (long)Math.Floor(px / NearCell) - ReadyN / 2, oz = (long)Math.Floor(pz / NearCell) - ReadyN / 2;
        for (int j = 0; j < ReadyN; j++)
            for (int i = 0; i < ReadyN; i++)
                _ready[j * ReadyN + i] = (byte)(_cells.TryGetValue((false, ox + i, oz + j), out var c) && c.Revision == _revision ? 255 : 0);
        bool moved = (ox, oz) != _readyOrigin;
        if (!moved && _readyTex is not null && _ready.AsSpan().SequenceEqual(_readyShown)) return;
        _ready.CopyTo(_readyShown, 0);
        _readyOrigin = (ox, oz);
        var img = Image.CreateFromData(ReadyN, ReadyN, false, Image.Format.R8, _ready);
        if (_readyTex is null)
        {
            _readyTex = ImageTexture.CreateFromImage(img);
            RenderingServer.GlobalShaderParameterSet("tree_ready", _readyTex);
        }
        else _readyTex.Update(img);
        // world x/z of the map's corner, the cell size, and "on"
        RenderingServer.GlobalShaderParameterSet("tree_ready_frame", new Vector4((float)(ox * NearCell), (float)(oz * NearCell), (float)NearCell, 1));
    }

    private Node3D? _warm;
    private int _warmFrames = -1;

    /// <summary>
    /// The first time a tree model and material is drawn as a MultiMesh, Godot prepares its GPU pipeline on the spot:
    /// 30–90 ms hitches mid-flight (D34). So every species, form and model — and the impostors — are drawn once at
    /// start-up, tiny, just in front of the camera, for a few frames. True when done.
    /// </summary>
    private bool Warm(Camera3D? cam)
    {
        if (_warmFrames >= 4) return true;
        if (cam is null || DisplayServer.GetName() == "headless") { _warmFrames = 4; return true; }
        if (_warm is null)
        {
            _warm = new Node3D { Name = "Warmup" };
            cam.AddChild(_warm);
            _warm.Position = new Vector3(0, 0, -3);
            foreach (var ((species, form, lod), mesh) in _meshes)
                foreach (var shrub in new[] { 0f, 1f })
                    _warm.AddChild(Single(mesh, lod == 0 ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off, null, shrub, species));
            _warm.AddChild(Single(_impostors.Quad, GeometryInstance3D.ShadowCastingSetting.Off, _impostors.Material, 0, 0));
            _warmFrames = 0;
            return false;
        }
        if (++_warmFrames < 4) return false;
        _warm.QueueFree();
        _warm = null;
        return true;
    }

    private static MultiMeshInstance3D Single(Mesh mesh, GeometryInstance3D.ShadowCastingSetting shadows, Material? material, float shrub, int species)
    {
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = 1 };
        var b = new float[Stride];
        Put(b, 0, new Transform3D(Basis.Identity.Scaled(Vector3.One * 0.001f), Vector3.Zero));
        b[13] = shrub; b[14] = species;
        multi.Buffer = b;
        return new MultiMeshInstance3D { Multimesh = multi, CastShadow = shadows, MaterialOverride = material };
    }

    /// <summary>Worker thread: the cell's trees and their instance buffers (positions relative to the cell centre).</summary>
    private CellData Build((bool Far, long X, long Z) key, bool near, bool collide)
    {
        double size = Size(key.Far), x0 = key.X * size, z0 = key.Z * size;
        // impostors stand for the big and mid layers; shrubs only near
        var trees = _scatter.In(x0, z0, size, big: true, mid: true, small: !key.Far && near);
        double cx = x0 + size / 2, cz = z0 + size / 2;
        var data = new CellData { Key = key, Near = near, Collide = collide, Trees = trees.Count, Centre = new WorldPos(cx, 0, cz) };
        Transform3D Xf(in VegetationScatter.Tree t) =>
            new(new Basis(Vector3.Up, t.Yaw).Scaled(Vector3.One * t.Scale), new Vector3((float)(t.X - cx), t.Y, (float)(t.Z - cz)));
        if (!key.Far)
        {
            if (collide)
            {
                data.Trunks = new List<Vector4>();
                foreach (var t in trees)
                    if (_trunk[t.Species] > 0 && t.Layer != VegetationScatter.Layer.Small)
                        data.Trunks.Add(new Vector4((float)(t.X - cx), t.Y, (float)(t.Z - cz), _trunk[t.Species] * t.Scale));
            }
            foreach (var group in trees.GroupBy(t => (t.Species, t.Form, Shrub: t.Layer == VegetationScatter.Layer.Small)))
            {
                var list = group.ToArray();
                foreach (int lod in near ? new[] { 0, 1 } : new[] { 1 })
                {
                    // hand-over role (vegetation_fade): 1 = detailed model, 2 = lighter model in a near cell, 0 = none
                    float role = lod == 0 ? 1 : near ? 2 : 0;
                    var buffer = new float[list.Length * Stride];
                    for (int i = 0; i < list.Length; i++)
                    {
                        Put(buffer, i * Stride, Xf(list[i]));
                        buffer[i * Stride + 12] = role;
                        buffer[i * Stride + 13] = group.Key.Shrub ? 1 : 0;
                        buffer[i * Stride + 14] = group.Key.Species;
                    }
                    data.Batches.Add((group.Key.Species, group.Key.Form, lod, group.Key.Shrub, buffer, list.Length));
                }
            }
        }
        else
        {
            data.Impostors = new float[trees.Count * Stride];
            for (int i = 0; i < trees.Count; i++)
            {
                Put(data.Impostors, i * Stride, Xf(trees[i]));
                data.Impostors[i * Stride + 14] = trees[i].Species;
            }
            data.ImpostorCount = trees.Count;
        }
        return data;
    }

    /// <summary>A transform in Godot's MultiMesh buffer layout (3×4, row-major).</summary>
    private static void Put(float[] b, int o, in Transform3D t)
    {
        b[o + 0] = t.Basis.X.X; b[o + 1] = t.Basis.Y.X; b[o + 2] = t.Basis.Z.X; b[o + 3] = t.Origin.X;
        b[o + 4] = t.Basis.X.Y; b[o + 5] = t.Basis.Y.Y; b[o + 6] = t.Basis.Z.Y; b[o + 7] = t.Origin.Y;
        b[o + 8] = t.Basis.X.Z; b[o + 9] = t.Basis.Y.Z; b[o + 10] = t.Basis.Z.Z; b[o + 11] = t.Origin.Z;
    }

    private readonly Dictionary<int, CylinderShape3D> _trunkShapes = new();
    private CylinderShape3D Trunk(float radius)
    {
        int k = Math.Clamp((int)MathF.Round(radius * 20f), 2, 20);   // shared shapes in 5 cm steps
        if (!_trunkShapes.TryGetValue(k, out var shape)) _trunkShapes[k] = shape = new CylinderShape3D { Radius = k / 20f, Height = 6f };
        return shape;
    }

    private static readonly bool Trace = OS.GetCmdlineUserArgs().Contains("--trace-trees");
    private static readonly bool NoCollision = OS.GetCmdlineUserArgs().Contains("--no-tree-collision");

    private void Commit(CellData data, long revision)
    {
        var sw = Trace ? Stopwatch.StartNew() : null;
        try { CommitInner(data, revision); }
        finally
        {
            if (sw is not null && sw.Elapsed.TotalMilliseconds > 3)
                GD.Print($"trees: commit {(data.Key.Far ? "far" : data.Near ? "near" : "mid")} {data.Key.X},{data.Key.Z} {data.Trees} trees, {data.Batches.Count} batches, {data.Trunks?.Count ?? 0} trunks: {sw.Elapsed.TotalMilliseconds:0.0} ms");
        }
    }

    private void CommitInner(CellData data, long revision)
    {
        var key = data.Key;
        if (_cells.Remove(key, out var old))
        {
            if (key.Far) ImpostorInstances -= old.Count; else Instances3D -= old.Count;
            RemoveChild(old.Node); old.Node.QueueFree();
        }
        double size = Size(key.Far);
        var node = new Node3D { Name = $"V{(key.Far ? "F" : "N")}{key.X}_{key.Z}" };
        AddChild(node);
        node.GlobalPosition = _origin.ToLocal(data.Centre);
        float diagonal = (float)(size * 0.5 * Math.Sqrt(2));
        float lodPad = Mathf.Sqrt(diagonal * diagonal + 40 * 40);
        foreach (var (species, form, lod, shrub, buffer, count) in data.Batches)
        {
            var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = _meshes[(species, form, lod)] };
            multi.InstanceCount = count;
            multi.Buffer = buffer;
            var mmi = new MultiMeshInstance3D { Multimesh = multi };
            if (lod == 0)
            {
                mmi.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
                mmi.VisibilityRangeEnd = NearRange + LodBand + lodPad;
            }
            else
            {
                mmi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                if (data.Near) mmi.VisibilityRangeBegin = Math.Max(0, NearRange - LodBand - lodPad);
                // no far cut-off for trees: Godot measures it in 3D from the camera, the hand-over to impostors is
                // measured along the ground, so from a little height the trees were cut before the impostors took over
                // — a ring with no trees (Tom). Streaming drops the cells beyond the hand-over anyway.
                if (shrub) mmi.VisibilityRangeEnd = ShrubRange + Fade + diagonal;
            }
            node.AddChild(mmi);
        }
        if (data.Impostors != null && data.ImpostorCount > 0)
        {
            var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = _impostors.Quad };
            multi.InstanceCount = data.ImpostorCount;
            multi.Buffer = data.Impostors;
            node.AddChild(new MultiMeshInstance3D
            {
                Multimesh = multi, MaterialOverride = _impostors.Material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = ImpostorRange + Fade + diagonal,
            });
        }
        if (data.Trunks is { Count: > 0 } trunks && !NoCollision)
        {
            var body = new StaticBody3D { Name = "Trunks" };
            foreach (var t in trunks)
                body.AddChild(new CollisionShape3D { Shape = Trunk(t.W), Position = new Vector3(t.X, t.Y + 3f, t.Z) });
            node.AddChild(body);
        }
        _cells[key] = new Cell { Node = node, Near = data.Near, Collide = data.Collide, Revision = revision, Count = data.Trees };
        if (key.Far) ImpostorInstances += data.Trees; else Instances3D += data.Trees;
    }
}
