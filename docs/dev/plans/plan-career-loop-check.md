# Loop every mission of the owner's career and compare it with its rewatch

Status 2026-12-27: PLAN, reviewed once by a clean reviewer and corrected; nothing built. Owner's ask, same day 12:51Z:
take every mission of his Steam career, set it to loop, follow its ghosts from start to finish for 2 to 3 loops in a row,
log everything, and check that the loop, the path solver and the drawing worked, each compared with the mission's own
rewatch, allowing for the solver's changes. 12:52Z: plan first, reviewed, then build. Rules checked against:
`docs/dev/route-and-loop-rules.md` ("the rules").

Labels: [measured] = read from a run or the save, [read] = read in the code or docs, [estimate] = arithmetic, not timed.

## 1. What is tested

- 56 missions, 56 trees, 667 recordings (184 of them dropped stages), UT 267309682.87. [measured, copy of 2026-12-27]
- Recorded lengths run from about a minute to 3454 days. All 56 have the launch save a rewatch needs. [measured]
- Missions are grouped by the path flown, not by name: the recordings of 19 "Duna 1", 20 "Eve 1" and 27 "Eve 2" end
  before their planet.
- No mission loops today. Every one has the untouched interval (10 s, unit Sec), and the test keeps it, because that is
  what the owner gets when he ticks Loop. (The unit Auto gives other launch times: mission 48 has several ships with it.)
- Two trees (missions 38 and 40) belong to paused supply routes, and a route's tree may not loop by hand. The two ROUTE
  nodes are taken out of the test copy, so these two loop as plain missions.
- "Everything rendered" means ships, kerbals and dropped stages.

Out of scope: supply routes as routes, the Missions window, sound, frame rate.

## 2. Stage A: calculated, no KSP

An operator-only test class, skipped when no career folder is given in an environment variable, so CI never needs the
save. It builds each loop with the product's own builder and reads what the flight scene and the map would draw through
`ReplayProbe`. For 3 launches of each mission and for every ship and kerbal. `RuleAudit` follows one ship; its option
for another one has a single user today, so step 1 first proves it on docked, landed and EVA vessels.

| Check | Fault when |
| --- | --- |
| A1 Launches | the next launch comes before the flight ended, except from planet to planet (one per window, at most 20) |
| A2 Order and parts | a recorded part is not shown, or parts come out of order; allowed: a pass that turned the path under 5 degrees, whole laps |
| A3 Ground and docks | liftoff, landing, dock or undock is more than 5 m from its place; a dock is measured in the station's own axes, so the wrong side counts |
| A4 Place at an edge of space | the path jumps; accepted only on the way in to a planet for a landing, up to the size of that planet's space. Never on leaving, never at a moon |
| A5 Speed and direction at an edge | reported above 300 m/s or 10 degrees and held against the rule for that case |
| A6 Other jumps | over 100 m |
| A7 Flight time | more than 20% off the recorded one, waits not counted |
| A8 Always drawn | not drawn at some moment between launch and the end of the flight, or drawn after a crash, recovery, dock or boarding; allowed: a station of another mission after its last recording, and between two recordings of it while the real one is there |
| A9 Flight view and map | they put the ship more than 100 m or 0.1% of the distance to the body's centre apart |
| A10 Through a planet | the drawn path goes below the ground |

A8 and A9 are new code: the existing tests look at one launch, few moments, and set no distance limit. [read] They read
many moments per flight and both sides of every joint.

**Leads from a first pass** (2026-12-27, 3 launches, the main ship only, the untouched interval, asserts nothing). All 56
build a loop. None is a confirmed defect; each gets a cause (defect, accepted by a rule, or a fault of the probe) before
stage B.

