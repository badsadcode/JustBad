using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Godot;
using JustBad.Core.Water;

namespace JustBad.Water;

/// <summary>
/// The FFT sea on the GPU (D27), ported from Thornwake_Rewrite's "experimental 3" (Tom: "aiming for Sea of Thieves"):
/// a Tessendorf ocean of three cascades (480, 59 and 7.9 m tiles, 256² each). Every frame: spectrum at time t →
/// inverse FFT (rows, then columns) → displacement and slope textures with mipmaps, plus a foam field that is born
/// where the surface folds and lingers for a few seconds (shaders/ocean_fft/*.glsl). The initial spectrum is built
/// in Core (<see cref="OceanSpectrum"/>) on a worker thread; a new sea state or wind fades in over a few seconds.
/// <see cref="Height"/> gives buoyancy the same long waves on the CPU.
/// </summary>
public sealed class OceanFft : IDisposable
{
    private const int N = OceanSpectrum.N, Log2N = 8, Mips = Log2N + 1;
    private const double BlendSeconds = 4;

    private readonly RenderingDevice _rd;
    private Rid _h0, _spec, _disp, _deriv, _foamA, _foamB;
    private Rid _specShader, _fftShader, _assembleShader, _mipShader, _specPipe, _fftPipe, _assemblePipe, _mipPipe;
    private Rid _specSet, _fftSet, _assembleSet, _assembleSet2;
    private Rid[] _dispMip = Array.Empty<Rid>(), _derivMip = Array.Empty<Rid>(), _mipSets = Array.Empty<Rid>();
    private bool _flip;

    private OceanSpectrum.Sea? _sea, _oldSea;        // CPU copies, new and fading out
    private float[]? _newH0, _oldH0, _pendingUpload;
    private double _blend = 1;
    private Task<OceanSpectrum.Sea>? _building;
    private (double State, double Angle)? _wanted;
    private double _lastTime = double.NaN;

    public Texture2DArrayRD Displacement { get; } = new();
    public Texture2DArrayRD Derivatives { get; } = new();
    public bool Ready => _sea is not null;
    public double SeaState => _sea?.SeaState ?? 0;

    private OceanFft(RenderingDevice rd) => _rd = rd;

    /// <summary>Null where compute shaders are unavailable (headless, Compatibility renderer): Ocean falls back to Gerstner waves.</summary>
    public static OceanFft? Create()
    {
        var rd = RenderingServer.GetRenderingDevice();
        if (rd is null) return null;
        var ocean = new OceanFft(rd);
        try { ocean.Init(); }
        catch (Exception e) { GD.PushWarning($"FFT ocean unavailable: {e.Message}"); ocean.Dispose(); return null; }
        return ocean;
    }

    private void Init()
    {
        (_specShader, _specPipe) = Pipeline("ocean_spectrum");
        (_fftShader, _fftPipe) = Pipeline("ocean_fft");
        (_assembleShader, _assemblePipe) = Pipeline("ocean_assemble");
        (_mipShader, _mipPipe) = Pipeline("ocean_mip");
        _h0 = Texture(RenderingDevice.DataFormat.R32G32B32A32Sfloat, 6, 16);   // layers 0..2 fading out, 3..5 new
        _spec = Texture(RenderingDevice.DataFormat.R32G32B32A32Sfloat, 6, 16);
        _specSet = Set(_specShader, _h0, _spec);
        _fftSet = Set(_fftShader, _spec);
        // displacement and slopes with mipmaps (distant water samples band-limited waves instead of shimmering);
        // each level is written through its own view
        _disp = Texture(RenderingDevice.DataFormat.R16G16B16A16Sfloat, 3, 8, Mips);
        _deriv = Texture(RenderingDevice.DataFormat.R16G16B16A16Sfloat, 3, 8, Mips);
        _dispMip = new Rid[Mips]; _derivMip = new Rid[Mips];
        for (int m = 0; m < Mips; m++)
        {
            // (TEXTURE_SLICE_2D_ARRAY: all layers of one level; not named in the C# enum)
            _dispMip[m] = _rd.TextureCreateSharedFromSlice(new RDTextureView(), _disp, 0, (uint)m, 1, (RenderingDevice.TextureSliceType)3);
            _derivMip[m] = _rd.TextureCreateSharedFromSlice(new RDTextureView(), _deriv, 0, (uint)m, 1, (RenderingDevice.TextureSliceType)3);
            if (!_dispMip[m].IsValid || !_derivMip[m].IsValid) throw new InvalidOperationException("no texture array mip views");
        }
        _mipSets = new Rid[Mips - 1];
        for (int m = 1; m < Mips; m++) _mipSets[m - 1] = Set(_mipShader, _dispMip[m - 1], _dispMip[m], _derivMip[m - 1], _derivMip[m]);
        _foamA = Texture(RenderingDevice.DataFormat.R16Sfloat, 3, 2);
        _foamB = Texture(RenderingDevice.DataFormat.R16Sfloat, 3, 2);
        _assembleSet = Set(_assembleShader, _spec, _dispMip[0], _derivMip[0], _foamA, _foamB);
        _assembleSet2 = Set(_assembleShader, _spec, _dispMip[0], _derivMip[0], _foamB, _foamA);
        Displacement.TextureRdRid = _disp;
        Derivatives.TextureRdRid = _deriv;
    }

