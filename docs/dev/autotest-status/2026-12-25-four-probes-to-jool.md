# FFL-97: four probes let go round the Sun, each to another moon of Jool

Todo LOOP-PROBES-LET-GO-ON-THE-WAY-MISS-THEIR-MOONS. A made-up flight with the orbits, times and record holes of one the owner flew,
flown with no game first: 11 edges on each of two launches and every log pattern (`ReplayLaneSpecTests`). The arrival of the probes
for Vall and Bop at Jool is not covered: nobody recorded them there. First flight `2026-12-25_1648`: 20 of the 22 edges clean, no
jump; the Pol probe's way out of Pol was not measured on either launch, because stock had faded its line out for a map looking at
Kerbin. The lane now looks at Jool there. Owed: the next flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-97-four-probes-jool-moons-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-carrier-four-probes-jool-moons`; tag `reading-run`) | **NOT GREEN YET**: `2026-12-25_1648` red on the one unmeasured edge above, the lane changed since. Loops a made-up flight whose carrier lets four probes go round the Sun, for two launches: no step at Kerbin's edge, where two of the probes come to Jool, nor at both edges of Laythe, Vall, Pol and Bop. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, jool, laythe, vall, pol, bop, scene-flight, sandbox |
