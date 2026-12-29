# The mod packs' picture lanes gate, and four small repairs of the test tools

No new lane. AST-1 to AST-4 and PP-141 flew green on it the same day (`2026-12-29_1600` to `_1629`); what
else flew is below.

- **65 picture lanes of mod packs are armed** (todo PARTPARITY-MOD-LANES-GREEN-ON-REAL-FAULTS). They
  only reported before and passed with real faults among their fails. Each label has a read list
  (`harness/partparity/read-<profile>.json`): the fails of its newest flight with the reason each stays. A new
  fail, one three times its size, a lost case or a flame gone dark stops the lane. Tried on the archived
  sweeps: 102 of 104 newest flights pass (PP-20 and PP-78 red on faults fixed since, or chance), 28 of
  77 older ones do not, nearly all on faults that were real then. Rows of those lanes that
  say "report-only" describe their first flights. Rules: `../design-part-ghost-parity.md` Appendix I;
  the lanes left out: `harness/partparity/README.md`.
- **PP-7's chance red** (`2026-12-29_1451`, the RV-1 vernier at 30 %): a flame of six particles starts
  where the newest one happens to be. The judge now compares the offset with the real flame's own
  scatter. Re-read with the fix the sweep has no fail there; no other of 3,645 effects cases moves.
- **PP-141's slow plume** (todo PHOTO-TOOL-SLOW-PLUME): the sweep waits until a plume that Waterfall
  itself grows slowly has grown.
- **The Klaw autopilot** (todo KLAW-LANES-MISS-THE-ROCK): a probe that touches the rock without grabbing
  it, or stands still against it, backs off 8 m and comes in again, inside the same time budget.
- **Five save checks armed** (todo LANE-REVIEW-LEFTOVERS): DBR-1 and LFH-1 (`rewind` and structure),
  ASR-3, ASR-4 and ASR-8 (structure), each off two matching flights; all 60 bounds red when inverted.

- **PP-34, PP-53 and PP-54 armed too**, off their flights on 46a951369d (`2026-12-29_1654`, `_1715`,
  `_1722`): PP-53 and PP-54 have no fail in 488 cases; PP-34 has four known ones of 536. Its 20 setup
  faults are the pack's own depth masks, the same 20 as in both flights of 2026-12-23 (todo
  BLUEDOG-DEPTH-MASKS-NOT-JUDGED). A 21st, the Strawman bus fairing, broke up a second after it was set
  out, once in three flights: it is not excused, so a flight that loses it reads INVALID.
- **PP-35 fell on the test, not on the replay**: the Voyager scan platform turns to the planet the ship is
  at, and the sweep never told its ghosts which one that is (`PartParityStateDriver.TellPlanet` does now).
  Flown on the fix (`2026-12-29_1952`, 13092e1cd9): the platform points the same way on part and replay. **PP-35 is
  armed**: its list holds the known scan platform of the Mariner probe and a small patch of shading on the Voyager's.

- **PP-66, PP-67 and PP-69 armed** (USI and MKS), off the flights of PR 4068, whose fails were read there. The
  Orion's fails differ from flight to flight with the height of its plate, so its list holds those of both.

- **PP-65 armed**, off `2026-12-29_1918` on 13092e1cd9: no fail in 28 cases. The 22 of 2026-12-25 were
  plume meshes of unlit engines, which the sweep leaves out since 2026-12-28.

- **PP-68 and PP-77 armed**, off `2026-12-29_1958` and `_2006` on 13092e1cd9: neither has a fail. PP-68's 14
  habitats that could not be set up before are now. PP-77's list holds two things that move by themselves or
  are known: a wisp of smoke of the radial jets at low power, and where the puffs of the mini-sub pod's 25
  thrusters start.

No flight is owed. PP-55 stays report-only: its pulse engines flash out of step with their replays.
