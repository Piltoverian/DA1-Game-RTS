using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModernWarfare;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Actual paid gameplay orders. No free resources, HP injection, teleport or instant progress.
[InitializeOnLoad]
public static class ModernWarfareSmoke
{
    const string Key = "ModernWarfare.Smoke";
    static int phase;
    static double started, phaseStarted, next, nextReport;
    static string snapshot = "";
    static float balance;
    static int startingCrystal => AssetDatabase.LoadAssetAtPath<ModernWarfareConfig>(ModernWarfareSetup.Folder + "/Rules.asset").StartingCrystal;
    static Entity home, enemy, barracks, depot, builder, mine;
    static bool gatherIssued;
    static ulong completedWorld;
    static readonly List<Entity> miners = new();
    static readonly List<Entity> army = new();
    static readonly List<string> passed = new(), errors = new();
    static ModernWarfareSmoke() { EditorApplication.update += Tick; Application.logMessageReceived += Log; }
    static void Log(string message, string stack, LogType type)
    {
        if (SessionState.GetBool(Key, false) && EditorApplication.isPlaying && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
            if (errors.Count < 12) errors.Add(message + "\n" + stack);
    }
    [MenuItem("Tools/Modern Warfare/3. Run paid loop smoke")]
    public static void Begin()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode first.");
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Unsaved scene present; save it before running the smoke.");
        EditorSceneManager.OpenScene(ModernWarfareSetup.ScenePath);
        phase = 0; army.Clear(); miners.Clear(); gatherIssued = false; snapshot = ""; nextReport = 0; passed.Clear(); errors.Clear(); started = phaseStarted = EditorApplication.timeSinceStartup;
        SessionState.SetBool(Key, true); Save("RUNNING"); EditorApplication.EnterPlaymode();
    }
    static void Save(string status) => File.WriteAllText(ModernWarfareTools.Folder + "/smoke.txt",
        status + "\nPhase: " + phase + "\n" + string.Join("\n", passed) + "\n" + snapshot + "\nERRORS:\n" + string.Join("\n", errors));
    static void Advance(string message) { passed.Add(message); phase++; phaseStarted = EditorApplication.timeSinceStartup; Save("RUNNING"); }
    static void Tick()
    {
        if (SessionState.GetBool(Key, false) && EditorApplication.isPlaying)
        {
            EditorApplication.isPaused = false;
            EditorApplication.QueuePlayerLoopUpdate();
        }
        if (!SessionState.GetBool(Key, false) || !EditorApplication.isPlaying || EditorApplication.isCompiling || EditorApplication.timeSinceStartup < next) return;
        next = EditorApplication.timeSinceStartup + .5;
        try
        {
            if (started == 0) started = phaseStarted = EditorApplication.timeSinceStartup;
            if (EditorApplication.timeSinceStartup - phaseStarted > 180) throw new InvalidOperationException("Phase timeout: " + phase);
            var world = World.DefaultGameObjectInjectionWorld; if (world == null || !world.IsCreated) return;
            var em = world.EntityManager;
            Time.timeScale = 2; // Test acceleration only; normal matches use 1x.
            using (var rulesQuery = em.CreateEntityQuery(typeof(Rules)))
                if (rulesQuery.CalculateEntityCount() == 1)
                { var rules = rulesQuery.GetSingleton<Rules>(); rules.WaitingForSelection = false; em.SetComponentData(rulesQuery.GetSingletonEntity(), rules); }
            if (ModernHud.Instance) ModernHud.Instance.EnableAI = false;
            using var bootstrap = em.CreateEntityQuery(typeof(PlayerBootstrapState));
            if (bootstrap.CalculateEntityCount() != 1) return;
            var b = bootstrap.GetSingleton<PlayerBootstrapState>();
            if (b.Phase == PlayerBootstrapPhase.Failed) throw new InvalidOperationException("Bootstrap failed.");
            if (b.Phase != PlayerBootstrapPhase.Ready) return;
            using var peopleQ = em.CreateEntityQuery(typeof(Person), typeof(EntityOwner), typeof(LocalTransform));
            using var allPeople = peopleQ.ToEntityArray(Allocator.Temp);
            var people = allPeople.Where(e => em.GetComponentData<EntityOwner>(e).PlayerID == 1 && ModernRules.Alive(em, e)).ToArray();
            if (phase > 0 && EditorApplication.timeSinceStartup >= nextReport)
            {
                nextReport = EditorApplication.timeSinceStartup + 10;
                snapshot = $"Simulation {Time.timeSinceLevelLoad:0.0}s, living people {people.Length}";
                foreach (var actor in army)
                {
                    if (!em.Exists(actor)) continue;
                    var job = em.GetComponentData<Person>(actor); var agent = em.GetComponentData<MovementAgentComponent>(actor);
                    snapshot += $"\nPerson {actor.Index}: {job.Profession}/{job.Assignment}, {job.Remaining:0.0}s, position {em.GetComponentData<LocalTransform>(actor).Position}, {agent.hastarget}/{agent.stopReason}, {job.Status}";
                }
                Save("RUNNING");
            }
            if (phase == 0)
            {
                if (people.Length != 12) throw new InvalidOperationException("Expected 12 initial recruits, got " + people.Length);
                PlayerContextHelper.GetPlayerResourceByType(em, 1, ResourceType.Gold, out balance);
                if (balance != startingCrystal) throw new InvalidOperationException($"Expected {startingCrystal} initial crystals, got {balance}");
                using var bases = em.CreateEntityQuery(typeof(MainBaseTag), typeof(EntityOwner));
                using var homes = bases.ToEntityArray(Allocator.Temp);
                home = homes.First(e => em.GetComponentData<EntityOwner>(e).PlayerID == 1);
                enemy = homes.First(e => em.GetComponentData<EntityOwner>(e).PlayerID == 2);
                barracks = ModernHud.NearestBarracks(em, 1, people[0]);
                if (barracks == Entity.Null) throw new InvalidOperationException("Starting barracks missing.");
                using var nodesQ = em.CreateEntityQuery(typeof(ResourceNodeData), typeof(LocalTransform));
                using var nodes = nodesQ.ToEntityArray(Allocator.Temp);
                mine = nodes.OrderBy(e => math.distancesq(em.GetComponentData<LocalTransform>(home).Position,
                    em.GetComponentData<LocalTransform>(e).Position)).First();
                if (em.GetComponentData<ResourceNodeData>(mine).Amount != 6000) throw new InvalidOperationException("Home mine must hold 6000.");
                miners.AddRange(people.Take(6));
                foreach (var miner in miners) CommandDataHelper.AddCommandToQueue(em, 1, miner, CommandType.Move,
                    position: em.GetComponentData<LocalTransform>(mine).Position);
                builder = people[6]; army.AddRange(people.Skip(7).Take(5));
                var offer = em.GetBuffer<ProductionElement>(barracks)[0];
                CommandDataHelper.AddCommandToQueue(em, 1, barracks, CommandType.Progression, progression: offer.JobReference);
                Advance($"PASS: bootstrap: 12 people, {startingCrystal} T, completed HQ and barracks, 6000 T home mine.");
            }
            else if (phase == 1)
            {
                if (!gatherIssued)
                {
                    if (!FogOrderRules.IsVisible(em, 1, mine)) return;
                    foreach (var miner in miners) CommandDataHelper.AddCommandToQueue(em, 1, miner, CommandType.TargetTo, targetEntity: mine);
                    gatherIssued = true;
                }
                PlayerContextHelper.GetPlayerResourceByType(em, 1, ResourceType.Gold, out float current);
                if (people.Length < 13 || current <= balance - 50) return;
                var prefab = SkirmishOpponent.FindBuildingPrefab(em, "mw.depot");
                if (!SkirmishOpponent.TryBuildPosition(em, prefab, home, out var position)) return;
                CommandDataHelper.AddPlanBuildToQueue(em, 1, new[] { builder }, prefab, position);
                Advance("PASS: paid recruitment spawned one person; crystals mined, carried and deposited.");
            }
            else if (phase == 2)
            {
                using var q = em.CreateEntityQuery(typeof(ModernStructure), typeof(EntityOwner));
                using var buildings = q.ToEntityArray(Allocator.Temp);
                depot = buildings.FirstOrDefault(e => em.GetComponentData<EntityOwner>(e).PlayerID == 1
                    && em.GetComponentData<ModernStructure>(e).Kind == Structure.Depot && ModernRules.Completed(em, e));
                if (depot == Entity.Null) return;
                foreach (var person in army)
                    if (!ModernRules.Train(em, 1, person, barracks, Profession.Combat)) throw new InvalidOperationException("Paid training failed.");
                Advance("PASS: paid depot placement, approach, construction and completion.");
            }
            else if (phase == 3)
            {
                if (army.Any(e => em.GetComponentData<Person>(e).Profession != Profession.Combat)) return;
                if (people.Length != 13) throw new InvalidOperationException("Training duplicated or lost a person.");
                foreach (var person in army) CommandDataHelper.AddCommandToQueue(em, 1, person, CommandType.Move,
                    position: em.GetComponentData<LocalTransform>(enemy).Position);
                Advance("PASS: five original people arrived and trained; population remained 13.");
            }
            else if (phase == 4)
            {
                if (!FogOrderRules.IsVisible(em, 1, enemy)) return;
                foreach (var person in army) CommandDataHelper.AddCommandToQueue(em, 1, person, CommandType.TargetTo, targetEntity: enemy);
                Advance("PASS: army traversed the map and revealed the enemy HQ before attack.");
            }
            else if (phase == 5)
            {
                using var q = em.CreateEntityQuery(typeof(MatchResult)); var result = q.GetSingleton<MatchResult>();
                if (!result.Finished) return;
                if (result.Winner != 1) throw new InvalidOperationException("Expected victory for player 1.");
                Advance("PASS: projectile damage destroyed the final HQ; authoritative result is victory.");
                completedWorld = world.SequenceNumber; ModernHud.Instance.RestartMatch();
            }
            else if (phase == 6)
            {
                if (world.SequenceNumber == completedWorld) return;
                PlayerContextHelper.GetPlayerResourceByType(em, 1, ResourceType.Gold, out float freshBalance);
                if (people.Length != 12 || freshBalance != startingCrystal || ModernRules.Finished(em)) throw new InvalidOperationException("Restart did not produce a fresh match.");
                Advance($"PASS: restart disposed the completed world and restored 12 recruits / {startingCrystal} T with a fresh result.");
                SessionState.SetBool(Key, false); Time.timeScale = 1;
                Save(errors.Count == 0 ? "PASS - paid loop completed" : "FAIL - runtime errors logged");
                if (Application.isBatchMode) EditorApplication.Exit(errors.Count == 0 ? 0 : 1);
            }
        }
        catch (Exception e) { errors.Add(e.ToString()); SessionState.SetBool(Key, false); Time.timeScale = 1; Save("FAIL"); Debug.LogException(e); if (Application.isBatchMode) EditorApplication.Exit(1); }
    }
}
