# CAM-1 to CAM-3: Camera Tools Continued films the watched ship in a Mission Rewatch and stays off in a near watch

Branch `agent/project-thread-sqcpa4`, todo CAMERA-TOOLS-IN-WATCH, `design-far-watch.md` 7.10. HUL-1's
host on `modded-parts`, which now pins the mod (1.37.1; no parts, idle until started). A fly-by camera
at orbital speed must stray under 2 m from its place while the ship flies kilometres off, the chase
camera stays by the ship, V and the mod's End key give the watch view back. CAM-2
films a launch, near the ground, from MRW-1's fixture; CAM-3 is the
distant watch, on FW-30's overlap loop. CAM-1 is green; CAM-2 and CAM-3 are owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CAM-1-camera-tools-in-watch | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`; tag `flown`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_0132` PASS attempt 1** (299 s, 868f736b3; todo CAMERA-TOOLS-IN-WATCH). The fly-by camera strayed at most 0.2 m while the ship went past it at 136 m to 14.5 km. Kerbal X recorded for 60 s in orbit and committed; in a Mission Rewatch of it a Camera Tools fly-by stands still while the ship passes, the chase camera stays by the ship, V and End give the watch view back; in a near watch the mod stays off | D14 kerbin, sandbox, scene-flight |
| CAM-2-camera-tools-launch | operator by the calibration discipline (modded-parts, `b1-pad-craft`; not yet green) | **AUTHORED 2026-12-24** (todo CAMERA-TOOLS-IN-WATCH). `2026-12-25_0157` INVALID(mission): B1's pad hop crashes on this install (its canopy tore at 3.9 km after an apoapsis of 21.3 km), before any watch; since then the lane lights the booster by `PartAction` and leaves the ship in the climb. A launch, then its Mission Rewatch with Camera Tools: the chase camera from the countdown through the liftoff, over the ground, and a fly-by that stands still while the ship climbs past | D14 kerbin, sandbox, scene-flight |
| CAM-3-camera-tools-path-and-next-lap | operator by the calibration discipline (modded-parts, `kerbin-splashdown-overlap-loop`; not yet green) | **AUTHORED 2026-12-24** (todo CAMERA-TOOLS-IN-WATCH). `2026-12-25_0223` PARSEK-FAIL(expectation) at 868f736b3, a real defect: the standing camera strayed 21.6 m by float rounding while the ship flew 340 km away; its place is a double since then. In that run the chase camera lost the ship for about a second under 10x warp, where the ship turned 64 degrees after a burn of 5 s: the mod's chase follows the nose with its own lag, and is not checked. FW-30's distant watch with Camera Tools: a path of two keys, the chase camera under 10x warp, a fly-by placed again at the next copy after W, and the mod off after the hand-back to a near watch | |
