# A time jump with a parked rover in focus

One new lane for JUMP-BREAKS-ROVER-WHEELS, not flown yet. FFL-97 and V23M throw the same wheel errors after their first jump on the
code before the fix, so their logs should have none now. H91 can arm `unityExceptions` at zero once a flight has measured it.

| Test case | Tier | Parsek surface verified | Coverage cells |
|---|---|---|---|
| H91-jump-with-a-parked-rover | operator by the calibration discipline (authored 2026-12-31, never flown) | category `JumpWheels`, one cell on `pad-runway-pair` with the rover in focus: a forward jump of 120 s leaves every wheel its collider, no wheel throws in 100 physics steps, rails warp goes past 4x, and the wheels are whole after it | D14 kerbin, sandbox, scene-flight |
