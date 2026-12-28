# Loops near one planet fly one ship at a time: six lanes re-timed, one set by hand, all flown green

No new lane. Since 2026-12-27 a loop whose interval nobody set flies one ship at a time and a flight to a moon is
turned to where the moon is now (todos LOOP-UNTOUCHED-INTERVAL-SENDS-COPIES, LOOP-OWN-SHIPS-READ-AS-STATIONS). Six
lanes asked for the old launches: their patterns and jump times are changed. A seventh, V8F, needs the copies and now
sets its interval by hand. All seven, and four more as a check, flew green on 2026-12-27, each on its first attempt.

- V28M: `2026-12-27_2303` PASS, 58 s. One ship, turned to Tylo; first launch 29017670.7, seam clean.
- V16M: `2026-12-27_2304` PASS, 66 s. Both arrivals at Laythe clean; both `EnterWatchMode` steps refused as expected, `range=F`.
- V16T: `2026-12-27_2305` PASS, 42 s. The same launches in the Tracking Station.
- V29M: `2026-12-27_2306` PASS, 52 s. Aimed at Bop, seam clean.
- V30M: `2026-12-27_2307` PASS, 52 s. Aimed at Pol, seam clean.
- GS-12: `2026-12-27_2308` PASS, 421 s. Stage 2 `cadence=110 overlaps=no`, stage 3 `overlaps=yes`.
- V8F: `2026-12-27_2316` PASS, 64 s. 30 s set by hand: `overlaps=yes`, every 788199.807250766 s.

Build: `loop-one-ship-flown` 4c704e58bd (main 7cf2a79938 plus docs), DLL sha256 503dcc978dde359a, one leased copy.

Every new planner pattern was read against the lines a headless build of the lane's own fixture writes at the lane's
own arm time (GS-12: a flight of its shape, because it records its own). The seam times are where the drawn ship
changes its body in that build.

- V16M: launches 28817063 and 29846805 (were 28846938 and 29906556), seams at 29844199 and 30873941.
- The launches follow from the recordings: such a flight touches no ground, so it is turned to its moon at any time, and
  the planner offers a launch every 1/360 of the moon's lap from the recorded start. The first is the next one after the
  loop is switched on (Pol's 79 later, Pol being out of reach until then), the second the next one after the flight.
  `test_b25_laythe_orbit.py` and `test_jool_moon_orbits.py` derive the jumps that way, `JoolMoonLaneSpecTests` (xUnit)
  asks the planner. Both agree with the lanes; thirteen jumps moved by one second, they had been cut off and not rounded.
- What each lane looks at has not changed: the one ship 180 s and 60 s before its moon's gravity begins and 140 s after,
  then in its captured orbit, 75 to 105 s before the recording ends. V16M does it twice, V16T only 140 s after.
- V16T: V16M's third jump, 29844339.
- V28M: launch 29017671, seam 30237226. V29M: launch 29538820, seam 31286728. V30M: launch 30302627, seam 32616694.
- V29M and V30M ask for `reaimed=True`: Bop and Pol have tilted orbits, so each launch is aimed at its moon.
- V16M, V29M and V30M no longer ask for `skip.orbit-changes-before-seam`: only copies waiting on an earlier leg gave it.
- GS-12: stage 2 (Auto) asks for one ship at a time (110 s apart). Overlap is tested by stage 3, 5 s set by hand.
- V8F: the loop is on its recorded timing between planets, with no interval, so it would fly one ship at a time. With 30 s
  set by hand its planner lines are those of the flight of 2026-12-23 (`overlaps=yes`, a launch every 788199.807250766 s).

Not changed: LX-1 and LX-2 (first launch 982.54, cadence 45 s), SWS-2 (185813.68, 345 s) and FW-21 (345 s) keep their first
launch and their cadence, at the arm and at every later load time of the lane. The spacing of the ships
is not the same: 45 s instead of a copy every 10 s, and 345 s instead of one every 20 s. No step or pattern of theirs
asks for a copy: LX-2 watches from 1000 to 1004 the ship that flies until 1023.3.

What only a flight could tell, and did: the lines the map writes (`factory chain ... reaimed=`, the seam and parity summaries, the orbit
line's body), and in V16M that both `EnterWatchMode` steps are still refused: the ghost is now at Laythe with the real
ship, about 250 km off by reckoning where the limit is 200 km.

Flown as a check, green on the first attempt, nothing changed in them:

- LX-1: `2026-12-27_2318` PASS, 153 s.
- LX-2: `2026-12-27_2326` PASS, 82 s.
- SWS-2: `2026-12-27_2328` PASS, 177 s.
- FW-21: `2026-12-27_2336` PASS, 124 s.
