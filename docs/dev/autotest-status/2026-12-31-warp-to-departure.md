# RSC-7: a station that a later flight raises offers its departure, then its spawn on the new orbit

Todo WARP-TO-REAL-CARRIES-THE-PLAYER-TO-A-NEW-ORBIT, owner ruling of 2026-12-31 (design 14.6, "A ship that
still has a move ahead"). The new preset `station-raised` is RSC-5's station with a second flight that burns
twice, and a buoy: a real ship on the new orbit that the lane uses to put the player there with `PlaceBeside`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RSC-7-follow-a-station-to-its-new-orbit | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `station-raised`) | **NOT GREEN YET.** Two runs, `2026-12-31_2026` and `2026-12-31_2028`: the jump kept 88.6 m to the metre (`off=0.0m`), then the window closed by itself (todo SPAWN-CONTROL-CLOSES-AFTER-A-WARP, fixed since). The `Leaves` row of a drawn flight that itself goes nowhere, its line under the row, the jump to 15 s before the later flight's burn, `Leaving` with a greyed Warp, the ghost leaving beside the player with no spawn; then on the new orbit a `Ready` row, the placement jump to the spawn and one real station beside the Kerbal X | D13 real-spawn-control |
| RSC-8-parked-ship-that-leaves | operator by the calibration discipline (stock-minimal, `gloops-airshow` plus the new preset `parked-hopper`) | **NOT FLOWN YET.** The same rule for a player on the pad beside a parked ship that hops 4 km away before it becomes real: the `Leaves` row, the jump to 15 s before its lift-off with the pod not moved (`mode=epoch-shift`), `Leaving`, no spawn | D13 real-spawn-control |

The `op=warp` step of RSC-2, 3, 5, 6 and 7 now presses when a mouse does, after the frame's physics steps
(todo WARP-TO-REAL-ONE-STEP-OFF), and those lanes require the `Placement capture:` line that shows the
distance kept is the one the player saw. Not flown with it yet.
