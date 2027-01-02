# WSH-16: a ship that waits on the runway or the pad is not drawn into the next launch

Todo WAITING-SHIP-STANDS-IN-THE-NEXT-LAUNCH. WSH-16 has both kinds of waiting ship at once: a rover that drove off the
runway's start and back and is recovered later, and a rocket on the pad that the rewind holds for its later flight,
while a new ship is launched on the runway. EVA-14 got one required line more: the ship on the pad is drawn while the
kerbal who boards it is about. `WaitingShipOnLaunchSiteTests` covers the rest (the camera on it, outside the circle,
the visitor's last hour). EVA-14 `2027-01-02_0024` PASS. WSH-16
`2027-01-02_0021` INVALID: it drove the rover while the save still held its brakes (until UT 735.7); all its times moved
past that. `2027-01-02_0105` PARSEK-FAIL(expectation) by one pattern of the lane alone: it asked for the rover's line from
UT 870 on, and the line came at 869.9. Red by the pattern, log checked again with the corrected one: every line is there.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-16-waiting-ship-not-drawn-on-the-launch-site | operator by the calibration discipline (stock-minimal) | flown 2027-01-02 (`2027-01-02_0105`), red by its own pattern, log checked again: as it should be. After a rewind, a new ship on the runway's start stands beside nothing: the rover that waits there for its recovery and the rocket that waits on the pad have no model in flight, the rocket keeps its map vessel, and the rover's wait ends at its recovery | D9 rewind-to-launch; D14 kerbin, sandbox, scene-ksc, scene-ts, scene-editor, scene-flight |
