using System;
using Unity.Entities;
using UnityEngine;

namespace ModernWarfare
{
    public enum MotionPose { Idle, Move, Attack, Gather, Build, Heal, Research, Death }
    public enum MotionPartKind { Body, Rifle, Launcher, MedicPack, ResearchPack, Tool, Wheels, Treads, Turret, DefenseBase, Flash }
    public enum MotionRootKind { Person, LightVehicle, Tank, Defense }
    [Serializable] public struct MotionClip { public int Start, Count; public float Seconds; public bool Loop; }
    public sealed class ModernMotionLibrary : ScriptableObject
    {
        public MotionPartKind Kind;
        public Material Material;
        public Mesh[] Frames;
        public MotionClip[] Clips;
        public Vector3 Pivot;
        public int Frame(MotionPose pose, float seconds)
        {
            var clip = Clips[(int)pose];
            float progress = Mathf.Max(0, seconds) / Mathf.Max(.01f, clip.Seconds);
            if (clip.Loop) progress -= Mathf.Floor(progress); else progress = Mathf.Clamp01(progress);
            return clip.Start + Mathf.Min(clip.Count - 1, (int)(progress * clip.Count));
        }
    }
    public struct ModernVisualShot : IComponentData { public uint Sequence; public double Time; }
    public struct ModernMotionRoot : IComponentData
    {
        public MotionRootKind Kind;
        public MotionPose Pose;
        public double PoseSince;
        public float Distance;
        public Unity.Mathematics.float3 PreviousPosition;
        public bool Initialized, WasInside;
    }
    public struct ModernMotionPart : IComponentData
    {
        public Entity Root;
        public UnityObjectRef<ModernMotionLibrary> Library;
        public bool Ready;
    }
    [WriteGroup(typeof(Unity.Transforms.LocalToWorld))]
    public struct ModernMotionManualTransform : IComponentData { }
}
