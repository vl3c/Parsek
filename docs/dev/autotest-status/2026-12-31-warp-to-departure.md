# RSC-7: a station that a later flight raises offers its departure, then its spawn on the new orbit

Todo WARP-TO-REAL-CARRIES-THE-PLAYER-TO-A-NEW-ORBIT, owner ruling of 2026-12-31 (design 14.6, "A ship that
still has a move ahead"). The new preset `station-raised` is RSC-5's station with a second flight that burns
twice, and a buoy: a real ship on the new orbit that the lane uses to put the player there with `PlaceBeside`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RSC-7-follow-a-station-to-its-new-orbit | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `station-raised`) | **NOT FLOWN YET.** The `Leaves` row of a drawn flight that itself goes nowhere, its line under the row, the jump to 15 s before the later flight's burn, `Leaving` with a greyed Warp, the ghost leaving beside the player with no spawn; then on the new orbit a `Ready` row, the placement jump to the spawn and one real station beside the Kerbal X | D13 real-spawn-control |
