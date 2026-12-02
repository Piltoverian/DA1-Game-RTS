using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace ModernWarfare
{
    public struct AttackMoveOrder : IComponentData { public int Player; public Entity Person; public float3 Goal; }

    [WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(ModernPersonSystem))]
    [UpdateAfter(typeof(ModernVehicleSystem))]
    [UpdateAfter(typeof(FindTargetSystem))]
    [UpdateBefore(typeof(ShootAttackSystem))]
    public partial struct ModernAttackMoveSystem : ISystem
    {
        public void OnCreate(ref SystemState state) { state.RequireForUpdate<Rules>(); }
        public void OnUpdate(ref SystemState state)
        {
            if (!ServerMatch.isGamePlayCanRun(ref state)) return;
            var em = state.EntityManager;
            using (var q = em.CreateEntityQuery(typeof(AttackMoveOrder)))
            using (var all = q.ToEntityArray(Allocator.Temp))
                foreach (var e in all)
                {
                    var order = em.GetComponentData<AttackMoveOrder>(e);
                    if (CommandAuthority.CanControl(em, order.Player, order.Person) && em.IsEnabled(order.Person)
                        && ModernRules.Alive(em, order.Person) && math.all(math.isfinite(order.Goal)) && em.HasComponent<MoveOverride>(order.Person))
                    {
                        if (em.HasComponent<Person>(order.Person))
                        {
                            var p = em.GetComponentData<Person>(order.Person);
                            CommandQueue.DeactiveAllAbility(em, order.Person);
                            p.AttackMove = true; p.AttackMoveGoal = order.Goal; p.DirectOrder = true; p.Facility = Entity.Null;
                            p.PreferredPatient = Entity.Null; p.EquipmentTraining = false; p.Remaining = 0;
                            p.Assignment = Assignment.DirectOrder; p.Status = "Danh di chuyen";
                            em.SetComponentData(order.Person, p);
                        }
                        else if (em.HasComponent<Vehicle>(order.Person) && Vehicles.Occupants(em, order.Person, false) > 0)
                        {
                            var v = em.GetComponentData<Vehicle>(order.Person); v.AttackMove = true; v.AttackMoveGoal = order.Goal;
                            CommandQueue.DeactiveAllAbility(em, order.Person); em.SetComponentData(order.Person, v);
                        }
                    }
                    em.DestroyEntity(e);
                }
            using var peopleQ = em.CreateEntityQuery(typeof(Person), typeof(Target), typeof(EntityOwner), typeof(LocalTransform));
            using var people = peopleQ.ToEntityArray(Allocator.Temp);
            foreach (var e in people)
            {
                var p = em.GetComponentData<Person>(e); if (!p.AttackMove) continue;
                if (Travel(em, e, p.AttackMoveGoal, p.Profession == Profession.Combat ? p.AntiTank ? 7 : 6 : 0))
                { p.AttackMove = false; p.Assignment = Assignment.Idle; em.SetComponentData(e, p); }
            }
            using var vehicleQuery = em.CreateEntityQuery(typeof(Vehicle), typeof(Target), typeof(EntityOwner), typeof(LocalTransform));
            using var vehicles = vehicleQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in vehicles)
            {
                var v = em.GetComponentData<Vehicle>(e); if (!v.AttackMove) continue;
                if (Vehicles.Occupants(em, e, false) == 0 || Travel(em, e, v.AttackMoveGoal, v.Recovery || v.Crew < Vehicles.Seats(em, e) ? 0 : v.Kind == VehicleKind.Tank ? 9 : 7))
                { v.AttackMove = false; em.SetComponentData(e, v); }
            }
        }
        static bool Travel(EntityManager em, Entity e, float3 goal, float range)
        {
            var pos = em.GetComponentData<LocalTransform>(e).Position;
            var target = em.GetComponentData<Target>(e).targetEntity;
            int player = em.GetComponentData<EntityOwner>(e).PlayerID;
            bool engage = false;
            if (range > 0 && ModernRules.Alive(em, target) && FogOrderRules.IsVisible(em, player, target))
            {
                var targetPos = em.GetComponentData<LocalTransform>(target).Position.xz;
                if (em.HasComponent<BlockageData>(target))
                {
                    var rect = em.GetComponentData<BlockageData>(target).LocalRect;
                    targetPos = math.clamp(pos.xz, targetPos + rect.MinPoint, targetPos + rect.MaxPoint);
                }
                engage = math.distancesq(pos.xz, targetPos) <= range * range;
            }
            if (engage) KnownTargetOrders.StopMove(em, e);
            else if (math.distancesq(pos.xz, goal.xz) < 1) return true;
            else if (!em.IsComponentEnabled<MoveOverride>(e))
            {
                var move = em.GetComponentData<MoveOverride>(e); move.targetPosition = goal; move.targetApplied = false;
                em.SetComponentData(e, move); em.SetComponentEnabled<MoveOverride>(e, true);
            }
            return false;
        }
    }
}
