# LSD-28: a looped ship docks at the station's port as it stands now

Todo TURNED-PORT-VISITS. LSD-24's save and drive, with the station's port put on the side of its hub, a
quarter turn from the recorded place, by the new fixture key `[[fixture.partPose]]` (`harness/README.md`).
Flown dry by `DockedHoldTests.Lane_SeesTheHoldAndTheLeave`, which works the expected distance out from the
lane's file. LSD-24 stays the check of a station nothing was turned on; it is owed one flight on the same
build. Not covered: a supply route at a turned port (the same code draws it) and the way in seen by eye.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LSD-28-looped-ship-at-a-turned-port | operator by the calibration discipline (stock-minimal, `minmus-station-recorded`) | NOT YET FLOWN, authored 2026-12-28 (todo TURNED-PORT-VISITS). Wanted: `station port turned since the recording` with 1.96 m and 90 degrees on the way in and again on the way out, the dock at 3.28 m from the hub instead of 2.97 m, the ship held docked, and the leave drawn beside the live station | D14 minmus, sandbox, scene-flight |
