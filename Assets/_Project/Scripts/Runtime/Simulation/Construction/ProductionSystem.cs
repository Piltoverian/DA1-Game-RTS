using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using System.Collections.Generic;
using Unity.Burst;

[UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
[WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ServerSimulation)]
[UpdateAfter(typeof(ConstructionSystem))]
public partial struct ProductionSystem : ISystem
{
    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<PlayerBootstrapState>();
    }
    public void OnUpdate(ref SystemState state)
    {
        if (!ServerMatch.isGamePlayCanRun(ref state)) return;
        if (SystemAPI.TryGetSingleton<PlayerBootstrapState>(out var bootstrap) && bootstrap.Phase != PlayerBootstrapPhase.Ready) return;
        var em = state.EntityManager;
        List<(Entity Player, FixedString64Bytes TechID, TechEffect[] Effects)> completedResearch = null;
        foreach (var pending in SystemAPI.Query<DynamicBuffer<PlayerPendingTech>>())
        {
            for (int i = pending.Length - 1; i >= 0; i--)
            {
                if (!em.Exists(pending[i].Producer) || !em.HasComponent<ProductionData>(pending[i].Producer))
                    pending.RemoveAt(i);
            }
        }
        using (var ecb = new EntityCommandBuffer(Allocator.Temp))
        {
            using (var reservedExits = new NativeList<float3>(Allocator.Temp))
            {
        foreach (var (production, transform, owner, work, health, entity) in
            SystemAPI.Query<RefRW<ProductionData>, RefRO<LocalTransform>, RefRO<EntityOwner>, RefRO<EntityWork>, RefRO<EntityHealth>>().WithEntityAccess())
        {
            if (health.ValueRO.CurrentHP <= 0f) { ProductionJobs.CancelAll(em, entity, true); continue; }
            if (em.HasComponent<BuildingConstruction>(entity) && em.GetComponentData<BuildingConstruction>(entity).Phase != ConstructionPhase.Completed) continue;
            var queue = em.GetBuffer<ProductionQueueElement>(entity);
            production.ValueRW.ExitBlocked = false;
            if (queue.IsEmpty) continue;
            var item = queue[0];
            if (item.PlayerID != owner.ValueRO.PlayerID) { ProductionJobs.CancelAll(em, entity); continue; }
            if (PlayerContextHelper.GetPlayerContextEntity(em, item.PlayerID, out var player, out var context) != FunctionResult.Success) continue;
            item.RemainingWork = math.max(0, item.RemainingWork - math.max(0, work.ValueRO.Rate) * SystemAPI.Time.DeltaTime);
            queue[0] = item;
            if (item.RemainingWork > 0) continue;
            if (item.Kind == ProductionKind.Research)
            {
                if (!em.HasBuffer<PlayerTechnology>(player)) continue;
                if (!TechUnlockHelper.IsTechCompleted(em, player, item.TechID))
                {
                    if (!TryGetResearchEffects(em, item, out var effects)) continue;
                    completedResearch ??= new List<(Entity, FixedString64Bytes, TechEffect[])>();
                    completedResearch.Add((player, item.TechID, effects));
                }
            }
            else
            {
                Entity prefab = Entity.Null;
                if (em.HasBuffer<ProductionElement>(entity))
                {
                    foreach (var offer in em.GetBuffer<ProductionElement>(entity, true))
                    {
                        if (offer.JobID != item.JobID || offer.Kind != item.Kind) continue;
                        prefab = offer.UnitPrefab;
                        break;
                    }
                }
                if (!em.Exists(prefab) || !em.HasComponent<UnitComponent>(prefab)) { ProductionJobs.RemoveFirst(em, entity, true); continue; }
                int cost = em.GetComponentData<UnitComponent>(prefab).PopulationCost;
                if (cost > 0 && (long)context.currentPopulation + cost > context.maxPopulation) continue; // Ready: do not restart work.
                var local = em.GetComponentData<LocalTransform>(prefab);
                float3 spawnOffset = production.ValueRO.SpawnOffset;
                float3 rallyOffset = production.ValueRO.RallyOffset;
                if (production.ValueRO.OffsetsFollowModel && em.HasComponent<PostTransformMatrix>(entity))
                {
                    var model = em.GetComponentData<PostTransformMatrix>(entity).Value;
                    spawnOffset = math.transform(model, spawnOffset);
                    rallyOffset = math.transform(model, rallyOffset);
                }
                local.Position = transform.ValueRO.TransformPoint(spawnOffset);
                if (production.ValueRO.OffsetsFollowModel)
                {
                    if (!ProductionExitPlacement.TryFind(em, entity, prefab, local.Position, reservedExits, out var exit))
                    {
                        production.ValueRW.ExitBlocked = true;
                        continue; // Keep the paid, completed job in the queue until its exit is free.
                    }
                    local.Position = exit;
                }
                Entity unit = ecb.Instantiate(prefab);
                ecb.SetComponent(unit, new EntityOwner { PlayerID = item.PlayerID });
                ecb.AddComponent(unit, new PopulationAccount { PlayerID = item.PlayerID, Used = math.max(0, cost) });
                if (cost > 0) PopulationSystem.Adjust(em, item.PlayerID, cost, 0);
                ecb.SetComponent(unit, local);
                if (em.HasComponent<MoveOverride>(prefab))
                {
                    var move = em.GetComponentData<MoveOverride>(prefab);
                    move.targetPosition = transform.ValueRO.TransformPoint(rallyOffset); move.targetApplied = false;
                    ecb.SetComponent(unit, move); ecb.SetComponentEnabled<MoveOverride>(unit, true);
                }
            }
            ProductionJobs.RemoveFirst(em, entity, false);
        }
        }
        ecb.Playback(em);
        }

        if (completedResearch == null) return;
        foreach (var completion in completedResearch)
        {
            var player = completion.Player;
            if (!em.Exists(player) || !em.HasBuffer<PlayerTechnology>(player)
                || TechUnlockHelper.IsTechCompleted(em, player, completion.TechID)) continue;
            try
            {
                foreach (var effect in completion.Effects) effect.Conduct(em, player);
                if (em.Exists(player) && em.HasBuffer<PlayerTechnology>(player)
                    && !TechUnlockHelper.IsTechCompleted(em, player, completion.TechID))
                    em.GetBuffer<PlayerTechnology>(player).Add(new PlayerTechnology { ID = completion.TechID });
            }
            catch (System.Exception exception)
            {

            }
        }
        // Conduct may make structural changes. No query iteration, ECB playback or buffer references remain in use here.
    }

    private static bool TryGetResearchEffects(EntityManager em, ProductionQueueElement item, out TechEffect[] effects)
    {
        effects = null;
        if (!ProductionJobs.TryRegistry(em, out var registryEntity)) return false;
        var registry = em.GetBuffer<RegistryBlobElement>(registryEntity, true);
        var research = registry.GetBlobByID<ResearchBlob>(item.JobID, out var found);
        if (found != FunctionResult.Success || research.Value.Tech.ID != item.TechID) return false;
        ref var indices = ref research.Value.Tech.EffectIndices;
        if (indices.Length == 0) { effects = System.Array.Empty<TechEffect>(); return true; }
        if (!em.HasBuffer<RegistryTechEffectElement>(registryEntity)) return false;
        var catalog = em.GetBuffer<RegistryTechEffectElement>(registryEntity, true);
        effects = new TechEffect[indices.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            int index = indices[i];
            if (index < 0 || index >= catalog.Length) return false;
            var effect = catalog[index].Effect.Value;
            if (effect == null) return false;
            effects[i] = effect;
        }
        return true;
    }
}
