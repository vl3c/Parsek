# PP-188 and MINE-24: Stockalike Mining Extension

Todo STOCKALIKE-MINING-EXTENSION; the owner asked for a short test. The install `modded-wheels` also holds the mod now
(2.0.0.2, 12 MB, pinned), so a copy of it needs a new provision. PP-188's part verdicts are report-only; its batch
`MiningParts` and MINE-24's log lines gate. PP-188 has not flown yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-188-stockalike-mining-extension-parts | operator by the calibration discipline (modded-wheels) | **NEVER FLOWN**, authored 2027-01-01. Every part of the pack as built, folded out, in motion and at work beside its ghosts in LKO; then each of its seven surface drills folds out, turns while it mines and stops | D14 kerbin / sandbox / scene-flight |
| MINE-24-mining-extension-drills-route | operator by the calibration discipline (modded-wheels, `miner-rover-mining-extension`) | **PASS** 2027-01-01 (`2027-01-01_2045`, commit d84dbec049), its first flight: 3.0638 Ore mined, the same after the dock and the undock, 3.06376 delivered. MINE-5b's flight with the mod's small drill: half an hour of mining, a dock with a landed depot, the ore moved, an undock, and a supply route from the mining site whose one ship delivers | D5 cross-tree-foreign-dock / undock-split, D7 dock-undock, D10 harvest-provenance / dock-producer / delivery / resource-cargo, D14 kerbin / sandbox / scene-flight / warp-rails |
