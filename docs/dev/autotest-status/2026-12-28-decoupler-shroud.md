# PP-93 and PP-94: Decoupler Shroud on replays

Branch `claude/project-thread-b0ex35`, todo DECOUPLER-SHROUD-SUPPORT. The mod joins the install
`modded-procedural` (pin `decouplershroud`, 0.9.2), so that install is provisioned again before the
flight and PP-49 is flown again: its reshaped sweep now holds a Procedural Parts decoupler with a
shroud. New fixture `eva2-lko-shroud` (`harness/tools/build_eva2_lko_shroud.py`): `eva2-lko-crewed`
with a three-shell shroud on Kerbal X's TD-25. New `PartAction button=jettison`, a shroud's own
Jettison. The DecouplerShroud in-game category has three cells that skip without the mod.

First flights, 2026-12-28 on commit ed182184: PP-93 PASS (`2026-12-28_1720`, 107 s, batch 3 of 3),
PP-94 PASS (`2026-12-28_1722`, 145 s, two recordings), PP-49 PASS (`2026-12-28_1725`, 120 of 121 cases
match). The pictures showed that PP-93's sweep compared too little: no stock decoupler (on an install
with ReStock their source is `ReStock`, which the list lacked), the real and the ghost shells under two
different names, and a shroud asked of radial parts the mod takes its module off. PP-49's missing case
asked Procedural Parts' decoupler for a cylinder; it has the pill shapes only. All four are corrected,
and PP-94 watches from the sunlit side.

Second flights, same day on commit 85618f12: PP-93 PASS (`2026-12-28_1754`, no setup fault, 54 of 54
pictures match, batch 3 of 3), PP-94 PASS (`2026-12-28_1757`), PP-49 PASS (`2026-12-28_1800`, 120 of
121). The last case, `pill-shroud`, differs because the two mods disagree on a loaded save: the live
shroud floats 0.4 m above a 0.2 m decoupler (`mod-compatibility-notes.md`, "Decoupler Shroud"). The
replay draws it where the player built it. The case now takes a length of 1 m, where both agree:
PP-49 PASS (`2026-12-28_1834`, 156 s, 121 of 121).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-93-part-parity-decoupler-shroud | operator by the calibration discipline (modded-procedural) | **LIVE-PROVEN 2026-12-28 (`2026-12-28_1754`).** The mod's Jettison button recorded once on the TD-25; every stock, ReStock+ and mod decoupler with a top node beside its ghost in the shroud shapes a player gives it (three shells, one shell with a flag, a 3.75 m ring), report-only; the three DecouplerShroud cells: each decoupler shows its shroud in size and texture and loses it on the event, none when it is switched off, the mod's decoupler in its own diameter | D14 kerbin, sandbox, scene-flight |
| PP-94-decoupler-shroud-staging-replay | operator by the calibration discipline (modded-procedural) | **LIVE-PROVEN 2026-12-28 (`2026-12-28_1757`).** Kerbal X recorded through a decouple that throws its shroud, committed, rewound and watched at 20 m from the probe beside it: a ghost of the TD-25 with its shroud, the TD-25 leaving the ghost at the staging, five pictures | D14 kerbin, sandbox, scene-flight |
