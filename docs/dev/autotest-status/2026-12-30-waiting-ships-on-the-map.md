# Ships that wait after a rewind: on the map until the docking, and never lost

Two new lanes for todos WAITING-SHIP-DARK-ON-THE-MAP and REWIND-LOSES-A-SHIP-WITH-A-ONE-SECOND-FLIGHT, both from the
owner's play test of 2026-12-30. WSH-5 is his story: a station, a depot that docks with it, a rewind to before the depot's
launch. RLH-10, CI-16 and WSH-4 play waiting ships too and were green all along: their recordings end with a stored end
orbit, and the dark icon came only with a flight that was left by a scene change. WSH-5 ends its flight that way.

The log patterns were compared with sample lines of the archived runs of RLH-10, CI-16 and WSH-2.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-5-station-drawn-until-the-depot-docks | operator by the calibration discipline (stock-minimal, `dkn-drift-dock-lko`) | NOT FLOWN YET. After a rewind to before the tug's launch the station has its icon and orbit line without a gap: held, replayed, coasting to the docking; on the flight map and in the Tracking Station; then the joined ship once | D5 cross-tree-foreign-dock; D9 rewind-to-launch |
| WSH-6-probe-flown-on-survives-a-rewind | operator by the calibration discipline (stock-minimal, `b17-duna-pad`) | NOT FLOWN YET. A probe with a recording of one second and a later one is still in the world after a rewind to a later mission, and the player flies to it from the Tracking Station | D1 switch-segment; D9 rewind-to-launch |
