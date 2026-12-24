# RACE-29 and the gameplay mods of a multiplayer game

**RACE-29 authored, never flown; RACE-17, RACE-19, RACE-21 and SITES-2 changed for the same feature and not flown since** (multiplayer R1-28, branch `agent/project-thread-bm2k0n`, todo MP-GAMEPLAY-MODS, `docs/dev/design-competitive-multiplayer.md` 7.2). Nothing was flown for this work. A multiplayer game is only open to a KSP with the gameplay mods its creator ticked, so a lane that makes, joins or loads one on `stock-minimal` (CommunityTechTree, ProbesBeforeCrew) names its mods or is refused.

- **RACE-29** (`stock-minimal`): the refused load, the two refused creates, the game with three mods, a flight with one of their parts, a second player with the same mods. `Race28LaneLogTests` plays it through the game's own gate, setup, exchange and seam formatters.
- **RACE-17:** the overlay `career-mods-no-unscored` has this install's two mods and a made-up tree, so the load is still refused by what differs (`content-differs`) and not by the mods.
- **SITES-2:** starts with a create that leaves the mods out (`mods-not-allowed`), and takes the question from a staged folder, `gameplay-mods`, whose tree is made up.
- **RACE-19, RACE-21:** Create has three pages. RACE-21's cell unticks a mod, is refused in words, goes back and forth and takes pictures `r128-create-mods` and `r128-create-mods-refused`.
- **RACE-1, RACE-6, RACE-15 and the other lanes on `stock-tree`** keep their steps: that profile has no gameplay mod but the harness's own MechJeb2, which keeps nobody out while the automation is armed. RACE-16 keeps its reason too, since Kerbin is looked at before the mods.
- New harness steps: `raceSave op=single` takes the staged race out of the run save, `op=craft` copies the run save's craft into another save. `RaceSetup action=create` takes `mods=`.

RACE-29 does not prove points: CheatTeleport marks its flight, so it reads that the teleport is the only mark; a flight that scores needs a flown orbit. It does not prove a join on an install with a mod too few, because a lane has one install; the create says the same text, and `RaceModdedGameTests` covers the join. No profile has a part pack without Kopernicus, which is refused before the mods are looked at, so MechJeb2 stands in as the mod with parts.

The row of RACE-29 stands in `../autotest-status.md`, because this branch's `AutotestStatusScenarioCountTests` counts the rows there.
