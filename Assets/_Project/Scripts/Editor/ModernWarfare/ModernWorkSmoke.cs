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

[InitializeOnLoad]
public static class ModernWorkSmoke
{
    const string Key = "ModernWarfare.WorkSmoke";
    static int phase;
    static double since, next, nextReport;
    static string snapshot;
    static Entity home, mine, builder, researcher, maker, driver, lab, workshop, vehicle;
    static float3 moveStart;
    static readonly List<Entity> miners = new();
    static readonly List<string> passed = new(), errors = new();
    static bool gatherIssued;
    static ModernWorkSmoke() { EditorApplication.update += Tick; Application.logMessageReceived += Log; }
    static void Log(string m, string trace, LogType type)
    { if (SessionState.GetBool(Key, false) && EditorApplication.isPlaying && (type == LogType.Error || type == LogType.Exception) && errors.Count < 10) errors.Add(m + "\n" + trace); }
    public static void Begin()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode first.");
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Save the dirty scene before running the smoke.");
        EditorSceneManager.OpenScene(ModernWarfareSetup.ScenePath);
        phase = 0; since = EditorApplication.timeSinceStartup; nextReport = 0; snapshot = ""; gatherIssued = false; passed.Clear(); errors.Clear(); miners.Clear();
        SessionState.SetBool(Key, true); Save("RUNNING"); EditorApplication.EnterPlaymode();
    }
    static void Save(string status) => File.WriteAllText(ModernWarfareTools.Folder + "/work-smoke.txt", status + "\nPhase: " + phase + "\n" + string.Join("\n", passed) + "\n" + snapshot + "\nERRORS:\n" + string.Join("\n", errors));
    static void Advance(string result) { passed.Add("PASS: " + result); phase++; since = EditorApplication.timeSinceStartup; Save("RUNNING"); }
    static Entity Find(EntityManager em, Structure kind)
    {
        using var q = em.CreateEntityQuery(typeof(ModernStructure), typeof(EntityOwner)); using var all = q.ToEntityArray(Allocator.Temp);
        return all.FirstOrDefault(e => em.GetComponentData<ModernStructure>(e).Kind == kind && em.GetComponentData<EntityOwner>(e).PlayerID == 1 && ModernRules.Completed(em, e));
    }
    static void Tick()
    {
        if (!SessionState.GetBool(Key, false) || !EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        EditorApplication.isPaused = false; EditorApplication.QueuePlayerLoopUpdate();
        if (EditorApplication.timeSinceStartup < next) return; next = EditorApplication.timeSinceStartup + .5;
        try
        {
            Time.timeScale = 2; if (since == 0) since = EditorApplication.timeSinceStartup;
            if (EditorApplication.timeSinceStartup - since > 180) throw new InvalidOperationException("Paid work-loop timeout in phase " + phase);
            var world = World.DefaultGameObjectInjectionWorld; if (world == null || !world.IsCreated) return; var em = world.EntityManager;
            if (ModernHud.Instance) ModernHud.Instance.EnableAI = false;
            using (var rulesQ = em.CreateEntityQuery(typeof(Rules)))
                if (rulesQ.CalculateEntityCount() == 1) { var r = rulesQ.GetSingleton<Rules>(); r.WaitingForSelection = false; em.SetComponentData(rulesQ.GetSingletonEntity(), r); }
            using var bootstrap = em.CreateEntityQuery(typeof(PlayerBootstrapState));
            if (bootstrap.CalculateEntityCount() != 1 || bootstrap.GetSingleton<PlayerBootstrapState>().Phase != PlayerBootstrapPhase.Ready) return;
            if (phase > 0 && EditorApplication.timeSinceStartup >= nextReport)
            {
                nextReport = EditorApplication.timeSinceStartup + 10;
                PlayerContextHelper.GetPlayerResourceByType(em, 1, ResourceType.Gold, out float funds);
                PlayerContextHelper.GetPlayerContextEntity(em, 1, out var owner, out _);
                var tech = em.GetComponentData<ResearchProgress>(owner);
                var worker = em.GetComponentData<Person>(researcher);
                snapshot = $"Simulation {Time.timeSinceLevelLoad:0.0}s | Funds {funds:0} | Research {tech.Active} {tech.Remaining:0.0}s, staff {tech.Staff}, basic {tech.Basic}\nResearcher: {worker.Assignment}, arrived {worker.Arrived}, {worker.Status}";
                var agent = em.GetComponentData<MovementAgentComponent>(researcher);
                var move = em.GetComponentData<MoveOverride>(researcher);
                snapshot += $"\nPosition {em.GetComponentData<LocalTransform>(researcher).Position}, move {em.IsComponentEnabled<MoveOverride>(researcher)} applied {move.targetApplied} goal {move.targetPosition}, agent {agent.hastarget}/{agent.stopReason}, resolved {agent.realTarget}";
                if (lab != Entity.Null && em.Exists(lab)) snapshot += $"\nLab {em.GetComponentData<LocalTransform>(lab).Position}, bounds {em.GetComponentData<BlockageData>(lab).LocalRect.MinPoint} / {em.GetComponentData<BlockageData>(lab).LocalRect.MaxPoint}";
                var position = em.GetComponentData<LocalTransform>(researcher).Position;
                var avoidance = em.GetComponentData<MovementAgentAvoidanceComponent>(researcher);
                var steering = em.GetComponentData<MovementSteeringComponent>(researcher);
                snapshot += $"\nVelocity {agent.velocity}, preferred {agent.preferredVelocity}, radius {avoidance.radius}, stop {steering.stoppingDistance}, neighbors {avoidance.neighborCount}, stuck {steering.stuckTime:0.0}";
                foreach (var actor in new[] { builder, maker, driver })
                {
                    var state = em.GetComponentData<Person>(actor);
                    snapshot += $"\nActor {actor.Index}: {state.Assignment}, arrived {state.Arrived}, position {em.GetComponentData<LocalTransform>(actor).Position}, {state.Status}";
                    if (actor == builder)
                    {
                        var building = em.GetComponentData<BuilderComponent>(actor);
                        var moving = em.GetComponentData<MovementAgentComponent>(actor);
                        snapshot += $"\nBuilder: {building.State}, enabled {em.IsComponentEnabled<BuilderComponent>(actor)}, target {building.TargetConstructionSite}, moving {moving.hastarget}/{moving.stopReason}";
                    }
                }
                if (vehicle != Entity.Null && em.Exists(vehicle))
                {
                    var vehiclePosition = em.GetComponentData<LocalTransform>(vehicle).Position;
                    var driverPosition = em.GetComponentData<LocalTransform>(driver).Position;
                    snapshot += $"\nVehicle {vehiclePosition}, radius {em.GetComponentData<MovementAgentAvoidanceComponent>(vehicle).radius}, driver distance {math.distance(driverPosition.xz, vehiclePosition.xz):0.000}, boarding {em.GetComponentData<Person>(driver).Remaining:0.00}s";
                    using var nearQ = em.CreateEntityQuery(typeof(Person), typeof(LocalTransform));
                    using var nearby = nearQ.ToEntityArray(Allocator.Temp);
                    foreach (var other in nearby)
                    {
                        var at = em.GetComponentData<LocalTransform>(other).Position;
                        if (other != driver && math.distancesq(at.xz, driverPosition.xz) < 25)
                        { var person = em.GetComponentData<Person>(other); snapshot += $"\nNear driver {other.Index}: {at}, {person.Assignment}, protected {person.DirectOrder}"; }
                    }
                }
                using (var grids = em.CreateEntityQuery(typeof(GridComponent), typeof(GridNodeCost)))
                {
                    var grid = grids.GetSingleton<GridComponent>(); var root = grids.GetSingletonEntity();
                    var costs = em.GetBuffer<GridNodeCost>(root).AsNativeArray();
                    var cell = GridHelper.WorldToGrid(position, grid);
                    snapshot += $"\nGrid origin {grid.origin}, size {grid.cellsize}, worker cell {cell}, goal clear {GridObstacleAvoidance.FootprintClear(move.targetPosition.xz, avoidance.radius, costs, grid)}, direct clear {GridObstacleAvoidance.ClearSegment(position.xz, move.targetPosition.xz, avoidance.radius, costs, grid)}";
                    if (agent.FieldEntity != Entity.Null && em.HasBuffer<FieldNode>(agent.FieldEntity))
                    { var node = em.GetBuffer<FieldNode>(agent.FieldEntity)[GridHelper.GetNodeIndex(cell, grid)]; snapshot += $"\nFlow cost {node.bestcost}, direction {node.direction}"; }
                    for (int z = cell.y + 3; z >= cell.y - 3; z--)
                    {
                        snapshot += "\n";
                        for (int x = cell.x - 3; x <= cell.x + 3; x++)
                            snapshot += x < 0 || z < 0 || x >= grid.width || z >= grid.height ? "?" : costs[z * grid.width + x].cost >= 255 ? "#" : ".";
                    }
                }
                using (var neighborsQ = em.CreateEntityQuery(typeof(Person), typeof(LocalTransform)))
                using (var neighbors = neighborsQ.ToEntityArray(Allocator.Temp))
                    foreach (var neighbor in neighbors)
                    {
                        var at = em.GetComponentData<LocalTransform>(neighbor).Position;
                        if (neighbor != researcher && math.distancesq(at.xz, position.xz) < 36)
                            snapshot += $"\nNearby person {neighbor.Index} {at} {em.GetComponentData<Person>(neighbor).Assignment}";
                    }
                foreach (var miner in miners)
                {
                    var g = em.GetComponentData<WorkerGatherData>(miner);
                    snapshot += $"\nMiner {miner.Index}: {g.State}, cargo {g.CarryAmount}, enabled {em.IsComponentEnabled<WorkerGatherData>(miner)}, {em.GetComponentData<Person>(miner).Status}";
                }
                Save("RUNNING");
            }
            if (phase == 0)
            {
                home = Find(em, Structure.Headquarters);
                using var peopleQ = em.CreateEntityQuery(typeof(Person), typeof(EntityOwner)); using var all = peopleQ.ToEntityArray(Allocator.Temp);
                var people = all.Where(e => em.GetComponentData<EntityOwner>(e).PlayerID == 1).ToArray();
                if (people.Length != 12) throw new InvalidOperationException("Expected 12 initial people.");
                miners.AddRange(people.Take(6)); builder = people[6]; researcher = people[7]; maker = people[8]; driver = people[9];
                using var nodesQ = em.CreateEntityQuery(typeof(ResourceNodeData), typeof(LocalTransform)); using var nodes = nodesQ.ToEntityArray(Allocator.Temp);
                mine = nodes.OrderBy(e => math.distancesq(em.GetComponentData<LocalTransform>(home).Position, em.GetComponentData<LocalTransform>(e).Position)).First();
                foreach (var person in miners) CommandDataHelper.AddCommandToQueue(em, 1, person, CommandType.Move, position: em.GetComponentData<LocalTransform>(mine).Position);
                var barracks = Find(em, Structure.Barracks);
                if (!ModernRules.Train(em, 1, researcher, barracks, Profession.Research) || !ModernRules.Train(em, 1, maker, barracks, Profession.Combat)
                    || !ModernRules.Train(em, 1, driver, barracks, Profession.Combat)) throw new InvalidOperationException("Career orders failed.");
                var prefab = SkirmishOpponent.FindBuildingPrefab(em, "mw.laboratory");
                if (!SkirmishOpponent.TryBuildPosition(em, prefab, home, out var point)) throw new InvalidOperationException("No lab position.");
                CommandDataHelper.AddPlanBuildToQueue(em, 1, new[] { builder }, prefab, point);
                Advance("paid career orders and laboratory construction issued; no resources or progress injected.");
            }
            if (!gatherIssued && FogOrderRules.IsVisible(em, 1, mine))
            { foreach (var person in miners) CommandDataHelper.AddCommandToQueue(em, 1, person, CommandType.TargetTo, targetEntity: mine); gatherIssued = true; }
            if (phase == 1)
            {
                lab = Find(em, Structure.Laboratory); if (lab == Entity.Null || em.GetComponentData<Person>(researcher).Profession != Profession.Research) return;
                if (em.GetComponentData<Person>(researcher).Assignment != Assignment.Working && !Staffing.Assign(em, 1, researcher, lab, false)) return;
                if (!Staffing.StartResearch(em, 1, Technology.BasicMechanization)) return;
                Advance("laboratory completed, actual trained researcher assigned, basic mechanization paid.");
            }
            else if (phase == 2)
            {
                PlayerContextHelper.GetPlayerContextEntity(em, 1, out var player, out _);
                if (!em.GetComponentData<ResearchProgress>(player).Basic) return;
                PlayerContextHelper.GetPlayerResourceByType(em, 1, ResourceType.Gold, out float balance); if (balance < 300) return;
                var prefab = SkirmishOpponent.FindBuildingPrefab(em, "mw.workshop");
                if (!SkirmishOpponent.TryBuildPosition(em, prefab, home, out var point)) return;
                CommandDataHelper.AddPlanBuildToQueue(em, 1, new[] { builder }, prefab, point); Advance("staffed research completed and unlocked paid workshop construction.");
            }
            else if (phase == 3)
            {
                workshop = Find(em, Structure.Workshop); if (workshop == Entity.Null) return;
                if (em.GetComponentData<Person>(maker).Assignment != Assignment.Working && !Staffing.Assign(em, 1, maker, workshop, false)) return;
                if (!Vehicles.Queue(em, 1, workshop, VehicleKind.Light)) return;
                Advance("workshop completed, maker assigned and light vehicle paid.");
            }
            else if (phase == 4)
            {
                using var q = em.CreateEntityQuery(typeof(Vehicle), typeof(EntityOwner)); using var all = q.ToEntityArray(Allocator.Temp);
                vehicle = all.FirstOrDefault(e => em.GetComponentData<EntityOwner>(e).PlayerID == 1); if (vehicle == Entity.Null) return;
                if (Vehicles.Occupants(em, vehicle, false) != 0 || em.IsComponentEnabled<ShootAttack>(vehicle)) throw new InvalidOperationException("New vehicle must be empty and unable to fire.");
                if (!Vehicles.Board(em, 1, driver, vehicle)) return;
                Advance("staffed manufacture produced an empty vehicle; separate crew reservation issued.");
            }
            else if (phase == 5)
            {
                if (em.GetComponentData<Person>(driver).Assignment != Assignment.InsideVehicle) return;
                if (ModernRules.ReservedPopulation(em, 1) != 12 || em.GetComponentData<Person>(maker).Facility != workshop) throw new InvalidOperationException("Crew must not clone people or take the maker.");
                if (Vehicles.Exit(em, 1, vehicle) != 1) return;
                Advance("driver physically arrived and boarded; maker stayed at workshop and population remained 12; safe exit began.");
            }
            else if (phase == 6)
            {
                if (em.GetComponentData<Person>(driver).Assignment != Assignment.Idle) return;
                if (!Vehicles.Board(em, 1, driver, vehicle)) return; Advance("same original driver exited safely and reserved a seat again.");
            }
            else if (phase == 7)
            {
                if (em.GetComponentData<Person>(driver).Assignment != Assignment.InsideVehicle) return;
                moveStart = em.GetComponentData<LocalTransform>(vehicle).Position;
                var order = em.CreateEntity(); em.AddComponentData(order, new AttackMoveOrder { Player = 1, Person = vehicle, Goal = em.GetComponentData<LocalTransform>(home).Position + new float3(12, 0, 12) });
                Advance("same driver completed a second physical boarding; attack-move order issued for crewed vehicle.");
            }
            else if (phase == 8 && math.distance(moveStart, em.GetComponentData<LocalTransform>(vehicle).Position) >= 3)
            {
                if (ModernRules.ReservedPopulation(em, 1) != 12) throw new InvalidOperationException("Board/exit changed population.");
                Advance("crewed vehicle moved at least 3 metres; population stayed 12 through manufacture/boarding/exit/reboarding.");
                SessionState.SetBool(Key, false); Time.timeScale = 1; Save(errors.Count == 0 ? "PASS - paid work and vehicle loop completed" : "FAIL - runtime errors");
                if (Application.isBatchMode) EditorApplication.Exit(errors.Count == 0 ? 0 : 1);
            }
        }
        catch (Exception e) { errors.Add(e.ToString()); SessionState.SetBool(Key, false); Time.timeScale = 1; Save("FAIL"); Debug.LogException(e); if (Application.isBatchMode) EditorApplication.Exit(1); }
    }
}
