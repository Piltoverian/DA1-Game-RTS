using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using Unity.NetCode;

public enum CommandType
{
    Move,
    TargetTo,
    Progression,
    Build,
    PlanBuild
}

public struct CommandQueueElement : IBufferElementData
{
    public int PlayerId;
    public CommandType Type;
    public GameBlobReference Progression;
    public Entity sourceEntity;
    public Entity targetEntity;
    public Entity SourcesEntity;
    public Vector3 position;
    public GridRect gridRect;
    public FogKnownTarget KnownTarget;
    public Entity BuildOrder;
    public bool IsAllocation;
}

public struct CommandQueueComponent : IComponentData
{
}

public static class CommandDataHelper
{
    // Snapshot selection now; processing must not read a later UI selection.
    public static void AddPlanBuildToQueue(EntityManager em, int playerId,
        System.Collections.Generic.IReadOnlyList<Entity> sources, Entity prefab, Vector3 position, Entity buildOrder = default)
    {
        if (em.World.IsClient())
        {
            GameplayCommandNetwork.SendPlacement(em, sources, prefab, position);
            return;
        }
        using var query = em.CreateEntityQuery(typeof(CommandQueueComponent));
        var queue = query.GetSingletonEntity();
        var payload = em.CreateEntity();
        var buffer = em.AddBuffer<PlaceBuildingWorkerElement>(payload);
        foreach (var source in sources)
            buffer.Add(new PlaceBuildingWorkerElement { WorkerEntity = source });
        em.GetBuffer<CommandQueueElement>(queue).Add(new CommandQueueElement
        {
            PlayerId = playerId, Type = CommandType.PlanBuild, targetEntity = prefab,
            position = position, SourcesEntity = payload, BuildOrder = buildOrder
        });
    }

    public static void AddCommandToQueue(
        EntityManager entityManager,
        int playerId,
        Entity sourceEntity,
        CommandType type,
        GameBlobReference progression = default,
        Entity targetEntity = default,
        Vector3 position = default,
        GridRect gridRect = default,
        FogKnownTarget knownTarget = default,
        Entity buildOrder = default)
    {
        if (entityManager.World.IsClient())
        {
            GameplayCommandNetwork.Send(entityManager, sourceEntity, type, progression, targetEntity, position);
            return;
        }
        using var query = entityManager.CreateEntityQuery(ComponentType.ReadOnly<CommandQueueComponent>());
        var commandQueueEntity = query.GetSingletonEntity();
        var commandBuffer = entityManager.GetBuffer<CommandQueueElement>(commandQueueEntity);
        commandBuffer.Add(new CommandQueueElement
        {
            PlayerId = playerId,
            Type = type,
            Progression = progression,
            sourceEntity = sourceEntity,
            targetEntity = targetEntity,
            position = position,
            gridRect = gridRect,
            KnownTarget = knownTarget,
            BuildOrder = buildOrder,
        });
    }

    public static void CancelBuilding(EntityManager em, int playerId, Entity building)
    {
        if (em.World.IsClient())
        {
            GameplayCommandNetwork.Send(em, building, CommandType.Build, default, Entity.Null, default, true);
            return;
        }
        var request = em.CreateEntity();
        em.AddComponentData(request, new CancelBuildingRequest { BuildingEntity = building, PlayerId = playerId });
    }
}

[UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
[WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ServerSimulation)]
partial struct CommandQueue : ISystem
{
    private enum TargetAction { Gather, Attack, Build }

    [BurstCompile]
    public void OnCreate(ref SystemState state)
    {
        if (SystemAPI.HasSingleton<CommandQueueComponent>())
        {
            return;
        }
        var e = state.EntityManager.CreateSingleton<CommandQueueComponent>();
        state.EntityManager.AddBuffer<CommandQueueElement>(e);
    }

    public void OnUpdate(ref SystemState state)
    {
        if (!ServerMatch.isGamePlayCanRun(ref state)) return;
        if (SystemAPI.TryGetSingleton<PlayerBootstrapState>(out var bootstrap) && bootstrap.Phase != PlayerBootstrapPhase.Ready) return;
        var e = SystemAPI.GetSingletonEntity<CommandQueueComponent>();
        // Placement and production can perform structural changes; do not retain a buffer across them.
        using var commands = state.EntityManager.GetBuffer<CommandQueueElement>(e).ToNativeArray(Allocator.Temp);
        state.EntityManager.GetBuffer<CommandQueueElement>(e).Clear();

        foreach (var command in commands)
        {
            ProcessCommand(ref state, command);
        }

    }

