# Ships that wait stay ghosts through a second rewind and a merged Re-Fly

Two new lanes for the todos SECOND-REWIND-LOSES-HELD-SHIPS and MERGED-REFLY-LOSES-HELD-SHIPS. WSH-2 holds a relay over one
rewind; WSH-10 adds a launch made while it waits and the rewind to that launch. RB-3 holds a ship in a Re-Fly and never
merges; WSH-8 merges, on RF-28's pad split. WSH-8 flew once (2026-12-31_0007) and did all it should; one pattern asked for
UT 185860 and the listing came at 185859.9, so the window was widened. WSH-10 has not flown. The third todo of that fix, a ship made a ghost by a flight
after a stock revert (REVERT-LOSES-CHAIN-SHIPS-AFTER-THE-FLIGHT), has unit tests and no lane.

The log patterns were compared with sample lines written from the C# format strings.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-10-held-relay-survives-a-second-rewind | operator by the calibration discipline (stock-minimal, `b17-duna-pad`) | NOT FLOWN YET. After a rewind to a launch made while a relay waited for its second flight, the relay is still listed in the Tracking Station and is a relay node there and in the next flight | D1 switch-segment; D9 rewind-to-launch |
| WSH-8-held-ship-survives-a-merged-refly | operator by the calibration discipline (stock-tree, `cs-career-mun4`) | FLOWN ONCE, red by one number of its own check, corrected since. A ship a Re-Fly held for its later flight is still listed in the Tracking Station after the merge, and after a load of a save made then | D1 switch-segment; D9 rewind-to-separation |
