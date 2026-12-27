# Long rewatches on committed saves: a whole Mun mission, a probe carrier, a docking

Three new lanes, authored 2026-12-27, not flown yet. Every long rewatch lane before them (MRW-14 to MRW-17,
MRW-24) needs the owner's own saves. A rewatch needs the launch save of its mission, so each of these
records its mission in the lane, commits it and then rewatches it, and compares the career save after the
visit with the one before it.

MRW-29 flies B13 with a new mission parameter, `surfaceCommitEnabled = false`: the mission ends on the
Mun with the recorder still running, so the walk, the flag and the boarding belong to the same flight.

Changed: `MRW-21-rewatch-science-station-links-loaded` runs the in-game category `MissionRewatch` inside
its visit (the test runner now takes no baseline and clears no ghost while a rewatch runs). Its row stays
in `../autotest-status.md`. On `2026-12-27_0504` the command seam refused the batch (`far-watch-active`), so
it now lets RunTests through while a rewatch runs; `2026-12-27_0555` is green with all four cells passed.

Read on the first flights: the recordings counts (windows of two values), the end of each probe's
recording in MRW-30 and the UT at which MRW-29's visit ends by itself.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MRW-29-whole-mun-mission-to-its-end | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0529`, second attempt, 2602 s for both; on the first the kerbal stood 13.8 m from the hatch, so a step closer now comes first, not flown yet). Kerbal X flies to the Mun and lands, Jeb plants a flag and boards, the Space Center exit commits. The rewatch goes from the launch through every recording with three jumps and three warps, `]` steps to the walking kerbal, the flag stands, the watch follows the boarding, and the visit ends by itself at the mission's end. No early end, no cancelled jump, no lost watch; `verified=True`, careerCompare clean. | D1 auto-record-launch, D4 exo-ballistic / cohesive-cross-body-coast, D14 |
| MRW-30-probe-carrier-rewatched | operator by the calibration discipline (stock-minimal; tag `pending-flight`) | **Authored 2026-12-27, not flown yet.** A carrier releases four probes and the first is flown again a minute later from the Tracking Station. The rewatch crosses the first release under warp, `]` reaches all four probes and `[` goes back, the first one while it coasts between its two recordings, and the watch rides it onto the second. All five ships stand once after the return; careerCompare clean. | D14 |
| MRW-31-rewatch-a-mission-that-docks | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0456`, 216 s). A station is flown and committed, then a tug docks with it and undocks. The rewatch of the tug's mission holds the real station back, follows the tug into the joined ship and out of it, and steps to the station. The return leaves the station and the tug once each, three parts each; careerCompare clean. | D14 |
