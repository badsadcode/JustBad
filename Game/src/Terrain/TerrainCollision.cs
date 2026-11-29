using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using JustBad.Core.Terrain;
using JustBad.Core.World;
using JustBad.World;

namespace JustBad.Terrain;

/// <summary>
/// Terrain collision where physics happens, not where the camera looks (M1.4).
///
/// Physics observers (the player, active vehicles, loose crates...) register here. Every 512 m tile within
/// <see cref="Reach"/> of an observer gets a 2 m heightfield, built on a worker thread; tiles are released when no
/// observer has been within <see cref="Release"/> for a while. Safety net: a registered rigid body standing over a
/// tile whose collision isn't ready yet is FROZEN until it is, so nothing ever falls through unloaded ground.
///
/// Collision bodies are direct children of WorldRoot (OriginService rule, D10), not of this node.
/// </summary>
public partial class TerrainCollision : Node
{
    public const double TileSize = TerrainField.TileSize;
    public const int Samples = 257;                 // 256 cells x 2 m = 512 m
    public const double Spacing = TileSize / (Samples - 1);
    public const double Reach = 300;
    public const double Release = 900;

    private readonly List<Node3D> _observers = new();
    private readonly Dictionary<(long X, long Z), StaticBody3D> _tiles = new();
    private readonly HashSet<(long X, long Z)> _building = new();
    private readonly ConcurrentQueue<((long X, long Z) Key, float[] Heights)> _done = new();
    private readonly HashSet<RigidBody3D> _frozenByUs = new();
    private OriginService _origin = null!;
    private TerrainSampler _terrain = null!;

    public int TileCount => _tiles.Count;
    public int BuildingCount => _building.Count;
    public int FrozenCount => _frozenByUs.Count;

    public override void _Ready()
    {
        _origin = OriginService.Instance;
        _terrain = WorldData.Terrain;
    }

    public void AddObserver(Node3D n) { if (!_observers.Contains(n)) _observers.Add(n); }
    public void RemoveObserver(Node3D n) => _observers.Remove(n);

    /// <summary>True when the ground under this world position is solid.</summary>
    public bool IsReady(WorldPos p) => _tiles.ContainsKey(KeyOf(p));

    private static (long, long) KeyOf(WorldPos p) => ((long)Math.Floor(p.X / TileSize), (long)Math.Floor(p.Z / TileSize));

    public override void _PhysicsProcess(double delta)
    {
        if (_origin.WorldRoot is null) return;
        _observers.RemoveAll(o => !IsInstanceValid(o) || !o.IsInsideTree());

        // 1. finish built tiles
        while (_done.TryDequeue(out var item))
        {
            _building.Remove(item.Key);
            if (_tiles.ContainsKey(item.Key)) continue;
            _tiles[item.Key] = CreateBody(item.Key, item.Heights);
        }

        // 2. request tiles near observers
        var near = new HashSet<(long, long)>();
        var positions = new List<WorldPos>(_observers.Count);
        foreach (var o in _observers)
        {
            var p = _origin.WorldPositionOf(o);
            positions.Add(p);
            long x0 = (long)Math.Floor((p.X - Reach) / TileSize), x1 = (long)Math.Floor((p.X + Reach) / TileSize);
            long z0 = (long)Math.Floor((p.Z - Reach) / TileSize), z1 = (long)Math.Floor((p.Z + Reach) / TileSize);
            for (long z = z0; z <= z1; z++)
            for (long x = x0; x <= x1; x++) near.Add((x, z));
        }
        foreach (var key in near)
            if (!_tiles.ContainsKey(key) && _building.Add(key))
            {
                var k = key;
                Task.Run(() =>
                {
                    try { _done.Enqueue((k, BuildHeights(k))); }
                    catch (Exception e) { GD.PrintErr($"TerrainCollision: tile {k} failed: {e}"); }
                });
            }

        // 3. release tiles nobody is near
        foreach (var key in new List<(long X, long Z)>(_tiles.Keys))
        {
            var centre = new WorldPos((key.X + 0.5) * TileSize, 0, (key.Z + 0.5) * TileSize);
            bool keep = false;
            foreach (var p in positions)
                if (Math.Max(Math.Abs(p.X - centre.X), Math.Abs(p.Z - centre.Z)) < TileSize / 2 + Release) { keep = true; break; }
            if (!keep) { _tiles[key].QueueFree(); _tiles.Remove(key); }
        }

        // 4. never fall through unloaded ground
        foreach (var o in _observers)
        {
            if (o is not RigidBody3D body) continue;
            bool ready = IsReady(_origin.WorldPositionOf(body));
            if (!ready && !body.Freeze)
            {
                body.FreezeMode = RigidBody3D.FreezeModeEnum.Static;
                body.Freeze = true;
                _frozenByUs.Add(body);
            }
            else if (ready && _frozenByUs.Remove(body))
                body.Freeze = false;
        }
        _frozenByUs.RemoveWhere(b => !IsInstanceValid(b));
    }

    private float[] BuildHeights((long X, long Z) key)
    {
        // HeightMapShape3D is centred on its node in X/Z; we scale the shape node by Spacing (uniform scale,
        // which every physics backend supports), so heights are stored divided by Spacing.
        var h = new float[Samples * Samples];
        double x0 = key.X * TileSize, z0 = key.Z * TileSize;
        for (int j = 0; j < Samples; j++)
        for (int i = 0; i < Samples; i++)
            h[j * Samples + i] = (float)(_terrain.Height(x0 + i * Spacing, z0 + j * Spacing) / Spacing);
        return h;
    }

    private StaticBody3D CreateBody((long X, long Z) key, float[] heights)
    {
        var shape = new HeightMapShape3D { MapWidth = Samples, MapDepth = Samples, MapData = heights };
        var body = new StaticBody3D { Name = $"Ground_{key.X}_{key.Z}" };
        body.AddChild(new CollisionShape3D { Shape = shape, Scale = new Vector3((float)Spacing, (float)Spacing, (float)Spacing) });
        _origin.WorldRoot!.AddChild(body);   // direct child of WorldRoot: rebased with ForceUpdateTransform (D10)
        body.GlobalPosition = _origin.ToLocal(new WorldPos((key.X + 0.5) * TileSize, 0, (key.Z + 0.5) * TileSize));
        return body;
    }

    public override void _ExitTree()
    {
        foreach (var b in _tiles.Values) if (IsInstanceValid(b)) b.QueueFree();
        _tiles.Clear();
    }
}
