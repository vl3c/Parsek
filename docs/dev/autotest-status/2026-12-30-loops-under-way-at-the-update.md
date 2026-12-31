# FFL-185 and FFL-186: loops saved by 1.0.6 with ships under way finish their runs

Both load a save as 1.0.6 wrote it, with the loop running (preset family `forged-old-loop-<flight>`, `LoopRules/ForgedSave.cs`).
Todos LOOP-TOUR-HAND-OVER-DROPS-COPIES and LOOP-BASE-AND-BACK-WITH-A-PROBE-NOT-A-TOUR. `OldLoopLaneTests` flies both dry over the
units the real builder makes of the same saves. FFL-186 is the only place where the search for the launches of 1.0.6 runs after a
load at its real pace.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-185-loop-of-1-0-6-two-ships-under-way | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-old-loop-kerbin-duna-base-and-back-probe`) | LIVE-PROVEN `2026-12-30_2352` (first flight, 395 s). Two ships of 1.0.6 on their way to Duna and back are drawn after the load; the second flies on when the first is done, beside the first launch of 1.0.7 too, which is clean at its four edges, the way home included | D9 fast-forward; D11 reaim-lambert |
| FFL-186-loop-of-1-0-6-past-eve-to-a-base-and-back | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-old-loop-kerbin-past-eve-duna-base-and-back-probe`) | LIVE-PROVEN `2026-12-30_2359` (first flight, 413 s). The loop waits until the launches of 1.0.6 are found, then the ship that stands at the Duna base flies home as it left, clean at both edges; the next launch is clean at all six | D9 fast-forward; D11 reaim-lambert |
