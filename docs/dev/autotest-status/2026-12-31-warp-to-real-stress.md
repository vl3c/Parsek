# RSC-9 to RSC-16: Warp to Real under stress

Asked by the owner, 2026-12-31: "we will need more flight tests to stress and verify the Warp to Real feature".
The replayed ships are built by `Source/Parsek.Tests/Generators/WarpToRealStressFixture.cs`, whose tests check the
chains, the departures and the distances without the game.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RSC-9-station-with-a-long-life | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `station-long-life`) | **NOT FLOWN YET.** Six later flights that push a station by 4 m/s in all: `Ready`; a tug pushed by 6 m/s beside it: `Leaves`; a Warp over 40 days at the same distance, one station, also after a save and a load | D13 real-spawn-control |
| RSC-10-three-warps-in-a-row | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `stations-in-a-row`) | **NOT FLOWN YET.** Warps over 5 minutes, 20 days and 5 years one after the other, the group growing by each ship that is real | D13 real-spawn-control |
| RSC-11-other-orbits | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `stations-other-orbits`) | **NOT FLOWN YET.** An ellipse of 75 to 2,100 km pressed at its lowest point, a polar orbit, one 1 km above the air | D13 real-spawn-control |
| RSC-12-other-bodies | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `stations-other-bodies`) | **NOT FLOWN YET.** Round the Mun, Gilly (limit 1 m/s, a push of 0.5 m/s) and the Sun | D13 real-spawn-control |
| RSC-13-warp-with-everyone-around | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `group-around-the-player`) | **NOT FLOWN YET.** The player is a kerbal on EVA, once on the ladder and once floating free; the Kerbal X, its probe, a spent stage and the ship made real before go along, a ship 230 m away stays | D13 real-spawn-control |
| RSC-14-limits-of-warp-to-real | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `stations-at-the-limits`) | **NOT FLOWN YET.** In-game category `WarpToRealLimits`: the flown ship just inside and just outside 200 m, 100 m, 20 m/s and 1 m/s; pushes of 4 m/s (`Ready`) and 6 m/s (`Leaves`); the Warp at 99 m | D13 real-spawn-control |
| RSC-15-dock-after-a-warp-of-40-days | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `station-long-life`, mission `ci9_tip_dock`) | **NOT FLOWN YET.** The Warp over 40 days, a dock with the real station, save and load, Rewind to Launch to before the station became real, and a second Warp from the probe beside it: the docked pair stands once each time | D13 real-spawn-control; D5 cross-tree-foreign-dock; D9 rewind-to-launch |
| RSC-16-alarm-before-a-station-leaves | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `station-raised`) | **NOT FLOWN YET.** In-game category `JumpAlarmStation`: a Warp to departure ends just before a stock alarm, the next one reaches the departure's lead, an alarm after that rings by itself, nothing becomes real | D13 real-spawn-control |
