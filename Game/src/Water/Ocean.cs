using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using JustBad.Core.Terrain;
using JustBad.Core.Water;
using JustBad.Core.World;
using JustBad.Terrain;
using JustBad.World;

namespace JustBad.Water;

/// <summary>
/// The sea around the camera (M1.5): one wave-displaced mesh that follows the camera, fed every frame with the
/// wave numbers and pre-reduced phases from Core's <see cref="OceanWaves"/>; a depth field around the camera so
/// waves calm down and break in shallows; underwater fog; and buoyancy for registered floaters, computed from the
/// SAME wave sum so floating things sit on the visible surface. Must be a child of WorldRoot.
/// </summary>
public partial class Ocean : Node3D
{
    public static Ocean? Instance { get; private set; }

    private const int GridN = 512;
    private const double GridNear = 17.2;    // grid: x = GridNear·(e^(GridGrowth·|u|) − 1), u ∈ [−1, 1]
    private static readonly double GridGrowth = SolveGrowth();
    private const double GridRadius = 30_000;
    private const int FieldN = 256;
    private const double FieldSize = 4096;

    private OriginService _origin = null!;
    private MeshInstance3D _mesh = null!;
    private ShaderMaterial _material = null!;
    private OceanWaves _waves = null!;
    private OceanFft? _fft;                  // the FFT sea (D27); null without compute shaders → Gerstner fallback
    private double _windAngle = 0.6;
    private double _time;

    /// <summary>The FFT sea, or null on the Gerstner fallback (labs read its foam statistics).</summary>
    public OceanFft? Fft => _fft;
    private readonly float[] _phases = new float[OceanWaves.Count];

    private WorldPos _fieldCorner = new(double.NaN, 0, double.NaN);
    private Task<(WorldPos Corner, float[] Depth)>? _fieldTask;

    private readonly List<Floater> _floaters = new();

    /// <summary>Camera the sea follows.</summary>
    public Camera3D? Camera { get; set; }
    public SeaConditions Conditions => _waves.Conditions;
    public double Time => _time;
    public bool CameraUnderwater { get; private set; }

    private sealed record Floater(RigidBody3D Body, Vector3 HalfExtents, float Density);

