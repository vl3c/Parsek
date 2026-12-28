# EVA-28: a replayed kerbal's helmet lamp

Todo KERBAL-HELMET-LAMP-DARK-ON-REPLAYS. A night EVA on the pad with the helmet lamp switched on and off, then its Mission Rewatch.
New with it: `EvaMove lamp=on|off`, and a seventh cell of the in-game category `KerbalMotions` (lane EVA-27): on every suit the lamp
is read off the kerbal and the ghost's light, compared with stock's own, burns only between the two changes.
Both flights passed on the first attempt: EVA-28 `2026-12-28_1645` (148 s), EVA-27 `2026-12-28_1647` (176 s, 7 of 7 cells).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-28-helmet-lamp-lights-on-replay | operator by the calibration discipline (stock-minimal) | PASS `2026-12-28_1645`. The helmet lamp recorded on and off, and shown on the ghost at the same moments | D5 eva-branch; D14 kerbin, sandbox, scene-flight |
