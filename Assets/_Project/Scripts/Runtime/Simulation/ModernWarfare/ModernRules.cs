using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace ModernWarfare
{
    public static class ModernRules
    {
        public static void Warn(EntityManager em, Entity person, FixedString64Bytes message)
        {
            if (!em.HasComponent<Person>(person)) return;
            var data = em.GetComponentData<Person>(person); data.Status = message; em.SetComponentData(person, data);
            int owner = em.GetComponentData<EntityOwner>(person).PlayerID;
            if (PlayerContextHelper.GetPlayerContextEntity(em, owner, out var player, out _) == FunctionResult.Success && em.HasComponent<PlayerNotice>(player))
                em.SetComponentData(player, new PlayerNotice { Text = message.ToString(), Until = em.World.Time.ElapsedTime + 6 });
        }
        public static bool JobPathFailed(EntityManager em, Entity person) => em.HasComponent<MovementAgentComponent>(person)
            && em.GetComponentData<MovementAgentComponent>(person).stopReason == MovementStopReason.InvalidTarget
            && (!em.HasComponent<MoveOverride>(person) || !em.IsComponentEnabled<MoveOverride>(person));
        public static bool TryRules(EntityManager em, out Rules rules)
        {
            using var q = em.CreateEntityQuery(typeof(Rules));
            rules = q.CalculateEntityCount() == 1 ? q.GetSingleton<Rules>() : default;
            return q.CalculateEntityCount() == 1;
        }
        public static bool Finished(EntityManager em)
        {
            using var q = em.CreateEntityQuery(typeof(MatchResult));
            return q.CalculateEntityCount() == 1 && q.GetSingleton<MatchResult>().Finished;
        }
        public static bool IsRecruit(EntityManager em, Entity e) => !em.HasComponent<Person>(e)
            || em.GetComponentData<Person>(e).Profession == Profession.Recruit;
        public static bool Alive(EntityManager em, Entity e) => em.Exists(e) && em.HasComponent<EntityHealth>(e)
            && em.GetComponentData<EntityHealth>(e).CurrentHP > 0;
        public static bool Completed(EntityManager em, Entity e) => Alive(em, e) && em.HasComponent<BuildingConstruction>(e)
            && em.GetComponentData<BuildingConstruction>(e).Phase == ConstructionPhase.Completed;

        // Recount actual live people and every paid queued recruit. Never trust a client/UI count.
        public static int ReservedPopulation(EntityManager em, int player)
        {
            int count = 0;
            using var units = em.CreateEntityQuery(new EntityQueryDesc {
                All = new[] { ComponentType.ReadOnly<UnitComponent>(), ComponentType.ReadOnly<EntityOwner>(), ComponentType.ReadOnly<EntityHealth>() },
                Options = EntityQueryOptions.IncludeDisabledEntities
            });
            using var people = units.ToEntityArray(Allocator.Temp);
            foreach (var e in people)
                if (Alive(em, e) && em.GetComponentData<EntityOwner>(e).PlayerID == player)
                    count += math.max(0, em.GetComponentData<UnitComponent>(e).PopulationCost);
            using var producers = em.CreateEntityQuery(typeof(ProductionQueueElement), typeof(ProductionElement));
            using var entities = producers.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
                foreach (var job in em.GetBuffer<ProductionQueueElement>(e))
                    if (job.PlayerID == player && job.Kind == ProductionKind.Train)
                        foreach (var offer in em.GetBuffer<ProductionElement>(e))
                            if (offer.JobID == job.JobID && em.HasComponent<UnitComponent>(offer.UnitPrefab))
                            { count += math.max(0, em.GetComponentData<UnitComponent>(offer.UnitPrefab).PopulationCost); break; }
            return count;
        }
        public static bool CanRecruit(EntityManager em, Entity producer, int player)
        {
            if (!em.HasComponent<ModernStructure>(producer)) return true;
            return TryRules(em, out var r) && !Finished(em) && ReservedPopulation(em, player) < r.PopulationLimit;
        }
        public static bool AllowCommand(EntityManager em, CommandQueueElement command)
        {
            var e = command.sourceEntity;
            if (em.HasComponent<Vehicle>(e))
            {
                var vehicle = em.GetComponentData<Vehicle>(e);
                if (Vehicles.Occupants(em, e, false) == 0 || vehicle.Switching > 0) return false;
                vehicle.AttackMove = false; em.SetComponentData(e, vehicle); return true;
            }
            if (!em.HasComponent<Person>(e)) return true;
            if (Finished(em)) return false;
            var p = em.GetComponentData<Person>(e);
            if (p.Assignment == Assignment.InsideVehicle) return false;
            bool work = command.Type == CommandType.Build || command.Type == CommandType.PlanBuild
                || (command.Type == CommandType.TargetTo &&
                    (em.HasComponent<ResourceNodeData>(command.targetEntity) || em.HasComponent<BuildingComponent>(command.targetEntity)
                        && em.HasComponent<EntityOwner>(command.targetEntity)
                        && em.GetComponentData<EntityOwner>(command.targetEntity).PlayerID == command.PlayerId));
            if (work && p.Profession != Profession.Recruit) { p.Status = "Can tan binh / Recruit required"; em.SetComponentData(e, p); return false; }
            if (command.Type == CommandType.TargetTo && !work && p.Profession != Profession.Combat) return false;
            p.Assignment = Assignment.DirectOrder; p.DirectOrder = !command.IsAllocation; p.AttackMove = false;
            p.EquipmentTraining = false;
            p.PreferredPatient = Entity.Null;
            p.Facility = Entity.Null; p.Remaining = 0; p.Arrived = false; p.Status = default;
            em.SetComponentData(e, p);
            return true;
        }
        public static bool Train(EntityManager em, int player, Entity person, Entity facility, Profession profession)
        {
            if (!CommandAuthority.CanControl(em, player, person) || !CommandAuthority.CanControl(em, player, facility)
                || !em.HasComponent<Person>(person) || !em.HasComponent<ModernStructure>(facility)
                || (em.GetComponentData<ModernStructure>(facility).Kind != Structure.Barracks
                    && em.GetComponentData<ModernStructure>(facility).Kind != Structure.Tent)
                || !Completed(em, facility) || !TryRules(em, out var r) || Finished(em)
                || profession < Profession.Recruit || profession > Profession.Research) return false;
            var p = em.GetComponentData<Person>(person);
            if (p.Assignment == Assignment.Training || p.Assignment == Assignment.InsideVehicle || p.Profession == profession) return false;
            bool tent = em.GetComponentData<ModernStructure>(facility).Kind == Structure.Tent;
            if (tent && (PlayerContextHelper.GetContextData(em, player, out var context) != FunctionResult.Success || context.CivID != "mw.expeditionary")) return false;
            int cost = profession == Profession.Recruit ? 0 : r.CareerCost;
            using var costs = new NativeList<ResourcePair>(Allocator.Temp);
            costs.Add(new ResourcePair(ResourceType.Gold, cost));
            if (!ResourcePayment.TryPay(em, player, costs, out var paid)) { paid.Dispose(); return false; }
            paid.Dispose();
            CommandQueue.DeactiveAllAbility(em, person);
            KnownTargetOrders.StopMove(em, person);
            p.Assignment = Assignment.Training; p.DirectOrder = true; p.AttackMove = false; p.Facility = facility; p.TrainingFor = profession;
            p.PreferredPatient = Entity.Null;
            p.EquipmentTraining = false;
            p.Remaining = profession == Profession.Recruit ? r.RevertSeconds
                : p.Profession == Profession.Recruit ? r.LearnSeconds : r.ChangeSeconds;
            if (tent) p.Remaining *= r.TentTrainingMultiplier;
            p.Arrived = false; p.Status = "Dang den Doanh trai";
            em.SetComponentData(person, p);
            return true;
        }
        public static bool TrainAntiTank(EntityManager em, int owner, Entity person, Entity barracks)
        {
            if (!CommandAuthority.CanControl(em, owner, person) || !CommandAuthority.CanControl(em, owner, barracks)
                || !em.HasComponent<Person>(person) || !em.HasComponent<ModernStructure>(barracks) || !Completed(em, barracks)
                || em.GetComponentData<ModernStructure>(barracks).Kind != Structure.Barracks || !TryRules(em, out var rules) || Finished(em)) return false;
            var p = em.GetComponentData<Person>(person);
            if (p.Profession != Profession.Combat || p.AntiTank || p.Assignment == Assignment.Training || p.Assignment == Assignment.InsideVehicle) return false;
            using var costs = new NativeList<ResourcePair>(Allocator.Temp); costs.Add(new ResourcePair(ResourceType.Gold, rules.AntiTankCost));
            if (!ResourcePayment.TryPay(em, owner, costs, out var paid)) { paid.Dispose(); return false; }
            paid.Dispose(); CommandQueue.DeactiveAllAbility(em, person); KnownTargetOrders.StopMove(em, person);
            p.Assignment = Assignment.Training; p.TrainingFor = Profession.Combat; p.EquipmentTraining = true;
            p.Remaining = rules.AntiTankSeconds; p.Facility = barracks; p.DirectOrder = true; p.Arrived = false; p.AttackMove = false;
            em.SetComponentData(person, p); return true;
        }
        public static float DamageMultiplier(EntityManager em, Entity source, Entity target)
        {
            if (!TryRules(em, out var r)) return 1;
            if (em.HasComponent<Person>(source) && em.GetComponentData<Person>(source).AntiTank && em.HasComponent<Person>(target)) return r.AntiTankToPersonMultiplier;
            bool rifle = em.HasComponent<Person>(source) && !em.GetComponentData<Person>(source).AntiTank;
            bool light = em.HasComponent<Vehicle>(source) && em.GetComponentData<Vehicle>(source).Kind == VehicleKind.Light;
            bool turret = em.HasComponent<ModernStructure>(source) && em.GetComponentData<ModernStructure>(source).Kind == Structure.Turret;
            return (rifle || light || turret) && em.HasComponent<Vehicle>(target) && em.GetComponentData<Vehicle>(target).Kind == VehicleKind.Tank ? r.RifleToTankMultiplier : 1;
        }
        public static bool Near(EntityManager em, Entity person, Entity target, float range)
        {
            float2 point = em.GetComponentData<LocalTransform>(person).Position.xz;
            float2 anchor = em.GetComponentData<LocalTransform>(target).Position.xz;
            float2 closest = em.HasComponent<BlockageData>(target)
                ? math.clamp(point, anchor + em.GetComponentData<BlockageData>(target).LocalRect.MinPoint,
                    anchor + em.GetComponentData<BlockageData>(target).LocalRect.MaxPoint) : anchor;
            return math.distancesq(point, closest) <= range * range;
        }
        public static bool PrimaryBuilder(EntityManager em, Entity person, Entity site)
        {
            if (!em.HasComponent<Person>(person)) return true;
            using var q = em.CreateEntityQuery(typeof(BuilderComponent), typeof(Person), typeof(EntityHealth));
            using var builders = q.ToEntityArray(Allocator.Temp);
            foreach (var e in builders)
                if (e.Index < person.Index && Alive(em, e))
                {
                    var b = em.GetComponentData<BuilderComponent>(e);
                    if (b.TargetConstructionSite == site && b.State == BuilderState.Building) return false;
                }
            return true;
        }
        public static bool MineSlotAvailable(EntityManager em, Entity worker, Entity node)
        {
            if (!em.HasComponent<Person>(worker) || !TryRules(em, out var rules)) return true;
            int used = 0;
            using var q = em.CreateEntityQuery(typeof(WorkerGatherData), typeof(EntityHealth));
            using var miners = q.ToEntityArray(Allocator.Temp);
            foreach (var e in miners)
            {
                if (e == worker || !Alive(em, e)) continue;
                var g = em.GetComponentData<WorkerGatherData>(e);
                if (g.TargetNode == node && g.State == WorkerGatherState.Gathering) used++;
            }
            var person = em.GetComponentData<Person>(worker);
            person.Status = used >= rules.MineSlots ? "Mo du nguoi / Mine full" : default;
            em.SetComponentData(worker, person);
            return used < rules.MineSlots;
        }
    }
}