    /// <summary>Share of the fold budget used for horizontal Gerstner motion (Core test checks crests never loop).</summary>
    public const double Choppiness = 0.95;

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    public override void _Ready()
    {
        _origin = OriginService.Instance;
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/ocean.gdshader") };
        var rippleNoise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Frequency = 0.03f, FractalOctaves = 3, Seed = 7 };
        _material.SetShaderParameter("ripples", new NoiseTexture2D { Width = 512, Height = 512, Seamless = true, AsNormalMap = true, BumpStrength = 6, Noise = rippleNoise, GenerateMipmaps = true });
        var foamNoise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Cellular, Frequency = 0.05f, Seed = 11 };
        _material.SetShaderParameter("foam_noise", new NoiseTexture2D { Width = 256, Height = 256, Seamless = true, Noise = foamNoise, GenerateMipmaps = true });
        // vertex spacing at distance d ≈ grid_spacing.x · (d + grid_spacing.y): the shader drops waves the mesh can't carry
        _material.SetShaderParameter("grid_spacing", new Vector2((float)(GridGrowth * 2.0 / (GridN - 1)), (float)GridNear));
        _mesh = new MeshInstance3D { Name = "OceanSurface", Mesh = BuildGrid(), MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_mesh);
        SetConditions(new SeaConditions(0.6, 0.85));
        // --gerstner-sea: the fallback sea, for A/B comparisons and benchmarks
        _fft = OS.GetCmdlineUserArgs().Contains("--gerstner-sea") ? null : OceanFft.Create();
        if (_fft is not null)
        {
            _material.SetShaderParameter("fft_on", true);
            _material.SetShaderParameter("fft_disp", _fft.Displacement);
            _material.SetShaderParameter("fft_deriv", _fft.Derivatives);
            _material.SetShaderParameter("fft_size", new Vector3((float)OceanSpectrum.Sizes[0], (float)OceanSpectrum.Sizes[1], (float)OceanSpectrum.Sizes[2]));
        }
        SetSeaState(0.35, _windAngle);   // (the weather sets the real one before the first frame is drawn)
    }

    public void SetConditions(SeaConditions c)
    {
        _waves = new OceanWaves(c, choppiness: Choppiness);   // sharper crests than the Core default (D26)
        var geom = new Vector4[OceanWaves.Count];
        var q = new float[OceanWaves.Count];
        for (int i = 0; i < OceanWaves.Count; i++)
        {
            geom[i] = new Vector4((float)_waves.DirX[i], (float)_waves.DirZ[i], (float)_waves.K[i], (float)_waves.Amplitude[i]);
            q[i] = (float)_waves.Steepness[i];
        }
        _material.SetShaderParameter("wave_geom", geom);
        _material.SetShaderParameter("wave_q", q);
        _material.SetShaderParameter("significant_height", (float)c.SignificantHeight);
    }

    // ------------------------------------------------------------------ queries

    /// <summary>Water surface height above sea level at a world point, now (waves calmed by the real depth).</summary>
    public double SurfaceHeight(double x, double z) => SurfaceHeight(x, z, _time, Math.Max(-Ground.HeightAt(x, z), 0));

    private double SurfaceHeight(double x, double z, double time, double depth)
    {
        if (_fft is { Ready: true })
        {
            double w = Math.Clamp((depth - 0.5) / 13.5, 0, 1);   // the shader's smoothstep(0.5, 14, depth) on the long waves
            return _fft.Height(x, z, time) * w * w * (3 - 2 * w);
        }
        return _waves.HeightAt(x, z, time, depth);
    }

    public void AddFloater(RigidBody3D body, Vector3 size, float density = 500) => _floaters.Add(new Floater(body, size / 2, density));

    // ------------------------------------------------------------------ per frame

    public override void _PhysicsProcess(double delta)
    {
        _time += delta;
        _floaters.RemoveAll(f => !IsInstanceValid(f.Body));
        foreach (var f in _floaters) ApplyBuoyancy(f, (float)delta);
    }

    public override void _Process(double delta)
    {
        if (Camera is null) return;
        var cam = Camera.GlobalPosition;
        _mesh.GlobalPosition = new Vector3(Mathf.Snapped(cam.X, 8f), 0, Mathf.Snapped(cam.Z, 8f));

        if (_fft is not null)
        {
            _fft.Update(_time);
            var ox = new Vector3(); var oz = new Vector3();
            for (int c = 0; c < 3; c++) { var (x, z) = OceanSpectrum.TileOffset(c, _origin.Origin.X, _origin.Origin.Z); ox[c] = (float)x; oz[c] = (float)z; }
            _material.SetShaderParameter("fft_offset_x", ox);
            _material.SetShaderParameter("fft_offset_z", oz);
        }
        else
        {
            _waves.GpuPhases(_time, _origin.Origin.X, _origin.Origin.Z, _phases);
            _material.SetShaderParameter("wave_phase", _phases);
        }
        _material.SetShaderParameter("ocean_time", (float)(_time % 10_000));

        UpdateDepthField();
        UpdateUnderwater();
    }

    private void UpdateDepthField()
    {
        var camWorld = _origin.WorldPositionOf(Camera!);
        if (_fieldTask is { IsCompleted: true })
        {
            var (corner, depth) = _fieldTask.Result;
            _fieldTask = null;
            var bytes = new byte[depth.Length * 4];
            Buffer.BlockCopy(depth, 0, bytes, 0, bytes.Length);
            var img = Image.CreateFromData(FieldN, FieldN, false, Image.Format.Rf, bytes);
            _material.SetShaderParameter("depth_field", ImageTexture.CreateFromImage(img));
            _fieldCorner = corner;
        }
        bool far = double.IsNaN(_fieldCorner.X) ||
                   Math.Abs(camWorld.X - (_fieldCorner.X + FieldSize / 2)) > FieldSize / 4 ||
                   Math.Abs(camWorld.Z - (_fieldCorner.Z + FieldSize / 2)) > FieldSize / 4;
        if (far && _fieldTask is null)
        {
            var corner = new WorldPos(Math.Floor((camWorld.X - FieldSize / 2) / 64) * 64, 0, Math.Floor((camWorld.Z - FieldSize / 2) / 64) * 64);
            _fieldTask = Task.Run(() => (corner, BakeDepth(corner)));
        }
        if (!double.IsNaN(_fieldCorner.X))
        {
            var local = _origin.ToLocalUnchecked(_fieldCorner);
            _material.SetShaderParameter("field_origin", new Vector2(local.X, local.Z));
            _material.SetShaderParameter("field_size", (float)FieldSize);
        }
    }

    private static float[] BakeDepth(WorldPos corner)
    {
        var d = new float[FieldN * FieldN];
        double step = FieldSize / FieldN;
        Parallel.For(0, FieldN, j =>
        {
            for (int i = 0; i < FieldN; i++)
                d[j * FieldN + i] = (float)Math.Max(-Ground.HeightAt(corner.X + (i + 0.5) * step, corner.Z + (j + 0.5) * step), 0);
        });
        return d;
    }

    private void UpdateUnderwater()
    {
        var w = _origin.WorldPositionOf(Camera!);
        CameraUnderwater = w.Y < SurfaceHeight(w.X, w.Z) - 0.05;   // Atmosphere switches the fog
    }

    /// <summary>Weather input: sea state and the heading the wind blows towards. FFT sea: rebuilt on a worker thread
    /// and faded in; Gerstner fallback: the wave heights are scaled smoothly (no rebuild, no pop).</summary>
    public void SetSeaState(double seaState, double windAngle = double.NaN)
    {
        if (!double.IsNaN(windAngle)) _windAngle = windAngle;
        if (_fft is not null)
        {
            _fft.Configure(seaState, _windAngle);
            _material.SetShaderParameter("significant_height", (float)new SeaConditions(0, _fft.Ready ? _fft.SeaState : seaState).SignificantHeight);
            _material.SetShaderParameter("amplitude_scale", 1f);
            return;
        }
        const double reference = 0.85;   // the wave set is built for this; scaling stays within its fold budget
        double scale = new SeaConditions(0, seaState).SignificantHeight / new SeaConditions(0, reference).SignificantHeight;
        scale = Math.Clamp(scale, 0.05, 1.15);
        if (Math.Abs(scale - _waves.AmplitudeScale) < 0.002) return;
        _waves.AmplitudeScale = scale;
        _material.SetShaderParameter("amplitude_scale", (float)scale);
    }

    public double SignificantHeight => _fft is { Ready: true } ? new SeaConditions(0, _fft.SeaState).SignificantHeight
        : _waves.Conditions.SignificantHeight * _waves.AmplitudeScale;

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) { _fft?.Dispose(); _fft = null; }
    }

    // ------------------------------------------------------------------ buoyancy

    private static readonly Vector3[] Corners =
    {
        new(-1, -1, -1), new(1, -1, -1), new(-1, -1, 1), new(1, -1, 1),
        new(-1, 1, -1), new(1, 1, -1), new(-1, 1, 1), new(1, 1, 1), new(0, 0, 0),
    };

    private void ApplyBuoyancy(Floater f, float dt)
    {
        var b = f.Body;
        if (b.Freeze) return;
        var xf = b.GlobalTransform;
        float volume = 8 * f.HalfExtents.X * f.HalfExtents.Y * f.HalfExtents.Z;
        float perPoint = 1000f * 9.81f * volume / Corners.Length;     // full submersion share of each sample point
        float height = 2 * f.HalfExtents.Y;
        foreach (var c in Corners)
        {
            var local = c * f.HalfExtents;
            var p = xf * local;
            var w = _origin.ToWorld(p);
            double depth = Math.Max(-Ground.HeightAt(w.X, w.Z), 0);
            double water = SurfaceHeight(w.X, w.Z, _time, depth);
            float sub = Mathf.Clamp((float)(water - w.Y) / height + 0.5f, 0, 1);
            if (sub <= 0) continue;
            // drag acts on the velocity relative to the water: the surface's own rise and fall (dη/dt) moves the
            // water with it, so a floater rides big waves instead of being held back by them (D27)
            float rise = (float)((SurfaceHeight(w.X, w.Z, _time + 0.05, depth) - water) / 0.05);
            var offset = p - xf.Origin;
            var vel = b.LinearVelocity + b.AngularVelocity.Cross(offset) - Vector3.Up * rise;
            // lift + water drag; the drag is about half-critical for a bobbing crate (radiation damping and added
            // mass of a real box): at 1.2/s a crate resonated with the chop and bounced clear of the surface
            var force = Vector3.Up * perPoint * sub - vel * (b.Mass / Corners.Length) * 4.0f * sub;
            b.ApplyForce(force, offset);
        }
    }

    // ------------------------------------------------------------------ mesh

    /// <summary>Growth rate so the logarithmic grid reaches GridRadius at its edge.</summary>
    private static double SolveGrowth()
    {
        double lo = 0.1, hi = 20;
        for (int i = 0; i < 60; i++) { double m = (lo + hi) / 2; if (GridNear * (Math.Exp(m) - 1) < GridRadius) lo = m; else hi = m; }
        return lo;
    }

    /// <summary>A grid with spacing growing in proportion to distance (constant angular resolution): ~0.5 m under
    /// the camera, ~1.4 m at 30 m, ~3.4 m at 100 m, ~0.9 km 30 km out. (The old cubic grid was already 12 m coarse
    /// at 100 m, so short waves were drawn on too few vertices and smeared into blobs.)</summary>
    private static ArrayMesh BuildGrid()
    {
        static float Map(double u) => (float)(Math.Sign(u) * GridNear * (Math.Exp(GridGrowth * Math.Abs(u)) - 1));
        var verts = new Vector3[GridN * GridN];
        for (int j = 0; j < GridN; j++)
        for (int i = 0; i < GridN; i++)
            verts[j * GridN + i] = new Vector3(Map(i / (GridN - 1.0) * 2 - 1), 0, Map(j / (GridN - 1.0) * 2 - 1));
        var idx = new int[(GridN - 1) * (GridN - 1) * 6];
        int k = 0;
        for (int j = 0; j < GridN - 1; j++)
        for (int i = 0; i < GridN - 1; i++)
        {
            int p = j * GridN + i;
            idx[k++] = p; idx[k++] = p + 1; idx[k++] = p + GridN;
            idx[k++] = p + 1; idx[k++] = p + GridN + 1; idx[k++] = p + GridN;
        }
        var normals = new Vector3[verts.Length];
        Array.Fill(normals, Vector3.Up);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Index] = idx;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.CustomAabb = new Aabb(new Vector3(-(float)GridRadius, -30, -(float)GridRadius), new Vector3(2 * (float)GridRadius, 60, 2 * (float)GridRadius));
        return mesh;
    }
}
