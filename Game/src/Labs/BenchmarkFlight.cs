using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Godot;
using JustBad.Core.Atlas;
using JustBad.Core.World;
using JustBad.Terrain;
using JustBad.World;

namespace JustBad.Labs;

/// <summary>
/// M1.8: a scripted flight over all eight regions of Vardessa with a stopwatch running. Flies the camera along a fixed
/// route at a fixed speed (default 300 m/s, the M1 acceptance speed) ~160 m above the ground, records every frame,
/// and writes a CSV plus a summary: average fps, 1% low, worst frame, frames over 33 ms, per region.
/// VSync is off while it runs, so the numbers are what the machine can do, not what the monitor allows.
/// </summary>
public partial class BenchmarkFlight : Node
{
    private sealed record Waypoint(string Name, double XKm, double ZKm, double MinAltitude = 0);

    // a loop through every region, starting and ending at the slice island
    private static readonly Waypoint[] Route =
    {
        new("Forgotten Keys", 44.3, 59.4),
        new("Saint Orlan", 52.5, 44.0),
        new("Port Aurora", 49.0, 27.0),
        new("Cape Meridian", 55.0, 8.5),
        new("Mount Caldera", 31.0, 15.0, 2650),
        new("Northern Reach", 9.0, 9.0),
        new("Red Basin", 9.5, 32.0),
        new("Isla Brava", 26.0, 44.0),
        new("Forgotten Keys", 44.3, 59.4),
    };

    private sealed record Frame(double T, double X, double Z, double Alt, Region Region, double Ms, double DrawCalls, double Prims, double VramMb, int Tiles, int Pending, long Rebases,
        double ProcessMs, double PhysicsMs, int Gc0, int Gc2);

    public required Camera3D Camera { get; init; }
    public required TerrainField Terrain { get; init; }
    public double Speed { get; init; } = 300;
    public string? CsvPath { get; init; }
    public bool QuitWhenDone { get; init; }
    public string Label { get; init; } = "";
    /// <summary>Set when finished; the lab shows it.</summary>
    public string? Summary { get; private set; }
    public bool Running => _state == State.Flying;
    public string Status => _state switch
    {
        State.Warmup => "warming up (waiting for terrain)",
        State.Flying => $"flying to {Route[Math.Min(_leg + 1, Route.Length - 1)].Name}  {_distance / 1000:0.0}/{_total / 1000:0.0} km",
        _ => "done",
    };

    private enum State { Warmup, Flying, Done }
    private State _state = State.Warmup;
    private readonly List<Frame> _frames = new();
    private OriginService _origin = null!;
    private int _leg;
    private double _legPos, _distance, _total, _t, _alt, _warm;
    private float _yaw;

    public override void _Ready()
    {
        _origin = OriginService.Instance;
        for (int i = 0; i + 1 < Route.Length; i++) _total += LegLength(i);
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        var start = Pos(0);
        _alt = Math.Max(Ground.HeightAt(start), 0) + 160;
        _origin.MoveTo(start);
        Terrain.Reset();
        Place(start, Heading(0));
        GD.Print($"BenchmarkFlight: {Route.Length - 1} legs, {_total / 1000:0.0} km at {Speed:0} m/s ≈ {_total / Speed / 60:0.0} min{(Label.Length > 0 ? $" [{Label}]" : "")}");
    }

    private static WorldPos Pos(int i) => WorldPos.FromKm(Route[i].XKm, Route[i].ZKm);
    private static double LegLength(int i) => Pos(i).HorizontalDistanceTo(Pos(i + 1));
    private static float Heading(int i) { var a = Pos(i); var b = Pos(i + 1); return (float)Math.Atan2(-(b.X - a.X), -(b.Z - a.Z)); }

