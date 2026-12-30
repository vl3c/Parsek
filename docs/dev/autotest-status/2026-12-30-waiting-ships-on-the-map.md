# Ships that wait after a rewind: on the map until the docking, and never lost

Three new lanes for todos WAITING-SHIP-DARK-ON-THE-MAP and REWIND-LOSES-A-SHIP-WITH-A-ONE-SECOND-FLIGHT, both from the
owner's play test of 2026-12-30. WSH-5 is his story: a station, a depot that docks with it, a rewind to before the depot's
launch. RLH-10, CI-16 and WSH-4 play waiting ships too and were green all along: the last sample of their recordings is
not newer than the stored end orbit, and the dark icon came only with one that is. A flight ends like that by chance (eight
recordings of his career), so WSH-7 plays it from a committed save, `dkn-dock-rewound`: WSH-5's save after the rewind with
the station's end orbit dated one physics tick back.

WSH-5's first flight, `2026-12-30_2325`, was a PARSEK-FAIL and found one more fault: the station's ghost was dropped at the
end of its own flight, because the joined ship's first sample comes 0.06 s after the docking that claims it (cause 4 in the
todo). Five of its log patterns were wrong too: three wordings of the held stretch, and the line of the last-sample orbit,
which that flight does not draw. The corrected patterns were run over that flight's log: only the three of the dropped
ghost fail on it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-5-station-drawn-until-the-depot-docks | operator by the calibration discipline (stock-minimal, `dkn-drift-dock-lko`) | NOT FLOWN WITH THE FIX YET, `2026-12-30_2325` red. After a rewind to before the tug's launch the station has its icon and orbit line without a gap: held, replayed, coasting to the docking; on the flight map and in the Tracking Station; then the joined ship once | D5 cross-tree-foreign-dock; D9 rewind-to-launch |
| WSH-6-probe-flown-on-survives-a-rewind | operator by the calibration discipline (stock-minimal, `b17-duna-pad`) | live-proven `2026-12-30_2330` (PASS). A probe with a recording of one second and a later one is still in the world after a rewind to a later mission, and the player flies to it from the Tracking Station | D1 switch-segment; D9 rewind-to-launch |
| WSH-7-station-whose-last-sample-is-newer-than-its-end-orbit | operator by the calibration discipline (stock-minimal, `dkn-dock-rewound`) | NOT FLOWN YET. The coast stretch of WSH-5 for a station whose map orbit is made from its last samples, as in the owner's save: icon and orbit line from the end of its flight to the docking, on the flight map and in the Tracking Station | boot facts only |
