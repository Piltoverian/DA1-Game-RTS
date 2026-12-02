using Unity.Entities;
using UnityEngine;
namespace ModernWarfare
{
    public sealed class ModernMotionPartAuthoring : MonoBehaviour
    {
        public ModernMotionLibrary Library;
        sealed class Baker : Baker<ModernMotionPartAuthoring>
        {
            public override void Bake(ModernMotionPartAuthoring a)
            {
                var root = GetComponentInParent<ModernMotionRootAuthoring>();
                if (!root || !a.Library) return;
                DependsOn(a.Library);
                var e = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(e, new ModernMotionPart { Root = GetEntity(root.gameObject, TransformUsageFlags.Dynamic), Library = a.Library });
                if (a.Library.Kind == MotionPartKind.Turret || a.Library.Kind == MotionPartKind.DefenseBase || a.Library.Kind == MotionPartKind.Flash) AddComponent<ModernMotionManualTransform>(e);
            }
        }
    }
}
