using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace ModernWarfare
{
    public static class Maintenance
    {
        public static bool Repair(EntityManager em, int owner, Entity target, float dt)
        {
            if (!CommandAuthority.CanControl(em, owner, target) || !ModernRules.Alive(em, target) || !ModernRules.TryRules(em, out var rules)
                || rules.CrystalPerRepairHP <= 0 || rules.RepairHPPerSecond <= 0 || ModernRules.Finished(em)) return false;
            if (em.HasComponent<RecentDamage>(target) && em.World.Time.ElapsedTime - em.GetComponentData<RecentDamage>(target).LastHit < rules.DamageDelay) return false;
            var hp = em.GetComponentData<EntityHealth>(target);
            if (PlayerContextHelper.GetPlayerResourceByType(em, owner, ResourceType.Gold, out float balance) != FunctionResult.Success) return false;
            float restore = math.min(math.min(hp.MaxHP - hp.CurrentHP, rules.RepairHPPerSecond * dt), balance / rules.CrystalPerRepairHP);
            if (!math.isfinite(restore) || restore <= 0) return false;
            using var cost = new NativeList<ResourcePair>(Allocator.Temp); cost.Add(new ResourcePair(ResourceType.Gold, restore * rules.CrystalPerRepairHP));
            if (!ResourcePayment.TryPay(em, owner, cost, out var paid)) { paid.Dispose(); return false; }
            paid.Dispose(); hp.CurrentHP += restore; em.SetComponentData(target, hp); return true;
        }
        public static bool BeginCapture(EntityManager em, int owner, Entity person, Entity vehicle)
        {
            if (!CommandAuthority.CanControl(em, owner, person) || !ModernRules.Alive(em, person) || !ModernRules.Alive(em, vehicle)
                || !em.HasComponent<Person>(person) || !em.HasComponent<Vehicle>(vehicle) || ModernRules.Finished(em)
                || PlayerContextHelper.AreAllies(em, owner, em.GetComponentData<EntityOwner>(vehicle).PlayerID)
                || !FogOrderRules.IsVisible(em, owner, vehicle) || Vehicles.Occupants(em, vehicle, true) > 0) return false;
            var p = em.GetComponentData<Person>(person);
            if (p.Profession != Profession.Combat || p.Assignment == Assignment.InsideVehicle || p.Assignment == Assignment.Capturing) return false;
            int reserved = 0; using var q = Vehicles.People(em); using var all = q.ToEntityArray(Allocator.Temp);
            foreach (var e in all) if (em.GetComponentData<Person>(e).Assignment == Assignment.Capturing && em.GetComponentData<Person>(e).Facility == vehicle && ModernRules.Alive(em, e)) reserved++;
            if (reserved >= Vehicles.Seats(em, vehicle)) return false;
            if (reserved == 0) { var v = em.GetComponentData<Vehicle>(vehicle); v.CaptureSince = em.World.Time.ElapsedTime; v.CaptureDamageSeen = double.NegativeInfinity; v.CaptureProgress = 0; em.SetComponentData(vehicle, v); }
            CommandQueue.DeactiveAllAbility(em, person); KnownTargetOrders.StopMove(em, person);
            p.Assignment = Assignment.Capturing; p.Facility = vehicle; p.DirectOrder = true; p.AttackMove = false; p.Arrived = false;
            p.Status = "Dang den chiem xe"; em.SetComponentData(person, p); return true;
        }
    }
    [WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(ModernVehicleSystem))]
    [UpdateBefore(typeof(MoveOverrideSystem))]
    public partial struct ModernMaintenanceSystem : ISystem
    {
        public void OnCreate(ref SystemState state) { state.RequireForUpdate<Rules>(); }
        public void OnUpdate(ref SystemState state)
        {
            if (!ServerMatch.isGamePlayCanRun(ref state)) return;
            var em = state.EntityManager; var rules = SystemAPI.GetSingleton<Rules>();
            using var q = Vehicles.People(em); using var people = q.ToEntityArray(Allocator.Temp);
            using var vehicleQ = em.CreateEntityQuery(typeof(Vehicle), typeof(EntityOwner), typeof(LocalTransform)); using var vehicles = vehicleQ.ToEntityArray(Allocator.Temp);
            foreach (var vehicle in vehicles)
            {
                var data = em.GetComponentData<Vehicle>(vehicle); var capturers = new NativeList<Entity>(Allocator.Temp);
                int player = -1, ready = 0; bool damaged = false;
                foreach (var person in people)
                {
                    var p = em.GetComponentData<Person>(person);
                    if (p.Assignment != Assignment.Capturing || p.Facility != vehicle) continue;
                    if (!ModernRules.Alive(em, person) || !ModernRules.Alive(em, vehicle) || Vehicles.Occupants(em, vehicle, true) > 0 || ModernRules.JobPathFailed(em, person))
                    { Staffing.Release(em, person); continue; }
                    int owner = em.GetComponentData<EntityOwner>(person).PlayerID;
                    if (player >= 0 && player != owner) continue; player = owner;
                    capturers.Add(person);
                    var center = em.GetComponentData<LocalTransform>(vehicle).Position;
                    p.Arrived = KnownTargetOrders.Approach(em, person, em.GetComponentData<LocalTransform>(person).Position, center.xz, center.xz, 2.5f);
                    if (p.Arrived) { ready++; KnownTargetOrders.StopMove(em, person); p.Status = "Dang chiem xe"; }
                    if (em.HasComponent<RecentDamage>(person))
                    {
                        double hit = em.GetComponentData<RecentDamage>(person).LastHit;
                        if (hit >= data.CaptureSince && hit > data.CaptureDamageSeen) { damaged = true; data.CaptureDamageSeen = hit; }
                    }
                    em.SetComponentData(person, p);
                }
                if (ready < Vehicles.Seats(em, vehicle) || damaged)
                { data.CaptureProgress = 0; data.CaptureSince = SystemAPI.Time.ElapsedTime; }
                else
                {
                    if (data.CaptureProgress == 0) data.CaptureSince = SystemAPI.Time.ElapsedTime;
                    data.CaptureProgress += SystemAPI.Time.DeltaTime;
                    if (data.CaptureProgress >= rules.CaptureSeconds && player >= 0)
                    {
                        em.SetComponentData(vehicle, new EntityOwner { PlayerID = player }); data.CaptureProgress = 0; data.Recovery = false; data.Switching = 0;
                        foreach (var person in capturers) { Staffing.Release(em, person); Vehicles.Board(em, player, person, vehicle); }
                    }
                }
                em.SetComponentData(vehicle, data); capturers.Dispose();
            }
            using var workshopsQ = em.CreateEntityQuery(typeof(WorkshopMode), typeof(EntityOwner), typeof(LocalTransform)); using var workshops = workshopsQ.ToEntityArray(Allocator.Temp);
            foreach (var workshop in workshops)
            {
                if (!em.GetComponentData<WorkshopMode>(workshop).Repair || !ModernRules.Completed(em, workshop) || Staffing.Count(em, workshop) == 0) continue;
                int owner = em.GetComponentData<EntityOwner>(workshop).PlayerID;
                Entity chosen = Entity.Null; float distance = float.MaxValue;
                foreach (var vehicle in vehicles)
                {
                    if (em.GetComponentData<EntityOwner>(vehicle).PlayerID != owner || !ModernRules.Alive(em, vehicle)) continue;
                    var hp = em.GetComponentData<EntityHealth>(vehicle); if (hp.CurrentHP >= hp.MaxHP) continue;
                    float d = math.distancesq(em.GetComponentData<LocalTransform>(workshop).Position, em.GetComponentData<LocalTransform>(vehicle).Position);
                    if (d < distance && d <= rules.WorkshopRadius * rules.WorkshopRadius) { chosen = vehicle; distance = d; }
                }
                if (chosen != Entity.Null) Maintenance.Repair(em, owner, chosen, SystemAPI.Time.DeltaTime);
            }
        }
    }
}
