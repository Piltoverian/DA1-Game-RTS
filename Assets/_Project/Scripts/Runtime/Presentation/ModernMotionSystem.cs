using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;

namespace ModernWarfare
{
    [WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation | WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PresentationSystemGroup), OrderFirst = true)]
    [UpdateBefore(typeof(LocalFogPresentationSystem))]
    [UpdateBefore(typeof(EntitiesGraphicsSystem))]
    public partial class ModernMotionSystem : SystemBase
    {
        sealed class Corpse { public ModernMotionLibrary Library; public Matrix4x4 Matrix; public double Since; public float3 Position; public int FixedFrame = -1; }
        readonly List<Corpse> corpses = new();
        readonly HashSet<Entity> captured = new();
        public static bool VisiblePart(MotionPartKind kind, Person person, bool hasPerson)
        {
            if (!hasPerson) return kind != MotionPartKind.Rifle && kind != MotionPartKind.Launcher && kind != MotionPartKind.MedicPack && kind != MotionPartKind.ResearchPack && kind != MotionPartKind.Tool;
            bool weapon = person.Profession == Profession.Combat && (person.Assignment == Assignment.Idle || person.Assignment == Assignment.DirectOrder || person.Assignment == Assignment.Boarding);
            return kind switch {
                MotionPartKind.Rifle => weapon && !person.AntiTank,
                MotionPartKind.Launcher => weapon && person.AntiTank,
                MotionPartKind.MedicPack => person.Profession == Profession.Medic,
                MotionPartKind.ResearchPack => person.Profession == Profession.Research,
                MotionPartKind.Tool => person.Profession == Profession.Recruit,
                _ => true
            };
        }
        protected override void OnUpdate()
        {
            var em = EntityManager; double now = World.Time.ElapsedTime;
            using (var q = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadWrite<ModernMotionRoot>(), ComponentType.ReadOnly<LocalTransform>() }, Options = EntityQueryOptions.IncludeDisabledEntities }))
            using (var roots = q.ToEntityArray(Allocator.Temp))
                foreach (var root in roots)
                {
                    var state = em.GetComponentData<ModernMotionRoot>(root); var position = em.GetComponentData<LocalTransform>(root).Position;
                    bool person = em.HasComponent<Person>(root); var p = person ? em.GetComponentData<Person>(root) : default;
                    state.WasInside = person && p.Assignment == Assignment.InsideVehicle;
                    float speed = em.HasComponent<MovementAgentComponent>(root) ? math.length(em.GetComponentData<MovementAgentComponent>(root).velocity.xz) : 0;
                    if (state.Initialized && !state.WasInside) state.Distance += math.min(2, math.distance(position.xz, state.PreviousPosition.xz));
                    state.PreviousPosition = position; state.Initialized = true;
                    MotionPose pose = MotionPose.Idle;
                    bool shot = em.HasComponent<ModernVisualShot>(root) && now - em.GetComponentData<ModernVisualShot>(root).Time < .22;
                    if (speed > .08f && !state.WasInside) pose = MotionPose.Move;
                    else if (shot) pose = MotionPose.Attack;
                    else if (person)
                    {
                        if (em.HasComponent<WorkerGatherData>(root) && em.IsComponentEnabled<WorkerGatherData>(root) && em.GetComponentData<WorkerGatherData>(root).State == WorkerGatherState.Gathering) pose = MotionPose.Gather;
                        else if (em.HasComponent<BuilderComponent>(root) && em.IsComponentEnabled<BuilderComponent>(root) && em.GetComponentData<BuilderComponent>(root).State == BuilderState.Building) pose = MotionPose.Build;
                        else if (p.HealingTarget != Entity.Null) pose = MotionPose.Heal;
                        else if (p.Assignment == Assignment.Working && p.Arrived) pose = p.Profession == Profession.Research ? MotionPose.Research : p.Profession == Profession.Medic ? MotionPose.Idle : MotionPose.Build;
                        else if (p.Assignment == Assignment.Training && p.Arrived) pose = MotionPose.Research;
                        else if (p.Profession == Profession.Combat && em.HasComponent<Target>(root) && em.GetComponentData<Target>(root).targetEntity != Entity.Null
                            && em.HasComponent<ShootAttack>(root) && em.IsComponentEnabled<ShootAttack>(root)) pose = MotionPose.Attack;
                    }
                    if (ModernRules.Finished(em)) pose = MotionPose.Idle;
                    if (state.Pose != pose) { state.Pose = pose; state.PoseSince = now; }
                    em.SetComponentData(root, state);
                }
            using (var q = em.CreateEntityQuery(typeof(ModernMotionPart), typeof(MaterialMeshInfo), typeof(LocalToWorld)))
            using (var parts = q.ToEntityArray(Allocator.Temp))
                foreach (var entity in parts)
                {
                    var part = em.GetComponentData<ModernMotionPart>(entity); var library = part.Library.Value;
                    if (!library || !em.Exists(part.Root) || !em.HasComponent<ModernMotionRoot>(part.Root)) continue;
                    if (!part.Ready)
                    {
                        em.SetSharedComponentManaged(entity, new RenderMeshArray(new[] { library.Material }, library.Frames));
                        part.Ready = true; em.SetComponentData(entity, part);
                    }
                    var state = em.GetComponentData<ModernMotionRoot>(part.Root);
                    bool person = em.HasComponent<Person>(part.Root); var p = person ? em.GetComponentData<Person>(part.Root) : default;
                    MotionPose pose = state.Pose;
                    float time = (float)(now - state.PoseSince);
                    if (pose == MotionPose.Move) time = state.Distance / 2.2f;
                    else if (pose != MotionPose.Attack) time += (part.Root.Index * .137f % 1) * library.Clips[(int)pose].Seconds;
                    if (pose == MotionPose.Attack && em.HasComponent<ModernVisualShot>(part.Root)) time = (float)(now - em.GetComponentData<ModernVisualShot>(part.Root).Time);
                    int frame = VisiblePart(library.Kind, p, person) ? library.Frame(pose, time) : 0;
                    if (library.Kind == MotionPartKind.Tool && pose != MotionPose.Gather && pose != MotionPose.Build) frame = 0;
                    if (library.Kind == MotionPartKind.Flash && (pose != MotionPose.Attack || time > .10f || time < 0)) frame = 0;
                    if (library.Kind == MotionPartKind.Wheels || library.Kind == MotionPartKind.Treads) frame = library.Frame(MotionPose.Move, state.Distance / 2.2f);
                    em.SetComponentData(entity, MaterialMeshInfo.FromRenderMeshArrayIndices(0, frame));
                    if (em.HasComponent<RenderBounds>(entity)) { var b = library.Frames[frame].bounds; em.SetComponentData(entity, new RenderBounds { Value = new AABB { Center = b.center, Extents = b.extents } }); }
                    if (em.HasComponent<ModernMotionManualTransform>(entity) && em.HasComponent<Parent>(entity))
                    {
                        var parent = em.GetComponentData<Parent>(entity).Value;
                        if (!em.HasComponent<LocalToWorld>(parent)) continue;
                        var matrix = em.GetComponentData<LocalToWorld>(parent).Value;
                        quaternion rotation = quaternion.identity;
                        if (library.Kind == MotionPartKind.DefenseBase && em.HasComponent<StationaryDefenseAim>(part.Root))
                            rotation = math.inverse(em.GetComponentData<StationaryDefenseAim>(part.Root).Rotation);
                        else if ((library.Kind == MotionPartKind.Turret || library.Kind == MotionPartKind.Flash && !person) && em.HasComponent<Target>(part.Root))
                        {
                            var target = em.GetComponentData<Target>(part.Root).targetEntity;
                            int owner = em.GetComponentData<EntityOwner>(part.Root).PlayerID;
                            if (ModernRules.Alive(em, target) && FogOrderRules.IsVisible(em, owner, target))
                            {
                                var local = math.mul(math.inverse(matrix), new float4(em.GetComponentData<LocalTransform>(target).Position, 1)).xyz - (float3)library.Pivot;
                                rotation = quaternion.RotateY(math.atan2(local.x, local.z));
                            }
                        }
                        var pivot = (float3)library.Pivot;
                        em.SetComponentData(entity, new LocalToWorld { Value = math.mul(matrix, math.mul(float4x4.Translate(pivot), math.mul(new float4x4(rotation, float3.zero), float4x4.Translate(-pivot)))) });
                    }
                }
            DrawCorpses(now);
        }
        public void CaptureDeath(Entity root)
        {
            var em = EntityManager;
            if (!captured.Add(root) || !em.HasComponent<ModernMotionRoot>(root) || em.GetComponentData<ModernMotionRoot>(root).WasInside) return;
            int viewer = 1; if (GameManager.Instance != null) SelectHelper.TryGetLocalPlayerId(out viewer);
            if (!FogOrderRules.IsVisible(em, viewer, root)) return;
            var position = em.GetComponentData<LocalTransform>(root).Position;
            bool person = em.HasComponent<Person>(root); var p = person ? em.GetComponentData<Person>(root) : default;
            using var q = em.CreateEntityQuery(typeof(ModernMotionPart), typeof(LocalToWorld)); using var parts = q.ToEntityArray(Allocator.Temp);
            foreach (var entity in parts)
            {
                var part = em.GetComponentData<ModernMotionPart>(entity); var library = part.Library.Value;
                if (part.Root != root || !library || !VisiblePart(library.Kind, p, person)) continue;
                corpses.Add(new Corpse { Library = library, Matrix = em.GetComponentData<LocalToWorld>(entity).Value,
                    Since = World.Time.ElapsedTime, Position = position,
                    FixedFrame = library.Kind == MotionPartKind.Wheels || library.Kind == MotionPartKind.Treads
                        ? library.Frame(MotionPose.Move, em.GetComponentData<ModernMotionRoot>(root).Distance / 2.2f) : -1 });
            }
        }
        public int ActiveDeathParts => corpses.Count;
        void DrawCorpses(double now)
        {
            int viewer = 1; if (GameManager.Instance != null) SelectHelper.TryGetLocalPlayerId(out viewer);
            for (int i = corpses.Count - 1; i >= 0; i--)
            {
                var c = corpses[i]; float age = (float)(now - c.Since);
                if (age > 2.5f || !c.Library) { corpses.RemoveAt(i); continue; }
                if (FogOrderRules.TryGrid(EntityManager, out _, out var grid))
                { var cell = GridHelper.WorldToGrid(c.Position, grid); if (!FogOrderRules.CellsVisible(EntityManager, viewer, cell, cell, false)) continue; }
                int frame = c.FixedFrame >= 0 ? c.FixedFrame : c.Library.Frame(MotionPose.Death, age);
                Graphics.DrawMesh(c.Library.Frames[frame], c.Matrix, c.Library.Material, 0, null, 0, null, UnityEngine.Rendering.ShadowCastingMode.On, true);
            }
        }
        protected override void OnDestroy() { corpses.Clear(); captured.Clear(); }
    }
    [WorldSystemFilter(WorldSystemFilterFlags.LocalSimulation)]
    [UpdateInGroup(typeof(LateSimulationSystemGroup))]
    [UpdateBefore(typeof(EntityDeathSystem))]
    public partial class ModernDeathMotionSystem : SystemBase
    {
        protected override void OnUpdate()
        {
            var presentation = World.GetExistingSystemManaged<ModernMotionSystem>(); if (presentation == null) return;
            using var q = EntityManager.CreateEntityQuery(typeof(ModernMotionRoot), typeof(EntityHealth));
            using var all = q.ToEntityArray(Allocator.Temp);
            foreach (var e in all) if (EntityManager.GetComponentData<EntityHealth>(e).CurrentHP <= 0) presentation.CaptureDeath(e);
        }
    }
}
