# Career: long sessions, two careers in one session, late science and two deaths

Five new lanes, authored and flown green 2026-12-27. All run on `cs-career-mun4` in the stock-tree
instance and end with the career's ground truth (`LedgerGroundTruth`). CS-8 and KD-2 give two ledger
fixes that had unit tests only (todos SCIENCE-AFTER-TAIL-TRIM-LOST, ONE-DEATH-PENALTY-PER-FLIGHT and
BACKGROUND-DEATH-NO-PENALTY-ROW) their first flight; SWS-2 and SOAK-1 ask what stays behind when the
game is not restarted.

New for these lanes:

- `fixture.secondSaveTemplate` stages a second committed save as `<runSave>-b`, so a lane can go from one
  played career to another. The verifiers still read the run save only, so a lane ends in it
  (`../design-autotest-harness-core.md`, the `[fixture]` block).
- The mission `landed_transmit` sends the science a landed ship holds. No seam verb transmits.
- Two crafts on the host, `CS Flea Probe Antenna` and `CS Flea Two Pods`, both the committed
  `CS Flea Probe` with one part more or changed (`harness/tools/build_cs_flea_stand_crafts.py --check`).

Read on the first flights: every recordings count; in CS-8 how far from the pad the ship lands (the stand
has to stay loaded, under 2.3 km); in KD-2 the size of the two reputation losses at reputation 115; in
SOAK-1 every growth limit and the wall time (estimate 15 to 18 minutes). SOAK-1's row and career compare
gate from the first flight, so a limit that is too tight reds it once: read the `verify soak` line before
calling it a leak. The rewind and structure blocks report only until then.

SOAK-1's first flight (`2026-12-27_0506`, 728 s) flew all five rounds with the career intact and went red on
two rows: RecordsDepth, a known loss of this older save, now declared; and memory, about 29 materials and
12 MB of managed memory more a round, past RFF-8's limits. Whose they are, one run can not say, so
SOAK-2 (a fifth lane) flies the same rounds with nothing recorded. `MemoryProbe` now also logs
`memprobe-materials`, the names that have more materials than at the probe before. SOAK-2
(`2026-12-27_0524`) grew as fast as SOAK-1, by the launched ship's own variant materials, so recording does
not leave them, and SOAK-1's two limits now sit above both (todo LONG-SESSION-FLIGHTS-LEAVE-MATERIALS).

Not covered: SOAK-1 sees a leftover warp or launch lock (stock then refuses the next warp or launch), not
a leftover camera or window lock, because no seam verb lists the lock stack.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CS-8-science-after-the-landing-rest | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0452`, 331 s). A ship leaves a probe stand on the pad, hops, lands, stands still for 45 s and transmits its crew report; the commit trims the wait, so the send lies after its recording's end and inside the stand's. The science stays with the ship, comes back once after a Rewind to Launch, and a second ship that brings the same report home is paid nothing. | D5 controlled-decoupled-child, D8 funds / science / recalc-engine / ksp-state-patcher / ground-truth-harness, D9 rewind-to-launch, D14 |
| KD-2-two-kerbals-die-apart | operator by the calibration discipline (stock-tree; tag `flown`) | **CHANGED 2026-12-29, RE-FLOWN GREEN `2026-12-29_2030` PASS attempt 1 (build of 39311c05)** (game actions design 9.4.1, `2026-12-29-stand-ins-only-at-home.md`): the next free pilot gets the dead pilot's seat by itself. **LIVE-PROVEN 2026-12-27** (`2026-12-27_0530`, 170 s). A kerbal dies on a dropped capsule the player is not flying, the flown one 30 s later. The commit files one reputation loss per death, each on the ship its kerbal died on; after a Rewind to Launch each lands at its own moment and the reputation ends where KSP had it. | D5 controlled-decoupled-child, D8 funds / reputation / recalc-engine / ksp-state-patcher / ground-truth-harness, D9 rewind-to-launch, D14 |
| SWS-2-two-careers-in-one-session | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0526`, 139 s; again `2026-12-27_2328`, 177 s, its loop one ship at a time). Career A is left with an open Re-Fly slot and a looping mission; career B (`career-earned-ksc-jeb-home`) is loaded through the main menu, holds only its own recordings and pools, flies and commits, is left and read back; then A is loaded again. careerCompare is clean, the slots and the loop's clock are the same, no id of the other career shows in either, and A's slot still opens a Re-Fly, which is discarded. | D1 discard-rollback, D5 controlled-decoupled-child, D8 funds / ground-truth-harness, D9 rewind-to-separation / unfinished-flights-stash, D14 |
| SOAK-1-five-flights-in-one-session | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0556`, 731 s). Five flights in one session, each committed and recovered: two rewound to their launch, one taken back with F9 out of the burn, a Mission Rewatch after the last. A MemoryProbe after each: vessels, ghosts, rewind points and supersede rows stay equal, rows, files and memory grow under a limit per round. Each rewind's replay and the visit give the career save back (careerCompare, three pairs). | D8 funds / ground-truth-harness, D9 rewind-to-launch / rewind-to-launch-repeat, D14 |
| SOAK-2-five-flights-none-recorded | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0524`, 668 s). SOAK-1's control: the same five flights and recoveries with the same number of loads, nothing recorded. The soak row reports only: its slopes are what the game leaves behind by itself, and each probe names the materials that stay. | D14 |
