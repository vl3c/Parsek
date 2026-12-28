# PP-130: tanks of a ship nobody flies

Todo BACKGROUND-RESOURCE-PROCESSING. New install `modded-background` (stock-minimal plus Background
Resource Processing 0.3.4 and KSPBurst with its compiler, kRPC port base 50620). The lane runs on
MINE-2's fixture `miner-rover-landed`. New in-game category `BackgroundResources` (1 FLIGHT cell).
Not flown yet: the first flight is a reading run.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-130-background-resource-processing | operator by the calibration discipline (modded-background) | NEVER FLOWN. A mining rover put back after a rewind through a time jump holds exactly its recorded Ore; a jump of 100000 s adds none; a supply route reads and takes what the unloaded rover holds now; a Space Center warp of 500000 s fills both tanks | D9 rewind-to-launch, fast-forward; D14 kerbin, sandbox, scene-flight, scene-ksc, warp-rails |
