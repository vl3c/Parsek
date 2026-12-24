# Supply route simulator

One page that builds a supply route (a start, any number of stops, an end; on the ground or in orbit) in the stock Kerbal
system or with Outer Planets Mod, flies it again and again, and shows every flight phase, every wait and the time between deliveries.

- **Open it:** double click `index.html`. It needs no server and no network.
- **Online:** https://vl3c.github.io/Parsek/ (GitHub Pages, only this one file, `.github/workflows/route-simulator-page.yml`).

It is a planning tool: all numbers are calculated, none are flown. Timing rules of routes and loops are decided here
first and kept, situation by situation, in `docs/dev/route-and-loop-rules.md`, then written in the design docs, then built. A PR that changes them in the game updates this page, in `src/today.js` only.

| Choice in the page | What it is |
|---|---|
| Ideal | The decided rules for routes of `docs/dev/route-and-loop-rules.md`, built or not |
| Today's game | The rules of the route scheduler on `main`, checked against flight logs by `check/flown-lanes.js` |

Every setup has its own address: the list of stops, the loiter orbits, the planets (`&opm` for Outer Planets Mod, nothing for stock), what is replayed (`&loop` for a looped mission, nothing for a supply route) and, on that tab, the two orbits of "Two stations in detail" are kept after the `#`
("Copy a link to this setup"). "Compare all loiter choices" works out every combination of the loiter orbit switches for the ideal timing.

## Changing it

Edit `src/`, then run `python tools/route-simulator/build.py` and commit `index.html` with the change
(`scripts/test_ci_route_simulator.py` fails when the two differ, and runs the checks below that end within seconds when `node` is installed).

What a rule needs to know about a body is a property of the body, worked out in `src/bodies.js` from `src/bodies.json`. No rule
names a body, so another planet system is one more block in `src/bodies.json`, a name in `SYSTEMS` and a run of `check/pairs.js`.

| File | What it holds |
|---|---|
| `src/bodies.json` | Size, orbit and turning of every body of the stock system and of Outer Planets Mod, read from the installed game |
| `src/bodies.js` | The bodies as the page draws them, and what the rules ask about a body (ground, air, always the same side, steep orbit) with every limit in one place |
| `src/model.js` | The trips and the 2% circling rule for one pair of places |
| `src/ground.js` | From the ground to a station of any shape and tilt round the same body |
| `src/route.js` | Whole routes: the recorded flight and the ideal rules |
| `src/today.js` | All of "Today's game": its launches, the words about them, and the routes it is not worked out for |
| `src/methods.js` | How each trip is timed in the ideal view, under the names of `docs/dev/route-and-loop-rules.md` |
| `src/examples.js` | The numbered examples of the page |
| `src/routes-view.js` | The list of stops, the animation and the timelines of a route. `whyBetween` writes why the time between deliveries is what it is |
| `src/stations-view.js` | "Two stations in detail" and the table of every pair of bodies. A trip between two bodies is worked out by the rules for whole routes (`whole`, set by `routes-view.js`), and so is the table, in the browser |
| `src/pairs.json` | The table of all pairs of bodies, for each planet system, written by `node check/pairs.js stock` and `node check/pairs.js opm` |
| `check/orbits.js` | The real orbits, tilted and stretched, with the cheapest path between two bodies: for numbers that the flat page cannot give |
| `check/rules.js` | Loads `src/` for the other checks |
| `check/examples.js` | Every numbered example, both views, against `check/examples.json`; `--write` after a change that was meant |
| `check/flown-lanes.js` | Today's rules against launch and dock times read from KSP.log of green lanes |
| `check/ground.js` | Ground launches: where the station really is at every dock |
| `check/random-routes.js` | `node check/random-routes.js 300 [stock or opm] [seed]`: random routes, every place checked at every launch and dock. The same seed gives the same routes; exit code 1 when one is wrong |

Simplified: round orbits in one plane ("Two stations in detail" also has stretched and tilted ones), the cheapest trip between two places, a landing always starts from a low orbit.
The font is Overpass (SIL Open Font License 1.1).
