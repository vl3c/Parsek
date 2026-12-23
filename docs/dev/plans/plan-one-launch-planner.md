# Plan: one launch planner for looped missions and supply routes

Written 2026-12-23. Owner decision of the same day (card "Yes, one planner"): one planner decides
when a looped flight launches, how it waits and how its path is turned, for looped missions and
supply routes alike. The rules of every situation are in `docs/dev/route-and-loop-rules.md`, kept
with the simulator; this page is how the code gets there.

## 1. The decision (owner, 2026-12-23)

One planner, one design rule for loops and routes: **the player's own flight is the design**. "isn't
it really most accurate for what we want to achieve gameplay-wise to set an optimized version of
'as-flown' as the default for routes? if the player doesn't like how long it takes, they can fly a
different profile" (20:43Z), "yes, lets make it a clear design rule" (20:44Z).

- **Kept from the recording, in the same order:** launch, landing, docks, and every orbit, slingshot
  or air braking on the way.
- **Optimized by Parsek:** each part is turned to fit, waits are added or trimmed, and the arcs
  between the parts are aimed so that everything is in place on arrival.
- **Never:** a part left out, or another route invented.

What a supply route has on top of a looped mission: between stations it may circle for up to 2% more
fuel, where a loop waits until the stations line up. The 2% belongs to such segments; a newly aimed
trip between planets is a separate rule, "which can use more or less fuel than what the flown
mission did; i consider them separate" (19:51Z). The player sees the time between deliveries when
creating a route: a slingshot route may have a window only every 6 years.

This replaces two rulings of the same evening: that new routes start on a separate cleaner path
(19:51Z), and that a route skips the orbit round Duna on the way to Ike (20:36Z).

The rules of each situation, with their dates and what is still open, are in
`docs/dev/route-and-loop-rules.md` and only there. For the code this means:

- One set of rules. What differs (the circling) is a setting of the trip, never "is a route" or "is a
  loop": "if we build both, separately but coordinated, we can choose between them later" (19:23Z).
- The cleaner path of its own and the drop-down per route to pick it, "each will have their own
  separate cadence probably" (19:49Z), wait until the owner still misses them (step 7). So nothing
  is built for them now, but the launch interval of a route comes from its planned launches, not
  from a constant.
- Fuel, cargo, holding a run and the announced launch belong to the route. A loop pays no fuel.
- Loops switched on before 1.0.6 and routes without the new key keep their transfer windows.
- The simulator shows today's game and the planned path of a route. A change of a looped mission
  that the simulator does not show is described to the owner in words before it is built (19:25Z).

## 2. What is shared today and what is not

A route builds a `Mission` (`RouteBackingMission.BuildMission`) that goes through the same
`MissionLoopUnitBuilder.TryBuildMissionUnit`, the same `LoopUnit`, the same playback and the same
transfer solver as a loop. The choice of the launch is not shared: it is made in about ten steps
in a fixed order, several of them behind a route-only or a loop-only check, and it ends in one of
two results, a `RelaunchSchedule` round one planet or a `ReaimSchedule` between planets. A unit
carries only one of them.

## 3. Target

1. One description of the trip (`MissionTrip`), read from the recording for any mission.
2. One planner with one ordered table: the kind of segment, then the method. Its row names are the
   ones of the rules file; a row says where the circling setting changes it.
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
| 2 | the planner and its table; loops get the line-up of two stations and, if the owner confirms it, the turned ground launch | newly switched on loops launch from the right place | open |
| 3 | if the owner confirms it, routes fly the true transfer windows (`trueWindowsFromUT`, absent = old clock) and moon launches | new routes stop drifting off the window | open |
| 4 | one result per launch between planets too; about 30 files read the two schedules | nothing | open |
| 5 | the design rule in full: waits as laps in the flown orbit, aimed arrivals, planet trips from the real start station, turned Mun paths, exact landings after added laps, shorter waits | per rule: no more standing at the edge of a planet's space, except as the last resort | open |
| 6 | new arcs between kept parts: from the parking orbit to the station (`ground-to-station` in the rules file); round the Sun for slingshot missions, whose parts near a planet are only turned | smoother route flights; slingshot missions loop and can be routes | open, the largest one; how far off the planets may be is not decided |
| 7 | later, only if the owner still misses it: a cleaner path of its own for a route, and the drop-down to pick it | the choice, in the Logistics window | not planned now |

The time between deliveries at the creation of a route belongs to step 4, where the launches of a
planet trip become known one by one; first check what the window shows today.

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
- Waits between planets, decided (owner, 2026-12-23 20:19Z to 20:29Z), in this order: turn, laps in a
  flown orbit at that end, aim the arrival (next item), the edge of the planet's space as the last
  resort.
- Aim the arrival between planets so the landing place or station is already in position, instead of
  waiting at the edge. The rule for a direct launch or a direct landing, for routes (owner,
  2026-12-23 20:24Z) and loops (20:29Z); the edge is left for Moho, windows that cost too
  much and the rest of a lap. A Lambert check with the real orbits, 6 windows per
  planet: half a turn of the target costs 0.1 m/s at Duna, under 0.3 at Jool and Eeloo, 1 to 3 at
  Eve, under 0.1 at Dres; a launch 3 h off as well stays under 3. One window each at Eve (27), Jool
  (39) and Dres (3,800) is far worse, so the cost is checked per window. Moho fails; moons are not
  checked. It needs step 4: today the arrival is fixed on the loop clock.
- Turned ground launches for loops (step 2) and exact windows for new routes (step 3):
  both open in the rules file.
- Slingshot missions (step 6; owner, 20:41Z: "we just trim the loitering and do a mid-flight
  correction to adjust the timing"): how far the planets may be off before a launch is skipped.
- The other open rows are in the rules file.
