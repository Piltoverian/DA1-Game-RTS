using System;
using System.IO;
using ModernWarfare;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

public static class ModernApproachChecks
{
    static int checks;
    static void Check(bool condition, string message) { checks++; if (!condition) throw new InvalidOperationException(message); }
    public static void Run()
    {
        checks = 0;
        var grid = new GridComponent { width = 20, height = 20, cellsize = 1 };
        using var costStorage = new NativeArray<GridNodeCost>(400, Allocator.Temp);
        var costs = costStorage;
        for (int i = 0; i < costs.Length; i++) costs[i] = new GridNodeCost { cost = 1 };
        for (int z = 8; z < 12; z++) for (int x = 8; x < 12; x++) costs[z * 20 + x] = new GridNodeCost { cost = 255 };
        using var peopleStorage = new NativeArray<ModernApproach.Occupant>(3, Allocator.Temp);
        var people = peopleStorage;
        people[0] = new ModernApproach.Occupant { Position = new float2(7.5f, 12.5f), Radius = .25f };
        people[1] = new ModernApproach.Occupant { Position = new float2(6.5f, 12.5f), Radius = .25f };
        people[2] = new ModernApproach.Occupant { Position = new float2(8.5f, 12.5f), Radius = .25f };
        float3 start = new float3(6.5f, 0, 14.5f), at = start;
        float2 minimum = new float2(8), maximum = new float2(12);
        var closest = math.clamp(start.xz, minimum, maximum);
        var oldGoal = closest + math.normalizesafe(start.xz - closest) * .26f;
        Check(!ModernApproach.ClearPeople(start.xz, oldGoal, .25f, people), "Regression fixture: the old closest-corner goal is occupied by an idle person.");
        Check(ModernApproach.TryWaypoint(grid, costs, default, people, at, minimum, maximum, 1.5f, .25f, out var first), "A route exists around the idle people.");
        Check(math.distance(at, first) > .1f && GridObstacleAvoidance.ClearSegment(at.xz, first.xz, .25f, costs, grid)
            && ModernApproach.ClearPeople(at.xz, first.xz, .25f, people), "First waypoint is reached by a terrain/people-clear segment.");
        int legs = 0;
        while (math.distancesq(at.xz, math.clamp(at.xz, minimum, maximum)) > 2.25f && legs++ < 20)
        {
            Check(ModernApproach.TryWaypoint(grid, costs, default, people, at, minimum, maximum, 1.5f, .25f, out var next)
                && ModernApproach.ClearPeople(at.xz, next.xz, .25f, people)
                && GridObstacleAvoidance.ClearSegment(at.xz, next.xz, .25f, costs, grid), "Every detour leg stays collision-free.");
            at = next;
        }
        Check(legs < 20 && math.distancesq(at.xz, math.clamp(at.xz, minimum, maximum)) <= 2.25f,
            "The route reaches the original interaction range; no remote work or moved blockers.");
        Check(math.distance(people[0].Position, new float2(7.5f, 12.5f)) == 0, "Planning never changes another person's position/task.");
        using var masks = new NativeArray<GridNeighborMask>(400, Allocator.Temp);
        Check(!ModernApproach.TryWaypoint(grid, costs, masks, people, start, minimum, maximum, 1.5f, .25f, out _),
            "Closed navigation edges cannot be crossed by the detour planner.");
        Check(!ModernApproach.LegalSegment(new float2(2.5f), new float2(4.5f, 2.5f), grid, masks),
            "Waypoint smoothing cannot shortcut across a closed ramp/height edge.");
        for (int x = 0; x < 20; x++) costs[13 * 20 + x] = new GridNodeCost { cost = 255 };
        Check(!ModernApproach.TryWaypoint(grid, costs, default, people, start, minimum, maximum, 1.5f, .25f, out _),
            "A fully blocked route waits rather than walking through terrain.");
        using (var world = new World("Idle yielding checks", WorldFlags.Game))
        {
            var em = world.EntityManager;
            var idle = em.CreateEntity(typeof(Person), typeof(EntityOwner), typeof(EntityHealth), typeof(MoveOverride));
            em.SetComponentEnabled<MoveOverride>(idle, false);
            em.SetComponentData(idle, new EntityOwner { PlayerID = 1 });
            em.SetComponentData(idle, new EntityHealth { CurrentHP = 100, MaxHP = 100 });
            Check(ModernApproach.CanYield(em, idle, 1), "An unassigned owned idle person may yield physically.");
            Check(!ModernApproach.CanYield(em, idle, 2), "Yielding never commandeers an opponent's person.");
            em.SetComponentData(idle, new Person { DirectOrder = true });
            Check(!ModernApproach.CanYield(em, idle, 1), "A direct order protects even a stationary person.");
            foreach (var assignment in new[] { Assignment.Working, Assignment.Training, Assignment.InsideVehicle, Assignment.Capturing })
            {
                em.SetComponentData(idle, new Person { Assignment = assignment });
                Check(!ModernApproach.CanYield(em, idle, 1), "Yielding cannot interrupt " + assignment);
            }
            var job = new Person { Profession = Profession.Combat, ApproachStoppingDistance = .703125f };
            em.AddComponentData(idle, new MovementSteeringComponent { stoppingDistance = .1f });
            ModernApproach.RestoreStoppingDistance(em, idle, ref job);
            Check(job.ApproachStoppingDistance == 0 && job.Profession == Profession.Combat
                && em.GetComponentData<MovementSteeringComponent>(idle).stoppingDistance == .703125f,
                "Leaving the approach restores normal stopping distance without changing profession.");
        }
        for (int i = 0; i < costs.Length; i++) costs[i] = new GridNodeCost { cost = 255 };
        for (int x = 2; x < 18; x++) costs[7 * 20 + x] = new GridNodeCost { cost = 1 };
        using var empty = new NativeArray<ModernApproach.Occupant>(0, Allocator.Temp);
        var target = new float2(10);
        Check(ModernApproach.TryWaypoint(grid, costs, default, empty, new float3(3.5f, 0, 7.5f), target, target, 2.5f, .1f, out var narrow),
            "A narrow parking approach can use a point inside a cell when every free cell centre lies beyond boarding range.");
        Check(math.distance(narrow.xz, target) <= 2.5f && GridObstacleAvoidance.FootprintClear(narrow.xz, .1f, costs, grid),
            "The parking endpoint respects the original boarding range and terrain clearance.");
        Check(math.distance(narrow.xz, target) <= 2.35f, "The endpoint leaves room for the mover to stop inside boarding range.");
        Directory.CreateDirectory(ModernWarfareTools.Folder);
        File.WriteAllText(ModernWarfareTools.Folder + "/approach-checks.txt", $"PASS {checks} facility approach assertions (occupied corner, collision-free detour, original work range, navigation edges and blocked route).");
    }
}
