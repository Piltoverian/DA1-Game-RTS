using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace ModernWarfare
{
    [WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(CommandQueue))]
    [UpdateBefore(typeof(WorkerGatherSystem))]
    [UpdateBefore(typeof(BuilderSystem))]
    [UpdateBefore(typeof(FindTargetSystem))]
    public partial struct ModernPersonSystem : ISystem
    {
        public void OnCreate(ref SystemState state) { state.RequireForUpdate<Rules>(); }
        public void OnUpdate(ref SystemState state)
        {
            if (!ServerMatch.isGamePlayCanRun(ref state)) return;
            var em = state.EntityManager;
            using var q = em.CreateEntityQuery(typeof(Person), typeof(EntityHealth), typeof(LocalTransform));
            using var people = q.ToEntityArray(Allocator.Temp);
            foreach (var e in people)
            {
                var p = em.GetComponentData<Person>(e);
                if (!ModernRules.Alive(em, e)) continue;
                if (p.Assignment != Assignment.Training && p.Assignment != Assignment.Working && p.Assignment != Assignment.Boarding
                    && (!em.HasComponent<BuilderComponent>(e) || !em.IsComponentEnabled<BuilderComponent>(e)))
                    ModernApproach.RestoreStoppingDistance(em, e, ref p);
                if (em.HasComponent<WorkerGatherData>(e) && em.IsComponentEnabled<WorkerGatherData>(e)
                    && em.GetComponentData<WorkerGatherData>(e).State == WorkerGatherState.Idle)
                    em.SetComponentEnabled<WorkerGatherData>(e, false);
                if (!p.DirectOrder && p.Assignment == Assignment.DirectOrder
                    && (!em.HasComponent<MoveOverride>(e) || !em.IsComponentEnabled<MoveOverride>(e))
                    && (!em.HasComponent<BuilderComponent>(e) || !em.IsComponentEnabled<BuilderComponent>(e))
                    && (!em.HasComponent<WorkerGatherData>(e) || !em.IsComponentEnabled<WorkerGatherData>(e))
                    && (!em.HasComponent<Target>(e) || em.GetComponentData<Target>(e).targetEntity == Entity.Null)) p.Assignment = Assignment.Idle;
                if (p.Assignment == Assignment.Training)
                {
                    if (ModernRules.JobPathFailed(em, e))
                    {
                        p.Assignment = Assignment.Idle; p.Facility = Entity.Null; p.Remaining = 0;
                        p.Status = "Khong co duong den noi huan luyen";
                        KnownTargetOrders.StopMove(em, e);
                    }
                    else if (!ModernRules.Completed(em, p.Facility))
                    {
                        p.Assignment = Assignment.Idle; p.Facility = Entity.Null; p.Remaining = 0;
                        p.Status = "Huan luyen bi huy / Facility lost";
                        MovementAgentAPI.PauseAgent(em, e);
                    }
                    else
                    {
                        var facility = em.GetComponentData<LocalTransform>(p.Facility).Position;
                        var rect = em.GetComponentData<BlockageData>(p.Facility).LocalRect;
                        var pos = em.GetComponentData<LocalTransform>(e).Position;
                        if (ModernApproach.Facility(em, e, pos, facility.xz + rect.MinPoint, facility.xz + rect.MaxPoint, 1.5f, ref p))
                        {
                            KnownTargetOrders.StopMove(em, e);
                            p.Arrived = true; p.Status = "Dang huan luyen";
                            bool staffed = em.GetComponentData<ModernStructure>(p.Facility).Kind != Structure.Tent || Staffing.Count(em, p.Facility) > 0;
                            if (!staffed) p.Status = "Leu thieu nguoi van hanh";
                            else p.Remaining = math.max(0, p.Remaining - SystemAPI.Time.DeltaTime);
                            if (p.Remaining <= 0)
                            {
                                p.AntiTank = p.EquipmentTraining;
                                p.EquipmentTraining = false; p.Profession = p.TrainingFor; p.Assignment = Assignment.Idle;
                                // The career order is complete. Idle graduates may be allocated
                                // or step aside, while unfinished training remains protected.
                                p.DirectOrder = false;
                                ModernApproach.RestoreStoppingDistance(em, e, ref p);
                                p.Facility = Entity.Null; p.Arrived = false; p.Status = "Huan luyen xong";
                            }
                        }
                    }
                }
                bool combat = p.Profession == Profession.Combat && (p.Assignment == Assignment.Idle || p.Assignment == Assignment.DirectOrder);
                if (em.HasComponent<ShootAttack>(e))
                {
                    var gun = em.GetComponentData<ShootAttack>(e); gun.IDs = p.AntiTank ? "mw.antitank" : "mw.rifle";
                    em.SetComponentData(e, gun); em.SetComponentEnabled<ShootAttack>(e, combat);
                }
                if (em.HasComponent<FindTarget>(e))
                {
                    var find = em.GetComponentData<FindTarget>(e); find.range = combat ? p.AntiTank ? 7 : 6 : 0; em.SetComponentData(e, find);
                    if (!combat && em.HasComponent<Target>(e)) em.SetComponentData(e, new Target());
                }
                if (p.Profession != Profession.Recruit)
                {
                    if (em.HasComponent<WorkerGatherData>(e)) em.SetComponentEnabled<WorkerGatherData>(e, false);
                    if (em.HasComponent<BuilderComponent>(e)) em.SetComponentEnabled<BuilderComponent>(e, false);
                }
                em.SetComponentData(e, p);
            }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(LateSimulationSystemGroup))]
    [UpdateBefore(typeof(EntityDeathSystem))]
    public partial struct ModernMatchSystem : ISystem
    {
        public void OnCreate(ref SystemState state) { state.RequireForUpdate<Rules>(); state.RequireForUpdate<PlayerBootstrapState>(); }
        public void OnUpdate(ref SystemState state)
        {
            if (SystemAPI.GetSingleton<PlayerBootstrapState>().Phase != PlayerBootstrapPhase.Ready) return;
            var em = state.EntityManager;
            var result = SystemAPI.GetSingleton<MatchResult>();
            if (result.Finished) return;
            using var players = em.CreateEntityQuery(typeof(PlayerContext));
            using var contexts = players.ToComponentDataArray<PlayerContext>(Allocator.Temp);
            if (contexts.Length != 2) return;
            using (var surrenderQuery = em.CreateEntityQuery(typeof(SurrenderRequest)))
            using (var requests = surrenderQuery.ToEntityArray(Allocator.Temp))
            {
                bool firstQuit = false, secondQuit = false;
                foreach (var request in requests)
                {
                    int player = em.GetComponentData<SurrenderRequest>(request).Player;
                    firstQuit |= player == contexts[0].PlayerId; secondQuit |= player == contexts[1].PlayerId;
                    em.DestroyEntity(request);
                }
                if (firstQuit || secondQuit)
                {
                    result.Started = result.Finished = true;
                    result.Winner = firstQuit && secondQuit ? -1 : firstQuit ? contexts[1].PlayerId : contexts[0].PlayerId;
                    SystemAPI.SetSingleton(result); ServerMatch.SetPhase(ref state, MatchPhase.Finished); return;
                }
            }
            int first = 0, second = 0;
            using var bases = em.CreateEntityQuery(typeof(MainBaseTag), typeof(EntityHealth), typeof(EntityOwner), typeof(BuildingConstruction));
            using var entities = bases.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                if (!ModernRules.Completed(em, e)) continue;
                int owner = em.GetComponentData<EntityOwner>(e).PlayerID;
                if (owner == contexts[0].PlayerId) first++;
                if (owner == contexts[1].PlayerId) second++;
            }
            result.Started = true;
            if (first == 0 || second == 0)
            {
                result.Finished = true;
                result.Winner = first == 0 && second == 0 ? -1 : first > 0 ? contexts[0].PlayerId : contexts[1].PlayerId;
                ServerMatch.SetPhase(ref state, MatchPhase.Finished);
            }
            SystemAPI.SetSingleton(result);
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(PopulationSystem))]
    [UpdateBefore(typeof(FixedStepSimulationSystemGroup))]
    public partial struct ModernPopulationSystem : ISystem
    {
        public void OnCreate(ref SystemState state) { state.RequireForUpdate<Rules>(); }
        public void OnUpdate(ref SystemState state)
        {
            int limit = SystemAPI.GetSingleton<Rules>().PopulationLimit;
            foreach (var context in SystemAPI.Query<RefRW<PlayerContext>>()) context.ValueRW.maxPopulation = limit;
        }
    }
}
