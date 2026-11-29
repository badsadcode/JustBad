using System;
using System.Linq;
using Godot;
using JustBad.Core.World;
using JustBad.World;

namespace JustBad.Labs;

/// <summary>
/// M1.2 acceptance lab: physics at the far corner of the world (60 km, 60 km) while the origin is yanked around.
/// A tower of crates (should stay perfectly still) and a pendulum (should swing smoothly) are the canaries.
///
/// Modes (command line after <c>--</c>, with <c>--lab=origin</c>):
///   (default)     origin near the site, forced rebase every second (interactive) or every 2 ticks (--test)
///   --no-rebase   origin near the site, never moves: the control run
///   --no-origin   origin stays at (0,0): everything sits 60 km out in raw floats — the problem we are solving
///   --test        headless: settle, run 1000 rebases' worth of ticks, print JUSTBAD_ORIGINLAB ... and quit
///   --capture=file.png    windowed: save a screenshot after ~7 s and quit (devlog, reviews)
///   --every=N --count=M   test cadence: a rebase every N physics ticks, M rebases (default 2 and 1000)
/// Keys: R toggles forced rebasing, Esc returns to the launcher.
/// </summary>
public partial class OriginLab : Node3D
{
    private static readonly WorldPos Site = WorldPos.FromKm(60, 60);
    private const int SettleTicks = 240;
    private int TestRebases = 1000;
    private int TestTicksPerRebase = 2;
    private const int StackHeight = 10;

    private enum Mode { Rebase, NoRebase, NoOrigin }

    private Mode _mode = Mode.Rebase;
    private bool _test;
    private bool _forced = true;

    private OriginService _origin = null!;
    private Node3D _world = null!;
    private Camera3D _camera = null!;
    private RigidBody3D[] _stack = Array.Empty<RigidBody3D>();
    private RigidBody3D _bob = null!;
    private Label? _hud;

    private int _tick;
    private double _sinceRebase;
    private bool _flip;
    private long _rebasesAtSettle;
    private WorldPos[]? _baseline;
    private double _maxDriftMm;
    private WorldPos? _bobPrev;
    private double _bobPrevSpeed;
    private int _jumps;
    private double _maxBobSpeed;
    private float _orbit;
    private string? _capture;
    private int _frames;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        _test = args.Contains("--test");
        if (args.Contains("--no-rebase")) _mode = Mode.NoRebase;
        if (args.Contains("--no-origin")) _mode = Mode.NoOrigin;
        foreach (var a in args)
        {
            if (a.StartsWith("--every=")) TestTicksPerRebase = int.Parse(a[8..]);
            if (a.StartsWith("--count=")) TestRebases = int.Parse(a[8..]);
            if (a.StartsWith("--capture=")) _capture = a[10..];
        }

        _origin = OriginService.Instance;
        _origin.Reset(_mode == Mode.NoOrigin ? WorldPos.Zero : Site);
        _origin.AutoRebase = _mode == Mode.Rebase;

        _world = new Node3D { Name = "World" };
        AddChild(_world);
        _origin.WorldRoot = _world;

        BuildEnvironment();
        BuildSite();

        _camera = new Camera3D { Name = "Camera", Fov = 60, Far = 4000 };
        _world.AddChild(_camera);
        _origin.Focus = _camera;
        UpdateCamera(0);