    private (Rid Shader, Rid Pipe) Pipeline(string name)
    {
        var file = GD.Load<RDShaderFile>($"res://shaders/ocean_fft/{name}.glsl");
        var spirv = file.GetSpirV();
        if (!string.IsNullOrEmpty(spirv.CompileErrorCompute)) throw new InvalidOperationException($"{name}: {spirv.CompileErrorCompute}");
        var shader = _rd.ShaderCreateFromSpirV(spirv, name);
        if (!shader.IsValid) throw new InvalidOperationException($"{name}: shader not created");
        return (shader, _rd.ComputePipelineCreate(shader));
    }

    private Rid Texture(RenderingDevice.DataFormat format, int layers, int bytesPerTexel, int mips = 1)
    {
        var fmt = new RDTextureFormat
        {
            Format = format, Width = N, Height = N, ArrayLayers = (uint)layers, Mipmaps = (uint)mips,
            TextureType = RenderingDevice.TextureType.Type2DArray,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit
                | RenderingDevice.TextureUsageBits.CanUpdateBit | RenderingDevice.TextureUsageBits.CanCopyFromBit,
        };
        var data = new Godot.Collections.Array<byte[]>();
        int bytes = 0;
        for (int m = 0; m < mips; m++) bytes += (N >> m) * (N >> m) * bytesPerTexel;
        for (int i = 0; i < layers; i++) data.Add(new byte[bytes]);   // zero: a flat sea, no foam yet
        var rid = _rd.TextureCreate(fmt, new RDTextureView(), data);
        if (!rid.IsValid) throw new InvalidOperationException($"texture {format} not created");
        return rid;
    }

