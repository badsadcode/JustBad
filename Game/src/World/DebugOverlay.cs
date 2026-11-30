using System;
using System.Collections.Generic;
using Godot;

namespace JustBad.World;

/// <summary>
/// Performance overlay (M1.8): FPS, a frame-time graph of the last ~4 seconds with 16.7 ms (60 fps) and 33 ms
/// lines, draw calls, primitives, video memory, and any extra lines the scene supplies (tiles, rebases...).
/// Toggle with F3. Cheap: one Label and one custom-drawn graph.
/// </summary>
public partial class DebugOverlay : CanvasLayer
{
    private const int History = 240;
    private readonly float[] _ms = new float[History];
    private int _head;
    private Label _text = null!;
    private Graph _graph = null!;

    /// <summary>Extra lines from the scene (e.g. terrain tiles, origin), refreshed every frame.</summary>
    public Func<IEnumerable<string>>? Extra { get; set; }

    public override void _Ready()
    {
        Layer = 100;
        var panel = new PanelContainer { Position = new Vector2(18, 0), AnchorLeft = 0 };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.55f), ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 8, ContentMarginBottom = 8, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 });
        var box = new VBoxContainer();
        panel.AddChild(box);
        _text = new Label();
        _text.AddThemeFontSizeOverride("font_size", 15);
        box.AddChild(_text);
        _graph = new Graph { Owner2 = this, CustomMinimumSize = new Vector2(360, 90) };
        box.AddChild(_graph);
        AddChild(panel);
        panel.Position = new Vector2(GetViewport().GetVisibleRect().Size.X - 400, 0);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.F3 }) Visible = !Visible;
    }

    public override void _Process(double delta)
    {
        _ms[_head] = (float)(delta * 1000);
        _head = (_head + 1) % History;
        if (!Visible) return;

        float worst = 0, sum = 0;
        foreach (float m in _ms) { worst = Math.Max(worst, m); sum += m; }
        var lines = new List<string>
        {
            $"{Engine.GetFramesPerSecond():0} fps   avg {sum / History:0.0} ms   worst {worst:0.0} ms (4 s)",
            $"draw calls {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0}   " +
            $"primitives {Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1e6:0.00} M",
            $"video memory {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB   " +
            $"static {Performance.GetMonitor(Performance.Monitor.MemoryStatic) / 1048576:0} MB",
        };
        if (Extra is not null) lines.AddRange(Extra());
        _text.Text = string.Join("\n", lines);
        _graph.QueueRedraw();
    }

    private partial class Graph : Control
    {
        public DebugOverlay Owner2 = null!;

        public override void _Draw()
        {
            var size = Size;
            const float maxMs = 50;
            float Y(float ms) => size.Y - Math.Min(ms, maxMs) / maxMs * size.Y;
            DrawRect(new Rect2(Vector2.Zero, size), new Color(0, 0, 0, 0.35f));
            DrawLine(new Vector2(0, Y(16.7f)), new Vector2(size.X, Y(16.7f)), new Color(0.3f, 0.9f, 0.4f, 0.6f));
            DrawLine(new Vector2(0, Y(33.3f)), new Vector2(size.X, Y(33.3f)), new Color(1f, 0.35f, 0.25f, 0.6f));
            var o = Owner2;
            float step = size.X / History;
            for (int i = 0; i < History; i++)
            {
                float m = o._ms[(o._head + i) % History];
                var c = m > 33.3f ? new Color(1f, 0.3f, 0.2f) : m > 16.7f ? new Color(1f, 0.8f, 0.2f) : new Color(0.4f, 0.9f, 1f);
                DrawLine(new Vector2(i * step, size.Y), new Vector2(i * step, Y(m)), c, Math.Max(step, 1));
            }
        }
    }
}
