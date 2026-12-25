# Loops and supply routes between stations of two planets (FFL-34, FFL-35, FFL-36)

2026-12-24, todo LOOP-STATIONS-OF-TWO-PLANETS: three lanes on made-up flights, **none flown yet**. Each is flown with no
game first, its log patterns run over the lines the code writes (`RouteTimelineLaneTests`, `ReplayLaneSpecTests`).

IR-16 and IR-18 dock at Duna at other times, because the way in is now turned to the station: 109898760.57, 129133625.21
and 148876221.49 (were 109897597.92, 129131967.94 and 148874018.0). OPM-3 is re-timed for the same reason
(`2026-12-24-sarnus-route.md`). All three owe a new flight.

FFL-35 and FFL-36 watch the edges from the ship on the pad, jump from there, and load onto the station 300 s before each
dock: a `TimeJump` keeps every loaded ship where it stands, so a station the player sits on would fall out of step.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-34-kerbin-station-duna-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` with preset `forged-kerbin-station-duna-station`; tag `pending-flight`) | NOT FLOWN. A supply route from a station round Kerbin to one round Duna, two transfer windows running: the ship is seen leaving the real station (`[GhostNearVessel] sample`), and docks with the real one at Duna under 100 m, 10 LiquidFuel moved each time. | D10 delivery, resource-cargo, dispatch-cadence; D11 reaim-lambert; D14 kerbin, duna, sandbox, scene-flight, scene-ksc, warp-rails |
| FFL-35-mun-station-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` with preset `forged-mun-station-duna-station`; tag `pending-flight`) | NOT FLOWN. A loop from a station round the Mun to one round Duna for three launches: no step at the edge of the Mun, of Kerbin or of Duna (`seam-crossing ... verdict=clean`), and the dock with the real station each time. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 mun, kerbin, duna, scene-flight, sandbox |
| FFL-36-duna-airbrake-station-landing-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` with preset `forged-kerbin-duna-airbrake-station-landing`; tag `pending-flight`) | NOT FLOWN. A loop that brakes in Duna's air, docks with the station and lands, for three launches: no wait and no step at Duna's edge, the dock with the real station, and the last 300 s to the ground watched from beside the lander. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, duna, scene-flight, sandbox |
