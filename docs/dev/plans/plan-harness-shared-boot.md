# Shared boot: several harness lanes in one KSP process

Status: BUILT 2026-12-21 behind `run.py --shared-boot`, first flown 2026-12-22, ON for the daily tier
since 2026-12-30 (`tier_runner.SHARED_BOOT_TIERS`), off everywhere else. Section 8 says what a tier's
lanes must show before it is turned on for them, and what the daily ones showed.

Code: `harness/lib/sharedboot.py` (pure rules), `harness/run.py` (`SharedSession`, `SharedLane`,
`SharedBoot`), `harness/tools/shared_boot_plan.py` (the eligible set), and the seam's
`FlushAndQuit stay=` (`TestCommandFlushAndQuit.cs`, `ParsekTestCommandAddon.SharedBoot.cs`).

## 1. The idea

Every lane boots KSP, loads its save, runs its steps and quits. The boot tests nothing. When several
lanes need the same install with the same settings, they can fly in one process: boot once, then for
each lane stage its save, load it, run its steps, save, and go back to the main menu. The player does
the same whenever he leaves one save and opens another, so Parsek must already keep saves apart.

The rule that makes it safe to use: **only a clean PASS from a shared boot counts. Anything else is
decided by a flight alone.** A leak from one lane to the next can then cost time, but it cannot invent
a red, and section 5 lists what is done so that it cannot hide one.

## 2. What a lane pays outside its own work (measured)

Runs of December 2026 from the results archive on the owner's PC.

| Part | Runs | Median (p10 / p90), s |
|---|---|---|
| KSP start to MAINMENU, stock-minimal | 539 | 30.6 (26.3 / 46.8) |
| KSP start to the first seam receipt | 539 | 31.4 (27.1 / 47.9) |
| Before launch, plain lane | 750 | 5.0 |
| Before launch, lane with injected recordings | 101 | 19.8 |
| Before launch, lane with a ledger seed | 26 | 23.9 |
| First LoadGame | 539 | 8.8 (7.1 / 12.2) |
| Quit | 539 | 0.7 |
| Offline analyzer / log validation (concurrent) | 600 | 18.0 / 17.4 |
| Post-quit copy | 600 | 0.11 (p90 0.52) |

The boot, by its largest silent gaps (means): the two DLCs 8.1, kRPC's service scan 4.6, the main menu
scene 4.3, the planetary system 2.2, Unity before the first assembly 2.1. Part, texture and config
loading are small (KSPCommunityFixes' fast loader and the ModuleManager cache already do that work),
so dropping unused parts would gain about 2 s and change what is tested.

- Stock KSP, cannot move: Unity start, the DLC bundles, the planetary system, the main menu scene.
- Moved: kRPC's scan reads its documentation XML again for every procedure. The harness hides those
  files for the boot (`harness/lib/krpcdocs.py`); the scan alone went from 8.1 s to 0.3 s in a bench
  under mono. Expected in game: 4 to 4.5 s per boot, not yet measured there.
- Moved: each verifier `dotnet test` discovers all 52,500 tests to run one or two. The scripts now
  name the one class (`PARSEK_TEST_ONLY_CLASS`, `Source/Parsek.Tests/TestShardFramework.cs`). In a
  bench project of 50,001 cases that took one `dotnet test` from 41.9 s to 5.0 s on a cloud machine,
  and the log validation class of the real assembly under mono from 68.2 s to 0.8 s. On the PC the two
  verifiers and the injector remain to be timed.
- Not worth it: staging by hard link (the copies are small); a warm verifier process (once discovery
  is gone, the rest is process start, and the two already run side by side and behind the next lane).

What is left is about 27 s of boot per lane.

## 3. Which lanes, and what it saves

`python harness/tools/shared_boot_plan.py` computes this from the committed specs. On 2026-12-21:

- 878 lanes, 338 may share (daily 23, nightly 132, operator 183), in 47 boots of at most 8.
- 291 boots saved. At 27 s per boot minus 2 s per lane change (the return to the main menu took 0.7 to
  0.8 s in the four archived `ExitToMainMenu` runs, plus the copy and polling): **about 2.0 h of a full
  run**, 0.8 h of nightly, 0.1 h of daily. A full run's lanes sum to 53.7 h, so this is about 4 percent.

Excluded, by reason: 228 drive `RunTests`, 181 fly a mission, 51 inject recordings, 26 export the
render manifest, 16 run the part parity sweep, 11 move the cursor or take the focus, 9 drive
`Rewatch`, 5 `ExitToMainMenu`, 11 others.

- `RunTests`: in-game tests call test hooks that reset process-wide state, so what follows them in the
  process is not a clean start. The largest group left; a later version could put ONE such lane LAST in
  a boot, which needs no trust in what it leaves behind.
- Injected recordings: `inject-recordings.ps1` refuses while KSP holds KSP.log open.
- Multiplayer lanes: a paired lane, one with `[fixture.race]` (staging wipes the shared folder the live KSP
  reads) and one with a `harness` step fly alone.
- `expectedFail` lanes: their red is the wanted result, and a red always flies again.

Two lanes may share a boot only with an equal `boot_key`: install, window size (`screenResolution`)
and stock settings (`kspSettings`), the things KSP reads once at start. The environment variables are
equal for every eligible lane.

## 4. Scenarios, step by step

### 4.1 Three lanes A, B, C, all green

1. The selection is reordered: A, B, C first (one boot key), then the lanes that fly alone.
2. A is staged and KSP launched as always. Its closing step goes out as `FlushAndQuit stay=flush`: the
   same save as a quit, logged `...; staying (shared boot)`, and KSP stays where it is.
3. A's outputs are copied to its private folder (the ordinary post-quit copy).
4. The harness sends its own `FlushAndQuit stay=menu` (id `shared-boot-menu`). The seam drops the warp
   and any mock window, loads MAINMENU past Parsek's scene-exit interceptor (no merge dialog, nothing
   saved), and answers OK once the menu held for five polls with no game loaded.
