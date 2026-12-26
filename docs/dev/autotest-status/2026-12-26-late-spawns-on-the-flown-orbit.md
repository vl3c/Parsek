# SPW-12: a ship that spawns late is on the orbit it flew

2026-12-26, branch `agent/project-thread-ao1057`, todo TAIL-SEED-ROTATION-DRIFT-AT-SPAWN. A ship that burned
after its last stored orbit spawns on an orbit built from its last two coast frames. That orbit used to turn
with the planet for as long as the spawn waited; now it does not depend on the wait. SPW-12 flies three such
ships over a new injected preset (`spawn-late-tail`, `SyntheticRecordingTests.LateTailSubjects`). It goes to the Space
Center, passes the three ends there (an orbiting ship is left to the flight scene), saves and loads that save
into flight: one ship is then about 360 s late, one about 15 s, and one is held by the safe-altitude gate until
the next warp ends, about 555 s late. A warp in flight makes no such wait, since the held ghost's first spawn attempt comes in
the frame after the end. A new in-game category, `SpawnTailPlacement`, judges them: it runs each live ship back along its orbit to
the recorded frames and fails beyond 500 m.

LT-1's `SpawnTerminalOrbit` constituent has a fifth cell (a spawn 10 s, 10 min and 50 min after the last frame,
against a stock orbit), so its pin is 5/5 and the aggregate 56/49/0/7. Its surface-relative cell expects another
yaw since the fix. SPW-12 is live-proven (run 2026-12-26_1239, first flight, 113 s, 0.0 m off for each
ship); the code before the fix has not flown it, so its red is only predicted. LT-1 passed at its
new pin (run 2026-12-26_1504, one attempt, 296 s).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SPW-12-late-spawns-on-the-flown-orbit | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` + preset `spawn-late-tail`) | **LIVE-PROVEN 2026-12-26** (run 2026-12-26_1239, PASS attempt 1, 113 s). The end spawn of an Orbiting recording whose last burn is newer than its stored orbit, some time after its end: the orbit of the last frames is chosen (`Spawn orbit seed choice ... use=trajectory-tail`), one spawn each, all three within 500 m of the recorded frames | D14 boot facts only until the first green flight |
