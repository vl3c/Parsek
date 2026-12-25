# Replayed ships: a recorded RealChute drop, the canopy measurement and second deployables

Also 2026-12-24 (**RCH-1 AUTHORED, NEVER FLOWN: A REAL REALCHUTE CANOPY IN A RECORDED FLIGHT AND ON ITS REWATCH; PP-16 AND PP-35 GAIN A PIN EACH, RE-FLIGHTS OWED**, branch `agent/project-thread-esmpat`, todos REALCHUTE-SUPPORT, REALCHUTE-OPEN-CANOPY-PARITY, SECOND-DEPLOYABLE-NOT-RECORDED). RCH-1 is B1's pad hop on `modded-realchute` in MRW-1's frame. PP-16 requires the new `RealChute canopy poses` line (where each side's canopy sits at the capture frame). PP-35's `PartsWithSeveralClipsKeepThemApart` cell now also plays the event of the second stock deployable of four Bluedog parts (batch total unchanged) and the lane requires its line for the double Skylab panel.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RCH-1-realchute-recorded-drop | operator (modded-realchute, `b1-pad-craft`; tag `pending-flight`) | **NOT GREEN YET** (todo REALCHUTE-SUPPORT; flight 1 `2026-12-25_0129` INVALID mission: kRPC 0.5.4's deploy does nothing on a RealChute part, so the mission now opens it by staging, `chuteByStaging`). B1's pad hop on the RealChute install, where the Mk16 is a RealChute canopy: the recorder's semi and full events by canopy index, the commit at the scene exit, then a rewatch whose ghost opens the same canopy. | none declared |
