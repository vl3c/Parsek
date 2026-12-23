# Plan: one launch planner for looped missions and supply routes

Written 2026-12-23. Owner decision of the same day (card "Yes, one planner"): one planner decides
when a looped flight launches, how it waits and how its path is turned, for looped missions and
supply routes alike. The rules of every situation are in `docs/dev/route-and-loop-rules.md`, kept
with the simulator; this page is how the code gets there.

## 1. The decision (owner, 2026-12-23)

One planner, two styles, named by the owner:

- **As flown**, the default for looped missions: the recorded mission, moved in time or turned to
  fit, with waits added or trimmed.
- **Optimized**, the default for supply routes (confirmed 19:51Z): a path made for steady
  deliveries. Launches, docks and landings stay exact.

The 2% limit on extra fuel belongs to certain segments, "like transfers between same-body
stations". A newly aimed trip between planets is a separate rule, "which can use more or less fuel
than what the flown mission did; i consider them separate" (19:51Z).

The rules of each situation, with their dates and what is still open, are in
`docs/dev/route-and-loop-rules.md` and only there. For the code this means:

- The style is a setting of the trip, never "is a route" or "is a loop": "if we build both,
  separately but coordinated, we can choose between them later (maybe we want the mission loop for
  a certain route instead of the ideal one)" (19:23Z).
- The player picks the style of a route: "we will probably need a drop down with the two options to
  pick from for every route, and leave it up to the player to choose; each will have their own
  separate cadence probably" (19:49Z). Step 7. So the launch interval of a route comes from its
  style, and nothing may keep one interval for both.
- Fuel, cargo, holding a run and the announced launch belong to the route, whatever its style. A
  loop pays no fuel.
- Loops switched on before 1.0.6 and routes without the new key keep their transfer windows.
- The simulator shows today's game and the optimized style. A change of the as flown style that
  the player sees is described to the owner in words before it is built (19:25Z).

## 2. What is shared today and what is not

A route builds a `Mission` (`RouteBackingMission.BuildMission`) that goes through the same
`MissionLoopUnitBuilder.TryBuildMissionUnit`, the same `LoopUnit`, the same playback and the same
transfer solver as a loop. The choice of the launch is not shared: it is made in about ten steps
in a fixed order, several of them behind a route-only or a loop-only check, and it ends in one of
two results, a `RelaunchSchedule` round one planet or a `ReaimSchedule` between planets. A unit
carries only one of them.

## 3. Target

1. One description of the trip (`MissionTrip`), read from the recording for any mission.
2. One planner with one ordered table: the kind of segment, then the method, with one column per
   style. Its row names are the ones of the rules file.
3. Two calculation methods inside it: round one planet (`Missions/`) and between planets (`Reaim/`).
4. One result per launch: launch time, waits, cuts, turn and extra fuel. `LaunchTimingEntry` is the
   one to extend.

The replay, the unit builder's member work and the path mathematics are not rewritten.

## 4. Steps

| Step | Work | What the player sees | State |
|---|---|---|---|
| 0 | PR 3584, ground launches of routes leave when the station passes over the launch site | route launches from the ground | MERGED 2026-12-23 |
| 1a | `MissionTripReader` reads the trip; each loop-unit build writes it as a `Mission trip:` line and says whether it agrees with the route | nothing | BUILT |
| 1b | the station fields of `Mission.Route*` are replaced by the trip | nothing | open |
| 2 | the planner and its table; as flown trips get the line-up of two stations and, if the owner confirms it, the turned ground launch | newly switched on loops launch from the right place | open |
| 3 | if the owner confirms it, routes fly the true transfer windows (`trueWindowsFromUT`, absent = old clock) and moon launches | new routes stop drifting off the window | open |
| 4 | one result per launch between planets too; about 30 files read the two schedules | nothing | open |
| 5 | new rules: turned Mun paths, planet trips from the real start station, exact landings after added laps, shorter waits | per rule | open |
| 6 | optimized trips get newly made paths, first from the parking orbit to the station (`ground-to-station` in the rules file) | shorter, cleaner route flights | open, the largest one |
| 7 | a drop-down per route with "Optimized" and "As flown", each with its own cadence | the choice, in the Logistics window | asked for by the owner, not to be built yet; after steps 2 and 4 |

Every step that changes a time follows the owner's order: simulator, design docs, game.

