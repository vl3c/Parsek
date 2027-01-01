# PP-171, PP-172, SML-4 and SML-5: what was left on supported mods

Branch `claude/project-thread-06wn4d`, todos REALCHUTE-SUPPORT, KSP-TETHERS-NOT-ON-REPLAYS and SEAMLESS-NEVER-TRIED.
All four flew green at their first flight, at 5820764a. PP-120 (Dock Rotate) is changed on the same branch and green again; its row
is in `2026-12-28-docking-port-turns.md`. PP-120, PP-171 and PP-172 need this branch's DLL; PP-120 and PP-172 fly on
`modded-parts`, PP-171 on `modded-realchute`, the two Seamless lanes on `modded-seamless`. Not covered: the switch
dialogs of the map with Seamless, which the test commands can not answer.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-171-realchute-canopies-recorded | operator by the calibration discipline (modded-realchute, `eva2-lko-crewed`) | LIVE-PROVEN 2026-12-29: `2026-12-29_1937` at 5820764a, PASS, 1 of 1, 100 s wall (todo REALCHUTE-SUPPORT). In-game category `RealChuteRecording` (1): the main and the drogue canopy of one part open, are cut and are packed again; the flown ship's recording and the background one hold each canopy's own events in order | D14 kerbin, sandbox, scene-flight |
| PP-172-kerbal-put-back-on-the-line | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`) | LIVE-PROVEN 2026-12-29: `2026-12-29_1707` at 5820764a, PASS, 306 s wall (todo KSP-TETHERS-NOT-ON-REPLAYS). A flight ends with a kerbal outside on her KSP Tethers line; after a rewind ship and kerbal are put back and the mod finds the line again, clipped to the same part under its new ids | D5 eva-branch; D9 rewind-to-launch; D14 kerbin, sandbox, scene-flight |
| SML-4-seamless-discard-refly | operator by the calibration discipline (modded-seamless, `gloops-airshow` with `rewind-b9`) | LIVE-PROVEN 2026-12-29: `2026-12-29_1939` at 5820764a, PASS, 94 s wall (todo SEAMLESS-NEVER-TRIED). QL-5's Discard Re-Fly with Seamless installed: the game of the separation is back at the Space Center, the slot open, no attempt left. The mod did hold that load for its camera move, and all of it was still there when the load came | D9 rewind-to-separation, revert-during-refly-dialog; D14 sandbox, scene-flight, scene-ksc |
| SML-5-seamless-far-watch-and-rewind | operator by the calibration discipline (modded-seamless, `refly-a-recorded`) | **CHANGED 2027-01-01 for the near camera that ends at 50 km, flight owed** (takeover at 50 km; design-far-watch.md 8.4). LIVE-PROVEN 2026-12-29: `2026-12-29_1941` at 5820764a, PASS, 120 s wall (todo SEAMLESS-NEVER-TRIED). FW-13's far watch takes over at 190 km and hands back without a switch by the mod, then a committed pad recording is rewound to its launch, behind the mod's camera move | D9 rewind-to-launch; D14 kerbin, sandbox, scene-flight, scene-ksc |
