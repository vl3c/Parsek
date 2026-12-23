# Multiplayer implementation - task index

In progress: work resumed on 2026-12-21. 90 tasks are merged into `multiplayer`; 5 spikes are
flown; 157 are left, in 141 pull requests. 16 of the tasks left are built, in eleven branches (section
A marks them). Counts as of 2026-12-23; the wave numbers and the chains of B.2 are those of the
evening of 2026-12-22, when R1-10 was still open, and were not worked out again.

This index joins the eleven task plans in this folder into one dependency graph. It lists every
task once, puts each in a wave and in a milestone (section F), names the files that two plans
both edit, orders the owner's PC time, and lists what the graph does not close. It changes no
plan. It was built on 2026-11-14, reworked on 2026-11-15 for the milestone ladder and on
2026-12-22 after two reviews (E.3 says what moved); the plans are the source. Every count,
wave, milestone and chain here comes from a script over the task rows, checked against each
plan's `Depends on` lines, not from hand counting.

| Plan file | Short name | Task headings | Dropped | Live tasks | Merged (spikes: flown) | Tasks left | Pull requests left |
|---|---|---|---|---|---|---|---|
| `r0-spikes.md` | r0 | 17 | 0 | 17 | 5 | 12 | 12 |
| `r0b-prep-small.md` | small | 11 | 2 | 9 | 9 | 0 | 0 |
| `r0b-prep-playback.md` | playback | 21 | 0 | 21 | 20 | 0 | 0 |
| `r0b-prep-map-watch-codec.md` | map | 14 | 0 | 14 | 10 | 4 | 3 |
| `r1-mode-and-setup.md` | r1 | 27 | 2 | 25 | 14 | 11 | 10 |
| `r2-sites.md` | r2 | 16 | 0 | 16 | 1 | 15 | 15 |
| `r3-export-and-exchange.md` | r3e | 30 | 1 | 29 | 6 | 23 | 21 |
| `r3-rival-world.md` | r3w | 33 | 1 | 32 | 8 | 24 | 24 |
| `r4-r6-board-and-rules.md` | r4 | 26 | 2 | 24 | 1 | 23 | 16 |
| `r5-looks.md` | r5 | 14 | 1 | 13 | 6 | 7 | 6 |
| `test-and-harness.md` | T | 60 | 7 | 53 | 15 | 38 | 34 |
| Total | | 269 | 16 | 253 | 95 | 157 | 141 |

A live task is a heading that is not dropped. P2a-01 is live but is a specification with no pull
request of its own, so it is in neither of the last three columns. 16 of the 157 tasks left land
inside another task's pull request; the groups still open, and only these (README rule 2), are:

- P3b-03 carries P3b-01
- R3E-04 carries R3E-28
- R3E-18 carries R3E-22
- R3W-09 carries T-20
- R4-01 carries R4-02
- R4-04 carries R4-03, T-30
- R4-05 carries R4-06
- R4-12 carries R4-13
- R6-03 carries R6-04
- R6-05 carries R6-06
- R6-07 carries R6-08
- R5-11 carries R5-10
- T-31 carries T-52
- T-13 carries R1-23, T-12 (small steps of the one line of work that ends in the lane: only its
  flight proves the test game key and `set-folder` in the game)

R3E-04's golden folder may be a second pull request of that task. Ten of the 141 are deferred,
conditional or optional: P3b-02, P3b-03 (with P3b-01), P3b-04, R3W-26 and R5-06 wait for the owner
to schedule the Watch camera on rivals (map 10.2, answered 2026-11-14: later); R2-10, R2-16,
R3E-23, T-34 and T-58 land only on an owner answer, a spike result or as an option. That That leaves 131
firm pull requests: 12 spikes and 119 others.

