# PP-126: Flexible Docking's tubes beside their replays

Branch `claude/project-thread-biqde9`, todo FLEXIBLE-DOCKING-TUBE. Host `eva2-lko-crewed` on `modded-parts`,
which gains the pin `flexibledocking`. The release zip's DLL was read against the mod's source on
2026-12-28 and does the same. The in-game cell docks two real ships through a bent tube with the
module's own docking, not with a scripted couple.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-126-part-parity-flexible-docking-states | operator by the calibration discipline (modded-parts) | **LIVE-PROVEN 2026-12-28** (`2026-12-28_2123` PASS on the first attempt, 236 s, batch 2 of 2). Report-only pictures: `dmFlexoTubeJr` passes, `dmFlexoTubeSr` warns (`event:color-blob-px:side-b=249`) and `dmFlexoTube` fails (`start:color-blob-px:side-a=377`); colour only, on `dmFlexoTube` a slight difference in shade, no baseline. The three tubes out beside their ghosts (report-only); category `FlexoTube`: a real tube goes out, docks bent, undocks and goes in, its ghosts started in, out and docked stand as it does, the docked ship put back has its tube as it was | D14 kerbin, sandbox, scene-flight |
