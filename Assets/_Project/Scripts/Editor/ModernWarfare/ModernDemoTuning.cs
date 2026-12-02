using System;
using System.IO;
using ModernWarfare;
using UnityEditor;
using UnityEngine;

public static class ModernDemoTuning
{
    const string Baseline = "Docs/Validation/ModernWarfare-rules-before-fast-demo.json";
    static T Load<T>(string id) where T : UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>(ModernWarfareSetup.Folder + "/" + id + ".asset");
    [MenuItem("Tools/Modern Warfare/Demo/Apply faster demo pacing")]
    public static void Apply()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before tuning the demo.");
        var c = Load<ModernWarfareConfig>("Rules");
        if (!File.Exists(Baseline)) File.WriteAllText(Baseline, JsonUtility.ToJson(c, true));
        c.StartingCrystal = 1800; c.LoadSeconds = 6; c.RecruitSeconds = 6;
        c.HeadquartersSeconds = 35; c.DepotSeconds = 12; c.BarracksSeconds = 16;
        c.LaboratorySeconds = 18; c.WorkshopSeconds = 20; c.MedicalSeconds = 16;
        c.TentSeconds = 10; c.TurretSeconds = 12;
        c.LearnSeconds = 4; c.ChangeSeconds = 6; c.RevertSeconds = 2; c.AntiTankSeconds = 4;
        c.BasicMechanizationSeconds = 30; c.HeavyMechanizationSeconds = 60; c.RecoverySeconds = 20;
        c.LightVehicleSeconds = 14; c.TankSeconds = 30;
        c.BoardSeconds = 1.25f; c.FastBoardSeconds = .75f; c.ModeSwitchSeconds = 1.5f; c.CaptureSeconds = 3;
        EditorUtility.SetDirty(c); Sync();
    }
    [MenuItem("Tools/Modern Warfare/Demo/Restore pre-demo rules")]
    public static void Restore()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode first.");
        if (!File.Exists(Baseline)) throw new InvalidOperationException("No pre-demo rules snapshot found.");
        var c = Load<ModernWarfareConfig>("Rules"); JsonUtility.FromJsonOverwrite(File.ReadAllText(Baseline), c);
        EditorUtility.SetDirty(c); Sync();
    }
    // The construction/recruit/gather pipeline bakes definition assets separately
    // from Rules. Keep those values aligned without regenerating scenes/prefabs.
    public static void Sync()
    {
        var c = Load<ModernWarfareConfig>("Rules");
        var start = Load<PlayerBootstrapSettings>("Start");
        start.StartingResources = new() { new ResourcePair(ResourceType.Gold, c.StartingCrystal) }; EditorUtility.SetDirty(start);
        var gather = Load<GatherAbilityDefinition>("GatherCrystal"); gather.GatherTime = c.LoadSeconds; EditorUtility.SetDirty(gather);
        var train = Load<Train>("RecruitJob"); train.WorkLoad = c.RecruitSeconds; EditorUtility.SetDirty(train);
        foreach (var pair in new[] { ("Headquarters", c.HeadquartersSeconds), ("Depot", c.DepotSeconds), ("Barracks", c.BarracksSeconds), ("Laboratory", c.LaboratorySeconds), ("Workshop", c.WorkshopSeconds), ("Medical", c.MedicalSeconds), ("Tent", c.TentSeconds), ("Turret", c.TurretSeconds) })
        {
            var building = Load<BuildingSO>(pair.Item1); building.WorkLoad = pair.Item2; EditorUtility.SetDirty(building);
        }
        AssetDatabase.SaveAssets();
        File.WriteAllText("Docs/Validation/ModernWarfare-demo-tuning.txt", $"Applied current rules to bootstrap, gather, recruit and eight construction definitions. Starting crystal {c.StartingCrystal}; gather {c.LoadSeconds}s; recruit {c.RecruitSeconds}s; career {c.LearnSeconds}/{c.ChangeSeconds}/{c.RevertSeconds}s; research {c.BasicMechanizationSeconds}/{c.HeavyMechanizationSeconds}s; vehicles {c.LightVehicleSeconds}/{c.TankSeconds}s. Costs, population, movement, HP and weapon damage unchanged by the demo preset.");
    }
}
