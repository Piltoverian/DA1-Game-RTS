using System;
using System.IO;
using ModernWarfare;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

public static class ModernStaffingChecks
{
    static int checks;
    static void Check(bool pass, string message) { checks++; if (!pass) throw new InvalidOperationException(message); }
    static Entity PersonEntity(EntityManager em, Profession role, float hp = 100, float x = 0)
    {
        var e = em.CreateEntity(typeof(Person), typeof(EntityOwner), typeof(EntityHealth), typeof(LocalTransform));
        em.SetComponentData(e, new Person { Profession = role }); em.SetComponentData(e, new EntityOwner { PlayerID = 1 });
        em.SetComponentData(e, new EntityHealth { CurrentHP = hp, MaxHP = 100 }); em.SetComponentData(e, LocalTransform.FromPosition(x, 0, 0)); return e;
    }
    static Entity Facility(EntityManager em, Structure type)
    {
        var e = em.CreateEntity(typeof(ModernStructure), typeof(EntityOwner), typeof(EntityHealth), typeof(LocalTransform), typeof(BuildingConstruction), typeof(BlockageData));
        em.SetComponentData(e, new ModernStructure { Kind = type }); em.SetComponentData(e, new EntityOwner { PlayerID = 1 });
        em.SetComponentData(e, new EntityHealth { CurrentHP = 100, MaxHP = 100 }); em.SetComponentData(e, LocalTransform.Identity);
        em.SetComponentData(e, new BuildingConstruction { Phase = ConstructionPhase.Completed });
        em.SetComponentData(e, new BlockageData { LocalRect = new StartEndRect { MinPoint = new float2(-1), MaxPoint = new float2(1) } }); return e;
    }
    public static void Run()
    {
        checks = 0; Research(); Healing();
        File.WriteAllText(ModernWarfareTools.Folder + "/staffing-checks.txt", $"PASS {checks} staffing/research/medic assertions (isolated ECS).");
    }
    static void Research()
    {
        using var world = new World("Modern staffed research", WorldFlags.Game); var em = world.EntityManager;
        world.SetTime(new Unity.Core.TimeData(10, 1));
        em.CreateSingleton(new Rules { BasicCost = 150, BasicSeconds = 90, HeavyCost = 350, HeavySeconds = 180, TwoStaffRate = 1.75f, ThreeStaffRate = 2.25f });
        var player = em.CreateSingleton(new PlayerContext(1, 0, Age.Industrial));
        em.AddBuffer<ResourcePair>(player).Add(new ResourcePair(ResourceType.Gold, 1000));
        var a = Facility(em, Structure.Laboratory); var b = Facility(em, Structure.Laboratory); var workshop = Facility(em, Structure.Workshop);
        var system = world.GetOrCreateSystem<ModernStaffingSystem>(); system.Update(world.Unmanaged);
        Check(!Staffing.CanPlace(em, 1, workshop), "Workshop requires basic mechanization.");
        var people = new Entity[4]; for (int i = 0; i < people.Length; i++) people[i] = PersonEntity(em, Profession.Research);
        Check(Staffing.Assign(em, 1, people[0], a, true), "First researcher reserves a real job.");
        Check(Staffing.Assign(em, 1, people[1], b, true) && Staffing.Assign(em, 1, people[2], b, true), "Three researchers may be distributed over labs.");
        Check(!Staffing.Assign(em, 1, people[3], a, true), "Second lab cannot bypass the global three-person reservation cap.");
        Check(Staffing.StartResearch(em, 1, Technology.BasicMechanization), "Research pays and starts once.");
        Check(!Staffing.StartResearch(em, 1, Technology.HeavyMechanization), "Only one shared technology may run.");
        system.Update(world.Unmanaged);
        var progress = em.GetComponentData<ResearchProgress>(player);
        Check(progress.Staff == 3 && math.abs(progress.Remaining - 87.75f) < .001f, "Three actual staff produce 225 percent, not three independent queues.");
        for (int i = 0; i < 3; i++) em.SetComponentData(people[i], new EntityHealth { CurrentHP = 0, MaxHP = 100 });
        world.SetTime(new Unity.Core.TimeData(11, 1)); system.Update(world.Unmanaged);
        Check(em.GetComponentData<ResearchProgress>(player).Remaining == progress.Remaining, "Research pauses without living staff.");
        em.SetComponentData(a, new EntityHealth()); system.Update(world.Unmanaged);
        Check(em.GetComponentData<ResearchProgress>(player).Remaining == progress.Remaining, "Destroying a lab retains global progress.");
        Staffing.CancelResearch(em, 1); PlayerContextHelper.GetPlayerResourceByType(em, 1, ResourceType.Gold, out float balance);
        Check(balance == 925 && em.GetComponentData<ResearchProgress>(player).Active == Technology.None, "Cancel refunds 50 percent and clears progress.");
        Staffing.CancelResearch(em, 1); PlayerContextHelper.GetPlayerResourceByType(em, 1, ResourceType.Gold, out float twice);
        Check(twice == balance, "Duplicate cancel cannot refund twice.");
        var protectedPerson = em.GetComponentData<Person>(people[3]); protectedPerson.DirectOrder = true; em.SetComponentData(people[3], protectedPerson);
        Check(!Staffing.Available(em, people[3]) && !Staffing.AllocateOne(em, 1, b), "Allocation cannot steal a person with a direct order.");
        Check(Staffing.Assign(em, 1, people[3], b, false), "An explicit order may use a newly released seat.");
        Staffing.Release(em, people[3]);
        Check(Staffing.Count(em, b, false) == 0, "Death and leaving work release all occupied references.");
        progress = em.GetComponentData<ResearchProgress>(player); progress.Basic = true; em.SetComponentData(player, progress);
        Check(Staffing.CanPlace(em, 1, workshop), "Completed technology unlocks the workshop.");
    }
    static void Healing()
    {
        using var world = new World("Modern medic timing", WorldFlags.Game); var em = world.EntityManager;
        em.CreateSingleton(new Rules { MedicHeal = 8, MedicRange = 3, DamageDelay = 3 });
        var medic = PersonEntity(em, Profession.Medic, 40);
        var a = PersonEntity(em, Profession.Combat, 50, 1); var b = PersonEntity(em, Profession.Recruit, 80, 2);
        var system = world.GetOrCreateSystem<ModernStaffingSystem>();
        world.SetTime(new Unity.Core.TimeData(10, 1)); system.Update(world.Unmanaged);
        Check(em.GetComponentData<EntityHealth>(a).CurrentHP == 58 && em.GetComponentData<EntityHealth>(b).CurrentHP == 80, "Medic heals the lowest HP ratio patient at 8 HP/sec.");
        Check(em.GetComponentData<EntityHealth>(medic).CurrentHP == 40, "Medics cannot heal themselves.");
        em.SetComponentData(a, new EntityHealth { CurrentHP = 40, MaxHP = 100 });
        world.SetTime(new Unity.Core.TimeData(11, 1)); system.Update(world.Unmanaged);
        Check(em.GetComponentData<EntityHealth>(a).CurrentHP == 40, "Damage blocks healing for three seconds.");
        world.SetTime(new Unity.Core.TimeData(14, 1)); system.Update(world.Unmanaged);
        Check(em.GetComponentData<EntityHealth>(a).CurrentHP == 48 && em.GetComponentData<Person>(medic).HealingTarget == a, "Healing resumes at the damage-delay boundary.");
        em.SetComponentData(a, new EntityHealth { CurrentHP = 99, MaxHP = 100 }); em.SetComponentData(b, new EntityHealth { CurrentHP = 100, MaxHP = 100 });
        world.SetTime(new Unity.Core.TimeData(15, 1)); system.Update(world.Unmanaged);
        Check(em.GetComponentData<EntityHealth>(a).CurrentHP == 100, "Healing clamps to MaxHP.");
    }
}
