# Race test and harness machinery - implementation plan

Status: IN PROGRESS (2026-11-14, reviewed 2026-12-22). Merged by 2026-12-23: T-01 to T-07, T-10, T-12,
T-13, T-16, T-20, T-29, T-30, T-38, T-43 to T-45, T-49, T-54, T-59 and T-60 (pull requests in `task-index.md` section A). Design sections
covered: 11 (in full), the gates of 6.4, 10 (log tags as test anchors), 15.8, 15.10 (harness-made
opponents, the seed only), 15.14. Phases: R0b (the day-one tasks), then alongside R1 to R6; one
optional task (T-34) on the parallel runner, which is on main.

Reworked 2026-11-15 for the ground-up milestones (README section "Milestones", task-index
section F): the owner asked to build from the ground up and test in parallel, to reuse the
scripted career campaign as player A and a twin of it as player B, and ruled that games the
test tools create score as labelled test games (design 7.12). T-37 to T-59 are added; T-21,
T-24, T-28, T-29, T-31, T-33 and T-34 are split, moved or made smaller.

## 1. Goal and scope

Build the shared test machinery that lets one developer on one PC prove the space race, and
the tests that no single feature slice owns. Concretely:

- A headless two-machine simulator: a fake synced store with fake clocks, bound to the 15.3
  ports through R3E-04's `SyncPorts`, so arrival order, an offline folder, partial sync,
  conflict copies and placeholder files are unit tests, not play tests. R3E-19's loopback
  tests run on it too (OV-19).
- The one generator for synthetic shared folders (`RaceFolderBuilder`, OV-17) next to
  `RecordingBuilder`, `VesselSnapshotBuilder` and `ScenarioWriter`, and committed
  shared-folder fixtures written by it.
- The harness side: shared-folder staging in `run.py`, the seam verb actions and tables R1
  does not add (R1-08, R1-10 and R1-11 land the first actions, OV-01), a pure race evaluator
  (`harness/lib/raceparse.py`) with a gated leak scan, a save-equivalence diff, and the RACE
  lane family with tiers.
- The cross-cutting headless tests: the 15.8 single-player inertness test, "same files, same
  board", and the changed-file two-machine scenario. The 6.4 byte-identity isolation test is
  R3W-29's (OV-20).
- No grep-audit gate of its own: the 6.4 and 15.4 race gates are R1-06's (on the shared
  scanner, OV-10, OV-11, OV-12) and R3W-27's (the rival-store gate, OV-13).
- The hosting lanes for the race in-game test categories, and a context helper those tests
  share.

### How a race is tested without a second human or PC

