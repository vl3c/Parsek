# RW-31, FLG-3 and a fourth act of MINE-9: what was left of three rewind and jump faults

Authored on branch `agent/project-thread-7chmb7`, none flown yet. Each new required pattern was run
against lines built from the mod's own format strings.

- RW-31: RW-30's story with the ship's first flight not recorded and the next one recorded by hand (todo REWIND-BETWEEN-TWO-FLIGHTS-OF-A-SHIP-SHOWS-NOTHING).
- FLG-3: a kerbal who waits as a ghost planted a flag; the second rewind lands in a save older than that (todo SECOND-REWIND-LOSES-HELD-SHIPS).
- MINE-9 gets a fourth act: stock time warp pressed right after Real Spawn Control has made the miner real
  (todo JUMP-RIGHT-AFTER-A-SPAWN-LOSES-THE-MINING). Its row stays in the main document.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RW-31-ship-first-flown-unrecorded-waits | operator by the calibration discipline (stock-tree; about 5 min expected) | **AUTHORED 2027-01-01, not flown.** A ship flown to orbit without a recording and recorded only later, rewound to a mission in between: a probe flown near it sees it once as a hold ghost and no live ship, the ghost gives way to the recorded flight's replay, and at its end the real ship is there once | D6 basic-playback; D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-ts, scene-editor, scene-flight |
| FLG-3-flag-of-a-waiting-kerbal-after-a-second-rewind | operator by the calibration discipline (stock-minimal; about 7 min expected) | **AUTHORED 2027-01-01, not flown.** A kerbal plants a flag in a flight made after a later launch's save was written and is recorded again after that launch; the second rewind lands in that older save: his hold comes over, his flag is planted again, once, and no second kerbal appears | D5 eva-branch; D7 flag-plant; D9 rewind-to-launch; D14 kerbin, sandbox, scene-ksc, scene-ts, scene-editor, scene-flight |
