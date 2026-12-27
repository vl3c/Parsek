# Points for 2nd, 3rd and 4th place: the board's lines end with `later=`, flown on 2026-12-27

Branch `mp/r7-13-later-places` (multiplayer R7-13). No lane is new and no step changed. Each `listhandles board row` line has one
more key at its end, `later=<player>:<place>:<points>,...` or `later=none`, and a player's points are the sum over all places.

- RACE-14 has new pins: Ada 36 (24 + 12), Bela 26 (18 + 8, both behind what she had seen), Cora 16. Ada still wins.
- RACE-7: Ada has 18 points for 2nd place once Bela has taken her first. Flown on 187056d6c6 (`2026-12-27_0003`): the game said so, the lane still wanted 0.
- RACE-26: Bob, who came first after he had seen Ana's dates, is 2nd in both rows now. The lane pins who is 1st, which stays.
- RACE-31, RACE-34 and RACE-35 have no points in their patterns. The harness's own board (`harness/lib/raceboard.py`) works the places,
  the sums and the winner out from the dates the lanes hand on, and compares.

These lanes need a DLL of this branch or later; an older one writes no `later=` and the oracle reads that as a board it cannot check.

Checked before a flight: the lane log tests play RACE-6, 7, 12, 14, 19, 25, 26, 33 and the campaign lanes over the committed folders with the
game's own board and match every pattern; `test_raceboard.py`, `test_race_campaign.py`, `test_race_pair_lanes.py`.

Fly first: RACE-14 and RACE-7 (short), then RACE-26, RACE-31, game-three and game-four.

Flown on 187056d6c6 with PR 3868, all PASS: RACE-14 `2026-12-27_0002`, RACE-26 `_0013`, RACE-33 `_0005`, game-three (RACE-34a1 `_0003`, b1 `_0019`,
c1 `_0034`, a2 and b2 `_0050`, c2 `_0052`), game-four's RACE-35a1 `_0053` and b1 `_0108`. RACE-7 is owed with its new pin.
