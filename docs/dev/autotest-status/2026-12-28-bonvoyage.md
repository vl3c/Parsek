# PP-131: a rover that drives while nobody flies it

Todo BONVOYAGE-DRIVES-NOT-RECORDED. BonVoyage 1.5.1.4 joins the install `modded-background`. New
fixture `miner-rover-autopilot` (the rover of `miner-rover-landed` with the mod's autopilot part,
built by `harness/tools/build_miner_rover_variants.py`). New in-game categories `AwayDriveOrder` and
`AwayDriveReplay` (1 FLIGHT cell each).

First flight 2026-12-28 on f26b3606 (run `2026-12-28_2113_PP-131-bonvoyage-drive-while-away`): RED in
the last cell only. The drive was logged from UT 404 to 1213 (3037 m) and recorded by the visit's
commit. The replay was never drawn: the cell's own playback engine had no distance answer, so a replay
built over several frames read as out of range and its build stopped. The flight's engine asks the
positioner, which needs no drawn object. Fixed in the cell; the lane now loads its save the way
a player does (`playerLoad`) and requires that the order came back with it.

Second flight 2026-12-28 on d0352839 (run `2026-12-28_2159_PP-131-bonvoyage-drive-while-away`):
PASS at the first attempt, 281 s. The order came back with the loaded save; the drive was logged from
UT 410 to 1216 (3037 m, 7 points) and recorded as a piece of the rover's own mission; the replay cell passed.

Changed 2026-12-29: the drive's recording now reaches from the last visit to the next,
so the replay cell also looks at five moments between the end of the drive and the visit (about 3790 s)
and requires that the rover is drawn there and stands still. The first two flights did not look at that time.
Flown 2026-12-29 on 9bd3022e4 (run `2026-12-29_0528_PP-131-bonvoyage-drive-while-away`): PASS, 320 s.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-131-bonvoyage-drive-while-away | operator by the calibration discipline (modded-background) | PASS in its second and third flight (above). A rover put back after a rewind with a drive order drives on at once; its drive of about 3 km is logged in flight and from the Space Center; the commit of the next visit records it; the replay rolls over the ground nose first and ends where the rover stands, and stands there until the visit | D9 rewind-to-launch, fast-forward; D14 kerbin, sandbox, scene-flight, scene-ksc, warp-rails |
