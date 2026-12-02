using System;
using System.Linq;
using Godot;
using JustBad.Core.Atlas;
using JustBad.Core.Terrain;
using JustBad.Core.World;
using JustBad.Terrain;
using JustBad.Climate;
using JustBad.Water;
using JustBad.World;
using JustBad.Player;

namespace JustBad.Labs;

/// <summary>
/// M1.3 lab: fly over Vardessa as generated from the atlas. Placeholder colours and sea; the point is the shape.
/// Keys 1–7 jump to viewpoints, C drops a crate, V drops a car-sized block, X clears them, F1 toggles the HUD,
/// Esc returns to the launcher.
/// Command line (with --lab=terrain):
///   --overview=file.png   write a 1024² shaded map of the whole archipelago and quit (works headless)
///   --capture=dir         visit every viewpoint, save view_N.png into dir and quit (needs a window)
///   --bake-far-map        headless: paint the far map (Game/world/far, D35) and quit
///   --collision-test      headless: drop 25 crates on the slice island, check they rest on the ground, quit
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
        new("On foot: slice island hillside",        44.05, 59.62, 0, 44.6, 59.25, 30),
        new("Open sea, looking at the Keys",         41.0, 62.6, 5, 44.3, 59.4, 2),
        new("Underwater off the Keys",               41.0, 62.6, -3, 42.0, 61.9, -6),
        new("Shallow lagoon, Saint Orlan reef",      52.19, 48.05, 5, 52.19, 48.025, -3),
        new("On the beach, looking out to sea",      52.19, 47.828, 0, 52.19, 48.4, 0),
        new("High over the open sea",                38.0, 64.0, 2000, 41.5, 61.0, 0),
        new("Looking up at the clouds",              41.0, 62.6, 5, 44.0, 57.0, 1400),
        new("Keys at sea level, facing west",        45.2, 62.4, 6,   38.0, 62.6, 0),
        new("Low over the slice island forest",      44.05, 59.62, 95, 44.40, 59.38, 20),
        new("On foot in the Green Spine jungle",     21.13, 14.13, 0, 21.40, 14.30, 30),
    };

    private OriginService _origin = null!;
    private Node3D _world = null!;
    private FlyCamera _camera = null!;
    private TerrainField? _terrain;
    private VegetationField? _vegetation;
    private GroundCover? _cover;
    private Walker? _walker;   // Adrian on foot (M2, D39): F toggles
    private TerrainCollision _collision = null!;
    private readonly System.Collections.Generic.List<RigidBody3D> _crates = new();
    private bool _collisionTest;
    private double _testTime;
    private double[] _floatSum = Array.Empty<double>(), _floatMax = Array.Empty<double>();
    private int _floatSamples;
    private Ocean? _ocean;
    private Atmosphere _atmosphere = null!;
    private bool _floatTest;
    private Label? _hud;
    private DebugOverlay? _overlay;
    private BenchmarkFlight? _benchmark;

    /// <summary>Set by the launcher's "Benchmark flight" entry (the scene has no command line then).</summary>
    public static bool BenchmarkRequested { get; set; }
    /// <summary>Set by the launcher's "Play as Adrian" entry: start on foot on the slice island hillside (view 8).</summary>
    public static bool OnFootRequested { get; set; }

    private System.Collections.Generic.IEnumerable<string> OverlayLines()
    {
        yield return $"terrain tiles {_terrain?.TileCount} (+{_terrain?.PendingCount})   collision {_collision.TileCount}";
        if (_vegetation is not null)
            yield return $"ground cover {(_cover?.On == true ? $"{_cover.Instances} clumps" : "off")} [G]   trees 3D {_vegetation.Instances3D}   impostors {_vegetation.ImpostorInstances}   cells pending {_vegetation.Pending} (missing {_vegetation.Missing})";
        yield return $"origin rebases {_origin.RebaseCount}   render scale {GetViewport().Scaling3DScale:0.00}   {GraphicsSettings.Current.Name}";
        if (_benchmark is not null) yield return $"BENCHMARK: {_benchmark.Status}";
    }
    private string? _captureDir;
    private int _captureIndex = -1, _captureWait;
    private string _viewName = "";
    private int _captureOnly = -1;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Contains("--bake-far-map")) { FarMap.Bake(); GetTree().Quit(); return; }   // D35
        string? overview = args.FirstOrDefault(a => a.StartsWith("--overview="))?["--overview=".Length..];
        if (overview is not null)
        {
            WriteOverview(overview);
            GetTree().Quit();
            return;
        }
        _captureDir = args.FirstOrDefault(a => a.StartsWith("--capture="))?["--capture=".Length..];
        string? only = args.FirstOrDefault(a => a.StartsWith("--only="))?["--only=".Length..];
        if (only is not null) _captureOnly = int.Parse(only) - 1;
        _collisionTest = args.Contains("--collision-test");
        _floatTest = args.Contains("--float-test");
        _walkTest = args.Contains("--walk-test");
        string? bench = args.FirstOrDefault(a => a == "--benchmark" || a.StartsWith("--benchmark="));
        bool benchmark = bench is not null || BenchmarkRequested;
        BenchmarkRequested = false;
        string? scale = args.FirstOrDefault(a => a.StartsWith("--render-scale="))?["--render-scale=".Length..];
        // through GraphicsSettings, so the preset applied later doesn't overwrite it (the first "1440p" run did)
        if (scale is not null) GraphicsSettings.RenderScaleOverride = float.Parse(scale, System.Globalization.CultureInfo.InvariantCulture);

        _origin = OriginService.Instance;
        _world = new Node3D { Name = "World" };
        AddChild(_world);
        _origin.WorldRoot = _world;
        _origin.AutoRebase = true;

        BuildEnvironment();
        _camera = new FlyCamera { Name = "Camera" };
        _world.AddChild(_camera);
        _origin.Focus = _camera;
        _atmosphere.Camera = _camera;

        _collision = new TerrainCollision { Name = "TerrainCollision" };
        AddChild(_collision);
        _collision.AddObserver(_camera);
        if (_collisionTest) { StartCollisionTest(); return; }
        if (_floatTest) { BuildOcean(); StartFloatTest(); return; }
        if (_walkTest) { BuildOcean(); StartWalkTest(); return; }

        _terrain = new TerrainField { Name = "Terrain", Focus = _camera };
        _world.AddChild(_terrain);
        if (!args.Contains("--no-trees"))
        {
            _vegetation = new VegetationField { Focus = _camera };   // the trees (D34)
            _world.AddChild(_vegetation);
            _cover = new GroundCover { Focus = _camera };            // grass and ferns near the camera (D37)
            _world.AddChild(_cover);
        }

        BuildOcean();

        BuildHud();
        _overlay = new DebugOverlay { Name = "DebugOverlay", Extra = OverlayLines };
        AddChild(_overlay);
        if (benchmark)
        {
            _atmosphere.GameHours = 11; _atmosphere.ClockPaused = true;
            _atmosphere.Weather.Forced = Core.Sky.WeatherKind.Fair;   // same sky every run: comparable numbers
            string? speed = args.FirstOrDefault(a => a.StartsWith("--speed="))?["--speed=".Length..];
            string? csv = bench is { Length: > 12 } ? bench["--benchmark=".Length..] : null;
            _benchmark = new BenchmarkFlight
            {
                Name = "Benchmark", Camera = _camera, Terrain = _terrain,
                Speed = speed is null ? 300 : double.Parse(speed, System.Globalization.CultureInfo.InvariantCulture),
                CsvPath = csv ?? ProjectSettings.GlobalizePath("user://benchmark.csv"),
                QuitWhenDone = bench is not null,
                Label = scale is null ? "native" : $"render scale {scale}",
            };
            AddChild(_benchmark);
            _viewName = "Benchmark flight";
            return;
        }
        bool onFoot = args.Contains("--on-foot") || OnFootRequested;
        if (OnFootRequested && _captureOnly < 0) _captureOnly = 7;   // the slice island hillside
        OnFootRequested = false;
        GoTo(Math.Max(_captureOnly, 0));
        if (onFoot) CallDeferred(MethodName.ToggleOnFoot);
        if (_captureDir is not null) { DirAccess.MakeDirRecursiveAbsolute(_captureDir); _captureIndex = Math.Max(_captureOnly, 0); }
    }

    public override void _ExitTree()
    {
        if (_origin is null) return;
        if (_origin.WorldRoot == _world) _origin.WorldRoot = null;
        if (_origin.Focus == _camera) _origin.Focus = null;
    }

    private void BuildEnvironment()
    {
        _atmosphere = new Atmosphere { Name = "Atmosphere" };
        AddChild(_atmosphere);
        var args = OS.GetCmdlineUserArgs();
        string? time = args.FirstOrDefault(x => x.StartsWith("--time="))?["--time=".Length..];
        if (time is not null) _atmosphere.GameHours = double.Parse(time, System.Globalization.CultureInfo.InvariantCulture);
        if (args.Contains("--photo")) TerrainPalette.SetPixelMode(false);
        if (args.Contains("--look-off")) LookSettings.Set(false, false, false, false, false);   // before/after captures
        string? weather = args.FirstOrDefault(x => x.StartsWith("--weather="))?["--weather=".Length..];
        if (weather is not null) _atmosphere.Weather.Forced = Enum.Parse<Core.Sky.WeatherKind>(weather, true);
        if (_captureDir is not null || time is not null) _atmosphere.ClockPaused = true;   // stills: freeze the sun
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

    /// <summary>Adrian on foot where the fly camera is (on the ground below it, or afloat at sea), or back to flying
    /// from where his camera is. Everything that streams around the camera follows whoever has the view.</summary>
    private void ToggleOnFoot()
    {
        if (_terrain is null) return;
        if (_walker is null)
        {
            var at = _origin.WorldPositionOf(_camera);
            double ground = Ground.HeightAt(at.X, at.Z), sea = _ocean?.SurfaceHeight(at.X, at.Z) ?? 0;
            at = at with { Y = Math.Max(ground + 0.3, sea - 1.3) };
            _walker = new Walker { Name = "Adrian", HasGround = p => _collision.IsReady(p) };
            _world.AddChild(_walker);
            _walker.Activate(_origin.ToLocal(at), _camera.GlobalRotation.Y);
            _collision.AddObserver(_walker);
            Follow(_walker, _walker.Camera);
            _camera.ProcessMode = ProcessModeEnum.Disabled;
        }
        else
        {
            var eye = _walker.Camera.GlobalTransform;
            _camera.ProcessMode = ProcessModeEnum.Inherit;
            _camera.GlobalPosition = eye.Origin;
            _camera.LookAtPoint(eye.Origin - eye.Basis.Z * 10);
            _camera.Current = true;
            Follow(_camera, _camera);
            _collision.RemoveObserver(_walker);
            _walker.QueueFree();
            _walker = null;
            Input.MouseMode = Input.MouseModeEnum.Visible;
        }
    }

    private void Follow(Node3D focus, Camera3D camera)
    {
        _origin.Focus = focus;
        if (_terrain is not null) _terrain.Focus = focus;
        if (_vegetation is not null) _vegetation.Focus = focus;
        if (_cover is not null) _cover.Focus = focus;
        _atmosphere.Camera = camera;
    }

    private void GoTo(int i)
    {
        if (_walker is not null) ToggleOnFoot();
        var v = Views[i];
        _viewName = v.Name;
        var eye = WorldPos.FromKm(v.EyeXKm, v.EyeZKm);
        double ground = WorldData.Terrain.Height(eye.X, eye.Z);
        eye = eye with { Y = Math.Max(v.EyeAlt, Math.Min(ground, 0) + 2) };   // may be below sea level (diving)
        if (ground > 0) eye = eye with { Y = Math.Max(eye.Y, ground + 2) };
        _origin.MoveTo(eye);
        _terrain?.Reset();
        _vegetation?.Reset();
        _cover?.Reset();
        _origin.Place(_camera, eye);
        var at = WorldPos.FromKm(v.AtXKm, v.AtZKm, v.AtAlt);
        _camera.LookAtPoint(_origin.ToLocalUnchecked(at));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } k) return;
        if (k.Keycode >= Key.Key1 && k.Keycode < Key.Key1 + Views.Length) GoTo((int)(k.Keycode - Key.Key1));
        if (k.Keycode == Key.F1 && _hud is not null) _hud.Visible = !_hud.Visible;
        if (k.Keycode == Key.C) DropAhead(new Vector3(1, 1, 1), 40);
        if (k.Keycode == Key.V) DropAhead(new Vector3(1.8f, 1.5f, 4.4f), 1300);
        if (k.Keycode == Key.B) DropFloater(ahead: true);
        if (k.Keycode == Key.T) _atmosphere.GameHours += k.ShiftPressed ? -1 : 1;
        if (k.Keycode == Key.P) _atmosphere.ClockPaused = !_atmosphere.ClockPaused;
        if (k.Keycode == Key.Y)
        {
            var w = _atmosphere.Weather;
            w.Forced = w.Forced is null ? Core.Sky.WeatherKind.Clear
                : w.Forced == Core.Sky.WeatherKind.Storm ? null : w.Forced + 1;
        }
        if (k.Keycode == Key.F2) GraphicsSettings.Cycle(_atmosphere);
        if (k.Keycode == Key.F4) TerrainPalette.SetPixelMode(!TerrainPalette.PixelMode);
        if (k.Keycode == Key.F && !k.Echo) ToggleOnFoot();
        if (k.Keycode == Key.F5) LookSettings.Set(cloudShadows: !LookSettings.CloudShadows);
        if (k.Keycode == Key.F6) LookSettings.Set(caustics: !LookSettings.Caustics);
        if (k.Keycode == Key.F7) LookSettings.Set(antiTiling: !LookSettings.AntiTiling);
        if (k.Keycode == Key.F8) LookSettings.Set(grading: !LookSettings.Grading);
        if (k.Keycode == Key.F9) LookSettings.Set(water: !LookSettings.Water);
        if (k.Keycode == Key.X) { foreach (var c in _crates) if (IsInstanceValid(c)) c.QueueFree(); _crates.Clear(); }
        if (k.Keycode == Key.Escape) GetTree().ChangeSceneToFile("res://scenes/Boot.tscn");
    }

    private void BuildOcean()
    {
        _ocean = new Ocean { Name = "Ocean", Camera = _camera };
        _world.AddChild(_ocean);
    }

    // ------------------------------------------------------------------ crates

    private RigidBody3D Drop(WorldPos at, Vector3 size, float mass)
    {
        var body = new RigidBody3D { Mass = mass, Name = $"Crate{_crates.Count}" };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        body.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = size.Z > 2 ? new Color("e0352b") : new Color("c58b4a") },
        });
        _world.AddChild(body);                  // rigid bodies are direct children of WorldRoot (D10)
        _origin.Place(body, at);
        _collision.AddObserver(body);
        _crates.Add(body);
        return body;
    }

    private void DropAhead(Vector3 size, float mass)
    {
        var cam = _camera.GlobalTransform;
        var target = _origin.ToWorld(cam.Origin - cam.Basis.Z * 25);
        double ground = Ground.SurfaceHeightAt(target.X, target.Z);
        Drop(target with { Y = Math.Max(target.Y, ground + 8) }, size, mass);
    }

    private RigidBody3D DropFloater(bool ahead, WorldPos? at = null)
    {
        WorldPos p;
        if (at is { } a) p = a;
        else
        {
            var cam = _camera.GlobalTransform;
            p = _origin.ToWorld(cam.Origin - cam.Basis.Z * 20);
            p = p with { Y = Math.Max(p.Y, Ground.SurfaceHeightAt(p.X, p.Z) + 4) };
        }
        var size = new Vector3(1.2f, 0.8f, 1.6f);
        var body = Drop(p, size, 1.2f * 0.8f * 1.6f * 450);     // wooden crate, ~450 kg/m³: floats
        body.LinearDamp = 0.05f;
        _ocean?.AddFloater(body, size, 450);
        return body;
    }

    private void StartFloatTest()
    {
        var c = WorldPos.FromKm(44.3, 59.4);
        _origin.MoveTo(c);
        int placed = 0;
        for (double r = 2500; placed < 12 && r < 6000; r += 40)
        {
            double ang = placed * 0.5236 + r * 0.0007;
            var p = c.Offset(r * Math.Cos(ang), 0, r * Math.Sin(ang));
            if (Ground.HeightAt(p) > -6) continue;          // open water at least 6 m deep
            if (placed == 0) _origin.Place(_camera, p with { Y = 30 });
            DropFloater(false, p with { Y = 3 });
            placed++;
        }
        GD.Print($"TerrainLab: float test dropped {placed} crates into the sea");
    }

    private void UpdateFloatTest(double delta)
    {
        if (_testTime == 0 && !_crates.TrueForAll(c => _collision.IsReady(_origin.WorldPositionOf(c))))
        {
            if (Time.GetTicksMsec() > 120_000) { GD.Print("JUSTBAD_OCEAN_FLOAT RESULT=FAIL (ground never arrived)"); GetTree().Quit(1); }
            return;
        }
        _testTime += delta;
        if (_testTime < 20) return;
        // floating is judged over the last 5 s, not one instant: on a steep sea a 1 m crate bobs around the
        // surface (D27). Each crate's mean distance from the surface must stay small, and it may never be more
        // than a wave height away (sunk or thrown clear).
        if (_floatSum.Length != _crates.Count) { _floatSum = new double[_crates.Count]; _floatMax = new double[_crates.Count]; }
        for (int i = 0; i < _crates.Count; i++)
        {
            var w = _origin.WorldPositionOf(_crates[i]);
            double signed = w.Y - _ocean!.SurfaceHeight(w.X, w.Z);
            double off = Math.Abs(signed);
            _floatSum[i] += off;
            _floatMax[i] = Math.Max(_floatMax[i], off);
        }
        _floatSamples++;
        if (_testTime < 25) return;
        double hs = _ocean!.SignificantHeight;
        int floating = 0;
        double worstMean = 0, worstMax = 0;
        for (int i = 0; i < _crates.Count; i++)
        {
            double mean = _floatSum[i] / _floatSamples;
            worstMean = Math.Max(worstMean, mean);
            worstMax = Math.Max(worstMax, _floatMax[i]);
            if (mean < 0.35 && _floatMax[i] < Math.Max(1.0, hs)) floating++;
        }
        bool pass = _crates.Count >= 10 && floating == _crates.Count;
        GD.Print(FormattableString.Invariant(
            $"JUSTBAD_OCEAN_FLOAT crates={_crates.Count} floating={floating} worst_mean_offset_m={worstMean:0.00} worst_offset_m={worstMax:0.00} sea_hs_m={hs:0.00} RESULT={(pass ? "PASS" : "FAIL")}"));
        _floatTest = false;
        var fft = _ocean.Fft;
        if (fft is null) { GetTree().Quit(pass ? 0 : 1); return; }
        // on the FFT sea, also report how much of each cascade is foam (tuning aid: a sea that is mostly foam reads
        // as grey mottling from the air)
        fft.MeasureFoam(0.2f, cover => Callable.From(() =>
        {
            GD.Print(FormattableString.Invariant(
                $"JUSTBAD_OCEAN_FOAM sea_state={fft.SeaState:0.00} cover_over_0.2 c0={cover[0]:P1} c1={cover[1]:P1} c2={cover[2]:P1}"));
            GetTree().Quit(pass ? 0 : 1);
        }).CallDeferred());
    }

    // ---- walk test (M2, D39): Adrian lands on the slice island and runs uphill, then swims in the sea -----------------
    private bool _walkTest;
    private double _walkT;
    private int _walkPhase;
    private WorldPos _walkStart;
    private double _walkLowest = double.PositiveInfinity;
    private string _walkLand = "";

    private void StartWalkTest() => SpawnWalker(WorldPos.FromKm(44.05, 59.62));

    private void SpawnWalker(WorldPos where)
    {
        if (_walker is not null) { _collision.RemoveObserver(_walker); _walker.QueueFree(); }
        double ground = Ground.HeightAt(where.X, where.Z), sea = _ocean?.SurfaceHeight(where.X, where.Z) ?? 0;
        where = where with { Y = Math.Max(ground + 1.0, sea - 1.3) };
        _origin.MoveTo(where);
        _origin.Place(_camera, where with { Y = where.Y + 30 });   // (a rebase keeps nodes where they were: the fly camera too)
        _walker = new Walker { Name = "Adrian", HasGround = p => _collision.IsReady(p), Autopilot = () => (new Vector2(0.3f, 1), false) };
        _world.AddChild(_walker);
        _walker.Activate(_origin.ToLocal(where), 0.6f);
        _collision.AddObserver(_walker);
        _origin.Focus = _walker;
        _walkStart = where;
        _walkT = 0;
        _walkLowest = double.PositiveInfinity;
    }

    private void UpdateWalkTest(double delta)
    {
        if (_walker is null) return;
        var w = _origin.WorldPositionOf(_walker);
        if (!_collision.IsReady(w)) { if (Time.GetTicksMsec() > 120_000) { GD.Print("JUSTBAD_WALK RESULT=FAIL (ground never arrived)"); GetTree().Quit(1); } return; }
        _walkT += delta;
        _walkLowest = Math.Min(_walkLowest, w.Y - Ground.HeightAt(w.X, w.Z));
        if (_walkT < 6) return;
        double moved = w.HorizontalDistanceTo(_walkStart), above = w.Y - Ground.HeightAt(w.X, w.Z);
        if (_walkPhase == 0)
        {
            // on land: ran > 15 m, stands on the ground (within 0.5 m), never sank through it
            bool ok = moved > 15 && Math.Abs(above) < 0.5 && _walkLowest > -0.3 && !_walker.Swimming;
            _walkLand = FormattableString.Invariant($"land moved={moved:0.0}m above_ground={above:0.00}m lowest={_walkLowest:0.00}m state={_walker.State} {(ok ? "ok" : "FAIL")}");
            _walkPhase = ok ? 1 : 2;
            SpawnWalker(WorldPos.FromKm(41.0, 62.6));   // the open sea west of the Keys
            return;
        }
        // at sea: swims, moved > 5 m, the chest at the surface (feet ~1.35 m under it; the waves move it, so ±0.6 m)
        double sea = _ocean!.SurfaceHeight(w.X, w.Z), under = sea - w.Y;
        bool swimOk = _walker.Swimming && moved > 5 && under > 0.75 && under < 1.95;
        bool pass = _walkPhase == 1 && swimOk;
        GD.Print(FormattableString.Invariant($"JUSTBAD_WALK {_walkLand}; sea moved={moved:0.0}m feet_under_surface={under:0.00}m swimming={_walker.Swimming} state={_walker.State} {(swimOk ? "ok" : "FAIL")} RESULT={(pass ? "PASS" : "FAIL")}"));
        _walkTest = false;
        GetTree().Quit(pass ? 0 : 1);
    }

    private void StartCollisionTest()
    {
        var c = WorldPos.FromKm(44.3, 59.4);
        _origin.MoveTo(c);
        _origin.Place(_camera, c with { Y = 300 });
        int placed = 0;
        for (int j = -3; j <= 3 && placed < 25; j++)
        for (int i = -4; i <= 4 && placed < 25; i++)
        {
            var p = c.Offset(i * 420, 0, j * 360);
            double g = Ground.HeightAt(p);
            if (g < 1) continue;               // land only: a crate in the sea would sink
            Drop(p with { Y = g + 25 }, Vector3.One, 40);
            placed++;
        }
        GD.Print($"TerrainLab: collision test dropped {placed} crates");
    }

    private void UpdateCollisionTest(double delta)
    {
        // Headless --fixed-fps runs simulated time far faster than the worker threads build ground, so the
        // clock starts only once every crate has ground under it (until then they hang frozen: the safety net).
        if (_testTime == 0 && !_crates.TrueForAll(c => _collision.IsReady(_origin.WorldPositionOf(c))))
        {
            if (Time.GetTicksMsec() > 120_000) { GD.Print("JUSTBAD_TERRAINCOLLISION RESULT=FAIL (ground never arrived)"); GetTree().Quit(1); }
            return;
        }
        if (_testTime == 0) GD.Print($"TerrainLab: ground ready under all crates ({_collision.TileCount} collision tiles), releasing");
        _testTime += delta;
        if (_testTime < 14) return;
        int resting = 0, sunk = 0;
        double worst = 0;
        foreach (var b in _crates)
        {
            var w = _origin.WorldPositionOf(b);
            double g = Ground.HeightAt(w);
            double above = w.Y - g;                           // a 1 m crate's centre sits ~0.5-0.9 m up
            worst = Math.Max(worst, Math.Abs(above - 0.5));
            if (above < 0) sunk++;
            if (above is > 0.2 and < 1.4 && b.LinearVelocity.Length() < 0.3f) resting++;
        }
        bool pass = _crates.Count >= 20 && resting == _crates.Count && sunk == 0 && _collision.FrozenCount == 0;
        GD.Print(FormattableString.Invariant(
            $"JUSTBAD_TERRAINCOLLISION crates={_crates.Count} resting={resting} sunk={sunk} worst_offset_m={worst:0.00} collision_tiles={_collision.TileCount} still_frozen={_collision.FrozenCount} RESULT={(pass ? "PASS" : "FAIL")}"));
        _collisionTest = false;
        GetTree().Quit(pass ? 0 : 1);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_collisionTest) UpdateCollisionTest(delta);
        if (_floatTest) UpdateFloatTest(delta);
        if (_walkTest) UpdateWalkTest(delta);
    }

    public override void _Process(double delta)
    {
        if (_collisionTest || _floatTest || _walkTest) return;

        if (_captureIndex >= 0) Capture();

        if (_hud is null || !_hud.Visible) return;
        if (_benchmark?.Summary is { } summary) { _hud.Text = summary + "\nEsc: back to the launcher"; return; }
        var w = _origin.WorldPositionOf(_walker is not null ? _walker : _camera);
        var s = WorldData.Terrain.Sample(w.X, w.Z);
        _hud.Text =
            $"TERRAIN LAB — {_viewName}   (1–{Views.Length} viewpoints, right mouse look, WASD/QE, Shift fast, wheel speed, F1 HUD)\n" +
            $"position {w.X / 1000:0.000} km E, {w.Z / 1000:0.000} km S   altitude {w.Y:0} m   ground {s.Height:0.0} m   {s.Region}\n" +
            (_walker is not null ? $"ON FOOT: {_walker.State} {_walker.Speed:0.0} m/s   [F] fly   WASD move, Shift sprint, Alt walk, Ctrl crouch, Space jump, wheel camera, Esc mouse\n" : "[F] on foot as Adrian\n") +
            $"surface {Ground.SurfaceAt(w.X, w.Z)}   speed {_camera.Speed:0} m/s   tiles {_terrain?.TileCount} (+{_terrain?.PendingCount} building)   collision {_collision.TileCount} (+{_collision.BuildingCount})   crates {_crates.Count} ({_collision.FrozenCount} waiting for ground)\n" +
            $"origin {_origin.Origin} rebases {_origin.RebaseCount}   fps {Engine.GetFramesPerSecond():0}   [C] crate  [V] car-sized block  [B] floating crate  [X] clear\n" +
            $"{Clock()}   weather {_atmosphere.Current.Kind}{(_atmosphere.Weather.Forced is null ? " (natural)" : " (forced)")}  cloud {_atmosphere.Current.CloudCover:0.00} rain {_atmosphere.Current.Rain:0.00} wet {_atmosphere.Current.Wetness:0.00} wind {_atmosphere.Current.WindSpeed:0} m/s   sea Hs {_ocean?.SignificantHeight:0.0} m{(_ocean?.CameraUnderwater == true ? "   UNDERWATER" : "")}\n" +
            $"[T]/[Shift+T] hour  [P] pause clock  [Y] weather  [F2] graphics: {GraphicsSettings.Current.Name}  [F4] textures: {(TerrainPalette.PixelMode ? "pixel art" : "photo")}\n" + LookSettings.Describe();
    }

    private string Clock()
    {
        double h = Core.Sky.SkyClock.HourOfDay(_atmosphere.GameHours);
        return $"day {(int)(_atmosphere.GameHours / 24) + 1} {(int)h:00}:{(int)(h % 1 * 60):00}{(_atmosphere.ClockPaused ? " (paused)" : "")}";
    }

    private void Capture()
    {
        if (_terrain is null || !_terrain.IsSettled || (_vegetation is not null && !_vegetation.IsSettled) || (_cover is not null && _cover.Pending > 0)) { _captureWait = 0; return; }
        if (++_captureWait < 45) return;   // let shadows, SSAO and the far mesh settle
        string file = $"{_captureDir}/view_{_captureIndex + 1}.png";
        GetViewport().GetTexture().GetImage().SavePng(file);
        GD.Print($"TerrainLab: captured {file} ({Views[_captureIndex].Name})");
        _captureIndex++;
        _captureWait = 0;
        if (_captureIndex >= Views.Length || _captureOnly >= 0) { GetTree().Quit(); return; }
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
            Span<float> sw = stackalloc float[TerrainSurface.Count];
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
                    TerrainSurface.Weights(samples[j * n + i], nrm.Y, w, x, z, sw);
                    c = TerrainPalette.Blend(sw);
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
