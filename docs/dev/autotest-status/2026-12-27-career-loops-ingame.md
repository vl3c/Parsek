# CLG-1: a career mission followed in the game, its rewatch and three launches of its loop

Stage B of `docs/dev/plans/plan-career-loop-check.md`. New for every lane: `[runtime] ghostSamples` makes the game write
where each ghost of a mission was and whether it was drawn, twice a second and at every change
(`harness/README.md` -> "Ghost samples of any lane"). CLG-1 is the first lane that uses it, on the Steam copy with a
staged copy of the owner's career. The lane does not judge the ghosts: its host is private, so the samples are compared
offline with `harness/tools/compare_ghost_samples.py` (`harness/README.md`, same section), whose tests plant one fault
at a time in a small calculated flight. CLG-1 was flown twice up to its loop, so two
rewatches are measured and no loop yet: in both the ship stands within the limits of the raw recording over the whole
flight. Two of its dropped stages step 14 to 60 m aside for up to 5 s where their recorded points end, a fault of the game
(todo GHOST-STAGE-STEPS-ASIDE-AT-ITS-LAST-POINT, fixed since). The lanes of the other pilot
missions are written by `harness/tools/make_loop_lane.py` and stay on the PC, because the save is private.

CLG-2, CLG-3 and CLG-4 do the same on `stock-minimal` with committed fixtures, two launches each. Their fixtures hold no save
of the launch, so there is no rewatch to compare the drawn parts with; places, times and what is drawn are compared with the
calculated flight. The lanes gate that the watches ran and were sampled; the ghosts are judged offline. Before a flight,
`compare_ghost_samples.py --dry 3` compares the samples of the calculated flight itself: ok for CLG-2, planned for CLG-3
(what it turns and aims). For CLG-4 one recording has no ghost snapshot and its parts were held to nothing; they are counted from its
vessel snapshot now, as the game does. A stretch the game bends by over 40 m between two points counts
only when the speeds recorded at its two points bear the bend out; the main ship of CLG-2 has one of 46 m in its flown samples, which is borne out. The part counts of every flight, and where the game bends the way between two recorded points,
are in the expectations since the second round.

The calculated check was wrong in two places (corrected 2026-12-28). In missions 38 and 40 it called a rover of
another mission missing after the seconds recorded at its undock; the rules say that nothing is drawn of it after its last
recording, and that it is left out between two recordings while the real one is there. In mission 32 its map took the straight way over 55 minutes that nobody recorded; it takes the coast that
bridges them now, as the game's map does. Sweep of the three missions with both corrections: 32 and 38 have no fault left, 40 only its
depot, which is not drawn for 274 s between two recordings while the real one is gone (a fault of the game). Each new test fails without
its correction. The check counts a real station that was moved as there.

All three were flown twice on 2026-12-27. The first time they stopped on a fault of the lane, not of the game. CLG-2 and CLG-3 asked for a
watch 0.05 s after a jump, while the landed ship in focus still settled on its legs
(`NOT_WHILE_MOVING_OVER_SURFACE`); CLG-4 asked for a recording 3 s before it begins (`ghost-not-resolvable`). Every jump now
lands 5 s before its watch, and a watch names the recording that its ship has at that moment. What the runs measured until
then has no fault: the ships follow the calculated flight within 5 m, but for five single frames on a joint of the recording
(up to 25 m, less than one tick of flight), the dropped stages within 0.04 m but for the last frame of one (1.9 m), and what
the route turns, aims and circles is as planned.

The second time CLG-4 passed: both runs of the route were followed through their docks. CLG-2 stopped before the landing: the ship in
focus stands on the Mun, and after a watch the game put it back 1.7 m into the ground, which threw it up (a fault of the game, fixed on
its own branch), so the next watch was refused (`NOT_WHILE_ABOUT_TO_CRASH`). CLG-3 followed launch 1 to its end, but there the watch ended
by itself (`GhostNearShip`): the ship in focus stands where the loop lands, and a watch ends within 150 km of it. Both lanes now put
that ship on an orbit round the Sun first, and the career lanes have a relay in focus that is there already.

All eight flown runs were compared on 2026-12-28 with the part counts and the bend check. No main ship has a fault.

- **Docks.** CLG-4, both runs of the route: 3 s before the dock, where the lane ends its watch, the ship is held beside the real station with
  28 of 28 parts, 3.7 m from it. The hold moves it 5 m from the calculated place, as planned.
- **Landings.** CLG-3, launch 1: on its place within a millimetre 0.5 s before and at the touchdown on Duna, 14 of 14 parts. The landing of
  CLG-2 is not measured: its samples end 6 and 9 s before it, on their place.
