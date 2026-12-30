# KAC-2: a rewind keeps the alarms of Kerbal Alarm Clock, and a time jump stops at one

Todo DESIGN-REVIEW-2026-12-23 (X1-G3 and X1-G4), flight recorder design 14.1 and 14.6.1. The `Alarms`
seam verb takes `clock=kac` for the mod's own list.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| KAC-2-kerbal-alarm-clock-alarms | operator by the calibration discipline (modded-parts, `lab-lko-tender-rcs`) | **LIVE-PROVEN 2026-12-30: `2026-12-30_2151` PASS** on its first flight (91cce2e0, 171 s). RF-34's flight with four alarms of the mod: after Rewind to Launch all four at once, the one that rang rings again, the ship's names the ship once it is back, a plain load keeps the list; then the in-game cell `KerbalAlarmClockJump`: a Warp to Time at the Space Center ends 1 s before an alarm of the mod and goes on when asked again | D9 rewind-to-launch |
