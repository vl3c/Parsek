# RACE-29 and the gameplay mods of a multiplayer game

**RACE-29 authored, never flown; RACE-17, RACE-19, RACE-21 and SITES-2 changed for the same feature and not flown since** (multiplayer R1-28, branch `agent/project-thread-bm2k0n`, todo MP-GAMEPLAY-MODS, `docs/dev/design-competitive-multiplayer.md` 7.2). Nothing was flown for this work. A KSP whose gameplay mods are not the ones the creator ticked is asked before it plays without scoring, or refused in a strict game, so a lane that makes, joins or loads one on `stock-minimal` (CommunityTechTree, ProbesBeforeCrew) names its mods, answers the question or is refused.

- **RACE-29** (`stock-minimal`): a load stopped at the question, two refused strict creates, the strict game with three mods, a flight with one of their parts, a second player with the same mods. `Race29LaneLogTests` plays it through the game's own gate, setup, exchange and seam formatters.
- **RACE-17:** the refusal of the strict game names the two mods (`mods-not-allowed`) where it named the tree.
- **SITES-2:** every create says `mods=none`, and the first refusal is `mods-not-allowed`. The rest is as flown: the question is still asked for the tree, now for the mods too (`mods=differ`).
- **RACE-19, RACE-21:** Create has three pages. RACE-21's cell unticks a mod, takes both choices for players who differ, is refused in words with one mod ticked and one not, and in the strict game, goes on with none ticked, and takes pictures `r128-create-mods`, `r128-create-mods-mixed` and `r128-create-mods-refused`.
- **RACE-1, RACE-6, RACE-15 and the other lanes on `stock-tree`** keep their steps: that profile has no gameplay mod but the harness's own MechJeb2, which keeps nobody out while the automation is armed. RACE-16 keeps its reason too, since Kerbin is looked at before the mods.
- New harness steps: `raceSave op=single` takes the staged race out of the run save, `op=craft` copies the run save's craft into another save. `RaceSetup action=create` takes `mods=`.

RACE-29 does not prove points: CheatTeleport marks its flight, so it reads that the teleport is the only mark; a flight that scores needs a flown orbit. It does not prove a join on an install with a mod too few, because a lane has one install; `RaceModdedGameTests` covers the join. No profile has a part pack without Kopernicus, which is refused before the mods are looked at, so MechJeb2 stands in as the mod with parts.

The row of RACE-29 stands in `../autotest-status.md`, because this branch's `AutotestStatusScenarioCountTests` counts the rows there.
