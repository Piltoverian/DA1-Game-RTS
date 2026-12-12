using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;



[MaterialProperty("_RevealHeight")]
public struct RevealHeightProperty : IComponentData
{
    public float Value;
}

[WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation | WorldSystemFilterFlags.LocalSimulation|WorldSystemFilterFlags.ClientSimulation)]
[BurstCompile]
[UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
public partial struct ConstructionSystem : ISystem
{
    [BurstCompile]
    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>();
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        var flags = state.WorldUnmanaged.Flags;
        bool client = (flags & WorldFlags.GameClient) == WorldFlags.GameClient;
        bool server = (flags & WorldFlags.GameServer) == WorldFlags.GameServer;
        // Clients render replicated progress; only local/server worlds own phase transitions.
        if (!client && !ServerMatch.isGamePlayCanRun(ref state)) return;
        EntityCommandBuffer ecb = SystemAPI
            .GetSingleton<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>()
            .CreateCommandBuffer(state.WorldUnmanaged);

        ComponentLookup<RevealHeightProperty> revealLookup =
            SystemAPI.GetComponentLookup<RevealHeightProperty>(false);

        ComponentLookup<MaterialMeshInfo> materialMeshLookup =
            SystemAPI.GetComponentLookup<MaterialMeshInfo>(true);

        ComponentLookup<Unity.Transforms.LocalTransform> transformLookup =
            SystemAPI.GetComponentLookup<Unity.Transforms.LocalTransform>(true);
        var modelLookup = SystemAPI.GetComponentLookup<Unity.Transforms.PostTransformMatrix>(true);
        var boundsLookup = SystemAPI.GetComponentLookup<ConstructionVisualBounds>(true);

        BufferLookup<LinkedEntityGroup> linkedEntityLookup =
            SystemAPI.GetBufferLookup<LinkedEntityGroup>(true);

        foreach (var (building, buildingState, entity) in
                 SystemAPI.Query<RefRO<BuildingComponent>, RefRW<BuildingConstruction>>()
                     .WithEntityAccess())
        {
            float totalWork = building.ValueRO.WorkLoad;
            if (!math.isfinite(totalWork) || totalWork <= 0f || buildingState.ValueRO.Phase == ConstructionPhase.Destroyed)
                continue;
            float progress = math.saturate(buildingState.ValueRO.CompletedWork / totalWork);
            float baseHeight = transformLookup.HasComponent(entity) ? transformLookup[entity].Position.y : 0f;
            float revealValue = baseHeight + math.lerp(-10f, 10f, progress);
            if (!server)
            {
                if (boundsLookup.HasComponent(entity))
                {
                    float4x4 modelToWorld = transformLookup.HasComponent(entity) ? transformLookup[entity].ToMatrix() : float4x4.identity;
                    if (modelLookup.HasComponent(entity)) modelToWorld = math.mul(modelToWorld, modelLookup[entity].Value);
                    revealValue = ConstructionRevealMath.Height(boundsLookup[entity], modelToWorld, progress);
                }

                SetRevealHeight(entity, revealValue, ref revealLookup, ecb);

                if (linkedEntityLookup.HasBuffer(entity))
                {
                    DynamicBuffer<LinkedEntityGroup> linkedEntities = linkedEntityLookup[entity];

                    for (int i = 0; i < linkedEntities.Length; i++)
                    {
                        Entity linkedEntity = linkedEntities[i].Value;
                        if (linkedEntity == entity) continue;
                        if (!materialMeshLookup.HasComponent(linkedEntity)) continue;

                        SetRevealHeight(linkedEntity, revealValue, ref revealLookup, ecb);
                    }
                }
            }

            if (client) continue;
            if (progress >= 1f - 0.000001f)
            {
                if (buildingState.ValueRO.Phase != ConstructionPhase.Completed)
                {
                    buildingState.ValueRW.Phase = ConstructionPhase.Completed;
                }


            }
            else if (progress > 0f)
            {
                if (buildingState.ValueRO.Phase != ConstructionPhase.UnderConstruction)
                {
                    buildingState.ValueRW.Phase = ConstructionPhase.UnderConstruction;
                }
            }
            else
            {
                if (buildingState.ValueRO.Phase != ConstructionPhase.Planned)
                {
                    buildingState.ValueRW.Phase = ConstructionPhase.Planned;
                }
            }
        }
    }

    private static void SetRevealHeight(
        Entity entity,
        float value,
        ref ComponentLookup<RevealHeightProperty> revealLookup,
        EntityCommandBuffer ecb)
    {
        if (revealLookup.HasComponent(entity))
        {
            revealLookup[entity] = new RevealHeightProperty { Value = value };
        }
        else
        {
            ecb.AddComponent(entity, new RevealHeightProperty { Value = value });
        }
    }
}
