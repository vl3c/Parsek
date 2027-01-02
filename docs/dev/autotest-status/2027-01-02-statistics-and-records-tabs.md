# The tabs Statistics and Records of the Space Race window (multiplayer R9-05)

**No lane added.** What the lanes read of the window and of the log has other words now:

- The log line `Final board:` is `Final score:` (RACE-14, 35a2 to d2, 41, 57, 61; `raceboard.py`, `racecampaign.py`).
- **RACE-14** reads `racePlayers` on the Ranking, which shows the final score (`1. Ada, day 4, not scoring; ...`). Milestones shows the current
  state since R9-05, with Dan in it. Found in the review, before a flight.
- **GUI-4** takes the 13 new sample boards (`spacerace.statistics.*`, `spacerace.records.*`) and `spacerace.board.numbers`.
- **RACE-9 and RACE-10** run the window's in-game tests over all five tabs.

Checked before a flight: every `Race*LaneLogTests` matches its lane's patterns against what the game's own code writes.

Flown 2027-01-02 on 4a2bd9eb75, all PASS: GUI-4-census-missions-docked (`2027-01-02_0734`, 37 pictures of the window, looked through against the owner's rulings), RACE-9-sc-batch (`_0738`, 21 of 22 passed, 1 skipped as pinned), RACE-10-flight-batch (`_0740`, 54 passed), RACE-14-scoring-marks (`_0744`). Nothing owed.
