# RSC-7: a station that a later flight raises offers its departure, then its spawn on the new orbit

Todo WARP-TO-REAL-CARRIES-THE-PLAYER-TO-A-NEW-ORBIT, owner ruling of 2026-12-31 (design 14.6, "A ship that
still has a move ahead"). The new preset `station-raised` is RSC-5's station with a second flight that burns
twice, and a buoy: a real ship on the new orbit that the lane uses to put the player there with `PlaceBeside`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RSC-7-follow-a-station-to-its-new-orbit | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `station-raised`) | **GREEN** `2026-12-31_2114`, 113 s: 88.6 m and 79.9 m kept over the two Warps, drift 0.0 m. Its runs `2026-12-31_2026` and `2026-12-31_2028` had found that the window closed by itself after a jump (todo SPAWN-CONTROL-CLOSES-AFTER-A-WARP). The `Leaves` row of a drawn flight that itself goes nowhere, its line under the row, the jump to 15 s before the later flight's burn, `Leaving` with a greyed Warp, the ghost leaving beside the player with no spawn; then on the new orbit a `Ready` row, the placement jump to the spawn and one real station beside the Kerbal X | D13 real-spawn-control |
| RSC-8-parked-ship-that-leaves | operator by the calibration discipline (stock-minimal, `gloops-airshow` plus the new preset `parked-hopper`) | **GREEN** `2026-12-31_2130`, first flight. The same rule for a player on the pad beside a parked ship that hops 4 km away before it becomes real: the `Leaves` row, the jump to 15 s before its lift-off with the pod not moved (`mode=epoch-shift`), `Leaving`, no spawn | D13 real-spawn-control |

The `op=warp` step of RSC-2, 3, 5, 6 and 7 now presses when a mouse does, after the frame's physics steps
(todo WARP-TO-REAL-ONE-STEP-OFF), and those lanes require the `Placement capture:` line that shows the
distance kept is the one the player saw. All
green with it at the first attempt, `off=0.0m`: RSC-2 `2026-12-31_2117`, RSC-3 `2026-12-31_2119` (6.0 m kept; the
old code 50.8), RSC-5 `2026-12-31_2121`, RSC-6 `2026-12-31_2123`; also RSC-1 `2026-12-31_2125` (on the ground, an
ordinary time jump) and SPW-11 `2026-12-31_2128` (46.0 m kept; the old code 90.8).