    private static void ProcessCommand(ref SystemState state, CommandQueueElement command)
    {
        if (command.BuildOrder != Entity.Null && command.Type != CommandType.PlanBuild
            && !NetworkBuildOrders.Current(state.EntityManager, command.sourceEntity, command.BuildOrder)) return;
        if (command.Type == CommandType.PlanBuild)
        {
            HandlePlanBuild(ref state, command);
            return;
        }
        if (!CommandAuthority.CanControl(state.EntityManager, command.PlayerId, command.sourceEntity))
            return;

        TargetAction targetAction = default;
        if (command.Type == CommandType.TargetTo
            ? !TryResolveTargetAction(state.EntityManager, command, out targetAction)
            : !IsValidSourceEntity(state.EntityManager, command)) return;

        if (!ModernWarfare.ModernRules.AllowCommand(state.EntityManager, command)) return;

        if (command.Type == CommandType.Build)
        {
            HandleBuild(ref state, command);
            return;
        }

        if (command.Type == CommandType.Progression)
        {
            HandleProgression(ref state, command);
            return;
        }

        DeactiveAllAbility(state.EntityManager, command.sourceEntity);

        switch (command.Type)
        {
            case CommandType.Move:
                HandleMove(ref state, command);
                break;
            case CommandType.TargetTo:
                switch (targetAction)
                {
                    case TargetAction.Gather: HandleGather(ref state, command); break;
                    case TargetAction.Attack: HandleAttack(ref state, command); break;
                    case TargetAction.Build: HandleBuild(ref state, command); break;
                }
                break;
        }
    }

    private static void HandlePlanBuild(ref SystemState state, CommandQueueElement command)
    {
        var em = state.EntityManager;
        var payload = command.SourcesEntity;
        if (payload == Entity.Null || !em.Exists(payload)) return;
        try
        {
        if (command.BuildOrder != Entity.Null)
        {
            if (em.HasBuffer<PlaceBuildingWorkerElement>(payload))
            {
                using var members = em.GetBuffer<PlaceBuildingWorkerElement>(payload).ToNativeArray(Allocator.Temp);
                foreach (var member in members)
                    NetworkBuildOrders.Route(em, command.BuildOrder, member.WorkerEntity);
            }
            return;
        }
        if (command.PlayerId < 0 || !em.HasBuffer<PlaceBuildingWorkerElement>(payload)
            || !em.Exists(command.targetEntity) || !em.HasComponent<Prefab>(command.targetEntity)
            || !em.HasComponent<BuildingComponent>(command.targetEntity)
            || !math.all(math.isfinite((float3)command.position))) return;
        var id = em.GetComponentData<BuildingComponent>(command.targetEntity).DefinitionID;
        using var workers = new NativeList<Entity>(Allocator.Temp);
        foreach (var source in em.GetBuffer<PlaceBuildingWorkerElement>(payload))
        {
            var worker = source.WorkerEntity;
            if (!ModernWarfare.ModernRules.IsRecruit(em, worker)) continue;
            if (!CommandAuthority.CanControl(em, command.PlayerId, worker)
                || !em.HasComponent<BuilderComponent>(worker) || !em.HasComponent<MoveOverride>(worker)
                || !em.HasBuffer<BuildOffer>(worker)
                || (em.HasComponent<EntityHealth>(worker) && em.GetComponentData<EntityHealth>(worker).CurrentHP <= 0)) continue;
            bool allowed = false;
            foreach (var offer in em.GetBuffer<BuildOffer>(worker)) if (offer.DefinitionID == id) allowed = true;
            bool duplicate = false;
            foreach (var added in workers) if (added == worker) duplicate = true;
            if (allowed && !duplicate) workers.Add(worker);
        }
        if (workers.Length == 0) return;
        if (FogOrderRules.HasFog(em) && FogOrderRules.TryGrid(em, out _, out var grid)
            && em.HasComponent<BlockageData>(command.targetEntity)
            && PlayerSpawnPlacement.TryFootprint(grid, command.position,
                em.GetComponentData<BlockageData>(command.targetEntity).LocalRect, out var min, out var max)
            && !FogOrderRules.CellsVisible(em, command.PlayerId, min, max, true))
        {
            foreach (var worker in workers)
                BuilderSystem.EnqueuePlan(em, worker, command.targetEntity, command.position);
            return;
        }
        Entity reqEntity = em.CreateEntity();
        em.AddComponentData(reqEntity, new PlaceBuildingRequest
        {
            PlayerId = command.PlayerId,
            PrefabEntity = command.targetEntity,
            Position = command.position,
        });

        DynamicBuffer<PlaceBuildingWorkerElement> workerBuffer = em.AddBuffer<PlaceBuildingWorkerElement>(reqEntity);
        foreach (var worker in workers)
            workerBuffer.Add(new PlaceBuildingWorkerElement { WorkerEntity = worker });
        }
        finally { em.DestroyEntity(payload); }
    }

