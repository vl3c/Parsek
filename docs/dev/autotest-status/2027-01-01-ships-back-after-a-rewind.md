# RW-31, FLG-3 and a fourth act of MINE-9: what was left of three rewind and jump faults

Authored on branch `agent/project-thread-7chmb7`, all flown green on the first try (branch head `d14cc5b0`, DLL f1c2b14c),
and so were RW-30 (`2027-01-01_0327`), TSD-2 (`_0333`), WSH-10 (`_0340`) and RLH-6 (`_0344`), flown to see that
nothing else changed. Each new required pattern was run
against lines built from the mod's own format strings.

- RW-31: RW-30's story with the ship's first flight not recorded and the next one recorded by hand (todo REWIND-BETWEEN-TWO-FLIGHTS-OF-A-SHIP-SHOWS-NOTHING).
- FLG-3: a kerbal who waits as a ghost planted a flag; the second rewind lands in a save older than that (todo SECOND-REWIND-LOSES-HELD-SHIPS).
- MINE-9 gets a fourth act: stock time warp pressed right after Real Spawn Control has made the miner real
  (todo JUMP-RIGHT-AFTER-A-SPAWN-LOSES-THE-MINING). Flown green, `2027-01-01_0255`, 274 s. Its row stays in the main document.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RW-31-ship-first-flown-unrecorded-waits | operator by the calibration discipline (stock-tree) | **LIVE-PROVEN 2027-01-01** (`2027-01-01_0243`, 268 s). A ship flown to orbit without a recording and recorded only later, rewound to a mission in between: a probe flown near it sees it once as a hold ghost and no live ship, the ghost gives way to the recorded flight's replay, and at its end the real ship is there once | D6 basic-playback; D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-ts, scene-editor, scene-flight |
| FLG-3-flag-of-a-waiting-kerbal-after-a-second-rewind | operator by the calibration discipline (stock-minimal) | **LIVE-PROVEN 2027-01-01** (`2027-01-01_0250`, 266 s). A kerbal plants a flag in a flight made after a later launch's save was written and is recorded again after that launch; the second rewind lands in that older save: his hold comes over, his flag is planted again, once, and no second kerbal appears | D5 eva-branch; D7 flag-plant; D9 rewind-to-launch; D14 kerbin, sandbox, scene-ksc, scene-ts, scene-editor, scene-flight |
