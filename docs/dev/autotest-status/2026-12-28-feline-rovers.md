# PP-124 and PP-125: the parts of Feline Utility Rovers beside their replays

Todo FELINE-ROVER-PARTS. The mod (1.3.6, pinned) joins the `modded-parts` install. PP-124 is PP-28's
shape: every part as new. PP-125 is PP-29's: every deployed state, then the in-game category
`FelineRoverParts`, whose cells spawn each part with a switch of the mod's own and compare a ghost of it
with the real one, before and after a change; one switches every lamp by itself. Authored on 2026-12-28, never flown; the split of the
in-game batch is open until its first green flight. A hitch that bends on a trailer is not covered (todo
FELINE-ROVER-HITCH).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-124-part-parity-feline-stowed | operator by the calibration discipline (modded-parts) | Authored 2026-12-28, first flight owed. Every part of Feline Utility Rovers in every skin beside its ghost | D14 kerbin, sandbox, scene-flight |
| PP-125-part-parity-feline-states | operator by the calibration discipline (modded-parts) | Authored 2026-12-28, first flight owed. The same parts deployed, open or lit, then the five `FelineRoverParts` cells (`total=5`, split open) | D14 kerbin, sandbox, scene-flight |
