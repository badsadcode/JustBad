using System;
using Godot;
using JustBad.Core.Sky;
using JustBad.Water;
using JustBad.World;

namespace JustBad.Climate;

/// <summary>
/// Time of day and weather made visible (M1.6). Owns the WorldEnvironment, sun, moon and lightning lights, the sky
/// material, rain, and the global shader values other materials read (world_wetness, world_rain, world_wind).
/// Weather comes from Core's stateless <see cref="Weather"/>; changes are additionally smoothed here so a forced
/// change in a lab fades in over ~20 s instead of snapping. Lives under the scene root, not WorldRoot (nothing here
/// has a world position; rain is parented to the camera).
/// </summary>
public partial class Atmosphere : Node
{
    public static Atmosphere? Instance { get; private set; }

    /// <summary>Game hours since midnight of day 0.</summary>
    public double GameHours { get; set; } = 9.0;
    /// <summary>Game hours per real second. 1/60 = real time; default: a day in 24 minutes.</summary>
    public double ClockSpeed { get; set; } = 1.0 / 60.0;
    public bool ClockPaused { get; set; }

    public Weather Weather { get; } = new();
    public WeatherSample Current { get; private set; }
    public WorldEnvironment Environment { get; private set; } = null!;
    public DirectionalLight3D Sun { get; private set; } = null!;
    public Camera3D? Camera { get; set; }

    private DirectionalLight3D _moon = null!;
    private ShaderMaterial _sky = null!, _near = null!;
    private MeshInstance3D? _nearQuad, _shaftQuad;
    private ShaderMaterial _shafts = null!;
    private readonly ColorGrade _grade = new();
    private double _driftX, _driftZ, _cloudTime;
    private GpuParticles3D? _rain;
    private double _flash, _nextFlash = 3;
    private bool _first = true;
    private readonly RandomNumberGenerator _rng = new() { Seed = 1890 };

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    public override void _Ready()
    {
        // the clouds (D30, Baltic Drive / Thornwake): a 2D cloud map (where cloud is, how high it grows), shared with the
        // ground shadows, and two tiling 3D noises that carve the billows; the sky and the near pass read the same set
        _sky = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/sky.gdshader") };
        _near = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/clouds_near.gdshader"), RenderPriority = 99 };
        _shafts = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/sun_shafts.gdshader"), RenderPriority = 100 };   // D38
        _shafts.SetShaderParameter("intensity", System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--no-shafts") >= 0 ? 0f : 0.9f);
        _shafts.SetShaderParameter("contrast", 0.35f);
        var cloudMap = CloudNoise3D.CloudMap();
        SkyParam("cloud_tex", cloudMap);
        SkyParam("cloud_noise", CloudNoise3D.Create());
        SkyParam("cloud_fine_noise", CloudNoise3D.CreateDetail());
        RenderingServer.GlobalShaderParameterSet("cloud_noise_tex", cloudMap);   // same clouds for ground shadows (D24)
        LookSettings.Push();

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = _sky, ProcessMode = Sky.ProcessModeEnum.Incremental, RadianceSize = Sky.RadianceSizeEnum.Size128 },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            FogEnabled = true, FogAerialPerspective = 0.55f, FogSkyAffect = 0.0f,
            VolumetricFogLength = 160, VolumetricFogDetailSpread = 2,
            GlowEnabled = true, GlowIntensity = 0.35f, GlowBloom = 0.05f, GlowHdrThreshold = 1.4f,
        };
        Environment = new WorldEnvironment { Environment = env };
        AddChild(Environment);

