# Parsek Real Spawn Control Time Jump: Move the Player - Design Note

*Status: APPROVED (owner, 2026-10-25). Step 1 (`Leaves`) shipped on branch `claude/project-thread-1gkt0y`, lane
`RSC-2-leaves-warp` LIVE-PROVEN `2026-10-25_1302`. Step 2 (`Ready`) LIVE-PROVEN 2026-10-25
(`RSC-3-ready-spawn-room` and the re-armed CI-9 PASS); the old jump shift deleted 2026-10-25 on
branch `tjmove-step3`. Replaces the "nothing moves" freeze of the
Real Spawn Control Warp in orbit. Owner rulings: interview of 2026-10-25, thread "Redesign time
jump to move the player". Source analysis (code trace, numbers, alternatives):
`time-jump-move-player-2026-10-25.md` in the project files.*

*Changed 2026-12-31 (owner; flight recorder design 14.6, todo WARP-TO-REAL-MISSING-AT-A-CHAIN-STATION):
the button appears within 200 m of any ghost at up to 20 m/s, a `Warp` needs 100 m and 1 m/s (was
250 m and 2 m/s for both), the group is what is within 200 m and 1 m/s, and a ship that later flights
still use can be warped to: the reference is then a path over several recordings (Section 4.1a). A ship
that moves to another orbit before it becomes real offers its departure only (Section 4.3a), as it did
before that day; a change that carried the player along to the new orbit was taken back the same day.*

---

## 1. Introduction

The Real Spawn Control window lists the ghosts within 200 m of the player's vessel. With the player
under 100 m and 1 m/s from one, its row's `Warp` skips the clock: a `Ready` row to the moment its ghost becomes a real vessel,
a `Leaves` row to just before its ghost burns away from the orbit.

Before this design the skip froze the player's bubble in place while the clock jumped (rule 13 of
the flight recorder design as it was then). Ghosts were not frozen: they kept playing their
recordings. So:

- A `Leaves` Warp in orbit always loses its ghost. After a 10 minute skip in low Kerbin orbit
  the ghost is about 1,100 km away when it burns.
- A `Ready` ghost has to be spawned on a time-shifted copy of its own orbit to appear beside
  the player. The spawned vessel is then off its own recording, which breaks any later flight
  that meets it where it was recorded, and the shift is lost on a quickload while the spawn is
  blocked.
- The player's vessel ends up a whole skip's worth of orbit out of place relative to every real
  vessel in the universe: a free orbital phasing manoeuvre.

### 1.1 What the player sees after this change

The player presses `Warp`. The clock jumps, and the player's vessel is beside the ghost, at the
same distance, in the same direction and with the same relative speed and attitude as at the
click. Planet rotation and the sun angle show that time passed. The ghost is where its
recording says it is at the new time, and so is the player's vessel, within the small drift the
jump cancels. A `Ready` ghost then becomes real on its recorded spot; a `Leaves` ghost lights
its engine beside the player 15 seconds later and flies away.

When the move cannot be done safely the `Warp` is greyed and its hover says why.

### 1.2 Worked example

The player sits 100 m behind ghost B in an 80 km Kerbin orbit, closing at 0.05 m/s, docking
ports aligned. B's recording ends in 20 minutes. Warp: the clock jumps 20 minutes, the player's
vessel is 100 m behind B, still closing at 0.05 m/s, ports still aligned, and both are where the
timeline says (B on its recorded end state). Without the jump, plain physics would have drifted
the player to about 330 m from B; the 230 m of drift is the only thing the jump gives away, and
it is the reason the feature exists.

---

## 2. Design Rules

These replace rule 13 of the flight recorder design (Section 2.3) and Section 14.5's operation.

1. **The clock jumps, and the group keeps its place beside the chosen ghost.** In orbit, the
   player's vessel and the loaded vessels moving with it are placed so that their position,
   velocity and attitude relative to the chosen ghost's RECORDED state are the same at the
   target time as at the click. Everything else, every ghost included, follows the timeline.
2. **Ghosts never change.** The chosen ghost's recording is read to decide where the player's
   own vessels go; no ghost and no recording is modified (owner ruling Q4: a player action may
   read a ghost's recording to place the player's own vessels).
3. **Refuse, never approximate.** A jump that cannot be done by this rule is refused with a
   greyed `Warp` and a reason in its existing hover (ruling Q1). There is no fallback to the
   freeze in orbit.
