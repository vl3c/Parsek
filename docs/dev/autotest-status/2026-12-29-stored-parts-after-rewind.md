# FFL-168 and FFL-169: a ship comes back from a rewind with the stored parts it had

Todo DESIGN-REVIEW-2026-12-23, plan item 5 (owner, 2026-12-29: "when we rewind, we restore the state of the ship at that
particular moment"). One lane for each end of a supply run, on IR-15's host and steps: the ship at that end is flown
while the route runs, the flight is saved and rewound, and the ship must come back as before the run; then the run is
flown again. They are also the first flights of the same rule for fuel (built 2026-10-07, unit tests only until now).

Both read their result with `careerCompare`, which now has three facets a lane can ask for with `also`: tank contents,
stored parts and routes. Without the change the first pair of saves differs in `vessels.storedParts`. FFL-169 needs a
host whose dock window names the depot's root part; `windowRootParts` writes that key into the staged save.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-168-rewound-base-gives-back-route-parts | operator by the calibration discipline (stock-minimal, `rover-relay-c-recorded`) | **NEVER FLOWN** (authored 2026-12-29). A base a route filled inside its own saved flight comes back after a Rewind to Launch without the 200 LiquidFuel and the four stored parts, and the next run brings them again | none until flown |
| FFL-169-rewound-depot-gets-back-route-parts | operator by the calibration discipline (stock-minimal, `rover-relay-c-recorded`) | **NEVER FLOWN** (authored 2026-12-29). A depot a route loaded at inside its own saved flight comes back with the 154.4 LiquidFuel and the three stored parts the run took, and the next run takes them again | none until flown |
