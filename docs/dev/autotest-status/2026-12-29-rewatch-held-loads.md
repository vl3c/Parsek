# MRW-33 and MRW-34: a Mission Rewatch whose own scene loads another mod holds back

Todo REWATCH-HELD-SCENE-LOAD, found by reading the mod Seamless. No such mod is needed: `Rewatch op=start hold=<mode>`
arms a test-only patch that refuses one of the visit's loads. Not flown yet; both compare the career before and after
every visit. To fly again with the same build, since the start and the return of every rewatch pass the changed code:
MRW-1, MRW-2, MRW-4, MRW-19, MRW-25, MRW-27 and, on steam-mirror, MRW-11.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MRW-33-rewatch-held-scene-loads | operator by the calibration discipline (stock-minimal, `b1-pad-craft`; not flown yet) | Three rewatches of one hop: the flight start held 8 s with a save in the hold, then repeated; the return held and never repeated, a save asked for in that hold refused; the flight start held and never repeated (the save comes back) | - |
| MRW-34-rewatch-late-flight-scene | operator by the calibration discipline (stock-minimal, `b1-pad-craft`; not flown yet) | The held flight scene comes up after the save was put back: it starts from the restored save, and a cold load of the file on disk gives the same career | - |
