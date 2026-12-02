using UnityEngine;

namespace ModernWarfare
{
    // GDD 1.1 proposals, not balanced values. Unspecified values are explicitly trial settings.
    [CreateAssetMenu(menuName = "RTS/Modern Warfare rules")]
    public sealed class ModernWarfareConfig : ScriptableObject
    {
        public int PopulationLimit = 50;
        public int StartingPeople = 12;
        public int StartingCrystal = 600;
        public int MineSlots = 6;
        public int CarryCapacity = 10;
        public float LoadSeconds = 15;
        public int HomeMineStock = 6000;
        public int ExpansionMineStock = 4000;
        public int RecruitCost = 50;
        public float RecruitSeconds = 15;
        public int HeadquartersCost = 500;
        public float HeadquartersSeconds = 90;
        public int DepotCost = 150;
        public float DepotSeconds = 30;
        public int BarracksCost = 200;
        public float BarracksSeconds = 40;
        public int CareerCost = 25;
        public float LearnSeconds = 10;
        public float ChangeSeconds = 15;
        public float RevertSeconds = 5;
        public float ConstructionRefund = .75f;
        public int LaboratoryCost = 250;
        public float LaboratorySeconds = 45;
        public int WorkshopCost = 300;
        public float WorkshopSeconds = 50;
        public int MedicalCost = 200;
        public float MedicalSeconds = 40;
        public int BasicMechanizationCost = 150;
        public float BasicMechanizationSeconds = 90;
        public int HeavyMechanizationCost = 350;
        public float HeavyMechanizationSeconds = 180;
        public float ResearchTwoStaffRate = 1.75f;
        public float ResearchThreeStaffRate = 2.25f;
        public float MedicHealPerSecond = 8;
        public float MedicRange = 3;
        public float HealDamageDelay = 3;
        public float MedicalHealPerSecond = 12;
        public int LightVehicleCost = 180, TankCost = 450;
        public float LightVehicleSeconds = 35, TankSeconds = 75;
        public float FactoryTwoStaffRate = 1.5f;
        public float BoardSeconds = 2, FastBoardSeconds = 1, WorkshopCrewRadius = 8;
        public int RecoveryCost = 150;
        public float RecoverySeconds = 60, ModeSwitchSeconds = 3, RecoverySpeed = .8f;
        public int TentCost = 120, TentLimit = 2;
        public float TentSeconds = 25, TentTrainingMultiplier = 1.5f;
        public int AntiTankCost = 40, TurretCost = 150;
        public float AntiTankSeconds = 10, TurretSeconds = 30;
        public float RifleToTankMultiplier = .25f, AntiTankToPersonMultiplier = .3f;
        public float RepairHPPerSecond = 20, CrystalPerRepairHP = .1f, CaptureSeconds = 5;
        [Header("Trial values: absent from GDD, measure in playtests")]
        public float PersonSpeed = 2.5f;
        public float HeadquartersHP = 1000;
        public float BarracksHP = 700;
        public float DepotHP = 450;
        public int VisionCells = 10;
        public float StaffedBuildingHP = 700;
        public float MedicalRange = 8;
        public float LightVehicleSpeed = 4, TankSpeed = 2.5f;
    }
}
