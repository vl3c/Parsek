# H81 to H84: a time jump stops at an alarm

Branch `claude/project-thread-t8gwna`, todo DESIGN-REVIEW-2026-12-23 (X1-G4), flight recorder design 14.6.1. One lane per
scene and host. The cells add real alarms of stock's Alarm Clock and wait for stock to ring them; `[JumpAlarmTest] cell=`
lines carry the numbers judged. On the code before the rule every cell fails on its first clock check.

Not covered live: the three dialogs' sentence and the watch that must not start after a stopped Fast-Forward (unit tests
and a source gate), the way forward of a Warp to Time after its rewind (the same method as H84's).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| H81-jump-alarm-orbit | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` + `spawn-room`; LIVE-PROVEN 2026-12-29; tag `flown`) | **LIVE-PROVEN 2026-12-29: `2026-12-29_1927` PASS** on its first flight (5ab240b178, 74 s). A Real Spawn Control Warp in orbit ends 1 s before an alarm, the player's group placed beside the replay ship, which is not real; the next Warp makes it real | D13 real-spawn-control, D14 kerbin, sandbox, scene-flight |
| H82-jump-alarm-landed | operator by the calibration discipline (stock-minimal, `gloops-airshow` + `spawn-control-target`; LIVE-PROVEN 2026-12-29; tag `flown`) | **LIVE-PROVEN 2026-12-29: `2026-12-29_1928` PASS** on its first flight (5ab240b178, 65 s). On the pad: a Warp runs past an alarm that does nothing and ends 1 s before one that stops warp, a Fast-Forward ends 1 s before one that pauses the game, the last Warp makes the replay ship real | D13 real-spawn-control, D14 kerbin, sandbox, scene-flight |
| H83-jump-alarm-tracking-station | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` + `leaves-departure`; LIVE-PROVEN 2026-12-29; tag `flown`) | **LIVE-PROVEN 2026-12-29: `2026-12-29_1929` PASS** on its first flight (5ab240b178, 51 s). Warp to Spawn ends 1 s before an alarm, no ship made and the replay still selected; the next press makes the ship real | D14 kerbin, sandbox |
| H84-jump-alarm-space-center | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` + `leaves-departure`; LIVE-PROVEN 2026-12-29; tag `flown`) | **LIVE-PROVEN 2026-12-29: `2026-12-29_1930` PASS** on its first flight (5ab240b178, 51 s). A Warp to Time runs past an alarm that does nothing, ends 1 s before one that stops warp, and reaches its time when asked again | D14 kerbin, sandbox, scene-ksc |
