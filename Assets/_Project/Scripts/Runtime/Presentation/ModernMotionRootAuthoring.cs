using Unity.Entities;
using UnityEngine;
namespace ModernWarfare
{
    public sealed class ModernMotionRootAuthoring : MonoBehaviour
    {
        public MotionRootKind Kind;
        sealed class Baker : Baker<ModernMotionRootAuthoring>
        {
            public override void Bake(ModernMotionRootAuthoring a)
            {
                var e = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(e, new ModernMotionRoot { Kind = a.Kind });
                AddComponent(e, new ModernVisualShot { Time = -100 });
            }
        }
    }
}
