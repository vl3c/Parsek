# RSC-5 and RSC-6: Real Spawn Control beside a station that later flights still use

Todo WARP-TO-REAL-MISSING-AT-A-CHAIN-STATION, owner rulings of 2026-12-31 (design 14.6): the list goes to
200 m and 20 m/s in both modes, Warp needs 100 m and 1 m/s. The new preset `chain-station` puts one
station with two committed flights beside `eva2-lko-crewed`'s Kerbal X; the ghost drawn is the first
flight's and the lane warps to the end of the second. RSC-6 presses the same Warp while the station waits
between the two flights.

The older lanes stood 120 to 150 m from their ghost, outside the new Warp limit. Their ships are now
about 90 m away: presets `spawn-control-target`, `spawn-control-loop`, `chain-tip-dock`,
`leaves-departure` (RSC-1, RSC-2, RSC-4, CI-9, H81, H82, H89) and the new fixture `miner-rover-near`
(MINE-7, MINE-8, MINE-9, MINE-13, PP-155). RSC-1 runs in Basic mode. RSC-4 keeps its id, but a loop's
replay is now listed with its reason and a greyed Warp. GUI-7 lost its disabled-button hover, because the
button is no longer drawn without a ghost near.

Older lanes re-flown for this, each green on its first attempt, on 64dd1dee unless named: RSC-1
`2026-12-31_1400`, RSC-2 `2026-12-31_1353` (34bf1ab6), RSC-3 `2026-12-31_1402`, RSC-4 `2026-12-31_1404`,
CI-9 `2026-12-31_1411`, H89 `2026-12-31_1416`. On the
same commit in the second round: GUI-6 `2026-12-31_1407`, MINE-7 `2026-12-31_1409`, MINE-8 `2026-12-31_1413`,
MINE-9 `2026-12-31_1418`, H82 `2026-12-31_1433`, VN-3 `2026-12-31_1435`, VN-4 `2026-12-31_1437`,
CI-6 `2026-12-31_1443`, CI-8 `2026-12-31_1445`, GC-4 `2026-12-31_1447`, PP-155 `2026-12-31_1450`,
MINE-13 `2026-12-31_1459`, H81 `2026-12-31_1509`, GUI-7 `2026-12-31_1511`.

SPW-11 was red there (`2026-12-31_1505`, `recordings.count 2 > max 1`). Everything it checks of Real Spawn
Control matched. After the jump SAS steadied the player's ship with RCS for 2 seconds, and the watch that
starts a recording at the player's first change took that for the player (todo
WARP-STARTS-A-RECORDING-WITH-RCS-ON). With the fix, on d86ee9b0, it is green: `2026-12-31_1530`. The
thrusters fired after the jump (`rcsFired=True`) and no recording started.

Flown again on d86ee9b0, which also measures to the middle of the hull, each green on its first attempt:
RSC-5 `2026-12-31_1532`, RSC-1 `2026-12-31_1541`, RSC-2 `2026-12-31_1543`, RSC-3 `2026-12-31_1545`,
RSC-4 `2026-12-31_1549`, CI-9 `2026-12-31_1554`; RSC-6 on the last code commit 5371e92e: `2026-12-31_1556`.
MINE-9, H91 and CN-2 fly last; their runs are named in PR 4205.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RSC-5-warp-to-a-station-later-flights-use | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `chain-station`) | **GREEN on the first flight** `2026-12-31_1347` (34bf1ab6) and again on the final code `2026-12-31_1421` (64dd1dee). Basic mode: the main window's button, one Ready row for the station, the placement jump to the end of the last flight that uses it, one spawn under the station's own pid beside the Kerbal X | D13 real-spawn-control |
| RSC-6-warp-to-a-station-that-waits | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `chain-station`) | **GREEN on the first flight** `2026-12-31_1358` (64dd1dee). The row of a ghost that waits on its last orbit (`waits=True`), the jump from that orbit to the end of its next flight, one spawn under the station's own pid beside the Kerbal X | D13 real-spawn-control |
