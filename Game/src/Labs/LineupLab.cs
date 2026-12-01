using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using JustBad.Climate;
using JustBad.Core.World;
using JustBad.World;

namespace JustBad.Labs;

/// <summary>
/// A character lineup (M2: picking Adrian's look): every .glb in a folder anywhere on disk, loaded at run time, side by
/// side on pixel-art grass under the game's own sky and light, each playing an animation, named by its file. For
/// comparing generator outputs before any of them goes into the game's assets.
/// Command line (with --lab=lineup): --dir=folder (required), --clip=Idle, --capture=file.png (front) and
/// --capture-side=file.png (three-quarter), --time=h. Keys: 1 front, 2 three-quarter, 3 close-up of the first, Esc.
/// </summary>
public partial class LineupLab : Node3D
{
    private OriginService _origin = null!;
    private Node3D _world = null!;
    private FlyCamera _camera = null!;
    private readonly List<(Vector3 Eye, Vector3 At)> _views = new();
    private string? _capture, _captureSide;
    private int _frames;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        string dir = args.FirstOrDefault(a => a.StartsWith("--dir="))?["--dir=".Length..] ?? "";
        string clip = args.FirstOrDefault(a => a.StartsWith("--clip="))?["--clip=".Length..] ?? "Idle";
        _capture = args.FirstOrDefault(a => a.StartsWith("--capture="))?["--capture=".Length..];
        _captureSide = args.FirstOrDefault(a => a.StartsWith("--capture-side="))?["--capture-side=".Length..];
        _origin = OriginService.Instance;
        _origin.Reset(WorldPos.Zero);
        _world = new Node3D { Name = "World" };
        AddChild(_world);
        _origin.WorldRoot = _world;

        var atmosphere = new Atmosphere { Name = "Atmosphere", GameHours = 10, ClockPaused = true };
        string? time = args.FirstOrDefault(a => a.StartsWith("--time="))?["--time=".Length..];
        if (time is not null) atmosphere.GameHours = double.Parse(time, System.Globalization.CultureInfo.InvariantCulture);
        AddChild(atmosphere);
        atmosphere.Weather.Forced = Core.Sky.WeatherKind.Clear;
        _camera = new FlyCamera { Name = "Camera", BaseSpeed = 4, Fov = 40 };
        _world.AddChild(_camera);
        _origin.Focus = _camera;
        _origin.AutoRebase = false;
        atmosphere.Camera = _camera;

        var grass = GD.Load<Texture2D>("res://assets/textures/pixel/terrain/terrain_grass_albedo.png");
        _world.AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(80, 80) },
            MaterialOverride = new StandardMaterial3D { AlbedoTexture = grass, TextureFilter = BaseMaterial3D.TextureFilterEnum.NearestWithMipmapsAnisotropic, Uv1Scale = new Vector3(20, 20, 1), Roughness = 0.95f },
        });

        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.glb").OrderBy(f => f).ToArray() : Array.Empty<string>();
        float spacing = 1.6f, x0 = -(files.Length - 1) * spacing / 2;
        for (int i = 0; i < files.Length; i++)
        {
            var doc = new GltfDocument();
            var state = new GltfState();
            if (doc.AppendFromFile(files[i], state) != Error.Ok) { GD.PrintErr($"LineupLab: can't load {files[i]}"); continue; }
            var root = (Node3D)doc.GenerateScene(state);
            _world.AddChild(root);
            root.Position = new Vector3(x0 + i * spacing, 0, 0);
            if (root.FindChildren("*", nameof(AnimationPlayer), true, false).FirstOrDefault() is AnimationPlayer ap)
            {
                string? name = ap.GetAnimationList().FirstOrDefault(a => a.EndsWith(clip, StringComparison.OrdinalIgnoreCase)) ?? ap.GetAnimationList().FirstOrDefault();
                if (name is not null) { ap.GetAnimation(name).LoopMode = Animation.LoopModeEnum.Linear; ap.Play(name); ap.Seek(0.37 * i, true); }
            }
            string label = Path.GetFileNameWithoutExtension(files[i]).Split('_')[0];
            _world.AddChild(new Label3D
            {
                Text = label.ToUpperInvariant(), FontSize = 48, PixelSize = 0.004f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                OutlineSize = 10, Position = new Vector3(x0 + i * spacing, 2.15f, 0),
            });
        }
        float width = Math.Max(files.Length * spacing, 3);
        _views.Add((new Vector3(0, 1.05f, width * 0.62f + 0.5f), new Vector3(0, 0.95f, 0)));
        _views.Add((new Vector3(width * 0.4f, 1.15f, width * 0.5f + 0.5f), new Vector3(0, 0.95f, 0)));
        _views.Add((new Vector3(x0 + 0.4f, 1.6f, 2.0f), new Vector3(x0, 1.45f, 0)));
        GoTo(0);
    }

    private void GoTo(int i)
    {
        if (i < 0 || i >= _views.Count) return;
        _camera.Position = _views[i].Eye;
        _camera.LookAtPoint(_views[i].At);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } k) return;
        if (k.Keycode >= Key.Key1 && k.Keycode <= Key.Key3) GoTo((int)(k.Keycode - Key.Key1));
        if (k.Keycode == Key.Escape) GetTree().ChangeSceneToFile("res://scenes/Boot.tscn");
    }

    public override void _Process(double delta)
    {
        if (_capture is null && _captureSide is null) return;
        _frames++;
        if (_frames == 90 && _capture is not null) { GetViewport().GetTexture().GetImage().SavePng(_capture); GD.Print($"LineupLab: captured {_capture}"); GoTo(1); }
        if (_frames == 150 && _captureSide is not null) { GoTo(1); }
        if (_frames == 180 && _captureSide is not null) { GetViewport().GetTexture().GetImage().SavePng(_captureSide); GD.Print($"LineupLab: captured {_captureSide}"); GoTo(2); }
        if (_frames == 240) { GetViewport().GetTexture().GetImage().SavePng((_capture ?? _captureSide!).Replace(".png", "_close.png")); GetTree().Quit(); }
    }
}
