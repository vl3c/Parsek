# FRZ-1: kerbals frozen with DeepFreeze and USI Life Support, across a rewind

Branch `claude/project-thread-4e7qmb`, todo DEEPFREEZE-FROZEN-KERBAL-READS-AS-DEAD. Host `frozen-crew-lko`
(built by construction) on the new install `modded-cryo` (stock-minimal plus DeepFreeze Updated 1.33.0.3,
Background Resources 0.18.0.0 and USI Life Support 112.0.1, kRPC port base 50700). The mods' own part menu
buttons are pressed with the new `PartAction button=menu event=<name>`. Not covered: a Re-Fly and a ship
held back for a later flight (unit-tested), and a failed or an emergency thaw.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FRZ-1-frozen-crew-across-rewind | operator by the calibration discipline (modded-cryo, `frozen-crew-lko`) | **PASS** at the first try of the corrected lane, 2026-12-28_2155 at d5b7527899, 175 s. Three kerbals frozen in orbit, one before the recording, count as aboard at its end; the rewind frees the one frozen in its save; past the end the ship is back with all three frozen, and each wakes up in the part he was frozen in | D9 rewind-to-launch, fast-forward; D14 kerbin, sandbox, scene-flight, scene-ksc, scene-editor, warp-1x |

First flight, 2026-12-28_2105 at b6706d6718 (364 s), red on two checks of the lane's own setup. Parsek started recording by itself 2 s after the first freeze button, because the freeze
uses Glykerol, and again at the first thaw. So the rewind save had Jebediah still in his seat (nobody frozen to
free) and there were two recordings. What it proved, which is also what a player with the default settings
gets: a rewind to a save made while a kerbal is being frozen brings the ship back once with 3 of 3 frozen
aboard, all three Aboard at the commit, and `FrozenCrewThawed` passed 1 of 1. The lane now switches
`autoRecordOnFirstModificationAfterSwitch` off after every load. Measured at 1x: a DeepFreeze freeze 6.2 s, a
thaw 4.0 s, the CryoTank at once; the waits are cut to match. DeepFreeze logs "unable to connect to USI LS
mod" and USI one NullReferenceException in `LifeSupportManager.TrackVessel` at each freeze: between the mods.
