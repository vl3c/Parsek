# Ships drawn beside the real station: docked, and leaving it

2026-12-24, todo LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH points 2 and 3: **LSD-24 authored, never flown: a looped ship stands on its station's port and leaves from there.** Host `minmus-station-recorded` (IR-17's), whose undock was recorded the wrong way round. The loop is watched from the live station through the last approach, 40 docked seconds and the 15 s after the undock: the hold starts and ends, the leave is turned round and drawn beside the station. Flown dry by `DockedHoldTests`. The hold also shows in the lanes that dock with a live station and stay on: IR-17, LSD-1, LSD-2, LSD-7, LSD-10, LSD-13, LSD-14, LSD-18 and FFL-1, not flown with it yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LSD-24-looped-ship-docked-and-leaving | operator by the calibration discipline (stock-minimal, `minmus-station-recorded`; tag `pending-flight`) | **AUTHORED 2026-12-24, NEVER FLOWN** (todo LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH). The looped flight to the station round Minmus, watched from it: `docked hold start` at 2.97 m from the port, held 40 s, `docked hold end`, `station leave turned round: ... stretch=279579.93..279595.09` and `station leave drawn beside the live station`. Expected wall about 5 min. | D14 minmus, sandbox, scene-flight |
