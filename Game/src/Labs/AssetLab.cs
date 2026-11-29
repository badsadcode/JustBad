using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using JustBad.Assets;
using JustBad.Climate;
using JustBad.Core.Assets;
using JustBad.Core.World;
using JustBad.World;

namespace JustBad.Labs;

/// <summary>
/// M1.7 lab: every generated asset lined up on a test ground, front (+Z) towards the camera, every marker shown as
/// a little axis gizmo with its name. Characters and animals play their idle clip.
/// Command line (with --lab=assets): --test (headless checks, one JUSTBAD_ASSETS line), --capture=file.png.
/// Keys: M toggles marker labels, Esc back.
/// </summary>
public partial class AssetLab : Node3D
{
    private OriginService _origin = null!;
    private Node3D _world = null!;
    private FlyCamera _camera = null!;
    private readonly List<LoadedAsset> _assets = new();
    private readonly List<Node3D> _gizmos = new();
    private string? _capture;
    private int _frames;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        _capture = args.FirstOrDefault(a => a.StartsWith("--capture="))?["--capture=".Length..];
        bool test = args.Contains("--test");

        _origin = OriginService.Instance;
        _origin.Reset(WorldPos.Zero);
        _world = new Node3D { Name = "World" };
        AddChild(_world);
        _origin.WorldRoot = _world;

        if (!test)
        {
            var atmosphere = new Atmosphere { Name = "Atmosphere", GameHours = 10.5, ClockPaused = true };
            AddChild(atmosphere);
            atmosphere.Weather.Forced = Core.Sky.WeatherKind.Clear;
            BuildGround();
        }

        _camera = new FlyCamera { Name = "Camera", BaseSpeed = 6 };
        _world.AddChild(_camera);
        _origin.Focus = _camera;
        _origin.AutoRebase = false;

        // small things in a row facing the camera; anything big (buildings) becomes the backdrop behind them
        var big = new List<(LoadedAsset A, Aabb B)>();
        float x = 0;
        foreach (var path in AssetLibrary.FindAll())
        {
            LoadedAsset a;
            try { a = AssetLibrary.Load(path); }
            catch (Exception e) { GD.PrintErr($"AssetLab: {path}: {e.Message}"); continue; }
            _world.AddChild(a.Root);
            var b = a.Bounds();
            _assets.Add(a);
            PlayIdle(a.Root);
            if (b.Size.X > 12) { big.Add((a, b)); continue; }
            float width = Math.Max(b.Size.X, 0.6f);
            a.Root.Position = new Vector3(x - b.Position.X, 0, 0);
            x += width + 2.0f;
            if (!test) Decorate(a, b);
        }
        float mid = x / 2 - 1;
        float back = -10;
        foreach (var (a, b) in big)
        {
            a.Root.Position = new Vector3(mid - b.GetCenter().X, 0, back - b.End.Z);
            back -= b.Size.Z + 10;
            if (!test) Decorate(a, b);
        }

        _camera.Position = new Vector3(mid, 3.2f, 11);
        _camera.LookAtPoint(new Vector3(mid, 0.9f, 0));

