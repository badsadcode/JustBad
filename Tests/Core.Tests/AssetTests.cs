using System;
using System.IO;
using System.Linq;
using JustBad.Core.Assets;
using Xunit;
using Xunit.Abstractions;

namespace JustBad.Core.Tests;

/// <summary>Reads the real generator output committed in Game/assets/generated (made by tools/fetch_assets.py).</summary>
public class AssetTests(ITestOutputHelper log)
{
    private static readonly string Generated = Path.Combine(RepoRoot(), "Game", "assets", "generated");

    private static string RepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "JustBad.sln"))) dir = Path.GetDirectoryName(dir)!;
        return dir;
    }

    private AssetDescription Load(string tool, string baseName)
    {
        string glb = Path.Combine(Generated, tool, baseName + ".glb");
        string man = Path.Combine(Generated, tool, baseName + ".noor.json");
        var d = AssetReader.Read(File.ReadAllBytes(glb), File.Exists(man) ? File.ReadAllText(man) : null, baseName);
        log.WriteLine(d.ToString());
        foreach (var i in d.Issues) log.WriteLine("  " + i);
        Assert.False(d.HasErrors);
        return d;
    }

    [Fact]
    public void EveryGeneratedAssetReadsWithoutErrors()
    {
        var all = Directory.GetFiles(Generated, "*.glb", SearchOption.AllDirectories).Where(f => !f.Contains(".lod")).ToList();
        Assert.True(all.Count >= 9, $"only {all.Count} assets; run tools/fetch_assets.py");
        foreach (var f in all)
        {
            string man = Path.ChangeExtension(f, null) + ".noor.json";
            var d = AssetReader.Read(File.ReadAllBytes(f), File.Exists(man) ? File.ReadAllText(man) : null, Path.GetFileNameWithoutExtension(f));
            log.WriteLine(d.ToString());
            Assert.False(d.HasErrors, string.Join("; ", d.Issues));
            Assert.NotEqual(AssetKind.Unknown, d.Kind);
        }
    }

    [Fact]
    public void CarHasWheelsSeatsDoorsAndPhysics()
    {
        var d = Load("badchopshop", "sedan_seventies_42");
        Assert.Equal(AssetKind.Vehicle, d.Kind);
        Assert.Equal(4, d.MarkersOf("vehicle.wheel").Count());
        Assert.Equal(4, d.MarkersOf("seat").Count());
        Assert.True(d.MarkersOf("door").Count() >= 4);
        Assert.True(d.Blocks.ContainsKey("vehicle"));
        Assert.Contains(d.Collision, c => c.Shape == "convex");
        // wheel props carry what a vehicle controller needs
        var wheel = d.MarkersOf("vehicle.wheel").First().Props;
        Assert.True(wheel.TryGetProperty("radius", out _));
    }

    [Fact]
    public void GunIsAWeaponWithSocketsAndClips()
    {
        var d = Load("badgun", "BadGun_rifle_modern_7");
        Assert.Equal(AssetKind.Weapon, d.Kind);
        Assert.Equal("rifle", d.SubKind);
        var sockets = d.MarkersOf("socket").Select(m => m.Id).ToList();
        log.WriteLine("sockets: " + string.Join(", ", sockets));
        Assert.True(sockets.Count >= 10);
        Assert.Contains(sockets, s => s.Contains("muzzle", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(d.Animations, a => a.Contains("Fire", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CharacterHasARigSocketsAndAnimations()
    {
        var name = Path.GetFileNameWithoutExtension(Directory.GetFiles(Path.Combine(Generated, "badcharacters"), "blocky_soldier_7_*.glb")[0]);
        var d = Load("badcharacters", name);
        Assert.Equal(AssetKind.Character, d.Kind);
        Assert.Equal(25, d.SkinJoints);
        // BadCharacters 3e86864 (29 Nov): 6 classic + 4 oriented hand mounts + 35 gear + 4 face sockets
        var sockets = d.MarkersOf("socket").Select(m => m.Id).ToList();
        Assert.Equal(49, sockets.Count);
        foreach (var s in new[] { "RightHand_Weapon", "LeftHand_Tool", "Back", "RightBeltSide", "Forehead", "Chin" })
            Assert.Contains(s, sockets);
        // the clips JUST BAD's milestones lean on (M2 movement, M3 vehicles, M4 rig work, M7 combat)
        foreach (var clip in new[] { "Idle", "Walk", "Run", "Sprint", "Jump", "ClimbUp", "LedgeGrab", "Swim", "Dive",
                                     "EnterCarFromLeft", "DriveCar", "CarryBoxWalk", "RifleAim", "DeathForward", "GetUpFromBack" })
            Assert.Contains(clip, d.Animations);
        log.WriteLine($"{sockets.Count} sockets, {d.Animations.Count} clips");
    }

    [Fact]
    public void AnimalKnowsItsSpeciesAndSaddle()
    {
        var d = Load("badzoo", "dog_5");
        Assert.Equal(AssetKind.Animal, d.Kind);
        Assert.Equal("dog", d.SubKind);
        Assert.True(d.SkinJoints >= 30);
        Assert.Contains(d.MarkersOf("socket"), m => m.Id.Contains("Saddle"));
    }

    [Fact]
    public void BuildingHasEntrancesAndLods()
    {
        var d = Load("badbuilding", "syn_slab");
        Assert.Equal(AssetKind.Building, d.Kind);
        Assert.Equal("0.2", d.Interchange);          // an older Noor version still reads
        Assert.Equal(10, d.MarkersOf("entrance").Count());
        Assert.True(d.LodFiles.Count >= 2, "LODs: " + string.Join(", ", d.LodFiles));
    }

    [Fact]
    public void WrongAxesAreReportedNotThrown()
    {
        var glb = File.ReadAllBytes(Path.Combine(Generated, "badchopshop", "van_seventies_7.glb"));
        string man = File.ReadAllText(Path.Combine(Generated, "badchopshop", "van_seventies_7.noor.json")).Replace("\"+Y\"", "\"+Z\"");
        var d = AssetReader.Read(glb, man);
        Assert.Contains(d.Issues, i => i.Level == IssueLevel.Error && i.Field == "space.up");
    }
}
