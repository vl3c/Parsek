# RDK-9: a crew ship visits a tanker left docked, and the tanker's supply flight goes on

Todo ROUTE-SAVED-WHILE-DOCKED, its last open point. The lane runs on RDK-8's host and steps; the crew
ship's mission is injected (preset `docked-pair-visited`, `Generators/DockedPairVisitedFixture.cs`), over
before the save's clock. `RouteSavedWhileDockedFixtureTests` runs the same steps headless over the same
bytes and reads the lane's patterns. A rewind over the visit is not flown; `DockedPairAfterAVisitTests`
reads who draws the Station at every time.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RDK-9-tanker-goes-home-after-a-crew-visit | operator by the calibration discipline (stock-minimal) | live-proven 2027-01-01 (run 2027-01-01_1939, PASS on the first attempt, commit 26d7f334c6). Two missions recorded the docked pair: the undock is recorded in the docked ship's own, its saved cargo window is completed (`writtenOn=`, `carrierCommitted=1`), the crew ship's dock does not count as cargo moved, the route has one stop, and the commit passes the real Station on from the crew ship's recording | D10 resource-cargo; D14 kerbin, sandbox, scene-flight |