| Lead | Missions |
| --- | --- |
| L1 A new ship leaves while the last one still flies: every 10 to 35 s on short Kerbin flights, every 8 days of a 151-day flight, every day of a 5-day one. The rules say the next one leaves after the flight has ended, and an interval nobody set asks for no copies | 0, 1, 4, 5, 8, 10, 26, 30, 37, 38, 39, 40 |
| L2 The same at a moon, and the ship misses the moon by 1.8 to 39 times the size of its space, with jumps of 8,000 to 19,000 km. The builder's log says `UnsupportedRendezvous`, "multiple distinct vessel anchors" | 29, 32, 34 |
| L3 The path misses the edge of a moon's space | 25 (0.4 of its size), 35, 43 (4.8, Ike), 46 (0.7), 48 (0.3), 51 (4.4, leaving Laythe) |
| L4 A jump of a whole planet's space on the way in to a landing; the rules may accept it | 43, 49, 54 |
| L5 A recorded part is never shown | 36, 41, 44, 51 |
| L6 A jump away from an edge | 47 (11 to 19 km), 20 (328 m) |
| L7 A speed step over 300 m/s at an edge | 33, 36, 41, 42, 44, 46, 48, 55 |
| L8 A corner over 10 degrees at an edge | 15, 16, 17, 23, 28, 42, 44, 49 |

## 3. Stage B: in the game

**Built differently from this section (2026-12-27), because the code or the owner says so:**

- One lane per mission, all four passes in one boot: the rewatch first, from the Space Center, then the save is loaded again
  for the loop. The rewatch puts the save folder back when it is left (`Return restore ... verified=True`, required in the
  log), so no fresh staging is needed between them. `harness/tools/make_loop_lane.py` writes the lane.
- The ship in focus during the loop is named with `LoadGame focusPid=`. It may have no docking port beside another one's:
  `FarWatch op=start` then answers `unsafe:DockingCapture` (first flight of CLG-1). It may not be near the path either: a watch ends by itself 150 km from it (CLG-3), and a ship on the ground is
  put down anew after every watch, once 1.7 m into the ground (CLG-2). The career lanes use a relay round the Sun; a
  save without such a ship puts the one in focus there first (`make_loop_lane.py --focus-away`).
- Another ship is followed with its Watch button (`FarWatch op=start rec=<id> via=recordings`), which the seam takes while a
  watch runs, in a rewatch too by the code; not with `nextkey` or a stop and a new start. Still to be proved in mission 47.
- The stops come at the time each launch has the event, not at the recorded distance from its start: a launch waits and
  leaves out laps. The game's launch was 0.03 s from the calculated one in the first flight.
- The watch is stopped 1.5 s after the end of the flight, inside the 3 s it holds there; the rewatch is left to end by itself.
  Until 2026-12-28 it was 3 s before, so CLG-4 did not see its docks, which are the ends of its runs, then 0.5 s before.

One lane per mission group on the copy of the career. Before a loop pass the lane goes to a landed ship far from the
mission's path, with recording off, so that ship neither limits the warp nor records. For each mission:

1. **Rewatch pass.** From the Space Center `Rewatch op=start`, then `WarpToUT` stretches to the end of the mission,
   stepping to the other ships with the rewatch's own next-ship key (`Rewatch op=probe check=nextkey`, to be proved in the
   pilot).
2. **Loop pass, three launches, on a freshly staged save.** `MissionConfig loop=true`. Then for each launch:
   `StartLoopPlayback` (15 s before it), `WarpToUT maxRate=1` to 2 s after it, `FarWatch op=start`, warp to the end of the
   flight, `FarWatch op=stop`. The watch cannot start before the ghost exists, ends by itself when no copy flies, and
   refuses jumps while it runs, so it is started anew for each launch. [read] The first 2 s are covered by the sampler and
   the census alone. Another ship is followed with `op=stop` and `op=start rec=<id>`.
3. **Stops.** At every edge of space, burn, dock, landing and end, in the rewatch and in all three loops: one stop before
   and one after at 1x, less than 600 s apart. That is as far as the seam tracker reads, and at 100,000x one frame would
   pass the whole event. The times come from stage A.
4. **Coasts** between the stops are warped through, never skipped, so each flight is followed from start to finish.
5. The map is open for the departure, the edges and the arrival of each loop. A picture at every stop; the rewatch and the
   three loops stand side by side on one page.

