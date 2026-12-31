# PP-174: what one replayed ship costs each frame when there are 8 to 64 of them

Todo MP-GHOST-STEP-GROWS. The lane times Parsek's step over copies of a stock Kerbal X on the pad, by one
playback engine and by eight, so a cost that grows with the number of ghosts shows where it comes from.
It is flown with no other game or build on the PC.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-174-replay-step-cost-8-to-64 | operator by the calibration discipline (stock-minimal, `fresh-sandbox`; tag `flown`) | LIVE-PROVEN `2026-12-31_0425` at c08059fb2a, 3 of 3, 91 s; before the fixes `2026-12-31_0141` at a45449fd69, 1 of 1, and with the first two `2026-12-31_0143` at ff0fd966fd, 2 of 2 (todo MP-GHOST-STEP-GROWS). The step at 64 ghosts took 25.2, then 13.3, then 3.9 ms. Parsek's update and late pass per ghost at 8, 16, 32 and 64 ghosts; every ghost is built and stays drawn; a drawn ghost counts as shown once, and a ghost placed twice in a frame keeps one entry. Third cell (red `2026-12-31_0333` with an earlier fix): launch dust pushed on every fourth frame moves as under stock's push on every frame | D14 kerbin, sandbox, scene-flight |