    private Rid Set(Rid shader, params Rid[] images)
    {
        var uniforms = new Godot.Collections.Array<RDUniform>();
        for (int i = 0; i < images.Length; i++)
        {
            var u = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = i };
            u.AddId(images[i]);
            uniforms.Add(u);
        }
        return _rd.UniformSetCreate(uniforms, shader, 0);
    }

    // ------------------------------------------------------------------ sea state

    /// <summary>Weather input: sea state 0..1 and the heading the wind blows towards. Small changes are ignored; a
    /// real change is built on a worker thread and fades in.</summary>
    public void Configure(double seaState, double windAngle)
    {
        seaState = Math.Clamp(seaState, 0, 1);
        var basis = _wanted is { } w ? w : _sea is { } s ? (s.SeaState, s.WindAngle) : (double.NaN, 0.0);
        if (!double.IsNaN(basis.Item1) && Math.Abs(seaState - basis.Item1) < 0.02 &&
            Math.Abs(Math.IEEERemainder(windAngle - basis.Item2, 2 * Math.PI)) < 0.1) return;
        _wanted = (seaState, windAngle);
    }

    private void PollBuild()
    {
        if (_building is { IsCompleted: true })
        {
            var built = _building.Result;
            _building = null;
            Install(built);
        }
        if (_building is null && _wanted is { } w)
        {
            _wanted = null;
            if (_sea is null || Math.Abs(w.State - _sea.SeaState) >= 0.02 || Math.Abs(Math.IEEERemainder(w.Angle - _sea.WindAngle, 2 * Math.PI)) >= 0.1)
                _building = Task.Run(() => OceanSpectrum.Build(w.State, w.Angle));
        }
    }

    private void Install(OceanSpectrum.Sea built)
    {
        if (_newH0 is null) { _oldH0 = built.H0; _blend = 1; }
        else
        {
            // the fade starts from what is showing now (a change during a fade continues smoothly)
            var shown = new float[built.H0.Length];
            float f = (float)_blend;
            for (int i = 0; i < shown.Length; i++) shown[i] = _oldH0![i] + (_newH0[i] - _oldH0[i]) * f;
            _oldH0 = shown;
            _blend = 0;
        }
        _oldSea = _sea ?? built;
        _sea = built;
        _newH0 = built.H0;
        _pendingUpload = new float[built.H0.Length * 2];
        Array.Copy(_oldH0!, 0, _pendingUpload, 0, built.H0.Length);
        Array.Copy(built.H0, 0, _pendingUpload, built.H0.Length, built.H0.Length);
    }

    /// <summary>The first sea is built synchronously, for whatever the weather asked by then: never a flat sea on
    /// screen, and no fade-in from a placeholder sea state at startup.</summary>
    private void BuildFirst()
    {
        if (_wanted is { } w && _sea is null) { _wanted = null; Install(OceanSpectrum.Build(w.State, w.Angle)); }
    }

    // ------------------------------------------------------------------ per frame

    /// <summary>
    /// Lab diagnostics: for each cascade, the share of the foam field above <paramref name="level"/>. Reads the
    /// texture back from the GPU (slow: labs only); <paramref name="done"/> runs on the render thread.
    /// </summary>
    public void MeasureFoam(float level, Action<double[]> done) =>
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            var field = _flip ? _foamB : _foamA;   // the one the last frame wrote
            var cover = new double[3];
            for (uint c = 0; c < 3; c++)
            {
                var texels = MemoryMarshal.Cast<byte, Half>(_rd.TextureGetData(field, c));
                int n = 0;
                foreach (var h in texels) if ((float)h > level) n++;
                cover[c] = n / (double)texels.Length;
            }
            done(cover);
        }));

    /// <summary>
    /// Jacobian below which foam is born. Our seas are choppier than Thornwake's (which used 0.55 everywhere), so the
    /// threshold drops as the sea builds; otherwise a storm is 60–80% foam and reads as grey mottling from the air.
    /// Measured with the float test's JUSTBAD_OCEAN_FOAM line (share of the 59 m cascade over 0.2): fair ≈ 1%,
    /// overcast ≈ 3%, storm ≈ 15% (D28).
    /// </summary>
    public static float FoamThreshold(double seaState) => (float)Math.Clamp(0.675 - 0.45 * seaState, 0.2, 0.55);

    /// <summary>Foam fades by this much per second (e-folding: ~2 s).</summary>
    private const float FoamFade = 0.5f;

    /// <summary>Advances the sea to the ocean clock (call once per frame).</summary>
    public void Update(double oceanTime)
    {
        BuildFirst();
        PollBuild();
        if (_sea is null) return;
        float dt = double.IsNaN(_lastTime) ? 0 : (float)Math.Clamp(oceanTime - _lastTime, 0, 0.25);
        _lastTime = oceanTime;
        _blend = Math.Min(1, _blend + dt / BlendSeconds);
        float blend = (float)_blend, chop = (float)_sea.Choppiness, t = (float)OceanSpectrum.Loop(oceanTime);
        float foamAt = FoamThreshold(_sea.SeaState);
        var upload = _pendingUpload;
        _pendingUpload = null;
        RenderingServer.CallOnRenderThread(Callable.From(() => Run(upload, t, dt, chop, blend, foamAt)));
    }

    private void Run(float[]? h0, float t, float dt, float chop, float blend, float foamAt)
    {
        if (h0 is not null)
        {
            var bytes = MemoryMarshal.AsBytes(h0.AsSpan());
            int layer = N * N * 16;
            for (int c = 0; c < 6; c++) _rd.TextureUpdate(_h0, (uint)c, bytes.Slice(c * layer, layer).ToArray());
        }
        var sizes = OceanSpectrum.Sizes;
        long list = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, _specPipe);
        _rd.ComputeListBindUniformSet(list, _specSet, 0);
        Push(list, (float)sizes[0], (float)sizes[1], (float)sizes[2], t, N, (float)OceanSpectrum.Period, blend, 0);
        _rd.ComputeListDispatch(list, N / 16, N / 16, 3);
        _rd.ComputeListAddBarrier(list);
        _rd.ComputeListBindComputePipeline(list, _fftPipe);
        _rd.ComputeListBindUniformSet(list, _fftSet, 0);
        for (uint vertical = 0; vertical < 2; vertical++)
        {
            var p = new uint[] { vertical, Log2N, 0, 0 };
            _rd.ComputeListSetPushConstant(list, MemoryMarshal.AsBytes(p.AsSpan()).ToArray(), 16);
            _rd.ComputeListDispatch(list, 1, N, 6);
            _rd.ComputeListAddBarrier(list);
        }
        _rd.ComputeListBindComputePipeline(list, _assemblePipe);
        _rd.ComputeListBindUniformSet(list, _flip ? _assembleSet2 : _assembleSet, 0);
        _flip = !_flip;
        // foam born where the Jacobian drops below the threshold (pinching toward a fold), fading over a few seconds,
        // in place; the ripples' cascade makes less of it
        Push(list, chop, chop, chop * 0.9f, dt, foamAt, 0, FoamFade, N, 1.6f, 1.6f, 0.8f, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        _rd.ComputeListDispatch(list, N / 16, N / 16, 3);
        _rd.ComputeListAddBarrier(list);
        _rd.ComputeListBindComputePipeline(list, _mipPipe);
        for (int m = 1; m < Mips; m++)
        {
            uint size = (uint)(N >> m);
            _rd.ComputeListBindUniformSet(list, _mipSets[m - 1], 0);
            var p = new uint[] { size, 0, 0, 0 };
            _rd.ComputeListSetPushConstant(list, MemoryMarshal.AsBytes(p.AsSpan()).ToArray(), 16);
            _rd.ComputeListDispatch(list, Math.Max(1, (size + 7) / 8), Math.Max(1, (size + 7) / 8), 3);
            _rd.ComputeListAddBarrier(list);
        }
        _rd.ComputeListEnd();
    }

    private void Push(long list, params float[] values) =>
        _rd.ComputeListSetPushConstant(list, MemoryMarshal.AsBytes(values.AsSpan()).ToArray(), (uint)(values.Length * 4));

    // ------------------------------------------------------------------ CPU

    /// <summary>Sea height of the long waves at a world point (before the shallow-water weight), as the GPU fades.</summary>
    public double Height(double worldX, double worldZ, double oceanTime)
    {
        var sea = _sea;
        if (sea is null) return 0;
        double y = OceanSpectrum.Height(sea, worldX, worldZ, oceanTime);
        double b = _blend;
        return b >= 1 || _oldSea is null ? y : OceanSpectrum.Height(_oldSea, worldX, worldZ, oceanTime) * (1 - b) + y * b;
    }

    public void Dispose()
    {
        var rd = _rd;
        var rids = new List<Rid> { _specSet, _fftSet, _assembleSet, _assembleSet2 };
        rids.AddRange(_mipSets);
        rids.AddRange(_dispMip);
        rids.AddRange(_derivMip);
        rids.AddRange(new[] { _specPipe, _fftPipe, _assemblePipe, _mipPipe, _specShader, _fftShader, _assembleShader, _mipShader });
        rids.AddRange(new[] { _h0, _spec, _disp, _deriv, _foamA, _foamB });
        Displacement.TextureRdRid = new Rid();
        Derivatives.TextureRdRid = new Rid();
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            foreach (var r in rids) if (r.IsValid) rd.FreeRid(r);
        }));
    }
}
