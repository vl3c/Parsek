# RLH-9, MINE-6, MINE-13: a test warp waits until the ship on the ground stands still

Todo LANDED-ROVER-HOST-BREAKS-WHEELS-AT-LOAD. A `WarpToUT` sent right after a load met a rover still swaying on its suspension, ran as 4x physics
warp and broke its wheels; whether it did hung on a few tenths of a second. The verb now waits at 1x until the ship is slow enough for warp on rails (15 s at most). No new
lane. RLH-9 has a settle step before its recording, MINE-13 two more forbidden lines, MINE-6 is unchanged.

Flown green on 9a73151be6, one attempt each, no `damaged wheel` line: RLH-9 `2026-12-30_2106`, `_2109` and `_2112`, MINE-6 `2026-12-30_2130`,
MINE-13 `2026-12-30_2134`. The wait showed in the first two RLH-9 flights: the rover moved at 0.63 and 0.43 m/s when the warp was asked for, stock
allowed rails 0.06 and 0.03 s later, and the ship was packed before any physics warp ran. In the other three no
faster warp was asked for while the ship still moved, so they show only that nothing else changed.