Logging: `ghostRenderTracing` (the `[GhostCensus]` lines: expected and drawn, ship by ship and part by part),
`mapRenderTracing`, seam crossings, the far watch's own lines and the sampler below.

## 4. How a loop is compared with its rewatch

The two passes run at different times, and at high warp one frame covers half an hour of flight or more. So both are
measured against the same third thing, the recording:

    difference(pass, ship, t) = where the game drew the ship - where the recording has it at recorded time t

- In the **rewatch** it must be about zero. If not, the replay is at fault, not the loop.
- In the **loop** it must be zero or a planned change.

A change counts as **planned** only when all three hold: it is of a kind the rules name (a stretch turned by one angle, a
shift in time, laps left out or added, an aimed arc between bodies, the accepted jump of A4, a dock moved onto the live
station); the loop's own plan for that launch has it; and stage A passed that launch at that place. So a bad plan that the
game follows exactly is still a fault. The change is read from the plan, never fitted to what was drawn.

At events the recorded place is read from the raw recorded points, not through the product's path code, so that a fault in
that code does not cancel itself out. The bend between two points is the exception (see "the comparison" below).

**New: a sampler in the mod**, off unless the harness switches it on, read only. I found no log line that gives a ghost's
place in its body's frame together with its recorded time and loop number. At most 2 lines a second for each drawn ghost
of the tested mission, plus one at each change of recording: live UT, loop number, recording, recorded UT, body, place on
the body, visible or not, parts drawn of parts expected. Place and time are read in the same frame, after the ghost was
placed.

