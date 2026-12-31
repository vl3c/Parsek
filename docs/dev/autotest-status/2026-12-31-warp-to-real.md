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

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RSC-5-warp-to-a-station-later-flights-use | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `chain-station`) | AUTHORED 2026-12-31, first flight owed. Basic mode: the main window's button, one Ready row for the station, the placement jump to the end of the last flight that uses it, one spawn under the station's own pid beside the Kerbal X | D13 real-spawn-control |
| RSC-6-warp-to-a-station-that-waits | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `chain-station`) | AUTHORED 2026-12-31, first flight owed. The row of a ghost that waits on its last orbit (`waits=True`), the jump from that orbit to the end of its next flight, one spawn under the station's own pid beside the Kerbal X | D13 real-spawn-control |
