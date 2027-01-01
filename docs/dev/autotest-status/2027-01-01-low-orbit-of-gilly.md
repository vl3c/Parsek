# ASR-14: a ship left in an orbit lower than the highest ground of its moon

Authored on branch `agent/project-thread-o1lwzl`, flown green on the first try at `4543afcbc3` (todo LOW-ORBIT-GROUND-CHECK-NOT-FLOWN). The same branch read
the eleven lanes that compare two saves and were still open in CAREER-COMPARE-FLOORS-COUNT-A-STAND-IN: their kerbal
numbers are right and stay. It also makes `run.py`'s clean-up by count keep the flights these documents name.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| ASR-14-ship-left-in-a-low-orbit-of-gilly | operator by the calibration discipline (stock-minimal) | **LIVE-PROVEN 2027-01-01** (`2027-01-01_1739`, 113 s). The crewed Kerbal X is left 7 km above Gilly, whose highest ground is 8,150 m. The ground check at the exit finds no crash and ends the recording in orbit; after a Rewind to Launch and a warp past that end the ship is real once in the Tracking Station, on its orbit | D9 rewind-to-launch; D13 terminal-orbit-safety; D14 sandbox, scene-flight, scene-ksc, scene-ts |
