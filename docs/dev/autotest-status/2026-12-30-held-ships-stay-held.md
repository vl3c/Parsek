# Ships that wait stay ghosts through a second rewind and a merged Re-Fly

Two new lanes for the todos SECOND-REWIND-LOSES-HELD-SHIPS and MERGED-REFLY-LOSES-HELD-SHIPS. WSH-2 holds a relay over one
rewind; WSH-10 adds a launch made while it waits and the rewind to that launch. RB-3 holds a ship in a Re-Fly and never
merges; WSH-8 merges, on RF-28's pad split. WSH-8 is green
(`2026-12-31_0045`). WSH-10's first flight (`2026-12-31_0045`) held every line up to the Tracking Station and then used the
wrong step to leave it, so its last part, the relay in the next flight, is still to be seen. The third todo of that fix, a ship made a ghost by a flight
after a stock revert (REVERT-LOSES-CHAIN-SHIPS-AFTER-THE-FLIGHT), has unit tests and no lane.

The log patterns were compared with sample lines written from the C# format strings.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-10-held-relay-survives-a-second-rewind | operator by the calibration discipline (stock-minimal, `b17-duna-pad`) | FLOWN ONCE, stopped by a wrong step, corrected. After a rewind to a launch made while a relay waited for its second flight, the relay is still listed in the Tracking Station and is a relay node there and in the next flight | D1 switch-segment; D9 rewind-to-launch |
| WSH-8-held-ship-survives-a-merged-refly | operator by the calibration discipline (stock-tree, `cs-career-mun4`) | GREEN `2026-12-31_0045`. A ship a Re-Fly held for its later flight is still listed in the Tracking Station after the merge, and after a load of a save made then | D1 switch-segment; D9 rewind-to-separation |
