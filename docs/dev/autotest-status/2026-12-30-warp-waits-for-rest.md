# RLH-9, MINE-6, MINE-13: a test warp waits until the ship on the ground stands still

Todo LANDED-ROVER-HOST-BREAKS-WHEELS-AT-LOAD. A `WarpToUT` sent right after a load met a rover still swaying on its suspension, ran as 4x physics
warp and broke its wheels; whether it did hung on a few tenths of a second. The verb now waits at 1x until the ship stands (15 s at most). No new
lane. RLH-9 has a settle step before its recording, MINE-13 two more forbidden lines, MINE-6 is unchanged and shows the wait after its reload.

Owed: RLH-9, MINE-6 and MINE-13 on this build. To read in the log: `warptout waits at 1x for the ship to come to rest`, then `warptout ground
wait over ... gaveUp=false`, a rate line with `mode=HIGH`, and no `damaged wheel`.
