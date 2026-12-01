using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using JustBad.Core.World;

namespace JustBad.World;

/// <summary>
/// Tree impostors (D34; Baltic Drive's TreeImpostors from Thornwake). Beyond a few hundred metres a tree is a few pixels
/// tall, yet a 3D tree still sends thousands of leaf triangles (with alpha cut-outs) through the GPU. An impostor draws
/// the same tree as one quad showing a picture of its own model. At start-up every palette species (form A, near
/// model) is rendered unlit from 8 sides around and from straight above — colour, and its crown-bent normal — at
/// <see cref="Resolution"/> pixels square into two texture arrays (layer = species × 9 + view); vegetation_impostor
/// blends the two side views nearest the camera and lights them like the 3D leaves.
/// </summary>
public sealed class VegetationImpostors
{
    public const int Views = 8, Frames = Views + 1, Resolution = 128;

    public bool Ready { get; private set; }
    public bool Baking { get; private set; }
    public ShaderMaterial Material { get; } = new() { Shader = GD.Load<Shader>("res://shaders/vegetation_impostor.gdshader") };
    /// <summary>Unit quad (x in [-0.5, 0.5], y in [0, 1]); the shader places it per instance.</summary>
    public ArrayMesh Quad { get; }
    private readonly Vector4[] _sizes = new Vector4[64];

