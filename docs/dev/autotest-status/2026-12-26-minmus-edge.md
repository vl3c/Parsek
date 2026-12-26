# V49G, FFL-7 and FFL-98: the way out from Minmus is aimed

Written 2026-12-26 (todo LOOP-STEP-AT-THE-EDGE-OF-MINMUS). No new lane. A looped ship from Minmus' ground or a station round it
to another planet is aimed with one burn between Minmus and Kerbin's edge, so its launch hours moved: V49G's stops of its second
launch by 18 s, FFL-98's of its third ship by 6,801 s, FFL-7's not at all (they count from each launch). The three lanes now ask
for the build's line `moon turn ELIGIBLE (Minmus, aimed on the way ...`. All three are flown dry with no game
(`ReplayLaneSpecTests`, `MoonLaunchLaneSpecTests`; the second now gives the builder the bodies the game gives it, so it reads the
aimed launches).

All three were flown on 2026-12-26 at 12edd3d425 and were green on the first attempt. Steps at the edges, measured in the game:

| Lane | Run | Wall | Edges |
|---|---|---|---|
| V49G | `2026-12-26_0422` | 322 s | five clean: Minmus 2.0 and 3.7 km, Kerbin 6.8 and 13 km, Duna 39 km |
| FFL-7 | `2026-12-26_0426` | 276 s | nine clean: Minmus 2 m, Kerbin and Duna 10 to 77 km |
| FFL-98 | `2026-12-26_0427` | 292 s | clean at Kerbin, Jool and Bop (45 m); the game does not measure Minmus' edge here (`unmeasured why=reaimed-seam-instant-unknown`) |
