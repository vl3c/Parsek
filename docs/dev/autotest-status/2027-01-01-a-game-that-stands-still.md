# HCL-1: stacks of a game that stands still, and a career loaded again and again

For todo FREEZE-ON-LOAD-ONCE. `run.py` ended a frozen game and with it every trace of the cause. It now takes the
stacks of every thread first, with the functions of the mods named (`harness/tools/hang_dump.py`, `harness/lib/hangdump.py`,
tests `harness/lib/test_hangdump.py`; `harness/README.md`, "A game that stands still"). Tried
on a running game on the PC 2027-01-02 (lane MINE-2, no dump file): 13 s, the game held still for about a second three
times, 35,024 functions read, and the load it was in named down to the call in Parsek that began it. "RUNS" in the
report does not mean frozen: that game was only loading.

The same branch keeps two copies from starting at the one stock file both write (todo
TWO-TEST-GAMES-WRITE-ONE-STOCK-FILE, tests in `harness/lib/test_run_slots.py` and `test_slots.py`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| HCL-1-heavy-career-loaded-again-and-again | operator by the calibration discipline (operator-local fixture `warp-to-real-station`, steam-mirror) | **FLOWN GREEN `2027-01-02_0158`, `_0212`, `_0415`**: 33 loads, no freeze, no stacks; only the first load of each flight was a first load like the one that froze (HCL-2). The owner's large career loaded into flight six times in one game, by way of the Space Center each time, ten seconds of play after each load. Green says six more loads were fine; a load that stands still ends KILLED and leaves the stacks behind | none (local fixture) |
