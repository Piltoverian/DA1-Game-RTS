# Modern Warfare post-merge completion plan

Updated 11 December 2026. Reviewed starting at commit `5a93bc8` (including `526159d` and `7c93f00`). User priority: finish a complete playable local match, inspect the merged PvP foundation and record necessary integration changes. No player build requested.

## Local completion

1. Re-run isolated rules and network regressions against the merged code. Baseline rules passed. Added regressions for construction visuals/authority in separate worlds and for finished career orders releasing allocation/yield protection.
2. Fixed crowded facility access without interrupting active direct orders. Completed career and finished construction orders now release protection; training restores normal stopping distance. Unfinished training, queued building work and ordinary direct orders remain protected. Regression checks cover the release boundaries.
3. Paid careers → lab/research → workshop/manufacture → separate original driver boarding/exiting/reboarding → crewed movement passed all nine phases again after the builder completion change, with population remaining 12 and no captured runtime errors.
4. Paid mining/recruitment/building/training → cross-map reveal → projectile HQ destruction → result → fresh replay passed all seven phases on 11 December. Five original people trained, population stayed 13 after paid recruitment, and replay restored 12 people / 1800 crystal. The runner reads the active Rules rather than a hard-coded original preset.
5. Independent AIs passed a complete match at 424.6 simulation seconds, winner 1, with no captured runtime errors. Both sides built workshops and boarded original vehicle crew; B completed its tent. Current reports are retained separately from November evidence. Inspecting the end/replay UI is the final presentation check.
6. Update the launch guide, active tuning and remaining limitations from actual results. Keep existing model/animation/UI work and untracked recovery scenes.

## PvP merge audit

Merged changes include Barracks ghost/owner setup, sample resource ghosts, production ECB scoping and construction client rendering. Retain these changes. A construction regression was found and fixed: client worlds were excluded by the authoritative gameplay gate, and rendering depended on the global default world's server flag. Construction now uses its own world flags; clients render received progress without writing construction phases.

The full NetworkingProtocolChecks aggregate passed, including seed/rejoin/world lifetime, incremental/shared placement, timing, catalog, neutral memory and terrain staging; the general networking suite within it has 37 assertions. Nine additional assertions verify local/client construction visuals/authority and completed-builder release. These are isolated-world tests, not a two-client session.

Modern Warfare still needs the following before calling PvP complete:

- Extend the existing authenticated command RPC path for career/anti-tank training, staffing, shared research, vehicle manufacturing, boarding/exiting, capture, Recovery mode, attack-move and surrender. `CommandType` currently only has Move, TargetTo, Progression, Build and PlanBuild. Modern HUD buttons deliberately disable several actions in client/server worlds.
- Replicate the modern match result, faction selection, staffing/research/manufacturing state and crew occupancy/visibility. `MatchResult` is currently local data; enabling Ghost ownership on a building alone does not cover these states.
- Validate every modern dynamically spawned prefab in the ghost collection, owner initialization and population accounting. Verify that hiding a boarded person via entity enable/disable yields the intended state on both clients without cloning.
- Keep host authority for payment, damage, career prerequisites, ownership, seats, research and victory. Client presentation must remain separate from authoritative simulation.
- Replace the local-only world-dispose/replay path with network-session-aware restart behavior before exposing replay to a network match.
- Accept host + remote client separately: shared seed/bootstrap, both players' input, paid construction/recruitment, modern commands, fog restrictions, casualties and final result. No exported build will be created without the user's request.

These integration items are recorded for the next PvP phase; the merged foundation is not being replaced or treated as proof that all modern gameplay already works over the network.

## Acceptance limits

Current work targets a playable prototype with the existing faster-demo preset. Long-match balance, a 45-minute soak, formal map symmetry/flank timing and exported-player validation remain separate acceptance items. No final-art or faction-C expansion is included.
