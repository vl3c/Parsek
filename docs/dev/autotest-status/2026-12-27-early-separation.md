# ESP-1 and ESP-2: a ship dropped about a second after the recording started, then rewound and re-flown

Authored 2026-12-27 from a reading of the code. ESP-1 flew green; ESP-2's first flight (`2026-12-27_0809`) was red on a
real bug, REFLOWN-SHIP-LOST-AFTER-A-REWIND, now fixed; the next one (`_0835`) was green. A recording counts as history unless the clock was seen at
most 2 s after its start, so a split inside the first 2 s puts both ships and the rewind point on the edge of that rule. Both
lanes start from the committed `lab-lko-tender-rcs`; the times are RF-29's measured ones. Every log line they ask for was
checked against a sample built from the C# format string and against one bad sample per failure; that proves the patterns, not
the flights. The structure and rewind blocks are report-only.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| ESP-1-split-in-first-two-seconds-then-rewinds | operator by the calibration discipline (stock-minimal, `lab-lko-tender-rcs`; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0805`, 141 s). The lab's recording starts at UT 359 and its tender undocks at UT 360. The Timeline's Warp to time goes back to UT 360, between the two, and later Rewind to Launch goes back to UT 344: each time neither ship is in the world while the recordings play, and the Tracking Station puts both back once, at their places | D9 rewind-to-launch; D14 kerbin, science-mode, scene-flight, scene-ksc, scene-ts, warp-1x, warp-rails |
| ESP-2-split-in-first-two-seconds-then-reflies | operator by the calibration discipline (stock-minimal, `lab-lko-tender-rcs`; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0835`, 223 s). The same split, its rewind point under 2 s after the lab's start. The tender is re-flown and merged: the lab comes back once. The lab is re-flown and merged, which cuts its recording under 2 s after its start: the tender comes back once. A Rewind to Launch then finds the launch save on that short first piece and puts each re-flown ship back once | D9 rewind-to-launch; D14 kerbin, science-mode, scene-flight, scene-ksc, scene-ts, warp-1x, warp-rails |
