# FFL-142: a looped flight past Eve keeps the big burn it made on the way round the Sun

FFL-9's made-up flight with a burn of 1,100 m/s half way between Eve and Moho, far from any planet (todo
LOOP-TOUR-LEAVES-OUT-A-BIG-BURN). Until 1.0.6 the loop left that burn out. The lane loops the flight for two launches and
reads every edge between a planet and the Sun, and that the builder kept the burn (`farBurn=` on the unit's line).
`ReplayLaneSpecTests` flies its steps dry and checks its log patterns. Flown green at the first attempt, 2026-12-28. Owed: `flight_efficiency.py`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-142-kerbin-past-eve-burn-moho | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_0037` PASS**, first attempt, 337523354e. A looped flight past Eve to Moho with a burn far from any planet: the burn is kept, no step at any edge of two launches | D9 fast-forward; D11 reaim-lambert |
