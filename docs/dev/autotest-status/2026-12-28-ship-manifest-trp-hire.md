# CRM-2, CRM-3: the mods Ship Manifest and TRP-Hire follow the kerbal holds and the reserved money

Todo CREW-MODS-SKIP-THE-KERBAL-RULES. `modded-parts` now pins both mods (Ship Manifest 6.0.8.0,
TRP-Hire 0.6.11.1, no parts), so that install was provisioned again before the flights. Three in-game
cells call the methods behind the mods' buttons. Not covered: a hold from a real committed flight and
the rewind over the new rows (both unit-tested), and a mouse click on the mods' windows.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CRM-2-ship-manifest-kerbal-holds | operator by the calibration discipline (modded-parts, `lab-pad-career`) | PASS 2026-12-29_1242, 160 s, at 155280c708. The first flight, 2026-12-29_1220, was red: a kerbal made in the mod's editor lost the typed name; fixed. A held kerbal is not added, picked, moved, exchanged or renamed through Ship Manifest, an allowed transfer arrives, and a kerbal it makes gets a free hire row | D14 kerbin, career, scene-flight |
| CRM-3-crew-mod-hires | operator by the calibration discipline (modded-parts, `lab-pad-career`) | PASS 2026-12-29_1329, 98 s, at 155280c708. The first flight hung in the test's own wait (the mod's hire leaves the game paused); fixed. The Hire of both mods is refused when a later cost needs the money; else each kerbal has a hire row and the price is on the timeline once | D14 career, scene-ksc |
