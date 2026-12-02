using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModernWarfare;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Scenes;

public static class ModernWarfareSetup
{
    public const string Folder = "Assets/_Project/Data/ModernWarfare";
    public const string ScenePath = "Assets/_Project/Scenes/ModernWarfare.unity";
    public const string SubPath = "Assets/_Project/Scenes/ModernWarfare/Simulation.unity";
    const string Fixture = "Assets/_Project/Tests/Fixtures/TwoCivDogfood/";
    static void FlushModernAssets()
    {
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var value in Resources.FindObjectsOfTypeAll<ScriptableObject>())
                if (value && AssetDatabase.GetAssetPath(value).StartsWith(Folder + "/", StringComparison.Ordinal))
                { EditorUtility.SetDirty(value); AssetDatabase.SaveAssetIfDirty(value); }
        }
        finally { AssetDatabase.StopAssetEditing(); }
    }
    static T Save<T>(string name, T value) where T : ScriptableObject
    {
        FlushModernAssets();
        value.name = name;
        string path = Folder + "/" + name + ".asset";
        var existing = AssetDatabase.LoadAssetAtPath<T>(path);
        if (existing) { EditorUtility.CopySerialized(value, existing); UnityEngine.Object.DestroyImmediate(value); EditorUtility.SetDirty(existing); return existing; }
        AssetDatabase.CreateAsset(value, path); return value;
    }
    static T New<T>(string name) where T : ScriptableObject => Save(name, ScriptableObject.CreateInstance<T>());
    static T Copy<T>(T source, string name) where T : ScriptableObject => Save(name, UnityEngine.Object.Instantiate(source));
    static string PrefabPath(string name) => Folder + "/Prefabs/" + name + ".prefab";
    static GameObject CopyPrefab(GameObject source, string name)
    {
        FlushModernAssets();
        string path = PrefabPath(name);
        if (!AssetDatabase.LoadAssetAtPath<GameObject>(path) && !AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(source), path))
            throw new InvalidOperationException("Could not copy prefab " + name);
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }
    static T Load<T>(string name) where T : UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>(Folder + "/" + name + ".asset");
    // Configure only after every copy/import has completed. Imports may replace native SO instances.
    static void FinalizeData()
    {
        var c = Load<ModernWarfareConfig>("Rules");
        var person = Load<UnitSO>("Recruit"); var basis = Load<BasedSO>("RecruitBase");
        var gather = Load<GatherAbilityDefinition>("GatherCrystal"); var build = Load<BuildAbilityDefinition>("Build");
        var attack = Load<AttackAbilityDefinition>("Rifle"); var storage = Load<StorageAbilityDefinition>("CrystalDepot");
        var train = Load<Train>("RecruitJob");
        basis.ID = "mw.person"; basis.Name = "Tan binh"; basis.Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath("Person"));
        basis.WorkRate = 1; basis.MaxHP = 100; basis.VisionRadiusCells = c.VisionCells; basis.JobCapacity = 1;
        basis.Abilities = new() { gather, build, attack }; basis.Jobs = new();
        person.basedSO = basis; person.IsEquipment = false; person.PopulationCost = 1; person.ResourceCosts = new() { new ResourcePair(ResourceType.Gold, c.RecruitCost) };
        gather.Id = "mw.gather"; gather.Capacity = c.CarryCapacity; gather.GatherRate = c.CarryCapacity; gather.GatherTime = c.LoadSeconds;
        attack.Id = "mw.rifle"; attack.Range = 6;
        var weapon = attack.Weapons[0]; weapon.Damage = 10; weapon.Cooldown = 1; attack.Weapons = new() { weapon };
        var antiTank = Load<AttackAbilityDefinition>("AntiTankAttack"); antiTank.Id = "mw.antitank"; antiTank.Range = 7;
        var antiShot = antiTank.Weapons[0]; antiShot.Damage = 50; antiShot.Cooldown = 3; antiTank.Weapons = new() { antiShot };
        storage.Id = "mw.storage"; storage.AcceptedResourceTypes = new() { ResourceType.Gold };
        train.Id = "mw.recruit"; train.WorkLoad = c.RecruitSeconds; train.OutputUnit = person; train.DisplayName = "Tuyen tan binh - 50 T";
        BuildingSO Configure(string name, string title, float cost, float seconds, float hp, bool recruits)
        {
            var b = Load<BuildingSO>(name); var data = Load<BasedSO>(name + "Base"); b.basedSO = data;
            data.ID = "mw." + name.ToLowerInvariant(); data.Name = title; data.WorkRate = 1; data.MaxHP = hp; data.VisionRadiusCells = c.VisionCells;
            data.Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(name));
            data.Jobs = recruits ? new() { train } : new(); data.Abilities = name == "Headquarters" || name == "Depot" ? new() { storage } : new();
            b.PopulationCapacity = 0; b.Cost = new() { new ResourcePair(ResourceType.Gold, cost) }; b.WorkLoad = seconds; return b;
        }
        var hq = Configure("Headquarters", "So chi huy", c.HeadquartersCost, c.HeadquartersSeconds, c.HeadquartersHP, false);
        var barracks = Configure("Barracks", "Doanh trai", c.BarracksCost, c.BarracksSeconds, c.BarracksHP, true);
        var depot = Configure("Depot", "Tram thu gom", c.DepotCost, c.DepotSeconds, c.DepotHP, false);
        var lab = Configure("Laboratory", "Phong nghien cuu", c.LaboratoryCost, c.LaboratorySeconds, c.StaffedBuildingHP, false);
        var workshop = Configure("Workshop", "Xuong khi tai", c.WorkshopCost, c.WorkshopSeconds, c.StaffedBuildingHP, false);
        var medical = Configure("Medical", "Tram quan y", c.MedicalCost, c.MedicalSeconds, c.StaffedBuildingHP, false);
        var tent = Configure("Tent", "Leu tap ket (phe B)", c.TentCost, c.TentSeconds, c.StaffedBuildingHP, false);
        var turret = Configure("Turret", "U sung", c.TurretCost, c.TurretSeconds, 500, false);
        var turretAttack = Load<AttackAbilityDefinition>("TurretAttack"); turretAttack.Id = "mw.turret.attack"; turretAttack.Range = 7;
        var turretShot = turretAttack.Weapons[0]; turretShot.Damage = 12; turretShot.Cooldown = .6f; turretAttack.Weapons = new() { turretShot };
        turret.basedSO.Abilities = new() { turretAttack };
        UnitSO Equipment(string name, string title, float hp, float damage, float cycle, float range, int cost)
        {
            var unit = Load<UnitSO>(name); var data = Load<BasedSO>(name + "Base"); var gun = Load<AttackAbilityDefinition>(name + "Attack");
            unit.basedSO = data; unit.IsEquipment = true; unit.PopulationCost = 1; unit.ResourceCosts = new() { new ResourcePair(ResourceType.Gold, cost) };
            data.ID = "mw." + name.ToLowerInvariant(); data.Name = title; data.MaxHP = hp; data.WorkRate = 1; data.VisionRadiusCells = c.VisionCells;
            data.Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(name)); data.Abilities = new() { gun }; data.Jobs = new();
            gun.Id = data.ID + ".attack"; gun.Range = range;
            var shot = gun.Weapons[0]; shot.Damage = damage; shot.Cooldown = cycle; gun.Weapons = new() { shot }; return unit;
        }
        var light = Equipment("LightVehicle", "Xe nhe", 300, 15, .8f, 7, c.LightVehicleCost);
        var tank = Equipment("Tank", "Xe tang", 800, 80, 3, 9, c.TankCost);
        build.Id = "mw.build"; build.Buildings = new() { hq, depot, barracks, lab, workshop, medical, turret, tent };
        var tree = Load<TechTreeDef>("TechTree"); tree.Id = "mw.tech"; tree.Nodes = new();
        var a = Load<CivDef>("Mechanized"); var bCiv = Load<CivDef>("Expeditionary");
        foreach (var civ in new[] { a, bCiv })
        {
            civ.TechTree = tree; civ.TownHallPrefab = hq.basedSO.Prefab; civ.StartWorker = basis.Prefab;
            civ.UnitUnlocks = new() { new CivUnitUnlockEntry { unitDefinition = person } };
        }
        a.Id = "mw.mechanized"; a.Name = "A - Lien doan Co gioi"; bCiv.Id = "mw.expeditionary"; bCiv.Name = "B - Doi Vien chinh Co dong";
        var registry = Load<GameDataRegistry>("Registry"); registry.Units = new() { person, light, tank }; registry.Buildings = new() { hq, depot, barracks, lab, workshop, medical, turret, tent };
        registry.Jobs = new() { train }; registry.Abilities = new() { gather, build, storage, attack, antiTank, turretAttack, Load<AttackAbilityDefinition>("LightVehicleAttack"), Load<AttackAbilityDefinition>("TankAttack") }; registry.Civs = new() { a, bCiv };
        registry.DefaultWorker = person; registry.DefaultTownHall = hq;
        FlushModernAssets();
        BindPrefab(Load<BasedSO>("RecruitBase"), Load<UnitSO>("Recruit"), null, default, Load<ModernWarfareConfig>("Rules"));
        BindPrefab(Load<BasedSO>("HeadquartersBase"), null, Load<BuildingSO>("Headquarters"), Structure.Headquarters, Load<ModernWarfareConfig>("Rules"));
        BindPrefab(Load<BasedSO>("BarracksBase"), null, Load<BuildingSO>("Barracks"), Structure.Barracks, Load<ModernWarfareConfig>("Rules"));
        BindPrefab(Load<BasedSO>("DepotBase"), null, Load<BuildingSO>("Depot"), Structure.Depot, Load<ModernWarfareConfig>("Rules"));
        BindPrefab(Load<BasedSO>("LaboratoryBase"), null, Load<BuildingSO>("Laboratory"), Structure.Laboratory, Load<ModernWarfareConfig>("Rules"));
        BindPrefab(Load<BasedSO>("WorkshopBase"), null, Load<BuildingSO>("Workshop"), Structure.Workshop, Load<ModernWarfareConfig>("Rules"));
        BindPrefab(Load<BasedSO>("MedicalBase"), null, Load<BuildingSO>("Medical"), Structure.Medical, Load<ModernWarfareConfig>("Rules"));
        BindPrefab(Load<BasedSO>("TentBase"), null, Load<BuildingSO>("Tent"), Structure.Tent, Load<ModernWarfareConfig>("Rules"));
        BindPrefab(Load<BasedSO>("TurretBase"), null, Load<BuildingSO>("Turret"), Structure.Turret, Load<ModernWarfareConfig>("Rules"));
        BindVehicle("LightVehicle", VehicleKind.Light); BindVehicle("Tank", VehicleKind.Tank);
    }
    static void BindVehicle(string name, VehicleKind kind)
    {
        var root = PrefabUtility.LoadPrefabContents(PrefabPath(name));
        try
        {
            var definition = Load<UnitSO>(name); var config = Load<ModernWarfareConfig>("Rules");
            root.GetComponent<UnitAuthoring>().unitDef = definition;
            var mover = root.GetComponent<MovementAgentAuthoring>(); mover.speed = kind == VehicleKind.Tank ? config.TankSpeed : config.LightVehicleSpeed;
            mover.diameterCells = kind == VehicleKind.Tank ? 2.5f : 2;
            var marker = root.GetComponent<ModernVehicleAuthoring>() ?? root.AddComponent<ModernVehicleAuthoring>();
            marker.Kind = kind; marker.BaseSpeed = mover.speed; marker.SelectionCollider = root.GetComponent<Collider>();
            var body = root.transform.Find("Vehicle Model");
            if (!body)
            {
                Material material = null;
                foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>())
                    if (!renderer.GetComponentInParent<HealthBarAuthoring>()) { material ??= renderer.sharedMaterial; renderer.gameObject.SetActive(false); }
                var primitive = GameObject.CreatePrimitive(PrimitiveType.Cube); primitive.name = "Vehicle Model";
                primitive.transform.SetParent(root.transform, false); UnityEngine.Object.DestroyImmediate(primitive.GetComponent<Collider>());
                primitive.transform.localPosition = new Vector3(0, .7f, 0); primitive.transform.localScale = kind == VehicleKind.Tank ? new Vector3(3, 1.4f, 4) : new Vector3(2, 1.2f, 3);
                if (material) primitive.GetComponent<Renderer>().sharedMaterial = material; body = primitive.transform;
            }
            marker.Model = body; marker.Muzzle = root.transform.Find("BulletSpawnPos");
            Transform Anchor(string label, Vector3 point)
            {
                var anchor = root.transform.Find(label);
                if (!anchor) { anchor = new GameObject(label).transform; anchor.SetParent(root.transform, false); }
                anchor.localPosition = point; return anchor;
            }
            marker.Entry = Anchor("Crew Entry", Vector3.right * 2); marker.Exit = Anchor("Crew Exit", Vector3.left * 2);
            marker.HealthBar = root.GetComponentInChildren<HealthBarAuthoring>(true)?.transform;
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(name));
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }
    static void BindPrefab(BasedSO basis, UnitSO unit, BuildingSO building, Structure kind, ModernWarfareConfig config)
    {
        bool person = building == null;
        if (person) unit = AssetDatabase.LoadAssetAtPath<UnitSO>(Folder + "/Recruit.asset");
        config = AssetDatabase.LoadAssetAtPath<ModernWarfareConfig>(Folder + "/Rules.asset");
        string path = AssetDatabase.GetAssetPath(basis.Prefab);
        if (!path.StartsWith(Folder + "/Prefabs/", StringComparison.Ordinal)) throw new InvalidOperationException("Refusing to edit original prefab: " + path);
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            if (person) {
                if (!root.GetComponent<UnitAuthoring>() || !root.GetComponent<MovementAgentAuthoring>())
                    throw new InvalidOperationException("Missing unit/mover on copied root " + root.name + " at " + path + ": " + string.Join(", ", root.GetComponents<Component>().Select(c => c ? c.GetType().Name : "missing script")));
                root.GetComponent<UnitAuthoring>().unitDef = unit; root.GetComponent<MovementAgentAuthoring>().speed = config.PersonSpeed;
            }
            else root.GetComponent<BuildingAuthoring>().buildingDef = building;
            var marker = root.GetComponent<ModernEntityAuthoring>() ?? root.AddComponent<ModernEntityAuthoring>();
            marker.IsPerson = person; marker.Structure = kind; marker.SelectionCollider = root.GetComponent<Collider>();
            var selected = root.GetComponent<SelectableObject>();
            marker.Model = root.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => !selected || r.gameObject != selected.visualGameObject)?.transform;
            marker.Muzzle = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "BulletSpawnPos");
            marker.HealthBar = root.GetComponentsInChildren<HealthBarAuthoring>(true).FirstOrDefault()?.transform;
            var production = root.GetComponent<ProductionAuthoring>();
            if (production) { production.offsetsFollowModel = true; marker.Entry = production.SpawnOffset; marker.Exit = production.RallyOffset; }
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }
    [MenuItem("Tools/Modern Warfare/1. Prepare prototype scene")]
    public static void Prepare()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before setup.");
        Directory.CreateDirectory(Folder + "/Prefabs");
        Directory.CreateDirectory("Assets/_Project/Scenes/ModernWarfare");
        AssetDatabase.Refresh();
        var config = AssetDatabase.LoadAssetAtPath<ModernWarfareConfig>(Folder + "/Rules.asset") ?? New<ModernWarfareConfig>("Rules");
        var recruit = Copy(AssetDatabase.LoadAssetAtPath<UnitSO>(Fixture + "Worker.asset"), "Recruit");
        recruit.basedSO = Copy(recruit.basedSO, "RecruitBase");
        recruit.basedSO.Prefab = CopyPrefab(recruit.basedSO.Prefab, "Person");
        recruit.basedSO.ID = "mw.person"; recruit.basedSO.Name = "Tan binh"; recruit.basedSO.WorkRate = 1;
        recruit.basedSO.MaxHP = 100; recruit.basedSO.VisionRadiusCells = config.VisionCells;
        recruit.PopulationCost = 1; recruit.ResourceCosts = new() { new ResourcePair(ResourceType.Gold, config.RecruitCost) };
        var gather = Copy(recruit.basedSO.Abilities.OfType<GatherAbilityDefinition>().Single(), "GatherCrystal");
        gather.Id = "mw.gather"; gather.Capacity = config.CarryCapacity; gather.GatherRate = config.CarryCapacity; gather.GatherTime = config.LoadSeconds;
        var build = Copy(recruit.basedSO.Abilities.OfType<BuildAbilityDefinition>().Single(), "Build"); build.Id = "mw.build";
        var attack = Copy(AssetDatabase.LoadAssetAtPath<AttackAbilityDefinition>("Assets/_Project/Data/Definitions/SoldierAttackDef.asset"), "Rifle");
        attack.Id = "mw.rifle"; attack.Range = 6;
        var weapon = attack.Weapons[0]; weapon.Damage = 10; weapon.Cooldown = 1; attack.Weapons = new() { weapon };
        recruit.basedSO.Abilities = new() { gather, build, attack }; recruit.basedSO.Jobs = new();
        var train = New<Train>("RecruitJob"); train.Id = "mw.recruit"; train.DisplayName = "Tuyen tan binh - 50 T";
        train.WorkLoad = config.RecruitSeconds; train.OutputUnit = recruit; train.Icon = recruit.basedSO.Icon;
        var storage = New<StorageAbilityDefinition>("CrystalDepot"); storage.Id = "mw.storage";
        storage.AcceptedResourceTypes = new() { ResourceType.Gold };
        BuildingSO Building(string source, string name, string title, Structure kind, float cost, float seconds, float hp)
        {
            var b = Copy(AssetDatabase.LoadAssetAtPath<BuildingSO>(source), name);
            b.basedSO = Copy(b.basedSO, name + "Base"); b.basedSO.Prefab = CopyPrefab(b.basedSO.Prefab, name);
            b.basedSO.ID = "mw." + name.ToLowerInvariant(); b.basedSO.Name = title; b.basedSO.WorkRate = 1;
            b.basedSO.MaxHP = hp; b.basedSO.VisionRadiusCells = config.VisionCells;
            b.basedSO.Abilities = kind == Structure.Barracks ? new() : new() { storage };
            b.basedSO.Jobs = kind == Structure.Barracks ? new() { train } : new();
            b.PopulationCapacity = 0; b.Cost = new() { new ResourcePair(ResourceType.Gold, cost) }; b.WorkLoad = seconds;
            BindPrefab(b.basedSO, null, b, kind, config);
            return b;
        }
        var headquarters = Building(Fixture + "TownHall.asset", "Headquarters", "So chi huy", Structure.Headquarters,
            config.HeadquartersCost, config.HeadquartersSeconds, config.HeadquartersHP);
        var barracks = Building("Assets/_Project/Data/Definitions/Buildings/Barracks.asset", "Barracks", "Doanh trai", Structure.Barracks,
            config.BarracksCost, config.BarracksSeconds, config.BarracksHP);
        var depot = Building("Assets/_Project/Data/Definitions/Buildings/ResourceDepot.asset", "Depot", "Tram thu gom", Structure.Depot,
            config.DepotCost, config.DepotSeconds, config.DepotHP);
        build.Buildings = new() { headquarters, depot, barracks };
        BindPrefab(recruit.basedSO, recruit, null, default, config);
        var tree = New<TechTreeDef>("TechTree"); tree.Id = "mw.tech";
        CivDef Civ(string name, string title)
        {
            var civ = New<CivDef>(name); civ.Id = "mw." + name.ToLowerInvariant(); civ.Name = title;
            civ.TechTree = tree; civ.StartWorker = recruit.basedSO.Prefab; civ.TownHallPrefab = headquarters.basedSO.Prefab;
            civ.UnitUnlocks = new() { new CivUnitUnlockEntry { unitDefinition = recruit } }; return civ;
        }
        var a = Civ("Mechanized", "A - Lien doan Co gioi"); var bCiv = Civ("Expeditionary", "B - Doi Vien chinh Co dong");
        var registry = New<GameDataRegistry>("Registry"); registry.Units = new() { recruit };
        registry.Buildings = new() { headquarters, depot, barracks }; registry.Jobs = new() { train };
        registry.Abilities = new() { gather, build, storage, attack }; registry.Civs = new() { a, bCiv };
        registry.DefaultWorker = recruit; registry.DefaultTownHall = headquarters;
        var mine = CopyPrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Tests/Fixtures/MapGeneration/TempGold.prefab"), "CrystalMine");
        var start = New<PlayerBootstrapSettings>("Start"); start.StartingWorkerCount = config.StartingPeople; start.PlacementRadiusCells = 24;
        start.StartingResources = new() { new ResourcePair(ResourceType.Gold, config.StartingCrystal) };
        var map = Copy(AssetDatabase.LoadAssetAtPath<MapGenConfig>("Assets/_Project/Data/Playable/SkirmishMap.asset"), "Map");
        map.MapSize = GridAuthoring.MapType.Medium; map.PlayerBootstrap = start; map.Terrain.players = 2;
        map.Terrain.mountainDensity = .18f; map.Resources.EnsureMainResourceVariety = false;
        map.Resources.Catalog = new() {
            new MapResourceDefinition { Id = "mw.home", Prefab = mine, Type = ResourceType.Gold, AmountPerMine = config.HomeMineStock, AllowedClusters = ResourceClusterMask.Main },
            new MapResourceDefinition { Id = "mw.expansion", Prefab = mine, Type = ResourceType.Gold, AmountPerMine = config.ExpansionMineStock, AllowedClusters = ResourceClusterMask.Secondary | ResourceClusterMask.Contested }
        };
        map.Resources.ClusterMin = map.Resources.ClusterMax = 1; map.Resources.Main.MinesPerCluster = 1;
        map.Resources.MainClusters = 1; map.Resources.SecondaryClusters = 1; map.Resources.AdvantageClusters = 0; map.Resources.ContestedClusters = 1;
        map.Resources.Main.DistanceCells = 15; map.Resources.CenterAttempts = 100; map.Resources.MemberAttempts = 160;
        foreach (var obj in new ScriptableObject[] { config, recruit, recruit.basedSO, gather, build, attack, train, storage, headquarters, headquarters.basedSO,
            barracks, barracks.basedSO, depot, depot.basedSO, tree, a, bCiv, registry, start, map }) if (obj) EditorUtility.SetDirty(obj);
        FlushModernAssets();
        foreach (string name in new[] { "Laboratory", "Workshop", "Medical", "Tent", "Turret" })
        {
            var extra = Copy(AssetDatabase.LoadAssetAtPath<BuildingSO>("Assets/_Project/Data/Definitions/Buildings/" + (name == "Turret" ? "DefenseTower" : "Barracks") + ".asset"), name);
            extra.basedSO = Copy(extra.basedSO, name + "Base");
            extra.basedSO.Prefab = CopyPrefab(extra.basedSO.Prefab, name);
        }
        Copy(AssetDatabase.LoadAssetAtPath<AttackAbilityDefinition>("Assets/_Project/Data/Definitions/SoldierAttackDef.asset"), "AntiTankAttack");
        Copy(AssetDatabase.LoadAssetAtPath<AttackAbilityDefinition>("Assets/_Project/Data/Definitions/SoldierAttackDef.asset"), "TurretAttack");
        foreach (string name in new[] { "LightVehicle", "Tank" })
        {
            var equipment = Copy(AssetDatabase.LoadAssetAtPath<UnitSO>(Fixture + "Soldier.asset"), name);
            equipment.basedSO = Copy(equipment.basedSO, name + "Base");
            equipment.basedSO.Prefab = CopyPrefab(equipment.basedSO.Prefab, name);
            Copy(AssetDatabase.LoadAssetAtPath<AttackAbilityDefinition>("Assets/_Project/Data/Definitions/SoldierAttackDef.asset"), name + "Attack");
        }
        FinalizeData();
        // Native imports may replace object instances; resolve saved assets before scene binding.
        config = AssetDatabase.LoadAssetAtPath<ModernWarfareConfig>(Folder + "/Rules.asset");
        registry = AssetDatabase.LoadAssetAtPath<GameDataRegistry>(Folder + "/Registry.asset");
        map = AssetDatabase.LoadAssetAtPath<MapGenConfig>(Folder + "/Map.asset");
        start = AssetDatabase.LoadAssetAtPath<PlayerBootstrapSettings>(Folder + "/Start.asset");
        barracks = AssetDatabase.LoadAssetAtPath<BuildingSO>(Folder + "/Barracks.asset");
        a = AssetDatabase.LoadAssetAtPath<CivDef>(Folder + "/Mechanized.asset");
        bCiv = AssetDatabase.LoadAssetAtPath<CivDef>(Folder + "/Expeditionary.asset");
        if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(SubPath)) AssetDatabase.CopyAsset("Assets/_Project/Scenes/Main/EntitySubscene.unity", SubPath);
        var sub = EditorSceneManager.OpenScene(SubPath, OpenSceneMode.Additive);
        foreach (var root in sub.GetRootGameObjects())
        {
            foreach (var binding in root.GetComponentsInChildren<PlayerContextAuthoring>(true))
            { binding.useBootstrapContext = true; binding.civDef = binding.playerId == 2 ? bCiv : a; EditorUtility.SetDirty(binding); }
            foreach (var r in root.GetComponentsInChildren<RegistryAuthoring>(true))
            { var so = new SerializedObject(r); so.FindProperty("gameDataRegistry").objectReferenceValue = registry; so.ApplyModifiedPropertiesWithoutUndo(); }
            foreach (var grid in root.GetComponentsInChildren<GridAuthoring>(true)) { grid.Config = map; grid.transform.localScale = new Vector3(16, 1, 16); EditorUtility.SetDirty(grid); }
            foreach (var bootstrap in root.GetComponentsInChildren<PlayerBootstrapAuthoring>(true))
            {
                bootstrap.Settings = start; bootstrap.MapConfig = map;
                bootstrap.Players = new() {
                    new PlayerBootstrapAuthoring.PlayerEntry { PlayerId = 1, SpawnSlot = 0, Civilization = a },
                    new PlayerBootstrapAuthoring.PlayerEntry { PlayerId = 2, SpawnSlot = 1, Civilization = bCiv }
                }; EditorUtility.SetDirty(bootstrap);
            }
        }
        var rulesRoot = sub.GetRootGameObjects().FirstOrDefault(o => o.GetComponent<ModernMatchAuthoring>());
        if (!rulesRoot) { rulesRoot = new GameObject("Modern Warfare rules"); SceneManager.MoveGameObjectToScene(rulesRoot, sub); }
        var rules = rulesRoot.GetComponent<ModernMatchAuthoring>() ?? rulesRoot.AddComponent<ModernMatchAuthoring>();
        rules.Config = config; rules.StartingBarracks = barracks.basedSO.Prefab;
        rules.LightVehicle = Load<UnitSO>("LightVehicle").basedSO.Prefab; rules.Tank = Load<UnitSO>("Tank").basedSO.Prefab;
        EditorSceneManager.MarkSceneDirty(sub); EditorSceneManager.SaveScene(sub); EditorSceneManager.CloseScene(sub, true);
        if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)) AssetDatabase.CopyAsset("Assets/_Project/Scenes/Main.unity", ScenePath);
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var binding in root.GetComponentsInChildren<PlayerContextAuthoring>(true))
            { binding.useBootstrapContext = true; binding.civDef = binding.playerId == 2 ? bCiv : a; EditorUtility.SetDirty(binding); }
            foreach (var s in root.GetComponentsInChildren<SubScene>(true)) s.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(SubPath);
            foreach (var controller in root.GetComponentsInChildren<PlayableSessionController>(true)) UnityEngine.Object.DestroyImmediate(controller);
            foreach (var resources in root.GetComponentsInChildren<ResourceGroup>(true)) resources.gameObject.SetActive(false);
            foreach (var pop in root.GetComponentsInChildren<PopText>(true)) pop.gameObject.SetActive(false);
            foreach (var info in root.GetComponentsInChildren<PlayerInfoText>(true)) info.gameObject.SetActive(false);
            foreach (var menu in root.GetComponentsInChildren<CommandMenu>(true))
            { var so = new SerializedObject(menu); so.FindProperty("presentationRegistry").objectReferenceValue = registry; so.ApplyModifiedPropertiesWithoutUndo(); }
        }
        var hudRoot = scene.GetRootGameObjects().FirstOrDefault(o => o.GetComponent<ModernHud>());
        if (!hudRoot) { hudRoot = new GameObject("Modern Warfare HUD"); SceneManager.MoveGameObjectToScene(hudRoot, scene); hudRoot.AddComponent<ModernHud>(); }
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); EditorSceneManager.CloseScene(scene, true);
        AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
        ModernModelImport.ApplyInstalledVisuals();
        ModernUIArtSetup.Apply();
        Directory.CreateDirectory("Temp/ModernWarfare"); File.WriteAllText("Temp/ModernWarfare/setup.txt", "Prepared " + ScenePath);
    }
}
