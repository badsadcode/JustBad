using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using JustBad.Climate;
using JustBad.Core.World;
using JustBad.World;

namespace JustBad.Labs;

/// <summary>
/// The tree palette on show (D32): every species of Game/assets/vegetation in rows by where it will grow (coast,
/// mangroves, jungle giants and canopy, jungle floor and plantations, towns, dry land and highlands), forms A and B
/// side by side, named, under the game's own sky, light and wind. For Tom to approve the look before anything is
/// planted on the islands.
/// Keys: F4 pixel-art / original textures, L level of detail (auto / near / far), M names, T/Shift+T hour,
/// Y weather, 1–6 viewpoints, F1 HUD, Esc launcher.
/// Command line (with --lab=vegetation): --test (headless: every species loads, the right size, standing on y=0;
/// one JUSTBAD_VEGETATION line), --capture=dir (every viewpoint → view_N.png), --only=N, --time=h, --weather=kind,
/// --photo (original textures), --lod=0|1.
/// </summary>
public partial class VegetationLab : Node3D
{
    private static readonly (string Title, string[] Zones)[] Rows =
    {
        ("Coast: beach and strand", new[] { "beach", "strand" }),
        ("Mangroves", new[] { "mangrove" }),
        ("Jungle giants and canopy", new[] { "jungle_emergent", "jungle_canopy", "jungle_gap" }),
        ("Jungle floor and plantations", new[] { "jungle_under", "plantation", "ground" }),
        ("Towns and resorts", new[] { "town" }),
        ("Dry land, pine forest, highlands", new[] { "dry", "pine", "montane" }),
    };

    private OriginService _origin = null!;
    private Node3D _world = null!;
    private FlyCamera _camera = null!;
    private Atmosphere? _atmosphere;
    private readonly List<(MeshInstance3D Near, MeshInstance3D Far)> _trees = new();
    private readonly List<Label3D> _labels = new();
    private readonly List<(Vector3 Eye, Vector3 At, string Name)> _views = new();
    private (Vector3 Eye, Vector3 At) _backlit;
    private int _lodMode;            // 0 auto, 1 near only, 2 far only
    private Label? _hud;
    private string? _captureDir;
    private int _captureIndex = -1, _captureOnly = -1, _wait;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        bool test = args.Contains("--test");
        _captureDir = args.FirstOrDefault(a => a.StartsWith("--capture="))?["--capture=".Length..];
        string? only = args.FirstOrDefault(a => a.StartsWith("--only="))?["--only=".Length..];
        if (only is not null) _captureOnly = int.Parse(only) - 1;
        if (args.Contains("--photo")) Vegetation.SetPixelMode(false);
        string? lod = args.FirstOrDefault(a => a.StartsWith("--lod="))?["--lod=".Length..];
        if (lod is not null) _lodMode = int.Parse(lod) + 1;

        _origin = OriginService.Instance;
        _origin.Reset(WorldPos.Zero);
        _world = new Node3D { Name = "World" };
        AddChild(_world);
        _origin.WorldRoot = _world;

        if (test) { RunTest(); return; }

        _atmosphere = new Atmosphere { Name = "Atmosphere", GameHours = 10, ClockPaused = true };
        AddChild(_atmosphere);
        string? time = args.FirstOrDefault(a => a.StartsWith("--time="))?["--time=".Length..];
        if (time is not null) _atmosphere.GameHours = double.Parse(time, System.Globalization.CultureInfo.InvariantCulture);
        string? weather = args.FirstOrDefault(a => a.StartsWith("--weather="))?["--weather=".Length..];
        _atmosphere.Weather.Forced = weather is null ? Core.Sky.WeatherKind.Fair : Enum.Parse<Core.Sky.WeatherKind>(weather, true);

        _camera = new FlyCamera { Name = "Camera", BaseSpeed = 12 };
        _world.AddChild(_camera);
        _origin.Focus = _camera;
        _origin.AutoRebase = false;
        _atmosphere.Camera = _camera;

