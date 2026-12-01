using System;
using Godot;
using JustBad.Core.Sky;

namespace JustBad.Climate;

/// <summary>
/// The grade of the moment (D31, <see cref="LightModel.Grade"/>) as a 3D colour lookup table (32³) on the environment's
/// colour correction: applied after tone mapping to everything on screen, sky and sea included, at no per-pixel cost
/// beyond one texture read. Split toning as in Baltic Drive's ColorGrading: lift, contrast around mid grey, saturation
/// around the luma, then the shadows and the highlights multiplied toward their tints. Rebuilt (a few ms) only when the
/// grade has moved noticeably.
/// </summary>
public sealed class ColorGrade
{
    private const int N = 32;
    private LightModel.Grade? _built;
    public ImageTexture3D? Texture { get; private set; }

    /// <summary>Rebuilds the table if <paramref name="g"/> differs enough from the last one; true when it did.</summary>
    public bool Update(LightModel.Grade g)
    {
        if (_built is { } b && Close(b, g)) return false;
        Texture = Build(g);
        _built = g;
        return true;
    }

    private static bool Close(LightModel.Grade a, LightModel.Grade b) =>
        (a.ShadowTint - b.ShadowTint).Length() < 0.004f && (a.HighlightTint - b.HighlightTint).Length() < 0.004f
        && Math.Abs(a.Saturation - b.Saturation) < 0.004f && Math.Abs(a.Contrast - b.Contrast) < 0.003f && Math.Abs(a.Lift - b.Lift) < 0.001f;

    private static ImageTexture3D Build(LightModel.Grade g)
    {
        var slices = new Godot.Collections.Array<Image>();
        for (int b = 0; b < N; b++)
        {
            var bytes = new byte[N * N * 3];
            for (int gr = 0; gr < N; gr++)
                for (int r = 0; r < N; r++)
                {
                    var o = Apply(g, new Vector3(r, gr, b) / (N - 1));
                    int i = (gr * N + r) * 3;
                    bytes[i] = (byte)Math.Round(Math.Clamp(o.X, 0, 1) * 255);
                    bytes[i + 1] = (byte)Math.Round(Math.Clamp(o.Y, 0, 1) * 255);
                    bytes[i + 2] = (byte)Math.Round(Math.Clamp(o.Z, 0, 1) * 255);
                }
            slices.Add(Image.CreateFromData(N, N, false, Image.Format.Rgb8, bytes));
        }
        var tex = new ImageTexture3D();
        tex.Create(Image.Format.Rgb8, N, N, N, false, slices);
        return tex;
    }

    private static float Luma(Vector3 c) => c.X * .2126f + c.Y * .7152f + c.Z * .0722f;

    private static Vector3 Apply(LightModel.Grade g, Vector3 c)
    {
        c = new Vector3(g.Lift, g.Lift, g.Lift) + c * (1 - g.Lift);
        c = (c - new Vector3(.45f, .45f, .45f)) * g.Contrast + new Vector3(.45f, .45f, .45f);
        float l = Luma(c);
        c = new Vector3(l, l, l) + (c - new Vector3(l, l, l)) * g.Saturation;
        l = Math.Clamp(Luma(c), 0, 1);
        float sh = 1 - Mathf.SmoothStep(0, .55f, l), hi = Mathf.SmoothStep(.45f, 1, l);
        Vector3 V(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
        c = c.Lerp(c * V(g.ShadowTint), sh);
        c = c.Lerp(c * V(g.HighlightTint), hi);
        return c;
    }
}
