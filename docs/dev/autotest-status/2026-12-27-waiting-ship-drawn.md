# A ship that waits between two of its flights is drawn there after a rewind

One new lane, authored 2026-12-27 with the fix of todo
REWIND-BETWEEN-TWO-FLIGHTS-OF-A-SHIP-SHOWS-NOTHING. It flew green on 2026-12-27. It runs on `cs-career-mun4` in the
stock-tree instance.

The rewind used to strip such a ship one step before the vessel hold, so no ghost stood in for it. The
strip now leaves it to the hold. TSD-2 plays the same flights from the Tracking Station, where a held ship
is hidden; its two patterns on the rewind read the hold line instead of the strip line, and it is green
on the fixed build too (`2026-12-27_1033`).

Each required pattern of RW-30 was run against lines built from the mod's own format strings, and each one
fails on the log the defect would write or when its own line is missing. The spec passes `run.py --dry-run`.

Read on the first flight: the distance between the probe and the ghost (about 23 km from the orbit period),
that the probe still stands on the runway while the mission in between plays on the pad, and the release
reason when the second flight starts. The `structure` block is report-only.

Not covered: a waiting ship on the ground (MRW-27 flew the hold ghost of a landed ship),
and a ship whose first flight was never recorded, which is still stripped and drawn by nothing.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RW-30-ship-waiting-between-two-flights-drawn | operator by the calibration discipline (stock-tree; tag `flown`; about 5 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_1029`, 251 s). A ship flown twice, rewound to a mission between its two flights: a probe flown near it sees it once as a hold ghost and no live ship, the ghost gives way to the second flight's replay, and at that flight's end the real ship is there once. | D1 switch-segment; D6 basic-playback; D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-ts, scene-editor, scene-flight |
