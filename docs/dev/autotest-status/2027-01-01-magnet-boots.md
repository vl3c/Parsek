# EVA-33: magnetic boots on a ship's hull

For todo G3-MAGNET-BOOTS-ON-HULLS: the mod G3 Magnet Boots 0.8.2, pinned into `modded-parts`. `EvaMove` has three new modes for it:
`hull` puts the kerbal on a side of the nearest ship with the boots on, `jump` is the jump off it, `flag` plants a flag on it,
makes it a part of the ship and presses the flag's Take Down; `walk` may start from a hull.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-33-magnet-boots-on-a-hull | operator by the calibration discipline (modded-parts) | AUTHORED 2027-01-01, NEVER FLOWN. Valentina stands, walks back and forward, plays golf and jumps on the hull of a slowly rolling ship in orbit: each of the mod's states is recorded as what she does, her place is kept against the ship, and a Mission Rewatch shows all five. Last, a flag she plants on the ship is no flag event; made a part of the ship by the test command it is no dock, and its Take Down is refused: the ship and the flag are still there | D5 eva-branch, D14 kerbin, sandbox, scene-flight |
