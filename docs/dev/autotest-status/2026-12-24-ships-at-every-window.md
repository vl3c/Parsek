# FFL-28, FFL-29 and FFL-30: loops between planets send a ship at every window

Branch `agent/project-thread-z0wxk8`, todo LOOPS-SHIP-AT-EVERY-WINDOW, 2026-12-24. FFL-28 and FFL-30 flew green
2026-12-25; since then launches from Kerbin are timed to its ground (#3719), all three have new stops and fly again. Five ships to
Eeloo in the flight map with a watch of the second and an F9; three to Jool seen from the Space Center and the
Tracking Station; nineteen of a made-up flight from Moho to Eeloo in every scene, for speed. The flight matrix judges the recorded, the second and
the last ship of every looped flight, and the dry flight of the lanes (`ReplayLaneSpecTests`) flies every ship.

Nineteen older lanes of long loops judge the recorded ship by itself now (`recId=[0-9a-f]+ cycle=`): a further ship
crosses its edges inside their jumps, which the census calls `unmeasured`. V20M's census count is a lower bound for
the same reason. None of the nineteen has flown on it yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-28-kerbin-eeloo-five-ships | operator by the calibration discipline (stock-minimal, `eeloo-orbit-recorded`; tag `flown`) | **LIVE-PROVEN 2026-12-25** (`2026-12-25_0102` PASS, 244 s, seven edges clean, largest ratio 0.0021; new stops since, flies again) (todo LOOPS-SHIP-AT-EVERY-WINDOW). A looped flight to Eeloo that leaves at every window: five ships under way at once, Kerbin's edge clean for each and Eeloo's for two, a far watch beside the second ship, a save and an F9 with two ships under way, no row of a further ship saved. | D9 fast-forward; D11 reaim-lambert, eccentric-inclined-targets; D14 kerbin, eeloo, scene-flight, sandbox |
| FFL-29-kerbin-jool-tylo-ships-at-ksc-and-ts | operator by the calibration discipline (stock-minimal, `jool-tylo-recorded`; tag `pending-flight`) | **FLOWN 2026-12-25, RED ON ONE FRAME** (`2026-12-25_0112` PARSEK-FAIL(anomaly), every log pattern passed; todo LOOPS-SHIP-AT-EVERY-WINDOW): in the frame ship 2's marker was placed in the Tracking Station the map check measured its rightly turned low orbit against the recorded one. The check was wrong and is fixed; flies again. The three ships of a looped flight to Jool and Tylo from the other two scenes: the second lifts off at the Space Center, it and the third (launched while the scene is open) cross Kerbin's edge clean in the Tracking Station. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, scene-flight, scene-ksc, scene-ts, sandbox |
| FFL-30-moho-eeloo-nineteen-ships | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-moho-eeloo-landing`; tag `flown`) | **LIVE-PROVEN 2026-12-25** (`2026-12-25_0106` PASS, 323 s, both edges clean, largest ratio 0.0018; new stops since, flies again) (todo LOOPS-SHIP-AT-EVERY-WINDOW). The most ships of any flight the tests have, 19 on 133 rows and up to 16 of them under way at once, in the flight map, the flight view, the Space Center and the Tracking Station: the first and the last of these to leave cross Moho's edge clean, no playback frame of a second; frame times read, not gated. Its first flight showed waits of 6.05 s and 4.89 s where the units were built: every build worked the 31 launch hours of each ship out again. Since then only the first build does. | D9 fast-forward; D11 reaim-lambert; D14 moho, scene-flight, scene-ksc, scene-map, scene-ts, sandbox |

The census of body changes read a step in speed at the edge of a planet the ship leaves as a gap on a launch that arrives
later (a landing straight from the way there), because it took any such launch for one whose clock stands. It now looks at
the lead of the two frames alone (`SeamCrossingTracker.MeasureReaimed`), found by the dry flight of FFL-30.
