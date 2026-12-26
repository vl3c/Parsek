# KER-1: Kerbal Engineer's "Switch to Target" button takes the switch rules

Branch `agent/project-thread-nicrzm`, todo KER-SWITCH-TO-TARGET-SKIPS-GATES. TRJ-1's host on
`modded-parts`, which now pins the mod (1.1.9.5; two still parts), so that install was provisioned
again before the flight. One in-game cell sends the mod the request its button sends. Not covered: a
press during a Mission Rewatch, where no test batch runs (unit-tested), and a mouse click.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| KER-1-kerbal-engineer-switch-to-target | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`; tag `flown`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_1452` PASS** on its first flight (123 s, 2974c056a; todo KER-SWITCH-TO-TARGET-SKIPS-GATES). Between Kerbal X and the probe 16 m beside it the mod's button is refused in a Re-Fly, switches with a new segment while recording, and back after the segment left behind is decided (discarded as a no-op: 2 s of coasting, as on the map); the ship left becomes the target each time | D14 kerbin, sandbox, scene-flight |
