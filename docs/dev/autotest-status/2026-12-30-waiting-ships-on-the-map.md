# Ships that wait after a rewind: on the map until the docking, and never lost

Three new lanes for todos WAITING-SHIP-DARK-ON-THE-MAP and REWIND-LOSES-A-SHIP-WITH-A-ONE-SECOND-FLIGHT, both from the
owner's play test of 2026-12-30. WSH-5 is his story: a station, a depot that docks with it, a rewind to before the depot's
launch. RLH-10, CI-16 and WSH-4 play waiting ships too and were green all along: the dark icon came only when a
recording has an orbit stored inside the flight (one begun by switching to the ship has) and a last sample newer than its
stored end orbit. A flight ends like that by chance (eight recordings of his career), so WSH-7 plays it from a committed
save, `dkn-dock-rewound`: WSH-5's save after the rewind with the station's end orbit dated one physics tick back and the
first 0.04 s of its flight stored as an orbit, the shape of the owner's lab.

WSH-7's first flight, `2026-12-31_0006`, was a PARSEK-FAIL on the line that proves it reaches the fault: the station was
drawn all the way, but the save had only the re-dated end orbit then, so the map took the stored one. The save has both
now, and a unit test holds that the map source is the right one, on this save and on the lab's own recorded numbers. The
second flight, `2026-12-31_0031`, reached the fault in the Tracking Station, where the fix held, and not in flight: a map
vessel that is there while the station flies is parked on its end orbit before the end. The owner's lab got its map vessel
14 s after its recording's end, when he entered flight with the depot, so the lane has an act that does the same.
With it, `2026-12-31_0038` was a PARSEK-FAIL that found an older fault: a save loaded while the station waits put a real
station into the game beside its ghost (todo WAITING-SHIP-REAL-AFTER-A-LOAD). With that fixed, `2026-12-31_0112` was right
in both flight acts, and a PARSEK-FAIL in the third: it loaded an earlier save straight into the Tracking Station, where
the map vessels are made before stock sets the clock back. No player can do that (todo
TRACKING-STATION-LOAD-FROM-A-LATER-CLOCK), so the act goes in through the Space Center now,
and `2026-12-31_0131` is green in all three acts.

WSH-5's first flight, `2026-12-30_2325`, was a PARSEK-FAIL and found one more fault: the station's ghost was dropped at the
end of its own flight, because the joined ship's first sample comes 0.06 s after the docking that claims it (cause 4 in the
todo). Five of its log patterns were wrong too: three wordings of the held stretch, and the line of the last-sample orbit,
which that flight does not draw. The corrected patterns were run over that flight's log: only the three of the dropped
ghost fail on it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-5-station-drawn-until-the-depot-docks | operator by the calibration discipline (stock-minimal, `dkn-drift-dock-lko`) | live-proven `2026-12-31_0002` (PASS), `2026-12-30_2325` red before the fix. After a rewind to before the tug's launch the station has its icon and orbit line without a gap: held, replayed, coasting to the docking; on the flight map and in the Tracking Station; then the joined ship once | D5 cross-tree-foreign-dock; D9 rewind-to-launch |
| WSH-6-probe-flown-on-survives-a-rewind | operator by the calibration discipline (stock-minimal, `b17-duna-pad`) | live-proven `2026-12-30_2330` (PASS). A probe with a recording of one second and a later one is still in the world after a rewind to a later mission, and the player flies to it from the Tracking Station | D1 switch-segment; D9 rewind-to-launch |
| WSH-7-station-whose-last-sample-is-newer-than-its-end-orbit | operator by the calibration discipline (stock-minimal, `dkn-dock-rewound`) | live-proven `2026-12-31_0131` (PASS, 185 s). `2026-12-31_0006` and `2026-12-31_0031` red, did not reach their whole subject; `2026-12-31_0038` red, found a second fault, fixed; `2026-12-31_0112` red, flight acts right, the third act entered the Tracking Station in a way no player can (above). The coast stretch of WSH-5 for a station whose map orbit is made from its last samples, as in the owner's save: icon and orbit line from the end of its flight to the docking, on the flight map and in the Tracking Station | boot facts only |
