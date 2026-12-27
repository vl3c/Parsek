# SWK-1, SWK-2 and TSW-1: the switch keys between two ships of one mission, and the Tracking Station's Warp to Spawn

Authored 2026-12-27 from a reading of the code and of decompiled stock; all three are green. Two things a player does all the
time had no lane: stock's own [ and ] keys between two ships of the mission being recorded, and the Warp to Spawn button in the
popup of a ghost in the Tracking Station. Both needed a small verb: `CycleVessel key=true` answers the one key read of stock's
`VesselSwitching.Update` and lets that Update run, and `TrackingStationWarpToSpawn` clicks the ghost and presses the popup's
button through its own handler and its own enabled condition (contracts in `../design-autotest-command-seam.md`). The other half
of the switch gap, a ] press onto a loaded ship of an earlier mission, is SWC-2's and got no new lane.
All three start from the committed `lab-lko-tender-rcs` with ESP-1's times. Every log line they ask for was checked against a
sample built from the C# format string and against bad samples; that proves the patterns, not the flights. The structure block
is report-only.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SWK-1-switch-keys-between-a-separated-pair | operator by the calibration discipline (stock-minimal, `lab-lko-tender-rcs`; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_1045`, 112 s). The lab drops its tender while recording; the player presses ] and [ five times, turns each ship a little and saves on the way. Each press takes up that ship's own recording under the id it had, the mission commits as two recordings, and after a Rewind to Launch both ships come back once, at their places | D9 rewind-to-launch; D14 kerbin, science-mode, scene-flight, scene-ksc, scene-ts, warp-1x, warp-rails |
| SWK-2-quickload-right-after-a-switch-key | operator by the calibration discipline (stock-minimal, `lab-lko-tender-rcs`; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_1047`, 111 s). The same pair, with the F5 pressed right after a ] and before anything is done with the ship: the mission is saved with no recorder running. After the F9 both recordings are taken up again by the keys, nothing of the given-up stretch is left, and after a Rewind to Launch both ships come back once | D9 rewind-to-launch; D14 kerbin, science-mode, scene-flight, scene-ksc, scene-ts, warp-1x, warp-rails |
| TSW-1-tracking-station-warp-to-spawn | operator by the calibration discipline (stock-minimal, `lab-lko-tender-rcs`; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_1103`, 114 s). After a Rewind to Launch the ghost of the lab is clicked in the Tracking Station and Warp to Spawn pressed: the clock stands at the end of the lab's recording, the lab is there once, picked and flyable, the tender whose end the jump also passed is back once too, and stock's Fly takes the lab | D9 rewind-to-launch; D14 kerbin, science-mode, scene-flight, scene-ksc, scene-ts, warp-1x, warp-rails |
