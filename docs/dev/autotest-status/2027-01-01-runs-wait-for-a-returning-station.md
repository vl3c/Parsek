# Supply runs wait for a station that comes back inside a warp (2027-01-01)

Todo RUNS-LOST-WHILE-A-WARP-KEEPS-THE-STATION-AWAY, logistics design 10.7. In flight a ship becomes real only when a
time warp ends, and the runs due between its return and that moment were left out. They now wait for it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| IR-20-station-back-inside-a-warp | operator by the calibration discipline (stock-minimal, `rover-relay-c-recorded`, IR-15's first half) | **NOT FLOWN YET.** From base B a warp at up to 1000x passes the moment base A becomes real (about 1080): the run of 1044 is held for it, the run of 1160 waits, costs B its fuel and fills A at 1232. Red without the fix: `BLOCKED kind=EndpointLost` at 1160. | D14 (boot facts) |
