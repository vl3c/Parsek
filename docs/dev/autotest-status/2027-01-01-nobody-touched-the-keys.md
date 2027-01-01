# DKN-17, and more in DKN-15, DKN-16 and SPW-11: a seat key, a decoupler at a dock, magnets, load and warp

Branch `agent/project-thread-8kp9zk`, todos SHIPS-LOST-UNPROVEN-SHAPES, MAGNET-PULL-KEEPS-A-VISIT and
WARP-STARTS-A-RECORDING-WITH-RCS-ON. Flown 2027-01-01 on commit a442ff08: DKN-15, DKN-16 and SPW-11
green. DKN-17 was red twice on its own premise and has a new host since; that flight is owed.

- DKN-15 has two cells more (`total=9`): `decouple-after-dock` and `two-seats`. The second boards two
  spawned kerbals through stock's own seat event and lets both out in one frame.
- DKN-16 now asks for `trigger=Dock`: the pull before the dock no longer starts the recording.
- DKN-17 is the flight `2026-12-31_1619` that found the magnets, as a lane of its own. On that host it
  is chance whether the ships dock, so it has one of its own, `dkn-magnets-blocked-lko`: each port sits
  0.18 m inside its probe core, near enough to pull (0.5 m) and too far to capture (0.06 m).
- SPW-11 also reads the quiet after its load, and after a rails warp to UT 520.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| DKN-17-magnets-pull-and-never-dock | operator by the calibration discipline (stock-minimal; tag `pending-flight`) | AUTHORED 2027-01-01, not green yet. Both flights on `dkn-drift-dock-lko` were PARSEK-FAIL(expectation) with the watch right: `2027-01-01_0447` did not dock and recorded nothing, but the spec expected the 5 s window to close while the ports still hung in `Acquire`; `2027-01-01_0508` docked and the dock started the recording. Not flown on `dkn-magnets-blocked-lko` yet. Under 2x physics warp the docking magnets of a tug pull a station nobody recorded, the two never dock and nobody touches the controls: no recording starts | D14 kerbin, sandbox, scene-flight (boot facts) |
