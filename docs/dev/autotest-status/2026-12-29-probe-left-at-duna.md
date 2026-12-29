# FFL-154: a looped flight that lets a probe go round Duna comes there without a jump

REAIM-LANDING-ARRIVAL-TURN, the part on several ships that all stay in orbit at the target (owner, card of 2026-12-29). No
committed save has such a flight, so this one is made up (`kerbin-probe-duna-probe` of `ForgedFlights`): from the pad, three laps
round Kerbin and three round Duna, a probe let go half way through each. Before the change every launch jumped by 47,922 km at the
edge of Duna's space (`reason=member-at-target`).

`ReplayLaneSpecTests` flies the lane dry, `ForgedMatrixTests` has a row for the flight, and `OrbitCompanyTests` measures ship and
probe against each other: under 1 m from the recording, at Duna, Eve and Dres, on three launches.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-154-kerbin-probe-duna-probe-loop | operator by the calibration discipline (stock-minimal) | FLOWN GREEN 2026-12-29: `2026-12-29_1924` PASS (232 s, c8751fa7b0). Two launches: no step at the edge of Kerbin or Duna, and a far watch over the moment the probe leaves the ship at Duna with no camera jump | D9 fast-forward, D11 reaim-lambert, D14 kerbin, duna |
