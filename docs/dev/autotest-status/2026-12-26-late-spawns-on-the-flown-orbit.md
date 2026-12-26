# SPW-12: a ship that spawns late is on the orbit it flew

2026-12-26, branch `agent/project-thread-ao1057`, todo TAIL-SEED-ROTATION-DRIFT-AT-SPAWN. A ship that burned
after its last stored orbit spawns on an orbit built from its last two coast frames. That orbit used to turn
with the planet for as long as the spawn waited; now it does not depend on the wait. SPW-12 flies three such
ships over a new injected preset (`spawn-late-tail`, `SyntheticRecordingTests.LateTailSubjects`). It goes to the Space
Center, passes the three ends there (an orbiting ship is left to the flight scene), saves and loads that save
into flight: one ship is then about 360 s late, one 15 to 30 s, and one is held by the safe-altitude gate until
it is about 460 s late. A warp in flight makes no such wait, since the held ghost's first spawn attempt comes in
the frame after the end. A new in-game category, `SpawnTailPlacement`, judges them: it runs each live ship back along its orbit to
the recorded frames and fails beyond 500 m.

LT-1's `SpawnTerminalOrbit` constituent has a fifth cell (a spawn 10 s, 10 min and 50 min after the last frame,
against a stock orbit), so its pin is 5/5 and the aggregate 56/49/0/7. Its surface-relative cell expects another
yaw since the fix. Both lanes owe a flight at these pins.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SPW-12-late-spawns-on-the-flown-orbit | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` + preset `spawn-late-tail`; the exact waits after the load are unmeasured) | **AUTHORED 2026-12-26, NEVER FLOWN** (its `BATCH_COMPLETE` pin has `total=1` exact and the split open). The end spawn of an Orbiting recording whose last burn is newer than its stored orbit, some time after its end: the orbit of the last frames is chosen (`Spawn orbit seed choice ... use=trajectory-tail`), one spawn each, all three within 500 m of the recorded frames | D14 boot facts only until the first green flight |
