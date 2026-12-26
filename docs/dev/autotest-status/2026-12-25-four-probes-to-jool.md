# FFL-97: four probes let go round the Sun, each to another moon of Jool

Todo LOOP-PROBES-LET-GO-ON-THE-WAY-MISS-THEIR-MOONS. A made-up flight with the orbits, times and record holes of one the owner flew,
flown with no game first: 11 edges on each of three launches and every log pattern (`ReplayLaneSpecTests`). The arrival of the probes
for Vall and Bop at Jool is not covered: nobody recorded them there. First flight `2026-12-25_1648`, two launches 11 years apart: 20 of the 22 edges clean, no
jump; the Pol probe's way out of Pol was not measured on either launch, because stock had faded its line out for a map looking at
Kerbin. The lane now looks at Jool there. The fix then let a probe go on wherever its
moon sends it, so the launches come every 3.3 to 4.4 years and a third one is in the lane. Flown dry, the lane found the Pol probe going
through Jool on the first launch (b5c8340065); 211f3f0878 passes such a launch over. Second flight
`2026-12-25_1825` (da8ee6910b), three launches: 32 of the 33 edges clean, no jump; the Pol probe was missing from the map after its pass on
the third launch, an older fault (todo MAP-LINE-STAYS-FADED-OUT-ON-A-LOW-ORBIT), fixed in f489b3036f. Third flight
`2026-12-25_1857` (44d6fa08a9): all 33 edges clean and the probe on the map, red on one `line-blink` at that same edge, the rest of the same
fault, fixed after it. Fourth flight `2026-12-25_1938` (06ff55753c): green on its first attempt, no blink, no icon jump. Nothing owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-97-four-probes-jool-moons-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-carrier-four-probes-jool-moons`; tag `flown`) | **FLOWN GREEN `2026-12-25_1938` PASS** (875 s, 06ff55753c; all 33 edges clean on three launches). Loops a made-up flight whose carrier lets four probes go round the Sun, for three launches: no step at Kerbin's edge, where two of the probes come to Jool, nor at both edges of Laythe, Vall, Pol and Bop. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, jool, laythe, vall, pol, bop, scene-flight, sandbox |
