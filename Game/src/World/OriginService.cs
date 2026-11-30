using System;
using Godot;
using JustBad.Core.World;
using NVector3 = System.Numerics.Vector3;

namespace JustBad.World;

/// <summary>
/// The one owner of the floating origin (D3). Autoloaded as <c>Origin</c>.
///
/// How the world stays still while the origin moves:
///  * Every world-placed node lives under the scene's <see cref="WorldRoot"/>. A rebase adds the shift to the
///    direct children of WorldRoot only (their children follow), in ONE pass, at the start of a physics tick,
///    before any other physics code and before the physics step. Rigid bodies keep their velocities.
///  * Anything that caches world-space data outside the node tree (particles, trails, AI dots, cable solvers)
///    subscribes to <see cref="Shifted"/>.
///  * Shaders read the global uniform <c>world_origin</c> so noise, waves and textures use absolute coordinates.
///
/// Rule: physics bodies are DIRECT children of WorldRoot (vehicles, crates, ragdolls...). Only direct children
/// get the keep-asleep treatment above; static geometry may nest freely.
///
/// Gameplay code never does origin maths by hand: use <see cref="ToLocal"/>, <see cref="ToWorld"/>,
/// <see cref="Place"/> and <see cref="WorldPositionOf"/>.
/// </summary>
public partial class OriginService : Node
{
    public static OriginService Instance { get; private set; } = null!;

    private FloatingOrigin _origin = new();
    private readonly System.Collections.Generic.List<RigidBody3D> _sleepers = new();

    /// <summary>Parent of everything that lives in the world. Set by the active world scene.</summary>
    public Node3D? WorldRoot { get; set; }

    /// <summary>What the origin follows (usually the active camera or the player). Must be under WorldRoot.</summary>
    public Node3D? Focus { get; set; }

    /// <summary>When false, the origin never moves on its own (labs comparing with/without rebasing).</summary>
    public bool AutoRebase { get; set; } = true;

    /// <summary>Raised after every rebase with the local-space shift that was applied.</summary>
    public event Action<Vector3>? Shifted;

    public WorldPos Origin => _origin.Origin;
    public long RebaseCount => _origin.RebaseCount;

    public override void _EnterTree()
    {
        Instance = this;
        // Streaming allocates big arrays (tiles, collision, meshes). Ask .NET to avoid blocking full collections
        // while the game runs (M1.8 benchmark: a full GC every ~7 s otherwise, D21).
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        // Run before every other node's _PhysicsProcess, so the whole tick sees one consistent origin.
        ProcessPhysicsPriority = int.MinValue;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!AutoRebase || Focus is null || !IsInstanceValid(Focus)) return;
        Apply(_origin.Update(WorldPositionOf(Focus)));
    }

    /// <summary>Start a world: set the origin near <paramref name="start"/> without shifting anything.</summary>
    public void Reset(WorldPos start)
    {
        _origin = new FloatingOrigin(start);
        RenderingServer.GlobalShaderParameterSet("world_origin", ToGodot(_origin.Origin));
    }

    /// <summary>Move the origin now (teleports, labs). Safe to call from physics or idle code.</summary>
    public void MoveTo(WorldPos target) => Apply(_origin.MoveTo(target));

    public Vector3 ToLocal(WorldPos p) => ToGodot(p.ToLocal(_origin.Origin));

    /// <summary>Like <see cref="ToLocal"/> but without the 8 km guard. ONLY for far, low-detail geometry
    /// (horizon meshes, the sea plane) where a few millimetres of float error cannot be seen.</summary>
    public Vector3 ToLocalUnchecked(WorldPos p) =>
        new((float)(p.X - _origin.Origin.X), (float)(p.Y - _origin.Origin.Y), (float)(p.Z - _origin.Origin.Z));

    public WorldPos ToWorld(Vector3 local) => WorldPos.FromLocal(_origin.Origin, new NVector3(local.X, local.Y, local.Z));

    public WorldPos WorldPositionOf(Node3D node) => ToWorld(node.GlobalPosition);

    /// <summary>Put a node (child of WorldRoot or deeper) at a world position.</summary>
    public void Place(Node3D node, WorldPos p) => node.GlobalPosition = ToLocal(p);

    private void Apply(Rebase? rebase)
    {
        if (rebase is null) return;
        Vector3 shift = ToGodot(rebase.Value.Shift);
        if (WorldRoot is not null && IsInstanceValid(WorldRoot))
        {
            // Children follow their parents. Exception to know about: a TopLevel node deeper in the tree does not
            // follow its parent, so such nodes must subscribe to Shifted themselves.
            //
            // Sleeping bodies must stay asleep: a teleport wakes them, and a woken stack re-settles and creeps
            // (OriginLab: a 10-crate tower sank ~2.5 mm per rebase and toppled within 100 rebases). So: note the
            // sleepers BEFORE anything moves (moving the ground wakes what rests on it), move everything, push the
            // new transforms to the physics server immediately, and only then put the sleepers back to sleep.
            var children = WorldRoot.GetChildren();
            _sleepers.Clear();
            foreach (Node child in children)
                if (child is RigidBody3D { Sleeping: true } body)
                    _sleepers.Add(body);
            foreach (Node child in children)
                if (child is Node3D n)
                    n.GlobalPosition += shift;
            // Godot batches transform changes until just before the physics step; push the physics bodies through
            // now, so the sleep request below lands AFTER the teleport instead of being undone by it.
            foreach (Node child in children)
                if (child is CollisionObject3D co)
                    co.ForceUpdateTransform();
            foreach (var body in _sleepers)
                body.Sleeping = true;
        }
        RenderingServer.GlobalShaderParameterSet("world_origin", ToGodot(_origin.Origin));
        Shifted?.Invoke(shift);
    }

    private static Vector3 ToGodot(NVector3 v) => new(v.X, v.Y, v.Z);
    private static Vector3 ToGodot(WorldPos p) => new((float)p.X, (float)p.Y, (float)p.Z);
}
