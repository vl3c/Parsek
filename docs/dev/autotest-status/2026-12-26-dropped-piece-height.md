# TSS-5: a dropped piece with no ground sample comes back at its recorded height

Todo LANDED-SPAWN-HANGS-IN-THE-AIR. KSS-1 raised a dropped stage by 1.4 m in `2026-12-26_1748`; on the fix (`2026-12-26_1818`, PASS) every stage was destroyed, so it showed nothing. This lane brings the stage with it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| TSS-5-dropped-piece-keeps-its-height | operator by the calibration discipline (stock-minimal, `gloops-airshow` + preset `landed-piece-no-sample`) | AUTHORED 2026-12-26, first flight owed. From the Tracking Station past the recording's end: `LANDED spawn ... (Dropped Stage) keeps its recorded height: alt=63.91 pqsTerrain=63.3x recordedClearance=0.59m`; the raise `Clamped altitude ...` is forbidden. The structure block is report-only. | D6 spawn-at-end-pid-dedup; D14 kerbin, warp-rails, scene-ts, sandbox |
