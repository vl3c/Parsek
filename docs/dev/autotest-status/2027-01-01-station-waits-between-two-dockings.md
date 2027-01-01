# WSH-15: a rewind lands between two dockings at a station, and the station is there

Todo REWIND-BETWEEN-TWO-DOCKINGS-SHOWS-NO-STATION. The lane runs on WSH-5's host and drift; the first
docking, by a small crew ship, is injected (preset `drift-station-visited`,
`Generators/DriftStationVisitedFixture.cs`) and over before the save's clock, the second is flown.
`RewindBetweenTwoUsesTests` asks the shipped hold scan over the same recordings and reads the lane's
hold patterns. Not flown: the same gap after a stock revert or F9.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-15-station-waits-between-two-dockings | operator by the calibration discipline (stock-minimal) | live-proven 2027-01-01 (run 2027-01-01_2013, PASS on the first flight, commit 590182cd). After a rewind to between the two dockings the station is held for the one ahead (`firstClaimUT=401`, `was=335.0`), its stand-in is drawn in flight until that docking, it is listed in the Tracking Station, and the joined ship comes back once | D5 cross-tree-foreign-dock; D9 rewind-to-launch; D14 kerbin, sandbox, scene-flight, scene-ts, scene-ksc, warp-1x |
