# RWL-1 to RWL-3: leaving the game after a rewind, and rewinding a ship that was put back

Three things a player does after a Rewind to Launch that no lane did: he quits to the main menu and comes
back, he closes KSP and starts it again in the middle of a replay, and he flies a ship on that Parsek
had put back and then rewinds once more. Before this, QL-23 restarted the game before its rewind, RF-29
restarted after a Re-Fly, and FW-24 and TSD-2 flew the original ship on, never one that was put back.

All three use `cs-career-mun4` and LBR-1's mission (a stock Jumping Flea set into orbit before its recording
starts), need no new seam verb, and read the career with `careerCompare` over two saves of the run.
All three are green (2026-12-27); their first flights corrected log patterns only. No product bug was found by reading the code: every piece of the
rewound state that a load from the main menu drops from memory is written to the save. The first flight
answers three guesses, named in the lane headers: that a quiet orbit recorded at 1x is not cut at the
commit, that the Tracking Station makes a map vessel for such a ghost, and that the flight logs of a crew
in orbit are equal across a rewind.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RWL-1-rewind-then-main-menu-and-back | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_1059`, 331 s). A in orbit, the Runway upgraded, Rewind to Launch, a hire and mission B in the past, then the main menu and a cold load while A replays: the career is equal before and after, the upgrade is still ahead and refused, A's ghost is on the map; later the upgrade is built once and A's ship is put back once beside B's (same craft, same persistent id) | D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-editor, scene-flight, scene-ts |
| RWL-2-restart-in-the-middle-of-a-replay | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_1105`, 323 s). Rewind to Launch of A, a hire, a second ship flown beside A's ghost, the main menu, KSP ended, a new process on that ship: the career is equal across the two processes, A's ghost is drawn again in the middle of its flight, its ship is real once at the end | D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
| RWL-3-put-back-ship-flown-on-then-rewound-again | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_1059`, 270 s). A is rewound and put back, taken over in the Tracking Station, flown to a higher orbit and committed; after a second Rewind to Launch no real ship stands between the two flights, and after the last one the ship is there once with the money, crew and orbit of that flight | D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-editor, scene-flight, scene-ts |
