using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace ModernWarfare
{
    // Facility jobs need a free standing position, rather than the closest corner
    // already occupied by a trainee. Keep using the project's movement/ORCA pipeline.
    public static class ModernApproach
    {
        public struct Occupant { public float2 Position; public float Radius; }
        static int2 Direction(int i) => i == 0 ? new int2(0, 1) : i == 1 ? new int2(1, 0)
            : i == 2 ? new int2(0, -1) : i == 3 ? new int2(-1, 0) : i == 4 ? new int2(1, -1)
            : i == 5 ? new int2(-1, 1) : i == 6 ? new int2(-1, -1) : new int2(1, 1);

        public static void RestoreStoppingDistance(EntityManager em, Entity person, ref Person job)
        {
            if (job.ApproachStoppingDistance <= 0 || !em.HasComponent<MovementSteeringComponent>(person)) return;
            var steering = em.GetComponentData<MovementSteeringComponent>(person);
            steering.stoppingDistance = job.ApproachStoppingDistance; em.SetComponentData(person, steering);
            job.ApproachStoppingDistance = 0;
        }

        public static bool LegalSegment(float2 from, float2 to, GridComponent grid, NativeArray<GridNeighborMask> masks)
        {
            if (!masks.IsCreated || masks.Length != grid.width * grid.height) return true;
            int2 previous = GridHelper.WorldToGrid(new float3(from.x, 0, from.y), grid);
            int samples = math.max(1, (int)math.ceil(math.distance(from, to) / (grid.cellsize * .2f)));
            for (int s = 1; s <= samples; s++)
            {
                float2 point = math.lerp(from, to, (float)s / samples);
                int2 next = GridHelper.WorldToGrid(new float3(point.x, 0, point.y), grid);
                if (math.all(next == previous)) continue;
                if (!PlayerSpawnPlacement.InBounds(previous, grid) || !PlayerSpawnPlacement.InBounds(next, grid)) return false;
                int direction = -1;
                for (int d = 0; d < 8; d++) if (math.all(next - previous == Direction(d))) { direction = d; break; }
                if (direction < 0 || (masks[GridHelper.GetNodeIndex(previous, grid)].Value & (1u << direction)) == 0) return false;
                previous = next;
            }
            return true;
        }

        public static bool ClearPeople(float2 from, float2 to, float radius, NativeArray<Occupant> people)
        {
            foreach (var other in people)
            {
                float2 delta = to - from;
                float t = math.saturate(math.dot(other.Position - from, delta) / math.max(1e-8f, math.lengthsq(delta)));
                float clearance = radius + other.Radius + .16f; // Match ORCA's personal space.
                float startDistance = math.distance(from, other.Position);
                // Permit leaving an existing overlap, never moving farther into it.
                if (startDistance < clearance && math.dot(from - other.Position, delta) >= 0)
                    clearance = math.max(0, startDistance - .001f);
                if (math.distancesq(from + delta * t, other.Position) < clearance * clearance) return false;
            }
            return true;
        }

        public static bool CanYield(EntityManager em, Entity person, int owner)
            => em.HasComponent<Person>(person) && em.HasComponent<EntityOwner>(person)
                && em.HasComponent<MoveOverride>(person)
                && em.GetComponentData<EntityOwner>(person).PlayerID == owner
                && Staffing.Available(em, person) && em.GetComponentData<Person>(person).HealingTarget == Entity.Null;

        static bool YieldIdlePerson(EntityManager em, Entity requester, int owner, NativeArray<Entity> units,
            GridComponent grid, NativeArray<GridNodeCost> costs, NativeArray<GridNeighborMask> masks)
        {
            var origin = em.GetComponentData<LocalTransform>(requester).Position;
            foreach (var idle in units)
            {
                if (idle == requester || !CanYield(em, idle, owner)) continue;
                var position = em.GetComponentData<LocalTransform>(idle).Position;
                if (math.distancesq(position.xz, origin.xz) > 16) continue;
                float radius = em.GetComponentData<MovementAgentAvoidanceComponent>(idle).radius;
                using var others = new NativeList<Occupant>(Allocator.Temp);
                foreach (var unit in units)
                    if (unit != idle && ModernRules.Alive(em, unit)
                        && (em.GetComponentData<EntityOwner>(unit).PlayerID == owner || FogOrderRules.IsVisible(em, owner, unit)))
                        others.Add(new Occupant { Position = em.GetComponentData<LocalTransform>(unit).Position.xz,
                            Radius = em.GetComponentData<MovementAgentAvoidanceComponent>(unit).radius });
                int2 cell = GridHelper.WorldToGrid(position, grid);
                for (int ring = 3; ring <= 6; ring++)
                for (int z = -ring; z <= ring; z++)
                for (int x = -ring; x <= ring; x++)
                {
                    if (math.max(math.abs(x), math.abs(z)) != ring) continue;
                    int2 candidate = cell + new int2(x, z);
                    if (!PlayerSpawnPlacement.InBounds(candidate, grid)) continue;
                    var point = GridHelper.GridToWorld(candidate, grid); point.y = position.y;
                    if (math.distancesq(point.xz, origin.xz) < 9 || !GridObstacleAvoidance.FootprintClear(point.xz, radius + .01f, costs, grid)
                        || !GridObstacleAvoidance.ClearSegment(position.xz, point.xz, radius, costs, grid)
                        || !LegalSegment(position.xz, point.xz, grid, masks)
                        || !ClearPeople(position.xz, point.xz, radius, others.AsArray())) continue;
                    var move = em.GetComponentData<MoveOverride>(idle); move.targetPosition = point; move.targetApplied = false;
                    em.SetComponentData(idle, move); em.SetComponentEnabled<MoveOverride>(idle, true);
                    var person = em.GetComponentData<Person>(idle); person.Assignment = Assignment.DirectOrder;
                    person.Status = "Nhuong loi cho dong doi"; // Automatic movement, still unprotected; no job/facility is taken.
                    em.SetComponentData(idle, person); return true;
                }
            }
            return false;
        }

        public static bool TryWaypoint(GridComponent grid, NativeArray<GridNodeCost> costs,
            NativeArray<GridNeighborMask> masks, NativeArray<Occupant> people, float3 position,
            float2 minimum, float2 maximum, float range, float radius, out float3 waypoint)
        {
            waypoint = position;
            int2 start = GridHelper.WorldToGrid(position, grid);
            int size = grid.width * grid.height;
            if (grid.cellsize <= 0 || costs.Length != size || !PlayerSpawnPlacement.InBounds(start, grid)) return false;
            using var parentStorage = new NativeArray<int>(size, Allocator.Temp);
            using var queueStorage = new NativeArray<int>(size, Allocator.Temp);
            var parents = parentStorage; var queue = queueStorage;
            for (int i = 0; i < size; i++) parents[i] = -1;
            int source = GridHelper.GetNodeIndex(start, grid), head = 0, tail = 1, end = -1;
            queue[0] = source; parents[source] = source;
            float3 terminal = position;
            float arrivalRange = math.max(0, range - .15f); // Leave room for the 0.1 m waypoint stopping tolerance.
            while (head < tail)
            {
                int current = queue[head++];
                int2 cell = GridHelper.GetGridPosFromIndex(current, grid);
                float3 from = current == source ? position : GridHelper.GridToWorld(cell, grid);
                float2 closest = math.clamp(from.xz, minimum, maximum);
                float distance = math.distance(from.xz, closest);
                if (current != source && distance <= arrivalRange)
                { end = current; terminal = from; break; }
                if (distance > arrivalRange && distance < range + grid.cellsize * 1.5f)
                {
                    float2 point = closest + math.normalizesafe(from.xz - closest) * math.max(0, arrivalRange - .01f);
                    var endpoint = new float3(point.x, position.y, point.y);
                    if (math.all(GridHelper.WorldToGrid(endpoint, grid) == cell)
                        && GridObstacleAvoidance.FootprintClear(point, radius + .01f, costs, grid)
                        && GridObstacleAvoidance.ClearSegment(from.xz, point, radius, costs, grid)
                        && ClearPeople(from.xz, point, radius, people))
                    { end = current; terminal = endpoint; break; }
                }
                for (int d = 0; d < 8; d++)
                {
                    if (masks.IsCreated && masks.Length == size && (masks[current].Value & (1u << d)) == 0) continue;
                    int2 next = cell + Direction(d);
                    if (!PlayerSpawnPlacement.InBounds(next, grid)) continue;
                    int index = GridHelper.GetNodeIndex(next, grid);
                    if (parents[index] >= 0 || costs[index].cost >= 255) continue;
                    float3 to = GridHelper.GridToWorld(next, grid);
                    if (!GridObstacleAvoidance.FootprintClear(to.xz, radius + .01f, costs, grid)
                        || !GridObstacleAvoidance.ClearSegment(from.xz, to.xz, radius, costs, grid)
                        || !ClearPeople(from.xz, to.xz, radius, people)) continue;
                    parents[index] = current; queue[tail++] = index;
                }
            }
            if (end < 0) return false;
            if (GridObstacleAvoidance.ClearSegment(position.xz, terminal.xz, radius, costs, grid)
                && LegalSegment(position.xz, terminal.xz, grid, masks) && ClearPeople(position.xz, terminal.xz, radius, people))
            { terminal.y = position.y; waypoint = terminal; return true; }
            // Follow the furthest visible waypoint. Do not ask a shared flow field
            // to shortcut straight through the stationary people we just routed around.
            for (int at = end; at != source; at = parents[at])
            {
                var point = GridHelper.GridToWorld(GridHelper.GetGridPosFromIndex(at, grid), grid);
                if (GridObstacleAvoidance.ClearSegment(position.xz, point.xz, radius, costs, grid)
                    && LegalSegment(position.xz, point.xz, grid, masks)
                    && ClearPeople(position.xz, point.xz, radius, people))
                { point.y = position.y; waypoint = point; return true; }
            }
            return false;
        }

        public static bool Facility(EntityManager em, Entity person, float3 position,
            float2 minimum, float2 maximum, float range, ref Person job)
        {
            if (math.distancesq(position.xz, math.clamp(position.xz, minimum, maximum)) <= range * range) return true;
            using var grids = em.CreateEntityQuery(typeof(GridComponent), typeof(GridNodeCost));
            if (grids.CalculateEntityCount() != 1 || !em.HasComponent<MoveOverride>(person))
                return KnownTargetOrders.Approach(em, person, position, minimum, maximum, range);
            double now = em.World.Time.ElapsedTime;
            if (now < job.NextApproachRetry) return false;
            var steering = em.GetComponentData<MovementSteeringComponent>(person);
            // Retain the chosen point until reached, or replan after a genuine stall.
            if (em.IsComponentEnabled<MoveOverride>(person) && steering.stuckTime < 1) return false;
            var grid = grids.GetSingleton<GridComponent>(); var root = grids.GetSingletonEntity();
            if (grid.isDirty || grid.islandGeneration != grid.generation) return false;
            var costs = em.GetBuffer<GridNodeCost>(root).AsNativeArray();
            var masks = em.HasBuffer<GridNeighborMask>(root) ? em.GetBuffer<GridNeighborMask>(root).AsNativeArray() : default;
            float radius = em.GetComponentData<MovementAgentAvoidanceComponent>(person).radius;
            using var occupants = new NativeList<Occupant>(Allocator.Temp);
            using var q = em.CreateEntityQuery(typeof(MovementAgentComponent), typeof(MovementAgentAvoidanceComponent), typeof(LocalTransform), typeof(EntityOwner));
            using var units = q.ToEntityArray(Allocator.Temp);
            int owner = em.GetComponentData<EntityOwner>(person).PlayerID;
            foreach (var other in units)
            {
                if (other == person || !ModernRules.Alive(em, other)) continue;
                var move = em.GetComponentData<MovementAgentComponent>(other);
                if (move.hastarget && (!em.HasComponent<MovementSteeringComponent>(other)
                    || em.GetComponentData<MovementSteeringComponent>(other).stuckTime < 1)) continue;
                if (!PlayerContextHelper.AreAllies(em, owner, em.GetComponentData<EntityOwner>(other).PlayerID)
                    && !FogOrderRules.IsVisible(em, owner, other)) continue;
                occupants.Add(new Occupant { Position = em.GetComponentData<LocalTransform>(other).Position.xz,
                    Radius = em.GetComponentData<MovementAgentAvoidanceComponent>(other).radius });
            }
            job.NextApproachRetry = now + 1;
            if (TryWaypoint(grid, costs, masks, occupants.AsArray(), position, minimum, maximum, range, radius, out var target))
            {
                var move = em.GetComponentData<MoveOverride>(person); move.targetPosition = target; move.targetApplied = false;
                em.SetComponentData(person, move); em.SetComponentEnabled<MoveOverride>(person, true);
                if (job.ApproachStoppingDistance <= 0) job.ApproachStoppingDistance = steering.stoppingDistance;
                steering.stoppingDistance = math.min(steering.stoppingDistance, .1f);
                steering.stuckTime = 0; em.SetComponentData(person, steering);
            }
            else
            {
                KnownTargetOrders.StopMove(em, person);
                job.Status = YieldIdlePerson(em, person, owner, units, grid, costs, masks)
                    ? "Dang cho dong doi nhuong loi" : "Loi vao dang bi chan; dang cho";
            }
            return false;
        }
    }
}
