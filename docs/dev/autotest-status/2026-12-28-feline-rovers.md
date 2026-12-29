# PP-124 and PP-125: the parts of Feline Utility Rovers beside their replays

Todo FELINE-ROVER-PARTS. The mod (1.3.6, pinned) joins the `modded-parts` install. PP-124 is PP-28's
shape: every part as new. PP-125 is PP-29's: every deployed state, then the in-game category
`FelineRoverParts`, whose cells spawn each part with a switch of the mod's own and compare a ghost of it
with the real one, before and after a change; one switches every lamp by itself. Both
flown green on 2026-12-28: PP-124 finds 60 of 63 parts alike, PP-125 29 of 33 states, and all six cells
pass. PP-125 flew twice: on the first flight the sweep's own colour leak repair darkened the real windows
of four parts with two lamps (fixed). What is left is named in the todo (a motor housing, and wheels that
hang lower in free fall).
A seventh cell, `AHitchBendsWithItsTrailer`, bends real hitches and the bellowed joint beside their
ghosts (todo FELINE-ROVER-HITCH, 2026-12-29); its first flight (`2026-12-29_0512`) was
red on a hitch that stood bent in the saved ship (fixed; the cell now also runs the bend backwards from
such a ship) and the second (`2026-12-29_0632`) green, all seven cells.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-124-part-parity-feline-stowed | operator by the calibration discipline (modded-parts) | LIVE-PROVEN 2026-12-28 (`2026-12-28_2258`). Every part of Feline Utility Rovers in every skin beside its ghost | D14 kerbin, sandbox, scene-flight |
| PP-125-part-parity-feline-states | operator by the calibration discipline (modded-parts) | LIVE-PROVEN 2026-12-28 (`2026-12-28_2301`, `2026-12-28_2355`), with the hitch cell 2026-12-29 (`2026-12-29_0632`). The same parts deployed, open or lit, then the `FelineRoverParts` cells (`total=7 passed=7`) | D14 kerbin, sandbox, scene-flight |
