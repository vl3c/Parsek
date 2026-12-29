# FW-44: a landed ship stands until its next flight in a save that does not mark it

FW-43's rover was marked by the game when its second flight was committed. A save of 1.0.4 can hold the same two flights with
the switch link alone (todo SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT-UNMARKED), so this lane plays them from a committed save without the
mark. Its log patterns were read against FW-43's flown log. Not flown yet.
It covers the switch link only: a ship left for another ship's docking, and the map stand-in that yields, have unit tests and no lane.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FW-44-landed-ship-stands-with-no-mark | operator by the calibration discipline (stock-minimal; tag `pending-flight`) | Never flown. A rover's first replay ends on the ground and its ghost stands there, seen from a second rover beside it and then watched, until its second flight takes over, though the save names that flight only by the switch link | boot facts only |
