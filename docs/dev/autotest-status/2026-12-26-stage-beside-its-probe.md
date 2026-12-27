# SGH-4: a stage's ghost beside the probe it let go

Written 2026-12-26 (todos PROBE-JUMPS-300M-FROM-ITS-STAGE and STAGE-COASTS-ON-ITS-ORBIT-FROM-BEFORE-THE-PROBE-LEFT).
In the owner's rewatch of a flight to Jool's moons the common stage jumped about 300 m from each probe a few seconds
after the split, and drifted 36 km over a pause of three days. The lane plays made-up stages and probes with the real
engine and positioner, with a stored orbit 300 m aside of the recorded points and a push of 0.12 m/s after it.

2026-12-27, todo REPLAY-STEPS-BETWEEN-POINTS-AND-ORBIT: a third cell, not flown yet. A ship whose root part lies 11 m
from its centre of mass flies in points, on a recorded orbit near the Mun and in points again; its ghost must stay
within 1 m of the root part. The lane's tally pin moved to 3 of 3 with it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SGH-4-stage-beside-its-probe | operator by the calibration discipline (stock-minimal, `mun-landing-recorded-v4`) | **LIVE-PROVEN 2026-12-26 (2026-12-26_1742 on b8b351e43b, 70 s), first flight.** In-game category `StageBesideProbe`, 2 cells then (a third is owed a flight): each ghost within 2 m of where it was flown, in points and on its orbit after them, and as far from its probe as flown; 286,875 s later round the Sun and 6 h later round the Mun the stage is where its next recording begins. Flown: worst 0.05 m off on the orbit (stored 300 m aside), 0.00 m after the pause round the Sun (stored 33,944 m off), 1.29 m round the Mun. | - |
