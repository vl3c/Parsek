# 2026-12-29: a multiplayer game with the planets of a mod

One new lane and one that moved, for the rule of design 7.2 "Every player has the same planets" (todo MP-PLANET-MODS, plan R7-17).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-62-planet-mod-game | operator by the calibration discipline (modded-planets, one copy; tag `race`) | AUTHORED 2026-12-29; **LIVE-PROVEN `2026-12-30_1202` PASS** (134 s, d68c5bfee, DLL sha256 prefix 969f4e263342), after a first flight red on its own check, see below. On Outer Planets Mod a save of a game with KSP's own planets is refused and left alone, a game made there has the mod's planets, an orbit of Sarnus is on both boards, and the second player's space center, pad and camera stand right under Kopernicus. Its patterns are checked by xUnit `Race62LaneLogTests` | D14 sandbox, scene-ksc, scene-editor, scene-flight; D19 create, join, two-saves, content-check, refused-load, gameplay-mods, player-sites, ingame |

**RACE-62's first flight** (c628f326bf, DLL sha256 prefix eaa8e9fb1562): all but one thing right. The check of the places had the space center object and the
recovery point 312 m off at site 1, the pad, the runway and the ground right. Kopernicus stands KSP's `SpaceCenter` object on the middle of the KSC when KSP
starts (`Components/KSC.cs`, `Start`: the object, a child of the city, gets the
city's own local position, which is still about zero that early); stock has it 312 m further west. Parsek had turned it from where it stood, as it
should, and the check knew stock's place alone. `TestCommandSitesCheck` knows both since then, holds the object and the recovery point to the same one of them,
and keeps its 3 m. `SpaceRace` read 1 passed, 1 skipped: its ladder cell compares points with KSP's payments, which ProbesBeforeCrew changes on this
install (`stockPay=false`). Pinned so.

**Green on the second,** `2026-12-30_1202`: the space center 0.08 m off, the recovery point 0.04, the pad 1.91, the runway 0.96, the ground 0.00, and about the same
from the pad. SITES-1-four-sites PASS `2026-12-30_1205` (123 s, same commit and DLL): the changed check on KSP's own planets at all four sites.

RACE-16-refused-load-modded-kerbin flies on `modded-rescale` now, where Kerbin is 2.5 times as large: Kopernicus alone is no reason any more. PASS
`2026-12-30_0002` (same commit and DLL): `reason=kerbin-changed radius:1500000`.

RACE-9-sc-batch PASS `2026-12-29_2358` (same commit and DLL), whose cell `ContentProbeMatchesRnD` now also holds KSP's own 17 planets to the places Parsek has for them.
