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
    private ShaderMaterial _sky = null!;
    private GpuParticles3D? _rain;
    private Vector2 _cloudDrift;
    private double _flash, _nextFlash = 3;
    private bool _first = true;
    private readonly RandomNumberGenerator _rng = new() { Seed = 1890 };

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    public override void _Ready()
    {
        var cloudNoise = new FastNoiseLite
        {
            NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Frequency = 0.008f, Seed = 77,
            FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 5,
        };
        _sky = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/sky.gdshader") };
        var cloudTex = new NoiseTexture2D { Width = 1024, Height = 1024, Seamless = true, Noise = cloudNoise, GenerateMipmaps = true, Normalize = true };
        _sky.SetShaderParameter("cloud_noise", cloudTex);
        var detailNoise = new FastNoiseLite
        {
            NoiseType = FastNoiseLite.NoiseTypeEnum.Cellular, Frequency = 0.08f, Seed = 99,
            CellularReturnType = FastNoiseLite.CellularReturnTypeEnum.Distance, FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 3,
        };
        _sky.SetShaderParameter("cloud_detail", new NoiseTexture3D { Width = 64, Height = 64, Depth = 64, Seamless = true, Noise = detailNoise, Normalize = true });
        RenderingServer.GlobalShaderParameterSet("cloud_noise_tex", cloudTex);   // same clouds for ground shadows (D24)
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
        _moon = new DirectionalLight3D { Name = "Moon", ShadowEnabled = false, LightColor = new Color(0.62f, 0.70f, 0.95f) };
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
        var moonDir = ToGodot(SkyClock.MoonDirection(GameHours));
        double day = SkyClock.Daylight(GameHours);
        float elev = sunDir.Y;
        float sunset = Mathf.Clamp(1 - Mathf.Abs(elev) / 0.32f, 0, 1) * (float)Math.Clamp(day * 1.6 + 0.2, 0, 1);
        double phase = SkyClock.MoonPhase(GameHours);
        float moonLight = (float)(0.5 - 0.5 * Math.Cos(phase * 2 * Math.PI));

        // lights
        var overcast = (float)(w.CloudCover * (0.35 + 0.65 * w.CloudDarkness));
        Sun.LookAtFromPosition(Vector3.Zero, -sunDir, Mathf.Abs(sunDir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        Sun.LightEnergy = (float)(1.5 * Mathf.SmoothStep(-0.03f, 0.12f, elev) * (1 - 0.8 * overcast));
        Sun.LightColor = new Color(1.0f, 0.62f, 0.38f).Lerp(new Color(1.0f, 0.96f, 0.91f), Mathf.SmoothStep(0.0f, 0.45f, elev));
        Sun.ShadowEnabled = Sun.LightEnergy > 0.05f && GraphicsSettings.Current.Shadows;
        Sun.Visible = Sun.LightEnergy > 0.001f;
        _moon.LookAtFromPosition(Vector3.Zero, -moonDir, Mathf.Abs(moonDir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        _moon.LightEnergy = (float)(0.14 * moonLight * (1 - day) * Mathf.SmoothStep(-0.02f, 0.1f, moonDir.Y) * (1 - 0.7 * overcast));
        _moon.Visible = _moon.LightEnergy > 0.002f;

        // lightning
        _flash = Math.Max(0, _flash - delta * 6);
        if (w.Lightning > 0.3)
        {
            _nextFlash -= delta * w.Lightning;
            if (_nextFlash <= 0) { _flash = 1; _nextFlash = _rng.RandfRange(2, 14); }
        }
        float flash = (float)(_flash * (_flash > 0.6 || ((int)(_flash * 20) % 3 == 0) ? 1 : 0.3));

        // sky material
        // clouds drift with the wind (3x real speed: at 1.6 km up, true speed looks frozen)
        _cloudDrift += new Vector2((float)Math.Cos(w.WindDirection), (float)Math.Sin(w.WindDirection)) * (float)(w.WindSpeed * 3 * delta);
        var origin = OriginService.Instance.Origin;
        double ox = (origin.X + _cloudDrift.X) % 12000, oz = (origin.Z + _cloudDrift.Y) % 12000;   // double, then wrap
        _sky.SetShaderParameter("sun_dir", sunDir);
        _sky.SetShaderParameter("moon_dir", moonDir);
        _sky.SetShaderParameter("moon_light", moonLight);
        _sky.SetShaderParameter("daylight", (float)day);
        _sky.SetShaderParameter("sunset", sunset);
        _sky.SetShaderParameter("cloud_cover", (float)w.CloudCover);
        _sky.SetShaderParameter("cloud_dark", (float)w.CloudDarkness);
        _sky.SetShaderParameter("haze", (float)w.Haze);
        _sky.SetShaderParameter("flash", flash);
        _sky.SetShaderParameter("cloud_offset", new Vector2((float)ox, (float)oz));
        // volumetric deck: storms sit lower and build much taller (D25); fair-weather cumulus are about as tall as
        // they are wide (a few hundred metres), so the layer stays thin until the weather darkens (D29)
        _sky.SetShaderParameter("volumetric", GraphicsSettings.Current.VolumetricClouds);
        _sky.SetShaderParameter("cloud_base", (float)(1300 - 350 * w.CloudDarkness));
        _sky.SetShaderParameter("cloud_thickness", (float)(420 + 2300 * w.CloudDarkness * w.CloudDarkness));
        RenderingServer.GlobalShaderParameterSet("cloud_offset_g", new Vector2((float)ox, (float)oz));
        RenderingServer.GlobalShaderParameterSet("cloud_cover_g", (float)w.CloudCover);
        RenderingServer.GlobalShaderParameterSet("sun_dir_g", sunDir);

        // colour grading: a touch more contrast and saturation; warmer at golden hour (F8 to compare)
        var grade = Environment.Environment;
        grade.AdjustmentEnabled = LookSettings.Grading;
        grade.AdjustmentContrast = 1.07f;
        grade.AdjustmentSaturation = 1.08f + 0.08f * sunset;
        grade.AdjustmentBrightness = 1.0f;

        // environment: ambient, fog, exposure-ish
        var env = Environment.Environment;
        env.AmbientLightSkyContribution = 1.0f;
        env.AmbientLightEnergy = (float)((0.35 + 0.65 * day) * (1 + 0.7 * overcast)) + flash * 2;   // grey days: soft light from everywhere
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

    private static Color HorizonColour(double day, float sunset, WeatherSample w)
    {
        var night = new Color(0.012f, 0.02f, 0.035f);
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
