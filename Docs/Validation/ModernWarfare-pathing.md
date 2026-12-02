# Facility movement validation — 27 November 2026

Unity 6000.3.13f1, local ModernWarfare scene. No player build or PvP acceptance was run.

## Fault and correction

The researcher repeatedly targeted the nearest lab corner, where idle people and passing miners blocked the approach. Navigation had a valid field, but local avoidance stopped the person and research remained at 90 seconds with zero staff. The retained `ModernWarfare-pathing-before.txt` records the position, preferred/actual velocity, grid and neighbors.

`ModernApproach` now finds an accessible standing position using the existing legal navigation edges, terrain footprint clearance and occupied unit positions. It follows clear waypoints and replans after a stall. Hidden enemy units are excluded from route planning. No position is teleported and no work is performed outside the original interaction range.

An intermediate waypoint also exposed the normal stopping distance (0.703125 m in this scene) being larger than a short corner step. Facility movement temporarily uses 0.1 m precision and restores the original stopping distance when the job ends/changes.

Construction uses the same modern approach. If idle allies physically close every exit, only owned, unassigned, allocation-eligible people may walk aside along a clear legal segment. Direct orders, combat targets, healing targets, active jobs, trainees and crew are protected. Permanently blocked routes wait with task feedback.

## Completed checks

All **102 isolated assertions passed** on the final movement implementation:

| Suite | Assertions | Retained report |
|---|---:|---|
| Facility approach / yielding | 17 | ModernWarfare-approach-checks.txt |
| Core rules | 19 | ModernWarfare-checks.txt |
| Staffing / research / healing | 20 | ModernWarfare-staffing-checks.txt |
| Vehicle / crew / Recovery | 20 | ModernWarfare-vehicle-checks.txt |
| B tents | 11 | ModernWarfare-faction-checks.txt |
| Repair / capture | 15 | ModernWarfare-maintenance-checks.txt |

The paid integrated work loop also **passed all nine phases**, with no captured runtime errors: original people train, build a lab, staff and finish research, build/staff a workshop, manufacture an empty vehicle, board a separate driver, exit/reboard the same person and move the crewed vehicle at least three metres. Population remains 12. See `ModernWarfare-paid-work.txt`.

The paid core loop **passed all seven phases**, with no captured runtime errors: bootstrap, mining/deposit/recruitment, depot construction, five same-entity trainees, cross-map reveal, projectile destruction of the final HQ and a fresh replay restoring 12 recruits / 600 crystal. See `ModernWarfare-paid-core.txt`.

These Play Mode runners use normal paid commands and test-only time acceleration. They do not inject resources, health, technology progress or unit positions. Isolated geometric route fixtures are separate from these runtime scenarios.

## Limits

The movement fix does not override a player's protected orders to force a path open. This validation does not establish long-match balance, a 45-minute soak, formal map symmetry or PvP. Autonomous AI results are recorded separately in `ModernWarfare-ai.txt` when available; the two paid loops alone do not prove AI acceptance.
