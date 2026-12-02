using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;

namespace ModernWarfare
{
    public enum Technology : byte { None, BasicMechanization, HeavyMechanization, Recovery }
    [GhostComponent(OwnerSendType = SendToOwnerType.SendToOwner)]
    public struct ResearchProgress : IComponentData
    {
        [GhostField] public Technology Active;
        [GhostField] public float Remaining;
        [GhostField] public int Paid;
        [GhostField] public bool Basic, Heavy, Recovery;
        [GhostField] public int Staff;
    }

    public static class Staffing
    {
        public static Profession Required(Structure type) => type == Structure.Laboratory ? Profession.Research
            : type == Structure.Medical ? Profession.Medic : Profession.Combat;
        public static int Capacity(Structure type) => type == Structure.Tent || type == Structure.Turret ? 1 : type == Structure.Laboratory ? 3
            : type == Structure.Workshop || type == Structure.Medical ? 2 : 0;
        public static int Count(EntityManager em, Entity facility, bool arrivedOnly = true)
        {
            int count = 0;
            using var q = em.CreateEntityQuery(typeof(Person), typeof(EntityHealth));
            using var all = q.ToEntityArray(Allocator.Temp);
            foreach (var e in all)
            {
                var p = em.GetComponentData<Person>(e);
                if (ModernRules.Alive(em, e) && p.Assignment == Assignment.Working && p.Facility == facility
                    && (!arrivedOnly || p.Arrived)) count++;
            }
            return count;
        }
        public static bool Assign(EntityManager em, int owner, Entity person, Entity facility, bool automatic)
        {
            if (!CommandAuthority.CanControl(em, owner, person) || !CommandAuthority.CanControl(em, owner, facility)
                || !em.HasComponent<Person>(person) || !em.HasComponent<ModernStructure>(facility) || !ModernRules.Completed(em, facility)
                || ModernRules.Finished(em)) return false;
            var p = em.GetComponentData<Person>(person); var type = em.GetComponentData<ModernStructure>(facility).Kind;
            if (p.Profession != Required(type) || p.Assignment == Assignment.InsideVehicle || Capacity(type) <= Count(em, facility, false)) return false;
            if (automatic && !Available(em, person)) return false;
            // Three research positions globally, including reservations still walking to work.
            if (type == Structure.Laboratory)
            {
                int reserved = 0;
                using var q = em.CreateEntityQuery(typeof(Person), typeof(EntityOwner), typeof(EntityHealth));
                using var all = q.ToEntityArray(Allocator.Temp);
                foreach (var e in all)
                {
                    var other = em.GetComponentData<Person>(e);
                    if (e != person && ModernRules.Alive(em, e) && em.GetComponentData<EntityOwner>(e).PlayerID == owner
                        && other.Assignment == Assignment.Working && ModernRules.Completed(em, other.Facility)
                        && em.HasComponent<ModernStructure>(other.Facility)
                        && em.GetComponentData<ModernStructure>(other.Facility).Kind == Structure.Laboratory) reserved++;
                }
                if (reserved >= 3) return false;
            }
            CommandQueue.DeactiveAllAbility(em, person); KnownTargetOrders.StopMove(em, person);
            p.Assignment = Assignment.Working; p.Facility = facility; p.Arrived = false; p.AttackMove = false;
            p.DirectOrder = !automatic; p.Status = "Dang den vi tri lam viec"; p.HealingTarget = Entity.Null;
            p.PreferredPatient = Entity.Null;
            em.SetComponentData(person, p); return true;
        }
        public static bool Available(EntityManager em, Entity e)
        {
            if (!ModernRules.Alive(em, e) || !em.HasComponent<Person>(e)) return false;
            var p = em.GetComponentData<Person>(e);
            return !p.DirectOrder && p.Assignment == Assignment.Idle
                && (!em.HasComponent<Target>(e) || em.GetComponentData<Target>(e).targetEntity == Entity.Null)
                && (!em.HasComponent<MoveOverride>(e) || !em.IsComponentEnabled<MoveOverride>(e))
                && (!em.HasComponent<WorkerGatherData>(e) || !em.IsComponentEnabled<WorkerGatherData>(e))
                && (!em.HasComponent<BuilderComponent>(e) || !em.IsComponentEnabled<BuilderComponent>(e));
        }
        public static bool AllocateOne(EntityManager em, int owner, Entity facility)
        {
            if (!em.HasComponent<ModernStructure>(facility)) return false;
            var required = Required(em.GetComponentData<ModernStructure>(facility).Kind);
            Entity best = Entity.Null; float distance = float.MaxValue;
            using var q = em.CreateEntityQuery(typeof(Person), typeof(EntityOwner), typeof(LocalTransform));
            using var all = q.ToEntityArray(Allocator.Temp);
            foreach (var e in all)
                if (em.GetComponentData<EntityOwner>(e).PlayerID == owner && Available(em, e)
                    && em.GetComponentData<Person>(e).Profession == required)
                {
                    float d = math.distancesq(em.GetComponentData<LocalTransform>(e).Position, em.GetComponentData<LocalTransform>(facility).Position);
                    if (d < distance) { best = e; distance = d; }
                }
            return best != Entity.Null && Assign(em, owner, best, facility, true);
        }
        public static bool AllocateMiner(EntityManager em, int owner, Entity node)
        {
            if (!FogOrderRules.IsVisible(em, owner, node) || !em.HasComponent<ResourceNodeData>(node) || em.GetComponentData<ResourceNodeData>(node).Amount <= 0) return false;
            Entity best = Entity.Null; float distance = float.MaxValue;
            using var q = em.CreateEntityQuery(typeof(Person), typeof(EntityOwner), typeof(LocalTransform)); using var all = q.ToEntityArray(Allocator.Temp);
            foreach (var e in all)
                if (em.GetComponentData<EntityOwner>(e).PlayerID == owner && em.GetComponentData<Person>(e).Profession == Profession.Recruit && Available(em, e))
                {
                    float d = math.distancesq(em.GetComponentData<LocalTransform>(e).Position, em.GetComponentData<LocalTransform>(node).Position);
                    if (d < distance) { distance = d; best = e; }
                }
            if (best == Entity.Null) return false;
            using var commands = em.CreateEntityQuery(typeof(CommandQueueComponent));
            if (commands.CalculateEntityCount() != 1) return false;
            em.GetBuffer<CommandQueueElement>(commands.GetSingletonEntity()).Add(new CommandQueueElement {
                PlayerId = owner, Type = CommandType.TargetTo, sourceEntity = best, targetEntity = node, IsAllocation = true
            });
            return true;
        }
        public static void Release(EntityManager em, Entity e)
        {
            if (!em.HasComponent<Person>(e)) return;
            var p = em.GetComponentData<Person>(e); p.Facility = Entity.Null; p.Assignment = Assignment.Idle;
            p.Arrived = false; p.Remaining = 0; p.HealingTarget = Entity.Null; p.AttackMove = false;
            p.PreferredPatient = Entity.Null;
            p.Status = "Da roi vi tri"; em.SetComponentData(e, p); KnownTargetOrders.StopMove(em, e);
        }
        public static bool StartResearch(EntityManager em, int owner, Technology tech)
        {
            if (!ModernRules.TryRules(em, out var rules) || ModernRules.Finished(em)
                || PlayerContextHelper.GetPlayerContextEntity(em, owner, out var player, out _) != FunctionResult.Success
                || !em.HasComponent<ResearchProgress>(player)) return false;
            var state = em.GetComponentData<ResearchProgress>(player);
            if (state.Active != Technology.None || tech == Technology.None || tech > Technology.Recovery
                || tech == Technology.BasicMechanization && state.Basic
                || tech == Technology.HeavyMechanization && (!state.Basic || state.Heavy)
                || tech == Technology.Recovery && (state.Recovery || !Vehicles.Mechanized(em, owner))) return false;
            bool lab = false;
            using (var q = em.CreateEntityQuery(typeof(ModernStructure), typeof(EntityOwner)))
            using (var all = q.ToEntityArray(Allocator.Temp))
                foreach (var e in all)
                    if (em.GetComponentData<EntityOwner>(e).PlayerID == owner && ModernRules.Completed(em, e)
                        && em.GetComponentData<ModernStructure>(e).Kind == Structure.Laboratory) lab = true;
            if (!lab) return false;
            int cost = tech == Technology.Recovery ? rules.RecoveryCost : tech == Technology.BasicMechanization ? rules.BasicCost : rules.HeavyCost;
            using var costs = new NativeList<ResourcePair>(Allocator.Temp); costs.Add(new ResourcePair(ResourceType.Gold, cost));
            if (!ResourcePayment.TryPay(em, owner, costs, out var paid)) { paid.Dispose(); return false; }
            paid.Dispose(); state.Active = tech; state.Paid = cost;
            state.Remaining = tech == Technology.Recovery ? rules.RecoverySeconds : tech == Technology.BasicMechanization ? rules.BasicSeconds : rules.HeavySeconds;
            em.SetComponentData(player, state); return true;
        }
        public static void CancelResearch(EntityManager em, int owner)
        {
            if (PlayerContextHelper.GetPlayerContextEntity(em, owner, out var player, out _) != FunctionResult.Success || !em.HasComponent<ResearchProgress>(player)) return;
            var r = em.GetComponentData<ResearchProgress>(player); if (r.Active == Technology.None) return;
            PlayerContextHelper.AddPlayerResource(em, owner, ResourceType.Gold, r.Paid * .5f);
            r.Active = Technology.None; r.Paid = 0; r.Remaining = 0; em.SetComponentData(player, r);
        }
        public static bool CanPlace(EntityManager em, int owner, Entity prefab)
        {
            if (em.HasComponent<ModernStructure>(prefab) && em.GetComponentData<ModernStructure>(prefab).Kind == Structure.Tent)
            {
                if (PlayerContextHelper.GetContextData(em, owner, out var context) != FunctionResult.Success || context.CivID != "mw.expeditionary"
                    || !ModernRules.TryRules(em, out var rules)) return false;
                int tents = 0; bool lab = false;
                using var q = em.CreateEntityQuery(typeof(ModernStructure), typeof(EntityOwner), typeof(EntityHealth));
                using var all = q.ToEntityArray(Allocator.Temp);
                foreach (var e in all)
                    if (em.GetComponentData<EntityOwner>(e).PlayerID == owner && ModernRules.Alive(em, e))
                    {
                        var type = em.GetComponentData<ModernStructure>(e).Kind;
                        if (type == Structure.Tent) tents++;
                        if (type == Structure.Laboratory && ModernRules.Completed(em, e)) lab = true;
                    }
                return lab && tents < rules.TentLimit;
            }
            if (!em.HasComponent<ModernStructure>(prefab) || em.GetComponentData<ModernStructure>(prefab).Kind != Structure.Workshop) return true;
            return PlayerContextHelper.GetPlayerContextEntity(em, owner, out var p, out _) == FunctionResult.Success
                && em.HasComponent<ResearchProgress>(p) && em.GetComponentData<ResearchProgress>(p).Basic;
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(ModernPersonSystem))]
    [UpdateBefore(typeof(FindTargetSystem))]
    public partial struct ModernStaffingSystem : ISystem
    {
        public void OnCreate(ref SystemState state) { state.RequireForUpdate<Rules>(); }
        public void OnUpdate(ref SystemState state)
        {
            if (!ServerMatch.isGamePlayCanRun(ref state)) return;
            var em = state.EntityManager; var rules = SystemAPI.GetSingleton<Rules>();
            using var playerQ = em.CreateEntityQuery(typeof(PlayerContext)); using var players = playerQ.ToEntityArray(Allocator.Temp);
            foreach (var player in players)
            {
                if (!em.HasComponent<ResearchProgress>(player)) em.AddComponentData(player, new ResearchProgress());
                if (!em.HasComponent<PlayerNotice>(player)) em.AddComponentData(player, new PlayerNotice());
            }
            using var peopleQ = em.CreateEntityQuery(typeof(Person), typeof(EntityHealth), typeof(LocalTransform), typeof(EntityOwner));
            using var people = peopleQ.ToEntityArray(Allocator.Temp);
            // Record damage for all patients before any healing, independent of iteration order.
            foreach (var e in people)
            {
                var p = em.GetComponentData<Person>(e); float hp = em.GetComponentData<EntityHealth>(e).CurrentHP;
                if (em.HasComponent<RecentDamage>(e)) p.LastDamaged = em.GetComponentData<RecentDamage>(e).LastHit;
                if (p.PreviousHP > hp)
                {
                    p.LastDamaged = SystemAPI.Time.ElapsedTime;
                    if (em.HasComponent<WorkerGatherData>(e) && em.IsComponentEnabled<WorkerGatherData>(e))
                        ModernRules.Warn(em, e, "Nguoi khai thac bi tan cong!");
                }
                p.PreviousHP = hp; p.HealingTarget = Entity.Null; em.SetComponentData(e, p);
            }
            foreach (var e in people)
            {
                if (!ModernRules.Alive(em, e)) continue;
                var p = em.GetComponentData<Person>(e);
                if (p.Assignment == Assignment.Working)
                {
                    if (ModernRules.JobPathFailed(em, e))
                    { Staffing.Release(em, e); ModernRules.Warn(em, e, "Khong co duong den vi tri lam viec"); continue; }
                    if (!ModernRules.Completed(em, p.Facility) || !em.HasComponent<ModernStructure>(p.Facility)
                        || em.GetComponentData<EntityOwner>(p.Facility).PlayerID != em.GetComponentData<EntityOwner>(e).PlayerID)
                    { Staffing.Release(em, e); continue; }
                    var facility = em.GetComponentData<LocalTransform>(p.Facility).Position;
                    var rect = em.GetComponentData<BlockageData>(p.Facility).LocalRect;
                    p.Arrived = ModernApproach.Facility(em, e, em.GetComponentData<LocalTransform>(e).Position,
                        facility.xz + rect.MinPoint, facility.xz + rect.MaxPoint, 1.5f, ref p);
                    if (p.Arrived) { KnownTargetOrders.StopMove(em, e); p.Status = "Dang lam viec"; }
                    em.SetComponentData(e, p);
                }
                if (p.Profession != Profession.Medic || p.Assignment == Assignment.Training) continue;
                if (p.PreferredPatient != Entity.Null && (!ModernRules.Alive(em, p.PreferredPatient) || !em.IsEnabled(p.PreferredPatient)))
                { p.PreferredPatient = Entity.Null; em.SetComponentData(e, p); }
                if (p.PreferredPatient != Entity.Null && p.Assignment != Assignment.Working)
                {
                    var patientPosition = em.GetComponentData<LocalTransform>(p.PreferredPatient).Position;
                    if (!KnownTargetOrders.Approach(em, e, em.GetComponentData<LocalTransform>(e).Position, patientPosition.xz, patientPosition.xz, rules.MedicRange * .9f)) continue;
                    KnownTargetOrders.StopMove(em, e);
                }
                else if (p.Assignment != Assignment.Working && em.HasComponent<MoveOverride>(e) && em.IsComponentEnabled<MoveOverride>(e)) continue;
                bool medical = p.Assignment == Assignment.Working && p.Arrived
                    && em.GetComponentData<ModernStructure>(p.Facility).Kind == Structure.Medical;
                if (p.Assignment == Assignment.Working && !medical) continue;
                float range = medical ? rules.MedicalRange : rules.MedicRange;
                float3 origin = em.GetComponentData<LocalTransform>(medical ? p.Facility : e).Position;
                Entity patient = Entity.Null; float ratio = 1;
                foreach (var candidate in people)
                {
                    if (candidate == e || !ModernRules.Alive(em, candidate)
                        || em.GetComponentData<EntityOwner>(candidate).PlayerID != em.GetComponentData<EntityOwner>(e).PlayerID
                        || SystemAPI.Time.ElapsedTime - em.GetComponentData<Person>(candidate).LastDamaged < rules.DamageDelay
                        || math.distancesq(origin, em.GetComponentData<LocalTransform>(candidate).Position) > range * range) continue;
                    var hp = em.GetComponentData<EntityHealth>(candidate); float fraction = hp.CurrentHP / hp.MaxHP;
                    if (fraction < 1 && candidate == p.PreferredPatient) { patient = candidate; break; }
                    if (fraction < ratio) { ratio = fraction; patient = candidate; }
                }
                if (patient != Entity.Null)
                {
                    var hp = em.GetComponentData<EntityHealth>(patient);
                    hp.CurrentHP = math.min(hp.MaxHP, hp.CurrentHP + (medical ? rules.MedicalHeal : rules.MedicHeal) * SystemAPI.Time.DeltaTime);
                    em.SetComponentData(patient, hp); p.HealingTarget = patient; em.SetComponentData(e, p);
                }
            }
            foreach (var player in players)
            {
                int owner = em.GetComponentData<PlayerContext>(player).PlayerId;
                var progress = em.GetComponentData<ResearchProgress>(player); int count = 0;
                foreach (var e in people)
                {
                    var p = em.GetComponentData<Person>(e);
                    if (ModernRules.Alive(em, e) && p.Profession == Profession.Research && p.Assignment == Assignment.Working && p.Arrived
                        && em.GetComponentData<EntityOwner>(e).PlayerID == owner && ModernRules.Completed(em, p.Facility)
                        && em.GetComponentData<ModernStructure>(p.Facility).Kind == Structure.Laboratory) count++;
                }
                progress.Staff = math.min(3, count);
                float rate = progress.Staff == 0 ? 0 : progress.Staff == 1 ? 1 : progress.Staff == 2 ? rules.TwoStaffRate : rules.ThreeStaffRate;
                if (progress.Active != Technology.None)
                {
                    progress.Remaining = math.max(0, progress.Remaining - rate * SystemAPI.Time.DeltaTime);
                    if (progress.Remaining <= 0)
                    {
                        if (progress.Active == Technology.BasicMechanization) progress.Basic = true;
                        if (progress.Active == Technology.HeavyMechanization) progress.Heavy = true;
                        if (progress.Active == Technology.Recovery) progress.Recovery = true;
                        progress.Active = Technology.None; progress.Paid = 0;
                    }
                }
                em.SetComponentData(player, progress);
            }
        }
    }
}
