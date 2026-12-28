# EVA-27: the kerbals of a replay move

Todo KERBAL-REPLAY-ANIMATIONS. One lane, two halves: the new in-game category `KerbalMotions` (5 FLIGHT cells) checks the pose of
every motion on every suit against stock's own clips and draws all of them to `kerbal-motions.png`; then a real EVA on the pad (walk,
flag, golf) is recorded and shown in a Mission Rewatch. New with it: `PartAction button=experiment experiment=<id>`. Owed: the first flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-27-kerbals-move-in-replays | operator by the calibration discipline (stock-minimal) | Authored 2026-12-28, NOT YET FLOWN; the batch split is open until then. A kerbal's walk, flag and golf recorded at their changes and played on his ghost with stock's clips | D5 eva-branch; D7 flag-plant; D14 kerbin, sandbox, scene-flight |
