# Local gameplay follow-up

## 11 December 2026 update

The crowded construction/boarding regression below is resolved in the current paid work scenario after the PvP merge (`5a93bc8` plus the completion changes). Completed career orders now release direct-order protection and restore normal stopping distance. This permits idle graduates to yield; active training and ordinary protected direct orders remain protected by regression checks.

The current scene with its existing faster-demo preset passed all nine integrated work phases, including lab research, workshop construction, actual maker arrival, paid empty vehicle manufacture, separate original driver boarding, safe exit/reboarding and crewed attack-move. Population stayed 12 and no runtime errors were captured. Evidence: `ModernWarfare-postmerge-paid-work.txt`. This establishes the recorded scenario, not that every possible player-created blockade can be traversed.

Current follow-up and modern PvP gaps are tracked in `../ModernWarfarePostMergePlan.md`. No player build was exported.

## Historical failure

Recorded 2026-11-27, per user request. AI completion is paused; model integration may proceed.

- Latest paid work regression did not complete. It reached phase 3 (laboratory research completed and workshop construction ordered).
- Builder remained GoingToSite near (50.95728, 7.001969) on XZ, reporting a blocked entrance. Funds were sufficient. No runtime exception was captured in the retained snapshot.
- Latest approach fixture suite passed 20 assertions; this does not establish integrated movement acceptance.
- Earlier paid core/work loops passed, but the latest changes have not passed the full work/boarding regression. Do not mark this issue resolved or discard it based on those earlier reports.
- Follow-up: inspect crowding/reservation cleanup and completed training retaining DirectOrder protection; confirm with evidence before changing behavior. Then rerun paid construction, boarding, exit/reboarding and normal direct movement protection.
- No additional AI work, PvP completion or player build requested at this point.
