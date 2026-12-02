using System;
using System.IO;
using ModernWarfare;
using Unity.Entities;
using Unity.Transforms;

public static class ModernMaintenanceChecks
{
    static int checks;
    static void Check(bool pass, string text) { checks++; if (!pass) throw new InvalidOperationException(text); }
    public static void Run()
    {
        checks = 0;
        using var world = new World("Modern repair and capture", WorldFlags.Game); var em = world.EntityManager;
        em.CreateSingleton(new Rules { RepairHPPerSecond = 20, CrystalPerRepairHP = .1f, DamageDelay = 3, CaptureSeconds = 5, BoardSeconds = 2 });
        var player = em.CreateSingleton(new PlayerContext(1, 0, Age.Industrial, "mw.expeditionary")); em.AddBuffer<ResourcePair>(player).Add(new ResourcePair(ResourceType.Gold, 10));
        var target = em.CreateEntity(typeof(EntityOwner), typeof(EntityHealth), typeof(RecentDamage));
        em.SetComponentData(target, new EntityOwner { PlayerID = 1 }); em.SetComponentData(target, new EntityHealth { CurrentHP = 50, MaxHP = 100 });
        em.SetComponentData(target, new RecentDamage { LastHit = 9 }); world.SetTime(new Unity.Core.TimeData(10, 1));
        Check(!Maintenance.Repair(em, 1, target, 1), "Recent damage blocks repair.");
        world.SetTime(new Unity.Core.TimeData(12, 1)); Check(Maintenance.Repair(em, 1, target, 1), "Repair resumes after three seconds.");
        PlayerContextHelper.GetPlayerResourceByType(em, 1, ResourceType.Gold, out float balance);
        Check(em.GetComponentData<EntityHealth>(target).CurrentHP == 70 && balance == 8, "Repair restores 20 HP/sec for 1 crystal per 10 HP.");
        Check(!Maintenance.Repair(em, 2, target, 1), "Only the current owner may repair.");
        var resources = em.GetBuffer<ResourcePair>(player); resources[0] = new ResourcePair(ResourceType.Gold, .5f);
        Check(Maintenance.Repair(em, 1, target, 1) && em.GetComponentData<EntityHealth>(target).CurrentHP == 75, "Partial funds repair only the affordable HP.");
        Check(!Maintenance.Repair(em, 1, target, 1), "Zero balance pauses repair.");
        var vehicle = em.CreateEntity(typeof(Vehicle), typeof(EntityOwner), typeof(EntityHealth), typeof(LocalTransform));
        em.SetComponentData(vehicle, new Vehicle { Kind = VehicleKind.Tank, Recovery = true }); em.SetComponentData(vehicle, new EntityOwner { PlayerID = 2 });
        em.SetComponentData(vehicle, new EntityHealth { CurrentHP = 500, MaxHP = 800 }); em.SetComponentData(vehicle, LocalTransform.Identity);
        Entity Person()
        {
            var e = em.CreateEntity(typeof(Person), typeof(EntityOwner), typeof(EntityHealth), typeof(LocalTransform), typeof(RecentDamage));
            em.SetComponentData(e, new Person { Profession = Profession.Combat }); em.SetComponentData(e, new EntityOwner { PlayerID = 1 });
            em.SetComponentData(e, new EntityHealth { CurrentHP = 100, MaxHP = 100 }); em.SetComponentData(e, LocalTransform.Identity); return e;
        }
        var a = Person(); var b = Person();
        Check(Maintenance.BeginCapture(em, 1, a, vehicle), "Combat person can approach a discovered empty enemy vehicle without its production technology.");
        var system = world.GetOrCreateSystem<ModernMaintenanceSystem>(); system.Update(world.Unmanaged);
        Check(em.GetComponentData<EntityOwner>(vehicle).PlayerID == 2, "One person cannot capture a two-seat tank.");
        Check(Maintenance.BeginCapture(em, 1, b, vehicle), "Second person joins the actual capture group.");
        world.SetTime(new Unity.Core.TimeData(13, 1)); system.Update(world.Unmanaged);
        em.SetComponentData(a, new RecentDamage { LastHit = 14 }); world.SetTime(new Unity.Core.TimeData(14, 1)); system.Update(world.Unmanaged);
        Check(em.GetComponentData<Vehicle>(vehicle).CaptureProgress == 0, "Damage interrupts capture progress.");
        for (int second = 15; second <= 19; second++) { world.SetTime(new Unity.Core.TimeData(second, 1)); system.Update(world.Unmanaged); }
        Check(em.GetComponentData<EntityOwner>(vehicle).PlayerID == 1, "Five uninterrupted seconds transfer ownership.");
        Check(!em.GetComponentData<Vehicle>(vehicle).Recovery, "Capture clears the former faction's recovery mode.");
        Check(em.GetComponentData<Person>(a).Assignment == Assignment.Boarding && em.GetComponentData<Person>(b).Assignment == Assignment.Boarding, "Original capturers become boarding crew, with no clones.");
        using var people = Vehicles.People(em); Check(people.CalculateEntityCount() == 2, "Ownership transfer preserves the original person count.");
        Check(!Maintenance.Repair(em, 2, vehicle, 1), "Previous owner loses repair authority immediately.");
        File.WriteAllText(ModernWarfareTools.Folder + "/maintenance-checks.txt", $"PASS {checks} repair/capture assertions (isolated ECS).");
    }
}