    public override void _Process(double delta)
    {
        switch (_state)
        {
            case State.Warmup:
                if (Terrain.IsSettled) _warm += delta; else _warm = 0;
                if (_warm > 3) { _state = State.Flying; GD.Print("BenchmarkFlight: go"); }
                return;
            case State.Done:
                return;
        }

        // advance along the route
        _t += delta;
        double step = Speed * delta;
        _distance += step;
        _legPos += step;
        while (_leg + 1 < Route.Length && _legPos > LegLength(_leg)) { _legPos -= LegLength(_leg); _leg++; }
        if (_leg + 1 >= Route.Length) { Finish(); return; }
        var a = Pos(_leg); var b = Pos(_leg + 1);
        double f = _legPos / LegLength(_leg);
        var here = new WorldPos(a.X + (b.X - a.X) * f, 0, a.Z + (b.Z - a.Z) * f);

        // altitude: keep ~160 m over the highest ground just ahead; climb for the volcano
        double ahead = 0;
        for (int k = 0; k <= 4; k++)
        {
            double g = f + k * 150 / LegLength(_leg);
            var p = new WorldPos(a.X + (b.X - a.X) * Math.Min(g, 1), 0, a.Z + (b.Z - a.Z) * Math.Min(g, 1));
            ahead = Math.Max(ahead, Ground.HeightAt(p));
        }
        double nearVolcano = Math.Max(0, 1 - here.HorizontalDistanceTo(WorldPos.FromKm(30.1, 14.4)) / 6000);
        double target = Math.Max(Math.Max(ahead, 0) + 160, Route[_leg + 1].MinAltitude * nearVolcano);
        _alt += (target - _alt) * (1 - Math.Exp(-delta / 1.5));

        float want = Heading(_leg);
        _yaw = Mathf.LerpAngle(_yaw, want, (float)(1 - Math.Exp(-delta / 0.8)));
        Place(here with { Y = _alt }, _yaw);

        var region = Ground.RegionAt(here.X, here.Z);
        _frames.Add(new Frame(_t, here.X / 1000, here.Z / 1000, _alt, region, delta * 1000,
            Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame),
            Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame),
            Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576,
            Terrain.TileCount, Terrain.PendingCount, _origin.RebaseCount,
            Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000, Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000,
            GC.CollectionCount(0), GC.CollectionCount(2)));
    }

    private void Place(WorldPos p, float yaw)
    {
        _yaw = yaw;
        Camera.GlobalPosition = _origin.ToLocal(p);
        Camera.Rotation = new Vector3(Mathf.DegToRad(-9), yaw, 0);
    }

    private void Finish()
    {
        _state = State.Done;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Enabled);
        var ms = _frames.Select(f => f.Ms).OrderBy(x => x).ToArray();
        double total = _frames.Sum(f => f.Ms) / 1000;
        double avgFps = _frames.Count / total;
        double p50 = ms[ms.Length / 2], p99 = ms[(int)(ms.Length * 0.99)], worst = ms[^1];
        int over33 = ms.Count(x => x > 33.3), over16 = ms.Count(x => x > 16.7);
        var inv = CultureInfo.InvariantCulture;

        var sb = new StringBuilder();
        sb.AppendLine(string.Format(inv, "BENCHMARK {0}  {1:0.0} km in {2:0.0} s at {3:0} m/s, {4} frames, {5}x{6}, render scale {7:0.00}",
            Label, _distance / 1000, total, Speed, _frames.Count, GetViewport().GetVisibleRect().Size.X, GetViewport().GetVisibleRect().Size.Y, GetViewport().Scaling3DScale));
        sb.AppendLine(string.Format(inv, "  average {0:0.0} fps   median frame {1:0.0} ms   1% low {2:0.0} fps ({3:0.0} ms)   worst {4:0.0} ms",
            avgFps, p50, 1000 / p99, p99, worst));
        sb.AppendLine(string.Format(inv, "  frames over 16.7 ms: {0} ({1:0.0}%)   over 33.3 ms: {2}   rebases: {3}   peak VRAM {4:0} MB   peak draw calls {5:0}",
            over16, 100.0 * over16 / ms.Length, over33, _origin.RebaseCount, _frames.Max(f => f.VramMb), _frames.Max(f => f.DrawCalls)));
        foreach (var g in _frames.GroupBy(f => f.Region).OrderBy(g => g.Key))
        {
            var gm = g.Select(f => f.Ms).OrderBy(x => x).ToArray();
            sb.AppendLine(string.Format(inv, "  {0,-15} {1,6:0.0} fps avg   1% low {2,6:0.0} fps   worst {3,6:0.0} ms   ({4} frames)",
                g.Key, g.Count() / (g.Sum(f => f.Ms) / 1000), 1000 / gm[(int)(gm.Length * 0.99)], gm[^1], gm.Length));
        }
        var spikes = _frames.Where(f => f.Ms > 33.3).Take(12).ToList();
        if (spikes.Count > 0)
            sb.AppendLine("  first spikes: " + string.Join(", ", spikes.Select(f => string.Format(inv, "{0:0.0}s {1:0} ms @({2:0.0},{3:0.0}) {4}", f.T, f.Ms, f.X, f.Z, f.Region))));
        Summary = sb.ToString();
        GD.Print(Summary);
        GD.Print(string.Format(inv, "JUSTBAD_BENCHMARK avg_fps={0:0.0} low1_fps={1:0.0} worst_ms={2:0.0} over33={3} frames={4}", avgFps, 1000 / p99, worst, over33, _frames.Count));

        if (CsvPath is not null)
        {
            var csv = new StringBuilder("t_s,x_km,z_km,alt_m,region,frame_ms,draw_calls,primitives,vram_mb,tiles,pending_tiles,rebases,process_ms,physics_ms,gc0,gc2\n");
            foreach (var f in _frames)
                csv.AppendLine(string.Format(inv, "{0:0.000},{1:0.000},{2:0.000},{3:0.0},{4},{5:0.00},{6:0},{7:0},{8:0},{9},{10},{11},{12:0.00},{13:0.00},{14},{15}",
                    f.T, f.X, f.Z, f.Alt, f.Region, f.Ms, f.DrawCalls, f.Prims, f.VramMb, f.Tiles, f.Pending, f.Rebases, f.ProcessMs, f.PhysicsMs, f.Gc0, f.Gc2));
            using var file = FileAccess.Open(CsvPath, FileAccess.ModeFlags.Write);
            file.StoreString(csv.ToString());
            using var sum = FileAccess.Open(CsvPath.GetBaseName() + ".summary.txt", FileAccess.ModeFlags.Write);
            sum.StoreString(Summary);
            GD.Print($"BenchmarkFlight: wrote {CsvPath}");
        }
        if (QuitWhenDone) GetTree().Quit();
    }
}
