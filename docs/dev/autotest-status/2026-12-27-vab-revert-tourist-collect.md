# RVT-2, TOUR-2 and SDM-2: a revert to the VAB, a tour flown home, and science taken out of the pod

Authored 2026-12-27 from a reading of the code; all three are green. Before this no lane kept a flight made after a Revert to VAB,
completed a tourism contract, or took results out of a container by hand and then recovered and rewound. All three use
`cs-career-mun4` on stock-tree and end with the ledger ground truth. Every log line they ask for was checked against a sample
built from the C# format string and against one bad sample per failure; that proves the patterns, not the flights.

New for them: `PartAction button=takeall` (an EVA kerbal's "Take Data" on a pod or container, everything the part holds in one
press; `docs/dev/design-autotest-command-seam.md`) and the craft `CS Tour Orbiter` (`build_cs_orbiter_craft.py --variant tour`:
CS-4's proven CS Orbiter with a probe core and a battery above the pod, because a tourist does not fly a ship). Found on the
way: todo TOURIST-LEFT-AFTER-REWOUND-TOUR, fixed 2026-12-29.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RVT-2-revert-to-vab-then-fly-it-again | operator by the calibration discipline (stock-tree, `cs-career-mun4`; tag `flown`) | **SPEC CHANGED 2026-12-30, GREEN WITH IT `2026-12-30_2336` (198 s; todo EDITOR-CLOCK-LATE-AFTER-REVERT): it also requires the editor's clock put back to the launch.** Its first flight with it, `2026-12-30_2208`, put the clock back (185829.91 to 185799.99) and was red on the lane's own window, which began at 185800; the window is wider now. LIVE-PROVEN 2026-12-27 (`2026-12-27_1039`, 189 s). The first try drops a second ship with control and is reverted to the VAB: its recordings, its rewind point and that point's file are gone and the launch is refunded. The ship is launched again from that same editor, flown and saved; Rewind to Launch goes to the second try's start, both ships come back once each, and the launch is paid once | D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-editor, scene-flight, scene-ts |
| TOUR-2-tour-flown-home-then-rewound | operator by the calibration discipline (stock-tree, `cs-career-mun4`; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_1142`, 982 s). A tourist flies alone to Kerbin orbit and home on CS-4's mission; the stop pays in flight, the tour at the recovery, and stock sends him home. After the rewind the tour is unpaid and he is held as a passenger and refused a seat; when the clock passes the recovery the contract is closed, funds, science and reputation equal the first time's, and he still can not be seated. Added 2026-12-29 and flown green (`2026-12-29_1635`): at that moment he leaves the roster for good | D8 kerbals, contracts; D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
| SDM-2-take-everything-from-the-pod | operator by the calibration discipline (stock-tree, `cs-career-mun4`; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_1042`, 153 s). On the pad a kerbal stores an EVA report and a crew report in the pod, takes both out in one press and boards with them; the flight's log has both leaving and coming back. The recovery pays each once, the rewind takes both away, and the crossing gives both back once | D5 eva-branch; D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
