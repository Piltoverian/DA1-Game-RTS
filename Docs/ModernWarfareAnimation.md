# Prototype animation integration

Implemented for the local Modern Warfare scene on 27 November 2026. The supplied Meshy FBX files remain static, unskinned sources. Animation is generated in the Editor as shared mesh poses, then selected by the ECS presentation system. No external animation pack or humanoid rig was supplied.

## Available motion

| Object | Presentation |
|---|---|
| Infantry | Breathing idle, distance driven walk, rifle/launcher aiming and shot recoil, falling death |
| Recruit | Shovel equipment during actual gathering/building/repair |
| Medic | Medic backpack; healing gesture when a patient is assigned |
| Researcher | Research backpack; work gesture after reaching the assigned workplace |
| Light vehicle | Four rotating wheels, chassis motion, independent turret aim/recoil, shot flash, death effect |
| Tank | Moving tread cleat overlays, chassis motion, independent turret aim/recoil, shot flash, death effect |
| Defense | Base stays fixed while the upper gun aims/recoils; shot/death effects |

Rifle, launcher and profession gear visibility follows the existing profession and assignment. Shot flashes follow successful projectile spawns, rather than an arbitrary repeating timer. Walking, wheels and tracks use travelled distance; stopped mechanical parts preserve their angle. Death visuals last 2.5 seconds without retaining a gameplay entity, collider or population slot. Visibility checks also apply to death visuals.

This presentation does not move gameplay roots or use root motion. Declared rest bounds preserve existing placement/nav footprints when an animation pose or equipment extends outside the body. Gameplay death/damage/production timing is retained.

## Assets and maintenance

- Generated libraries and meshes: `Assets/_Project/Art/ModernWarfare/Animation`.
- Animated visual prefabs: `Art/ModernWarfare/Visuals/Person`, `LightVehicle`, `Tank`, `Turret`.
- Runtime: `ModernMotionLibrary`, matching authoring components, `ModernMotionSystem` and `ModernDeathMotionSystem` under `Scripts/Runtime/Presentation`.
- Editor generation/verification: `ModernAnimationSetup` and `ModernAnimationChecks`.

Under **Tools > Modern Warfare > Animation**, run **1. Generate prototype animation** after replacing source models, **2. Check generated animation**, then **3. Render animation pose sheet**. Generation also reapplies the visuals to the gameplay prefabs. Stop Play Mode before generation. This menu generates assets; it does not build a player executable.

The Models import/audit tool preserves animated visual prefabs. Normal prototype scene preparation reapplies them. Original files in Downloads are untouched.

## Validation and limits

Asset/state/mechanical assertions are recorded in `Validation/ModernWarfare-animation-checks.md`. They cover library bounds/material references, deforming gait, role gear, actual work states, wheel/tread stopping, independent turret/flash aim, fixed defense base and unchanged gameplay transforms. Mechanical state checks use an isolated ECS fixture.

`Validation/ModernWarfare-animation-playmode.txt` records the integrated local Play Mode check: bootstrap of 12 people, movement with changing rendered gait frames, preserved HP/population, an actual projectile with damage and attack pose, gameplay death with temporary visual retention, and automatic cleanup. Combat profession, enemy target and lethal HP are explicitly injected for this animation fixture; this does not validate paid training or the whole gameplay loop. AI is disabled.

Pose sheet: `Validation/ModernWarfare-animation-poses.png`. Runtime camera render: `Validation/ModernWarfare-animation-game.png` (no UI). Generation report: `Validation/ModernWarfare-animation-generation.txt`.

Pose sheet order, left to right: row 1 infantry idle/walk/attack/gather; row 2 build/heal/research/death; row 3 light vehicle move/aim/death and tank move; row 4 tank aim/death and defense aim in two directions. The fourth Animation menu command runs the integrated Play Mode fixture and exits Play Mode when finished.

These are procedural prototype motions. Limb weighting, hand grips, mechanical mesh cuts and tread overlays are approximate. The original tank track surface is static beneath the moving cleats. An authored rig/skin and separate wheel/turret/track meshes are still appropriate for production quality. Vehicles and defense motion have isolated presentation coverage; the integrated animation smoke specifically exercises infantry.

The existing crowded construction/boarding problem remains unresolved in `Validation/ModernWarfare-open-issues.md`. No further AI work, PvP completion or player build is included.
