# CN-2 gains a cell: the target marker of a replayed ship sits on its hull

Todo TARGET-MARKER-BESIDE-THE-HULL, from the owner's picture of a station whose marker floated beside it. No lane is
added: `CN-2-ghost-commnet-live-probe` flies the cell in Duna orbit. The new category `TargetMarker` has one cell. It
commits a made-up station of its own (`MadeUpStation`: 23 m long, the root part at one end, 300 m ahead of the active
vessel, 1.25 orbits into a coast), waits until the flight scene draws it, sets it as the target, and reads for 60 frames
whether the marker is inside the drawn mesh and away from the root part, where stock's own target reading points, and
whether the map icon's point stayed on the orbit. It then removes the station.

The lane's batch is `GhostCommNetLive,Watch,TargetMarker`, the aggregate 7 of 7.

First flight 2026-12-31_1318: the cell skipped itself, so it proved nothing. It looked for one of the lane's own three
ghosts, and those are 54, 90 and 1,467 km off, too far to be drawn. Hence the station of its own.

Second flight 2026-12-31_1349 on 9c1de77a: PASS, 7 of 7 in 88 s. The marker was inside the hull in 60 of 60 frames, 0.00 m
from its middle where it is shown and where stock reads it, 9.4 m from the root part; the icon 0.00 m off the orbit. The
hull itself was drawn 14.6 m beside the orbit (todo HULL-ASIDE-IN-MID-COAST).
