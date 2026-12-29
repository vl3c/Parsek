# PP-127: the parts of Kerbal Aircraft Expansion beside their replays

One lane on `modded-planes`, which now also installs Kerbal Aircraft Expansion 2.8.1.2 (todo
KERBAL-AIRCRAFT-EXPANSION). Written 2026-12-28 in a cloud session. It is the first parity lane
that sweeps in the air and in orbit in one flight: the pad host is put in orbit in between, which works.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-127-part-parity-kerbal-aircraft-expansion | operator by the calibration discipline (modded-planes, `b1-pad-craft`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_1938` PASS attempt 1** (084874bcb, 487 s): all 40 cases match, batch 4 passed, 4 skipped. First flight `2026-12-28_1857` (PASS, 441 s): of 42 cases 20 failed the comparison and 2 did not run: blade angles (now left to `SPIN_TRANSFORMS`), a second smoke emitter on three vintage propellers (fixed), and the jump jet, which stock cannot start (now left out). Three labels: every propeller and rotor burning full and low over the KSC, all 16 parts stowed in every skin, and the electric propeller and heat glow in orbit, beside their ghosts, plus the `PartPacks` cells (propellers up and down, both radial engines' paints). Verdicts report-only | D14 kerbin, sandbox, scene-flight |

Flown beside it on the same build, because the fix touches every engine with that kind of smoke:
PP-7, `2026-12-28_1951` PASS (925 s): 128 cases, 121 match, 6 warn, 1 accepted fail, nothing past the
baseline. PP-60 (B9 Aerospace, SXT Continued, Ven's engines), `2026-12-28_2325` at 984b7d5ba: INVALID
(parity-incomplete), out of time with 217 of 222 cases; no case is touched by the fix (its log line never
appears). `b9.engine.vs1` fails twice since the ghost poses its holder, a limit of the test (todo
KERBAL-AIRCRAFT-EXPANSION). PP-60 needs a longer time box or fewer cases; the next flight is with RealPlume.
