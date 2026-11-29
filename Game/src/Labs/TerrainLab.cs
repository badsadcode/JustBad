using System;
using System.Linq;
using Godot;
using JustBad.Core.Atlas;
using JustBad.Core.Terrain;
using JustBad.Core.World;
using JustBad.Terrain;
using JustBad.World;

namespace JustBad.Labs;

/// <summary>
/// M1.3 lab: fly over Vardessa as generated from the atlas. Placeholder colours and sea; the point is the shape.
/// Keys 1–7 jump to viewpoints, F1 toggles the HUD, Esc returns to the launcher.
/// Command line (with --lab=terrain):
///   --overview=file.png   write a 1024² shaded map of the whole archipelago and quit (works headless)
///   --capture=dir         visit every viewpoint, save view_N.png into dir and quit (needs a window)
/// </summary>
public partial class TerrainLab : Node3D
{
    private sealed record View(string Name, double EyeXKm, double EyeZKm, double EyeAlt, double AtXKm, double AtZKm, double AtAlt);

    private static readonly View[] Views =
    {
        new("The Forgotten Keys: slice island",      43.2, 63.0, 420, 44.3, 59.4, 20),
        new("Keys at sea level",                     45.2, 62.4, 6,   44.3, 59.6, 25),
        new("Mount Caldera",                         33.6, 18.6, 1500, 30.1, 14.4, 2150),
        new("Port Aurora and the airport",           48.5, 33.0, 420, 45.5, 27.5, 10),
        new("Red Basin pit",                         11.2, 34.6, 1150, 9.4, 32.5, -100),
        new("Saint Orlan bay",                       51.5, 51.0, 160, 51.0, 46.8, 8),
        new("Northern Reach coast",                  3.0, 1.5, 350, 9.0, 9.0, 150),
    };

    private OriginService _origin = null!;
    private Node3D _world = null!;
    private FlyCamera _camera = null!;
    private TerrainField _terrain = null!;
    private MeshInstance3D _sea = null!;
    private Label? _hud;
    private string? _captureDir;
    private int _captureIndex = -1, _captureWait;
    private string _viewName = "";

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        string? overview = args.FirstOrDefault(a => a.StartsWith("--overview="))?["--overview=".Length..];
        if (overview is not null)
        {
            WriteOverview(overview);
            GetTree().Quit();
            return;
        }
        _captureDir = args.FirstOrDefault(a => a.StartsWith("--capture="))?["--capture=".Length..];

        _origin = OriginService.Instance;
        _world = new Node3D { Name = "World" };
        AddChild(_world);
        _origin.WorldRoot = _world;
        _origin.AutoRebase = true;

        BuildEnvironment();
        _camera = new FlyCamera { Name = "Camera" };
        _world.AddChild(_camera);
        _origin.Focus = _camera;

        _terrain = new TerrainField { Name = "Terrain", Focus = _camera };
        _world.AddChild(_terrain);

        var seaMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/sea_placeholder.gdshader") };
        _sea = new MeshInstance3D
        {
            Name = "Sea", Mesh = new PlaneMesh { Size = new Vector2(200_000, 200_000) }, MaterialOverride = seaMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _world.AddChild(_sea);

        BuildHud();
        GoTo(0);
        if (_captureDir is not null) { DirAccess.MakeDirRecursiveAbsolute(_captureDir); _captureIndex = 0; }
    }

    public override void _ExitTree()
    {
        if (_origin is null) return;
        if (_origin.WorldRoot == _world) _origin.WorldRoot = null;
        if (_origin.Focus == _camera) _origin.Focus = null;
    }

