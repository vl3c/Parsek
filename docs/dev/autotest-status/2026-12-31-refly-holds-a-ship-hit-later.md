# CI-21: a Re-Fly begun before a kept flight damages a ship holds that ship until the hit

One new lane for todo REFLY-START-MISSES-A-LATER-HIT. CI-20 is the same hit with a plain rewind; WSH-8 holds a ship in a Re-Fly
for a flight of its own. CI-21 joins the two: WSH-8's host and pad split, and a second ship put beside the first one that breaks
its parachute off. The log patterns are from the C# format strings and from CI-20's and WSH-8's flown lines. Green on
its second flight (`2026-12-31_0346`, 262 s, 12 of 12 patterns); the first placed the second ship while the pad still held it packed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CI-21-refly-holds-a-ship-hit-later | operator by the calibration discipline (stock-tree, `cs-career-mun4`) | Green `2026-12-31_0346`. A ship that a kept flight damages later is taken out of the world when an earlier Re-Fly starts, is put back once without the lost part at the hit, and stands so after the merge | D9 rewind-to-separation |
