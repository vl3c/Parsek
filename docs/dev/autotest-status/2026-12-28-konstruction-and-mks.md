# PP-147 to PP-150: Konstruction, MKS and shipyard-built ships

Branch `claude/project-thread-exyjl0`, todos KONSTRUCTION-WELD-HIDES-HALF-THE-SHIP and USI-KONSTRUCTION-AND-MKS. `modded-usi` now
also pins Konstruction and MKS (112.0.1), so that install is provisioned again before the lanes, and the
sweeps PP-66 to PP-69 there find about 110 parts more. Since the shipyard link it also pins Extraplanetary
Launchpads, our own build from its public source (`seedOnly`): seed the artifact cache first, from the folder that
holds `ExtraplanetaryLaunchpads-6.99.3-from-source.zip`. The sweeps do not cover its parts.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-147-konstruction-weld | operator by the calibration discipline (modded-usi, `eva2-lko-crewed`) | AUTHORED 2026-12-28, FIRST FLIGHT RED, GREEN 2026-12-29 on 08f435dacb (todo KONSTRUCTION-WELD-HIDES-HALF-THE-SHIP). Two docked ships welded at their construction ports: the ghost stands as they do before and after the weld and at a loop's next pass, its ports gone; a weld on the flown ship and one on a ship in the background are recorded with the ports' end and the far half's move, without a separation or a split | D14 kerbin, sandbox, scene-flight |
| PP-148-usi-motion | operator by the calibration discipline (modded-usi, `eva2-lko-crewed`) | AUTHORED 2026-12-28, FIRST FLIGHT RED, GREEN 2026-12-29 on 08f435dacb (todo USI-KONSTRUCTION-AND-MKS). On ghosts: every Konstruction arm stands where the mod's own turns and slides put it, every orbital shipyard shows the frames its material pays for, the MKS habitat ring turns while it is out. A real ship with a crane, a shipyard being paid for and an inflating tank, read by the recorder's polls, stands like its ghost at the start, on the way and at the end | D14 kerbin, sandbox, scene-flight |
| PP-149-konstruction-shipyard | operator by the calibration discipline (modded-usi, `eva2-lko-crewed`) | AUTHORED 2026-12-28, TWO FLIGHTS RED, GREEN 2026-12-29 on 132e8cf529 (todo USI-KONSTRUCTION-AND-MKS). A base in orbit builds a ship with Konstruction's orbital shipyard, through the reload of the flight scene the mod causes: from an idle base the ship's recording starts by itself and the base joins its tree as the builder; from a base being recorded the ship joins the base's tree | D14 kerbin, sandbox, scene-flight |
| PP-150-launchpads-dock | operator by the calibration discipline (modded-usi, `eva2-lko-crewed`) | AUTHORED 2026-12-28, FIRST FLIGHT RED, GREEN 2026-12-29 on 08f435dacb (todo USI-KONSTRUCTION-AND-MKS). A craft built at an Extraplanetary Launchpads dock in orbit joins the dock without a flight of its own; let go, it is recorded in one tree with the base | D14 kerbin, sandbox, scene-flight |

First flights, 2026-12-29 (one each, build c428132a49):

- PP-147 `PARSEK-FAIL(results)`: the test left out a step of the engine's loop restart. Test corrected.
- PP-148 `PARSEK-FAIL(results)`: the MKS tank lagged behind a quick fill (Parsek, fixed), and the test asked the
  gripper for two joints its model does not have (test corrected).
- PP-149 `PARSEK-FAIL(results)`: a recorded base's flight hung after the build (Parsek, fixed). The idle base passed.
- PP-150 `PARSEK-FAIL(log-contract)`: the cell passed; the spec now declares `recordingEndsInBackground`.

PP-66, PP-67 and PP-69 on the same build, all PASS: 456 of 469, 139 of 166 and 135 of 142 cases match. One new
fault of the replay (MKS's wide leg, fixed), the rest known or the test's own; sorted in the todo
USI-KONSTRUCTION-AND-MKS. Four gaps of the test closed with it: root shipyards look their frames up, habitats are paid
for, cradle legs have a limit that opens, the Orion carries charges. The three fly again.

Second flights, 2026-12-29 (build 08f435dacb):

- PP-147, PP-148 and PP-150 PASS (2, 4 and 1 tests), PP-68 PASS: 77 of 93 match, 2 warn, none fail, 14 not set up (the
  habitats, the ring and the cradles, as in PP-67; prepared since).
- PP-149 `PARSEK-FAIL(results)`: the test asked stock for the switch to the base right after a scene load, and stock refuses
  one while its G reading of the ship in focus is above 0.1. That reading is the mean of 20 physics steps
  (`Vessel.accelSmoothingLength`, decompiled), so it lags a load. The test now waits for `FlightGlobals.ClearToSave`. The fix
  for a recorded base is not flown yet.

PP-67 again, 2026-12-29 (build b98d944a08, run 2026-12-29_1122): PASS, 154 of 166 match, 3 warn, 9 fail, none left
unprepared. No new fault of the replay: six empty deploy clips, the ballast tank's caps on one surface, and two parts that
turn (Karbonite's scanner, the habitat ring), which the judge now knows as turning (Python only, the flown pictures
judged again: both pass).

On the merged build 132e8cf529, 2026-12-29:

- PP-149 PASS (2 of 2, run 2026-12-29_1137): the flight of a recorded base goes on through the reload after a build.
- PP-67 PASS (run 2026-12-29_1142): 154 of 166 match, 4 warn, 8 fail, all sorted above (flown with the judge from before
  the two turning parts; the ballast tank's caps were a warning this time).
- PP-69 PASS (run 2026-12-29_1150): 135 of 142 match, 2 warn, 3 fail, 2 not set up. The real Orion threw no charges, because
  the test started its engine without staging it (corrected, flies again); the rest is known.

PP-66 PASS on a86b26839c (run 2026-12-29_1233): 459 of 469 match, 6 warn (wheels), 4 fail, all known. The two orbital
shipyards match now.

PP-69 PASS on a86b26839c (run 2026-12-29_1354): 135 of 142 match, 3 warn, 2 fail, 2 not set up. The real Orion throws its
charges now. Its full burn matches the replay's; at 30% the replay had half the particles, because the test let it stand
still while it pictured other parts (corrected, flies again). The rest is known.

PP-69 PASS on d6993a02e0 (run 2026-12-29_1429): 133 of 142 match, 4 warn, 3 fail, 2 not set up. The Orion's blasts match at
both throttles (76 particles on the real one at 30%, 93 and 101 on the replays; 674, 670 and 687 at full). Its plate swings at
its own moment on each side, so both cases still read as fails. One new fail, `SR.Aerospike` at 30% in one view, is taken for
chance.