    private static bool IsValidSourceEntity(EntityManager entityManager, CommandQueueElement command)
    {
        if (command.sourceEntity == Entity.Null)
        {
            return false;
        }
        switch (command.Type)
        {
            case CommandType.Move:
                return entityManager.HasComponent<MoveOverride>(command.sourceEntity);

            case CommandType.Progression:
                return entityManager.HasComponent<ProductionData>(command.sourceEntity);

            case CommandType.Build:
                return entityManager.HasComponent<BuilderComponent>(command.sourceEntity) ||
                       entityManager.HasComponent<WorkerTag>(command.sourceEntity) ||
                       entityManager.HasComponent<ProductionData>(command.sourceEntity);

            default:
                return false;
        }
    }

    private static bool TryResolveTargetAction(EntityManager entityManager, CommandQueueElement command, out TargetAction action)
    {
        action = default;
        if (command.KnownTarget.HasValue && command.KnownTarget.Kind == FogRenderKind.Resource
            && entityManager.HasComponent<WorkerGatherData>(command.sourceEntity))
        {
            action = TargetAction.Gather;
            return true;
        }
        if (command.KnownTarget.HasValue && command.KnownTarget.Kind == FogRenderKind.Building
            && entityManager.HasComponent<BuilderComponent>(command.sourceEntity))
        {
            action = TargetAction.Build;
            return true;
        }
        if (command.targetEntity == Entity.Null || !entityManager.Exists(command.targetEntity))
        {
            return false;
        }

        // A raw entity reference is not a remembered observation. Reject stale or
        // undiscovered targets before clearing the source's current abilities.
        if (!FogOrderRules.IsVisible(entityManager, command.PlayerId, command.targetEntity)) return false;

        bool canGather =
            entityManager.HasComponent<WorkerGatherData>(command.sourceEntity) &&
            entityManager.HasComponent<ResourceNodeTag>(command.targetEntity);

        bool canAttack =
            entityManager.HasComponent<ShootAttack>(command.sourceEntity) &&
            entityManager.HasComponent<EntityHealth>(command.targetEntity);

        bool canBuild =
            entityManager.HasComponent<BuilderComponent>(command.sourceEntity) &&
            BuildingHelper.CanBuildOrRepair(entityManager, command.targetEntity);

        bool hasMovement = entityManager.HasComponent<MoveOverride>(command.sourceEntity);
        if (!canBuild && !(hasMovement && (canGather
            || (canAttack && entityManager.HasComponent<Target>(command.sourceEntity))))) return false;

        if (canBuild && EntityCapabilities.CanBuild(entityManager, command.sourceEntity, command.targetEntity))
            action = TargetAction.Build;
        else if (canGather) action = TargetAction.Gather;
        else if (canAttack) action = TargetAction.Attack;
        else action = TargetAction.Build;
        return true;
    }

    private static void HandleMove(ref SystemState state, CommandQueueElement command)
    {
        if (state.EntityManager.HasComponent<MoveOverride>(command.sourceEntity))
        {
            var moveOverrideData = state.EntityManager.GetComponentData<MoveOverride>(command.sourceEntity);
            moveOverrideData.targetPosition = command.position;
            moveOverrideData.targetApplied = false;
            state.EntityManager.SetComponentData(command.sourceEntity, moveOverrideData);
            state.EntityManager.SetComponentEnabled<MoveOverride>(command.sourceEntity, true);
        }

        if (state.EntityManager.HasComponent<TargetCache>(command.sourceEntity))
        {
            var targetCache = state.EntityManager.GetComponentData<TargetCache>(command.sourceEntity);
            targetCache.targetEntity = Entity.Null;
            targetCache.lastTargetPosition = command.position;
            state.EntityManager.SetComponentData(command.sourceEntity, targetCache);
        }
    }

    private static void HandleProgression(ref SystemState state, CommandQueueElement command)
    {
        if (!state.EntityManager.HasComponent<ProductionData>(command.sourceEntity))
        {
            return;
        }

        ProductionJobs.Enqueue(
            state.EntityManager,
            command.sourceEntity,
            command.Progression,
            command.PlayerId
        );
    }

