# PP-124 and PP-125: the parts of Feline Utility Rovers beside their replays

Todo FELINE-ROVER-PARTS. The mod (1.3.6, pinned) joins the `modded-parts` install. PP-124 is PP-28's
shape: every part as new. PP-125 is PP-29's: every deployed state, then the in-game category
`FelineRoverParts`, whose cells spawn each part with a switch of the mod's own and compare a ghost of it
with the real one, before and after a change; one switches every lamp by itself. First
flights on 2026-12-28, both PASS: PP-124 finds 60 of 63 parts alike, PP-125 25 of 33 states, and all six
cells pass. Four of PP-125's differences were the sweep's own (its colour leak repair darkened the real
windows of a part with two lamps; fixed since, PP-125 flies again), the rest are
named in the todo (a motor housing, and wheels that hang lower in free fall). A hitch that bends on a trailer is not covered (todo
FELINE-ROVER-HITCH).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-124-part-parity-feline-stowed | operator by the calibration discipline (modded-parts) | PASS `2026-12-28_2258`. Every part of Feline Utility Rovers in every skin beside its ghost | D14 kerbin, sandbox, scene-flight |
| PP-125-part-parity-feline-states | operator by the calibration discipline (modded-parts) | PASS `2026-12-28_2301`, flies again after the repair fix. The same parts deployed, open or lit, then the six `FelineRoverParts` cells (`total=6`) | D14 kerbin, sandbox, scene-flight |
