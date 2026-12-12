# Post-merge validation — 11 December 2026

Base revision: `5a93bc8`, with the completion fixes in the current working tree. Unity 6000.3.13f1, actual Editor Play Mode, existing modern scene/models/animations and faster-demo preset. No scene regeneration, package upgrade or exported player build.

## Changes under test

- Clients display replicated construction progress using their own world; only local/server simulation changes construction phases.
- Finished career orders release allocation/yield protection and restore stopping distance. Active training and ordinary direct orders remain protected.
- Finished builders release protection once no queued/nearby construction remains. This clears a crowded entrance without taking an active job from anyone.
- The core runner reads active starting crystal, and periodically records actor/task/movement diagnostics. It does not change the active preset to satisfy an assertion.

## Isolated checks

| Suite | Result |
|---|---|
| Core rules and career completion | PASS 22 |
| Facility approach/yielding | PASS 20 |
| Staffing/research/healing | PASS 20 |
| Vehicle/crew/Recovery | PASS 20 |
| Faction B tent | PASS 11 |
| Paid repair/capture | PASS 15 |
| Construction client/local authority and builder completion | PASS 9 |
| NetworkingProtocolChecks aggregate | PASS all ten constituent suites |

The modern isolated suites total 117 assertions. See `ModernWarfare-postmerge-network-details.txt` for network suite results; these do not establish two connected client acceptance.

## Integrated Play Mode

| Scenario | Current outcome | Retained evidence |
|---|---|---|
| Paid core: gather/deposit, recruit, depot, five same-entity careers, cross-map reveal, projectile HQ kill and fresh replay | PASS all 7 phases; no captured runtime errors | ModernWarfare-postmerge-paid-core.txt |
| Paid staffed work/vehicle: lab, research, workshop, maker, empty vehicle, separate original driver boarding/exit/reboard and movement | PASS all 9 phases after builder-completion fix; population stayed 12; no captured runtime errors | ModernWarfare-postmerge-paid-work.txt |
| Autonomous AI match | PASS at 424.6 simulation seconds, winner 1; peak reserved population 24; two workshops and two vehicles observed; no captured runtime errors | ModernWarfare-postmerge-ai.txt; ModernWarfare-postmerge-ai-crewed-vehicles.txt |

Core replay verified a new world with 12 recruits, 1800 crystal and an unfinished match result. Both AIs physically boarded original crew members; faction B completed its forward tent. In these reports the periodic actor snapshot can precede the final outcome; the phase PASS lines and final Winner field describe the assertions at completion. For example, the AI report's last periodic snapshot still shows 600 HP on the losing HQ, before its destruction triggered the final result.

Runners use normal paid commands with no money/HP/progress injection or actor teleportation. Core/work use 2x time and AI uses 5x, confined to the tests. Normal gameplay remains at 1x. Isolated geometry fixtures are separate from integrated Play Mode.

## Reproduce

With no dirty scene and outside Play Mode, run `ModernWarfareTools.CheckPostMerge`, `ModernWarfareSmoke.Begin`, `ModernWorkSmoke.Begin` and `ModernAISmoke.Begin` separately. Stop Play Mode between scenarios. `Temp/ModernWarfare` holds current results; copy them before clearing Temp. Do not invoke `VerifyLocalWork` unless intentionally regenerating modern content.

## Limits

No two-client/network-modern-command, 45-minute soak, long-match balance, formal map symmetry/flank timing or exported-player acceptance is claimed. Modern PvP integration tasks are in `../ModernWarfarePostMergePlan.md`. Existing Visual Scripting editor cache warnings about a missing Readme type were observed; integrated runtime error collection is reported per scenario.
