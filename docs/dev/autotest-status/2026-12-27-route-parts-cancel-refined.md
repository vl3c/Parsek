# RVR-33, RVR-34 and MINE-18: a route of stored parts only, a Send taken back, and fuel made on the way

Three supply route situations no lane played; each row says whether it has flown. Every number in them was read from the
host save or from an earlier lane on the same flight.

RVR-33 needs a flight that moves stored parts and no resource, and no recording is one, so its host
`rover-relay-c-parts-only` is `rover-relay-c-recorded` with the two fuel transfers edited out. RVR-34
presses Cancel through the new `RouteCommand action=cancel`, which goes through the button's own method.
MINE-18 plays MINE-4's relay with the miner's ISRU running between the depot and the silo; writing it
found ROUTE-REFINED-CARGO-FRAME-RESIDUE (fixed in the same branch), so on a build without that fix it
reads `BLOCKED kind=OriginLacksCargo`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RVR-33-parts-only-route | operator by the calibration discipline (stock-minimal, derived host `rover-relay-c-parts-only`; tag `flown`) | **RE-PINNED 2026-12-27 TO THE CARGO SETTINGS, FLOWN GREEN `2026-12-27_2221`** (two `action=cargo` steps allow 2 spaces; run 2 is held on `part-number:evaChute`). **LIVE-PROVEN 2026-12-27** (`2026-12-27_0839`, 57 s). A two-stop route with an empty resource list at both stops: run 1 takes three parts from B once each and stores four units in A, no tank moves; run 2 is held at its launch as DestinationFull naming `stored-part:evaChute` and asks B for nothing | D14 sandbox, scene-flight |
| RVR-34-send-then-cancel | operator by the calibration discipline (stock-minimal, `rover-relay-c-recorded`; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0802`, 51 s). Send and Cancel 20 s later: nothing taken, route Paused, empty history, quiet for 280 s; Send again flies one run (B 200 to 45.6, A 200 to 400); Cancel is refused with nothing sent and again once the run has loaded | D14 sandbox, scene-flight |
| MINE-18-refined-on-the-way-depot-route | operator by the calibration discipline (stock-minimal, `miner-rover-relay`; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0803`, 153 s). The delivered LiquidFuel was made by the transport's ISRU after the depot: the route charges the depot exactly the ore the ISRU used and no fuel, and one run delivers the fuel again | D5 cross-tree-foreign-dock, undock-split; D7 dock-undock; D10 dock-producer, delivery, resource-cargo; D14 kerbin, sandbox, scene-flight, warp-rails |
