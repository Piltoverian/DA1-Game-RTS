using System;
using System.IO;
using System.Linq;
using System.Text;
using ModernWarfare;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Unity.Rendering;
using UnityEditor;
using UnityEngine;

public static class ModernAnimationChecks
{
    static int checks;
    static void Check(bool condition, string reason) { checks++; if (!condition) throw new InvalidOperationException(reason); }
    [MenuItem("Tools/Modern Warfare/Animation/4. Validate animation in Play Mode")]
    public static void PlayCheck() => ModernModelSmoke.Begin(true);
    [MenuItem("Tools/Modern Warfare/Animation/2. Check generated animation")]
    public static void Run()
    {
        checks = 0; var report = new StringBuilder("# Procedural animation validation\n\n| Library | Stored mesh entries | Unique poses |\n|---|---:|---:|\n");
        foreach (var guid in AssetDatabase.FindAssets("t:ModernMotionLibrary", new[] { ModernAnimationSetup.Folder }))
        {
            var library = AssetDatabase.LoadAssetAtPath<ModernMotionLibrary>(AssetDatabase.GUIDToAssetPath(guid));
            Check(library && library.Frames.Length > 1 && library.Clips.Length == 8 && library.Material, "Incomplete library.");
            foreach (var clip in library.Clips) Check(clip.Count > 0 && clip.Start >= 0 && clip.Start + clip.Count <= library.Frames.Length && clip.Seconds > 0, "Invalid clip bounds: " + library.name);
            foreach (var mesh in library.Frames.Distinct())
            {
                Check(mesh && mesh.vertexCount > 0, "Missing pose mesh: " + library.name);
                var b = mesh.bounds;
                Check(math.all(math.isfinite((float3)b.center)) && math.all(math.isfinite((float3)b.extents)), "Nonfinite pose bounds.");
            }
            report.AppendLine($"| {library.name} | {library.Frames.Length} | {library.Frames.Distinct().Count()} |");
        }
        var body = AssetDatabase.LoadAssetAtPath<ModernMotionLibrary>(ModernAnimationSetup.Folder + "/Person_Body.asset");
        var move = body.Clips[(int)MotionPose.Move];
        var a = body.Frames[move.Start].vertices; var bMove = body.Frames[move.Start + move.Count / 4].vertices;
        Check(a.Where((vertex, i) => Vector3.Distance(vertex, bMove[i]) > .01f).Any(), "Walking must deform limbs, not just rename static frames.");
        var person = new Person { Profession = Profession.Combat };
        Check(ModernMotionSystem.VisiblePart(MotionPartKind.Rifle, person, true) && !ModernMotionSystem.VisiblePart(MotionPartKind.Launcher, person, true), "Combat rifle presentation.");
        person.AntiTank = true;
        Check(!ModernMotionSystem.VisiblePart(MotionPartKind.Rifle, person, true) && ModernMotionSystem.VisiblePart(MotionPartKind.Launcher, person, true), "Anti-tank equipment presentation.");
        person.Profession = Profession.Medic;
        Check(ModernMotionSystem.VisiblePart(MotionPartKind.MedicPack, person, true) && !ModernMotionSystem.VisiblePart(MotionPartKind.Rifle, person, true), "Medic equipment never inherits a rifle.");
        StateChecks(); MechanicalChecks(); ModernModelImport.ValidateInstalled();
        report.AppendLine($"\nPASS: {checks} asset/state assertions. Generated procedural prototype animation; not imported humanoid rig animation.");
        File.WriteAllText("Docs/Validation/ModernWarfare-animation-checks.md", report.ToString());
    }
    static void MechanicalChecks()
    {
        using var world = new World("Modern mechanical presentation fixture", WorldFlags.Game);
        var em = world.EntityManager; world.SetTime(new Unity.Core.TimeData(10, .02f));
        var root = em.CreateEntity(typeof(ModernMotionRoot), typeof(ModernVisualShot), typeof(LocalTransform), typeof(LocalToWorld), typeof(EntityOwner), typeof(MovementAgentComponent), typeof(Target));
        em.SetComponentData(root, LocalTransform.Identity); em.SetComponentData(root, new LocalToWorld { Value = float4x4.identity });
        em.SetComponentData(root, new EntityOwner { PlayerID = 1 }); em.SetComponentData(root, new ModernVisualShot { Time = -100 });
        var target = em.CreateEntity(typeof(LocalTransform), typeof(EntityHealth));
        em.SetComponentData(target, LocalTransform.FromPosition(new float3(5, 0, 8))); em.SetComponentData(target, new EntityHealth { CurrentHP = 100 });
        em.SetComponentData(root, new Target { targetEntity = target });
        Entity Part(string id, bool manual)
        {
            var library = AssetDatabase.LoadAssetAtPath<ModernMotionLibrary>(ModernAnimationSetup.Folder + "/" + id + ".asset");
            var entity = em.CreateEntity(typeof(ModernMotionPart), typeof(MaterialMeshInfo), typeof(LocalToWorld), typeof(RenderBounds), typeof(Parent));
            em.SetComponentData(entity, new ModernMotionPart { Root = root, Library = library });
            em.SetComponentData(entity, new Parent { Value = root });
            em.AddSharedComponentManaged(entity, new RenderMeshArray(new[] { library.Material }, library.Frames));
            if (manual) em.AddComponent<ModernMotionManualTransform>(entity); return entity;
        }
        var wheel = Part("LightVehicle_Wheel0", false); var turret = Part("LightVehicle_Turret", true); var flash = Part("LightVehicle_Flash", true);
        var tread = Part("Tank_Treads", false); var tank = Part("Tank_Turret", true);
        var system = world.GetOrCreateSystemManaged<ModernMotionSystem>(); system.Update();
        int initial = em.GetComponentData<MaterialMeshInfo>(wheel).Mesh;
        em.SetComponentData(root, LocalTransform.FromPosition(new float3(.4f, 0, 0))); em.SetComponentData(root, new MovementAgentComponent { velocity = new float3(1, 0, 0) });
        system.Update(); int rolled = em.GetComponentData<MaterialMeshInfo>(wheel).Mesh;
        Check(initial != rolled && em.GetComponentData<ModernMotionPart>(wheel).Ready, "Wheel library is installed and rotates with actual travel distance.");
        int treadFrame = em.GetComponentData<MaterialMeshInfo>(tread).Mesh;
        em.SetComponentData(root, new MovementAgentComponent()); world.SetTime(new Unity.Core.TimeData(20, .02f)); system.Update();
        Check(em.GetComponentData<MaterialMeshInfo>(wheel).Mesh == rolled && em.GetComponentData<MaterialMeshInfo>(tread).Mesh == treadFrame, "Stopped wheels and tracks preserve their angle rather than spin or snap.");
        foreach (var part in new[] { turret, tank, flash })
        {
            var library = em.GetComponentData<ModernMotionPart>(part).Library.Value;
            var forward = math.normalize(em.GetComponentData<LocalToWorld>(part).Value.c2.xyz);
            var goal = new float3(5, library.Pivot.y, 8) - (float3)library.Pivot;
            Check(math.dot(forward, math.normalize(goal)) > .999f, "Turrets and their muzzle flash aim together toward the visible target.");
        }
        var defenseBase = Part("Defense_Base", true); var defenseGun = Part("Defense_Gun", true);
        var rotation = quaternion.RotateY(.8f); em.AddComponentData(root, new StationaryDefenseAim { Rotation = rotation });
        em.SetComponentData(root, new LocalToWorld { Value = new float4x4(rotation, float3.zero) }); system.Update();
        Check(math.distance(em.GetComponentData<LocalToWorld>(defenseBase).Value.c2.xyz, new float3(0, 0, 1)) < .001f, "Stationary defense base stays fixed while its gun aims.");
        Check(!em.GetComponentData<LocalToWorld>(defenseGun).Value.Equals(em.GetComponentData<LocalToWorld>(defenseBase).Value), "Defense gun rotates independently from the base.");
        Check(em.GetComponentData<LocalTransform>(root).Position.Equals(new float3(.4f, 0, 0)), "Mechanical animation never rewrites the gameplay transform.");
    }
    static void StateChecks()
    {
        using var world = new World("Modern animation state fixture", WorldFlags.Game); var em = world.EntityManager;
        world.SetTime(new Unity.Core.TimeData(10, .02f));
        var root = em.CreateEntity(typeof(ModernMotionRoot), typeof(ModernVisualShot), typeof(LocalTransform), typeof(Person), typeof(EntityHealth),
            typeof(MovementAgentComponent), typeof(WorkerGatherData), typeof(BuilderComponent), typeof(Target), typeof(ShootAttack));
        em.SetComponentData(root, LocalTransform.Identity); em.SetComponentData(root, new EntityHealth { CurrentHP = 100, MaxHP = 100 });
        em.SetComponentData(root, new ModernVisualShot { Time = -100 });
        em.SetComponentEnabled<WorkerGatherData>(root, false); em.SetComponentEnabled<BuilderComponent>(root, false); em.SetComponentEnabled<ShootAttack>(root, false);
        var system = world.GetOrCreateSystemManaged<ModernMotionSystem>();
        system.Update(); Check(em.GetComponentData<ModernMotionRoot>(root).Pose == MotionPose.Idle, "Idle state.");
        em.SetComponentData(root, new MovementAgentComponent { velocity = new float3(1, 0, 0) });
        system.Update(); Check(em.GetComponentData<ModernMotionRoot>(root).Pose == MotionPose.Move, "Actual movement drives gait.");
        em.SetComponentData(root, new MovementAgentComponent()); em.SetComponentData(root, new ModernVisualShot { Time = 10, Sequence = 1 });
        system.Update(); Check(em.GetComponentData<ModernMotionRoot>(root).Pose == MotionPose.Attack, "Actual shot signal drives attack/recoil.");
        em.SetComponentData(root, new ModernVisualShot { Time = -100 });
        em.SetComponentData(root, new WorkerGatherData { State = WorkerGatherState.Gathering }); em.SetComponentEnabled<WorkerGatherData>(root, true);
        system.Update(); Check(em.GetComponentData<ModernMotionRoot>(root).Pose == MotionPose.Gather, "Gather state.");
        em.SetComponentEnabled<WorkerGatherData>(root, false); em.SetComponentData(root, new BuilderComponent { State = BuilderState.Building }); em.SetComponentEnabled<BuilderComponent>(root, true);
        system.Update(); Check(em.GetComponentData<ModernMotionRoot>(root).Pose == MotionPose.Build, "Build/repair state.");
        em.SetComponentEnabled<BuilderComponent>(root, false); var patient = em.CreateEntity();
        em.SetComponentData(root, new Person { Profession = Profession.Medic, HealingTarget = patient });
        system.Update(); Check(em.GetComponentData<ModernMotionRoot>(root).Pose == MotionPose.Heal, "Healing follows an actual patient selection.");
        em.SetComponentData(root, new Person { Profession = Profession.Research, Assignment = Assignment.Working, Arrived = true });
        system.Update(); Check(em.GetComponentData<ModernMotionRoot>(root).Pose == MotionPose.Research, "Research only after arrival.");
        Check(em.GetComponentData<EntityHealth>(root).CurrentHP == 100 && em.GetComponentData<LocalTransform>(root).Position.Equals(float3.zero), "Presentation never moves gameplay roots or changes health.");
    }
    [MenuItem("Tools/Modern Warfare/Animation/3. Render animation pose sheet")]
    public static void Preview()
    {
        const int tile = 256, cols = 4, rows = 4;
        var atlas = new Texture2D(tile * cols, tile * rows, TextureFormat.RGB24, false);
        for (int i = 0; i < 16; i++)
        {
            string id = i < 8 ? "Person" : i < 11 ? "LightVehicle" : i < 14 ? "Tank" : "Turret";
            MotionPose pose = i < 8 ? (MotionPose)i : i == 8 || i == 11 ? MotionPose.Move : i == 10 || i == 13 ? MotionPose.Death : MotionPose.Attack;
            float time = pose == MotionPose.Move ? .2f : pose == MotionPose.Death ? .7f : pose == MotionPose.Attack ? .07f : .3f;
            var preview = new PreviewRenderUtility();
            try
            {
                var root = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ModernModelImport.Art + "/Visuals/" + id + ".prefab"));
                preview.AddSingleGO(root);
                var person = new Person { Profession = pose == MotionPose.Heal ? Profession.Medic : pose == MotionPose.Research ? Profession.Research : pose == MotionPose.Gather || pose == MotionPose.Build ? Profession.Recruit : Profession.Combat };
                foreach (var part in root.GetComponentsInChildren<ModernMotionPartAuthoring>())
                {
                    var lib = part.Library; int frame = lib.Frame(pose, time);
                    if (!ModernMotionSystem.VisiblePart(lib.Kind, person, id == "Person")) frame = 0;
                    if (lib.Kind == MotionPartKind.Tool && pose != MotionPose.Gather && pose != MotionPose.Build) frame = 0;
                    if (lib.Kind == MotionPartKind.Flash && pose != MotionPose.Attack && pose != MotionPose.Death) frame = 0;
                    part.GetComponent<MeshFilter>().sharedMesh = lib.Frames[frame];
                    if ((lib.Kind == MotionPartKind.Turret || lib.Kind == MotionPartKind.Flash) && (i == 9 || i == 12 || i == 15))
                    { var rotation = Quaternion.Euler(0, 35, 0); part.transform.localRotation = rotation; part.transform.localPosition = lib.Pivot - rotation * lib.Pivot; }
                }
                var bounds = ModernModelImport.BoundsOf(root); float distance = bounds.size.magnitude * 1.8f;
                preview.camera.transform.position = bounds.center + new Vector3(1, .6f, 1).normalized * distance;
                preview.camera.transform.LookAt(bounds.center); preview.camera.fieldOfView = 35;
                preview.camera.nearClipPlane = .01f; preview.camera.farClipPlane = distance * 4 + 20;
                preview.camera.backgroundColor = new Color(.17f, .19f, .22f); preview.camera.clearFlags = CameraClearFlags.SolidColor;
                preview.lights[0].intensity = 1.5f; preview.lights[0].transform.rotation = Quaternion.Euler(30, 150, 0); preview.lights[1].intensity = .8f;
                preview.BeginPreview(new Rect(0, 0, tile, tile), GUIStyle.none); preview.Render(true); var texture = preview.EndPreview();
                var old = RenderTexture.active; var target = RenderTexture.GetTemporary(tile, tile); Graphics.Blit(texture, target); RenderTexture.active = target;
                atlas.ReadPixels(new Rect(0, 0, tile, tile), i % cols * tile, (rows - 1 - i / cols) * tile);
                RenderTexture.active = old; RenderTexture.ReleaseTemporary(target);
            }
            finally { preview.Cleanup(); }
        }
        atlas.Apply(); File.WriteAllBytes("Docs/Validation/ModernWarfare-animation-poses.png", atlas.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(atlas);
    }
}
