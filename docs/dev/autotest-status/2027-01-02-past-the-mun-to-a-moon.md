# Loops and supply routes past the Mun or Minmus to a moon of another planet (2027-01-02)

Todo LOOP-START-STILL-WAITS-AT-THE-EDGE. The flown flight past the Mun to Gilly (`eve-gilly-recorded`) and the made-up one past
Eve to Ike are now timed so that every moon they pass is in place. No new lane: LP-10 reads both edges of the Mun and the one of
Gilly on three launches, over a save and an F9; FFL-10 reads Ike's edge with no step where it had up to 0.03 of its space; V32T
opens launch 0 at Gilly in the Tracking Station. All three are re-pinned and flown dry (LP-10 and FFL-10 by
`ReplayLaneSpecTests`). All flew green on the PC on 2027-01-02 on ffc81e361b (LP-10 run 0156, FFL-10 0218, V32T 0225, FFL-184 0228), one attempt each.

Also in this branch: a ship that circles beside a pushed station stays in its place up to the wait where its recording ends there
(todo PUSHED-STATION-LONG-STAYS). FFL-184 flies such a wait, in a recording that goes on, so it guards against a change for the
worse; the case itself is proved by `LeaveIntoTheNextRecordingTests`.
