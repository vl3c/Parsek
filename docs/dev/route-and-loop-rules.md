# Rules for supply routes and looped missions, situation by situation

The one list of how a replayed flight is timed and shaped. The owner decides here and on the
[simulator](https://vl3c.github.io/Parsek/); then the design docs are updated, then the game is built.
Last changed: 2026-12-24.

How to read it:

- **Today** is what the game on `main` does, read from its code. It is not a decision.
- **Decided** is the owner's word, with its date (UTC). Nothing else goes in that row.
- **Open** is what still needs his word, and proposals.
- Loops and routes follow **the same timing rules in every situation** (12-23 21:04): what he ruled for one also counts
  for the other. Kept apart, for routes only: circling between stations for up to 2% extra fuel, stops of 10 seconds,
  and one ship at a time. "Same as routes" or "Same as loops" in a Decided cell stands on this ruling.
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
   deliveries flies a better mission.
4. The player has to see the time between two deliveries when he creates the route: a slingshot route may fly once in 6 years.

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
| **Decided** | A loop switched on just after its launch time shows nothing until the next launch (12-23 12:07). | One ship at a time per route (12-23 13:50). A trip longer than the time between two windows launches at every window (12-20, not built). |
| **Decided** | Long waits are cut: "One lap, for every kind of wait" (12-23 19:16). See `long-wait`. | Same as loops (12-23 21:04). A stop in orbit is cut to the minimum, 10 seconds (12-23 16:28); for a loop that one is about one lap. A stop on the ground is 10 seconds for both. Every trip goes forward, there is no return leg (12-23 16:29). |
| **Decided** | | The 2% is "for certain segments like transfers between same-body stations". The new path between two planets is "a special rule", which "can use more or less fuel than what the flown mission did": the two are separate (12-23 19:51). |
| **Decided** | A flight that went off directly from the launch or landed directly on arrival gets a path between the planets that is aimed for its ground (12-23 20:29). Where that cannot be done for a landing, the recorded way in is turned to its place (12-23 21:15). The wait at the edge of a planet's space stays as the last resort: "we still need it for the 'as flown' mission loops, to get them to work", when a flight went off directly from the launch or landed directly on arrival (12-23 20:21). For a direct landing the turned way in has since replaced that wait (12-23 21:15). | Same as loops (12-23 21:04). "If we can remove the SOI wait then it should be replaced": the ship circles at the planet it leaves and at its target instead (12-23 20:21). |
| **Open** | | What the 2% is measured on. Today it is 2% of the speed of Station A's orbit, per trip. |

One launch planner serves both (12-23 19:09). Recordings themselves are never changed.

## Where a wait goes

A trip works when everything it touches is in place at the same time: the ground or the station it leaves, the two
bodies, and the station or the ground it arrives at. When they do not fit together, the ship waits somewhere. This
section says where, for every situation below and for any new one. Each line says whether it is decided.

For loops and routes alike (12-23 21:04), the first one that is possible:

1. Turn the whole path, so that there is nothing to wait for (12-23 17:08, 17:13 and 19:15).
2. Wait docked at the stop before (12-20 14:43).
3. Add or trim laps in an orbit that the recording has: at the body it leaves until the two bodies are in position, at the
   target until the station comes round (12-23 20:17 and 20:21). Before a landing from a level orbit less than one lap (12-23 23:15).
   Loops fly whole laps of the orbit as it was flown. Routes may also change the length of a lap, for up to 2% extra fuel.
4. Aim the new path between the planets, when the recording has no orbit at that end: it leaves or arrives when the ground
   there is in the right spot (12-23 20:23 and 20:29). The flown launch and landing keep their shape and are only turned.
5. For a landing without an orbit first, where aiming cannot do it (Moho; Gilly and Minmus from another planet, where the moon
   itself has to be in place already; and windows where it costs too much): turn the
   recorded way in, from the edge of the target's space down to the ground, until it ends at its landing place. "Rotate the Moho SOI
   entry trajectory so it aims straight at the landing spot", "basically identical to how it was recorded, but rotated to
   align" (12-23 21:15). See "A turned way in" below.
6. Wait at the edge of the planet's space, as today (12-23 20:21): in loops for the rest of a lap in line 3, and when leaving
   for windows where aiming costs too much, at most 6 hours (12-22 18:03). A real ship cannot stand still there, so this is only
   for what lines 1 to 5 cannot solve.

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
only for a turned way in: a ship that leaves a planet still does not jump (12-22 18:03), except past a moon (section 12).

**Today** (PR of 2026-12-24): built for landings on a planet, in loops and routes. The game also jumps where the path
to the turned way in would leave the planets' plane steeply, so on the recorded Moho flight 12 of 21 windows jump and
one of them has a corner below 90 degrees (69). Moons, tilted orbits before the landing and aiming at Duna are not built.

So every window can be flown on its cheapest path. In the estimate above the ship comes from outside in 12 of the 23
windows and jumps in 11. No fuel is spent to make a corner smaller or to avoid a jump. Decided, 12-23 21:20: the path
changes there from the Sun's space to the planet's, "there's really no line which continues, so its easy to hide". The
page (from PR 3594 on) does the same and says so when a corner is above 90 degrees.

Edge cases, by what the recording shows at each end:

| The recording | As flown (loops) | Ideal (routes) |
|---|---|---|
| Leaves the ground, circles, then goes to another planet | Laps in that orbit, the rest at the edge. Decided, 12-23 20:21. | Launches with its ground back in place, then laps in that orbit. Decided, 12-23 20:17 (examples 7 and 8). |
| Leaves the ground and goes directly to another planet | Same as routes. Decided, 12-23 20:29. | Leaves at the launch site's best moment near the window, at most 3 hours off, on a new path aimed for that. Decided, 12-23 20:23. |
| Leaves a station for another planet | Leaves the real station: waits docked for whole laps. Same as routes, without circling (12-23 21:04). | Circles beside the station. Decided, 12-23 20:21. |
| Leaves a moon for another planet | The moon has to be back in its place first. From Minmus decided, 12-22 18:03. | Same as loops (12-23 21:04). The simulator takes the cheapest path of each window that has the moon in place. |
| Arrives in orbit, then docks | Laps in that orbit, the rest at the edge of the target's space. Decided, 12-23 20:21. | Laps until the station comes round. Decided, 12-23 20:17. |
| Arrives in orbit, then lands | The same. | From a level orbit: lands within one lap (12-23 23:15, replaces the laps of 12-23 20:17). Once per lap the ship passes the point where its recorded way down begins, whatever the latitude of the place. A tilted orbit: laps until the landing place has turned under the ship; where that takes longer than 24 hours (only Moho), the way in is turned instead (proposed). |
| Arrives and lands directly, with no orbit | Same as routes. Decided, 12-23 20:29. | Aims the new path so that the ship arrives when the landing place has turned to the right spot (at Duna at most 9 hours earlier or later), and turns the recorded approach round the planet to match. No wait. Moho turns too slowly for it: there the recorded way in is turned to the landing place (line 5). Decided, 12-23 20:23 and 21:15. See "What aiming costs" below. |
| Lands on a body that always shows its planet the same side (Mun, Ike and all five moons of Jool; not Minmus and Gilly, which turn once in 11.2 and 7.8 hours) | Nothing to wait for on arrival: once the moon is in place, so is the landing place, also from another planet (Tylo). | The same. |
| Goes straight to a moon of another planet | Same as routes: the new path is aimed so that the moon is in place on arrival. Decided, 12-23 20:36. | The cheapest path of each window that has the moon in place, then laps until the station comes round. Decided, 12-23 20:36. |
| Goes to a moon of another planet, with an orbit round that planet on the way | Keeps that orbit, and waits there until the moon is in place, then flies on as recorded. The windows no longer depend on the moon. Decided, 12-23 20:36. | Keeps that orbit too, and circles there until the moon is in place. Decided, 12-23 20:44 (it replaces 20:36, when a route was to fly straight to the moon). A player who flies straight to Ike saves about 640 m/s against an orbit round Duna on the way (page's model, without air braking). |
| Passes other planets on the way (a slingshot) | See `fits-no-rule`. | The same as loops. Decided, 12-23 20:44. |
| Goes from one moon to another moon of the same planet | Aims a new path, as between planets. Decided, 12-23 21:05. | The same. Decided, 12-23 21:05. |
| Stays round one planet (its stations, its ground) | Never the edge: turn, or wait docked. | Never the edge: turn, wait docked, or circle. |
| Two ends that never fit within the search | Takes the closest launch, as today (not a ruling). | The same (not a ruling). |

**What aiming costs.** The planner thread's check with the real orbits (12-23, outside the game, 6 windows per planet, extra
m/s for moving the arrival by up to half a turn of the target, then for moving the launch by up to 3 hours too):

| Target | Arrival moved | Launch moved too |
|---|---|---|
| Duna | 0.1 | 0.3 |
| Eve | 1 to 3, one window 10 | 3, one window 27 |
| Dres | under 0.1, one window 97 | under 0.5, one window 3,800 |
| Jool, Eeloo | under 0.3 | under 0.5, one Jool window 39 |
| Moho | thousands | thousands |

So the planner has to check the cost at every window, and take a nearby path or fall back where it is high. Moons of other
planets were not checked with the real orbits. Aiming handles one target clock: a landing place or a station, not a landing
place and a moon together. In the game since 2026-12-24 for a landing on a planet, loops and routes alike: the path
round the Sun is aimed for an arrival up to one day of the target later, never earlier, so that the landing keeps its
place on the loop's clock and no launch comes closer to the one before it. The limit is 100 m/s of extra fuel at each
window; above it the recorded way in is turned to its place (line 5). Stations and moons still wait at the edge.

The page (from PR 3594 on) has loiter orbit switches on every stop ("Loiter orbit" or "No loiter orbit", owner 12-23 22:33): on arrival, before leaving,
and on the last trip round the planet on the way to its moon. They say what the recorded flight did. A grey switch cannot be changed on that route.
On the page, an aimed path between two planets or two moons may cost at most 100 m/s more than the path with the orbits, or the orbit
is flown after all, and a landing turns its way in; round one planet the limit is the 2%. The 100 m/s is an assumption of the page, not a ruling (open).

## 1. `ground-to-orbit`: from the ground to an orbit, no station

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits for whole turns of the planet, so the launch site is back in place. | Same. |
| **Decided** | Takeoff stays exactly on its recorded ground (general rule). | Ground start and end points stay exact in every replay (12-23 17:10). |

## 2. `ground-to-station`: from the ground to a station round the same body

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits for a day when the station is back at its recorded place. May add up to 10 laps in the parking orbit. | Launches whenever the station passes over the launch site, with the whole flight turned. No extra fuel. The old windows stay for a second station, a stop on the ground on the way, or a flight that leaves the body. |
| **Decided** | Same as routes (12-23 21:04). Not built. | Launches whenever the station passes over the launch site, with the whole flight turned. No circling (12-23 17:13 and 17:31), confirmed on the simulator (12-23 19:17, and as example 1 at 19:59). Built. The flown path stays, also a wasteful one: the coast to the station is repeated as recorded (12-23 21:05). |
| **Open** | Same question. | A station whose orbit is tilted: how far the ship may be moved sideways. Today it is about 16 km for a low station (2% of the station's speed); not his ruling. |

A flight from the ground to another place on the ground of the same body leaves at once and flies as
recorded, confirmed on the simulator (example 2, 12-23 19:59).

## 3. `station-to-station`: from Station A to Station B round one body

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | A is not timed, so the ship can leave where A is not. It waits for B at its recorded place. When both stations come from other missions, B is not timed either. | Leaves the real A, then circles until B is in place. At most 2% extra speed. |
| **Decided** | Wait until A and B line up as in the flight, then turn the flown path. The ship leaves the real A and docks at the real B, no circling. When they never line up (tilted or almost equal orbits) only B is timed, as today (12-23 19:15). | Circle until B is in place, up to 2% extra fuel, for every such route (12-23 11:31). Built. |
| **Open** | | Station A without a tank to pay the extra fuel. |

## 4. `next-station`: on to a third station, or back to A, round the same body

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | As recorded. | Waits docked, or circles, until the next station is in place. |
| **Decided** | Same as routes, without circling (12-23 21:04). Not built. | Waits docked at B until C is in place (12-20 14:43). |

## 5. `orbit-to-landing`: from an orbit to a landing on the same body

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits for whole turns of the body, with the station it leaves also back near its recorded place (when the undock is in the replayed part; not flown yet). After added laps it lands beside its place, which is a known bug. | Same. |
| **Decided** | Landing stays exactly on its recorded ground (general rule). | Landings stay exact (12-23 17:10 and 19:12). |

## 6. `planet-to-own-moon`: between a planet and its own moon

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | From the ground: leaves when the moon stands over the launch site as recorded, with the whole flight turned; to the Mun every 7 hours. A flight from orbit leaves at any time, or at each lap of the moon when several of its ships fly at once or when the moon's orbit is oval (Ike). A flight that meets a station waits until the moon is back at its recorded place and the launch site fits. | Same. Station A is not timed. |
| **Decided** | Same as routes, without circling (12-23 21:04). Built without stations. | Turn the whole path to where the moon is now (12-23 17:08). The 2% rule holds here too (12-23 14:00). Confirmed on the simulator from the ground to a Mun station and a Mun base (examples 3 and 4, 12-23 19:59). Built without stations. |

For Minmus see `planet-to-tilted-moon`.

## 7. `moon-to-moon`: between two moons of one planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits until both moons are back at their recorded places. | Same. |
| **Decided** | A new path is aimed between the two moons, as between planets: a tour such as Laythe to Bop can launch often, and the path between the moons bends a little to meet them (12-23 21:05, replacing the ruling of 11-07). Not built. | The same (12-23 21:05). Circling at either end may cost 2% (12-23 14:00). Not built. |

## 8. `planet-to-planet`: from one planet to another

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | A new path for every transfer window, at the true windows, so they do not drift. The ship leaves up to 6 hours early (from Kerbin) and waits at the edge of the launch planet's space, then waits at the target's edge for the station or the moon. A landing on a planet does not wait there: the ship arrives up to one day of the target later, when the landing place has come round. A landing on Moho, and one on a window where that costs more than 100 m/s, turns its recorded way in to its place. A landing that cannot be turned (one that drops a lander there, or passes a moon on the way in) still waits at the edge. A landing with no room in its window for that later arrival or wait flies every 2nd to 4th window. The windows are still rounded to whole days of the launch planet, and drift, for a flight that starts from or docks at a station there, that passes or starts at a moon there but is aimed from the planet, that starts at a planet with a very long day (Moho), or that has no room in its window for the waits. One that already runs finishes the run under way as it started, then follows these rules. | Same. |
| **Decided** | Leaves with no jump (12-22 18:03). The wait is laps in an orbit that was flown, or a new path aimed for the ground. A direct landing that cannot be aimed turns its recorded way in (12-23 21:15). The edge is the last resort, when leaving for at most 6 hours (12-23 20:21 and 20:29, see "Where a wait goes"). A flight to a tilted planet may bend slightly on the way (12-22 18:04). Loops keep to the best windows (12-23 12:09), also those that already run (12-23 21:04). | A new path for every launch window, then circling at the target until the station or the landing place fits: confirmed on the simulator from the ground to a Duna station and a Duna base (examples 7 and 8, 12-23 20:17). The new path is not held to 2% (12-23 19:51). The circling at either end is (12-23 14:00). Exact windows, as loops have, for new routes and for those that already run (12-23 21:04). |

## 9. `station-to-planet`: from a station to another planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | The path is aimed at the planet. Station A is not timed. The windows are rounded to whole days of the launch planet, so they drift. | Same. |
| **Decided** | Station A is timed too: the ship leaves the real A. Same as routes, without circling (12-23 21:04). Not built. | Circles beside the real A until the window opens. Leaving early and waiting at the edge is out (12-23 20:21). The new path is not held to 2% (12-23 19:51). The circling at either end is (12-23 14:00). |
| **Open** | How the rest is waited that is shorter than one lap of A. The path solver's design: leave at most one lap early and wait it at the edge. | |

## 10. `moon-to-planet`: from a moon to another planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Leaves when the moon is back in place near a window. The path is turned. This works only for a flight that docks at no station, does not land at the other planet and visits no other moon. Else the moon is not timed: a flight that first circled the planet is aimed from there, at windows rounded to whole days, which drift; one that left straight from the moon is flown as recorded. | Same. A route always ends at a station or a base, so today its moon is not timed. |
| **Decided** | From Minmus: leaves when Minmus is back in place, one launch per window (12-22 18:03). | Same as loops (12-23 21:04). Not built. |

## 11. `planet-to-far-moon`: to a moon of another planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Aimed at the planet, then waits at its edge for the moon. A station round that moon is not timed. | Same. |
| **Decided** | Straight to the moon: the new path is aimed so that the moon is in place on arrival. With an orbit round the planet on the way: it waits there for the moon (12-23 20:36). A station round that moon is timed too, as for routes (12-23 21:04). Not built. | Straight to the moon: the cheapest path of each window that has the moon in place, then laps until the station comes round (12-23 20:36). With an orbit round the planet on the way: it keeps that orbit and circles there until the moon is in place (12-23 20:44). Not built. |

## 12. `past-a-moon`: a flight that passes a moon of its launch planet on the way out

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Decided** | Cannot be turned, so it waits beside Kerbin and jumps once (12-23 12:09). | Same as loops (12-23 21:04). |

## 13. `burn-round-the-sun`: a big burn on the way between two planets

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | A new path aimed from that burn. Where that cannot be done, the older way of aiming, or as recorded. | Same. |
| **Open** | Not discussed yet. | Not discussed yet. |

## 14. `fits-no-rule`: gravity assists, or the way back in the same recording

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | As recorded. | Same. |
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

### Rare alignments (line 4 decided 12-23 22:23 and 23:15, the other lines proposed)

Asked by him, 12-23 21:54 and 21:55: "how do we loop a fly-by of 2-3 Jool moons which were aligned?", "lets find some rules to
make the best of a bad situation".

1. Everything near one planet is one piece: the pass by the planet and by its moons. It keeps its shape and is only turned. The
   arcs between two moons may bend a little, as in section 7.
2. The arcs round the Sun between the pieces are aimed anew for every launch, and may take more or less time than recorded.
3. What still does not fit is hidden at the edge of a planet's space, as at Moho: a corner, and above about 90 degrees the icon
   jumps. The speed there may differ too. No fuel is counted, and no path goes through a planet.
4. A loop flies every launch that fits cleanly: a corner of at most 10 degrees and speeds that differ by at most 1,000 m/s in all
   (12-23 23:15 "ok, reasonable"). When none comes within 20 years, it flies the best one
   of those 20 years. So every loop flies, and no part is left out. 12-23 23:20: "use 20 years max then" (replaces the 10 years of 22:23).
   The years count for every trip, also between two planets with rare windows. The corner and the speeds decide only for flights
   that pass another planet or moon on the way: a direct landing (Moho) flies every window, whatever its corner. For Eeloo the limit is 30 years (12-23 23:21: "for Eeloo in
   particular you can push it up to 25 or 30"): Jool and Eeloo have one window in 34 years.
5. A pass that hardly bent the path (less than about 5 degrees) does not hold up a launch.
6. There and back in one recording: the stay is cut only as far as the way home still works. With two planets only, such a
   flight fits at every window.
7. A flight past the Mun on the way out leaves up to 3.2 days earlier or later, when the Mun is in place, with no wait and no jump
   (it would replace section 12).
8. An end that is nowhere (out of the solar system, into the Sun) needs nothing in place: any launch will do. An asteroid that
   still flies is timed like a station round the Sun; one that is gone counts for nothing.
9. A ship that splits up: every ship gets its own pieces, and the shared part leaves at the launch that is best for all of them.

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

"Fits closely": the speeds at the edges differ by at most 1,000 m/s in all. In the best launch of 10 years they differ by about 4,000 m/s
for Eve, Duna, Jool (median).

Jool's moons: Laythe, Vall and Tylo go round 4, 2 and 1 times in the same 9.8 days, so all three are back in place every
9.8 days (this drifts by some 60 degrees in 100 years). That pass can be flown exactly at every window. What changes is the side the ship comes from, by 35
degrees per window (1.1 years); it is within 15 degrees every 13 years on average, 23 at most.

## 15. `long-wait`: a long wait in the recording

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Round one planet, laps are cut only to meet a station or a moon. Between planets, a parking orbit is already cut to one lap, or up to about 10 before a landing. A stop on the ground is cut to 10 seconds for each dock in it, when everything before it or everything after it stays on the ground too; with a flight on both sides it is played as recorded, and so is every stop of a flight between planets. | A stop on the ground is cut as for loops. A stop in orbit may keep up to one lap. Between planets, a parking orbit is cut as for loops. |
| **Decided** | A parking orbit or a wait docked in orbit: about one lap. Drifting round the Sun: only the last part of a turn. Landed and idle: about 10 seconds, once per stop, also when the ship docked there several times (12-19 17:20). More stays only where a landing, a dock or a launch window needs it (12-23 19:16). Not built. | Stops are cut to 10 seconds (12-23 16:28), once per stop, not per dock (12-19 17:20). Other waits: same as loops (12-23 21:04). |

## 16. `planet-to-tilted-moon`: to or from a moon on a tilted orbit (Minmus 6 degrees, Pol 4, Gilly 12, Bop 15)

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits until the moon is back at its recorded place, about 50 days. | Same. |
| **Decided** | Same as routes (12-23 21:04). Not built. | "Add an inclination change step after reaching circular orbit, and then going directly to Minmus, then circle in orbit to meet the station" (12-23 20:02). The 2% limit does not count here: "its an ideal route path" (12-23 20:04). The plane is changed on the way to Minmus, for at most 41 m/s, not in the low orbit, where it costs 235 m/s (12-23 20:07). The way back from Minmus follows the same rule (12-23 20:07). Not built. |
| **Decided** | Same as routes. | Gilly, Bop and Pol the same way, with one burn on the way: "mid-flight correction burn?" (12-23 21:52). Not built. |

What that burn costs, on round orbits (page's model): from a low orbit round the planet at most 41 m/s for Minmus, 130 for Pol,
160 for Gilly and 560 for Bop, and nearly nothing when the moon crosses the level of the ship's orbit on arrival. Straight from
another planet it is only a few m/s (an estimate; the page does not show it), because a small push halfway moves the arrival
point a long way. The orbits of Gilly, Bop and Pol are also stretched: the path is aimed at where the moon really is then.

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
examples 35 to 38 on the page (from PR 3594 on). For loops and routes alike. Not built.

1. From a moon of one planet to a moon of another (Mun to Ike, example 35): sections 10 and 11 together. The ship leaves when
   the first moon is back in place, on a path aimed so that the second one is in place on arrival.
2. A station or ship in an orbit round the Sun (example 36): it is timed like a planet, with a new path for every window.
3. Two ships of the same mission that part and meet again, such as a lander and its mother ship (example 37): they stay
   together as recorded, and laps are added or trimmed for both at once.
4. A slingshot past a moon (Tylo on arrival at Jool, example 38): like a slingshot past a planet, so the moon has to be in
   place too. The page draws the bend at the moon in a simple form.

Open before this check, in their own sections: a big burn round the Sun (13),
stations in a tilted orbit (2), a rest shorter than one lap of Station A (9), a Station A without a
tank (3), what the 2% is measured on, and the 100 m/s limit for aiming.

## Where the rules are built

Design: `docs/parsek-logistics-supply-routes-design.md` section 8 (routes) and
`docs/dev/design-mission-periodicity.md` (loops). Plan of the circling and ground launch rules:
`docs/dev/plans/plan-route-catch-up-hop.md`. Order of the work, for
loops and routes together: `docs/dev/plans/plan-one-launch-planner.md`.
