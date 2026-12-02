using System;
using System.IO;
using ModernWarfare;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

public static class ModernVehicleChecks
{
    static int checks;
    static void Check(bool pass, string message) { checks++; if (!pass) throw new InvalidOperationException(message); }
    static Entity PersonEntity(EntityManager em)
    {
        var e = em.CreateEntity(typeof(Person), typeof(UnitComponent), typeof(EntityOwner), typeof(EntityHealth), typeof(LocalTransform));
        em.SetComponentData(e, new Person { Profession = Profession.Combat }); em.SetComponentData(e, new UnitComponent { PopulationCost = 1 });
        em.SetComponentData(e, new EntityOwner { PlayerID = 1 }); em.SetComponentData(e, new EntityHealth { CurrentHP = 100, MaxHP = 100 });
        em.SetComponentData(e, LocalTransform.FromPosition(4, 0, 4)); return e;
    }
    static Entity VehicleEntity(EntityManager em, VehicleKind kind)
    {
        var e = em.CreateEntity(typeof(Vehicle), typeof(UnitComponent), typeof(EntityOwner), typeof(EntityHealth), typeof(LocalTransform),
            typeof(MovementAgentComponent), typeof(MoveOverride), typeof(ShootAttack), typeof(FindTarget), typeof(Target));
        em.SetComponentData(e, new Vehicle { Kind = kind, BaseSpeed = 4 }); em.SetComponentData(e, new UnitComponent { PopulationCost = 0 });
        em.SetComponentData(e, new EntityOwner { PlayerID = 1 }); em.SetComponentData(e, new EntityHealth { CurrentHP = 800, MaxHP = 800 });
        em.SetComponentData(e, LocalTransform.FromPosition(4, 0, 4)); em.SetComponentEnabled<MoveOverride>(e, false); return e;
    }
    public static void Run()
    {
        checks = 0;
        using var world = new World("Modern vehicle seats and recovery", WorldFlags.Game); var em = world.EntityManager;
        world.SetTime(new Unity.Core.TimeData(10, 1));
        em.CreateSingleton(new Rules { PopulationLimit = 50, BoardSeconds = 2, FastBoardSeconds = 1, WorkshopRadius = 8, RecoverySpeed = .8f, ModeSwitchSeconds = 3, RifleToTankMultiplier = .25f, AntiTankToPersonMultiplier = .3f });
        var context = em.CreateSingleton(new PlayerContext(1, 0, Age.Industrial, "mw.mechanized")); em.AddComponentData(context, new ResearchProgress { Basic = true, Heavy = true, Recovery = true });
        var grid = em.CreateSingleton(new GridComponent { width = 16, height = 16, cellsize = 1, initialized = true });
        var costs = em.AddBuffer<GridNodeCost>(grid); for (int i = 0; i < 256; i++) costs.Add(new GridNodeCost { cost = 1 });
        var system = world.GetOrCreateSystem<ModernVehicleSystem>();
        var light = VehicleEntity(em, VehicleKind.Light); var person = PersonEntity(em); var other = PersonEntity(em);
        system.Update(world.Unmanaged);
        Check(em.GetComponentData<MovementAgentComponent>(light).speed == 0 && !em.IsComponentEnabled<ShootAttack>(light), "Empty vehicle cannot move or shoot.");
        Check(Vehicles.Board(em, 1, person, light), "Combat person reserves a seat.");
        Check(!Vehicles.Board(em, 1, other, light) && !Vehicles.Board(em, 1, person, light), "Repeated orders cannot reserve a seat twice.");
        system.Update(world.Unmanaged); Check(em.IsEnabled(person), "Person is still exposed during boarding.");
        system.Update(world.Unmanaged);
        Check(!em.IsEnabled(person) && Vehicles.Occupants(em, light, false) == 1 && em.IsComponentEnabled<ShootAttack>(light), "Same person enters; full light crew enables fire.");
        Check(ModernRules.ReservedPopulation(em, 1) == 2, "Inside people count toward population, equipment does not.");
        Check(Vehicles.Exit(em, 1, light) == 1, "Exit finds an unblocked place."); system.Update(world.Unmanaged); system.Update(world.Unmanaged);
        Check(em.IsEnabled(person) && em.GetComponentData<Person>(person).Facility == Entity.Null && Vehicles.Occupants(em, light, true) == 0, "Exit releases the seat and restores the original person.");
        em.SetComponentData(person, LocalTransform.FromPosition(4, 0, 4)); // Simulated arrival in this isolated seat test.
        Check(Vehicles.Board(em, 1, person, light), "Person can board again after exit."); system.Update(world.Unmanaged); system.Update(world.Unmanaged);
        Check(Vehicles.Occupants(em, light, false) == 1, "Repeated boarding finishes on the same person.");
        var hp = em.GetComponentData<EntityHealth>(light); hp.CurrentHP = 0; em.SetComponentData(light, hp);
        world.GetOrCreateSystem<ModernVehicleDeathSystem>().Update(world.Unmanaged);
        Check(em.IsEnabled(person) && em.GetComponentData<EntityHealth>(person).CurrentHP == 0, "Destroying a light vehicle kills its operator and releases the hidden root.");
        var tank = VehicleEntity(em, VehicleKind.Tank); Check(Vehicles.Board(em, 1, other, tank), "Tank accepts its first crew member."); system.Update(world.Unmanaged); system.Update(world.Unmanaged);
        Check(ModernRules.DamageMultiplier(em, other, tank) == .25f, "Rifle deals 25 percent against a tank.");
        var anti = em.GetComponentData<Person>(other); anti.AntiTank = true; em.SetComponentData(other, anti);
        Check(ModernRules.DamageMultiplier(em, other, person) == .3f && ModernRules.DamageMultiplier(em, other, tank) == 1, "Anti-tank weapon deals 30 percent to people, full damage to tanks.");
        Check(em.GetComponentData<MovementAgentComponent>(tank).speed == 2 && !em.IsComponentEnabled<ShootAttack>(tank), "One-person tank moves at 50 percent and cannot fire.");
        Check(Vehicles.ToggleRecovery(em, 1, tank), "Faction A with completed recovery can switch mode.");
        Check(!Vehicles.ToggleRecovery(em, 1, tank), "Mode transition prevents repeated toggle abuse.");
        system.Update(world.Unmanaged); system.Update(world.Unmanaged); system.Update(world.Unmanaged);
        Check(math.abs(em.GetComponentData<MovementAgentComponent>(tank).speed - 3.2f) < .001f && !em.IsComponentEnabled<ShootAttack>(tank), "Recovery allows 80 percent retreat with one person and no fire.");
        var second = PersonEntity(em); Check(Vehicles.Board(em, 1, second, tank), "Second crew seat is separate."); system.Update(world.Unmanaged); system.Update(world.Unmanaged);
        hp = em.GetComponentData<EntityHealth>(tank); hp.CurrentHP = 0; em.SetComponentData(tank, hp);
        world.GetOrCreateSystem<ModernVehicleDeathSystem>().Update(world.Unmanaged);
        int survivors = (em.GetComponentData<EntityHealth>(other).CurrentHP == 25 ? 1 : 0) + (em.GetComponentData<EntityHealth>(second).CurrentHP == 25 ? 1 : 0);
        Check(survivors == 1 && em.IsEnabled(other) && em.IsEnabled(second), "Tank destruction releases both original people with exactly one survivor at 25 percent HP.");
        File.WriteAllText(ModernWarfareTools.Folder + "/vehicle-checks.txt", $"PASS {checks} vehicle/crew/recovery assertions (isolated ECS).");
    }
}
