# FFL-67 and FFL-68: a Minmus station and then a base there, and a Minmus base to a Kerbin station and back, as loops

Authored 2026-12-25 (todo MOON-TURN, plan `plan-route-catch-up-hop.md` section 11). Two made-up flights on
`pad-runway-pair`, two launches each, watched on the map from the pad and from the station at each dock. FFL-67 leaves the
ground at 1162340.24 and 2241798.14, docks with the live station round Minmus, and goes round Minmus for 23298.8 and 80.7 s
until the ground of its base is back under it. FFL-68 leaves a base on Minmus at 1146989.97 and 2237062.07, docks with the
live station round Kerbin and flies back, over the edge of Minmus' space twice and over both changed coasts at 1x. Steps and
lines are flown with no game in `ReplayLaneSpecTests`. FFL-67 is green on its first flight (`2026-12-25_1342`, 539 s, at af5b1113bc).
FFL-68 (`2026-12-25_1336`, same commit) flew everything as computed and was red on one map icon step (todo
LOOP-MAP-ICON-STEPS-WHERE-A-COAST-CHANGES-CLOCK); with that fixed it is green (`2026-12-25_1422`, 637 s, at 760e521ee5). The landings are held by `ForgedMatrixTests` alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-67-forged-minmus-station-then-base-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-minmus-station-base`) | **AUTHORED 2026-12-25, LIVE-PROVEN 2026-12-25 (`2026-12-25_1342`, 539 s, at af5b1113bc)** (todo MOON-TURN). A looped flight from the ground: waits in the low orbit round Kerbin, a clean edge of Minmus, the dock at the live station there, then a long and a short wait round Minmus until the ground of the base fits | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, minmus, sandbox, scene-flight |
| FFL-68-forged-minmus-base-kerbin-station-and-back-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-minmus-base-kerbin-station-and-back`) | **AUTHORED 2026-12-25, LIVE-PROVEN 2026-12-25 (`2026-12-25_1422`, 637 s, at 760e521ee5).** First flight `2026-12-25_1336` red on one icon step of the map alone (todo LOOP-MAP-ICON-STEPS-WHERE-A-COAST-CHANGES-CLOCK). A looped round trip from a base on Minmus: the wait round Minmus, a clean edge out, a shorter coast, the dock at the live Kerbin station, a longer coast back and a clean edge in | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, minmus, sandbox, scene-flight |