| Way | What it proves | What it cannot prove |
|---|---|---|
| A. Headless simulator over the ports (T-02, T-18) | Every rule of sync, import and the board under any arrival order, delay, outage, partial file, conflict copy or edit; two or more machines; seeded and repeatable | Anything live: scenes, ghosts, stock state, real file systems |
| B. Generator-built rival folders, committed as fixtures and staged by `run.py` (T-16, T-17, T-03) | Import, the rival store, rival ghosts, flags, map objects and the board in the real game against known rival data, including tampered, incomplete, newer-format and conflict-copy cases | That a real second build exports what the generator writes (the codec round trip covers the bytes, not the exporter) |
| C. Two race saves in one install, played in turn (the SWS-1 / `NewGame as=` precedent) (`RaceSetup` from R1-10 / R1-11, RACE-1, RACE-6; the two scripted players, section 4b) | The real exporter feeding the real importer through a real folder; join, slots and looks; a quickload that drops a shared flight; in a test game (7.12, R1-23) holder changes, retakes and no retakes on real flights | Concurrency; the scoring of a normal game, where every harness-flown flight is tool-marked (the owner's one normal-game flight, section 1, owner list) |
| D. A harness campaign that flies a race save and harvests its player folder (the scripted players T-49, T-50, T-53, T-57; harvest T-59; T-33; 15.10) | A real, flown rival folder as a fixture; the seed of R8; a defect finder, as the career campaign was for single player | Nothing new about sync; it is a fixture source |
| E. Two game copies on one PC sharing one folder (T-34, on T-54's paired lanes and the parallel runner's slot copies) | True concurrency of two live writers on one folder (`automation/rs/<run>/<group>/`, inside the harness boundary) | Real sync clients, real clock skew |

Recommendation: **A is primary for the rules, B is primary for everything live**, C is the
end-to-end proof of the real exporter, D feeds B with real flights and is the integration
suite, E is optional. Because the harness creates test games (7.12), way C and the campaign
also prove scoring live: the first change of hands (T-53), a retake and no retakes (T-56)
and two careers to the Mun under the board oracle (T-57).

### What only the owner proves (the one owner list)

This is the single list of what only the owner's eyes or two PCs prove; README points here,
and no other file keeps a copy. Every other proof is a headless test, an in-game test or a
lane (README rule 11).

| What | Why one PC or the harness cannot | Where it is asked for |
|---|---|---|
| Real sync clients: placeholder files, their conflict-copy naming, partial upload | the fake store (T-02) models them; only a real client shows them | spike S8 (S8a, S8b), R3E-23's rerun |
| Clock skew between machines | one PC has one clock | design 6.3, 11 |
| Two operating systems reading one folder | the id and path-length rules are unit-tested, not exercised | R1-08, P7 |
| A race on two real PCs | way E is two copies on one PC | the owner's play test |
| UI feel: the Start New window and the setup pages by keyboard, whether they and the Space Race window look like stock KSP, look and label legibility, the plaque, the camera of the board's watch cell | T-43, the census and `op=state` prove that the controls draw and act, not how they feel | R1-14, R1-15, R1-17, R1-18, R1-26, R3W-09, R3W-16, R3W-25, R4-09, R4-10, R4-11 |
| Frame cost with real sync clients running | the diagnostics budget on a lane (R6-10, R3W-32) runs with no sync client | R6-10, S8b |
| One real normal-game scoring flight | harness games are test games; a normal game's flights are tool-marked when the harness flies them | design 7.12 (owner ruling 2026-11-15) |

Moved off the list because one PC reaches them: a no-DLC install (a profile without the
expansions, for R5-09), the older-build check of edge 22 (an older DLL through `provision.py
--parsek-dll`, T-42's optional cell), and two installs (the parallel runner's slot copies).

### Not in scope

- The feature itself and its own unit tests (each feature slice owns the tests of its code,
  design 11's first list).
- The in-game tests of each category (the slices write them; this plan writes the host lanes
  and the shared helper).
- The GUI gates of the Space Race window (P11, the GUI slice).
- Any co-op feature, release, version bump or tag.

## 2. Starts after

- Version 1.0.2 is released and the owner says go.
- **Day-one tasks (no feature code present):** T-01, T-02, T-03, T-04, T-05, T-07, T-45,
  T-49; T-06, T-38, T-54 and T-59 follow on T-03 and T-05. They touch only the test project,
  the harness and the `TestCommands` tooling module.
- After R1-04 (`RaceGate`): T-10 (with T-01); with R1-06, T-44 (the single-player negative
  contract).
- After R1-08 (`RaceCommand action=status`, `local.cfg`): T-12. After R1-10 (`RaceSetup
  action=create`, on P10-01's core), R1-11 (`RaceSetup action=join`) and R1-23 (the test game
  key): the lane T-13. After T-03, R1-10 and R1-11: T-29 (the helper and RACE-9, on a race the
  lane creates and joins itself), then T-35 (RACE-10) and T-36 (RACE-11); each rival category
  moves its host onto a staged race in its own pull request (R3W-09, R3W-20). After R1-11 and
  R1-12: T-48 (the race overlay at staging).
- After R1-10 and R3E-04 (the manifest write codecs, the standing codec and
  `RaceSync.Run(SyncPorts, SyncInputs)`): T-16, then T-17 and T-47. After R3E-04 and R3E-16:
  T-18 (its self-heal case with R3E-20). After R3E-17 and R3E-18: T-19, and T-39 (RACE-6's
  first form). After R3E-04 and T-38: T-21 (R3E-19 adds its witness-log facet). After R3W-05
  and R3W-09 (the rival store and the rival ghost lane): T-20, then the lanes T-24 to T-28
  (T-25 also after R3E-20; R3W-20 adds RACE-2's Tracking Station step). T-33 after R1-10,
  R3E-16, T-21 and T-59.
- After R4-04 (the board): T-30, T-31, T-52 (also R3E-11), T-32 (also R4-07), T-53 (the first
  change of hands, also T-48, T-59, T-19). After T-21, T-30 and R4-02: T-51 (the board oracle).
  After T-30 and T-48: T-50 (the campaign spec generator), then T-55 (the integration
  variants). T-37 after T-31, R3E-19, R3E-20 and R6-03.
- After R2-01: T-46 (the sites tolerance comparator). After T-13, R2-02 and R1-20: T-42.
  After R1-20 and R1-22: T-41. After R1-15, R1-17, R1-18 and R1-26: T-43. After R6-02, R6-03 and
  R6-12: T-40. After T-53, R6-02 and R4-07: T-56; after T-56 and R2-12: T-57.
- T-60: at once (T-49 and T-54 are merged); T-53 and T-57 need it.
- T-34: after T-54, T-21 and T-30. The parallel-flights machinery it builds on (slot copies,
  each with its own kRPC ports, and `harness/tools/parallel_runner.py`, pull request #2592) is
  on main; T-54 adds the pairing.
- Dropped here and owned elsewhere: T-08, T-09, T-15 (R1-06), T-11 (R1-10, R1-11), T-14
  (R2-13), T-22 (R3W-27), T-23 (R3W-29).
- Spikes: none blocks a task here. S8 (sync clients) feeds the fake store's file behaviours
  (T-02 proceeds without S8, which runs last; S8's findings become new cases then).

## 3. What the code looks like today

### Headless save writing

- `Source/Parsek.Tests/FormatGoldenV1GeneratorTests.cs:283` `BuildState()` builds a populated
  `ParsekScenario` headlessly; `:189` `RunSaveWriters(scenario)` runs the production save
  writers in OnSave's phase order and returns the PARSEK node; `:87` `ResetAllStores()`.
  The writer is skipped unless `PARSEK_WRITE_FORMAT_GOLDEN=v1` (`:20`, `:117`). This is the
  base of the byte-identity tests; today it is private to one test class. (T-01 moved the three
  into `Source/Parsek.Tests/Generators/SaveWriterDriver.cs`.)
- `Source/Parsek/Controllers/ParsekScenario.cs:484` is `OnSave`. Its token stream is pinned by
  `ParsekScenarioOnSaveCharacterizationTests` against
  `Source/Parsek.Tests/Fixtures/SourceCharacterization/ParsekScenario.OnSave.tokens.txt`; the
  OnLoad twin is `ParsekScenarioOnLoadCharacterizationTests`. Since pull request #2598
  `ParsekScenario.OnLoad` is a skeleton over `OnLoadFlowPrologue`, one flow per branch
  (`PlainRewind`, `InSession`, `Cold`) and the tail parts, threading an `OnLoadContext`;
  `ParsekScenarioOnLoadStepOrderTests` runs the real OnLoad headless per load kind and pins
  the executed step table `Fixtures/SourceCharacterization/ParsekScenario.OnLoad.steps.txt`
  (every call into Parsek code from an `OnLoad*` method is a step). The R1 hooks (R1-03,
  R1-04, R1-08) live in `ParsekRaceScenario` / `ParsekRaceBoot`, not in
  `ParsekScenario.OnLoad`, so no current task moves the step table; a task that adds a call
  inside an `OnLoad*` method does.
- `Source/Parsek.Tests/SaveFormatGoldenGateTests.cs:43-73` `FindCoverageProblems`: every
  registered format version from baseline to current must be carried by a golden folder's
  `formats.txt`; `SaveFormatGoldenGateTests.cs:133` every golden folder needs a manifest and a
  `persistent.sfs`; `:149` committed golden files are frozen by checksum.

### Generators

- `Source/Parsek.Tests/Generators/ScenarioWriter.cs:81` `AddRecordingAsTree`, `:575`
  `InjectIntoSaveFile`, `:585` and `:679` call `WriteSidecarFiles(saveDir)`, which writes
  `Parsek/Recordings/<id>.prec`, `_vessel.craft`, `_ghost.craft`.
- `Source/Parsek/Recording/SidecarVersions.cs:26-30` `SidecarContentHash.Compute(byte[])`: the hash
  the payload file names of 6.1 carry.
- `Source/Parsek/Recording/RecordingPaths.cs:302` validates ids with
  `Path.GetInvalidFileNameChars()`, which differs per OS (P7 moves it).

### The command seam

- `Source/Parsek/TestCommands/TestCommandVerbs.cs:56` the `ImplementedVerbs` set, mirrored by
  hlib and pinned by `test_the_implemented_verb_tuple_mirrors_the_c_sharp_initializer`.
- `Source/Parsek/TestCommands/ParsekTestCommandAddon.NewGame.cs:253`
  `CreateAndStartNewGame`, the create core P10 lifts. `NewGame ... as=<suffix>` creates a
  second save folder in the same instance; `harness/scenarios/SWS-1-save-switch-through-
  main-menu.toml` flies two saves in one process (p50 73 s in the run index).
- `Source/Parsek/TestCommands/TestCommandListHandles.cs:203-206` the kind tokens (`routes`,
  `timeline`, ...), `:280` `ParseKind`: read kinds are added here, not as verbs.
- `Source/Parsek/TestCommands/TestCommandRouteCommand.cs:122` `KnownActions`: the pattern for
  one verb with an `action=` table.
- `docs/dev/design-autotest-command-seam.md:346` the known-verb table; `:677-682` the NewGame
  update note; `:997-1025` `LoadGame scene=spacecenter` and known-gate 6 (the FLIGHT route of
  the seam does not run scenario-module setup the way the SPACECENTER route does).
- `harness/lib/hlib.py` keeps a per-verb row in several tables, for NewGame at `:887`
  (implemented), `:1286` (budget 300.0), `:1544` (tail role), `:1782` (post-mission role),
  `:4571` (`NEWGAME_VERB`); `harness/lib/lanecatalog.py:75` maps the verb to a timeline
  operation; `harness/lib/test_hlib.py:18826` `NewGameSourceSyncTests`.

### The harness

- `harness/run.py:1869` `stage_fixture`: template copy, shared ships, injection, liveState
  patches; `:1978-1979` "The seam's LoadGame bypasses the Main Menu"; `:615` `run_inject`
  runs `inject-recordings.ps1` offline before boot; `run.py:197` `INJECTION_PRESETS`.
- `harness/README.md:110-111`: no new reads or writes outside `harness/`, `automation/`, the
  target instance, the read-only dev install. A shared folder may therefore sit inside the
  target instance or under `automation/` (a paired lane's, T-54).
- `harness/README.md:1419-1430`: the produced-save snapshot copies one save directory into
  `results/<runId>_save/`; nothing else.
- `harness/README.md:366-414`: "Authoring a fast lane" (reuse a host's flight, explicit-UT
  `WarpToUT`, minimal dwells, fail fast, tight windows, tier by measured p50,
  `flight_efficiency.py` after the first green flight).
- `harness/README.md:1737-1743`: tiers daily / nightly / operator / longhaul / full.
- `harness/lib/saveparse.py:165` `parse_sfs`, `:419-534` the row types: the model for a
  pure evaluator. Its gating is armed per spec through `ARMED_ALLOWLIST`
  (`harness/lib/test_hlib.py:12303`).
- `harness/lib/test_hlib.py:3902` `CommittedBatchTallySourceSyncTests` (a spec's pinned batch
  tally must equal the C# attributes), `:4958` `INTERIM_PIN_IDS` (never-flown specs),
  `:7807` the multi-category `GROUP`.
- `harness/lib/test_saveparse.py:4188` `test_fixture_set_is_exactly_the_committed_set` pins
  the directories under `harness/fixtures/saves/`.
- `harness/lib/test_hlib.py` `AutotestStatusLaneRowTests`: a new spec has one status row, in the
  branch's own file under `docs/dev/autotest-status/` (the lane catalog is no longer committed).
- `harness/coverage/registry.toml`: dimensions D1 to D18; a new feature adds its values in the
  same PR.
- `harness/fixtures/saves/fresh-career` is the boot save `CS-0-new-career-game` uses for
  `NewGame` (`harness/scenarios/CS-0-new-career-game.toml:41`).
- No spec id starts with `RACE`, `MP` or `ISO` on `main` or on the 15 remote branches read
  with `git ls-tree -r --name-only <branch> -- harness/scenarios`.
- Runs: one harness owner holds the machine lock (`run.py`, `provision.py` or
  `harness/tools/parallel_runner.py`); the parallel runner flies two or three slot copies
  at once (pull request #2592; `harness/README.md`, "Parallel runs").
  (`docs/dev/autotest-roadmap.md:6685` still says runs are serial; that line is stale.)

### Grep-audit gates

- `Source/Parsek.Tests/GrepAuditTests.cs:234` `RunGrepAuditScript(scriptFileName,
  managedFallback)` probes for pwsh and falls back to a managed scan. The gallery write-set
  gate is the model for an allowlist-of-types gate: `:616` `GuiMockAllowedTypes`, `:153` the
  gate, `:159` anti-vacuity, `:179` the cases a denylist missed, `:212` mirror equality with
  the script. `:71` `ParsekFileDeletes_PlantedDeleteUnderRecordings_IsRed` is the
  planted-red pattern.

### Architecture

- `scripts/arch/modules.toml:162` `[layers]`, `:182` `[headless.modules]`, `:213-214`
  `[forbidden]` edges.
- `scripts/arch/test_archview.py:4127` the knot canary `[437, 9, 4, 3, 2]` on main
  ab1cc9478, re-derived by hand.
- `scripts/arch/test_semantic.py:623` the semantic residue ratchet (a hand-set bound).
- `Source/Parsek/Controllers/LoadReconcilePolicy.cs:242` `KnownLoadInitiators`.
- `Source/Parsek.Tests/SaveScopedSessionResetTests.cs:25` `InventoryTypes`.

### Things that read fixture folders by glob

- `Source/Parsek.Tests/OptimizerTransferCohesionTests.cs:521-530` globs
  `harness/fixtures/saves/**/*.prec.txt` recursively; rival payload under `fixtures/saves/`
  would be read as an own recording.
- `Source/Parsek.Tests/Analyzer/SaveDirectoryLoader.cs:62` reads only `Parsek/Recordings`;
  the analyzer never sees a rival cache.

### Measured lane cost (run index, `origin/metrics:flights/index.jsonl`, 4387 rows)

| Tier | Lanes with a PASS | Sum of p50 wall |
|---|---|---|
| daily | 28 | 0.42 h |
| nightly | 289 | 12.5 h |
| operator | 258 | 14.4 h |
| longhaul | 5 | 3.4 h |

The table counts lanes with a PASS in the index, under the tier they had then. The specs on
main ab1cc9478 (`docs/dev/flight-profiles.md`): 595 lanes, daily 29 (S0.14 joined on
2026-11-14), nightly 284, operator 271, longhaul 5, pending-fixture 6; a full run flies 589
(`tier_runner.py` leaves out pending-fixture). The daily 0.42 h is the sum over the 28 daily
lanes with a PASS.

Reference p50s: SWS-1 73 s; CS-0 new career 48 s; PPB lanes 45 to 51 s (the boot floor of a
seam-only lane); R7c 52 s; RW-1 146 s; B2-lko-ascent 272 s; B1-pad-hop 389 s.

## 4. Tasks

The install of the race lanes (owner rulings of 2026-11-15, design 7.2): a race checks the
game's tech tree and part values against the race content table at create, join and load
(R1-20). `harness/provision/profiles/stock-minimal.toml` installs CommunityTechTree and
ProbesBeforeCrew, so on that install the tree differs and every race save reaches the
warning. Every race lane that creates, joins or loads a race save therefore runs on the
`stock-tree` profile (`stock-minimal` without those two mods; the RACE lanes of this plan,
RACE-9 to RACE-11 included, and SITES-1 and SITES-3), where the check passes with no
difference. One lane stays on `stock-minimal` on purpose and proves the warning path: SITES-2
(R2-13). A lane answers a warning only through the seam arg `unscoredConfirm` (R1-20),
whose default `cancel` makes an unexpected warning fail the step at once. Two more lanes stay
off `stock-tree` on purpose: RACE-16 (T-42, `modded-rescale`, the refused load) and RACE-17 (T-42,
`stock-minimal`, the refused load with play without scoring off). Since R1-28 (2026-12-24) an install with
gameplay mods the game has not is refused before that comparison, so the games of SITES-2 and RACE-17 have these two mods and
a made-up tree, and RACE-29 is the lane of the mods themselves; MechJeb2, in every profile, keeps nobody out while the
automation is armed. RACE-0 (T-07, a stock baseline) and RACE-20 (T-44, a
single-player save) load no race save and stay on `stock-minimal`.

Tier and tag (2026-11-15): every race lane (RACE, SITES, RCA, RCB, RCI) is `tier = "operator"`, as
every `stock-tree` lane is today (64 of 64 specs on 2026-12-22), whatever its profile, and carries
the tag `race`; nothing joins the nightly tier. The race lanes are flown on request on a leased copy
when a milestone's exit proof is due (README rule 11): `ksp_lease.py claim --owner <task> --profile
stock-tree`, `provision.py --profile stock-tree --lease`, then `run.py --lease --tag race` (or
`--ids-file`); a lane of another profile is refused, so the few off `stock-tree` fly on a lease of
theirs. `parallel_runner.py run --tag race` (T-45) is for a window in which one session has the
whole machine. A lane other than RACE-1 may start in a race save through the race overlay (T-48)
instead of a join round trip across the main menu; RACE-1 keeps the real create and join.

Test games (design 7.12, owner ruling 2026-11-15): only the test tools make a test game
(`testGame = True` in the manifest, R1-23), and two can: the seam's create step in a running
game, and T-48's fixture writer, which stages a race save before the game starts through the
same manifest writer. The setup dialog cannot, and no player-reachable path sets the key. A test
game is shown as "Test game" (after the race name) to every player, and in it the test-tools
mark does not stop a flight from scoring; every other mark applies. Every race the
harness creates or overlays is a test game, so lanes assert real holders and points. A lane
that must see a normal game's tool mark builds that rival with the generator (T-16), which
writes `testGame = False`.

### T-01 Headless save-output driver and its determinism pin

- **Change:** move `BuildState`, `RunSaveWriters` and `ResetAllStores` from
  `FormatGoldenV1GeneratorTests` into `Source/Parsek.Tests/Generators/SaveWriterDriver.cs`
  (test project), bodies verbatim; the golden generator calls the driver. Add
  `SaveWriterDriver.WriteToText(ConfigNode)` (invariant text form) and
  `SaveWriterDriver.Run(Action<ParsekScenario> between)` that runs the writers twice with a
  hook between them and returns both texts. R1-12's golden `v4` generator and R3E-04's
  golden `v5` generator both run through this driver (OV-15; main took `v2` and `v3`).
- **Proof:** `SaveWriterDriverDeterminismTests`: two runs with an empty hook are
  byte-identical; the same under `de-DE` and `ro-RO` thread cultures; the v1 golden writer
  still produces its checksums when armed (env-gated, run by hand once).
- **As built (2026-11-16):** `Run(between, saveRoot = null)` builds the state into an empty
  save folder, writes twice into that folder and returns `(First, Second)`: each the
  `WriteToText` form of the node (`\n` line ends; the `saveStamp` value, a fresh GUID on every
  save by design, masked) followed by `SaveFolderText`, one `sha256  relative/path` line per
  written file. The pin compares a rebuilt state's write, the `de-DE` and `ro-RO` writes against
  the invariant write (not only each culture with itself), and writes in two save folders of
  different depth; three anti-vacuity cells change one saved value through the hook, flip one
  byte of a written file, and change one node value. Two corrections to the text above: the
  armed v1 writer cannot reproduce every v1 checksum, because `persistent.sfs` (and its rewind
  point copy) carries the per-save stamp and the build's `parsekWrittenBy`, and the v1 state
  had random mission ids, a random milestone id (also in `milestones.pgsm`) and random
  held-vessel pids; run after the verbatim move it reproduced the other 46 of 49 files byte for
  byte and differed only in those values. And "bodies verbatim" held for the move commit only:
  to make two builds byte-equal, `BuildState` then fixes the mission and milestone ids and
  resets the two process-wide counters of the save round-trip specs
  (`RouteSaveRoundTripTests.guidCounter`, `StoreSaveRoundTripTests.heldVesselCounter`, which
  replaced a `Guid.NewGuid` pid). A later golden generator built on the driver therefore
  writes reproducible files apart from `saveStamp` and `parsekWrittenBy`.
  `ResetAllStores` also restores the three stock pool identities, which the small-store fill
  overwrites (`StaticRoundTrip.Fill` copies the readonly `Pool` field); a caller that builds
  the state must reset through it, or later funds and reputation pool tests read the wrong
  node.
- **Registers:** none (test-only).
- **Size:** S. **Depends on:** nothing. **PC:** no.
- **Risk:** low; a non-deterministic writer (dictionary order) would show here first, which
  is the point.

### T-02 Fake synced store and fake clocks

- **Change:** new test-only folder `Source/Parsek.Tests/Race/Sim/`:
  - `FakeSyncedStore`: one authoritative "cloud" plus one view per machine; a write lands in
    the writer's view at once and reaches other views through a delivery queue.
  - Per-delivery controls: delay, reorder, drop until reconnect (offline machine), partial
    content (a truncated file visible before the rest arrives), placeholder files (name
    present and marked as a placeholder until the file is opened; the open delivers the
    content, as an on-demand sync client does), conflict copies (two writers of one path become
    `name (conflict <machine> <n>).ext`, the naming S8 will confirm), foreign edits and
    renames, deletes.
  - `FakeClock` per machine (real time and game UT independently settable, skew allowed).
    It is the one clock fake: once R3E declares `IRaceClock`, `FakeClock` implements it
    (the binding lands with T-18), and no second clock fake is written (OV-17).
  - A seeded `SimSchedule` that records every delivery so a failing seed replays.
  - R3E-16's tests add `FakeRaceTransport` as a thin layer over this store (OV-17).
- **Proof:** `FakeSyncedStoreTests` (each control, determinism by seed, a replayed schedule
  equals the original).
- **Registers:** none.
- **Size:** M. **Depends on:** nothing. **PC:** no.
- **Risk:** low; the store models what sync clients do, and S8 may add a behaviour, which is
  one more control.
- **As built (2026-11-16), what R3E-16 and T-18 build on:** namespace
  `Parsek.Tests.Race.Sim`, all types `internal`, in memory only (no file system, no thread, no
  wall clock). Paths are relative, `/`-separated and ordinal (a `\` reads as `/`). Time is the
  store's own integer tick (`Advance`, `DeliverDue`, `RunUntilQuiet`); `FakeClock` is not
  coupled to it, so a simulator advances both. Controls are a per-machine `FakeSyncPolicy`
  (delay range in ticks; reorder, partial and placeholder chances in thousandths) plus
  `SetOnline`, `ForeignEdit` / `ForeignRename` / `ForeignDelete` (straight to the cloud) and a
  machine's `Write` / `Delete` / `Rename`. Rules: an upload is accepted only on the cloud's
  current version, otherwise a write becomes `name (conflict <machine> <n>).ext` and a
  delete is lost; a view never goes back to an older version of a path; an offline
  machine's downloads are dropped and it is brought to the cloud's state on reconnect, while
  its uploads wait; a placeholder opens only online; the rest of a partial file is due at
  least one tick after its head, so the truncated file is readable between two ticks.
  `SimSchedule` uses its own SplitMix64 (not `System.Random`), logs every draw and event,
  `SimSchedule.Replay` reruns from the recorded draws and throws at the first draw or event
  that differs (a run that stops short does not throw: check `ReplayComplete`), and
  `SimSchedule.ControlKinds` names the event kind per control for T-18's anti-vacuity count
  (`PartialLanded` carries the length a reader saw, `RestLanded` the full length). `FakeClock.UtcNow`
  (`DateTime`, UTC only) is the member `IRaceClock` binds.

### T-03 Shared-folder staging in run.py

- **Change:**
  - Spec surface, validated in `hlib.validate_spec`: `[fixture.race] sharedFolder =
    "empty" | "fixtures/race/<name>"`. The placeholder `${raceShared}` resolves to
    `<instance>/rs/<n>`, a short path (6.3's path-length validator) inside the target
    instance (README:110). The validator refuses any other value for a folder argument of a
    race verb. Every race lane uses this path, R1's and R2's included; the
    `<instance>/race-shared/` form of R1-13 is retired (OV-02).
  - `run.py::stage_fixture`: create or wipe `<instance>/rs/`, copy the fixture folder in
    (containment assert like the save template), log one stage line.
  - Post-run: copy `${raceShared}` to `results/<runId>_race/` next to `_save/`, and archive
    a listing (names, sizes, hashes; not the payload) with the run's small artifacts.
  - Pure helpers in hlib: `race_shared_dir(instance, n)`, `is_race_fixture_path`.
  - As built (2026-11-16, corrected here): `<n>` is always `"0"` today
    (`hlib.RACE_SHARED_DEFAULT_LEAF`); each install slot is its own instance, so the folder
    is per slot without a slot number, and stage wipes the whole `<instance>/rs/` for every
    race lane. `${raceShared}` is a WHOLE-value token (like `${runSave}`), substituted in
    seam step args only (a `missionParams` value carrying it is refused). The race verbs'
    folder args are named in `hlib.RACE_FOLDER_ARG_BY_VERB` (`RaceSetup folder`,
    `RaceCommand path`) ahead of the verbs (T-07, T-08). `validate_spec` takes the
    committed fixture names as `race_fixtures=` (run.py passes `list_race_fixtures()`,
    the folders under `harness/fixtures/race/`). The copy to `results/<runId>_race/` is
    taken at KSP exit in the main thread (before the next lane can stage and wipe), not in
    the post-quit verify worker; the listing is `results/<runId>_race.listing.txt` (an
    optional entry of the results archive) and the result JSON carries `raceSnapshot`.
    No harness path-length validator exists yet; the short leaf is the only mitigation
    (section 8, path length). T-54 adds `sharedFolder = "pair"` by extending
    `hlib.validate_race_fixture` and `run.stage_race_shared`; T-06 and T-48 resolve their
    targets through `hlib.race_shared_dir`.
- **Proof:** `test_hlib` cells for the validator (accepts, refuses outside paths, refuses an
  unknown fixture), `test_run_smoke` with `_fake_ksp` (staged, snapshotted, wiped before the
  next lane). As built: `RaceSharedFolderSpecTests`, `RaceSharedFolderStagingSmokeTests`.
- **Registers:** `harness/README.md` (fixtures section, snapshot section);
  `docs/dev/autotest-status.md` row for the harness capability.
- **Size:** M. **Depends on:** nothing. **PC:** no.
- **Risk:** low; inert for every spec without `[fixture.race]`.

### T-04 Snapshot every save a lane creates

- **Change:** `[fixture] snapshotSaves = ["${runSave}-b", ...]`: `run.py` copies each named
  save folder of the instance into `results/<runId>_save-<suffix>/` the same way it copies
  the run save. The `as=` saves a lane creates are named in advance, so the list is static.
  - As built (2026-11-16): an entry is `${runSave}-<suffix>` or the literal
    `<runSaveName>-<suffix>`, suffix `[A-Za-z0-9_]+` (the `NewGame as=` rule); the
    validator (`hlib.validate_snapshot_saves`) refuses the run save itself, a duplicate,
    any other name, and a suffix whose dir name would end in a name another results pass
    keys on (`hlib.RESULTS_NAME_SUFFIXES`), and warns when no step arg names the save.
    Staging removes each named save first (fail closed), the pipelined post-quit copy
    holds it, the copy runs in the post-quit step right after the run save's (size and
    disk refusals, tmp-and-rename), and retention keeps the newest 3 per scenario and
    suffix. A declared save absent after a valid driver stage reds
    `PARSEK-FAIL(snapshot-save-missing)`, the last red. The result JSON carries
    `snapshotSaves`. The run save's `_save` name and the passes keyed on it are
    unchanged, so a reader that requires a name ending in `_save` (T-49) never sees a
    named-save copy.
- **Proof:** `test_hlib` validator cells; `test_run_smoke` cell that two saves are snapshotted.
  As built: `SnapshotSavesSpecTests`, `SnapshotSavesSmokeTests`.
- **Registers:** `harness/README.md` snapshot section.
- **Size:** S. **Depends on:** nothing. **PC:** no.
- **Risk:** low.

### T-05 Pure race evaluator, part 1: leak scan and save equivalence

- **Change:** new `harness/lib/raceparse.py` (stdlib only):
  - `collect_rival_ids(folder_listing, own_player_dir)`: player ids from player subfolder
    names, recording ids from payload names `<recordingId>.<hash><suffix>` (6.1), and tree
    ids from `payload/trees/<treeId>.<hash>.cfg`; safe-write leftovers are ignored and
    names that fit no part of the grammar are reported, not guessed at.
  - `leak_scan(save_dir, rival_ids)`: every file of the produced save except
    `Parsek/Race/` is searched for every rival id; any hit is a finding with file and line.
    Four leak classes: a file or directory name, a text line (with its ConfigNode path, so
    a race node or a race key in `persistent.sfs` is named), raw binary bytes (`PSK0`
    writes its strings uncompressed), and the inflated text of a `PSN0` snapshot (deflated,
    so a byte scan cannot see inside it). No rival id reads `VACUOUS`, and a save that
    cannot be read whole (no `persistent.sfs`, an undecodable snapshot) reads `ERROR`,
    never clean.
  - `save_equivalence(save_a, save_b, mask)`: a canonical diff of two produced saves
    (`persistent.sfs` through `saveparse.parse_sfs`, plus every `Parsek/` file except
    `Parsek/Race/`; `PSN0` snapshots inflated and compared as trees, other binaries byte
    for byte), with a mask of keys whose values are compared within a tolerance
    instead of exactly (UT and UT-derived values), or not at all (values that differ by
    nature; the first is `ParsekScenario`'s `saveStamp`, a fresh GUID on every save). The
    mask is a module constant pinned by a test, never a spec key. Two things T-27's reading
    runs will meet that a key mask cannot absorb: recording ids (and so sidecar file names)
    are fresh per flown session, and `Parsek/GameState/baseline_<UT>.pgsb` carries a UT in
    its file name.
- **Proof:** `harness/lib/test_raceparse.py`: a planted id in a sidecar reds; an id under
  `Parsek/Race/` does not; two copies of one committed fixture are equivalent; a one-byte
  change outside the mask reds; a UT change inside tolerance passes and outside reds.
- **Registers:** `harness/README.md` module list.
- **Size:** M. **Depends on:** nothing. **PC:** no.
- **Risk:** low; the file name shape of 6.1 is the only assumption, and T-21 re-checks it
  against the codec.

### T-06 Harness-side folder step

- **Change:** a seam step kind that `run.py` executes itself, between two seam steps, never
  sent to the game: `{ harness = "raceFolder", args = { op = "replace|edit|delete", from =
  "fixtures/race/<name>", path = "<relative>" } }`. Every target resolves under
  `${raceShared}`; anything else is refused at validation. Logged on the harness log.
  - As built (2026-11-16, corrected here): `replace` takes `from` (a committed fixture) and
    an optional `path` (without it the whole folder is swapped; with it that one entry);
    `edit` takes only `path` and appends `hlib.RACE_FOLDER_EDIT_BYTES` (a ConfigNode comment
    line) to an existing file, so no fixture has to predict a file the game names at run
    time; `delete` takes only `path`. The args are literal: `${...}` is refused, so a target
    whose name is known only at run time (T-25's own subfolder) needs a later extension
    (a `${label.field}` path, which the run-time containment check already covers). The
    step takes only `harness` and `args`, needs `[fixture.race]`, and must sit after the
    boot and before a later seam step. A refused step is the terminal
    `INVALID(harness-step)` with the cleanup tail only. It runs only while every step
    driven before it is met; after an unmet step that did not stop the drive (a
    post-mission ERROR on a MISSION-OK run) it is skipped and that step keeps its own
    verdict. Rows land in the result JSON's `driver.harnessSteps`, outside `driver.steps`. The lane catalog and the timeline ops
    needed no change (a harness step is no seam verb and no timeline operation); the tail
    planner names it `harness:raceFolder`, world-mutating. T-54's `barrier` adds a kind to
    `hlib.HARNESS_STEP_KINDS` and a branch to `run.run_harness_step`.
- **Proof:** `test_hlib` validator cells; `test_run_smoke` cell that the step runs in order
  and touches nothing outside the folder. As built: `RaceFolderHarnessStepSpecTests`,
  `RaceFolderHarnessStepSmokeTests`, `RaceFolderHarnessStepAfterAnUnmetStepSmokeTests`.
- **Registers:** `design-autotest-harness-core.md` (step kinds); `harness/README.md`.
- **Size:** S. **Depends on:** T-03. **PC:** no.
- **Risk:** medium; it is the first non-seam step, so the step grammar, the lane catalog and
  the timeline tooling must accept it (each has a cell).

### T-07 Seam read kind `ListHandles kind=sites`

- **Change:** `TestCommandListHandles.cs`: kind `sites`. One line per fact, invariant
  formatting: the working space center's body position (lat, lon, alt), each stock launch
  site's name and position, the recovery reference point, the terrain height at a fixed
  list of sample points (the four patches of 7.3 once the site table (R2-01) exists; today the KSC
  pad and runway ends). Works in any save. Applier partial in
  `ParsekTestCommandAddon.ListHandles*.cs`.
- **Proof:** unit tests of the formatter and the sample-point table; hlib's
  `LISTHANDLES_KIND_VALUES` and `ListHandlesSourceSyncTests` updated; a new operator lane
  **RACE-0-stock-sites-baseline** (tag `race`, `stock-minimal`, fresh-career, `ListHandles
  kind=sites`, about 45 s)
  pins the stock values SITES-2 (R2-13) compares against (OV-04). SITES-1 to SITES-3 read
  their per-site values with this kind, not with extra batches (OV-03).
- **Registers:** `design-autotest-command-seam.md` ListHandles grammar; hlib tables; lane
  catalog regeneration; `registry.toml` a new `race` dimension at the next free id when this
  task lands (expected today: D19, written D19 below; README rules 5 and 10: the branch
  renumbers if main adds a dimension first) with value `stock-sites`;
  `autotest-status.md` row; `INTERIM_PIN_IDS` not needed (no batch).
- **Size:** M. **Depends on:** nothing. **PC:** yes (one flight of RACE-0).
- **Flown:** RACE-0's first flight, `2026-11-17_0035`, PASS attempt 1 (46 s); the lane is
  re-pinned from its KSP.log (count=11: three KSC facility points, eight Making History sites).
  The confirming flight `2026-11-17_0317` read PARSEK-FAIL on the Crater altitude window sized
  from that one flight (the stock site values of the two flights differ by a few centimetres);
  the altitude windows were re-sized from both flights (todo RACE-0-ALT-PIN-FROM-ONE-FLIGHT).
  The third flight `2026-11-17_0340` read PASS attempt 1 (52 s) with every site value
  byte-identical to 0317 (same install and build), so only 0035 differs. SITES-2 must compare
  with tolerances of this size or wider, never exact.
- **Risk:** low; read-only.

### T-08 Race grep gates: shared scanner and "no store in the rules"

Dropped: replaced by R1-06 (OV-10).

### T-09 Race grep gate: Recording types only in the loader

Dropped: replaced by R1-06 (OV-12).

### T-10 Single-player inertness test (15.8)

- **Change:** `Source/Parsek.Tests/Race/SinglePlayerInertnessTests.cs` on the T-01 driver: a
  single-player state's writer output is byte-identical before and after every race entry
  point is invoked with `RaceGate.HasRaceMark == false`; no `ParsekRaceScenario` node and no
  `Parsek/Race/` directory are written; the same with a race mark but Parsek inert (turned off
  in the save, teleport test mode): `IsRaceActive` is false and nothing under `Parsek/Race/` or
  in the shared folder changes; a source gate that every public entry of the three
  race modules reads `RaceGate.HasRaceMark` or `RaceGate.IsRaceActive` first (no production
  attribute, OV-14; it reads the sources through `SourceTextCache`). The entry list is
  derived from source, not kept by hand: every `public` or `internal` member of a type in
  the three race module folders that the arch module map marks as an entry (a Harmony patch,
  a `GameEvents` handler, a `ScenarioModule` or `KSPAddon` callback, a seam applier) is
  listed by a parse of the folders, and the test reds when the derived list and the gate
  scan disagree.
- **Proof:** the tests themselves; log capture asserts the one `[Race]` "inert" line; a
  planted-red cell (a synthetic entry file without the `RaceGate` read, parsed from a string)
  must red the gate, and an anti-vacuity count that the derived list is not empty.
- **Registers:** none.
- **Size:** S. **Depends on:** T-01, R1-04. **PC:** no.
- **Risk:** low.
- **As built** (`6ed630878`, #3448 with T-44): the entries are the `Entries` table in
  `Race/SinglePlayerInertnessTests.cs`; a task that adds a race entry adds its row there, and the
  derived list reds when it does not.

### T-11 Seam verb `RaceSetup action=create|join`

Dropped: replaced by R1-10 and R1-11 (OV-01).

### T-12 Seam action `RaceCommand action=set-folder` and the seam tables R1 leaves

- **Change:** R1-08 lands the verb `RaceCommand` with its `KnownActions` table (the
  RouteCommand shape), the `KnownActions` source-sync cell, its hlib rows and its seam
  contract, with `action=status` (no arguments; it reports the current session's gate,
  race mark, slot, look, folder and last sync). R1-10 lands `RaceSetup action=create`
  with the `RaceSetupSourceSyncTests` cell, the hlib rows at the NewGame rows, the
  `lanecatalog.py` operation map and the `#### RaceSetup` contract; R1-11 adds
  `action=join` (OV-01). This task adds:
  - `action=set-folder path=${raceShared}` to `KnownActions`, through the same validator as
    Settings. Single-phase. R1-18 is not built yet (2026-12-22), so the validator lands here with
    its first caller: `RaceWorld/RacePlayerSettings.TrySetFolder` (the same race in another folder)
    and the replacing write `IRaceFolder.Replace`; R1-18 adds the name, the look, the empty
    folder and the folder without `race.cfg` to it. The verb leaves the non-mutating list.
  - Its rows in the hlib tables and the `#### RaceCommand` contract of
    `design-autotest-command-seam.md`, and any per-verb row R1-08, R1-10 and R1-11 left out.
  - The argument names those contracts carry (this plan's, OV-01): `RaceSetup` takes
    `action`, `race`, `mode`, `preset`, `folder=${raceShared}`, `name`, `look`,
    `sites=on|off`, `endDate`, `noRetakes`, `as=<suffix>`, and for `action=join` also
    `startOverPlayerId` (start over in that seat); two-phase like NewGame, refusal reasons
    the setup dialog's (7.2) verbatim, budget 300 s. `RaceCommand action=status` takes no
    arguments. No verb marks the save itself: R3E-08 marks it as tool-used at the seam's
    arming, at the in-game test runner and at the autorun hook (OV-33).
- **Proof:** `RacePlayerSettingsTests` (accepted, every refusal, nothing changed after one);
  parse and payload cells of `set-folder`; its hlib rows; R1-08's `KnownActions` source-sync
  cell grows.
- **Registers:** `design-autotest-command-seam.md`; hlib tables; `scripts/arch/modules.toml`
  placement is automatic (the `TestCommands` folder rule).
- **Size:** S. **Depends on:** R1-08, R1-11 (the verb file's order: R1-08, R1-10, R1-11,
  then this task). **PC:** through T-13.
- **Risk:** low.

### T-13 Lane RACE-1-setup-create-join

- **Change:** `harness/scenarios/RACE-1-setup-create-join.toml`, tier operator, tag `race`, profile
  `stock-tree` (the stock tree, so R1-20's check passes; section 4 head), boot `fresh-career`,
  `[fixture.race] sharedFolder = "empty"`, `snapshotSaves` for the joiners. Flow: create as A; join
  as B, C, D (`as=` saves); a fifth join refused `race-full`; a name already taken refused; Create
  on a folder with a race refused; `RaceCommand status` after each; slots 0 to 3 and four distinct
  looks pinned through `[Race]` lines; `ListHandles kind=committed` count 0 in each. It takes
  R1-13's assertions (OV-02): from MP-1, `Gate: race save` in the Space Center of the new save,
  `Gate: cleared` at the main menu, the boot single-player save loaded with `LoadGame
  scene=spacecenter` reads `Gate: not a race save reason=no-mark` and gets no `SCENARIO` node from
  R1, and the race save loaded again turns the gate on with the same `raceId`; from MP-2, B's join
  into a folder that already holds A's race takes slot 1 and the first free look (`[Race] Join: ...
  slot=1 look=..`). Last, B starts over in its seat (`RaceSetup action=join startOverPlayerId=<B>`,
  R1-11): same slot and look, a fresh save. Every create and join is pinned in the order a crash
  leaves nothing half made: the save, then `player.cfg`, then (create only) `race.cfg` as the last
  file (R1-10, R1-11). Added 2026-11-15: `RaceCommand status` reports
  `testGame=true` for the created race and every join (R1-23), and, from R2-01 on (soft: added in
  the later pull request of the two), the `[RaceSites] Reconcile:` line on each scene request of a
  race save and at the main menu (each negative assertion of the lane, such as "no `Sites apply
  failed`", gets a source-sync cell for its literal, as `WarpRunTokenSourceSyncTests` does).
- **As built (2026-12-22).** R2-01 merged first, so the `Reconcile:` lines are in the lane: each
  player's own site, moved as the game starts (`scene=start-SPACECENTER`, since R2-02) with nothing left
  to do for the scene, and stock's Kerbin at each main menu. Three refusals more than planned: a
  join in an empty folder, a taken look, and `set-folder` on the race's own folder answered `changed=false` (T-12).
  The order of the writes is read off a new token `wrote=save,players/<id>/player.cfg[,race.cfg]` on
  the `[Race] Create:` / `Join:` / `StartOver:` line, which names each file after it is written.
  Since the exchange landed, every game shares an empty standing soon after it starts, so each joiner reads
  `late=true`, a taken name has no `nothing-shared`, and Ana's game loaded again has a `lastSync`.
  Before a flight xUnit `Race1LaneLogTests` plays the lane's steps through the code that writes the
  lines and matches every required and forbidden pattern of the spec, and shows for seventeen kinds
  of defect that the lane goes red.
- **Proof:** the lane; T-38's `raceParse` leak scan gated from the first flight; structure
  report-only until T-21 arms it.
- **Registers:** lane catalog; `registry.toml` D19 values `create`, `join`, `refusal`;
  `autotest-status.md`; tags.
- **Size:** M. **Depends on:** T-03, T-04, R1-10, R1-11, R1-23; soft: R2-01. **PC:** yes.
- **Risk:** medium; four main-menu round trips put it near 150 s; if it is slower, split the
  refusals into their own lane. It is the only proof that the mark reaches the scene on a
  real create, so a red here blocks R1-14 (as R1-13's lanes did).

### T-14 Lane RACE-5-stock-kerbin-after-race

Dropped: replaced by R2-13 (OV-04).

### T-15 Race grep gate: no writer of the own model

Dropped: replaced by R1-06 (OV-11).

### T-16 Generator `RaceFolderBuilder`

- **Change:** `Source/Parsek.Tests/Generators/RaceFolderBuilder.cs`: fluent builder of a whole
  shared folder: `race.cfg` (manifest), N players with `player.cfg`, a standing history per player
  (seq, chain, dates, tool marks, `since`, receipts), the manifest's `noRetakes`, end date and
  `testGame` (R1-23; default `False`, so a generator rival in a test of the tool mark is a normal
  game's), payload made with `RecordingBuilder` / `VesselSnapshotBuilder` and written through
  `ScenarioWriter`'s sidecar writer (format 2, the column layout new recordings are stamped with),
  then through R3E-26's derived export, the way a real share is made, and named
  `<recordingId>.<hash><suffix>` by `SidecarContentHash.Compute`. Writers are the production codecs
  (R1-10's manifest writers, R3E-04's `StandingCodec.Write`), never a copy. Faults on request:
  incomplete newest standing (half-synced), seq gap, broken chain, pruned middle, deleted latest,
  renumbered or edited standing (edited after seen), newer `raceFormat`, one recording in a newer
  format beside readable ones, conflict copy, placeholder, missing payload, unsafe id, a hash with
  a capital letter, a payload file that unpacks to more than it declares or than the limit
  (R3E-30), a newest standing whose files have not all arrived beside an older complete one
  (R3E-18), two players with one site slot (R1-27), a deleted `race.cfg` (R3E-20), a standing whose
  own hash line does not match (R3E-28), a stamp in the future, two machines with one seq; and, from
  the PC review (2026-12-22), a file over its size limit, too many rows, a NaN and an infinite
  number (in a standing, a tree file and a trajectory), a NUL or `con` recording id, a name with
  text tags and a line break, a bad file that is repaired later (R3E-19), and a fifth folder with an
  early join time (R1-09). This is
  the one shared-folder builder of the race work: R3E-05's `SharedFolderBuilder` is dropped and its
  shapes are listed here, R3E's tests use this builder with R1-08's in-memory `IRaceFolder`, and
  R3W-05's `RivalCacheBuilder` builds its content through it (OV-17). The R6-11 folders (no
  retakes, end date) are built with it too (OV-08). It adds no production member: it calls R1-10's
  manifest writers (first production caller `ParsekRaceSetup.Create`) and R3E-04's
  `StandingCodec.Write` (first production caller the export), so the uncalled-method ratchet does
  not move (A1).
- **Proof:** `RaceFolderBuilderTests`: every built folder reads back through the production
  reader; each fault is refused or flagged with the reason 7.15 names; a fault-kind
  completeness cell lists every refusal reason the import declares (the reason enum or table
  of R3E-18, read by reflection) and reds when one has no builder fault that produces it.
- **Registers:** none.
- **Size:** M. **Depends on:** R3E-04, R1-10. **PC:** no.
- **Risk:** medium; it must follow the codec exactly, so it writes only through it.
- **As built** (branch `mp/t-16-race-folder-builder`), where the text above is wrong or not all there:
  - **Files:** `Generators/RaceFolderBuilder.cs` (the folder, and `RacePlayerBuilder` for one player)
    and `Generators/RaceFault.cs` (the enum and `RaceDamage`, which does it). `Files()` gives the
    folder, or one player's part of it, as path and bytes; `WriteTo(IRaceFolder)` writes it, and a
    second call takes away what is no longer in it, so `Repair()` then `WriteTo` is the bad file that
    is repaired later.
  - **A share is the real one:** `Share(stamp)` puts the player's missions into the model with the
    sidecar files of `ScenarioWriter`, and runs `RaceSync.Run` and `RaceExportSource` over them into an
    own mirror in memory, then clears the model again. It refuses to run beside a model of the test's
    own, so a test builds the folder first. A user is in the collection `Sequential`.
  - **Names** are `RaceFileNames.Payload` with `RaceHash.Name64`, as the exporter gives them, not
    `SidecarContentHash.Compute` (the same function, in a module the race may not name).
  - **What a fault says is proven anew** up to the standing, so that only the content is at fault; the
    faults of a proof leave it wrong. Compressed bytes come from `PortableDeflate`, so a committed
    folder (T-17) is the same from every runtime.
  - **Not faults but arguments of `Player(...)`:** two players on one site, and a fifth with an early
    join time. `WithoutRaceFile()` is the deleted `race.cfg`.
  - **A placeholder** is a property of the transport, not of the bytes: the fault names the files
    (`Placeholders()`), and R3E-16's fake has to serve them so.
  - **A line feed in a name** cannot be written (stock's `AddValue` makes a blank of it), so that fault
    is a file no Parsek wrote, and today's reader refuses it; the line break that does come through is
    U+2028, in `NameWithTags`.
  - **Waits:** `testGame` is added to the written node until R1-23 gives the manifest its field.
    Tool marks from the recording (R3E-10) have no writer yet; the export brings them when that task lands,
    and `Says(...)` puts a mark into a standing until then. A builder player has no import, so a receipt comes
    in by `Says(...)` too. `EditedNewest`, `TwoMachines` and `DeletedLatest` are caught by who saw the real file
    (R3E-19); `FutureStamp` reads as sound.
  - **Missions have no branch points** (`Fly(...)` takes flights alone); whoever first needs a
    separation or a dock in a shared tree adds them, through `ScenarioWriter.MaterializeTree`.
  - **The completeness cell** reads the reason constants of `RaceReadReasons`, `StandingCodec` and
    `OwnMirror`, and since R3E-18 those of `RaceCfgText`, `RaceLinkCodec`, `RivalStandingCheck` and
    `RivalFlightLoader`. What the import makes of every fault is the table `RaceSyncImportTests.Expected`.

### T-17 Committed shared-folder fixtures

- **Change:** `harness/fixtures/race/<name>/`, written by an env-gated xUnit writer
  (`PARSEK_WRITE_RACE_FIXTURES=1`) from T-16: `three-rivals` (complete), `three-rivals-faults`
  (incomplete newest, conflict copy, tampered standing, newer format), `rival-station`
  (an orbiting station, a lander with a leftover, a planted flag, an SOI crossing), and
  `holder-gen1` / `holder-gen2` / `holder-gen3` (one race at three moments; gen2 adds an
  earlier date at `Kerbin/Orbit` by a second rival, gen3 that rival's landing on the Mun, R7-10). This writer also writes the folders R6-11's headless
  tests read (OV-08): `noretakes-seen-first` (`noRetakes = true`, A's `Kerbin/Orbit` in A3,
  B4 listing `Seen` A3 and an earlier date) and `enddate-between` (an end date between two
  of B's standings), so they are committed and kept current like the others. A
  `README.md` lists each folder and its builder call.
  `RaceFixtureFoldersAreCurrentTests` rebuilds each into a temp folder and compares bytes
  (like the lane catalog cell); a `frozen/` subfolder is never rebuilt and serves format
  compatibility after a `raceFormat` bump.
- **Proof:** the currency test; `test_hlib` cell that `harness/fixtures/race/` holds exactly
  the folders the README lists.
- **Registers:** `harness/fixtures/race/README.md`, `harness/README.md` fixtures section.
  Not under `fixtures/saves/`, so neither `test_fixture_set_is_exactly_the_committed_set`
  nor the E4 glob (`OptimizerTransferCohesionTests.cs:521-530`) reads them.
- **Size:** S. **Depends on:** T-16. **PC:** no.
- **Risk:** low.
- **As built** (branch `mp/t-17-race-folders`):
  - **Files:** `Generators/RaceFixtureFolders.cs` (one builder call per folder) and
    `RaceFolderBuilderTests.Committed.cs`, a part of T-16's test class, because the folders are read with
    that class's readers. `PARSEK_WRITE_RACE_FIXTURES=1` on its currency cell writes them. The trajectory
    files are also rows of `TrajectoryCodecFixtureIdentityTests`' manifest, written anew in the same commit.
  - **Dates** come through the ledger and the real export (R3E-11): `RacePlayerBuilder.Reaches(...)`.
  - **Sites and looks** are the ones a race gives: the first rival is the creator on the stock space center,
    and a lane's own player joins on the next site, because no joiner ever gets the creator's. The cell joins
    each folder through `RaceJoinPlan`. A lane that needs its player at the stock space center (T-48's slot 0)
    stages an overlay whose race that player created, so these folders are not for it.
  - **Every folder is a test game,** and its content digests are the test library's, not an install's, so a
    lane that compares installs (R1-23's rows) sees a difference.
  - **The flights fit the planets:** each takes off from its player's own pad, the ascent ends where its orbit begins, the way past the Mun is one
    computed path in two pieces, and the lander stands where `mun-landing-recorded`'s does.
  - `noretakes-seen-first` came later, with R6-11: its receipt is put in by `RacePlayerBuilder.Saw`, through the
    production codec. The leftovers and the lander's flag are in `rival-station`'s standing since R3E-14. Any change of what the export writes reds the currency cell until the
    folders are written again.

### T-18 Two-machine simulator bound to the ports

- **Change:** `Source/Parsek.Tests/Race/Sim/RaceSimMachine.cs`: one machine = its own
  in-memory save state, R1-08's in-memory `IRaceFolder` for its local race directory,
  R3E-16's `FakeRaceTransport` over its `FakeSyncedStore` view, its `FakeClock` as the
  `IRaceClock`, an `IPublicStateSource` fed by test rows. Each machine builds R3E-04's
  `SyncPorts` from these (OV-18). `RaceSim` steps N machines and calls
  `RaceSync.Run(SyncPorts, SyncInputs)` on each in a seeded order, collecting every
  `SyncResult`. It is the one machine fake: R3E-19's `RaceSyncLoopbackTests` and T-31 run
  on it (OV-19). It adds no production member: `RaceSync.Run` and the port interfaces have
  R3E-04's driver as their production caller (A1).
  `RaceSyncSimulatorTests`: arrival order permutations; one machine offline for days then
  back (seq continuity, own mirror copy-out); partial files never imported; a placeholder
  imported only after it was opened, one per poll;
  conflict copies ignored with a note; a foreign edit to the own subfolder healed
  (R3E-20); a late joiner; export-before-import in one tick; nothing imported while the machine's
  own new flight is not out (R3E-17, R3E-18), which is the proof that a flight flown before its
  player could see the rival's is never marked as a retake; a rival who shares faster than his
  files arrive, whose newest COMPLETE standing still counts (R3E-18); a machine that lost its local
  race folder and gets its history back (R3E-29); a first sync of a long race (200 recordings)
  that ends within a bounded number of steps, no step over its budget and the count shown going up
  each time (R3E-16); a refused rival file that stays refused after the machine reloads its state
  (R3E-19), and applies once the file is repaired; an older save opened and left through three scene
  changes, which withdraws nothing (R3E-17); the later of two same-moment joiners moving (R1-27).
- **Proof:** the tests; each seed printed on failure. Anti-vacuity: over the committed seed
  set, a count per fake-store control (delay, reorder, drop, partial, placeholder, conflict
  copy, foreign edit, delete) that it fired at least once, red when one never fires. A
  planted-bug cell runs the simulator with a test-only port wrapper that drops every second
  import and must red the suite's board-equality check.
- **Registers:** none.
- **Size:** M. **Depends on:** T-02, R3E-04, R3E-16; R3E-20 for the self-heal case; R3E-18,
  R3E-19, R3E-29 and R1-27 for theirs (each case joins the suite in its task's pull request when
  T-18 lands first). **PC:** no.
- **Risk:** medium; if `SyncPorts` or `SyncInputs` holds a live type, the binding cannot be
  built, which is a 15.3 contract break to report, not to work around.
- **As built** (branch `mp/t-18-two-machines`; todo id `MP-TWO-MACHINES`), where the text above is wrong or
  the next tasks need to know more:
  - **Files:** `RaceSimMachine.cs` (one PC: disk, clock, transport, flights, and the real `RaceSyncDriver`),
    `RaceSim.cs` (the drawn runs), `RaceSimChecks.cs` (the rules), `PlainRivalReader.cs`, all in `Race/Sim/`;
    `RaceSyncSimulatorTests` in the root of the test project, where `scripts/cloud-test.sh` names it like the others.
  - **It drives the driver, not `RaceSync.Run`.** Asking, deriving and copying go on over frames, so a scene
    can end, and a game can be killed, after any frame and at any write to the disk. The flights come from
    `FakePublicState`, not from T-16's builder: the live model is one per process.
  - **Since R3E-17 it drives the ticks too:** what a player does is found by the next scene or, as often, by the look
    of the scene he is in; missions are launched, merged and discarded, a flight scene leaves the folder alone and
    can end at the main menu, and older saves are loaded in the air, played on without a flight, and left for the save of
    before. `LookAtOlderSave` draws every save but one that holds a flight never shared and lacks one that was (R3E-17's one exception).
  - **A run is `RaceSim.Run(shape, seed)`**: 90 drawn steps, then everything comes to rest. A failure starts
    with that call, names the rule and lists the last steps, deliveries and log lines; the same call fails the
    same way. The shapes: `Race` (two to four PCs, late joiners, all that games and sync programs do), `Meddled`
    (a person edits, renames and deletes, own files are damaged, and in the end the games put it all right),
    `TwoPcsOneSeat` and `LostDirectory`; with R3E-21 a fifth, `LongRace`, in which weeks pass and files get old
    (rule `clutter`). Forty runs of each are committed (thirty of `TwoPcsOneSeat`); 1 to 500 of each were looked at with R3E-21; 1 to 2500 of each were looked at once with R3E-17, then 1 to 6000
    of `Meddled` and 1 to 1000 of the others when `vanished` was put right. With R3E-20: 1500 of `Race` and `TwoPcsOneSeat`,
    2400 of `Meddled`, 4000 of `LostDirectory`, 1200 of `LongRace`; three of these fail, before R3E-20 too (todo MP-SELF-HEAL).
  - **The rules, after every frame:** `order` (no standing in its writer's folder before its files), `turn`
    (they go out in the order of their numbers), `bytes`, `overwritten`, `number` and `chain` (own numbers go up by one, none twice), `taken`
    (none that the folder in reach already has), `whole`, `own-files`, `stamp`,
    `vanished` (a flight leaves only when its player took it back; compared with the last own standing that went out, also when its file is
    lost: one that never did showed no rival its flights, seed 5423 of `Meddled`), `look`
    (a look at an older save changes no flight), `invented`, `incomplete` and `back` (what
    is taken of a rival), `log` (at most 12 lines a scene, 4 a doing in it and 3 a standing, a warning once a game), `error`,
    `ends`, `count` ("receiving n of m": n is the files that are on this PC, per rival and in all), `ahead`
    (no standing of a rival comes in while a mission is flown or an own flight is in no standing yet, but for a flight
    that cannot be read for good; a newcomer's first look is not drawn here; what lay on this PC before the flight was seen before it); and at rest `agree` (each PC goes by the newest standing of each rival, which says what his save says,
    each standing in sight has its files, and nobody says to be receiving any more) and `rest` (another scene changes nothing).
  - **Anti-vacuity:** each shape names the controls and acts that have to occur in its runs, and nine planted
    defects (`SimPlant`) are each found by the rule that is there for them.
  - **The import's seam is `RaceSim.Rival`**: since R3E-19 the import's own verdict (`RaceSimMachine.VerdictOf`), so all of
    this tests the import. `PlainRivalReader` reads the shared folder itself and is left to the planted defects. A file of
    a rival that stays cut off for three looks passes for a changed one, and its standing is withdrawn; `back` and `accused`
    let that pass, `agree` wants it back at the end.
  - **Two PCs on one seat end like any other race since R3E-20.** While both play, `agree` has an end state of
    its own: each of the two either shares to the end or has stopped (`two-computers`) or is held (`shared-newer:`), and
    nothing goes back and forth any more. Then only one goes on, as the message says (`RaceSim.FlyOnAfterTheFight`): it flies twice, and
    every rival has to go by its newest standing. When both had stopped, its save is loaded again first. A PC without
    its race directory has to agree like any other since R3E-29. R1-27 added its five told cases, and the players of
    `SimShape.Race` join on one site in one look: at rest no look is worn twice, and of two on one site the later has flown.
  - **What a person changed in the own subfolder is no longer put back by hand** before the end is judged, but
    for what no game can heal: a `race.cfg` that was changed and not deleted, and the files of a player who also lost his
    own copy of one (`RaceSimChecks.PutBack`).
  - **A rule of R3E-19, `accused`:** an honest race marks nobody, and at rest, with everything put back, no PC has a
    mark. `log` gives the line of an applied standing its place once per player and number in a game.
  - **The store learned two things:** an upload with the bytes the cloud has is no conflict, as sync programs
    compare contents, and `TryPeek` looks without opening. `FakeRaceTransport` answers a file kept online that is opened
    without a connection with an error; it threw.
  - **Found by it and repaired:** when the file of the newest own standing was damaged, the export compared with
    an older one, so a standing that had not gone out was never said again, and one that rivals had was
    not followed by a new one when the flight in it was taken back. Both read `UpToDate`
    (`RaceSync.DigestSharedLast`). That repair could take a flight from the rivals, which `vanished` did not see then:
    `own-newest:` in R3E-17's notes.

### T-19 `RaceCommand action=sync`

- **Change:** add `sync` to `KnownActions`: runs one copy step and one import on the main
  thread and prints the `SyncResult` counts (imported, refused with reasons, healed,
  exported). Also `action=offline|online`, which makes the folder port report unreachable
  for the session (no file is touched), so a lane can drive the offline path.
- **Proof:** parse tests, hlib rows, R1-08's `KnownActions` source-sync cell grows.
- **Registers:** seam doc, hlib.
- **Size:** S. **Depends on:** T-12, R3E-17, R3E-18. **PC:** through T-24.
- **Risk:** low.
- **As built (2026-12-23, branch `mp/t-28-race-6`, `sync` only):** the verb starts nothing. It gives the
  exchange its frames and answers when the poll of this scene has gone through the folder, nothing is
  at work and at least 1.5 s have passed (the host looks once a second for what the player did). It
  answers `lastSync=`, `ownSeq=`, `ownFlights=`, `rivals=` and per rival `rival<i>=<id>,<seq>,<flights>,<files
  here>/<files named>`; reasons and refusals are in the log's own `[RaceSync]` lines. Refused in a flight
  (`racecommand-in-flight`), where the folder is not touched.
- **As built, `offline|online` (2026-12-23, branch `mp/t-26-rival-lanes`):** a switch on the transport,
  `RaceMainThreadTransport.HeldOffline`, for the process and across loads, also before a race is joined, so that RACE-4
  can make a race save that has never seen its rivals.
- **As built, `sync now=true` (2026-12-24, branch `mp/r3e-24-exchange-check`):** it asks for a poll, as Sync now does, and
  answers when that is over, offline too: without it a lane would wait up to a minute for the next poll of its scene.

### T-20 `ListHandles kind=rivals`

Lands in R3W-09's pull request (2026-12-22): the read lands with the ghosts it reads.

- **Change:** one line per rival: player id prefix, slot, look, latest complete seq, recording
  count, and per rival ghost in the scene: recording id, body, situation, whether it is a
  vessel in `FlightGlobals.Vessels` (must be no, or a map object guarded by
  `IsGhostMapVessel`), collider count, CommNet node (must be none).
- **Proof:** formatter tests, hlib kind values.
- **Registers:** seam doc, hlib.
- **Size:** S. **Depends on:** R3W-05, R3W-09 (the kind reads the rival store R3W-05 adds
  and the rival ghosts R3W-09's engine draws; R3W-05's own in-game test cell is the store's
  first caller, so this kind adds no first caller). **PC:** through T-26.
- **Risk:** low.
- **As built** (R3W-09's pull request): the summary line gains `lane=no-race|none|on|stopped` and
  `ghosts=<n>`; each rival has `files=<here>/<all>` beside the share number; each ghost has `alt=` and
  `verdict=` (what the lane decided this frame) for the situation, and `mesh=false` when it is too far
  away to have one. `vessel=true` also means a vessel stands exactly where the ghost is. Payload,
  lines and caps: `design-autotest-command-seam.md`, `ListHandles`.

### T-21 Race evaluator, part 2: structure facets and the verifier row

Split on 2026-11-15: the verifier row and the gated leak scan land early as T-38; this task
keeps the structure facets.

- **Change:** `raceparse.py` gains structure facets over `results/<runId>_race/` and the
  produced save's `Parsek/Race/`: per player chain intact, latest complete seq, seq gaps,
  completeness of payload, own mirror equals own subfolder; R3E-19's pull request adds the
  witness-log facet. They join T-38's `raceParse` verifier row under the spec block
  `[expectations.race]`. Structure windows are report-only until armed per spec
  (`PARSEK-FAIL(race-structure)`), armed through the same allowlist discipline as
  `saveParse`; the leak scan stays gated (T-38).
  As built (2026-12-23): a module of its own, `harness/lib/racestructure.py`, joined into
  the row by `raceparse.evaluate_race_parse`, as T-38's folder half is. The windows are
  `[expectations.race.structure]` with a `gating` key of their own, one
  `[[...structure.player]]` row per player, named by site slot because player ids are new
  in every run. Eleven facets (`harness/README.md` "The structure facets"); one read from
  nothing reds. The armed set is `RACE_STRUCTURE_ARMED_SPECS` in `test_hlib.py`, empty: a
  `*ARMED_ALLOWLIST` name is taken by the saveParse roster. T-59's harvest calls the same
  facets. No facet reads the rival cache; the importer's own lines say what it applied.
  What the waiting lanes can declare:
  - RACE-2 (T-24), over `three-rivals-faults` with the lane's own player at slot 3: slot 0
    `latestComplete = 2, links = 1, unusable = 0`; slot 1 `latestSeq = 2, latestComplete = 1,
    behind = 1, unusable = 1`; slot 2 `latestSeq = 3, latestComplete = 2, brokenLinks = 1,
    unusable = 1`. That is the folder unchanged by the import. The leak scan reads PASS
    over it (T-24).
  - RACE-8 (T-25): `gaps = 0`, `brokenLinks = 0`, `latestSeq` exact (nothing exported by the
    second sync), and after the heal `changedFiles = 0`, `missingFiles = 0`, `mirrorDiffs = 0`.
  - RACE-6 (T-28), declared since 2026-12-23, armed 2026-12-24 after two reading runs: slot 0 (Ana) every
    facet, three shares or more and no fault; slot 1 (Bob) one share, so `links = 0`, no `brokenLinks`
    and no payload facet (nothing to read). `mirrorDiffs` reads the `-a` and `-b` `snapshotSaves`. Every
    window holds over the folder and the saves that `Race6LaneLogTests` makes with the game's own exchange.
  - RACE-12 (T-33): the whole row for the flown rival, and the harvest refuses the folder if
    it does not hold together.
  - The board oracle (T-51): `racestructure.read_standing` and `measure` find the newest whole
    standing of each player.
  - The integration variants (T-55) and RACE-13 (T-34): "folder well-formed" is `players`,
    and per slot `brokenLinks = 0, unusable = 0, missingFiles = 0, changedFiles = 0`.
- **Proof:** `test_raceparse.py` over folders the T-16 writer produced (copied in as text
  test data); a currency cell that the copied test data equals what T-16's writer produces
  today (the T-17 pattern: rebuilt into a temp folder by the env-gated writer and compared,
  so a format change in R3 reds here, not in a lane); a smoke run with `_fake_ksp`; a cell
  that every verdict subkind is in hlib's verdict table. As built: `test_racestructure.py`
  over T-17's committed races and the golden race of the format tests, not over copies:
  T-17's `RaceFolderBuilderTests.ACommittedFolder_IsWhatTheWritersMakeToday` already is the
  currency cell. Each facet is reddened alone by one spoiled thing, and once over nothing;
  `RaceSourceSyncTests` holds the reader's names and limits to the C# readers'. Row, verdict
  and smoke cells in `test_raceparse`, `test_hlib` and `test_run_smoke`.
- **Registers:** `harness/README.md` verifier list; `design-autotest-harness-core.md`
  verdict subkinds; `ARMED_ALLOWLIST` grows a race block entry when one is armed.
- **Size:** M. **Depends on:** T-05, T-03, R3E-04, T-38; soft: R3E-19 (the witness-log
  facet). **PC:** no.
- **Risk:** medium; a format change in R3 moves these facets, so the test data is
  regenerated, never hand-edited.

### T-22 Race grep gate: rival store names only in allowlisted files

Dropped: replaced by R3W-27 (OV-13).

### T-23 Isolation byte-identity test (6.4)

Dropped: replaced by R3W-29 (OV-20).

### T-24 Lane RACE-2-import-generator-folder

- **Change:** operator, seam-only. Start in the race staged from `three-rivals-faults` (a
  folder that already holds a race is joined, never created into; through T-48's overlay
  once it lands, else a join); `sync`; assert each refusal by its reason, the conflict copy
  ignored, the incomplete newest standing skipped, the newer-format standing refused whole,
  the last good state kept; `ListHandles kind=rivals`. R3W-20's pull request adds the
  Tracking Station step (`LoadGame scene=trackstation` with the rival map objects present
  and guarded), so the refusals fly three waves earlier.
- **Proof:** lane; `raceParse` structure windows armed (T-21 lists them), and the leak scan
  armed too: over this folder it reads PASS, with Bela's half standing and Cora's newer
  standing noted as `unread` and Ada's conflict copies read like the files they are copies of
  (T-38, `test_the_fixture_with_every_fault_has_no_leak`).
- **Registers:** catalog, D19 `import`, `refusal`, status.
- **Size:** S. **Depends on:** T-17, T-19, T-20, T-21; soft: R3W-20 (the Tracking Station
  step). **PC:** yes.
- **As built (2026-12-23, branch `mp/t-26-rival-lanes`):** a join of the staged folder as the fourth player, so no
  overlay is needed; the Tracking Station is reached by `GoToTrackingStation`, at 1305 s. `Race2LaneLogTests` runs the
  same steps on a copy of the folder and turns red for 9 kinds of defect.
- **Risk:** low.

### T-25 Lane RACE-8-export-self-heal-offline

- **Change:** operator, seam-only. Create; `RaceCommand offline`; drive one export while
  offline (R3E-20 names the seam-reachable trigger; a commit is the fallback), and
  assert it lands in the own mirror only; `online`; `sync` and assert the copy-out with
  continuous seq; a second `sync` with nothing changed exports nothing (11); a
  harness-side edit of the own subfolder (T-06's step) followed by `sync` asserts the
  heal.
- **Proof:** lane; `raceParse` chain and seq facets.
- **Registers:** catalog, D19 `export`, status.
- **Size:** S. **Depends on:** T-19, T-21, T-06, R3E-20. **PC:** yes.
- **Risk:** low.
- **As built (#3615, green `2026-12-24_0309`),** where it differs from the above:
  - The export while offline is a flight, RACE-6's (a Flea recorded on the pad, put into orbit by the teleport and
    committed), so that files go out and not a standing alone. So it is `no (launch)`, 130 to 160 s.
  - The damage is three steps: the first share and the join record changed, the flight's files deleted. T-06's step
    could not name the player's folder, whose id is new in every run: a segment of its `path` may now be
    `${<label>.<field>}`. One poll does nothing with it, the second, 45 s later, puts it back (R3E-20).
  - Last it runs `RaceExchange`, whose cells have a flight here and none on RACE-9.
  - One player is alone in the race, so the leak scan has nothing to look for and only reports.
  - The chain and the numbers are read from the log lines and by T-21's structure facets, which gate since
    2026-12-24, after two clean readings. `Race8LaneLogTests` plays the lane on real files; 19 kinds of defect turn it red.

### T-26 Lane RACE-3-rival-ghosts-flight

- **Change:** operator. Start in the staged `rival-station` race (overlay, T-48); `sync`;
  launch the stock craft from the VAB (`GoToEditor` / `LaunchFromEditor`), `WarpToUT` with
  explicit UTs across the rival SOI crossing, the rival landing and the rival flag plant;
  `ListHandles kind=rivals` after each (no vessel, no collider, no CommNet node). Then
  `InvokeRewindToLaunch` and `ListHandles kind=rivals` again: the rival ghosts are all still
  there (design edge 8, a rewind keeps rival ghosts). It keeps only these seam
  assertions and runs no batch: the in-game isolation cells (progress and ledger unchanged
  across the SOI crossing and the landing) are R3W-30's `RaceRivalIsolation`, hosted by
  RACE-10 and RACE-11 (OV-21).
- **Proof:** lane; leak scan.
- **Registers:** catalog, D19 `rival-ghosts`, status.
- **Size:** M. **Depends on:** T-17, T-19, T-20. **PC:** yes.
- **As built (2026-12-23, branch `mp/t-26-rival-lanes`):** a join of the staged folder, no overlay. The dates are 1305,
  38305, 45005 and 70505 s, each at least 100 s after its event. The flag is left out: no flight of the folder plants
  one, and RACE-23's cells hold it. The second launch is from the VAB, since the rewind leaves the first ship on the
  runway. `Race3LaneLogTests` runs the same steps on a copy of the folder and turns red for 13 kinds of defect.
- **Risk:** medium; the warp lands near, not on, each UT, so the waits target after-event
  UTs with margin.

### T-27 Lane RACE-4-isolation-whole-save

- **Change:** operator; the one whole-save isolation lane of the race work (OV-05; R3W's
  acceptance names RACE-4). Two race saves made by the lane (`as=` suffixes `-e` and
  `-f`), identical setup, the first with an empty folder, the second joined to a copy of the same
  race with `rival-station` rivals synced. The same scripted session in each: Space Center,
  Tracking Station, one FLIGHT visit with the vessel on the pad, explicit-UT warps across
  every rival event, `SaveGame`. `raceParse.save_equivalence` on the two snapshots with the
  pinned mask, gated (`PARSEK-FAIL(race-isolation)`), plus the leak scan. The mask holds
  T-05's UT keys and the keys that differ by nature (real-time stamps, session ids), each
  with its written reason.
- **Proof:** lane; T-05's equivalence cells pin the mask.
- **Registers:** catalog, D19 `isolation`, status.
- **Size:** M. **Depends on:** T-04, T-05, T-17, T-19; the rival content it crosses (map
  objects, flags) lands with R3W-18 and R3W-24 (soft: the lane flies before them on the
  cache alone). **PC:** yes.
- **Risk:** high; anything nondeterministic in a stock save (a vessel that moves under
  physics, a contract offer drawn at random) shows as a diff that is not a leak. The first
  flights are reading runs; each new mask entry needs a written reason.
- **As built (2026-12-23, branch `mp/t-26-rival-lanes`):** one race save and not two: he joins with the exchange held
  off (T-19's `offline`), saves, and plays the session twice from that save, the second time `online`. Two joins would
  differ in player id, site and roster before any rival is there. The comparison is a key of the `raceParse` row,
  `sameSession`; it knows a list of numbers and a node to skip, and asteroids and
  applicants no longer shift the vessels and kerbals beside them. The pad is the runway, and the ship stays on it.
  The first reading (2026-12-23) had 91 differences and none was a rival's. Both sessions start from the main menu since,
  because Parsek keeps its ledger over a load inside the running game. The mask names the launched ship's ids and
  settling, stock's random draws and time stamps, each with its reason. The second reading had 9 more of the same kind,
  and the comparison is armed since: a difference that the mask does not name turns the lane red. LIVE-PROVEN that way
  the same day (`2026-12-23_1846`).

### T-28 Lane RACE-6-two-saves-in-turn

Split on 2026-11-15: T-39 lands the same spec's first form (exchange through the seam only,
no ghost, no board line) three waves earlier; this task completes it. What each remaining step waits
for: todo MP-RACE6-SECOND-FORM.

- **Change:** operator, tag `race`. A creates (a test game, R1-23), quicksaves, flies the
  campaign's first flight shape: the stock Jumping Flea launched from the VAB with `GoToEditor` /
  `LaunchFromEditor` and the `science_bench_recover` mission (CS-1 / CS-3; the Flea resolves from
  the KSP root `Ships/`, `TestCommandEditorRoute.cs:214-238`, so a save created by `RaceSetup`
  needs no pad craft, which the B1 pad hop would); commits, exports. B joins (`as=`), syncs: A's
  ghost launches from site 0 (`ListHandles kind=rivals`), A's board row is present and A holds it
  (a test game, so A's flight scores; `ListHandles kind=board`), B's ledger untouched (`RunTests
  LedgerGroundTruth`). Then A loads the pre-flight quicksave and exports: R3E-22's message "1
  shared flight left the game" is logged once on A's side (`[RaceSync] Message posted:`); B syncs:
  the ghost and the row are gone. (Since R3E-17 a loaded save takes a flight back only once the player
  has done something in it, so A upgrades a building between the load and the export: T-39.) Then A opens a Mission Rewatch of that flight and issues
  `RaceCommand action=sync`: nothing is shared or imported while it runs and the log names the
  reason (R1-25); after leaving it, the next sync works and the share number has not gone back.
  Design 11's first and third lanes in one spec, per "reuse a host's flight". From R4-04 on, its
  `logContract` pins `[RaceBoard] Board computed` after each of B's syncs (R4-04's line, OV-07).
  Each "logged once" or "not logged" check has a source-sync cell for its literal.
- **Proof:** lane; `raceParse` gated leak scan, armed structure after two reading runs.
- **Registers:** catalog, D19 `two-saves`, `quickload-drop`, status.
- **Size:** M. **Depends on:** R1-10, R1-11, T-19, T-20, T-21, R3E-16, T-39; soft: R4-04 (the
  row assertion and the board line are added when it lands; the lane flies before it
  without them). **PC:** yes.
- **Risk:** medium; about 700 s, one of the longest RACE lanes; a quickload across a shared
  flight is exactly the case most likely to find a real defect.
- **As built (2026-12-24):** the lane stays short. The rewatch is a step of it; the other player's ghost, a
  held row with its points and the ledger check are held by RCB-1 and RCA-2, a row that changes hands by RACE-7
  (todo MP-RACE6-SECOND-FORM).

### T-29 In-game race context helper and the Space Center host lane RACE-9

Split on 2026-11-15 (both reviews): T-29 keeps the helper and the first host; the FLIGHT host
RACE-10 is T-35 and the TRACKSTATION host RACE-11 is T-36, so each host flies once its scene
has race categories instead of all three waiting for the last rival task. Moved earlier the
same day (ground-up rework): each host creates its own race and joins it at slot 1, as RACE-1
does, instead of joining a staged rival folder, so RACE-9 flies at wave 8 instead of 14 and
RACE-10 and RACE-11 at wave 9 instead of 15; the rival categories move their host onto a
staged race in their own pull requests (R3W-09, R3W-20).

- **Change:** `Source/Parsek/InGameTests/RaceTestContext.cs`: `RequireRace()` returns the
  loaded save's race scenario, or `InGameAssert.Skip`s with the required context named, and
  `RequireSession()` returns its race session. Both ask the save's own mark and not `RaceGate`, so
  a gate that misses a race fails a cell instead of skipping it. The accessors for the applied site
  and the rival store land with their first reader (R2's cells, R3W-05). One host lane per scene, each one `RunTests` with a
  comma list of the categories of the table in section 6 (A2; one scene per category,
  OV-09). This task adds the first:
  - **RACE-9-sc-batch**, SPACECENTER, 5 categories:
    `RaceMode,RaceSites,RaceExchange,SpaceRace,RaceLooks`.
  The other two hosts, for the record of all three:
  - **RACE-10-flight-batch** (T-35), FLIGHT, 4 categories:
    `RaceSitesFlight,RaceFacts,SpaceRaceFlight,RaceLooksFlight`.
  - **RACE-11-ts-batch** (T-36), TRACKSTATION, 3 categories: `RaceSitesTrackingStation`,
    `RaceFactsTrackingStation`, `RaceRivalIsolationTrackingStation`.
  The rival categories `RaceRivalLane`, `RaceRivalIsolation` and `RaceRivalLaneTrackingStation` need
  no race save and have hosts of their own, RACE-23 and RACE-24 (T-35's as-built note).
  Each host creates a race (`RaceSetup action=create`, a test game) and joins it as a second
  player (`action=join as=`), so it runs in a race save at slot 1 (the moved space center,
  the patches and the copies exist there once R2 lands), and the race categories run with
  `passed` above zero (a single-player batch would skip them all); RACE-10 enters FLIGHT with
  a vessel on the home pad. When a category needs rivals (R3W-09's `RaceRivalLane`, R3W-20's
  Tracking Station cells), that task's pull request moves its host onto a race staged from
  T-17's fixtures (T-48's overlay); R3W-05's pull request adds the rival-store accessor to
  `RaceTestContext`. RACE-10 and RACE-11 pin R1-07's `[TestBatch] kept Parsek/Race/` line (the
  batch revert keeps the race directory). RACE-9 cannot: at the Space Center a batch puts back
  `persistent.sfs` alone (`InGameTestRunner.ClassifyBatchIsolationMode`, `DiskOnly`) and never
  touches the `Parsek/` folder, so the line is not written there. These three are the hosts in a RACE save.
  RACE-20 (T-44) hosts `RaceFacts` and `RaceFactsTrackingStation` in a
  SINGLE-PLAYER save, one `RunTests` step per category and scene (the cells that need a race
  save skip there, the single-player halves run), so it pins those two too and is
  re-pinned with their race host. No other spec runs a batch of these categories: SITES-1
  runs no batch (OV-03), R5-13 is dropped (OV-06), and RACE-3 and the other RACE lanes run
  none. `RaceSitesStock` (SITES-2) and
  `RaceSitesEditor` (SITES-3) are R2's lanes' own categories, pinned by those lanes.
- Each host lists every category of its scene whose first test has landed when the host
  lands; a category whose first test lands later joins its host's comma list in that pull
  request, and after a host lands every new test in a category it hosts re-pins that host
  in its own pull request (section 6).
- **As built (2026-12-23; flown green with all twenty cells, `2026-12-23_1006`).** RACE-9 hosts all five categories: `RaceMode` 9 (R1-21 brought one, R1-20 two),
  `RaceSites` 4, `RaceExchange` 3, `SpaceRace` 2, `RaceLooks` 2, `multi:5` 20, 19 passed
  and 1 skipped (`SharedFilesAreDerivedInSteps`, which needs a committed flight this save has not).
  Every split is pinned whole, and the own line of each of the 19 is required too. xUnit `Race9LaneLogTests` matches every pattern before a flight.
- **To join RACE-9, a pull request edits:** the lane's `RunTests` list and its `runtests start`
  line with `multi=`; the category's `BATCH_COMPLETE` line and the aggregate's; the cell's own
  line; the row in `MultiCategoryBatchWiringGroupTests.GROUP`; `Race9LaneLogTests` (its list, its
  tallies, the new line); the category's row in the inventory; the regenerated
  `flight-profiles.md`. A cell in a category it already hosts moves that total and the aggregate's.
- **Proof:** the lane; pinned through `INTERIM_PIN_IDS` until its first flight, then whole.
- **Registers:** `MultiCategoryBatchWiringGroupTests.GROUP` (test_hlib.py:7807), catalog,
  autotest-status, D19 `ingame`.
- **Size:** M. **Depends on:** T-03, R1-10, R1-11; soft: T-17,
  T-19, R2-03, R2-05, R5-11, R3W-05 (the rival-store accessor) and the first test of each
  other Space Center category (R1-03, R2-11, R3E-01, R3E-24, R4-02 (the ladder-against-stock
  cell of `SpaceRace`), R4-13: each joins RACE-9 when it lands). **PC:** yes.
- **Risk:** medium; every later test in a pinned category reds the pin until the spec is
  re-pinned in the same PR (cost in section 6).

### T-30 `ListHandles kind=board`

Lands in R4-04's pull request (2026-12-22): the read lands with the board it reads.

- **Change:** one line per milestone row: ladder id, holder(s), date, points, marks
  (unverified, tool-marked, blocked by no retakes), and a summary line with totals and the
  race's `testGame` flag (R1-23). T-40 extends the marks to every mark the board can carry.
- **Proof:** formatter tests, hlib.
- **Registers:** seam doc, hlib.
- **Size:** S. **Depends on:** R4-04, R1-23. **PC:** through T-32.
- **Risk:** low.

### T-31 "Same files, same board" (early half)

Split on 2026-11-15: this task keeps the base property on {T-16, T-18, R4-04}, so the
headless skeleton (MS-1c) closes at wave 8; the changed-file scenario and the keep rule
after the end date are T-37 (wave 12).

- **Change:** `Source/Parsek.Tests/Race/SameFilesSameBoardPropertyTests.cs`: a seeded
  hand-rolled generator (no new NuGet package) builds about 200 races with T-16, split over
  Theory cases so that none passes CI's 10 s per test (new classes also get a row in
  `scripts/test-shard-weights.txt`), and runs
  them through T-18 with random arrival orders, calendar settings and installed-body sets;
  every machine's board is byte-equal. Each scoring task that lands after it (R4-05, R4-06,
  R6-01, R6-02, R6-03, R6-12) extends this generator with its own rule's inputs in its own
  pull request, so the property covers the whole board as it grows.
- **Proof:** the tests; a failing seed prints its schedule. Anti-vacuity: over the seed set,
  a count of boards with more than one rival and more than zero marks, red when below a
  pinned floor. A mutation cell: a test-only board builder that depends on arrival order
  (it keeps the first standing seen for a row) must red the property.
- **Registers:** none.
- **Size:** M. **Depends on:** T-16, T-18, R4-04. **PC:** no.
- **Risk:** low.
- **As built** (2026-12-23, branch `mp/r6-07-final-board`): `Source/Parsek.Tests/SameFilesSameBoardPropertyTests.cs`,
  200 races in ten cases of about 5 s. It has the inputs of R4-05, R6-01, R6-02 and R6-03 from the start.
  - The files come from T-16's builder and are given to T-18's machines share by share. A PC whose
    save holds none of its flights shares nothing new itself, as a look at an older save does.
  - Every PC's present and final board are compared with the board worked out from the builder's
    standings, so they cannot all be wrong together. `CannotWatchHere` is left out: it is about this PC.
  - The shared folder is cleared by `KeepRule` before the end, and in half the races one PC looks only then.
  - Found by it: a PC that never had a rival's older standing marked his dates "history incomplete"
    under "no retakes", and with R3E-19's receipts it would have scored them otherwise than the rest.

### T-32 Lane RACE-7-holder-change-folder-update

- **Change:** operator, seam-only. Start in a race staged from `holder-gen1`; `sync`; board shows
  rival P1 as holder (rival standings carry no local tool mark, so they score); the
  `raceFolder replace from=holder-gen2` step; `sync`; board shows P2 holder and the
  holder-change message line is logged once. Its `logContract` takes the board lines
  (OV-07): `[RaceBoard] Board computed` after each sync (R4-04), `Holder changed:
  milestone=Kerbin/Orbit` once (R4-07), and `[RaceSync] Message posted:` once (R3E-22's
  driver site posts it from `SyncResult.Messages` and logs that line, OV-38).
- **Proof:** lane; `ListHandles kind=board`.
- **Registers:** catalog, D19 `holder-change`, status.
- **Size:** S. **Depends on:** T-17, T-19, T-30, T-06, R4-07. **PC:** yes.
- **Risk:** low.
- **As built (2026-12-24, not flown):** the lane's own player is Ada, who starts over in the race, because a
  message is posted only for a first that is or was the player's own (design 7.13): a third player would
  see the board change and no message. A new save takes nothing back until something is done in it, so
  Ada holds the row until Bela's newer share comes, and the lane writes no standing.
  - `RaceCommand action=sync` only waits. A scene looks at the shared folder as it begins and then once a
    minute, so after the folder step the lane presses "Sync now" (`UiAction op=setup setupFrom=settingsSync`).
    The dry play found this: without the press the wait ends before Bela's share is seen.
  - Then a second press with nothing new, and still one message and one `Holder changed:`.
  - Dry-checked by `Race7LaneLogTests`, on the stage of RACE-2 to RACE-4 (`RaceLaneStage`).

### T-33 Lane RACE-12-flown-rival-campaign (harvest by T-59)

Made smaller on 2026-11-15: the harvest tool is T-59's flag on the existing
`harvest_bdock_station.py`, not a new tool, and the flight is a measured campaign stage, not
the B2 shape (B2 has 1 PASS in 11 index rows and needs a pad craft a created race save lacks).

- **Change:** operator lane: a race overlay (T-48) on `cs-career-mc1` at slot 0; the CS-4
  orbit-and-return stage (`b4_reentry_career`, 3 of 3 PASS, p50 860 s) on day 3; commit,
  export. The player folder is harvested with T-59's `--race-folder` flag into
  `harness/fixtures/race/flown-<name>/`. In a test game its flights score, so the fixture
  serves import, ghosts and the board. When T-53 has landed, its RCA-1 is this flight and
  this lane is a spec on the same generator output.
- **Built (2026-12-24):** the folder is RCA-1's (`flown-orbit`, run `2026-12-24_0054`), so no flight of
  its own was needed, and the lane is the other half: a third player joins that race and has Ana's
  ship in his own game from its climb to its recovery, seam-only. The structure facets
  are declared and report-only. `Race12LaneLogTests` holds the lane's patterns to the game's own join,
  import and flight data. Green on its first flight, `2026-12-24_0232` (200 s).
- **Proof:** the lane; T-59's cells.
- **Registers:** catalog, fixtures README, status.
- **Size:** S. **Depends on:** R1-10, T-21, R3E-16, T-59. **PC:** yes.
- **Risk:** low.

### T-34 Lane RACE-13-paired-copies (optional; a spec on T-54)

Made smaller on 2026-11-15: the pairing machinery is T-54's; this task is its first race spec
(corrected 2026-11-17: T-54 shipped its own plumbing pair, PAIR-1a / PAIR-1b, as the first
paired spec). It needs the whole machine (two copies under the parallel runner, no lease live),
so it is flown last, and only in such a window (2026-12-22).

- **Change:** operator lane, a `[pair]` of two specs (roles A and B) on two `stock-tree` slot
  copies sharing `automation/rs/<run>/<group>/` (T-54): both start in race overlays of one
  race (T-48), both export and sync for a few cycles with a `barrier` step before each sync;
  after a final barrier and sync, assert both boards equal (`ListHandles kind=board`) and the
  folder well-formed (T-21's facets). Order of arrival is free; only invariants are asserted.
- **Proof:** the lane.
- **Registers:** as any lane.
- **Size:** S. **Depends on:** T-54, T-21, T-30. Optional (question 3, assumed (a)).
  **PC:** yes (two slots).
- **Risk:** medium; it is the only proof of two live writers short of two PCs.
- **As built (2026-12-24, branch `mp/t-34-paired-copies`; both halves green on their first flight that day),** where it differs from the above:
  - Ana's half creates the race and Bob's joins it, instead of two race overlays: with the seats taken in the game the
    lane also has a join while the other player's game runs, and needs no new fixture.
  - Each has a real flight to share, RACE-6's, and not a standing alone. The barrier `flown` holds both in the flight
    scene, so both copies of it go out in the same seconds. Then one poll takes the other's in and one finds nothing.
  - Each half pins both dates in its own board row; that the two rows are equal is compared by eye,
    because a lane reads its own log only. The dry check compares them; so did the first flight.
  - `Race13LaneLogTests` has one game, so it plays the halves by turns between the barriers. Real concurrency is what
    the flight is for: Bob's copy ran from 07:57:19.343 to :21.859 and Ana's from :21.556 to :21.664, local time.

### T-35 Lane RACE-10-flight-batch (the FLIGHT host)

- **Change:** the FLIGHT host of T-29's table: one spec, RACE-10-flight-batch, that creates
  and joins its own race at slot 1 as RACE-9 does (R3W-09's pull request moves it onto a race
  staged from T-17's fixtures), enters FLIGHT with a
  vessel on the home pad and runs one `RunTests` over the FLIGHT race categories whose first
  test has landed (of `RaceSitesFlight`, `RaceFacts`, `RaceRivalLane`, `RaceRivalIsolation`,
  `SpaceRaceFlight`, `RaceLooksFlight`); a later category joins the comma list in the pull
  request of its first test.
- **Proof:** the lane; pinned through `INTERIM_PIN_IDS` until its first flight, then whole.
- **Registers:** `MultiCategoryBatchWiringGroupTests.GROUP`, catalog, autotest-status,
  D19 `ingame` (shared with RACE-9).
- **Size:** S. **Depends on:** T-29; soft: R3W-09 (moves it onto the staged race; its
  `RaceRivalLane` cells join then), R3W-30 (`RaceRivalIsolation` joins when it lands) and the
  first test of each other FLIGHT category (R2-09, R3E-08, R3E-13, R4-13, R5-09). **PC:** yes.
- **Risk:** medium, as T-29.
- **As built, the rival half (2026-12-23, branch `mp/t-35-rival-lanes`):** two lanes of their own,
  because the rival cells make their rivals from the loaded save or in the cell and need no race save,
  but do need a place the race save has not: a ghost has a mesh only within 50 km, so some cells want
  the player in orbit and some on the ground.
  - **RACE-23-rival-cells-pad:** `gloops-airshow-career` with `all-synthetic`, on the pad, one batch
    `RaceRivalLane,RaceRivalIsolation` (23 cells). A career, so the isolation cells compare records and
    contracts too; their lines must read `records=True contracts=True`.
  - **RACE-24-rival-cells-orbit:** `bdock-recorded`, the player's ship in orbit: `RaceRivalLane`, then
    the Tracking Station and `RaceRivalLaneTrackingStation` (T-36's rival half). Two batches in one
    boot, so it takes `batchVacuityOptOut` as RACE-20 does. A boot's tally keeps every cell it has run, so
    the second line reads 21, not 1.
  - Each cell writes one line after its last check and the lanes require those lines, so between them no
    cell can be skipped unseen. Both flew green on 2026-12-23.
- **As built, the race-save half (2026-12-23, branch `mp/t-26-rival-lanes`):** RACE-10-flight-batch, as planned: it creates
  and joins its own race and runs `SpaceRaceFlight`, `RaceFacts` and `RaceSitesFlight` on the player's own pad, then goes on
  to the Tracking Station (T-36). A step per category, since a lane with batches in two scenes may name only one category a
  step. `RaceLooksFlight` has no cell yet. Green on 2026-12-23, 13 of 13 cells.

### T-36 Lane RACE-11-ts-batch (the TRACKSTATION host)

- **Change:** the TRACKSTATION host of T-29's table: one spec, RACE-11-ts-batch, that creates
  and joins its own race at slot 1 as RACE-9 does (R3W-20's pull request moves it onto a
  staged race), enters the Tracking
  Station and runs one `RunTests` over the Tracking Station race categories whose first test
  has landed (`RaceSitesTrackingStation` from R2 and `RaceFactsTrackingStation` from R3E-13
  exist before it; `RaceRivalLaneTrackingStation` and `RaceRivalIsolationTrackingStation`
  join in the pull requests of their first tests).
- **Proof:** the lane; pinned through `INTERIM_PIN_IDS` until its first flight, then whole.
- **Registers:** `MultiCategoryBatchWiringGroupTests.GROUP`, catalog, autotest-status,
  D19 `ingame` (shared with RACE-9).
- **Size:** S. **Depends on:** T-29; soft: R2-11 and R3E-13 (their Tracking Station cells
  join in their own pull requests), R3W-20 (moves it onto the staged race) and R3W-30 (their
  categories join when they land). **PC:** yes.
- **Risk:** low; a short batch in one scene.
- **As built, the rival half (2026-12-23):** `RaceRivalLaneTrackingStation` runs at the end of RACE-24
  (T-35's as-built note).
- **As built, the race-save half (2026-12-23):** no lane RACE-11. `RaceSitesTrackingStation` and
  `RaceFactsTrackingStation` run at the end of RACE-10, on the ship it left on the pad, which saves a boot and a race.
  `RaceRivalIsolationTrackingStation` has no cell yet.

### T-37 The changed-file scenario and the keep rule after the end date (late half of T-31)

- **Change:** `Source/Parsek.Tests/Race/TwoMachineChangedFileTests.cs` on T-18's simulator
  and T-31's generator: the 11 scenario (machine 1 saw the real standing and keeps it;
  machine 2 applies the changed one and shows the receipt disagreement; after the writer's
  heal (R3E-20) both boards agree), plus the keep rule after the end date (R3E-21, R6-03). And the
  case where the two machines hold the same files and only their past differs (R3E-19): a payload
  file is bad for a while, only machine 1 polls in that time and withdraws the standing, the
  writer's game repairs the file, then both sync: both boards are equal and no mark is left. The same
  with the bad file in the middle of the chain.
- **Proof:** the tests; a failing seed prints its schedule; a mutation cell (a test-only
  witness that forgets the first receipt) must red the disagreement cell, and one whose refusals
  never end must red the repaired-file case.
- **Registers:** none.
- **Size:** S. **Depends on:** T-31, R3E-19, R3E-20, R6-03. **PC:** no.
- **Risk:** low.
- **As built** (branch `mp/t-37-late-changes`), where the text above is wrong or says less:
  - **Three players, not two.** Ana owns the folder, Ben saw the real standing, Cy comes late. The receipt that Cy's game
    disagrees with has to be a third player's, and it is also what lets Cy's game take the real standing when it is back.
  - **Builder files, the real exchange.** The standings come from `RaceFolderBuilder`, and the player's own game
    (`RaceSimMachine`) sends them and puts them back. Such a save has none of the flights, so its game prunes nothing: the
    test deletes by `KeepRule` itself, and when a game deletes stays with `RaceSyncPruneTests`.
  - **Every player shares before the first look.** A game that has shared nothing shares an empty standing 1 at its first look.
  - **The mutations** are planted in the files of Ben's PC between two looks (`witness.cfg`, the kept standings), not in
    production code: one forgets what was seen, one gives every refusal a file proof that no file has.
  - **The bad file** is drawn: a trajectory, a ghost or a tree file of the newest flight; the same with one or two more
    shares while it is bad; or an older standing itself.
  - **After the end:** 23 shares, of which only the first reaches anything. A standing in which a date first was is kept,
    so a player who reaches something in each keeps them all. The last share before the end reaches nothing and its flight goes on
    afterwards: otherwise other clauses of `KeepRule` keep it and its files too, and nothing is proven.
  - **Found, not fixed:** without anybody's receipt, a game whose first look finds an edited last standing before the end
    keeps another final board than the others (todo MP-WITNESS, known limits).

### T-38 `raceParse` verifier row with the gated leak scan (early half of T-21)

- **Change:** the `raceParse` verifier row in `run.py` with spec block `[expectations.race]`,
  running T-05's leak scan over every race lane's produced save, gated from the first lane
  (`PARSEK-FAIL(race-isolation)`; armed per spec, see "As built"); the structure facets
  join it later (T-21). A
  `mutation_check.py` mutator, `race-leak`, plants a rival id in a sidecar of an archived race
  run's save (through `mutsave`) and must turn the verdict red.
  - As built (2026-11-16, corrected here): "gated" is the saveParse discipline, not an
    always-on gate. The row runs for every spec with `[fixture.race]` (no row, flag or log
    line otherwise) and reports by default; `[expectations.race] gating = true` (its only
    key; the block needs `[fixture.race]`, and an unarmed race lane validates with a
    warning) arms it, and the armed set is pinned by `RACEPARSE_ARMED_SPECS` in
    `test_hlib.py`. "From the first lane" holds because no reading run is owed (a rival
    id in the own save is never legitimate): each race lane arms the scan in its own
    pull request and names itself there. The row reads `results/<runId>_race/` and the
    run save plus each T-04 `snapshotSaves` save from the post-quit copy, never the live
    instance, and scans each save for the ids of every player other than the save's own,
    read from its race mark (`SCENARIO` `ParsekRaceScenario`, key `playerId`, R1-03; no
    mark means every player is a rival; R1-03's pull request owes the source-sync cell for
    those two literals). Armed, a leak reds `PARSEK-FAIL(race-isolation)`, checked first
    among the verifier reds (the cause the analyzer, expectation and ledger rows would see
    a symptom of), and a scan that proves nothing (unreadable snapshot or save, unknown own
    player, a save with no rival id) is the terminal `INVALID(race-parse)`, checked after
    every red including `snapshot-save-missing`, so it only replaces a PASS. The mutator is
    `mutation_check.py --race-only` (`mutsave.mutate_race_leak`); it appends the rival id
    to a sidecar of each archived save and asks `hlib.classify_verdict` for the red.
  - Extended (2026-12-23): the row also reads the SHARED FOLDER for what must never cross
    (design 4.3, 6.1, 6.3, 7.12). `harness/lib/racefolder.py` `scan_folder` goes by lists of
    the files, nodes and keys the exporter may write, unpacks trajectories and ghost
    snapshots, and holds every value against the lane's saves (kerbals, save names,
    uncommitted flights) and the PC's account and computer name. Armed by the same key,
    `PARSEK-FAIL(race-folder-leak)`, checked right after `race-isolation`. The classes, and
    what the scan cannot see, are in `harness/README.md` "The raceParse row". A pull request
    that shares a new key names it in `racefolder.py` (`WriterSourceSyncTests` reds until
    then); `MILESTONES`, `DISCLOSURE`'s two lists (R3E-11, R3E-15) and `.parsek-part`
    (R3E-16) are in it already. Until R3E-16 a lane's folder holds `race.cfg` and
    `player.cfg` alone, so the standing and payload rules have only the golden folders and
    T-16's builder behind them.
  - Corrected after review (2026-12-23): only what the build under test wrote is held to the
    lists. A sync program's files and conflict copies do not red by name; a leftover is judged
    as the file it would have become; a torn standing is T-21's; the harness's own edit
    comment is taken off; a rival's newer keys and formats are notes (`unjudged`, `unread`);
    a mission that was committed and is `isActive` again after a quickload does not red; a
    folder without the standing that a save says it shared is an error; and no finding
    prints the value it found.
  - Lanes: every spec with `[fixture.race]` has the extended row. Armed: RACE-1, RACE-9.
    Report-only: SITES-1 (arms at its next flight), SITES-3 (removes the first race's files,
    so that race's save has no rival to look for), RACE-19 (spoils its save's race section)
    and PAIR-1a / PAIR-1b (their folder holds no race). RACE-0, RACE-20, RACE-21 and RACE-22
    have no race folder and no row. Every later race lane arms from its first flight.
- **Proof:** a `_fake_ksp` smoke cell with a planted rival id in the produced save (red) and
  one without (green); the mutator's own cell; a cell that `race-isolation` is in hlib's
  verdict table. As built: `RaceParseRowTests` (test_raceparse), `RaceParseRowSpecTests`
  (test_hlib), `RaceParseRowSmokeTests` (test_run_smoke), `RaceLeakMutatorTests`
  (test_mutsave); for the folder half `test_racefolder` (each leak class planted alone, the
  golden folders clean, the save's own files not, the C# key lists).
- **Registers:** `harness/README.md` verifier list; `design-autotest-harness-core.md`
  verdict subkinds; `mutation_check.py`'s mutator list.
- **Size:** S. **Depends on:** T-03, T-05. **PC:** no.
- **Risk:** low; a scan that never reds is the risk, and the planted cell and the mutator
  are its proof.

### T-39 Lane RACE-6, first form: two saves exchange through the seam only

- **Change:** the first form of `RACE-6-two-saves-in-turn` (T-28 completes the same spec):
  save A is created (`RaceSetup action=create`, a test game), launches the Flea from the VAB
  and recovers it through the seam, commits and exports (R3E-04's and R3E-16's export lines,
  `RaceCommand status` shows the last export); A quicksaves before the flight. Save B joins
  (`as=`) and imports at Space Center entry (R3E-17's tick, R3E-18's import line;
  `RaceCommand status` shows A's latest seq). A loads the quicksave and exports: R3E-22's
  "1 shared flight left the game" is logged once (`[RaceSync] Message posted:`); B syncs and
  A's recording is gone from B's import. No ghost and no board line: those join with T-28.
- **Proof:** the lane; T-38's leak scan gated; a source-sync cell for each log literal the
  lane pins.
- **Registers:** catalog, D19 `two-saves`, status, tag `race`.
- **Size:** M. **Depends on:** R3E-17, R3E-18, T-03, T-04, T-38, R1-11. **PC:** yes.
- **Risk:** medium; it is the first lane in which a real exporter feeds a real importer, so
  it is where the exchange's first defects show.
- **As built (2026-12-23, branch `mp/t-28-race-6`, never flown),** where it differs from the above:
  - The flight is not flown: a Flea recorded for 3 s on the pad, put into orbit by `CheatTeleport
    op=orbit-direct` and committed there, so no kRPC and about 115 to 145 s. Stock pays the first orbit, and the
    row goes to both boards; the teleport's mark keeps it from scoring, so it has no holder.
  - After the load of the save from before the flight there are two steps, because R3E-17 holds a
    withdrawal until the player does something: a sync that must change nothing (`reason=withdrawal`), then
    a Tracking Station upgrade and the sync that takes the flight out. The race is created with stock's Easy
    funds, which pay for it.
  - `RaceCommand action=sync` prints the share numbers, so no `status` step. `kind=board` is read for the
    players, their share numbers and the row, which must be gone after the withdrawal.
  - `Race6LaneLogTests` plays the lane on real files through the real exporter, transport and importer.

### T-40 Lane RACE-14-scoring-marks; `kind=board` and `RaceCommand status` show every mark

- **Change:**
  - `ListHandles kind=board` (T-30) prints every mark the board can carry: uncounted parts
    and changed part values (R6-12), save marks (R3E-09), not scoring (R1-20), seen first
    (R6-02), history incomplete, after the end and arrived late (R6-03), cannot be watched,
    not checked here, tool-marked and debug-completed (R6-01). `RaceCommand status` adds the
    content-check state, the not-scoring state and the save marks.
  - T-17's writer gains the folders `rival-uncounted-part`, `rival-save-marked`,
    `rival-not-scoring` and `rival-tool-marked-normal-game` (a normal game, `testGame =
    False`, so its tool mark zeroes the row); `noretakes-seen-first` and `enddate-between`
    exist already.
  - Lane `RACE-14-scoring-marks`, operator, seam-only: start in each folder's race (overlay,
    T-48), `sync`, assert each row's mark and points with `kind=board`, and R6-07's header
    marks through `UiAction op=state` on the Space Race window.
- **Proof:** formatter tests of every mark; the lane.
- **Registers:** seam doc, hlib, catalog, D19 `scoring-marks`, status, fixtures README.
- **Size:** M. **Depends on:** T-17, T-19, T-30, R6-12, R6-02, R6-03. **PC:** yes.
- **Risk:** low.
- **As built (2026-12-24, branch `mp/t-40-scoring-marks`), what changed from the plan:**
  - `ListHandles kind=board` had every mark already (R6-01, R6-02, R6-03, R6-04, R6-12 each added its own);
    T-40 pins the three that no case read (`parts`, `save-mark`, `arrived-late`).
  - `RaceCommand status` ends with `content`, `notScoring`, `saveMark` and `debugCompleted`, worked out
    from the game as it is, by the code that writes them into a share.
  - One folder, `scoring-marks`, and not four: a race that is over, where Ada, Bela and Cora carry
    every mark between them. One new game reads them all.
  - The window's header is read through `op=state window=spacerace key=racePlayers`, read only.
  - Two marks cannot come up in a flight on stock: `cannot-watch-here` needs a body this install does
    not have, and `not-checked-here` a rival whose standing in effect is of a newer race format,
    which the import never puts in effect (it keeps the last one it can read). Both are xUnit cases.
    The parts check against this install's table needs a content table in the folder, and the test ships
    use an old probe core that `race-content-1` does not have; that half is `RaceSyncImportTests`.
  - Dry-checked by `Race14LaneLogTests`.

### T-41 Lane RACE-15-content-check-launch-warning (stock-tree)

- **Change:** lane `RACE-15-content-check-launch-warning` on `stock-tree`: a race sandbox laid
  over `fresh-sandbox` (T-48) loads without a question, the stock Jumping Flea with a MechJeb2
  part on it (`Uncounted Flea`) takes off, and R1-22's message comes once, as it leaves the pad,
  and names that part alone.
- **As built (2026-12-23), what changed from the plan:** `stock-tree` and not `stock-minimal`:
  SITES-2 already proves the question about the install, and only where nothing differs does the
  lane show that the other parts of the craft count. The warning is a screen message and not a
  dialog, so its log line is pinned and a picture is taken. `RaceCommand` has no `sync` and its
  `status` names neither differences nor parts yet: committing and sharing that flight, and a dock
  that brings such a part, are left for the lane of T-19 or later.
- **Proof:** the lane; xUnit `RefusedLoadLaneLogTests` plays its load and its launch through the
  code that writes the lines and matches every pattern.
- **Registers:** catalog, D19 `content-check`, status, tag `race`.
- **Size:** S. **Depends on:** R1-20, R1-22, T-48, and the first content table (R1-19) in the
  build. **PC:** yes.
- **Risk:** low.

### T-42 The refused-load lanes RACE-16, RACE-17

- **Change:**
  - Both lanes lay the race overlay `career-no-unscored` (T-48, seat 1) over `fresh-career`.
  - Lane `RACE-16-refused-load-modded-kerbin` on `modded-rescale` (a Kerbin 2.5 times as large; on
    `modded-compat` for its Kopernicus until R7-17): load
    the save; R2-02's refusal (`kerbin-changed radius:1500000`) is logged, no gate opens
    and the race's part of the save is not changed (design edge 24; the harness step
    `raceSave op=unchanged`).
  - Lane `RACE-17-unscored-off-at-load` on `stock-minimal`: load a race save whose creator
    turned "allow play without scoring" off; the load is refused with R1-20's reason (edge
    32).
    Changed 2026-12-24 (R1-28): the reason names this install's two gameplay mods (`mods-not-allowed`).
  - Optional cell `RACE-18-older-build-keeps-mark`: after `provision.py --parsek-dll` with
    an older build, the race save loads inert and keeps its mark (edge 22). It is flown only
    by hand, because a lane cannot provision. Since R7-11 only for a save without the lock.
- **As built (2026-12-23), what changed from the plan:** the plan harvested two saves of RACE-1.
  They would not serve RACE-17 (RACE-1's race allows play without scoring), and one flown before
  the first content table names none. Neither race can be made on the lane's own install, which
  refuses to create it. So T-48's writer makes the save, and nothing is harvested. RACE-18 is
  not built.
- **Untouched** means the race's mark and every file under `Parsek/`. Stock writes `persistent.sfs`
  itself, in its Load button, before Parsek is asked (decompiled
  `MainMenu.OnLoadDialogPipelineFinished`), so the file's other lines are not compared.
- **Proof:** the lanes; xUnit `RefusedLoadLaneLogTests`; the `raceSave` cells of
  `test_raceoverlay.py`.
- **Registers:** harness README, catalog, D19 `refused-load`, status.
- **Size:** M. **Depends on:** T-48, R2-02, R1-20; RACE-17 also on the first content table (R1-19)
  in the build. **PC:** yes.
- **Risk:** low.

### T-43 Lane RACE-19-setup-screens: setup screens through the seam

- **Change:** UiAction coverage of R1's screens: the Singleplayer / Multiplayer window that Start
  New opens (R1-14; `UiAction op=raise` calls the method `ParsekRaceMenu` puts on the button, not a
  second way to open the window, `op=state` from a MAINMENU seam step, and Singleplayer reaching
  stock's own career type dialog), the setup dialog's Create and Join pages (`op=dialog` and
  `op=state` per page, field values read back; Next, Back and Cancel; the main menu lock gone after
  every way out), the Continue page (R1-26: three saves listed, one good, one whose race folder was
  removed and one with a link this build cannot read; the good one opened through stock's load
  path, the second opened offline, the third greyed with its reason), the Settings Multiplayer
  section (`op=state` keys); gallery mock states for the setup dialog (`UI/Gallery/` builders
  through the real `RaceSetupForm`). Lane `RACE-19-setup-screens`, operator, seam-only, walks them
  and creates one race through the dialog path, which must not carry `testGame` (R1-23).
- **Proof:** `TestCommandUiAction` token cells; `GuiCensusSeamVerbTests` mirror; the lane.
  The keyboard feel stays on the owner list. The step that shows the content warning (R1-20's
  dialog) joins the lane in R1-20's pull request, so the lane does not wait for that task.
- **Registers:** seam doc, hlib UiAction tables, catalog, D19 `setup-ui`, status.
- **As built** (2026-12-23, branch `mp/t-43-setup-screens-lane`), where it differs from the above:
  - One op, `UiAction op=setup`, in place of `raise` + `dialog` + `state` per page: those three need a
    loaded game and a table row per control. It finds a page by its name and a control by its text, so
    a row that a later task adds moves no step. `open` presses the button itself, not Parsek's method.
  - Every step that names its page (`setupThen=`) checks the input locks, not only the ways out.
  - `ExitToMainMenu` also leaves the Space Center: a lane starts with `LoadGame`, because a command
    that waits for the main menu of a booting game times out.
  - The two spoiled saves are made in the lane by a harness step (`raceSave`), so no fixture holds a
    race. The second save loses `race.cfg` and `local.cfg` and keeps the player's own join record:
    without that Settings cannot take a folder again (todo MP-SETUP-SCREENS-LANE).
  - No gallery states: the gallery feeds IMGUI windows, and the setup pages are stock popups its
    recorder does not see. RACE-21 photographs them.
  - Rows added later (play without scoring, the content warning) add a step or a text here in their
    own pull requests.
- **Size:** M. **Depends on:** R1-15, R1-17, R1-18, R1-26. **PC:** yes.
- **Risk:** medium; a stock `PopupDialog` at the main menu is new to the seam.

### T-44 Single-player negative contract and lane RACE-20-single-player-hosts

- **Change:**
  - A lane-health rule: no line with a race log tag (`[Race`, read from
    `scripts/arch/log_tags.json` by module) appears in any lane without the tag `race`, with ONE
    exception: the gate's idle line, `[Race] Gate: not a race save reason=no-mark`, once per scene,
    is what a single-player save prints. A planted-red cell (a fake run log with one race line under
    a non-race lane) must red it.
  - Lane `RACE-20-single-player-hosts`, operator, on a single-player save: hosts the race
    categories that have single-player halves, one `RunTests` step per category in that
    category's scene (`batchVacuityOptOut = true` with its reason): `RaceFacts` in FLIGHT with a
    vessel on the home pad, as RACE-10 (R3E-08's and R3E-13's single-player cells, which
    start their own recording), `RaceFactsTrackingStation` in TRACKSTATION (R3E-13's).
    The cells that need a race save skip there with their stated reason; the single-player
    halves run. R5-11's log contract (no `[RaceLooks]` line) is the lane's `logContract`,
    which is why the category `RaceLooks`, whose cells write such lines, is not hosted here.
    Each step joins the lane in the pull request of its category's first test. RACE-20 pins
    those two categories beside RACE-10 and RACE-11, so a cell added to one of
    them re-pins RACE-20's tally with its race host's.
- **Proof:** the rule's cells; the lane.
- **Registers:** `harness/README.md` lane health, catalog, status.
- **Size:** S. **Depends on:** R1-04, R1-06. **PC:** yes.
- **Risk:** low.
- **As built** (`b14627503`, #3448): the rule is `run_index.py race-leaks` (pure half
  `harness/lib/runindex.py`). RACE-20 is written on `b1-pad-craft` (stock-minimal, operator, tag
  `race`) and has never flown. It was written with no `RunTests` step, because none of its three
  categories existed. R3E-08 added `RaceFacts` (pinned `total=2`, the split loose until the first
  flight; no `batchVacuityOptOut`, since one batch can be pinned as usual); R3E-13 added two
  cells to it (`total=4`, 6 since R3E-09) and the `RaceFactsTrackingStation` step (`total=1`), so the lane now takes
  the opt-out and requires both batch lines in one pattern; R5-14 adds the last.

### T-45 Race lane plumbing: `race` tag, `parallel_runner --tag`, CI push on `multiplayer`

- **Change:** the tag convention (every race spec carries `race`; an hlib cell reds a spec
  whose id prefix, the part before the first `-`, is `RACE`, `SITES`, `RCA`, `RCB` or `RCI`
  without it, and a non-race spec with it; the whole prefix, so a `SITESCAN-1` is not a race
  lane: `hlib.race_tag_problem`, `test_hlib.RaceTagConventionTests`); `parallel_runner.py
  run --tag <t>` (the `run` subparser, `parallel_runner.py:1231-1247`, had no tag filter;
  `run.py --tag`, `run.py:6377`, matches through `hlib.select_scenarios`, which
  `parallel.resolve_selection` reuses; a tag no spec carries refuses like an unknown tier);
  the `push:` trigger for the `multiplayer` branch in `.github/workflows/tests.yml` (README
  rule 10; the metrics step and job keep their own `refs/heads/main` conditions).
- **Proof:** hlib and `parallel` cells; the CI run on the first push to the branch.
- **Registers:** `harness/README.md` parallel runs.
- **Size:** S. **Depends on:** the owner's go. **PC:** no.
- **Risk:** low.
- **As built:** #2643 (2026-11-16). Since 2026-12-23 the push run always uses GitHub's runners
  (`IS_BRANCH_PUSH` in `scripts/ci_pick_runner.py`), so it takes no PC runner from a pull request;
  what the run has cost and found so far is in `docs/dev/ci.md`.

### T-46 Sites tolerance comparator (`ListHandles kind=sites ... tolerance=`)

- **Change:** `ListHandles kind=sites expectSite=<slot> tolerance=<m>`: compares the live
  values with the site table row (R2-01) within the tolerance and prints one `ok` or
  `mismatch` per fact, so SITES-1 and SITES-2 compare with tolerances rather than by digest
  (`ListHandles` has only `expectDigest` today, `hlib.py:3029-3035`).
- **Proof:** formatter and boundary cells (at, just inside and just outside the tolerance);
  `ListHandlesSourceSyncTests` grows.
- **Registers:** seam doc, hlib.
- **Size:** S. **Depends on:** T-07, R2-01. **PC:** no.
- **Risk:** low.
- **As built** (2026-12-24): pure `TestCommandSitesCheck`. It compares five facts by distance in metres:
  the space center, the recovery point, the pad, the runway (from the nearest of its three levels' start
  spots) and the ground at the pad. SITES-1 asks for it in all twelve readings with 3 m; its own windows
  of 0.6 m stay, and so do SITES-2's, which compare stock Kerbin too. **PC:** SITES-1 once more, for the
  added arguments.
- **2026-12-30** (R7-17): the space center and the recovery point are held together to stock's place or to
  Kopernicus', which stands them on the middle of the KSC, 312 m further east (RACE-62's first flight).

### T-47 Rival fixture content for hosted cells

- **Change:** T-17's writer gains rival folders the hosted in-game cells need: a vintage EVA
  rival (R5-09), an unknown-part rival (R3W-21), a landed vessel and an orbit leftover, a
  look change at a later standing (edge 29), and a scale folder of 3 rivals x 200 flights
  (R3W-32). Each is written through T-16 and kept current by T-17's test.
  One folder is not made up but FLOWN, `flown-coast-and-quiet-end` (PC review F4): what main adds to
  a flight for its own ghosts reaches a rival only through the exported file, and the hand-made
  flights have neither shape. Two harvested saves (`harvest_bdock_station.py`, T-59) go through the
  production exporter: an ascent with an unrecorded coast between two pieces, as
  `MAPBR-1-rewatch-seam-bridge-later-piece` flies it, and a stage that lands under its parachutes,
  as `ASR-2-chute-stage-ends-landed` does (`quietEnd`). RACE-10's in-game cells
  `RaceRivalLane.RivalCoastIsBridged` (the rival's ghost is above the ground all through the hole, on
  the bridge the own ghost gets) and `RaceRivalLane.RivalStageEndsQuietly` (no explosion) play it.
  Until it has flown, coast bridges on a rival's flight are unproven in the game.
- **Proof:** T-17's currency test; each folder reads back through the production reader; the two
  in-game cells.
- **Registers:** fixtures README.
- **Size:** M. **Depends on:** T-16; soft: T-59 and R3W-09 (the flown folder and its two cells are a
  second pull request of this task, after both). **PC:** yes, for the flown folder.
- **Risk:** low; the scale folder is the largest committed fixture of the race work, so its
  size is checked when it is written.
- **As built** (branch `mp/t-47-coast-and-quiet-end`): the two in-game cells, with the flights made in the cell
  instead of a flown folder. That a coast without a record and `quietEnd` come through the exported file is held headless
  (`RivalFlightLoaderPayloadTests` over flown saves, `RivalFlightLoaderHeaderTests`, `RaceExportSourceTests`); what was open is what
  the game shows of them. No other folder is waited for: `RivalEvaGhostInRivalLook` (R5-09), the missing-part test of R3W-21,
  the leftover cells (R3W-11) and the cost cell (R3W-32) make their own rivals. Written when a lane needs it: the look
  change at a later standing (edge 29) and the scale folder.

### T-48 Race overlay at staging (`[fixture.raceOverlay]`)

- **Change:** `[fixture.raceOverlay] from = "fixtures/race-overlay/<name>" slot = N`.
  `run.py::stage_fixture` splices the overlay's `ParsekRaceScenario` node into the staged
  `persistent.sfs` and its `Parsek/Race/` files into the staged save, resolving the folder
  path to `${raceShared}`; the committed fixture is never touched (the `savepatch` rule:
  staged copy only). Overlays are written by an env-gated xUnit writer through the
  production writers (R1-03's `RaceLinkCodec.Write`, R1-10's manifest writers, R1-11's join
  plan) and are byte-gated like T-17. This writer is the second of the two test tools that
  may make a test game (R1-23): it sets `RaceCreateRequest.TestGame` through its `internal`
  setter (the test project is a friend assembly) and calls the same manifest write codec,
  so every overlay carries `testGame = True`; no player-reachable path writes one. Player A takes
  slot 0, the stock KSC where the campaign fixtures were flown, so no campaign pin moves.
  A save fixture harvested by T-59 already carries `sharedFolderPath = ${raceShared}` in
  `Parsek/Race/local.cfg` (no committed fixture holds a machine path), so the splice
  resolves that token the same way as the overlay's.
- **Proof:** hlib validator cells; `test_run_smoke` (spliced, snapshotted, the committed
  fixture byte-equal after the run); the overlay currency test.
- **Registers:** `harness/README.md` fixtures section; `fixtures/race-overlay/README.md`.
- **Size:** M. **Depends on:** T-03, R1-11, R1-12, R1-23 (the key and the writer parameter).
  **PC:** no (rides T-53).
- **Risk:** medium; it is a new patch class beside `savepatch`'s FLIGHTSTATE-only one, so
  its boundary (only the race node and `Parsek/Race/`) is argued and pinned by a cell.
- **As built, first half (2026-12-23):** the block, its validator and the staging step
  (`harness/lib/raceoverlay.py`, `run.stage_race_overlay`; `harness/README.md` "The race
  overlay"). One folder per race, one `slot<N>/` per seat, each with `race-scenario.cfg` and
  `Race/`.
- **As built, second half (2026-12-23, with T-41 and T-42):** xUnit `RaceOverlays` seats a player
  of T-17's folder builder through R1-12's start over (`RaceJoinPlan`), so mark, race file, join
  record and `local.cfg` are the mod's own bytes; `RaceOverlayTests` compares the committed files
  with a fresh write (`PARSEK_WRITE_RACE_FIXTURES=1` writes them). Overlays: `career-no-unscored`
  seat 1, `sandbox` seat 0. The twin overlays of `cs-career-mc1` came with T-50 (`cs-career`,
  seats 0 and 2).

### T-49 Campaign chain runner

- **Change:** `harness/tools/campaign_runner.py` over a pure `harness/lib/campaign.py`: flies
  a declared ladder of lanes in order; each lane's template is the previous lane's snapshot
  (a new `run.py --stage-from <dir>` flag, accepted only from the runner), harvested into an
  uncommitted chain under `results/campaign/<name>/`; it resumes from the last green stage and
  pipelines two chains on two slots through the parallel runner's dispatcher. It is also the
  single-player roadmap's CS-ALL runner and its stage-to-fixture promotion tool
  (`autotest-roadmap.md:6555`, `:6560-6562`): one task serves both programs. It needs no
  race code.
- **As built (2026-11-16):** the ladder is `harness/campaigns/cs-career.toml`, and not every
  edge chains yet. CS-0 -> CS-3 and CS-3 -> CS-3b are `fixture` edges (each stages its
  committed fixture, with the reason): CS-3 accepts contracts by the GUIDs of the committed
  New Game and CS-3b by a GUID offered during CS-3's committed flight, plus a hand-seeded
  applicant, so neither replays until T-58's accept-by-type selector and an applicant seed.
  The CS-3 to CS-4b replay therefore flies CS-3 as a gate and chains CS-3b -> CS-4 -> CS-4b.
  CS-4b's and CS-6b's pins on the predecessor's own Flea guid and UT were regexed so a chained
  stage can pass; CS-6b's exact count and science pins remain (todo CS-LADDER-CHAIN-PINS).
  The handover reads the run's produced-save snapshot, never the instance save, and
  `run.py --stage-from` is accepted only from a campaign runner that owns the flight: in a `--slot`
  child whose token the stage's handover marker carries, and, since T-60, in a `--lease` child of
  a campaign running under this worktree's copy lease (the token must match its live
  `.lease-runner.lock`). By hand it is refused. Contract: `harness/README.md` "Campaign chains".
- **Proof:** `test_campaign.py` (ladder parse, resume point, the two-chain pipeline schedule,
  refusal of `--stage-from` outside the runner, and a shell smoke of the real runner: the
  handover, a middle stage that fails, a resume, every snapshot overwritten mid-chain); one
  replay of the CS chain CS-3 to CS-4b (about 1413 s of p50) on the owner's PC:
  `cd harness && python tools/campaign_runner.py run --ladder cs-career --name cs-replay-1
  --from CS-3 --to CS-4b --slots 1`.
- **Registers:** `harness/README.md` (a "Campaign chains" section), status.
- **Size:** M. **Depends on:** the owner's go. **PC:** lanes (one CS chain replay).
- **Risk:** medium; it chains stages through snapshots, so a stage that leaves a bad save
  fails the next one; the resume point keeps a rerun short.

### T-50 Race campaign spec generator (RCA-k / RCB-k)

- **Change:** `harness/tools/build_race_campaign.py`: writes the `RCA-k` and `RCB-k` specs
  from the CS career specs and a schedule table (player, slot, `WarpToUT` before each launch,
  the race steps `RaceCommand action=sync` after load and after each commit, `ListHandles
  kind=rivals` and `kind=board`, the `[fixture.race]` and `[fixture.raceOverlay]` blocks),
  and later the RCI variants of T-55. The schedule table also names, per lane, the last
  step whose race assertions gate (T-53 gates `RCA-2` only to its sync head until T-56 and
  T-57 arm the rest). The output is regenerated and byte-gated
  (`test_race_campaign.py`) and the lane catalog regenerated with it. The schedule row that
  moves player B's overlay to slot 2 is added by whichever of R2-12 and this task lands
  second (normally this task; section 4b, stage S3).
- **Note (2026-12-22):** the count pins of CS-5, CS-6 and CS-6c moved with split rule versions 3
  and 4 since this was written; the generator reads the specs as they are and keeps no copy of a
  pin.
- **Proof:** `test_race_campaign.py` (each generated spec validates and equals the committed
  copy; a CS spec change reds until regenerated).
- **Registers:** `harness/README.md`, catalog.
- **Size:** M. **Depends on:** T-03, T-12, T-19, T-30, T-48. **PC:** no.
- **Risk:** low; specs are generated, never hand-copied.
- **As built (2026-12-23, branch `mp/t-50-campaign-generator`).** The table is
  `harness/campaigns/schedules/race-mun.toml`, the rules `harness/lib/racecampaign.py` (pure), the
  command `tools/build_race_campaign.py` (`--check` for a look). It writes T-53's three lanes and the
  ladder `campaigns/race-mun.toml`; `harness/README.md` "The race campaign". What the plan did not
  have, or had otherwise:
  - The folder did not pass from lane to lane: T-49's runner handed over the save alone. A stage now
    names the lane whose folder it starts from (`raceFrom`), the runner harvests that folder with
    T-59's own code, and `run.py --race-from` stages it for a lane whose spec says
    `sharedFolder = "handover"`. So RCB-1 and RCA-2 fly only through the runner.
  - The first lane cannot start from an empty folder: the overlay's race is not in it and the
    exchange has nothing to join. It starts from the committed folder `fixtures/race/campaign-start`,
    where both have joined and nobody has flown.
  - Twins do share something: the Flea flight in `cs-career-mc1`, with its recording and mission id. Both
    export it, so the leak scan read it as the rival's. It leaves out the flights of the fixture an
    overlay is laid over (`raceparse.host_flight_ids`).
  - `Mun/ReturnFromFlyBy` is no row of `standard-1`; section 4b's table
    no longer has it, and the generator refuses a schedule that names it. `Kerbin/ReturnFromOrbit` is one since R7-04, and
    RCA-1 and RCB-1 take it.
  - The gate column has two values, `synced` and `shared`: up to the board after the load, or the one
    after the flight as well. The structure facets are written report-only.
  - Player B is at seat 2 from the first lane (stage S3 with S1 and S2).
  - The board after the flight is read before the lane's ground truth, and one more exchange before
    the save keeps the quit from cutting a copy off.

### T-51 Board oracle and its mutation checks

In MS-10, not MS-1d (2026-12-22): T-57 is the first run that cannot be checked by eye.

- **Change:** `raceparse.board_oracle`: the expected holder per ladder row from each player's
  captured stock award lines (`hlib.MILESTONE_AWARD_LINE_RE`, `hlib.py:11289`) and a ladder
  mirror kept equal to R4-02's table by a source-sync cell, diffed against the `ListHandles
  kind=board` lines. It never reads a Parsek number (the ledger oracle's rule, `oracle.py`).
  Verifier row `raceBoardOracle`, report-only until armed after two reading runs; a
  `mutation_check.py` mutator plants a wrong holder and must red it.
- **Proof:** `test_raceparse.py` oracle cells; the mutator cell.
- **Registers:** `harness/README.md` verifier list; harness-core verdict subkinds.
- **Size:** M. **Depends on:** T-21, T-30, R4-02. **PC:** no.
- **Risk:** low; holders are exact only when rival dates for one row are a Kerbin day apart,
  which the schedule guarantees (section 4b).
- **As built (2026-12-24, branch `mp/t-51-board-oracle`).** `harness/lib/raceboard.py`, a file of its
  own beside `racestructure.py`; `harness/README.md` "The raceBoardOracle row". What the plan did not
  have:
  - A log has the awards of the player who flew in it and of nobody else. So each row lists what it
    knows, and T-49's runner hands that on with the shared folder (`awards` in `race-handover.json`),
    from the lane whose folder a stage starts from and from the one whose save it stages. A lane
    without the row leaves the next one without (`ERROR`, not a wrong board).
  - The award line has no date. The game's event line just before it has the clock at which stock
    fired, to a tenth of a second. The oracle compares those, so two players are told apart from two
    seconds on. The day of the schedule is what makes a holder known before the flight; two launches a
    day apart give dates a few seconds less than a day apart.
  - It judges the points of each row and each player's sum too, not the holder alone.
  - It does not know rewinds, no retakes, the end date or a tool's mark. T-56's lanes and an end-date
    lane do without it, or it learns the rule first. T-57's stages have it through the generator, which
    writes the block into every campaign lane.
  - Armed 2026-12-24 in the three campaign lanes, after `_0324` (RCA-1), `_0340` (RCB-1) and `_0356` (RCA-2)
    read two, four and five awards with four changes of hands and no mismatch.
  - `PARSEK-FAIL(race-board)` for a wrong board; no verdict of its own for one it cannot judge
    (`INVALID(race-parse)`).

### T-52 Real-ledger board, headless

Landed with R3E-11 (2026-12-23), whose table it proves; it needs no simulator.

- **As built:** the saves are read as a player's own model and through the real `RaceExportSource`, but
  not written by T-16's builder: their sidecars are older than the layout it shares. A fourth save is
  read too, `Fixtures/C1Career`, a long career with five once-ever rows that name no flight (none was
  being recorded at the time, none scores).
- **Change:** `Source/Parsek.Tests/Race/RealLedgerBoardTests.cs`: reads the campaign
  fixtures' ledgers (`cs-career-mun1`, `cs-career-mun4`, `C2CareerPostFix`, loaded through
  `FixtureCorpus`, the one way a test reads `harness/fixtures/saves`),
  builds R3E-11's `MilestoneTable` from each, writes standings through T-16 and computes the
  board with R4-04; a pure UT shift of one copy makes firsts trade. Pins the holder per row
  and the points. R3E-11's and R4-04's proofs name these cells (real milestone tables, not
  only synthetic rows).
- **Proof:** the tests.
- **Registers:** none.
- **Size:** S. **Depends on:** R3E-11, R4-04. **PC:** no.
- **Risk:** low.

### T-53 First change of hands: lanes RCA-1, RCB-1, RCA-2 (stages S1, S2)

- **Change:** the first flight of three lanes T-50 generates (no spec is hand-written here),
  on twin overlays of `cs-career-mc1` (A at slot 0, B at slot 2, T-48), flown in turn on
  one install: `RCA-1` (A flies CS-4 on day 3 and exports), `RCB-1` (B syncs, sees A's rows
  on the board, flies CS-4 on day 2, exports, and holds ReachedSpace and Kerbin/Orbit), `RCA-2`. `RCA-2` has one definition, T-57's (sync, then CS-4b
  and CS-5 on day 5): this task asserts on its sync head, R4-07's `Holder changed:` line
  once per row, and may end the lane's gating there; the rest of the lane flies, and its
  race assertions are armed when T-56 (MS-8) and T-57 (MS-10) need them, through T-50's
  schedule table (the column naming each lane's last gated step), so arming is a table edit
  and a regeneration, never a second spec. `RunTests LedgerGroundTruth` in each. From T-20
  on, `ListHandles kind=rivals` in flight shows the other's ghost (stage S2); before it the
  lanes fly without that step. The folder passes from lane to lane through T-59's harvest.
  The specs are there (T-50, 2026-12-23) with the ghost read in RCB-1: after its ground truth it
  warps to 400 s after A's launch and wants A's ship in the air. What is left is to fly them, on one
  leased copy of `stock-tree`: `python tools/campaign_runner.py run --lease --ladder race-mun --name
  <run>`; then the batch splits are pinned whole and the structure facets read.
- **As flown (2026-12-24, at 2a847a267):** all three green on their first flight, 932, 985 and 839 s.
  Bob reached space at UT 22141.06 and the orbit at 22219.65, Ana flew by the Mun at 104493.62; the last board
  reads Bob 2.00 points and Ana 1.00. Two ghosts of Ana's flight were over Bob's pad, no vessel, no
  collider, no antenna. Funds and science sufficed at site 2, so no extra hop.
- **Proof:** the lanes; T-38's leak scan gated; the board rows exact (section 4b) up to
  RCA-2's sync head.
- **Registers:** catalog, D19 `campaign`, status, tag `race`.
- **Size:** M. **Depends on:** T-48, T-59, T-60, T-19, T-30, R4-04, T-50 (generates the three
  specs); soft: T-20 (`kind=rivals` steps), R4-07 (the holder-change line). **PC:** yes
  (three lanes from the CS p50s: 860 + 860 + 1195 = 2915 s).
- **Risk:** medium; CS-4 is 3 of 3 PASS, but its funds and science margins were measured at
  site 0 and B flies first.

### T-54 Paired lanes in the parallel runner

- **Change:** a `[pair] group = "<id>" role = "A" | "B"` spec block; `parallel.decide_next`
  dispatches both or neither (two free slots of the profile and the memory floor for two
  copies); a shared folder `<umbrella>/automation/rs/<run>/<group>/` (inside the harness
  boundary, `harness/README.md:110-111`), wiped at dispatch under the runner's machine lock
  and passed to each child as a `run.py` argument, accepted by T-03's validator as
  `sharedFolder = "pair"`; a harness-side `{ harness = "barrier", args = { name, timeout } }`
  step on T-06's grammar, its files in `results/parallel/<run>/pairs/<group>/`, never in the
  shared folder; a partner that ends or times out reads `INVALID(partner-lost)` on the
  survivor, flake-exempt and listed apart from the machine refusals. No new lock.
- **Proof:** `parallel` and hlib cells (both-or-neither, barrier order, partner lost); one
  paired flight on the owner's PC (corrected 2026-11-17: the pair PAIR-1a / PAIR-1b below is
  its first spec, since T-34 waits on T-21 and T-30).
- **Registers:** `harness/README.md` parallel runs; harness-core verdict subkinds.
- **Size:** M. **Depends on:** T-03, T-06. **PC:** lanes (one pair).
- **Risk:** medium; pairing is new to the runner, and the second `stock-tree` copy needs
  `provision.py --profile stock-tree --copy 2` once.
- **As built (2026-11-17, branch `mp/t-54-paired-lanes`):** where the plan left a choice
  open, the rule taken is the one that can never report PASS for a pair whose partner did
  not run.
  - Selection: selecting a half adds its partner (`parallel.complete_pairs`); a broken pair
    (no partner, two of one role, a profile / tier / barrier / shared-folder mismatch) or an
    exclusive half refuses the whole selection (exit 2); a profile with fewer than two
    provisioned copies refuses the run (exit 2, naming `provision.py --copy 2`).
  - Every paired spec carries at least one barrier and `[retry] policy = "none"` (a retry
    would fly one half alone); barrier timeouts are 1..3600 s and under `budgetSeconds`;
    both halves name the same barriers in the same order (`hlib.validate_pair_block`,
    `hlib.pair_problems`).
  - Dispatch: the pair is one ordering unit (its longer half's p50, A then B) and reserves
    the dispatch while it waits for two free slots, so single lanes cannot starve it. With
    `slots` below 2 it never starts and the run ends red with lanes left unflown
    (`set-slots 2`, then `resume`). The memory guard charges both copies
    (`memory_holds(new_copies=2)`; with nothing running, the first half is free as any
    first lane is). A pair held by memory with nothing running does not reserve the
    dispatch: later lanes start, and when nothing else can start the run ends with the pair
    pending (see the second follow-up below).
  - Barrier files: `<name>.<role>.arrived` and `<role>.ended`, the latter written by run.py
    when its drive is over, when it skips a barrier or when a harness step fails, and by the
    runner as a backstop when a child exits. A partner's arrival wins over its ended marker.
  - Verdicts: `partner-lost` is terminal, not retried, flake-exempt and kept in its own tuple
    `hlib.PAIR_INVALID_SUBKINDS`. A paired lane flown without `--pair-dir` (a serial
    `run.py`) is refused pre-boot `INVALID(partner-lost)`. The runner's `parallel.pair_guard`
    rewrites a green half to `INVALID` (attempts=1, note `partner-lost: partner X left ...`)
    when its partner left no verdict (NO-REPORT, NOT-RUN or no line). `resume` re-flies both
    halves when either is unsettled, unless one already settled red (a finding is never
    re-flown away).
  - Children never wipe the shared folder (staging only checks it is exactly
    `<umbrella>/automation/rs/<run>/<group>/` with no link on the way); `${raceShared}` and
    the `results/<runId>_race/` snapshot resolve to it.
  - The first spec is a plumbing pair, not T-34: `PAIR-1a-shared-folder-handshake` (A) and
    `PAIR-1b-shared-folder-handshake` (B), operator, stock-minimal, `fresh-career`, no `race`
    tag (no Parsek race feature). A copies the committed `fixtures/race/pair-handshake` token
    into the shared folder, B appends to it (refused `INVALID(harness-step)` unless the
    folder really is shared), with barriers `placed` and `edited`. Never flown yet.
  - Tests: `harness/lib/test_pairs.py` (pure cells, run.py barrier steps over real folders,
    full no-game runner runs through `_fake_parallel_child.py`).
  - Follow-up (2026-11-17, the PC run and the review): the child folds the spec's group id
    with the same `os.path.normcase` as the paths (Windows lower-cased them and refused
    every upper-case group, PAIR-1 included); at each pair dispatch the runner writes a
    NOT-RUN `pair-dispatched` line for both halves before either starts, so a runner death
    between the two reports can never leave an earlier flight's PASS settling the pair; a
    half that gives a barrier up writes `<name>.<role>.gaveup`, which a late partner reads
    as lost even though the arrival file is still there; barrier names and group ids are
    refused when they differ only in case; the memory guard reads memory before a pair
    starts from idle, so its second copy is charged; `run.py --dry-run` prints a `[PAIR   ]`
    line. The linked-shared-folder refusal is tested with a symlink on Linux only; its
    Windows twin (a junction made with `mklink /J`, `test_a_junction_shared_folder_is_refused_at_staging`)
    is committed but has not yet been run (it skips off Windows).
  - Second follow-up (2026-11-17, review of the first): the idle memory read could hang the
    runner (a pair held by memory with nothing running reserved the dispatch forever and
    starved unpaired lanes); such a pair is now passed over, and when nothing else can start
    the run ends DONE with the pair pending and the memory arithmetic named. A
    pair-dispatched line counts as pending but neither as a verdict nor red, so a stop
    honoured by both halves reads STOPPED and `status` shows a flying half as running.
  - Third follow-up (2026-11-17, review of the second): the idle judgement read a memory
    value cached while the last lane still ran, so the run could end with the pair unflown,
    or pass it over after every finish and starve it. The runner now clears its memory
    cache at every reap, and the pass-over / DONE needs a reading taken at least
    `IDLE_SETTLE_SECONDS` (10 s) after the last finish; until then the pair keeps the
    dispatch, and the runner re-reads once the settle has passed (bounded). A reading older
    than the last start never admits another start.

### T-55 Race integration variants (lanes RCI-1 to RCI-9)

In MS-3, not MS-1d (2026-12-22): the variants say more once rivals live in the world (MS-2).

- **Change:** generated race variants (T-50) of single-player lanes that stress what
  multiplayer could disturb, each on a slot-0 overlay of its own host with a rival folder
  staged (B's harvested folder, or T-17's `rival-station`), the same pins, plus a gated leak
  scan, a `sync` after load and after each commit, and one extra race assertion (section
  4b). T-05's `save_equivalence` compares each variant's produced save with its
  single-player lane's snapshot under the pinned mask.
- **Proof:** the nine lanes (about 0.63 h: the ten-lane estimate of 2520 s at its 252 s
  average per lane, nine lanes = 2268 s; each first flight replaces it).
- **Registers:** catalog, D19 `integration`, status, tag `race`.
- **Size:** M. **Depends on:** T-48, T-50, T-21, T-19; soft: T-20. **PC:** yes.
- **Risk:** medium; the RW lanes are the most defect-dense single-player lanes, so a red here
  may be a single-player defect first; it is filed as such.
- **As built (2026-12-24; all green that night):** the table `campaigns/integration/rival-campaign.toml`, the rules
  `lib/raceintegration.py`, written by `tools/build_race_campaign.py`; `harness/README.md` "The race
  campaign" has the contract. Different from the plan:
  - The folder is a new one, `campaign-rival`: the campaign's Bob with three flights, one of them in the
    air at the dates the lanes fly (day 9). `rival-station` has another race's players.
  - No `save_equivalence` here. RACE-4 holds the whole-save equality; two runs of a lane that flies differ
    by the flight. What a rival may not move is the single-player lane's own pins, all kept.
  - The structure facets gained `supersededShared` (RCI-4) and `milestoneDates` (RCI-1 to RCI-3).
  - RCI-1: its achievement is no row of the ladder, so the standing's two dates are read, not the board.
  - RCI-2: the load is one of a save that holds the shared flights, so nothing leaves the game; what was
    shared must stay.
  - RCI-8 asks nothing of an exchange in the other save but silence, and the gate's three answers.
  - RCI-9 has no look (a scene draws the rivals it knows when it begins, and the lane's one flight begins
    before its first exchange) and no `unscoredConfirm`: its overlay names no parts table.

### T-56 Retake, no retakes, Re-Fly against a rival (stage S4)

- **Change:** hand-written lanes on twin overlays of `cs-career-mun1`: `RCA-3r` / `RCB-3r` (A takes
  Mun/Orbit on day 9; B on day 10 rewinds to a day-8 launch with `InvokeRewindToLaunch` and
  re-flies to orbit: B holds by the earlier date); `RCA-3n` / `RCB-3n` (the same moves in a
  `noRetakes = on` race: A holds, B's row is marked "seen first"); `RCB-3f` / `RCA-3f` (B opens a
  Re-Fly of the return stage after A's sync, `sync` during the session exports nothing
  (`exported=0`), merge, A sees the replacement). One more step in `RCB-3r` before its rewind: a
  debug-menu gain of funds on day 9.5 (the way `RW-28-cheat-rows-kept-on-rewind` makes one); after
  the rewind to day 8 the funds arrive again on day 9.5 and the save mark is still in B's next
  standing, dated 9.5 (R3E-09). The gain comes after the date the lane scores, so the holder
  assertions stand.
- **Proof:** the lanes; the board rows exact; T-51's oracle report-only once it exists (MS-10).
- **Registers:** catalog, D19 `retake`, `no-retakes`, `refly`, status, tag `race`.
- **Size:** M. **Depends on:** T-53, R6-02, R4-07, T-20. **PC:** yes.
- **Risk:** medium; the rewind and the Re-Fly are the paths most likely to find a defect.
- **As built (2026-12-24, branch `mp/t-56-retake-lanes`), what changed from the plan:**
  - Three single lanes and not six stages of the campaign: `RACE-25-retake-by-rewind`,
    `RACE-26-no-retakes-rewind` and `RACE-27-refly-seen-by-rival`. The rival's side of the first two is
    a committed folder, so only the player who goes back has to fly.
  - Around Kerbin and not around the Mun: the rows are ReachedSpace and Kerbin/Orbit, with RCB-1's ship and
    mission (16 minutes and not 30). The rewind, the dates and the rule are the same code for every row.
  - RACE-25 flies against `flown-orbit`, the folder RCA-1 left. Bob's clock is past Ana's orbit when he
    goes back. The funds of the debug menu are given after her orbit and not between, so the save's mark is
    read three times: before the rewind, after his orbit (kept, and not counting yet) and once the clock
    is past it again.
  - RACE-26 needs a folder of its own, `campaign-noretakes`: a race has one house rule for good, and a
    flight with the mark "test tools" cannot show "seen first" (only a date that scores is marked), so
    Ana's flight there is built and clean.
  - RACE-27 is seam-only, on CS Flea Probe's pad split: Ana's save, Cora's save (she joins in the lane),
    Ana's again and Cora's again. A Re-Fly is started from the flight scene, as the `InvokeRewind` verb wants.
    A share before the flight shows that the flight itself is shared, and the new structure facet
    `cutFlights` that the merge leaves of it only the part before the separation (`supersededShared`
    cannot see that).
  - Dry-checked by `RaceRetakeLaneLogTests`, with the exchange, the board and the driver's "re-fly" hold.

### T-57 Both careers to the Mun (stage S5)

- **Change:** the full generated ladders (T-50) flown by T-49's runner on two slots, in
  turn and pipelined (A to CS-7, B to CS-6c; section 4b): every stage syncs, every B stage
  runs T-51's board oracle (armed after two reading runs). From R6-03 on (soft), the race is
  set with an end date just after B's last stage and the last lane checks the final board. In turn
  it flies under a lease (T-60); the two-slot run needs the whole machine.
- **Proof:** the campaign run; the oracle armed.
- **Registers:** status; `harness/README.md` campaign chains.
- **Size:** S (the specs are generated). **Depends on:** T-49, T-50, T-51, T-56, R2-12;
  T-60; soft: R6-03 (the end-date step). **PC:** flight (about 2.24 h on two slots to RCA-5's end,
  then RCB-5; section 4b, "How the two run").
- **Risk:** medium; CS-7's landing is the flakiest stage (3 PASS, 35 INVALID in the index);
  only A flies it, with `[retry] once`.
- **As built (2026-12-24, flown and green the same day, ten of ten lanes):** seven rows of `campaigns/schedules/race-mun.toml`:
  RCB-2 (day 7), RCA-3 (9), RCB-3 (10), RCA-4 (13), RCB-4 (14), RCA-5 (17), and RCB-5, which does not
  fly (`flies = false`): one exchange, and Bob's board with all eight rows.
  - The recording count of a lane is the player's count before it plus what the CS stages add to their
    own hosts, since the day and the site may change how many pieces a flight gives.
  - The board oracle is armed in all of them from the start: it read the first three right, and a wrong
    board would go on into every later turn.
  - No end date: RACE-14 (T-40) has a game that ended and its final board. A campaign game that
    ends would need an overlay of its own, and no lane after that date.
  - It flew in turn under a lease, 3.2 hours. The last board has Ana with six rows and 13 points and Bob
    with two rows and 2. The two-slot run was not needed; it needs the whole machine.

### T-58 True new race from the seam and an accept-by-type selector (optional)

- **Change:** a stage 0 that creates a race with `RaceSetup action=create` (a test game) and
  harvests it like CS-0, plus a `KscAction accept-contract contract=offered:<type>` selector
  (owed by the single-player roadmap, row CS-3) and GUID-free pins in T-50's output, so a
  campaign can start from a race created by the seam rather than an overlay.
- **Proof:** the stage-0 lanes (`RCA-0`, `RCB-0`); selector cells.
- **Registers:** seam doc, hlib, catalog, status.
- **Size:** S. **Depends on:** T-50, R1-10, R1-11. Optional. **PC:** yes.
- **Risk:** low.

### T-59 Race harvest flag on `harvest_bdock_station.py`

- **Change:** `harvest_bdock_station.py --race-folder <results/<runId>_race> --race-name <n>`
  writes `harness/fixtures/race/<n>/` beside the save fixture, prunes the rebuildable
  `Parsek/Race/rivals/` caches from the harvested save (they would put rival `.prec.txt`
  files where `OptimizerTransferCohesionTests.cs:521-530` globs), and verifies the chain and
  payload with `raceparse` (T-21's facets when they exist). Its docstring already says a
  further forge reuses it rather than forking it. Replaces T-33's own tool. The harvested
  player folders are design 15.10's recorded opponents, R8's opponent source.
  As built (2026-11-16): the `Parsek/Race/rivals/` prune runs on every `--keep-parsek`
  harvest, with or without the flag (a race save harvested without it would otherwise put
  the cache under `fixtures/saves/`; the default mode already drops `Parsek/` whole). The
  folder is checked against its `_race.listing.txt` and the folder grammar
  (`raceparse.collect_rival_ids`); the chain is logged `unchecked` by
  `race_chain_facets` in the tool, the one place T-21's facets plug in (they do since
  2026-12-23: a broken chain is refused unless `--force`). Committing a race
  fixture regenerates the `TrajectoryCodecFixtureIdentityTests` manifest (its `.prec`
  payload sits under `harness/fixtures/`), and T-17's `fixtures/race/README.md` list
  when that lands. The same `--keep-parsek` harvest resets `Parsek/Race/local.cfg`'s
  `sharedFolderPath` (design 6.1) to `${raceShared}` (supervisor ruling 2026-11-16: no
  committed fixture carries a path from the PC that flew the lane) and refuses a local.cfg
  whose other values still look like an absolute path; T-48's overlay can substitute the
  token with the staged folder. It also drops `saveFolder` from that file (R3E-20), or a staged copy
  would read as the copy of a save that is still there and pause.
- **Proof:** cells of the flag (copy, prune, refuse a folder outside `results/`).
- **Registers:** `harness/README.md` fixtures section.
- **Size:** S. **Depends on:** T-03, T-05; soft: T-21 (chain facets). **PC:** no.
- **Risk:** low.

### T-60 Campaign ladders under a copy lease

New on 2026-12-22. `campaign_runner.py` (T-49) flies through the parallel runner, which takes the
machine lock and refuses while any session holds a copy lease. Leases are the normal way to fly
now, so the scripted careers would rarely start.

- **Change:** `campaign_runner.py run --lease` (and `resume --lease`): the ladder's lanes fly one
  after another on this worktree's leased copy, each as a `run.py --lease --stage-from <stage>`
  child, with the same handover, resume, stop and run folder as today. No machine lock is taken;
  the lease is renewed between lanes; a lease that ends or a copy whose DLL is no longer the
  lease's stops the ladder cleanly and a later `resume` goes on. Refused with one line: no live
  lease, a lane of another profile, an exclusive lane, half of a pair, `--slots` above 1. Paired
  lanes (T-54, T-34) and T-57's two-slot run keep needing the whole machine, and the README says
  so.
- **Proof:** `test_campaign.py` cells for each refusal, a lease lost between two lanes and the
  resume after it, over the fake KSP; one short range on a leased copy: CS-4b alone, or CS-4 to
  CS-4b.
- **Registers:** `harness/README.md` ("Copy leases", "Campaign chains"),
  `design-autotest-harness-core.md`, `autotest-status.md`.
- **Size:** S-M. **Depends on:** T-49, T-54 (both merged). **PC:** yes, one short range.
- **Risk:** medium; `run.py`, the lease library and the runner meet here, and a sibling session
  must never lose its copy to a campaign.
- **As built (2026-12-22, #3402, merged):** `run --lease` and `resume --lease` as above. The runner
  keeps the lease alive between and during lanes; one leased campaign per worktree, by
  `results/campaign/.lease-runner.lock`. A lease that ends, or a copy whose DLL is not the lease's,
  stops the ladder after the lane in hand with exit code 3, and `resume` goes on. Tests:
  `harness/lib/test_campaign_lease.py`. Flown on the owner's PC on 2026-12-22: run `cs-lease-1`,
  CS-4 to CS-4b on a leased copy, PASS.
- **Follow-ups from its review** (small, none blocks the merge):
  - A second leased campaign started in the same worktree writes its run folder and plan before it
    refuses; it should refuse first.
  - When a lane is retried after the lease was lost, the retry is recorded as INVALID, which reads as
    a bad flight; it should read as "stopped, lease lost".
  - `resume --lease` marks the run's plan as leased and the mark stays, so a later plain `resume` of
    that run is a leased one too.
  - A campaign can span two DLLs: provisioning the copy again between `run` and `resume` is accepted,
    and the run's result does not say so. It should name both hashes or refuse.

## 4b. The two scripted players

The owner asked (2026-11-15) to reuse the existing flight tests and missions, the scripted
career that lands on the Mun, to automate one player, to build a similar playthrough for a
second player at another site, to run the two careers side by side and to use them to test the
multiplayer systems and their integration. This section is that track. It is not one late
milestone: each stage joins a milestone's exit proof (README "Milestones").

### Player A: the career campaign on a race overlay

The campaign is ten operator lanes on `stock-tree`, each LIVE-PROVEN, chained by harvested
fixtures (`autotest-roadmap.md:6513-6565`):

| Stage | Host fixture (in) | What it does | Out | p50 s |
|---|---|---|---|---|
| CS-0 | fresh-career | `NewGame` career, Normal | cs-career-new | 48 |
| CS-3 | cs-career-new | two contracts by GUID; Flea hop with readings; recover | cs-career-contracts | 422 |
| CS-3b | cs-career-contracts | hire, Mission Control level 1, basicRocketry | cs-career-mc1 | 65 |
| CS-4 | cs-career-mc1 | two nodes; orbit and return (`b4_reentry_career`) | cs-career-orbit | 860 |
| CS-4b | cs-career-orbit | Tracking Station and Launch Pad level 1, two nodes | cs-career-ts1 | 66 |
| CS-5 | cs-career-ts1 | Mun flyby and return | cs-career-mun1 | 1129 |
| CS-6 | cs-career-mun1 | Mun orbit and return | cs-career-mun2 | 1000 |
| CS-6b | cs-career-mun2 | Astronaut Complex level 1, advRocketry | cs-career-mun3 | 70 |
| CS-6c | cs-career-mun3 | Mun science run | cs-career-mun4 | 2342 |
| CS-7 | cs-career-mun4 | landing, EVA, flag, ascent, return | (none) | 2414 |

Player A runs these stages on a race overlay (T-48) at slot 0, the stock KSC where every
fixture was flown, so every pin stays valid. Stages CS-0 to CS-3b earn no ladder row (the
Flea hop reaches no ladder milestone and `FirstLaunch` is off the ladder, R4-02), so the race
starts on overlays of `cs-career-mc1`. Every stage already ends with `RunTests
LedgerGroundTruth`, the strongest "a rival does not leak into my ledger" proof there is, and
keeps it in the race.

### Player B: the same specs, re-hosted and re-timed

Player B flies the same missions, craft and research order on its own chain of fixtures, at
another site and on another schedule. T-50 generates the `RCA-k` and `RCB-k` specs from the
CS specs and a schedule table; nobody hand-copies a spec. Both start on twin overlays of one
fixture, so the same contract offers and applicants hold for both (contracts are local and
never exported; recording ids and launch guids are fresh per flight). The flights the fixture
already holds are the same in both saves and both share them, so they are no sign of a leak.

- B is at slot 2 from the first lane on: R2-12 landed before T-50. B's science and funds margins
  are re-read on B's first flights at the moved site (Kerbin science per biome, spike S2;
  recovery value by distance to the moved KSC); if a node or upgrade is refused, B's schedule
  adds one cheap science hop, never an edit to A's.

### Which firsts trade

The schedule is the knob (design 15.10: "difficulty is the schedule"). A Kerbin day is
21,600 s; rival dates for one ladder row are at least a day apart.

| Ladder rows | Stage | Who first (race day) | Holder | What it exercises | Lanes |
|---|---|---|---|---|---|
| ReachedSpace, Kerbin/Orbit | CS-4 | B (2), A (3) | B | the first change of hands; A sees "B took" on its next sync | RCA-1, RCB-1, RCA-2 (T-53) |
| Mun/Flyby | CS-5 | A (5), B (7) | A | the holder swings back | RCA-2, RCB-2 (T-57) |
| Mun/Orbit | CS-6 | A (9); B on day 10 rewinds to a day-8 launch and re-flies | B, by rewind | retake by rewind (RW-15's shape on a ladder row) | RACE-25 (T-56) |
| Mun/Orbit, a second race with `noRetakes = on` | CS-6 | as above | A (B "seen first") | no retakes | RACE-26 (T-56) |
| Mun/ReturnFromOrbit | CS-6 | B opens a Re-Fly of the return after A's sync | by dates | nothing exported during a Re-Fly; a merge replaces a shared flight | RACE-27 (T-56) |
| Mun/Landing, surface EVA and flag, Mun/ReturnFromSurface | CS-7 | A only (B stops at CS-6c) | A | a rival flag and leftover; keeps B off the flakiest stage | RCA-5 (T-57) |

T-57's full race, KSC-only stages folded into the next flight lane: RCA-1 (CS-4, day 3),
RCB-1 (sync, CS-4, day 2), RCA-2 (sync, CS-4b, CS-5, day 5), RCB-2 (CS-4b, CS-5, day 7),
RCA-3 (CS-6, day 9), RCB-3 (CS-6, day 10), RCA-4 and RCB-4 (CS-6b, CS-6c), RCA-5 (CS-7),
RCB-5 (the last sync and the board oracle).

### How the two run

- **In turn, one install (primary).** Lanes alternate A1, B1, A2, B2 and so on; each stages
  its player's latest save and the folder harvested from the previous lane of either player.
  Deterministic, no rendezvous, every existing harness rule holds (one save, one instance,
  `${raceShared}` inside it). About 3.7 h serial for both chains as planned, from the CS
  p50s: A on CS-4 to CS-7, 860 + 66 + 1129 + 1000 + 70 + 2342 + 2414 = 7881 s; B on CS-4 to
  CS-6c, 7881 - 2414 = 5467 s; 7881 + 5467 = 13348 s = 3.71 h.
- **Pipelined on two slots (the same lanes, less wall time).** B-k needs A-k's folder, but
  A-(k+1) can read B's folder one stage late, so T-49 keeps two `stock-tree` slots busy:
  over T-57's five lane pairs (KSC stages folded into the next flight lane) RCA-5 ends at
  8076 s = 2.24 h (A's 7881 s plus 195 s that RCA-4 waits for RCB-2), then RCB-5's last
  sync and oracle. The parallel runner's rules hold (one DLL,
  memory guard, two slots while the owner works); the second copy needs `provision.py
  --profile stock-tree --copy 2` once (ports 50020 and 50022 are already distinct). It needs the
  whole machine, so no other session may hold a lease; T-60's way is one copy, in turn.
- **At once, sharing one folder (way E).** T-34 on T-54's paired lanes: both copies write
  `automation/rs/<run>/<group>/`, a barrier before each sync. Only invariants are asserted.

### What is exact and what is windowed

- **Exact:** the holder per ladder row; the order of holder changes and each `Holder
  changed:` line once; points per player in twelfths; the set of rival recording ids
  imported; "seen first" blocks; `exported=0` during an open Re-Fly; no rival id outside
  `Parsek/Race/` (the leak scan); `LedgerGroundTruth hardFailures=0`.
- **Windowed:** every game date. A launch follows a `WarpToUT` to a scheduled UT and the warp
  lands near it; flight time varies by minutes; a Mun transfer waits up to about one LKO
  period for its window. A date lies in `[scheduled UT, scheduled UT + the stage's budget]`,
  so holders are exact because rival dates for one row are a Kerbin day apart.
- **Never live:** a same-second co-holder (equal UT to the second). It stays headless
  (R4-04's tests, T-52).
- **Concurrency (way E):** only invariants: both boards equal after a final barrier and sync,
  and the folder well-formed (T-21's facets).

### The staged path

| Stage | What it proves | Tasks | Wave | Joins the exit proof of |
|---|---|---|---|---|
| S0 | a campaign fixture loads as a race save at slot 0 and slot 2 (gate on, `RaceCommand status`, `testGame=True`); the chain runner replays CS-3 to CS-4b | T-48; T-49 | 4 (headless: T-48's hlib validator and `test_run_smoke` staging cells; first flown in T-53's lanes, wave 10); merged | MS-1b (overlay), MS-1a (runner) |
| S1 | one first changes hands, no ghosts (RCA-1, RCB-1, RCA-2 to its sync head) | T-53 (T-50, T-59) | 10 | MS-1d |
| S2 | each player sees the other's ghost (`kind=rivals` in flight) | T-53 with T-20 | 10 | MS-1d |
| S3 | B flies from another site (slot 2) | R2-12's schedule row, in T-50's first table | 10 (with T-53) | MS-2 |
| S4 | retake by rewind, no retakes, Re-Fly against a rival | T-56 | 12 | MS-8 |
| S5 | both careers to the Mun, the board oracle armed | T-57 (T-49, T-50, T-51) | 13 | MS-10 |

S3 has no task of its own; the change-of-hands lanes already fly B from slot 2, so it flies with
T-53 (wave 9) and MS-1d's proof, and is signed off with MS-2 (milestones are signed off in
ladder order). T-52, the headless real-ledger board, lands at wave 8, one wave before S1, so
the first live change of hands has a headless twin.

### The integration suite

From S2 on the same pair doubles as the integration suite: race variants (T-55) of the
single-player lanes most likely to be disturbed by multiplayer, each on a race overlay of its
own campaign host with a rival folder staged (B's harvested folder, or T-17's
`rival-station`; as built, `campaign-rival`), the same pins, plus a gated leak scan, a `sync` after
load and after each commit, and one extra race assertion. "Does not disturb" is that every pin of
the single-player lane holds; "interacts correctly" is the extra column. `LedgerGroundTruth` runs in every one of them, as
in every campaign stage.

| Lane | Single-player lane | Host | Extra race assertion |
|---|---|---|---|
| RCI-1 | RW-15-earlier-milestone | cs-career-mun4 | `MILESTONES` lists both dates |
| RCI-2 | RW-3-save-reload-takeback | cs-career-mun4 | after the load the standing still has what was shared; nothing leaves the game |
| RCI-3 | RW-5-rewind-refly-discard | cs-career-mun4 | `sync` during the session exports nothing (`notReady`) |
| RCI-4 | RW-6-refly-science-discard-merge | cs-career-mun4 | after the merge the superseded recording is absent from the standing |
| RCI-5 | RW-11-refly-cheap-debris-recovery | cs-career-mun4 | the ledger is unchanged by the rival |
| RCI-6 | RW-25-refly-recover-pressed | cs-career-mun4 | the ledger is unchanged by the rival |
| RCI-7 | RW-18-ksc-warp-across-committed-future | cs-career-mun4 | rival ghosts do not cross into the local timeline (no ledger row, no vessel) |
| RCI-8 | SWS-1-save-switch-through-main-menu | cs-career-mun4 | race save, single-player save, race save: gate on, cleared, on |
| RCI-9 | H79-route-rewind-to-launch-career | rover-route-recorded-career (`stock-minimal`) | the route event log is never exported (leak scan over `ROUTE_EVENT_LOG`) |

RF-21-refly-sibling-crosses-mun-soi, once listed here, is dropped: its host
`gs2-orbital-stack` is a Sandbox save on `stock-minimal`, so it cannot carry a career race
overlay, and no lane on a `cs-career` fixture re-flies a sibling across an SOI. Re-Fly against
a rival stays covered by RCI-3, RCI-4 and T-56's RACE-27.

### Blockers and the task that removes each

| Blocker (evidence) | Removed by |
|---|---|
| `stage_fixture` stages exactly one template (`run.py:1879-1882`), so a lane holds one save | each player stage is its own lane, chained by T-49; no `run.py` change beyond `--stage-from` |
| The chain is harvested by hand (`autotest-roadmap.md:6560-6562`) | T-49 (save chain) and T-59 (folder) |
| Contract GUIDs and an applicant name are pinned off one new game (`CS-3b-career-hire-upgrade.toml:92-97`, `:31-32`) | twin overlays of one fixture keep every pin (T-48); a new race from the seam needs T-58's selector |
| A save made by `RaceSetup` has no pad craft, and the shared-ships overlay is keyed by the staged template leaf (`fixtures/shared-ships.toml` header) | the Flea from the VAB for a created save (T-28, T-39); the overlay keeps the template leaf (T-48) |
| `local.cfg` holds the folder path of the instance the stage was flown in | T-48 re-points it at staging; T-12's `set-folder` is the in-game fallback |
| Rival caches in a harvested save would be read as own recordings (`OptimizerTransferCohesionTests.cs:521-530` globs every `*.prec.txt` under `fixtures/saves/`) | T-59 prunes `Parsek/Race/rivals/` |
| The parallel runner has no pairing (no pair concept in `harness/lib/parallel.py`) and no tag filter (`parallel_runner.py:1230-1243`) | T-54; T-45 |
| Harness flights were to be tool-marked, yet R3E-08 marks a recording only while a tool is used (`r3-export-and-exchange.md:563-572`) and r4 derives flight scoring from recording marks only (`r4-r6-board-and-rules.md:1097-1101`) | R3E-08's rule for a save armed from boot; R1-23's test game; R6-01's skip of the test-tools mark in a test game |
| CS-7's landing: 3 PASS and 35 INVALID in the run index | B stops at CS-6c; A keeps `[retry] once` (T-57) |
| The CS lanes pin `site=LaunchPad`; a moved site must keep that name (`mlib.py:17708` defaults to "LaunchPad") | spike S4a and R2-04 keep the stock names at a moved site |

## 4c. What is reused

| Existing thing | Where the race work uses it | Task |
|---|---|---|
| The career campaign CS-0 to CS-7 and its fixtures `cs-career-*` | player A as is; player B re-hosted; the integration hosts | T-48, T-50, T-53, T-55, T-56, T-57 |
| `science_bench_recover` and the stock Flea from the KSP root `Ships/` (`TestCommandEditorRoute.cs:214-238`) | the first flight of a created race save | T-28, T-39 |
| `b4_reentry_career` (CS-4, 3 of 3 PASS) | the first change of hands; the flown rival fixture | T-33, T-53 |
| `harvest_bdock_station.py` | the race harvest, one new flag | T-59 |
| `savepatch.py`'s staged-copy rule | the overlay splice touches only the staged copy | T-48 |
| `build_career_earned_pad.py` and its byte gate | the overlay and folder currency tests | T-17, T-48 |
| `oracle.py` (M-B2) and `hlib.MILESTONE_AWARD_LINE_RE` (`hlib.py:11289`) | the board oracle from stock award lines | T-51 |
| `mutsave.py` / `mutation_check.py` | proof that the leak scan and the oracle bite | T-38, T-51 |
| `ledger_audit.py` and `RunTests LedgerGroundTruth` (53 lanes) | a rival leak shows as a pool mismatch, in every stage | T-53, T-55, T-56, T-57 |
| The RW rewind lanes on `cs-career-mun4`, SWS-1, H79 | the integration variants | T-55 |
| `InvokeRewindToLaunch`, `AnswerMergeDialog`, `WarpToUT` | retake by rewind, Re-Fly against a rival, the schedule | T-26, T-56 |
| `C2CareerLedgerReplayTests` / `CareerSaveParser`, `FixtureCorpus` | a headless board over real flown ledgers | T-52 |
| `parallel_runner.py`, `lib/slots.py` ports | pipelined chains; paired lanes | T-49, T-54 |
| `run_index.py lanes-for --module` | a milestone exit proof as one query ("every lane that touches RaceSync is green on this DLL") | README rule 11 |
| `lane_catalog.py` and its currency cell | every generated race spec | T-50 |
| `run.py --tag` | the `race` tag | T-45 |

## 5. Parallel tracks

- **Track H (harness, Python):** T-03, T-04, T-05, T-06, T-38, T-59, T-45, then T-21,
  T-48, T-51. Hot files: `harness/run.py`, `harness/lib/hlib.py`,
  `harness/lib/test_hlib.py`. T-03 and T-04 both touch `stage_fixture` and the snapshot code,
  so T-04, T-06 and T-48 land after T-03, one at a time.
- **Track R (runners, Python):** T-49 and T-54 (merged), T-60 (ready now), then T-50 and the
  generated lanes.
  Hot files: `harness/lib/parallel.py`, `harness/tools/parallel_runner.py` (T-45, T-49 and
  T-54 all touch it: land them one at a time).
- **Track S (test project, C#):** T-01, T-02, then T-10, T-16, T-17, T-47, T-18, T-31, T-52,
  T-37. No shared hot file except `Source/Parsek.Tests/Generators/`, where T-01 and T-16 add
  files only, and T-17's writer, which T-40, T-47 and T-48's overlay writer extend.
- **Track V (seam verbs):** T-07, then (after R1-08, R1-10 and R1-11 land their actions,
  OV-48) T-12, T-19, T-20, T-30. Hot files: `TestCommandVerbs.cs`,
  `TestCommandRaceCommand.cs`, `TestCommandListHandles.cs`,
  `design-autotest-command-seam.md`, the hlib verb tables. Land them one at a time, in the
  order R1-08, R1-10, R1-11, T-12, T-19.
- **Track L (lanes):** each lane is its own spec, but every lane edits
  `docs/dev/flight-profiles.md` (regenerated), `harness/coverage/registry.toml`,
  `docs/dev/autotest-status.md` and, for batch lanes, `INTERIM_PIN_IDS` and `GROUP` in
  `test_hlib.py`. Two lane PRs at once will conflict in those files; regenerate the catalog
  after merging `origin/multiplayer` into the sub-branch (README rule 10), never splice it.
- Day one, eight agents can run T-01, T-02, T-03, T-04, T-05, T-07, T-45 and T-49 at once;
  T-06, T-38, T-54 and T-59 follow on T-03 and T-05.

## 6. Tests and proof

### Headless (xUnit, run by `scripts/cloud-test.sh` in CI)

| Test | Proves |
|---|---|
| `SaveWriterDriverDeterminismTests` (T-01) | The save writers are deterministic per process and culture, the premise of every byte-identity test |
| `FakeSyncedStoreTests` (T-02) | The fake store behaves as specified and replays by seed |
| `SinglePlayerInertnessTests` (T-10) | 15.8: a single-player save's output is byte-identical with the feature compiled in |
| `RaceFolderBuilderTests` (T-16) | The generator writes only what the production reader accepts, and each fault is caught for its stated reason |
| `RaceFixtureFoldersAreCurrentTests` (T-17) | Committed folders are what the builder writes today |
| `RaceSyncSimulatorTests` (T-18) | Sync rules under arrival order, outage, partial files, placeholders, conflict copies, foreign edits, late join; R3E-19's `RaceSyncLoopbackTests` run on the same simulator |
| `SameFilesSameBoardPropertyTests` (T-31) | 11's determinism across machines, with anti-vacuity and a mutation red |
| `TwoMachineChangedFileTests` (T-37) | 11's tamper scenario and the keep rule after the end date |
| `RealLedgerBoardTests` (T-52) | The board over real flown ledgers of the career campaign, firsts traded by a UT shift |

### Harness Python suites (CI)

`test_raceparse.py` (T-05, T-21, T-38, T-51), the validator and smoke cells of T-03, T-04,
T-06, T-48, T-54, the source-sync cells of every race verb and action (R1-08, R1-10, R1-11,
T-12, T-19) and of every log literal a race lane pins as present or absent,
`test_campaign.py` (T-49), `test_race_campaign.py` (T-50), the T-59 harvest cells, the
`mutation_check.py` mutators (T-38, T-51), the lane catalog and fixture-set cells.

### In-game categories (the slices write the tests; one scene and one host each, A2)

| Category | Scene | Hosts (every spec that pins it) | Owner tasks |
|---|---|---|---|
| RaceMode | SPACECENTER | RACE-9 | R1 |
| RaceSites | SPACECENTER | RACE-9 | R2 |
| RaceSitesFlight | FLIGHT | RACE-10 | R2 |
| RaceSitesTrackingStation | TRACKSTATION | RACE-11 | R2 |
| RaceSitesStock | SPACECENTER, single-player save after a race save | SITES-2 | R2-13 |
| RaceSitesEditor | EDITOR | SITES-3 | R2-14 |
| RaceExchange | SPACECENTER | RACE-9; RACE-8 (over a flight) | R3E-24 |
| RaceFacts | FLIGHT | RACE-10; RACE-20 (single-player save) | R3E-08, R3E-13, R3E-09 |
| RaceFactsTrackingStation | TRACKSTATION | RACE-11; RACE-20 (single-player save) | R3E-13 |
| RaceStats | FLIGHT | RACE-54, since R9-06 not flown yet (any save with a ship on its pad or in an orbit) | R9-03 |
| RaceRivalLane | FLIGHT | RACE-10 | R3W |
| RaceRivalIsolation | FLIGHT | RACE-10 | R3W-30 |
| RaceRivalLaneTrackingStation | TRACKSTATION | RACE-11 | R3W-20 |
| RaceRivalIsolationTrackingStation | TRACKSTATION | RACE-11 | R3W-30 |
| SpaceRace | SPACECENTER | RACE-9 | R4-02 (the ladder against stock), R4-13 |
| SpaceRaceFlight | FLIGHT | RACE-10 | R4-13 |
| RaceLooks | SPACECENTER | RACE-9 (not RACE-20, which refuses every `[RaceLooks]` line; both cells prove their single-player half in any save) | R5-11, R5-14 |
| RaceLooksFlight | FLIGHT | RACE-10 | R5-09; R5-01, R5-04, R5-08 only for the cells that need a race save |
| GhostVisuals (existing) | FLIGHT | H15 (its existing host) | R5-01, R5-02, R5-08 cells that need no race save |
| GhostMap (existing) | FLIGHT, TRACKSTATION | S1.6 (FLIGHT), H44 (TRACKSTATION); both re-pinned for a new cell | R5-04's cells that need no race save |

There is no `RaceStockKerbin`, `RaceRivalMap`, `RaceScenery`, `RaceTerrain`, `RivalGhosts`,
`RivalFlags` or `RivalMap` category.

Cost of one in-game category, measured on today's gates: the attributes in house style; a
pinning spec (or a slot in an existing multi-category lane) with an interim pin and an
`INTERIM_PIN_IDS` entry until its first flight; a `GROUP` entry for a multi-category lane; a
`flight-profiles.md` regeneration. After that, every new test in the category reds
`CommittedBatchTallySourceSyncTests` until the spec's `total=` is re-pinned in the same PR (a
one-line edit). Today 135 of 142 categories are pinned this way. A race category cannot ride
an existing single-player lane: it skips there, and the anti-vacuity rule needs `passed`
above zero; a cell that needs no race save goes into an existing category instead (the
GhostVisuals and GhostMap rows), so it flies on day one of its task. A spec may hold several
`RunTests` steps when each names exactly one category and the spec sets
`batchVacuityOptOut = true` with a written `batchVacuityOptOutReason` in
`[expectations.logContracts]` (`hlib.py:8321-8343`; only the first step is probed for
vacuity; `L13-career-ground-truth-after-refly-and-f9.toml` has two). The campaign stages use
that to run `LedgerGroundTruth` beside a race category; per-site values still come from
`ListHandles kind=sites` (T-07, T-46) rather than four batches. P2b-07's two categories
(`GhostReapplyFrame`, `ChainTipBlockedGhost`) need no new host: LT-5 has pinned both since
2026-11-16.

### Lanes and their cost

| Lane | Task | Tier | Seam-only | Est. p50 | Proves |
|---|---|---|---|---|---|
| RACE-0-stock-sites-baseline | T-07 | operator (stock-minimal) | yes | 45 s | Stock site values, the reference for SITES-2 (R2-13) |
| RACE-1-setup-create-join | T-13 | operator | yes | 150 s | Create, three joins, refusals, slots, looks, the test game key; the gate on, cleared and off (R1-13's assertions) |
| RACE-2-import-generator-folder | T-24 | operator | yes | 70 s | Import with every refusal of 7.15, rival map objects in the TS |
| RACE-3-rival-ghosts-flight | T-26 | operator | no (launch) | 150 s | Rival ghosts in flight are no vessel, collider or CommNet node (seam view); a rewind keeps them |
| RACE-4-isolation-whole-save | T-27 | operator | no (pad) | 300 s | 6.4 whole-save isolation (the one whole-save lane) |
| RACE-6-two-saves-in-turn | T-39, T-28 | operator | no (launch) | 145 s (without the ghost) | Real exporter to real importer; quickload drops a shared flight |
| RACE-7-holder-change-folder-update | T-32 | operator | yes | 58 s | Holder change and its message |
| RACE-8-export-self-heal-offline | T-25 | operator (stock-tree) | no (launch) | 139 s | Offline export, seq continuity, self-heal |
| RACE-9 / 10 / 11 batch hosts | T-29, T-35, T-36 | operator | yes | 3 x 90 s | The race in-game categories |
| RACE-12-flown-rival-campaign | T-33 | operator | no (launch) | 200 s | A flown rival folder (RCA-1's) in another player's game: staging, orbit, reentry, recovery |
| RACE-13a-paired-copies, RACE-13b-paired-copies | T-34 | operator (two slots) | no (launch) | 104 s | Two live writers on one folder |
| RACE-30a/b-first-evening | r7 section 5 | operator (two slots) | no (launch) | 5.5 min, green 2026-12-27 | Create and Join on the pages in two games at once; each sees the other's flight climb at its date |
| RACE-31a/b-same-first-retaken | r7 section 5 | operator (two slots) | no (kRPC) | 30 min, green 2026-12-27 | Both take the same firsts, one rewinds and retakes them, the other is told; a synced folder each |
| RACE-32a/b-two-synced-folders | r7 section 5 | operator (two slots) | no (launch) | 3.6 min, green 2026-12-27 | A flight that arrives without files, half written and whole; four turns over two synced folders |
| RACE-34a1 to c2 (`game-three`, 6 lanes) | r7 section 5 | operator (one leased stock-tree copy; up to three) | no (kRPC) | 6 stages green 2026-12-27 | Three players fly the first orbit without each other's files, one joins; then the folders are put together |
| RACE-35a1 to d2 (`game-four`, 9 lanes) | r7 section 5 | operator (one leased stock-tree copy; up to two) | no (kRPC) | 9 stages green 2026-12-27 | Four players, four sites and colours, an end date; every save finds one final board |
| RACE-52a1 to b2 (`science-two`, 4 lanes) | r7 section 6, gap 8 | operator (one leased stock-tree copy) | no (kRPC) | 254 to 283 s each, green 2026-12-28 | Two players fly the same experiments in a science game, and each earns their own science |
| RACE-14-scoring-marks | T-40 | operator | yes | 49 s | Every board mark and the header marks |
| RACE-15-content-check-launch-warning | T-41 | operator (stock-tree) | no (launch) | about 60 s | The launch warning |
| RACE-16-refused-load-modded-kerbin, RACE-17-unscored-off-at-load | T-42 | operator (modded-rescale, stock-minimal) | yes | about 45 s and 40 s | Refused loads (edges 24, 36) |
| RACE-19-setup-screens | T-43 | operator | yes | 130 to 185 s | The Start New window, the Create, Join and Continue pages and the Settings section drawn and driven |
| RACE-20-single-player-hosts | T-44 | operator (stock-minimal) | yes (a vessel on the home pad, as RACE-10; the cells start their own recording) | 63 s | `RaceFacts`, `RaceFactsTrackingStation` in a single-player save, one step per category and scene |
| RCA-1, RCB-1, RCA-2 (first flight of T-50's specs) | T-53 | operator | no (kRPC) | 860 + 860 + 1195 = 2915 s (CS p50s) | The first change of hands; each sees the other's ghost |
| RACE-25-retake-by-rewind, RACE-26-no-retakes-rewind | T-56 | operator | no (kRPC) | 988 s and 995 s | A retake by rewind, and the same against No retakes |
| RACE-27-refly-seen-by-rival | T-56 | operator | no (launch) | 130 s | A Re-Fly of a shared flight, as the rival gets it |
| RACE-28-older-saves-refused | R1-29 | operator | no (launch) | 89 s | F9 and the Load windows with saves from before and after a merge |
| RCA-1 to RCA-5, RCB-1 to RCB-5 (the full race) | T-57 | operator | no (kRPC) | 8076 s (2.24 h) on two slots to RCA-5's end, then RCB-5 | Both careers to the Mun under the board oracle |
| RCA-0, RCB-0 (optional) | T-58 | operator | no | unestimated | A campaign from a race created by the seam |
| RCI-1 to RCI-9 | T-55 | operator (RCI-9 on stock-minimal) | no (kRPC) | about 2268 s in all (9 x 252 s) | Multiplayer does not disturb the defect-dense single-player lanes |
| RACE-29-gameplay-mods | R1-28 | operator (stock-minimal) | no (launch) | 100 s | A game with gameplay mods: refused by name, made, flown and joined (edges 32, 33) |
| RACE-33-flyby-outside-flight | R7-05 | operator | no (kRPC) | unmeasured, 7 to 9 min | A ship left on its way passes the Mun with the player in the Tracking Station, and the first counts for it |
| RACE-36-beside-a-friends-station | r7 section 6 | operator | no (launch) | 210 s, green 2026-12-27 | A rival's station 300 m before my ship in orbit is drawn without a jump, also over the end of its recording |
| RACE-37-beside-a-friends-lander | r7 section 6 | operator | yes | 170 s, green 2026-12-27 | A rival's lander and flag 30 m from mine on the Mun, and 99 days later |
| RACE-38-back-after-weeks | r7 section 6 | operator | no (launch) | 117 s, green 2026-12-27 | Thirty flights of three rivals taken in at once and played over 45 days |
| RACE-39-shared-pad-new-suit | r7 section 6 | operator | no (launch) | 211 s, green 2026-12-27 (red on its first flight, fixed) | Two players on the desert pad, a kerbal outside, a new name and suit |
| RACE-40-science-game | r7 section 6 | operator | no (launch) | 78 s, green 2026-12-27 | A science game: the rival's flights and board, none of her science or tech |
| RACE-41-game-ends-in-flight | r7 section 6 | operator | no (launch) | 386 s, green 2026-12-28_2148 | The end date passes in a flight: a message before it and one when it passes, the later orbit does not count, and the result is told once |
| RACE-42-saves-need-parsek | R7-11 | operator | no (launch) | 98 s, green 2026-12-27 | A save is locked on the disk, stock refuses it without Parsek's readers, and it opens from the Load window, with F9 and from the main menu |
| RACE-43-friends-loop | R7-12 | operator | no (launch) | 229 s, green 2026-12-27 | A rival's looped hop leaves three times and is gone when the loop was turned off; a looped ship to an orbit is right after a warp over ten launches |
| RACE-44-friends-mun-loop | R7-12 | operator | no (launch) | 240 s expected, green 2026-12-27 | A rival's loop to the Mun, told launch by launch: climb, coast and Mun over three launches, after a warp over ten, and in the Tracking Station until the last is over |
| RACE-45-thirty-loops | R7-12 | operator | no (launch) | 200 s expected, green 2026-12-27 | Three rivals with ten loops each: all on the map for under 5 ms of a frame, before and after a warp over thousands of launches |
| RACE-46-friends-station-dock | R7-12 | operator | no (launch) | 240 s expected, green 2026-12-27 | A rival's looped ship docks with the rival's station 120 m from mine and lands at home; my ship has the station's persistentId and is never taken for it |
| RACE-47-friends-supply-route | R7-12 | operator | no (launch) | 357 s, green 2026-12-27 | A rival's supply route: two of its ships dock with the rival's station, one 120 m from mine; the one that stayed home is not drawn; after the pause the ship under way is gone and no other comes |
| RACE-48-friends-duna-loop | R7-12 | operator | no (launch) | 240 s expected, green 2026-12-27 | A rival's loop to Duna: two ships under way at once, each on the arc of its own launch, at Duna, and gone after the last one listed |
| RACE-49-friends-mun-station | R7-12 | operator | no (launch) | 414 s, green 2026-12-27 | A rival's looped ship comes over to the rival's station round the Mun in the plane of its orbit, docks 590 m from mine and is gone when the launch is over |
| RACE-50-rivals-long-stay | R7-12 | operator | no (launch) | 501 s, green 2026-12-27 | A rival's route between three tilted stations, my ship flying along: hers leaves the first, docks with the second, stays 34 minutes in one place with it and leaves |
| RACE-51-rivals-base-route | R7-12 | operator | no (launch) | 351 s, green 2026-12-28 | A rival's route from a station to a base beside my launch pad and back: the ship lands, docks, stays and goes up; the base stays |
| RACE-53-rivals-tour-route | R7-12 | operator | no (launch) | 236 s, green 2026-12-28_1700 | A rival's route past Eve to a station at Duna: every orbit of the launch by size and node, the dock, and the ship gone when its run is over |
| RACE-54-extra-entries | R7-15 | operator | no (teleport) | 145 to 175 s expected; green 2026-12-28 | The extra entries: the green monolith in one place in two saves, no anomaly beside a pad, one anomaly and the landings at a moved space center on both boards; since R9-06 the watch over the flown ship, its cost a tick, and the flight counted (not flown with these yet) |
| RACE-56-far-loop-twelve-ahead | R7-12 | operator | no | 170 s, green 2026-12-28_2331 | My own looped tour of Jool's moons tells its next twelve launches for each of its three ships, worked out at the Space Center |
| RACE-57-two-stages | R7-16 | operator | no (launch) | green 2026-12-29_0709 | A game that is over goes on: Bob won stage 1, Bob has chosen another, Ana sets its end from the dialog, leads it, stops, and finds both results on coming back |
| RACE-58-rivals-hurrying-ship | R7-12 | operator | no (launch) | 367 s, green 2026-12-29_0346 | A rival's looped ship makes up 7.8 s on its way to its station: near mine before and after it is handed over to the station, and it docks without a jump |
| RACE-59-rivals-ship-led-in | R7-12 | operator | no (launch) | 225 s, green 2026-12-29_0352 | The ship of a rival's route is led in along its station's orbit round Duna, 0.8 km from it 500 s before the dock, and is gone after it |
| RACE-60-rival-through-a-pause | r7 section 6 | operator | no (launch) | green 2026-12-29_1428, 269 s | A rival's camp beside my pad and a rival's ship 300 m before mine in orbit are drawn through a pause of a second or two in their flights that nobody recorded, and the next piece takes over without a jump |
| RACE-61-clock-set-back | MP-CLOCK-SET-BACK-AFTER-END | operator | no (launch) | green 2026-12-29_0707 | The game is over and Ana has synced; then her clock shows a time before the end. She stops, comes back and sets the clock right: her shares are dated after the end, and Bob stays the winner |
| RACE-62-planet-mod-game | R7-17 | operator (modded-planets) | no (launch, teleport) | about 200 s behind a slow boot | A game with Outer Planets Mod: a save of a game with KSP's own planets is refused, an orbit of Sarnus is on both boards, the second player's space center, pad and camera stand right under Kopernicus |
| RACE-63-rivals-ship-circles-from-beside | R7-12 | operator | no (launch) | about 260 s expected; green 2026-12-31 | The ship of a rival's route circles right after its undock: near mine behind the station it left, not 327 m to the side, and on its own orbit when its laps end |
| RACE-64-rivals-ship-circles-aside | R7-12 | operator | no (launch) | 289 s; green 2026-12-31 | The ship of a rival's loop leaves a pushed station far from its own path: near mine while it circles beside its planned orbit, no jump as it starts back, and on its own path afterwards |
| RACE-65-rivals-filter-buttons | R7-18 | operator | no (launch) | about 150 s; green 2027-01-01 | One filter button per rival behind the CommNet button, in map view and in the Tracking Station, three rivals with six ships in orbit: each click, the type filters, two window sizes, eight pictures |
| RACE-66a/b-numbers-counted | R9-06 | operator (two slots) | no (kRPC, one hop) | 8 to 10 min expected, not flown yet | Two careers in one game: the numbers of Statistics and Records counted in the game, shared, and worked out again by the harness from the flights; both boards name the same holders; a synced folder each |
| SITES-1 to SITES-3 | R2-12 to R2-14 | operator (SITES-2 on stock-minimal) | mixed | unestimated | The four sites (r2) |

Every race lane carries the tag `race`. The estimates are from the reference p50s of section 3
(boot floor 45 s, a main-menu round trip like SWS-1, a B1 flight, the CS stages in the run
index), not measured; each lane's first flight replaces them.

Capacity: no race lane joins the daily or nightly tier. One pass of every race lane with an
estimate is about 7428 s (about 2.1 h) of p50, plus T-49's chain replay (about 1413 s) and
T-57's campaign (about 2.24 h on two slots to RCA-5's end); task-index D.4 places them by milestone.
The race lanes are still small next to the prerefactors: P2b-10's proof is a representative set of
18 lanes on leased copies (owner's answer to Q-05, 2026-11-14; playback 6.4), with the full run
left to release time (the prerefactor plans own those choices).

How they fly: on leased copies (`harness/README.md`, "Copy leases"), one lane after another per
copy, two sessions' copies side by side while the owner works at the PC and three when he is away.
In a window where one session has the whole machine, the parallel runner (`parallel_runner.py run
--tag race`, T-45) spreads them over two or three copies. The one measurement so far is the daily
tier: 12 min 35 s on three copies against about 25 minutes one lane at a time, about half; the race
lanes on it are not measured.

### What needs the owner's PC

Every lane task (T-07, T-13, T-24 to T-29, T-32 to T-36, T-39 to T-44, T-49, T-53 to T-58, T-60),
each with a reading run before any block is armed. Nothing headless does. What only the
owner's eyes or two PCs prove is the one owner list (section 1).

### Manual proofs replaced (2026-11-15 audit)

No task relies on a manual check where a headless test, an in-game test or a lane can prove it
(README rule 11). The tasks whose proof was manual, or partly manual, and what proves them now:

| Task | Was | Proved by | Left on the owner list |
|---|---|---|---|
| P2b-07 | two categories run by hand | LT-5, which already hosts both | - |
| R1-14, R1-15, R1-17, R1-18, R1-26 | the Start New window, pages and Settings section checked by hand | T-43 (RACE-19) | keyboard feel, legibility |
| R1-19 | the content dump checked by hand | lane RACE-22 writes it; `ContentProbeMatchesRnD` on RACE-9 (wave 3) | - |
| R1-22 | the launch warning checked by hand | T-41 (RACE-15) | - |
| R2-02 | a refused load checked by hand | T-42 (RACE-16) | - |
| R3E-23 | S8's sync clients rerun through the worker | xUnit over an injected slow file layer | the rerun on real sync clients |
| R3W-09, R3W-25 | the owner's look | RACE-10 and R3W-25's cells | the look |
| R3W-16 | a screenshot | a GUI-tree key assertion (`.gui.json`) on RACE-10 | the look |
| R3W-21 | a WRN line read by hand | T-47's unknown-part rival and a `logContract` on RACE-10 | - |
| R3W-32 | a scale check with no fixture | T-47's scale folder and a frame-time budget from the Diagnostics lines | frame cost with real sync clients |
| R4-09, R4-10 | the window looked at | the census step (R4-12) and `UiAction op=state` rows | legibility |
| R4-11 | the camera half | an in-game cell asserting the camera target through `op=state` | camera feel |
| R4-13 | the ladder half tied to the census | the ladder cell moves into R4-02 (RACE-9) | - |
| R6-07 | the header marks looked at | T-40's `op=state` rows | - |
| R6-10 | a measurement on the owner's PC | a diagnostics-line budget on a lane | the number with real sync clients |


## 7. Gates and registrations

In the order the first feature commit meets them (the first race module commit, R1-03, which
registers `RaceCore` with its first file, meets 1 to 11, as do R3W-02 and R3E-02 for
`RaceWorld` and `RaceExport`; this plan's own tasks meet 12 to 16):

| # | Gate | Where it reds | File to edit | Re-pin |
|---|---|---|---|---|
| 1 | Placement of every production file | `scripts/arch` DLL-free suite: a `.cs` file in the root of `Source/Parsek`, a module rule with no folder, or a module with no files reds it | the file's folder (the folder is the module); a new module's `[[module]] name / folder` rule in `scripts/arch/modules.toml`, in the commit of its first file | by hand |
| 2 | Every module has a layer | DLL-free suite | `modules.toml:162` `[layers]` | by hand |
| 3 | Forbidden edges of 15.4 | DLL-free text scan and `test_semantic_layers.py` | `modules.toml:213` | by hand |
| 4 | Headless modules (`RaceCore`) | `test_ilheadless.py` | `modules.toml:182`, `scripts/arch/headless_pins.toml` | `python3 scripts/arch/headless.py Source/Parsek/bin/Debug/Parsek.dll --write-pins` |
| 5 | Backward layer pairs | `test_semantic_layers.py` | `scripts/arch/layer_pins.toml` | `python3 scripts/arch/layers.py Source/Parsek/bin/Debug/Parsek.dll --write-pins` |
| 6 | Knot canary | `scripts/arch/test_archview.py:4127` | that line | re-derive by hand |
| 7 | Semantic residue ratchet | `scripts/arch/test_semantic.py:623` | the bound (may not rise) | by hand, per `docs/dev/arch/README.md` |
| 8 | Statics written by another type; uncalled methods; complexity | `test_ilanalysis.py` | `scripts/arch/facts_pins.toml` | `python3 scripts/arch/ilanalysis.py Source/Parsek/bin/Debug/Parsek.dll --write-pins` |
| 9 | Static lifetimes | `test_static_lifetimes.py`, `SaveScopedSessionResetTests` | `scripts/arch/lifetimes.toml`, `lifetime_pins.toml`, `SaveScopedSessionResetTests.cs:25`, `scripts/session-reset-allowlist.txt` | `python3 scripts/arch/lifetimes.py Source/Parsek/bin/Debug/Parsek.dll --write-pins` |
| 10 | Log tag map (report-only; lane health) | `test_iltags.py` | `scripts/arch/log_tags.json` | `python3 scripts/arch/logtags.py Source/Parsek/bin/Debug/Parsek.dll --write` |
| 11 | OnSave / OnLoad characterization and OnLoad step order | `ParsekScenarioOnSaveCharacterizationTests`, `ParsekScenarioOnLoadCharacterizationTests`, `ParsekScenarioOnLoadStepOrderTests` | `Fixtures/SourceCharacterization/ParsekScenario.*.tokens.txt`, `ParsekScenario.OnLoad.steps.txt` | regenerate per the test's message, reviewed |
| 12 | Load policy | `LoadReconcilePolicyTests`, `LoadReconcileWiringGateTests` | `LoadReconcilePolicy.cs:242` and the decision table | by hand |
| 13 | Background threads (copy worker, 15.9) | `GrepAuditTests` | `scripts/background-threads-audit-allowlist.txt` | by hand |
| 14 | Save formats (`race-link`, `race-exchange`) | `SaveFormatTests`, `SaveFormatGoldenGateTests` | `SaveFormat.cs` (R1-12 registers both rows at 1); frozen `Fixtures/FormatGolden/v4/` (R1-12: the race save, `race.cfg`, `player.cfg`, `local.cfg`; `formats.txt` names both rows at 1) and `v5/` (R3E-04: a standing, its payload and an own mirror, no new row or bump) | each written once by its generator through the T-01 driver, env-gated (OV-15) |
| 15 | GUI gates | GUI census and scale gates | the GUI slice's list (P11) | other slice |
| 16 | Harness: verbs, kinds, lanes | `test_hlib`, `test_lanecatalog`, `IngameBatchWiringGroupTests`, `CommittedBatchTallySourceSyncTests` | `TestCommandVerbs.cs:56` (R1-08, R1-10, R1-11), hlib tables (`hlib.py:887`, `:1286`, `:1544`, `:1782`; `set-folder` rows by T-12), `lanecatalog.py:75`, `docs/dev/flight-profiles.md`, `registry.toml`, `INTERIM_PIN_IDS`, `GROUP` | `python harness/tools/lane_catalog.py` |

The ERS / ELS gate needs nothing (`RaceExportSource` reads through `EffectiveState`).
`StockLoadabilityTests` red only if a slice adds a `PartModule` or `VesselModule`.
`test_fixture_set_is_exactly_the_committed_set` is untouched, because race folders live in
`harness/fixtures/race/`.

This plan adds no grep-audit gate. The race gates are R1-06's: `race-core-no-store` on the
shared managed scanner `RaceSourceScan` in `GrepAuditTests.Race.cs` (OV-10), `race-no-writer`
with the cell that every save-lifetime type is on its denylist
(OV-11), `race-no-recorder`, and the loader arch cell, which reads
`scripts/race-loader-files-allowlist.txt` (R3W-27 adds the loader entries, OV-12); and
R3W-27's rival-store gate, its type names derived from the rival store's file (OV-13). New
gates of this plan: the gated leak scan of T-38 and the save equivalence of T-27 and T-55,
T-17's and T-48's fixture currency tests, T-50's generated-spec byte gate, T-44's race-tag
lane-health rule, T-45's tag cell and the mutators of T-38 and T-51.

Live roots (A5): `docs/dev/arch/README.md:292-295` counts in-game tests and TestCommands
tooling as live roots, so a feature slice may make a member live with an in-game cell of its
category or with one of this plan's seam reads (`ListHandles kind=sites|rivals|board`)
before its production caller lands; an xUnit test does not count. A category that no
committed spec pins yet needs no tally re-pin; its host (T-29, T-35 or T-36) pins it later.

Uncalled-method ratchet (A1): T-01, T-02, T-10, T-16, T-17, T-18, T-31, T-37, T-47, T-52
and T-48's overlay writer add test-project code only, and T-03 to T-06, T-21, T-38, T-45,
T-48 to T-51, T-54 and T-59 harness code only; the production members they call
(the save writers, R1-10's manifest writers, R3E-04's `StandingCodec.Write` and
`RaceSync.Run`, the R3E ports) each have a production caller in the task that adds them.
The seam actions and kinds of T-07, T-12, T-19, T-20 and T-30, and T-29's
`RaceTestContext`, live in TestCommands or InGameTests, which count as live callers, so a
member only they call (for example T-19's forced-offline switch on the transport) lands
with them.

Docs per task: `CHANGELOG.md` gets nothing (no player-visible change in any T task);
`docs/dev/autotest-status.md` gets a row per lane and per harness capability;
`docs/dev/todo-and-known-bugs.md` gets any PARSEK-FAIL a lane finds; CLAUDE.md only if the
grep-gate family list or the harness layout section changes (then `cp .claude/CLAUDE.md
AGENTS.md`); `design-gui-inventory.md` is untouched.

## 8. Risks

- **The isolation lane reds on noise.** Stock save content that differs between two runs
  (contract offers, a physics-moved vessel) reads as a leak. Noticed on the reading runs of
  T-27; each mask entry carries a written reason and a T-05 cell.
- **A generator that drifts from the exporter.** Mitigated by writing only through the
  production codec (T-16) and by RACE-6, which feeds the real exporter to the real importer.
- **The test-game branch hides a normal game's tool mark.** Harness races are test games
  (7.12), so their flights score and the scoring path is proven live; the cost is that the
  one branch that skips the test-tools mark in a test game could also skip it in a normal
  game. Covered by R6-01's cells, T-40's normal-game generator rival
  (`rival-tool-marked-normal-game`) and the owner's one normal-game flight (owner list).
- **The campaign finds defects that are not race defects.** The career campaign found real
  single-player defects on its way (the CS-3 double pay, RELAUNCH-ROLLOUT-DEDUPED), and the
  integration variants run the most defect-dense single-player lanes. A red there is filed
  as what it is, never re-run away; budget for it in MS-1d and MS-10.
- **Flight variance in the campaign.** CS-7 has 3 PASS and 35 INVALID in the run index; only
  player A flies it, with `[retry] once`, and every date is asserted in a window (section 4b).
- **Path length on the owner's PC.** `${raceShared}` and the rival cache sit under the
  umbrella path; 6.3's validator may refuse. Noticed on the first flight of RACE-1; the
  folder name is already short.
- **Lane PR conflicts.** Every lane edits the catalog, registry and status files. Noticed as
  merge conflicts; the catalog is regenerated, never spliced.
- **A two-phase verb across the main menu is slow and timing-sensitive.** Noticed as
  RACE-1 runs over its budget; the fix is a split lane, not a longer budget.
- **The fake store misses a real sync-client behaviour.** S8 findings become new controls;
  the owner's two-PC test is the backstop.

## 9. Corrections and gaps

1. **Design 11's second lane could not pass as first written.** 7.12 makes the seam, the test
   runner and injected recordings mark a race save, and a marked flight scores nothing, so a
   harness-flown B would never take a milestone from A. Settled 2026-11-15 by the owner
   ("yes, as labelled test games"; replaces OV-08's "no test race flag"): a game the test
   tools create is a TEST GAME (`testGame = True` in the manifest, R1-23; only the test tools
   set it: the seam's create step in a running game, or T-48's fixture writer staging a race
   save before the game starts through the same manifest writer; never the setup dialog or
   any other player-reachable path, and a normal game never becomes one), every
   player sees "Test game" in the Space Race window header and in the game's summary where
   it is joined or listed, and in it the test-tools mark does not stop a flight from scoring
   (R6-01 skips only that mark; cheat-menu use, debug completions, uncounted or changed
   parts, a different tree and save marks apply unchanged). R3E-08 states when a recording
   carries the mark in a save armed from boot (a recording started while the seam is armed
   carries it from its start), so a normal game flown by the harness really scores 0 and a
   test game really scores. Consequences: live lanes now prove holder changes (T-53),
   retakes and no retakes (T-56) and both careers under the board oracle (T-57) on real
   flights; the generator folders (T-16, T-17, T-40, T-47) stay for the faults and edges a
   flight cannot make (conflict copies, tampering, same-second ties, end-date arithmetic, a
   normal game's tool mark), R6-11's proofs included; the owner list keeps one real
   normal-game flight.
2. **Injected recordings are written offline** (`run.py:615` runs `inject-recordings.ps1`
   before boot; `ScenarioWriter.cs:575`), so Parsek cannot see that injection "ran". The
   design does not say how such a save is marked. The plan never injects into a race save;
   the disclosure slice decides whether the injector stamps the mark or refuses race saves.
3. **"Ran" is undefined for the seam.** An armed addon that received no verb, versus a verb
   executed. The plan assumes any received verb marks the save. Settled: R3E-08 marks the
   save at the seam's arming, at the in-game test runner and at the autorun hook, which
   covers every verb; no verb marks on its own (OV-33).
4. **"Identical saved games" (6.4) is not reachable byte for byte across two flown
   sessions**: explicit-UT warps land near the UT and flight physics is not repeatable. The
   plan uses a canonical diff with a pinned, reasoned mask (T-05, T-27); byte identity is
   headless only (T-23). Settled: the masked comparison (question 2, answered 2026-11-16:
   (a)), RACE-4 is the one whole-save lane (OV-05), and the headless byte-identity test is
   R3W-29's (OV-20).
5. **The seam's `LoadGame` bypasses the main menu** (`run.py:1978-1979`), as other mods
   can. A site restore tied to the main menu would miss it. RACE-5 drives both routes; the
   plan assumes R2 restores on the loaded save's gate, not on MAINMENU. Settled: SITES-2
   (R2-13) drives both routes against RACE-0's values, and `ParsekRaceBoot.OnSceneRequest`
   calls `RaceSites.Reconcile` on every scene request, the main menu included (OV-04,
   OV-51).
6. **15.14 misses gates the first commits meet:** the OnSave / OnLoad characterization
   goldens, the hlib per-verb tables and their source-sync cells, the lane catalog
   regeneration, the registry growth rule, the batch tally pins, `INTERIM_PIN_IDS` and the
   multi-category `GROUP`. Listed in section 7.
7. **Registering `raceFormat` forces a full frozen v2 golden folder**
   (`SaveFormatGoldenGateTests.cs:43-73`, `:133`): a `persistent.sfs` and a `formats.txt`
   listing every format, not only a race file. The plan supplies the driver (T-01); R1-12
   writes `v2` and R3E-04 adds `v3`. Settled: R1-12 registers both rows (`race-link`,
   `race-exchange`) and writes `v2` with what R1 writes (a race save, `race.cfg`,
   `player.cfg`, `local.cfg`; both rows at 1); R3E-04 registers nothing, bumps nothing and
   adds `v3` (a standing, its payload, an own mirror); both generators run through T-01's
   driver (OV-15).
8. **A recursive fixture glob** (`OptimizerTransferCohesionTests.cs:521-530`) would read rival
   payload placed under `harness/fixtures/saves/`. Race folders live in
   `harness/fixtures/race/`.
9. **Several `RunTests` per spec are allowed** (corrected 2026-11-15; the plan said one):
   `hlib.py:8321-8343` accepts more than one when each names exactly one category and the
   spec sets `batchVacuityOptOut` with a reason, and
   `L13-career-ground-truth-after-refly-and-f9.toml` flies two. Only the first is probed for
   vacuity, so the race hosts keep one comma-list batch each; the campaign stages use the rule
   to run `LedgerGroundTruth` beside a race category. Per-site values still come from
   `ListHandles kind=sites` (T-07, T-46).
10. **Known-gate 6:** a race save must be entered through the Space Center route
    (`design-autotest-command-seam.md:1010-1025`); the plan assumes `ParsekRaceScenario`
    shares `ParsekScenario`'s need, so every race lane loads with `scene=spacecenter`.
11. **Where the shared folder lives.** Design 11 does not say where the "temporary shared
    folder" lives. `harness/README.md:110-111` allows reads and writes under `harness/`,
    `automation/`, the target instance and the read-only dev install (corrected 2026-11-15:
    the plan said the instance only). A single-instance race lane uses `${raceShared}` =
    `<instance>/rs/<n>` (OV-02); a paired lane (T-54) shares
    `<umbrella>/automation/rs/<run>/<group>/`, outside both instances and inside the
    boundary. A folder elsewhere on disk (a real sync client's folder) stays on the owner
    list.
12. **The design has no seam surface for the race** (verbs, read kinds, a harness-side
    folder step). This plan adds `RaceSetup`, `RaceCommand`, three `ListHandles` kinds and
    one harness step (T-06), which the step grammar does not have today. Settled: the names
    and argument names are this plan's; `RaceCommand action=status` lands in R1-08,
    `RaceSetup action=create` in R1-10 and `action=join` in R1-11, T-12 adds `set-folder`
    and the remaining tables, T-19 adds `sync`, `offline` and `online` (OV-01).
13. **The analyzer never sees the rival cache** (`SaveDirectoryLoader.cs:62` reads only
    `Parsek/Recordings`). No offline check covers rival payload; the plan adds none and the
    import refusals carry that load.

## 10. Questions for the owner

1. **Test races and tool marks.** Answered 2026-11-15: "Yes, as labelled test games", option
   (b): a test game flag only the test tools can set (R1-23: the seam's create step or T-48's
   fixture writer, never the setup dialog), shown to every player, under which
   the test-tools mark does not zero the score (section 9 item 1).
2. **The whole-save isolation lane compares saves with a small masked list of time values.**
   Options: (a) accept a canonical comparison where only listed time values may differ,
   each with a written reason (recommended); (b) insist on byte-identical saves, which
   forces a session where no time passes and so cannot see a rival flag or a rival landing.

   Answered 2026-11-16 by the owner: (a). The two saves are compared as identical except for
   a fixed, listed set of clock values, applied in T-05 and T-27.
3. **Two game copies racing on one PC.** With the parallel runner's copies, a lane can run two
   copies writing one folder at the same moment. Options: (a) build it as an operator lane
   (recommended: the only proof of two live writers short of your two-PC test); (b) leave
   concurrency to the two-PC play test.

   Assumed until the owner says otherwise: (a); T-34 stays optional. The parallel runner it
   builds on is on main (pull request #2592).