4. **The chosen ghost spawns on its record.** A `Ready` ghost becomes real exactly on its
   recorded end state, never on a shifted copy. The player's group makes room for it, not the
   other way round (ruling Q7b).
5. **Surface: nothing moves.** A landed or splashed player vessel keeps today's behaviour: the
   body carries both vessels, and the ghost spawns at its recorded end.
6. **An alarm stops the jump** (owner ruling 2026-12-29, built the same day). A jump over an alarm that
   would stop a time warp ends at that alarm. In orbit the group is placed beside the reference's
   recorded state at that moment, by the operation and the gates of Section 4 with T1 = the alarm;
   the reference stays a ghost and nothing spawns. The next Warp does the rest. The row's gates are
   those of the move the click will make, so a stop that cannot be placed greys the `Warp`
   (`TimeJumpManager.TryBuildAlarmStopPlacementPlan`, `kind=AlarmStop` in the log). The rule for all
   jumps is the flight recorder design, Section 14.6.1.

---

## 3. Terminology

- **A**: the player's active vessel.
- **Reference ghost**: the ghost of the row whose `Warp` was pressed (for `Warp to Next Spawn`,
  the row it picks). The recording it is drawn from need not be the one that spawns (4.1a).
- **T0 / T1**: the click UT / the jump target UT. `Ready`: the end of the recording at which the
  ship becomes real. `Leaves`: the
  departure minus the 15 s jump lead (unchanged).
- **Group**: the real vessels that move with A (Section 4.2).
- **Local frame**: the reference ghost's local directions (up, along-track, sideways), turning
  with it along its orbit. "100 m behind, ports aligned" is a fixed offset in this frame.

---

## 4. Behavior

### 4.1 The operation

1. Stop time warp and latch replay scope (as today).
2. Read the reference ghost's recorded state at T0 and at T1 (ruling Q7: the recording, not the
   drawn ghost; the gap to the drawn ghost is logged). `Ready` at T1 uses the exact resolver the
   spawner uses for that recording's end, so "spawns beside you" holds by construction.
3. For every group vessel, record its offset, relative velocity and attitude in the reference's
   local frame at T0. The vessel's state is carried along its own orbit to the clock first
   (`ReadStateAt`): stock measures it in `Update` and a click comes before that, a physics step
   after the last measurement, 43 m of flight in low orbit (todo WARP-TO-REAL-ONE-STEP-OFF).
   One `Placement capture:` line per vessel puts the distance taken beside the distance the
   player saw, and warns when they differ by more than the drawn ghost's own gap and 5 m.
4. Check the gates (Section 4.3). They were already evaluated for the greyed state; they are
   re-checked here and a failure aborts the jump with nothing changed (logged).
5. Clear the reference's spawn spot (Section 4.4).
6. Put loaded vessels on rails and hold the unpack, set the clock to T1, apply the converter
   policy (as today).
7. On the next physics frame, once body rotation and the frame have caught up with T1:
   resolve the reference's T1 state, then place each group vessel at it plus its offset,
   turned with the local frame; same for velocity. Attitude is carried relative to the
   reference's orbital frame (the recorder's `orbitalFrameRotation` convention), never as a
   rotation of a world quaternion. Every other loaded orbital vessel is left on its own orbit,
   which carries it to its natural T1 position.
8. Stock unpacks the vessels after the hold; the ledger recalculates at T1 (as today).
9. A `Ready` reference then spawns on its recorded end state through the ordinary spawn path;
   other crossed ghosts spawn as in Section 4.5.

### 4.1a A ship that later flights still use (2026-12-31)

A station with later flights is a ghost until the last of them ends. Beside the player it is drawn from
an earlier flight, or it waits on a kept orbit for its next one, while the flight that puts it into
the world comes much later. `PlacementReferencePath` gives its orbit at any moment on the way:

1. while the drawn ghost waits, the orbit it is kept on;
2. else the recording that covers the moment, and past that recording's end its end orbit;
3. at the click only, when neither gives an orbit, the place and speed measured on the drawn ghost.

T1 still comes from the spawner's own resolver for the recording that spawns, so "spawns beside you"
holds. The gates below read this path too. Dockings between T0 and T1 are all in the past at T1: the
player arrives beside the ship as it is then, at the offset the click measured. A flight that moves the
ship to another orbit ends the `Ready` row before that (4.3a).

