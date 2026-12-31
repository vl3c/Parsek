# A time jump with a parked rover in focus

One new lane for JUMP-BREAKS-ROVER-WHEELS and JUMP-STARTS-A-RECORDING. The wheels half is green (`2026-12-31_0328`, 60 s:
4 wheels, 4 colliders, no error, 100x on rails); the jump with the watch on was added after it and is not flown yet. FFL-97 and V23M throw the same wheel errors after their first jump on the
code before the fix, so their logs should have none now. H91 can arm `unityExceptions` at zero once a flight has measured it.

| Test case | Tier | Parsek surface verified | Coverage cells |
|---|---|---|---|
| H91-jump-with-a-parked-rover | operator by the calibration discipline (authored 2026-12-31, first half flown green) | a jump of 10 minutes right after a load, with the watch for the player's first change armed, starts no recording in the 12 s after it; category `JumpWheels`, one cell on `pad-runway-pair` with the rover in focus: a forward jump of 120 s leaves every wheel its collider, no wheel throws in 100 physics steps, rails warp goes past 4x, and the wheels are whole after it | D14 kerbin, sandbox, scene-flight |
