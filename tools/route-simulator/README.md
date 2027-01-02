# Supply route simulator

One page that builds a supply route (a start, any number of stops, an end; on the ground or in orbit) in the stock Kerbal
system, with Outer Planets Mod, or among larger planets (stock 2.5 times larger, JNSQ), flies it again and again, and shows every flight phase, every wait and the time between deliveries.

- **Open it:** double click `index.html`. It needs no server and no network.
- **Online:** https://vl3c.github.io/Parsek/ (GitHub Pages, only this one file, `.github/workflows/route-simulator-page.yml`).

The tabs: "Whole routes" (build a route, with its animation under it), "Examples" (the numbered ones), "All trips" (a small graph of the launches of
every trip from one ground or station to another, Ideal and Today's game; a click opens its animation), "Pushed station" (how far a route or a loop follows a station that was
pushed or raised since the flight was recorded, and what the ship does then), "Shared depot" (several routes that load from one depot: who leaves when the
first one takes what it needs, and by the rule that lets every route fly) and "Two stations in detail".

It is a planning tool: all numbers are calculated, none are flown in KSP. Timing rules of routes and loops are decided here
first and kept, situation by situation, in `docs/dev/route-and-loop-rules.md`, then written in the design docs, then built. A PR that changes them in the game updates this page: it writes `src/game.json` again (below).

| Choice in the page | What it is |
|---|---|
| Ideal | The rules of `docs/dev/route-and-loop-rules.md`, built or not. What is not decided there yet is marked "proposed" in the text of the trip |
| Today's game, a numbered example | What the game's own scheduler and replay on `main` do with a test flight of it, as a supply route and as a looped mission, faults included: `src/game.json`, written by `SimulatorGameTests` in `Source/Parsek.Tests/LoopRules/`, which also holds the same code to launch times of lanes flown in KSP |
| Today's game, a trip of the tab "All trips" | The same, for a flight from every place of the stock planets to every other: `src/trips.json`, written by `SimulatorTripsTests` beside it |
| Today's game, any other setup | An estimate by `src/today.js`, for supply routes only, checked against flight logs by `check/flown-lanes.js`. It can be far off for moons and bases, so the page links the nearest example beside it |

Every setup has its own address: the list of stops, the loiter orbits, the planets (`&opm` for Outer Planets Mod, `&x25` for stock 2.5 times larger, `&jnsq` for JNSQ, nothing for stock), what is replayed (`&loop` for a looped mission, nothing for a supply route) and, on that tab, the two orbits of "Two stations in detail" are kept after the `#`
("Copy a link to this setup"). The number of an example alone works too: `index.html#59`, also with `&loop`, `&today`, `&two=...` or the planets behind it (an example of one planet system keeps its own). `#examples` and `#trips` open those
tabs; `#trips&from=Mun%20base&to=Duna&by=off` narrows the trips to a start and an end (a body, or one place) and sorts them (`off`: largest difference first, `rare`: rarest today first, `wrong`: faults first). "Compare all loiter choices" works out every combination of the loiter orbit switches for the ideal timing.

## Changing it

Edit `src/`, then run `python tools/route-simulator/build.py` and commit `index.html` with the change
(`scripts/test_ci_route_simulator.py` fails when the two differ, and runs the checks below that end within seconds when `node` is installed).

**When the timing of loops or routes changes in the game**, `SimulatorGameTests` fails and names the examples that moved. Run that class with
`PARSEK_SIMULATOR_GAME_WRITE=1` (about 3 minutes), then `build.py`, and commit `src/game.json` and `index.html` with the change. `FAULTS` in
`src/game.js` holds the texts about known faults of the game: take a line out with the PR that corrects it. After a merge that conflicts in
`src/game.json` or `index.html`, write both again instead of resolving them.

`src/trips.json` goes the same way: `SimulatorTripsTests` fails and names a trip. `PARSEK_SIMULATOR_TRIPS_WRITE=1/1` plays all 946 trips twice (about 25 minutes of
work). `1/4`, `2/4`, `3/4` and `4/4` in four runs at once, each with a `TMPDIR` of its own, share it: they write into the same file. A test run compares every 32nd trip only, so
write the whole file, not the trips that failed.

`SimulatorTripFaultsTests` then reads the paths in `src/trips.json`: a trip that jumps, turns too sharply, misses its dock or is out of sight and is not in
`Source/Parsek.Tests/LoopRules/TripFaultsToday.txt` is new, and a line whose fault is gone goes out with `PARSEK_TRIP_FAULTS_WRITE=1`. The page shows
the same with a dot and a sentence that names the launches (`wrongs` in `src/game.js`, which has the same limits). A jump on the way into a body's space is
allowed where no better way was found, and is shown all the same. A step of 1 km and more at an edge, and a frame drawn elsewhere, are told at the part of the flight.

The page draws the ship on a curve through a few points of each part. `SimulatorCurveTests` holds that curve to the game's replay, within 0.75% of the
distance from the body.

