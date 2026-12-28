# FRZ-1: kerbals frozen with DeepFreeze and USI Life Support, across a rewind

Branch `claude/project-thread-4e7qmb`, todo DEEPFREEZE-FROZEN-KERBAL-READS-AS-DEAD. Host `frozen-crew-lko`
(built by construction) on the new install `modded-cryo` (stock-minimal plus DeepFreeze Updated 1.33.0.3,
Background Resources 0.18.0.0 and USI Life Support 112.0.1, kRPC port base 50700). The mods' own part menu
buttons are pressed with the new `PartAction button=menu event=<name>`. Not covered: a Re-Fly and a ship
held back for a later flight (unit-tested), and a failed or an emergency thaw.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FRZ-1-frozen-crew-across-rewind | operator by the calibration discipline (modded-cryo, `frozen-crew-lko`) | AUTHORED 2026-12-28, **NOT FLOWN YET**. Three kerbals frozen in orbit, one before the recording, count as aboard at its end; the rewind frees the one frozen in its save; past the end the ship is back with all three frozen, and each wakes up in the part he was frozen in | D9 rewind-to-launch, fast-forward; D14 kerbin, sandbox, scene-flight, scene-ksc, scene-editor, warp-1x |
