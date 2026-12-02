using System;
using System.IO;
using ModernWarfare;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

public static class ModernFactionChecks
{
    static int checks;
    static void Check(bool pass, string text) { checks++; if (!pass) throw new InvalidOperationException(text); }
    static Entity Building(EntityManager em, Structure type)
    {
        var e = em.CreateEntity(typeof(ModernStructure), typeof(EntityOwner), typeof(EntityHealth), typeof(BuildingConstruction), typeof(LocalTransform), typeof(BlockageData));
        em.SetComponentData(e, new ModernStructure { Kind = type }); em.SetComponentData(e, new EntityOwner { PlayerID = 1 });
        em.SetComponentData(e, new EntityHealth { CurrentHP = 100, MaxHP = 100 }); em.SetComponentData(e, new BuildingConstruction { Phase = ConstructionPhase.Completed });
        em.SetComponentData(e, LocalTransform.Identity); em.SetComponentData(e, new BlockageData { LocalRect = new StartEndRect { MinPoint = new float2(-1), MaxPoint = new float2(1) } }); return e;
    }
    public static void Run()
    {
        checks = 0;
        using var world = new World("Expeditionary staffed tent rules", WorldFlags.Game); var em = world.EntityManager;
        world.SetTime(new Unity.Core.TimeData(10, 1));
        em.CreateSingleton(new Rules { TentLimit = 2, CareerCost = 25, LearnSeconds = 10, ChangeSeconds = 15, RevertSeconds = 5, TentTrainingMultiplier = 1.5f });
        var player = em.CreateSingleton(new PlayerContext(1, 0, Age.Industrial, "mw.mechanized")); em.AddBuffer<ResourcePair>(player).Add(new ResourcePair(ResourceType.Gold, 100));
        var prefab = Building(em, Structure.Tent); em.AddComponent<Prefab>(prefab);
        Building(em, Structure.Laboratory);
        Check(!Staffing.CanPlace(em, 1, prefab), "Faction A cannot place faction B's tent.");
        var context = em.GetComponentData<PlayerContext>(player); context.CivID = "mw.expeditionary"; em.SetComponentData(player, context);
        Check(Staffing.CanPlace(em, 1, prefab), "Faction B with a completed laboratory can place a tent without a technology.");
        var tent = Building(em, Structure.Tent); var second = Building(em, Structure.Tent);
        em.SetComponentData(second, new BuildingConstruction { Phase = ConstructionPhase.Planned });
        Check(!Staffing.CanPlace(em, 1, prefab), "Tent limit includes an unfinished second tent.");
        em.SetComponentData(second, new EntityHealth()); Check(Staffing.CanPlace(em, 1, prefab), "Destroyed tent releases its faction limit.");
        var trainee = em.CreateEntity(typeof(Person), typeof(EntityOwner), typeof(EntityHealth), typeof(LocalTransform));
        em.SetComponentData(trainee, new EntityOwner { PlayerID = 1 }); em.SetComponentData(trainee, new EntityHealth { CurrentHP = 100, MaxHP = 100 }); em.SetComponentData(trainee, LocalTransform.Identity);
        Check(ModernRules.Train(em, 1, trainee, tent, Profession.Medic), "Tent uses the same real-person career payment.");
        Check(em.GetComponentData<Person>(trainee).Remaining == 15, "Tent career takes 50 percent longer.");
        var system = world.GetOrCreateSystem<ModernPersonSystem>(); system.Update(world.Unmanaged);
        Check(em.GetComponentData<Person>(trainee).Remaining == 15, "Tent cannot progress without an operator.");
        var op = em.CreateEntity(typeof(Person), typeof(EntityOwner), typeof(EntityHealth));
        em.SetComponentData(op, new EntityOwner { PlayerID = 1 }); em.SetComponentData(op, new EntityHealth { CurrentHP = 100, MaxHP = 100 });
        em.SetComponentData(op, new Person { Profession = Profession.Combat, Assignment = Assignment.Working, Facility = tent, Arrived = true });
        system.Update(world.Unmanaged); Check(em.GetComponentData<Person>(trainee).Remaining == 14, "Real combat operator enables tent progress.");
        em.SetComponentData(op, new EntityHealth()); system.Update(world.Unmanaged);
        Check(em.GetComponentData<Person>(trainee).Remaining == 14, "Operator death pauses the tent queue.");
        em.SetComponentData(tent, new EntityHealth()); system.Update(world.Unmanaged);
        Check(em.GetComponentData<Person>(trainee).Profession == Profession.Recruit && em.GetComponentData<Person>(trainee).Facility == Entity.Null, "Tent destruction releases trainee with old profession.");
        Check(!em.HasBuffer<ProductionElement>(tent) && !em.HasBuffer<StorageResource>(tent), "Tent has no recruitment/resource deposit capabilities.");
        File.WriteAllText(ModernWarfareTools.Folder + "/faction-checks.txt", $"PASS {checks} faction-B tent assertions (isolated ECS); faction-A recovery is covered by vehicle checks.");
    }
}
