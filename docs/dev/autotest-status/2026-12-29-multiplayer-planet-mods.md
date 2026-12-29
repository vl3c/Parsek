# 2026-12-29: a multiplayer game with the planets of a mod

One new lane and one that moved, for the rule of design 7.2 "Every player has the same planets" (todo MP-PLANET-MODS, plan R7-17).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-62-planet-mod-game | operator by the calibration discipline (modded-planets, one copy; tag `race`) | AUTHORED 2026-12-29, NOT FLOWN. On Outer Planets Mod a save of a game with KSP's own planets is refused and left alone, a game made there has the mod's planets, an orbit of Sarnus is on both boards, and the second player's space center, pad and camera stand right under Kopernicus. Its patterns are checked by xUnit `Race62LaneLogTests` | D14 sandbox, scene-ksc, scene-editor, scene-flight; D19 create, join, two-saves, content-check, refused-load, gameplay-mods, player-sites, ingame |

RACE-16-refused-load-modded-kerbin flies on `modded-rescale` now, where Kerbin is 2.5 times as large: Kopernicus alone is no reason any more. Owed with it and
RACE-62: RACE-9-sc-batch, whose cell `ContentProbeMatchesRnD` now also holds KSP's own 17 planets to the places Parsek has for them.
