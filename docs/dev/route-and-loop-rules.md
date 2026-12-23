# Rules for supply routes and looped missions, situation by situation

The one list of how a replayed flight is timed and shaped. The owner decides here and on the
[simulator](https://vl3c.github.io/Parsek/); then the design docs are updated, then the game is built.
Last changed: 2026-12-23.

How to read it:

- **Today** is what the game on `main` does, read from its code. It is not a decision.
- **Decided** is the owner's word, with its date (UTC). Nothing else goes in that row.
- **Open** is what still needs his word, and proposals.
- A decision for loops is not copied to routes, or back, until he confirms it.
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

## Rules for every situation

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Decided** | Keep the shape that was flown, however odd. Only shift or turn it so that it fits (12-23 19:11). A loop pays no fuel. | Keep the mission that was flown and optimize it: see "The design rule" (12-23 20:44). Launches, docks and landings stay exact, and circling may cost 2% (12-23 19:12). |
| **Decided** | A loop switched on just after its launch time shows nothing until the next launch (12-23 12:07). | One ship at a time per route (12-23 13:50). A trip longer than the time between two windows launches at every window (12-20, not built). |
| **Decided** | Long waits are cut: "One lap, for every kind of wait" (12-23 19:16). See `long-wait`. | A stop is cut to the minimum, 10 seconds (12-23 16:28). Every trip goes forward, there is no return leg (12-23 16:29). |
| **Decided** | | The 2% is "for certain segments like transfers between same-body stations". The new path between two planets is "a special rule", which "can use more or less fuel than what the flown mission did": the two are separate (12-23 19:51). |
| **Decided** | A flight that went off directly from the launch or landed directly on arrival gets a path between the planets that is aimed for its ground (12-23 20:29). The wait at the edge of a planet's space stays as the last resort: "we still need it for the 'as flown' mission loops, to get them to work", when a flight went off directly from the launch or landed directly on arrival (12-23 20:21). | No wait at the edge of a planet's space: "if we can remove the SOI wait then it should be replaced". The ship circles at the planet it leaves and at its target instead (12-23 20:21). |
| **Open** | | What the 2% is measured on. Today it is 2% of the speed of Station A's orbit, per trip. |

One launch planner serves both (12-23 19:09). Recordings themselves are never changed.

## Where a wait goes

A trip works when everything it touches is in place at the same time: the ground or the station it leaves, the two
bodies, and the station or the ground it arrives at. When they do not fit together, the ship waits somewhere. This
section says where, for every situation below and for any new one. Each line says whether it is decided.

**Ideal (routes)**, the first one that is possible:

1. Turn the whole path, so that there is nothing to wait for (decided, 12-23 17:08 and 17:13).
2. Wait docked at the stop before (decided, 12-20 14:43).
3. Circle at the body it leaves, until the two bodies are in position (decided, 12-23 20:21).
4. Circle at the target, until the station comes round or the landing place has turned under the ship
   (decided, 12-23 20:17 and 20:21).

Between planets, a recording that has no orbit at one end is aimed instead: the new path leaves or arrives when the ground
there is in the right spot (decided, 12-23 20:23). It never stands still at the edge of a planet's space: a real ship
cannot do that (decided, 12-23 20:21).

**As flown (loops)**, the first one that is possible:

1. Turn the whole path (decided for two stations, 12-23 19:15; open for the other situations).
2. Add or trim laps in an orbit that the recording has at that end (decided, 12-23 20:21). They are whole laps of the
   orbit as it was flown, so a rest shorter than one lap is still waited at the edge (how it works out, not a ruling).
3. When the recording went off directly from the launch or landed directly on arrival: aim the new path between the
   planets, so that the ship leaves or arrives when the ground there is in the right spot (decided, 12-23 20:29).
   The flown launch and landing keep their shape and are only turned.
4. Wait at the edge of the planet's space, as today (decided, 12-23 20:21): for Moho, for windows where aiming costs
   too much, and for the rest of a lap in line 2. Leaving, at most 6 hours (decided, 12-22 18:03).

A loop never gets an orbit that was not flown: it keeps its shape (decided, 12-23 19:11).

Edge cases, by what the recording shows at each end:

| The recording | As flown (loops) | Ideal (routes) |
|---|---|---|
| Leaves the ground, circles, then goes to another planet | Laps in that orbit, the rest at the edge. Decided, 12-23 20:21. | Launches with its ground back in place, then laps in that orbit. Decided, 12-23 20:17 (examples 7 and 8). |
| Leaves the ground and goes directly to another planet | Aims the new path for the launch site, as a route does; the edge only as the last resort. Decided, 12-23 20:29. | Leaves at the launch site's best moment near the window, at most 3 hours off, on a new path aimed for that. Decided, 12-23 20:23. |
| Leaves a station for another planet | Open: today the station is not timed. | Circles beside the station. Decided, 12-23 20:21. |
| Leaves a moon for another planet | The moon has to be back in its place first. From Minmus decided, 12-22 18:03. | Open. The simulator takes the cheapest path of each window that has the moon in place. |
| Arrives in orbit, then docks | Laps in that orbit, the rest at the edge of the target's space. Decided, 12-23 20:21. | Laps until the station comes round. Decided, 12-23 20:17. |
| Arrives in orbit, then lands | The same. | Laps until the landing place has turned under the ship. Decided, 12-23 20:17 (example 8). |
| Arrives and lands directly, with no orbit | Aims the new path for the landing place, as a route does; the edge only for Moho and windows that cost too much. Decided, 12-23 20:29. | Aims the new path so that the ship arrives when the landing place has turned to the right spot (at Duna at most 9 hours earlier or later), and turns the recorded approach round the planet to match. No wait. Moho turns too slowly for it: an orbit before the landing. Decided, 12-23 20:23. See "What aiming costs" below. |
| Lands on a body that always shows its planet the same side (Mun, Ike; not Minmus, which turns once in 11.2 hours) | Nothing to wait for on arrival from that planet. | The same. |
| Goes straight to a moon of another planet | Aims the new path so that the moon is in place on arrival. Decided, 12-23 20:36. | The cheapest path of each window that has the moon in place, then laps until the station comes round. Decided, 12-23 20:36. |
| Goes to a moon of another planet, with an orbit round that planet on the way | Keeps that orbit, and waits there until the moon is in place, then flies on as recorded. The windows no longer depend on the moon. Decided, 12-23 20:36. | Keeps that orbit too, and circles there until the moon is in place. Decided, 12-23 20:44 (it replaces 20:36, when a route was to fly straight to the moon). A player who flies straight to Ike saves about 640 m/s against an orbit round Duna on the way (page's model, without air braking). |
| Passes other planets on the way (a slingshot) | See `fits-no-rule`. | The same as loops. Decided, 12-23 20:44. |
| Stays round one planet (its stations, its ground, its moons) | Never the edge: it waits before it leaves. | Never the edge: turn, wait docked, or circle. |
| Two ends that never fit within the search | Takes the closest launch, as today. | The same, open. |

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
place and a moon together. It is planned, not in the game: today the arrival is fixed on the loop clock,
and both loops and routes still wait at the edge.

The page (from PR 3594 on) has a switch for the orbit at the start of a route, one for the orbit at its end, and one for an orbit round the
planet on the way to its moon. They say what the recorded flight did: with the switch on it had that orbit, with the switch
off it had none. On the page, an aimed path between two planets may cost at most 100 m/s more than the path with the orbits, or the orbit
is flown after all; round one planet the limit is the 2%. The 100 m/s is an assumption of the page, not a ruling (open).

## 1. `ground-to-orbit`: from the ground to an orbit, no station

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits for whole turns of the planet, so the launch site is back in place. | Same. |
| **Decided** | Takeoff stays exactly on its recorded ground (general rule). | Ground start and end points stay exact in every replay (12-23 17:10). |

## 2. `ground-to-station`: from the ground to a station round the same body

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits for a day when the station is back at its recorded place. May add up to 10 laps in the parking orbit. | Launches whenever the station passes over the launch site, with the whole flight turned. No extra fuel. The old windows stay for a second station, a stop on the ground on the way, or a flight that leaves the body. |
| **Decided** | | Launches whenever the station passes over the launch site, with the whole flight turned. No circling (12-23 17:13 and 17:31), confirmed on the simulator (12-23 19:17, and as example 1 at 19:59). Built. The launch and the ascent are flown as recorded; then "we probably need a synthetic trajectory from space coasting to the destination, in case the original mission was more inefficient with the encounter" (12-23 19:17). The new path is not built. |
| **Open** | Turn the flight in the same way? It fits the general rule for loops. | Where the recorded docking takes over from the new path. When the recorded path is already good enough to keep. Whether a run is then charged the fuel that was flown or the fuel of the new path. |
| **Open** | | A station whose orbit is tilted: how far the ship may be moved sideways. The 16 km used now is not his ruling. |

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
| **Decided** | | Waits docked at B until C is in place (12-20 14:43). |
| **Open** | Not discussed yet. | |

## 5. `orbit-to-landing`: from an orbit to a landing on the same body

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits for whole turns of the body, with the station it leaves also back near its recorded place (when the undock is in the replayed part; not flown yet). After added laps it lands beside its place, which is a known bug. | Same. |
| **Decided** | Landing stays exactly on its recorded ground (general rule). | Landings stay exact (12-23 17:10 and 19:12). |

## 6. `planet-to-own-moon`: between a planet and its own moon

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits until the moon is back at its recorded place and the launch site fits. | Same. Station A is not timed. |
| **Decided** | | Turn the whole path to where the moon is now (12-23 17:08). The 2% rule holds here too (12-23 14:00). Confirmed on the simulator from the ground to a Mun station and a Mun base (examples 3 and 4, 12-23 19:59). Not built. |
| **Open** | Turn the path, or keep waiting for the moon? | For Minmus see `planet-to-tilted-moon`. |

## 7. `moon-to-moon`: between two moons of one planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits until both moons are back at their recorded places. | Same. |
| **Decided** | | The 2% rule holds here too (12-23 14:00). |
| **Open** | Not discussed yet. | Turn the whole path when both moons stand to each other as in the flight? The simulator shows this as the plan. |

## 8. `planet-to-planet`: from one planet to another

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | A new path for every transfer window. The ship leaves up to 6 hours early and waits at the edge of the launch planet's space, then waits at the target's edge for the landing place, the station or the moon. | Same path, but the windows are rounded to whole Kerbin days, so they drift. |
| **Decided** | Leaves with no jump (12-22 18:03). The wait is laps in an orbit that was flown, or a new path aimed for the ground; the edge, for at most 6 hours, is the last resort (12-23 20:21 and 20:29, see "Where a wait goes"). A flight to a tilted planet may bend slightly on the way (12-22 18:04). New loops keep to the best windows, loops from before 1.0.6 keep their clock (12-23 12:09). | A new path for every launch window, then circling at the target until the station or the landing place fits: confirmed on the simulator from the ground to a Duna station and a Duna base (examples 7 and 8, 12-23 20:17). The new path is not held to 2% (12-23 19:51). The circling at either end is (12-23 14:00). |
| **Open** | | Exact windows for new routes, as loops have. |

## 9. `station-to-planet`: from a station to another planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | The path is aimed at the planet. Station A is not timed. | Same. |
| **Decided** | | Circles beside the real A until the window opens. Leaving early and waiting at the edge is out (12-23 20:21). The new path is not held to 2% (12-23 19:51). The circling at either end is (12-23 14:00). |
| **Open** | Time Station A? | |

## 10. `moon-to-planet`: from a moon to another planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Leaves when the moon is back in place near a window. The path is turned. | The path is aimed, not timed to the moon. |
| **Decided** | From Minmus: leaves when Minmus is back in place, one launch per window (12-22 18:03). | |
| **Open** | | Time it to the moon, as loops do? |

## 11. `planet-to-far-moon`: to a moon of another planet

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Aimed at the planet, then waits at its edge for the moon. A station round that moon is not timed. | Same. |
| **Decided** | Straight to the moon: the new path is aimed so that the moon is in place on arrival. With an orbit round the planet on the way: it waits there for the moon (12-23 20:36). Not built. | Straight to the moon: the cheapest path of each window that has the moon in place, then laps until the station comes round (12-23 20:36). With an orbit round the planet on the way: it keeps that orbit and circles there until the moon is in place (12-23 20:44). Not built. |
| **Open** | Time the station round that moon? | |

## 12. `past-a-moon`: a flight that passes a moon of its launch planet on the way out

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Decided** | Cannot be turned, so it waits beside Kerbin and jumps once (12-23 12:09). | |
| **Open** | | Same as loops? |

## 13. `burn-round-the-sun`: a big burn on the way between two planets

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | A new path aimed from that burn. | The older way of aiming, or as recorded. |
| **Open** | Not discussed yet. | Not discussed yet. |

## 14. `fits-no-rule`: gravity assists, or the way back in the same recording

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | As recorded. | Same. |
| **Decided** | Keeps the mission as it was flown (12-23 19:11). "KSC to Eve slingshot to Duna airbrake to Ike.. we need to be able to loop it trimmed but accurately" (20:39). "We just trim the loitering and do a mid-flight correction to adjust the timing, i think thats the best way to keep the original mission profile" (20:41). | The same as loops: a slingshot is part of the mission (12-23 20:44). |
| **Open** | How far the planets may be from where they were. | Same question. |

How it works out for a loop, as put to him before the ruling of 20:41:

1. It launches when all the planets that the flight used are close to where they were.
2. Every part near a planet keeps its shape: the launch, the slingshot, the air braking, the arrival. It is only turned.
3. Only the long arcs round the Sun are bent, by a correction on the way, so that they join those parts at the right time.
4. Long coasts are trimmed. Where the flight had an orbit, it waits there for a moon, a station or a landing place.

Kerbin, Eve and Duna come back to almost the same places every 6.4 years, with long gaps when they drift apart: the longest is
about 110 years when each planet may be 10 degrees off, 75 years at 15 degrees and 50 years at 20 (circular orbits).

## 15. `long-wait`: a long wait in the recording

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Round one planet, laps are cut only to meet a station or a moon. Between planets, a parking orbit is already cut to one lap, or up to about 10 before a landing. A stop on the ground is cut to 10 seconds for each dock in it, when everything before it or everything after it stays on the ground too; with a flight on both sides it is played as recorded, and so is every stop of a flight between planets. | A stop on the ground is cut as for loops. A stop in orbit may keep up to one lap. Between planets, a parking orbit is cut as for loops. |
| **Decided** | A parking orbit or a wait docked in orbit: about one lap. Drifting round the Sun: only the last part of a turn. Landed and idle: about 10 seconds, once per stop, also when the ship docked there several times (12-19 17:20). More stays only where a landing, a dock or a launch window needs it (12-23 19:16). Not built. | Stops are cut to 10 seconds (12-23 16:28), once per stop, not per dock (12-19 17:20). |
| **Open** | | A parking orbit round one planet, and other waits on the way: the same as loops? |

## 16. `planet-to-tilted-moon`: between Kerbin and Minmus, whose orbit is tilted by 6 degrees

| | As flown (loops) | Ideal (routes) |
|---|---|---|
| **Today** | Waits until the moon is back at its recorded place, about 50 days. | Same. |
| **Decided** | | "Add an inclination change step after reaching circular orbit, and then going directly to Minmus, then circle in orbit to meet the station" (12-23 20:02). The 2% limit does not count here: "its an ideal route path" (12-23 20:04). The plane is changed on the way to Minmus, for at most 41 m/s, not in the low orbit, where it costs 235 m/s (12-23 20:07). The way back from Minmus follows the same rule (12-23 20:07). Not built. |
| **Open** | Not discussed yet. | The other tilted or stretched moons (Gilly, Bop, Pol). |

## Where the rules are built

Design: `docs/parsek-logistics-supply-routes-design.md` section 8 (routes) and
`docs/dev/design-mission-periodicity.md` (loops). Plan of the circling and ground launch rules:
`docs/dev/plans/plan-route-catch-up-hop.md`. Order of the work, for
loops and routes together: `docs/dev/plans/plan-one-launch-planner.md`.
