# Six Re-Fly lanes: a ship flown on first, a mission in between, a running loop, Minmus, Duna, and a restart

Authored 2026-12-27 from a reading of the code and the committed lanes; each row says whether it has flown. Each one puts a
merged Re-Fly next to something no lane had put it next to. All six use committed saves. The regexes were run
against lines built from the mod's own format strings and every spec passes `run.py --dry-run`; numbers that
no flight has measured (recording counts, supersede rows) are derived in the spec and are read on the first
flight. The `rewind` and `structure` blocks are report-only until then.

The first flights found four bugs, fixed in the same PR: SWL-4 (`2026-12-27_0111`) and RF-29
(`2026-12-27_0128`) lost the lab after the merge (REFLY-MERGE-LOSES-A-SHIP, two causes), SWL-4 kept the
first piece of the old flight (REFLY-FIRST-PIECE-STAYS), LX-4 (`2026-12-27_0132`) saw the loop built wrongly for
one frame (LOOP-BUILT-WHILE-LEAVING). On the fixed build SWL-4 (`_0312`) and RF-29 (`_0319`) brought the lab
back; both were red only on lane lines corrected since.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SWL-4-dropped-ship-flown-from-ts-then-refly | operator by the calibration discipline (stock-minimal; about 4 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0435`, 194 s); `2026-12-31_0032` missed the count and one id because the tender's first piece is cut now and its first half second kept, updated, to be flown again. A tender dropped by the orbital lab is flown on from the Tracking Station, committed again, then re-flown from the separation and merged: both recordings of its replaced history are superseded, the lab's are not, and the lab comes back once beside the re-flown tender. | D14 kerbin, science-mode, scene-flight, scene-ts, warp-1x |
| RF-28-refly-one-ship-fly-another-mission-refly-the-other | operator by the calibration discipline (stock-tree; about 5 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0446`, 224 s). Career: one ship of a split is re-flown and merged, a second mission is launched, put into orbit and committed, then the other ship is re-flown from before it: the second mission's recording stays, its launch cost is crossed once, its ship comes back in orbit once, and LedgerGroundTruth closes the career. | D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
| RF-29-restart-after-a-merged-refly | operator by the calibration discipline (stock-minimal; two KSP starts, about 6 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0607`, 197 s). The first relaunch after a merged Re-Fly: a new process reads back the same rewind point, slot states and recordings, the lost attempt stays hidden, both ships stand on their recorded orbits, and the other slot of the same point is re-flown and merged. | D14 kerbin, science-mode, scene-flight, scene-ksc, warp-1x |
| LX-4-refly-an-open-slot-of-a-running-loop | operator by the calibration discipline (stock-minimal; RF-13's kRPC mission; about 7 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0323`, 308 s). The open slot of a mission that is already looping is re-flown to orbit and merged and the loop is not touched again: its start date goes back with the clock, it is timed by the flight that counts from that flight's end on, and it draws the new attempt and never the lost one. | D14 kerbin, sandbox, scene-flight, scene-ksc, scene-editor |
| FAR-7-minmus-refly | operator by the calibration discipline (stock-minimal; about 3 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0114`, 88 s). The first Re-Fly started round Minmus: the station a supply ship has just left is re-flown for ten minutes; the ship's ghost leaves it from metres away, the ship comes back once, only the station's recording is replaced, and both stand on their recorded orbits in the Tracking Station. | D14 minmus, sandbox, scene-flight, scene-ts, warp-1x |
| FAR-8-duna-refly | operator by the calibration discipline (stock-minimal; about 3 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0116`, 87 s). FAR-7's flight round Duna, the first Re-Fly started at another planet, with a second station in orbit there that must not be touched. | D14 duna, sandbox, scene-flight, scene-ts, warp-1x |
