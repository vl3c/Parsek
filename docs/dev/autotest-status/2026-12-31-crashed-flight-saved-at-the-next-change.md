# SURV-3: a crashed flight is saved when the player goes on with another ship

Every ship of the flight is destroyed and the player flies another ship on. The crashed flight waits
undecided until the first change to that ship, is saved then, and the ship continues its own mission
(recorder design 5.4 game rule 11). Host and crash are CI-13's. The lane switches with the `]` key,
which makes the same two stock calls as stock's own switch after an impact: `Part.explode()` does not
start that one, and no seam verb makes a sure impact.

Flown green on 2027-01-01; the first two tries stopped at the second rover's brakes, whose cooldown in the
save runs to UT 735.7, so the lane warps past it first. Owed: the recording count, the structure block and the tier.
The decisions are in xUnit `WaitingCrashedFlightTests` and `WaitingCrashedFlightWatchTests`. A rover that
creeps while the player only looks is no first change, so the lane needs no settle step.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SURV-3-crashed-flight-saved-at-the-next-ships-first-change | operator by the calibration discipline (stock-minimal) | **FLOWN GREEN 2027-01-01** (run 2027-01-01_0623, 164 s). The flown rover is destroyed and `]` goes to a rover of a saved mission: nothing is committed while it stands, the first drive logs `Waiting flight saved before the player goes on` and continues that rover's own tree, and the exit commits both missions. Without the rule the drive starts a new mission and its commit overwrites the crashed flight | D1 commit-scene-exit, auto-merge, switch-segment |
