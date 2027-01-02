# SR-3 and CI-22: a depot between two dockings after a revert; the piece of a base that is lost later

Todo REWIND-BETWEEN-TWO-DOCKINGS-SHOWS-NO-STATION and DESIGN-REVIEW-2026-12-23 (S2-G1). SR-3 runs on SR-2's
host and drive; the first docking, by a small crew ship, is injected (preset `depot-visited`,
`Generators/DepotVisitedFixture.cs`) and over before the save's clock. CI-22 is CI-17 to the commit, then a
rewind to the later flight instead of the docking one. `RewindBetweenTwoUsesTests` and
`VesselDestroyedRowTests` read both lanes' patterns against the lines the shipped code writes.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SR-3-revert-between-two-dockings | operator by the calibration discipline (stock-minimal) | green 2027-01-01 (`2027-01-01_2229`, 150 s, commit 59654c76). After a stock revert to between two dockings at a depot, the depot is held for the one ahead and drawn until then, in that flight and in the Tracking Station after it | D5 cross-tree-foreign-dock; D14 kerbin, sandbox, scene-flight, scene-ksc, scene-ts, warp-1x |
| CI-22-held-piece-of-a-base-lost-later | operator by the calibration discipline (stock-minimal) | green 2027-01-01 (`2027-01-01_2253`, 237 s, commit 83232f1f): the held half is drawn with its 25 parts of the base's 52. After a rewind to between a base's damage and its loss, the half that stood is a ghost until the loss and then gone, and the loss is not written a second time | D9 rewind-to-launch; D14 kerbin, sandbox, scene-flight, scene-ksc, scene-editor, warp-1x |
