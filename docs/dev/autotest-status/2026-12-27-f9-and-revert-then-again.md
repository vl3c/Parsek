# LBR-1 and RVT-1: F9 to a save from before a rewind, and a launch flown again after a revert

Authored 2026-12-27 from a reading of the code. LBR-1 is green; RVT-1's first full flight found a bug and waits for its fix's flight. Both come from a read of every spec's steps for things a
player does often and no lane plays. About 90 lanes load a save after a rewind, all of them a save made after it. 11 lanes press
Revert to Launch, and none records and saves that same ship again. Both use `cs-career-mun4`, stock crafts and the direct orbit
teleport, so no ascent is flown. Every log line they ask for was checked against a sample built from the C# format string and
against one bad sample per failure; that proves the patterns, not the flights. The rewind block is report-only; the career
comparison of LBR-1 gates.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LBR-1-f9-to-a-quicksave-from-before-the-rewind | operator by the calibration discipline (stock-tree, `cs-career-mun4`; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0841`, 234 s). Mission A is in orbit, saved and quicksaved. After a Rewind to Launch the player hires, upgrades the runway and saves mission B with the same craft (same persistent id). F9 to the quicksave: career, kerbals, buildings and ships equal the quicksave at once and after B's dates, B is off the timeline, A's ship gets no copy, and a second Rewind to Launch of A puts its ship back once | D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-editor, scene-flight, scene-ts |
| RVT-1-revert-then-fly-it-again | operator by the calibration discipline (stock-tree, `cs-career-mun4`; tag `pending-flight`) | **RED 2026-12-27** (`2026-12-27_0845`, on main's behaviour: a ship put back beside the other half of its own launch paid the Kerbin Rendezvous record, todo PUT-BACK-SHIP-COUNTS-AS-ANOTHER-LAUNCH, fixed). The flight on the fix is owed. The first try drops a second ship with control and is reverted to launch: its recordings, its rewind point and that point's file are gone. The same ship is flown again and saved, the dropped ship is re-flown from the second try's point and merged, and Rewind to Launch goes to the second try's start: the two ships come back once each, and the launch is paid once | D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-editor, scene-flight, scene-ts |