    private void BuildEnvironment()
    {
        var skyMat = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.22f, 0.45f, 0.78f), SkyHorizonColor = new Color(0.70f, 0.80f, 0.90f),
            GroundHorizonColor = new Color(0.70f, 0.80f, 0.90f), GroundBottomColor = new Color(0.10f, 0.25f, 0.35f),
            SunAngleMax = 20,
        };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky, Sky = new Sky { SkyMaterial = skyMat },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky, AmbientLightSkyContribution = 0.8f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            SsaoEnabled = true,
            FogEnabled = true, FogLightColor = new Color(0.68f, 0.78f, 0.88f), FogDensity = 0.000045f,
            FogAerialPerspective = 0.6f, FogSkyAffect = 0.0f,
        };
        AddChild(new WorldEnvironment { Environment = env });
        var sun = new DirectionalLight3D
        {
            ShadowEnabled = true, RotationDegrees = new Vector3(-38, -130, 0), LightEnergy = 1.15f,
            DirectionalShadowMaxDistance = 2500,
        };
        _world.AddChild(sun);
    }

    private void BuildHud()
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(18, 14) };
        _hud.AddThemeFontSizeOverride("font_size", 18);
        _hud.AddThemeColorOverride("font_outline_color", Colors.Black);
        _hud.AddThemeConstantOverride("outline_size", 6);
        layer.AddChild(_hud);
    }

    private void GoTo(int i)
    {
        var v = Views[i];
        _viewName = v.Name;
        var eye = WorldPos.FromKm(v.EyeXKm, v.EyeZKm);
        double ground = Math.Max(WorldData.Terrain.Height(eye.X, eye.Z), 0);
        eye = eye with { Y = Math.Max(v.EyeAlt, ground + 2) };
        _origin.MoveTo(eye);
        _terrain.Reset();
        _origin.Place(_camera, eye);
        var at = WorldPos.FromKm(v.AtXKm, v.AtZKm, v.AtAlt);
        _camera.LookAtPoint(_origin.ToLocalUnchecked(at));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } k) return;
        if (k.Keycode >= Key.Key1 && k.Keycode < Key.Key1 + Views.Length) GoTo((int)(k.Keycode - Key.Key1));
        if (k.Keycode == Key.F1 && _hud is not null) _hud.Visible = !_hud.Visible;
        if (k.Keycode == Key.Escape) GetTree().ChangeSceneToFile("res://scenes/Boot.tscn");
    }

    public override void _Process(double delta)
    {
        // sea plane follows the camera (snapped, so the ripple pattern never slides)
        var cam = _camera.GlobalPosition;
        _sea.GlobalPosition = new Vector3(Mathf.Snapped(cam.X, 64), 0, Mathf.Snapped(cam.Z, 64));

        if (_captureIndex >= 0) Capture();

        if (_hud is null || !_hud.Visible) return;
        var w = _origin.WorldPositionOf(_camera);
        var s = WorldData.Terrain.Sample(w.X, w.Z);
        _hud.Text =
            $"TERRAIN LAB — {_viewName}   (1–{Views.Length} viewpoints, right mouse look, WASD/QE, Shift fast, wheel speed, F1 HUD)\n" +
            $"position {w.X / 1000:0.000} km E, {w.Z / 1000:0.000} km S   altitude {w.Y:0} m   ground {s.Height:0.0} m   {s.Region}\n" +
            $"speed {_camera.Speed:0} m/s   tiles {_terrain.TileCount} (+{_terrain.PendingCount} building)   origin {_origin.Origin} rebases {_origin.RebaseCount}   fps {Engine.GetFramesPerSecond():0}";
    }

    private void Capture()
    {
        if (!_terrain.IsSettled) { _captureWait = 0; return; }
        if (++_captureWait < 45) return;   // let shadows, SSAO and the far mesh settle
        string file = $"{_captureDir}/view_{_captureIndex + 1}.png";
        GetViewport().GetTexture().GetImage().SavePng(file);
        GD.Print($"TerrainLab: captured {file} ({Views[_captureIndex].Name})");
        _captureIndex++;
        _captureWait = 0;
        if (_captureIndex >= Views.Length) { GetTree().Quit(); return; }
        GoTo(_captureIndex);
    }

    // ------------------------------------------------------------------ overview map

    private static void WriteOverview(string file)
    {
        const int n = 1024;
        double cell = WorldConst.WorldSize / n;
        var terrain = WorldData.Terrain;
        var heights = new double[(n + 1) * (n + 1)];
        var samples = new TerrainSample[n * n];
        System.Threading.Tasks.Parallel.For(0, n + 1, j =>
        {
            for (int i = 0; i <= n; i++)
            {
                var s = terrain.Sample((i + 0.5) * cell, (j + 0.5) * cell);
                heights[j * (n + 1) + i] = s.Height;
                if (i < n && j < n) samples[j * n + i] = s;
            }
        });
        var bytes = new byte[n * n * 3];
        System.Threading.Tasks.Parallel.For(0, n, j =>
        {
            Span<float> w = stackalloc float[WorldAtlas.RegionCount];
            for (int i = 0; i < n; i++)
            {
                double h = heights[j * (n + 1) + i];
                double dx = heights[j * (n + 1) + i + 1] - h, dz = heights[(j + 1) * (n + 1) + i] - h;
                var nrm = new Vector3((float)-dx, (float)cell, (float)-dz).Normalized();
                double x = (i + 0.5) * cell, z = (j + 0.5) * cell;
                terrain.Atlas.RegionWeights(x, z, w);
                Color c;
                if (h < 0)
                {
                    float d = (float)Math.Clamp(-h / 60.0, 0, 1);
                    c = new Color(0.16f, 0.78f, 0.74f).Lerp(new Color(0.03f, 0.30f, 0.45f), MathF.Sqrt(d))
                        .Lerp(new Color(0.02f, 0.10f, 0.20f), (float)Math.Clamp(-h / 400.0, 0, 1));
                }
                else
                {
                    c = TerrainPalette.For(samples[j * n + i], nrm.Y, w, x, z);
                    float shade = Math.Clamp(0.55f + 1.6f * nrm.Dot(new Vector3(-0.6f, 0.65f, -0.45f).Normalized()) - 0.9f, 0.35f, 1.25f);
                    c = new Color(c.R * shade, c.G * shade, c.B * shade);
                }
                int o = (j * n + i) * 3;
                bytes[o] = (byte)Math.Clamp(c.R * 255, 0, 255);
                bytes[o + 1] = (byte)Math.Clamp(c.G * 255, 0, 255);
                bytes[o + 2] = (byte)Math.Clamp(c.B * 255, 0, 255);
            }
        });
        Image.CreateFromData(n, n, false, Image.Format.Rgb8, bytes).SavePng(file);
        GD.Print($"TerrainLab: overview written to {file}");
    }
}
