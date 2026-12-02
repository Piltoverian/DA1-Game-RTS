using Unity.Entities;
using UnityEngine;

namespace ModernWarfare
{
    public struct Rules : IComponentData
    {
        public bool WaitingForSelection;
        public int PopulationLimit, MineSlots, CareerCost;
        public float LearnSeconds, ChangeSeconds, RevertSeconds, ConstructionRefund;
        public int BasicCost, HeavyCost;
        public float BasicSeconds, HeavySeconds, TwoStaffRate, ThreeStaffRate;
        public float MedicHeal, MedicRange, DamageDelay, MedicalHeal, MedicalRange;
        public Entity LightVehicle, Tank;
        public int LightCost, TankCost, RecoveryCost, TentLimit;
        public float LightSeconds, TankSeconds, FactoryTwoRate, BoardSeconds, FastBoardSeconds, WorkshopRadius;
        public float RecoverySeconds, ModeSwitchSeconds, RecoverySpeed, TentTrainingMultiplier;
        public int AntiTankCost;
        public float AntiTankSeconds, RifleToTankMultiplier, AntiTankToPersonMultiplier;
        public float RepairHPPerSecond, CrystalPerRepairHP, CaptureSeconds;
        public Entity StartingBarracks;
    }
    public struct MatchResult : IComponentData
    {
        public bool Started, Finished;
        public int Winner; // -1 = draw
    }
    public struct StartBarracksSpawned : IComponentData { }
    public struct SurrenderRequest : IComponentData { public int Player; }
    public struct PlayerNotice : IComponentData { public Unity.Collections.FixedString128Bytes Text; public double Until; }

    public sealed class ModernMatchAuthoring : MonoBehaviour
    {
        public ModernWarfareConfig Config;
        public GameObject StartingBarracks;
        public GameObject LightVehicle, Tank;
        public bool ShowFactionSelection = true;
        sealed class Baker : Baker<ModernMatchAuthoring>
        {
            public override void Bake(ModernMatchAuthoring a)
            {
                DependsOn(a.Config);
                var e = GetEntity(TransformUsageFlags.None);
                var c = a.Config;
                AddComponent(e, new Rules {
                    WaitingForSelection = a.ShowFactionSelection,
                    PopulationLimit = c.PopulationLimit, MineSlots = c.MineSlots, CareerCost = c.CareerCost,
                    LearnSeconds = c.LearnSeconds, ChangeSeconds = c.ChangeSeconds, RevertSeconds = c.RevertSeconds,
                    ConstructionRefund = c.ConstructionRefund,
                    BasicCost = c.BasicMechanizationCost, HeavyCost = c.HeavyMechanizationCost,
                    BasicSeconds = c.BasicMechanizationSeconds, HeavySeconds = c.HeavyMechanizationSeconds,
                    TwoStaffRate = c.ResearchTwoStaffRate, ThreeStaffRate = c.ResearchThreeStaffRate,
                    MedicHeal = c.MedicHealPerSecond, MedicRange = c.MedicRange, DamageDelay = c.HealDamageDelay,
                    MedicalHeal = c.MedicalHealPerSecond, MedicalRange = c.MedicalRange,
                    LightVehicle = GetEntity(a.LightVehicle, TransformUsageFlags.Dynamic), Tank = GetEntity(a.Tank, TransformUsageFlags.Dynamic),
                    LightCost = c.LightVehicleCost, TankCost = c.TankCost, LightSeconds = c.LightVehicleSeconds, TankSeconds = c.TankSeconds,
                    FactoryTwoRate = c.FactoryTwoStaffRate, BoardSeconds = c.BoardSeconds, FastBoardSeconds = c.FastBoardSeconds,
                    WorkshopRadius = c.WorkshopCrewRadius, RecoveryCost = c.RecoveryCost, RecoverySeconds = c.RecoverySeconds,
                    ModeSwitchSeconds = c.ModeSwitchSeconds, RecoverySpeed = c.RecoverySpeed, TentLimit = c.TentLimit,
                    TentTrainingMultiplier = c.TentTrainingMultiplier,
                    AntiTankCost = c.AntiTankCost, AntiTankSeconds = c.AntiTankSeconds,
                    RifleToTankMultiplier = c.RifleToTankMultiplier, AntiTankToPersonMultiplier = c.AntiTankToPersonMultiplier,
                    RepairHPPerSecond = c.RepairHPPerSecond, CrystalPerRepairHP = c.CrystalPerRepairHP, CaptureSeconds = c.CaptureSeconds,
                    StartingBarracks = GetEntity(a.StartingBarracks, TransformUsageFlags.Dynamic)
                });
                AddComponent(e, new MatchResult { Winner = -1 });
            }
        }
    }
}
