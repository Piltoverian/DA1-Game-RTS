using System;
using System.IO;
using ModernWarfare;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEditor;
using UnityEngine;

public static class ModernWarfareChecks
{
    static int checks;
    static void Check(bool pass, string message) { checks++; if (!pass) throw new InvalidOperationException(message); }
    static Entity PersonEntity(EntityManager em, int owner = 1)
    {
        var e = em.CreateEntity(typeof(Person), typeof(UnitComponent), typeof(EntityOwner), typeof(EntityHealth), typeof(LocalTransform));
        em.SetComponentData(e, new EntityOwner { PlayerID = owner });
        em.SetComponentData(e, new UnitComponent { DefinitionID = "mw.person", PopulationCost = 1 });
        em.SetComponentData(e, new EntityHealth { MaxHP = 100, CurrentHP = 100 });
        em.SetComponentData(e, LocalTransform.Identity); return e;
    }
    static Entity HQ(EntityManager em, int owner, bool completed = true)
    {
        var e = em.CreateEntity(typeof(MainBaseTag), typeof(EntityOwner), typeof(EntityHealth), typeof(BuildingConstruction));
        em.SetComponentData(e, new EntityOwner { PlayerID = owner });
        em.SetComponentData(e, new EntityHealth { CurrentHP = 100, MaxHP = 100 });
        em.SetComponentData(e, new BuildingConstruction { Phase = completed ? ConstructionPhase.Completed : ConstructionPhase.UnderConstruction }); return e;
    }
    [MenuItem("Tools/Modern Warfare/2. Check rules")]
    public static void Run()
    {
        checks = 0; Population(); Mines(); Careers(); Bases();
        ModernApproachChecks.Run();
        ModernStaffingChecks.Run();
        ModernVehicleChecks.Run();
        ModernFactionChecks.Run();
        ModernMaintenanceChecks.Run();
        Directory.CreateDirectory(ModernWarfareTools.Folder);
        File.WriteAllText(ModernWarfareTools.Folder + "/checks.txt", $"PASS {checks} assertions; isolated ECS rule checks (not full Play Mode/PvP).");
        Debug.Log($"Modern Warfare checks PASS: {checks} assertions.");
    }
    static void Population()
    {
        using var world = new World("Modern population checks", WorldFlags.Game); var em = world.EntityManager;
        em.CreateSingleton(new Rules { PopulationLimit = 50 });
        for (int i = 0; i < 49; i++) PersonEntity(em);
        var producer = em.CreateEntity(typeof(ModernStructure));
        var prefab = PersonEntity(em); em.AddComponent<Prefab>(prefab);
        em.AddBuffer<ProductionElement>(producer).Add(new ProductionElement { JobID = "mw.recruit", UnitPrefab = prefab, Kind = ProductionKind.Train });
        em.AddBuffer<ProductionQueueElement>(producer).Add(new ProductionQueueElement { JobID = "mw.recruit", PlayerID = 1, Kind = ProductionKind.Train });
        Check(ModernRules.ReservedPopulation(em, 1) == 50, "Queued recruits reserve a place and prefabs do not.");
        Check(!ModernRules.CanRecruit(em, producer, 1), "The 51st person must be rejected before payment.");
        em.GetBuffer<ProductionQueueElement>(producer).Clear();
        Check(ModernRules.CanRecruit(em, producer, 1), "Cancelling recruitment must release its place.");
        PersonEntity(em, 2); Check(ModernRules.ReservedPopulation(em, 1) == 49, "Other owners must not consume population.");
    }
    static void Mines()
    {
        using var world = new World("Modern mine checks", WorldFlags.Game); var em = world.EntityManager;
        em.CreateSingleton(new Rules { MineSlots = 6 }); var node = em.CreateEntity();
        var miners = new Entity[7];
        for (int i = 0; i < 7; i++)
        {
            miners[i] = PersonEntity(em);
            em.AddComponentData(miners[i], new WorkerGatherData { TargetNode = node, State = i < 6 ? WorkerGatherState.Gathering : WorkerGatherState.GoingToNode });
        }
        Check(!ModernRules.MineSlotAvailable(em, miners[6], node), "Seventh miner must wait.");
        em.SetComponentData(miners[0], new EntityHealth { CurrentHP = 0, MaxHP = 100 });
        Check(ModernRules.MineSlotAvailable(em, miners[6], node), "Death immediately releases the mining position.");
        em.SetComponentEnabled<WorkerGatherData>(miners[1], false);
        Check(ModernRules.MineSlotAvailable(em, miners[6], node), "Changing jobs releases mining position.");
    }
    static void Careers()
    {
        using var world = new World("Modern career checks", WorldFlags.Game); var em = world.EntityManager;
        em.CreateSingleton(new Rules { CareerCost = 25, LearnSeconds = 10, ChangeSeconds = 15, RevertSeconds = 5 });
        var context = em.CreateSingleton(new PlayerContext(1, 0, Age.Industrial));
        em.AddBuffer<ResourcePair>(context).Add(new ResourcePair(ResourceType.Gold, 24));
        var person = PersonEntity(em);
        var facility = HQ(em, 1); em.AddComponentData(facility, new ModernStructure { Kind = Structure.Barracks });
        Check(!ModernRules.Train(em, 1, person, facility, Profession.Combat), "Insufficient funds reject training.");
        var balances = em.GetBuffer<ResourcePair>(context); balances[0] = new ResourcePair(ResourceType.Gold, 50);
        Check(ModernRules.Train(em, 1, person, facility, Profession.Combat), "Recruit may train at owned completed barracks.");
        var p = em.GetComponentData<Person>(person);
        Check(p.Profession == Profession.Recruit && p.Remaining == 10 && !p.Arrived, "Profession stays unchanged until arrival and completion.");
        Check(!ModernRules.Train(em, 1, person, facility, Profession.Medic), "A training person cannot reserve another simultaneous task.");
        Check(em.GetBuffer<ResourcePair>(context)[0].Amount == 25, "Repeated training requests cannot charge twice.");
        using var people = em.CreateEntityQuery(typeof(Person)); Check(people.CalculateEntityCount() == 1, "Training never clones people.");
        em.SetComponentData(person, new Person { Profession = Profession.Combat });
        Check(!ModernRules.AllowCommand(em, new CommandQueueElement { sourceEntity = person, Type = CommandType.Build, PlayerId = 1 }), "Combat profession cannot build.");
        Check(ModernRules.AllowCommand(em, new CommandQueueElement { sourceEntity = person, Type = CommandType.Move, PlayerId = 1 }), "Direct movement remains available.");
        Check(em.GetComponentData<Person>(person).DirectOrder, "Direct orders protect against automatic assignment.");
        em.AddComponentData(facility, LocalTransform.Identity); em.AddComponent<BlockageData>(facility);
        em.AddComponent<MoveOverride>(person); em.SetComponentEnabled<MoveOverride>(person, false);
        em.AddComponentData(person, new MovementSteeringComponent { stoppingDistance = .1f });
        em.SetComponentData(person, new Person { Profession = Profession.Recruit, TrainingFor = Profession.Combat,
            Assignment = Assignment.Training, DirectOrder = true, Facility = facility, Remaining = 2, ApproachStoppingDistance = .6f });
        world.SetTime(new Unity.Core.TimeData(1, 1));
        var careerSystem = world.GetOrCreateSystem<ModernPersonSystem>(); careerSystem.Update(world.Unmanaged);
        Check(em.GetComponentData<Person>(person).DirectOrder && !ModernApproach.CanYield(em, person, 1), "An unfinished career order stays protected.");
        careerSystem.Update(world.Unmanaged);
        Check(em.GetComponentData<Person>(person).Profession == Profession.Combat && ModernApproach.CanYield(em, person, 1), "A completed career releases protection so an idle graduate can yield or take a new job.");
        Check(em.GetComponentData<MovementSteeringComponent>(person).stoppingDistance == .6f, "Completing a career restores the person's normal stopping distance.");
    }
    static void Bases()
    {
        using var world = new World("Modern victory checks", WorldFlags.Game); var em = world.EntityManager;
        em.CreateSingleton(new Rules()); em.CreateSingleton(new MatchResult { Winner = -1 });
        em.CreateSingleton(new PlayerBootstrapState { Phase = PlayerBootstrapPhase.Ready });
        var firstPlayer = em.CreateEntity(); em.AddComponentData(firstPlayer, new PlayerContext(1, 0, Age.Industrial));
        var secondPlayer = em.CreateEntity(); em.AddComponentData(secondPlayer, new PlayerContext(2, 0, Age.Industrial));
        var initial = HQ(em, 1); var expansion = HQ(em, 1); var enemy = HQ(em, 2);
        var system = world.GetOrCreateSystem<ModernMatchSystem>();
        em.SetComponentData(initial, new EntityHealth()); system.Update(world.Unmanaged);
        using var resultQ = em.CreateEntityQuery(typeof(MatchResult));
        Check(!resultQ.GetSingleton<MatchResult>().Finished, "Losing the starting HQ while an expansion survives must not end the match.");
        HQ(em, 1, false); em.SetComponentData(expansion, new EntityHealth()); system.Update(world.Unmanaged);
        Check(resultQ.GetSingleton<MatchResult>().Finished && resultQ.GetSingleton<MatchResult>().Winner == 2, "Unfinished HQ does not prevent defeat.");
        em.SetComponentData(resultQ.GetSingletonEntity(), new MatchResult { Winner = -1 });
        em.SetComponentData(enemy, new EntityHealth()); system.Update(world.Unmanaged);
        Check(resultQ.GetSingleton<MatchResult>().Finished && resultQ.GetSingleton<MatchResult>().Winner == -1, "Simultaneous last-HQ loss is a draw.");
    }
}
