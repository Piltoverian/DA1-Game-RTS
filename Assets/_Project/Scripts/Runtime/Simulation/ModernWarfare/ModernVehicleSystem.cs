using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace ModernWarfare
{
    public static class Vehicles
    {
        public static EntityQuery People(EntityManager em) => em.CreateEntityQuery(new EntityQueryDesc {
            All = new[] { ComponentType.ReadWrite<Person>(), ComponentType.ReadOnly<EntityOwner>(), ComponentType.ReadOnly<EntityHealth>() },
            Options = EntityQueryOptions.IncludeDisabledEntities
        });
        public static bool Mechanized(EntityManager em, int owner) => PlayerContextHelper.GetContextData(em, owner, out var p) == FunctionResult.Success && p.CivID == "mw.mechanized";
        public static int Seats(EntityManager em, Entity vehicle) => em.GetComponentData<Vehicle>(vehicle).Kind == VehicleKind.Tank ? 2 : 1;
        public static int Occupants(EntityManager em, Entity vehicle, bool reservations)
        {
            int count = 0; using var q = People(em); using var people = q.ToEntityArray(Allocator.Temp);
            foreach (var e in people)
            {
                var p = em.GetComponentData<Person>(e);
                if (ModernRules.Alive(em, e) && p.Facility == vehicle && (p.Assignment == Assignment.InsideVehicle
                    || reservations && (p.Assignment == Assignment.Boarding || p.Assignment == Assignment.Exiting))) count++;
            }
            return count;
        }
        public static bool Board(EntityManager em, int owner, Entity person, Entity vehicle)
        {
            if (!CommandAuthority.CanControl(em, owner, person) || !CommandAuthority.CanControl(em, owner, vehicle)
                || !ModernRules.Alive(em, person) || !ModernRules.Alive(em, vehicle) || !em.HasComponent<Person>(person)
                || !em.HasComponent<Vehicle>(vehicle) || ModernRules.Finished(em)) return false;
            var p = em.GetComponentData<Person>(person);
            if (p.Profession != Profession.Combat || p.Assignment == Assignment.InsideVehicle || p.Assignment == Assignment.Boarding
                || Occupants(em, vehicle, true) >= Seats(em, vehicle)) return false;
            CommandQueue.DeactiveAllAbility(em, person); KnownTargetOrders.StopMove(em, person);
            p.Assignment = Assignment.Boarding; p.Facility = vehicle; p.Remaining = -1; p.DirectOrder = true; p.AttackMove = false;
            p.Arrived = false; p.Status = "Dang den xe / Ghe da giu"; em.SetComponentData(person, p); return true;
        }
        public static float TransferSeconds(EntityManager em, Entity vehicle, Rules rules)
        {
            int owner = em.GetComponentData<EntityOwner>(vehicle).PlayerID;
            if (Mechanized(em, owner))
            {
                using var q = em.CreateEntityQuery(typeof(ModernStructure), typeof(EntityOwner), typeof(LocalTransform));
                using var all = q.ToEntityArray(Allocator.Temp);
                foreach (var e in all)
                    if (em.GetComponentData<ModernStructure>(e).Kind == Structure.Workshop && ModernRules.Completed(em, e)
                        && em.GetComponentData<EntityOwner>(e).PlayerID == owner
                        && math.distancesq(em.GetComponentData<LocalTransform>(vehicle).Position, em.GetComponentData<LocalTransform>(e).Position) <= rules.WorkshopRadius * rules.WorkshopRadius)
                        return rules.FastBoardSeconds;
            }
            return rules.BoardSeconds;
        }
        public static bool TryExit(EntityManager em, Entity person, Entity vehicle, out float3 exit)
        {
            float3 position = em.GetComponentData<LocalTransform>(vehicle).Position;
            using var reserved = new NativeList<float3>(Allocator.Temp);
            // Increasing rings use the existing collision-aware free-cell exit search.
            for (int radius = 2; radius <= 32; radius += 2)
            for (int direction = 0; direction < 8; direction++)
            {
                float angle = direction * math.PI / 4;
                var preferred = position + new float3(math.cos(angle), 0, math.sin(angle)) * radius;
                if (ProductionExitPlacement.TryFind(em, vehicle, person, preferred, reserved, out exit)) return true;
            }
            exit = position; return false;
        }
        public static int Exit(EntityManager em, int owner, Entity vehicle)
        {
            if (!CommandAuthority.CanControl(em, owner, vehicle) || !ModernRules.TryRules(em, out var rules)) return 0;
            int count = 0; using var q = People(em); using var people = q.ToEntityArray(Allocator.Temp);
            foreach (var e in people)
            {
                var p = em.GetComponentData<Person>(e);
                if (p.Assignment != Assignment.InsideVehicle || p.Facility != vehicle || !TryExit(em, e, vehicle, out var exit)) continue;
                em.SetEnabled(e, true); var t = em.GetComponentData<LocalTransform>(e); t.Position = exit; em.SetComponentData(e, t);
                p.Assignment = Assignment.Exiting; p.Remaining = TransferSeconds(em, vehicle, rules); p.Status = "Dang xuong xe";
                em.SetComponentData(e, p); count++;
            }
            return count;
        }
        public static bool Queue(EntityManager em, int owner, Entity workshop, VehicleKind kind)
        {
            if (!CommandAuthority.CanControl(em, owner, workshop) || !ModernRules.Completed(em, workshop) || !em.HasBuffer<VehicleJob>(workshop)
                || !ModernRules.TryRules(em, out var rules) || ModernRules.Finished(em)
                || PlayerContextHelper.GetPlayerContextEntity(em, owner, out var player, out _) != FunctionResult.Success
                || !em.HasComponent<ResearchProgress>(player)) return false;
            var tech = em.GetComponentData<ResearchProgress>(player);
            if (!tech.Basic || kind == VehicleKind.Tank && !tech.Heavy || kind > VehicleKind.Tank
                || em.GetBuffer<VehicleJob>(workshop).Length >= 5 || !em.Exists(kind == VehicleKind.Light ? rules.LightVehicle : rules.Tank)) return false;
            using var costs = new NativeList<ResourcePair>(Allocator.Temp);
            costs.Add(new ResourcePair(ResourceType.Gold, kind == VehicleKind.Light ? rules.LightCost : rules.TankCost));
            if (!ResourcePayment.TryPay(em, owner, costs, out var paid)) { paid.Dispose(); return false; }
            paid.Dispose(); em.GetBuffer<VehicleJob>(workshop).Add(new VehicleJob { Kind = kind, Remaining = kind == VehicleKind.Light ? rules.LightSeconds : rules.TankSeconds }); return true;
        }
        public static bool ToggleRecovery(EntityManager em, int owner, Entity vehicle)
        {
            if (!CommandAuthority.CanControl(em, owner, vehicle) || !em.HasComponent<Vehicle>(vehicle) || !Mechanized(em, owner)
                || !ModernRules.TryRules(em, out var rules) || PlayerContextHelper.GetPlayerContextEntity(em, owner, out var player, out _) != FunctionResult.Success
                || !em.HasComponent<ResearchProgress>(player) || !em.GetComponentData<ResearchProgress>(player).Recovery) return false;
            var v = em.GetComponentData<Vehicle>(vehicle);
            if (v.Kind != VehicleKind.Tank || v.Switching > 0 || Occupants(em, vehicle, false) == 0) return false;
            v.Recovery = !v.Recovery; v.Switching = rules.ModeSwitchSeconds; em.SetComponentData(vehicle, v); return true;
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(ModernStaffingSystem))]
    [UpdateBefore(typeof(MoveOverrideSystem))]
    [UpdateBefore(typeof(FindTargetSystem))]
    public partial struct ModernVehicleSystem : ISystem
    {
        public void OnCreate(ref SystemState state) { state.RequireForUpdate<Rules>(); }
        public void OnUpdate(ref SystemState state)
        {
            if (!ServerMatch.isGamePlayCanRun(ref state)) return;
            var em = state.EntityManager; var rules = SystemAPI.GetSingleton<Rules>(); float dt = SystemAPI.Time.DeltaTime;
            using (var q = em.CreateEntityQuery(typeof(VehicleJob), typeof(EntityOwner), typeof(LocalTransform)))
            using (var all = q.ToEntityArray(Allocator.Temp))
                foreach (var e in all)
                {
                    if (!ModernRules.Completed(em, e) || em.GetBuffer<VehicleJob>(e).IsEmpty) continue;
                    if (em.HasComponent<WorkshopMode>(e) && em.GetComponentData<WorkshopMode>(e).Repair) continue;
                    int staff = Staffing.Count(em, e); if (staff == 0) continue;
                    var job = em.GetBuffer<VehicleJob>(e)[0]; job.Remaining = math.max(0, job.Remaining - dt * (staff >= 2 ? rules.FactoryTwoRate : 1));
                    var jobs = em.GetBuffer<VehicleJob>(e); jobs[0] = job;
                    if (job.Remaining > 0) continue;
                    Entity prefab = job.Kind == VehicleKind.Light ? rules.LightVehicle : rules.Tank;
                    using var exits = new NativeList<float3>(Allocator.Temp);
                    if (!em.Exists(prefab) || !ProductionExitPlacement.TryFind(em, e, prefab, em.GetComponentData<LocalTransform>(e).Position + new float3(6, 0, 0), exits, out var exit)) continue;
                    int owner = em.GetComponentData<EntityOwner>(e).PlayerID;
                    var unit = em.Instantiate(prefab); em.SetComponentData(unit, new EntityOwner { PlayerID = owner });
                    var t = em.GetComponentData<LocalTransform>(unit); t.Position = exit; em.SetComponentData(unit, t);
                    em.GetBuffer<VehicleJob>(e).RemoveAt(0); // No maker is transferred into the vehicle.
                }
            using (var q = Vehicles.People(em))
            using (var people = q.ToEntityArray(Allocator.Temp))
                foreach (var e in people)
                {
                    var p = em.GetComponentData<Person>(e);
                    if (p.Assignment == Assignment.InsideVehicle && !ModernRules.Alive(em, e))
                    { em.SetEnabled(e, true); Staffing.Release(em, e); continue; }
                    if (p.Assignment != Assignment.Boarding && p.Assignment != Assignment.Exiting) continue;
                    if (!ModernRules.Alive(em, e)) continue;
                    if (p.Assignment == Assignment.Boarding && ModernRules.JobPathFailed(em, e))
                    { Staffing.Release(em, e); ModernRules.Warn(em, e, "Khong co duong den xe / Da tra ghe"); continue; }
                    if (p.Assignment == Assignment.Exiting)
                    {
                        p.Remaining -= dt; em.SetComponentData(e, p); if (p.Remaining <= 0) Staffing.Release(em, e); continue;
                    }
                    if (!ModernRules.Alive(em, p.Facility)) { Staffing.Release(em, e); continue; }
                    var center = em.GetComponentData<LocalTransform>(p.Facility).Position;
                    p.Arrived = ModernApproach.Facility(em, e, em.GetComponentData<LocalTransform>(e).Position, center.xz, center.xz, 2.5f, ref p);
                    if (p.Arrived)
                    {
                        KnownTargetOrders.StopMove(em, e); if (p.Remaining < 0) p.Remaining = Vehicles.TransferSeconds(em, p.Facility, rules);
                        p.Remaining -= dt; p.Status = "Dang len xe";
                        if (p.Remaining <= 0) p.Assignment = Assignment.InsideVehicle;
                    }
                    else p.Remaining = -1; // Boarding must be uninterrupted at the vehicle.
                    if (p.Assignment == Assignment.InsideVehicle) ModernApproach.RestoreStoppingDistance(em, e, ref p);
                    em.SetComponentData(e, p);
                    if (p.Assignment == Assignment.InsideVehicle)
                    {
                        if (em.HasComponent<Selected>(e)) em.SetComponentEnabled<Selected>(e, false);
                        em.SetEnabled(e, false);
                    }
                }
            using var vehicles = em.CreateEntityQuery(typeof(Vehicle), typeof(MovementAgentComponent), typeof(EntityOwner));
            using var allVehicles = vehicles.ToEntityArray(Allocator.Temp);
            foreach (var e in allVehicles)
            {
                var v = em.GetComponentData<Vehicle>(e); v.Crew = Vehicles.Occupants(em, e, false); v.Switching = math.max(0, v.Switching - dt);
                float ratio = v.Crew == 0 || v.Switching > 0 ? 0 : v.Kind == VehicleKind.Tank && v.Crew == 1 ? (v.Recovery ? rules.RecoverySpeed : .5f) : 1;
                var agent = em.GetComponentData<MovementAgentComponent>(e); agent.speed = v.BaseSpeed * ratio; em.SetComponentData(e, agent);
                if (ratio == 0) KnownTargetOrders.StopMove(em, e);
                bool shoots = v.Crew >= Vehicles.Seats(em, e) && !v.Recovery && v.Switching <= 0;
                em.SetComponentEnabled<ShootAttack>(e, shoots);
                var find = em.GetComponentData<FindTarget>(e); find.range = shoots ? v.Kind == VehicleKind.Tank ? 9 : 7 : 0; em.SetComponentData(e, find);
                if (!shoots) em.SetComponentData(e, new Target()); em.SetComponentData(e, v);
            }
            using var turrets = em.CreateEntityQuery(new EntityQueryDesc {
                All = new[] { ComponentType.ReadOnly<ModernStructure>(), ComponentType.ReadWrite<ShootAttack>(), ComponentType.ReadWrite<FindTarget>() },
                Options = EntityQueryOptions.IgnoreComponentEnabledState
            });
            using var allTurrets = turrets.ToEntityArray(Allocator.Temp);
            foreach (var e in allTurrets)
                if (em.GetComponentData<ModernStructure>(e).Kind == Structure.Turret)
                {
                    bool active = ModernRules.Completed(em, e) && Staffing.Count(em, e) > 0;
                    em.SetComponentEnabled<ShootAttack>(e, active); var find = em.GetComponentData<FindTarget>(e);
                    find.range = active ? 7 : 0; em.SetComponentData(e, find); if (!active) em.SetComponentData(e, new Target());
                }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(LateSimulationSystemGroup))]
    [UpdateBefore(typeof(EntityDeathSystem))]
    [UpdateBefore(typeof(ModernMatchSystem))]
    public partial struct ModernVehicleDeathSystem : ISystem
    {
        public void OnCreate(ref SystemState state) { state.RequireForUpdate<Rules>(); }
        public void OnUpdate(ref SystemState state)
        {
            var em = state.EntityManager;
            using var q = em.CreateEntityQuery(typeof(Vehicle), typeof(EntityHealth)); using var vehicles = q.ToEntityArray(Allocator.Temp);
            using var peopleQ = Vehicles.People(em); using var people = peopleQ.ToEntityArray(Allocator.Temp);
            foreach (var vehicle in vehicles)
            {
                if (ModernRules.Alive(em, vehicle)) continue; bool survivor = false;
                foreach (var person in people)
                {
                    var p = em.GetComponentData<Person>(person);
                    if (p.Facility != vehicle || p.Assignment != Assignment.InsideVehicle) continue;
                    bool escapes = !survivor && em.GetComponentData<Vehicle>(vehicle).Kind == VehicleKind.Tank && Vehicles.TryExit(em, person, vehicle, out _);
                    em.SetEnabled(person, true);
                    var hp = em.GetComponentData<EntityHealth>(person); hp.CurrentHP = escapes ? hp.MaxHP * .25f : 0; em.SetComponentData(person, hp);
                    if (escapes && Vehicles.TryExit(em, person, vehicle, out var exit))
                    { var t = em.GetComponentData<LocalTransform>(person); t.Position = exit; em.SetComponentData(person, t); survivor = true; }
                    Staffing.Release(em, person);
                }
            }
        }
    }
}