    private static void HandleBuild(ref SystemState state, CommandQueueElement command)
    {
        var em = state.EntityManager;
        if (!em.HasComponent<BuilderComponent>(command.sourceEntity))
        {
            return;
        }

        bool remembered = command.KnownTarget.HasValue && command.KnownTarget.Kind == FogRenderKind.Building
            && !FogOrderRules.IsVisible(em, command.PlayerId, command.targetEntity);
        if (!remembered && !FogOrderRules.IsVisible(em, command.PlayerId, command.targetEntity))
        { DeactiveAllAbility(em, command.sourceEntity); HandleMove(ref state, command); return; }
        if (!remembered && (command.targetEntity == Entity.Null || !em.Exists(command.targetEntity) || em.HasComponent<Prefab>(command.targetEntity)))
        {
            return;
        }

        if (!remembered && (!EntityCapabilities.CanBuild(em, command.sourceEntity, command.targetEntity) || !BuildingHelper.CanBuildOrRepair(em, command.targetEntity)))
            return;

        var builder = em.GetComponentData<BuilderComponent>(command.sourceEntity);
        if (command.Type == CommandType.Build &&
            em.IsComponentEnabled<BuilderComponent>(command.sourceEntity) &&
            builder.State != BuilderState.Idle && !builder.RepairOnly && !builder.WaitingForPlacement &&
            em.HasBuffer<BuilderQueueElement>(command.sourceEntity))
        {
            if (builder.TargetConstructionSite == command.targetEntity)
                return;
            var pending = em.GetBuffer<BuilderQueueElement>(command.sourceEntity);
            for (int i = 0; i < pending.Length; i++)
                if (pending[i].BuildingEntity == command.targetEntity)
                    return;
            pending.Add(new BuilderQueueElement { BuildingEntity = command.targetEntity, KnownTarget = command.KnownTarget });
            return;
        }

        if (!builder.WaitingForPlacement) DeactiveAllAbility(em, command.sourceEntity);
        builder = em.GetComponentData<BuilderComponent>(command.sourceEntity);
        builder.TargetConstructionSite = command.targetEntity;
        builder.PlannedPrefab = Entity.Null;
        builder.WaitingForPlacement = false;
        builder.RepairOnly = command.Type == CommandType.TargetTo;
        builder.KnownTarget = command.KnownTarget;
        builder.FogApproachRequested = false;
        builder.State = BuilderState.GoingToSite;
        em.SetComponentData(command.sourceEntity, builder);
        em.SetComponentEnabled<BuilderComponent>(command.sourceEntity, true);

        if (em.HasComponent<TargetCache>(command.sourceEntity))
        {
            var targetCache = em.GetComponentData<TargetCache>(command.sourceEntity);
            targetCache.targetEntity = command.targetEntity;
            if (remembered) targetCache.lastTargetPosition = command.KnownTarget.Position;
            else if (em.HasComponent<LocalTransform>(command.targetEntity))
            {
                targetCache.lastTargetPosition = em.GetComponentData<LocalTransform>(command.targetEntity).Position;
            }
            em.SetComponentData(command.sourceEntity, targetCache);
        }
    }

    private static void HandleAttack(ref SystemState state, CommandQueueElement command)
    {
        var em = state.EntityManager;
        bool enemy = em.HasComponent<EntityOwner>(command.targetEntity)
            && em.GetComponentData<EntityOwner>(command.targetEntity).PlayerID != command.PlayerId;
        using (var contexts = em.CreateEntityQuery(typeof(PlayerContext)))
        using (var players = contexts.ToComponentDataArray<PlayerContext>(Allocator.Temp))
            if (enemy && PlayerContextHelper.AreAllies(players, command.PlayerId,
                em.GetComponentData<EntityOwner>(command.targetEntity).PlayerID)) enemy = false;
        if (!enemy || !FogOrderRules.IsVisible(em, command.PlayerId, command.targetEntity))
        {
            if (em.HasComponent<Target>(command.sourceEntity)) em.SetComponentData(command.sourceEntity, new Target());
            HandleMove(ref state, command);
            return;
        }

        if (em.HasComponent<ShootAttack>(command.sourceEntity))
        {
            em.SetComponentEnabled<ShootAttack>(command.sourceEntity, true);
        }

        if (em.HasComponent<Target>(command.sourceEntity))
        {
            var targetData = new Target
            {
                targetEntity = command.targetEntity,
                lastSeenEntity = command.targetEntity,
                lastSeenPosition = em.GetComponentData<LocalTransform>(command.targetEntity).Position
            };
            em.SetComponentData(command.sourceEntity, targetData);
        }

        if (em.HasComponent<TargetCache>(command.sourceEntity))
        {
            var targetCache = em.GetComponentData<TargetCache>(command.sourceEntity);
            targetCache.targetEntity = command.targetEntity;
            if (em.HasComponent<Unity.Transforms.LocalTransform>(command.targetEntity))
            {
                targetCache.lastTargetPosition = em.GetComponentData<Unity.Transforms.LocalTransform>(command.targetEntity).Position;
            }
            em.SetComponentData(command.sourceEntity, targetCache);
        }
    }

