using System;
using System.Linq;
using Godot;
using JustBad.Core.World;
using JustBad.Terrain;
using JustBad.Water;
using JustBad.World;

namespace JustBad.Player;

/// <summary>
/// Adrian on foot (M2, D39): a 1.8 m capsule that walks, runs, sprints, crouches, jumps, falls and swims over the
/// streamed world, wearing the BadCharacters Adrian (Game/assets/characters/adrian, PS1 style) and playing his own
/// clips. Third person on a spring arm over the right shoulder (pulled in by terrain and trunks), the mouse looks
/// around, the body turns toward where it moves (Just Cause style). After Baltic Drive's Walker (its core: capsule,
/// spring arm, step-up, waiting for the ground) — without its guns, ragdoll, survival and leaning, which belong to
/// later milestones.
/// Keys: WASD move, Shift sprint, Alt walk, Ctrl crouch, Space jump; mouse look (captured; Esc frees it, click takes
/// it back); wheel: camera distance.
/// </summary>
public partial class Walker : CharacterBody3D
{
    public const float Radius = 0.35f, Height = 1.8f;
    public const float WalkSpeed = 1.6f, RunSpeed = 4.3f, SprintSpeed = 7.2f, CrouchSpeed = 1.5f, JumpSpeed = 5.0f, Gravity = 15f;
    public const float SwimSpeed = 1.6f, SwimSprintSpeed = 2.8f;
    public const string Scene = "res://assets/characters/adrian/adrian.glb";
    // the clips' own speeds (m/s): their playback is scaled to how fast he really moves, so the feet don't slide
    private const float WalkClip = 1.5f, RunClip = 3.9f, SprintClip = 6.3f, CrouchClip = 1.2f, SwimClip = 1.4f;

    /// <summary>Whether ground collision is loaded under a world point (the walker waits where it is not).</summary>
    public Func<WorldPos, bool>? HasGround;
    /// <summary>Scripted input (tests): move (x right, y forward, -1..1) and sprint; the keyboard is ignored while set.</summary>
    public Func<(Vector2 Move, bool Sprint)>? Autopilot;
    public Camera3D Camera { get; private set; } = null!;
    public float Speed { get; private set; }
    public bool Crouching { get; private set; }
    public bool Swimming { get; private set; }
    public string State { get; private set; } = "Idle";
    public float Yaw { get; private set; }

    private Node3D _model = null!, _pivot = null!;
    private SpringArm3D _arm = null!;
    private AnimationPlayer? _anim;
    private float _pitch = -0.2f, _bodyYaw, _airTime, _armLength = 4.2f;
    private bool _jumped;
    private OriginService _origin = null!;
    private static readonly Basis Faced = Basis.FromEuler(new Vector3(0, MathF.PI, 0));   // BadCharacters faces +Z