What a rule needs to know about a body is a property of the body, worked out in `src/bodies.js` from `src/bodies.json`. No rule
names a body, so another planet system is one more block in `src/bodies.json`, a name in `SYSTEMS` and a run of `check/pairs.js`. A system that replaces the
stock bodies instead of adding to them is named in `OTHER` too. A block with `grow` is stock made larger by those factors. The speed limits of the rules grow with
the home planet (`GROW`, rule G9), and long waits are counted in its years (`HY`); all times are written in days and years of stock (6 hours, 426 days), and the page says so and names Kerbin's own ones under the choice of the planets.

What a ship does at a moment (engine on, coasting, circling whole laps, at a stop, waiting) is decided in one place for the Ideal and for Today's game,
`src/kinds.js`. The colours of every chart, the numbers under it and the words come from there, so the two rows can be compared. A coast to a station is
never circling: that word and colour are for whole laps. Do not decide it anew in a view.

The table of every pair is not worked out in the browser: `src/pairs.json` holds it. Its two halves have different sources, "ideal"
from `src/route.js` and "today" from `src/today.js`, so a change of either file needs `node check/pairs.js` again; the CI test
compares every 7th pair. The page takes a number of today's game from `src/trips.json` where that has the trip, and shows the "today" half, in italics,
only for the others: it is an estimate, and between moons it was up to 80 times too long.

A new example goes at the very end of `src/examples.js`, in a new group when the last one does not fit it: the numbers of the others never
change, because reports and links use them. An example of one planet system names it in its third element; the page shows it only with those planets, and changes to them
when it is chosen by its number. A fourth element is a note under the result. `ASK` in the same file holds the block "Questions for you": the
open questions, what is recommended, and links to the examples that show them. Take a question out when the owner has answered it.

The ideal rules are one general rule. A path is turned as a whole or aimed anew, and every place at its two ends that has to be in
place is a clock (`clock` and `clocks` in `src/route.js` and `src/model.js`). A trip takes the launch that arrives first, then every trip starts as late as
it can for the same arrival (`runNew`). `useReplay("loop")`, before `build`, makes the same rules fly a looped mission instead of a
supply route: nothing circles beside a station, and a dock in orbit lasts one lap of the station.
Routes and loops send one ship at a time. Only when a trip from one planet to another lasts longer than the launch window comes round does the next ship leave
before (`windowed`, `following`, `runsNew`). Each window flies the cheapest path within 20% of the recorded flight time (`nearFlown`). When the window is rarer than the search is long, the best path of 30 years is flown, and only once in those 30 years,
for routes and loops (`rare`, `sinceRare`).
`reason(R, ships)` says which places have to line up for a launch, how often they do, and how long one flight takes.

