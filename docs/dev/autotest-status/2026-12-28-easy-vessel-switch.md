# EVS-1: Easy Vessel Switch's clicks follow Parsek's switch rules and leave a watch alone

Branch `claude/project-thread-qcf2ws`, todo EASY-VESSEL-SWITCH-SKIPS-GATES. TRJ-1's host and near watch on
`modded-parts`, which now pins the mod (2.3, no parts): an install provisioned before that needs it again. Two in-game cells, isolated, click by calling the mod's own methods. Not covered: a click during a far
watch or a Mission Rewatch, a target of another committed mission (unit-tested) and a real mouse click.

First flight 2026-12-28_1607, PARSEK-FAIL: `Clicks_InAWatch` passed, `Click_TakesTheSwitchRules` did not. The test took the part
off while the probe was still on rails, which leaves the part frozen for good: stock's `Part.decouple` makes the
new ship off rails (`Vessel.Initialize`), so `Vessel.GoOffRails` returns before `Part.Unpack`. A ship that never falls reads
0.728 G, the whole gravity at 103 km, so stock was not clear to save and the click with a segment to decide was
refused, as ruled. Both cells now wait until the probe is off rails. Second flight 2026-12-28_1758 at 42c584dc: PASS.
Owed: `flight_efficiency.py`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVS-1-easy-vessel-switch-clicks | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_1758` PASS, 2 of 2** (the run before it was red on a fault of the test). Between the probe and a part taken off it the mod's click is refused in a Re-Fly, switches by itself with nothing to decide, and from a switch segment after that segment is decided; in a near watch of Kerbal X its camera click leaves the camera on the ghost, and its switch click ends the watch and then switches | D14 kerbin, sandbox, scene-flight |
