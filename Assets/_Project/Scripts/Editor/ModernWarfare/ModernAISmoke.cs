using System;
using System.Collections.Generic;
using System.IO;
using ModernWarfare;
using Unity.Collections;
using Unity.Entities;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Two independent opponents using normal paid rules and current sight. No state injection.
[InitializeOnLoad]
public static class ModernAISmoke
{
    const string Key = "ModernWarfare.AISmoke";
    static ModernOpponent first = new(), second = new();
    static double started, nextReport;
    static float nextDecision;
    static int peakPopulation, observedWorkshops, observedVehicles;
    static string snapshot = "";
    static readonly List<string> errors = new();
    static ModernAISmoke() { EditorApplication.update += Tick; Application.logMessageReceived += Log; }
    static void Log(string message, string stack, LogType type)
    { if (SessionState.GetBool(Key, false) && EditorApplication.isPlaying && (type == LogType.Error || type == LogType.Exception) && errors.Count < 10) errors.Add(message + "\n" + stack); }
    public static void Begin()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode first.");
        EditorSceneManager.OpenScene(ModernWarfareSetup.ScenePath);
        first = new(); second = new(); started = EditorApplication.timeSinceStartup; nextDecision = 0; nextReport = 0;
        peakPopulation = observedWorkshops = observedVehicles = 0; snapshot = ""; errors.Clear();
        SessionState.SetBool(Key, true); Save("RUNNING", 0, -1); EditorApplication.EnterPlaymode();
    }
    static void Save(string status, float simulation, int winner)
    {
        File.WriteAllText(ModernWarfareTools.Folder + "/ai-smoke.txt", $"{status}\nSimulation seconds: {simulation:0.0}\nWinner: {winner}\nPeak reserved people: {peakPopulation}\nObserved workshops: {observedWorkshops}\nObserved vehicles: {observedVehicles}\nAI uses visible targets and normal paid orders.\n{snapshot}\nERRORS:\n" + string.Join("\n", errors));
    }
    static string Describe(EntityManager em, int owner)
    {
        PlayerContextHelper.GetPlayerResourceByType(em, owner, ResourceType.Gold, out float funds);
        string text = $"Player {owner}: {funds:0} T, people {ModernRules.ReservedPopulation(em, owner)}";
        int[] roles = new int[4]; int miners = 0, training = 0, working = 0, fighting = 0, aboard = 0;
        using (var q = Vehicles.People(em))
        using (var all = q.ToEntityArray(Allocator.Temp))
            foreach (var e in all)
                if (em.GetComponentData<EntityOwner>(e).PlayerID == owner && ModernRules.Alive(em, e))
                {
                    var p = em.GetComponentData<Person>(e); roles[(int)p.Profession]++;
                    if (p.Assignment == Assignment.Training) training++;
                    if (p.Assignment == Assignment.Working) working++;
                    if (p.Assignment == Assignment.InsideVehicle) aboard++;
                    if (em.HasComponent<Target>(e) && em.GetComponentData<Target>(e).targetEntity != Entity.Null) fighting++;
                    if (em.HasComponent<WorkerGatherData>(e) && em.IsComponentEnabled<WorkerGatherData>(e)
                        && em.GetComponentData<WorkerGatherData>(e).State == WorkerGatherState.Gathering) miners++;
                }
        text += $"\nRoles Recruit/Combat/Medic/Research {string.Join("/", roles)}, mining {miners}, training {training}, working {working}, targets {fighting}, aboard {aboard}";
        if (PlayerContextHelper.GetPlayerContextEntity(em, owner, out var player, out _) == FunctionResult.Success && em.HasComponent<ResearchProgress>(player))
        {
            var tech = em.GetComponentData<ResearchProgress>(player);
            text += $"\nTech {tech.Active} {tech.Remaining:0.0}s, staff {tech.Staff}, basic {tech.Basic}, heavy {tech.Heavy}";
        }
        using (var q = em.CreateEntityQuery(typeof(ModernStructure), typeof(EntityOwner), typeof(EntityHealth)))
        using (var all = q.ToEntityArray(Allocator.Temp))
            foreach (var e in all)
                if (em.GetComponentData<EntityOwner>(e).PlayerID == owner && ModernRules.Alive(em, e))
                    text += $"\n{em.GetComponentData<ModernStructure>(e).Kind}: complete {ModernRules.Completed(em, e)}, HP {em.GetComponentData<EntityHealth>(e).CurrentHP:0}";
        return text;
    }
    static void Tick()
    {
        if (!SessionState.GetBool(Key, false) || !EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        EditorApplication.isPaused = false; EditorApplication.QueuePlayerLoopUpdate();
        try
        {
            if (started == 0) started = EditorApplication.timeSinceStartup;
            if (EditorApplication.timeSinceStartup - started > 300) throw new InvalidOperationException("AI match did not finish within the 5-minute wall-clock test window.");
            var world = World.DefaultGameObjectInjectionWorld; if (world == null || !world.IsCreated) return; var em = world.EntityManager;
            Time.timeScale = 5; if (ModernHud.Instance) ModernHud.Instance.EnableAI = false;
            using (var rulesQuery = em.CreateEntityQuery(typeof(Rules)))
                if (rulesQuery.CalculateEntityCount() == 1) { var r = rulesQuery.GetSingleton<Rules>(); r.WaitingForSelection = false; em.SetComponentData(rulesQuery.GetSingletonEntity(), r); }
            using var bootstrap = em.CreateEntityQuery(typeof(PlayerBootstrapState));
            if (bootstrap.CalculateEntityCount() != 1 || bootstrap.GetSingleton<PlayerBootstrapState>().Phase != PlayerBootstrapPhase.Ready) return;
            float elapsed = Time.timeSinceLevelLoad;
            using var resultQ = em.CreateEntityQuery(typeof(MatchResult)); var result = resultQ.GetSingleton<MatchResult>();
            if (result.Finished)
            {
                SessionState.SetBool(Key, false); Time.timeScale = 1; Save(errors.Count == 0 ? "PASS - autonomous AI match completed" : "FAIL - runtime errors", elapsed, result.Winner);
                if (Application.isBatchMode) EditorApplication.Exit(errors.Count == 0 ? 0 : 1); return;
            }
            if (elapsed >= nextDecision) { nextDecision = elapsed + 2; first.Tick(em, 1, elapsed); second.Tick(em, 2, elapsed); }
            if (EditorApplication.timeSinceStartup >= nextReport)
            {
                nextReport = EditorApplication.timeSinceStartup + 10;
                peakPopulation = Math.Max(peakPopulation, Math.Max(ModernRules.ReservedPopulation(em, 1), ModernRules.ReservedPopulation(em, 2)));
                using var structureQ = em.CreateEntityQuery(typeof(ModernStructure)); using var structures = structureQ.ToComponentDataArray<ModernStructure>(Allocator.Temp);
                int workshops = 0; foreach (var structure in structures) if (structure.Kind == Structure.Workshop) workshops++;
                observedWorkshops = Math.Max(observedWorkshops, workshops);
                using var vehicleQ = em.CreateEntityQuery(typeof(Vehicle)); observedVehicles = Math.Max(observedVehicles, vehicleQ.CalculateEntityCount());
                snapshot = Describe(em, 1) + "\n" + Describe(em, 2);
                Save("RUNNING", elapsed, -1);
            }
        }
        catch (Exception e) { errors.Add(e.ToString()); SessionState.SetBool(Key, false); Time.timeScale = 1; Save("FAIL", Time.timeSinceLevelLoad, -1); Debug.LogException(e); if (Application.isBatchMode) EditorApplication.Exit(1); }
    }
}