Step 4 comes before planet trips from a real station: such a trip needs the station timing and the
transfer window in one launch, and today a unit carries only one of the two results. Exact landings
after added laps (todo `LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING`) touch only the drawing after a lap and
may go earlier. Tracks R (round one planet) and S (between planets) build steps 2, 5 and 3 under
this plan.

## 5. The trip (step 1)

`MissionTripReader.Read` takes the tree and the windows in which each recording is drawn, and
gives where the drawn part starts, each station stop in order, and a problem when part of it could
not be read. Nothing is saved.

- Every recording is given its contents: the mission's own ships, stations, or both while docked.
  The tree's root is the mission's own. A dock joins the contents of both sides.
- An undock divides them by the parts in the recorded snapshots: the ship's parts are those its
  recordings had while it flew alone, the rest of the stack is the station's. The half with most of
  the station's parts is the station; another craft that leaves it is another vessel.
- Without the snapshots it divides them by vessel identity (pid and launch guid). When no half has
  the station's identity, the half that flew as the mission's ship before the dock is the ship; the
  other is the station under a new identity, and stays the same station from then on.
- A Re-Fly's recording names its branch point without being in the branch point's list, and counts
  as the half it replaces.
- Docks in a row with one station are one stop. A dock counts only when the ship that flew into it
  is drawn at that time.
- The first stop in space that is not the start station is the destination, the next one at a third
  station is the next station, and a later dock at the start station is the return dock. These are
  the route's own rules.

State: built, and read only by the `Mission trip:` log line. On all 21 committed flights a route can
be made from, the trip names the same stations and times as the route, which knows them from its
cargo, with the snapshots and without them.

A trip with a `Problem` must not decide a launch: step 2 falls back to today's rules for it. The
problems are an undock whose halves cannot be told apart (two stations in one stack, or a second
craft leaving with no snapshots), an undock with no recorded dock in a flight not known to begin on
the ground, a start in a stack with several stations, a dock that names no vessel, a dock with the
mission's own debris, a vessel recorded twice at once that held different things (a flight and the
Re-Fly that replaced it), and recordings that name each other as parents.

Known limits:

- A station is known by its docks. A flight that starts docked to a station and has no recorded
  dock with it does not start at the station: the undock is an undock of an own ship when the flight
  began on the ground, and a problem otherwise.
- A stop without a Dock branch point (an old recording, or a claw) is no stop.
- A dock between two ships the mission itself launched is no stop, also when the player thinks of
  one of them as a station.

## 6. Open

- Loops round one planet that are already switched on keep their clock until they are switched off
  and on. Picked by the project's coordinator on 2026-12-23, NOT ruled by the owner; it matches his
  ruling for loops to Moho, Eve and Duna (2026-12-23 12:09Z) and is easy to change before step 2.
- Waits between planets (owner, 2026-12-23 20:19Z and 20:21Z): an optimized trip circles the planet
  instead of standing at the edge of its space. An as flown trip still needs the wait at the edge
  when it flew straight out or straight down: the recording has no orbit to add laps to. With a
  flown orbit at that end the wait goes there as laps, and the edge is only the last resort (owner,
  20:21Z). Laps of the flown orbit are whole laps, so a rest shorter than one lap needs a rule.
- Aim the arrival between planets so the landing place or station is already in position, instead of
  waiting at the edge. The rule for optimized routes with a direct launch or a direct landing (owner,
  2026-12-23 20:24Z); for as flown trips proposed, not ruled. A Lambert check with the real orbits, 6 windows per
  planet: half a turn of the target costs 0.1 m/s at Duna, under 0.3 at Jool and Eeloo, 1 to 3 at
  Eve, under 0.1 at Dres; a launch 3 h off as well stays under 3. One window each at Eve (27), Jool
  (39) and Dres (3,800) is far worse, so the cost is checked per window. Moho fails; moons are not
  checked. It needs step 4: today the arrival is fixed on the loop clock.
- Turned ground launches for as flown trips (step 2) and exact windows for new routes (step 3):
  both open in the rules file.
- The drop-down of step 7: where it sits. A change of style moves announced deliveries, so what
  happens to a run under way needs a rule.
- Does the new path round the Sun fit the as flown style? Without it the ship misses the planet.
- The other open rows are in the rules file.
