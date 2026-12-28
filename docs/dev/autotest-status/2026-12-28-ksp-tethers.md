# PP-117: lines and cables of KSP Tethers on replays

Todo KSP-TETHERS-NOT-ON-REPLAYS. KSP Tethers 1.1.0 joins the install `modded-parts` (provision it again before the
flight). One lane, two halves: the new in-game category `GhostCables` (2 FLIGHT cells) records a cable of the mod
between two real ships and draws a recorded one between two ghosts (picture `ghost-cables.png`); then Valentina
goes out of Kerbal X in orbit, clips her line on with the mod's key, Y stays the mod's, and a Mission Rewatch shows
the line.

First flight `2026-12-28_1825`: INVALID. `GhostCables` passed 2 of 2, but the spacewalk had no line and she drifted out
of the hatch's reach (35 m). The lane had counted on the mod's automatic clip, which version 1.1.0 never does in KSP
1.12.5 (`docs/dev/mod-compatibility-notes.md`, "KSP Tethers"). It now clips by hand, as a player does (Y twice), and
moves her only right before she boards. Not flown again yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-117-tether-lines-and-cables-in-replays | operator by the calibration discipline (modded-parts; tag `pending-flight`) | AUTHORED 2026-12-28, not green yet (`2026-12-28_1825` INVALID, ship cables 2 of 2). A kerbal's line and a ship cable recorded at their changes and drawn from ghost to ghost, and the Y key left to the mod on EVA | D14 kerbin, sandbox, scene-flight |
