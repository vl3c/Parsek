# FW-44: a landed ship stands until its next flight in a save that does not mark it

FW-43's rover was marked by the game when its second flight was committed. A save of 1.0.4 can hold the same two flights with
the switch link alone (todo SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT-UNMARKED), so this lane plays them from a committed save without the
mark. First flight 2026-12-29 (`2026-12-29_1328`, build of b5a233e3f4): PASS, 231 s. The ghost stood from UT 54.9 to 300.2, unwatched
and watched, and each time the second flight took over at 300.2. FW-43 flew green again on the same build (`2026-12-29_1332`, 294 s).
It covers the switch link only: a ship left for another ship's docking, and the map stand-in that yields, have unit tests and no lane.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FW-44-landed-ship-stands-with-no-mark | operator by the calibration discipline (stock-minimal) | LIVE-PROVEN 2026-12-29, first flight. A rover's first replay ends on the ground and its ghost stands there, seen from a second rover beside it and then watched, until its second flight takes over, though the save names that flight only by the switch link. Act 3, a scene that begins during the wait, added the same day, green in `2026-12-29_1853` (`2026-12-29-waiting-ship-after-a-scene-change.md`) | boot facts only |
