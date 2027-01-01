# LAB-16 and SWK-3: short visits to parked ships

For todos EXPERIMENT-OF-A-DROPPED-VISIT-LOST-AT-A-REWIND and SPLIT-RIGHT-AFTER-A-BRACKET-SWITCH-STARTS-A-MISSION.
The second fault was fixed by PR 4264; SWK-3 flies it. Authored on branch `agent/project-thread-2xb0jb`, not flown yet. Owed: the first flights, then the exact
recording count of SWK-3.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LAB-16-lab-visit-that-only-processed-data | operator by the calibration discipline (stock-minimal) | AUTHORED, never flown. A visit to an orbiting lab whose only act puts an old thermometer result into the lab is kept on leaving; after a rewind and a jump past it the lab comes back once, from the visit's recording | D9 rewind-to-launch; D14 kerbin, science-mode, scene-flight, scene-ksc, scene-editor, warp-1x |
| SWK-3-split-right-after-a-switch-key | operator by the calibration discipline (stock-minimal) | AUTHORED, never flown. With nothing recording, the ] key onto a ship of a saved mission and its decoupler right after: the saved mission is taken up on the next frame, before the separation, and no second mission starts | D14 kerbin, sandbox, scene-flight |
