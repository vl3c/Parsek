# A multiplayer save opens only with Parsek (multiplayer R7-11)

One lane, `RACE-36`, and a category for it, `RaceSaveLock`. Every save file of a multiplayer game names a KSP version
that no KSP opens, and Parsek puts the real one back before stock reads it. The lane runs stock's own save and load
code over such files: on the disk, with Parsek's readers off (what a KSP without Parsek does), saved and loaded again,
through the Space Center's Load window, with F9, and from the main menu. Never flown: owed is the first flight, and with
it `flight_efficiency.py`.

The patterns were matched before a flight against the lines the game's own code writes (`Race36LaneLogTests`). What
the lane does not show is a KSP without the DLL: the provisioner makes no such instance, and the harness drives
the game through Parsek.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-36-saves-need-parsek | operator by the calibration discipline (stock-tree; tag `pending-flight`) | AUTHORED 2026-12-27, NEVER FLOWN (multiplayer R7-11). The lock in the save and in its list file; stock's list, LoadGame and save upgrade over it, with and without Parsek's readers; a save, load and save again that changes only what stock changes; the Space Center's Load window, F5 and F9, and Continue at the main menu | D19 save-lock |
