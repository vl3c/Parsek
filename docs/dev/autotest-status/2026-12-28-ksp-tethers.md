# PP-117: lines and cables of KSP Tethers on replays

Todo KSP-TETHERS-NOT-ON-REPLAYS. KSP Tethers 1.1.0 joins the install `modded-parts` (provision it again before the
flight). One lane, two halves: the new in-game category `GhostCables` (2 FLIGHT cells) records a cable of the mod
between two real ships and draws a recorded one between two ghosts (picture `ghost-cables.png`); then Valentina
goes out of Kerbal X in orbit, clips her line on with the mod's key, Y stays the mod's, and a Mission Rewatch shows
the line.

First flight `2026-12-28_1825`: INVALID. `GhostCables` passed 2 of 2, but the spacewalk had no line and she drifted out
of the hatch's reach (35 m). The lane had counted on the mod's automatic clip, which version 1.1.0 never does in KSP
1.12.5 (`docs/dev/mod-compatibility-notes.md`, "KSP Tethers"). It now clips by hand, as a player does (Y twice), and
moves her only right before she boards.

Second flight `2026-12-28_1846`: INVALID, two faults of the lane. (1) Her line was clipped on but not recorded: the lane
had switched off the hidden setting `autoRecordOnFirstModificationAfterSwitch` (it keeps the in-game cells' ships
unrecorded). With it off nothing samples a kerbal who is flown and has changed nothing yet; a player always has it on
(clamped at every load), and EVA-17, which leaves it on, records her from the first step. The lane now switches it on
again before she goes out. (2) `MenusKey` was refused in a Mission Rewatch; it is let through there now, so F2 can clear
the screen for the pictures.

Third flight `2026-12-28_2308`: PASS, 255 s. Her line is written 0.07 s after the clip and five more times as it pays
out from 1.49 to 4.14 m. The mod gives 1.35 x the distance + 0.6 m of rope, so 1.49 m was 0.66 m between the ends; the
replay drew it with 0.67 m. On the pictures it runs from her backpack to the RCS block she clipped it to.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-117-tether-lines-and-cables-in-replays | operator by the calibration discipline (modded-parts; tag `flown`) | LIVE-PROVEN 2026-12-28 (`2026-12-28_2308`). A kerbal's line and a ship cable recorded at their changes and drawn from ghost to ghost, and the Y key left to the mod on EVA | D14 kerbin, sandbox, scene-flight |
