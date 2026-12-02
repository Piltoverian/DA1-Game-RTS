# Modern Warfare RTS — local A/B prototype

Design source: Modern Warfare RTS GDD.docx v1.1 (26 November 2026), read before implementation. Current user scope: finish local play versus AI first. PvP completion and exporting builds are deferred until requested. C is reserved. All GDD numbers remain tuning proposals.

## Launch

Use Unity **6000.3.13f1**, open `Assets/_Project/Scenes/ModernWarfare.unity`, and press Play. Select A/B independently for both sides (mirror matches supported), enable AI and start. Each side starts with a completed HQ and barracks, 12 recruits and 600 crystal. Destroy every completed enemy HQ to win. Unfinished HQs do not prevent defeat; simultaneous loss draws. The end screen offers replay and faction selection.

The scene, SubScene, registry, data and prefabs use separate ModernWarfare paths. Main remains the older Gold/Wood/Food demo. **Tools > Modern Warfare > 1. Prepare prototype scene** regenerates modern content from existing assets and proposed defaults; use intentionally because it resets generated content. Normal play does not require regeneration.

## Controls

- Click/drag-select. Right-click ground to move, a revealed crystal mine to gather, a construction site to build, or a revealed enemy to attack.
- A then right-click: attack-move for Combat people and crewed vehicles; other professions move to the destination. Ctrl+0–9 stores groups; 0–9 recalls living owned units outside vehicles.
- The bottom command dock places buildings and recruits at barracks. A Recruit builds; only one builder contributes per construction site.
- Select people to see HP, profession, task, training and carried crystal in the right panel. Career buttons send the same person to an owned barracks or eligible forward tent. Time starts after arrival. Cancel preserves the old profession and loses the fee.
- Select a mine or staffed building to allocate eligible idle people. Direct orders, training, fighting and vehicle occupants are protected. Allow allocation releases direct-order protection.
- People approaching facilities route to a free standing position and replan when stalled. Unassigned idle allies may step aside to open a blocked entrance; protected direct orders and active jobs are not taken over. Construction uses the same approach logic in the modern scene.
- Select a lab to research/cancel. One shared technology queue; up to three actual researchers contribute across owned labs.
- Select a workshop to allocate Combat makers, manufacture empty vehicles, or select repair mode. Makers remain at the workshop and are separate from drivers.
- Select Combat people to board an empty owned vehicle. They approach and reserve seats. Select the vehicle to exit safely. The original people return; no cloning. Empty vehicles cannot move or fire; a one-person tank moves at half speed without firing.
- Select Combat people to capture the nearest revealed empty enemy vehicle. Enough people must stand beside it continuously for five seconds. Damage interrupts capture.
- Select a Medic and right-click an owned person to prioritize healing. Healing waits three seconds after damage. A staffed medical building provides stronger area healing.
- A: research Recovery, then toggle the tank mode. A three-second transition permits a single-crew tank to withdraw at 80% speed without firing. Boarding/exiting is faster near an owned completed workshop.
- B: unlock and build at most two forward tents; assign a Combat operator, then change professions there at 1.5x normal time. Tents do not recruit, receive resources or research.
- Surrender is in the right panel. Replay resets the local world and returns to faction selection.

## GDD implementation checklist

| Area | Local implementation |
|---|---|
| Movement/combat | Existing ECS, flow-field/ORCA, projectiles/HP/death; profession and crew gates; attack-move |
| Economy | Crystal only (legacy Gold enum internally), 10/load, 15 seconds, six active miners per mine; 6000 home stock and 4000 other nodes |
| Interruptions | Depleted/unreachable mine stops with feedback, no automatic alternate mine; cargo retained while no valid depot exists |
| Construction/recruitment | Paid placement and recruitment, one contributing builder, 75% construction cancellation refund |
| Population | 50 including paid recruit queues and vehicle occupants; equipment itself costs no population |
| Victory | All completed HQs count, unfinished do not; surrender/draw, gameplay freezes after result, fresh replay |
| Careers | Same-entity Recruit/Combat/Medic/Research; arrival, paid training, cancellation/facility-loss cleanup; no experience or levels |
| Allocation | Eligible idle people, physical arrival, reservation cleanup on death/task change/facility loss |
| Research | One global queue, three researcher maximum, 1/1.75/2.25 rates, lab loss preserves progress, cancellation refunds 50% |
| Workshop | Basic/heavy unlocks, staffed production at 1/1.5 rates, paid queues, empty light/tank output, collision-aware exit |
| Crew | Separate makers/drivers, physical timed boarding/exit, repeated boarding, empty/partial crew restrictions and casualties |
| Maintenance | Owner-only paid repair and post-damage delay; continuous empty enemy vehicle capture transfers ownership |
| Other combat jobs | Medic/medical healing and delay, anti-tank training/damage modifiers, staffed turret firing |
| Factions | Independent A/B including mirrors, A Recovery/near-workshop crew benefit, B staffed limited forward tents |
| Fog/map | Existing fog, revealed target requirement, separate 160 m test map with six home/expansion/contested mines |
| AI | Normal paid gathering, construction, recruitment, careers, research, manufacture, boarding, scouting and visible-target attack |
| PvP | Existing transport retained; modern RPC replication and two-process acceptance deferred by user |

