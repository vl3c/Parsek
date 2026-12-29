# PP-169: replays keep their paint when a mod unloaded the part textures

Todo KOE-STRIPS-GHOST-PART-TEXTURES. Kerbal OverEngineering is on no install and is not going on one (parts of its code are not public), so a stand-in in the in-game cell empties and refills the textures the way the mod does. The mod itself stays untested. Owed: the first flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-169-replays-keep-unloaded-part-paint | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed`; never flown) | The ghost of every part has the same paint after the part's textures were unloaded, and none of it without Parsek's request to the game database | D14 kerbin, sandbox, scene-flight |
