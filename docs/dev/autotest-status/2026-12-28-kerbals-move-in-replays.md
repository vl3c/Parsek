# EVA-27: the kerbals of a replay move

Todo KERBAL-REPLAY-ANIMATIONS. One lane, two halves: the new in-game category `KerbalMotions` (6 FLIGHT cells) checks the pose of
every motion on every suit against stock's own clips and draws all of them to `kerbal-motions.png`; then a real EVA on the pad (walk,
flag, golf) is recorded and shown in a Mission Rewatch. New with it: `PartAction button=experiment experiment=<id>`.

Run `2026-12-28_1333` (`logs/flights/kerbal-motions-run1/` on the PC): PARSEK-FAIL(results), 3 of 5 cells. The recorded and the
replayed walk, flag and golf agreed within 0.06 s and nobody stood in the T pose. Two cells were red: the folded parachute and the
helmet lamp did not follow the body (the mod's fault, fixed), and the plain female suit was compared with the vintage one (the
test's fault, fixed: stock's prefab of that suit carries the other's name in its `partInfo`). Its pictures also showed him planting
with empty hands: the flag came only once it was named. He now holds it while he plants (sixth cell).

Run `2026-12-28_1418`: INVALID at the new camera step, which a Mission Rewatch refused (the seam now frames the watched ghost there).
Its in-game half is green: 6 of 6, all 8 suits, 43 motions each compared with stock's clip, worst 0.00 degrees.

Run `2026-12-28_1433` (`logs/flights/kerbal-motions-run3/`): PASS, 200 s. All 6 cells, and in the Mission Rewatch his recorded walk,
flag and golf are shown with the flag and the club in his hands; the pictures show him walking, planting and at golf.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-27-kerbals-move-in-replays | operator by the calibration discipline (stock-minimal) | LIVE-PROVEN `2026-12-28_1433`. A kerbal's walk, flag and golf recorded at their changes and played on his ghost with stock's clips | D5 eva-branch; D7 flag-plant; D14 kerbin, sandbox, scene-flight |
