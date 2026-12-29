# MRW-33 and MRW-34: a Mission Rewatch whose own scene loads another mod holds back

Todo REWATCH-HELD-SCENE-LOAD, found by reading the mod Seamless. No such mod is needed: `Rewatch op=start hold=<mode>`
arms a test-only patch that refuses one of the visit's loads. Both compare the career before and after
every visit. Flown green 2026-12-29: MRW-33 (`2026-12-29_0244`, 353 s) and MRW-34 (`2026-12-29_0250`, 276 s). Green
again with the same build, since the start and the return of every rewatch pass the changed code: MRW-1 (`_0203`),
MRW-2 (`_0255`), MRW-4 (`_0300`), MRW-19 (`_0305`), MRW-25 (`_0310`), MRW-27 (`_0319`).

MRW-11 on steam-mirror was red (`2026-12-29_0523`): that install now has Seamless, which held the return, so Parallax never
logged `Unload requested: Kerbin`; the ground's terrain was loaded all the same (`Applying Kerbin terrain properties to 167
materials`). The log also showed Parsek's load check running before Seamless's, which the test hold had hidden by running
before everything. The order is fixed and the hold has a normal mod's priority now, so MRW-33, MRW-34 and FLY-1 fly again.
MRW-11 goes green with the Seamless part (SEAMLESS-HELD-SCENE-LOADS), where a rewatch's own loads are not held.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MRW-33-rewatch-held-scene-loads | operator by the calibration discipline (stock-minimal, `b1-pad-craft`; green, 353 s) | Three rewatches of one hop: the flight start held 8 s with a save in the hold, then repeated; the return held and never repeated, a save asked for in that hold refused; the flight start held and never repeated (the save comes back) | - |
| MRW-34-rewatch-late-flight-scene | operator by the calibration discipline (stock-minimal, `b1-pad-craft`; green, 276 s) | The held flight scene comes up after the save was put back: it starts from the restored save, and a cold load of the file on disk gives the same career | - |