| File | What it holds |
|---|---|
| `src/bodies.json` | Size, orbit and turning of every body of the stock system and of Outer Planets Mod, read from the installed game, of JNSQ, read from its files, and how much larger the 2.5 times larger system is |
| `src/bodies.js` | The bodies as the page draws them, and what the rules ask about a body (ground, air, always the same side, steep orbit) with every limit in one place |
| `src/model.js` | The trips and the 2% circling rule for one pair of places |
| `src/ground.js` | From the ground to a station of any shape and tilt round the same body, straight up or, for a station in a level orbit, round or stretched, by the low orbit that was flown |
| `src/route.js` | Whole routes: the recorded flight, the ideal rules for a route and for a looped mission, and why the ships leave as often as they do |
| `src/game.json` | "Today's game" of the numbered examples: 12 launches of each, as a route and as a loop, and the way the first 5 fly. Written by `SimulatorGameTests`; `SimulatorGame.Write` says what each number is |
| `src/game.js` | Reads `src/game.json` for the page: where the ship is, the words about it, and the known faults |
| `src/kinds.js` | What a ship does at every moment of a flight, by one rule for both rows, and how long it does each |
| `src/trips.json` | "Today's game" of the trips of "All trips", in the form of `game.json`: 5 launches and the way the first one flies, one line per trip, and a line per place with where it is. Written by `SimulatorTripsTests` |
| `src/trips-view.js` | The tab "All trips": its places and trips, the small graphs, the order, and what a click opens |
| `src/push.js` | The sums of "Pushed station": the last coast of the ship, aimed at where the station is now as the game's `StationApproachCoast` does it, and the limits of the rule, which today's game follows as well |
| `src/push-pictures.js` | The two pictures of "Pushed station": where each of them draws the station, the ship and the recorded place at a second. Both stand still and turn counterclockwise |
| `src/push-view.js` | The tab "Pushed station". Its address: `#pushed&at=Kerbin,100&raise=20&coast=300` (`push` in m/s, `raise` or `sink` in km; `coast` in seconds, `half` for half a lap, 0 for none), with `&loop` and `&today` |
| `src/depot.js` | The sums of "Shared depot": which ships leave from a depot that several routes load from, when who comes first takes it, when one load is always kept for the more important route (the game since 2027-01-01), and by the rule proposed on 2027-01-02, and its examples |
| `src/depot-view.js` | The tab "Shared depot". Its address: `#depot&ex=2&tank=4000,0&in=500,3&r0=0,300,1,0.2&r1=1,2000,400,300`: the number of the example, then what differs from it: the tanks and what is in them at the start; what a tanker brings and every how many days; and for each route its priority, its cargo, the days between two launches and until it docks, and 1 or 0 when the route to another planet or near home was changed |
| `src/today.js` | "Today's game" of any other route, an estimate: its launches, the words about them, and the routes it is not worked out for |
| `src/methods.js` | How each trip is timed in the ideal view, under the names of `docs/dev/route-and-loop-rules.md` |
| `src/examples.js` | The numbered examples of the page |
| `src/pace.js` | How fast Play goes on, so that the ship moves over the picture at one speed |
| `src/routes-view.js` | The list of stops, the animation and the timelines of a route. `whyBetween` writes why the time between deliveries is what it is |
| `src/numbers.js` | How distances, times and lists are written, on every part of the page |
| `src/stations-view.js` | "Two stations in detail" and the table of every pair of bodies. A trip between two bodies is worked out by the rules for whole routes (`whole`, set by `routes-view.js`) |
| `src/pairs.json` | The time between deliveries of every pair of bodies, for each planet system, Ideal and Today's game, written by `check/pairs.js` |
| `src/tours.json` | The recorded flight and the launches of the examples that pass several bodies, written by `check/tours.js` |
| `check/orbits.js` | The real orbits, tilted and stretched, with the cheapest path between two bodies: for numbers that the flat page cannot give |
| `check/rules.js` | Loads `src/` for the other checks, as one script |
| `check/launches.js` | `node check/launches.js [stock, opm, x25 or jnsq] [route or loop]`: the first six Ideal launches of every numbered example that the planets have, as JSON, to compare them with the game or another program |
| `check/examples.js` | Every numbered example with its own planets, as a route, as a looped mission and in today's game, against `check/examples.json`; `--write` after a change that was meant |
| `check/larger.js` | The same examples among the larger planets: each has launches, and a way past a moon straight down to the ground never circles before it lands |
| `check/pairs.js` | Writes `src/pairs.json` (about a minute; `check/pairs.js jnsq` writes that system only); `--check 7` compares every 7th pair with the rules |
| `check/tours.js` | Finds the flights past several bodies and writes `src/tours.json` (some minutes). Only needed for a new one |
| `check/flown-lanes.js` | Today's rules against launch and dock times read from KSP.log of green lanes |
| `check/game.js` | Every way in `src/game.json` and `src/trips.json`: each part begins where the one before ends, docks are at their places, and what the game does wrong is told on the page |
| `check/kinds.js` | What the ship does in every flight of the examples and of "All trips", both rows: no gaps, the engine on only for climbs and landings, circling only for whole laps |
| `check/push.js` | The pushed station: seven costs that `SimulatorPushTests` holds the game's own coast to (change both), a push within the limit never stops a route, an aimed ship ends at the station, and both pictures show the same flight: every mark in the same direction from the planet, counterclockwise, the dock at the top |
| `check/depot.js` | The shared depot: every example by each of the three rules, and made-up depots: no ship leaves less than is promised or kept, the shares of flights that the page names, and no route that is left out for good by the rule, in 400 small depots of each of four kinds and in 200 nets of two depots |
| `check/pictures.js` | The animation of "Whole routes", read off the page: all numbered examples (`1/4` to `4/4`), or trips of "All trips" (`trips 1/60`, also `opm` and `jnsq`; `trips 1/3` to `3/3` for all of them, some minutes each), Ideal and Today's game, as a route and as a loop. The ship and the bodies are where they are flown, at one scale and the right way round, in every picture of a moment; the ship comes into a body's space from the side it flew to it, but for the corner that is told; Play shows every part and never stands still |
| `check/two-stations.js` | The same for "Two stations in detail": its examples and every body to every other. The ship leaves from A and docks at B, in the large picture and in the small ones |
| `check/page.js` | Runs the page without a browser for those two: what its elements show, an address, a button, Play picture by picture |
| `check/ground.js` | Ground launches: where the station really is at every dock |
| `check/random-routes.js` | `node check/random-routes.js 300 [stock, opm, x25 or jnsq] [seed]`: random routes, flown as a route and as a looped mission. Every place is checked at every launch and dock, that no ship starts earlier than its delivery needs, that ships of a route overlap only on a trip from one planet to another that lasts longer than the window (worked out in the check itself, from the laps of the bodies), and that a rare window is used once. The same seed gives the same routes; exit code 1 when one is wrong |

Simplified: round orbits in one plane ("Two stations in detail" also has stretched and tilted ones), the cheapest trip between two places, a landing always starts from a low orbit.
The font is Overpass (SIL Open Font License 1.1).
