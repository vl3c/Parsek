# FFL-28, FFL-29 and FFL-30: loops between planets send a ship at every window

Branch `agent/project-thread-z0wxk8`, todo LOOPS-SHIP-AT-EVERY-WINDOW, 2026-12-24. Never flown yet. Five ships to
Eeloo in the flight map with a watch of the second and an F9; three to Jool seen from the Space Center and the
Tracking Station; eighteen to Moho in every scene, for speed. The flight matrix judges the recorded, the second and
the last ship of every looped flight, and the dry flight of the lanes (`ReplayLaneSpecTests`) flies every ship.

Nineteen older lanes of long loops judge the recorded ship by itself now (`recId=[0-9a-f]+ cycle=`): a further ship
crosses its edges inside their jumps, which the census calls `unmeasured`. V20M's census count is a lower bound for
the same reason. None of the nineteen has flown on it yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-28-kerbin-eeloo-five-ships | operator by the calibration discipline (stock-minimal, `eeloo-orbit-recorded`; tag `pending-flight`) | **AUTHORED 2026-12-24, NEVER FLOWN** (todo LOOPS-SHIP-AT-EVERY-WINDOW). A looped flight to Eeloo that leaves at every window: five ships under way at once, Kerbin's edge clean for each and Eeloo's for two, a far watch beside the second ship, a save and an F9 with two ships under way, no row of a further ship saved. | D9 fast-forward; D11 reaim-lambert, eccentric-inclined-targets; D14 kerbin, eeloo, scene-flight, sandbox |
| FFL-29-kerbin-jool-tylo-ships-at-ksc-and-ts | operator by the calibration discipline (stock-minimal, `jool-tylo-recorded`; tag `pending-flight`) | **AUTHORED 2026-12-24, NEVER FLOWN** (todo LOOPS-SHIP-AT-EVERY-WINDOW). The three ships of a looped flight to Jool and Tylo from the other two scenes: the second lifts off at the Space Center, it and the third (launched while the scene is open) cross Kerbin's edge clean in the Tracking Station. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, scene-flight, scene-ksc, scene-ts, sandbox |
| FFL-30-kerbin-moho-eighteen-ships | operator by the calibration discipline (stock-minimal, `moho2-landing-stock`; tag `pending-flight`) | **AUTHORED 2026-12-24, NEVER FLOWN** (todo LOOPS-SHIP-AT-EVERY-WINDOW). The most ships a recorded flight sends, 18 on 216 rows, in the flight map, the flight view, the Space Center and the Tracking Station: the first and the last further ship cross Kerbin's edge clean, no playback frame of a second; frame times read, not gated. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, scene-editor, scene-flight, scene-ksc, scene-map, scene-ts, sandbox |
