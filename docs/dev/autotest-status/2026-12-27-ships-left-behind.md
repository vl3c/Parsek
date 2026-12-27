# Five lanes for fixes that no flight has checked: ships left behind, a root pod with a strut, an old damaged Re-Fly point, a pause between two stops

Authored 2026-12-27 from a reading of the code; all flown green that day. Four of them are the first flight of a
fix that had unit tests only (LEFT-SHIP-CRASH-PREDICTED-LATE, SPAWN-CARRY-LONG-GAP,
MISSING-MOD-DISABLES-REWIND-POINT, ROOT-PART-FALSE-DECOUPLE), the fifth closes the lane half of S7-G1.
Three hosts are new and derived from `gs2-orbital-stack` by `harness/tools/build_left_ship_stacks.py`
(orbit and strut lines only; `test_left_ship_stacks.py` holds the drift check and the geometry). RF-30 uses
the new staging key `[[fixture.rewindPointDamage]]` (`harness/README.md`). The regexes were run against lines
built from the mod's own format strings, with samples of each defect that must red them; every spec passes
`run.py --dry-run`. The `structure`, `endings` and `routes` blocks are report-only until the first flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| ASR-12-ship-left-falling-to-the-mun | operator by the calibration discipline (stock-minimal; tag `flown`; about 4 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0602`, 111 s). The player leaves his crewed ship while it falls to the Mun and goes to the Space Center: the predicted path ends at the first impact, about UT 1450, though stock's own list goes on past the Mun; the crew is dead at that date and no ship comes back after a rewind. | D9 rewind-to-launch; D14 sandbox, scene-flight, scene-ksc, scene-ts |
| SPW-13-debris-back-after-years | operator by the calibration discipline (stock-minimal; tag `flown`; about 3 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0449`, 102 s). Two stages and the ship left on an orbit that keeps meeting Minmus are there 35 years later as real ships, once each, at least one after 8 or more sphere changes, and again after a save and a load. | D5 controlled-decoupled-child; D9 rewind-to-launch; D14 kerbin, sandbox, scene-flight, scene-ksc |
| RF-30-missing-mod-keeps-the-refly-point | operator by the calibration discipline (stock-minimal; tag `flown`; about 2 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0607`, 48 s). Two Re-Fly points that carry the lasting corrupted mark of an older version lose it at load; the one with a part no install has is refused by the part's name and stays unmarked and open, the other re-flies and merges. | D9 refly-gate; D14 kerbin, sandbox, scene-flight |
| DKN-12-root-part-with-autostrut | operator by the calibration discipline (stock-minimal; tag `flown`; about 4 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0453`, 191 s). A ship whose root pod carries an autostrut goes on and off rails twice and drops its lower stage while recording: stock's strut breaks on the root are skipped, only the decoupler is recorded, and the ghost is drawn with 41 parts before the drop and 28 after it. | D9 rewind-to-launch; D14 kerbin, sandbox, scene-flight |
| RVR-32-pause-between-two-stops | operator by the calibration discipline (stock-minimal; tag `flown`; about 2 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0448`, 54 s). Pause pressed while a two-stop relay route drives from B to A: the run delivers and only then the route pauses, no second run leaves, and a quicksave made in between brings the pause order back. | D14 sandbox, scene-flight |
