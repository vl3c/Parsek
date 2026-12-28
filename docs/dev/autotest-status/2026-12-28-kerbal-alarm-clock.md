# KAC-1: Kerbal Alarm Clock's "Jump to Ship" button takes the switch rules

Branch `claude/project-thread-l6dh7y`, todo KAC-JUMP-TO-SHIP-SKIPS-GATES. KER-1's host on
`modded-parts`, which now pins the mod (3.14.2.7, no parts): that install was provisioned again
before the flight. In flight one in-game cell presses the button; from the Tracking Station the
`AlarmJump` step does, with its new `clock=kac`. Not covered: a ghost ahead of the ship in the list, a
ship held for a later flight, a press during a Mission Rewatch (all unit-tested) and a mouse click.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| KAC-1-kerbal-alarm-clock-jump-to-ship | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_1518` PASS** on its first flight (e2525a9da). Between Kerbal X and the probe 16 m beside it the mod's button is refused in a Re-Fly, switches with a new segment while recording, and back after the segment left behind is decided; from the Tracking Station it opens the probe's flight with a standalone segment | D1 switch-segment; D14 kerbin, sandbox, scene-flight, scene-ts |
