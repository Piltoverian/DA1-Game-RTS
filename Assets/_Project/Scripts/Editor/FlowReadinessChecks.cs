using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using UnityEditor;
using UnityEngine;

// Regression checks for the actual post-merge failures. No gameplay state is modified in a live match.
public static class FlowReadinessChecks
{
    static int checks;
    static void Check(bool value, string message) { checks++; if (!value) throw new InvalidOperationException(message); }
    [MenuItem("Tools/RTS/Check Post-Merge Flow")]
    public static void Run()
    {
        checks = 0;
        string error = null;
        void Capture(string message, string trace, LogType type)
        { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) error ??= message; }
        Application.logMessageReceived += Capture;
        try { PauseInsideQueries(); HiddenOrders(); ClientMinimap(); }
        finally { Application.logMessageReceived -= Capture; }
        Check(error == null, "Regression checks logged a runtime error: " + error);
        Debug.Log($"Post-merge flow checks passed: {checks} assertions.");
    }

    static void PauseInsideQueries()
    {
        using var world = new World("Fog travel pause regression", WorldFlags.Game);
        var em = world.EntityManager;
        var field = em.CreateEntity();
        var worker = em.CreateEntity(typeof(FogTargetTravel), typeof(LocalTransform), typeof(MovementAgentComponent),
            typeof(MovementSteeringComponent), typeof(MoveOverride));
        em.SetComponentData(worker, LocalTransform.FromPosition(1, 0, 1));
        em.SetComponentData(worker, new MovementAgentComponent { hastarget = true, FieldEntity = field, velocity = new float3(2), preferredVelocity = new float3(2) });
        world.GetOrCreateSystem<FogTargetTravelSystem>().Update(world.Unmanaged);
        var stopped = em.GetComponentData<MovementAgentComponent>(worker);
        Check(!em.HasComponent<FogTargetTravel>(worker), "Arriving at a known area must finish fog travel without an iteration exception.");
        Check(!stopped.hastarget && math.all(stopped.velocity == 0) && math.all(stopped.preferredVelocity == 0), "Fog travel must stop actual movement.");
        Check(stopped.stopReason == MovementStopReason.Paused && stopped.FieldEntity == field, "Pause must retain field ownership.");
        Check(em.GetComponentData<MovementSteeringComponent>(worker).isSettled, "Pause must settle steering.");
        em.AddComponentData(worker, new BuilderComponent { State = BuilderState.Idle });
        world.GetOrCreateSystem<BuilderSystem>().Update(world.Unmanaged);
        Check(!em.IsComponentEnabled<BuilderComponent>(worker), "Builder stop uses the same query-safe movement path.");
    }

    static void HiddenOrders()
    {
        using var world = new World("Undiscovered target regression", WorldFlags.Game);
        var em = world.EntityManager;
        em.CreateSingleton(new GridComponent { width = 16, height = 16, cellsize = 1, initialized = true });
        using var visible = new NativeParallelMultiHashMap<int, int>(16, Allocator.Persistent);
        em.CreateSingleton(new FogOfWarSpatialSystemData { Visible = visible, Ready = true });
        var worker = em.CreateEntity(typeof(LocalTransform), typeof(EntityOwner), typeof(WorkerTag), typeof(WorkerGatherData), typeof(MoveOverride));
        em.SetComponentData(worker, new EntityOwner { PlayerID = 7 });
        em.SetComponentData(worker, LocalTransform.FromPosition(1, 0, 1));
        em.SetComponentData(worker, new MoveOverride { targetPosition = new float3(9, 0, 9), targetApplied = true });
        em.SetComponentEnabled<WorkerGatherData>(worker, false);
        var node = em.CreateEntity(typeof(LocalTransform), typeof(ResourceNodeData), typeof(ResourceNodeTag));
        em.SetComponentData(node, LocalTransform.FromPosition(4, 0, 4));
        em.SetComponentData(node, new ResourceNodeData { Type = ResourceType.Gold, Amount = 100 });
        var system = world.GetOrCreateSystem(typeof(CommandQueueElement).Assembly.GetType("CommandQueue"));
        CommandDataHelper.AddCommandToQueue(em, 7, worker, CommandType.TargetTo, targetEntity: node);
        system.Update(world.Unmanaged);
        Check(!em.IsComponentEnabled<WorkerGatherData>(worker), "An undiscovered raw entity must not start gathering.");
        Check(math.all(em.GetComponentData<MoveOverride>(worker).targetPosition == new float3(9, 0, 9)), "Rejected orders must preserve the previous order instead of moving to world zero.");
        visible.Add(4 * 16 + 4, 7);
        CommandDataHelper.AddCommandToQueue(em, 7, worker, CommandType.TargetTo, targetEntity: node);
        system.Update(world.Unmanaged);
        Check(em.IsComponentEnabled<WorkerGatherData>(worker) && em.GetComponentData<WorkerGatherData>(worker).TargetNode == node,
            "A revealed resource must still accept normal gather commands.");
    }

    static object Get(object owner, string name) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
    static void Set(object owner, string name, object value) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, value);
    static void Refresh(TacticalMinimap map)
    {
        Set(map, "nextRefresh", 0f);
        typeof(TacticalMinimap).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(map, null);
    }
    static void ClientMinimap()
    {
        var previous = World.DefaultGameObjectInjectionWorld;
        using var world = new World("Minimap client regression", WorldFlags.GameClient);
        GameObject go = null;
        try
        {
            World.DefaultGameObjectInjectionWorld = world; var em = world.EntityManager;
            var connection = em.CreateEntity(typeof(NetworkId), typeof(ClientPlayerState));
            var identity = new ClientPlayerState { PlayerId = 7, Phase = ClientLoadingPhase.ServerReady, MatchSessionId = 42, JoinGeneration = 1, Epoch = 1 };
            em.SetComponentData(connection, identity);
            var receiver = world.GetOrCreateSystemManaged<TerrainNetworkReceiveSystem>();
            typeof(TerrainNetworkReceiveSystem).GetProperty("Header").SetValue(receiver,
                new TerrainChunkGhost { Session = 42, JoinGeneration = 1, Epoch = 1 });
            var grid = new GridComponent { width = 16, height = 16, cellsize = 1 };
            receiver.View.SetGeometry(grid, default, new Dictionary<int, TerrainCellVisualData> { [0] = new TerrainCellVisualData(), [1] = new TerrainCellVisualData() });
            receiver.View.UpdateVisibility(new[] { 0 });
            var live = em.CreateEntity(typeof(LocalTransform), typeof(ResourceNodeData));
            em.SetComponentData(live, LocalTransform.FromPosition(.5f, 0, .5f));
            em.SetComponentData(live, new ResourceNodeData { Amount = 10 });
            var hidden = em.CreateEntity(typeof(LocalTransform), typeof(ResourceNodeData));
            em.SetComponentData(hidden, LocalTransform.FromPosition(2.5f, 0, .5f));
            em.SetComponentData(hidden, new ResourceNodeData { Amount = 10 });
            go = new GameObject("Minimap regression", typeof(RectTransform), typeof(CanvasRenderer)); go.SetActive(false);
            var map = go.AddComponent<TacticalMinimap>(); Set(map, "terrainSamples", 16); Refresh(map);
            var colors = (Color[])Get(map, "terrain");
            Check(colors != null && colors.Length == 256, "A client must render received terrain without an initialized simulation grid.");
            Check(colors[0].r > colors[1].r && colors[1].r > 0, "Visible terrain must be brighter than explored terrain.");
            Check(colors[2] == Color.black, "Unexplored terrain must remain black.");
            Check(((IList)Get(map, "markers")).Count == 1, "Live resource markers must follow client terrain visibility, not a missing simulation FOW singleton.");
            Check(FogOrderRules.IsVisible(em, 7, live) && !FogOrderRules.IsVisible(em, 7, hidden), "Client picking must obey received visibility.");
            float bright = colors[0].r;
            receiver.View.UpdateVisibility(Array.Empty<int>()); Refresh(map);
            Check(((Color[])Get(map, "terrain"))[0].r < bright, "Visibility-only changes must dim terrain without a geometry rebuild.");
            Check(((IList)Get(map, "markers")).Count == 0, "Markers must disappear when their cells leave sight.");
            identity.Epoch = 2; em.SetComponentData(connection, identity); Refresh(map);
            Check(Get(map, "terrain") == null && !(bool)Get(map, "canNavigate"), "A rejoin must not expose the previous epoch's terrain.");
        }
        finally
        {
            if (go)
            {
                var map = go.GetComponent<TacticalMinimap>();
                typeof(TacticalMinimap).GetMethod("ReleaseWorld", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(map, null);
                UnityEngine.Object.DestroyImmediate(go);
            }
            World.DefaultGameObjectInjectionWorld = previous;
        }
    }

    [MenuItem("Tools/RTS/Check All Flow Readiness")]
    public static void RunAll()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play before checking flow readiness.");
        const string root = "Artifacts/Verification/FlowReadiness";
        Directory.CreateDirectory(root);
        var report = new StringBuilder(DateTime.UtcNow.ToString("O") + "\n");
        int failures = 0;
        var suites = new[] { "CombatVisionChecks", "GameplayParityChecks", "PopulationUIChecks", "NetworkingProtocolChecks", "FlowReadinessChecks" };
        foreach (var name in suites)
        {
            var logs = new StringBuilder();
            void Capture(string message, string trace, LogType type) { logs.AppendLine(type + ": " + message); }
            Application.logMessageReceived += Capture;
            try { typeof(FlowReadinessChecks).Assembly.GetType(name).GetMethod("Run").Invoke(null, null); report.AppendLine("PASS " + name); }
            catch (Exception e) { failures++; report.AppendLine("FAIL " + name + ": " + (e.InnerException ?? e)); }
            finally { Application.logMessageReceived -= Capture; report.Append(logs); }
            File.WriteAllText(root + "/checks.txt", report.ToString());
        }
        if (failures > 0) throw new InvalidOperationException(failures + " flow readiness suites failed; see " + root + "/checks.txt");
        Debug.Log("All flow readiness suites passed; protocol suite includes terrain, rejoin, placement, catalog and memory checks.");
    }
}
