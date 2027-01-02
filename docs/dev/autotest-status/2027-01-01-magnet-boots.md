# EVA-33: magnetic boots on a ship's hull

For todo G3-MAGNET-BOOTS-ON-HULLS: the mod G3 Magnet Boots 0.8.2, pinned into `modded-parts`. `EvaMove` has four new modes for it:
`hull` puts the kerbal on a side of the nearest ship with the boots on, `jump` is the jump off it, `flag` plants a flag on it,
makes it a part of the ship and presses the flag's Take Down, `hold` proves that the boots hold her; `walk` may start from a hull.
`CaptureScreenshot` has `side=` and `above=`: a portrait of the kerbal from a place in her own axes, without the game's windows,
so the live picture and the replay's lie side by side.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-33-magnet-boots-on-a-hull | operator by the calibration discipline (modded-parts) | PASS on the first flight, `2027-01-01_2243` (264 s); portraits added. Second flight `2027-01-01_2310` INVALID(driver-gate): the test command moved her while the boots already held her elsewhere, and she was thrown off; it now switches them off first and proves the hold: third flight `2027-01-02_0029` PASS (263 s), her pose in the pictures the live one. They also show her without the ship from the walk on (todo QUIET-SHIP-LEAVES-KERBAL). Valentina stands, walks back and forward, plays golf and jumps on the hull of a slowly rolling ship in orbit: each of the mod's states is recorded as what she does, her place is kept against the ship, and a Mission Rewatch shows all five. Last, a flag she plants on the ship is no flag event; made a part of the ship by the test command it is no dock, and its Take Down is refused: the ship and the flag are still there | D5 eva-branch, D14 kerbin, sandbox, scene-flight |
