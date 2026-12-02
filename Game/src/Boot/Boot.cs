using System.Linq;
using Godot;

namespace JustBad.Boot;

/// <summary>
/// Entry scene. Until the real main menu exists (M11), it is a dev launcher.
/// Command line (after <c>--</c>):
///   --smoke              print JUSTBAD_SMOKE_PASS and quit (headless CI check)
///   --lab=play           Adrian on foot in the Terrain Lab (what the menu's first entry does)
///   --lab=origin         open the OriginLab directly (add --test for the headless precision test)
/// </summary>
public partial class Boot : Control
{
	public const string Version = "0.2.0-m2";

	private static readonly (string Key, string Title, string Scene)[] Labs =
	{
		("play", "Play as Adrian — on foot on the slice island (M2)", "res://scenes/labs/TerrainLab.tscn"),
		("benchmark", "Benchmark flight — 160 km over all eight regions at 300 m/s (M1.8)", "res://scenes/labs/TerrainLab.tscn"),
		("terrain", "Terrain Lab — fly over Vardessa (M1.3)", "res://scenes/labs/TerrainLab.tscn"),
		("assets", "Asset Lab — every generated asset, markers shown (M1.7)", "res://scenes/labs/AssetLab.tscn"),
		("vegetation", "Vegetation Lab — the tree palette, 43 species by zone (D32)", "res://scenes/labs/VegetationLab.tscn"),
		("lineup", "Lineup Lab — characters from a folder side by side (--dir=…)", "res://scenes/labs/LineupLab.tscn"),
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
			JustBad.Labs.TerrainLab.BenchmarkRequested = match.Key == "benchmark";
			JustBad.Labs.TerrainLab.OnFootRequested = match.Key == "play";
			CallDeferred(MethodName.Open, match.Scene);
			return;
		}
		BuildMenu();
	}

	private void Open(string scene) => GetTree().ChangeSceneToFile(scene);

	private void OpenLab(string key, string scene)
	{
		JustBad.Labs.TerrainLab.BenchmarkRequested = key == "benchmark";
		JustBad.Labs.TerrainLab.OnFootRequested = key == "play";
		Open(scene);
	}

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

		foreach (var (key, text, scene) in Labs)
		{
			var b = new Button { Text = text, CustomMinimumSize = new Vector2(620, 48) };
			b.Pressed += () => OpenLab(key, scene);
			box.AddChild(b);
		}
		var quit = new Button { Text = "Quit", CustomMinimumSize = new Vector2(620, 40) };
		quit.Pressed += () => GetTree().Quit();
		box.AddChild(quit);

		// centre the box after layout
		box.Position = (GetViewportRect().Size - box.GetCombinedMinimumSize()) / 2;
	}
}
