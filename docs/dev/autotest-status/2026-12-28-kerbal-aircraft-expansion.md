# PP-127: the parts of Kerbal Aircraft Expansion beside their replays

One lane on `modded-planes`, which now also installs Kerbal Aircraft Expansion 2.8.1.2 (todo
KERBAL-AIRCRAFT-EXPANSION). Written 2026-12-28 in a cloud session. It is the first parity lane
that sweeps in the air and in orbit in one flight: the pad host is put in orbit in between, which works.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-127-part-parity-kerbal-aircraft-expansion | operator by the calibration discipline (modded-planes, `b1-pad-craft`) | **FLOWN ONCE 2026-12-28 (`2026-12-28_1857` PASS, 441 s), second flight owed.** Of 42 cases 20 failed the comparison and 2 did not run: blade angles (now left to `SPIN_TRANSFORMS`), a second smoke emitter on three vintage propellers (fixed), and the jump jet, which stock cannot start (now left out). Three labels: every propeller and rotor burning full and low over the KSC, all 16 parts stowed in every skin, and the electric propeller and heat glow in orbit, beside their ghosts, plus the `PartPacks` cells (propellers up and down, both radial engines' paints). Verdicts report-only | D14 kerbin, sandbox, scene-flight |
