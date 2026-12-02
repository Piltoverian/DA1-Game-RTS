using System;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using RTS.DataValidation;

[DisallowMultipleComponent]
public class UnitAuthoring : MonoBehaviour
{
    public UnitSO unitDef;
    public int playerID;
    [Tooltip("-1 starts at MaxHP from BasedSO; otherwise use this instance's initial HP.")]
    public float initialHealth = -1f;

    public class Baker : EntityDefinitionBaker<UnitAuthoring>
    {
        public override void Bake(UnitAuthoring authoring)
        {
            if (GetComponent<BuildingAuthoring>() != null)
                throw new InvalidOperationException("UnitAuthoring and BuildingAuthoring cannot share an entity.");
            DependsOn(authoring.unitDef);
            if (authoring.unitDef == null)
                throw new InvalidOperationException("UnitAuthoring requires a UnitSO.");
            if (!ResourceCostNormalizer.IsNormalized(authoring.unitDef.ResourceCosts))
                throw new InvalidOperationException($"UnitSO '{authoring.unitDef.name}' has invalid or duplicate costs. Run Registry Validate.");

            Entity entity = GetEntity(TransformUsageFlags.Dynamic);
            AddComponent<CustomGhostRelevancy>(entity);
            BakeBase(entity, authoring.unitDef.basedSO, authoring.initialHealth, authoring.playerID);
            AddComponent(entity, new UnitComponent
            {
                DefinitionID = new FixedString64Bytes(authoring.unitDef.basedSO.ID),
                PopulationCost = authoring.unitDef.IsEquipment ? 0 : authoring.unitDef.PopulationCost
            });
            var costs = AddBuffer<EntityResourceCost>(entity);
            foreach (var cost in authoring.unitDef.ResourceCosts)
                costs.Add(new EntityResourceCost { Type = cost.Type, Amount = cost.Amount });
            var types = AddBuffer<UnitTypeElement>(entity);
            foreach (var type in authoring.unitDef.UnitTypes) types.Add(new UnitTypeElement { Value = type });
        }
    }
}
