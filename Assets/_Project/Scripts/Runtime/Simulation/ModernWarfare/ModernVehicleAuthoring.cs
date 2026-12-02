using Unity.Entities;
using Unity.NetCode;
using UnityEngine;

namespace ModernWarfare
{
    public enum VehicleKind : byte { Light, Tank }
    [GhostComponent]
    public struct Vehicle : IComponentData
    {
        public VehicleKind Kind;
        public float BaseSpeed;
        [GhostField] public int Crew;
        [GhostField] public bool Recovery;
        [GhostField] public float Switching;
        [GhostField] public float CaptureProgress;
        public double CaptureSince;
        public double CaptureDamageSeen;
        public bool AttackMove;
        public Unity.Mathematics.float3 AttackMoveGoal;
    }
    [GhostComponent(OwnerSendType = SendToOwnerType.SendToOwner)]
    public struct VehicleJob : IBufferElementData
    {
        [GhostField] public VehicleKind Kind;
        [GhostField] public float Remaining;
    }
    public sealed class ModernVehicleAuthoring : MonoBehaviour
    {
        public VehicleKind Kind;
        public float BaseSpeed;
        public Transform Model, Entry, Exit, Muzzle, HealthBar;
        public Collider SelectionCollider;
        sealed class Baker : Baker<ModernVehicleAuthoring>
        {
            public override void Bake(ModernVehicleAuthoring a)
            {
                var e = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(e, new Vehicle { Kind = a.Kind, BaseSpeed = a.BaseSpeed }); AddComponent<RecentDamage>(e);
            }
        }
    }
}