5. The harness waits for the answer, the journal's DONE and the "main menu settled" line, cuts A's part
   out of KSP.log and writes it over the copy's KSP.log. A's verifiers start on a worker.
6. B is staged: its save, truncated channel files, the settings sidecar baseline. No zombie check, port
   check or launch. The seam sees a command file shorter than what it had read, starts over at byte 0
   and forgets every id, the settings it had loaded and the log's rate limits.
7. B's `LoadGame` is a Cold load from the main menu, the same as in a fresh process
   (`LoadReconcilePolicy`), and `ParsekScenario.ResetSaveScopedSessionState` rebuilds every
   save-scoped static.
8. C is the last (no eligible lane follows, or the cap is reached): it gets a plain `FlushAndQuit` and
   the process ends as always.

### 4.2 B is red

B's verifiers run while C already flies. B's result is written as `INVALID(shared-boot-refly)` with the
verdict it would have had inside `sharedBoot`, and B goes to the END of the queue. Alone:

- red again: that red is B's verdict, with its ordinary retry policy; the log says `same verdict alone`.
- PASS: that PASS is B's verdict; the log says `LEAK SUSPECT` and names the lanes before it.

C is not flown again for B's sake: its own verdict rests on its own outputs.

### 4.3 KSP crashes or hangs in B, or a step is refused

The drive did not complete: KSP is ended, B is provisional, C boots a new KSP. The same when the return
to the menu fails: the lane that was ending is provisional although its own steps were green.

### 4.4 KSP dies while idle at the menu

The next lane finds the process gone before it stages anything and boots its own. No lane is charged.

### 4.5 Staging B fails because KSP still holds a file

KSP is ended and B is provisional. Alone, a real fixture fault refuses it as always.

### 4.6 Stop request, lost lock, exception, Ctrl-C

The live KSP is ended in every case. A provisional lane still waiting for its flight alone is named in a
`NO verdict` warning and the exit code is 1 (a lost lock writes its usual `instance-locked` row).

### 4.7 A lane with `relaunchAfter`, `--slot`, `--hold`, `--serial-verify`

The first is not eligible; the other three are refused on the command line. A parallel-runner child uses
the serial loop, so a shared boot there is later work.

## 5. How a leak could hide a red, and what stops it

| Leak | Guard |
|---|---|
| A static warns once per process; A used up the line that B forbids | B's `forbidden` patterns are also searched in the earlier lanes' part of the boot; a hit makes B's PASS provisional |
| Rate-limited lines held back because A printed the same key | the rate limits are forgotten between lanes |
| A required line that only the unload prints, where a lone lane would print a quit | the required patterns are checked again without the unload; one met only there makes the PASS provisional |
| B reads A's log lines | each lane gets the boot plus its own part only; a line the cut needs that is missing makes the lane provisional |
| B reads A's files | the ordinary staging replaces the save, the channel files, the results file and the sidecar |
| A state that makes B pass without doing its work | not guarded beyond B's own assertions; this is the remaining risk, and why the flag is off by default |

For the last row: the 109 process-wide statics that a save load does not reset are listed in
`scripts/session-reset-allowlist.txt`, each with its reason, and a gate reds on a new one that is not.

## 6. Memory

`RFF-8-c1-soak-ten-cycles` (run `2026-12-01_1710`) probed one process over ten rewind loads of a heavy
career: Unity's allocated memory grew by 37 MB, the managed heap by 11 MB, textures and objects not at
all. Eight lanes load different saves, which that lane did not measure, so the cap stays at 8 until a
flight has shown KSP's working set over a full boot.

## 7. What readers see

- `PASS` rows carry `sharedBoot {boot, index, after}`; their `wallSeconds` holds no boot, so a lane's
  duration in the run index is about 30 s shorter than alone. Tier plans read those medians: compare a
  lane only with runs of its own kind.
- Provisional rows have `mode = "shared-boot-provisional"`; the index, coverage, flake and duration
  readers skip them through `hlib.is_uncounted_result`. They are not archived; the collected logs of a
  provisional red are kept by collect-logs as for any other red.
- `flight_efficiency.py` leaves shared runs out: their KSP.log opens with a boot they did not all pay.

## 8. Before it is used for a tier

1. Fly one boot of 8 short lanes that are green alone. All 8 must be PASS or explained.
2. Compare each lane's verifier rows with its last run alone: the counts, not only the verdict.
3. Read KSP's memory after the eighth lane, and the boot and lane-change times from the log.
4. Fly the same 8 in reverse order. A lane green in one order only names a leak.
5. Plant one defect that a lane catches alone and see it caught at place 5 of a boot.

The daily tier, all five done: `docs/dev/autotest-status/2026-12-30-daily-shared-start.md`.

Later, each on its own evidence: parallel-runner children, one `RunTests` lane last in a boot, and
injected lanes once the injector can run beside a KSP at the main menu.
