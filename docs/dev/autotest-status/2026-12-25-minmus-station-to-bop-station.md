# FFL-98: a looped flight from a station round Minmus to one round Bop

Authored 2026-12-25 (todo REAIM-LANDING-ARRIVAL-TURN, the list on a station round a moon of the target). A made-up flight on
`pad-runway-pair`, four ships at once, looped. It looks at two launches: the first one of the third ship, which used to leave
Minmus unturned, 20,628,652 s after the loop's first launch, and the fourth one of the first ship, whose way in at Jool is the
far one, with its dock at the station round Bop 153,190,290 s after it. Steps and lines are flown with no game in
`ReplayLaneSpecTests`. Green on its first flight, 2026-12-25 (`2026-12-25_1839`, 301 s): the third ship leaves the real
Minmus station at 0.0000 m, and the fourth launch holds within 3.5 cm of the real Bop station after its dock. The supply route of the same flight, and every other launch, are held by
`ForgedMatrixTests` alone. The step at the edge of Minmus is not looked at (todo LOOP-STEP-AT-THE-EDGE-OF-MINMUS).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-98-minmus-station-bop-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-minmus-station-bop-station`) | **GREEN 2026-12-25** (`2026-12-25_1839`) (todo REAIM-LANDING-ARRIVAL-TURN). The third ship of a looped flight leaves the live station round Minmus and crosses Kerbin's edge cleanly; the launch whose way in at Jool is the far one crosses the edges of Jool and Bop cleanly and docks with the live station round Bop. Way out of Minmus aimed since 2026-12-26, PASS `2026-12-26_0427` | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, minmus, jool, bop, sandbox, scene-flight |
