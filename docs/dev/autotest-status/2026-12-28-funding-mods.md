# FMP-1: State Funding, Bureaucracy and Mission Controller 3 across a Rewind-to-Launch

Branch `claude/project-thread-e344md`, todo CALENDAR-MODS-MONEY. Host `career-pad-craft-funding-mods`
(career-pad-craft with nine-minute budget periods) on the new install `modded-funding` (stock-minimal
plus State Funding Continued 0.6.19.1, Bureaucracy 1.8.14, Mission Controller 3.4.1 and what they need,
kRPC port base 50660). Three periods end; the rewind lands between the first and the second, and the
second ends again while the recorded probe's replay is in orbit. Not flown by it: Mission Controller's
stage recovery, revert fee and seat bonus, Bureaucracy's training, retirement and penalties (unit tests).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FMP-1-funding-mods-paid-once-after-rewind | operator by the calibration discipline (modded-funding) | **LIVE-PROVEN 2026-12-29 `_1428`** (db784764, PASS on its first flight). The hooks find their methods in the three released DLLs; each budget period is filed as a payment of its own; after a Rewind-to-Launch between periods 1 and 2, periods 2 and 3 are paid again and counted once, and funds 667,444, science 103 and reputation 10.0 end as before the rewind; ground truth `total=3 passed=2 skipped=1` | D8 funds, recalc-engine, ksp-state-patcher, ground-truth-harness; D9 rewind-to-launch; D14 career, scene-ksc, scene-ts |