### 4.2 Which vessels move (ruling Q2)

Only loaded orbital vessels that are close to A and on nearly the same orbit: within 200 m
(the button's distance) and 1 m/s (the Warp's speed) of A, measured from orbit states (not from transform
differences, which pick up the planet's rotation). Vessels docked to A are part of A. A
kerbal on EVA 50 m away moves; a station 2 km away does not. Loaded vessels outside the group
follow their own orbits through the jump; landed and splashed vessels stay with the body.

### 4.3 Gates (greyed Warp, ruling Q1)

Evaluated on the window's 1.5 s scan for each row, and again at the click.

| Gate | Fails when | Reason (under the row, and on the greyed button's hover) |
|---|---|---|
| Space | A, a group vessel, or the reference at T0 or T1 is inside an atmosphere | `Can't warp here: inside the atmosphere` |
| Same body | the reference changes body between T0 and T1 | `Can't warp: {name} changes orbit body first` |
| Lands (2026-12-31) | the player is in orbit and the reference stands on the ground when it becomes real | `Can't warp: {name} lands before it becomes real` |
| Ground (2026-12-31) | the player stands on the ground, where the jump moves nobody, and the reference becomes real in orbit, on another body or more than 2 km away | `Can't warp: {name} is somewhere else when it becomes real` |
| Destination | a group vessel's new spot overlaps a real vessel outside the group at T1 (B itself is handled by 4.4) | `Can't warp: the spot beside {name} is taken then` |
| Orbit | the reference has no orbit to follow at T0 or T1, by any source of 4.1a | `Can't warp: {name} is not on an orbit you can follow` |
| Same orbit | the reference's orbit at T1 is another one than at T0 (4.3a). The row is `Leaves` then, so this only stops a press made just as a row changes | `Can't warp: {name} moves to another orbit first` |

`Same body`, `Lands`, `Ground` and `Same orbit` are what makes a row `Leaves`: they show as a refusal only where
no departure can be offered.

`Warp to Next Spawn` skips refused rows. Wording goes through
`TooltipEchoBudgetTests`.

### 4.3a `Ready` or `Leaves` (owner, 2026-12-31; the rule for the player is the flight recorder design, 14.6)

History: a departure replaced the warp to the spawn from 2026-04-01 on, for another body and for a burn
round the same one, when the drawn recording ended on another orbit. Ruling Q6 (2026-10-25) let a `Ready`
jump take over up to 2 m/s of the reference's own burns. Stations that later flights use came into the
list on 2026-12-31, and with them this rule, which reads all their flights:

1. **The question.** The reference's orbit now against its orbit when it becomes real, both as orbits, not
   as positions: `TimeJumpPlacement.EstimateBurnDeltaV`, the least burn that turns one into the other. It is
   the smaller of two readings: the push it takes at the one best place of the orbit, exact for a single
   push on any orbit, and the sum over size, shape and plane, right for several pushes on a nearly round
   one. The same orbit when that is at most 5 m/s or 5% of the ship's mean speed,
   the smaller of the two: `StationOrbitMatch.MostPushMetersPerSecond` and `MostPushShare`, the limit
   the owner set for pushed stations on 2026-12-29. `StationOrbitMatch.Classify` itself does not fit: it
   asks how near an orbit passes ONE meeting point, and lets a burn made at that very point be three
   times as large. Another body or an end on the ground is never the same.
   The count starts at each press: whatever pushed the ship before is in the orbit the player has already
   flown to.
2. **Same orbit: `Ready`.** Only the net change counts, and only the orbit, not the place on it. A ship
   that flies away and comes back, or that let itself fall behind to meet another ship, is `Ready`, and the
   player is taken to where it is on that orbit then. That is the rule of 2026-04-01; the owner has not been
   asked about this case and may change it.
3. **Else `Leaves`.** `ShipDepartureFinder` lists every stretch on which the reference coasts from now on:
   the orbit segments of each recording on the path, the coasts recorded with physics on (an orbit fitted
   to samples a second or more apart), and the waits between two recordings. The departure is the end of
   the last stretch before the first one that is another orbit than now. The jump ends 15 s before it,
   or at the start of that last stretch when it is shorter than 15 s. From there on the row is `Leaving`,
   greyed. A burn that goes on up to the recording's end counts too: the orbit on which the ship becomes
   real is always the last stretch. A ship that coasts into a moon's sphere of influence leaves at its
   edge; a player who coasts along crosses it too, and there the row is asked again.
4. **No orbit now** (the ship is under thrust, or drawn from a stretch with no fit): the state measured on
   the drawn ghost stands in. Before 2026-12-31 such a ship had no departure and read `Ready`. With no
   coast on the present orbit ahead the departure is due now: `Leaving`, greyed.
5. **An alarm** on the way stops the jump as before, and never gives a ride: the question is asked for the
   moment the ship becomes real, and for the alarm's moment as well. A ship that is away on another orbit
   when the alarm rings reads `Leaves`, though it comes back later.
6. **On the ground** the jump moves nobody, so the question is the one of the Ground gate: does the ship
   become real within 2 km of the player (`EvaluateSurfaceReadyGate`)? Yes: `Ready`, also when it drives off
   and comes back. No: `Leaves`, and the jump ends 15 s before the ship goes. `GroundDepartureFinder` reads
   that moment from the recorded places of all its flights ahead: the ship has gone when it is more than
   50 m from where it stands now, or in flight with no place recorded, and it left when it was last within
   5 m of where it stood still (`LeftBeyondMeters`, `StandsWithinMeters`). A wait between two flights is
   standing. A ship already on its way leaves now: `Leaving`, greyed. Where no recording shows it go, the
   greyed row of the Ground gate stays.
7. **A ship that is hit later** (2027-01-01, todo WARP-TO-REAL-LEFTOVERS). T1 is the moment the ship becomes
   real, which for a ship another flight still hits or takes a kerbal from is that moment, not the end of its
   own last flight (flight recorder design 14.6). Between the two it waits on the orbit its flight ended on.
   The orbit at T1 is asked for T1, as the spawn does: a moon can bend it, or the ship leave the body, in
   between, and then the departure rule or the gate speaks.
   Where the hold of a rewind brings it back, that orbit is the one of the hold's copy.

### 4.4 Making room for the reference's spawn (ruling Q7b)

The player's rule: at a Warp to Real two ships never overlap, and the player is moved no farther than
that needs. Where no part of the ship that becomes real is within 2 m of one of his, he stays where
he is: between the arms of a big station, above it or beside it. Otherwise his group is moved back
along the orbit until the nearest parts are 5 m apart.

Before the jump, every part of every group vessel at its placed T1 spot is tested against every
part of the reference, both in the attitude they have then (`SpawnRoomCheck`, built by
`TimeJumpManager.BuildSpawnRoomCheck`). If any two are closer than 2 m, the whole group is slid back
along the reference's orbit, away from B (along-track; for an offset that is purely radial or
sideways, behind B), by the smallest distance that clears them all plus 3 m, at most 250 m; beyond
that the Destination gate refuses the Warp. The group's internal layout and its velocities in the
local frame are unchanged. The slide is logged with the distance (`Placement spawn room:`, which ends
`by=parts stationParts=N`).

**What a part takes up** (todo WARP-TO-REAL-ROOM-LARGER-THAN-THE-STATION, 2027-01-01):

- The reference is read from its end snapshot (`SpawnCollisionDetector.ReadOrbitShape`): a box per
  part from the sizes stock keeps for each state of a part (its drag cubes), in the state the
  snapshot saved. An open solar panel, antenna, radiator, leg, parachute or bay door is open; a broken
  panel is gone. A panel that follows the Sun takes the room of a whole turn, because it turns
  after the ship is real. A closed fairing is its shell. The boxes lie about the centre of mass,
  which is the point an orbit holds.
- The player's ships are read live (`ReadLiveShape`): the same boxes in the state each part is in now,
  and the box of every collider, which covers arms and turned parts.
- A ship whose parts cannot be read is the cube that holds it at any attitude, with 5 m around each
  ship and 5 m more after a slide, as every ship was until then (`by=cube`).

**The check at the spawn reads the same shape.** An orbit spawn on its recorded spot is tested by the
station's own parts with 1 m (`CheckRecordedPlace`), less than the 2 m of the click, so a place the
click left clear is not moved by the spawn. Another spot along the orbit, tried when the recorded one is
taken, keeps 5 m. A ship that is not loaded is read the same way, from its saved parts in the attitude
it has (2027-01-02). A ship held by a rewind is asked about like the others before it comes back
(recorder design 13.4).

Known limit: a mod's panel that gives stock no size for its open state is read at the size of its
prefab on the reference's side.

### 4.5 Other ghosts (ruling Q3)

No other ghost is shifted, held or moved. A ghost that stays a ghost is drawn at its recorded
T1 state. A ghost whose spawn time the jump crosses spawns where its own recording puts it,
through the ordinary spawn path and its ordinary collision check (walkback, or the chain-tip
hold). Co-orbital ghosts that were near the reference stay near it, by the drift their
recordings actually had.

### 4.6 Recording during the jump

The jump reuses the recorder's existing teleport handling (`FlightRecorder.CheatTeleport.cs`,
the path a stock Alt+F12 Set Orbit takes; owner ruling 2026-10-25: "we have a system which
fills up jumps like this so recordings look natural, we should use it"). Packing A at T0 fires
the ordinary go-on-rails capture, which opens an orbit segment on A's own T0 orbit. After the
placement at T1 the jump calls the same bookkeeping as an on-rails same-body teleport
(`CheatTeleportAction.OnRailsRecapture`): the T0 segment closes at T1, so the skipped span is a
natural coast, and a fresh segment opens on the placed orbit. On a later replay the vessel
coasts on its own orbit through the skipped span and then steps to its placed spot at T1, a
step of the drift the jump cancelled and at most the pushes of 4.3a. Today's TIME_JUMP event stays. The log line names
the cause (`cause=time-jump`), not a cheat. A group vessel recorded by the background recorder
gets the same re-capture (the background recorder has no teleport handling today; Step 1 adds
the one call).

### 4.7 What does not change

The jump target times, the 15 s `Leaves` lead, surface jumps, the
ledger recalculation, converter handling, the spawn path and its collision check, and the
automation-only `TimeJump` seam verb (keeps today's freeze; it has no reference ghost).

---

## 5. Scenario Walkthroughs

Each VERIFY line is what a lane or test must show.

**(a) Ready, LKO, 20 min.** A 100 m behind B, closing 0.05 m/s. Jump; A placed 100 m behind
B's recorded end; B spawns on its recorded end state.
VERIFY: B's saved orbit equals its recorded terminal orbit at the spawn UT; separation A-B
after spawn within 1 m of the T0 separation; relative velocity within 0.01 m/s.

**(b) Leaves, Mun departure 10 min out.** A 80 m radially outward of C. Jump to departure minus
15 s; A placed 80 m outward of C's recorded state; C's burn plays beside A.
VERIFY: ghost-to-A distance after the jump within 1 m of the T0 distance (today about
1,100 km, the negative control); no spawn.

**(c) Group with a station.** Station D 150 m from A, EVA kerbal 30 m from A, debris 1.5 km
away. D and the kerbal move with A; the debris follows its own orbit.
VERIFY: D-A and kerbal-A offsets unchanged to 1 m; the debris at its natural T1 position.

**(d) Spawn spot overlap.** A parked 6 m from B's recorded state (inside B's box after
placement). The group is slid back along the orbit until clear.
VERIFY: one slide log line with its distance; B spawns on its recorded state with no walkback
and no hold.

**(e) Ghost burns before it becomes real.** B does 0.8 m/s of RCS before its end: `Ready`, A inherits at
most that. B raises its orbit by 30 m/s: `Leaves`, and Warp goes to 15 s before that burn.
VERIFY: unit tests of the limit from both sides (`ShipDepartureFinderTests`).

**(e2) A station that is raised, with flights before and after.** S at 80 km; flight 2 docks and leaves,
flight 3 raises it to 120 km, flight 4 docks there and is the last. At 80 km: `Leaves`, Warp goes to 15 s
before flight 3's burn, S is drawn beside A and goes. At 120 km: `Ready`, Warp goes to flight 4's end.
VERIFY: both presses in one flight, no spawn at the first, one at the second (lane `RSC-7`).

**(f) Two Ready ghosts.** B1 ends in 5 min, B2 in 20 min; Warp on B2. A placed by B2; B1
spawns on its own recorded state, near B2 by its recorded drift.
VERIFY: B1's saved orbit equals its recorded terminal orbit at its spawn UT.

**(f2) A station that later flights use.** S is drawn from flight 1; flight 2 docks to it on day 80 and
ends there. A 40 m from S on day 57: the row reads `Ready` with a countdown of 23 days, and Warp goes
to flight 2's end.
VERIFY: A 40 m from S (with flight 2's ship docked) after the jump; S is real, once (lane `RSC-5`).

**(g) Replay after docking.** Warp to B, dock, commit, rewind before T0, replay. A's ghost docks
with B's ghost where B's recording ends.
VERIFY: the replayed dock happens within metres of B's recorded end (today about 120 km off on
the CI-9 host).

**(h) Atmosphere.** Formation flight at 40 km with an atmospheric ghost: Warp greyed "inside
the atmosphere". Landed rover beside a landed base: Warp works as today.

**(i) Quickload after the jump.** Nothing transient exists: A's placed state and B's vessel are
ordinary saved vessels. VERIFY: a quickload with B's spawn blocked by an unrelated vessel
retries B on its recorded spot, not 1,000 km away.

---

## 6. Invariants

| Rule | Check |
|---|---|
| Ghosts never change game state | No ghost or recording is touched. The reference's recording is read to place the player's own vessels only (ruling Q4). |
| Ledger never reduced | No ledger rows are written; the recalculation at T1 is today's. No change of body and no atmosphere (gates), so the move itself crosses no SOI and no atmosphere. The reference ends on the orbit it was on, within 5 m/s, so the player is not taken to an altitude they did not fly to. |
| No paradox | Forward only. Every spawned vessel is on its own record, so later flights that meet it agree on replay. One residual: a group member that a committed future flight meets (a real station the player parked beside) is moved with the player, by the cancelled drift and by the pushes the reference got (4.3a), so it sits that far from where the future flight's ghost meets it. Today's freeze displaces it by the whole skip's orbit instead. |
| Append-only | No committed data changes. |
| Exploit bound | The move cancels drift between orbits inside the 100 m / 1 m/s gate, plus at most the 5 m/s of pushes of 4.3a. Each press starts its own count, so several presses can take several pushes of up to 5 m/s; a burn is never ridden. Along the orbit the player is still carried for free, to where the ship is then (4.3a.2). |

---

## 7. Implementation Phasing

**Step 1, Leaves.** Pure core (local-frame map, group builder, gates, slide), the
pack / clock / place / unpack shell in `TimeJumpManager`, the greyed reasons, the recording
seam, used only by `WarpToDeparture`. Lanes: a new `Leaves` lane (a host whose orbital ghost
departs 5 min after load; the ghost must be within the T0 distance after the jump, and the
host's nearby probe, a group member, keeps its offset: scenario c), with a recording facet for
4.6. Ready keeps today's shift until Step 2.

**Step 2, Ready.** `WarpToRecordingEnd` and `Warp to Next Spawn` move to the same path for an
orbital player vessel (a landed one keeps today's path, rule 5), with the reference at T1 from
the spawn resolver and the slide of 4.4. CI-9 re-armed (teleport lines in
place of the shift lines, scenario a's orbit facet), VN-4 and VN-10 re-flown, a replay lane for
(g). Only after those fly green and the results archive shows no seam lane relying on the
shift: delete `TimeJumpTerminalOrbitShift` and its spawn, collision, walkback and held-ghost
branches, and close REALSPAWN-JUMP-SHIFT-RESIDUE. Done 2026-10-25 (branch `tjmove-step3`): the
seam `TimeJump` verb and a landed / splashed / prelaunch player keep a plain epoch-shift freeze
with no ghost capture, and every tip spawns on its recorded terminal orbit at the spawn UT.

Unit tests (both steps): the local-frame map (circular and slightly eccentric references,
jumps from 10 s to 6 h, relative state kept to 1e-6 m), the burn estimate (a coast reads 0, a trim
its own size), every gate, the group builder, the slide.

---

## 8. Open Points for the Plan

- How KSP keeps attitude for a packed vessel across a placement and the unpack hold (decided
  by the first flight; the attitude is encoded against the reference's velocity and up
  directions, so a world-frame rotation cancels).
- Build order, file map and the review findings it absorbed:
  `docs/dev/done/plans/realspawn-time-jump-move-implementation.md`.
- Robotics and docking-port drift on the one extra rails cycle (KSPCommunityFixes covers the
  stock bugs; noted, not designed around).
