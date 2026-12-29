# H85 to H88: a ship comes back exactly where it stood, and beside it only when its place is taken

Owner ruling 2026-12-29 (design review items 7 and 8, todo DESIGN-REVIEW-2026-12-23; rule in the flight recorder design
13.4). AUTHORED 2026-12-29, never flown. Four new in-game categories of FLIGHT cells (`ShipPlaceInGameTests`; two in H87, one in each other), so
no pinned tally moves, and the synthetic preset `base-modules` (`SyntheticRecordingTests.BaseModuleRecording`: two copies
of the `miner-rover-landed` rover beside it, 6 and 12 m away). The shapes, the search for a level spot and the wiring are
xUnit (`SpawnPlaceTakenTests`); only a live game has the colliders, the ground and the physics.

Two older cells ask for the place the way the spawn now does, with the ship's own shape and 0.25 m, and put their
recorded end inside the parked ship instead of under it: `EvaSpawnWalkbackOnOverlap` (H20) and
`NonEvaSpawnWalksBackOffActiveVessel` (SB-1); SB-2 asks the same way. To be flown with the new lanes, since they spawn
ships beside others: H20, SB-1, SB-2, SOS-1, TSS-3, EVA-6, EVA-9, EVA-10, RLH-9, RSC-3.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| H85-base-modules-back-beside-the-player | operator by the calibration discipline (stock-minimal, `miner-rover-landed`; never flown) | Two modules 6 m apart near the player come back within 0.3 m of where they stood, whole, and never stray 1 m while they load | D14 kerbin, sandbox, scene-flight |
| H86-base-modules-back-while-away | operator by the calibration discipline (stock-minimal, `miner-rover-landed` + `base-modules`; never flown) | The same for two that come back while the player is in the Tracking Station, 6 m from a parked rover and from each other; then the visit | D6 spawn-at-end-pid-dedup; D14 kerbin, warp-rails, scene-ts, scene-flight, sandbox |
| H87-lander-beside-its-taken-place-flat | operator by the calibration discipline (stock-minimal, `miner-rover-landed`; never flown) | A lander near the player whose place is taken comes back whole and upright on the nearest level spot beside it, and in its own place once that is free; the parked ship is not touched; two ships of one track that come back in one frame stay apart | D14 kerbin, sandbox, scene-flight |
| H88-lander-beside-its-taken-place-slope | operator by the calibration discipline (stock-minimal, `mun-landing-recorded`; never flown) | The same on a slope on the Mun: the lander stands square on the ground of its new spot | D14 mun, sandbox, scene-flight |
