# RWY-1 and LSQ-1: ships left on the launch sites, and the question at the Space Center

Authored 2027-01-02 with the launch site question (owner ruling of that day, recorder design 13.1). Both
flew once (2027-01-02, 83e0279b84) and were INVALID at the same step, before the rule they test: the rover `Pad Miner`
rolled out unbraked and was still at 9 m/s 20 s after its drive. The craft of `miner-pad-neighbour` is braked since, so
MINE-20, which launches it too, owes a re-flight. LSQ-1 had by then shown the depot asked about and recovered, and the
unlaunched rocket not asked about. Both are on `miner-pad-neighbour`, a sandbox, so the money of a recovery is not in them. With the
command seam armed the question does not come by itself: `ExitToSpaceCenter siteQuestion=ask` lets it come at
that arrival, `UiAction op=raise popup=siterecover` asks at once, `op=dismiss ... press=Recover|Fly` answers.

Every other lane that reaches the Space Center with a ship on the pad or runway goes on as before: the question is held
back there and the log names each ship it was about (`Launch site question held back for automation: ship=`). WSH-16
(a rover on the runway) and SPO-1 (a kerbal on the pad) require that line. Older lanes stay unasked on purpose: an
answer would recover or switch to a ship they go on to use.

BAY-1's end is turned round by the same ruling: its Mallard stops 170 m down the runway and, committed since 1.0.7, is
put away after the rewind where it used to come back (`Spawn RETIRED`, was `Vessel spawned`). RE-FLIGHT OWED. The plane
of an older flight still comes back; RWY-1 shows that.

RWY-1 brings a new injected preset, `runway-old-flight`: a recording as a build before 1.0.7 saved it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RWY-1-old-runway-ship-waits-for-the-space-center | operator by the calibration discipline (stock-minimal) | **NOT GREEN YET (`2027-01-02_0835` INVALID, see above).** A rover stopped 240 m down the runway is put away at the end of its replay while another rolls towards it; the ship of an older flight 1 km down waits, comes back at the Space Center and is asked about | D9 rewind-to-launch |
| LSQ-1-launch-site-question-fly-then-recover | operator by the calibration discipline (stock-minimal) | **NOT GREEN YET (`2027-01-02_0830` INVALID, see above).** The question over a depot on the pad and a rover down the runway, Fly once and Recover; an unlaunched rocket on the pad is not asked about; a rewind asks nothing and leaves nothing on the runway | D9 rewind-to-launch |