**On 2026-12-22, late evening.** Merged that day after the space center spikes: main with R5-03
(#3434), P2b-02 to P2b-06 (#3438), R1-08 with R1-09 (#3439), R3E-30 (#3440), R5-07 (#3441), P2b-07
with P2b-08 (#3444), R3W-06 with R3W-07 (#3446), R1-25 (#3447) and T-10 with T-44 (#3448). In the
night after it: R5-04 with R5-05 (#3451), P2b-09 with P2b-10 (#3456), R2-01 (#3466), R3W-04 (#3470),
R3W-21 (#3476), R1-10 (#3465), R1-11 with R1-12 (#3467), the staging half of T-48 (#3483), R3E-06
(#3486) and R3E-01 with R3E-02 (#3485). A task counts as left until it merges; section A marks what is built. R1-23 was planned
inside R1-12's pull request and is not in it; it lands with T-13.

**The merge of main, proven on the PC** (1982e0536, 2026-12-22 11:17Z to 12:03Z, each lane once):
`RaceMode` 2 passed, 0 failed, 2 skipped; `RaceRivalLane` 2 of 2; S1.6, H44, H15 (7 of 7), RACE-0,
FW-37, MRW-1, DKN-2, RVR-22, PP-23 and PP-27 PASS. IR-6b read PARSEK-FAIL, only by its lane file's
blanket `NullReferenceException` pattern, which hit two stock exceptions after the quit line
(`CrewHatchController`, `KnowledgeBase`): todo IR-6B-QUIT-EXCEPTION-PATTERN, a fix for main. PAIR-1 was
not flown. R3W-07, T-44 and R5-05 were built beside R3W-06, T-10 and R5-04 in one branch each,
which is a fact of this round and not a rule of the list above. Merged outside the task list: #2664,
#2692, #2693 and the merge of main, #3396. Lanes a task still owes the PC are in
`docs/dev/autotest-status.md`.

Citations read `plan :line`, using the short names above; line numbers are from before the edits of
2026-11-15 and 2026-12-22, so read them as a place to start looking. "go" means the owner's go only.

## How the graph was built

- A dependency is hard when the task cannot start or cannot pass its tests without it. A soft
  dependency (a later row of a lane, an optional fallback) is shown in the table but not counted.
- Hard dependencies are taken from each task's own `Depends on` line as it reads today. An order
  stated in that line ("order: after X", "lands after X") counts as hard, because the task cannot
  merge before X: R3W-01 after P2c-03, R5-03 after P2a-02, P2b-09 after P2b-07.
- A merged task is a dependency that is met: it is in no wave and shows its pull request number
  instead. So the waves count from today, and wave 0 is what can start now.
- A spike counts as a dependency. Its column in the tables is "spikes". A spike named in a task's
  `Depends on` line or `Spike` field is counted, even when only one step needs it. A spike named
  only where the plan says the task ships placeholders until it (r5 :66-67: R5-01 to R5-07 do not
  wait for S3) is listed as soft.
- An owner gate (an answer to a section 10 question) is shown but not counted in the waves, since
  the owner can answer at any time. "assumed" marks a question the plan already answers with a
  stated assumption; "answered" marks one the owner answered (the answers of 2026-11-15 and
  2026-11-16 are in `design-corrections.md` part 2).
- A task that lands inside another task's pull request takes that task's wave, and that pull
  request waits for the dependencies of both.
- Wave 0 holds tasks whose dependencies are all merged. Wave N holds tasks whose open hard
  dependencies all sit in waves below N. Dropped tasks and the P2a-01 specification are in no
  wave.
- Where a plan's task text and its section 2 or 5 disagree, the stricter reading is used. The
  list is below; each row is also a finding in E so the plan can say it in the task line.

### Plans that name work by content, resolved to ids

| Named in a `Depends on` line | Resolved to |
|---|---|
| "every spike report" (S13, r0 :840) | S0 to S12 except S8a, S8b |
| "P2a-02 to P2a-07" (P2b-02, playback :572) | P2a-02, P2a-03, P2a-04, P2a-05, P2a-06, P2a-07 |
| "P6-05 (or its fallback)" (R3W-04, r3w :432) | P6-05, merged; the fallback is not needed |
| "owner's yes (question 2)" (R3E-23, r3e :928) | owner gate r3e Q2, not a task |
| "R3 question 2" (R5-05, r5 :379) | owner gate r3w Q2, not a task |
| "questions 10.1 and 10.2" (R5-12, r5 :577) | owner gates r5 Q1, Q2, not tasks |
| "parallel flights" (T-34, formerly named in T :700) | the parallel runner, on main (pull request #2592), driven by T-54's pair runner, a hard dependency of T-34 (E, item 11) |

### Stricter readings taken

| Task | The `Depends on` line says | Other text says | Taken |
|---|---|---|---|
| P2b-02 | P2a-02 to P2a-07, P2c-03 (playback :572) | R5-03 merges before P2b-02 opens the window (playback :57, :731; r5 :47-50) | R5-03 added |
| T-12 | R1-08 (T :375) | verb PRs land one at a time: R1-08, R1-10, R1-11, T-12, T-19 (T :715-716; r1 :836-838) | R1-11 added |

## A. Task table

One table per plan, in plan order. "hard dependencies" are task ids counted in the waves; "spikes"
are spikes counted in the waves. "soft" is shown, not counted. "owner gate" names the section 10
question. "PC" is the owner's PC use: no, spike, in-game (one batch or a short manual check), lanes
(existing harness lanes), flight (a new lane flown), tier or full tier (a whole tier run). "lands
in PR of" names the task whose pull request carries this one. "wave" is the earliest wave (section
B) with "in review" or "being built" where that is so, or the pull request that merged it, or the day
a spike was flown. A dropped task keeps its heading and says where its work
went.

### A.1 `r0-spikes.md` (17 tasks, 0 dropped, 5 flown, 12 pull requests left; S8a and S8b run last)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| S0 | Spike branch and spike instances | S | go | - | - | r0 Q2 (answered: a) | spike | - | done 2026-12-22 |
| S1b | Finer terrain scan of the three spots | S | - | S0, S4a | - | - | spike | - | tool merged #3510, places merged #3530 |
| S2 | KSC science at a moved site, and none from... | M | - | S4b, S5 | - | - | spike | - | 0 |
| S3 | The four looks, replacement sets, a missing... | M | - | S0 | - | - | spike | - | done 2026-12-23 |
| S4a | Probe: where the KSC is and what reads it | S | - | S0 | - | - | spike | - | done 2026-12-22 |
| S4b | Move the working KSC | M | - | S4a | - | - | spike | - | done 2026-12-22 |
| S5 | KSC copies as scenery, cost, terrain parity | M | - | S4a, S4b | - | - | spike | - | done 2026-12-22 |
| S6 | The Start New window, create a save, difficulty panel, skin copy, content table | M | - | S0 | - | - | spike | - | done 2026-12-22 |
| S7 | Flag replica with the stock plaque dialog | S | - | S0, S4b | - | - | spike | - | done 2026-12-23 |
| S8a | File access cost on sync clients (no game) | S | T-28 (runs last, after the end-to-end race on a plain folder) | S0 | - | r0 Q1 (asked at the end, before S8) | spike (no KSP) | - | 9 |
| S8b | A blocking read in KSP versus a worker thread | S | - | S8a | - | - | spike | - | 10 |
| S9 | Which debug actions a mod can observe | M | - | S0 | - | - | spike | - | 0 |
| S10a | Count the relative stretches and their body... | S | - | S0 | - | - | spike (owner saves only) | - | 0 |
| S10b | How far a flattened stretch drifts from its... | S | - | S10a | - | - | spike | - | 1 |
| S11 | Ghost cost per frame at race scale (new) | S | - | S0 | - | - | spike | - | done 2026-12-23 |
| S12 | Hashing and signing inside KSP's Mono (new,... | S | - | S0 | - | - | spike | - | 0 |
| S13 | Close-out: results into the design | S | - | every spike S0..S12 except S8a, S8b (they run last) | - | r0 Q4 (answered: a) | no | - | 2 |

### A.2 `r0b-prep-small.md` (11 tasks, 2 dropped, 9 merged, 0 pull requests left)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| P12-01 | `[forbidden]` takes a list on the right side | S | go | - | - | - | no | - | merged #2644 |
| P12-02 | The Controllers rule places `ParsekRace*` r... | - | dropped: obsolete since pull request #2611 (the folder is the module) | - | - | - | - | - | - |
| P11-01 | Census specs stop pinning the window count | S | go | - | - | - | no | - | merged #2660 |
| P11-02 | One `ParsekUI` constructor body | S | go | - | - | - | lanes | - | merged #2659 |
| P7-01 | The id check on the floor with a fixed char... | S | go | - | - | - | no | - | merged #2654 |
| P7-02 | A save-root accessor on `RecordingPaths` | S | P7-01 | - | - | - | no | - | merged #2668 |
| P1-01 | `HomeSpaceCenter` in `Core`, read by the KS... | S | go | - | rebases on P7-01 if it landed | - | no | - | merged #2709 |
| P1-02 | One launch-area shape test, called by the 5... | S-M | P1-01 | - | starts after the launch pad fixes are on `multiplayer` (on main before the cut, outside this plan) | small Q1 (answered 2026-11-14) | lanes | - | merged #3404 |
| P1-03 | The launch-site circle cache follows the ho... | S | P1-01 | - | starts after the launch pad fixes are on `multiplayer` (on main before the cut, outside this plan) | - | lanes | P1-02 | merged #3404 |
| P1-04 | Do not keep a partial first read for the pr... | - | dropped: landed outside this plan by the launch pad fixes work | - | - | - | - | - | - |
| P10-01 | The create-and-start core in production | S-M | go | - | - | - | lanes | - | merged #2646 |

### A.3 `r0b-prep-playback.md` (21 tasks, 0 dropped, 20 merged, 0 pull requests left)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| P2c-01 | Make LoopSyncParentIdx read-only on the int... | S | go | - | - | - | no | - | merged #2706 |
| P2c-02 | Engine diagnostics sink: health counters | S | go | - | - | - | lanes | - | merged #2707 |
| P2c-03 | Engine diagnostics sink: frame budget, hist... | S | P2c-02 | - | - | - | lanes | - | merged #2707 |
| P2c-04 | Spawn budget object an engine can share | S | P2c-02 | - | - | - | lanes | - | merged #2708 |
| P2a-01 | The port and the own-timeline catalog, no c... | none (spec) | - | - | P2a-05 builds it | - | no | no PR | - |
| P2a-02 | Engine tree lookup through the catalog (L1) | S | P2a-05, P2c-04 | - | - | - | lanes | - | merged #3403 |
| P2a-03 | Positioner and flight context builder throu... | S | P2a-05 | - | - | - | lanes | - | merged #2675 |
| P2a-04 | Tail-lift recording lookup through the cata... | S | P2a-03 | - | - | - | lanes | - | merged #2682 |
| P2a-05 | RecordedRelativeAnchorPoseResolver through... | M | go | - | - | - | lanes | - | merged #2652 |
| P2a-06 | ProductionAnchorWorldFrameResolver through... | S | P2a-05 | - | - | - | lanes | - | merged #2677 |
| P2a-07 | Map state vectors through the catalog (L6) | S | P2a-05 | - | - | - | lanes | - | merged #2678 |
| P2b-01 | il_compare folds a renamed reference field | S | go | - | - | - | no | - | merged #2647 |
| P2b-02 | The lane type and the seven log-once sets (... | S | P2a-02, P2a-03, P2a-04, P2a-05, P2a-06, P2a-07, P2c-03, R5-03 | - | - | - | no | - | merged #3438 |
| P2b-03 | Orbit cache on the lane (fold) | S | P2b-02 | - | - | - | no | P2b-02 | merged #3438 |
| P2b-04 | Ghost position entries and reapply stamps o... | S | P2b-03 | - | - | - | no | P2b-02 | merged #3438 |
| P2b-05 | Loop-unit lookup on the lane (fold) | S | P2b-04 | - | - | - | no | P2b-02 | merged #3438 |
| P2b-06 | The positioner holds the lane (fold with al... | S | P2b-01, P2b-05 | - | - | - | no | P2b-02 | merged #3438 |
| P2b-07 | The late-update helpers take the lane | S | P2b-06 | - | - | - | lanes (the eleven of playback 6.4) | - | merged #3444 |
| P2b-08 | Watch and ghost-world queries on the lane | M | P2b-06 | - | - | - | lanes (with P2b-07) | P2b-07 | merged #3444 |
| P2b-09 | The catalog moves onto the lane | S | P2b-06, P2a-03, P2a-04, P2b-07 | - | - | - | no | - | merged #3456 |
| P2b-10 | The lane owns its resets | S | P2b-09 | - | - | playback Q1 (answered 2026-11-14) | lanes (the 18-lane set) | P2b-09 | merged #3456 |

### A.4 `r0b-prep-map-watch-codec.md` (14 tasks, 0 dropped, 10 merged, 3 pull requests left)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| P3-01 | Pin the primitive's runtime contract with a... | S | go | - | - | - | in-game | - | merged #2648 |
| P3-02 | Move the guard set and the teardown depth i... | S | P3-01, P2a-07 | - | - | - | no | - | merged #2683 |
| P3-03 | Owner record and a teardown that leaves oth... | S | P3-02 | - | - | - | no | - | merged #2689 |
| P3-04 | Move the ProtoVessel mechanics into `GhostM... | M | P3-03 | - | - | - | lanes | - | merged #2695 |
| P3-05 | The neutral "whose ghost is this" query at... | S | P3-03 | - | - | - | no | - | merged #2696 |
| P3b-01 | A watch target value | S (no own PR) | P2c-04, P2b-10 | - | - | map Q2 (answered 2026-11-14: later, deferred) | no | P3b-03 | 2 |
| P3b-02 | A lane adapter between the watch camera and... | M | P2c-04, P2b-10 | - | - | map Q2 (deferred) | lanes | - | 1 |
| P3b-03 | Enter and follow by target | M | P3b-02 | - | - | map Q2 (deferred) | lanes | - | 2 |
| P3b-04 | Lane-qualified watch query for the playback... | S | P3b-03, P2b-10 | - | - | map Q2 (deferred) | lanes | - | 3 |
| P6-01 | Commit an identity manifest over every comm... | S | go | - | - | map Q1 (assumed A) | no | - | merged #2656 |
| P6-02 | List-level cores for the flat-fallback heal | S | P6-01 | - | - | - | no | - | merged #2670 |
| P6-03 | The payload type; `Read` becomes its first... | M | P6-02 | - | - | - | no | - | merged #2680 |
| P6-04 | `TryValidatePayload` decodes without a `Rec... | S | P6-03 | - | - | - | no | - | merged #2686 |
| P6-05 | A production entry to load a trajectory fro... | S | P6-04 | - | - | - | no | - | merged #2691 |

### A.5 `r1-mode-and-setup.md` (27 tasks, 2 dropped, 14 merged, 10 pull requests left)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| R1-01 | Register the three race modules | - | dropped: each module registers with its first file (R1-03, R3W-02, R3E-02) | - | - | - | - | - | - |
| R1-02 | One helper to find a scenario node (A7, par... | S | go | - | - | - | no | - | merged #2655 |
| R1-03 | The race mark: `RaceLink` and `ParsekRaceSc... | M | P12-01 | - | - | - | in-game | - | merged #2697 |
| R1-04 | `RaceGate` and its host | M | R1-02, R1-03 | - | - | - | in-game | - | merged #3411 |
| R1-05 | The race mark's row in `LoadReconcilePolicy` | S | R1-03 | - | - | - | no | - | merged #2699 |
| R1-06 | The race grep-audit gates (design 15.4) | M | R1-03 | - | - | - | no | - | merged #2701 |
| R1-07 | Logs and test batches leave `Parsek/Race/`... | S | go | - | - | - | no | - | merged #2711 |
| R1-08 | Read side: codecs, timestamps, local race d... | M | R1-04, P7-01, R3W-02 | - | - | - | no (rides T-13) | - | merged #3439 |
| R1-09 | Seats, slots, looks and names (`RaceSlots`) | S-M | R1-08 | - | - | - | no | R1-08 | merged #3439 |
| R1-10 | Create a race (setup core, write side) | M | R1-08, R1-09, P10-01, R1-25 | - | - | - | lanes (RACE-1) | - | merged #3465 |
| R1-11 | Join a race and start over in my seat | M | R1-10 | - | - | - | lanes (RACE-1) | - | merged #3467 |
| R1-12 | Register the race formats with a golden folder | S | R1-03, R1-10, T-01 | - | - | - | no | - | merged #3467 |
| R1-13 | Harness lanes MP-1 and MP-2 | - | dropped: work moved to T-13 | - | - | - | - | - | - |
| R1-14 | The Start New window and the setup dialog shell | M | R1-12, T-13 | - | - | r1 Q1 (answered: never hidden) | in-game | - | 3 (in review, branch `mp/r1-screens-and-rules`) |
| R1-15 | The Create page | M | R1-14, R1-19 | - | - | r1 Q2, Q3 (answered) | in-game | - | 4 (in review, branch `mp/r1-screens-and-rules`) |
| R1-16 | Lift the load-and-start route beside P10's... | S | P10-01 | - | - | - | tier run | - | merged #2674 |
| R1-17 | The Join page and "start over in my seat" | M | R1-14, R1-19 | - | - | - | in-game | - | 4 (in review, branch `mp/r1-screens-and-rules`) |
| R1-18 | The Multiplayer section in Settings | M | R1-08, R1-09, R1-10, R1-14, R1-25 | - | - | - | in-game | - | 4 (in review, branch `mp/r1-screens-and-rules`) |
| R1-19 | The race content table and its generator | M | R1-10 | - | - | - | in-game | - | 1 (in review, branch `mp/r1-screens-and-rules`) |
| R1-20 | The tree and part-value check at create,... | M | R1-19, R1-11, R2-02 | - | - | - | in-game | - | 2 |
| R1-21 | The progression settings are held | S | R2-08, R1-10 | - | - | - | in-game | - | 2 (built) |
| R1-22 | The launch warning | S | R1-19, R1-20 | - | - | - | in-game | - | 3 |
| R1-23 | The test game key in the race manifest | S | R1-10, R1-06 | - | - | - | no (rides T-13) | T-13 | 2 (in review, branch `mp/r1-screens-and-rules`) |
| R1-24 | A race save is not the same as an active race | S | R1-03 | - | - | - | no | R1-04 | merged #3411 |
| R1-25 | The race freeze: nothing is written during a Mission Rewatch or while Parsek is off | S-M | R1-04, R1-06 | - | - | - | no | - | merged #3447 |
| R1-26 | The Continue page | M | R1-14 | - | - | - | in-game | - | 4 |
| R1-27 | The later of two same-moment joiners moves | S | R1-09, R2-04, R3E-18, T-18 | - | - | r1 Q4 (answered 2026-12-22: a) | in-game | - | 6 |

### A.6 `r2-sites.md` (16 tasks, 0 dropped, 1 merged, 15 pull requests left)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| R2-01 | Site table and the reconcile decision, wire... | M | R1-03, R1-04, P1-02, R3W-02 | - | S1b (the final spots; R2-12 needs them) | r2 Q1 (answered: refuse the load, R2-02) | in-game | - | merged #3466 |
| R2-02 | Kerbin fingerprint and the modified-Kerbin... | M | R2-01, R1-10 | - | - | - | in-game | - | merged #3507 |
| R2-03 | The three terrain patches in every race save | M | R2-01 | - | - | - | in-game | - | merged #3482 |
| R2-04 | Move the working space center to the home site | M | R2-03 | - | - | - | in-game | - | merged #3482 |
| R2-05 | Parsek's own home position follows the home... | S | R2-04, P1-01, P1-03 | - | - | - | in-game | - | merged #3518 |
| R2-06 | One scenery copy of the KSC, built inert | M | R2-04 | - | - | - | in-game | - | merged #3482 |
| R2-07 | Copies at every other site, as part of apply | M | R2-06 | - | - | - | in-game | - | merged #3482 |
| R2-08 | Launch rules: the own site and, when the ra... | M | R2-01, R1-03, R1-10 | - | - | r2 Q2 (answered: greyed) | in-game | - | merged #3489 |
| R2-09 | Science parity: the KSC mini-biomes at home... | S | R2-04, R2-07 | S2 | - | - | in-game | - | merged #3506 |
| R2-10 | (conditional on S2) Biome override around t... | S-M | R2-09 | S2 | - | S2 result | in-game | - | dropped: S2 shows no override is needed |
| R2-11 | Every stock "home" surface at the home site | S-M | R2-04 | - | - | - | in-game | - | merged #3506 |
| R2-12 | Harness lane SITES-1: a launch, a recovery... | M | R2-04, R2-05, R2-07, R2-08, R2-09, R2-11, R1-10, R1-11, T-03, T-07 | S1b | T-46 | - | flight | - | merged #3530 |
| R2-13 | Harness lane SITES-2: back to stock Kerbin,... | M | R2-12, T-07, R1-20 | - | T-46 | - | flight | - | 7 (built, waits for the content table) |
| R2-14 | Harness lane SITES-3: launch rules and the... | S-M | R2-08, R2-12 | - | - | - | flight | - | merged #3530 |
| R2-15 | Fold the findings into the design and the p... | S | R2-04, R2-09 | S2 | - | - | no | - | merged #3530 |
| R2-16 | Recolour the grass plates of a space center to its site | S | R2-07 | - | - | - | in-game | - | merged #3530 |

### A.7 `r3-export-and-exchange.md` (30 tasks, 1 dropped, 6 merged, 21 pull requests left)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| R3E-01 | Exchange vocabulary and the own-mirror scan | M | P7-01, P12-01, R1-03, R1-06, R1-07, R1-08, R1-10 | - | - | - | no | - | merged #3485 |
| R3E-02 | Public state from the own model | M | R3E-01 | - | R3W-03 (key list) | - | no | R3E-01 | merged #3485 |
| R3E-03 | The public ghost snapshot | M | R3E-02 | - | - | - | no | - | merged #3491 |
| R3E-04 | Write a standing to the own mirror; golden v5 | M (golden may be a 2nd PR) | R3E-03, R1-03, R1-08, R1-12, T-01, R3E-26 | - | - | - | no | - | merged #3497 |
| R3E-05 | Synthetic shared-folder builder (test only) | - | dropped: work moved to T-16, R1-08, T-02, R3E-16 tests | - | - | - | - | - | - |
| R3E-06 | The capture switch for race-only facts | S | R1-04, R1-08 | - | - | - | no | - | merged #3486 |
| R3E-07 | The tool-use fact on a recording (A3 data) | S | go | - | - | - | no | - | merged #2661 |
| R3E-08 | Capture the tools Parsek already detects (A3) | M | R3E-06, R3E-07 | - | - | - | in-game | - | merged #3525 |
| R3E-09 | Stock cheat switches and debug actions (A3) | S-M | R3E-08, R3E-15 | S9 | - | - | in-game | - | 5 |
| R3E-10 | Tools in the standing | S | R3E-04, R3E-07 | - | - | - | no | - | merged #3541 |
| R3E-11 | Milestone reach rows (A1) and the MILESTONE... | M | R3E-04 | - | - | - | no | - | merged #3541 |
| R3E-12 | The vessel-ended ledger row type (A2 data) | M | go | - | - | - | no | - | merged #2671 |
| R3E-13 | Record a vessel's end outside a recording (... | M | R3E-06, R3E-12 | - | - | - | in-game | - | merged #3525 |
| R3E-14 | The stand query (A2) and the LEFTOVERS block | M | R3E-04, R3E-12 | - | - | - | no | - | merged #3561 |
| R3E-15 (mods and settings built 2026-12-23; the test tooling waits for R3E-08) | Disclosure facts | S | R3E-04, R3E-06, R1-03, R1-10 | - | - | - | no | - | 4 |
| R3E-16 | The main-thread transport and the copy-out | M | R3E-04, R1-08, R1-10, T-02 | - | - | - | no | - | merged #3525 |
| R3E-17 | Sync ticks, and what holds an import or a withdrawal back | M | R3E-16, R3E-27, R1-25 | - | - | - | no | - | merged #3525 |
| R3E-18 | Import: copy-in, completeness and the verdict | M | R3E-16, R3E-22, R1-08, R1-09, T-16 | - | R1-11 (writes the false; `RaceText`) | - | no | - | merged #3525 |
| R3E-19 | Witness log, chain, receipts and the neutra... | M | R3E-18, T-18 | - | - | - | no | - | 6 (in review) |
| R3E-20 | Self-heal of the own subfolder | M | R3E-16, R3E-19, R3E-22, R3E-29, T-18 | - | - | r3e Q1 (answered: b) | no | - | 7 |
| R3E-21 | Keep and prune | M | R3E-11, R3E-18 | - | - | - | no | - | 6 (built, branch `mp/r6-07-final-board`) |
| R3E-22 | "N shared flights left the race" | S | R3E-04, R3E-27 | - | - | - | no | R3E-18 | merged #3525 |
| R3E-23 | The copy worker (only with the owner's yes) | M | R3E-16 | S8a, S8b | - | r3e Q2 (yes) | in-game | - | 11 |
| R3E-24 | In-game exchange check | S | R3E-18, R3E-20 | - | - | - | in-game | - | 8 |
| R3E-25 | Uncounted parts, save marks and `contentDi... | M | R3E-03, R3E-04, R3E-08, R3E-09, R3E-10, R3E-15, R3E-18, R3E-19, R1-20, R1-22 | - | - | - | no | - | 7 |
| R3E-26 | The derived public trajectory | M | R3E-02 | - | - | - | no | - | merged #3491 |
| R3E-27 | A flight that cannot be read stays as it was last shared | S-M | R3E-04 | - | - | - | no | - | merged #3525 |
| R3E-28 | The self-proof line of a standing | S | R3E-01 | - | - | - | no | R3E-04 | merged #3497 |
| R3E-29 | The own shared history comes back from the folder | S | R3E-11, R3E-16, R3E-18 | - | - | - | no | - | 6 (built, branch `mp/r3e-21-keep-prune`) |
| R3E-30 | A shared file cannot unpack to more than it says | S | go | - | - | - | no | - | merged #3440 |

### A.8 `r3-rival-world.md` (33 tasks, 1 dropped, 8 merged, 24 pull requests left)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| R3W-01 | Neutral skip reason for host-filtered entries | S | P2c-03 | - | - | - | no | - | merged #3412 |
| R3W-02 | `RivalFlight` value type | S | P2c-01, P12-01 | - | - | - | in-game | - | merged #3406 |
| R3W-03 | Header loader from the tree file | S | R3W-02, R3E-01 | - | - | - | in-game | - | merged #3503 |
| R3W-04 | Payload loader and the flattening of relati... | M | R3W-02, P6-05, R3E-30 | - | S10a, S10b (measure the drift bound; built without them) | - | in-game | - | merged #3470 |
| R3W-05 | `RivalStore` | M | R3W-03, R3E-04, T-16 | - | - | - | in-game | - | merged #3533 |
| R3W-06 | `RivalPlaybackPolicy` | S | P2c-03, R3W-02 | - | - | - | in-game | - | merged #3446 |
| R3W-07 | Rival frame: flags and the open queue (pure) | S | R3W-01, R3W-02 | - | - | - | in-game | - | merged #3446 |
| R3W-08 | `RaceRuntime` scene calls | S | R1-08, R3W-05, R3W-06 | - | - | - | in-game | - | merged #3533 |
| R3W-09 | Flight composition (milestone MS-1d) | M | R3W-04, R3W-05, R3W-06, R3W-07, R3W-08, P2a-02, P2a-05, P2a-06, P2a-07, P2b-09, P2b-10, P2c-04, R1-10, R3E-04, T-17, T-19, T-48 | - | - | - | in-game | - | merged #3533 |
| R3W-10 | Lazy open budget and payload lifetime | M | R3W-09 | - | - | - | in-game | - | merged #3533 |
| R3W-11 | Leftovers held at their last moment | M | R3W-09, R3E-14 | - | - | - | in-game | - | merged #3567 |
| R3W-12 | Launch areas kept clear | S | R3W-11, R2-01, P1-02 | - | - | - | no | - | merged #3567 |
| R3W-13 | Show or hide a rival (reader side) | S | R3W-09, R1-08 | - | - | - | no | - | merged #3535 |
| R3W-14 | A5: one ghost budget for both engines | S | P2c-04, R5-03, R3W-09 | S11 | - | - | no | - | merged #3540 |
| R3W-15 | A5: per-trajectory style | S | R3W-09, R5-03 | - | - | - | no | - | merged #3537 |
| R3W-16 | Labels on rival ghosts in flight | S | R3W-15 | - | - | r3w Q3 (answered: a) | in-game | - | merged #3537 |
| R3W-17 | Landed variant of the ghost map vessel prim... | S | P3-04, P3-05 | - | - | - | in-game | - | merged #2698 |
| R3W-18 | `RivalMapPresence` | M | R3W-09, R3W-11, R3W-15, R3W-17, P3-04, P3-05, R5-04, R3W-33 | - | - | r3w Q2 (assumed a) | in-game | - | merged #3540 |
| R3W-19 | "Whose ghost" answers for rivals | S | R3W-18, P3-05 | - | - | - | in-game | - | merged #3543 |
| R3W-20 | Tracking Station composition | S | R3W-18, R3W-19, T-17, T-19, T-48 | - | adds the Tracking Station step to RACE-2 (T-24) | - | in-game | - | merged #3543 |
| R3W-21 | Missing parts | S | R3W-04 | - | - | - | in-game | - | merged #3476 |
| R3W-22 | Removal and replacement at scene load | S | R3W-09, R3E-18 | - | - | - | no | - | merged #3567 |
| R3W-23 | Rival flag records | S | R3W-05, R3W-12, R3E-14 | - | - | - | in-game | - | merged #3567 |
| R3W-24 | Plaque replicas in flight | M | R3W-23 | S7 | - | - | in-game | - | merged #3567 |
| R3W-25 | Reading a rival plaque | S | R3W-24 | S7 | - | r3w Q1 (answered: popup only if S7 fails) | in-game | - | merged #3567 |
| R3W-26 | Watching a live rival ghost (optional) | M | P3b-04, R3W-19 | - | - | optional; deferred with P3b | in-game | - | 11 |
| R3W-27 | Grep gates: rival store names and the loade... | S | R3W-05, R1-06 | - | - | - | no | R3W-08 | merged #3533 |
| R3W-28 | Source gate: what the rival lane never calls | S | R3W-09 | - | - | - | no | - | merged #3535 |
| R3W-29 | Headless byte-identity test | M | R3W-08, R3W-11, R3W-23, T-01, T-16 | - | - | - | no | - | merged #3567 |
| R3W-30 | In-game isolation category | M | R3W-18, R3W-20, R3W-24 | - | - | - | in-game | - | merged #3567 |
| R3W-31 | Whole-save harness lane | - | dropped: work moved to T-27 | - | - | - | - | - | - |
| R3W-32 | Per-frame cost check | S | R3W-14 | - | T-47 (the scale folder) | - | in-game | - | merged #3548 |
| R3W-33 | A foreign lane's ghost gives its own map pose | S-M | P3-05, R3W-17 | - | - | - | in-game | - | merged #3413 |

### A.9 `r4-r6-board-and-rules.md` (26 tasks, 2 dropped, 1 merged, 16 pull requests left)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| R4-01 | The race calendar and the date rule | S | R1-08, R1-10 | - | - | - | no | - | 1 (in review, branch `mp/r1-screens-and-rules`) |
| R4-02 | The ladder table standard-1 | S | R1-08, R1-10 | - | - | - | no | R4-01 | 1 (in review, branch `mp/r1-screens-and-rules`) |
| R4-03 | The ladder filter at board time | S | R4-02, R3E-11 | - | - | - | no | R4-04 | 6 (built, branch `mp/r4-04-board`) |
| R4-04 | The board: shapes, exact points and the bas... | M | R4-01, R4-02, R4-03, R1-08, R3E-01, R3E-04, R3E-18 | - | - | - | no | - | 6 (built, branch `mp/r4-04-board`) |
| R4-05 | The replay is the proof: claim checks and t... | S | R4-04 | - | - | - | no | - | 7 (built, branch `mp/r4-04-board`) |
| R4-06 | Rows this install cannot fully read | S | R4-05 | - | - | - | no | R4-05 | 7 (built, branch `mp/r4-04-board`) |
| R4-07 | Holder-change events, message text and posting | S | R4-04, R1-08, R3E-04 | - | - | r4 Q2 (answered: a) | no | - | merged #3525 |
| R4-08 | Shared table-window chrome (A6) | S | go | - | - | - | lanes (optional census) | - | merged #2710 |
| R4-09 | The Space Race window: skeleton and registr... | M | R4-04, R4-08, P11-01, P11-02, R1-04, R1-08, R1-14, R1-18, R3E-17, R1-23 | - | - | - | in-game (R4-13) | - | 7 (built, branch `mp/r4-04-board`; Sync now owed) |
| R4-10 | The row model and the drawn board | M | R4-09, R4-05, R4-06, R5-07, R1-10, R2-01 | - | - | - | in-game (R4-13) | - | 8 (built, branch `mp/r4-04-board`) |
| R4-11 | Click to watch | S | R4-10 | - | camera half: P3b-04, R3W-26 (deferred) | camera half deferred | in-game (camera half) | - | 9 (hover half built, branch `mp/r4-04-board`) |
| R4-12 | Gallery mock states and the census | S | R4-10 | - | - | - | lanes (census) | - | 9 (built, branch `mp/r4-04-board`) |
| R4-13 | In-game checks: the ladder against stock, t... | S | R4-02, R4-12 | - | - | - | in-game | R4-12 | 9 (built, branch `mp/r4-04-board`; not flown) |
| R4-14 | Harness: the board in the two-player lanes | - | dropped: work moved to T-28, T-32 | - | - | - | - | - | - |
| R6-01 | Tool marks | S | R4-05, R3E-07, R3E-09, R3E-10, R1-23 | S9 | - | - | no | - | 8 (built, branch `mp/r6-01-tool-marks`; debug completions owed with R3E-09) |
| R6-02 | No retakes | M | R6-01, R3E-21 | - | - | r4 Q1 (answered: a) | no | - | 9 (built, branch `mp/r6-07-final-board`) |
| R6-03 | The end date and the final board | M | R6-02, R3E-21 | - | - | - | no | - | 10 (built, branch `mp/r6-07-final-board`; R6-04 open) |
| R6-04 | Arrived late | S | R6-03, R3E-19 | - | - | - | no | R6-03 | 10 |
| R6-05 (mods and settings built 2026-12-23, with R3E-15) | Disclosure facts | S | R4-10, R6-01, R3E-15 | - | - | - | no | - | 9 |
| R6-06 | Missing-parts, newer-version and cannot-be-... | S | R4-10, R1-08, R3E-18, R3W-21 | - | - | - | no | R6-05 | 9 |
| R6-07 | The window at the end and its header | M | R6-03, R6-05, R6-06 | - | - | - | in-game | - | 11 (built but R6-06's notes, branch `mp/r6-07-final-board`) |
| R6-08 | End-of-race messages | S | R6-03, R4-07 | - | - | r4 Q3 (answered: a) | no | R6-07 | 11 (built, branch `mp/r6-07-final-board`) |
| R6-09 | The no-retakes preview for the Join dialog | - | dropped: R1-17's Join page shows the sentence | - | - | - | - | - | - |
| R6-10 | Poll tuning | S | R3E-17 | S8a, S8b | - | - | in-game | - | 11 |
| R6-11 | No retakes and the end date on generator-bu... | S | R6-02, R6-03, T-16, T-17 | - | - | - | no | - | 11 |
| R6-12 | The parts mark, the save marks and "not sco... | S-M | R4-05, R4-10, R6-01, R6-06, R3E-25, R1-19, T-16 | - | - | - | no | - | 10 |

### A.10 `r5-looks.md` (14 tasks, 1 dropped, 6 merged, 6 pull requests left)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| R5-01 | Ghost build: a part-name substitute before... | S | go | - | - | - | in-game | - | merged #2712 |
| R5-02 | Ghost build: a material override at the clo... | S | R5-01 | - | S3d | - | in-game | - | merged #3405 |
| R5-03 | Engine: per-trajectory build options and st... | S | R5-01, P2c-04, P2a-02 | - | - | - | no | - | merged #3434 |
| R5-04 | Ghost map vessels carry the style (A5) | S | P3-04, R5-03 | - | S3a (colors); in-file order after R3W-17 | r5 Q3 (answered: a) | no (read by R3W-18) | - | merged #3451 |
| R5-05 | Parsek-drawn map overlays take the style (c... | S | R5-03 | - | - | r3w Q2 = b only (assumed a: not built) | no | - | merged #3451 |
| R5-06 | Watch overlay title carries the prefix (con... | S | P3b-03, R5-03, R3W-26 | - | - | deferred with P3b, R3W-26 | no | - | 12 |
| R5-07 | The look table's visual half (RaceCore) | S | R1-03 | - | S3a, S3b (done 2026-12-23) | - | in-game | - | merged #3441 |
| R5-08 | The rival ghost dresser (RaceWorld) | M | R5-02, R5-07, R5-12 | - | - | - | in-game | - | merged #3492 |
| R5-09 | The rival lane wears the looks and colors | M | R3W-09, R3W-15, R3W-18, R3W-20, R3W-21, R5-03, R5-04, R5-08 | - | S3c | - | in-game | - | merged #3548 |
| R5-10 | The dress rules (RaceCore, pure) | S | R5-07 | - | - | - | no | R5-11 | merged #3499 |
| R5-11 | `RaceLooks`: own roster dressing | M | R1-03, R1-08, R1-09, R5-08, R5-10, R5-12 | - | - | - | in-game | - | merged #3499 |
| R5-12 | The replacement suit sets (stock's own suits) | S | R3W-02 | S3 (answered) | - | - | in-game | R5-08 | merged #3492 |
| R5-13 | A harness lane pins the `RaceLooks` category | - | dropped: work moved to T-29 | - | - | - | - | - | - |
| R5-14 | Block the suit choice of the stock suit picker in a race save | M | R5-11, R1-04 | - | - | - | in-game | - | merged #3533 |

### A.11 `test-and-harness.md` (60 tasks, 7 dropped, 15 merged, 34 pull requests left)

| id | title (short) | size | hard dependencies | spikes | soft (not counted) | owner gate | PC | lands in PR of | wave |
|---|---|---|---|---|---|---|---|---|---|
| T-01 | Headless save-output driver and its determi... | S | go | - | - | - | no | - | merged #2662 |
| T-02 | Fake synced store and fake clocks | M | go | - | - | - | no | - | merged #2666 |
| T-03 | Shared-folder staging in run.py | M | go | - | - | - | no | - | merged #2649 |
| T-04 | Snapshot every save a lane creates | S | go | - | - | - | no | - | merged #2657 |
| T-05 | Pure race evaluator, part 1: leak scan and... | M | go | - | - | T Q2 (answered: a) | no | - | merged #2645 |
| T-06 | Harness-side folder step | S | T-03 | - | - | - | no | - | merged #2663 |
| T-07 | Seam read kind `ListHandles kind=sites` | M | go | - | - | - | flight | - | merged #2679 |
| T-08 | Race grep gates: shared scanner and "no sto... | - | dropped: work moved to R1-06 | - | - | - | - | - | - |
| T-09 | Race grep gate: Recording types only in the... | - | dropped: work moved to R1-06 | - | - | - | - | - | - |
| T-10 | Single-player inertness test (15.8) | S | T-01, R1-04 | - | - | - | no | - | merged #3448 |
| T-11 | Seam verb `RaceSetup action=create/join` | - | dropped: work moved to R1-10, R1-11 | - | - | - | - | - | - |
| T-12 | Seam action `RaceCommand action=set-folder`... | S | R1-08, R1-11 | - | - | - | no (rides T-13) | T-13 | 2 (in review, branch `mp/r1-screens-and-rules`) |
| T-13 | Lane RACE-1-setup-create-join | M | T-03, T-04, R1-10, R1-11, R1-23 | - | R2-01 (merged first; its `Reconcile:` lines are in the lane) | - | flight | - | 2 (in review, branch `mp/r1-screens-and-rules`) |
| T-14 | Lane RACE-5-stock-kerbin-after-race | - | dropped: work moved to R2-13 | - | - | - | - | - | - |
| T-15 | Race grep gate: no writer of the own model | - | dropped: work moved to R1-06 | - | - | - | - | - | - |
| T-16 | Generator `RaceFolderBuilder` | M | R3E-04, R1-10 | - | - | - | no | - | merged #3502 |
| T-17 | Committed shared-folder fixtures | S | T-16 | - | - | - | no | - | merged #3552 |
| T-18 | Two-machine simulator bound to the ports | M | T-02, R3E-04, R3E-16 | - | R3E-20 (self-heal case) | - | no | - | merged #3525 |
| T-19 | `RaceCommand action=sync`, `offline`, `online` | S | T-12, R3E-17, R3E-18 | - | - | - | no (rides a lane) | - | 6 (`sync` built with T-39; `offline` / `online` merged #PRNUM) |
| T-20 | `ListHandles kind=rivals` | S | R3W-05, R3W-09 | - | - | - | no (rides a lane) | R3W-09 | merged #3533 |
| T-21 | Race evaluator, part 2: structure facets an... | M | T-05, T-03, R3E-04, T-38 | - | R3E-19 (adds the witness-log facet) | - | no | - | 4 |
| T-22 | Race grep gate: rival store names only in a... | - | dropped: work moved to R3W-27 | - | - | - | - | - | - |
| T-23 | Isolation byte-identity test (6.4) | - | dropped: work moved to R3W-29 | - | - | - | - | - | - |
| T-24 | Lane RACE-2-import-generator-folder | S | T-17, T-19, T-20, T-21 | - | R3W-20 (adds the Tracking Station step) | - | flight | - | 8 |
| T-25 | Lane RACE-8-export-self-heal-offline | S | T-19, T-21, T-06, R3E-20 | - | - | - | flight | - | 8 |
| T-26 | Lane RACE-3-rival-ghosts-flight | M | T-17, T-19, T-20 | - | - | - | flight | - | 8 |
| T-27 | Lane RACE-4-isolation-whole-save | M | T-04, T-05, T-17, T-19 | - | R3W-18, R3W-24 (content) | T Q2 (answered: a) | flight | - | 7 |
| T-28 | Lane RACE-6-two-saves-in-turn | M | R1-10, R1-11, T-19, T-20, T-21, R3E-16, T-39 | - | R4-04 (row assertion) | T Q1 (assumed a) | flight | - | 8 |
| T-29 | In-game race context helper and the Space Center host lane RACE-9 | M | T-03, R1-10, R1-11 | - | T-17, T-19, R2-03, R2-05, R5-11, R3W-05 and the first test of each other Space Center category (each joins RACE-9 in its own PR) | - | flight | - | 2 (built) |
| T-30 | `ListHandles kind=board` | S | R4-04, R1-23 | - | T-40 (extends it to every mark) | - | no (rides a lane) | R4-04 | 6 (built, branch `mp/r4-04-board`) |
| T-31 | "Same files, same board" (early half; T-37 is the late half) | M | T-16, T-18, R4-04 | - | each scoring task extends its generator | - | no | - | 7 (built, branch `mp/r6-07-final-board`) |
| T-32 | Lane RACE-7-holder-change-folder-update | S | T-17, T-19, T-30, T-06, R4-07 | - | - | - | flight | - | 8 |
| T-33 | Lane RACE-12-flown-rival-campaign (harvest by T-59) | S | R1-10, T-21, R3E-16, T-59 | - | - | - | flight | - | 5 |
| T-34 | Lane RACE-13-paired-copies (optional; a spec on T-54) | S | T-54, T-21, T-30 | - | - | T Q3 (assumed a); optional | flight (whole machine) | - | 7 |
| T-35 | Lane RACE-10-flight-batch (the FLIGHT host) | S | T-29 | - | R3W-09 (moves it onto the staged race), R3W-30 and the first test of each other FLIGHT category | - | flight | - | 3 (rival half merged #PRNUM) |
| T-36 | Lane RACE-11-ts-batch (the TRACKSTATION host) | S | T-29 | - | R3W-20 (moves it onto the staged race), R3W-30 | - | flight | - | 3 (rival half merged #PRNUM) |
| T-37 | The changed-file scenario and the keep rule after the end date (late half of T-31) | S | T-31, R3E-19, R3E-20, R6-03 | - | - | - | no | - | 11 |
| T-38 | `raceParse` verifier row with the gated leak scan (early half of T-21) | S | T-03, T-05 | - | - | - | no | - | merged #2669 |
| T-39 | Lane RACE-6, first form: two saves exchange through the seam only | M | R3E-17, R3E-18, T-03, T-04, T-38, R1-11 | - | T-28 completes the lane | - | flight | - | 6 (built with the board row of T-28, waits for its first flight) |
| T-40 | Lane RACE-14-scoring-marks; `kind=board` and `RaceCommand status` show every mark | M | T-17, T-19, T-30, R6-12, R6-02, R6-03 | - | - | - | flight | - | 11 |
| T-41 | Lane RACE-15-content-check-launch-warning (stock-minimal) | S | R1-20, R1-22, R1-11, T-03, T-04 | - | - | - | flight | - | 4 |
| T-42 | Committed race-save fixtures and the refused-load lanes RACE-16, RACE-17 | M | T-13, R2-02, R1-20 | - | - | - | flight | - | 3 |
| T-43 | Lane RACE-19-setup-screens: setup screens through the seam | M | R1-15, R1-17, R1-18, R1-26 | - | - | - | flight | - | 5 |
| T-44 | Single-player negative contract and lane RACE-20-single-player-hosts | S | R1-04, R1-06 | - | - | - | flight | - | merged #3448 |
| T-45 | Race lane plumbing: `race` tag, `parallel_runner --tag`, CI push on `multiplayer` | S | go | - | - | - | no | - | merged #2643 |
| T-46 | Sites tolerance comparator (`ListHandles kind=sites ... tolerance=`) | S | T-07, R2-01 | - | - | - | no | - | 1 |
| T-47 | Rival fixture content for hosted cells | M | T-16 | - | T-59, R3W-09 (the flown folder, a second pull request) | - | in-game (the flown folder) | - | PRNUM |
| T-48 | Race overlay at staging (`[fixture.raceOverlay]`) | M | T-03, R1-11, R1-12, R1-23 | - | - | - | no (rides T-53) | - | 3 (staging half merged #3483) |
| T-49 | Campaign chain runner | M | go | - | - | - | lanes (one CS chain replay) | - | merged #2650 |
| T-50 | Race campaign spec generator (RCA-k / RCB-k) | M | T-03, T-12, T-19, T-30, T-48 | - | - | - | no | - | 7 |
| T-51 | Board oracle and its mutation checks | M | T-21, T-30, R4-02 | - | - | - | no | - | 7 |
| T-52 | Real-ledger board, headless | S | R3E-11, R4-04 | - | - | - | no | R3E-11 | 7 (built, branch `mp/r3e-11-milestones`) |
| T-53 | First change of hands: lanes RCA-1, RCB-1, RCA-2 | M | T-48, T-59, T-19, T-30, R4-04, T-50, T-60 | - | T-20 (`kind=rivals` steps), R4-07 (holder-change line) | - | flight | - | 8 |
| T-54 | Paired lanes in the parallel runner | M | T-03, T-06 | - | - | - | lanes (one pair) | - | merged #2685 |
| T-55 | Race integration variants (lanes RCI-1 to RCI-9) | M | T-48, T-50, T-21, T-19 | - | T-20 | - | flight | - | 8 |
| T-56 | Retake, no retakes, Re-Fly against a rival (stage S4) | M | T-53, R6-02, R4-07, T-20 | - | T-51 (the oracle, report-only once it exists) | - | flight | - | 10 |
| T-57 | Both careers to the Mun (stage S5) | S | T-49, T-50, T-51, T-56, R2-12, T-60 | - | R6-03 (the end-date step) | - | flight (about 2.24 h on two slots, whole machine) | - | 11 |
| T-58 | True new race from the seam and an accept-by-type selector (optional) | S | T-50, R1-10, R1-11 | - | - | optional | flight | - | 8 |
| T-59 | Race harvest flag on `harvest_bdock_station.py` | S | T-03, T-05 | - | T-21 (chain facets) | - | no | - | merged #2672 |
| T-60 | Campaign ladders under a copy lease | S-M | T-49, T-54 | - | - | - | lanes (CS-4b) | - | merged #3402 |

Total: 269 task headings in 11 plans, each listed once: 16 dropped, 253 live, 90 merged, 5 spikes
flown, 157 left in 141 pull requests.

## B. Waves

Wave 0 needs nothing that is not merged or flown. 13 waves, 0 to 12. Within a wave, tasks of
different plans can run in parallel unless section C names a shared file. Notes across the waves:

- The P2b window stays open until the flight proof of P2b-10, its last pull request (merged #3456): no other
  task edits its hot files (`ParsekFlight.cs`, the positioner, the playback host).
- P3b (waves 1 to 3) is deferred (map 10.2, answered 2026-11-14: later, not in the first
  build) and its text must be rewritten first. R3W-26, the camera half of R4-11 and R5-06 wait for
  it.
- S8 runs last (owner, 2026-11-14, on Q-03: "leave this at the end, its an external
  dependency"). S8a sits one wave after T-28 (wave 8), the lane RACE-6 that proves a real
  export, sync and board cycle between two players' saves on a plain shared folder; S8b, R3E-23 and
  R6-10 follow. Until S8 the race runs the main-thread form with the design's default poll numbers.

### B.1 Waves by plan

**Wave 0** (8 tasks, 8 pull requests)

- r0-spikes: S1b, S2, S3, S7, S9, S10a, S11, S12

**Wave 1** (12 tasks, 11 pull requests)

- r0-spikes: S10b
- r0b-prep-map-watch-codec: P3b-02
- r1-mode-and-setup: R1-19
- r2-sites: R2-02, R2-03, R2-08
- r3-export-and-exchange: R3E-08, R3E-13
- r4-r6-board-and-rules: R4-01, R4-02
- r5-looks: R5-12
- test-and-harness: T-46

**Wave 2** (14 tasks, 11 pull requests)

- r0-spikes: S13
- r0b-prep-map-watch-codec: P3b-01, P3b-03
- r1-mode-and-setup: R1-20, R1-21, R1-23
- r2-sites: R2-04
- r3-export-and-exchange: R3E-03, R3E-26
- r3-rival-world: R3W-03
- r5-looks: R5-08
- test-and-harness: T-12, T-13, T-29

**Wave 3** (14 tasks, 12 pull requests)

- r0b-prep-map-watch-codec: P3b-04
- r1-mode-and-setup: R1-14, R1-22
- r2-sites: R2-05, R2-06, R2-11
- r3-export-and-exchange: R3E-04, R3E-28
- r5-looks: R5-10, R5-11
- test-and-harness: T-35, T-36, T-42, T-48

**Wave 4** (15 tasks, 15 pull requests)

- r1-mode-and-setup: R1-15, R1-17, R1-18, R1-26
- r2-sites: R2-07
- r3-export-and-exchange: R3E-10, R3E-11, R3E-14, R3E-15, R3E-16, R3E-27
- r5-looks: R5-14
- test-and-harness: T-16, T-21, T-41

**Wave 5** (12 tasks, 11 pull requests)

- r2-sites: R2-09, R2-16
- r3-export-and-exchange: R3E-09, R3E-17, R3E-18, R3E-22
- r3-rival-world: R3W-05
- test-and-harness: T-17, T-18, T-33, T-43, T-47

**Wave 6** (14 tasks, 12 pull requests)

- r1-mode-and-setup: R1-27
- r2-sites: R2-10, R2-12, R2-15
- r3-export-and-exchange: R3E-19, R3E-21, R3E-29
- r3-rival-world: R3W-08, R3W-27
- r4-r6-board-and-rules: R4-03, R4-04
- test-and-harness: T-19, T-30, T-39

**Wave 7** (16 tasks, 13 pull requests)

- r2-sites: R2-13, R2-14
- r3-export-and-exchange: R3E-20, R3E-25
- r3-rival-world: R3W-09
- r4-r6-board-and-rules: R4-05, R4-06, R4-07, R4-09
- test-and-harness: T-20, T-27, T-31, T-34, T-50, T-51, T-52

**Wave 8** (18 tasks, 18 pull requests)

- r3-export-and-exchange: R3E-24
- r3-rival-world: R3W-10, R3W-11, R3W-13, R3W-14, R3W-15, R3W-22, R3W-28
- r4-r6-board-and-rules: R4-10, R6-01
- test-and-harness: T-24, T-25, T-26, T-28, T-32, T-53, T-55, T-58

**Wave 9** (11 tasks, 9 pull requests)

- r0-spikes: S8a
- r3-rival-world: R3W-12, R3W-16, R3W-18, R3W-32
- r4-r6-board-and-rules: R4-11, R4-12, R4-13, R6-02, R6-05, R6-06

**Wave 10** (7 tasks, 6 pull requests)

- r0-spikes: S8b
- r3-rival-world: R3W-19, R3W-23
- r4-r6-board-and-rules: R6-03, R6-04, R6-12
- test-and-harness: T-56

**Wave 11** (12 tasks, 11 pull requests)

- r3-export-and-exchange: R3E-23
- r3-rival-world: R3W-20, R3W-24, R3W-26, R3W-29
- r4-r6-board-and-rules: R6-07, R6-08, R6-10, R6-11
- test-and-harness: T-37, T-40, T-57

**Wave 12** (4 tasks, 4 pull requests)

- r3-rival-world: R3W-25, R3W-30
- r5-looks: R5-06, R5-09

### B.2 The milestone ladder and its critical paths

Section F lists each milestone's tasks and exit proof; README "Milestones" says what each one
shows. Here: what is left of each, when its last task can land, the longest chain of open
dependencies from today that sets it, and how many of its open tasks can start two or more
milestones early ("early starters": every open dependency sits in a milestone at least two rungs
below). A chain counts pull requests, both ends included. Milestones are signed off in ladder order
(README rule 11), whatever wave they close in.

| Milestone | Tasks | Merged | Pull requests left | Waves | Chain from today | Early starters |
|---|---|---|---|---|---|---|
| MS-1a Test bench and prepared ground | 56 | 45 | 10 | 0 to 2 | 3 | - |
| MS-1b A race save, created and joined | 19 | 15 | 3 | 2 to 3 | 3 | - |
| MS-1c Headless skeleton: two machines, one board | 22 | 4 | 12 | 1 to 7 | 8 | 5 |
| MS-1d Live skeleton: two games, one folder, one flight, one board | 35 | 18 | 16 | 2 to 8 | 9 | 3 |
| MS-1e Two people, two PCs, one evening | 14 | 3 | 10 | 1 to 8 | 9 | 3 |
| MS-2 The four sites | 18 | 0 | 18 | 1 to 7 | 8 | 5 |
| MS-3 Edit evidence and self-heal | 7 | 0 | 7 | 6 to 8 | 9 | 4 |
| MS-4 The rival world beyond flight | 30 | 6 | 24 | 1 to 12 | 13 | 12 |
| MS-5 Messages and the finished window | 6 | 1 | 4 | 7 to 9 | 10 | 3 |
| MS-6 Scoring rules | 13 | 1 | 11 | 1 to 10 | 11 | 6 |
| MS-7 Looks | 7 | 1 | 5 | 1 to 12 | 13 | 2 |
| MS-8 End date and no retakes | 10 | 0 | 8 | 6 to 11 | 12 | 1 |
| MS-9 Sync tuning (S8, last) | 4 | 0 | 4 | 9 to 11 | 12 | 1 |
| MS-10 Two scripted careers to the Mun (capstone) | 3 | 0 | 3 | 7 to 11 | 12 | 2 |

MS-1a counts the P2a-01 specification, which has no pull request.

The chains (one of the longest where several tie; a name stands for its whole pull request):

- MS-1a: S10a -> S10b -> S13.
- MS-1b: R1-10 -> R1-11 -> T-13.
- MS-1c: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> R3E-16 -> R3E-18 -> R4-04 -> T-31.
- MS-1d: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> T-16 -> R3W-05 -> R3W-08 -> R3W-09 -> T-28.
- MS-1e: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> R3E-16 -> R3E-18 -> R4-04 -> R4-05 -> R4-10.
- MS-2: R2-01 -> R2-03 -> R2-04 -> R2-06 -> R2-07 -> R2-09 -> R2-12 -> R2-13.
- MS-3: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> R3E-16 -> R3E-18 -> R3E-19 -> R3E-20 -> R3E-24.
- MS-4: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> T-16 -> R3W-05 -> R3W-08 -> R3W-09 -> R3W-11 ->
  R3W-12 -> R3W-23 -> R3W-24 -> R3W-25.
- MS-5: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> R3E-16 -> R3E-18 -> R4-04 -> R4-05 -> R4-10 -> R4-11.
- MS-6: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> R3E-16 -> R3E-18 -> R4-04 -> R4-05 -> R4-10 -> R6-05
  -> R6-12.
- MS-7: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> T-16 -> R3W-05 -> R3W-08 -> R3W-09 -> R3W-11 ->
  R3W-18 -> R3W-19 -> R3W-20 -> R5-09.
- MS-8: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> R3E-16 -> R3E-18 -> R4-04 -> R4-05 -> R6-01 -> R6-02
  -> R6-03 -> R6-07.
- MS-9: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> T-16 -> R3W-05 -> R3W-08 -> R3W-09 -> T-28 -> S8a ->
  S8b -> R3E-23.
- MS-10: R1-10 -> R3E-01 -> R3E-03 -> R3E-04 -> R3E-16 -> R3E-18 -> R4-04 -> R4-05 -> R6-01 -> R6-02
  -> T-56 -> T-57.

Notes:

- **The shortest way to two games racing** is MS-1d's chain: 9 pull requests one after another. The
  first two, R1-10 and R3E-01 (with R3E-02), are merged and R3E-03 is in review, so six are left to
  start: R3E-04, T-16, R3W-05, R3W-08, R3W-09, T-28. No spike is on it. A
  second chain ends in T-50 -> T-53. Everything else in MS-1b to MS-1d (31 pull requests in all) runs
  beside it.
- Six agents only help if the chain's next task is written ahead, as a branch stacked on the open
  one.
- MS-1d is driven by the test seam. MS-1e puts the screens on it, so that two people can try the
  race one evening; it closes in the same wave, so its tasks run beside the end of MS-1d.
- The playback side ended with P2b-09 (with P2b-10, #3456).
- S8 runs last: MS-9 holds it and nothing else waits on it.

## C. Parallel tracks

### C.1 Files that tasks of two or more plans edit

Each row gives the tasks in the order the plans now give. Two tasks on one row never run as open
PRs at the same time unless the row says the edits are disjoint.

| File or set | Tasks, in order | Source of the order |
|---|---|---|
| `scripts/arch/modules.toml`, `atlas.toml` | P12-01 (the `[forbidden]` comment), then R1-03, R3W-02, R3E-02 (one module registration each) | since pull request #2611 a new file in an existing module edits neither; the three registrations add disjoint rules, and the 15.4 edges each adds name only modules that exist (r1 :276-290, :855-856) |
| `scripts/arch/test_archview.py` | P12-01 (CheckerHelperTests), then P7-01, P1-01, P1-02, R5-03, R3W-14 (the Core count and kernel list, one file each), R1-06 (the loader cell) | small :741-743; r5 :613-614 |
| `GhostPlaybackEngine.cs` constructor | P2c-02, P2c-04, P2a-02, R5-03, R3W-09, R3W-14 | playback :740-743; r5 :602-604; r3w :1065-1067 |
| `GhostPlaybackEngine.Diagnostics.cs`, `GhostPlaybackEvents.cs` | P2c-02, P2c-03, R3W-01 | playback :744-745; R3W-01 is written against P2c-03's source gate |
| `GhostMapPresence.StateVectors.cs` (the `GhostMapPresence` partial) | P2a-07, P3-02 | playback :751-752; map :643-645 |
| `GhostMapVessels.cs` | P3-02 to P3-05 and R3W-17 (merged), R3W-33, R5-04 (`ApplyOrbitStyle` in R3W-18's PR), R3W-19 | map :635-637; r3w :1069-1070; r5 :357-358 |
| `GhostMapPresence.cs` (name composer beside the prefix) | P3-04, R5-04 | map :649-654 |
| `RecordingPlaybackCatalog.cs` and its tests | P2a-05 (creates), P2a-03, P2a-02, R3W-09 (adds `None`) | playback :753-761; r3w :1068 |
| `ParsekFlight.cs` and partials | P2b-02 to P2b-10 (three pull requests), then R3W-09, R3W-16; P3b when scheduled | playback :747-748; r3w :1061-1062 |
| `WatchModeController.cs` | P2b-08, then P3b-01 to P3b-04, R3W-26, R5-06 (all deferred) | playback :768-771; map :638 |
| `ParsekFlightRivalLane.cs` | R3W-09, R3W-10, R3W-13, R3W-16, R3W-18, R3W-24, R3W-26, R3W-32, then R5-09 | r3w :1063-1064; r5 :606 |
| `HomeSpaceCenter.cs`, `LaunchSiteExclusionZones.cs` | the launch pad fixes (outside this plan, on main first), then P1-01, P1-02, P1-03, then R2-05 | small :745-746; r2 :742-743 |
| `LaunchArea.cs` | P1-02, then R2-01 (adds `LaunchArea.Strip`) | small :523-527; r2 :350-351 |
| `ParsekRaceBoot.cs` | R1-04 (creates), R1-25 (the write check at a scene request), R2-01 (the site hook, same scene request), R2-04, R2-07, R1-22 (its two event handlers) | r1 :844-845; r1 R1-22 |
| `RaceInstallCheck` (refusal list) | R1-10, then R2-02, R1-19 (`content-table-unknown`), R4-02 | r2 :386; r4 :817; r1 R1-19 |
| `RaceCore/RaceCalendar.cs` | R1-10, R4-01, then R4-04, R4-07, R4-10 | r4 :816 |
| `RacePorts.cs`, `RaceFolder.cs`, `RaceIds.cs`, `RaceTimestamp.cs`, `RaceManifest.cs` | R1-08, R1-09, R1-10, R1-11, R1-19 (the content keys in the manifest and link codecs), then R3E-01 | r1 :846-848; r3e :957-958 |
| `RaceCore/RaceSlots.cs` | R1-09, then R1-27 (`MoveToSlot`) | r1 R1-27 |
| `UI/RaceSetupDialog.cs`, `ParsekRaceMenu.cs` | R1-14, then R1-15, R1-17, R1-26 (one method per page, side by side), then R1-18 (the folder-only mode) and R1-20 (the content warning, whichever lands last adds it) | r1 section 5 |
| `RaceFolderCheck.cs`, `RaceSharedFolder.cs` | R1-10, R3E-01 | r3e :958-959 |
| `RaceWorld/RaceRuntime.cs` | R1-08, R3W-08, R4-09, R4-10, R4-11 or R3W-26 (first to land), R6-06, R6-12 | r4 :812-814 |
| `RaceSync.cs`, `RaceSyncDriver.cs` (and `RaceSync.Import.cs`) | R3E-01, R3E-02, R3E-04, R3E-27, R3E-16, R3E-18 (with R3E-22), R3E-17, R3E-29, R3E-20, R3E-25 (the import check), then R4-04, R4-07, R4-09, R6-10 | r3e :955-956; r4 :817-819 |
| the standing codec (`StandingCodec.cs`, `Standing.cs`, `PublicState.cs`, `StandingRows.cs`) | R3E-01 (with R3E-02), R3E-04 (with R3E-28), R3E-27, the block tasks R3E-10, R3E-11, R3E-14, R3E-15, R3E-22 one at a time, R3E-09, R3E-25, then R6-01 (the tool view) | r3e :951-952, :957; r4 :818 |
| `ParsekRaceScenario.cs` | R1-03, R1-08, R3E-15 | r5 :651 |
| `Recording/SnapshotSidecarCodec.cs` | R3E-30 | - |
| `RaceLocal` codec (`local.cfg`) | R1-08, R1-18, R3E-17, R4-07 (`TOLD`), R6-08 (`END_SHOWN`) | each adds an optional block |
| `LoadReconcilePolicy.cs` | R1-05, R1-16 (either order), R3E-15 | r1 :834-835; r3e :961 |
| `SaveFormat.cs`, `Fixtures/FormatGolden/` | R1-12 (both rows, golden expected today `v4`), then R3E-04 (expected today `v5`); each takes the next free folder when it lands (README rules 5, 10) | r1 :852-854; r3e :956 |
| `TestCommandVerbs.cs`, hlib verb tables, `design-autotest-command-seam.md` | P11-01 (seam doc), T-07, R1-08, R1-10, R1-11, R1-19 (`parts=`, `unscored=`), R1-20 (`unscoredConfirm` on `RaceSetup` and `LoadGame`), T-12, T-19, T-20, T-30 | small :736-737; r1 :836-838; T :713-716 |
| `harness/lib/test_hlib.py`, `hlib.py` | P10-01, P11-01, T-03, T-04, T-07, then every lane and verb task | small :733-735; T :707-709 |
| `.claude/CLAUDE.md`, `AGENTS.md` | P10-01, R1-07, P2a-02, P2b-02, P3-04, R1-14, R2-03, R2-04, R2-07, R2-08, R3E-23, R5-14, R3W-25 (only if S7 fails), the R3W key-file line | small :738-740; playback :885-887; map :720; r1 :963; r2 :829-830; r3e :926; r3w :1145; one mirror copy per PR |
| generated `docs/dev/flight-profiles.md`, `harness/coverage/registry.toml`, `docs/dev/autotest-status.md` | every task that adds an in-game category or a lane (R5-01 and T-07 in wave 0); P3-01 does not change the catalog (map :269-273) | T :717-721; regenerate after merging `origin/multiplayer`, never by hand |
| the RACE-9, RACE-10, RACE-11 spec tallies (T-29, T-35, T-36) | every task that adds a test in a hosted category re-pins its host's `total=` | r2 :738-740; T :632 |
| `GrepAuditTests.Race.cs`, `scripts/race-loader-files-allowlist.txt`, `RaceLogTags` | R1-06 (creates the test file and `RaceLogTags`, seeded with `Race` and R3W-06's `RivalLane`); the allowlist file is created by R3W-02 or R1-06, whichever lands first (a data file with no reader breaks no rule); then R3W-03, R3W-04, R3W-27 | r1 R1-06; r3w R3W-02, R3W-06 |
| `scripts/ers-els-audit-allowlist.txt` | P2a-05, P3b-02 | append-only |
| `scripts/arch/lifetimes.toml`, `lifetime_pins.toml`, the reset allowlist | P1-03 first, then P3-02, P3-03, R1-03, R1-04, R1-08, R1-10, R2-03, R2-05, R3E-06, R3E-08, R3W-08, R3W-14, R3W-19, R5-12 | small :743-744; re-pin after each merge |
| `docs/dev/design-gui-inventory.md` | R1-14, R1-15, R1-17, R1-18, R1-26, R1-27, R2-02, R2-08, R1-20, R1-21, R1-22, R5-14, R4-08, R4-09, then the R3E, R3W, R4, R5 tasks that add a surface | counts are re-derived, never hand-summed |
| `UI/SettingsWindowUI.cs` | R1-18, then R4-09 (Sync now, `RequestSyncNow`) | r4 :810-811 |
| `Patches/RaceLoadGatePatch.cs` | R2-02 (creates), then R1-20 (the content check after the Kerbin check) | r2 R2-02; r1 R1-20 |
| R2-08's difficulty hold and greying (`ParsekRaceLaunchHold`) | R2-08, then R1-21 (the nine progression settings, `ParsekRaceDifficultyHold`) | r2 R2-08; r1 R1-21 |
| `Config/FactCapture.cs`, `FlightRecorder.ToolUse.cs`, `GameStateRecorder.Handlers.cs` | R3E-06, R3E-08, R3E-09, R3E-15, then R3E-25 | r3e section 5 |
| `RaceCore/ClaimChecks.cs`, `UI/SpaceRaceText.cs`, `RaceBoardPresentation.cs` | R4-05, R4-10, R6-01, R6-05, R6-06, then R6-12 | r4 section 5 |
| T-16's `RaceFolderBuilder` | T-16, then R3W-05, R6-12 (the uncounted-parts and save-mark writers) | merged #3502 |
| `ParsekUI.cs`, `UI/ParsekWindowSet.cs` | P11-02, R4-08, R4-09 | small :742 |
| `ParsekKSC.cs` | R3E-17 (poll at scene entry), R4-09 (draw call), R5-09 only if rivals show at the KSC | r3e :785-786; r4 :807; r5 :733 |
| `InGameTestRunner.cs` | R1-07, R3E-08 (tool mark at the runner) | r1 :824; r3e R3E-08 |
| `Source/Parsek.Tests/Generators/` | T-01, T-16 (the one folder builder), R3W-05 (`RivalCacheBuilder` through T-16) | T :709-711; T :422-425; r3w :1044 |

### C.2 What to start now

On 2026-12-22 the free spikes are S2, S3, S7, S9, S1b, S10a, S11 and S12. Most of what else can
start stands on a branch in review, so it is written stacked on that branch: the "Next" column.
Merging what is in review comes first, because the third step of the chain is being built already.
One agent per track, tasks in order.

| Track | In review or being built | Next | PC (a leased copy) | Files |
|---|---|---|---|---|
| Gate and setup (the critical chain) | R1-14, R1-15, R1-17, R1-18, R1-19, T-13 with R1-23 and T-12 (in review, one pull request with R4-01 and R4-02) | R1-20, R1-26 | R1-08, R1-10 and R1-11 ride T-13 | `RaceCore/`, `ParsekRaceScenario.cs`, `ParsekRaceBoot.cs`, `RaceGate.cs` |
| Export (the critical chain) | R3E-03 with R3E-26 (in review) | R3E-04 | no | `RaceSync.cs`, the standing codec |
| Exchange facts | - | R3E-08, R3E-13 | R3E-08 and R3E-13 one batch each | `Config/FactCapture.cs`, `FlightRecorder.ToolUse.cs` |
| Rival lane | R3W-05, R3W-08 with R3W-27, R3W-09 with T-20, R3W-10 (in review, one pull request with R5-14) | R3W-22, R3W-28, R3W-13 | in-game cells | `RaceWorld/` |
| Engine and lane | - | - | the eleven lanes owed after P2b-08, then the 18 and three | the engine constructor, the positioner, `ParsekFlight.cs` |
| Board | R4-01 with R4-02 (in review); R4-03 to R4-06 with T-30 (built) | R4-07 after R3E-18 | no | `RaceCore/RaceCalendar.cs`, the ladder table |
| Sites | R2-03, R2-04, R2-06, R2-07 (in review) | R2-02 | each on RACE-9 once it exists, by hand before | `ParsekRaceBoot.cs`, `RaceWorld/` sites |
| Harness | - | T-46; T-48 (its writer), T-29 when T-13 is in | T-44's lane RACE-20 is flown green | the race specs, `test_hlib.py` |
| Looks | R5-14 (in review) | R5-09 (after R3W-20) | - | `RaceCore/`, `GhostVisualBuilder.cs` |
| Spikes | - | S2, S9, S3, S7, S1b, S10a, S10b, S11, S12 | the owner's PC, D.1 | none in the mod |

What still waits for a spike, beside its other needs: R2-12 for S1b; R2-09, R2-10 and R2-15 for S2;
R3E-09 and R6-01 for S9; R3W-24 and R3W-25 for S7; R3W-14 for S11.
Nothing waits for S6 any more.

Not side by side (same file):

- R3W-09 and P2b: the per-engine rate keys (R3W-01, As built) are R3W-09's edit, after the window.
- `scripts/arch/test_archview.py`, the lifetimes, the facts and headless pins, `log_tags.json`:
  every C# track re-pins them. Merge one pull request at a time and regenerate; never merge a pin
  file by hand.
- `.claude/CLAUDE.md` and `AGENTS.md`: R1-14 and whatever a merge of main brings.
- `harness/lib/test_hlib.py`, `hlib.py`: T-12, T-46.
- `H15-corpus-ghost-visuals.toml` (its pinned `total=`, 9 since R5-08).

## D. Use of the owner's PC

A session flies its own lanes on a leased copy (`harness/README.md`, "Copy leases"; standing
approval): `ksp_lease.py claim --owner <task> --profile <p>`, `provision.py --profile <p> --lease`,
`run.py --lease --id <lane>` (or `--tag race`, `--ids-file`), `ksp_lease.py release`. The number of
copies in the air at once, over all sessions, is the owner's word (two while he works at the PC,
three when he is away). A tier, the parallel runner (`parallel_runner.py`, two or three copies in
one run), a paired lane and a two-slot campaign need the whole machine, so no lease may be live;
scripted careers fly under a lease with `campaign_runner.py --lease` (T-60). A lane that moves the
cursor or takes the focus is refused under a lease.

Spike sessions launched by hand take no lock: the owner says when one runs. The spikes' frame-cost
sessions (S8b, S11) need an otherwise idle PC.

### D.1 Spikes (r0 day plan, r0 :874-879; hours from each spike's Duration line)

| Order | Spikes | Hours on the PC |
|---|---|---|
| done 2026-12-22 | S0, S4a, S4b, S5, S6 (unattended lanes, about an hour of flights) | 0 left |
| 1 | S2 2 h, S9 2 h | about 4 |
| 2 | S1b 1 h, S7 1 h, S3 3 h | about 5 |
| 3 | S10a 0.5 h, S10b 1 h with S12 10 min, S11 1 h | about 2.7 |
| any | S13 needs no PC | 0 |
| last (waves 9, 10) | S8a 2 h (no KSP), S8b 1 h, after T-28 (wave 8) | about 3 |

About 12 hours by the Duration lines, then about 3 hours for S8 at the end. The first five took a
small part of theirs because they ran as unattended lanes, so the rest is written that way where it
can be. Never in parallel: S8b and S11 with anything else. No spike is on the way to the first race
save, to two games racing or to the first evening (MS-1b to MS-1e). S2 comes next, because R2-09
stands between the moved space centers and their lane; S1b only has to be in before R2-12 pins the
sites' final positions.

### D.2 One in-game run (a test batch, through its host lane where it has one)

From each open task's `PC` line (57 tasks). A cell that needs no race save runs in an existing
category on its existing host the day it lands (R5-07, R5-08 on H15); a race-only cell runs on RACE-9,
RACE-10 or RACE-11 once its host is in (T-29, T-35, T-36; the gaps are in README rule 11), and its
single-player half on RACE-20 (T-44).

| Wave | Tasks |
|---|---|
| owed by merged tasks | none |
| 0 | R2-01, R3W-04 |
| 1 | R1-19, R2-02, R2-03, R2-08, R3E-08, R3E-13, R3W-21 |
| 2 | R1-20, R1-21, R2-04, R3W-03 |
| 3 | R1-14, R1-22, R2-05, R2-06, R2-11 |
| 4 | R1-15, R1-17, R1-18, R1-26, R2-07, R5-14 |
| 5 | R2-09, R2-16, R3E-09, R3W-05, T-47 (the flown folder) |
| 6 | R1-27, R2-10, R3W-08 |
| 7 | R3W-09, R4-09 (on R4-13's hosts) |
| 8 | R3E-24, R3W-10, R3W-11, R4-10 (on R4-13's hosts) |
| 9 | R3W-16, R3W-18, R3W-32, R4-11 (camera half), R4-13 |
| 10 | R3W-19, R3W-23 |
| 11 | R3E-23, R3W-20, R3W-24, R3W-26, R6-07, R6-10 |
| 12 | R3W-25, R3W-30, R5-09 |

### D.3 Harness lanes or a new lane flown

From each open task's `PC` line. "(flight)" is a new lane's first flights; the rest re-fly existing
lanes. R1-08, R1-10, R1-11 and R1-23 are proven through RACE-1 (T-13). T-12, T-19, T-20 and T-30
ride the lanes that use them (T-13, T-24, T-26, T-32); T-48 rides T-53. Every new race lane is
tier operator with the tag `race`. T-53 and T-56 fly their lanes in turn on one leased copy (T-60);
T-57 may be pipelined on two slots; only T-54's paired lanes and T-34 on them need two at once,
both copies on one folder.

| Wave | Tasks |
|---|---|
| owed by merged tasks | P2b-07 with P2b-08 (the eleven of playback 6.4) |
| 0 | P2b-10 (the 18-lane set and three), R1-10 (RACE-1) |
| 1 | P3b-02, R1-11 (RACE-1) |
| 2 | P3b-03, T-13 (flight), T-29 (flight) |
| 3 | P3b-04, T-35 (flight), T-36 (flight), T-42 (flight) |
| 4 | T-41 (flight) |
| 5 | T-33 (flight), T-43 (flight) |
| 6 | R2-12 (flight), T-39 (flight) |
| 7 | R2-13 (flight), R2-14 (flight), T-27 (flight), T-34 (flight, whole machine) |
| 8 | T-24 (flight), T-25 (flight), T-26 (flight), T-28 (flight), T-32 (flight), T-53 (flight), T-55 (flight), T-58 (flight) |
| 9 | R4-12 (census) |
| 10 | T-56 (flight) |
| 11 | T-40 (flight), T-57 (flight, about 2.24 h on two slots, whole machine) |

### D.4 Long runs

| When | Run | Hours | Source |
|---|---|---|---|
| after P2a-02 (P2c and P2a done; S1.4, S1.6 and H11 passed on 2026-12-22, S1.7, H27, H36 and LT-5 are left) | S1.4, S1.6, S1.7, H11, H27, H36, LT-5 | about 0.12 (442 s of p50) for all seven | playback 6.4 |
| after P2b-07 with P2b-08 | S1.4, H11, CN-2, H36, S1.7, LT-1, LT-5, W1, FW-1, FW-22, MRW-1 | about 0.51 (1823 s of p50) | playback 6.4 |
| after P2b-09 with P2b-10 | the representative set (18 lanes), FW-1, FW-22 and MRW-1 | about 0.71 (2547 s of p50; two lanes not measured) | playback 6.4, Q-05 |
| at release, outside this plan | the full tier, every lane on every install | about 21.5 p50 one lane at a time, measured 2026-10-31 over the 523 lanes of then | owner's answer to Q-05 |
| with T-60 | one short range of the career ladder under a lease: CS-4 to CS-4b, passed on 2026-12-22 (T-49's own replay, CS-3 to CS-4b, passed on 2026-11-16) | flown | T-60, T-49 |
| MS-1d, after T-53 | lanes RCA-1, RCB-1, RCA-2 (T-50's specs) | about 0.81 (2915 s from the CS p50s) | T-53 |
| MS-3, after T-55 | the integration lanes RCI-1 to RCI-9 | about 0.63 (2268 s, estimate: 9 x 252 s) | T-55 |
| MS-10, after T-57 | both Mun ladders on two slots | about 2.24 wall to RCA-5's end (8076 s), then RCB-5 | T-57, test-and-harness 4b |
| once the race lanes exist | the operator tier grows by the new race lanes' first flights: 7383 s left (about 2.05 h) one lane at a time, of which T-53 and T-55 are the long ones; the daily and nightly tiers gain nothing (every race lane is operator) | about 2.05 | test-and-harness 6 |

No task asks for a tier. The full run happens once, at release time.

Per milestone, what is left (a lane with no estimate counts 0 until its first flight is measured;
the spike hours are D.1's):

| Milestone | Spike hours | New race lanes, first flights (s) | Long runs (h) | In-game runs | Lanes with no estimate yet |
|---|---|---|---|---|---|
| MS-1a | 11.7 | 0 | 0.12 | 0 | - |
| MS-1b | 0.0 | 240 | 0.00 | 0 | T-44 (merged, RACE-20 green) |
| MS-1c | 0.0 | 0 | 0.00 | 0 | - |
| MS-1d | 0.0 | 3925 | 1.22 | 5 | T-39 |
| MS-1e | 0.0 | 0 | 0.00 | 9 | T-43 |
| MS-2 | 0.0 | 90 | 0.00 | 11 | R2-12, R2-13, R2-14, T-42 |
| MS-3 | 0.0 | 2338 | 0.00 | 1 | T-34 |
| MS-4 | 0.0 | 700 | 0.00 | 14 | - |
| MS-5 | 0.0 | 90 | 0.00 | 2 | - |
| MS-6 | 0.0 | 0 | 0.00 | 4 | T-41 |
| MS-7 | 0.0 | 0 | 0.00 | 5 | - |
| MS-8 | 0.0 | 0 | 0.00 | 1 | T-40, T-56 |
| MS-9 | 3.0 | 0 | 0.00 | 2 | - |
| MS-10 | 0.0 | 0 | 2.24 | 0 | T-58 |
| unanchored | 0.0 | 0 | 0.00 | 3 | - |
| total | 14.7 | 7383 | 3.58 | 57 | - |

## E. Findings

### E.1 Checks run on the graph

- Every task id with a heading in a plan appears in section A exactly once (269 ids).
- No hard dependency names an unknown id, a dropped task or the P2a-01 specification. No plan's
  `Depends on` line names a dropped task.
- Each row's dependencies equal the ones its plan's `Depends on` line and spike field name
  (compared by script on 2026-12-22; the differences are soft ones and the two readings above).
- The graph has no cycle: 252 nodes (the live tasks less the P2a-01 specification) in 228
  pull requests; 77 tasks are merged and 5 spikes flown.
- Every live task is in exactly one milestone of section F or in its unanchored list
  (244 in milestones, 9 unanchored, 253 in all).

### E.2 Findings closed after this index was built

The first build of this index found eleven places where two plans still disagreed. The plan
files were edited to close them; none changed a wave. For the record:

| # | Was | Closed by |
|---|---|---|
| 1 | map said R3W-17 lands in R3W-18's pull request | map: R3W-17 is its own pull request; only R5-04's `ApplyOrbitStyle` half lands with R3W-18 |
| 2 | small named P2a-01 as an editor of `modules.toml` and `test_archview.py` | small: P2a-05 (since 2026-11-15 P2a-05 edits neither; its files sit in `Recording/`) |
| 3 | small ordered R1-01 after the other `modules.toml` edits | small: R1-01 lands any time after P12-01 and rebases (R1-01 dropped 2026-11-15; each race module registers with its first file) |
| 4 | P2b-02's `Depends on` line left out R5-03 | playback: R5-03 added as an order |
| 5 | T-12's `Depends on` line left out R1-11 | T: R1-11 added (verb file order) |
| 6 | r1's waiter table had the wrong needs for R4-02 and R4-10 | r1: R4-02 needs R1-08, R1-10 (R1-01 dropped 2026-11-15); R4-10 needs R1-10 |
| 7 | r0's day plan ran all of S2 on day 2 | r0: S2 steps 1 to 3 on day 2, step 4 on day 3 after S5 |
| 8 | T asked for a full run after five prerefactors | T: a full run after P2b-10 only; the others name smaller runs (since replaced by the representative set, Q-05) |
| 9 | r5 listed R3W-15 as adding a `modules.toml` rule | r5: dropped (since 2026-11-15 no R5 task edits `modules.toml`) |
| 10 | R5-07's host could make a pull request of three tasks | r5: R5-08 hosts R5-07 (since 2026-12-22 R5-07 is its own pull request) |
| 11 | T-34 waited on "parallel flights" with no name | T: the parallel runner of pull request #2592, outside this plan; now on main, so T-34 no longer waits on it |

A fact check against main ab1cc9478 (2026-11-15) dropped P12-02 and R1-01 (the folder is the
module since pull request #2611; each race module registers with its first file) and the
P10-01 -> R1-02 order (both only add a `LogIO/` file). Two tasks moved: R3W-02 from wave 2 to
wave 1 (its needs are now P2c-01 and P12-01) and R1-02 from wave 1 to wave 0. No other wave
moved; the wave count stayed 21 then. The split of T-29 (2026-11-15) later moved T-29 from wave 20
to wave 14, which emptied wave 20: the plan then had 20 waves, 0 to 19.

The milestone rework (2026-11-15) added R1-23 and T-37 to T-59, moved T-29 earlier (its own race
at slot 1, wave 8), and took the five dependency edits of the milestone analysis (c1 T-31 split
into an early half and T-37; c2 RACE-2's Tracking Station step moved to R3W-20; c3 T-29 creates
and joins its own race, T-35 and T-36 follow it to wave 9; c4 the witness facet moved to R3E-19;
c5 R5-07 lands with its first caller, undone on 2026-12-22). The plan then had 20
waves, 0 to 19. Dependencies the writer added beyond the analysis, none moving a
wave: R1-11 for T-39, T-39 for T-28, T-38 for T-21, R1-23 for T-13, T-30, R4-09 and R6-01, and
the soft T-46 for SITES-1 and SITES-2.

### E.3 What the review of 2026-12-22 changed

- **Spikes that no longer hold work.** S4a held R1-04 and P1-03, S6 held R1-03, R1-05 and R1-06. The
  decompiled game answers what they were held for (r1 R1-04, r0 S4a and S6): the race gate decides
  twice, at the scene request and again when the save has loaded.
- **New tasks.** R1-24 (a race save is not the same as an active race), R1-25 (the race freeze; the
  reviews called it both T-61 and "NEW-1"), R3E-26 (the derived public trajectory), R3E-27 (a flight
  that cannot be read stays as last shared), R3E-28 (the self-proof line), R3W-33 (a rival's own map
  pose), T-60 (campaigns under a lease).
- **Pull request groups.** Listed at the top; P2b is three pull requests. The 172 task pull requests
  left before the review would be 157 now, new tasks included.
- **Moved.** T-51 from MS-1d to MS-10, T-55 from MS-1d to MS-3. T-30 is in MS-1c now (it lands with
  the board), T-54 in MS-1d (T-60 needs it).
- **Numbers.** `VesselEnded` 45, `HostFiltered` 20, golden folders `v4` (R1-12) and `v5` (R3E-04).

A second, deeper review the same day, the owner's answers and what the first builders found
changed these (r3e section 9 items 34 and 35, r1 section 9 item 17):

- **New tasks.** R1-26 (the Continue page), R1-27 (the later of two same-moment joiners moves;
  the owner's answer, 2026-12-22), R3E-29 (the own shared history comes back), R3E-30 (a shared file
  cannot unpack to more than it says).
- **New rung.** MS-1e, two people on two PCs for one evening, right after MS-1d. It takes R1-14,
  R1-15, R1-17, R1-18, R1-26, R4-05, R4-06, R4-08, R4-09, R4-10, R5-07 and T-43 out of MS-5, and
  R1-19 and R2-01 out of MS-2.
- **Fewer waits.** R1-15 and R1-17 wait for R1-19 and no longer for R1-20; R1-14 no longer for
  R1-16; R2-05 no longer for S4a (the circle cache never held the KSC's own pad and runway).
- **More waits.** R3E-20 for R3E-29, R3W-04 for R3E-30, R4-09 for S6 (the skin copy), R6-06 for
  R3W-21, T-43 for R1-26.
- **Spike order.** S4a, S4b and S5 first, then S6 as reworked.

A third round the same day took in a clean review, the plan review written on the owner's PC and what
seven branches in review built (r3e section 9 items 36 and 37):

- **No new task and no new gate.** R5-07 leaves R5-08's pull request and is its own. T-47 asks for
  R3W-09 in its text where its two flown cells are concerned; that is no edge of the graph, because
  its folder is needed before.
- **Sharper tasks.** R3E-17 holds a withdrawal by content and only after a load, R3E-19 judges a
  refused standing again when the file at fault changes, R3E-04 stamps a standing with its newest
  change, R3E-29 accepts a pruned gap, R1-09 keeps a seated player's place against a late
  `player.cfg`.
- **More lanes after P2b-08**: FW-1, FW-22 and MRW-1.

A fourth round took in the space center spikes and the builds that finished that day (r0 "As flown",
r2, r3w, r1 and playback "As built"):

- **Flown.** S0, S4a, S4b and S5. The working space center can move at a scene change, and full copies
  are cheap, so nothing in R2 waits for them any more. S1b holds R2-12 alone, S2 holds R2-09, R2-10
  and R2-15.
- **Fewer waits.** R1-10 is built without S6 and R3W-04 without S10a and S10b; those spikes now
  confirm numbers instead of holding the task. S6 still holds R1-14, R1-19, R1-20 and R4-09.
- **New task.** R2-16 (the grass plates take the colour of their site), polish, in no milestone.
- **Bigger.** R3W-10 is M: it also spreads the opening of a rival's big craft over frames.
- **Moved.** The two late-update categories of P2b-07 fly on LT-5 and `Watch` on CN-2, so H15 leaves
  the P2b lists. R5-04 has no PC run of its own; R3W-18 shows its lines.
- **Waves.** 14 instead of 15; every chain is one step shorter, MS-2's three.

A fifth round took in the Start New spike and the merges of that evening (r0 S6 "As flown"):

- **Flown.** S6. The window opens before stock's, looks like it and leads to stock's own unchanged
  window; a game can be created from it; the skin copy works. Nothing waits for S6 any more, so
  R1-14, R1-19, R1-20 and R4-09 hang on code alone.
- **New question.** Q-27: may players in one game mix ReStock and stock? ReStock moves attach points
  and changes a few modules. Answered the same day: yes, both versions count (R1-19).
- **Moved.** R1-23 to T-13's pull request: R1-12 was built without its key. R1-12 itself shares R1-11's branch.
- **Waves.** 13 instead of 14.

### E.4 Still open

Nothing in the graph. The questions for the owner are in `design-corrections.md` part 2 and
in `README.md` section 7.

## F. Milestones

A milestone is a point where the race does something a player could see, proved by an exit
proof that runs without the owner's eyes. The ladder (README "Milestones") is MS-1a to MS-1e,
MS-2 to MS-10. MS-1, the skeleton (two games, one folder, one flight, one board), is milestone
one, built in four steps MS-1a to MS-1d, and its tasks are taken first (owner, 2026-11-15); MS-1e
puts the screens on it for a first evening with two people.
MS-2 to MS-9 are the rings that widen it; MS-10 is the capstone, both scripted careers to the
Mun. The labels are milestone names, not lane ids: the existing lane
`MS-1-mission-leg-trim-clone` and r4's message rows M1 to M10 are unrelated.

Each task is in the earliest milestone whose exit proof needs it: the proof's tasks and
everything they depend on, hard dependencies only (a task that lands in another task's pull
request counts with its host). A milestone
therefore lists only the tasks no earlier milestone needed. The waves are section A's; a
milestone's exit proof flies in the wave after its last task, and milestones are signed off
in ladder order (README rule 11). Every live task is in exactly one table below or in the
unanchored list (`ladder.py` check, E.1).

The two scripted players (test-and-harness section 4b) are a track through the ladder: their
stage S0 joins MS-1a (the runner T-49) and MS-1b (the overlay T-48), S1 and S2 join MS-1d
(T-53, with T-20 for S2), S3 joins MS-2 (the R2-12 / T-50 schedule row), S4 joins MS-8 (T-56)
and S5 is MS-10 (T-57).

### F.1 MS-1a Test bench and prepared ground (56 tasks, 45 merged; left: waves 0 to 2)

DO / SEE: the race test bench runs headless (the save-output driver, the fake synced store and
clocks, the staged shared folder, a snapshot of every save a lane makes, the race evaluator's
leak scan, `ListHandles kind=sites`, the `race` lane tag), the campaign chain runner replays a
stretch of the single-player career, the prerefactors are in with single-player Parsek
unchanged, and the spike answers are written into the design.

Exit proof: `SaveWriterDriverDeterminismTests` (T-01); `FakeSyncedStoreTests` (T-02); the
`test_hlib` and `test_run_smoke` cells of T-03, T-04 and T-06; `test_raceparse.py`'s leak scan
(T-05) and the gated `raceParse` row (T-38); `parallel_runner.py run --tag race` and the CI push
trigger (T-45); lane RACE-0-stock-sites-baseline green on stock-minimal (T-07); the campaign chain
runner's `test_campaign.py` and its replay of CS-3 to CS-4b (T-49, stage S0); the prerefactor
proofs of D.4 and of each task's `PC` line; S13's reports with `test_doc_spec_sync.py` green.

| Id | Title | Wave |
|---|---|---|
| S0 | Spike branch and spike instances | done 2026-12-22 |
| S4a | Probe: where the KSC is and what reads it | done 2026-12-22 |
| S4b | Move the working KSC | done 2026-12-22 |
| S5 | KSC copies as scenery, cost, terrain parity | done 2026-12-22 |
| S6 | The Start New window, create a save, difficulty panel, skin copy, content table | done 2026-12-22 |
| P12-01 | `[forbidden]` takes a list on the right side | merged #2644 |
| P11-01 | Census specs stop pinning the window count | merged #2660 |
| P11-02 | One `ParsekUI` constructor body | merged #2659 |
| P7-01 | The id check on the floor with a fixed char... | merged #2654 |
| P7-02 | A save-root accessor on `RecordingPaths` | merged #2668 |
| P1-01 | `HomeSpaceCenter` in `Core`, read by the KS... | merged #2709 |
| P1-02 | One launch-area shape test, called by the 5... | merged #3404 |
| P1-03 | The launch-site circle cache follows the ho... | merged #3404 |
| P10-01 | The create-and-start core in production | merged #2646 |
| P2c-01 | Make LoopSyncParentIdx read-only on the int... | merged #2706 |
| P2c-02 | Engine diagnostics sink: health counters | merged #2707 |
| P2c-03 | Engine diagnostics sink: frame budget, hist... | merged #2707 |
| P2c-04 | Spawn budget object an engine can share | merged #2708 |
| P2a-01 | The port and the own-timeline catalog, no c... | - |
| P2a-02 | Engine tree lookup through the catalog (L1) | merged #3403 |
| P2a-03 | Positioner and flight context builder throu... | merged #2675 |
| P2a-04 | Tail-lift recording lookup through the cata... | merged #2682 |
| P2a-05 | RecordedRelativeAnchorPoseResolver through... | merged #2652 |
| P2a-06 | ProductionAnchorWorldFrameResolver through... | merged #2677 |
| P2a-07 | Map state vectors through the catalog (L6) | merged #2678 |
| P2b-01 | il_compare folds a renamed reference field | merged #2647 |
| P3-01 | Pin the primitive's runtime contract with a... | merged #2648 |
| P3-02 | Move the guard set and the teardown depth i... | merged #2683 |
| P3-03 | Owner record and a teardown that leaves oth... | merged #2689 |
| P3-04 | Move the ProtoVessel mechanics into `GhostM... | merged #2695 |
| P3-05 | The neutral "whose ghost is this" query at... | merged #2696 |
| P6-01 | Commit an identity manifest over every comm... | merged #2656 |
| P6-02 | List-level cores for the flat-fallback heal | merged #2670 |
| P6-03 | The payload type; `Read` becomes its first... | merged #2680 |
| P6-04 | `TryValidatePayload` decodes without a `Rec... | merged #2686 |
| P6-05 | A production entry to load a trajectory fro... | merged #2691 |
| T-01 | Headless save-output driver and its determi... | merged #2662 |
| T-02 | Fake synced store and fake clocks | merged #2666 |
| T-03 | Shared-folder staging in run.py | merged #2649 |
| T-04 | Snapshot every save a lane creates | merged #2657 |
| T-05 | Pure race evaluator, part 1: leak scan and... | merged #2645 |
| T-06 | Harness-side folder step | merged #2663 |
| T-07 | Seam read kind `ListHandles kind=sites` | merged #2679 |
| T-38 | `raceParse` verifier row with the gated leak scan (early half of T-21) | merged #2669 |
| T-45 | Race lane plumbing: `race` tag, `parallel_runner --tag`, CI push on `multiplayer` | merged #2643 |
| T-49 | Campaign chain runner | merged #2650 |
| S1b | Finer terrain scan of the three spots | tool merged #3510, places merged #3530 |
| S2 | KSC science at a moved site, and none from... | 0 |
| S3 | The four looks, replacement sets, a missing... | done 2026-12-23 |
| S7 | Flag replica with the stock plaque dialog | done 2026-12-23 |
| S9 | Which debug actions a mod can observe | 0 |
| S10a | Count the relative stretches and their body... | 0 |
| S11 | Ghost cost per frame at race scale (new) | done 2026-12-23 |
| S12 | Hashing and signing inside KSP's Mono (new,... | 0 |
| S10b | How far a flattened stretch drifts from its... | 1 |
| S13 | Close-out: results into the design | 2 |

### F.2 MS-1b A race save, created and joined (19 tasks, 15 merged; left: waves 2 to 3)

DO / SEE: through the seam, a race save is created into an empty shared folder and three more
players join it; slots 0 to 3, the four looks and every refusal show in `[Race]` lines; a
test game says so (`testGame=true`); a single-player save is byte-identical with the race
code present; the Space Center race categories run in a race save at slot 1.

Exit proof: lane RACE-1-setup-create-join (T-13); lane RACE-9-sc-batch, its own race at slot 1,
with at least `RaceMode` (T-29); `SinglePlayerInertnessTests` (T-10) and the single-player negative
contract with lane RACE-20-single-player-hosts (T-44); R1-23's manifest key cells;
`SaveFormatTests`, `SaveFormatGoldenGateTests`, the race golden folder's tests,
`RaceFormatPinTests` (R1-12); `RaceFreezeTests` (R1-25); `LoadReconcilePolicyTests` (R1-05);
R1-06's race grep gates with their anti-vacuity cells; the race overlay on a campaign save (T-48,
stage S0), shown headless here by its hlib validator cells and the `test_run_smoke` staging cells
(spliced, snapshotted, the committed fixture byte-equal after the run); its first flight is T-53's
lanes (wave 8).

| Id | Title | Wave |
|---|---|---|
| R1-02 | One helper to find a scenario node (A7, par... | merged #2655 |
| R1-03 | The race mark: `RaceLink` and `ParsekRaceSc... | merged #2697 |
| R1-04 | `RaceGate` and its host | merged #3411 |
| R1-05 | The race mark's row in `LoadReconcilePolicy` | merged #2699 |
| R1-06 | The race grep-audit gates (design 15.4) | merged #2701 |
| R1-08 | Read side: codecs, timestamps, local race d... | merged #3439 |
| R1-09 | Seats, slots, looks and names (`RaceSlots`) | merged #3439 |
| R1-10 | Create a race (setup core, write side) | merged #3465 |
| R1-11 | Join a race and start over in my seat | merged #3467 |
| R1-12 | Register the race formats with a golden folder | merged #3467 |
| R1-24 | A race save is not the same as an active race | merged #3411 |
| R1-25 | The race freeze: nothing is written during a Mission Rewatch or while Parsek is off | merged #3447 |
| R3W-02 | `RivalFlight` value type | merged #3406 |
| T-10 | Single-player inertness test (15.8) | merged #3448 |
| T-44 | Single-player negative contract and lane RACE-20-single-player-hosts | merged #3448 |
| R1-23 | The test game key in the race manifest | 2 |
| T-13 | Lane RACE-1-setup-create-join | 2 |
| T-29 | In-game race context helper and the Space Center host lane RACE-9 | 2 |
| T-48 | Race overlay at staging (`[fixture.raceOverlay]`) | 3 (staging half merged #3483) |

### F.3 MS-1c Headless skeleton: two machines, one board (22 tasks, 4 merged; left: waves 1 to 7)

DO / SEE: in xUnit alone, N simulated machines export standings, copy them out through the fake
synced store, import each other's and compute byte-equal boards for any arrival order, from
generated folders and from real ledgers.

Exit proof: `RaceFolderBuilderTests` (T-16); `RaceSyncSimulatorTests` (T-18); "same files, same
board", the early half (T-31); `RaceSyncImportTests` (R3E-18); `RaceBoardBaseTests` (R4-04) and
T-52's real-ledger cells; R3E-22's driver tests; R3E-26's, R3E-27's and R3E-28's tests; the
`ListHandles kind=board` formatter tests (T-30); T-59's harvest-flag cells.

| Id | Title | Wave |
|---|---|---|
| R1-07 | Logs and test batches leave `Parsek/Race/`... | merged #2711 |
| R3E-01 | Exchange vocabulary and the own-mirror scan | merged #3485 |
| R3E-02 | Public state from the own model | merged #3485 |
| T-59 | Race harvest flag on `harvest_bdock_station.py` | merged #2672 |
| R4-01 | The race calendar and the date rule | 1 |
| R4-02 | The ladder table standard-1 | 1 |
| R3E-03 | The public ghost snapshot | merged #3491 |
| R3E-26 | The derived public trajectory | merged #3491 |
| R3E-04 | Write a standing to the own mirror; golden v5 | merged #3497 |
| R3E-28 | The self-proof line of a standing | merged #3497 |
| R3E-11 | Milestone reach rows (A1) and the MILESTONE... | merged #3541 |
| R3E-16 | The main-thread transport and the copy-out | merged #3525 |
| R3E-27 | A flight that cannot be read stays as it was last shared | merged #3525 |
| T-16 | Generator `RaceFolderBuilder` | merged #3502 |
| R3E-18 | Import: copy-in, completeness and the verdict | merged #3525 |
| R3E-22 | "N shared flights left the race" | merged #3525 |
| T-18 | Two-machine simulator bound to the ports | merged #3525 |
| R4-03 | The ladder filter at board time | 6 |
| R4-04 | The board: shapes, exact points and the bas... | 6 |
| T-30 | `ListHandles kind=board` | 6 |
| T-31 | "Same files, same board" (early half; T-37 is the late half) | 7 |
| T-52 | Real-ledger board, headless | 7 (built, branch `mp/r3e-11-milestones`) |

### F.4 MS-1d Live skeleton: two games, one folder, one flight, one board (35 tasks, 18 merged; left: waves 2 to 8)

DO / SEE: two real game saves share one folder: A flies a pad hop and exports; B joins, syncs,
sees A's ghost launch from site 0 and A's row on the board; the ghost and the row go after A's
quickload; a staged rival folder imports with every refusal named; rival ghosts in flight are
no vessel, collider or CommNet node; the two scripted players trade a first and each sees the
other's ghost. Before the ladder this was the plan's first milestone (R3W-09).

Exit proof: lanes RACE-6-two-saves-in-turn (T-28) and its seam-only first form (T-39),
RACE-3-rival-ghosts-flight (T-26), RACE-2-import-generator-folder without its Tracking Station
step (T-24), RACE-10-flight-batch (T-35); the `raceParse` structure facets (T-21); the
`ListHandles kind=rivals` formatter tests (T-20); the committed
fixtures' currency test (T-17); the P2b proof (D.4: eleven lanes after P2b-07 with P2b-08, LT-5
with the two late-update categories among them, the representative set after P2b-10); lanes RCA-1,
RCB-1 and RCA-2 to its sync head (T-53, the first flight of T-50's generated specs, stages S0
to S2), flown under a lease (T-60); the generated-spec byte gate (T-50); R3E-30's bounded-unpack cell.

| Id | Title | Wave |
|---|---|---|
| P2b-02 | The lane type and the seven log-once sets (... | merged #3438 |
| P2b-03 | Orbit cache on the lane (fold) | merged #3438 |
| P2b-04 | Ghost position entries and reapply stamps o... | merged #3438 |
| P2b-05 | Loop-unit lookup on the lane (fold) | merged #3438 |
| P2b-06 | The positioner holds the lane (fold with al... | merged #3438 |
| P2b-07 | The late-update helpers take the lane | merged #3444 |
| P2b-08 | Watch and ghost-world queries on the lane | merged #3444 |
| P2b-09 | The catalog moves onto the lane | merged #3456 |
| P2b-10 | The lane owns its resets | merged #3456 |
| R3E-30 | A shared file cannot unpack to more than it says | merged #3440 |
| R3W-01 | Neutral skip reason for host-filtered entries | merged #3412 |
| R3W-04 | Payload loader and the flattening of relati... | merged #3470 |
| R3W-06 | `RivalPlaybackPolicy` | merged #3446 |
| R3W-07 | Rival frame: flags and the open queue (pure) | merged #3446 |
| R5-01 | Ghost build: a part-name substitute before... | merged #2712 |
| R5-03 | Engine: per-trajectory build options and st... | merged #3434 |
| T-54 | Paired lanes in the parallel runner | merged #2685 |
| T-60 | Campaign ladders under a copy lease | merged #3402 |
| R3W-03 | Header loader from the tree file | merged #3503 |
| T-12 | Seam action `RaceCommand action=set-folder`... | 2 |
| T-35 | Lane RACE-10-flight-batch (the FLIGHT host) | 3 (rival half merged #PRNUM) |
| T-21 | Race evaluator, part 2: structure facets an... | 4 |
| R3E-17 | Sync ticks, and what holds an import or a withdrawal back | merged #3525 |
| R3W-05 | `RivalStore` | merged #3533 |
| T-17 | Committed shared-folder fixtures | merged #3552 |
| R3W-08 | `RaceRuntime` scene calls | merged #3533 |
| T-19 | `RaceCommand action=sync`, `offline`, `online` | 6 |
| T-39 | Lane RACE-6, first form: two saves exchange through the seam only | 6 |
| R3W-09 | Flight composition (milestone MS-1d) | merged #3533 |
| T-20 | `ListHandles kind=rivals` | merged #3533 |
| T-50 | Race campaign spec generator (RCA-k / RCB-k) | 7 |
| T-24 | Lane RACE-2-import-generator-folder | PRNUM |
| T-26 | Lane RACE-3-rival-ghosts-flight | PRNUM |
| T-28 | Lane RACE-6-two-saves-in-turn | 8 |
| T-53 | First change of hands: lanes RCA-1, RCB-1, RCA-2 | 8 |

### F.5 MS-1e Two people, two PCs, one evening (14 tasks, 3 merged; left: waves 1 to 8)

DO / SEE: two friends on two PCs try the race one evening, with no test tool. From Start New each
picks Multiplayer; one creates a game, the other joins it through the shared folder; both fly, see
each other's ghosts and read the Space Race window; the next evening each picks the game up again
from Continue or from stock's Resume Saved. The screens look like stock KSP. Both still launch
from the stock space center (the four sites are the next ring) and the looks are plain colors.

New rung on 2026-12-22 (full review): these screens stood in MS-5, behind the sites, the
self-heal and the whole rival world, although nothing in those is needed to try the race by hand.

Exit proof: lane RACE-19-setup-screens (T-43) over the setup screens, Continue and the Settings
section of R1-14, R1-15, R1-17, R1-18 and R1-26; the R1 form and model tests
(`RaceSetupFlowTests`, `RaceSetupDialogTests`, `RaceSetupFormTests`, `RaceJoinFormTests`, `RaceSaveListingTests`,
`RacePlayerSettingsTests`); `RaceBoardPresentationTests`, `ClaimChecksCoverTests`; R4-09's
window-set, header and skin tests; `GameplayFingerprintTests` (R1-19). Then the evening itself: the
owner's play test (test-and-harness section 1), which gates nothing.

| Id | Title | Wave |
|---|---|---|
| R2-01 | Site table and the reconcile decision, wire... | merged #3466 |
| R4-08 | Shared table-window chrome (A6) | merged #2710 |
| R5-07 | The look table's visual half (RaceCore) | merged #3441 |
| R1-19 | The race content table and its generator | 1 |
| R1-14 | The Start New window and the setup dialog shell | 3 |
| R1-15 | The Create page | 4 |
| R1-17 | The Join page and "start over in my seat" | 4 |
| R1-18 | The Multiplayer section in Settings | 4 |
| R1-26 | The Continue page | 4 |
| T-43 | Lane RACE-19-setup-screens: setup screens through the seam | 5 |
| R4-05 | The replay is the proof: claim checks and t... | 7 |
| R4-06 | Rows this install cannot fully read | 7 |
| R4-09 | The Space Race window: skeleton and registr... | 7 |
| R4-10 | The row model and the drawn board | 8 |

### F.6 MS-2 The four sites (18 tasks, 0 merged; left: waves 1 to 7)

DO / SEE: in a race save at slot 1 to 3 the space center sits at the player's site; launches,
recoveries and the editor's launch rules follow it; leaving the race restores stock Kerbin; a
modified Kerbin is refused at load; scripted player B flies from slot 2.

Exit proof: lanes SITES-1 (R2-12), SITES-2 with its comparisons against RACE-0 (R2-13) and
SITES-3 (R2-14), compared through T-46's tolerance comparator; R2-15's fold into the design with
`test_doc_spec_sync.py` green; lane RACE-11-ts-batch with `RaceSitesTrackingStation` (T-36);
the refused-load lanes RACE-16 and RACE-17 (T-42); R1-27's slot tests and its reconcile line on
RACE-9; stage S3, the schedule row that whichever of
R2-12 and T-50 lands second adds. S3 flies with or after T-53 (wave 8).

| Id | Title | Wave |
|---|---|---|
| R2-02 | Kerbin fingerprint and the modified-Kerbin... | merged #3507 |
| R2-03 | The three terrain patches in every race save | merged #3482 |
| R2-08 | Launch rules: the own site and, when the ra... | merged #3489 |
| T-46 | Sites tolerance comparator (`ListHandles kind=sites ... tolerance=`) | 1 |
| R1-20 | The tree and part-value check at create,... | 2 |
| R2-04 | Move the working space center to the home site | merged #3482 |
| R2-05 | Parsek's own home position follows the home... | merged #3518 |
| R2-06 | One scenery copy of the KSC, built inert | merged #3482 |
| R2-11 | Every stock "home" surface at the home site | merged #3506 |
| T-36 | Lane RACE-11-ts-batch (the TRACKSTATION host) | 3 (rival half merged #PRNUM) |
| T-42 | Committed race-save fixtures and the refused-load lanes RACE-16, RACE-17 | 3 |
| R2-07 | Copies at every other site, as part of apply | merged #3482 |
| R2-09 | Science parity: the KSC mini-biomes at home... | merged #3506 |
| R1-27 | The later of two same-moment joiners moves | 6 |
| R2-12 | Harness lane SITES-1: a launch, a recovery... | merged #3530 |
| R2-15 | Fold the findings into the design and the p... | merged #3530 |
| R2-13 | Harness lane SITES-2: back to stock Kerbin,... | 7 |
| R2-14 | Harness lane SITES-3: launch rules and the... | merged #3530 |

### F.7 MS-3 Edit evidence and self-heal (7 tasks, 0 merged; left: waves 6 to 8)

DO / SEE: a changed or deleted standing shows as a receipt disagreement in the witness log; an
offline export lands in the own mirror and copies out with continuous seq when back online; a
foreign edit of the own subfolder heals.

Exit proof: `RaceSyncWitnessTests` and `RaceSyncLoopbackTests` (R3E-19) with T-21's witness facet;
`RaceSyncRebuildTests` (R3E-29); R3E-20's heal tests; R3E-24's in-game `RaceExchange` cell on
RACE-9; lane RACE-8-export-self-heal-offline (T-25); the integration lanes RCI-1 to RCI-9 (T-55),
flown after MS-2; lane RACE-13-paired-copies when T-34 is taken (optional, needs the whole
machine).

| Id | Title | Wave |
|---|---|---|
| R3E-19 | Witness log, chain, receipts and the neutra... | 6 |
| R3E-29 | The own shared history comes back from the folder | 6 |
| R3E-20 | Self-heal of the own subfolder | 7 |
| T-34 | Lane RACE-13-paired-copies (optional; a spec on T-54) | 7 |
| R3E-24 | In-game exchange check | 8 |
| T-25 | Lane RACE-8-export-self-heal-offline | 8 |
| T-55 | Race integration variants (lanes RCI-1 to RCI-9) | 8 |

### F.8 MS-4 The rival world beyond flight (30 tasks, 6 merged; left: waves 1 to 12)

DO / SEE: rivals everywhere outside the one flight: orbit and surface leftovers, map and
Tracking Station objects that cannot be flown, labels, flags and plaques, the ghost budget,
and the whole-save proof that none of it leaks into the player's career.

Exit proof: lane RACE-4-isolation-whole-save (T-27); R3W-29's isolation test; R3W-30's
`RaceRivalIsolation` and `RaceRivalIsolationTrackingStation` on RACE-10 and RACE-11; the
`RaceRivalLane` cells of R3W-10 to R3W-25 over T-47's rival fixture content, and
`RaceRivalLaneTrackingStation.TrackingStationListsRivalOrbit` (R3W-20); RACE-2's Tracking Station
step (R3W-20); `GrepAuditTests.GrepAudit_RivalStore*` and R3W-28's gate; R3E-13's
`RaceFactsTrackingStation`; R3W-16's GUI-tree key assertion and R3W-21's `logContract` on RACE-10;
R3W-33's `ForeignPoseIsDrawn` (`GhostMap`, S1.6); R5-04's `GhostMap` cell on S1.6; lane
RACE-12-flown-rival-campaign over the folder T-59 harvests (T-33).

| Id | Title | Wave |
|---|---|---|
| R3E-06 | The capture switch for race-only facts | merged #3486 |
| R3E-12 | The vessel-ended ledger row type (A2 data) | merged #2671 |
| R3W-17 | Landed variant of the ghost map vessel prim... | merged #2698 |
| R3W-21 | Missing parts | merged #3476 |
| R3W-33 | A foreign lane's ghost gives its own map pose | merged #3413 |
| R5-04 | Ghost map vessels carry the style (A5) | merged #3451 |
| R3E-13 | Record a vessel's end outside a recording (... | merged #3525 |
| R3E-14 | The stand query (A2) and the LEFTOVERS block | merged #3561 |
| T-33 | Lane RACE-12-flown-rival-campaign (harvest by T-59) | 5 |
| T-47 | Rival fixture content for hosted cells | PRNUM |
| R3W-27 | Grep gates: rival store names and the loade... | merged #3533 |
| T-27 | Lane RACE-4-isolation-whole-save | PRNUM |
| R3W-10 | Lazy open budget and payload lifetime | merged #3533 |
| R3W-11 | Leftovers held at their last moment | merged #3567 |
| R3W-13 | Show or hide a rival (reader side) | merged #3535 |
| R3W-14 | A5: one ghost budget for both engines | merged #3540 |
| R3W-15 | A5: per-trajectory style | merged #3537 |
| R3W-22 | Removal and replacement at scene load | merged #3567 |
| R3W-28 | Source gate: what the rival lane never calls | merged #3535 |
| R3W-12 | Launch areas kept clear | merged #3567 |
| R3W-16 | Labels on rival ghosts in flight | merged #3537 |
| R3W-18 | `RivalMapPresence` | merged #3540 |
| R3W-32 | Per-frame cost check | merged #3548 |
| R3W-19 | "Whose ghost" answers for rivals | merged #3543 |
| R3W-23 | Rival flag records | merged #3567 |
| R3W-20 | Tracking Station composition | merged #3543 |
| R3W-24 | Plaque replicas in flight | merged #3567 |
| R3W-29 | Headless byte-identity test | merged #3567 |
| R3W-25 | Reading a rival plaque | merged #3567 |
| R3W-30 | In-game isolation category | merged #3567 |

### F.9 MS-5 Messages and the finished window (6 tasks, 1 merged; left: waves 7 to 9)

DO / SEE: when a rival takes a first, or gives one back, the player is told once, also when it
happened while the game was closed; a cell of the board says when to rewind to see that flight;
every state of the Space Race window is photographed and checked. (The screens themselves are
MS-1e.)

Exit proof: lane RACE-7-holder-change-folder-update (T-32); R4-13's `SpaceRace` on RACE-9 and
`SpaceRaceFlight` on RACE-10; `RaceMessagesTests` (the away messages among them, rows M11 and M12),
`WatchCellDecisionTests`; R4-12's gallery cells and census step; R4-11's camera cell through
`UiAction op=state`; R1-16's tier run.

| Id | Title | Wave |
|---|---|---|
| R1-16 | Lift the load-and-start route beside P10's... | merged #2674 |
| R4-07 | Holder-change events, message text and posting | merged #3525 |
| T-32 | Lane RACE-7-holder-change-folder-update | 8 |
| R4-11 | Click to watch | 9 |
| R4-12 | Gallery mock states and the census | 9 |
| R4-13 | In-game checks: the ladder against stock, t... | 9 |

### F.10 MS-6 Scoring rules (13 tasks, 1 merged; left: waves 1 to 10)

DO / SEE: the board marks what it should: tool use and debug completions (except the test-tools
mark in a test game), save marks, parts outside the counted sets, a content table or
fingerprint that differs, locked difficulty settings, and "not scored" play; the window names
the differences; a differing content table warns at launch.

Exit proof: `ToolUseDecisionTests` and in-game `RaceFacts` on RACE-10, its single-player half on
RACE-20 (R3E-08); the `CheatOptionsWatch.Diff` tests and the mark that survives a rewind (R3E-09);
`GameplayFingerprintTests` (R1-19); `RaceContentCheckTests` (R1-20); `RaceDifficultyHoldTests` and
`RaceDifficultyInGameTests.ProgressionSettingsHeld` (R1-21); `UncountedPartsTests` (R1-22); lane
RACE-15-content-check-launch-warning (T-41); `ClaimChecksToolTests` with the test-game cells
(R6-01); `RaceDisclosureTests` (R6-05); `RaceNotesTests` (R6-06); `ClaimChecksPartsTests`, rows T15
and T16 (R6-12).

| Id | Title | Wave |
|---|---|---|
| R3E-07 | The tool-use fact on a recording (A3 data) | merged #2661 |
| R3E-08 | Capture the tools Parsek already detects (A3) | merged #3525 |
| R1-21 | The progression settings are held | 2 |
| R1-22 | The launch warning | 3 |
| R3E-10 | Tools in the standing | merged #3541 |
| R3E-15 | Disclosure facts | 4 |
| T-41 | Lane RACE-15-content-check-launch-warning (stock-minimal) | 4 |
| R3E-09 | Stock cheat switches and debug actions (A3) | 5 |
| R3E-25 | Uncounted parts, save marks and `contentDi... | 7 |
| R6-01 | Tool marks | 8 |
| R6-05 | Disclosure facts | 9 |
| R6-06 | Missing-parts, newer-version and cannot-be-... | 9 |
| R6-12 | The parts mark, the save marks and "not sco... | 10 |

### F.11 MS-7 Looks (7 tasks, 1 merged; left: waves 1 to 12)

DO / SEE: each player's kerbals wear their look's suit at the Space Center and on EVA ghosts; a
rival's EVA ghost wears the rival's look even without Making History; the stock suit picker is
blocked in a race save and free in a single-player one.

Exit proof: `RaceLooks` on RACE-9, including
`SuitChoiceIsBlockedInARaceSaveOnly` (R5-11, R5-14); `RaceLooksFlight` `RivalEvaGhostInRivalLook` on
RACE-10 (R5-09); the `GhostVisuals` cells on H15 (R5-02, R5-08); `RaceLookDresserDecideTests`
and `RaceLookDressTests`; the single-player half of R5-11 on
RACE-20 (its log contract).

| Id | Title | Wave |
|---|---|---|
| R5-02 | Ghost build: a material override at the clo... | merged #3405 |
| R5-12 | The replacement suit sets (stock's own suits) | merged #3492 |
| R5-08 | The rival ghost dresser (RaceWorld) | merged #3492 |
| R5-10 | The dress rules (RaceCore, pure) | merged #3499 |
| R5-11 | `RaceLooks`: own roster dressing | merged #3499 |
| R5-14 | Block the suit choice of the stock suit picker in a race save | merged #3533 |
| R5-09 | The rival lane wears the looks and colors | merged #3548 |

### F.12 MS-8 End date and no retakes (10 tasks, 0 merged; left: waves 6 to 11)

DO / SEE: the board applies no retakes, closes at the end date with a final board and joint
winners, handles a late standing inside and past the grace, and keeps old files by the keep
rule after the end; a scripted player retakes by rewind and flies a Re-Fly against a rival.

Exit proof: `NoRetakesTests` (R6-02); `RaceFinalTests` (R6-03, R6-04); `KeepRuleTests`
(R3E-21); R6-11's generator-built tests; the changed-file scenario with the keep rule after the
end date (T-37); `RaceMessagesTests` end rows (R6-08); lane RACE-14-scoring-marks with the
header rows of R6-07 through `UiAction op=state` (T-40); lanes RCA-3r to RCA-3f and RCB-3r to
RCB-3f (T-56, stage S4).

| Id | Title | Wave |
|---|---|---|
| R3E-21 | Keep and prune | 6 |
| R6-02 | No retakes | 9 |
| R6-03 | The end date and the final board | 10 |
| R6-04 | Arrived late | 10 |
| T-56 | Retake, no retakes, Re-Fly against a rival (stage S4) | 10 |
| R6-07 | The window at the end and its header | 11 |
| R6-08 | End-of-race messages | 11 |
| R6-11 | No retakes and the end date on generator-bu... | 11 |
| T-37 | The changed-file scenario and the keep rule after the end date (late half of T-31) | 11 |
| T-40 | Lane RACE-14-scoring-marks; `kind=board` and `RaceCommand status` show every mark | 11 |

### F.13 MS-9 Sync tuning (S8, last) (4 tasks, 0 merged; left: waves 9 to 11)

DO / SEE: the poll numbers are tuned from a measurement on the common sync clients; the copy
worker exists only with the owner's yes (Q-18).

Exit proof: the S8a and S8b reports; `RacePollPolicyTests` and the diagnostics-line budget on a
lane (R6-10), which also writes the 1.1.0 CHANGELOG warning; R3E-23's worker tests over an
injected slow file layer. The rerun on real sync clients is on the owner list
(test-and-harness section 1).

| Id | Title | Wave |
|---|---|---|
| S8a | File access cost on sync clients (no game) | 9 |
| S8b | A blocking read in KSP versus a worker thread | 10 |
| R3E-23 | The copy worker (only with the owner's yes) | 11 |
| R6-10 | Poll tuning | 11 |

### F.14 MS-10 Two scripted careers to the Mun (capstone) (3 tasks, 0 merged; left: waves 7 to 11)

DO / SEE: both scripted players fly their whole careers to the Mun in one race, from two sites,
and the board oracle agrees at every stage.

Exit proof: lanes RCA-1 to RCA-5 and RCB-1 to RCB-5 flown by T-49's runner on two slots with the
board oracle armed (T-57, stage S5); the oracle and its mutation checks (T-51); lanes RCA-0 and
RCB-0 when T-58 is taken (optional).

| Id | Title | Wave |
|---|---|---|
| T-51 | Board oracle and its mutation checks | 7 |
| T-58 | True new race from the seam and an accept-by-type selector (optional) | 8 |
| T-57 | Both careers to the Mun (stage S5) | 11 |

### F.15 Unanchored (9 tasks)

No exit proof needs these. P3b-01 to P3b-04, R3W-26 and R5-06 wait for the deferred Watch
camera (map 10.2: later); attach them to a new milestone if the owner schedules it. R2-10
lands only if spike S2 asks for it (then MS-2). R2-16 is polish: the four sites work without it. R5-05
is built with R5-04, ahead of r3w question 2, because it is small and changes nothing by itself.

| Id | Title | Wave |
|---|---|---|
| R5-05 | Parsek-drawn map overlays take the style (c... | merged #3451 |
| P3b-02 | A lane adapter between the watch camera and... | 1 |
| P3b-01 | A watch target value | 2 |
| P3b-03 | Enter and follow by target | 2 |
| P3b-04 | Lane-qualified watch query for the playback... | 3 |
| R2-16 | Recolour the grass plates of a space center to its site | merged #3530 |
| R2-10 | (conditional on S2) Biome override around t... | dropped: S2 shows no override is needed |
| R3W-26 | Watching a live rival ghost (optional) | 11 |
| R5-06 | Watch overlay title carries the prefix (con... | 12 |
