using System;
using System.IO;
using ModernWarfare;
using Unity.Entities;
using Unity.Transforms;
using UnityEditor;

public static class ModernConstructionChecks
{
    [MenuItem("Tools/Modern Warfare/Check construction authority and client visuals")]
    public static void Run()
    {
        int checks = 0;
        foreach (bool client in new[] { false, true })
        {
            using var world = new World("Construction authority regression", client ? WorldFlags.GameClient : WorldFlags.Game);
            var em = world.EntityManager;
            var playback = world.GetOrCreateSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();
            var building = em.CreateEntity(typeof(BuildingComponent), typeof(BuildingConstruction));
            em.SetComponentData(building, new BuildingComponent { WorkLoad = 100 });
            em.SetComponentData(building, new BuildingConstruction { CompletedWork = 50, Phase = ConstructionPhase.Planned });
            var system = world.GetOrCreateSystem<ConstructionSystem>();
            system.Update(world.Unmanaged); playback.Update();
            if (!em.HasComponent<RevealHeightProperty>(building)) throw new InvalidOperationException("Construction must render in its own local/client world, even without a default world.");
            checks++;
            var expected = client ? ConstructionPhase.Planned : ConstructionPhase.UnderConstruction;
            if (em.GetComponentData<BuildingConstruction>(building).Phase != expected) throw new InvalidOperationException("Only the authority may transition construction phase.");
            checks++;
            em.SetComponentData(building, new BuildingConstruction { CompletedWork = 100, Phase = ConstructionPhase.UnderConstruction });
            system.Update(world.Unmanaged); playback.Update();
            if (em.GetComponentData<RevealHeightProperty>(building).Value != 10) throw new InvalidOperationException("Replicated completion must reveal the full model.");
            checks++;
            expected = client ? ConstructionPhase.UnderConstruction : ConstructionPhase.Completed;
            if (em.GetComponentData<BuildingConstruction>(building).Phase != expected) throw new InvalidOperationException("Client rendering cannot complete an authoritative building.");
            checks++;
        }
        using (var world = new World("Completed builder allocation regression", WorldFlags.Game))
        {
            var em = world.EntityManager;
            var site = em.CreateEntity(typeof(BuildingComponent), typeof(BuildingConstruction), typeof(EntityOwner), typeof(EntityHealth));
            em.SetComponentData(site, new BuildingComponent { DefinitionID = "completed", WorkLoad = 1 });
            em.SetComponentData(site, new BuildingConstruction { CompletedWork = 1, Phase = ConstructionPhase.Completed });
            em.SetComponentData(site, new EntityOwner { PlayerID = 1 });
            em.SetComponentData(site, new EntityHealth { CurrentHP = 100, MaxHP = 100 });
            var person = em.CreateEntity(typeof(Person), typeof(BuilderComponent), typeof(EntityOwner), typeof(EntityHealth), typeof(LocalTransform), typeof(MoveOverride));
            em.SetComponentData(person, new Person { Assignment = Assignment.DirectOrder, DirectOrder = true });
            em.SetComponentData(person, new EntityOwner { PlayerID = 1 });
            em.SetComponentData(person, new EntityHealth { CurrentHP = 100, MaxHP = 100 });
            em.SetComponentData(person, new BuilderComponent { State = BuilderState.GoingToSite, TargetConstructionSite = site });
            em.AddBuffer<BuildOffer>(person).Add(new BuildOffer { DefinitionID = "completed" });
            world.GetOrCreateSystem<BuilderSystem>().Update(world.Unmanaged);
            if (em.IsComponentEnabled<BuilderComponent>(person) || !ModernApproach.CanYield(em, person, 1)
                || em.GetComponentData<Person>(person).Status != "Da ket thuc cong viec xay")
                throw new InvalidOperationException("A completed builder with no queued work must be idle and allowed to yield.");
            checks++;
        }
        Directory.CreateDirectory(ModernWarfareTools.Folder);
        File.WriteAllText(ModernWarfareTools.Folder + "/construction-checks.txt", $"PASS {checks} local/client construction visual and authority assertions.");
    }
}
