# A first fly-by of a ship nobody was flying (multiplayer R7-05)

One lane, `RACE-33`, and a mission for it. `b5_mun_coast` is CS-5's machine ended on the coast to the Mun, where the
ship reaches the Mun's sphere of influence by itself; the lane leaves it there, warps past the encounter in the
Tracking Station and reads the board. Green 2026-12-27 (run `2026-12-27_0005`). Owed: `flight_efficiency.py`, the
exact recordings count and how far the date of the recorded orbit is from the one stock gave (`crossed=` against
`date=` in the log; the rule allows 60 s and a thousandth of the way).

The patterns were matched before a flight against the lines the game's own code writes (`Race33LaneLogTests`). What
the lane leaves to tests without the game: the same with another ship being flown, a dropped stage that crosses first,
and the board on a second player's PC (`FlybyOutsideFlightTests`).

The board oracle (`harness/lib/raceboard.py`) dates a fly-by by the `Fly-by noted` line now, and not by the end of
stock's time step, and one with nobody flying by the date the game shares (`Fly-by of a ship nobody was flying`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-33-flyby-outside-flight | operator by the calibration discipline (stock-tree; tag `pending-flight`) | First full flight `2026-12-26_2342` (32c5c821e6): the game was right (the crossing at 17129.883 as stock has it, Ana 1st with 26 points, also after the load), two patterns of the lane were not. Corrected; PASS `2026-12-27_0005` (187056d6c6 with PR 3868). The capture of the ship that reached a body first, its place in the save, the date worked out from the recorded orbit in a real flight, and the board that counts it | D19 ship-left-alone |
