using System;
using Godot;

namespace JustBad.Climate;

/// <summary>
/// Graphics presets (M1.6 scaffold; the full options menu is M11). One record per preset; <see cref="Apply"/> pushes
/// the current one to the environment, sun and viewport.
/// </summary>
public static class GraphicsSettings
{
    public sealed record Preset(
        string Name, bool Shadows, int ShadowSize, float ShadowDistance, bool Ssao, bool Ssr, bool Ssil,
        bool VolumetricFog, bool Sdfgi, Viewport.Msaa Msaa, float RenderScale, bool VolumetricClouds);

    public static readonly Preset[] All =
    {
        new("Low",    true, 2048, 900,  false, false, false, false, false, Viewport.Msaa.Disabled, 0.75f, false),
        new("Medium", true, 4096, 1800, true,  false, false, false, false, Viewport.Msaa.Msaa2X,  1.0f,  false),
        new("High",   true, 8192, 2500, true,  true,  false, true,  false, Viewport.Msaa.Msaa2X,  1.0f,  true),
        new("Ultra",  true, 8192, 3500, true,  true,  true,  true,  true,  Viewport.Msaa.Msaa4X,  1.0f,  true),
    };

    public static int Index { get; private set; } = 2;

    /// <summary>Command-line / benchmark override of the preset's 3D render scale (null = use the preset).</summary>
    public static float? RenderScaleOverride { get; set; }   // High: the M1 target on Tom's RTX 3080
    public static Preset Current => All[Index];

    public static void Cycle(Atmosphere a) { Index = (Index + 1) % All.Length; Apply(a); }

    public static void Apply(Atmosphere a)
    {
        var p = Current;
        var env = a.Environment.Environment;
        env.SsaoEnabled = p.Ssao;
        env.SsrEnabled = p.Ssr;
        env.SsilEnabled = p.Ssil;
        env.VolumetricFogEnabled = p.VolumetricFog;
        // SDFGI follows the camera in world space; with a floating origin every rebase invalidates its cascades.
        // Ultra-only and experimental until measured over long flights (D17).
        env.SdfgiEnabled = p.Sdfgi;
        a.Sun.DirectionalShadowMaxDistance = p.ShadowDistance;
        RenderingServer.DirectionalShadowAtlasSetSize(p.ShadowSize, true);
        var vp = a.GetViewport();
        vp.Msaa3D = p.Msaa;
        vp.Scaling3DScale = RenderScaleOverride ?? p.RenderScale;
    }
}
