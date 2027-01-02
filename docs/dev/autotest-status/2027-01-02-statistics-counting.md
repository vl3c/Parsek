# RACE-66: the numbers of Statistics and Records, counted in the game and by the harness (multiplayer R9-06)

Two players with flown careers play one game on two KSP copies, each on a folder of its own with the sync client of RACE-31 between them. Ana has `cs-career-mun1` (three launches and landings, a splashdown after a fly-by of the Mun, dropped stages) and flies one more short hop, B1's; Bob has `depot-route-recorded-career` (a depot, and a tanker that docked, gave fuel and undocked) and flies nothing. Each game counts its player's flights, shares the numbers and compares both players'.

The harness works 15 entries out again from the samples and ends in the shared folder (`harness/lib/racestats.py`, row `raceStats`; in these two careers 13 of them have a number above zero: no ship crashed and no kerbal went outside), for both players in both halves, and the holders of every record from the shared rows. A wrong number, a missing one or another holder than the half's own board names is PARSEK-FAIL(race-stats). Five rows that the folder's flights do not tell (the hop's touchdown and its g-force, the fuel handed over, the stops) have to be there and in a range.

Before a flight: `Race66LaneLogTests` plays both halves on the disk with the game's own code, matches every pattern and turns each red by a defect. The folder and the logs it writes are `harness/lib/testdata/racestats/`, over which `test_racestats.py` turns each number of both players red by a wrong number and by a missing row, and the board by another holder. The row gates from the first flight on, as the same comparison is green over that folder.

Owed: the first flight, `python tools/parallel_runner.py run --name race-66 --ids RACE-66a-numbers-counted --slots 2` on stock-tree with no copy lease live, then `tools/flight_efficiency.py`; the structure facets gate after two reading runs.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-66a-numbers-counted | operator by the calibration discipline (needs two stock-tree copies; tag `race`; half A of the pair RACE-66) | AUTHORED 2027-01-02, NOT FLOWN (multiplayer R9-06). Ana's flown career and one live hop: her flights counted, every entry answered, the numbers shared and the same as the harness works out, Bob's too; the record holders on her board | D14 career/scene-ksc/scene-editor/scene-flight; D19 statistics/paired-copies/synced-folders |
| RACE-66b-numbers-counted | operator by the calibration discipline (half B of RACE-66) | AUTHORED 2027-01-02, NOT FLOWN (multiplayer R9-06). Bob's career with the dock and the fuel handed over, counted without a flight; the same checks, and the same record holders on his board | D14 career/scene-ksc; D19 statistics/paired-copies/synced-folders |
