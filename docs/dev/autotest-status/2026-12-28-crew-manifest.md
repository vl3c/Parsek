# CRM-1: the mod Crew Manifest follows the kerbal holds

Todo CREW-MANIFEST-SKIPS-THE-KERBAL-RULES. `modded-parts` now pins the mod (6.5.2, no parts), so that
install is provisioned again before the flight. One in-game cell calls the methods behind the mod's
buttons on a crewed career ship on the pad. Not covered: a hold from a real committed flight
(unit-tested) and a mouse click on the mod's window.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CRM-1-crew-manifest-kerbal-holds | operator by the calibration discipline (modded-parts, `lab-pad-career`) | Authored 2026-12-28, not flown yet. A held kerbal is not added, picked, moved or renamed, a made one gets a free hire row, nothing starts a recording on the pad, and a kerbal taken out during one is noted as alive until he is back | D14 kerbin, career, scene-flight |
