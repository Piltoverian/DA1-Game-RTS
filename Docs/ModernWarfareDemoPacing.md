# Faster local demo pacing

The active Modern Warfare rules use a faster demo preset. It shortens waiting without changing global time scale, movement/navigation, prices, population, HP or weapon damage. Both players use the same rules.

| Setting | Before | Demo |
|---|---:|---:|
| Starting crystal | 600 | 1,800 |
| Gather load | 15s | 6s |
| Recruit | 15s | 6s |
| Learn / change / revert career | 10 / 15 / 5s | 4 / 6 / 2s |
| Anti-tank training | 10s | 4s |
| HQ / depot / barracks construction | 90 / 30 / 40s | 35 / 12 / 16s |
| Laboratory / workshop / medical | 45 / 50 / 40s | 18 / 20 / 16s |
| Tent / turret | 25 / 30s | 10 / 12s |
| Basic / heavy mechanization research | 90 / 180s | 30 / 60s |
| Recovery research | 60s | 20s |
| Light vehicle / tank manufacture | 35 / 75s | 14 / 30s |
| Board / fast board | 2 / 1s | 1.25 / 0.75s |
| Vehicle mode switch / capture | 3 / 5s | 1.5 / 3s |

Research/manufacturing staff multipliers and the expeditionary tent training penalty still apply. Training timers still begin after arrival; facilities still need their normal staffing and prerequisites. Starting people remain 12 and the population cap remains 50.

Source: `Assets/_Project/Data/ModernWarfare/Rules.asset`. Bootstrap crystal, gather time, recruit workload and all eight construction workloads are synchronized into their separate definition assets. HUD labels read the actual baked rules rather than hard-coded old durations. Start a new match for the new bootstrap funds and baked settings.

Use **Tools > Modern Warfare > Demo > Apply faster demo pacing** to reapply. **Restore pre-demo rules** restores the snapshot in `Validation/ModernWarfare-rules-before-fast-demo.json` and synchronizes the definition assets. Prototype scene preparation already reads the active rules, so it retains this tuning.

This preset does not resolve the existing crowded construction/boarding issue in `Validation/ModernWarfare-open-issues.md`. AI development, PvP and player builds remain outside this change.
