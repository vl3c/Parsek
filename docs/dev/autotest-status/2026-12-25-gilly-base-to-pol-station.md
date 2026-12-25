# FFL-120: a looped flight from a base on Gilly to a station round Pol

Authored 2026-12-25 (todo ROUTE-FROM-A-BASE-LEAVES-UNTURNED). A made-up flight on `pad-runway-pair`, four ships at once,
looped: it undocks from a base on the ground of Gilly, leaves with no orbit round it and docks with a station round Pol. The
lane looks at the first ship at the edges of Gilly, Eve, Jool and Pol and at its dock, 23,053,951 s after its launch, and at
the second ship at the edges of Gilly and Eve. Steps and lines are flown with no game in `ReplayLaneSpecTests`. Green on its
first flight, 2026-12-25 (`2026-12-25_2225`, 346 s): 8 m off at Gilly's edge, 38 m at Pol's, within 1 cm of the real station. The supply route of the same flight, and the starts from every other base, are held by `ForgedMatrixTests` and
`BaseToPlanetTests` alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-120-gilly-base-pol-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-gilly-base-pol-station`) | **GREEN 2026-12-25** (`2026-12-25_2225`) (todo ROUTE-FROM-A-BASE-LEAVES-UNTURNED). Two ships of a looped flight that undocks from a base on the ground cross the edges of Gilly and Eve cleanly; the first one crosses those of Jool and Pol cleanly and docks with the live station round Pol | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 eve, gilly, jool, pol, sandbox, scene-flight |
