# Ships that wait between two saved flights: in the Tracking Station, in flight, and as relays

Four new lanes for todos STANDING-SHIP-NOT-IN-THE-TRACKING-STATION, S2-G4 and the held relay of DESIGN-REVIEW-2026-12-23.
They are not H lanes: an H lane is one batch of in-game tests, and these are whole stories. WSH-1 flew green (`2026-12-29_2229`). The log
patterns were run against sample lines in the format the code writes.

Not covered by a lane: a waiting ship that floats (unit tests only), and the Space Center, which still shows nothing.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-1-landed-ship-listed-while-it-waits | operator by the calibration discipline (stock-minimal, `miner-rover-watched`) | GREEN 2026-12-29 (`2026-12-29_2229`). A rover on the ground is listed in the Tracking Station while it waits for its next flight: from the copy the rewind holds, and as the ghost its own replay left there; that flight takes it over | none claimed until green |
| WSH-2-held-relay-listed-and-relaying | operator by the calibration discipline (stock-minimal, `b17-duna-pad`) | NOT GREEN YET. Its first flight (`2026-12-29_2234`) was red on the lane alone: the relay was teleported 4 s after the load and stock kept calling it PRELAUNCH, so it was recorded, held and listed as standing on the ground. The signal passed in both scenes. WSH-2 and WSH-4 now wait longer and use an orbit that is not stationary. A relay the rewind holds is listed in orbit, and a test receiver reaches home through it and only through it, in the Tracking Station and in flight (`GhostCommNet` batch in both scenes), until its second flight | none claimed until green |
| WSH-3-ship-recovered-later-stands-until-then | operator by the calibration discipline (stock-minimal, `miner-rover-watched`) | FLOWN 2026-12-29 (`2026-12-29_2237`), red only on a wrong expected word: the ghost left the Tracking Station at the recovery, but the log gives the reason `no-state-vector-point` where the lane wanted `vessel-removed`. The pattern now reads the time instead; every pattern passes on the saved log of that flight, not flown again. A rover recovered later stands where it landed until that day: in flight, in a scene that begins in the wait, and in the Tracking Station | none claimed until green |
| WSH-4-relay-terminated-later-flies-on-until-then | operator by the calibration discipline (stock-minimal, `b17-duna-pad`) | NOT FLOWN YET. A relay terminated later flies on along its orbit and relays until that day, also in a scene that begins in the wait | none claimed until green |
