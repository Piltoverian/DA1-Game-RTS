using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace ModernWarfare
{
    // Rule-based opponent. Enemy targets require current observation; scouting uses public map cells.
    public sealed class ModernOpponent
    {
        float nextRecruit, nextBuild;
        public void Tick(EntityManager em, int player, float elapsed)
        {
            using var q = em.CreateEntityQuery(typeof(Person), typeof(EntityOwner), typeof(EntityHealth));
            using var people = q.ToEntityArray(Allocator.Temp);
            using var nodeQ = em.CreateEntityQuery(typeof(ResourceNodeData), typeof(LocalTransform));
            using var nodes = nodeQ.ToEntityArray(Allocator.Temp);
            using var structureQ = em.CreateEntityQuery(typeof(ModernStructure), typeof(EntityOwner));
            using var structures = structureQ.ToEntityArray(Allocator.Temp);
            Entity barracks = Entity.Null, lab = Entity.Null, workshop = Entity.Null, home = Entity.Null, tent = Entity.Null;
            bool labExists = false, workshopExists = false, tentExists = false;
            int combat = 0, researchers = 0, medics = 0;
            foreach (var e in structures)
                if (em.GetComponentData<EntityOwner>(e).PlayerID == player && ModernRules.Alive(em, e))
                {
                    var kind = em.GetComponentData<ModernStructure>(e).Kind;
                    if (kind == Structure.Laboratory) labExists = true;
                    if (kind == Structure.Workshop) workshopExists = true;
                    if (kind == Structure.Tent) tentExists = true;
                    if (!ModernRules.Completed(em, e)) continue;
                    if (kind == Structure.Barracks) barracks = e;
                    if (kind == Structure.Laboratory) lab = e;
                    if (kind == Structure.Workshop) workshop = e;
                    if (kind == Structure.Headquarters) home = e;
                    if (kind == Structure.Tent) tent = e;
                }
            if (home == Entity.Null) return;
            float3 centerPoint = float3.zero;
            using (var gridQuery = em.CreateEntityQuery(typeof(GridComponent)))
                if (gridQuery.CalculateEntityCount() == 1)
                { var map = gridQuery.GetSingleton<GridComponent>(); centerPoint = map.origin + new float3(map.width * map.cellsize * .5f, 0, map.height * map.cellsize * .5f); }
            var forward = math.normalizesafe(centerPoint - em.GetComponentData<LocalTransform>(home).Position, new float3(1, 0, 0)); forward.y = 0;
            var side = new float3(-forward.z, 0, forward.x);
            ResearchProgress technology = default;
            if (PlayerContextHelper.GetPlayerContextEntity(em, player, out var context, out _) == FunctionResult.Success && em.HasComponent<ResearchProgress>(context))
                technology = em.GetComponentData<ResearchProgress>(context);
            foreach (var e in people)
                if (em.GetComponentData<EntityOwner>(e).PlayerID == player && ModernRules.Alive(em, e))
                {
                    var p = em.GetComponentData<Person>(e);
                    if (p.Profession == Profession.Research || p.Assignment == Assignment.Training && p.TrainingFor == Profession.Research) researchers++;
                    if (p.Profession == Profession.Medic || p.Assignment == Assignment.Training && p.TrainingFor == Profession.Medic) medics++;
                    if (p.Profession == Profession.Combat && (p.Assignment == Assignment.Idle || p.Assignment == Assignment.DirectOrder)
                        || p.Assignment == Assignment.Training && p.TrainingFor == Profession.Combat) combat++;
                }
            int miners = 0; Entity builder = Entity.Null;
            using var vehicleQ = em.CreateEntityQuery(typeof(Vehicle), typeof(EntityOwner), typeof(LocalTransform));
            using var vehicles = vehicleQ.ToEntityArray(Allocator.Temp);
            int ownedBodies = 0; bool crewReady = false;
            foreach (var vehicle in vehicles)
                if (em.GetComponentData<EntityOwner>(vehicle).PlayerID == player && ModernRules.Alive(em, vehicle))
                { ownedBodies++; crewReady |= Vehicles.Occupants(em, vehicle, false) >= Vehicles.Seats(em, vehicle); }
            int reserve = !labExists ? 250 : !technology.Basic ? technology.Active == Technology.BasicMechanization ? 300 : 150
                : !workshopExists ? 300 : ownedBodies == 0 ? 180 : !technology.Heavy && technology.Active != Technology.HeavyMechanization ? 350 : 0;
            bool needsBuilding = !labExists || technology.Basic && !workshopExists
                || workshop != Entity.Null && !Vehicles.Mechanized(em, player) && !tentExists;
            foreach (var e in people)
                if (em.GetComponentData<EntityOwner>(e).PlayerID == player && ModernRules.Alive(em, e)
                    && em.IsComponentEnabled<WorkerGatherData>(e) && em.GetComponentData<WorkerGatherData>(e).State != WorkerGatherState.Idle) miners++;
            if (needsBuilding && elapsed >= nextBuild && CanSpend(em, player, !labExists ? 250 : !workshopExists ? 300 : 120, 0))
                foreach (var e in people)
                {
                    var p = em.GetComponentData<Person>(e);
                    if (em.GetComponentData<EntityOwner>(e).PlayerID != player || !ModernRules.Alive(em, e)
                        || p.Profession != Profession.Recruit || p.Assignment == Assignment.Training
                        || em.IsComponentEnabled<BuilderComponent>(e)) continue;
                    if (em.IsComponentEnabled<WorkerGatherData>(e)) miners--;
                    CommandQueue.DeactiveAllAbility(em, e); KnownTargetOrders.StopMove(em, e); builder = e; break;
                }
            foreach (var e in people)
            {
                if (e == builder) continue;
                if (em.GetComponentData<EntityOwner>(e).PlayerID != player || !ModernRules.Alive(em, e)) continue;
                var p = em.GetComponentData<Person>(e);
                if (p.Assignment == Assignment.Training || p.Assignment == Assignment.Working || p.Assignment == Assignment.Boarding || p.Assignment == Assignment.Exiting) continue;
                if (em.HasComponent<BuilderComponent>(e) && em.IsComponentEnabled<BuilderComponent>(e)) continue;
                if (p.Profession == Profession.Research)
                { if (lab != Entity.Null) Staffing.Assign(em, player, e, lab, false); continue; }
                if (p.Profession == Profession.Recruit)
                {
                    if (em.IsComponentEnabled<WorkerGatherData>(e) && em.GetComponentData<WorkerGatherData>(e).State != WorkerGatherState.Idle) continue;
                    if (miners < 6)
                    {
                        Entity nearest = Entity.Null; float distance = float.MaxValue;
                        foreach (var node in nodes)
                        {
                            if (em.GetComponentData<ResourceNodeData>(node).Amount <= 0 || !FogOrderRules.IsVisible(em, player, node)) continue;
                            float d = math.distancesq(em.GetComponentData<LocalTransform>(e).Position, em.GetComponentData<LocalTransform>(node).Position);
                            if (d < distance) { nearest = node; distance = d; }
                        }
                        if (nearest != Entity.Null) { CommandDataHelper.AddCommandToQueue(em, player, e, CommandType.TargetTo, targetEntity: nearest); miners++; continue; }
                        if (!em.IsComponentEnabled<MoveOverride>(e))
                        {
                            float angle = e.Index * 2.39996f + elapsed * .03f;
                            CommandDataHelper.AddCommandToQueue(em, player, e, CommandType.Move,
                                position: em.GetComponentData<LocalTransform>(home).Position + new float3(math.cos(angle), 0, math.sin(angle)) * (12 + elapsed % 20));
                        }
                        miners++; continue;
                    }
                    if (builder == Entity.Null && (!labExists || technology.Basic && !workshopExists
                        || workshop != Entity.Null && !Vehicles.Mechanized(em, player) && !tentExists)) { builder = e; continue; }
                    if (labExists && researchers < 2 && barracks != Entity.Null && ModernRules.Train(em, player, e, barracks, Profession.Research)) { researchers++; continue; }
                    if (combat >= 6 && medics < 1 && barracks != Entity.Null && CanSpend(em, player, 25, reserve) && ModernRules.Train(em, player, e, barracks, Profession.Medic)) { medics++; continue; }
                    if (combat < 10 && barracks != Entity.Null && CanSpend(em, player, 25, reserve) && ModernRules.Train(em, player, e, barracks, Profession.Combat)) { combat++; continue; }
                }
                if (p.Profession == Profession.Combat && combat >= 4)
                {
                    bool available = p.Assignment == Assignment.Idle || p.Assignment == Assignment.DirectOrder
                        && (!em.HasComponent<Target>(e) || em.GetComponentData<Target>(e).targetEntity == Entity.Null);
                    if (available && workshop != Entity.Null && Staffing.Count(em, workshop, false) < 1
                        && Staffing.Assign(em, player, e, workshop, false)) continue;
                    if (available && tent != Entity.Null && Staffing.Count(em, tent, false) < 1
                        && Staffing.Assign(em, player, e, tent, false)) continue;
                    bool boarding = false;
                    if (available)
                        foreach (var vehicle in vehicles)
                            if (em.GetComponentData<EntityOwner>(vehicle).PlayerID == player && ModernRules.Alive(em, vehicle)
                                && Vehicles.Occupants(em, vehicle, true) < Vehicles.Seats(em, vehicle) && Vehicles.Board(em, player, e, vehicle))
                            { boarding = true; break; }
                    if (boarding) continue;
                    // Defend at home while developing the first crewed vehicle.
                    if (!crewReady && elapsed < 900)
                    {
                        if (!em.IsComponentEnabled<MoveOverride>(e))
                        {
                            var rally = em.GetComponentData<LocalTransform>(home).Position + forward * (30 + e.Index % 3 * 3)
                                + side * ((e.Index % 5 - 2) * 4);
                            if (math.distancesq(em.GetComponentData<LocalTransform>(e).Position, rally) > 4)
                                CommandDataHelper.AddCommandToQueue(em, player, e, CommandType.Move, position: rally);
                        }
                        continue;
                    }
                    if (em.GetComponentData<EntityHealth>(e).CurrentHP < 30)
                    { CommandDataHelper.AddCommandToQueue(em, player, e, CommandType.Move, position: em.GetComponentData<LocalTransform>(home).Position + new float3(5, 0, 5)); continue; }
                    var target = VisibleEnemy(em, player);
                    if (target != Entity.Null) CommandDataHelper.AddCommandToQueue(em, player, e, CommandType.TargetTo, targetEntity: target);
                    else if (!em.IsComponentEnabled<MoveOverride>(e))
                    {
                        using var gridQ = em.CreateEntityQuery(typeof(GridComponent));
                        if (gridQ.CalculateEntityCount() != 1) continue;
                        var grid = gridQ.GetSingleton<GridComponent>();
                        int sample = (int)(elapsed / 14) + e.Index;
                        int2 cell = new int2(8 + sample * 37 % math.max(1, grid.width - 16), 8 + sample * 53 % math.max(1, grid.height - 16));
                        CommandDataHelper.AddCommandToQueue(em, player, e, CommandType.Move, position: GridHelper.GridToWorld(cell, grid));
                    }
                }
            }
            if (lab != Entity.Null && technology.Active == Technology.None)
            {
                if (!technology.Basic) Staffing.StartResearch(em, player, Technology.BasicMechanization);
                else if (!technology.Heavy && workshop != Entity.Null && ownedBodies > 0) Staffing.StartResearch(em, player, Technology.HeavyMechanization);
                else if (technology.Heavy && Vehicles.Mechanized(em, player) && !technology.Recovery) Staffing.StartResearch(em, player, Technology.Recovery);
            }
            if (builder != Entity.Null && elapsed >= nextBuild)
            {
                nextBuild = elapsed + 12;
                var id = !labExists ? "mw.laboratory" : !workshopExists ? "mw.workshop" : "mw.tent";
                var prefab = SkirmishOpponent.FindBuildingPrefab(em, id);
                if (prefab != Entity.Null && SkirmishOpponent.TryBuildPosition(em, prefab, home, out var point))
                    CommandDataHelper.AddPlanBuildToQueue(em, player, new[] { builder }, prefab, point);
            }
            int bodies = 0;
            foreach (var vehicle in vehicles)
            {
                if (em.GetComponentData<EntityOwner>(vehicle).PlayerID != player || !ModernRules.Alive(em, vehicle)) continue; bodies++;
                if (Vehicles.Occupants(em, vehicle, false) == 0) continue;
                var target = VisibleEnemy(em, player);
                if (target != Entity.Null) CommandDataHelper.AddCommandToQueue(em, player, vehicle, CommandType.TargetTo, targetEntity: target);
                else if (!em.IsComponentEnabled<MoveOverride>(vehicle))
                {
                    using var gridQuery = em.CreateEntityQuery(typeof(GridComponent));
                    if (gridQuery.CalculateEntityCount() == 1) CommandDataHelper.AddCommandToQueue(em, player, vehicle, CommandType.Move,
                        position: GridHelper.GridToWorld(new int2(gridQuery.GetSingleton<GridComponent>().width / 2, gridQuery.GetSingleton<GridComponent>().height / 2), gridQuery.GetSingleton<GridComponent>()));
                }
            }
            if (workshop != Entity.Null && bodies < 3 && (technology.Heavy || bodies == 0)
                && (bodies == 0 || CanSpend(em, player, technology.Heavy ? 450 : 180, reserve)) && em.GetBuffer<VehicleJob>(workshop).Length == 0)
                Vehicles.Queue(em, player, workshop, technology.Heavy ? VehicleKind.Tank : VehicleKind.Light);
            if (barracks != Entity.Null && elapsed >= nextRecruit && ModernRules.ReservedPopulation(em, player) < 24 && CanSpend(em, player, 50, reserve))
            {
                nextRecruit = elapsed + 15;
                var offers = em.GetBuffer<ProductionElement>(barracks);
                if (em.GetBuffer<ProductionQueueElement>(barracks).Length < 2 && offers.Length > 0)
                    CommandDataHelper.AddCommandToQueue(em, player, barracks, CommandType.Progression, progression: offers[0].JobReference);
            }
        }
        static bool CanSpend(EntityManager em, int player, float cost, float reserve)
            => PlayerContextHelper.GetPlayerResourceByType(em, player, ResourceType.Gold, out float balance) == FunctionResult.Success && balance >= cost + reserve;

        static Entity VisibleEnemy(EntityManager em, int player)
        {
            using var q = em.CreateEntityQuery(typeof(EntityOwner), typeof(EntityHealth), typeof(LocalTransform));
            using var all = q.ToEntityArray(Allocator.Temp);
            Entity target = Entity.Null;
            foreach (var e in all)
            {
                if (PlayerContextHelper.AreAllies(em, player, em.GetComponentData<EntityOwner>(e).PlayerID)
                    || !ModernRules.Alive(em, e) || !FogOrderRules.IsVisible(em, player, e)) continue;
                if (em.HasComponent<MainBaseTag>(e)) return e;
                target = e;
            }
            return target;
        }
    }
}
