using System.Linq;
using Godot;

namespace JustBad.Boot;

/// <summary>
/// Entry scene. Until the real main menu exists (M11), it is a dev launcher.
/// Command line (after <c>--</c>):
///   --smoke              print JUSTBAD_SMOKE_PASS and quit (headless CI check)
///   --lab=origin         open the OriginLab directly (add --test for the headless precision test)
/// </summary>
public partial class Boot : Control
{
	public const string Version = "0.1.0-m1";

	private static readonly (string Key, string Title, string Scene)[] Labs =
	{
		("terrain", "Terrain Lab — fly over Vardessa (M1.3)", "res://scenes/labs/TerrainLab.tscn"),
		("assets", "Asset Lab — every generated asset, markers shown (M1.7)", "res://scenes/labs/AssetLab.tscn"),
		("origin", "Origin Lab — a pile of crates at 60 km, rebasing every second", "res://scenes/labs/OriginLab.tscn"),
	};

	public override void _Ready()
	{
		var args = OS.GetCmdlineUserArgs();
		if (args.Contains("--smoke"))
		{
			GD.Print($"JUSTBAD_SMOKE_PASS version={Version} engine={Engine.GetVersionInfo()["string"]}");
			GetTree().Quit(0);
			return;
		}
		string? lab = args.FirstOrDefault(a => a.StartsWith("--lab="))?["--lab=".Length..];
		if (lab is not null)
		{
			var match = Labs.FirstOrDefault(l => l.Key == lab);
			if (match.Scene is null) { GD.PrintErr($"Unknown lab '{lab}'"); GetTree().Quit(2); return; }
			CallDeferred(MethodName.Open, match.Scene);
			return;
		}
		BuildMenu();
	}

	private void Open(string scene) => GetTree().ChangeSceneToFile(scene);

	private void BuildMenu()
	{
		var bg = new ColorRect { Color = new Color("07131f") };
		bg.SetAnchorsPreset(LayoutPreset.FullRect);
		AddChild(bg);

		var box = new VBoxContainer();
		box.SetAnchorsPreset(LayoutPreset.Center);
		box.AddThemeConstantOverride("separation", 14);
		AddChild(box);

		var title = new Label { Text = "JUST BAD", HorizontalAlignment = HorizontalAlignment.Center };
		title.AddThemeFontSizeOverride("font_size", 96);
		title.AddThemeColorOverride("font_color", new Color("e0352b"));
		box.AddChild(title);
		box.AddChild(new Label { Text = $"dev build {Version} — labs", HorizontalAlignment = HorizontalAlignment.Center });

		foreach (var (_, text, scene) in Labs)
		{
			var b = new Button { Text = text, CustomMinimumSize = new Vector2(620, 48) };
			b.Pressed += () => Open(scene);
			box.AddChild(b);
		}
		var quit = new Button { Text = "Quit", CustomMinimumSize = new Vector2(620, 40) };
		quit.Pressed += () => GetTree().Quit();
		box.AddChild(quit);

		// centre the box after layout
		box.Position = (GetViewportRect().Size - box.GetCombinedMinimumSize()) / 2;
	}
}