        float depth = BuildRows();
        BuildGround(depth);
        BuildHud();
        ApplyLod();
        GoTo(_captureOnly >= 0 ? _captureOnly : 0);
        if (_captureDir is not null) { DirAccess.MakeDirRecursiveAbsolute(_captureDir); _captureIndex = Math.Max(_captureOnly, 0); }
    }

    public override void _ExitTree()
    {
        if (_origin is null) return;
        if (_origin.WorldRoot == _world) _origin.WorldRoot = null;
        if (_origin.Focus == _camera) _origin.Focus = null;
    }

    /// <summary>Plants the rows (each species once, in the row of its first zone); returns how deep the field is.</summary>
    private float BuildRows()
    {
        var placed = new HashSet<string>();
        float z = 0;
        foreach (var (title, zones) in Rows)
        {
            var species = Vegetation.All.Where(s => !placed.Contains(s.Id) && zones.Contains(s.PrimaryZone)).OrderBy(s => s.Height).ToList();
            if (species.Count == 0) continue;
            float x = 0, rowDepth = 0, tallest = 0;
            foreach (var s in species)
            {
                placed.Add(s.Id);
                foreach (var form in new[] { "A", "B" })
                {
                    var near = Vegetation.Mesh(s, form, 0);
                    var far = Vegetation.Mesh(s, form, 1);
                    var b = near.GetAabb();
                    float width = Math.Max(Math.Max(b.Size.X, b.Size.Z), 1.2f);
                    var pos = new Vector3(x + width / 2 - (b.Position.X + b.Size.X / 2), 0, z);
                    var n = new MeshInstance3D { Mesh = near, Position = pos, Name = $"{s.Id}_{form}" };
                    var f = new MeshInstance3D { Mesh = far, Position = pos, Name = $"{s.Id}_{form}_far" };
                    _world.AddChild(n);
                    _world.AddChild(f);
                    _trees.Add((n, f));
                    x += width + 1.5f;
                    rowDepth = Math.Max(rowDepth, b.Size.Z);
                    tallest = Math.Max(tallest, b.End.Y);
                    if (form == "A")
                    {
                        var label = new Label3D
                        {
                            Text = $"{s.CommonName}\n{s.ScientificName} · {s.Height:0.#} m",
                            FontSize = 40, PixelSize = 0.006f + 0.0012f * s.Height, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                            OutlineSize = 10, Position = pos + new Vector3(0, b.End.Y + 0.8f + 0.05f * s.Height, 0),
                        };
                        _world.AddChild(label);
                        _labels.Add(label);
                    }
                }
                x += 2.5f;
            }
            var rowLabel = new Label3D
            {
                Text = title, FontSize = 64, PixelSize = 0.02f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, OutlineSize = 14,
                Modulate = new Color(1, 0.9f, 0.5f), Position = new Vector3(-12, 3, z),
            };
            _world.AddChild(rowLabel);
            _labels.Add(rowLabel);
            // viewpoint: in front of the row (−z side), far enough back to see its height
            float back = Math.Clamp(tallest * 1.1f, 14, 55);
            float mid = Math.Min(x * 0.5f, 60);
            _views.Add((new Vector3(mid - back * 0.4f, 1.8f + tallest * 0.12f, z - back), new Vector3(mid, tallest * 0.4f, z), title));
            if (title.StartsWith("Jungle giants")) _backlit = (new Vector3(Math.Min(x, 160) + 25, 4, z - 6), new Vector3(Math.Min(x, 160) - 60, 16, z));
            z += Math.Max(rowDepth, 10) + 22;
        }
        // an overview, and a close look at one crown (the pixels)
        _views.Insert(0, (new Vector3(-40, 60, -60), new Vector3(60, 0, z * 0.45f), "Overview"));
        var kapok = _trees.First(t => t.Near.Name == "kapok_A").Near.Position;
        _views.Add((kapok + new Vector3(-9, 22, -16), kapok + new Vector3(0, 21, 0), "Close: the kapok's crown"));
        // looking west along the jungle giants: into a low evening sun (the leaves lit through; try --time=17)
        _views.Add((_backlit.Eye, _backlit.At, "Into the sun (west) along the jungle giants"));
        return z;
    }

    private void BuildGround(float depth)
    {
        var grass = GD.Load<Texture2D>("res://assets/textures/pixel/terrain/terrain_grass_albedo.png");
        float size = Math.Max(depth + 200, 800);
        var mat = new StandardMaterial3D
        {
            AlbedoTexture = grass, TextureFilter = BaseMaterial3D.TextureFilterEnum.NearestWithMipmapsAnisotropic,
            Uv1Scale = new Vector3(size / 4, size / 4, 1), Roughness = 0.95f,
        };
        _world.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(size, size) }, MaterialOverride = mat, Position = new Vector3(150, 0, depth / 2) });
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

    private void ApplyLod()
    {
        foreach (var (near, far) in _trees)
        {
            var s = Vegetation.Get(near.Name.ToString()[..near.Name.ToString().LastIndexOf('_')]);
            float swap = 35 + 4 * s.Height;   // near detail out to ~35 m plus four tree heights
            near.Visible = _lodMode != 2;
            far.Visible = _lodMode != 1;
            near.VisibilityRangeEnd = _lodMode == 0 ? swap : 0;
            near.VisibilityRangeEndMargin = _lodMode == 0 ? 4 : 0;
            far.VisibilityRangeBegin = _lodMode == 0 ? swap : 0;
            far.VisibilityRangeBeginMargin = _lodMode == 0 ? 4 : 0;
            near.VisibilityRangeFadeMode = far.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
        }
    }

    private void GoTo(int i)
    {
        if (i < 0 || i >= _views.Count) return;
        var v = _views[i];
        _camera.Position = v.Eye;
        _camera.LookAtPoint(v.At);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } k) return;
        if (k.Keycode >= Key.Key1 && k.Keycode <= Key.Key9) GoTo((int)(k.Keycode - Key.Key1));
        if (k.Keycode == Key.F4) Vegetation.SetPixelMode(!Vegetation.PixelMode);
        if (k.Keycode == Key.L) { _lodMode = (_lodMode + 1) % 3; ApplyLod(); }
        if (k.Keycode == Key.M) foreach (var l in _labels) l.Visible = !l.Visible;
        if (k.Keycode == Key.F1 && _hud is not null) _hud.Visible = !_hud.Visible;
        if (_atmosphere is not null)
        {
            if (k.Keycode == Key.T) _atmosphere.GameHours += k.ShiftPressed ? -1 : 1;
            if (k.Keycode == Key.Y)
            {
                var w = _atmosphere.Weather;
                w.Forced = w.Forced is null ? Core.Sky.WeatherKind.Clear : w.Forced == Core.Sky.WeatherKind.Storm ? null : w.Forced + 1;
            }
        }
        if (k.Keycode == Key.Escape) GetTree().ChangeSceneToFile("res://scenes/Boot.tscn");
    }

    public override void _Process(double delta)
    {
        if (_hud is not null && _hud.Visible && _atmosphere is not null)
        {
            var w = _atmosphere.Current;
            _hud.Text = $"VEGETATION LAB — {Vegetation.All.Count} species, {_trees.Count} trees   (1–{_views.Count} viewpoints, right mouse look, WASD/QE)\n"
                + $"[F4] textures: {(Vegetation.PixelMode ? "pixel art" : "original")}   [L] detail: {(_lodMode switch { 0 => "auto", 1 => "near (LOD0)", _ => "far (LOD1)" })}   [M] names   "
                + $"[T] hour {_atmosphere.GameHours % 24:00.0}   [Y] weather {w.Kind} wind {w.WindSpeed:0} m/s   fps {Engine.GetFramesPerSecond():0}";
        }
        if (_captureIndex < 0) return;
        if (++_wait < 90) return;   // let the sky, shadows and the first textures settle
        string file = $"{_captureDir}/view_{_captureIndex + 1}.png";
        GetViewport().GetTexture().GetImage().SavePng(file);
        GD.Print($"VegetationLab: captured {file} ({_views[_captureIndex].Name})");
        _captureIndex++;
        _wait = 0;
        if (_captureIndex >= _views.Count || _captureOnly >= 0) { GetTree().Quit(); return; }
        GoTo(_captureIndex);
    }

    // ------------------------------------------------------------------ headless checks

    private void RunTest()
    {
        int ok = 0;
        foreach (var s in Vegetation.All)
        {
            var fails = new List<string>();
            foreach (var form in new[] { "A", "B" })
                for (int lod = 0; lod <= 1; lod++)
                {
                    Mesh m;
                    try { m = Vegetation.Mesh(s, form, lod); }
                    catch (Exception e) { fails.Add($"{form}{lod}: {e.Message}"); continue; }
                    var b = m.GetAabb();
                    float want = s.Forms[form].HeightM;
                    if (Math.Abs(b.End.Y - b.Position.Y - want) > want * 0.1f + 0.05f) fails.Add($"{form}{lod} is {b.Size.Y:0.0} m tall, catalogue {want:0.0}");
                    if (b.Position.Y < -0.6f || b.Position.Y > 0.3f) fails.Add($"{form}{lod} base at {b.Position.Y:0.00} m");
                    if (m.GetSurfaceCount() != s.Materials.Count) fails.Add($"{form}{lod} has {m.GetSurfaceCount()} surfaces for {s.Materials.Count} materials");
                    for (int i = 0; i < m.GetSurfaceCount(); i++)
                        if (m.SurfaceGetMaterial(i) is not ShaderMaterial) fails.Add($"{form}{lod} surface {i} kept its imported material");
                }
            GD.Print($"  {s.Id,-22} {s.Height,5:0.0} m  {string.Join(",", s.Zones)}  {(fails.Count == 0 ? "ok" : "FAIL: " + string.Join("; ", fails))}");
            if (fails.Count == 0) ok++;
        }
        bool pass = Vegetation.All.Count >= 40 && ok == Vegetation.All.Count;
        GD.Print($"JUSTBAD_VEGETATION species={Vegetation.All.Count} ok={ok} RESULT={(pass ? "PASS" : "FAIL")}");
        GetTree().Quit(pass ? 0 : 1);
    }
}