- **Dropped stages.** CLG-2 has two that stand 400 and 418 m aside in its first run, one of them 29 m in the second. The game that flew them did
  not have the fix of GHOST-STAGE-STEPS-ASIDE-AT-ITS-LAST-POINT: the turn of Kerbin in the 2.8, 3.0 and 9.2 s since their last point gives
  these distances. The four faults of the CLG-1 rewatches are the same. The same two stages also rush ahead at 600 m/s there, as calculated:
  GHOST-STAGE-RUSHES-TO-ITS-PREDICTED-PATH. In run `2026-12-28_1553`, whose game has the fix, both are on their place within 0.01 m.
- **Not seen in those runs:** the last 3 s before the end, so no dock of CLG-4. A lane written since 2026-12-29 is watched to 1.5 s after the end; the three
  committed lanes are as they were flown and get that when they are written anew. No lane written that way has flown yet.
- **Burns round the Sun** were called carried whatever their shape. In CLG-3 and mission 44 the calculated flight coasts on an aimed arc at the time of
  every one of them (1.9 km/s in mission 44), and the ghost of CLG-3 did so too. A planted swing of 100 m off that arc is a fault now.
- **A sample between two ways of a burn** was not looked at (2026-12-28): one 10 km off read planned. Every sample begins or ends a way now; all 23 saved
  comparisons read as before.
- **The comparison was wrong once.** It called a burn of CLG-3 another shape than recorded, because the samples on both sides were less than 0.2 s
  away; it takes the next ones now.

Of the calculated flights compared with the recording (`--dry 3`), missions 11, 21 and 44 have no fault; mission 47 has three:
GHOST-LANDER-OFF-ITS-PLACE-BESIDE-A-COASTING-MOTHERSHIP (3.4 km), and two stages that stand still for a moment before a stored orbit and
jump 24 and 307 m. All three are fixed since. No committed save has the lander's case (a ship recorded beside another whose stored orbit
has no recorded attitude), so only the calculated checks cover it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CLG-1-career-mun-landing-loop-and-rewatch | operator by the calibration discipline (steam-mirror, operator-local fixture `career-loops`) | **NOT YET GREEN.** Run `2026-12-27_1539`: the rewatch was flown and sampled to its end, then the first loop watch was refused (`unsafe:DockingCapture`: the ship in focus had a docking port beside another ship), driver-INVALID; a relay round the Sun, without a port, is in focus since. One boot: the Mission Rewatch of a Mun landing, then three launches of its loop, each watched from the pad to the ground of the Mun with 1x stops at every separation, burn, edge of space and the landing. Gates that all four passes were flown and sampled | none claimed |
| CLG-2-mun-landing-loop-followed | operator by the calibration discipline (stock-minimal, `mun-landing-recorded`) | **LIVE GREEN** `2026-12-28_1721` (PASS). Four runs before it stopped on faults of the lane: a watch asked too early, the ship in focus thrown up after a watch, and twice (`2026-12-28_1553`, `2026-12-28_1608`) a stop asked 100 s after the watch had ended by itself, because on load the game cuts the last 99.6 s, in which the landed ship only stands, and the calculated flight did not. Two launches of a looped Mun landing with its dropped stages, about 10 minutes after the main menu | none claimed |
| CLG-3-duna-direct-landing-loop-followed | operator by the calibration discipline (stock-minimal, `duna-direct-landing-recorded`) | **NOT YET GREEN.** Run `2026-12-27_1719` stopped at the landing of launch 1, `2026-12-27_1903` after it (the watch had ended by itself beside the ship in focus); not flown since that ship goes round the Sun first. Two launches of a loop from Kerbin to a landing on Duna, one for each window, about 10 minutes after the main menu | none claimed |
| CLG-4-minmus-supply-route-two-runs-followed | operator by the calibration discipline (stock-minimal, `minmus-station-recorded`) | **LIVE GREEN** `2026-12-27_1911` (PASS, 484 s); `2026-12-27_1726` had stopped a minute before the dock of run 1 (lane fault, corrected). Two runs of a supply route to a station round Minmus, each watched through its dock and undock, about 9 minutes after the main menu. The first lane that watches the ship of a route with `FarWatch` | none claimed |
| CLG-5-stage-over-a-short-hole-followed | operator by the calibration discipline (stock-minimal, `mun-orbit-recorded`) | **LIVE GREEN** `2026-12-28_1716` (PASS, first flight): the game wrote that it flew the stage over the hole along the orbit, 11 of 11 parts, and no sample `jump`. One launch of a looped flight to the Mun, watched at 1x while its spent stage is let go. The recording of that stage leaves 0.14 s out before its orbit (GHOST-STOPS-IN-A-SHORT-HOLE-BESIDE-AN-ORBIT); gates that the game flew it over that hole along the orbit, where it stood still and then jumped 172 m before | none claimed |
