# H85 to H88: a ship comes back exactly where it stood, and beside it only when its place is taken

Owner ruling 2026-12-29 (design review items 7 and 8, todo DESIGN-REVIEW-2026-12-23; rule in the flight recorder design
13.4). FLOWN 2026-12-29 on a68e2e3ab4: H85, H86, H87 green on their first flight; H88's cell passed, its
recording count was a guess (8 to 9; the boot's optimizer pass makes the host's 8 recordings 11, as on TP-6 and V23M)
and is pinned at 11, green on `2026-12-29_2207` (71ca88a0e1). Four new in-game categories of FLIGHT cells (`ShipPlaceInGameTests`; two in H87, one in each other), so
no pinned tally moves, and the synthetic preset `base-modules` (`SyntheticRecordingTests.BaseModuleRecording`: two copies
of the `miner-rover-landed` rover beside it, 6 and 12 m away). The shapes, the search for a level spot and the wiring are
xUnit (`SpawnPlaceTakenTests`); only a live game has the colliders, the ground and the physics.

Two older cells ask for the place the way the spawn now does, with the ship's own shape and 0.25 m, and put their
recorded end inside the parked ship instead of under it: `EvaSpawnWalkbackOnOverlap` (H20) and
`NonEvaSpawnWalksBackOffActiveVessel` (SB-1); SB-2 asks the same way. Flown with the new lanes, since they spawn
ships beside others: H20 (`_2107`), SB-1 (`_2108`), SB-2 (`_2109`), SOS-1 (`_2110`), TSS-3 (`_2112`), EVA-6 (`_2114`)
EVA-9 (`_2115`), EVA-10 (`_2120`), RSC-3 (`_2128`) PASS. RLH-9 was red on `2026-12-29_2124`, before any ship was placed
(todo LANDED-ROVER-HOST-BREAKS-WHEELS-AT-LOAD), and passed unchanged on `2026-12-29_2208` (71ca88a0e1).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| H85-base-modules-back-beside-the-player | operator by the calibration discipline (stock-minimal, `miner-rover-landed`; LIVE-PROVEN 2026-12-29; tag `flown`) | **`2026-12-29_2055` PASS.** Two modules 6 m apart near the player come back within 0.3 m of where they stood, whole, and never stray 1 m while they load | D14 kerbin, sandbox, scene-flight |
| H86-base-modules-back-while-away | operator by the calibration discipline (stock-minimal, `miner-rover-landed` + `base-modules`; LIVE-PROVEN 2026-12-29; tag `flown`) | **`2026-12-29_2057` PASS.** The same for two that come back while the player is in the Tracking Station, 6 m from a parked rover and from each other; then the visit | D6 spawn-at-end-pid-dedup; D14 kerbin, warp-rails, scene-ts, scene-flight, sandbox |
| H87-lander-beside-its-taken-place-flat | operator by the calibration discipline (stock-minimal, `miner-rover-landed`; LIVE-PROVEN 2026-12-29; tag `flown`) | **`2026-12-29_2059` PASS.** A lander near the player whose place is taken comes back whole and upright on the nearest level spot beside it, and in its own place once that is free; the parked ship is not touched; two ships of one track that come back in one frame stay apart | D14 kerbin, sandbox, scene-flight |
| H88-lander-beside-its-taken-place-slope | operator by the calibration discipline (stock-minimal, `mun-landing-recorded`; LIVE-PROVEN 2026-12-29; tag `flown`) | **`2026-12-29_2207` PASS.** The same on a slope on the Mun: the lander stands square on the ground of its new spot | D14 mun, sandbox, scene-flight |