        Sun = new DirectionalLight3D { Name = "Sun", ShadowEnabled = true, DirectionalShadowMaxDistance = 2500, ShadowBlur = 1.2f };
        _moon = new DirectionalLight3D { Name = "Moon", ShadowEnabled = false, DirectionalShadowMaxDistance = 400, ShadowBlur = 2,
            LightColor = new Color(0.62f, 0.72f, 1.0f), LightVolumetricFogEnergy = 1.2f };   // the fog catches it: a silver haze
        AddChild(Sun);
        AddChild(_moon);
        GraphicsSettings.Apply(this);
    }

    public override void _Process(double delta)
    {
        if (!ClockPaused) GameHours += delta * ClockSpeed;

        // weather: target from Core, smoothed here (first frame snaps)
        var target = Weather.Sample(GameHours);
        Current = _first ? target : Smooth(Current, target, 1 - Math.Exp(-delta / 6.0));
        _first = false;
        var w = Current;

        var sunDir = ToGodot(SkyClock.SunDirection(GameHours));
        double day = SkyClock.Daylight(GameHours);
        float elev = sunDir.Y;
        float sunset = Mathf.Clamp(1 - Mathf.Abs(elev) / 0.32f, 0, 1) * (float)Math.Clamp(day * 1.6 + 0.2, 0, 1);
        double phase = SkyClock.MoonPhase(GameHours);
        float moonLight = (float)(0.6 + 0.4 * (0.5 - 0.5 * Math.Cos(phase * 2 * Math.PI)));   // phases subtle (D31)

        // lights (D31, LightModel: keyed sun colour and strength; the moon a second, silver sun opposite it, rising as
        // it sets, phases shown subtly)
        var overcast = (float)(w.CloudCover * (0.35 + 0.65 * w.CloudDarkness));
        var light = LightModel.At(GameHours, overcast, w.Rain);
        var moonDir = ToGodot(light.MoonDirection);
        Sun.LookAtFromPosition(Vector3.Zero, -sunDir, Mathf.Abs(sunDir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        Sun.LightEnergy = light.SunEnergy;
        Sun.LightColor = new Color(light.SunColor.X, light.SunColor.Y, light.SunColor.Z);
        Sun.ShadowEnabled = Sun.LightEnergy > 0.05f && GraphicsSettings.Current.Shadows;
        Sun.Visible = Sun.LightEnergy > 0.001f;
        _moon.LookAtFromPosition(Vector3.Zero, -moonDir, Mathf.Abs(moonDir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        _moon.LightEnergy = light.MoonEnergy;
        _moon.LightColor = new Color(light.MoonColor.X, light.MoonColor.Y, light.MoonColor.Z);
        _moon.ShadowEnabled = light.MoonEnergy > 0.08f && GraphicsSettings.Current.Shadows;
        _moon.Visible = _moon.LightEnergy > 0.002f;

        // lightning
        _flash = Math.Max(0, _flash - delta * 6);
        if (w.Lightning > 0.3)
        {
            _nextFlash -= delta * w.Lightning;
            if (_nextFlash <= 0) { _flash = 1; _nextFlash = _rng.RandfRange(2, 14); }
        }
        float flash = (float)(_flash * (_flash > 0.6 || ((int)(_flash * 20) % 3 == 0) ? 1 : 0.3));

        // sky material (and the near clouds, which share its look uniforms)
        // clouds drift with the wind (3x real speed: at 1.6 km up, true speed looks frozen). The drift wraps at 600 km:
        // the 3D noises don't tile at that period, so the clouds jump once every few hours of storm (D30)
        double windX = Math.Cos(w.WindDirection), windZ = Math.Sin(w.WindDirection);
        _driftX = (_driftX + windX * w.WindSpeed * 3 * delta) % 600_000;
        _driftZ = (_driftZ + windZ * w.WindSpeed * 3 * delta) % 600_000;
        _cloudTime = (_cloudTime + delta) % 100_000;
        var origin = OriginService.Instance.Origin;
        double ox = (origin.X + _driftX) % 12000, oz = (origin.Z + _driftZ) % 12000;   // double, then wrap
        var camLocal = Camera?.GlobalPosition ?? Vector3.Zero;
        double camX = origin.X + camLocal.X, camY = origin.Y + camLocal.Y, camZ = origin.Z + camLocal.Z;
        SkyParam("sun_dir", sunDir);
        SkyParam("moon_dir", moonDir);
        SkyParam("moon_light", moonLight);
        SkyParam("daylight", (float)day);
        SkyParam("sunset", sunset);
        SkyParam("haze", (float)w.Haze);
        SkyParam("volumetric", GraphicsSettings.Current.VolumetricClouds);
        _sky.SetShaderParameter("cloud_cover", (float)w.CloudCover);
        _sky.SetShaderParameter("cloud_dark", (float)w.CloudDarkness);
        _sky.SetShaderParameter("flash", flash);
        // the volume (D30): base ~1.5 km above the sea, lower under a storm deck; storms greyer, denser and taller;
        // afternoon towers as Baltic Drive ships them (0.35), more with lightning about
        double storm = Math.Clamp(w.CloudDarkness * 1.1 - 0.1, 0, 1);
        double baseAboveSea = 1500 - 400 * w.CloudDarkness;
        RenderingServer.GlobalShaderParameterSet("cloud_state", new Vector4((float)(camX + _driftX), (float)(camZ + _driftZ), (float)w.CloudCover, (float)storm));
        RenderingServer.GlobalShaderParameterSet("cloud_types", new Vector4((float)(0.35 + 0.3 * w.Lightning), 0, 0, 0));
        RenderingServer.GlobalShaderParameterSet("cloud_more", new Vector4(0, (float)w.WindDirection, (float)_cloudTime, (float)Math.Min(baseAboveSea - camY, 2200)));
        RenderingServer.GlobalShaderParameterSet("cloud_wind", new Vector4((float)windX, (float)(w.WindSpeed / 8), (float)windZ, 0));
        RenderingServer.GlobalShaderParameterSet("cloud_offset_g", new Vector2((float)ox, (float)oz));
        RenderingServer.GlobalShaderParameterSet("cloud_cover_g", (float)w.CloudCover);
        RenderingServer.GlobalShaderParameterSet("sun_dir_g", sunDir);
        AttachNearClouds();
        _shafts.SetShaderParameter("sun_direction", sunDir);
        _shafts.SetShaderParameter("sun_color", new Color(light.SunColor.X, light.SunColor.Y, light.SunColor.Z));

        // colour grading (D31): the moment's grade as a lookup table — cool shadows and warm light, golden at golden hour,
        // blue at night, flat in rain (F8 to compare)
        var grade = Environment.Environment;
        grade.AdjustmentEnabled = LookSettings.Grading;
        grade.AdjustmentContrast = 1.0f;
        grade.AdjustmentSaturation = 1.0f;
        grade.AdjustmentBrightness = 1.0f;
        if (_grade.Update(light.Grade) || grade.AdjustmentColorCorrection is null) grade.AdjustmentColorCorrection = _grade.Texture;
        grade.TonemapExposure = light.Exposure;

        // environment: ambient, fog, exposure-ish
        var env = Environment.Environment;
        env.AmbientLightSkyContribution = 1.0f;
        env.AmbientLightEnergy = light.Ambient + flash * 2;   // grey days: soft light from everywhere; nights blue and readable
        env.BackgroundEnergyMultiplier = 1.0f;
        var horizon = HorizonColour(day, sunset, w);
        bool under = Ocean.Instance?.CameraUnderwater == true;
        if (under)
        {
            env.FogDensity = 0.045f;
            env.FogLightColor = new Color(0.04f, 0.28f, 0.32f) * (float)(0.2 + 0.8 * day);
            env.FogAerialPerspective = 0;
            env.VolumetricFogEnabled = false;
        }
        else
        {
            env.FogDensity = (float)(0.00001 + 0.00009 * w.Haze * w.Haze + 0.0002 * w.Rain);
            env.FogLightColor = horizon;
            env.FogAerialPerspective = 0.55f;
            env.VolumetricFogEnabled = GraphicsSettings.Current.VolumetricFog;
            env.VolumetricFogDensity = (float)(0.0004 + 0.010 * w.Rain + 0.002 * w.Haze);
            env.VolumetricFogAlbedo = horizon;
        }

        // values other shaders read
        RenderingServer.GlobalShaderParameterSet("world_wetness", (float)w.Wetness);
        RenderingServer.GlobalShaderParameterSet("world_rain", (float)w.Rain);
        RenderingServer.GlobalShaderParameterSet("world_wind",
            new Vector2((float)Math.Cos(w.WindDirection), (float)Math.Sin(w.WindDirection)) * (float)w.WindSpeed);
        Ocean.Instance?.SetSeaState(w.SeaState, w.WindDirection);

        UpdateRain(w);
    }

    private void SkyParam(string name, Variant value)
    {
        _sky.SetShaderParameter(name, value);
        _near.SetShaderParameter(name, value);
    }

    /// <summary>The clouds in front of the scene (clouds_near.gdshader) ride on the camera that draws: a full-screen quad.</summary>
    private void AttachNearClouds()
    {
        if (Camera is null || (_nearQuad is not null && IsInstanceValid(_nearQuad) && _nearQuad.GetParent() == Camera)) return;
        if (_nearQuad is not null && IsInstanceValid(_nearQuad)) _nearQuad.QueueFree();
        _nearQuad = new MeshInstance3D
        {
            Name = "NearClouds", Mesh = new QuadMesh { Size = new Vector2(2, 2) }, MaterialOverride = _near,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 16384, Position = new Vector3(0, 0, -1),
            GIMode = GeometryInstance3D.GIModeEnum.Disabled,
        };
        Camera.AddChild(_nearQuad);
        // sun shafts ride on the same camera (D38)
        if (_shaftQuad is not null && IsInstanceValid(_shaftQuad)) _shaftQuad.QueueFree();
        _shaftQuad = new MeshInstance3D
        {
            Name = "SunShafts", Mesh = new QuadMesh { Size = new Vector2(2, 2) }, MaterialOverride = _shafts,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 16384, Position = new Vector3(0, 0, -1),
            GIMode = GeometryInstance3D.GIModeEnum.Disabled,
        };
        Camera.AddChild(_shaftQuad);
        _near.SetShaderParameter("fog_depth", Environment.Environment.VolumetricFogLength * 1.02f + 1);
    }

    private static Color HorizonColour(double day, float sunset, WeatherSample w)
    {
        var night = new Color(0.06f, 0.085f, 0.15f);   // blue nights (D31)
        var dayC = new Color(0.62f, 0.76f, 0.92f);
        var dusk = new Color(1.0f, 0.55f, 0.30f);
        var c = night.Lerp(dayC, (float)day).Lerp(dusk, sunset * 0.3f);
        var grey = new Color(0.55f, 0.58f, 0.62f) * (float)(0.1 + 0.9 * day);
        return c.Lerp(grey, (float)(w.CloudCover * w.CloudDarkness * 0.8));
    }

    private void UpdateRain(WeatherSample w)
    {
        if (Camera is null) return;
        if (_rain is null)
        {
            var mat = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
                EmissionBoxExtents = new Vector3(35, 1, 35),
                Direction = Vector3.Down, Spread = 2, InitialVelocityMin = 13, InitialVelocityMax = 16, Gravity = Vector3.Zero,
            };
            var quad = new QuadMesh
            {
                Size = new Vector2(0.012f, 0.55f),
                Material = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    AlbedoColor = new Color(0.75f, 0.8f, 0.85f, 0.16f), BillboardMode = BaseMaterial3D.BillboardModeEnum.FixedY,
                    BillboardKeepScale = true,
                    // a drop passing right in front of the lens must not become a giant white bar
                    DistanceFadeMode = BaseMaterial3D.DistanceFadeModeEnum.PixelAlpha,
                    DistanceFadeMinDistance = 1.0f, DistanceFadeMaxDistance = 5.0f,
                },
            };
            _rain = new GpuParticles3D
            {
                Name = "Rain", Amount = 14000, Lifetime = 2.6, ProcessMaterial = mat, DrawPass1 = quad, LocalCoords = true,
                VisibilityAabb = new Aabb(new Vector3(-40, -45, -40), new Vector3(80, 60, 80)), Emitting = false,
                Position = new Vector3(0, 22, 0), FixedFps = 0,
            };
            Camera.AddChild(_rain);
        }
        bool under = Ocean.Instance?.CameraUnderwater == true;
        _rain.Emitting = w.Rain > 0.05 && !under;
        _rain.AmountRatio = (float)Math.Clamp(w.Rain, 0, 1);
        var wind = new Vector3((float)Math.Cos(w.WindDirection), 0, (float)Math.Sin(w.WindDirection)) * (float)w.WindSpeed * 0.5f;
        ((ParticleProcessMaterial)_rain.ProcessMaterial).Direction = (Vector3.Down * 14 + wind).Normalized();
        _rain.GlobalRotation = Vector3.Zero;   // keep the box level whatever the camera does
    }

    private static WeatherSample Smooth(WeatherSample a, WeatherSample b, double t)
    {
        double L(double x, double y) => x + (y - x) * t;
        double ang = a.WindDirection + Math.IEEERemainder(b.WindDirection - a.WindDirection, 2 * Math.PI) * t;
        return new WeatherSample(b.Kind, L(a.CloudCover, b.CloudCover), L(a.CloudDarkness, b.CloudDarkness), L(a.Rain, b.Rain),
            L(a.WindSpeed, b.WindSpeed), ang, L(a.SeaState, b.SeaState), L(a.Haze, b.Haze), L(a.Wetness, b.Wetness), L(a.Lightning, b.Lightning));
    }

    private static Vector3 ToGodot(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}
