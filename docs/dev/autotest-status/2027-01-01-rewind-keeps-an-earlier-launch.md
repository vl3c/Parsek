# RLH-12: a rewind keeps an earlier launch of a craft that was launched again later

Authored on branch `agent/project-thread-91zd7i` (todo REWIND-STRIPS-AN-EARLIER-LAUNCH), on WSH-12's host and
orbit. Not flown yet; the strip and hold patterns are written from the mod's own format strings.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RLH-12-rewind-keeps-an-earlier-launch-of-the-craft | operator by the calibration discipline (stock-tree) | **PASS 2027-01-01_1621** (301 s; `otherLaunch=1`, `stripPids=0`). A probe in orbit when another mission starts is terminated later, and the same craft is launched again under the same vessel number. After a rewind to the mission in between the first probe is still there, listed in the Tracking Station until it was terminated, and the second comes back once, at the end of its replay | D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-ts, scene-editor, scene-flight |
