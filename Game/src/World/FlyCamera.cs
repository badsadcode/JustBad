using System;
using Godot;
using JustBad.Terrain;
using JustBad.World;

namespace JustBad.World;

/// <summary>Debug free-fly camera. Hold right mouse to look; WASD move, Q/E down/up, Shift ×6, Ctrl ×0.15,
/// mouse wheel changes base speed. Never goes below the terrain (but can go under water). Must be a child of WorldRoot.</summary>
public partial class FlyCamera : Camera3D
{
    public double BaseSpeed { get; set; } = 40;
    public double Speed { get; private set; }

    private float _yaw, _pitch;
    private bool _looking;

    public override void _Ready()
    {
        Far = 120_000;
        Near = 0.25f;
        Fov = 65;
    }

    public void LookAtPoint(Vector3 target)
    {
        LookAt(target, Vector3.Up);
        var e = Rotation;
        _pitch = e.X; _yaw = e.Y;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Right)
            {
                _looking = mb.Pressed;
                Input.MouseMode = _looking ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
            }
            if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp) BaseSpeed = Math.Min(BaseSpeed * 1.25, 2000);
            if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown) BaseSpeed = Math.Max(BaseSpeed / 1.25, 2);
        }
        if (e is InputEventMouseMotion mm && _looking)
        {
            _yaw -= mm.Relative.X * 0.0025f;
            _pitch = Math.Clamp(_pitch - mm.Relative.Y * 0.0025f, -1.55f, 1.55f);
            Rotation = new Vector3(_pitch, _yaw, 0);
        }
    }

    public override void _Process(double delta)
    {
        var dir = Vector3.Zero;
        var b = GlobalTransform.Basis;
        if (Input.IsKeyPressed(Key.W)) dir -= b.Z;
        if (Input.IsKeyPressed(Key.S)) dir += b.Z;
        if (Input.IsKeyPressed(Key.A)) dir -= b.X;
        if (Input.IsKeyPressed(Key.D)) dir += b.X;
        if (Input.IsKeyPressed(Key.E)) dir += Vector3.Up;
        if (Input.IsKeyPressed(Key.Q)) dir -= Vector3.Up;
        Speed = BaseSpeed * (Input.IsKeyPressed(Key.Shift) ? 6 : 1) * (Input.IsKeyPressed(Key.Ctrl) ? 0.15 : 1);
        if (dir != Vector3.Zero) GlobalPosition += dir.Normalized() * (float)(Speed * delta);

        // never under the ground
        var origin = OriginService.Instance;
        var w = origin.WorldPositionOf(this);
        double ground = WorldData.Terrain.Height(w.X, w.Z);     // the seabed, not the sea: you can dive
        if (w.Y < ground + 1.7) GlobalPosition = GlobalPosition with { Y = (float)(ground + 1.7 - origin.Origin.Y) };
    }
}
