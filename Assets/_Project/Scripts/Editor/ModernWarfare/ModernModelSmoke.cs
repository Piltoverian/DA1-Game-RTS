using System;
using System.IO;
using ModernWarfare;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Unity.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Visual integration check only; AI and unfinished construction/crew work are excluded.
[InitializeOnLoad]
public static class ModernModelSmoke
{
    const string Key = "ModernWarfare.ModelSmoke";
    static double started;
    static int phase, errors;
    static Entity actor;
    static float3 origin;
    static readonly System.Collections.Generic.HashSet<int> walkFrames = new();
    static double deathSince;
    static Entity target;
    static bool Animation => SessionState.GetBool(Key + ".Animation", false);
    static bool UIArt => SessionState.GetBool(Key + ".UIArt", false);
    static bool CameraCheck => SessionState.GetBool(Key + ".Camera", false);
    static double uiSince;
    static ModernModelSmoke() { EditorApplication.update += Tick; Application.logMessageReceived += Log; }
    static void Log(string message, string stack, LogType type)
    {
        if (SessionState.GetBool(Key, false) && EditorApplication.isPlaying && (type == LogType.Error || type == LogType.Exception))
        { errors++; File.AppendAllText("Temp/ModernWarfare/model-errors.txt", message + "\n" + stack + "\n"); }
    }
    public static void Begin(bool animation = false, bool uiArt = false, bool cameraCheck = false)
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop the current Play Mode first.");
        ModernModelImport.ValidateInstalled();
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != ModernWarfareSetup.ScenePath)
        {
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Unsaved scene; model assets are installed, but scene switching is deferred.");
            EditorSceneManager.OpenScene(ModernWarfareSetup.ScenePath);
        }
        SessionState.SetBool(Key + ".Animation", animation); walkFrames.Clear();
        SessionState.SetBool(Key + ".UIArt", uiArt);
        SessionState.SetBool(Key + ".Camera", cameraCheck);
        if (uiArt)
        {
            var gameView = EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.GameView")); gameView.Show();
            foreach (var path in new[] { "Docs/Validation/ModernWarfare-ui-recruit.png", "Docs/Validation/ModernWarfare-ui-medic.png" }) if (File.Exists(path)) File.Delete(path);
        }
        phase = errors = 0; started = EditorApplication.timeSinceStartup;
        SessionState.SetBool(Key, true); File.WriteAllText("Temp/ModernWarfare/model-smoke.txt", "RUNNING"); EditorApplication.EnterPlaymode();
    }
    static void Finish(string result)
    {
        SessionState.SetBool(Key, false); Time.timeScale = 1;
        File.WriteAllText("Docs/Validation/ModernWarfare-model-playmode.txt", result + "\nRuntime errors: " + errors);
        if (Animation) File.WriteAllText("Docs/Validation/ModernWarfare-animation-playmode.txt", result + "\nRuntime errors: " + errors);
        if (UIArt) File.WriteAllText("Docs/Validation/ModernWarfare-ui-playmode.txt", result + "\nRuntime errors: " + errors);
        if (CameraCheck) File.WriteAllText("Docs/Validation/ModernWarfare-camera-playmode.txt", result + "\nRuntime errors: " + errors);
        File.WriteAllText("Temp/ModernWarfare/model-smoke.txt", result + "\nRuntime errors: " + errors);
        EditorApplication.ExitPlaymode();
    }
    static void Tick()
    {
        if (!SessionState.GetBool(Key, false) || !EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        EditorApplication.isPaused = false; EditorApplication.QueuePlayerLoopUpdate();
        try
        {
            if (started == 0) started = EditorApplication.timeSinceStartup;
            if (EditorApplication.timeSinceStartup - started > 150) { Finish("FAIL: visual smoke timeout, phase " + phase); return; }
            Time.timeScale = 1; if (ModernHud.Instance) ModernHud.Instance.EnableAI = false;
            var world = World.DefaultGameObjectInjectionWorld; if (world == null || !world.IsCreated) return;
            var em = world.EntityManager;
            using (var q = em.CreateEntityQuery(typeof(Rules)))
                if (q.CalculateEntityCount() == 1) { var rules = q.GetSingleton<Rules>(); rules.WaitingForSelection = false; em.SetComponentData(q.GetSingletonEntity(), rules); }
            using var bootstrap = em.CreateEntityQuery(typeof(PlayerBootstrapState));
            if (bootstrap.CalculateEntityCount() != 1 || bootstrap.GetSingleton<PlayerBootstrapState>().Phase != PlayerBootstrapPhase.Ready) return;
            if (phase == 0)
            {
                if (CameraCheck) { var result = ModernCameraChecks.Run(em); Finish(errors == 0 ? result : "FAIL: runtime errors captured. " + result); return; }
                if (ModernRules.ReservedPopulation(em, 1) != 12) throw new InvalidOperationException("Model replacement changed initial population.");
                using var gridQ = em.CreateEntityQuery(typeof(GridComponent)); var grid = gridQ.GetSingleton<GridComponent>();
                var costs = em.GetBuffer<GridNodeCost>(gridQ.GetSingletonEntity()).AsNativeArray();
                using var peopleQ = em.CreateEntityQuery(typeof(Person), typeof(EntityOwner), typeof(LocalTransform)); using var people = peopleQ.ToEntityArray(Allocator.Temp);
                foreach (var candidate in people)
                {
                    if (em.GetComponentData<EntityOwner>(candidate).PlayerID != 1) continue;
                    var at = em.GetComponentData<LocalTransform>(candidate).Position;
                    float radius = em.GetComponentData<MovementAgentAvoidanceComponent>(candidate).radius;
                    // Only choose a segment already clear of the other people.
                    using var others = new NativeList<ModernApproach.Occupant>(Allocator.Temp);
                    foreach (var other in people) if (other != candidate) others.Add(new ModernApproach.Occupant {
                        Position = em.GetComponentData<LocalTransform>(other).Position.xz, Radius = em.GetComponentData<MovementAgentAvoidanceComponent>(other).radius });
                    for (int d = 0; d < 16; d++)
                    {
                        float angle = d * math.PI / 8;
                        var target = at + new float3(math.cos(angle), 0, math.sin(angle)) * 4;
                        if (!GridObstacleAvoidance.ClearSegment(at.xz, target.xz, radius, costs, grid)
                            || !ModernApproach.ClearPeople(at.xz, target.xz, radius, others.AsArray())) continue;
                        actor = candidate; origin = at;
                        CommandDataHelper.AddCommandToQueue(em, 1, actor, CommandType.Move, position: target); phase = 1; return;
                    }
                }
                throw new InvalidOperationException("No unobstructed visual movement test segment.");
            }
            if (Animation && phase == 1)
            {
                using var partsQ = em.CreateEntityQuery(typeof(ModernMotionPart), typeof(MaterialMeshInfo));
                using var parts = partsQ.ToEntityArray(Allocator.Temp);
                foreach (var partEntity in parts)
                {
                    var part = em.GetComponentData<ModernMotionPart>(partEntity);
                    if (part.Root == actor && part.Ready && part.Library.Value.Kind == MotionPartKind.Body)
                        walkFrames.Add(em.GetComponentData<MaterialMeshInfo>(partEntity).Mesh);
                }
            }
            if (phase == 1 && math.distance(origin.xz, em.GetComponentData<LocalTransform>(actor).Position.xz) >= 1.5f)
            {
                if (em.GetComponentData<EntityHealth>(actor).CurrentHP != 100 || ModernRules.ReservedPopulation(em, 1) != 12)
                    throw new InvalidOperationException("Visual movement altered HP or population.");
                if (UIArt)
                {
                    em.SetComponentEnabled<Selected>(actor, true); KnownTargetOrders.StopMove(em, actor);
                    if (!EntityPresentation.Icon(em, actor) || !EntityPresentation.Icon(em, actor).name.StartsWith("Recruit")) throw new InvalidOperationException("Recruit portrait did not resolve to new soldier artwork.");
                    uiSince = world.Time.ElapsedTime; phase = 5; return;
                }
                if (Animation)
                {
                    if (walkFrames.Count < 3) throw new InvalidOperationException("Expected at least three rendered walking frames; got " + walkFrames.Count);
                    KnownTargetOrders.StopMove(em, actor);
                    em.SetComponentData(actor, new Person { Profession = Profession.Combat, Assignment = Assignment.Idle });
                    target = em.CreateEntity(typeof(EntityHealth), typeof(EntityOwner), typeof(LocalTransform));
                    em.SetComponentData(target, new EntityOwner { PlayerID = 2 });
                    em.SetComponentData(target, new EntityHealth { CurrentHP = 10000, MaxHP = 10000 });
                    em.SetComponentData(target, LocalTransform.FromPosition(em.GetComponentData<LocalTransform>(actor).Position + new float3(0, 0, 3)));
                    CommandDataHelper.AddCommandToQueue(em, 1, actor, CommandType.TargetTo, targetEntity: target);
                    phase = 2; return;
                }
                Capture(); Finish(errors == 0 ? "PASS: installed models baked and local match started with 12 people; a new-model person moved at least 1.5m with HP/population preserved. AI disabled. Source assets contain no rig or imported animation clips." : "FAIL: captured runtime errors");
            }
            if (Animation && phase == 2 && em.GetComponentData<ModernVisualShot>(actor).Sequence > 0
                && em.GetComponentData<EntityHealth>(target).CurrentHP < 10000)
            {
                if (em.GetComponentData<ModernMotionRoot>(actor).Pose != MotionPose.Attack) return;
                var camera = Camera.main;
                if (camera) { var focus = (Vector3)em.GetComponentData<LocalTransform>(actor).Position; camera.orthographicSize = 4; camera.transform.position = focus + new Vector3(5, 4, -5); camera.transform.LookAt(focus + Vector3.up * .6f); }
                Capture();
                File.Copy("Docs/Validation/ModernWarfare-model-game.png", "Docs/Validation/ModernWarfare-animation-game.png", true);
                var health = em.GetComponentData<EntityHealth>(actor); health.CurrentHP = 0; em.SetComponentData(actor, health);
                phase = 3; return;
            }
            if (Animation && phase == 3 && !em.Exists(actor))
            {
                if (world.GetExistingSystemManaged<ModernMotionSystem>().ActiveDeathParts == 0) throw new InvalidOperationException("Death presentation was lost with the simulation entity.");
                if (ModernRules.ReservedPopulation(em, 1) != 11) throw new InvalidOperationException("Death visual retained gameplay population.");
                deathSince = world.Time.ElapsedTime; phase = 4;
            }
            if (Animation && phase == 4 && world.Time.ElapsedTime - deathSince > 2.8)
            {
                if (world.GetExistingSystemManaged<ModernMotionSystem>().ActiveDeathParts != 0) throw new InvalidOperationException("Death presentation failed to expire.");
                Finish(errors == 0 ? "PASS: animated prefab baking/local bootstrap12; person moved >=1.5m with " + walkFrames.Count + " distinct rendered gait frames, HP/population unchanged; fixture combat profession and enemy target exercised a real projectile and damage plus attack pose; fixture HP0 removed gameplay root/population immediately while death presentation survived, then expired. AI disabled. Fixture is animation coverage, not paid training/pathing acceptance." : "FAIL: captured runtime errors");
            }
            if (UIArt && phase == 5 && world.Time.ElapsedTime - uiSince > 1)
            {
                ScreenCapture.CaptureScreenshot("Docs/Validation/ModernWarfare-ui-recruit.png"); uiSince = world.Time.ElapsedTime; phase = 6;
            }
            else if (UIArt && phase == 6 && world.Time.ElapsedTime - uiSince > 1 && File.Exists("Docs/Validation/ModernWarfare-ui-recruit.png"))
            {
                var p = em.GetComponentData<Person>(actor); p.Profession = Profession.Medic; em.SetComponentData(actor, p);
                uiSince = world.Time.ElapsedTime; phase = 7;
            }
            else if (UIArt && phase == 7 && world.Time.ElapsedTime - uiSince > 1)
            {
                if (EntityPresentation.Icon(em, actor) != ModernUIIcons.Get("Medic")) throw new InvalidOperationException("Career portrait did not update.");
                ScreenCapture.CaptureScreenshot("Docs/Validation/ModernWarfare-ui-medic.png"); uiSince = world.Time.ElapsedTime; phase = 8;
            }
            else if (UIArt && phase == 8 && world.Time.ElapsedTime - uiSince > 1 && File.Exists("Docs/Validation/ModernWarfare-ui-medic.png"))
                Finish(errors == 0 ? "PASS: new UI sprites loaded in local Play Mode; selected recruit portrait resolves to Recruit soldier, career fixture changes to Medic portrait; captured Game View HUD screens; movement >=1.5m, HP100/pop12 retained. AI disabled. Career change is a visual fixture, not paid training acceptance." : "FAIL: runtime UI errors captured.");
        }
        catch (Exception e) { errors++; Finish("FAIL: " + e); }
    }
    static void Capture()
    {
        var camera = Camera.main; if (!camera) return;
        var oldTarget = camera.targetTexture; var oldActive = RenderTexture.active;
        var target = RenderTexture.GetTemporary(1600, 900, 24); var image = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        try
        {
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline)
                UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                    new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });
            else { camera.targetTexture = target; camera.Render(); }
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); image.Apply();
            File.WriteAllBytes("Docs/Validation/ModernWarfare-model-game.png", image.EncodeToPNG());
        }
        finally { camera.targetTexture = oldTarget; RenderTexture.active = oldActive; RenderTexture.ReleaseTemporary(target); UnityEngine.Object.DestroyImmediate(image); }
    }
}