    public VegetationImpostors()
    {
        Quad = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { new Vector3(-.5f, 0, 0), new Vector3(.5f, 0, 0), new Vector3(.5f, 1, 0), new Vector3(-.5f, 1, 0) };
        arrays[(int)Mesh.ArrayType.TexUV] = new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0) };
        arrays[(int)Mesh.ArrayType.Normal] = new[] { Vector3.Back, Vector3.Back, Vector3.Back, Vector3.Back };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 2, 1, 0, 3, 2 };
        Quad.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        // moved in the vertex shader: a box generous enough for any tree (the tallest is ~46 m), so culling never drops one
        Quad.CustomAabb = new Aabb(new Vector3(-40, -5, -40), new Vector3(80, 70, 80));
    }

    /// <summary>Renders every species' views (a batch of species per pair of frames) under <paramref name="host"/>.</summary>
    public async void Bake(Node host)
    {
        if (Ready || Baking) return;
        if (DisplayServer.GetName() == "headless") { Ready = true; return; }   // headless runs draw nothing
        Baking = true;
        ulong started = Time.GetTicksMsec();
        var bakeShader = GD.Load<Shader>("res://shaders/vegetation_impostor_bake.gdshader");
        var palette = VegetationScatter.Palette;
        int species = palette.Length;
        var albedoAt = new Image[species * Frames];
        var normalAt = new Image[species * Frames];
        const int Batch = 10;
        for (int first = 0; first < species; first += Batch)
        {
            int count = Math.Min(Batch, species - first);
            var viewports = new List<SubViewport>();
            var materials = new List<ShaderMaterial>();
            for (int s = first; s < first + count; s++)
            {
                var sp = Vegetation.Get(palette[s]);
                var mesh = Vegetation.Mesh(sp, "A", 0);
                var world = new World3D();
                var instance = new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
                {
                    var bake = BakeMaterial(bakeShader, mesh.SurfaceGetMaterial(surface) as ShaderMaterial);
                    instance.SetSurfaceOverrideMaterial(surface, bake);
                    materials.Add(bake);
                }
                var box = mesh.GetAabb();
                float half = Math.Max(Math.Max(Math.Abs(box.Position.X), Math.Abs(box.End.X)), Math.Max(Math.Abs(box.Position.Z), Math.Abs(box.End.Z)));
                float size = Math.Max(1, Math.Max(box.Size.Y, half * 2) * 1.04f);
                float bottom = box.Position.Y - size * .01f;
                var centre = new Vector3(0, bottom + size * .5f, 0);
                _sizes[s] = new Vector4(size, bottom, 0, 0);
                for (int v = 0; v < Frames; v++)
                {
                    var vp = new SubViewport
                    {
                        Size = new Vector2I(Resolution, Resolution), TransparentBg = true, OwnWorld3D = false, World3D = world,
                        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, Msaa3D = Viewport.Msaa.Disabled,
                        ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled, UseTaa = false,
                    };
                    var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Current = true, Size = size, Near = .05f, Far = size * 4 };
                    vp.AddChild(camera);
                    if (v == 0) vp.AddChild(instance);
                    host.AddChild(vp);
                    if (v < Views)
                    {
                        float a = v * Mathf.Tau / Views;
                        camera.LookAtFromPosition(centre + new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * size * 2, centre, Vector3.Up);
                    }
                    else camera.LookAtFromPosition(centre + Vector3.Up * size * 2, centre, Vector3.Forward);
                    viewports.Add(vp);
                }
            }
            for (int mode = 0; mode < 2; mode++)
            {
                foreach (var m in materials) m.SetShaderParameter("mode", mode);
                foreach (var vp in viewports) vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                for (int i = 0; i < viewports.Count; i++)
                {
                    var image = viewports[i].GetTexture().GetImage();
                    image.Convert(Image.Format.Rgba8);
                    (mode == 0 ? albedoAt : normalAt)[first * Frames + i] = image;
                }
            }
            foreach (var vp in viewports) vp.QueueFree();
        }
        // fill the transparent pixels with the nearest leaf colour, so the smaller mip levels don't darken the edges
        var all = albedoAt.Concat(normalAt).ToArray();
        var data = all.Select(i => i.GetData()).ToArray();
        Parallel.For(0, all.Length, k => data[k] = Dilate(data[k], Resolution, Resolution));
        for (int k = 0; k < all.Length; k++)
        {
            all[k].SetData(Resolution, Resolution, false, Image.Format.Rgba8, data[k]);
            all[k].GenerateMipmaps();
        }
        var albedoArray = new Texture2DArray();
        albedoArray.CreateFromImages(new Godot.Collections.Array<Image>(albedoAt));
        var normalArray = new Texture2DArray();
        normalArray.CreateFromImages(new Godot.Collections.Array<Image>(normalAt));
        Material.SetShaderParameter("albedo_frames", albedoArray);
        Material.SetShaderParameter("normal_frames", normalArray);
        Material.SetShaderParameter("species_size", _sizes);
        Material.SetShaderParameter("views", Views);
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--impostor-dump=")) is { } dump)
        {
            string dir = dump["--impostor-dump=".Length..];
            DirAccess.MakeDirRecursiveAbsolute(dir);
            for (int s = 0; s < species; s++) { Strip(albedoAt, s * Frames).SavePng($"{dir}/albedo_{palette[s]}.png"); Strip(normalAt, s * Frames).SavePng($"{dir}/normal_{palette[s]}.png"); }
        }
        Ready = true; Baking = false;
        GD.Print($"Tree impostors baked: {species} species × {Frames} views in {Time.GetTicksMsec() - started} ms");
    }

    /// <summary>An unlit bake material with the same texture, vertex colours, cut-out and crown as the tree's own.</summary>
    private static ShaderMaterial BakeMaterial(Shader shader, ShaderMaterial? source)
    {
        var bake = new ShaderMaterial { Shader = shader };
        if (source is null) return bake;
        bool foliage = source.Shader.ResourcePath.EndsWith("leaves.gdshader");
        bake.SetShaderParameter("albedo_tex", source.GetShaderParameter("albedo_tex"));
        bake.SetShaderParameter("foliage", foliage);
        bake.SetShaderParameter("use_vertex_color", source.GetShaderParameter("use_vertex_color"));
        if (foliage)
        {
            bake.SetShaderParameter("alpha_cutoff", source.GetShaderParameter("alpha_cutoff"));
            bake.SetShaderParameter("crown_centre", source.GetShaderParameter("crown_centre"));
            bake.SetShaderParameter("crown_extent", source.GetShaderParameter("crown_extent"));
        }
        return bake;
    }

    private static byte[] Dilate(byte[] data, int w, int h)
    {
        for (int pass = 0; pass < 6; pass++)
        {
            var next = (byte[])data.Clone();
            bool changed = false;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    if (data[i + 3] > 0) continue;
                    int r = 0, g = 0, b = 0, n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                            int j = (yy * w + xx) * 4;
                            if (data[j + 3] == 0) continue;
                            r += data[j]; g += data[j + 1]; b += data[j + 2]; n++;
                        }
                    if (n == 0) continue;
                    // colour only; the pixel stays transparent (alpha 1 marks it filled for the next pass)
                    next[i] = (byte)(r / n); next[i + 1] = (byte)(g / n); next[i + 2] = (byte)(b / n); next[i + 3] = 1;
                    changed = true;
                }
            data = next;
            if (!changed) break;
        }
        for (int i = 3; i < data.Length; i += 4) if (data[i] == 1) data[i] = 0;
        return data;
    }

    private static Image Strip(Image[] images, int start)
    {
        var strip = Image.CreateEmpty(Resolution * Frames, Resolution, false, Image.Format.Rgba8);
        for (int v = 0; v < Frames; v++)
        {
            var img = (Image)images[start + v].Duplicate();
            img.ClearMipmaps();
            strip.BlitRect(img, new Rect2I(0, 0, Resolution, Resolution), new Vector2I(v * Resolution, 0));
        }
        return strip;
    }
}
