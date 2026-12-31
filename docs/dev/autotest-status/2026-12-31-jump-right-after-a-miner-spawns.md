# MINE-9: a jump right after a miner has become real

MINE-9 jumps an hour with a miner that Real Spawn Control has just put into the world. It was green on
`2026-12-31_1418` and red on `2026-12-31_1558` with the same code for this: whether the drills were still
on at the jump was a matter of tenths of a second (todo JUMP-RIGHT-AFTER-A-SPAWN-LOSES-THE-MINING). The
lane now waits a second before the jump, so stock has switched the drills off by then, and requires that
the jump starts them again (`when=time jump`). No new lane.

Owed: MINE-9, and once each MINE-7, MINE-8 and PP-155, which read the same restart.
