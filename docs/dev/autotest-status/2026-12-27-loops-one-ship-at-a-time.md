# Loops near one planet fly one ship at a time: six lanes re-timed, not flown

No new lane. Since 2026-12-27 a loop whose interval nobody set flies one ship at a time and a flight to a moon is
turned to where the moon is now (todos LOOP-UNTOUCHED-INTERVAL-SENDS-COPIES, LOOP-OWN-SHIPS-READ-AS-STATIONS). Six
lanes asked for the old launches. Their patterns and jump times are changed; none has flown since, so each row in
`../autotest-status.md` says "re-timed, not flown".

Every new planner pattern was read against the lines a headless build of the lane's own fixture writes at the lane's
own arm time (GS-12: a flight of its shape, because it records its own). The seam times are where the drawn ship
changes its body in that build.

- V16M: launches 28817063 and 29846805 (were 28846938 and 29906556), seams at 29844199 and 30873941.
- V16T: V16M's third jump, 29844339.
- V28M: launch 29017671, seam 30237226. V29M: launch 29538820, seam 31286728. V30M: launch 30302627, seam 32616694.
- V29M and V30M ask for `reaimed=True`: Bop and Pol have tilted orbits, so each launch is aimed at its moon.
- V16M, V29M and V30M no longer ask for `skip.orbit-changes-before-seam`: only copies waiting on an earlier leg gave it.
- GS-12: stage 2 (Auto) asks for one ship at a time (110 s apart). Overlap is tested by stage 3, 5 s set by hand.

Not changed, and shown instead of assumed: LX-1 and LX-2 (anchor 982.54, a ship every 45 s) and SWS-2 (anchor 185813.68,
every 345 s) give the clock they flew with, at the arm and at every later load time of the lane.

Only a flight can tell: the lines the map writes (`factory chain ... reaimed=`, the seam and parity summaries, the orbit
line's body), and in V16M that both `EnterWatchMode` steps are still refused: the ghost is now at Laythe with the real
ship, about 250 km off by reckoning where the limit is 200 km.

To fly, in this order: V28M, V16M, V16T, V29M, V30M, GS-12, then LX-1, LX-2, SWS-2 as a check.
