# Rules for supply routes and looped missions, situation by situation

The one list of how a replayed flight is timed and shaped. The owner decides here and on the
[simulator](https://vl3c.github.io/Parsek/); then the design docs are updated, then the game is built.
Last changed: 2027-01-02.

How to read it:

- **Today** is what the game on `main` does, read from its code. It is not a decision.
- **Decided** is the owner's word, with its date (UTC). Nothing else goes in that row.
- **Open** is what still needs his word, and proposals. The simulator shows a proposal in its Ideal view and says "proposed" there.
- Loops and routes follow **the same timing rules in every situation** (12-23 21:04) for the ground, moons and planets: what he
  ruled for one also counts for the other. **Stations are the exception** (12-24 11:08 and 11:16): a loop goes on without the real station, a route holds, see
  "Ghosts for loops, real ships for routes". Kept apart too, for routes only: circling between stations for up to 2% extra fuel, and stops of
  10 seconds. "Same as routes" or "Same as loops" in a Decided cell stands on this ruling.
- The two columns are looped missions and supply routes. Both replay the flight that was flown.
  **As flown** is a loop: waits added or trimmed, no fuel to pay. **Ideal** is for routes: the
  direction in which each part of the flight is optimized, so that every dock and landing meets the real place and ships
  leave as often as they can (see "The design rule").
  The simulator compares **Ideal** and **Today's game** for every situation. "Ideal" was called "Optimized" until
  12-23 20:59: "it has a clearer meaning".

## The design rule

A supply route flies the mission that the player flew, optimized. Owner, 12-23 20:43 and 20:44: "isn't it really most
accurate for what we want to achieve gameplay-wise to set an optimized version of "as-flown" as the default for routes? if
the player doesn't like how long it takes, they can fly a different profile", and "yes, lets make it a clear design rule".

1. **Kept from the recording:** the launch, the landing and the docks, and every orbit, slingshot or air braking on the way,
   in the same order.
2. **Optimized by Parsek:** every part is turned to fit, waits are trimmed, and the arcs between the parts are aimed so that
   everything is in place on arrival. An orbit is where the ship can wait: when there is nothing to wait for, it flies on
   without laps. Between stations it may circle, for up to 2% extra fuel.
3. **Not done:** Parsek never leaves a part out and never invents another route. A player who wants more frequent
   deliveries flies a better mission. One exception (12-24 10:58): a pass that turned the path by less than 5 degrees is left out.
4. The player has to see the time between two deliveries when he creates the route: a slingshot route may fly once in 6 years.
   Today: the Create Route window says "Runs about every 2y 57d", and the longest wait beside it when that is much longer.

What "Ideal" means (owner, 12-23 21:00): "the direction certain abstract paths can be optimized, and we try to adjust the
as-flown paths in that direction, per mission segment". So the Ideal column and the Ideal view of the simulator are the
target for each part of a flight (the launch, the wait in orbit, the transfer, the arrival, the docking), and the planner
moves each part that was flown toward it as far as rules 1 to 3 allow. They are not a flight that replaces the recorded one.

What the planner may change (owner, 12-23 21:02): "we should be trying to keep the mission profile largely the same but
adjust and add/remove parameters, correction burns, orbit loiter counts, wait times etc." So per part it may:

| Part | May change | Stays |
|---|---|---|
| Launch and landing | When it happens, and the direction the whole part is turned to | The recorded path over the ground |
| Orbit on the way | The number of laps, down to flying on without a full lap | That the orbit is there, and its height and shape |
| Transfer | The aim, and a small correction burn on the way, added or left out. For routes also laps between the two halves of the departure burn (up to 2% extra fuel) | From where to where it goes |
| Slingshot, air braking | When it happens, and the direction it is turned to | The recorded path near the planet |
| Dock and stop | The wait before it and the time spent there | The place and the docking as recorded |

The table is how his sentence works out for the situations below, not a ruling of its own.

There is no drop-down with two methods: "this way we don't need to add both optimized and as-flown in a dropdown, we just
optimize the as-flown mission" (12-23 20:45, replacing 19:49).
This replaces the rulings of 12-23 19:23 and 19:51 that routes get an ideal path of their own and start on it. A decision
below that was made before 20:44 is read with this rule: it says how the arcs between the parts are aimed.

A wasteful flight is replayed as it was flown: the route repeats the coast to the station, long or short, and a player who
wants a faster one flies it again (12-23 21:05, replacing the new path from space to the station of 19:17). Only waiting
laps are trimmed.

Loops and routes that already run take new timing at once, from their next launch, so their dates can shift once
(12-23 21:04). This replaces "loops from before 1.0.6 keep their clock" (12-23 12:09).

## Rules for every situation

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Decided** | Keep the shape that was flown, however odd. Only shift or turn it so that it fits (12-23 19:11). A loop pays no fuel. | Keep the mission that was flown and optimize it: see "The design rule" (12-23 20:44). Launches, docks and landings stay exact, and circling may cost 2% (12-23 19:12). |
| **Decided** | A loop switched on just after its launch time shows nothing until the next launch (12-23 12:07). | One ship at a time per route (12-23 13:50). A trip from one planet to another that is longer than the time between two windows launches at every window (12-20; built 12-24 for loops and routes). See "How often a route sends a ship". |
| **Decided** | The flight time stays within 20% of the flown one, where that costs at most 10% more than the cheapest path (12-24 11:04). See G7 below. | Same as loops. |
| **Decided** | Long waits are cut: "One lap, for every kind of wait" (12-23 19:16). See `long-wait`. | Same as loops (12-23 21:04). A stop in orbit is cut to the minimum, 10 seconds (12-23 16:28); for a loop that one is about one lap. A stop on the ground is 10 seconds for both. Every trip goes forward, there is no return leg (12-23 16:29). |
| **Decided** | | The 2% is "for certain segments like transfers between same-body stations". The new path between two planets is "a special rule", which "can use more or less fuel than what the flown mission did": the two are separate (12-23 19:51). |
| **Decided** | A flight that went off directly from the launch or landed directly on arrival gets a path between the planets that is aimed for its ground (12-23 20:29). Where that cannot be done for a landing, the recorded way in is turned to its place (12-23 21:15). No wait at the edge of a planet's space on either side: for a direct landing the turned way in replaced it (12-23 21:15), for a start straight from the launch the launch time and the turned way out did (12-24 11:12 and 11:15). | Same as loops (12-23 21:04). "If we can remove the SOI wait then it should be replaced": the ship circles at the planet it leaves and at its target instead (12-23 20:21). |
| **Open** | | What the 2% is measured on. Today it is 2% of the speed of Station A's orbit, per trip. |

When a route ship leaves (routes only; a loop delivers nothing):

| | |
|---|---|
| **Decided** | "make sure that sending stops when the destination is full of delivered resources; the point of supply routes is to keep it topped up" (12-24 11:02). |
| **Today** | A ship leaves only when some stop has room that the ships already on the way will not fill, of this route or of others. Nor does it leave when the start station has less than the stops have room for, or needs it for a ship that left earlier. Otherwise that run is held, no ship is drawn for it, and the next one is checked again. On arrival the station takes what fits then, and the depot pays only for that. |

**What a run brings** (12-27 19:56 to 19:59; routes only). For each station of a route the player has a list of the cargo, to "select what we
leave out of delivery", and for each stored part "a number of inventory spaces that specific part can occupy". Decided:

1. "A route should start with a part type occupying only one inventory slot"; the player raises the number for a part that is needed more often, and the route
   fills them "if there's room". A route that exists already starts at one too, and what is on the station stays there.
2. The number counts every part of that type on the station, whoever brought it. When one is there the route brings no more; when a kerbal uses it up,
   the next run brings a new one.
3. Stacks such as repair kits are topped up first, so one slot stays full.
4. When nothing on the list is needed, the ship stays home.
5. With several stations, each has its own list.

Built 12-27 (design 6.5, "the cargo settings"), lane RVR-35 green. The row reads "Slots" (12-27 23:50: "not "Spaces", "Slots""). The timing of the ships does not change.

**Several routes at one depot** (2027-01-01 21:27 and 21:48; routes only). "if we have a high cadence route which takes all the fuel from a depot.. and a low cadence
but important route that never gets to run.. i think priority is needed". Decided, out of two ways: the depot keeps the load "Always", not only from half-way to the launch on.

1. Every route starts at priority 0. A higher number is more important. Equal numbers: first come, first served, as before.
2. The depot keeps one full load of each more important route; a less important ship leaves only when its load fits in what is above that. Each resource and each
   kind of stored part on its own. A ship that has left keeps its cargo.
3. Free in the first half of the wait for the next important launch: the whole depot, when its tanks cannot hold everything at once or that route's stations are
   full. When an important ship had to stay home because this depot had too little of something, that,
   and whatever there is still too little of, is kept until one has left.
4. Nothing is kept for a route that will not fly (paused, broken, a station lost or moved, no further launch), nor from a route that brings the depot more of that
   resource than it takes. Of a load larger than the tanks, what its stations have room for is kept, or nothing when that does not fit either.
5. The route that waits names the depot, the resource and the more important route.

Simulator tab "Shared depot"; 13 examples, the numbers behind the choice and the build in `docs/dev/plans/plan-route-priority.md`. Built 2027-01-01
(design 6.5 rule 9).

**What a supply run is** (12-27 19:45; routes only): "there's the part from launch to undock which is the supply run which should be offered as a
candidate route; that part is sealed, it ended at the undocking". What the ship does after it "stays re-fly-able, but it does not affect the supply
route, its not part of it". With several stops the run ends at the last undock the route uses. The flight is offered when it is saved, without Seal.
A Re-Fly from that undock on is free, also while the route exists; one from before it needs the route deleted first (his rule of 11-18). Built 12-27.
Since 12-29 the run must end by delivering: a flight that only took cargo is not offered, and one whose last stop only loads is offered up to its last
delivery. Routes that exist keep running as they are.

**Where a mining run can start** (2027-01-01 15:37; routes only): "start the route from when it started mining landed on minmus and end when it
delivered and undocked from the station". Every flight that mined what it delivers has that start, also one saved as several missions, and one
recorded before 1.0.7 that lost its record of the mining, as far as the rest of the recording shows what was made (design 6.8).

**A flight that comes home** (12-25 21:13): "we have to assume that it means that we come back to the space center and dock to some kind of depot
there". So a supply route that ends at the Space Center, or anywhere on Kerbin's ground, ends docked with a depot that stands there and hands its
cargo over, like at a base anywhere else. It is timed like a flight to a base. A loop that ends docked at such a depot is timed like the same loop
that only lands there (built 2026-12-26, `HomeToADepotTests`). A flight that only lands and hands nothing over is still no route.
The simulator's test flights that end on Kerbin all dock at such a depot. Where the way home does not come down at the Space Center, the depot stands
where it does.

**A flight saved as several missions** (2027-01-01; loops). A loop switched on from its one row in the Missions window flies the whole flight, as a route
of it does. A loop that one of its missions had before keeps flying that mission alone, with the same times (missions design 7.7, `MissionFlightTests`).

One launch planner serves both (12-23 19:09). Recordings themselves are never changed.

## How often a route sends a ship

Decided 12-24. He first took "a ship to the Mun at every line-up", then wrote (11:02) "having one rule for everything is not good, and sending as
often as possible is also not the best every time", with "a risk of sending too many overlapping transport runs for rover runs", and (11:03) "i think
i actually prefer one ship at a time for the Mun, it looks better on the map". Gone through trip by trip on the simulator (87 trips):

| Trip | Ships at once | Why |
|---|---|---|
| A rover, or a hop from base to base | One | It can leave at any time, so a second one gains nothing and would drive into the first |
| Round one body: launch ground and stations | One | The next line-up comes within minutes or hours |
| Between a planet and its moons, or between two moons of one planet | One | His word for the Mun. KSC to a Mun base: every 2.4 Kerbin days instead of 1.2. From a low station, or to Minmus, one ship at a time loses less than 10% |
| From one planet to another, also to or from its moons | One for each window (12-20 14:56) | A missed window costs a year or more. They overlap only where the flight is longer than the window: 2 or 3 to Jool, 1 to Duna, Eve and Moho |

- The next ship leaves after the end of the whole run, the way home included when the route has one.
- **Rarer rather than crowded** (12-30 19:36), after watching a station supply route: "for short routes definitely make sure we finish the current one
  before we send another - i prefer it to be more rare but not crowded". Short is read as the first three rows of the table; planet to planet keeps one
  ship for each window. It holds as well when a station is pushed or the game is loaded while a ship is on its way (`RouteRunsApartTests`).
- **Dropped stages do not count** (12-30 20:15, asked whether the next ship should wait for them): "and what if the stage stays in orbit? we don't care
  about what debris does". Only the ship decides when the next one leaves; a stage still falling then is drawn as before.
- **A full destination stops the route** (12-24 11:02): "make sure that sending stops when the destination is full of delivered resources; the
  point of supply routes is to keep it topped up". So a ship leaves only when some stop has room for something it brings. Read from this: room that a
  ship already under way will fill does not count, and neither does cargo that the start station needs for that ship. On arrival the
  room is read again, and the start station pays for what lands (12-23).
- A player can make a route rarer still with "Every N" (Advanced mode).
- **Loops too** (12-25 15:24, card "One ship at a time"): the next launch of a loop is the first fitting one after the flight has ended, with several under
  way only between planets, one for each window. This replaces his card of 12-23 21:04, which kept "one ship at a time" for routes. It is what the game
  does, since 1.0.7 also for a loop whose interval nobody set (before, that one sent copies of itself one after the other). An interval the player sets by hand can still be shorter than the flight.
  The Missions window shows the real time between two launches beside the countdown (owner, 2026-12-29).

**Today**: a loop or a route from one planet, or one of its moons, to another sends a ship at every window since 12-24, at most 20 at once. Everything
else on a route is one ship at a time; so is a route to another planet and back, and every flight past a third planet. A loop to another
planet and back in one recording sends a ship at every window too (12-25): Duna and back, 1,127 days long, flies two ships, one every 910 days, also when nobody set the interval (since 1.0.7). Every launch of a route is checked against the room that all ships under way
leave and against what the start station has; a ship that stays home is not shown until its own next launch, the others stay in view. "Every N" counts the
windows of all ships together. After "Send once", or with a pause after this run, only the one ship flies. A route that ran with one ship until now finishes
that one, and the others leave from then on. Its stops may lie further apart than a window, with several ships between the first and the last.

## The ship is always drawn

Decided 12-26, for loops and routes. The owner: "we have to show the ghost rendered all through the flight, with no gaps, even in segments where we added
jumps or modified the trajectories; if there are jumps, the ship should always be rendered, and just jump its position" (11:00). For a watch: "ghost has to
always be rendered, even if it jumps in position or it is in a loitering state" (11:08). Where nobody recorded the ship: "the orbital parameters were
recorded and that trajectory should be rendered just like the finalizer does until manual recording was resumed or other cases like the mission ended in a
crash or maybe the probe was spawned real because recordings tip was reached - in that case the mission is ongoing, and we have to render that
non-interactable ghost in its final orbital loop" (11:11).

| Where | What is drawn |
|---|---|
| Between two recordings of one ship, for example committed and flown on later | The ship on the orbit it was left on, through the spaces of moons and planets, up to the start of its next recording. A jump there is fine |
| After a ship's last recording, while others of the mission still fly | The same, up to the end of the flight |
| Ships that part and fly on by themselves | Each until the last of them has arrived, on its last orbit or where it stands. The next launch leaves after that, as before |
| A ship the flight left behind and never went back to | It stays on its orbit up to the end of the flight |
| The same round the launch planet or a moon of it, in a flight to another planet | From the moment the flown ship has left the launch planet it goes round that orbit at its own pace, whatever the flown ship waits or leaves out on its way. One that later burns, comes down or meets something keeps the times of the flight |
| On the ground, or an orbit that comes down | It stands where it was left; one that came down in between, where its next recording finds it, or where it came down when there is none |
| After a crash, a recovery, a dock or a boarding | Nothing: there the ship itself ended |

None of this times anything: launches are worked out from what was recorded, and the orbits are added to what is drawn afterwards.

**The exception** (11:22): "if we pause or stop or delete the route or the route gets auto-paused, its like telling the ship to abort mission; its fine if it
disappears". So a route ship under way may vanish then, as ruled on 12-19. A camera that watches it goes back: "if we're watching it and it disappears, we
just reset the camera to the original anchor" (11:22).

**Not drawn beside a real station:** a second copy of it. Of another mission's station the few seconds recorded at an undock are played, and nothing after them. A station
recorded in the flight itself is left out for as long as the real one is there; when that one is gone or was moved, its ghost is drawn until the launch is over.
Read from the two (12-28), for loops only: another mission's station that the flight records again later, for example a depot it goes back to, is drawn in between while the real one
is gone, and is left out in between while it is there. After its last recording nothing is drawn of it.
One that was moved counts as gone here: on the ground from 100 m away on, in orbit by the limits a loop uses for its stations (built 2026-12-29). Asked when the
loop is planned, as at each load of a scene, and not in every frame, so a depot the player drives about does not make its ghost come and go.
A ship that came with the flight (its lander, its mother ship) is no station: a loop draws it and the ships near it from the recording, wherever the player has
left the real one (built 2026-12-27, loops only).

**Today** (BUILT 2026-12-26). Cases looked at one by one next, each to be fixed or left on his word (11:20): a ship docked with no recorded place beside
the station (gone while docked), and the short moments at a dock, an undock and an EVA on the map and at the Space Center.

## Ghosts for loops, real ships for routes

Owner, 12-24 11:08: "a mission can be continued by moving the vessel when it becomes real at the tip of the recordings; a station with which a mission
interacted is made a ghost up to its recording tip; so a loop always works with ghosts, not real vessels, which means that loops by definition
don't have to wait; routes on the other hand - they're sending ghosts to vessels which can be real; this is by design, so the player can actually use
the resources delivered at any time; so the two cases are very different".

Then, on the card of 11:16, "Real station while it is there": a loop docks with the real station as long as that one still flies where the recording has it,
so that there are never two of them. When it does not, the loop shows a ghost of the station and goes on.

| | Looped mission | Supply route |
|---|---|---|
| What it is for | To see the flight again | To bring cargo that the player can use |
| The ship that flies | A ghost | A ghost |
| The station or base it meets | The real one while it is where the recording left it. Else a ghost of it, on its recorded orbit or place | Always the real one, with what it holds now |
| Waits for that station | Only while the real one is in place: then the launch is timed to it. For a ghost never | Yes, always |
| Station moved or gone | Goes on with the ghost: no stop, no wait, no message | Holds, and goes on by itself when it is back (12-10, 12-12, 12-19) |
| Station full, or start station empty | Changes nothing | No ship leaves (12-24 11:02) |
| Changes the game | Never | Takes the cargo at the start and delivers it, once per run |
| Launch ground, landing ground, moons, planets | In place, by the same rules | In place, by the same rules |

**Near a station the ghost is drawn relative to it**, for loops and routes. Owner, 12-24 11:17: "for approach and docking to stations we have and should use the
relative-coordinate recordings - this meant that the ghost is always shown relative to the real station when it comes and goes". So the approach, the time docked and
the leaving are drawn at the station (the real one, or its ghost in a loop), and change over smoothly to the ship's own path. A loop does not end at its dock:
this replaces "docks and disappears" (12-10). Checked in the code and the recorded test flights:

| | Coming | Going |
|---|---|---|
| Recorded | Relative to the station, also another mission's. Older flights with a station of their own hold it the wrong way round, the station relative to the ship, for the last seconds; the replay turns them round (from 12-25 on). A flight with neither gets the timing only | Relative to the station, whichever half the player keeps (from 12-24 on). In older flights where he stayed with the ship it is the wrong way round, the station relative to the ship; the replay turns it round, so the ship is drawn beside the real station there too (in space, while that station exists). A station with no crew and no command part gets no recording, and the ship then stays on its own path |
| Loop, today | At the real station, blended in; docked, on its port up to the undock (from 12-24 on). When it was moved or is gone: with the recorded ghosts | At the real station; its first coast after the undock starts there and ends on its own path, or is flown on when nothing follows (from 12-27 on). Where that would cost over 100 m/s, blended out onto its own path within minutes, at 30 m/s where there is time for it (from 12-24 on), also when its recording ends in that time and the ship is drawn on (from 12-26 on). When it was moved or is gone, or the launch does not meet it: with the recorded ghosts |
| Route, today | At the real station, blended in; docked, on its port up to the undock (from 12-24 on) | As for a loop |
| On the ground | The recorded ground path, right while the base stands where it stood | The same |

**A port that was turned since** (KSP's own port rotation, Dock Rotate, a servo or a hinge under it). The ship docks with, stands on and leaves the port as it
stands on the real station now. Follows from his answer of 12-24 11:17 and from "docked, on its port": a station with a turned port has not left its orbit, so it does
not count as moved, and loops and routes both meet the real one. From 100 m away the ship swings over from the recorded path to the port, all the way there from
10 m on, and back the same way when it leaves. Launch times, holds and deliveries do not change. A loop that plays with a ghost of the station keeps the recorded
place. BUILT 2026-12-28 (`StationDockPort.cs`), lane LSD-28.

A stop of a route is a dock, a transfer of resources or stored parts, and an undock. Owner, 12-24 11:10: "we do not deliver crew; a route is defined by
docking, transferring resources (not kerbals) and undocking; this is a clear rule". A claw counts as a dock. A flight beside a station without docking, or one that
only swaps kerbals, has no stop there. What a start station gives goes by the cargo (12-24 11:09): each kind the flight took there, a fuel, ore or stored
parts, must be there, so a station without a tank can still supply parts. Only the extra fuel for circling is left out where the station has no tank for it.

**When a station counts as moved.** Its place is the orbit on which the recordings leave it, not the one it had at the dock. So what the recorded flight
itself did to it, a push while docked or a station flown back onto the ship, is part of the flight and never holds a route. Only what happens after the recordings
counts, and of that up to 5 m/s are allowed (the limit below). No number of its own is needed for a recorded push: the ship is
drawn relative to the real station, and the coast before the approach is made to reach the orbit the station has now. A large recorded push (a ship that raises
the station by many km) is fitted the same way, by the coast, not by a faster approach. Follows from his answers of 11:11, 11:16 and 11:17. BUILT 2026-12-24, for loops and routes (`StationLeftOrbit.cs`,
`StationApproachCoast.cs`), no lane flown with a large push yet. A coast is aimed when that changes the ship's speed by at most 100 m/s (the small rule of 11:15); beyond
that the ship slides over to the station (the limit below). The same holds the other way round for the first coast after an undock (BUILT 2026-12-27,
`StationLeaveCoast.cs`, lane FFL-44): it starts at the real station, joins the flown path by its end and moves no launch, dock or landing.
A ship whose recording ends beside the station and which was flown on later joins the path of its next recording (BUILT 2027-01-01, lane LP-17 green).

**The limit (owner, 2026-12-29; BUILT: the 5 m/s 2026-12-29, lanes FFL-164 (route) and FFL-165 (loop) green; "farther while the ship can reach" and the slide of 5 minutes 2026-12-30, lanes FFL-166 (route) and FFL-167 (loop); on the simulator, tab "Pushed station", seen by him).** It replaces the 500 m of 12-10 and the 2 m/s or 2% of 12-12. His words at 17:36 his time: "docking pushes the station a bit - this is normal in gameplay;
also while docking some players turn RCS on in the station which changes its orbit a bit.. so maybe we should accept up to 5 m/s changes and +/- 5km changes in orbital
parameters AP/PE". After an Opus and a Fable analysis on his word he picked at 19:55 "A. Always 5 m/s, farther while the ship can reach":

1. Pushes of up to 5 m/s in total never stop a route. Beyond that it goes on while the ship can reach the station by changing its last coast by at most 100 m/s (12-24 11:15).
   Farther off it waits, says how far off the station is and how far the ship can follow, and goes on by itself.
2. Pushes count together from the recorded flight on, and opposite pushes cancel. What the recorded flight itself did does not count (as above). So small steps never add up to a free move.
3. Where the station is on its orbit does not matter; the launch waits for the right moment, as now.
4. In slow orbits the numbers shrink with the station's speed: 5% of it for the push, 10% for the reach. At Gilly (20 m/s) that is 1 m/s and 2 m/s.
5. Loops use the same limit: within it they dock with the real station, beyond it with a ghost of it, and never stop.
6. Following costs no extra fuel, like every aimed coast today.

What the ship has to change to meet a station that was pushed or raised in a 100 km orbit round Kerbin, at both ends of its last coast together. These are the numbers of the
game's own `StationApproachCoast` (`SimulatorPushTests` holds the simulator to them; not flown). An earlier table here counted the arrival against the speed the station had before;
it is slower when it is higher, so following costs less:

| The station was | Coast of 15 minutes | 5 minutes | 2 minutes |
|---|---|---|---|
| pushed by 1 m/s (1.2 km off) | 5 m/s | 10 m/s | 22 m/s |
| pushed by 5 m/s (6.3 km off) | 27 | 51 | 109, too much: slides |
| raised by 20 km | 87 | 157, too much | too much |
| raised by 100 km | 498, too much | too much | too much |

So the reach there is 23 km with a coast of 15 minutes, 13 km with 5 minutes, and with less the 6 km of the 5 m/s: it covers a station that sinks between two boosts, not one raised from 100 to 300 km on purpose, which needs a new recorded delivery.
Why both numbers: the reach alone would stop a ship with a short last coast after the very push he wants to allow; 5 m/s alone would stop a route whose ship could reach the station.
Not taken: 5 m/s and no more; the reach alone, with 2 m/s for ships without a coast (Fable); a limit in AP and PE (100 x 120 km turned by half a lap has the same numbers and stands 20 km away,
and high up one docking passes 5 km); a limit from the fuel the ship had left (a tug would lose its route over any bump, a tanker could go anywhere); a button that accepts the new orbit
(a station could wander to Minmus in small steps with a flight recorded to low orbit behind it).

As built, the push (`StationOrbitMatch.ReachOfAPush`): the game cannot see a push, only the orbit the station is on. It takes a station as in place while it passes the recorded place within what the largest allowed
push can do there: about 6 km and 15 m/s in a 100 km orbit round Kerbin (three times the push, on the far side of the orbit). Which way the push went and where on the orbit does not matter. The launch waits for the pushed
station's own laps, a docked stay lasts as many of its laps as the flight needs, and the limits of a turned launch grow by what the push did (`DriftOf`), so a pushed station is met as often as before. A pushed station gains or
loses time on every lap (about 25 s in low Kerbin orbit for 5 m/s), so after a long stay it is far along its orbit when the ship leaves. A flight between several stations and a tour of moons waits docked that much longer or shorter.
Launches between planets and to a moon time one dock of each stay, and nothing at the undock. The ship docks and undocks with the real station all the same, loops too (until 2026-12-31 a loop flew such a flight to the station as recorded, whole),
and gets back to its own path in the time it has (below). Measured on 165 computed flights, loops and routes, over six launches each, pushed ahead and back by 5 m/s: none stops, and 628 of 640 cases dock, undock and fly on within 5 m (todo PUSHED-STATION-LONG-STAYS).
A tour turns with its station. Where it can be timed to the station as recorded but no turn brings it to the pushed one, a loop flies to the station as recorded, whole (`IsATourByItsRecordedStations`, built 2026-12-31).

As built, farther than a push (`StationReach`, read once when the launches are worked out, so the answer does not flicker):

- The game takes the last coast before the dock from the recording and asks what it would cost to end it at the station of now, at both ends together. While that is at most 100 m/s (10% of the station's speed if less, scaled in a
  larger system as in G9) the station is followed. Every station the flight meets has a reach of its own, and one it comes back to has one at each dock: out of reach at either, a route holds. A flight with no such coast, or one flown without time warp, follows as far as 5 m/s go.
- Every dock of a flight gets its aimed coast, a later one too, and so does a dock back at a station the ship was at before.
- **The slide.** Where no coast reaches the station the ship goes over to it in the last 5 minutes, at 30 m/s at most, so for more than some 5 km it starts earlier. Where less time is left since the ship's last burn or dock it
  is faster. The slide follows the planet round and never cuts through it. Launches to another planet and flights whose times are searched for, where no coast is aimed at the station, slide the same way
  before every dock (built 2027-01-01, `StationArriveSlide`; before, the ship closed what was left in the last minute), and the slide begins in an earlier recording of the ship where its last burn comes too late. A station on a stretched orbit is not only elsewhere than recorded, it also goes at another speed: the ship takes that up in the last 10 minutes before the meeting, on top of the 30 m/s. It begins no slide while it is still on its way out from the station before, and where the station is much lower now it stays above the planet's air and comes down beside it. After an undock the ship goes back to its own path the same way, unless its first coast leads there. A burn does not
  end that (built 2026-12-31): the ship slides on until it waits, something leaves it or is beside it, or it comes down to a quarter of the station's height, 20 km at most. From there it flies its own path, so it lands where it was recorded to.
- **It waits before it is back** (built 2026-12-31, `StationLeaveCoast.TryWaitAside`). A ship that starts to circle before it could be back on its own path does not hurry there, unless it would circle too low. It stays as far beside its planned orbit as the
  station was, on an orbit as long as that one, and goes back after the wait. One that is only a little way off, still beside its station when it starts to circle, moves over during the wait (`BesideStationPaths.AsideAtWait`).
- **It keeps its way round** (built 2026-12-31, `StationApproachCoast.WayRound`). Where the station stands about half a lap from its recorded place the shorter way round changes sides during the slide. The ship goes on the way it began, for however many laps the station gains.
- **A ship on its way when its station is pushed** (built 2026-12-30, loops and routes). It keeps its launch and its docks. Where its path is another one by the station's new orbit, it goes over from where it is, bit by bit
  round the body it circles, in 5 minutes or longer at 30 m/s at most, and is on the new path before its next burn or dock; with less than 10 s left it is there at once (`PathCrossOver`). A ship that waits on its way (for days at the edge of another planet's reach, or for its landing place) goes over along its orbit while it waits (where it waits for whole laps in the middle of a coast it keeps beside its new path until then, and goes over after); in its
  last minutes before a dock it is drawn from the station itself, and nothing has to change. When the launches themselves change
  (the station's lap is longer or shorter now, or a launch between planets moves by more than a minute while the ship is still at the planet it leaves) the ship finishes the run as it left, and the next ship leaves by the new orbit. So does each ship of a route that has several, and one that would otherwise come to its last dock a lap later (2027-01-01). Its cargo is handed over when that ship docks (2027-01-02). That holds too when the push changes how many ships
  the flight has under way at once (2027-01-02; a flight that waits docked for a moon before it leaves for another planet): it never gets fewer than it had until it is switched on again, and when it needs more, those under way fly on and every window still gets one ship.
  A launch the push would put into the past leaves when it was announced, on a supply route; a loop leaves that one out. A docked ship stays at the real station and leaves
  from there. Between planets and on a tour, where no coast is aimed again on the way, a looped ship docks with a ghost of a station that is more than 50 km from its place when the ship leaves it.
- **A save keeps the ships on their way** (built 2026-12-30): the orbits of the stations by which each one was timed, the launches that were announced, and how far it has gone over to a new path. So a load
  or a trip to the main menu finds them where they were. After a load of an earlier save the clock is behind theirs, and none is taken up.
- A pushed orbit is a little stretched and tilted. The rules for a round, level orbit (2% and 2 degrees, `LowOrbitWait`) allow for that much more, or a route to two stations round Duna would miss the second.
- The paused message says how far off the station is, how far the ship can follow it and which orbit the route expects it on: "(57 km off, the ship can
  follow it up to 13 km; expected orbit Ap 152.1 km, Pe 148.9 km, inclination 0.1 deg)". The route's hover and its details say the same and the orbit it is on
  now (owner, 2027-01-01: "a clear message about why and what the expected orbit parameters are for that route"). The LAN and the argument of periapsis are
  named where a wrong one could hold the route.
- Lanes LSD-3, LSD-5 and LSD-6 move their station by 60 km: a ship with a long coast reaches the 20 km they used before.

For the build (found in the code and the committed recordings, 12-24): the station's last recorded orbit equals its orbit in the save in every recording that
could be matched. "The recordings" are those of the flight that the route or loop repeats: a later Fly adds pieces to the same tree, and those are the
player's own pushes. When the undock is recorded and the station gets no piece of its own after it, the last orbit of the docked pair counts, and the 2% share of G8
is left out, because the push of the undock is not in that orbit. A station with no crew and no command part gets no recorded undock in the ship's recording: what follows in that
recording is the ship's own flight home, so such a station is judged by the orbit it had at the dock. (Since 1.0.7 the half left behind has a short recording of
its own, for the replay only: loops and routes read the flight without it, `RecordingTree.WithoutUndockedHalves`.) The coast had to be fitted first: a slide from the recorded path to the live station
between 2,300 m and 200 m is about 37 m/s for 500 m, and about 940 m/s for a push of 10 m/s in low orbit (up to 12.5 km off).
On the ground the limit is 100 m, the one he gave for a base that takes over from a lost one (12-13), and the place is read the same way: where the recorded flight leaves
the base, a drive while docked or of its own in that flight included. BUILT 2026-12-28 for routes, for a stop's base and the base a route starts at (`RouteBasePlace.cs`,
`RouteBaseGate.cs`); before that only stations in orbit were checked, and a base that was driven away still got its cargo while the ship docked at the empty spot. A
base in a recording from before 2026-09, known by the number of its craft file alone, is not checked: that number may belong to a later launch of the same craft.
In all 23 recorded docks in orbit whose station is in the save, the station nobody touched is still on the orbit it was left on (`StationLeftOrbitTests`).

Worked out from that, case by case:

| Case | Loop | Route |
|---|---|---|
| Nobody touched the station since the recording | Leaves when the real one is in place, docks with it, undocks and flies on to its end | Leaves when the real one is in place |
| The player drove a base on the ground more than 100 m from its place | Goes on where the recording was flown | Holds, and goes on by itself when the base is back within 100 m |
| The player flew the station on, from the tip of its recording | Goes on with a ghost of the station, and shows the flight to its end, the way home too | Holds: the cargo would arrive where no station is |
| The station was refuelled, extended or docked to a bigger ship, on the same orbit | Docks with the real one | Docks at the same part, on the bigger ship, and fills what it has now |
| The station was destroyed or recovered | Goes on with the ghost | Stops there: no new target in orbit; on the ground a base within 100 m takes over |
| The station is moved while a ship is on its way | Within the limit it goes over to its new path and docks with the real one; beyond it flies on, to the ghost | The same within the limit; beyond it this run holds |
| After a rewind to before the station's recording ends | The station is a ghost in the world as well. The loop starts again after its own flight has ended (09-24) | Holds until the station is real again, because until then nothing can take cargo |
| Two stations, one moved and one not | The real one is timed, the other is a ghost | Holds |
| Two real stations that never line up | The closest launch of 20 years, with the first one in place (12-24 11:15) | Turn, wait docked or circle, else the same (section 3) |
| A mission that a route repeats | It is the route's ship, so the route's rules count | |

In the sections below, what a loop does about a station (wait, line up, leave the real one) counts only while the real one is in place. What this replaces:
the loop that stops while its station is moved or gone, with its message (12-10 and 12-12).

**Today** (BUILT 2026-12-24): a loop times its launches to the real station and docks with it. For loops and routes, the coast before the dock is aimed for each launch
at the place its station has then, so the ship arrives on time and where the station is. While docked, the ship stands on the real station's port, where that is now, in the flight view
(a flight with no recorded place there stays hidden while docked), and it leaves from there. While the station is moved or gone the loop keeps its launches, timed by the station's recorded
orbit, and docks at the recorded place; nothing stops and there is no message. No loop draws a ghost of a station from another mission before the dock; only the
docked pair is in the recording of the ship. Routes do what the table says, and no ship leaves for a full station.

## One general rule (2026-12-24)

Worked out from the decided lines in this file, on the real orbits of the stock planets and of Outer Planets Mod, so that no case needs a rule of its own.
Decided on 12-24: any part of a lap in a round, level orbit (10:57), a weak pass is left out (10:58), the flight time of G7 (11:04), when ships overlap (above),
no fixed limit on waiting for a landing place (11:14), and "yes" (11:15) to the small rules he was asked: 20 ships, 100 m/s, 30 years, two stations that never line
up, and the way out that is turned instead of waiting at the edge. The lines that still say "proposed" follow from these, but he has not been asked about each.

**Coasting paths may be made anew.** Owner, 12-24 11:11: "yes, placement of recordings on on-rails trajectories can be dynamic to generate the correct loop / route".
So the recorded parts (launch, burns, passes, docks, landings) keep their shape, and where and when they sit on the coasting paths between them is
worked out for each launch. G2 to G5 are how.

A flight is a row of **places** (launch ground, dock, flown orbit, pass, landing) joined by **ways**. A way keeps its shape and
is turned as a whole, or it is an arc round the Sun or a planet that is aimed anew. Every place hangs on a **clock**:

| Place | Clock |
|---|---|
| Ground | The day of its body |
| Moon, planet | Its own lap |
| Station, ship round the Sun | Its own lap. In a loop none when the real one is moved or gone: then it is a ghost of the same flight (12-24 11:16) |
| A station in a tilted or stretched orbit | Its lap, and a direction that stays fixed among the stars |
| A tilted or stretched orbit that the ship itself flew | That fixed direction, but only when the ways on both sides of it have a clock |
| A round, level orbit that the ship flew | None: it looks the same from every side, so the ship may leave it at any point (decided 12-24 10:57) |
| Two ships of the same mission | None while they are together. While they are apart, the lap of the one that waits: a lander's stay keeps the part of a lap that brings its mother ship back over it |
| A pass that bent the path by less than 5 degrees | None: it is left out (decided 12-24 10:58) |
| Empty space, a target that is gone, something the flight itself moved elsewhere (an asteroid it caught) | None |
| A ship or a kerbal that came with the flight and is met again (built for loops 2026-12-27) | None: it flies along at every launch |
| A rescue ship the crew boarded and brought down, built the same way (read from the line on what the flight moved, not asked) | None; while it is still in orbit, its lap |

- **G1. One clock in a way: it fits at any time.** The way is turned to where its place is now.
- **G2. Two clocks: it fits once per beat**, 1 / |1/T1 - 1/T2|, with the direction of each counted, or sooner by one of the ways in
  G3. A transfer window is the same thing. Two clocks of equal length (two moons on one orbit, a station that stays over its launch
  site) always fit: leave at once.
- **G3. What does not fit by itself is made to fit** with the one of these that arrives first, on a tie the earlier line:
  1. time at a stop, or in an orbit that was flown: any part of a lap in a round, level one, whole laps in any other. From a tilted orbit
     it waits until the landing place is under the way down, within a margin and without a limit in days (12-24 11:14);
  2. circling beside a station (routes only, up to 2% extra fuel);
  3. aim: an arc that takes a little longer or shorter (up to 5% between a planet and its own moon);
  4. one burn on the way, for a tilt;
  5. only when lines 1 to 4 cannot do it: the recorded way in, or out, turned at the edge of a planet's space. The corner is hidden there. Leaving, it is at
     most 90 degrees, and the launch moves some days where it would be more. In a flight that passes a body on the way it is at most 10
     degrees, with speeds that differ by at most 1,000 m/s ("Rare alignments", line 4);
  6. the best launch of the next 20 years, or 30 years where the two bodies have a window less often than every 20 years (12-24 11:15).
- **G4. For each window the path of G7 is taken. Of these launches, and of all others that work, the one that arrives first is
  flown**, on a tie the one with the least fuel, then the fewest laps, then the latest start, so that no ship waits for nothing.
- **G5. A place cannot be turned away from, ground and directions can.** Aiming at the place of a moon or a station has no limit.
  Aiming for a landing place, a launch site, or the direction of a tilted or stretched orbit may cost 100 m/s (12-24 11:15); above that the
  recorded way is turned into it.
- **G6. At most 20 ships of one flight are under way** (12-24 11:15), as loops have it in the game today. Beyond that every second or third window is flown. Only
  trips from one planet to another overlap at all, for loops too.
- **G7. The flight time stays near the recorded one** (decided 12-24 11:04). Of each window the cheapest path is taken that takes within 20% of the flown time.
  It may cost as much more than the cheapest path of its window as the recorded flight did, and always 10% of the trip; when it would cost
  more, the path nearest to the flown time that stays within that. Where no path of the window stays within that, it is the cheapest within 20% of the flown time again:
  a price that cannot be kept is no reason to leave the flown time too (a long trip that starts again soon after it ends has only days to leave in; follows from the rule, 12-24).
  Such a window can cost clearly more than a path that is further off the flown time would (up to about half more, 2,900 m/s in place of 2,000 in a tight case from Dres to Eeloo).
  Only where none of those can be flown at all may the time be further off. On top of that a ship that lands comes up to one
  day of the target later, so that its place is under it, and one that goes on to a moon up to one lap of the moon later. So a flight that was fast on purpose stays fast, and a normal one flies the cheapest path or one close to it.
  Where the cheapest of these paths comes in on a side the recorded way in cannot be turned to, the ship takes the cheapest that comes in on
  the right one, within the same time and price (a flight from a small tilted planet to Kerbin; the stock planets hardly need it).
  The same for a landing on a planet that turns too slowly to wait for (Moho): its way in stands over its landing place, so the side
  is fixed by the time of arrival, and a path that comes in there is taken where one is within that time and price
  (follows from the sentence before; built 2026-12-25, to be confirmed by the owner, see "A turned way in").
  Not for a flight that passes another planet on the way: there the first clean launch decides (Rare alignments, lines 2 and 4).
  It counts for the way out and the way home of one recording, each by itself. (Follows from the rules, 12-24.)
  When no pair of paths of a window gives both ways within 20%, the nearest one that is clean flies; the loop does not wait for another window.
  (Follows from the rules, 12-24. Today looked for in steps: within 20%, then 30%, then 45% of the flown time, the first clean one of the step.)
  BUILT 2026-12-24 for loops and routes that start on the ground of a planet or in an orbit round it (section 8 names what does not have it yet).
- **G8. No rule names a body.** It asks for its day, its lap, its size and what it goes round. Two limits in m/s are also a
  share, and the smaller one counts, because a small moon needs that: aiming (100 m/s, or 10% of the trip) and when a station counts as
  moved (pushed by 5 m/s, or by 5% of its speed; until 12-29 2 m/s or 2%). The 2% for circling and for the sideways move to a tilted station has no limit in m/s.
- **G9. Limits that are speeds grow with the home planet** (12-28 14:30, card, "Yes, one rule for all three"). Round a larger planet every speed is
  higher, so 100 m/s buys less there. Three limits are taken so many times as large as a low orbit round the home planet is faster than one round
  stock's Kerbin: the 100 m/s for aiming (G5, G8), the 700 m/s from which a burn between planets is kept (section 13) and the 1,000 m/s by which the speeds of
  a clean launch may differ ("Rare alignments", line 4). In JNSQ that is 1.63 times (163, 1,143 and 1,633 m/s), with stock's planets 2.5 times larger 1.58
  times. In stock, with Outer Planets Mod and round a home that is smaller or within 5% of the same speed nothing changes. Shares (2%, 10%, 20%), angles, laps, the 5 m/s from
  which a station counts as moved and the 100 m/s that tell flying beside a station round the Sun from passing it stay as they are, and years are those of the home planet. On the simulator since 2026-12-28 ("Stock 2.5 times
  larger", "JNSQ") and in the game (`SpeedLimits`). A loop that ran before the update flies the run under way with stock's numbers and has
  the grown ones from its next launch; no launch is skipped for it. One whose copies follow each other faster than one flight lasts shows them all on one
  path, so it keeps stock's numbers until it is switched on again. A supply route does as a loop: the ship under way ends its run as it left, the next one has
  the grown numbers, and no run is paid twice or lost. A route with several ships under way changes over launch by launch: each that has left ends its run as
  it left.

The simulator flies G1 to G7, and G9 for aiming. Only a ship that would wait more than 30 years for its window (Jool and Eeloo, Neidon and Plock) takes the cheapest path of those 30 years, which may be more than 20% off. Its orbits are round, so only a moon or a ground that has to be in place ever changes the flight time there. Not
shown: the shares of G8, tilted and stretched stations in whole routes, and the tanks of a destination.

Checked by a script that lists kinds of trip (start, end, bodies, orbits on the way, loop or route), not flights: all 27,198 have an
answer. On 13 of 15 sample trips the time between launches on the page is one beat within 2%, or a whole number of beats where
one ship at a time cannot use every one; the other two circle and come sooner.

What his answers of 12-24 replaced or narrowed:

| Decided before | Since 12-24 |
|---|---|
| Loops fly whole laps of a flown orbit, the rest at the edge (12-23 20:21) | Any part of a lap in a round, level orbit; the edge is never needed for it |
| A ground launch to a station does not circle (12-23 17:13 and 17:31) | Stays so. Only a station that is stretched, tilted, round a moon or hardly moves over the launch site uses the low orbit, when one was flown |
| Parsek never leaves a part out (design rule) | A pass that bent the path by less than 5 degrees is left out |
| The cheapest path of each window (12-23 20:36) | The cheapest one near the flown time (G7) |
| A trip longer than its window launches at every window (12-20) | Up to 20 ships under way |
| A loop stops while its station is moved or gone (12-10, 12-12) | It goes on with a ghost of the station (11:08, 11:16) |
| When two stations never line up only B is timed (12-23 19:15) | The closest launch of 20 years, with the real A (11:15, case 1) |
| At most 20 years, 30 for Eeloo (12-23 23:20 and 23:21) | 30 years for every pair with a window less often than every 20 years. In the stock system that is only Jool and Eeloo |
| When leaving, at the edge for at most 6 hours as the last resort (12-22 18:03, 12-23 20:21) | Never at the edge: "ideally waiting should be calculated before (launch window, loiter orbit)" (11:12). What the launch time and the low orbit cannot solve, a climb straight up from Moho, turns its way out, with a corner of at most 90 degrees (case 6) |
| A loop past the Mun waits beside Kerbin and jumps once (12-23 12:09) | It leaves up to 3.3 days earlier or later (11:13, section 12) |

**What is seen at the edge of a planet's space.** The orbits of the planets are tilted against each other, so also a perfectly
timed flight comes in from a little above or below, another angle in every window. Turning about the planet's axis cannot remove
it (and no other axis may be used: the path would leave its ground). So a hidden corner is normal, not Moho's exception:

| From Kerbin to | Corner on arrival, median and worst | Corner when leaving Kerbin |
|---|---|---|
| Duna | 0 and 3 degrees | 0 and 5 |
| Jool | 8 and 12 | 12 and 35 |
| Eeloo | 12 and 32 | 22 and 65 |
| Eve | 13 and 53 | 16 and 54 |
| Dres | 17 and 45 | 30 and 73 |
| Moho, landing directly | 84 and 176 | 10 and 42 |

**What happens to a flight that is already running.** Decided for routes (12-19): while its station is moved, the run holds and no
route ship is shown. A loop flies on, to a ghost of the station (12-24 11:16). Proposed: a ship under way keeps the plan it left with (built for
loops to a station round a moon: launch time and wait stay, and the ship flies to where the station would have been); when the station is back in
time, it docks. Proposed too: a station is found by the part that was docked to, also when it hangs on a bigger ship. When a save is loaded with other
planets, a flight whose bodies are missing or go round something else stops and says why; when only numbers differ, it is planned with the new ones.

## Where a wait goes

A trip works when everything it touches is in place at the same time: the ground or the station it leaves, the two
bodies, and the station or the ground it arrives at. When they do not fit together, the ship waits somewhere. This
section says where, for every situation below and for any new one. Each line says whether it is decided.

For loops and routes alike (12-23 21:04), the first one that is possible:

1. Turn the whole path, so that there is nothing to wait for (12-23 17:08, 17:13 and 19:15).
2. Wait docked at the stop before (12-20 14:43), or standing on the ground there. Also at another planet's station for the landing place, where no one turn fits both (built 2026-12-26, section 8).
3. Add or trim laps in an orbit that the recording has: at the body it leaves until the two bodies are in position, at the
   target until the station comes round (12-23 20:17 and 20:21). Before a landing from a level orbit less than one lap (12-23 23:15).
   A round, level orbit may be left at any point of a lap (12-24 10:57); in any other orbit loops fly whole laps. On a trip there and back
   or by way of another planet the orbit need not be level (follows from 12-24 10:57): what is flown after it is turned about the orbit's own axis, and the tilt leaves a
   small corner at the edge, inside the 10 degrees. Routes may also change the length of a lap, for up to 2% extra fuel.
4. Aim the new path between the planets, when the recording has no orbit at that end: it leaves or arrives when the ground
   there is in the right spot (12-23 20:23 and 20:29). The flown launch and landing keep their shape and are only turned.
5. For a landing without an orbit first, where aiming cannot do it (Moho, and windows where it costs too much): turn the
   recorded way in, from the edge of the target's space down to the ground, until it ends at its landing place. "Rotate the Moho SOI
   entry trajectory so it aims straight at the landing spot", "basically identical to how it was recorded, but rotated to
   align" (12-23 21:15). See "A turned way in" below.
6. Wait at the edge of the planet's space, as today (12-23 20:21): in loops for the rest of a lap in line 3 where the orbit is not round and level, and when leaving
   for windows where aiming costs too much, at most 6 hours (12-22 18:03). A real ship cannot stand still there, so this is only
   for what lines 1 to 5 cannot solve. When leaving it is no longer needed: the wait is worked out before the launch, and the rest is a turned
   way out (12-24 11:12 and 11:15).

A replay never gets an orbit that was not flown (12-23 19:11 and 20:44). The page still draws one at the start, or before a dock, where aiming cannot do it.

**A turned way in** (how line 5 works out). The path round the Sun is aimed at the point of the edge where the turned
way in begins, so the ship never waits, and does not jump while the corner is below about 90 degrees. What is left is a
corner at the edge: the ship comes from one direction and flies on in another. No fuel is charged for it. A separate
estimate for Moho (12-23, flat orbits, 23 windows, Moho's oval orbit included): the corner is 75 degrees in the median
window, from 2 to 176, and 38 degrees when the path may cost 300 m/s more than the cheapest one. A real ship would need
about 3,600 m/s for the median corner.

With a corner above about 90 degrees the ship would have to cross the planet's space first to reach the point where the
way in begins. Never draw that: "don't accept ones which go through the planet" (12-23 21:21). There the path round the
Sun ends where it meets the edge, and the icon jumps from there to the point where the turned way in begins: "teleport /
change the position of the icon to the acceptable place at SOI entry instead of doing the turn while keeping the
position" (12-23 21:22). At Moho the jump is 13,600 to 19,300 km, the size of its space. It is not a wait, and it is
only for a turned way in: a ship that leaves a planet still does not jump (12-22 18:03).

The owner on the list of all such jumps of the simulator's trips (12-26 12:14): "jumps at SOI transitions for cases where
we did not find a better solution are accepted". Of the first five launches of the 1,892 ways to fly them 140 jump, on 74
ways, each when it comes into a planet's space: at Moho 114, Eve 18, Duna 6 and Kerbin 2. The page names those launches.

**Today** (PR of 2026-12-24): built for landings on a planet, in loops and routes. The game also jumps where the path
to the turned way in would leave the planets' plane steeply, now and then with a corner below 90 degrees. Since 2026-12-25
a window takes a path from the side of the landing place where G7's time and price allow one: straight down to a Moho base
2 of the first 12 launches jump (it was 6), and on the recorded Moho flight 8 of 21 (it was 11). Such a window costs more
fuel than its cheapest path, within G7's price limit. To be confirmed by the owner, because "No fuel is spent" below was
said when every window flew its cheapest path; G7 came a day later. Moons are built (section 11); tilted orbits before the
landing and aiming at Duna are not.

**A landing past a moon of its planet** (built 2026-12-27, loops and routes, lanes V3S and V24W green; before, such a landing was drawn through the planet, up
to its centre, and the icon stepped back to the edge). Its way in is turned like any other, with the part at the moon in it:
the landing comes first and is exact on every launch, no path goes through the planet or the moon, and nothing jumps at the edge
beyond what is said above. The moon then:

- One that turns with its planet's ground (Ike): it comes round with the landing place, so it is met on every launch. Its stretched orbit
  still puts it up to about 0.4 of its space beside the path, and one small burn on the way to it and one on the way from it take that up: at
  most 102 m/s to it and 175 m/s from it on the flights checked. No launch is left out for a big burn, as in section 16. This is how it is
  built, not a ruling: G5 names 100 m/s for a landing place. In a loop, what the ship lets go after that moon (a relay, a stage) goes along on
  its new way (2026-12-28): they part at the recorded place and speed against each other, and each is back on its recorded path before it
  burns or comes down. Until then the ship had to be back on its path before it let anything go, and Ike was missed on some launches.
- One that goes round at its own pace (Mun, Minmus, Gilly): the ship arrives up to one lap of the moon later, on a turn at
  which both the landing place and the moon are in place. A launch that finds no such path is turned for the landing place
  alone, and the ship steps over to the moon at the edge of its space and back, as in the next case.
- Two or more moons on the way in, or a moon of a moon: turned for the landing place alone. The moons are where they are, and the part at a
  moon is drawn round the real one, so the icon steps there and back at the edge of its space: up to about 10 of its spaces at the
  Mun and 37 at Minmus (made-up flights), as before. Limit of the build.
- Laps between the moon and the landing are left out in whole days of the planet, so that both still fit: up to 10 laps stay (6 of
  328 on the recorded Duna flight, 3.6 days). For some lap counts they do not fit exactly: with 40 low laps of Duna the ship
  leaves Ike with a corner and a step of 70 m/s at every launch (made-up flight; 5 and 30 laps are clean). Limit of the build.
  Not from a round, level orbit: there the ship lands within one lap (12-23 23:15; built 2026-12-28). Laps are left out as the ground
  sees them: the ship is over the same place at both ends, so the moon, the ground and the ship stand to each other as recorded all
  the way, also past the Mun. The rest of the flight is turned back by what the ground turns in the time left out. No orbit
  is quite round and level, so the two ends are up to some kilometres apart; the next third of a lap is a coast aimed anew that takes
  this up, so nothing jumps. Where less than a sixth of a lap would be left for it, one lap more is flown. When another ship of the
  mission is in that orbit too, or past a moon when the orbit is stretched by more than 2% or that coast would cost more than 100 m/s (G9), laps stay as above.
- Another ship of the mission that is at the planet too, such as a probe or a stage let go on the way in, turns with the landing. They
  also do so when that ship names a recording its carrier has since flown on from, and when a stage let go flies out of the planet's space
  only after the end of the mission: it is then seen up to the edge of that space (2026-12-28; before,
  such a landing went through the planet).
- A take-off or a flight out of an orbit past a moon of the planet it leaves is section 12: it never goes through the planet.

So every window can be flown on its cheapest path. In the estimate above the ship comes from outside in 12 of the 23
windows and jumps in 11. No fuel is spent to make a corner smaller or to avoid a jump. Decided, 12-23 21:20: the path
changes there from the Sun's space to the planet's, "there's really no line which continues, so its easy to hide". The
page (from PR 3594 on) does the same and says so when a corner is above 90 degrees.

Edge cases, by what the recording shows at each end:

| The recording | As flown (loops) | Ideal (routes) |
|---|---|---|
| Leaves the ground, circles, then goes to another planet | Laps in that orbit, any part of a lap in a round, level one. Decided, 12-23 20:21 and 12-24 10:57. | Launches with its ground back in place, then laps in that orbit. Decided, 12-23 20:17 (examples 7 and 8). |
| Leaves the ground and goes directly to another planet | Same as routes. Decided, 12-23 20:29. | Leaves at the launch site's best moment near the window, at most 3 hours off, on a new path aimed for that. Decided, 12-23 20:23. |
| Leaves a station for another planet | Leaves the real station: waits docked for whole laps. Same as routes, without circling (12-23 21:04). | Circles beside the station. Decided, 12-23 20:21. |
| Leaves a moon for another planet | The moon has to be back in its place first. From Minmus decided, 12-22 18:03. | Same as loops (12-23 21:04). The simulator takes the cheapest path of each window that has the moon in place. |
| Arrives in orbit, then docks | Laps in that orbit, any part of a lap in a round, level one. Decided, 12-23 20:21 and 12-24 10:57. | Laps until the station comes round. Decided, 12-23 20:17. |
| Arrives in orbit, then lands | The same. | From a level orbit: lands within one lap (12-23 23:15, replaces the laps of 12-23 20:17). Once per lap the ship passes the point where its recorded way down begins, whatever the latitude of the place. Built 2026-12-28 for a landing on another planet that comes in from outside, loops too. A tilted orbit: laps until the landing place has turned under the ship. "Wait until we have correct alignment within a margin of error, don't set a "10 day" hard limit" (12-24 11:14). It is at most about one turn of the body: 56 Kerbin days at Moho, 42 at Pol, 25 at Bop, 10 at Tylo, 6 at the Mun. Margin, proposed: 5 degrees of the ground, as the game has for landings today, and the way down is turned by that rest so that it still ends on its place. |
| Arrives and lands directly, with no orbit | Same as routes. Decided, 12-23 20:29. | Aims the new path so that the ship arrives when the landing place has turned to the right spot (at Duna at most 9 hours earlier or later), and turns the recorded approach round the planet to match. No wait. Moho turns too slowly for it: there the recorded way in is turned to the landing place (line 5). Decided, 12-23 20:23 and 21:15. See "What aiming costs" below. |
| Lands on a body that always shows its planet the same side (Mun, Ike and all five moons of Jool; not Minmus and Gilly, which turn once in 11.2 and 7.8 hours) | Nothing to wait for on arrival: once the moon is in place, so is the landing place, also from another planet (Tylo). Bop and Pol swing by up to 27 and 20 degrees under Jool, because their orbits are stretched: there the way in is turned by that much (proposed). | The same. |
| Goes straight to a moon of another planet | Same as routes: the new path is aimed so that the moon is in place on arrival. Decided, 12-23 20:36. | The cheapest path of each window that has the moon in place, then laps until the station comes round. Decided, 12-23 20:36. |
| Goes to a moon of another planet, with an orbit round that planet on the way | Keeps that orbit, and waits there until the moon is in place, then flies on as recorded. The windows no longer depend on the moon. Decided, 12-23 20:36. | Keeps that orbit too, and circles there until the moon is in place. Decided, 12-23 20:44 (it replaces 20:36, when a route was to fly straight to the moon). A player who flies straight to Ike saves about 640 m/s against an orbit round Duna on the way (page's model, without air braking). |
| Passes other planets on the way (a slingshot) | See `fits-no-rule`. | The same as loops. Decided, 12-23 20:44. |
| Goes from one moon to another moon of the same planet | Aims a new path, as between planets. Decided, 12-23 21:05. | The same. Decided, 12-23 21:05. |
| Stays round one planet (its stations, its ground) | Never the edge: turn, or wait docked. | Never the edge: turn, wait docked, or circle. |
| Two ends that never fit within the search | The best launch of 20 years (12-23 23:20, "Rare alignments" line 4: "every trip"). | The same. |

**What aiming costs.** The planner thread's check with the real orbits (12-23, outside the game, 6 windows per planet, extra
m/s for moving the arrival by up to half a turn of the target, then for moving the launch by up to 3 hours too):

| Target | Arrival moved | Launch moved too |
|---|---|---|
| Duna | 0.1 | 0.3 |
| Eve | 1 to 3, one window 10 | 3, one window 27 |
| Dres | under 0.1, one window 97 | under 0.5, one window 3,800 |
| Jool, Eeloo | under 0.3 | under 0.5, one Jool window 39 |
| Moho | thousands | thousands |

So the planner has to check the cost at every window, and take a nearby path or fall back where it is high. Since
then checked (12-24, 22 to 30 windows per pair, for the cheapest path solved again for each date): the bad windows of Dres and Jool
do not come back, and outside Moho the worst case is 69 m/s. A moon of another planet in place costs at most 432 m/s, and 514 from
Tylo to Dres. Aiming handles one target clock: a landing place or a station, not a landing place and a moon together. In the
game since 2026-12-24 for a landing on a planet, loops and routes alike: the path
round the Sun is aimed for an arrival up to one day of the target later, never earlier, so that the landing keeps its
place on the loop's clock and no launch comes closer to the one before it. The limit is 100 m/s of extra fuel at each
window; above it the recorded way in is turned to its place (line 5). A moon and a station are met the same way, up to one lap later (12-24); a flight to several moons waits at the edge only when arriving later costs too much (section 11).

The page (from PR 3594 on) has loiter orbit switches on every stop ("Loiter orbit" or "No loiter orbit", owner 12-23 22:33): on arrival, before leaving,
and on the last trip round the planet on the way to its moon. They say what the recorded flight did. A grey switch cannot be changed on that route.
On the page, an aimed path between two planets or two moons may cost at most 100 m/s more than the path with the orbits, or the orbit
is flown after all, and a landing turns its way in; round one planet the limit is the 2%. Decided, 12-24 11:15.

## 1. `ground-to-orbit`: from the ground to an orbit, no station

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits for whole turns of the planet, so the launch site is back in place. | Same. |
| **Decided** | Takeoff stays exactly on its recorded ground (general rule). | Ground start and end points stay exact in every replay (12-23 17:10). |

## 2. `ground-to-station`: from the ground to a station round the same body

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Same as routes, also with a stop on the ground on the way (BUILT 2026-12-24, no lane flown yet). Docks at the real station, also at one of the same flight; when that one is gone or moved, at the recorded one, on the same launches. Docked, only the real station is drawn; after its undock the ship is drawn again, as on a route. On to a second station: see `next-station`. A flight that leaves the body waits for a day when the station is back at its recorded place, with up to 10 laps added in the parking orbit. | Launches whenever the station passes over the launch site, with the whole flight turned. No extra fuel. On to a second station: see `next-station`. The old windows stay for a stop on the ground on the way, or a flight that leaves the body. A flight that went by a low, round, level orbit to a station that seldom passes the launch site (high, stretched or tilted) waits in that orbit, for less than a lap, until the station is in place, loops too (BUILT 2026-12-24, no lane flown yet, todo LONGER-LOW-ORBIT): a launch every 1.7 to 2.4 hours instead of every 6 to 33. It does so only where it arrives sooner that way, by more than a lap. |
| **Decided** | Same as routes (12-23 21:04). With a ghost station it can leave at any time, turned with its launch ground (12-24 11:16). Not built. | Launches whenever the station passes over the launch site, with the whole flight turned. No circling (12-23 17:13 and 17:31), confirmed on the simulator (12-23 19:17, and as example 1 at 19:59). Built. The flown path stays, also a wasteful one: the coast to the station is repeated as recorded (12-23 21:05). |
| **Open** | Same. | A tilted station: how far the ship may be moved sideways. Today it is 2% of the station's speed, about 16 km when it is low. Proposed: keep it. Three degrees instead gains little above a tilt of 6 degrees (at 2 degrees and 250 km: every 1.2 hours instead of 2.2). How far the station's way may be turned there: today a tenth of its speed, about 6 degrees, so that it is never met on the other side of its orbit, where it crosses the same point the other way. What that costs depends on where the ship meets the station: nothing up to a tilt of 2 degrees; from 3 degrees on every second launch when they meet over the equator (150 km, 5 degrees: every 7.9 hours instead of 3.9), none up to 10 degrees when they meet farthest north or south, about one in three in between. At 30 degrees one comes every 11.5 hours instead of 6.9. The launches left out at 5 degrees would dock with a step of 29 to 34 m, at 30 degrees 199 m. Proposed: keep it. With 2% here too the ship would turn less at the end, but at 5 degrees a launch comes every 8.6 hours instead of 3. |
| **Decided** | Same. | A station that hardly moves over the launch site (near 2,863 km), or in a tilted or stretched orbit: straight up, the launch fits every 16 years, once in days, every 1.5 to 128 days. When the flight circled in a low, round orbit on the way, the ship leaves that orbit at the moment that fits, so it can launch every 1.5 to 3.5 hours, or once a day for a tilted station (example 45). Follows from 12-24 10:57. A flight that went straight up keeps its launch. Built. |

A flight from the ground to another place on the ground of the same body leaves at once and flies as
recorded, confirmed on the simulator (example 2, 12-23 19:59).

## 3. `station-to-station`: from Station A to Station B round one body

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits until A and B stand to each other as in the flight, once per beat of the two, then flies the path turned by the angle A has gone round since: from the real A to the real B (BUILT 2026-12-25, no lane flown yet). Kerbin stations at 150 and 400 km: every 1.72 hours, before every 53 on the average; from 400 down to 120 km: every 1.46, before 72; at 100 and 150 km, whose beat is long: every 5.53. A station ahead of or behind its recorded place changes nothing about that. What it flies after its last undock is turned with the station it then leaves; from a tilted or stretched one it undocks when that takes it along, less than one lap of it later. Stations that are tilted or stretched fit a turned path at a few places alone (a level A and a B tilted 3 degrees: every 5.3 hours): where that comes more rarely than waiting would (for that first pair when both are tilted by 1.5 degrees or more), and when a ship of the flight is on the ground or in the air, the loop waits as before until both are back at their recorded places, and flies as recorded (BUILT 2026-12-24, no lane flown yet). When they can take more than 20 Kerbin years to line up: the first line-up of the next 20 years, else the closest launch of them, with the real A in place. When the player moved A or B, or lost it, the loop goes on at the same launches, to the recorded place of that station, drawn with recorded ghosts there. A flight that begins in space, docks with A and flies on to B, as one does whose rows the player left alone, is timed the same: it docks with the real A first, and nothing the recording has of A or of the docked pair is drawn beside the real one. From a base it leaves whenever B passes, with the flight turned. An interval the player set shorter than the flight asks for ships side by side: such a loop is timed as before (no station when both come from other missions). It stays docked at B some seconds more or less than recorded, at most one lap of B more, so that it leaves where B was when it left in the recording (BUILT 2026-12-25, lane FFL-44 not flown yet). With a landing on the way (BUILT 2026-12-24, lane FFL-41 green; same for routes): leaves whenever A passes over the recorded ground, about once a lap, lands on its place, and waits in its low orbit after the climb, for less than the time until A comes by again, until B is in place. To a tilted or stretched B, or with no round, level orbit after the climb, it waits that long on the ground instead: about one launch per turn of the ground for a B tilted 20 degrees. To the ground, or a base on it, and back to the same station (BUILT 2026-12-25, same for routes, lane FFL-43 not flown yet): leaves whenever the station passes over the recorded ground, and nothing waits. Down to a base, with no station after it: see `orbit-to-landing`. | Leaves the real A, then circles until B is in place. At most 2% extra speed. In loops and routes the ship flies beside the real A after the undock and is on its own path about 100 seconds later, without a step (BUILT 2026-12-24). |
| **Decided** | Wait until A and B line up as in the flight, then turn the flown path. The ship leaves the real A and docks at the real B, no circling (12-23 19:15). Built. With a ghost for one of them only the other is timed, with two ghosts it can leave at any time (12-24 11:16). Not built. | Circle until B is in place, up to 2% extra fuel, for every such route (12-23 11:31). Built. |
| **Decided** | Same. | When they never line up within 20 years (about 1 pair in 2,000, or heights within 5 m of each other): the closest launch of those years, with the real A in place (12-24 11:15, replaces "only B is timed" of 12-23 19:15). Built for loops 2026-12-24. |
| **Decided** | | A gives by the cargo: every kind that was taken there must be there, stored parts too, tank or not. Only the extra fuel of the circling is left out when A has no tank for it (12-24 11:09). Built. |
| **Open** | | From the station the run starts at: turn the whole path and wait docked where that docks sooner than circling (examples 10, 11, 26 and 27: 1.4 instead of 1.9 hours, 2.8 for 3.0, 1.6 for 2.8, 3.5 for 5.2, for less fuel). Follows from line 1 of "Where a wait goes". After a dock it is decided (12-27, section 4). |

## 4. `next-station`: on to a third station, or back to A, round the same body

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | On a path turned with A (`station-to-station`): waits docked at B until C stands where the flight, turned with B, ends, less than one beat of B and C, and so on at every station after it (after a stay of more than a lap: counted from one lap on, `long-wait`), also back to A (BUILT 2026-12-25, no lane flown yet; stations at 150, 400 and 900 km: a launch every 3.2 hours, before 57; at 150, 250 and 500 km: every 3.52). Where A and B are waited for at their recorded places, also on the closest launch of a pair that never lines up: whole laps docked at B, and of the coast after it, until C is in place, then docks with the real C (BUILT 2026-12-24, no lane flown yet). When those waits do not bring C on the next launch, the loop leaves later, on the launch whose flight is over soonest with C, and every station after it, met too: of the next 2,048 line-ups of A and B, at most 20 Kerbin years (BUILT 2026-12-25). Every station after C is waited for the same way, docked at the one before it, and so is a way back to A or to any station the flight was at. When the ship stops on the ground first it waits there until the station it goes up to passes over as it did, after a wait in its last orbit for the landing place, and goes on turned with that station (BUILT 2026-12-31, 1.0.7, lane FFL-174 green; loops and routes; on about 125 made-up loops and as many routes one launch every 2 to 2.5 days in the middle, at most 9.8 but for two loops, before that docks missed by up to 2,370 km). As recorded when none of those launches brings the station, and when the ship goes to another body first. When C is gone or moved the waits stay, to its recorded place. A flight from the ground over A to B and on, or back to A, is turned with the station it leaves at each dock too, or keeps the turn it launched with and waits docked at A until B is back at its place on that path: whichever launches more often, counted over twelve launches by the orbits the stations were recorded on, so that a push never changes the way it is timed (BUILT 2026-12-31, 1.0.7, lanes FFL-44, FFL-171 and FFL-175 green; loops and routes; from the ground to 150 and 400 km a loop leaves every 2.4 hours, before 5.2, a route every 1.8, before 2.9). The stay before the next station may be a hundredth shorter than recorded, at most 10 seconds, so that a slight tilt does not cost a whole beat. One that comes down on the ground after its last station, wherever it began, waits once more, in its last orbit, until its landing place is back (section 5, BUILT 2026-12-30, 1.0.7). | Waits docked, or circles, until the next station is in place: at the first station a run meets, whether it started on the ground or at a station. At every station after that it waits docked, or some more laps on the way, until the next one is in place, also on the way back to a station it was at (BUILT 2026-12-24; three stations LSD-18 and there and back LSD-14 green 2026-12-25, a fourth station not flown). From the first dock on the path is turned with the station the ship leaves instead, as in loops, on each launch where that ends the run sooner than whole laps or circling and keeps the ship docked no longer: it then leaves with the first pass of the next station from 10 seconds after the dock on (BUILT 2026-12-27, lane FFL-141 green; a launch every 11.0 hours instead of 20.1 between three stations of Zore, 4.5 for 5.6 after a long stay round Slate, 4.3 for 5.1 between 150, 400 and 900 km over Kerbin). A run from the ground over two or more stations is turned at each dock on all its launches where that lets it leave more often, as a loop is (BUILT 2026-12-31, 1.0.7, lane FFL-175 not flown yet; made-up routes from the ground to A, B and back to A: every 2 days in the middle, before every 9). Not where another ship of the flight flies on beside the docked one. A route launch that cannot meet the first two stations is left out, and so is one from the ground on which a later station passes too far off (tilted orbits: a third station tilted by 10 degrees leaves about one launch every 3 days, by 60 degrees one a week). A later station that passes near enough but that no wait brings in is flown to as recorded on that launch. While any station of the run is gone or moved the route waits. When the run comes back to a station and there is nowhere to wait before that dock, the whole run is as recorded. On the way back to A it comes in beside the real A. |
| **Decided** | Same as routes, without circling (12-23 21:04). Built. | Waits docked at B until C is in place (12-20 14:43). "Turn the path at each dock" (card, 12-27 11:39): the path on from a station in orbit is turned with it, for shorter stops, "rarely 10 seconds"; circling to save time stays. Built. |
| **Open** | | Turn the path also on a launch where that ends the run sooner but keeps the ship docked longer than circling does now. Such a route would launch up to 1.4 times as often, with stops 0.2 to 1.2 hours longer on the average. |

## 5. `orbit-to-landing`: from an orbit to a landing on the same body

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | From a station down to the ground, to a base or a landing place, or to one base after the other, with no station after it (BUILT 2026-12-25, lane FFL-103 green): leaves whenever the station passes over the recorded ground as it did, about once a lap, flies the whole path over that ground, and nothing waits. A loop leaves out the time docked at its last base but for ten seconds. Mun station at 20 km to a base: every 0.72 hours, before every 418 days. A station that is tilted or stretched is left only when it passes near enough to the recorded place in nearly the recorded direction; where that comes more rarely than waiting would, or hardly ever (more than 20 Kerbin years apart: a station that stands still over the ground), it waits as below. A route holds while the station is moved or gone, a loop goes on at the same launches with a ghost of it. A looped flight that begins free in a level orbit (up to 2 degrees tilt) and lands: it begins whole laps later in its recording, so that at most one lap is left, and comes down on the first pass, on its recorded place (BUILT 2026-12-27, not flown yet; until then it circled 2 to 2.7 laps first). A ship leaves once per turn of the body, as before, in every scene. Only where the flight lasted more than 20 turns, so that one ship left every second turn or less often (at most 20 are under way), does it leave more often now, and there are fewer ships under way wherever the flight lasted longer than a turn. At the update every ship under way flies on with its old laps, and none starts on them again. Laps in which something parts, burns or is met again stay, and so does every lap of a tilted orbit or of one before another orbit. No route begins like that. From any other orbit: waits for whole turns of the body, with the station it leaves also back near its recorded place (when the undock is in the replayed part; not flown yet). After added or left out laps it circles once more in its last orbit, less than one lap from a round level orbit, a few laps from a slightly stretched one (2.5 seen) and as long as it takes from a tilted one, up to about one turn of a slow body, and lands on its place (built 12-24, not flown yet). So does a looped flight that met two or more stations before, from the ground (BUILT 2026-12-30, 1.0.7, lane FFL-171 green; until then it came down 350 to 1,200 km beside its place), or docked at the first of them or in a low orbit at its start, on the path turned with them, also to a base (BUILT 2026-12-30, 1.0.7, lane FFL-172 green; until then it missed the second station by up to 1,900 km): the wait after the last station is as long as it takes, 40 turns of the body are looked through, and with no pass that fits in them it takes the nearest one, so the landing is exact and only the start of the way down steps. Where no coast within 100 m/s leads from the first fitting pass onto the way down, it circles for up to one more turn of the body, for a pass from which one does (BUILT 2026-12-31, 1.0.7, not flown yet; of 64 made-up loops 19 stepped 8 to 20 km there, now 2 by 12 km). The wait ends on a pass in the recorded direction, at most 5 degrees off. Without such an orbit or pass it flies only the recorded laps. With a dock in orbit after the landing it waits for the landing place in the same way, and then on the ground for the station (BUILT 2026-12-31, 1.0.7, section 4); from one station by the ground to another see `station-to-station`. A depot left in orbit simply flies on. A dropped stage that would come down beside its place is not drawn on that launch. | Same. A supply route that docks at one or more stations in orbit and ends at a base is timed to its stations first (section 4), and after the last one waits in its last orbit for the base in the same way (BUILT 2026-12-30, 1.0.7, lane FFL-173 green; until then it left once in 50 to 94 days or missed a station by up to 2,420 km). |
| **Decided** | Landing stays exactly on its recorded ground (general rule). | Landings stay exact (12-23 17:10 and 19:12). |
| **Open** | "Within one lap" (12-23 23:15) is true for low orbits. Exactly it is once per beat of the lap and the day: 2.9 laps at 2,000 km over Kerbin, 36 laps (35 days) at 2,800 km. That holds for a ship that arrives in its orbit at another time than recorded. One that begins there begins when the place is where it was, so it lands within one lap at every height. | The same. |

## 6. `planet-to-own-moon`: between a planet and its own moon

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | From the ground: leaves when the moon stands over the launch site as recorded, with the whole flight turned; to the Mun every 7 hours. A flight from orbit leaves at any time, or at each lap of the moon when the player set an interval shorter than the flight. To a moon on an oval orbit (Ike) the ship makes one burn on the way. To a station round the moon, and home from one: each time that station fits, once per lap of it; the ship waits the rest, less than a lap, in the low orbit it flew, or without one flies its coast up to 5% longer or shorter (below). A base on the ground is no station: it is timed as the ground it stands on (2026-12-24). Stations round the planet are timed too, at the start, at the end and, coming up from the ground, going down to it or between two visits to the moon, on the way (12-25). One station twice, on the way out and again on the way home, is met both times (2026-12-30; before, the second dock was up to 1,600 km beside it), also by a flight that began in an orbit and goes on to a second station. A longer flight that no single launch can have in place waits at each of its stops (section 7, 2026-12-31); one that this cannot time either launches as before and misses the first dock back (todo MOON-TURN). | Same, one ship at a time. |
| **Decided** | Same as routes, without circling (12-23 21:04). Built, stations included. | Turn the whole path to where the moon is now (12-23 17:08). A low, round orbit may be left at any point of the lap (12-24 10:57). The 2% rule holds here too (12-23 14:00). Confirmed on the simulator from the ground to a Mun station and a Mun base (examples 3 and 4, 12-23 19:59). Without a low orbit the coast takes up to 5% longer or shorter (12-24 10:57). Built, stations at both ends included. |

For Minmus see `planet-to-tilted-moon`.

**As built, with stations** (12-24). The end at the moon is fixed first; the end at the planet is brought to it. From the ground to a station
round the moon, launch site, moon and station have to fit at once, and one wait makes them fit: the
arrival is timed to the station, once per lap of it, and the path is turned to where the moon is then. The launch goes that much
earlier that the ship leaves its low orbit at the point which the turned path starts from. Until it leaves, everything is drawn over the ground it was flown over;
after it, everything is turned with the moon. The wait is less than one lap, costs no fuel, and is known before the launch.

- A station round the planet stands on an orbit that does not turn, so its end of the path is not turned at all. When the wait alone does not
  bring the ship to it in time, up to 8 more laps in the low orbit are tried, and the coast up to 5% longer or shorter.
- Home from the moon is the same the other way round: the wait is in the low orbit before the landing or the dock.
- A loop from a station round the planet to the moon and back to the same station is timed to that station twice, when it leaves and when
  it docks. A supply route does the same when it brings its cargo to a base on the moon and comes back to that station.
- When the station a ship is on its way to is moved, that ship flies on to the place it left for; the next launches go where the station is now.
  Built for loops (since 12-29 also when a push within the limit leaves the station in place but changes its lap, and with it the launches), and since 12-27 for routes between moons and between stations round one body (section 4), and since 12-29 for a route's ship between planets when the station it LEFT is moved. A station it is still to dock with at another planet it follows:
  the way there is aimed at that station until the dock, so the drawn ship goes over to the new way (since 12-30 without a step) and still docks with it when the cargo is delivered.
  A route's ship keeps the way it left on only until its next dock: docked it is at the real station, and leaves with it. It comes in at that real station, without a step, while that is up to
  50 km from the place it left for, which covers a nudge too small to hold the route; farther off it flies on to that place and is at the station from the dock on.
  A looped ship does the same since 2026-12-30 while the push is within the limit (point 5 of "The limit": it docks with the real station), except that farther off it docks with the ghost.
- A station round the moon on a tilted orbit (12-25): that orbit keeps its direction among the stars and does not turn with the path. So the part
  of the flight at the moon, with the dock, is turned about the orbit's own axis onto the station (G5), and the coasts there and back are aimed at where that part
  now begins and ends. Only on a launch where the turn about the pole alone would miss the station by more than the limits; those limits, the one of
  section 16 for the burn and the 44 degrees at the edge of the moon's space are as before. Example flights, hours between launches at a tilt of 0, 1, 3, 5, 10, 30
  and 60 degrees: launch site to a Mun station 10, 8 to 10, 8, 9, 8, 11 and 39 (before: 10, 32, 39, 67 and 133 up to 10 degrees); to a Minmus station 49 up to 10 degrees, then 65 and 140
  (before: 49, 79, 153, 299, 299). Up to 10 degrees the burn on the way is at most 50 m/s to Minmus, as on a level orbit, and 52 to the Mun. From some 30 degrees on the corner at the edge leaves launches out.
  Not for a flight that touches that moon's ground too (Open below).
- Without a low orbit only the coast changes, by at most 5% of its time and with a burn within the limit of section 16. It turns the
  path up to 20 degrees to its launch site, or brings it to its station some minutes sooner or later. A launch that neither fits is left out.
- Home from the moon straight to a station round the planet, with no low orbit before the dock (12-25): the path is turned with the moon to its end, and the
  ship docks where it then crosses the station's orbit, up to 5% of the coast sooner or later. A tilted orbit does not turn with the path, so what is flown round the
  planet is turned about that orbit's own axis onto the station, as round a moon. From a Mun station a ship leaves about when the last one has docked, every 1.6 to 1.7 Kerbin days
  (before: every 6.4, once per lap of the Mun, with the Mun about where it was); from a Minmus base every 12 to 14 (before: 50). From an Ike station every 6 hours (12-26: a moon on a stretched
  orbit brings the station's pass up to half a minute sooner or later, and the coast is made to last until it). At a station tilted by 10 degrees every 2.0 from the Mun, by 20 to 35 degrees every 3.2; from some 45 degrees on
  once per lap of the Mun, as before: from any other place of it the plane costs too much to change. From Minmus every 10 up to 20 degrees, 12.5 to 35 and 25 to 60. One that leaves
  Minmus into a high orbit and burns for home an hour later keeps that burn (2027-01-01, section 16): every 12 to 38 days, where it took 49 to 427. One that lets a stage go between
  the edge and that burn, or within some four hours after it, is aimed before the burn and leaves as rarely as it did (section 16). A flight that did more round the planet
  before the moon is not turned so: a ship that undocks from the station again then docks only on passes where the station is within 45 km of the turned path as it leaves, from where it is
  handed back to its own path without a jump (12-26: a station at 500 km). One that goes on to a second station
  of the planet after that (12-26) keeps the older way: once per lap of the Mun, docking with both. So does one that began docked at the station it comes back to
  (a loop since 12-31, lane FFL-193; before, it missed the second station).
- A flight that comes up to its station round the planet from the ground, or goes down from it (12-25: the launch site, a Kerbin station, a Mun station):
  the station has to stand over the recorded ground, which it does once per pass (every 40 minutes at 200 km over Kerbin). The arrival at the moon
  is fixed first, as always. Then the launch takes the last pass that leaves time for it, or up to 8 passes before that. The ship circles after the dock in the low orbit it flew
  until it stands at the point the turned path starts from, and the coast takes the rest, up to 5%. No fuel but a small burn on the way. Home is the same the other way round.
- A flight that docks with two stations round the planet on its way to the moon, or after its way home (12-25): the way between the two is flown when the
  second stands to the first as recorded, once each time the lower one gains a lap on the higher (every 2.5 hours at 150 and 300 km over Kerbin). The ship waits for that docked beside the
  first, in the low orbit flown there, and beside the second for the way to the moon to begin. From the ground it leaves on a pass of the first station over the launch site. No fuel but the small burn
  on the way. When the first station's orbit is tilted by over some 2 degrees or stretched, or its orbit seen from a tilted moon is (home from Minmus), the second one hardly ever stands to it as
  recorded once the path is turned. Home from the moon (12-31, lane FFL-195) the way between the two then keeps its recorded place: the ship goes round beside the first for whole laps of
  it until the second is where it was recorded, and the coast takes the last seconds. By the Mun it launches every 14 to 29 days (stations at 150 and 300 km, or 200 and 360), by Minmus every
  50; two stations whose laps nearly repeat (200 and 350 km) every 38 to 58, by Minmus 95 to 121, at times only after 160. A pair that would wait over 1,200 laps is timed by the first alone.
  On the way out (12-31, lane FFL-196) it is the same: the path from the first station to the second keeps its recorded place, and the ship goes round beside the first for whole laps
  of it, after a start docked there as after a climb from the ground. From the ground that climb is flown on a pass of the first station over the launch site, as always, so the ship
  meets it beside its recorded place and moves over to it during those laps. At the second station it waits for the way to the moon, docked and in low orbit: that way is turned by as much
  as the moon has moved on. It launches every 2 to 57 days; stations at 200 and 360 km at times after 134. A ship that has left the
  first station flies on as drawn when that station is moved after. Three stations round the planet on one way, and two at the same height, are not timed yet.
- A flight that meets a station round the moon and the moon's own ground (12-25). The Mun takes its ground along; Minmus and Gilly turn under the
  ship. There the station is met first, and the ship then goes round until the ground fits, or the other way round after a start on that ground: less than a lap from a level orbit,
  from a tilted or stretched one as long as it takes, as in `orbit-to-landing` (section 5): at most 5 degrees off the recorded
  direction. A launch that would wait longer than four turns of the moon is left out, from a level orbit too: a station that all but stands over one place would wait for years. When it flew no other orbit after the undock, it waits in the station's.
- A flight between a place on the planet's ground and one on the ground of such a moon, with no station in orbit (12-26: Eve and Gilly, home from a Minmus base).
  The arrival is timed to the moon's ground, which comes round to the ship's way in once in 8.5 hours at Gilly, and the planet's ground is waited for in the low orbit
  flown there, or met on a coast up to 5% longer or shorter. Where the ship flew a low orbit round the moon, that takes the moon's ground instead. From a round low orbit
  tilted by more than 2 degrees the ship leaves at its recorded place alone, once the planet has turned that back under the orbit: up to one turn of the planet, and at most
  5 degrees off the course flown, on a circle through both places, so that nothing steps. An Eve base sends a ship to a Gilly base every 36 hours (before: 827), back every 99 (595), and
  a Minmus base one to the launch site every 61 (128). Taken only where launches come at least a tenth more often than without the waits: from the launch site to a Minmus base all stays as flown.
- A flight from a moon to a station round its planet and back to that moon (12-25): the ship docks at each lap of the station, and each way is turned to where the
  moon is when the ship leaves it, or comes back. What is left of a lap is waited beside the station in the low orbit flown there, or each coast is flown up to 5% longer or shorter with a small
  burn. A moon's ground that turns under the ship (Minmus, Gilly) is waited for in the low orbit round the moon, after the launch and before the landing. With no such orbit the part of
  the flight at the moon turns with that ground, and the ship passes the edge of the moon's space at an angle; a launch where that is more than some 44 degrees is left out.
  From a base on Minmus a ship leaves every 12 to 50 days, from the Mun every 3 to 6: with no low orbit at the station, still once per lap of the moon, because the way there and the
  way back are not turned with the moon there yet. The same from a station round the moon, or back to one (12-25): the ship leaves when that station
  stands where the way begins, and docks on a pass of the one it comes back to. The waits are the same two, and one more small burn. A second station round the planet between the two visits is not timed yet: such a loop keeps the interval the player set.
- A flight that goes down from its station round the moon to a base or the ground and comes back to that station on the same visit (12-25) docks with it both times: all that is flown
  at the Mun is turned with it as one, so the station is there again without a timing of its own. At Minmus and Gilly the ground
  turns under the station: there the ship goes on round the moon beside its station until the ground is where it was recorded (up to some 10 hours at Minmus), flies down and back, and waits once more in its last level
  orbit there before it goes home. A flight from the station to the ground and straight home waits the same two times.
- Where a wait in a tilted or stretched orbit ends, the ship is a little beside its recorded place (up to 2% of the orbit's radius). It starts down from where it is: its braking burn moves along and the first
  coast after it is made anew (12-24 11:11), for less than 100 m/s (11:15), so it lands exactly (BUILT 2026-12-27, no lane flown yet). Without a coast before the ground it still steps.
- The low orbit has to be flown, round and level: no launch gets an orbit that was not flown. The one use of a tilted one is between two grounds (above).
- A dropped stage still in orbit goes round with the ship during the wait. One that comes down on the planet after the wait would miss its
  place, so it is not drawn on a launch that waits. A ship that was left in orbit goes on alone, without a wait.
- A second ship of the mission that lands on the planet later, or flies on beside the waiting one, keeps the old launches: only the moon back in place fits then.
- One ship at a time, for loops too: the next launch is the first fitting one after the flight has ended.

**Open** (found 12-25, not asked yet): two flights with a tilted station still launch seldom. 1. A station round a moon and then that moon's ground (launch site, Minmus station, Minmus base):
every 50 hours level, 79 at 1 degree, 153 at 2 and 3, 299 at 5 and more. The ground turns about the pole and the station does not, so the turn into the station's orbit would have to be taken back
in the low orbit before the landing. 2. A flight that starts at a station round the planet itself on an orbit tilted by more than some 2 degrees: there is no level low orbit to wait in at that end
(Kerbin station to Mun station, both tilted: 98 hours at 5 degrees; to a Minmus station 299).

## 7. `moon-to-moon`: between two moons of one planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Any number of moons of one planet, from its ground, an orbit round it or a moon: launches each time two of them (or the ground and one of them) stand to each other as recorded, with the whole path turned to where they are and one burn on the way to each moon that is not exactly there. One ship at a time (12-24). A base on a moon's ground is met exactly. After a flight from another planet: `planet-to-far-moon` (12-24). A loop meets its stations as a route does, and leaves as often. | Every station and base is met where it is: the part of the flight at a moon turns to where its station is, and the burns between the moons take up the difference, so a launch is offered only when all of them fit. From the planet's ground the rest is waited out in the low orbit it flew, less than one lap. To a station round the last moon of the flight the ship leaves when the moons and what is before them fit, and flies its coast to that moon up to 5% longer or shorter, until the station stands where it comes to it (12-26; the same 5% as between a planet and its moon, section 6): Laythe station to Tylo station every 4 days (before 34) and back every 5, Laythe to Vall and back every 5, Vall to Tylo and back every 10, Mun station to Minmus station and back every 11, Mun base to Minmus station every 15. Bop and Pol stations stay rare (every 240 to 330 days): their moons seldom come within reach. From a station to a base on another moon it is every 6 to 15 days. Where the two stations stand well to each other less often than every 60 days, a ship leaves at any time the turned parts and the burns fit, not only when a station passes the path as recorded (12-25: Hale station to Ovok station every 16 to 49 days, before 44 to 1,004). A station on a tilted orbit is met by turning the part of the flight there into its orbit (12-25, section 6); above 30 degrees or so launches get few. Two or three stations round one moon, or a station, that moon's ground and another station there, also with a station round the planet in the same flight, and a ship from the planet's ground by a station to a moon's tilted one: no launch has all of it in place, so the ship waits at each stop until the next one is there, docked, on the ground or in the low orbit it flew, and each part is turned with the station it leaves (`each-stop`, "Where a wait goes"; BUILT 2026-12-31, 1.0.7, lanes FFL-188, FFL-189 and FFL-192 green; until then such a flight left once in a year or more and passed up to 520 km beside its stations). To two Mun stations every 2 to 4 days, to two round Minmus every 9 to 14, by a Kerbin station first every 25 to 80, two Mun stations and then home every 50 as a route. A loop of that last flight leaves every 4 to 84 days when it goes straight to the Kerbin station (todo TWO-STATIONS-OF-ONE-MOON); by way of a round, level low orbit it goes on round that until the landing place or the Kerbin station is there, and leaves every 4 days (2026-12-31). Two stations on different tilts: the path cannot be turned into both planes, so the ship leaves when a turn has the next station within 1 km of it at the dock, or the one it leaves within 300 m (within 1 km too where it goes straight down to the ground of the planet, which it then meets exactly; 2026-12-31), and the coast there takes up the rest; when none does within 20 years (the limit of section 3), by the smallest turn. A station round the planet that keeps step with the one at the moon stands well only every few hundred days: a ship that has waited docked for 45 Kerbin days with nothing better goes on at the time that lacked least so far, with a step at the edge of the moon's space (at most 41 km on the flights measured), and docks with both stations as before (V, 12-26: such steps are accepted where nothing better was found). The same waits time a flight back at its first Kerbin station after the Mun and on to a second one, there and back or down home, every 4 to 8 days. **Both moons and one stop more** (BUILT 2026-12-31, 1.0.7, lane FFL-197): a flight that stops at the Mun and at Minmus, and at a further station, base or landing place at one of them or round Kerbin, with or without a way home, waits at each stop too. The way from the one moon to the other is a part of its own: it leaves with the station (or ground) it comes from and turns, from half way on, to where the next moon and the station there are. On the 84 made-up flights of three such stops every dock and landing is in place over 20 launches, with a launch about every 44 days as a loop and every 22 as a route (the median; before, 55 loops missed a stop by 175 to 1,600 km). When no time in reach comes up while it waits docked for some 45 days, it goes on at the time that asked least for its burn and its corner at the moon's edge so far, as above. A stop at a station of Kerbin tilted by 3 degrees or more and then a landing at home leaves about every 133 days, the time after which that station and the landing place stand to each other as recorded. A flight to one moon with a station of Kerbin on a tilted orbit, timed by the moon alone before, waits the same way where it can. A loop whose interval the player set shorter than the flight keeps its several ships and is not timed like this. |
| **Decided** | A new path is aimed between the two moons, as between planets: a tour such as Laythe to Bop can launch often, and the path between the moons bends a little to meet them (12-23 21:05, replacing the ruling of 11-07). Built 12-24. | The same (12-23 21:05). Built 12-24 with stations and bases. Circling at either end may cost 2% (12-23 14:00). Not built. |

## 8. `planet-to-planet`: from one planet to another

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | A new path for every transfer window, at the true windows, so they do not drift. A flight that is longer than the time between two windows sends a ship at every window, so several are under way at once (2 to Dres, 3 to Jool, 5 to Eeloo on the recorded flights; at most 20). Each window has its own day and flight time (G7, 2026-12-24): the cheapest path within 20% of the recorded time, some days before or after the average window. A recorded path that was fast enough to leave the Sun gets one about as fast where one fits, else the nearest that does, and both planets are met. Not for a flight that starts at a station round the planet it leaves or on a moon, one with a big burn or a parking orbit round the Sun, one that went against the planets or more than once round the Sun, a landing timed from an orbit round the target, or one with no room between its launches: these fly the recorded time at the average window. From the ground of a planet the ship leaves at the hour its ground points it the right way, within half a day of that path's own hour, with no wait at the edge; not when the flight is so long that the day of room this needs would make it skip a window. From the ground of a planet with a very long day (Moho) it launches up to 0.3 of that day earlier or later, at the hour whose path bends least, with a corner of at most 90 degrees. A start docked at a base on the ground is timed the same way, for the base turns with its planet (2026-12-25). So is one that leaves a probe or another ship of its own in its orbit round that planet: they are drawn turned with the ship until it leaves them (2026-12-26). One that goes up to a station first launches when the station passes over its site and waits docked there instead (section 9). A stage the ship dropped that still flies when the mission ends changes none of this: the ship leaves as without it, and the stage is drawn for each launch until it ends or the next ship leaves (2027-01-01, from "Dropped stages do not count"; lane LP-6 green). Any other start leaves up to 6 hours early (from Kerbin) and waits at the edge of the launch planet's space. A station at the target is met without a wait: the ship arrives up to one lap of the station later, and its whole way in is turned to where the real station is then (2026-12-24, section 9). A flight that brakes in the air on the way turns there with the rest of its path. One that lands after the dock arrives up to 24 hours later (more only at a station so high that one of its laps takes longer), when the real station and the landing place are both in place. One that goes on from the station to a moon of the target stays docked until that moon is in reach of its turned way there, then goes (2026-12-24, section 11). On a station whose orbit is more than about 25% stretched (2.5% until 2027-01-01), and on one tilted by more than about 2 degrees where the flight also goes on to a moon, it still waits at the target's edge. One that lands after a dock at such a station (tilted, stretched, or nearly in step with the ground) is timed to the station alone and stays docked until the landing place has come round under the station's orbit, then goes down (2026-12-26, lanes FFL-124 and FFL-125 green): no limit in days (12-24 11:14); at Duna half the launches wait under 0.5 of its days at a tilt of 5 degrees, under 2 at 30 and under 7.3 at 75, and the longest 1, 5 and 19. At Moho (a day of 56 Kerbin days) two ships share the windows, so that each has the time. A stretched one still jumps at the edge on most launches. A landing on a planet does not wait there either: the ship arrives up to one day of the target later, when the landing place has come round. A dock with a base on the ground is such a landing (2026-12-24). A landing on Moho, and one on a window where that costs more than 100 m/s, turns its recorded way in to its place. Where the way out is turned too, a way in steeper than 60 degrees is turned as well when no bend in mid-course makes it less steep, up to 80 degrees (2026-12-26). A ship whose way in was not turned jumps at the edge and is still drawn beside its station, unless its braking burn there was timed anew (2026-12-26). Other ships of the mission at the target (a lander, a probe, the ship that stays in orbit, a stage) turn with it. So do a probe or stage let go in orbit there by a ship that stays in orbit too: they stay together as recorded, and nothing jumps at the edge (owner 2026-12-29, lane FFL-154 flown green; before, the ship jumped there by the size of the planet's space). One that passes a moon of that planet on the way in is turned too, with the moon in place where that can be (2026-12-27, no lane flown yet, see "A turned way in"). A landing that cannot be turned (one whose other ship went to a moon) still waits at the edge. A landing with no room in its window for that later arrival or wait gives each ship 2 to 4 windows (a longer flight one more than it takes, 2026-12-26), and further ships leave at the windows between. The windows are still rounded to whole days of the launch planet, and drift, for a flight that starts from or docks at a station there, that passes or starts at a moon there but is aimed from the planet, or that has no room in its window for the waits. One that already runs finishes the run under way as it started, then follows these rules. | Same. With stops more than about three quarters of a window apart it flies every 2nd or 3rd window, or one ship at a time. |
| **Decided** | Leaves with no jump (12-22 18:03). The wait is laps in an orbit that was flown, or a new path aimed for the ground. A direct landing that cannot be aimed turns its recorded way in (12-23 21:15). Never a wait at the edge when leaving (12-24 11:12 and 11:15, see "Where a wait goes"). A flight to a tilted planet may bend slightly on the way (12-22 18:04). Loops keep to the best windows (12-23 12:09), also those that already run (12-23 21:04). | A new path for every launch window, then circling at the target until the station or the landing place fits: confirmed on the simulator from the ground to a Duna station and a Duna base (examples 7 and 8, 12-23 20:17). The new path is not held to 2% (12-23 19:51). The circling at either end is (12-23 14:00). Exact windows, as loops have, for new routes and for those that already run (12-23 21:04). |

## 9. `station-to-planet`: from a station to another planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Built 2026-12-24 (lanes FFL-34 to 36). The ship leaves the real Station A less than one lap of A from the true window, before or after it: it undocks when A stands where the turned way out needs it, so nothing waits at the edge and no window drifts. On an orbit more than about 25% stretched (2.5% until 2027-01-01) it leaves on whole laps of A, and more than half of the launches then jump at the edge of the launch planet's space. From an orbit tilted by more than about 60 degrees that the ship had to turn out of, it leaves where the least turn is left: a corner at the edge, on some launches a jump. It meets the real station at the other planet as in section 8. When a station was moved or is gone, the loop keeps its launches and flies with the recorded ghost. **On to a second station there** (built 2026-12-25, lane FFL-42; routes too): the ship stays docked at the first one until the second is where its flown way leads, as for a moon (section 11), and docks with both real ones. Two that go round nearly together line up seldom, so that wait can take weeks. Where either of the two goes round on a tilted or stretched orbit (built 2027-01-01; lane FFL-205), the ship waits whole laps of the first one, at most 200, until the second is in place within 5 km, and the last coast takes up the rest. When a launch cannot wait that long or the flight comes back to the first, the second is flown to as recorded; so is a third. **From the ground up to Station A first** (built 2026-12-24; lanes FFL-37 and FFL-38): the ship leaves A at the time above, and lifts off on the last pass of A over the launch site before it. It waits docked for the rest, less than one pass of A; from a tilted A, which comes over the site as recorded about once a day or less, until the next such pass. The rest of the recorded stay is left out. When A is moved or gone the loop waits beside its ghost. **From a station of its moon first, or on to one** (built 2026-12-26; lanes FFL-131 and FFL-132): Mun station, Kerbin station, Duna, and the other way round. The ship waits docked at the second station until its window. It leaves the first one at the last moment before that at which both stations and the moon stand to each other as recorded; the way between them is turned with the moon, and the wait at the second is at most the longest time between two such moments (at the Mun and a low Kerbin station a week or so, at most about 18 days; at Ike and Duna up to 2.7 years, so there two ships take turns and none misses its window; when two windows have the same such moment before them, both ships leave the first station together and one stays docked for the later window). **From or to a station of Minmus, Gilly, Pol or Bop** (built 2026-12-30; lanes FFL-178 and FFL-179): turned with such a moon the three would stand so once in years, so the ship makes one burn on the way between the two instead (section 16). It undocks from the real first station and docks with the real second one before every window, and waits there at most 5 hours at Minmus, 33 at Gilly, 63 at Bop and 88 at Pol. Not timed to A: a flight from the ground of the planet that docks twice before it leaves it (also twice at A), one that comes down there again after A, one whose way up and way on are one recording, and one whose A passes too rarely to wait for it before the next window. | The same launches; the route holds while a station is moved or gone, and one that is away between two launches costs no run. A ship that waits docked when a station of its run goes keeps the times of that run, and its cargo is not handed over early. It does not circle at either end. |
| **Decided** | Station A is timed too: the ship leaves the real A. Same as routes, without circling (12-23 21:04). As a ghost it is not timed (12-24 11:16). Built. | Circles beside the real A until the window opens. Leaving early and waiting at the edge is out (12-23 20:21). The new path is not held to 2% (12-23 19:51). The circling at either end is (12-23 14:00). |
| **Open** | The rest that is shorter than one lap of A: proposed, aim the path for that moment. It costs nothing for a low station and at most 34 m/s from Kerbin for one with a lap of a day. Built so. | |

## 10. `moon-to-planet`: from a moon to another planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Leaves when the moon is back in place near a window, one launch per window. The path is turned. Where the hour and the turn keep asking for each other it leaves between the last two hours, and a small corner at the edge of the planet's space is left (2026-12-25). From a base, a station or the ground of Minmus, which turns under the ship on a tilted orbit, it is aimed on its way out like from the moons named next (2026-12-26; before, it stepped by up to a tenth of Minmus' space at its edge). A start docked at a base on the ground is the same, on every moon (2026-12-25). From a moon on a stretched orbit (Ike, Gilly, Bop, Pol) the ship is aimed on its way out instead: one burn between the moon and the edge of the planet's space (section 16). At the other planet it meets a station as in section 8, without a wait, and waits for one or more of its moons, or its landing place. A dock and then a landing have both in place. From a moon of a moon (Tal) the ship is aimed the same way past both moons, one small burn after each, at the launch near the window where the two cost least. A flight that passes a third planet or moon on the way is not timed to its moon. **By way of two places at the moon** (built 2026-12-26, lane FFL-130): from its station down to its ground, or from its ground or a base there up to its station, and then to another planet. The ship waits at the second one, landed or docked, until its window, and leaves from there as above. It flies the way to it at the last pass of the station over the place on the ground before that, over the recorded ground: a few hours to days of waiting. When the station is moved or gone the loop flies on with its ghost. A station it leaves round the moon is timed since 2026-12-24: the launch stands where the moon and the station have gone round by the same angle, once per lap of the station as the planet sees it. From a station on a tilted or stretched orbit, and from any round Ike, Gilly, Bop and Pol, the ship is aimed on its way out too (2026-12-25, section 16): it always undocks where the station is, and what is left is a corner at the edge of the moon's space, small from a level orbit and sharp on some launches from one tilted by more than about 30 degrees. | Same. |
| **Decided** | From Minmus: leaves when Minmus is back in place, one launch per window (12-22 18:03). | Same as loops (12-23 21:04). Built. |

## 11. `planet-to-far-moon`: to a moon of another planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | To one moon, on the ground or in orbit, by way of a round, level orbit round its planet (within 2 degrees of the equator): comes in as its path leads it, goes on round that orbit until the moon is in reach of its last way there, at most one lap of the moon, and leaves; nothing waits or bends at the edge (2026-12-24). Without such an orbit, from a tilted or stretched one, from one so high that the ship gains less than a lap on the moon in each lap of the moon, with another ship of the flight in that orbit, down to a moon that turns by itself or to a station: arrives up to one lap of the moon later, when the moon is in place, and the whole way from the edge of the planet's space down is turned to it (2026-12-24). A wait of whole laps in a tilted orbit is not built: it leaves the fast moons (Ike, Laythe, Vall, Tylo) up to half a lap's worth off, and half to three quarters of the ways in to Bop, Pol and Gilly do not lead to the moon after any wait, so the edge would still need its corner. To a moon on a stretched or tilted orbit (Ike, Bop, Pol, Gilly) the ship makes one burn on its last way there, with the limits of section 16. A launch whose path comes in from a side where that burn would cost more takes the nearest side where it does not, with a corner at the edge; when no side is that cheap it flies the larger burn, and when it cannot arrive that late it also waits at the edge for the moon (no launch of the recorded flights does). A flight with no room for a lap of the moon before its next launch gives each ship one window more (Pol: every fourth, not every third) and sends one ship more. To a moon of a moon (Tal) the ship arrives up to one lap of the outer moon later: the inner moon is in place, the outer one within half a lap of the inner one, and one small burn meets each. Down to the ground of a moon that turns by itself (Gilly, Minmus): each launch takes a turn of the path that has both the moon and the landing place on it in place, of the many there are in one lap of the moon (about 13 at Gilly, 26 at Minmus); a few launches wait at the edge for it (2 of the first 5 of a made-up flight straight down to Gilly, 100 and 56 hours). With a stop docked at a real station of the planet on the way (2026-12-24, lane FFL-39): meets that station as in section 8, stays docked there until the moon is in reach of its turned way, at most one lap of the moon (longer at a high station); from a station on a tilted or stretched orbit it leaves after whole laps of it, at most 200 (built 2027-01-01), and goes on from there, into orbit round the moon or down to its ground. While it waits, the docked ship goes round the planet with the station. That takes a level, round station orbit (within 2 degrees, 2% stretched) on which the ship gains at least a lap on the moon in each lap of the moon, one moon only, a moon that keeps one side to its planet where the flight lands on it, no part of the flight in the planet's air or on its ground, and room for a lap of each before the next launch. A flight that comes back from the moon to the same station docks with it the second time too (2026-12-25, lane FFL-96): station and moon stand to each other as recorded from the undock on, and the last stretch is flown to the real station. A probe or stage of the flight that is still round another planet or the Sun meanwhile stands still through that wait, as it does through a wait at the edge; one round this planet keeps the earlier timing. With a second station, round that moon, it meets both (2026-12-25): it stays docked at the first until the moon is in reach and the station round it is where the way on ends, at most 20 laps of the moon (about 15 days at Ike; half of the launches wait under two). A launch that finds no moment with a cheap enough burn in that time takes the one with the least; a rare one that finds no way to both (a first station tilted by a degree or two) waits for the moon alone and flies the time at the second station as recorded, without the real one. When one of the two cannot be had that way, only the one round the moon is timed, by arriving later, else only the first. To several moons in one flight: the same (12-24): the ship arrives up to one lap of the slowest moon later, at a time when all of them can be flown to, with one burn on the way to each. A launch whose path comes in from the far side arrives later too, but the icon jumps at the edge to the way in it needs. Two of the first 20 launches to Laythe and Bop wait at the edge instead, turned to the moons, because arriving later would cost more than 100 m/s. **Docks with stations round several of those moons** (2026-12-25): the part of the flight at such a moon is turned to where its station then is, and the ship arrives when the moons and the stations are in place together, up to 12 laps of the slowest moon later but at most 60 Kerbin days (3 laps where those are longer). A tilted station is where the flight met it once per lap of its own, so two of them do not fit into every window. **Where the stations are not all in place at every window** (within 20 years), the ship arrives when the first moon and its station are in place, stays docked there for whole laps of that station until the next moon and its station can be flown to, and so on at each of them but the last (12-20 14:43; built 2026-12-30). After whole laps the pair is back at the same place of its orbit, so nothing turns while it waits; the path from the undock on is made anew. A ship under way keeps the waits it left with when a station is pushed, also over a save and a load; when they no longer lead to its next station, a route's ship stays docked and the rest is planned from then on by the shortest wait (one that is not at the planet yet comes in another way if nothing leads on from its own), and a loop's flies on as it left (2026-12-31). The time between two launches of one ship grows by whole windows until every wait has room (at most 20 ships), and a ship still leaves at every window. Of all the ways to do that the one with the shortest wait is flown (G4), whatever its burns cost within the limits. Computed over 24 launches: stations round Laythe, Vall and Tylo, each tilted by 3, 20 or 60 degrees, are all met by 24 (before: 1 of 8 with 3 degrees), with waits of up to 56, 603 and 5,020 Kerbin days in all (half of them under 29, 198 and 1,357) and 4, 5 and 16 ships; round Tylo, Bop and Pol, tilted by 20 degrees, 24 with 6 ships; four stations 24; two tilted by 90 degrees each 24. A launch for which no wait is found meets the first station with as many of the others as can be, and flies past the rest on its recorded path without a jump. A loop flies every window. Not for a flight that comes to one of the moons twice, with something else of the flight drawn round the planet during a stay, two stations round one moon, or a start at a moon: those wait at the edge alone, as before. To several moons whose slowest lap does not fit between two launches, or with a stop at a station round the planet that does not allow that: aimed at the planet, then waits at its edge for the moon (for a moon of a moon until both are there: the inner one exactly, the outer one within half a lap of the inner one). A station round the one moon of a flight is met too (2026-12-24): each launch takes a turn of the path that has both the moon and the station in place, at any tilt of the station's orbit. The part of the flight at the moon is not turned then, because the station's orbit keeps its direction, so there is a corner of up to 120 degrees at the edge of the moon's space, and of up to 150 where no other way in leads there (2026-12-25, before such a launch jumped at the planet's edge, by 1.6 of its space on a flight from Minmus to a station round Bop). A launch for which not even that is found still jumps once there (1 of 10 of the recorded flight to a station round Ike). With a landing on that moon in the same flight, or a station that needs more than half a lap of the moon for its own, only the moon is timed; a station round a moon of a moon is not timed either. Of several stations round one moon the first one is timed. | Same, except for stations round several moons of the planet: a route sends no ship on a launch that would miss one of its stations. Nothing is loaded or delivered then, it does not count as held, and the row shows the next ship that does leave. (Read from "a route is defined by docking, transferring resources and undocking", 12-24 11:10; not a ruling of its own.) With the docked waits a launch is left out only where the stations are tilted by some 80 degrees. With orbits tilted by 60 degrees and more one ship can wait for years and the next for days, and would be at the station first. Cargo is handed over in the order of the launches, so a route sends no ship that a later one overtakes (2026-12-31, G4): at 60 degrees 6 of the first 14 windows have a ship, up to 20 degrees all. A loop flies them all. A flight that cannot wait docked (see the loops) to three stations of which fewer than one window in three finds all in place, or to four and more, is timed to the moons alone, as before (todo SEVERAL-MOON-STATIONS-DOCKED-WAIT). |
| **Decided** | Straight to the moon: the new path is aimed so that the moon is in place on arrival. With an orbit round the planet on the way: it waits there for the moon (12-23 20:36). A station round that moon is timed too, as for routes (12-23 21:04). The moon and its station are built; the wait in the orbit is built for the moon alone, and docked at a station of the planet for the moon (2026-12-24) and for a station round it (2026-12-25), not yet for a ground that turns by itself, nor in an orbit without a station for a station round the moon. | Straight to the moon: the cheapest path of each window that has the moon in place, then laps until the station comes round (12-23 20:36). With an orbit round the planet on the way: it keeps that orbit and circles there until the moon is in place (12-23 20:44). Not built. |

## 12. `past-a-moon`: a flight that passes a moon of its launch planet on the way out

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Decided** | Leaves up to 3.3 days earlier or later, when the Mun is in place, with no wait and no jump (12-24 11:13 "yes"; "Rare alignments", line 7). Without an orbit before leaving, the launch site has to fit as well. | Same as loops (12-23 21:04). |
| **Today** | One launch at every transfer window, within half a lap of the Mun of its best time, when the Mun stands where the path passes it. From a round, level low orbit (tilted by 2 degrees at most) both the launch site and the Mun are exact: the ship launches from its own ground and goes on round that orbit for less than a lap more, until the Mun is met. An orbit tilted by a degree or two has no smooth way on about half a lap round; then the ship goes round a few times more, 7 at the most. From a stretched or tilted low orbit both are exact too: the ship goes round whole laps more, 12 at the most, and leaves up to 4 degrees off its best direction, on the hour at which the Mun and the launch site fit together. From an orbit so high that the ship hardly moves over the ground, or with something of the mission left standing at the launch site, or straight up, it leaves on the day of the site on which the Mun fits best, which is up to about 10 degrees off; a loop makes that up with a small burn on the way to the Mun and one on the way from it, on the same launches as before (2026-12-28; before, the ship stepped at the edge of the Mun's space, by up to 0.83 of it on a flown career mission). **On to a moon of the other planet** (built 2027-01-02, loops and routes): a flight past the Mun or Minmus to an orbit, a station or the ground of Gilly, Ike, Bop or Pol is timed for both. It leaves when the Mun is where the path passes it, and of the ways in to the other planet it takes one from which one small burn leads to that moon; before, it was timed for the other planet and its moon alone and stepped at the edge of the Mun's space by up to 9.9 times its size. A window without such a way has no launch. A ship that leaves a level station or orbit round Kerbin past the Mun or Minmus meets it too (before, 0.4 to 3.1 times its space beside it); from a station tilted by a degree or more the flight is still timed for the other planet alone. **A stop at the moon on the way** (built 2026-12-29, follows line 2 of "Where a wait goes"): a ship that lands on the Mun or Minmus, or docks with a station or base there, and then goes on to another planet, waits at that stop until its window. The way to the moon is timed for itself: the ship comes to the moon where that is then, at the last moment from which it still makes the window, and waits there, on the ground or going round with the station, from 10 seconds to about one beat of what it comes to. So most of a long recorded stay goes. An orbit round Minmus alone, without a stop to wait at, keeps its laps, and the way there and on is aimed at Minmus. One launch for every window, and no jump: before, such a flight was timed for the other planet alone and stepped at the moon's edge by up to 41 of its spaces. **A station of the launch planet on the way** (built 2026-12-30, the same rule): a ship that docks with a station round Kerbin and then goes on to another planet waits docked there until its window, about one lap, also when the flight comes home again; before, it docked up to 1,600 km beside the station and jumped at the edge of the other planet's space. **Several stops near home** (built 2026-12-31, the same rule): two or three stations round Kerbin, or a station round Kerbin and then a station, a base or the ground of the Mun or Minmus, and back at a station of Kerbin. Stops at both the Mun and Minmus too, on the ground or docked (the way between them as in section 7), and two stations round one of them. Since 2027-01-01 the stations may be tilted against each other, and a station of Kerbin may come after a stop at a moon: between two stops the ship then turns what it flies there a little further, or makes one burn on its way, as on flights that stay near home. A ship that goes up to a tilted station first lifts off from its own pad; before, it did so up to 750 m beside it. Where Minmus is in reach at no time of the last 45 days before the window, the ship takes the one that asks least, as there. The ship waits at each stop until the next one is in place and at the last one until the window, so it meets every one, with one launch for every window. Where a station of Kerbin, the moon and its station all have to fit, they do so once in up to 150 days, and it stays docked that long at the most; between two stations alone, once per time one laps the other (hours). Not yet, and as before: a start at one of the two moons, both moons and then a stop on the way home from the other planet, a station of Kerbin and then only an orbit round the Mun (half of the Mun's space at its edge), a station on a stretched orbit round the moon, Minmus out of a tilted low orbit, and Duna's ground by way of Ike, which turn together. | The same for a route by way of a stop at a moon to a station or base of another planet (2026-12-29). Else as recorded: every route meets a station or a base. |

## 13. `burn-round-the-sun`: a big burn on the way between two planets

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | A new path aimed from that burn. Where that cannot be done, the older way of aiming, or as recorded. On a flight past other planets (section 14) a burn of 700 m/s or more (a choice of the build, not a ruling) far from any planet stays too, wherever round the Sun it was made (2026-12-27): between two aimed arcs, where and when it suits the launch, as strong as flown; what its size differs by counts in the 1,000 m/s of "Rare alignments", line 4. One burn for each way between two planets; smaller ones are corrections and go. A loop that ran at the update finishes its run without the burn. | Same (2026-12-28): every ship under way at the update ends its run without the burn, the next launch makes it. |
| **Decided** | The burn stays, once, between the same two arcs; its place, time and size are worked out anew for every launch (12-24 11:11: "yes, placement of recordings on on-rails trajectories can be dynamic to generate the correct loop / route"). A burn kept at its recorded place costs 300 to 2,700 m/s more in the median window. | The same. |

## 14. `fits-no-rule`: gravity assists, or the way back in the same recording

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | By way of another planet, there and back in one recording, out into an orbit round the Sun, or from one past a planet: every part near a planet is turned and the arcs round the Sun are aimed anew, for the first launch that fits cleanly within 20 years (30 between two planets that line up less often than that: Jool and Eeloo), else the best one of them. The ground is exact. A moon that alone says when its planet is reached or left (no ground, no second moon there) is met exactly; where its orbit is stretched or tilted (Ike) with a small burn on the way to it and one on the way from it (loops and routes, 2026-12-28; before, up to 0.18 of Ike's space off). So is a moon where the ship lands, or docks with a station or base, and that is the only thing it visits at that planet (2026-12-26; before, a flight from the launch site to a station round Ike or Gilly and home jumped by up to 1.8 Mm at each edge): the ship comes when the ground or the station there is in place, at any tilt of the station's orbit, and makes one small burn on its way to the moon and one on its way back, as in section 16. A station tilted by 20 degrees or more costs some launches and leaves a corner of up to 43 degrees at the edge of the moon's space. From a base on Gilly 3 of the first 12 launches still jump as they leave it. So is Ike with a landing at Duna (loops and routes, 2026-12-28; before, up to 0.36 of its space off): the landing sets the day, and a small burn on the way to Ike and one on the way from it do the rest. Any other moon on the way is not always met: two of Jool's inner moons up to 1.4, Bop and Pol far more. A stay at a planet on the way is as long as the way on needs: the ship stands on the ground longer or shorter than it did (10 seconds at least), or flies more or fewer laps, whole ones in a stretched orbit and any part of one in a round orbit, tilted or not; so each ship to Duna and back leaves at the first window after it is home, every 4.3 years, and since 12-25 a second one leaves at the windows between (a loop between two planets sends one for each window, as in section 8; past a third planet, with a station round the Sun, with ships that split up for good, or with an interval set by hand it stays one ship). Where the ship stays at every planet on the way, each trip round the Sun takes its flown time to within 20% (G7). Laps between two places on the ground, laps round a moon, and a stay during which another ship of the mission flies, are as recorded. A pass that turned the path by less than 5 degrees is left out, unless the ship went round that planet, burned there or left another ship there. A station it leaves, or docks with, round a planet or round the Sun, is in place at every launch, exactly (section 9 says which one counts), on a tilted orbit too; a base is met with its ground. When a station is pushed, the run under way ends as it was and the next one meets it where it then is. Still as recorded: a flight with a station and a landing, or two stations, at one planet and its moons on the way; with two ships that split up round the Sun and dock again; or with another ship that still flies near a planet when this one leaves it. Ships that split up for good, such as probes let go round the Sun, each meet their own planet and moon, out of one launch (2026-12-25, point 9 below). A last moon on a tilted or stretched orbit (Bop, Pol) is met exactly. | The same, always with the real station; it holds while that is off its orbit. Not when its docked time is trimmed, nor with a second ship that goes its own way round the Sun: then as recorded. |
| **Decided** | Keeps the mission as it was flown (12-23 19:11). "KSC to Eve slingshot to Duna airbrake to Ike.. we need to be able to loop it trimmed but accurately" (20:39). "We just trim the loitering and do a mid-flight correction to adjust the timing, i think thats the best way to keep the original mission profile" (20:41). | The same as loops: a slingshot is part of the mission (12-23 20:44). |
| **Decided** | Which launches it flies: see "Rare alignments", line 4 (12-23 23:15 to 23:21). | The same. |

How it works out for a loop, as put to him before the ruling of 20:41:

1. It launches when all the planets that the flight used are close enough to where they were ("Rare alignments", line 4).
2. Every part near a planet keeps its shape: the launch, the slingshot, the air braking, the arrival. It is only turned.
3. Only the long arcs round the Sun are bent, by a correction on the way, so that they join those parts at the right time.
4. Long coasts are trimmed. Where the flight had an orbit, it waits there for a moon, a station or a landing place.

Kerbin, Eve and Duna come back to almost the same places every 6.4 years, with long gaps when they drift apart: the longest is
about 110 years when each planet may be 10 degrees off, 75 years at 15 degrees and 50 years at 20 (circular orbits).

More edge cases, with the questions that are still open: `docs/dev/research/route-and-loop-edge-cases-2026-12-23.md`.

### Rare alignments (line 4 decided 12-23 22:23 and 23:15, line 5 12-24 10:58, line 7 12-24 11:13, the other lines proposed)

Asked by him, 12-23 21:54 and 21:55: "how do we loop a fly-by of 2-3 Jool moons which were aligned?", "lets find some rules to
make the best of a bad situation".

1. Everything near one planet is one piece: the pass by the planet and by its moons. It keeps its shape and is only turned, about the planet's axis. The
   arcs between two moons may bend a little, as in section 7.
2. The arcs round the Sun between the pieces are aimed anew for every launch, and may take more or less time than recorded.
3. What still does not fit is hidden at the edge of a planet's space, as at Moho: a corner, and above about 90 degrees the icon
   jumps. The speed there may differ too. No fuel is counted, and no path goes through a planet.
4. A loop flies every launch that fits cleanly: a corner of at most 10 degrees and speeds that differ by at most 1,000 m/s in all
   (12-23 23:15 "ok, reasonable"). When none comes within 20 years, it flies the best one
   of those 20 years. So every loop flies, and no part is left out. 12-23 23:20: "use 20 years max then" (replaces the 10 years of 22:23).
   The years count for every trip, also between two planets with rare windows. The corner and the speeds decide only for flights
   that pass another planet or moon on the way: a direct landing (Moho) flies every window, whatever its corner. For two planets with a window less often than every 20 years the limit is
   30 years (12-24 11:15; first only for Eeloo, 12-23 23:21): Jool and Eeloo have one window in 34 years.
   Our reading, not a ruling: the 10 degrees count at the edge of a planet's space. Everything near one planet, its moons too, is one piece
   (line 1), so at a moon's edge the step in speed decides (at most 0.75 of the speed there, section 16); the worst corner measured there is 11 degrees, at the Mun.
5. A pass that turned the path by less than 5 degrees is left out (decided 12-24 10:58, the one exception to rule 3 of the design rule), and with
   it a moon of that planet that the flight went past. The launches then do not wait for that planet. With the pass it would be a launch every 10 years
   (past Duna to Jool) or 21 (to Dres). Example 40: past Eve to Jool every 4.5 years on average instead of 7.3, without Duna and Ike.
6. There and back in one recording: the stay is cut only as far as the way home still works. With two planets only, such a
   flight fits at every window.
7. A flight past the Mun on the way out leaves up to 3.3 days earlier or later, when the Mun is in place, with no wait and no jump
   (decided 12-24 11:13, built the same day for loops, see section 12).
8. An end that is nowhere (out of the solar system, into the Sun) needs nothing in place: any launch will do. An asteroid that
   still flies is timed like a station round the Sun; one that is gone counts for nothing.
9. A ship that splits up: every ship gets its own pieces, and the shared part leaves at the launch that is best for all of them.
   Proposed; built 2026-12-25 for loops, on the owner's flight of four probes to four moons of Jool. As built:
   - A ship that goes its own way round the Sun leaves the other one from where that one is in this launch, with the burn it made, and
     is then aimed at its own planet and moon. Until it is out of sight of that ship, 20 km away, it flies as recorded, small burns
     included, and only there bends onto the aimed path (2026-12-31, drawing alone; before, it left at up to 250 m/s, for the bend was at the parting). Near a planet both are turned and timed together until the ship has left it.
   - The ship it leaves round the Sun, when that goes nowhere any more, stays behind as recorded and keeps its orbit (2026-12-31, drawing alone).
   - The launches are timed for the ship that flies on, not for one that stays: a flight to a base and back that lets a probe go is timed
     for the way home too (2026-12-30, loops only). A mother ship and its lander that dock again count as one here: a probe they let go is
     never the one that is timed. Where the ship that stays burns again later and no launch fits both, the launches are timed for the one
     that stays, as before. The ships under way at the update finish as they left.
   - All ships of one launch leave together. A launch after which one of them does not fit cleanly is passed over for the next one
     (at most 24 of them, and never longer than the 20 or 30 years of point 4; then the cheapest of those flies).
   - At the moment of a split nothing waits and nothing is left out, and a planet where a ship was let go is no weak pass (point 5).
   - Ships that split up round the Sun and dock again later are left as recorded. A supply route flies one ship at a time, so it does
     not take such a flight.
10. After its last moon a ship that only coasts to the end of its record, for less than a lap, goes on wherever that moon sends it. It makes no
   burn to come back to its recorded path (built 2026-12-25; a choice of the build). A Pol probe like the one of point 9 had to find a launch where that
   burn stayed small: one every 11 years, now one every 3 to 4.4 like the other three. A launch that would send it into the
   planet's ground or air is passed over. A ship that comes down, burns, docks or lets another
   ship go after that moon still comes back to its recorded path: the owner's own Pol probe falls into Jool 18 hours after its pass, so his mission
   launches only every 11 to 12 years, each launch clean. **Decided** (owner 2026-12-25 18:56, "sounds right"): a recorded fall into a
   planet is a part of the flight and stays in the loop, and launches as rare as that are right.

What that gives, over 500 years of launches (round and flat orbits; scripts tour.py and moons.py of the handoff, not the page).
The corner is the largest one on the way, in the best launch of each 10 years (worked out before the limit became 20):

| Tour from Kerbin | Fits closely | Corner, median | Corner, worst |
|---|---|---|---|
| Eve, Jool | every 5 years | 0 | 2 |
| Eve, Duna | every 6 years | 1 | 2 |
| Eve, Duna, home | every 13 years | 1 | 10 |
| Eve, Kerbin, Jool | every 12 years | 0 | 22 |
| Duna, Jool | every 17 years | 5 | 33 |
| Eve, Duna, Jool | every 99 years | 6 | 31 |
| Eve, Duna, then Laythe, Vall and Tylo | not once in 500 years | 40 | 167 |

These numbers are for round, flat orbits. On the real ones (12-24, 100 years) a clean launch is rarer: Eve, Duna one in 18 years, Eve, Jool 6.5, Duna,
Jool 10. The best launch of every 20 years is at most 20 degrees off there, so none of these tours needs an icon jump.

"Fits closely": the speeds at the edges differ by at most 1,000 m/s in all. In the best launch of 10 years they differ by about 4,000 m/s
for Eve, Duna, Jool (median).

Jool's moons: Laythe, Vall and Tylo go round 4, 2 and 1 times in the same 9.8 days, so all three are back in place every
9.8 days (this drifts by some 60 degrees in 100 years). That pass can be flown exactly at every window. What changes is the side the ship comes from, by 35
degrees per window (1.1 years); it is within 15 degrees every 13 years on average, 23 at most.

## 15. `long-wait`: a long wait in the recording

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Round one planet, one long wait is cut, in a parking orbit, docked or on the ground (BUILT 2026-12-29, `method=long-wait`, lanes FFL-157 and FFL-158 green): the ship stands about 10 seconds, or goes round about once, plus what the next landing, dock or launch window needs, up to about 7 laps before a dock or a landing. That goes for the wait between two flights of one ship, recorded or not (on the ground it is one stand when the ship was found within 100 m of where it was left), for one of 6 hours or more over what the ship has to wait anyway, and for the longest one of the flight only. Still played in full: a stay on another planet, a long stop docked round the Mun or on the ground of Minmus, a wait while another ship of the mission flies, one in which a probe is let go, laps round a body before or after a station there that is clearly tilted against its equator, laps with a change of plane among them, and a wait with a landing on Ike, Bop or Pol. A loop whose interval the player set shorter than the flight keeps the wait and its several ships. Shorter laps are cut only to meet a station or a moon. Between planets, a parking orbit is already cut to one lap, or up to about 10 before a landing (after a pass of a moon as few as leave the moon and the landing place in place together). No lap is left out or added while a lander of the mission is down, or on its way, and meets its ship again. A wait round the Sun before a big burn is cut by its whole turns, so only the last part of a turn is flown (built 2026-12-24); where the path from that burn is not aimed (a trip to a station, a start on a moon, a burn in the last fifth of the trip) it is flown whole. A trip of more than a turn with no burn on the way loses its whole turns too, and the last part of a turn is aimed (built 2026-12-24). A stop on the ground is cut to 10 seconds, once however often the ship docked there, when everything before it or everything after it stays on the ground too; with a flight on both sides a stop under 6 hours is played as recorded, a longer one is cut as above, and played as recorded is a stop during which another ship of the mission drives or flies, and every stop of a flight between planets, but for one with a planet on the way (`fits-no-rule`): there the ship stays as long as the way on needs, also when the player left it on the ground and flew it home later (2026-12-29). A wait docked in orbit, on a flight whose path is turned with the station it leaves (`station-to-station`, `next-station`): about one lap of that station, then until the next one comes by; what another ship of the mission does meanwhile is never left out (BUILT 2026-12-27, no lane flown yet). Where the stations are waited for at their recorded places, and beside a leg to a moon or planet, the ship stays docked as recorded. | A stop on the ground is cut as for loops. A stop in orbit may keep up to one lap; with another station after it the ship leaves sooner, down to 10 seconds, where the path turned with the station it leaves brings it to the next one sooner (`next-station`, BUILT 2026-12-27, lane FFL-141 green). Between planets, a parking orbit is cut as for loops. |
| **Decided** | A parking orbit or a wait docked in orbit: about one lap. Drifting round the Sun: only the last part of a turn. Landed and idle: about 10 seconds, once per stop, also when the ship docked there several times (12-19 17:20). More stays only where a landing, a dock or a launch window needs it (12-23 19:16). Built in part, see Today. | Stops are cut to 10 seconds (12-23 16:28), once per stop, not per dock (12-19 17:20). In orbit by turning the path at each dock, so "rarely 10 seconds" (12-27 11:39, `next-station`). Other waits: same as loops (12-23 21:04). |

## 16. `planet-to-tilted-moon`: to or from a moon on a tilted orbit (Minmus 6 degrees, Pol 4, Gilly 12, Bop 15)

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Leaves when the moon stands over the launch site as recorded, for Minmus every 6 hours. The whole flight is turned, and one burn on the way meets the moon where it is. Several ships at once from orbit (Bop, Pol): each lap of the moon, as recorded. To a station round the moon, and home from one: each time that station fits, with the rest waited out in the low orbit or on a longer or shorter coast, also on a tilted orbit (section 6). A station round the planet is timed too, and so are two stations round the moon (section 7, `each-stop`). | Same. |
| **Decided** | Same as routes (12-23 21:04). Built, to a station too. | "Add an inclination change step after reaching circular orbit, and then going directly to Minmus, then circle in orbit to meet the station" (12-23 20:02). The 2% limit does not count here: "its an ideal route path" (12-23 20:04). The plane is changed on the way to Minmus, for at most 41 m/s, not in the low orbit, where it costs 235 m/s (12-23 20:07). The way back from Minmus follows the same rule (12-23 20:07). Built, stations included. |
| **Decided** | Same as routes. | Gilly, Bop and Pol the same way, with one burn on the way: "mid-flight correction burn?" (12-23 21:52). Built. |

What that burn costs, on round orbits (page's model): from a low orbit round the planet at most 41 m/s for Minmus, 130 for Pol,
160 for Gilly and 560 for Bop, and nearly nothing when the moon crosses the level of the ship's orbit on arrival. Straight from
another planet it is only a few m/s (an estimate; the page does not show it), because a small push halfway moves the arrival
point a long way. The orbits of Gilly, Bop and Pol are also stretched: the path is aimed at where the moon really is then.

**As built** (12-24). The turned path is flown as recorded up to one new burn on the way, at the place where that burn is cheapest over a lap of the
moon. From there a new coast, as long as the recorded one, reaches the edge of the moon's space at the recorded instant and place;
round the moon all is as recorded. The way back is the same the other way round. On the real orbits and on recorded flights the burn was at most 32 m/s for Minmus, 46 for Ike, 102 for Pol, 203 for Gilly and 226 for Bop.
The game leaves a launch out when its burn is above the change of plane plus 100 m/s: 143 for Minmus, 239 for Pol, 259 for Gilly, 676 for Bop.
The 100 is for an oval orbit and is a choice of the build, not a ruling. From another planet such a launch flies the larger burn instead
of jumping at the planet's edge (section 11), also a choice of the build.

**As built, a burn soon after the moon** (12-27, loops). A ship that leaves the moon into a high orbit and burns for home a little later
keeps that burn, at its recorded instant. The few minutes before it cannot turn the path, so the coast after the burn is the new one, and the burn itself is made
a little different. The change has the limits above. Only for a flight that nothing else turns, and only when the burn comes in the first tenth of the way home.
Since 2027-01-01 also for a loop or route that meets a station round the moon or round the planet: the coast after the burn makes up for the station too (section 6), and is flown longer or
shorter only after the burn. **Which of the two coasts is aimed is read from the recorded flight alone** (2027-01-02), so it is the same for every launch, after a load and wherever the stations are
now: the one after the burn when the burn comes in the first 7.5% of the way home (from Minmus: 3.9 hours) and the ship then has at least 8% of that way to itself; else the one before it. The other is taken only where the
first gives no launch at all. The way home ends where the ship first comes down to the planet, however long it stays there. (For one day the coast with the more frequent launches was taken. Every dock nudges a station,
which changed the answer, and moved a ship under way by up to 2,900 km.) When the aim of a launch under way does change, the ship finishes its run as it left.
A ship does not have that room where it lets a stage go that the launch shows before that burn or within some four hours after it: they part as recorded, so the ship has to be back on its recorded path by then. It docks exactly all the same,
but leaves rarely: from Minmus first after 210 days, not 33. One let go within some 20 minutes of the edge leaves nothing to aim, as before. A big burn shortly before the ship arrives at the moon is not kept so yet (todo MOON-BIG-BURN-SHORTLY-BEFORE-THE-MOON).

**As built, stages no launch shows** (2027-01-01, loops and routes). Only what a launch draws has a say in when it leaves and how it is turned. A stage
that came off before the start of the route or loop, after its end, or from a ship that is left out, is not drawn and not asked. One that came off in between counts,
also when it falls on past the end. Where several ships of one flight are under way at once, all of them leave out the same stages. Before, a stage dropped on the climb from Kerbin held a route from a Minmus station, begun 27 days later, to the turn of the launch site.

**As built, a stage dropped close to the moon** (12-28, loops). A ship that drops a stage or lets a probe go shortly before the moon's edge, or
shortly after it, takes that one along on the new coast: they part at the recorded instant, as far apart and as fast as recorded, on every
launch. Before, the ship was held to its recorded path until they parted, which was too late to turn it, and it missed the moon. A stage that falls to the ground or is destroyed on the way still holds the ship to its path.

**As built, from such a moon to another planet** (12-24). There is one launch per window and no other one to take, so the ship is aimed
at every window: the way out turns to the side the trip needs, the climb turns with the moon's own ground (or with the way out, from an
orbit), and between the moon's edge and the edge of the planet's space the ship flies a new coast, as long as the recorded one, with one
burn at the place where it is cheapest. Of the times within half a lap of the moon from the best day, the ship leaves at the one where
that burn and the change of speed at the moon's edge cost least together. Over 150 launches of 48 flights to every planet, the burn was
at most 21 m/s from Ike, 108 from Pol and 129 from Bop, but up to 1,130 from Gilly to Duna and 1,660 from Gilly to Dres.

Why Gilly needs so much: its orbit is long and narrow (14 to 48 million metres from Eve), and its long side always points the same way,
while each window asks the ship to leave Eve in another direction. A flight between Eve and Gilly waits for a launch that suits the
orbit; a flight to another planet has to go when the window is open. Two ways round it were measured and do not help:

- The limit of the flights to a moon (259 m/s for Gilly) would leave 14 to 19 of 100 launches to Duna or Jool, with up to 23 Kerbin
  years between two of them, and a third of the launches to Kerbin.
- Leaving one, two or three laps of Gilly earlier or later changes the direction by only some 25 degrees a lap: the largest burn to
  Duna goes from 1,064 to 1,052 m/s.

So such a launch flies, with its large burn. The limits are 45 degrees of course for the burn (three quarters of the speed the ship
leaves the planet with) and 60 degrees at the moon's edge (the ship's own speed there); past them, or when no flight time is found
(about 1 launch in 1,000), a window is flown the old way, on a whole lap of the moon with a jump at the planet's edge.
These limits, and paying Gilly's burns rather than leaving such launches out, are choices of the build, not rulings.

**From Minmus** (12-26). The same from its ground, a base there or a level station round it, though its orbit is round: turned instead, the ship
passed the edge of its space up to 220 km off its path. On 50 trips to every other planet, 12 launches each, the corner at Minmus' edge is at most
15 degrees and launches come as often as before. A flight that starts in an orbit round Minmus is turned with it as a whole, with no burn.

**Between a station of such a moon and one of its planet, then to another planet** (12-30, loops and routes). What is flown round the planet is turned into
the orbit of the planet's station, what is flown round the moon into that of the moon's, each onto the real station, and between the two the ship flies a new coast, as long as
the recorded one, with one burn where it is cheapest. The launch stands at the last pass of the planet's station before the window at which that burn and the
change of speed at the moon's edge are within the limits above, at the cheapest moment within a sixteenth of a lap of it. Minmus, Gilly, Pol and Bop; at every other moon, whose turned path does not lose it
by more than the reach of its gravity, the way is turned with the moon as before (section 9), and aimed only when the two stations line up too seldom to wait for. Which of the two is flown is a choice of the build.

**From a station round a moon** (12-25). The same: the station stands in the place of the ground, for every moon and every orbit the
station is on. Only a level, round station round a moon on a round orbit is timed by one turn instead (section 10). The ship undocks
where the station is and first flies in the station's plane, so from a station tilted by more than about 30 degrees some launches turn
sharply at the moon's edge. That corner, of any size, is flown rather than a jump at the planet's edge: also a choice of the build.

## Coverage check

Done on 12-23 on his request (21:27), by going through every start (ground, orbit, station), every end (the same three) and
every pair of bodies: the same body, a planet and its moon in both directions, two moons of one planet, two planets, a planet
and a moon of another planet in both directions, and moons of two different planets. That is 72 kinds of trip, plus trips to
and from an orbit round the Sun, and chains of trips. Checked by reading this file, not by flying each one.

| Trip | Rule |
|---|---|
| Same body | Sections 1 to 5. |
| Planet and its own moon, both directions | Section 6, Minmus section 16. |
| Two moons of one planet | Section 7. |
| Two planets | Sections 8 and 9. |
| Planet to a moon of another planet | Section 11, from a station with section 9. |
| Moon to another planet | Section 10. |
| Moon of one planet to a moon of another | Case 1 below. |
| To or from an orbit round the Sun | Case 2 below. |
| Chains with stops, the way back included | Each trip by its own section, the wait at the stop before (line 2 of "Where a wait goes"). |

These have no line of their own, and follow from the rules above (not rulings):

- A start or an end in an orbit without a station has nothing to meet there: the path is turned as a whole.
- From a station down to the ground: the ship leaves the real station so that its recorded way down ends at the landing place.
  A level orbit passes the start of that way down once per lap, so it waits less than one lap (12-23 23:15).
- A stop on the ground can wait like a docked one: the ship stays landed until the next station, moon or window is in place.
- Undocking and docking again at the same station is one stop (12-20 14:57).
- A dock or a far moon that a direct path cannot be aimed at: the next window where it can be.

**Four cases that had no rule.** Decided, 12-23 21:33 "sounds good" and 21:49 "35-38 look good", after he had seen them as
examples 35 to 38 on the page (from PR 3594 on). For loops and routes alike. Not built where not said.

1. From a moon of one planet to a moon of another (Mun to Ike, example 35): sections 10 and 11 together. The ship leaves when
   the first moon is back in place, on a path aimed so that the second one is in place on arrival.
2. A station or ship in an orbit round the Sun (example 36): it is timed like a planet, with a new path for every window.
   Built 2026-12-25, at either end or on the way, also from one such station to another: the path is aimed at where the station
   is then, and beside it the ship does what it did there, for up to days, turned along with the station's orbit. The time docked
   is as long as the way on needs. Not built: a flight that starts in an orbit round the Sun without a station and goes to one
   and to no planet; two such stations met without leaving the first (a route between two that go round side by side leaves when
   both stand as they did); and a docked time that a route's Trim changes.
3. Two ships of the same mission that part and meet again, such as a lander and its mother ship (example 37): they stay
   together as recorded, and laps are added or trimmed for both at once. Built 2026-12-24: laps change only where the other
   ship is not there, stands on the ground for good or goes round an orbit of its own that is back in place after them.
   The same between two stations, for the laps on the way, docked and circling; the stations themselves are not such ships.
4. A slingshot past a moon (Tylo on arrival at Jool, example 38): like a slingshot past a planet, so the moon has to be in
   place too. The page draws the bend at the moon in a simple form. Built 2026-12-25 for one moon passed before a dock with a
   level station round its planet (within about 1.4 degrees of the equator), also when the ship circled or landed at that moon:
   it arrives up to one lap of the moon later, on a turn that has both in place. Not built: a station tilted further, for the
   turn that keeps the moon in place moves the path off it; and a flight that comes back to the moon after the dock.
   Built 2026-12-27 for a landing on the planet instead of the dock ("A turned way in").

A flight that ends in an orbit round the Sun with no station there leaves from the recorded ground, on any day (built for loops).

**Outer Planets Mod** (12-24, all proposed). The same rules hold there; aiming is nearly free because the flights are long. What is new, all
from the general rule: a moon of a moon (Tal) is put in place after the outer one (G3); a moon that goes round backwards (Thatmo) does
not keep one side to its planet, so a direct landing there turns its way in; two moons on one orbit (Polta and Priax) always fit (G2); a planet
that turns almost with its moon (Plock and Karen, 5 degrees apart in a year) would not be waited for, the way in is turned; 24 ships at once to Neidon and 52 to
Plock would be too many, so every 2nd and every 3rd window is flown (G6). Eeloo is a moon of Sarnus there, so the 30 years count as in G3. Examples 59 to 71. No such route was flown in the game.

**Larger planets** (12-28, G9). JNSQ and a system 2.5 times larger follow the same rules; only the three speeds of G9 grow. Examples 75 to 85. At 2.5 times a looped landing on Duna, a loop to a Minmus station and base and a route from a Mun station to a Minmus station flew green (12-28, 12-29), and in JNSQ a looped landing on Edna, a loop to a Minmus station and base and a route from the launch pad to a Minmus station (12-30).

Open before this check and still so, in their own sections: how far a ship may be moved sideways to a tilted station (2), a rest shorter than one lap of
Station A (9), and what the 2% is measured on.

## Where the rules are built

Design: `docs/parsek-logistics-supply-routes-design.md` section 8 (routes) and
`docs/dev/design-mission-periodicity.md` (loops). Plan of the circling and ground launch rules:
`docs/dev/plans/plan-route-catch-up-hop.md`. Order of the work, for
loops and routes together: `docs/dev/plans/plan-one-launch-planner.md`.
