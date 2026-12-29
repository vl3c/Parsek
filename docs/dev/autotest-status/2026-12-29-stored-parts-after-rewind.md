# FFL-168 and FFL-169: a ship comes back from a rewind with the stored parts it had

Todo DESIGN-REVIEW-2026-12-23, plan item 5 (owner, 2026-12-29: "when we rewind, we restore the state of the ship at that
particular moment"). One lane for each end of a supply run, on IR-15's host and steps: the ship at that end is flown
while the route runs, the flight is saved and rewound, and the ship must come back as before the run; then the run is
flown again. They are also the first flights of the same rule for fuel (built 2026-10-07, unit tests only until now).

Both read their result with `careerCompare`, which now has three facets a lane can ask for with `also`: tank contents,
stored parts and routes. Without the change the first pair of saves differs in `vessels.storedParts`. FFL-169 needs a
host whose dock window names the depot's root part; `windowRootParts` writes that key into the staged save.

First flights, commit 8411c927d: `2026-12-29_1935` (FFL-168) and `2026-12-29_1937` (FFL-169). Ships, tanks, stored parts
and the route agree in both pairs of both lanes, every other check is green. Both red on the same three flight records:
the altitude record is gone after the rewind, the distance and speed records carry an earlier date. That is the rest of
todo REPLAY-RECORD-UNPAID-REACH-LOST: this host was recorded before 1.0.4, so its unpaid 70 m altitude has no ledger row,
and a paid record gets the date of its last paid step. Both lanes name the three as known, as RFF-1 and RFF-6 do. Flown again on 6c6db5621, both green.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-168-rewound-base-gives-back-route-parts | operator by the calibration discipline (stock-minimal, `rover-relay-c-recorded`; tag `flown`) | **LIVE-PROVEN 2026-12-29: `2026-12-29_1945` PASS**, 90 s, second flight. A base a route filled inside its own saved flight comes back after a Rewind to Launch without the 200 LiquidFuel and the four stored parts, and the next run brings them again | D14 sandbox, scene-flight |
| FFL-169-rewound-depot-gets-back-route-parts | operator by the calibration discipline (stock-minimal, `rover-relay-c-recorded`; tag `flown`) | **LIVE-PROVEN 2026-12-29: `2026-12-29_1947` PASS**, 81 s, second flight. A depot a route loaded at inside its own saved flight comes back with the 154.4 LiquidFuel and the three stored parts the run took, and the next run takes them again | D14 sandbox, scene-flight |
