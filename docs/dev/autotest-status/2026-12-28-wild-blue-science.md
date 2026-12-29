# WBI-1: a Wild Blue laboratory's science across a rewind and a time jump

Todo WILD-BLUE-LAB-SCIENCE-TWICE and WILD-BLUE-LAB-PAID-FOR-A-TIME-JUMP. New install `modded-wildblue`
(stock-minimal plus MOLE 1.31.2 and Pathfinder 1.45.1, kRPC port base 50800). New fixture
`lab-lko-wildblue`, built from `lab-lko-science` by `harness/tools/build_lab_lko_wildblue.py`: its
Mobile Processing Lab also holds the mods' laboratory with 12 science. New test button
`PartAction button=wildbluetransmit`, and `inspect` reads the laboratory's science and cycle start.

The "Science!" work of the station modules and the biome analysis go through the same
code (`WildBlueTests`) and are not flown: their yields are random or need a landed base.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WBI-1-wild-blue-lab-science-counted-once | operator by the calibration discipline (modded-wildblue) | **ONE PATTERN CHANGED 2026-12-29, FLOWN PASS `2026-12-29_1956`:** the jump runs the mod's hourly pass instead of moving its clock (owner ruling 2026-12-29); the story is the same. **LIVE-PROVEN 2026-12-29** (`2026-12-29_1601` PASS attempt 1, 187 s; the run before it was red on a pattern that expected the pool to be written before the ship's tree was closed). A committed ship's laboratory transmits 12 science; after a Rewind-to-Launch and a jump of 49,090 s the ship is put back with exactly those 12 and its research clock moved, transmits them again, and the pool stays 112 instead of 124 (`WildBlueMoneyScopePatch`, `SpawnIdentityMap.OriginalPartUid`, `ConverterJumpPolicy.ModClockKey`, `ConverterJumpPolicy.ShiftModScenarios`) | D8 science, recalc-engine, ksp-state-patcher; D9 rewind-to-launch, fast-forward; D14 kerbin, science-mode, scene-flight, scene-editor, warp-1x, warp-rails |
