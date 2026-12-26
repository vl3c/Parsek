# SGH-4: a stage's ghost beside the probe it let go

Written 2026-12-26 (todos PROBE-JUMPS-300M-FROM-ITS-STAGE and STAGE-COASTS-ON-ITS-ORBIT-FROM-BEFORE-THE-PROBE-LEFT).
In the owner's rewatch of a flight to Jool's moons the common stage jumped about 300 m from each probe a few seconds
after the split, and drifted 36 km over a pause of three days. The lane plays made-up stages and probes with the real
engine and positioner, with a stored orbit 300 m aside of the recorded points and a push of 0.12 m/s after it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SGH-4-stage-beside-its-probe | operator by the calibration discipline (stock-minimal, `mun-landing-recorded-v4`) | First flight owed. In-game category `StageBesideProbe`, 2 cells: each ghost within 2 m of where it was flown, in points and on its orbit after them, and as far from its probe as flown; 286,875 s later round the Sun and 6 h later round the Mun the stage is where its next recording begins. | - |
