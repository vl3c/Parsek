# Ships that wait: a hidden next flight, and two launches of one craft

Two new lanes for the todos HIDDEN-FLIGHT-HIDES-THE-WAITING-SHIP and SECOND-REWIND-LOSES-HELD-SHIPS. RW-30 and WSH-5 hold one
ship whose next flight is drawn, and RW-30 takes another craft for the ship beside it on purpose; WSH-12 launches the same
craft again, WSH-13 unticks the next flight. Both have flown.

The log patterns were compared with sample lines written from the C# format strings.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-12-two-launches-of-one-craft-wait | operator by the calibration discipline (stock-tree, `cs-career-mun4`) | GREEN `2026-12-31_1522`. A ship that waits is drawn beside a new launch of its craft, and after a second rewind both launches wait, each with its own ghost, map icon and Tracking Station row, until its own flight | D1 switch-segment; D9 rewind-to-launch |
| WSH-13-ship-waits-through-a-hidden-flight | operator by the calibration discipline (stock-minimal, `b17-duna-pad`) | GREEN on the log of `2026-12-31_1453`, whose own verdict was red only by the lane's id patterns (corrected, checked again with the harness's `evaluate_expectations`). A ship whose next flight has its playback box unticked keeps its icon and orbit line in the Tracking Station and on the flight map until its next drawn flight. Owes a flight since 2027-01-01: it now also asks that the Tracking Station keeps the same map vessel over the end of the first flight (MAP-GHOST-MADE-ANEW-AT-THE-END) | D1 switch-segment; D9 rewind-to-launch |
