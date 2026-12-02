using Unity.Entities;
using Unity.NetCode;
using UnityEngine;

namespace ModernWarfare
{
    public enum Profession : byte { Recruit, Combat, Medic, Research }
    public enum Assignment : byte { Idle, DirectOrder, Training, Working, Boarding, InsideVehicle, Exiting, Capturing }
    public enum Structure : byte { Headquarters, Depot, Barracks, Laboratory, Workshop, Medical, Tent, Turret }

    [GhostComponent]
    public struct Person : IComponentData
    {
        [GhostField] public Profession Profession;
        [GhostField] public Assignment Assignment;
        [GhostField] public bool DirectOrder;
        [GhostField] public Entity Facility;
        [GhostField] public Profession TrainingFor;
        [GhostField] public float Remaining;
        [GhostField] public bool Arrived;
        [GhostField] public bool AttackMove;
        [GhostField] public Unity.Mathematics.float3 AttackMoveGoal;
        [GhostField] public Unity.Collections.FixedString64Bytes Status;
        public float PreviousHP;
        public double LastDamaged;
        [GhostField] public Entity HealingTarget;
        public Entity PreferredPatient;
        [GhostField] public bool AntiTank;
        public bool EquipmentTraining;
        public double NextApproachRetry;
        public float ApproachStoppingDistance;
    }

    public struct ModernStructure : IComponentData { public Structure Kind; }
    public struct RecentDamage : IComponentData { public double LastHit; }
    public struct WorkshopMode : IComponentData { public bool Repair; }

    // Presentation can replace its model child; simulation lives on this root.
    public sealed class ModernEntityAuthoring : MonoBehaviour
    {
        public bool IsPerson;
        public Structure Structure;
        public Transform Model;
        public Collider SelectionCollider;
        public Transform Muzzle;
        public Transform Entry;
        public Transform Exit;
        public Transform HealthBar;
        sealed class Baker : Baker<ModernEntityAuthoring>
        {
            public override void Bake(ModernEntityAuthoring a)
            {
                var entity = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent<RecentDamage>(entity);
                if (a.IsPerson) AddComponent(entity, new Person());
                else
                {
                    AddComponent(entity, new ModernStructure { Kind = a.Structure });
                    if (a.Structure == Structure.Workshop) { AddBuffer<VehicleJob>(entity); AddComponent<WorkshopMode>(entity); }
                }
            }
        }
    }
}