        if (!_test) BuildHud();
        GD.Print($"OriginLab: mode={_mode} test={_test} origin={_origin.Origin}");
    }

    public override void _ExitTree()
    {
        if (_origin.WorldRoot == _world) _origin.WorldRoot = null;
        if (_origin.Focus == _camera) _origin.Focus = null;
    }

    // ---------------------------------------------------------------- scene

    /// <summary>Local position for a world point. In NoOrigin mode we deliberately skip the safety guard.</summary>
    private Vector3 Local(WorldPos p) => _mode == Mode.NoOrigin
        ? new Vector3((float)(p.X - _origin.Origin.X), (float)p.Y, (float)(p.Z - _origin.Origin.Z))
        : _origin.ToLocal(p);

    private void BuildEnvironment()
    {
        var sky = new Sky { SkyMaterial = new ProceduralSkyMaterial() };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky, Sky = sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky, TonemapMode = Godot.Environment.ToneMapper.Filmic,
        };
        AddChild(new WorldEnvironment { Environment = env });
        var sun = new DirectionalLight3D { ShadowEnabled = true, RotationDegrees = new Vector3(-50, -35, 0) };
        _world.AddChild(sun);
    }

    private void BuildSite()
    {
        var ground = new StaticBody3D { Name = "Ground" };
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(80, 1, 80) } });
        ground.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(80, 1, 80) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("5f9a3c") },
        });
        _world.AddChild(ground);
        ground.Position = Local(Site.Offset(0, -0.5, 0));

        var crate = new StandardMaterial3D { AlbedoColor = new Color("c58b4a") };
        _stack = new RigidBody3D[StackHeight];
        for (int i = 0; i < StackHeight; i++)
        {
            var box = new RigidBody3D { Name = $"Crate{i}", Mass = 20 };
            box.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Vector3.One } });
            box.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = Vector3.One }, MaterialOverride = crate });
            _world.AddChild(box);
            box.Position = Local(Site.Offset(-4, 0.5 + i * 1.001, 0));
            _stack[i] = box;
        }

        // pendulum: a static anchor 8 m up, a 10 kg ball on a 5 m pin joint, released at 60 degrees
        var anchor = new StaticBody3D { Name = "Anchor" };
        anchor.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.15f, Height = 0.3f } });
        _world.AddChild(anchor);
        anchor.Position = Local(Site.Offset(4, 8, 0));

        _bob = new RigidBody3D { Name = "Bob", Mass = 10, LinearDamp = 0, AngularDamp = 0, CanSleep = false };
        _bob.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = 0.4f } });
        _bob.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.4f, Height = 0.8f },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("e0352b") },
        });
        _world.AddChild(_bob);
        double a = Mathf.DegToRad(60);
        _bob.Position = Local(Site.Offset(4 + 5 * Math.Sin(a), 8 - 5 * Math.Cos(a), 0));

        var pin = new PinJoint3D { Name = "Pin" };
        _world.AddChild(pin);
        pin.Position = anchor.Position;
        pin.NodeA = pin.GetPathTo(anchor);
        pin.NodeB = pin.GetPathTo(_bob);
    }

    private void BuildHud()
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(20, 16) };
        _hud.AddThemeFontSizeOverride("font_size", 20);
        _hud.AddThemeColorOverride("font_outline_color", Colors.Black);
        _hud.AddThemeConstantOverride("outline_size", 6);
        layer.AddChild(_hud);
    }

    private void UpdateCamera(float dt)
    {
        _orbit += dt * 0.15f;
        var center = Site.Offset(0, 3, 0);
        var eye = center.Offset(18 * Math.Cos(_orbit), 5, 18 * Math.Sin(_orbit));
        _camera.Position = Local(eye);
        _camera.LookAt(Local(center), Vector3.Up);
    }

    // ---------------------------------------------------------------- run

    public override void _Process(double delta)
    {
        UpdateCamera((float)delta);
        if (_capture is not null && ++_frames == 420)   // ~7 s in: several rebases have happened
        {
            GetViewport().GetTexture().GetImage().SavePng(_capture);
            GD.Print($"OriginLab: captured {_capture}");
            GetTree().Quit();
        }
        if (_hud is null) return;
        _hud.Text =
            $"ORIGIN LAB — mode {_mode}{(_mode == Mode.Rebase ? (_forced ? " (forced rebase every 1 s, R to stop)" : " (paused, R to resume)") : "")}\n" +
            $"site (60 km, 60 km)   origin {_origin.Origin}   rebases {_origin.RebaseCount}\n" +
            $"crate tower drift {_maxDriftMm:0.000} mm   pendulum jumps {_jumps}   fps {Engine.GetFramesPerSecond():0}\n" +
            "Esc: back";
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } k) return;
        if (k.Keycode == Key.R) _forced = !_forced;
        if (k.Keycode == Key.Escape) GetTree().ChangeSceneToFile("res://scenes/Boot.tscn");
    }

    public override void _PhysicsProcess(double delta)
    {
        _tick++;
        Measure(delta);

        // forced rebases: jump the origin between two points 1.4 km apart around the site
        if (_mode == Mode.Rebase && _forced && _tick > SettleTicks)
        {
            _sinceRebase += delta;
            bool due = _test ? _tick % TestTicksPerRebase == 0 : _sinceRebase >= 1.0;
            if (due)
            {
                _sinceRebase = 0;
                _flip = !_flip;
                _origin.MoveTo(Site.Offset(_flip ? 700 : -700, 0, _flip ? 700 : -700));
            }
        }

        if (_test && _tick >= SettleTicks + TestRebases * TestTicksPerRebase) Finish();
    }

    private void Measure(double delta)
    {
        // Measurements run after OriginService (it has the lowest physics priority), so a rebase this tick is
        // already applied: world positions must be continuous across it.
        if (_tick == SettleTicks)
        {
            _baseline = _stack.Select(b => _origin.WorldPositionOf(b)).ToArray();
            _rebasesAtSettle = _origin.RebaseCount;
        }
        if (_baseline is not null)
            for (int i = 0; i < _stack.Length; i++)
                _maxDriftMm = Math.Max(_maxDriftMm, _origin.WorldPositionOf(_stack[i]).DistanceTo(_baseline[i]) * 1000);

        var bob = _origin.WorldPositionOf(_bob);
        double speed = _bob.LinearVelocity.Length();
        _maxBobSpeed = Math.Max(_maxBobSpeed, speed);
        if (_bobPrev is { } prev && _tick > 2)
        {
            double moved = bob.DistanceTo(prev);
            double allowed = Math.Max(speed, _bobPrevSpeed) * delta * 1.5 + 0.005;
            if (moved > allowed)
            {
                _jumps++;
                if (_jumps <= 5) GD.Print($"  pendulum jump at tick {_tick}: moved {moved:0.000} m, allowed {allowed:0.000} m");
            }
        }
        _bobPrev = bob;
        _bobPrevSpeed = speed;
    }

    private void Finish()
    {
        long rebases = _origin.RebaseCount - _rebasesAtSettle;
        bool pass = _mode switch
        {
            Mode.Rebase => rebases >= TestRebases && _maxDriftMm < 1.0 && _jumps == 0,
            _ => true, // control runs only report
        };
        GD.Print(FormattableString.Invariant(
            $"JUSTBAD_ORIGINLAB mode={_mode} rebases={rebases} stack_drift_mm={_maxDriftMm:0.000} pendulum_jumps={_jumps} pendulum_max_speed={_maxBobSpeed:0.00} RESULT={(pass ? "PASS" : "FAIL")}"));
        GetTree().Quit(pass ? 0 : 1);
        _test = false; // stop re-entering while the quit is processed
        SetPhysicsProcess(false);
    }
}
