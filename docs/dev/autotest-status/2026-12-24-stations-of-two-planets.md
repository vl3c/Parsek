# Loops and supply routes between stations of two planets (FFL-34 to FFL-39, FFL-42)

2026-12-24, todo LOOP-STATIONS-OF-TWO-PLANETS: seven lanes on made-up flights, all green. Each was flown with no game first, its log patterns run over the lines the code writes
(`RouteTimelineLaneTests`, `ReplayLaneSpecTests`).

IR-16 and IR-18 dock at Duna at other times, because the way in is now turned to the station: 109898760.57, 129133625.21
and 148876221.49 (were 109897597.92, 129131967.94 and 148874018.0). OPM-3 is re-timed for the same reason
(`2026-12-24-sarnus-route.md`). Both flew green with the new times: IR-18 `2026-12-25_0423`,
OPM-3 `2026-12-25_0538` and `2026-12-25_1504`.

IR-16 `2026-12-25_0211` (d035daccf1) was red on a fault of the game: loaded onto the station two minutes before the dock,
the ship was drawn 9 km off to the end. The guiding asked for the ship's place while its model was still being built and
took that for a station that is gone. Fixed: a ship without a model is not asked, and the station counts as gone only when
it is (`StationApproachPlanTests.Reanchored_AFrameWithoutAPose_DoesNotLoseTheStation`).
Green on the fix, `2026-12-25_0233` (b4e1ba0e54, 648 s), the ship 7.5 m from the station just before the dock.

FFL-35, FFL-36 and FFL-37 watch the edges from the ship on the pad, jump from there, and load onto the station 300 s before
each dock: a `TimeJump` keeps every loaded ship where it stands, so a station the player sits on would fall out of step.

FFL-37's first flight (2026-12-25_0505 at e7dcef35c3) read INVALID (driver-arg) at launch 1: its docks with the real
station were right for launches 0 and 1 and launch 0's two edges clean, then the save it went back to had lost the ship
on the pad. A ship just taken off rails reads as not landed until it touches the ground again (stock
`Vessel.checkLanded`), so a save 0.2 s after a `TimeJump` stores it in flight and the next load puts it through the
ground. The lane now runs a few seconds at 1x between a jump and what follows it; so should every lane that saves or
jumps again right after one.

FFL-36 `2026-12-25_0259` (b4e1ba0e54) was red in its first launch: both edges are clean, but the ship passed 1.1 km beside
the station at the dock (fixed, todo LOOP-LAST-KILOMETRE-AFTER-AIR-BRAKING). The watch of the landing ended at once, because
the ship comes down within 200 km of the station the player sat on: the lane now watches it from the pad. Green on the fix, `2026-12-25_0400`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-34-kerbin-station-duna-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` with preset `forged-kerbin-station-duna-station`; LIVE-PROVEN 2026-12-25; tag `flown`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_0210` PASS** (d035daccf1, first flight, 817 s). A supply route from a station round Kerbin to one round Duna, two transfer windows running: the ship is seen leaving the real station (`[GhostNearVessel] sample`), and docks with the real one at Duna under 100 m, 10 LiquidFuel moved each time. | D10 delivery, resource-cargo, dispatch-cadence; D11 reaim-lambert; D14 kerbin, duna, sandbox, scene-flight, scene-ksc, warp-rails |
| FFL-35-mun-station-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` with preset `forged-mun-station-duna-station`; LIVE-PROVEN 2026-12-25; tag `flown`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_0251` PASS** (b4e1ba0e54, first flight, 472 s; each dock at 0.00 m). A loop from a station round the Mun to one round Duna for three launches: no step at the edge of the Mun, of Kerbin or of Duna (`seam-crossing ... verdict=clean`), and the dock with the real station each time. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 mun, kerbin, duna, scene-flight, sandbox |
| FFL-36-duna-airbrake-station-landing-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` with preset `forged-kerbin-duna-airbrake-station-landing`; LIVE-PROVEN 2026-12-25; tag `flown`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_0400` PASS** (a156f6e013, 502 s; each dock at 0.00 m); its first flight, `2026-12-25_0259`, was red. A loop that brakes in Duna's air, docks with the station and lands, for three launches: no wait and no step at Duna's edge, the dock with the real station, and the last 300 s to the ground watched from beside the lander. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, duna, scene-flight, sandbox |
| FFL-37-ground-station-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` with preset `forged-kerbin-ground-station-duna-station`; LIVE-PROVEN 2026-12-25; tag `flown`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_0519` PASS** (aa466df7cc, 637 s; each dock at 0.00 m, all six edges clean); its first flight, `2026-12-25_0505`, was INVALID, above. A loop from the launch pad up to a station round Kerbin and on to one round Duna, for three launches: the dock with the real station 1,513 s after each launch, the wait there (222, 1,723 and 136 s), and no step at the edge of Kerbin or of Duna. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, duna, scene-flight, sandbox |
| FFL-38-ground-station-duna-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` with preset `forged-kerbin-ground-station-duna-station`; LIVE-PROVEN 2026-12-25; tag `flown`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_0511` PASS** (e7dcef35c3, first flight, 867 s; each dock at 0.00 m). The same flight as a supply route: 10 LiquidFuel into the real first station, the ship seen leaving it (`[GhostNearVessel] sample`), 10 into the real one round Duna under 100 m, and the first dock and undock again one window later. | D10 delivery, resource-cargo, dispatch-cadence; D11 reaim-lambert; D14 kerbin, duna, sandbox, scene-flight, scene-ksc, warp-rails |
| FFL-39-duna-station-ike-landing-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` with preset `forged-kerbin-duna-station-ike-landing`; LIVE-PROVEN 2026-12-25; tag `flown`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_1011` PASS** (4c0ebe19d4, first flight, 1,264 s; each dock at 0.00 m, every edge clean). A loop that docks with a station round Duna and goes on to land on Ike, for three launches: the dock with the real station, the undock from it 2,698, 2,278 and 1,830 s later, when Ike is in reach, no step at the edge of Kerbin, of Duna or of Ike, and the last 300 s to the ground watched from beside the lander. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, duna, ike, scene-flight, sandbox |
| FFL-42-two-duna-stations-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` with preset `forged-kerbin-two-duna-stations`; LIVE-PROVEN 2026-12-25; tag `flown`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_1038` PASS** (e4c5964a3c, first flight, 961 s; each dock at 0.00 to 0.01 m, every edge clean; todo LOOP-TWO-STATIONS-THERE). A loop that docks with two stations round Duna one after the other, for three launches: the dock with the real first station, the undock from it 4,265, 2,178 and 2,405 s later, when the second one is in place, the dock with that one 2,106 s after, and no step at the edge of Kerbin or of Duna. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, duna, scene-flight, sandbox |