**New: the comparison**, outside the lane (a lane on a private save may not judge what was drawn, by the harness rules).
Each sample is same, planned, fault, or not measured. The first limits (5 m at ground and dock events, elsewhere 100 m or 0.1% of the
distance to the body's centre) let faults pass that a player sees, while the real rewatch stood 0.001 m from its place
(median). They are 5 m everywhere now, plus only what has a cause and is calculated: the float step of the scene, and for a
replay the way onto a predicted orbit; between two recorded points a replay is held to the place the game's rule bends the way to, and to the straight line only where that rule
gives none. That bend is the game's own `CoastArc`, so its speed at both ends is held to the speed that was recorded there (`ArcSpeeds`). A coast is bent by
gravity and the turning of the body, so the recorded speeds are a second witness; in a burn the size of the bend comes from
those speeds themselves, and only how they are turned is checked. Allowed is what has a cause: two physics ticks of the pull, 4 cm of place over the seconds,
a sixth of what the pull changes over the stretch, and in a burn 5% of the change of speed. A bend with the wrong side, half of it, half as much again, or without the
turning of the body is refused in every tested stretch of a metre or more. A bend that is not borne out counts up to 40 m, and a wider one is not measured. What game and expectation then still
share is listed in `harness/README.md` -> "Ghost samples of any lane". A sample within a tick of a joint between two pieces of a recording may stand on
either piece, because they lie up to some km apart there and a microsecond decides which one is read.

The comparison is not only for this career: `harness/tools/compare_ghost_samples.py` takes any save, any tree, and the samples
of a rewatch, a loop, a supply route or a replay after a rewind (`harness/README.md` -> "Ghost samples of any lane").

A mission is **OK** only when, in the rewatch and in each of the three loops:

- every ship and kerbal was measured in each of its recordings, and on both sides of every event;
- no sample is a fault, and every recorded part was seen or left out by a named rule;
- the census has no missing ghost or missing part at any stop. At a stop the lane stays at 1x for at least 6 s, because the
  census calls a ghost absent for less than 5 s only "pending"; one hidden for distance or warp counts as not measured;
- the log has no exception from Parsek.

Otherwise it is a **fault** or **not proven**, never a pass.

**The checker is tested first** on samples with one planted fault each: a stretch turned by 1 degree, a part left out, a
ship missing, a launch too early, a 1 km jump, a plan that misses its moon, a wrong place out of the path code. Each must
come out as a fault.

## 5. Where it runs

- **KSP copy:** `steam-mirror`, the copy of the owner's own install with all his mods (owner, 2026-12-27), only while he is
  not playing. What follows was the plan before that. `c1-career`: a name scan found all 139 parts the career uses there; stock-minimal lacks 14. [measured]
  The Steam mirror has all his mods but flies only when he is not playing; one group is flown on both, to see that the
  mods change nothing.
- **Save:** staged from the copy with `stage_local_fixture.py --no-quicksaves` into the gitignored
  `fixtures/local-saves/`. The Steam install is only read, and only when the save is not being written. The save, its
  recordings, logs, pictures and result pages stay on the PC. Only code, lanes and mission names go to GitHub.
- **Disk:** 53 GB free. Each group keeps its log, its pictures and one result file; at most 10 GB for all, and flying
  stops below 30 GB free.
- **Turns:** one KSP copy over all threads while he plays. The coordinator gives it; each flight takes a lease and gives
  it back. No lane takes the mouse or the focus.
- **Base:** main at `eede23f43e`. Nothing with PR 3872 is merged until the owner has checked it.

## 6. Order of work and time

| Step | What | Done when |
| --- | --- | --- |
| 1 | Stage A for every ship, all checks; settle L1 to L8 | every lead has a cause with its log line or code |
| 2 | Defects filed in the todo; small ones fixed with a test, larger ones handed to the coordinator as threads of their own | list posted in the thread |
| 3 | Sampler, comparison, planted faults | all planted faults caught |
| 4 | Pilot: 11 (Kerbin), 21 (Mun landing), 47 (docking, many ships, a known jump), 44 (long fly-by, a known missing part) | rewatches inside the limits, the known faults found, time measured |
| 5 | The other groups, short ones first | every mission OK, fault or not proven |
| 6 | Report page, todo, status file, PR | posted |

Game time [estimate]: about 25 hours of one KSP copy for all four passes, from comparable lanes: LP-16 took about 755 s
for three launches with stops, MRW-29 1458 s for one whole Mun rewatch with its flight. The recorded lengths alone need
1.65 h for each pass at 100,000x. So this is several nights; the pilot replaces the figure with a measured one.

Estimated again on 2026-12-27 from the stops of every mission and the times of the first flown rewatch: about 50 hours for all
56, 6 minutes for the shortest and 4.3 hours for mission 51. `make_loop_lane.py --estimate` prints the table.

Brought down the same day to about 20 hours in 26 boots [estimate]: two launches instead of three except for the four pilots
(-10.4 h), jumps over the long coasts of a loop, where ghosts are hidden above 50x anyway (-7.5 h), only the places in the
second launch (-4.7 h), no stops for the burns in the rewatch (-3.5 h), 10 s around an event instead of 14 s (-2.8 h). The
pilots keep the full rewatch. `harness/README.md` -> "Writing such a lane" says what each plan stops for.

Where the code differs from this plan: the stock lanes have no rewatch, because the committed fixtures hold no save of the
launch; and short missions share a boot, each loaded again from the save as it was.

A mission with a defect found in step 1 is flown once as it is, to prove the player sees it, and again after its fix.

Each lane is dry-checked first: log patterns against sample lines, warp targets from stage A. A lane that did not fly to
the end is INVALID, not a fault of Parsek. A Parsek fault is filed, never flown again until it passes.

## 7. Risks

- **One mission cannot affect the next:** every loop pass starts from a freshly staged save, and one mission loops at a
  time. All 56 looping together is not tested.
- **Duna 4** (48) launches next in 6265 days, then after 7276 and 6367 days. If a jump that long fails, that is a finding.
- **Launches under way together** (planet to planet, one per window) may let `StartLoopPlayback` skip one, for example on
  33 (flight 779 days, launches 729 days apart). The report names which launches were flown.
- **L1 and L2** make "follow one loop to its end" unclear, so they are settled before those lanes are written.
