# PP-130: tanks of a ship nobody flies

Todo BACKGROUND-RESOURCE-PROCESSING. New install `modded-background` (stock-minimal plus Background
Resource Processing 0.3.4 and KSPBurst with its compiler, kRPC port base 50620). The lane runs on
MINE-2's fixture `miner-rover-landed`. New in-game category `BackgroundResources` (1 FLIGHT cell).
Flown green at the first try on 0e265d1c.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-130-background-resource-processing | operator by the calibration discipline (modded-background) | **FLOWN PASS `2026-12-29_2043`, 167 s, under the new rule:** a jump is working time like a stock time warp (owner ruling 2026-12-29), so the jump, now 40000 s, adds about 70 Ore (3.1 to 73.56 of 150), and the route cell takes 75 of a full tank's 150. `2026-12-29_1959` with the old 100000 s had the tanks full after the jump (3.1 to 150) and the in-game cell without room to measure. **LIVE-PROVEN 2026-12-28 under the old rule: `2026-12-28_1852` PASS, 208 s.** A mining rover put back after a rewind through a time jump holds exactly its recorded Ore; a jump of 100000 s adds none; a supply route reads and takes what the unloaded rover holds now; a Space Center warp of 500000 s fills both tanks | D9 rewind-to-launch, fast-forward; D14 kerbin, sandbox, scene-flight, scene-ksc, warp-rails |
