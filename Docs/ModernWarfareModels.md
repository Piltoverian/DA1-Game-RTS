# Meshy model integration

Imported on 27 November 2026 from the user's extracted Meshy folders in Downloads. The original downloads were not modified. Source paths and SHA-256 hashes are recorded in `Docs/Validation/ModernWarfare-model-sources.json`.

## Installed assets

- `Assets/_Project/Art/ModernWarfare/Models`: 17 FBX files and their base-color textures, grouped by semantic asset name.
- `Assets/_Project/Art/ModernWarfare/Materials`: project URP materials; buildings reuse the construction reveal shader with their new texture.
- `Assets/_Project/Art/ModernWarfare/Visuals`: 17 separate visual prefabs, centered horizontally and grounded at local Y=0. Source proportions are preserved. Light vehicle, tank and weapon forward axes are aligned to Unity +Z.
- `Assets/_Project/Data/ModernWarfare/Prefabs`: 12 gameplay prefabs now have an `Installed Visual` child: Person, LightVehicle, Tank, Headquarters, Depot, Barracks, Laboratory, Workshop, Medical, Tent, Turret and CrystalMine.
- Rifle, AntiTank, MedicBackpack, ResearchBackpack and Shovel remain available separately and are now attached through the generated profession animation visuals.

Gameplay root GUIDs and definition references are retained. Legacy model renderers were removed from the copied gameplay prefabs; their transform hierarchy and functional references were retained. Existing selection visuals and health bars were excluded from that removal. Navigation footprints remain unchanged; visuals are fitted to the prototype's current footprint sizes rather than changing unit balance. Root collider heights are adjusted where the existing collider shape permits, and muzzle/HP/vehicle crew anchor positions are fitted to the new visuals.

Pre-integration gameplay prefab text backups are in `Docs/Validation/ModelIntegrationBackup`. Some source buildings already had a null optional selection-ring reference; validation compares that state with the backup rather than claiming a new lost reference.

## What is missing

All 17 supplied assets contain one static mesh, zero skinned bones and zero animation clips. Generated procedural mesh poses now animate infantry and mechanical parts; see `ModernWarfareAnimation.md`. This does not add an authored humanoid rig to the source FBX.

For higher quality humanoid animation, supply a rigged/skinned FBX and compatible clips: Idle, Walk/Run, Attack, Death, gather, build/repair and healing. Unity's Humanoid import setting alone does not create bones or skin weights.

The vehicle/turret source assets are single meshes. Generated presentation assets split their mechanical parts approximately; tank tracks use moving cleat overlays. Authored separate parts would improve their quality.

Only base-color texture files were supplied. Separate normal, roughness/metallic or AO maps can improve the material later, but are not required for these static visuals to render.

## Editor tools

Under **Tools > Modern Warfare > Models**:

1. **Import and audit Meshy models** rebuilds static visual/material setup and writes the source triangle/rig/clip inventory. It preserves visual prefabs marked with generated animation bounds; regenerate those through the Animation menu after replacing source models.
2. **Apply installed model visuals** reapplies visual prefabs to the existing gameplay roots.
3. **Render model contact sheet** renders the separate visual assets for inspection.

The prototype scene preparation tool now reapplies installed visuals at the end, so regenerating its gameplay data does not silently revert to the old temporary models. Keep custom visual work under the separate Art folder.

## Actual validation

- Editor validation passed for all 12 installed gameplay prefabs: renderer, texture, grounded bounds, root authoring and original selection references.
- Play Mode validation passed: the local match baked/started with 12 people; a new-model person moved at least 1.5 metres; HP remained 100 and population remained 12. No runtime errors were captured. AI was disabled.
- Contact sheet: `Docs/Validation/ModernWarfare-models.png`.
- World-camera render: `Docs/Validation/ModernWarfare-model-game.png` (camera render only, not a UI screenshot).
- Reports: `ModernWarfare-model-inventory.md`, `ModernWarfare-model-installation.md`, `ModernWarfare-model-validation.txt`, `ModernWarfare-model-playmode.txt` under `Docs/Validation`.

The original model integration check is separate from animation validation documented in `ModernWarfareAnimation.md`. Neither accepts the previously recorded crowded construction/boarding issue, a complete gameplay regression, PvP or a player build. The outstanding gameplay issue remains in `Docs/Validation/ModernWarfare-open-issues.md`.