        if (test) CallDeferred(MethodName.RunTest);
    }

    public override void _ExitTree()
    {
        if (_origin.WorldRoot == _world) _origin.WorldRoot = null;
        if (_origin.Focus == _camera) _origin.Focus = null;
        _origin.AutoRebase = true;
    }

    private void BuildGround()
    {
        var ground = new StaticBody3D { Name = "Ground" };
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(400, 1, 400) }, Position = new Vector3(0, -0.5f, 0) });
        var grid = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.46f, 0.40f), Roughness = 0.95f };
        ground.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(400, 400) }, MaterialOverride = grid });
        _world.AddChild(ground);
        ground.Position = new Vector3(40, 0, 0);
    }

    private static void PlayIdle(Node root)
    {
        if (root.FindChild("AnimationPlayer", true, false) is not AnimationPlayer ap) return;
        var list = ap.GetAnimationList();
        string? clip = list.FirstOrDefault(n => n.Equals("Idle", StringComparison.OrdinalIgnoreCase)) ?? list.FirstOrDefault();
        if (clip is null) return;
        ap.GetAnimation(clip).LoopMode = Animation.LoopModeEnum.Linear;
        ap.Play(clip);
    }

    // ------------------------------------------------------------------ gizmos

    private void Decorate(LoadedAsset a, Aabb b)
    {
        var d = a.Description;
        var title = new Label3D
        {
            Text = $"{d.Name}\n{d.Kind}{(d.SubKind is { Length: > 0 } s ? " · " + s : "")} · {d.Tool} {d.Interchange}\n{d.Markers.Count} markers{(a.Unresolved.Count > 0 ? $" ({a.Unresolved.Count} unresolved!)" : "")}",
            FontSize = 48, PixelSize = 0.004f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            OutlineSize = 10, Modulate = a.Unresolved.Count > 0 || d.HasErrors ? Colors.OrangeRed : Colors.White,
            Position = new Vector3(b.GetCenter().X, b.End.Y + 0.6f, 0),
        };
        a.Root.AddChild(title);

        // front arrow on the ground: Noor front is +Z
        var arrow = new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(0.4f, 0.6f, 0.02f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("e0352b"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            Position = new Vector3(b.GetCenter().X, 0.02f, b.End.Z + 0.5f), RotationDegrees = new Vector3(90, 0, 0),
        };
        a.Root.AddChild(arrow);

        foreach (var (m, node) in a.Markers)
        {
            var g = Gizmo(m.Kind, $"{m.Kind}:{m.Id}");
            node.AddChild(g);
            _gizmos.Add(g);
        }
    }

    private static Node3D Gizmo(string kind, string text)
    {
        var root = new Node3D { Name = "Gizmo" };
        var im = new ImmediateMesh();
        var mat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true };
        im.SurfaceBegin(Mesh.PrimitiveType.Lines, mat);
        const float L = 0.12f;
        void Line(Vector3 to, Color c) { im.SurfaceSetColor(c); im.SurfaceAddVertex(Vector3.Zero); im.SurfaceSetColor(c); im.SurfaceAddVertex(to); }
        Line(new Vector3(L, 0, 0), Colors.Red);
        Line(new Vector3(0, L, 0), Colors.Lime);
        Line(new Vector3(0, 0, L * 1.6f), Colors.DodgerBlue);   // +Z: the marker's forward
        im.SurfaceEnd();
        root.AddChild(new MeshInstance3D { Mesh = im, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        root.AddChild(new Label3D
        {
            Text = text, FontSize = 28, PixelSize = 0.0025f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
            Modulate = kind switch { "socket" => Colors.Yellow, "seat" => Colors.Cyan, "door" => Colors.Orange, "vehicle.wheel" => Colors.Lime, "entrance" => Colors.Violet, _ => Colors.White },
            OutlineSize = 6, Position = new Vector3(0, 0.05f, 0),
        });
        return root;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } k) return;
        if (k.Keycode == Key.M) foreach (var g in _gizmos) g.Visible = !g.Visible;
        if (k.Keycode == Key.Escape) GetTree().ChangeSceneToFile("res://scenes/Boot.tscn");
    }

    public override void _Process(double delta)
    {
        if (_capture is not null && ++_frames == 90)
        {
            GetViewport().GetTexture().GetImage().SavePng(_capture);
            GD.Print($"AssetLab: captured {_capture}");
            GetTree().Quit();
        }
    }

    // ------------------------------------------------------------------ headless checks

    private void RunTest()
    {
        int ok = 0;
        var problems = new List<string>();
        foreach (var a in _assets)
        {
            var d = a.Description;
            var b = a.Bounds();
            var fails = new List<string>();
            if (d.HasErrors) fails.Add("description errors: " + string.Join("; ", d.Issues.Where(i => i.Level == IssueLevel.Error)));
            if (a.Unresolved.Count > 0) fails.Add($"{a.Unresolved.Count} markers not found after import ({string.Join(", ", a.Unresolved.Take(3).Select(m => m.NodeName))})");
            if (d.Kind is AssetKind.Vehicle or AssetKind.Character or AssetKind.Animal && Math.Abs(b.Position.Y) > 0.25f)
                fails.Add($"not standing on y=0 (bottom at {b.Position.Y:0.00} m)");
            // buildings may reach below y=0: a foundation plinth lets them sit on slopes (BadBuilding does 0.5 m)
            if (d.Kind == AssetKind.Building && (b.Position.Y > 0.25f || b.Position.Y < -3f))
                fails.Add($"footprint not at y=0 (bottom at {b.Position.Y:0.00} m)");
            // the right way round: +Z is the front
            if (d.Kind == AssetKind.Vehicle)
            {
                var front = d.MarkersOf("vehicle.wheel").Where(m => m.Props.TryGetProperty("axle", out var ax) && ax.GetInt32() == 0).ToList();
                if (front.Count == 0 || front.Any(m => !a.Markers.ContainsKey(m) || a.Markers[m].Position.Z <= 0)) fails.Add("front wheels are not at +Z");
            }
            if (d.Kind == AssetKind.Weapon)
            {
                var muzzle = a.Markers.FirstOrDefault(p => p.Key.Id.Contains("Muzzle", StringComparison.OrdinalIgnoreCase)).Value;
                var grip = a.Markers.FirstOrDefault(p => p.Key.Id.Contains("Grip", StringComparison.OrdinalIgnoreCase)).Value;
                if (muzzle is null || grip is null || ToRoot(a, muzzle).Z <= ToRoot(a, grip).Z) fails.Add("muzzle is not in front of the grip");
            }
            if (d.Kind == AssetKind.Character)
            {
                var left = a.Markers.FirstOrDefault(p => p.Key.Id == "LeftHand").Value;
                if (left is null || ToRoot(a, left).X <= 0) fails.Add("left hand is not on +X (character's left when facing +Z)");
                if (a.Root.FindChild("*", true, false) is null || a.Root.FindChildren("*", "Skeleton3D", true, false).Count == 0) fails.Add("no skeleton");
            }
            if (d.Animations.Count > 0 && a.Root.FindChild("AnimationPlayer", true, false) is not AnimationPlayer) fails.Add("animations lost on import");

            string line = $"  {d.Kind,-9} {d.Name,-36} markers {a.Markers.Count}/{d.Markers.Count}  bounds {b.Size.X:0.0}x{b.Size.Y:0.0}x{b.Size.Z:0.0} m  {(fails.Count == 0 ? "ok" : "FAIL: " + string.Join("; ", fails))}";
            GD.Print(line);
            if (fails.Count == 0) ok++; else problems.Add(d.Name);
        }
        bool pass = _assets.Count >= 9 && ok == _assets.Count;
        GD.Print($"JUSTBAD_ASSETS assets={_assets.Count} ok={ok} kinds={string.Join(",", _assets.Select(a => a.Description.Kind).Distinct())} RESULT={(pass ? "PASS" : "FAIL")}");
        GetTree().Quit(pass ? 0 : 1);
    }

    private static Vector3 ToRoot(LoadedAsset a, Node3D n) => a.Root.GlobalTransform.AffineInverse() * n.GlobalPosition;
}
