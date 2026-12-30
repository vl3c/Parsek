# PP-164: the trails of the mod Contrails behind a replayed jet

Todo CONTRAILS-ON-REPLAYS. WRC-1's host on the install `modded-planes`, which now also pins Contrails 1.5: our
own build of its public source (`seedOnly`), so seed the artifact cache first, from the folder that holds
`Contrails-1.5-fe279f1-from-source.zip`, and provision that install again.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-164-contrails-behind-replays | operator by the calibration discipline (modded-planes, `air-circuit-recorded`) | GREEN on both flights, 2026-12-30_1343 and, with the lower number of trails, 2026-12-30_1401, 143 s (todo CONTRAILS-ON-REPLAYS). The watched replay of the Mallard leaves the mod's trail behind each engine, at the place and with the width the mod gives the real plane, unbroken for 6 s and through a warp of 25x, none outside the mod's height band. Six stand-in jets: the watched one and the nearest get all of their trails while places are left, in the look `realistic` the watched one alone, a clock jump, a hidden jet and a stopped engine end theirs. The time of a frame is logged, Parsek's own and the mod's | D14 kerbin, sandbox, scene-flight |
