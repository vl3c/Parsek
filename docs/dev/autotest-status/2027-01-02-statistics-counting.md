# RACE-66: the numbers of Statistics and Records, counted in the game and by the harness (multiplayer R9-06)

Two players with flown careers play one game on two KSP copies, each on a folder of its own with the sync client of RACE-31 between them. Ana has `cs-career-mun1` (three launches and landings, a splashdown after a fly-by of the Mun, dropped stages) and flies one more short hop, B1's; Bob has `depot-route-recorded-career` (a depot, and a tanker that docked, gave fuel and undocked) and flies nothing. Each game counts its player's flights, shares the numbers and compares both players'.

The harness works 15 entries out again from the samples and ends in the shared folder (`harness/lib/racestats.py`, row `raceStats`; in these two careers 13 of them have a number above zero: no ship crashed and no kerbal went outside), for both players in both halves, and the holders of every record from the shared rows. A wrong number, a missing one or another holder than the half's own board names is PARSEK-FAIL(race-stats). Five rows that the folder's flights do not tell (the hop's touchdown and its g-force, the fuel handed over, the stops) have to be there and in a range.

Before a flight: `Race66LaneLogTests` plays both halves on the disk with the game's own code, matches every pattern and turns each red by a defect. The folder and the logs it writes are `harness/lib/testdata/racestats/`, over which `test_racestats.py` turns each number of both players red by a wrong number and by a missing row, and the board by another holder. The row gates from the first flight on, as the same comparison is green over that folder.

First flight 2027-01-02 (`2027-01-02_0652`, commit 315cc9d729), both halves PARSEK-FAIL, neither for a fault a player can meet:

- Bob shared no flight and took none in. His career was saved by a Parsek from before todo CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9; each load drops two old ship files in memory until the next save, and nothing goes out while a file is not written. A multiplayer game is always a new one, so it has no such files. The lane now saves once after the load.
- The harness threw out Ana's hop, and with it every number of hers, because the flight carries the mark of a test tool, which every lane leaves. `racestats.py` now takes that mark as the board of a test game does, and still refuses a flight with a cheat.
- Good in it: 14 flights read in 19 ms and counted in 38 ms, the longest step 7.5 ms with the time of compiling in it; the watch of the hop 1.1 us a tick.

Second flight 2027-01-02 (`2027-01-02_0728`, commit 4a2bd9eb75), both halves PASS: no number differs, 24 records judged, 20 of them held, none left open; Ana shares 16 flights and Bob 22, and each has every file of the other (46 and 36). `flight_efficiency.py`: 288 s, nothing to save. The structure facets gate after one more reading run.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-66a-numbers-counted | operator by the calibration discipline (needs two stock-tree copies; tag `race`; half A of the pair RACE-66) | GREEN 2027-01-02 (`2027-01-02_0728`, commit 4a2bd9eb75, 292 s) (multiplayer R9-06). Ana's flown career and one live hop: her flights counted, every entry answered, the numbers shared and the same as the harness works out, Bob's too; the record holders on her board | D14 career/scene-ksc/scene-editor/scene-flight; D19 statistics/paired-copies/synced-folders |
| RACE-66b-numbers-counted | operator by the calibration discipline (half B of RACE-66) | GREEN 2027-01-02 (`2027-01-02_0728`, commit 4a2bd9eb75, 292 s) (multiplayer R9-06). Bob's career with the dock and the fuel handed over, counted without a flight; the same checks, and the same record holders on his board | D14 career/scene-ksc; D19 statistics/paired-copies/synced-folders |
