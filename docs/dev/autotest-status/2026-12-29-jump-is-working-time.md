# Drills, refineries and labs work through a time jump: five lanes changed

Owner ruling 2026-12-29 ("Like stock time warp"), todo DESIGN-REVIEW-2026-12-23 (S2-G3), flight recorder
design 15.7. No new lane. Five lanes proved the old rule, that a jump makes nothing, and now prove the
new one; their rows stand where they were:

- LAB-1: unloaded drill, refinery and lab owe the jumped time after both kinds of jump.
- LAB-5: a researching lab gains about 0.27 science from six jumped hours, once loaded, once unloaded.
- MINE-9: a loaded miner has the Ore of the jumped hour; a miner put back after a jump still has the
  tanks of its recording's end.
- PP-130 (Background Resource Processing): an unloaded miner has the Ore of 40000 jumped seconds, and a route takes some
  of it. Its first flight on this rule jumped 100000 s and filled the tanks, so the cell had no room.
- WBI-1 (Wild Blue): the laboratory of a ship put back after a jump still holds what it was recorded with.

LAB-7 flies unchanged as the check that a lab put back after a jump gets nothing of it.