    private static void HandleGather(ref SystemState state, CommandQueueElement command)
    {
        var gatherData = state.EntityManager.GetComponentData<WorkerGatherData>(command.sourceEntity);
        bool remembered = command.KnownTarget.HasValue &&
            !FogOrderRules.IsVisible(state.EntityManager, command.PlayerId, command.targetEntity);
        if (!remembered && !FogOrderRules.IsVisible(state.EntityManager, command.PlayerId, command.targetEntity))
        { HandleMove(ref state, command); return; }
        var resourceType = remembered ? command.KnownTarget.ResourceType
            : state.EntityManager.GetComponentData<ResourceNodeData>(command.targetEntity).Type;

        if (gatherData.CurrentResourceType != resourceType)
        {
            gatherData.CarryAmount = 0;
            gatherData.CurrentResourceType = resourceType;
        }

        gatherData.TargetNode = command.targetEntity;
        gatherData.KnownTarget = command.KnownTarget;
        gatherData.TargetDepot = Entity.Null;
        gatherData.GatherTimer = 0f;
        gatherData.State = WorkerGatherState.GoingToNode;
        state.EntityManager.SetComponentData(command.sourceEntity, gatherData);
        state.EntityManager.SetComponentEnabled<WorkerGatherData>(command.sourceEntity, true);
        if (remembered) KnownTargetOrders.BeginTravel(state.EntityManager, command.sourceEntity, command.PlayerId, command.KnownTarget);

        if (state.EntityManager.HasComponent<TargetCache>(command.sourceEntity))
        {
            var targetCache = state.EntityManager.GetComponentData<TargetCache>(command.sourceEntity);
            targetCache.targetEntity = command.targetEntity;
            if (remembered) targetCache.lastTargetPosition = command.KnownTarget.Position;
            else if (state.EntityManager.HasComponent<Unity.Transforms.LocalTransform>(command.targetEntity))
            {
                float3 rawPos = state.EntityManager.GetComponentData<Unity.Transforms.LocalTransform>(command.targetEntity).Position;
                targetCache.lastTargetPosition = state.EntityManager.HasComponent<BlockageData>(command.targetEntity)
                    ? state.EntityManager.GetComponentData<BlockageData>(command.targetEntity).GetWorldCenter(rawPos)
                    : rawPos;
            }
            state.EntityManager.SetComponentData(command.sourceEntity, targetCache);
        }
    }

    public static void DeactiveAllAbility(EntityManager em, Entity entity)
    {
        if (em.HasComponent<BuilderComponent>(entity))
        {
            var builder = em.GetComponentData<BuilderComponent>(entity);
            if (builder.WaitingForPlacement && em.Exists(builder.PlacementRequest)) em.DestroyEntity(builder.PlacementRequest);
            builder.WaitingForPlacement = false; builder.PlannedPrefab = Entity.Null; builder.KnownTarget = default;
            builder.NetworkBuildOrder = Entity.Null;
            em.SetComponentData(entity, builder);
        }
        if (em.HasComponent<FogTargetTravel>(entity)) em.RemoveComponent<FogTargetTravel>(entity);
        if (em.HasComponent<Target>(entity)) em.SetComponentData(entity, new Target());
        if (em.HasBuffer<BuilderQueueElement>(entity))
            em.GetBuffer<BuilderQueueElement>(entity).Clear();
        if (em.HasComponent<MoveOverride>(entity))
            em.SetComponentEnabled<MoveOverride>(entity, false);

        if (em.HasComponent<WorkerGatherData>(entity))
        {
            em.SetComponentEnabled<WorkerGatherData>(entity, false);
        }

        if (em.HasComponent<BuilderComponent>(entity))
        {
            BuilderSystem.RestoreStoppingDistance(em, entity);
            em.SetComponentEnabled<BuilderComponent>(entity, false);
        }
    }

    [BurstCompile]
    public void OnDestroy(ref SystemState state)
    {
    }
}
