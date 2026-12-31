# A ship Parsek put back is recovered once, on the record of its flight

One new lane for the open part of todo DESIGN-REVIEW-2026-12-23, S2-G1, and one new fixture,
`put-back-pod-career`, built by `harness/tools/build_put_back_pod_career.py` from
`kerbin-splashdown-recorded`: a career whose landed capsule is a put-back ship and whose recording lost the spawn
pid. The lane recovers the capsule, then rewinds to a launch whose save holds it.

First flight 2026-12-31 (`2026-12-31_1611`, 75406c2bf3): the game did all of it, and six of the lane's own
patterns were wrong. The load cuts the capsule's flight in three, so the recovery belongs to the last piece under a
new id, and stock sells a stage near the KSC, which Parsek counts once over the rewind. The corrected patterns pass on
that run's log, and red on eleven altered copies of it (paid twice, booked on another piece, not held, and so on).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RLH-11-put-back-ship-recovered-once | operator by the calibration discipline (stock-minimal, `put-back-pod-career`) | LIVE-PROVEN 2026-12-31 (`2026-12-31_1611`, log judged again with the corrected patterns). The recovery of a put-back ship books the ship, its kerbal and its money on its flight without the spawn pid; after a rewind to before it the ship is a ghost in the Tracking Station until that recovery and cannot be recovered again | D8 funds, kerbals; D9 rewind-to-launch |