    public override void _Ready()
    {
        _origin = OriginService.Instance;
        FloorMaxAngle = Mathf.DegToRad(50);
        FloorSnapLength = 0.4f;
        AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = Radius, Height = Height }, Position = new Vector3(0, Height * 0.5f, 0) });

        _model = new Node3D { Name = "Model" };
        AddChild(_model);
        var adrian = GD.Load<PackedScene>(Scene).Instantiate<Node3D>();
        adrian.Basis = Faced;
        _model.AddChild(adrian);
        foreach (var gi in adrian.FindChildren("*", nameof(GeometryInstance3D), true, false).OfType<GeometryInstance3D>())
            gi.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
        _anim = adrian.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault();
        if (_anim is not null)
            foreach (var name in new[] { "Idle", "Walk", "Run", "Sprint", "Crouch", "CrouchWalk", "Swim", "Float", "Fall" })
                if (_anim.HasAnimation(name)) _anim.GetAnimation(name).LoopMode = Animation.LoopModeEnum.Linear;

        // the camera: a pivot at the shoulders turned by the mouse, a spring arm out behind and to the right
        _pivot = new Node3D { Name = "CameraPivot", Position = new Vector3(0, 1.55f, 0) };
        AddChild(_pivot);
        _arm = new SpringArm3D { SpringLength = _armLength, Margin = 0.25f, Position = new Vector3(0.55f, 0, 0) };
        _arm.AddExcludedObject(GetRid());
        _pivot.AddChild(_arm);
        Camera = new Camera3D { Name = "Camera", Fov = 70, Far = 20000, Near = 0.08f };
        _arm.AddChild(Camera);
    }

    /// <summary>Puts him at a local point facing <paramref name="yaw"/>, takes the view and the mouse.</summary>
    public void Activate(Vector3 at, float yaw)
    {
        GlobalPosition = at;
        Velocity = Vector3.Zero;
        Yaw = _bodyYaw = yaw;
        _pitch = -0.2f;
        Camera.Current = true;
        if (DisplayServer.GetName() != "headless") Input.MouseMode = Input.MouseModeEnum.Captured;
        UpdateCamera();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion mm && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            Yaw -= mm.Relative.X * 0.0025f;
            _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * 0.0025f, -1.3f, 1.0f);
        }
        else if (e is InputEventMouseButton { Pressed: true } mb)
        {
            if (Input.MouseMode != Input.MouseModeEnum.Captured) Input.MouseMode = Input.MouseModeEnum.Captured;
            if (mb.ButtonIndex == MouseButton.WheelUp) _armLength = Math.Max(2.2f, _armLength - 0.4f);
            if (mb.ButtonIndex == MouseButton.WheelDown) _armLength = Math.Min(9f, _armLength + 0.4f);
        }
        else if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        var world = _origin.WorldPositionOf(this);
        if (HasGround is not null && !HasGround(world)) { Velocity = Vector3.Zero; return; }   // wait for the ground

        Vector2 move; bool sprint, walk = false;
        if (Autopilot is not null) (move, sprint) = Autopilot();
        else
        {
            move = new Vector2(
                (Input.IsKeyPressed(Key.D) ? 1 : 0) - (Input.IsKeyPressed(Key.A) ? 1 : 0),
                (Input.IsKeyPressed(Key.W) ? 1 : 0) - (Input.IsKeyPressed(Key.S) ? 1 : 0));
            sprint = Input.IsKeyPressed(Key.Shift);
            walk = Input.IsKeyPressed(Key.Alt);
        }
        if (move.LengthSquared() > 1) move = move.Normalized();

        // in the sea: deeper than his chest, he swims at the surface
        double sea = Ocean.Instance?.SurfaceHeight(world.X, world.Z) ?? double.NegativeInfinity;
        float depth = (float)(sea - world.Y);
        if (!Swimming && depth > 1.3f) Swimming = true;
        else if (Swimming && depth < 1.0f && IsOnFloor()) Swimming = false;
        Crouching = !Swimming && Autopilot is null && Input.IsKeyPressed(Key.Ctrl);

        float top = Swimming ? (sprint ? SwimSprintSpeed : SwimSpeed)
            : Crouching ? CrouchSpeed : walk ? WalkSpeed : sprint && move.Y > 0.3f ? SprintSpeed : RunSpeed;
        var fwd = new Vector3(-MathF.Sin(Yaw), 0, -MathF.Cos(Yaw));
        var right = new Vector3(-fwd.Z, 0, fwd.X);
        var want = (fwd * move.Y + right * move.X) * top;
        var v = Velocity;
        float accel = Swimming ? 4f : IsOnFloor() ? 16f : 3f;
        var flat = new Vector3(v.X, 0, v.Z).MoveToward(want, accel * dt);
        float vy;
        if (Swimming)
        {
            // float with the chest at the waterline: a stiff spring toward it (the waves lift and drop him), no gravity
            float floatAt = depth - 1.35f;
            vy = Mathf.Lerp(v.Y, Math.Clamp(floatAt * 7f, -6f, 6f), 1f - MathF.Exp(-12f * dt));
            _jumped = false;
        }
        else if (IsOnFloor())
        {
            vy = v.Y < 0 ? -0.5f : v.Y;
            _jumped = false;
            if (Autopilot is null && Input.IsKeyPressed(Key.Space) && !Crouching) { vy = JumpSpeed; _jumped = true; }
        }
        else vy = v.Y - Gravity * dt;
        Velocity = new Vector3(flat.X, vy, flat.Z);
        if (!Swimming) StepUp(flat);
        MoveAndSlide();
        Speed = new Vector2(Velocity.X, Velocity.Z).Length();

        // the body turns toward where it moves
        if (Speed > 0.3f) _bodyYaw = Mathf.LerpAngle(_bodyYaw, MathF.Atan2(-Velocity.X, -Velocity.Z), 1f - MathF.Exp(-10f * dt));
        Rotation = new Vector3(0, _bodyYaw, 0);
        _airTime = IsOnFloor() || Swimming ? 0 : _airTime + dt;
    }

    public const float StepHeight = 0.42f;

    /// <summary>Up a low ledge (a kerb, a root) instead of stopping against it (Baltic Drive's step-up).</summary>
    private void StepUp(Vector3 flat)
    {
        if (!IsOnFloor() || flat.LengthSquared() < 0.25f) return;
        var ahead = flat.Normalized() * 0.3f;
        var t = GlobalTransform;
        var hit = new KinematicCollision3D();
        if (!TestMove(t, ahead, hit) || MathF.Abs(hit.GetNormal().Y) > 0.4f) return;
        var up = Vector3.Up * StepHeight;
        if (TestMove(t, up)) return;                 // no room overhead
        if (TestMove(t.Translated(up), ahead)) return; // still blocked up there: a wall, not a step
        GlobalPosition += up;
    }

    public override void _Process(double delta)
    {
        UpdateCamera();
        Animate();
    }

    private void UpdateCamera()
    {
        _pivot.Position = new Vector3(0, Crouching ? 1.1f : Swimming ? 1.45f : 1.55f, 0);
        _pivot.GlobalRotation = new Vector3(_pitch, Yaw, 0);
        _arm.SpringLength = Mathf.Lerp(_arm.SpringLength, _armLength + (Speed > RunSpeed + 0.5f ? 0.8f : 0f), 0.1f);
    }

    /// <summary>The clip for the moment, cross-faded, its playback scaled to the real speed.</summary>
    private void Animate()
    {
        if (_anim is null) return;
        string clip; float scale = 1;
        if (Swimming) { clip = Speed > 0.3f ? "Swim" : "Float"; scale = Speed > 0.3f ? Speed / SwimClip : 1; }
        else if (_airTime > 0.25f && Velocity.Y < -2f) clip = "Fall";
        else if (_jumped && _airTime > 0) clip = "Jump";
        else if (Crouching) { clip = Speed > 0.2f ? "CrouchWalk" : "Crouch"; scale = Speed > 0.2f ? Speed / CrouchClip : 1; }
        else if (Speed < 0.2f) clip = "Idle";
        else if (Speed < 2.6f) { clip = "Walk"; scale = Speed / WalkClip; }
        else if (Speed < 5.6f) { clip = "Run"; scale = Speed / RunClip; }
        else { clip = "Sprint"; scale = Speed / SprintClip; }
        if (!_anim.HasAnimation(clip)) clip = "Idle";
        if (_anim.CurrentAnimation != clip) _anim.Play(clip, clip is "Jump" or "Fall" ? 0.12 : 0.22);
        _anim.SpeedScale = Math.Clamp(scale, 0.5f, 1.8f);
        State = clip;
    }
}
