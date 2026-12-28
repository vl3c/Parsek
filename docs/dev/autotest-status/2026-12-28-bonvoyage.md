# PP-131: a rover that drives while nobody flies it

Todo BONVOYAGE-DRIVES-NOT-RECORDED. BonVoyage 1.5.1.4 joins the install `modded-background`. New
fixture `miner-rover-autopilot` (the rover of `miner-rover-landed` with the mod's autopilot part,
built by `harness/tools/build_miner_rover_variants.py`). New in-game categories `AwayDriveOrder` and
`AwayDriveReplay` (1 FLIGHT cell each). Not flown yet: the first flight is a reading run.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-131-bonvoyage-drive-while-away | operator by the calibration discipline (modded-background) | NEVER FLOWN. A rover put back after a rewind with a drive order drives on at once; its drive of about 3 km is logged in flight and from the Space Center; the commit of the next visit records it; the replay rolls over the ground nose first and ends where the rover stands | D9 rewind-to-launch, fast-forward; D14 kerbin, sandbox, scene-flight, scene-ksc, warp-rails |
