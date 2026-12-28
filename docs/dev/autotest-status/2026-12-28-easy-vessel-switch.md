# EVS-1: Easy Vessel Switch's clicks follow Parsek's switch rules and leave a watch alone

Branch `claude/project-thread-qcf2ws`, todo EASY-VESSEL-SWITCH-SKIPS-GATES. TRJ-1's host and near watch on
`modded-parts`, which now pins the mod (2.3, no parts): that install has to be provisioned again before
the flight. Two in-game cells, isolated, click by calling the mod's own methods. Not covered: a click during a far
watch or a Mission Rewatch, a target of another committed mission (unit-tested) and a real mouse click.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVS-1-easy-vessel-switch-clicks | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`) | AUTHORED 2026-12-28, **not flown yet**. Between the probe and a part taken off it the mod's click is refused in a Re-Fly, switches by itself with nothing to decide, and from a switch segment after that segment is decided; in a near watch of Kerbal X its camera click leaves the camera on the ghost, and its switch click ends the watch and then switches | D14 kerbin, sandbox, scene-flight |
