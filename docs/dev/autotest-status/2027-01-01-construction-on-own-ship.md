# EVA-32: EVA construction on a ship of the kerbal's own flight

For todo OWN-SHIP-CONSTRUCTION-SHOWS-LATE, found in the owner's playtest of 2027-01-01. EVA-11 and EVA-25 change a ship that is not in the flight, and
record the kerbal alone; here the ship itself is recorded when he steps out. EVA-11 also pins that the part in his hand is recorded beside him.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-32-construction-on-own-ship | operator by the calibration discipline (stock-minimal) | **LIVE-PROVEN 2027-01-01: `2027-01-01_1736` PASS**, 154 s wall, all 9 patterns. The runs before it were lane faults: no pocket key in the save (`2027-01-01_1650`), then a battery too big to leave room for the panel (`2027-01-01_1722`). EVA-11 `2027-01-01_1652` and EVA-25 `2027-01-01_1654` are green on the same code. A strut cube put on and taken off and a panel taken off are on the ship's own recording, with no second claim; after a Rewind to Launch the replayed ship shows and hides them one by one | D9 rewind-to-launch, D14 kerbin, sandbox, scene-flight |
