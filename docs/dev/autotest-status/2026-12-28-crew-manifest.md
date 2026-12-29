# CRM-1: the mods Crew Manifest and FreeIva follow the kerbal holds

Todos CREW-MANIFEST-SKIPS-THE-KERBAL-RULES and FREEIVA-SEAT-MOVES-A-HELD-KERBAL. `modded-parts` now
pins both mods (Crew Manifest 6.5.2, FreeIva 0.2.20.2, no parts), so that install is provisioned
again before a flight. Two in-game cells call the methods behind the mods' buttons and seats on a
crewed career ship on the pad. Not covered: a hold from a real committed flight
(unit-tested) and a mouse click on the mod's window.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CRM-1-crew-manifest-kerbal-holds | operator by the calibration discipline (modded-parts, `lab-pad-career`) | **LIVE-PROVEN**: run 2026-12-29_0858 PASS at 722772ab, first flight, 152 s. A held kerbal is not added, picked, moved or renamed, a made one gets a free hire row, nothing starts a recording on the pad, and a kerbal taken out during one is noted as alive until he is back. FreeIva: a held kerbal who takes a seat in another part is put back in his own | D14 kerbin, career, scene-flight |
