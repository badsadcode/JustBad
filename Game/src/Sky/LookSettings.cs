using Godot;

namespace JustBad.Climate;

/// <summary>
/// Look Dev switches (docs/art/LOOK_DEV.md). Every look feature can be turned off for before/after comparisons;
/// shader-side features read global shader parameters set here.
/// </summary>
public static class LookSettings
{
    public static bool CloudShadows { get; private set; } = true;
    public static bool Caustics { get; private set; } = true;
    public static bool AntiTiling { get; private set; } = true;
    public static bool Grading { get; private set; } = true;
    public static bool Water { get; private set; } = true;

    public static void Set(bool? cloudShadows = null, bool? caustics = null, bool? antiTiling = null, bool? grading = null, bool? water = null)
    {
        Water = water ?? Water;
        CloudShadows = cloudShadows ?? CloudShadows;
        Caustics = caustics ?? Caustics;
        AntiTiling = antiTiling ?? AntiTiling;
        Grading = grading ?? Grading;
        Push();
    }

    public static void Push()
    {
        RenderingServer.GlobalShaderParameterSet("look_cloud_shadows", CloudShadows ? 1f : 0f);
        RenderingServer.GlobalShaderParameterSet("look_caustics", Caustics ? 1f : 0f);
        RenderingServer.GlobalShaderParameterSet("look_antitiling", AntiTiling ? 1f : 0f);
        RenderingServer.GlobalShaderParameterSet("look_water", Water ? 1f : 0f);
    }

    public static string Describe() =>
        $"[F5] cloud shadows {(CloudShadows ? "on" : "off")}  [F6] caustics {(Caustics ? "on" : "off")}  " +
        $"[F7] anti-tiling {(AntiTiling ? "on" : "off")}  [F8] grading {(Grading ? "on" : "off")}  [F9] water v2 (reflections, glow, whitecaps) {(Water ? "on" : "off")}";
}
