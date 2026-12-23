# Multiplayer implementation - master plan

In progress. The plan is of 2026-11-14, with the owner's answers and the milestone ladder of
2026-11-15; work was paused after the first 47 tasks and resumed on 2026-12-21, when main (1.0.x)
was merged into the branch (#3396). A full review on 2026-12-22 checked every open task against
today's code, a second and deeper one the same day and the owner's answers changed more;
`task-index.md` E.3 lists what. As of 2026-12-23 (`multiplayer` 422c41a58b) 150 tasks are merged and
9 spikes flown; 92 are left, in 86 pull requests. 12 of the 92 are in review, 6 more are built on
branches, S7 is flown with its report on a branch, and 6 are merged in part.
All of it lands on the branch `multiplayer`, not on main (section 3, rule 10).
The multiplayer mode ships as version 1.1.0 (owner, 2026-11-14), and 1.1.0 holds
multiplayer only (owner, 2026-11-15); single-player fixes ship from main as 1.0.x.
Source paths and line numbers were measured at main `ab1cc9478` (2026-11-15), or on 2026-12-22 where
a plan says so; whoever picks up a task re-reads the code first.

This folder holds the implementation plan for the competitive multiplayer mode ("the space
race"). A race is one whole multiplayer game: a full Sandbox, Science or Career playthrough by
up to four players, scored across every milestone. It is not a contest for one chosen goal, and
there are no race types or presets (owner, 2026-11-15). The design is
`docs/dev/design-competitive-multiplayer.md` (v3); the measured list of
prerefactors is `docs/dev/research/multiplayer-base-refactoring-2026-11-14.md`. Nothing here is
code. Every task below is one pull request with its own tests, docs and one clean review.

## 1. What is in this folder

| File | What it is | Read it when |
|------|------------|--------------|
| `README.md` | this file: the rules, the decisions, what starts first, the owner's questions | first |
| `task-index.md` | every task once, with its dependencies, its wave or the pull request that merged it, its milestone (section F), the shared files, the PC use, what to start now (C.2) | picking the next task |
| `design-corrections.md` | 138 corrections to the design found while planning, folded into design v3 on 2026-11-15 (kept as the record; its design line numbers are v2's), and 27 questions for the owner with their answers | to see why the design changed, or which questions are still open |
| `r0-spikes.md` | 17 spikes on the owner's PC that settle the open feasibility questions; no spike holds R1-03, R1-04 or P1-03 any more (2026-12-22) | S0 to S6 and S11 are flown; S7 too, its report is on a branch; S9, S10a, S10b and S12 next |
| `r0b-prep-small.md` | prerefactors P12, P11, P7, P1, P10; all merged | for the record |
| `r0b-prep-playback.md` | prerefactors P2c, P2a, P2b (the second playback lane); all merged | for the record, and for the lanes still owed |
| `r0b-prep-map-watch-codec.md` | prerefactors P3 and P6 (merged), P3b (deferred; rewrite it before building it) | when watching a rival is scheduled |
| `r1-mode-and-setup.md` | the Multiplayer mode, the race mark, the race freeze, the Start New window, create, join and continue, the setup dialog | phase R1 |
| `r2-sites.md` | the four space centers, the camera, the launch-site rule | phase R2 |
| `r3-export-and-exchange.md` | standings, the shared folder, sync, import, disclosure facts | phase R3 |
| `r3-rival-world.md` | the rival store, rival ghosts, map presence, leftovers, flags | phase R3 |
| `r4-r6-board-and-rules.md` | the board, the ladder, the Space Race window, end date, no retakes | phases R4 and R6 |
| `r5-looks.md` | player colors, suits, tinted lines and labels | phase R5 |
| `test-and-harness.md` | generators, fake transport, seam verbs, harness lanes RACE-0 to RACE-20, the two scripted players (lanes RCA and RCB) and the integration lanes RCI; the one list of what only the owner proves (section 1) | all phases |

Each plan file has the same ten sections: scope, what it needs, what it found in the code, the
shapes it adds, the tasks, tests, risks, what other plans must know, corrections to the design,
questions for the owner. A task names its change, its proof, the registers it must update, its
size, its dependencies and whether it needs the owner's PC.

## 2. The phases

| Phase | Plans | What exists when it is done |
|-------|-------|-----------------------------|
| R0 spikes | r0 | answers, not code: site positions, scenery copy, suits, difficulty panel, plaque window, what a mod can see of debug tools; sync program speed (S8) runs last, after the race works on a plain folder |
| R0b preparation | small, playback, map | base Parsek ready for a second ghost lane; no player-visible change (the two small launch pad fixes of question Q-04 land on main outside this plan) |
| R1 mode and setup | r1 | a race save can be created, joined and picked up again; it plays like single player |
| R2 sites | r2 | each player starts at an own copy of the KSC; stock saves are untouched |
| R3 exchange and rivals | r3e, r3w | a player's flights reach the shared folder and show up for rivals as ghosts, leftovers and flags |
| R4 board | r4 | the Space Race window: milestones per player, points, messages |
| R5 looks | r5 | colors and suits per player on kerbals, ghosts, lines and labels |
| R6 rules | r4 | end date, no retakes, disclosure marks, the final board |

R7 (hardening of the anti-cheat) and R8 (recorded opponents and the solo race) of the design
are optional and not planned here. The formats reserve room for both from R3.

### Milestones

The phases say which plan a task comes from; the milestones say in what order the work becomes
something a player could see, and how that is proved without the owner's eyes. Milestone one,
MS-1, is the skeleton: two games, one folder, one flight, one board (owner, 2026-11-15: its
tasks are taken first). It is built in four steps, MS-1a to MS-1d. MS-1e (2026-12-22) puts the
screens on it, so that two people can try the race one evening. MS-2 to MS-9 are the rings
that widen it; MS-10 is the capstone, two scripted careers flown to the Mun in one race.

Each task belongs to the earliest milestone whose exit proof needs it (task-index section F
lists every milestone's tasks with their waves and its full exit proof; B.2 its critical path).
A milestone's exit proof flies in the wave after its last task, and milestones are signed off
in this order (rule 11). The labels are milestone names, not lane ids: the existing lane
`MS-1-mission-leg-trim-clone` and r4's message rows M1 to M10 have nothing to do with them.

Counts and waves as of 2026-12-23; a wave counts from today (section 5).

| Milestone | Tasks (merged or flown) | Waves left | DO / SEE | Exit proof (task-index F has the full list) |
|---|---|---|---|---|
| MS-1a Test bench and prepared ground | 56 (49) | 0 to 2 | The race test bench runs headless and the prepared ground is in; single-player Parsek is unchanged; the spike answers are in the design. | T-01, T-02, T-05 and T-38 cells; RACE-0 (T-07); `--tag race` (T-45); the campaign runner's replay (T-49); the prerefactor lanes; S13's reports |
| MS-1b A race save, created and joined | 19 (18) | 0 | Through the seam, a race save is created and three players join it at slots 1 to 3; a test game says so; a single-player save stays byte-identical. | RACE-1 (T-13); RACE-9, its own race at slot 1 (T-29); RACE-20 and the inertness test (T-44, T-10); the format and race grep gates; the race overlay's validator and staging cells (T-48; first flown by T-53) |
| MS-1c Headless skeleton: two machines, one board | 22 (14) | 0 to 2 | In xUnit alone, N simulated machines exchange standings through a fake synced folder and compute byte-equal boards in any arrival order. | `RaceFolderBuilderTests` (T-16), `RaceSyncSimulatorTests` (T-18), same files same board (T-31), the import and board tests (R3E-18, R4-04 with T-52) |
| MS-1d Live skeleton: two games, one folder, one flight, one board | 35 (24) | 0 to 4 | Two real saves share one folder: A flies and exports, B syncs and sees A's ghost and A's row; the two scripted players trade a first and see each other's ghosts. | RACE-6 (T-28, T-39), RACE-3 (T-26), RACE-2 (T-24), RACE-10 (T-35); the P2b lanes; RCA-1, RCB-1, RCA-2 to its sync head (T-53), flown under a lease (T-60) |
| MS-1e Two people, two PCs, one evening | 14 (11) | 0 to 2 | From Start New two friends create and join a game through screens that look like stock KSP, fly from the stock space center, see each other's ghosts, read the Space Race window and continue the next evening. | RACE-19 (T-43); the R1 form and model tests; the R4 presentation and claim tests; then the owner's play test, which gates nothing |
| MS-2 The four sites | 18 (13) | 0 to 2 | Each player's space center sits at the player's site; launches, recoveries and the editor follow it; stock Kerbin comes back after a race; scripted player B flies from slot 2. | SITES-1 to SITES-3 (R2-12 to R2-14); RACE-11 (T-36); RACE-16, RACE-17 (T-42); the R2-12 / T-50 schedule row (stage S3, flown with or after T-53, wave 4) |
| MS-3 Edit evidence and self-heal | 7 (0) | 1 to 4 | A changed or deleted standing is caught by the witness log; offline exports copy out later; a foreign edit of the own subfolder heals; a new PC gets the player's own history back. | R3E-19, R3E-20 and R3E-29 tests; R3E-24's cell on RACE-9; RACE-8 (T-25); RCI-1 to RCI-9 (T-55) |
| MS-4 The rival world beyond flight | 30 (16) | 0 to 5 | Rivals everywhere outside the one flight: leftovers, map and Tracking Station objects, labels, flags, plaques and the ghost budget, none leaking into the career. | RACE-4 (T-27); the rival-lane and isolation cells on RACE-10 and RACE-11; RACE-2's Tracking Station step; RACE-12 over a harvested folder (T-33) |
| MS-5 Messages and the finished window | 6 (3) | 0 to 3 | Each change of a first is told once, also one that happened while the game was closed; a cell says when to rewind to see that flight; every state of the window is photographed. | RACE-7 (T-32); `SpaceRace` and `SpaceRaceFlight` on RACE-9 and RACE-10; the message tests; the census step (R4-12) |
| MS-6 Scoring rules | 13 (3) | 0 to 4 | The board marks tools, debug completions, save marks, uncounted parts, a differing content table and locked settings; a test game's test-tools mark alone still scores. | R3E-08, R3E-09, R1-19 to R1-22, R6-01, R6-05, R6-06, R6-12 tests; `RaceFacts` on RACE-10; RACE-15 (T-41) |
| MS-7 Looks | 7 (6) | 0 | Kerbals and EVA ghosts wear their player's look; a rival's look shows without Making History; the suit choice is blocked in a race save. | `RaceLooks` on RACE-9; `RaceLooksFlight` on RACE-10; the `GhostVisuals` cells on H15; the zip-listing cell; R5-11's single-player half on RACE-20 (its log contract) |
| MS-8 End date and no retakes | 10 (0) | 2 to 5 | No retakes, the end date with a final board and joint winners, late standings and the keep rule; a scripted player retakes by rewind and flies a Re-Fly against a rival. | the R6 and R3E-21 tests; T-37; RACE-14 (T-40); RCA-3r to RCA-3f and RCB-3r to RCB-3f (T-56, stage S4) |
| MS-9 Sync tuning (S8, last) | 4 (0) | 4 to 6 | The poll numbers are tuned on real sync clients; the copy worker exists only with the owner's yes. | S8a and S8b; R6-10's tests and diagnostics budget; R3E-23's worker tests |
| MS-10 Two scripted careers to the Mun (capstone) | 3 (0) | 1 to 6 | Both scripted players fly their whole careers to the Mun in one race from two sites, and the board oracle agrees at every stage. | RCA-1 to RCA-5 and RCB-1 to RCB-5 on two slots (T-57, stage S5), with the board oracle (T-51) |
| unanchored | 8 | 0 to 4 | P3b-01 to P3b-04, R3W-26 and R5-06 wait for the Watch camera; R2-16 and R5-05 are merged | - |

What each milestone still misses ("built" means written and not merged; the owed flights are lanes of
merged tasks):

- **MS-1a:** the spikes S9, S10a (the owner's saves), S10b and S12, S7's report, the close-out S13.
  Owed flights: the lanes of P2b.
- **MS-1b:** the overlay writer of T-48. Owed flight: RACE-1 again, after its fixed pattern.
- **MS-1c:** R3E-16 (#3524), R3E-27 (#3525), R3E-11 with T-52 (#3541), R3E-18 with R3E-22 and T-18
  (built), and T-31, which nobody has started.
- **MS-1d:** R3E-17 and T-17 (built); T-19, T-21, T-50; the lanes T-35, T-39, T-24, T-26, T-28, T-53.
- **MS-1e:** the table of R1-19, the notes on the Continue page (R1-26), Sync now (R4-09); then the
  owner's evening.
- **MS-2:** R2-13 (#3547, not flown), R1-27, T-46 and the lanes T-36 and T-42.
- **MS-3, MS-8, MS-9, MS-10:** nothing of them is merged. The first to come are R3E-19 and R3E-29
  (MS-3) and R3E-21 (MS-8), after R3E-18; T-51 (MS-10), after T-21; and S8 (MS-9), after T-28.
- **MS-4:** R3E-13 and R3W-32 (built); R3E-14, R3W-11, R3W-12, R3W-22 to R3W-25, R3W-29, R3W-30,
  T-47 and the lanes T-27 and T-33.
- **MS-5:** R4-07, the lane T-32, and the camera half of R4-11, which is deferred.
- **MS-6:** R3E-08 (#3520), R3E-10, R3E-15, R6-01 and R6-05 (#3541, the last three without the debug
  completions or the test tooling); R3E-09, R3E-25, R6-06, R6-12 and the lane T-41.
- **MS-7:** R5-09 (#3548).

The two scripted players (test-and-harness section 4b) are a track through the ladder, not one
late milestone: player A replays the single-player career campaign on a race overlay, player B
replays it from another site and on another schedule, and each stage joins a milestone's exit
proof (S0 MS-1a and MS-1b, S1 and S2 MS-1d, S3 MS-2, S4 MS-8, S5 MS-10).

## 3. Rules every task follows

These bind every task. Where a plan file says otherwise, this section wins and the plan file is
wrong.

1. **One task, one pull request**, with unit tests, the docs it changes and one clean-context
   review before merge. A pull request merges when green. No task bumps the version, tags or
   releases.
2. **Nothing lands without a caller.** The architecture suite counts every production method
   that nothing reaches (`docs/dev/arch/README.md`, "Code facts"); a method only an xUnit test
   calls counts, and the count may not rise. So a port member, helper, overload or facade
   member lands in the pull request of its first caller. An in-game test cell or a seam verb
   in the same pull request is a valid first caller, and is preferred over joining two tasks.
   Where tasks share a pull request the plans say so: only the groups listed at the top of
   `task-index.md` (2026-12-22; it was "never more than two"). Such a pull request keeps one commit
   per task.
3. **Dropped tasks keep their ids.** R1-13, T-08, T-09, T-11, T-14, T-15, T-22, T-23, R2-10,
   R3E-05, R3W-31, R4-14, R6-09, R5-13, P1-04, P12-02 and R1-01 are dropped; each keeps a heading that says
   what replaced it. No task is renumbered; a new task takes the next free id of its plan (R5-14,
   added 2026-11-15; R1-19 to R1-22, R3E-25 and R6-12, added 2026-11-15 for the rulings on the tech
   tree and the counted parts; R1-23 and T-37 to T-59, added 2026-11-15 for the milestones and test
   games; R1-24 to R1-27, R3E-26 to R3E-30, R3W-33 and T-60, added 2026-12-22 by the reviews and the
   owner's answers; R2-16, added the same day after the space center spikes). T-61 is
   not used: the review's name for what is R1-25. P2a-01 is a specification, not a pull request.
4. **Race code is inert outside a race save.** Two answers, never one (R1-04, R1-24): does this
   save carry a race mark (the sites and the held rules follow it, also while Parsek is off), and
   is the race active (everything else: sharing, the board, rival ghosts, the race screens). And
   nothing shared is written while Parsek plays an old copy of the game or is off (R1-25). A
   single-player save gains no node, no file, no window and no cost from any task. The isolation
   gates (R1-06, R3W-27) and the "rivals change nothing" lanes prove it.
5. **Race formats.** R1-12 registers both format rows (`race-link`, `race-exchange`) and writes
   the next free golden folder (expected today: `v4`). R3E-04 registers nothing and adds the
   golden folder after it (expected today: `v5`) at the same format numbers. Both use T-01's
   driver. One pin class, `RaceFormatPinTests`. Every number this plan writes into files or
   into an enum another build reads (a golden folder `v<N>`, a `GameActionType` id, an enum
   member saved by name and number, a registry dimension id such as `D19`, the
   `GhostPlaybackSkipReason.HostFiltered` value) is "the next free number when the task
   lands"; where a plan file names one (`v4`, `v5`, `VesselEnded = 45`, `HostFiltered = 20`,
   `D19`), read it as "expected today". Rule 10 says who renumbers. A race keeps the `raceFormat` it
   was created with for life (2026-12-22): a build that raises `RaceFormat.Current` keeps the writer
   of every earlier format, frozen by its golden folder, and goes on writing a race's own (R3E-01,
   R3E-04).
6. **No thread.** Every file access is on the main thread until the owner allows the one copy
   worker (question Q-18, after spike S8, which runs last). The plan builds the main-thread
   form first, with the design's default poll numbers.
7. **In-game test categories and their lanes.** The first test of a new in-game category
   regenerates the lane catalog (`python harness/tools/lane_catalog.py`) in its own pull request. A
   spec that runs a batch pins the tally of every category it runs, and a tally counts every cell
   of the category (`total=` is attribute-exact), so every spec that runs a category is re-pinned
   together when a cell is added. The race categories have six such specs: the host lanes RACE-9
   (T-29, merged), RACE-10 (T-35) and RACE-11 (T-36, both wave 0), one per scene, which run them in
   a race save; RACE-20 (T-44), which runs `RaceFacts` and `RaceFactsTrackingStation`
   in a SINGLE-PLAYER save, one `RunTests` step per category in that category's scene (the cells
   that need a race save skip there, the single-player halves run), so a cell added to one of those
   two re-pins RACE-20 with its race host; and the SITES lanes, which pin their own categories
   (`RaceSitesStock` in SITES-2, R2-13; `RaceSitesEditor` in SITES-3, R2-14). RACE-9
   creates and joins its own race at slot 1; RACE-10 and RACE-11 move onto the staged race when the
   rival categories need rivals (R3W-09, R3W-20). A spec that does not pin a category yet needs no
   re-pin when a test is added to it (R5-14's `RaceLooks` cell re-pins RACE-9 if that has landed); once a spec pins it, a test added to it
   re-pins that spec's tally in the same pull request. A cell that needs no race save goes into an
   existing category on its existing host instead (`GhostVisuals` on H15; `GhostMap` on S1.6 in
   FLIGHT and H44 in TRACKSTATION, both re-pinned for a new cell), so it flies the day it lands;
   the single-player half of a race cell runs on RACE-20 (T-44). Every race lane is tier operator
   with the tag `race` (T-45). A spec runs several `RunTests` steps only when each names one
   category and the spec sets `batchVacuityOptOut = true` with a reason (`hlib.py:8321-8343`).
8. **New player-facing surfaces** (the kinds `.claude/CLAUDE.md` forbids: windows, popups, badge
   counters, panels) are only the ones the owner asked for, the same list as design section 0: the
   Singleplayer / Multiplayer window that Start New opens before the career type selection (owner,
   2026-12-22; it replaces the separate Multiplayer entry in the main menu, which is not built),
   the race setup dialog with its Create, Join and Continue pages, the Space Race window, and, only
   if spike S7 shows the stock plaque window cannot show a rival's text, one small popup for
   reading a rival's flag (question Q-21, owner, 2026-11-15). That is four, the last one
   conditional. R1-14 writes the first three into `.claude/CLAUDE.md`, in its list of owner-ruled
   exceptions, with the full ruling in `design-gui-inventory.md` section 8; R3W-25 adds the popup
   there only if S7 fails. The Route History window is an older single-player exception of
   `.claude/CLAUDE.md`, not one of these. Not new surfaces: the Multiplayer section of the existing
   Settings window, hover text inside the Space Race window, one-shot screen messages for events,
   the blocks on stock controls (the greyed "allow other launch sites" option, R2-08; the
   greyed progression settings, R1-21; the blocked suit choice, R5-14), which use the existing
   stock-control annotation exception, and the stock confirmation dialog that warns before a
   create, join or load of a game whose tree or part values differ (R1-20), the same stock dialog
   the setup already uses for confirmations. **All of them look like stock KSP.** The owner's
   ruling, 2026-12-22: "the UI should look like stock KSP, and I was thinking of adding a new
   window for Singleplayer / Multiplayer before the career type selection". How:
   - Start New: Parsek wraps the button's own callback (`MainMenu.newGameBtn.onTap`); Singleplayer
     calls the one stock had set. A `ControlTypes.MAIN_MENU` input lock is held while a page is up and
     released on every way out (R1-14).
   - The pages are stock `PopupDialog`s in stock's skin, 500 wide; Create and Join have two pages each
     (R1-14, R1-15, R1-17), Continue one (R1-26).
   - The Space Race window stays an IMGUI window on Parsek's table chrome (R4-08), with a skin copied
     from stock's (R4-09); spike S6 proved the copy (2026-12-22).
   Anything else needs a new ruling.
9. **The folder is the module** (pull request #2611, on main ab1cc9478). A new source file is
   created in its module's folder, `Source/Parsek/<Module>/<Name>.cs`; a new module needs its
   rule, layer and atlas line in the same commit as its first file. A `.cs` file in the root
   of `Source/Parsek`, a rule whose folder is not on disk and a module with no file each red
   the architecture suite. The race modules register in R1-03 (`RaceCore`), R3W-02
   (`RaceWorld`) and R3E-02 (`RaceExport`), each with the design 15.4 `[forbidden]` edges whose
   two ends exist (design-corrections DC-135 to DC-138).

10. **One long-lived branch** (owner, 2026-11-15). All work of this plan lands on the branch
    `multiplayer`, cut from main 2d96af7a on 2026-11-16 at 20:45Z, after the owner answered
    the decision card "Yes, cut it and merge into it" at 20:41Z (the card's option: cut the
    branch, and merge reviewed, green task pull requests into it). A task works on a
    sub-branch cut from `multiplayer`, named `mp/<task>-<words>`, and opens its pull request against
    `multiplayer`. From 2026-12-22 on, such branches may be pushed and merged after a review and
    green CI without asking (owner's decision card, "From now on").
    Nothing of this plan reaches main until one final pull request merges `multiplayer` into
    main. That holds for the prerefactors, the harness and tooling tasks and the spike tooling
    as well as the race code. Where a plan file says a task lands "on main", read "on
    `multiplayer`". What follows:
    - **Checks.** `tests` already runs for a pull request against any branch
      (`.github/workflows/tests.yml`, `pull_request:` with no branch filter). T-45
      (#2643) added `multiplayer` to the workflow's `push:` branches, so every merge is checked as a
      whole too, on GitHub's runners only (`docs/dev/ci.md`). The metrics job stays main only.
      `multiplayer` is protected since its creation (required check `tests`, pull request required).
    - **Keeping up with main.** Main keeps receiving fixes and releases. Main is merged into
      `multiplayer` after every release from main and at least once a week, as its own pull
      request against `multiplayer` with green tests: a merge commit, never a rebase, because
      the sub-branches hang off the branch. One agent owns that merge. Generated files (the
      pin files under `scripts/arch/`, the knot canaries, the lane catalog, pinned batch
      tallies) are regenerated by their tools after the merge, never merged by hand.
    - **Fixes players need now.** A defect in single-player Parsek found while working on the
      branch is fixed on main in its own pull request and reaches the branch with the next
      merge of main. It is never fixed only on the branch.
    - **Numbers main may take first.** At every merge of main into `multiplayer`, if main
      has taken a number the branch uses (rule 5: a golden folder, a `GameActionType` id, a
      saved enum value, a registry dimension), the BRANCH renumbers in that merge's pull
      request, never main. This is safe because no build from the branch is released, test
      saves made on the branch before a renumber are thrown away, and golden folders on the
      branch are not frozen until the final merge (their checksums are rewritten with the
      renumber). A first small pull request on main that reserves the ledger row id (as
      `GameAction.cs` reserves ids today) is an option the owner can choose later; it is mod
      code on main, which needs the owner's go, and it is not part of this plan.
    - **Version and changelog.** The branch carries main's version (1.0.x, whatever main has
      taken). Entries for race changes go under a `1.1.0` heading that
      exists only on the branch, above main's sections, and nothing but race changes goes
      under it: 1.1.0 is multiplayer only (owner, 2026-11-15), and a single-player fix goes
      to main under main's own heading ("Fixes players need now", above). Main's CHANGELOG
      carries no multiplayer line until the final merge. No task bumps the version; the
      number becomes 1.1.0 only when the owner orders that release.
      The 1.1.0 section also carries the warning "do not open a race save with an older
      Parsek" (design 8, case 22), written by R6-10, the poll tuning, which runs after S8 (the
      owner put S8 last), in the plan's last waves.
    - **`.claude/CLAUDE.md` on the branch.** Main edits that file often and many of its
      entries are single very long lines, so a race task adds its text only as new lines or
      new bullets (for example one bullet under the "ParsekHarmony.cs + Patches/" entry for a
      race patch), never as words inside an existing line; then `cp .claude/CLAUDE.md
      AGENTS.md`. A merge of main then conflicts only where both sides added lines.
    - **The plan itself.** From the cut on, this folder is edited on `multiplayer` only (task
      status, re-measured line numbers, answers). Main keeps the plan as it stood at the cut.
    - **The PC.** A lane or an in-game batch for a task flies from a worktree of its
      sub-branch. The spike branch `spike/mp-r0` is cut from `multiplayer`, pushed to GitHub
      and kept there, never merged (question Q-02, answered 2026-11-16).
    - **The final merge.** Main is merged into the branch one last time, every lane is flown
      on that tip (the full run of question Q-05), and one pull request merges `multiplayer`
      into main as a merge commit, not squashed, on the owner's go. Two things are settled before
      that (2026-12-22):
      - The branch edited `RecordingOptimizer.MergeInto`, whose body is pinned in
        `Source/Parsek.Tests/SplitRulePins/unversioned-members.txt` (it now also joins the two pieces'
        `ToolUses`). The pin was re-taken with that change. Decide whether the edit needs a new
        split-rule version by the rule in `docs/dev/source-file-contracts.md` ("Optimizer split
        predicate"), or say in the pin file why it does not: no recording a player has carries a
        `ToolUses` list yet.
      - `ToolUses` is not trimmed where a recording is cut short:
        `ParsekScenario.TrimRecordingPastUT` (`ParsekScenario.Trim.cs`) and
        `RecordingOptimizer.TailTrim.cs` keep a tool first used after the cut. Harmless while nothing
        writes the list; the task that adds its first writer (R3E-08) trims both, with a cell for
        each, and this step checks that it did. (R3E-08 did: `ToolUseCaptureTests`; the pin of
        `TrimBoringTailInternal` was re-taken with it, for the reason above.)
    - **What this rule costs.** The 44 live prerefactor tasks (small, playback, map; 39 merged) reach
      main only with the final merge, so single-player Parsek gets none of their fixes early;
      every merge of main can conflict in the hot files those tasks edit (task index C.1); and
      the final pull request carries the work of about 225 pull requests at once, which is
      why every lane is flown on its tip first.

11. **Testing in parallel** (2026-11-15). Feature work and test work run side by side; the
    milestones (section 2) are where they meet.
    1. Every feature task names its proof (an xUnit class, an in-game category, a lane) and
       merges with its unit tests.
    2. Work is gated by dependencies only. A task merges when its dependencies have merged and
       its own proof is green, whatever milestone it belongs to.
    3. A test-tooling task lands no later than one wave after the feature it proves. T-20
       and T-30 land in the pull request of what they read (2026-12-22); T-12, T-16, T-18, T-19 and
       T-21 one wave after it.
    4. A milestone's exit proof flies in the wave after its last task lands, and milestones are
       signed off in ladder order (MS-1a to MS-1e, MS-2 to MS-10), even where a
       later one closes in an earlier or the same wave (MS-2's own tasks close at wave 2, before
       MS-1d; its scripted-player stage S3 flies with or after T-53, wave 4). A proof
       whose flight comes later is shown headless at its milestone: MS-1b's race overlay
       (T-48) by its hlib validator cells and the `test_run_smoke` staging cells, with its
       first flight in T-53's lanes (wave 4).
    5. A red exit proof freezes only the tasks whose dependency closure reaches into that
       milestone, until it is green again; everything else keeps merging. The measured freeze
       radius (task-index B.2 and F give the members):

    | A red exit proof of | Freezes, of the later milestones' open tasks |
    |---|---|
    | MS-1a | 80 of 80 |
    | MS-1b | 79 of 79 |
    | MS-1c | 61 of 71 |
    | MS-1d | 45 of 60 |
    | MS-1e | 28 of 57 |
    | MS-2 | 5 of 52 |
    | MS-3 | 9 of 45 |
    | MS-4 | 23 of 31 |
    | MS-5 | 4 of 28 |
    | MS-6 | 10 of 18 |
    | MS-7 | 0 of 17 |
    | MS-8 | 1 of 7 |
    | MS-9 | 0 of 3 |
    | MS-10 | 0 of 0 |

       The rejected alternative, the index rule (a feature task waits until the milestone two rungs
       below its own has closed), measured on 2026-11-15 at 20 -> 39 waves, holding 130 tasks;
       waiting only on the milestones its own dependencies sit in still gave 29 waves.
    6. No task relies on a manual check where a headless test, an in-game test or a lane can
       prove it. A race-only in-game category waits for its host lane (SPACECENTER to
       RACE-9, which is in; FLIGHT and TRACKSTATION to RACE-10 and RACE-11 at
       wave 0); the host's first flight runs every cell written so far, and a cell that needs
       no race save goes into an existing category instead (rule 7). What needs the owner's
       eyes or two PCs is listed once, in `test-and-harness.md` section 1, "What only the
       owner proves".

### Names fixed across the plans

| Thing | Name |
|-------|------|
| Seam verbs | `RaceSetup action=create\|join`, `RaceCommand action=status\|set-folder\|sync\|offline\|online`, `ListHandles kind=sites\|rivals\|board` |
| Harness lanes | `RACE-0` to `RACE-20` (test-and-harness), the scripted players' `RCA-k` / `RCB-k` (generated by T-50), the integration lanes `RCI-1` to `RCI-9` (T-55), `SITES-1` to `SITES-3` (r2); every one tier operator with the tag `race` |
| Test game | the race manifest key `testGame` (R1-23), set only by the test tools: the seam's `RaceSetup action=create` in a running game, or T-48's fixture writer staging a race save before the game starts (same manifest writer); never the setup dialog or any player-reachable path; "Test game" after the race name in the Space Race window header ("<name> - Test game"), the join summary and the Continue list; in a test game the test-tools mark alone does not stop a flight from scoring (R6-01) |
| Race gate | `RaceGate.HasRaceMark` (the save carries a race mark: the sites, the content check, the launch rules, the held settings, the suit lock) and `RaceGate.IsRaceActive` (the mark, and Parsek on: sharing, import, the board, rival ghosts, the race screens); R1-04. There is no `IsRaceSave` |
| Race freeze | `RaceCore/RaceFreeze.cs`, `WritesAllowed(out reason)` (R1-25): asked before every write of race data and every import |
| Shared trajectory | the derived public file of R3E-26 (funds, science, reputation, save epoch and unneeded names taken out), never the player's own `.prec` as it is |
| Recording rows | `REC` rows in the standing (`StandingRows.cs`, R3E-01), one per recording, so the board needs one file; the hash-named tree file holds the tree and `PROOFS` (the SHA-256 of each payload file) |
| Order of shares | the share number; the time stamp is the PC's clock as it was (design 6.5) |
| Rival map pose | `GhostMapVessels.TryGetForeignPose` (R3W-33) |
| Multiplayer window | the Singleplayer / Multiplayer window on Start New (R1-14) |
| Scene request handler | `ParsekRaceBoot.OnSceneRequest`, the only one; it calls `RaceSites.Reconcile` on every request |
| Refused load | `Patches/RaceLoadGatePatch.cs`, a prefix on `Game.Start()` that refuses a race save before its first scene (R2-02); a scene request cannot turn a load back |
| Race scenario child hook | `IRaceScenarioChild` |
| Date rule | `RaceCore/RaceCalendar.cs`, `TryAcceptDateRule`, reason `date-unit-not-second`; dates compare to the exact second, the calendar only formats them (owner, 2026-11-15) |
| Import verdict | `RivalStandingVerdict`, declared by R3E-04, filled by R3E-18 |
| Milestone table | `RaceCore/MilestoneTable.cs`, owned by R3E-11; R4-03 is only the ladder filter |
| Debug completions | wire rows `DISCLOSURE` / `DEBUG_COMPLETION`, codec member `Standing.DebugCompletions`, player mark `DebugCompleted` |
| Race content table | `RaceCore/RaceContentTables.cs`, id `race-content-1` (manifest and link key `contentTableId`), the embedded file `RaceCore/ContentTables/<id>.cfg`, made by `scripts/race/build_content_table.py` from three dumps (stock, ReStock, ReStock+) of lane RACE-22; until it is committed games name no table; a part has one version per install that differs, and any counts (Q-27); refusals `content-table-unknown` and `content-differs` (R1-19, R1-20); creator setting `allowUnscoredPlay` (on by default) and the list `PART_SETS` (`making-history`, `breaking-ground`, `restock-plus`; the ones the creator has installed ticked at first, owner, 2026-12-22) |
| Uncounted parts and save marks | wire children `REC` / `UNCOUNTED { name ut why }` (`why` = `outside` or `changed`), rows `DISCLOSURE` / `SAVE_MARK { kind detail ut }` and key `contentDiffers` (R3E-09, R3E-25); claim statuses `UncountedParts` and `SaveMarked` (R6-12); tool kind `ContentDiffers = 7` |
| Launch areas | `SiteRow.LaunchAreas`, read through `LaunchAreaGeometry.Contains` |
| Line and label style | `PlaybackTrajectoryStyle` (R5-03); label prefix `"<display name> - "` |
| Ghost map name | `GhostMapPresence.ComposeGhostVesselName`: `Ana: Kerbal X` |
| Empty catalog for the rival lane | `RecordingPlaybackCatalog.None` (R3W-09); there is no `RivalCatalog` |
| Race screen messages | Every race screen message, by task. Through one posting site, the sync driver's, landed by R3E-22, which logs `[RaceSync] Message posted:` for each: R3E-22's "<n> shared flights left the race"; R3E-18's clash note (a look or site taken by a later joiner, R1-09's rule), "<name> joined the race" and, to a fifth player, "This game already has four players."; R1-27's "<name> joined at the same moment and has space center 3. Yours is now space center 2, from the next scene on." (the later joiner moves to a free space center; same clash rule); R3E-20's heal message (files put back) and its two-computers message (the folder is being written from two computers; Sync now resumes); R4-07's holder changes, with its "While you were away" message at the first tick after a load; R6-08's two end-of-race messages. Outside the driver, each from its own task: R2-02's refused load (with R1-20's two reasons: a tree or part values that differ in a game that does not allow play without scoring, and the same in one that does when it is loaded from inside another game); R2-08's refused launch, and its snap-back message ("Other launch sites stay off: ...") only if the stock toggle cannot be greyed; R1-21's snap-back message ("Progression settings stay as this game was created") when stock's difficulty window closes with one changed; R1-22's launch warning ("This flight will not score: <part names>"); R3W-19's refused switch to a rival ghost. There are no others (R1-20's warning before a join or load is the stock confirmation dialog, not a screen message) |
| Log tags | plain: `RaceSync`, `RivalLane`, `RaceBoard`, listed in R1-06 |
| Race lane install | the `stock-tree` profile (the stock tech tree, so R1-20's check passes); `stock-minimal` loads CommunityTechTree and ProbesBeforeCrew, and the race lanes that run there do so on purpose: SITES-2 (R2-13) proves the warning path, RACE-17 (T-42) the refused load with play without scoring off, and RCI-9 (T-55) is H79's race variant on its career host there, answering the warning with `continue` because its leak scan needs no score; RACE-16 (T-42) runs on `modded-compat` to load a race save on a changed Kerbin; RACE-0 (T-07) and RACE-20 (T-44) load no race save; a lane answers a warning with the seam arg `unscoredConfirm=continue\|cancel` (default `cancel`) on `RaceSetup action=create\|join` and `LoadGame` (R1-20) |

### In-game test categories

One scene and one race-save host lane per category: RACE-9, RACE-10 and RACE-11 are the hosts
in a RACE save. RACE-20 (T-44) hosts `RaceFacts` (FLIGHT) and
`RaceFactsTrackingStation` (TRACKSTATION) in a SINGLE-PLAYER save, one `RunTests` step per
category and scene (the cells that need a race save skip there; the single-player halves
run), so it pins those two categories too and its tally is re-pinned with theirs. No other
spec runs a batch of a race category. Cells that need no race save go into existing
categories on their existing hosts (`GhostVisuals` on H15; `GhostMap` on S1.6 in FLIGHT and
H44 in TRACKSTATION, both re-pinned for a new cell).

| Category | Scene | Host lane |
|----------|-------|-----------|
| RaceMode, RaceSites, RaceExchange, SpaceRace, RaceLooks | SPACECENTER | RACE-9 (T-29) |
| RaceSitesFlight, RaceFacts, RaceRivalLane, RaceRivalIsolation, SpaceRaceFlight, RaceLooksFlight | FLIGHT | RACE-10 (T-35); `RaceFacts` also on RACE-20 (T-44, single-player save) |
| RaceSitesTrackingStation, RaceFactsTrackingStation, RaceRivalLaneTrackingStation, RaceRivalIsolationTrackingStation | TRACKSTATION | RACE-11 (T-36); `RaceFactsTrackingStation` also on RACE-20 (T-44, single-player save) |
| RaceSitesStock | SPACECENTER, a single-player save loaded after a race save | SITES-2 (R2-13) |
| RaceSitesEditor | EDITOR | SITES-3 (R2-14) |

## 4. Decisions taken while joining the plans

The eleven plans were written side by side and then checked against each other. These are the
choices made where two plans disagreed. Each is a designer choice the owner can overrule; the
ones that change the design are in `design-corrections.md`.

- The playback catalog port stays in the `Recording` module; the rival lane gets an empty
  catalog. The design's "port on the floor" cannot hold (DC-111).
- R5-03 owns the style type and the engine arguments and lands before the rival lane's style
  source (R3W-15) (DC-118).
- The groundwork for the Watch camera on a rival flight (P3b) is not in the first build. Rivals
  are seen on the map, in the Tracking Station and as ghosts nearby (question Q-07, answered
  2026-11-14 by the owner: later).
- The way into multiplayer is never hidden (question Q-08, owner, 2026-11-15; since 2026-12-22 it
  is the window Start New opens): it is visible on the `multiplayer` branch, which no player sees
  before the final merge, and each R1 task a player can see writes its CHANGELOG entry under the
  branch's `1.1.0` heading (rule 10).
- A milestone completed from the debug menu does not score, by the owner's decision D3. R3E-09
  records what spike S9 shows a mod can see; R6-01 drops those rows and marks the player.
- Test games (owner, 2026-11-15, replacing "races flown by the harness never score"): only the
  test tools make a test game (`testGame = True` in its manifest, R1-23), and two can: the
  command seam's create step in a running game, and T-48's fixture writer, which stages a race
  save before the game starts through the same manifest writer. The setup dialog cannot, and no
  player-reachable code path sets the key. The words "Test game" follow the race name in the
  Space Race window header ("<name> - Test game"), the join summary and the Continue list.
  In a test game the test-tools mark alone does not stop a flight from scoring; every other
  mark applies. A normal game is unchanged: a flight flown with a test tool scores 0 (R3E-08
  says when a recording carries the mark). So the lanes and the two scripted players prove
  holder changes, retakes, no retakes and the end date on real flights; generated rival
  folders (T-16, T-17) stay for the faults and edges flights cannot make.
- Setup lives in Controllers (`ParsekRaceSetup.cs`) behind an interface the UI declares; the UI
  cannot create a save through the `RaceWorld` facade (DC-102).
- The race world is reconciled at every scene load request against the loaded game's mark, not
  only on the way to the main menu (DC-027).

The owner's rulings of 2026-11-15 changed these plan points (each plan cites them as
"owner, 2026-11-15"):

- Dates compare to the exact second of game time, replacing whole days; only the very same second is
  shared (points counted in twelfths, design 7.8), and players level on total points at the end are
  joint winners. The calendar (the creator's day length, Q-09) only formats dates; cells and
  messages add the time of day when two dates fall on one day. R1-10, R4-01, R4-04, R4-07, R6-03,
  and the rows of r4 section 6.
- The race suit is locked to the player's race color, and the suit choice of the stock suit
  picker is blocked in a race save (only the suit choice: the same window still lets the
  player take off a kerbal's helmet and neck ring and change the suit light color): R5-10 and
  R5-11 change (no suit state is kept, so the `RACE_LOOK_DRESS` marker and its load-policy
  row are gone), and new task R5-14 blocks the suit choice.
- A race save whose space center cannot be built refuses to load (Q-10, R2-02); stock's
  "allow other launch sites" is greyed in a race created without them (Q-11, R2-08).
- The creator's choices: game name, mode, the full stock difficulty panel (presets as the fallback,
  Q-17), an optional end date, "no retakes" and shared launch sites both off by default, the part
  sets (the ones the creator has installed are ticked at first, owner, 2026-12-22) and "allow play
  without scoring" (ticked by default), always four seats, no password, settings fixed after
  creation (R1-15, R1-17, R1-18). A player may change their own difficulty mid-game and a mark
  names the changed settings (R3E-15, R6-05), apart from the progression settings, which are locked
  (R1-21, design 7.12). A player who stops keeps the seat and points; nobody can be removed
  (R1-09).
- One reference table shipped with Parsek (`race-content-1`) holds the stock tech tree and the parts
  of the base game, Making History, Breaking Ground and ReStock+ with their gameplay values; the
  tree is always the stock tree in the first build (other trees come later). The creator setting
  "allow play without scoring", ticked by default and fixed after creation, decides what a game
  whose tree or counted-part values differ does: off, it does not create, join or load; on, one
  warning, and its flights and the nodes it buys do not score. Nothing else is blocked. One checkbox
  per part set (base always counted; the creator's installed ones ticked at first, owner,
  2026-12-22); a flight with a part outside the counted sets on its path scores 0, shown at 0 points
  with the parts in the hover; a later clean flight does not score it; the nine progression settings
  are locked (R1-19 to R1-22, R2-02 and R2-08 by edit, R3E-09, R3E-25, R6-02, R6-12).
- Messages only when a rival is involved (Q-14, R4-07); after the end only final results
  (Q-16, R6-08); two computers: put back twice, then stop and say so (Q-12, R3E-20).
- A cheat tool marks everything after it, also after it is switched off (R3E-09, R6-01).
  Rival ghosts are no CommNet relays and can be targeted; leftovers are flyable vessels only;
  no rival ghosts in the Space Center view; the Space Race window opens in Flight and the
  Space Center only (R3W, R4-09, R4-11).

The review of 2026-12-22 and the owner's rulings of that day changed these:

- **Start New asks first: Singleplayer or Multiplayer** (owner). Singleplayer goes on to stock's own
  career type dialog, unchanged; Multiplayer opens the race setup. There is no separate main menu
  entry. The multiplayer screens look like stock KSP (rule 8). R1-14, R1-15, R1-17, R4-09, S6.
- **A saved multiplayer game is reopened from two places** (owner's card): stock's Resume Saved, and a
  Continue page under Start New, Multiplayer. Both run stock's own load code (R1-26).
- **At Create, the part sets the creator has installed are ticked** (owner's card; R1-15).
- **Practice does not count against you.** Teleport test mode works in a race, leaves no mark, and
  nothing from it is shared (R3E-08, R3E-09, R1-25).
- **A Mission Rewatch pauses sharing.** Rivals are drawn as they were known when it started;
  watching, focusing or targeting them is off, and `[` `]` step only through the player's own
  mission (R1-25, R3W-19).
- **A rival's ship has one map icon from the pad to the landing**, in the rival's name and color, on
  the flight map and in the Tracking Station; no path line at first. This turns around what Q-23 had
  assumed (R3W-33, R3W-18, R3W-20).
- **A wrong PC clock spoils only the evening it was wrong.** Share numbers give the order (R3E-01,
  R3E-04, R3E-18, R6-03).
- **A cheat mark travels with the cheat** through a rewind (R3E-09, R3E-15, R6-01).
- **What a rival gets of a flight** is a derived copy without money, science, reputation or kerbal
  names (R3E-26), one small file per flight, so a flight in a newer format hides only itself, and a
  flight this PC cannot read stays as last shared (R3E-27).
- **The board does not wait.** A rival's newest complete share counts at once, a half-sent one holds
  nobody back, and ghosts follow as their files arrive (R3E-18). A long first sync takes minutes and
  shows how far it is (R3E-16).
- **"No retakes" blocks only what you could have seen.** Nothing is imported before the own finished
  flight is out (R3E-17); a date keeps the share it first appeared in, also after an old save was
  opened or the local race folder was lost (R3E-11, R3E-17, R3E-29).
- **A race keeps its format** whatever Parsek its players update to (R3E-01, R3E-04, R3E-26).
- **The race folder repairs itself**: any player's game puts a deleted `race.cfg` back, and the stop
  after two computers wrote one folder ends with Sync now (R3E-20). A refused file stays refused and
  no file can fill the memory (R3E-19, R3E-18, R3E-30).
- **Beaten while you were away** is told at the next Space Center (R4-07).

## 5. What starts first

`task-index.md` puts the 86 pull requests that are left (92 tasks) into 7 waves: a task is in
wave 0 when everything it needs is merged, and in wave N when everything it needs is in a lower
wave. A wave is not a week; it only says what can run side by side. The milestones (section 2) say
what to take first: what MS-1a still needs, then the rest of the skeleton.

**Ready on 2026-12-23.** 12 tasks are in review in six pull requests and 6 more are built on pushed
branches; merging them comes first, because the critical chain runs through them. `task-index.md`
C.2 has the table with the PC use:

| Track | In review or built | Next | Why |
|-------|-----|------|-----|
| Sharing | R3E-16, R3E-27, R3E-11 with T-52, R3E-18 with R3E-22, R3E-17 with T-18 | R3E-14; R3E-21, R3E-29, R3E-19 after R3E-18 | the critical chain: two games see each other through it |
| Facts and rules | R3E-08, R3E-10, R3E-13, R3E-15, R6-01, R6-05 | R3E-09 after S9; R6-06 | the marks on the board |
| Lanes and test tooling | T-17 | T-21, T-48, T-35, T-36, T-46, T-47, T-41, T-42; T-19 after R3E-17 and R3E-18 | the proofs of MS-1b to MS-2 |
| Rival world | R3W-32 with R5-09 | R3W-11 after R3E-14, R3W-22 after R3E-18 | the rest of what a rival leaves in the world |
| Space centers | R2-13 | R1-27 after R3E-18 | the last of the four sites |
| Board | - | R4-09's Sync now after R3E-17, R4-07 after R3E-18, T-51 after T-21 | the window's last button and its messages |
| Setup | - | the table of R1-19, the notes of R1-26 | they close MS-1e with Sync now |
| Spikes | S7's report | S9, S10a, S12, then S10b and S13 | they close MS-1a; S9 holds R3E-09 |

Merge one pull request at a time and regenerate the pin files after each; two tracks that edit the
same file do not run side by side (C.2 names them). At most 6 agents build at once.

**What comes next.** MS-1b (a race save, created and joined) closes with T-48 and RACE-1's flight,
MS-1c (the headless two-machine board) at wave 2 and MS-1d (the live skeleton) at wave 4: 18 pull
requests in all, on a chain of 5 steps. MS-1e (two people play it through the real screens) closes
at wave 2. The chain is R3E-16 (in review), R3E-17 (built), T-19, T-50, T-53, and no spike is on it;
`task-index.md` B.2 has the others.

## 6. The owner's PC

The spikes and the harness lanes need the same machine. `task-index.md` section D lists every
task that needs the PC, by wave. In short:

- **Spikes:** about 3.7 hours are left (S9, S10a, S10b, S12; `r0-spikes.md` section 5; the others
  were flown on 2026-12-22 and 2026-12-23 as unattended lanes, in a small part of their hours), then
  about 3 hours for S8 (sync program speed) at the very end. They run on their own game copies, a test copy and
  a copy without the expansions, not on the dev game and not on the harness copies (question
  Q-01, answered 2026-11-16).
- **The ghost positioner change (P2b):** three pull requests, all merged: eleven lanes
  after the second (owed), a representative set of 18 lanes and three more after the third (owed;
  question Q-05, answered 2026-11-14); the full run of every lane happens once, at release time.
- **The race lanes:** every one tier operator with the tag `race`, flown on a leased copy
  (`run.py --lease --tag race`). Their first flights add about 1.98 hours one lane
  at a time (7143 s of estimates; 8 lane tasks not yet estimated), most of it the first change of
  hands (T-53) and the integration lanes (T-55); the two scripted careers to the Mun (T-57,
  MS-10) take about 2.24 hours on two slots to player A's last lane, or about 3.7 hours in turn
  on one leased copy (T-60). `task-index.md` D.4 has the
  time per milestone.
- **Everything else:** one in-game test batch or one short lane per task that says "PC: yes";
  a race-only category runs on its host lane, a cell that needs no race save on an existing
  lane. The cloud runs the unit tests, the architecture suite and the harness Python suites.
- **What only the owner proves:** one list, in `test-and-harness.md` section 1: real sync
  clients, clock skew, two operating systems, a race on two real PCs, how the screens feel,
  frame cost with real sync clients, and one real scoring flight in a normal game. A copy
  without the expansions, an older build and two installs are reached on one PC by the lanes
  and are not on it.

How a lane flies: a session leases one game copy (`ksp_lease.py claim --owner <task> --profile <p>`),
installs its build there (`provision.py --profile <p> --lease`), flies (`run.py --lease --id <lane>`,
`--tag race` or `--ids-file`) and gives the copy back (`ksp_lease.py release`). That needs no new
yes; how many copies may be in the air at once is the owner's word. The parallel runner
(`parallel_runner.py`), a tier, a paired lane and a two-slot campaign need the whole machine: they
refuse to start while any lease is live, so they wait for a window in which one session has the PC.
What always runs alone: the spikes' frame-cost session (S8b).

## 7. Questions for the owner

`design-corrections.md` part 2 lists 27 questions (Q-01 to Q-27), each with options and a
recommendation. Part 2 orders them by when the answer is needed; the groups below order them
by what the owner has to do, so Q-06 sits under "assumed" here. Twelve were answered on
2026-11-15 and three on 2026-11-16; Q-23 was settled and Q-27 answered on 2026-12-22; 5 remain open.

**Assumed as recommended, the plans already follow it (1).** Q-25 two copies racing on one PC as an
optional lane. (Q-06, P6 in parallel, is done.)

**Settled on 2026-12-22 without a new question.** Q-23 is turned around: a rival's icon shows inside
an atmosphere too, from the pad to the landing. The owner's ruling of 2026-11-15 that rival ghosts
show "on the map and in the Tracking Station" makes no exception for low flights, and the reason for
the old assumption, a second drawing system, is gone. Also settled from earlier rulings: teleport
test mode and Mission Rewatch in a race, a wrong PC clock, files that are only online, and a cheat's
mark after a rewind (section 4). The owner can overrule any of them.

**Answered on 2026-12-22.** Q-27 players in one multiplayer game may mix ReStock and stock: both
versions of a part count, and the small differences in attachment are accepted (R1-19).

**Asked after a spike (3).** Q-18 the copy worker (S8); Q-19 and Q-20 the replacement suits
(S3).

**Asked at the end, before S8 runs (1).** Q-03 which sync programs the file-speed test covers.
The owner (2026-11-14): "leave this at the end, its an external dependency". S8 is the last
piece of the plan, run after the race works end to end on a plain shared folder.

The rulings of 2026-11-15 on the tech tree and the counted parts (design 13.A) were not
numbered questions. The one point of them that was assumed, the part sets ticked at Create, the
owner answered on 2026-12-22: the ones the creator has installed. The same day he answered where a
saved multiplayer game is reopened (from Resume Saved and from Start New, Multiplayer) and what
happens when two friends join at the same moment and get the same space center (the later one moves
to the next free one, before their first launch, R1-27).

Trees other than stock, with the creator's tree as
everyone's reference, are later.

**Answered (19).** Q-04 (2026-11-14): fix both, in a separate work item outside this plan (the
launch pad fixes work); P1-04 is dropped and P1-02 is behavior-neutral. Q-05 (2026-11-14): no
run of every lane for P2b; a representative set of lanes rechecks the ghost system, and the full
run happens at release. Q-07 (2026-11-14): the Watch camera on rival flights comes later, not
in the first build. Q-26 by the owner's decision D3. On 2026-11-15 the owner answered: Q-08 the
way into multiplayer is never hidden; Q-09 the day length is the creator's game setting (it now only
formats dates); Q-10 a race save whose space center cannot be built refuses to load; Q-11 the
race setting wins and the stock option is greyed; Q-12 put files back twice, then stop and say
so; Q-14 messages only when a rival is involved; Q-15 any real, clean rival flight you had seen
blocks you; Q-16 after the end only final results; Q-17 the full stock difficulty panel, with
the presets as the fallback; Q-21 one small plaque popup, only if S7 fails; Q-22 rival ghosts
show their owner's name and color; Q-24, overturned: a game the test tools create is a labelled
test game that scores despite the test-tools mark (section 4). On 2026-11-16 the owner
answered: Q-01 the spikes run on their own separate game copies, not on the dev game and not on
the harness copies; Q-02 the spike branch `spike/mp-r0`, cut from `multiplayer`, is pushed to
GitHub and kept there, never merged; Q-13 the two saves of the "rivals change nothing" test
are compared as identical except for a fixed, listed set of clock values (option (a)).

## 8. The design after this plan

Done on 2026-11-15: the design is v3. It folds in `design-corrections.md` (all but DC-062, which
was rejected; DC-037 was rejected then and accepted on 2026-12-22) and the owner's answers of
2026-11-14 and 2026-11-15. The corrections to the analysis document (DC-126 to DC-132) went into
that document's addendum; DC-133 and DC-134 are `.claude/CLAUDE.md` items that wait for the first
code pull request touching those areas. The design has a PDF since 2026-11-15,
`docs/pdf/parsek-multiplayer-design.pdf` (`scripts/build-design-pdfs.py` lists it), so a change to
the design reruns that script. `design-corrections.md` stays as the record of what changed and why;
its design line numbers are v2's. Later findings reach the design through the tasks that already
say so (S13 and R2-15 fold spike findings into it); where a plan file and the design still
disagree, the plan file names the correction the task follows. The two reviews of 2026-12-22 and
the owner's answers of that day were folded into the design and the plans together. Like the rest
of this folder, that work lands on the `multiplayer` branch (rule 10).