Implementation presence is separate from acceptance. See retained test reports for actual scenarios completed.

## Data and temporary art

`Assets/_Project/Data/ModernWarfare/Rules.asset` centralizes costs/times/staffing/faction proposals. Separate unit/building definitions and registry preserve the old demo. Unspecified HP, speed, range and vision values are explicitly trial settings in ModernWarfareConfig.

Unity/packages/pipeline were not upgraded. URP 17.3, Entities 1.4.5, NetCode 1.14.3 and Physics 1.4.5 remain installed. No external assets were downloaded or bought.

- People use Worker visuals and existing projectiles.
- HQ/barracks/depot use existing buildings, materials and icons. Lab/workshop/medical/tent reuse barracks visuals; turret uses DefenseTower.
- Light/tank bodies are primitives on compatible gameplay roots. Crystal uses TempGold.
- Terrain, selection rings, HP bars and command dock are reused. Modern HUD is prototype IMGUI with ASCII Vietnamese for font compatibility.

Replace only visual children. Preserve the gameplay root, authoring, ownership, HP, movement and task components. Rebind explicit model/collider/selection/muzzle/entry/exit/HP references when needed; verify footprints and movement diameter. Model names and animations do not drive gameplay. Replacing visuals must not recreate people, change owner, or reset HP/profession/crew.

## Validation and remaining acceptance

**Tools > Modern Warfare > 2. Check rules** runs isolated ECS fixtures: core rules, staffing/research/healing, vehicle lifecycle, B tent and maintenance. Separate paid Play Mode runners exercise integrated behavior:

The facility approach regression suite also covers occupied corners, collision-free waypoints, legal navigation edges, fully blocked routes, protection from automatic yielding and restoration of normal stopping distance. Retained reports distinguish these isolated checks from integrated Play Mode results.

- ModernWarfareTools.VerifyLocalWork: regenerate, paid careers/lab/research/workshop/manufacture, original driver board/exit/reboard, crewed attack-move.
- ModernWarfareSmoke.Begin: paid mining/recruitment/building/training, cross-map reveal, projectile damage, final-HQ victory, fresh replay.
- ModernAISmoke.Begin: independent AIs using normal paid orders and visible targets; no money/HP/progress injection. Time acceleration is test-only.

Current reports: `Temp/ModernWarfare`. Retained evidence: `Docs/Validation`. Runner existence alone is not a PASS; reports state actual outcomes. Batch Editor checks are not exported player builds.

On 27 November, an autonomous local AI match completed at 826.7 simulation seconds, winner 1, with two observed workshops and two vehicles. Intermediate telemetry records an original crew member aboard for each side, and faction B completed/staffed its forward tent. No runtime errors were captured. See `Docs/Validation/ModernWarfare-ai.txt` and `ModernWarfare-ai-crewed-vehicle.txt`. Periodic telemetry in these reports can precede the final result by up to ten wall-clock seconds; the Winner field comes from the final match result.

AI changes reserve funds for basic research and workshop development, postpone heavy research until a workshop and vehicle exist, count assigned miners before assigning additional people, explicitly reserve a construction worker, and reuse non-fighting AI rally units for maker/crew orders. Rally positions are moved away from the immediate base entrance. Vehicle boarding now uses the same collision-aware approach as staffed jobs.

Not yet accepted: 30–45 minute balance, 45-minute soak, formal map symmetry/two-flank/travel-time measurements, final art and PvP. No player build has been exported under the current instruction.

## Reserved C

No C menu, asset or gameplay is enabled. Future extension can add a CivDef sharing the baseline, two-person turret reservation, eight-second fortify transition and 25% incoming damage reduction while fully staffed, with corresponding UI/tests. No profession levels are needed.
