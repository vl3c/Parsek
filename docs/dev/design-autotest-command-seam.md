# Design: ParsekTestCommands (M-A2 command seam)

Module M-A2 of the automated-testing initiative (`docs/dev/automated-testing-plan.md`
sections 3.1, 3.3, 11b). This is the "new data that persists" full-workflow design
doc the plan mandates for the command-file format. Implements the v1 command subset
only; the wire protocol is designed to carry the phase 3+ commands without a format
break.

---

## Problem

The automated-testing harness needs to drive a running KSP + Parsek instance from an
external Python orchestrator: boot the instance into a chosen save from the main menu,
change settings, start and commit recordings on purpose, run the in-game test batch, mark
mission checkpoints, and quit in a commit-safe way.
There is no control surface today. The in-game test runner is interactive-only
(`Ctrl+Shift+T`, `TestRunnerShortcut.Update`), and the plan's audit confirmed "no env
hooks exist anywhere in Source/Parsek". kRPC could drive some of this, but linking a
kRPC service against Parsek.dll entangles GPL and does not cover Parsek-specific
actions (commit, discard, rewind-invoke, merge-dialog answers) that kRPC never exposes.

We need a control channel that: needs no kRPC linkage (works headless-of-kRPC, no GPL
entanglement), is inert and unshippable in normal play, survives a mid-run KSP crash
without re-running a non-idempotent command, is human-readable and grep-able for
debugging, and whose parse/validate/dispatch logic is pure and xUnit-testable without
Unity.

## Terminology

- **Orchestrator**: the external Python process (M-A5 harness) that writes commands and
  reads responses. It is the ONLY writer of the command file and the ONLY reader of the
  response file.
- **Addon**: the in-game DDOL `MonoBehaviour` (`ParsekTestCommandAddon`) that polls the
  command file, executes commands on the Unity main thread, and appends responses. Runs
  only in the automation instance, only when env-gated on.
- **Command**: one line in the command file. Carries a unique **command id**, a **verb**
  (the action), and zero or more `key=value` **args**.
- **Verdict**: the terminal outcome the addon writes for a command id: `OK`, `ERROR`,
  `REJECTED`, `TIMEOUT`, or `INTERRUPTED`.
- **Journal**: an append-only write-ahead log (`.journal` file) recording per-command-id
  lifecycle phases (`CLAIMED` / `EXECUTED` / `DONE`). It is the durable at-most-once
  mechanism; it is NOT the response file.
- **Safe point**: a main-thread moment at which a command may execute: not the `LOADING`
  scene, not during a scene transition, scene has settled, and no in-game test batch is
  running. Each verb additionally declares a scene/state precondition.
- **Pump**: the per-frame step (in the addon's `Update`) that reads new command lines,
  makes a dispatch decision for the head command, and executes or defers it.
- **Reserved verb**: a phase 3+ command name the v1 parser recognizes by name but does
  not implement. It is rejected with a distinct reason so the orchestrator can probe
  capability, rather than being confused with a typo.

## Mental Model

```
  external orchestrator (Python)                 automation KSP instance
  -----------------------------                  -----------------------
  append command lines  ---------------------->  parsek-test-commands.txt
      (id, verb, args)                                     |
                                                           v  Update() pump (main thread)
                                              +--------------------------------+
                                              | 1. read new whole lines        |
                                              | 2. ParseLine  (pure)           |
                                              | 3. DecideDispatch (pure):      |
                                              |      Execute | Defer | Reject  |
                                              |      Interrupted (from journal)|
                                              | 4. journal CLAIMED  (WAL)      |
                                              | 5. run side effect (Unity)     |
                                              | 6. journal EXECUTED            |
                                              | 7. append response line        |
                                              | 8. journal DONE                |
                                              +--------------------------------+
                                                           |
  read/tail response lines <-------------------  parsek-test-responses.txt
      (id, verdict, payload)                     parsek-test-commands.journal (WAL)
                                                 parsek-test-commands.lock (session)
```

Strict FIFO: the pump only looks at the oldest not-yet-terminal command. If that command
must defer (its scene/state is not ready), later commands wait behind it until it runs or
times out. The orchestrator controls ordering by controlling append order.

At-most-once via a three-phase journal: execution happens ONLY on the transition from
"no journal entry for this id" to `CLAIMED` -> `EXECUTED`. If a crash leaves an id at
`CLAIMED` (side effect maybe-partially ran), the addon does NOT re-execute; it reports
`INTERRUPTED`. If a crash leaves an id at `EXECUTED` (side effect definitely ran, response
maybe not written), the addon does NOT re-execute; it just (re)writes the response and
marks `DONE`. A non-idempotent command therefore runs zero-or-one times, never twice.

## Data Model

All files live in the **KSP root** (`KSPUtil.ApplicationRootPath`), NOT next to the save.

### File location decision and justification

The four channel files sit at the KSP root with fixed names:

| File | Writer | Reader | Semantics |
|---|---|---|---|
| `parsek-test-commands.txt` | orchestrator | addon | append-only command log |
| `parsek-test-responses.txt` | addon | orchestrator | append-only verdict log |
| `parsek-test-commands.journal` | addon | addon (on restart) | append-only WAL |
| `parsek-test-commands.lock` | addon | addon | single-session guard |

KSP root, not save-scoped (`saves/<save>/...`), because:

1. **Discovery timing.** `RecordingPaths.TryGetSaveContext` resolves the save folder from
   `HighLogic.SaveFolder`, which is empty at the main menu and during early boot. The
   first commands an orchestrator sends (pin settings, or the `LoadGame` boot command)
   arrive before any save is loaded, so a save-scoped path cannot be resolved yet.
2. **FlushAndQuit from menu scenes.** FlushAndQuit must work with no game loaded (quit
   from the main menu). A save-scoped channel would be unreachable there.
3. **One channel per instance.** The orchestrator drives a single dedicated automation
   instance and selects the save via the `LoadGame` boot command (the boot channel;
   kRPC/TestingTools RPCs are not available at the main menu). A single fixed root-level
   channel is simpler than tracking which save is active.
4. **Multiple saves** are handled by the orchestrator sequencing load/quit, not by
   per-save files; the channel is per-instance, not per-save.

`KSPUtil.ApplicationRootPath` is always available (it is used unconditionally in
`RecordingPaths.TryGetSaveContext` before any save context), so the channel exists from
process start.

### Command line grammar

One command per line, newline (`\n`) terminated. Tokens are whitespace-separated
`key=value` pairs. Two keys are reserved and required first: `id` then `cmd`. Remaining
tokens are verb-specific args in any order. Example:

```
id=0001 cmd=SetSetting name=autoRecordOnLaunch value=false
id=0002 cmd=StartRecording
id=0003 cmd=RecordingState
id=0004 cmd=CommitTree
id=0005 cmd=RunTests category=RecordingInvariants
id=0005b cmd=RunTests category=SceneExitMerge isolated=true
id=0006 cmd=LoadGame save=DefaultCareer name=persistent
id=0007 cmd=MissionMark label=mun%20landing%20start
id=0008 cmd=FlushAndQuit
```

Grammar rules:

- `id`: orchestrator-generated token, unique across the whole run (monotonic integer or
  GUID). It is the ack correlation key and the journal dedup key. Ids must be unique
  across process restarts within one logical run; the orchestrator either uses
  monotonic-across-run ids or truncates the three channel files between runs (see
  Backward Compatibility). The id MUST be encoding-stable: because it is embedded VERBATIM
  (not re-encoded) into journal and response lines, a decoded id that would itself need
  percent-encoding is rejected at parse time (`REJECTED msg=malformed-id`). This closes two
  holes: a decoded space (`id=a%20b` -> "a b") would journal-tokenize to a shorter id "a" (a
  re-execution-after-restart mismatch), and a decoded newline (`id=a%0Ab`) would forge a
  journal line. In practice monotonic integers and GUIDs are always encoding-stable.
- `cmd`: the verb. Case-sensitive, exact match against the known-verb table. Like the id it
  must be encoding-stable (it is written raw into the `CLAIMED` journal line); an
  encoding-unsafe verb is `REJECTED msg=malformed-verb`.
- Optional `v=<n>`: protocol version, default `1`. Unknown keys are ignored (forward
  compatibility), so phase-3 verbs may add new keys freely.
- **Value encoding**: a value that contains whitespace, `=`, `%`, or a control character
  MUST be percent-encoded (`%20` for space, `%25` for `%`, `%3D` for `=`). The parser
  percent-decodes values. This keeps a value with spaces (a `MissionMark` label, a path)
  on one token. Numeric values use `InvariantCulture` (no locale commas).
  **NOTE FOR SPEC AUTHORS - this is a WIRE rule, not a TOML rule.** Everywhere this doc
  writes "(percent-encoded)" beside an argument it is describing the token that reaches
  the seam file, and `run.py` performs that encoding ITSELF when it writes the command
  line. A scenario spec therefore carries the RAW value:
  `args = { vessel = "Kerbal X Probe" }`, never `"Kerbal%20X%20Probe"`. Pre-encoding in
  the TOML double-encodes - the seam receives `Kerbal%2520X%2520Probe` and refuses
  `target-not-found` for a vessel the author named correctly.
- A line that does not end in `\n` is a partial write; the pump leaves it for the next
  poll and does not parse it.
- Blank lines and lines beginning with `#` are ignored (comments).

`ParsedCommand` (pure result of `TestCommandParser.ParseLine`):

```
struct ParsedCommand
    string     RawLine
    int        LineNumber          // 1-based position in the file
    string     Id                  // null if the id token was absent
    string     Verb                // null if the cmd token was absent
    Dictionary<string,string> Args // decoded values
    bool       ParseOk
    string     ParseError          // reason string when ParseOk == false
```

### Response line grammar

One line per terminal outcome, appended by the addon, newline terminated:

```
id=0002 cmd=StartRecording verdict=OK seq=2 ut=1234.5 recordingId=abc123
id=0004 cmd=CommitTree verdict=ERROR seq=4 ut=1240.0 msg=no-active-tree
id=0003 cmd=RecordingState verdict=OK seq=3 ut=1235.1 recording=true tree=abc123 points=812
id=0009 cmd=SetSetting verdict=REJECTED seq=9 msg=setting-not-whitelisted%20name%3Dfoo
id=0005 cmd=RunTests verdict=OK seq=5 ut=1300.0 passed=42 failed=0 skipped=3 results=parsek-test-results.txt
```

Fields: `id`, `cmd`, `verdict`, `seq` (monotonic per-process response counter, so the
orchestrator can order and detect gaps), `ut` (`Planetarium.GetUniversalTime()` when a
game is loaded, omitted otherwise), then verb-specific payload keys, then an optional
`msg` (percent-encoded free text; carries the reason for `ERROR`/`REJECTED`/`TIMEOUT`).
Values are percent-encoded and `InvariantCulture`-formatted, matching the command grammar
so one reader handles both.

**seq caveat (per-process, resets on restart).** `seq` is a per-PROCESS counter: after a
crash the restarted process starts `seq` from its base again, so a `seq` value the
orchestrator sees may be a GAP (a response it missed) OR a RESET (a fresh process
recounting). The orchestrator must not treat non-monotonic `seq` across a restart boundary
as a lost response; it correlates outcomes by command `id` (stable across restarts) and
uses `seq` only for ordering WITHIN one process run. A journal `session` change (or a
`LoadGame`/restart it initiated) marks the boundary where `seq` may legitimately reset.

**Orchestrator response contract (crash-recovery duplicates).** The addon normally writes
exactly one terminal response line per command id, but a crash AFTER the response append
and BEFORE the journal `DONE` leaves the id at `EXECUTED`; on restart the addon rewrites
the response line from `EXECUTED` (it cannot know the first append survived). The
orchestrator therefore treats the FIRST terminal response line for a given id as
authoritative and IGNORES any later duplicate line for that same id -- later duplicates are
crash-recovery rewrites, not new outcomes. (A rewritten line is byte-equivalent in verdict,
payload, AND msg -- the recovery re-emits the ORIGINAL terminal outcome stored on the
enriched `EXECUTED` journal line, see the Journal grammar -- only `seq` and `ut` differ, since
`seq` is a fresh per-process counter and `ut` is re-sampled at recovery time.)

### Journal line grammar (WAL)

Append-only, newline terminated. One line per phase transition:

```
id=0002 phase=CLAIMED seq=2 verb=StartRecording session=7f3a... t=17390512.884
id=0002 phase=EXECUTED seq=2 t=17390512.951 verdict=OK payload=recordingId%3Dabc123 msg=
id=0002 phase=DONE seq=2 verdict=OK t=17390512.960
```

`session` is `ParsekProcess.ProcessSessionId` (the AppDomain-lifetime GUID) so a journal
can be attributed to a specific process run. `t` is wall-clock seconds (InvariantCulture).

The `EXECUTED` line is ENRICHED: it stores the terminal `verdict`, the whole verb-specific
`payload`, and any `msg` so a crash-recovery replay at `EXECUTED` can re-emit the ORIGINAL
response line (true RewriteResponse), not a synthetic ack. The `payload` value is the
space-joined `key=encodedValue` list percent-encoded ONCE MORE so the whole list rides as a
single wire token (`payload=recordingId%3Dabc123`); an empty payload / msg is written as an
empty token (`payload=` / `msg=`). Because ids and verbs are encoding-stable (rejected at
parse time otherwise, see the command grammar), the id/verb embed verbatim and only the
payload/msg/verdict fields are encoded. On addon startup the journal is replayed into an
in-memory map `id -> highest phase seen`:

- id at `DONE`  -> already fully handled; skip (no re-execute, no re-respond).
- id at `EXECUTED` (no `DONE`) -> side effect ran; skip execution, re-emit the ORIGINAL
  terminal response from the stored `verdict`/`payload`/`msg` (byte-equivalent to the
  pre-crash response modulo `seq`/`ut`), append `DONE`. This recovers a crash or an IO
  failure between side effect and response. A pre-enrichment / torn `EXECUTED` line with no
  stored verdict falls back to an `INTERRUPTED msg=recovered-executed` ack.
- id at `CLAIMED` (no `EXECUTED`) -> crashed mid-execution; do NOT re-execute; write an
  `INTERRUPTED msg=interrupted-claimed` terminal response and append `DONE`.

Journal replay tolerates a TORN TRAILING LINE: a crash mid-append can leave a final journal
line without a terminating `\n`; replay ignores any trailing line that is not
newline-terminated (it was never durably committed), exactly as the orchestrator ignores a
torn trailing response line. Only whole, newline-terminated journal lines drive the phase
map.

**Durability threat model.** The journal's durability guarantee TARGET is
append-visible-on-process-kill: a newline-terminated line that was flushed before the KSP
process was killed (crash, `Application.Quit`, orchestrator SIGKILL) is visible on the next
process's replay. That is the scope the at-most-once mechanism defends. Full power loss /
OS crash (unflushed OS page cache lost) is explicitly OUT OF SCOPE: the automation instance
runs on a dev PC under a scheduled task, not a datacenter with fsync guarantees, and a
power-loss mid-append is treated like any torn trailing line (ignored) with no stronger
promise. We do not fsync every journal append.

### Lock file grammar

Single line written once on addon startup after the env gate passes:

```
session=7f3a... pid=48213 t=17390510.101 root=C:\...\KSP
```

Used only to detect two automation instances pointed at the same KSP root
(`DecideLockOwnership` pure predicate). A lock whose `session` matches our own
`ProcessSessionId` is ours (reclaim). For a foreign lock, ownership is decided by PID
LIVENESS, not by `t`: the addon probes whether `pid` is still a live process
(`Process.GetProcessById` succeeds and, where cheaply checkable, the process path matches a
KSP instance). A live foreign pid means another instance owns the channel; we stand down
(log Warn, do not consume). A dead foreign pid means the previous owner crashed; the lock is
reclaimed with a Warn. `t` is NOT the staleness primary -- it is a tie-break / log detail
only, because `t` is written once at startup and never refreshed, so a long-lived healthy
instance would look "stale" by `t` while a just-crashed instance would look "fresh". PID
liveness is the correct liveness signal; `t` is retained purely for human-readable logging
and as a last-resort tie-break when a PID cannot be probed.

### SetSetting whitelist

`SetSetting` may mutate ONLY the fields in an explicit allowlist, each mapped to a typed
parse-and-range check. There is no reflective "set any field": the dispatcher switches on
the whitelisted name and calls a typed setter, so the command is data, never code.

The **persistence route** column is load-bearing. 7 of the 12 whitelisted settings are
NOT authoritatively persisted through `GameParameters.CustomParameterNode` (the
2026-08-27 settings simplification retired `showCommittedFutureOverlays`,
`blockCommittedActions`, `autoBackupExistingSaves` and `transitedBodyRotationModeIndex`;
`verboseLogging`, `samplingDensity` and `ghostAudioVolume` became install-wide on
2026-09-26; `showRouteLines` went with the supply route overview line on 2026-11-12
-- SetSetting on any of the five retired names rejects `setting-not-whitelisted`): for
`verboseLogging`, `samplingDensity`, `ghostAudioVolume`, `writeReadableSidecarMirrors`,
`ghostRenderTracing`, `mapRenderTracing`, and `ledgerTracing`, the
`ParsekSettingsPersistence` sidecar
(`GameData/Parsek/settings.cfg`) is authoritative -- `ParsekScenario.OnLoad` calls
`ParsekSettingsPersistence.ApplyTo(ParsekSettings.Current)`, which OVERWRITES the
`GameParameters` values on EVERY save load. A dispatcher that only mutated the live field
would see its change silently reverted at the next save load (including a load driven by
the new `LoadGame` verb). So the dispatcher routes those tracked names through the
`ParsekSettingsPersistence.Record*` path (mirroring `UI/SettingsWindowUI.cs`, which does
the same), not through the `GameParameters` field alone.

| name | type | validation | field on `ParsekSettings` | persistence route |
|---|---|---|---|---|
| `autoRecordOnLaunch` | bool | true/false | `autoRecordOnLaunch` | GameParameters |
| `autoRecordOnEva` | bool | true/false | `autoRecordOnEva` | GameParameters |
| `autoRecordOnFirstModificationAfterSwitch` | bool | true/false | same field | GameParameters |
| `autoMerge` | bool | true/false | `autoMerge` | GameParameters |
| `verboseLogging` | bool | true/false | `verboseLogging` | GameParameters + `ParsekSettingsPersistence.Record*` |
| `ghostRenderTracing` | bool | true/false | `ghostRenderTracing` | GameParameters + `ParsekSettingsPersistence.Record*` |
| `mapRenderTracing` | bool | true/false | `mapRenderTracing` | GameParameters + `ParsekSettingsPersistence.Record*` |
| `ledgerTracing` | bool | true/false | `ledgerTracing` | GameParameters + `ParsekSettingsPersistence.Record*` |
| `writeReadableSidecarMirrors` | bool | true/false | `writeReadableSidecarMirrors` | GameParameters + `ParsekSettingsPersistence.Record*` |
| `samplingDensity` | int | 0..2 | `samplingDensity` | GameParameters + `ParsekSettingsPersistence.Record*` |
| `ghostAudioVolume` | float | 0.0..1.0 (InvariantCulture) | `ghostAudioVolume` | GameParameters + `ParsekSettingsPersistence.Record*` |

(Removed 2026-08-27 with their settings: `autoBackupExistingSaves`,
`showCommittedFutureOverlays`, `blockCommittedActions` -- behaviors permanently on --
and `transitedBodyRotationModeIndex` -- landing-body alignment pinned Loose via
`ParsekSettings.LandingBodyAlignmentMode`.)

An unknown name -> `REJECTED msg=setting-not-whitelisted`. A value that fails the typed
parse or range -> `REJECTED msg=setting-value-invalid`. The setter mutates the live
`ParsekSettings.Current` and, for a GameParameters-only setting, persists through the
existing `GameParameters.CustomParameterNode` save path on the next game save (which
`FlushAndQuit` forces), so no new serialization is added. For the 8
`ParsekSettingsPersistence`-authoritative settings, the setter ALSO calls the matching
`ParsekSettingsPersistence.Record*` so the value survives the next `ApplyTo` at save load;
without this, the tracing flags an automation run pins would silently revert at the next
save load, including a `LoadGame`.

### Known-verb table (v1 vs reserved)

- **Implemented (v1)**: `SetSetting`, `StartRecording`, `StopRecording`, `CommitTree`,
  `DiscardTree`, `RecordingState`, `RunTests`, `LoadGame`, `MissionMark`, `FlushAndQuit`.
- **Reserved (recognized, `REJECTED msg=not-implemented-v1`)**: `StartLoopPlayback`,
  `StopPlayback`, `EnterWatchMode`, `InvokeRewind`, `AnswerMergeDialog`, `KscAction`,
  `SealSlot`, `StashSlot`, `FlySlot`, `RouteCommand`, `MissionConfig`, `TimeJump`,
  `SimulateStockSwitchClick`, `CrashAfterJournalPhase`, `RunInvariantReport`.
- **Anything else**: `REJECTED msg=unknown-command`.

Reserving the phase-3 names now means the envelope (id/cmd/args, percent-encoding,
journal, verdicts) is designed once and the later commands slot in without a format break.

The table today is **68 implemented / 4 reserved**. `TestCommandVerbs.cs` is the authority
(`hlib.IMPLEMENTED_SEAM_VERBS` mirrors it as an ordered list, and a cell pins both lengths);
the updates below record how each verb arrived.

> Update (M-C1): the four verbs `InvokeRewind`, `AnswerMergeDialog`, `TimeJump`, and
> `KscAction` have since been promoted from Reserved to implemented; see
> `design-autotest-seam-verbs-c1.md`. The v1 contract above is kept as the historical record.

> Update (M-C1.1): a further verb, `SaveGame` (an in-process persist of the current game
> for the M-B3 R6 persist-before-reload script), was later added as a NEW implemented verb
> - it was never in the reserved list above, so it is additive rather than a promotion. See
> the M-C1.1 follow-ups section of `design-autotest-seam-verbs-c1.md`.

> Update (M-C2): three EVA verbs - `EvaExit`, `EvaBoard`, `PlantFlag` - were added as NEW
> implemented verbs (additive, never reserved). See `design-autotest-eva-missions.md`.

> Update (EVA-4): a fourth EVA-family verb, `EvaChuteDeploy` (arm a kerbal's personal
> parachute through the same public `ModuleEvaChute.Deploy()` both stock player paths call,
> bounded-wait for the canopy to be VERIFIED open, and optionally hold through the descent
> until the kerbal is LANDED/SPLASHED and ALIVE), was added the same additive way, bringing
> the implemented table to 19. It is the FIRST EVA verb in the `DEFERRED_SEAM_VERBS` family:
> its `awaitDown` stage holds the FIFO head for the kerbal's whole chuted descent, so the
> 540 s per-step cap governs it. Its dispatch precondition is FLIGHT plus the same `not-eva`
> defer `PlantFlag` / `EvaBoard` use. Forensics + decompile evidence in
> `todo-and-known-bugs.md` ("EVA-4 - atmospheric mid-flight EVA + kerbal personal chute").

> Update (R12): scene routing. Roadmap item R12 closes Cause C ("scene entry is
> two-valued") in two independent pieces, delivered below as **A1** (an additive `scene=`
> ARGUMENT on the existing `LoadGame` verb) and **A2** (a new additive verb
> `ExitToSpaceCenter`), plus **B** (`SimulateStockSwitchClick`), which is a PROMOTION out of
> the reserved list above rather than an addition to it. The three together bring the
> implemented table to 21 and the reserved list to 10.

> Update (the loop lanes): three further PROMOTIONS out of the reserved list above, each
> the same strict shape as R12/B (wire token byte-identical, only the response changes).
> `MissionConfig` (arrival-validation lane, 2026-08-06) arms/disarms a committed mission's
> loop playback through the production `MissionStore.SetLoopEnabled`, taking the table to
> 22 implemented / 9 reserved. `StartLoopPlayback` and `EnterWatchMode` (player-workflow
> lane, 2026-08-08) close the flight-scene half that arming only prepared: warp to the
> looped mission's next faithful departure through the Missions window's own path
> (`TryBuildLoopUnitForSelection` -> `ComputeNextRelaunchUT` ->
> `ParsekFlight.FastForwardToEventUT`; DEFERRED, and completed on the LEAD-adjusted LANDED
> UT, because that production call lands 15 s BEFORE lift-off), then enter ghost watch mode
> with the entry VERIFIED by read-back (`IsWatchingGhost && WatchedRecordingIndex ==
> target`) - `EnterWatchMode` is a silent-failing TOGGLE, so an unverified call would report
> a false OK, and re-issuing it on the already-watched index would EXIT watch mode. That
> brings the table to **24 implemented / 7 reserved**. `StopPlayback` deliberately stays
> reserved: teardown is `FlushAndQuit`'s job, so a stop verb would be a second, weaker
> owner of it. ONE VERDICT OUTLIER A SPEC MUST BE WRITTEN AGAINST: the shared
> `unknown-tree` refusal carries `REJECTED` on `StartLoopPlayback` / `EnterWatchMode` (a
> no-side-effect lookup miss) but `ERROR` on `MissionConfig` (pre-existing), so a spec
> asserting a bad-tree refusal must match `expect` PER VERB - the harness subkind is
> `driver-arg` either way, because `hlib._SEAM_REFUSAL_SUBKINDS` maps the msg token and
> never reads the verdict.

> Update (PVS-1, 2026-11-29): `EnterWatchMode` also takes optional camera framing args,
> `distance=<metres>` (1 to 100000), `pitch=<degrees>` (-89 to 89) and `heading=<degrees>`
> (-360 to 360), applied to `FlightCamera` once watch entry is observed, or at once on an
> already-watching call (the toggle short-circuit runs first, so a repeat call re-frames the
> camera without exiting watch). A bad value is `REJECTED distance-arg-invalid` /
> `pitch-arg-invalid` / `heading-arg-invalid`; an applied framing logs `enterwatchmode camera
> framing set: index=... distance=... pitchDeg=... headingDeg=...` read back from the camera
> before stock's own pitch clamp runs. The framing is not stored in the watch controller's
> per-mode camera state, so a later automatic camera-mode change can restore that mode's
> remembered distance. In a far watch, a Mission Rewatch included (EVA-27, 2026-12-28; a plain one since
> 2027-01-01, lane PVS-1), the verb frames the ghost already watched and refuses any other
> `REJECTED far-watch-active`.

> Update (ships at every window, 2026-12-24): `EnterWatchMode` also takes `rec=<recording id>`,
> as `FarWatch op=start` / `op=markermenu` / `op=iconmenu` do, and on all of them `rec=` and
> `index=` name a PLAYBACK ROW (`PlaybackRows.All`): the committed list, then the rows of the
> further ships of a looped flight that has several under way at once. A further ship's row has
> the id `<recording id>#ship<n>` (n from 1; the recorded flight's own row has the plain id), so
> `rec=<recording id>#ship1` names the second ship. No row with that id is `REJECTED rec-unknown`
> (subkind `driver-arg`): the ship count follows the mission's loop settings, and a row exists
> from the moment the loop units are built, also before its ship has left (then the watch
> itself refuses, with no live ghost). `EnterWatchMode` with both `index=` and `rec=` is
> `REJECTED index-arg-invalid`. `tree=` still picks the lowest watchable row of the tree, so the
> recorded flight's before a further ship's. `FarWatch op=start via=recordings|timeline` refuses
> a further ship with `index-invalid`: those tables list recordings, and a ship has no row
> there. `ListHandles` lists recordings only, never ships.

> Update (watch lanes, 2026-11-22): `tree=` on `MissionConfig`, `StartLoopPlayback` and
> `EnterWatchMode` also takes a TREE HANDLE (`TestCommandTreeHandle`): `first` / `latest`
> (the first / last committed tree in `RecordingStore.CommittedTrees` order, the save's
> order) or `name:<mission name>` (`MissionStore.DisplayNameForTree`, case-insensitive,
> exactly one match), resolved before the verb reads the arg and logged as `tree handle
> resolved: verb=... handle=... tree=<id>`. A miss is `REJECTED tree-handle-no-trees` /
> `tree-handle-no-match` / `tree-handle-ambiguous` on all three verbs (subkind
> `driver-arg`). A plain tree id is not a handle and passes through unchanged. Watch-lane
> contract: `design-autotest-harness-core.md` -> "Attended hold mode (watch lanes)".

> Update (GS-12, ghost-replay Tier C item 12, 2026-09-24): `MissionConfig` gained an optional
> `unit=<sec|auto>` (applied only on an enable, like `intervalSeconds`; `auto` is
> `LoopTimeUnit.Auto`, whose overlap cadence reads the global auto-loop interval, so an
> interval sent beside it is not written; anything else is `REJECTED unit-arg-invalid`,
> subkind `driver-arg`), three reply keys (`unit`, `overlapCadenceSeconds` - the TRUE
> launch-to-launch period after the 20-instance cap, the only witness of that cap on a
> mission loop because the builder applies it before the engine's own `Loop cadence` check
> - and `autoLoopIntervalSeconds`), and it now calls the idempotent
> `MissionStore.EnsureDefaultsForTrees` before resolving `tree=`, so a tree committed in-run
> is addressable without a Missions-window draw first. All additive; the wire token and
> every pre-existing key are unchanged.

> Update (2026-12-23, reworded 2026-12-24): `MissionConfig` takes an optional `olderClock=<UT|true|false>` (applied only
> on an enable; anything else is `REJECTED older-clock-arg-invalid`, subkind `driver-arg`). A UT
> puts the loop where the first load of an older save at that UT puts it
> (`Mission.LoopTrueWindowsFromUT`, and `LoopRules107FromUT` with it): the run under way then is finished on the 1.0.5 clock, and
> today's timing follows. `true` leaves the date out, as a 1.0.5 save holds the loop, so a SaveGame
> and a LoadGame make the hand-over. The reply reads the unit that flies at the current UT. No
> player path sets it. Additive.

> Update (M-A7): one further verb, `ExportRenderManifest`, added the ADDITIVE way (never
> in the reserved list above, like `SaveGame` and the EVA family), bringing the table to
> **25 implemented / 7 reserved**. It flushes the armed render-composition recorder's
> accumulation to `parsek-render-manifest.txt` in the KSP root and answers OK with the
> written path plus the record counts, so a lane can take the manifest at a MEASURED
> instant instead of provoking a scene bounce to reach the auto-flush - which would change
> the very composition being measured. SINGLE-PHASE (the flush plus one safe-write are
> synchronous, so there is nothing to wait for), no args, precondition `AnyScene` because
> the recorder is a DontDestroyOnLoad addon that accumulates in every scene. Its one
> refusal is `REJECTED msg=manifest-not-armed`, deliberately not a defer: the arm gate is
> the `PARSEK_RENDER_MANIFEST` env var read once at Awake, so waiting could never turn it
> into a success. See `design-autotest-render-composition.md`.

> Update (the map-view pair): two further verbs, `EnterMapView` and `ExitMapView`, added
> the ADDITIVE way (the reserved list above never carried a camera / scene-presentation
> verb), bringing the table to **27 implemented / 7 reserved**. They exist because of a
> MEASURED instrument gap and not a wish. Everything Parsek draws on the map surface is
> gated on the map being OPEN, and no seam verb ever opened it:
> `GhostTrajectoryPolylineRenderer.Driver.LateUpdate`'s second statement is
> `if (!MapView.MapIsEnabled) return;`, so on EVERY render-composition lane flown to date
> the ownership-PUBLISH half of the pipeline never ran once - zero `Polyline frame:`
> summaries across a whole flight - while the INTENT half, driven from `ParsekFlight`'s
> per-frame update, ran map-open or not. A lane that never opens the map therefore
> measures intent and reports it as a draw. Full forensics:
> `RC-OWN-DRAW-HALF-IS-MAP-GATED` in `todo-and-known-bugs.md`.
>
> **Contract.** No args in v1 (camera focus / zoom were considered and left out: the
> draw-half evidence a lane reads is the manifest plus the tracer lines, and neither is a
> function of where the map camera points). Precondition `RequiresFlight` - the map view
> is a FLIGHT overlay, the same reason `SimulateStockSwitchClick` carries that row for the
> click that lives on it, and TRACKSTATION's planetarium is a different scene with its own
> always-on map that `MapView.EnterMapView` does not drive. IDEMPOTENT: an already-open
> map answers `OK alreadyOpen=true` without calling stock at all, and the exit mirror
> answers `OK alreadyClosed=true`; the OK payload is `mapOpen` plus that flag, and the flag
> is present in BOTH values so a lane can tell "my step opened it" from "it was already
> open" rather than from an absent key.
>
> **SINGLE-PHASE, and this is a decompile fact rather than a convenience.** KSP 1.12.5's
> `MapView.EnterMapView()` delegates to the instance `enterMapView()`, whose body assigns
> `MapIsEnabled = true` and fires `GameEvents.OnMapEntered` SYNCHRONOUSLY before returning;
> the deferred `Invoke("endEnterMapTransition", transitionDuration)` that follows only
> disables the UI cameras and does not gate `MapIsEnabled`. `exitMapView()` is the mirror -
> its FIRST statement is `MapIsEnabled = false`. So the very property the polyline Driver
> gates on is truthfully readable on the line after the call, there is nothing to wait for,
> and a deferred shape would invent a wait that does not exist (the `MissionConfig` /
> `SimulateStockSwitchClick` shape, no `TryComplete*` counterpart, no `DeferralBudget` row).
> Every stock refusal path is synchronous too, so a false read-back is a FINAL answer.
>
> **Refusals, and the verdict split a spec's `expect` must be written against.**
> `REJECTED msg=map-view-unavailable` is the ONE pre-call gate (`MapView.fetch` is null, so
> stock was never called). Everything after the call is `ERROR`: `map-not-entered` /
> `map-not-exited` when the call ran and the read-back still disagrees, and
> `map-view-threw` when it threw. That is exactly where `SimulateStockSwitchClick` draws
> the line - REJECTED for every gate it evaluates before calling stock,
> ERROR for `switch-refused-by-stock` / `switch-threw` after - and `EnterWatchMode`'s
> post-call `watch-not-entered` is ERROR too. A REJECTED on a post-call decline would claim
> the seam declined to act, when it acted and the GAME declined. Stock declines silently on
> three paths - `ConstantMode`, `MissionSystem.AllowCameraSwitch(CameraMode.Map)` false,
> and `HighLogic.CurrentGame.Parameters.Flight.CanUseMap` false - so the read-back is the
> only honest verdict source, and the decline CLASS is deliberately not re-derived: naming
> a cause we did not observe could disagree with the one that actually fired (the
> `EnterWatchMode` discipline). The two directions never share a decline token, so a spec
> pinning `map-not-entered` can never match an exit that declined, and the throw token is
> kept apart from both because a throw is a different investigation. No
> `_SEAM_REFUSAL_SUBKINDS` rows were added for these four tokens (the `ExportRenderManifest`
> precedent): they ride the coarse `driver-verdict-mismatch` until a lane's forensics ask
> for finer routing.
>
> **Why the exit mirror ships with it.** Not teardown: `FlushAndQuit` saves and quits
> regardless of camera mode, and the render-composition manifest's scene-exit flush does
> not care whether the map was open. It ships so a map-open lane can CLOSE the map again
> before flight-scene steps that behave differently under the overlay -
> `SimulateStockSwitchClick` already has to call `MapView.ExitMapView()` itself after
> switching, and `EnterWatchMode` drives the flight camera. Harness roles: both are
> `world-mutating` on the tail axis (stock's enter takes an `InputLockManager` control lock
> on the live vessel - `EnterWatchMode`'s argument verbatim) and `recording` on the
> post-mission gating axis (their OK is a read-back of the game's camera mode, never a
> claim about a kerbal's physical state). The two axes disagree by design.

> Update (the logistics verbs): two further PROMOTIONS out of the reserved list above -
> `SealSlot` and `RouteCommand` - the FIFTH and SIXTH strict ones (wire token
> byte-identical, only the response changes). They take the table to **30 implemented /
> 5 reserved**. (The count crossing 27 -> 28 on the way is `InvokeRewindToLaunch`, which
> landed additively without an update note of its own; the reserved list was unchanged
> by it.)
>
> **What they close, and it is a MEASURED wall rather than a wish.** No driven lane could
> create or operate a supply route, so every committed route fixture in the suite is a
> HARVEST of a hand-flown session (`fixtures/saves/depot-route-recorded`, the suite's only
> committed Active route, exists for exactly this reason - see the B27 amendment on
> roadmap G1). The cause was a chain of two: route candidacy required a FULLY SEALED tree until 2026-12-27
> (`RouteCandidateFinder.IsTreeFullySealed` - every recording at `MergeState.Immutable`),
> and an automated profile ending on a flight-class terminal leaves `CommittedProvisional`
> members behind BY DESIGN, so no automated mission produces a sealed tree; and sealing is
> a player action with no seam path. H35's own spec header documents its fixture as
> deliberately not a candidate for this, and `ROUTE-CANDIDACY-GATED-ON-SEAL-NO-SEAM-PATH`
> in `todo-and-known-bugs.md` names promoting `SealSlot` as fix road (1). Both verbs are
> that road.
>
> **Why the OTHER two slot names stay reserved.** `FlySlot`'s mechanism is already
> driveable under a different name - `InvokeRewind` IS the re-fly - and a second spelling
> would make the wire token ambiguous about which half of the timeline machinery a spec
> exercised, the identical argument that kept `InvokeRewindToLaunch` a separate verb
> rather than an `InvokeRewind` mode. `StashSlot` has no consumer: nothing in the suite
> needs to OPEN a slot, only to close one.
>
> Full contracts below (`#### SealSlot` and `#### RouteCommand`).

> Update (StashSlot, 2026-09-27): the SEVENTH strict PROMOTION out of the reserved list
> (wire token byte-identical, only the response changes), taking the table to **44
> implemented / 4 reserved**. The paragraph above kept it reserved because "nothing in the
> suite needs to OPEN a slot"; that stopped being true with the owner ruling of 2026-09-27
> that a separation slot follows its vessel through the crew's own EVA and re-board
> (`docs/parsek-rewind-to-separation-design.md` section 1.6). RF-18 proves the walk live,
> but its pod stack is the FOCUS slot ending Orbiting - a stable leaf the default
> Unfinished Flights predicate excludes - so it has no Fly button until the player presses
> the per-row Stash, and no driven run could press it. `StashSlot rp= slot=` is that button
> (`UnfinishedFlightStashHandler.TryStash`); its first consumer is
> `RF-20-stashed-eva-slot-refly`. `FlySlot` stays reserved for the reason above. Full
> contract below (`#### StashSlot`).

> Update (PartAction / RevertToLaunch, 2026-10-12): two ADDITIVE verbs, taking the table to
> **50 implemented / 4 reserved**, for the remaining vessel-name claims (design
> `design-vessel-and-mission-names.md` 15.3): `PartAction button=undock|decouple|controlfrom
> [part=] [pid=]` presses one button of one part's stock right-click menu, and `RevertToLaunch`
> is stock's Revert to Launch outside a Re-Fly session. `RenameVessel` moves from
> `RequiresFlight` to a new `RequiresVesselScene` row (FLIGHT or the Tracking Station). Full
> contracts below (`#### PartAction`, `#### RevertToLaunch`). `LoadGame` gains an optional
> `focusPid=<pid>`: fly the save's vessel with that persistentId instead of the save's
> `activeVesselIdx` (the Tracking Station Fly button is a persistent save plus
> `FlightDriver.StartAndFocusVessel(save, index)`, and a save written outside FLIGHT stores
> `activeVessel = 0` because `FlightState(Game)` reads `FlightGlobals.ready`). Parsed before the
> save is read (`focus-pid-arg-invalid`; `focus-pid-scene-conflict` beside `scene=`), resolved
> over the save's protos (`focus-pid-not-found`, `focus-pid-ambiguous`), written into the loaded
> game's `activeVesselIdx` before the route is decided, and logged `loadgame focus pid= idx=
> name='..' saveActiveVesselIdx=`. All four refusals are arg-class; the first two deterministic.
> Mirrored by `LoadGameFocusPidSourceSyncTests`; lane `VN-6-ts-rename-then-decouple`.

> Update (PartAction ISRU / lab buttons, 2026-10-17): no new verb (the table stays **53
> implemented / 4 reserved**). `PartAction` gains `button=deploy|retract|startconverter|
> stopconverter|experiment|labprocess|labtransmit|inspect` (all REQUIRE `part=`), an OPTIONAL
> `converter=<ConverterName>` for the converter pair, an OPTIONAL `all=true` that presses every
> candidate (a craft carries four drills), the answer fields `converter=`, `state=` and `count=`
> (appended last), and six refusals (`partaction-converter-arg-unexpected`,
> `-all-arg-invalid`, `-all-arg-unexpected`, `-converter-not-found`, `-experiment-no-data`,
> `-lab-method-missing`), so a lane can drive a drill, a converter, a science lab and an
> experiment like a player. Contract below (`#### PartAction`).

> Update (WarpToUT detach / PartAction radiators, 2026-10-17): no new verb (the table stays
> **53 implemented / 4 reserved**). `WarpToUT` gains an OPTIONAL `detach=true`: the same warp,
> answered OK as soon as its first ladder step is applied, then stepped from the addon's Update
> until it drops to 1x at `ut`, so later steps act DURING the warp (a player toggling a converter
> in rails warp). `PartAction` gains `button=radiatoron|radiatoroff` (`ModuleActiveRadiator`
> Activate / Shutdown), the reading `radiator:cooling=0|1` in `state=`, the refusal
> `partaction-radiator-not-found`, and four appended answer fields `packed= warpIndex= warpRate=
> ut=`. New WarpToUT refusal `warp-detach-invalid`. Contracts below (`#### WarpToUT`,
> `#### PartAction`).

> Update (PartAction labprocess value / inspect snapshot, 2026-10-17): no new verb (the table
> stays **53 implemented / 4 reserved**). `labprocess` no longer reflects into the private
> `sendDataToLab`: with no results page up it opens one through the experiment's own
> `ReviewDataEvent`, writes the page's `labValue` itself (`UpdatePageLabValue()`), and refuses a
> zero value or a vessel with no lab able to take the datum BEFORE the send (stock's labValue
> is written only by the dialog's `SetPage` and never saved, so the old reflected send stored 0
> data after any load and still burned the subject's lab slot). `inspect` gains OPTIONAL
> `expectSnapshot=true rec=<recordingId> [tolerance=<abs>]`, comparing the part's
> `ModuleScienceLab` with the recording's end snapshot. `-lab-method-missing` is gone; new
> refusals `-expect-snapshot-arg-invalid`, `-snapshot-arg-unexpected`,
> `-expect-snapshot-needs-rec`, `-rec-arg-invalid`, `-tolerance-arg-invalid`,
> `-unknown-recording`, `-lab-not-active-vessel`, `-lab-page-missing`, `-lab-value-zero`,
> `-lab-unavailable`. Contract below (`#### PartAction`).

> Update (PartAction activate, 2026-10-28): no new verb. `PartAction` gains `button=activate`
> (REQUIRES `part=`): an engine's "Activate Engine", the `Activate` `KSPEvent` of
> `ModuleEngines` (KSP 1.12.5 decompiled: `[KSPEvent(guiActive = true, guiName =
> "#autoLOC_6001382")] public virtual void Activate()`, the key reading "Activate Engine";
> `ModuleEnginesFX` inherits it). It ignites the engine without staging, so a lane fires a solid
> booster whose stage also holds a parachute without deploying it (RW-7). Candidates come from
> `ModuleEngines` modules only (a radiator on the same part carries an `Activate` too); the
> reading `engine:ignited=0|1` joins `state=`; new refusal `partaction-engine-not-found`.
> Contract below (`#### PartAction`).

> Update (PartAction chute, 2026-10-28): no new verb. `PartAction` gains `button=chute`
> (REQUIRES `part=`): a parachute's "Deploy Chute", the `Deploy` `KSPEvent` of `ModuleParachute`
> (KSP 1.12.5 decompiled `[KSPEvent(guiActive = true, guiName = "#autoLOC_6001348")]`). It arms the
> chute without staging, so a lane lights a solid booster (`activate`) and lands under the chute
> (RW-11). Candidates come from `ModuleParachute` modules only; a named part carrying none refuses
> `partaction-parachute-not-found`. Contract below (`#### PartAction`). Since 2026-12-24 a part whose
> chute RealChute replaced counts too: the press is `RealChuteModule`'s own "Deploy Chute"
> (`GUIDeploy`, answered as `event=GUIDeploy`), and `state=` gives one `chute:state=` per canopy, its
> `depState` (`STOWED` until it opens) (ASR-11).

> Update (PartAction runtest, 2026-10-31): no new verb. `PartAction` gains `button=runtest`
> (REQUIRES `part=`): a test subject's "Run Test", the `RunTestEvent` `KSPEvent` of
> `ModuleTestSubject`, live only while an accepted part-test contract has the part under test.
> It completes such a contract on the pad without lighting the engine (RW-17). A generic
> button: the ordinary event lookup finds it, and no live button refuses `event-unavailable`.

> Update (PartAction explode, 2026-10-28): no new verb. `PartAction` gains `button=explode`
> (REQUIRES `part=`, no `all=true`: `partaction-all-arg-unexpected`): stock's `Part.explode()` on the
> one part carrying the name (explosion FX, then `Die()`, so `onPartDie` and, for a crewed part,
> `onCrewKilled` fire as on an impact). Not a part-menu button: it lets a lane end a part
> deterministically when a physics impact may miss it (RW-7's pod). Candidates are the named
> parts (as for `inspect`); an unknown part refuses `partaction-part-not-found` and no active vessel
> `partaction-no-active-vessel`, both before anything is destroyed; `event=explode`, `state=` empty.

> Update (PartAction servomax / servomin, 2026-11-20): no new verb. `PartAction` gains
> `button=servomax` / `button=servomin` (REQUIRE `part=`): a Breaking Ground hinge's or rotation
> servo's "Maximum Angle" / "Minimum Angle", the `MaximumAngleAction` / `MinimumAngleAction`
> `KSPAction` of `ModuleRoboticServoHinge` / `ModuleRoboticRotationServo` (KSP 1.12.5 decompiled),
> invoked as an action group fires it (`KSPActionParam(None, Activate)`); the PAW has no such
> button (its target-angle slider is a field). The servo then drives itself to the soft limit over
> later frames, so `state=` reads the commanded `servo:target=<F2>`. Candidates come from those two
> modules only; a named part carrying neither refuses `partaction-servo-not-found`. It moves a servo
> during a recording so the ghost's servo followers can be read on the replay (SRV-1).

> Update (PartAction rotoron / rotoroff, 2026-11-21): no new verb. `PartAction` gains
> `button=rotoron` / `button=rotoroff` (REQUIRE `part=`): a Breaking Ground rotor's "Engage Motor" /
> "Disengage Motor", the `MotorOnAction` / `MotorOffAction` `KSPAction` `ModuleRoboticServoRotor`
> inherits from `BaseServo` (KSP 1.12.5 decompiled; `EngageMotor()` / `DisengageMotor()`, not a
> toggle, unlike the rotor's own `MotorPowerAction`), invoked the same way. The motor then spins
> the rotor up to its `rpmLimit` (or lets it spin down) over later physics frames, so `state=` reads
> the commanded `rotor:engaged=0|1 rpmLimit=<F2>` (`torqueLimit=<F2>` appended 2026-11-21, when
> `rotoron` learned to raise the torque limit stock zeroes at a FLIGHT start). Candidates come from that module only; a named
> part carrying none refuses `partaction-rotor-not-found`. It spins a rotor during a recording so
> the recorder's RPM read and the ghost's rotor spin can be read on the replay (SRV-2).

> Update (CrewTransfer, 2026-10-17): one ADDITIVE verb, taking the table to **53 implemented / 4 reserved**,
> for the crew-across-vessels coverage (crew moved between two pods of a docked pair):
> `CrewTransfer kerbal= part=` runs stock's own crew transfer inside the active vessel. Full contract
> below (`#### CrewTransfer`).

> Update (`LoadGame playerLoad=true`, 2026-10-20): no new verb (the table stays **53
> implemented / 4 reserved**). `LoadGame` gains an OPTIONAL `playerLoad=true` that makes the load
> the player's load of a save file (`docs/dev/design-load-restores-the-save.md` 4.1): after
> `GamePersistence.LoadGame` returns a compatible game and before the route's scene request, the
> applier fires stock's `GameEvents.onGameStatePostLoad` with the loaded game's node, as stock's
> F9 and Load paths do, so the next `OnLoad` classifies a save-file load. Without it nothing
> changes. New refusal `player-load-arg-invalid`. Contract below
> (`#### LoadGame playerLoad=true`).

> Update (`LoadGame backupFault=fail`, 2026-11-06): no new verb. `LoadGame` gains an OPTIONAL
> `backupFault=fail` that arms a one-shot fault for the next first-time pre-Parsek backup, so
> the PPB-3 lane can drive the backup hold (todo PRE-PARSEK-BACKUP-HOLD) without a full disk.
> New refusal `backup-fault-arg-invalid`. Contract below (`#### LoadGame backupFault=fail`).

> Update (`LoadGame loadFault=<phase>`, 2026-12-05): no new verb. `LoadGame` gains an OPTIONAL
> `loadFault=<phase>` that makes the next OnLoad throw entering that phase, so the LFH-1 lane can
> drive the load-fault hold (todo COLD-LOAD-FAULT-SAVES-EMPTY-CAREER). New refusals
> `load-fault-arg-invalid` and `load-fault-not-from-main-menu`. Contract below
> (`#### LoadGame loadFault=<phase>`).

> Update (`unscoredConfirm=continue|cancel`, 2026-12-23): no new verb. `LoadGame` and `RaceSetup`
> gain the answer to a race's warning that its flights would not score in this install (multiplayer
> R1-20), `cancel` when left out. New refusals `unscored-confirm-arg-invalid`, `content-differs` and
> `content-not-confirmed`. Contract below (`#### LoadGame and RaceSetup unscoredConfirm=`).

> Update (`mods=`, 2026-12-24): no new verb. `RaceSetup action=create` takes the gameplay mods of the game
> (multiplayer R1-28), `all` when left out. New refusals `mods-missing`, `mods-not-allowed`
> and `content-table-missing`, new payload keys `mods` and, of a join, `gameModsChanged`. Contract in
> `#### RaceSetup`.

> Update (`InvokeRewind reflyFault=ship-missing`, 2026-12-27): no new verb. `InvokeRewind` gains an
> OPTIONAL `reflyFault=ship-missing` that makes the Re-Fly wait for a ship no save holds
> (`RewindInvoker.ArmAutomationShipMissingFault`, armed seam only, taken by that Re-Fly's post-load
> phase), so lane RF-31 can fly a Re-Fly that fails after its load; the step then ends
> `ERROR rewind-failed`. Absent, nothing changes. Any other value is
> `REJECTED msg=refly-fault-arg-invalid`. Mirrored by `InvokeRewindFaultSourceSyncTests`.
> Since 2026-12-31 `ReFlyRevert choice=retry` takes the same argument (lane RF-48): the restarted Re-Fly fails
> after its load, and the step ends `ERROR reflyrevert-wrong-destination` at the Space Center. With another
> `choice` it is `REJECTED msg=refly-fault-arg-invalid`.

> Update (`liveFlight=save`, 2027-01-01): no new verb. `InvokeRewind` and `InvokeRewindToLaunch`
> gain an OPTIONAL `liveFlight=save`: the step runs while a flight is being recorded, as a player's
> click does, and the product saves that flight first (`LeaveFlightSettle`, recorder design 14.1).
> It lifts `recording-active` and nothing else. Where stock refuses a switch the step ends
> `ERROR rewind-failed`, and KSP.log has the `[LeaveFlight] Leaving the flight refused:` line with
> stock's status. Absent, nothing changes. Any other value is `REJECTED msg=live-flight-arg-invalid`.
> Mirrored by `InvokeRewindLiveFlightSourceSyncTests`. A ship whose recording a lane ended with
> `StopRecording`, `CommitTree` or `DiscardTree` is not asked for stock's word.

> Update (CycleVessel, 2026-10-22): one ADDITIVE verb, taking the table to **54 implemented / 4
> reserved**, to live-prove GC-4 (PR #2156: inside physics range a ghost map marker is a LOADED
> vessel, and stock's `[` / `]` vessel cycle switched to it with `ForceSetActiveVessel`).
> `CycleVessel direction=next|prev [forceGhost=true]` is one press of the cycle keys, run through
> the cycle Prefix's own body after its key read (`VesselCycleReFlySwitchPatch.RunCycle`); the
> optional `forceGhost=true` then calls `ForceSetActiveVessel` on a ghost marker to witness the
> backstop. Full contract below (`#### CycleVessel`); lane `GC-4-vessel-cycle-skips-ghost-marker`.

> Update (PickUpFlag, 2026-11-04): one ADDITIVE verb, taking the table to **60 implemented / 4
> reserved**, for the recorded flag pick-up (owner ruling 2026-11-04, plant once and record
> pick-ups; todo LOOP-REPLAY-REPLANTS-REMOVED-FLAG). `PickUpFlag` (no args) makes the active EVA
> kerbal take down the nearest real flag through stock's own `FlagSite.PickUp`, so Parsek's
> `FlagPickUpCapturePatch` records the `FlagPickedUp` event as for a player. Full contract below
> (`#### PickUpFlag`); lane `FLG-1-pickup-rewind`.

> Update (DumpMapGeometry / MapCamera, 2026-11-11): two ADDITIVE verbs, taking the table to **62
> implemented / 4 reserved**, the map and Tracking Station picture instrument
> (`docs/dev/design-map-geometry-dump.md`). `DumpMapGeometry label=` writes
> `Screenshots/<label>.map.json`, the geometry the map DREW in one frame (every ghost orbit line,
> polyline leg, forward arc and route leg as body-relative world-space vertices, every body and
> the camera), the structural twin of a `CaptureScreenshot` PNG under the same label.
> `MapCamera focus= [pitch=] [heading=] [distance=]` frames the stock map camera on a body so a
> picture is reproducible. A new dispatcher scene class, `RequiresMapScene` (FLIGHT or
> TRACKSTATION; defer token `not-in-map-scene`). Full contracts below (`#### DumpMapGeometry`,
> `#### MapCamera`). Wired the same day to the picture lanes TP-1..TP-8, which flew green
> (85 views). Follow-up (flown green the same day, runs `2026-11-11_2236` .. `_2250`): `MapCamera hold=<seconds>` holds the head after the
> settle so stock's orbit-line fade finishes before the picture, and an orbit line in the dump is
> drawn only at stock fade opacity above 0 (additive `opacity` / `drawMode` keys).
> 2026-12-24, for lane FW-41: `MapCamera recording=<id> [copy=oldest|newest]` focuses a ghost's map
> vessel instead of a body.

> Update (NewGame, 2026-10-25): one ADDITIVE verb, taking the table to **59 implemented / 4
> reserved**, so stage CS-0 of the scripted campaign program can start from a genuine stock New
> Game. `NewGame mode=SCIENCE_SANDBOX|CAREER|SANDBOX preset=Easy|Normal|Moderate|Hard save=` quits
> the Space Center to the main menu the way its pause menu does, replaces `saves/<save>` (keeping
> `Ships/`) and runs the main menu's own four create-and-start calls with
> `GameParameters.GetDefaultParameters(mode, preset)`. Full contract below (`#### NewGame`).

> Update (AlarmJump, 2026-10-25): one ADDITIVE verb, taking the table to **57 implemented / 4
> reserved**, to live-prove GC-13 (todo GC13-ALARM-JUMP-BYPASSES-SWITCH-RULES: the stock Alarm
> Clock dialog's Jump switched vessels outside every Parsek switch rule). `AlarmJump
> vessel=|pid= [jump=shown|always|never]` adds a stock alarm bound to the vessel, fires it through
> stock's own `TriggerAlarm` (the message dialog spawns), reads the Jump button and presses stock's
> own `OnJump`. Full contract below (`#### AlarmJump`); lane `AJ-1-alarm-jump-refused-in-refly`.

> Update (EvaSeatBoard / EvaSeatLeave, 2026-10-24): two ADDITIVE verbs, taking the table to **56
> implemented / 4 reserved**, to live-prove the owner ruling of 2026-10-24 (a kerbal leaving an
> external command seat is an EVA, never an Undock; recorder fix ccb8a33). `EvaSeatBoard` seats
> the active EVA kerbal in the nearest free external command seat through stock's own
> `KerbalSeat.BoardSeat` (the seat's Board action; 2026-10-25, was `KerbalEVA.BoardSeat`);
> `EvaSeatLeave` makes the seated kerbal of the active vessel leave through
> stock's own `KerbalEVA.OnDeboardSeat`. Neither takes an arg. Full contract below
> (`#### EvaSeatBoard / EvaSeatLeave`); lane `SEAT-1-seat-dismount-eva`.

> Update (LaunchSiteProbe, 2026-10-25): one ADDITIVE verb, taking the table to **58 implemented / 4
> reserved**, to live-prove GC-9 (todo GC9-LAUNCH-SITE-CLEAR-RECOVERS-CLAIMED-VESSEL: stock's
> launch-site clear recovered a vessel a committed future flight holds). `LaunchSiteProbe` presses
> Launch on an OBSTRUCTED site through stock's own buttons (the editor's, or the Space Center
> launch-site picker's), reads the launch-site-clear dialog stock raises and presses one of its
> buttons through the button's own callback. Full contract below (`#### LaunchSiteProbe`); lane
> `LS-1-launch-site-clear-claimed-vessel`.

> Update (ReadVesselResources, 2026-10-16): one ADDITIVE verb, taking the table to **52 implemented /
> 4 reserved**, the first read of what is really in a vessel's tanks (todo
> HARNESS-VERBS-FOR-TIMELINE-OPS, roadmap TC-1): `ReadVesselResources pid=|rec= [resources=]
> [expect=] [tolerance=] [expectSnapshot=]` sums the named vessels' tanks in FLIGHT, the Space
> Center or the Tracking Station and compares the sum with an expectation. Full contract below
> (`#### ReadVesselResources`); lane `RC-1-docked-transfer-rewind-tanks`.

> Update (DriveVessel, 2026-10-15): one ADDITIVE verb, taking the table to **51 implemented / 4 reserved**,
> for the D4 `hysteresis` claim (owner ruling 2026-10-15, RF1-HYSTERESIS-WITNESS-WAS-A-LOAD-RACE):
> `DriveVessel wheelThrottle= seconds=` holds the active rover's wheel throttle for a span of game
> time, so a recording sees a vessel really move on the surface. Full contract below
> (`#### DriveVessel`); lane `RVR-21-rover-drive-surface-hysteresis`.

> Update (RenameVessel, 2026-10-11): one ADDITIVE verb, `RenameVessel name= [pid=]`, taking
> the table to **48 implemented / 4 reserved**. A player's accept in the stock rename dialog for
> one live vessel, so Parsek's vessel-name capture runs as in play (vessel names, design
> `design-vessel-and-mission-names.md` 15.3). Full contract below (`#### RenameVessel`).

> Update (ReFlyRevert, 2026-10-07): one ADDITIVE verb, `ReFlyRevert choice= target=`,
> taking the table to **47 implemented / 4 reserved**. The Esc menu's Revert during a live
> Re-Fly session, through the stock pause menu and revert option into Parsek's Re-Fly revert
> dialog, answered with the chosen button (todo HARNESS-VERBS-FOR-TIMELINE-OPS, roadmap TC-1).
> Full contract below (`#### ReFlyRevert`).

> Update (the Tracking Station route, 2026-11-30): two ADDITIVE verbs,
> `GoToTrackingStation` and `LeaveTrackingStation`, taking the table to **68 implemented / 4
> reserved**. The in-session Space Center <-> Tracking Station scene change a player makes
> with the building click and the Leave button, which `LoadGame scene=trackstation` (a COLD
> save load) cannot reach. Full contract below (`#### GoToTrackingStation /
> LeaveTrackingStation`).

> Update (MemoryProbe, 2026-11-30): one ADDITIVE verb, `MemoryProbe label= [collect=]`,
> taking the table to **69 implemented / 4 reserved**. One reading of process memory, live
> Unity object counts, Parsek's store sizes and the save folder's footprint, logged as one
> `memprobe` line a leak soak judges across repeated cycles (lane RFF-8, the `soak` row).
> Full contract below (`#### MemoryProbe`).

> Update (TrackingStationTerminate and DifficultySettings, 2026-12-27): two ADDITIVE verbs,
> `TrackingStationTerminate pid=` and `DifficultySettings [fundsGain=] [scienceGain=] [repGain=]
> [fundsLoss=] [repLoss=] [crewRespawn=] [allowNegative=]`, taking the table to **78 implemented / 4
> reserved** (from 76). A player's Terminate in the Tracking Station, and
> a player's change of the career sliders in stock's own difficulty dialog. Full contracts below
> (`#### TrackingStationTerminate`, `#### DifficultySettings`); lanes `TSD-1` / `TSD-2` and `DIF-1` to `DIF-3`.

> Update (TrackingStationWarpToSpawn and `CycleVessel key=`, 2026-12-27): one ADDITIVE verb,
> `TrackingStationWarpToSpawn rec=`, taking the table to **79 implemented / 4 reserved**: a ghost's
> popup in the Tracking Station and its `Warp to Spawn` button, lane `TSW-1`. `CycleVessel` gains
> `key=true`, the press of `[` / `]` through stock's own `VesselSwitching.Update`, lane `SWK-1`. Full
> contracts below (`#### TrackingStationWarpToSpawn`, `#### CycleVessel`).

> Update (SetVesselOrbit, 2026-12-19): one ADDITIVE verb, `SetVesselOrbit pid= op=shift|restore
> [dSma=] [dInc=]`, taking the table to **76 implemented / 4 reserved** (MenusKey took it to 75).
> A NON-active orbiting vessel's orbit set on rails by stated deltas, and put back (todo
> LSD5-SEPRATRON-NO-PUSH, lane LSD-5: a route's start station moved off its orbit and back). Full
> contract below (`#### SetVesselOrbit`).

> Update (SetVesselOrbit op=phase, 2026-12-20): one ADDITIVE op on the same verb, `op=phase
> dDeg=<deg>` (the table stays **76 implemented / 4 reserved**): a station moved along its own
> orbit without changing it, so two stations fall out of step (lock plan step 3, lane LSD-7).
> Contract below (`#### SetVesselOrbit`).

> Update (SetVesselOrbit op=lift, 2026-12-31): one ADDITIVE op on the same verb, `op=lift alt=<m>`
> (the table is unchanged): a non-active vessel that STANDS on the ground put onto a circular orbit,
> what a teleport mod does to it (todo UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT, lane PRB-2).
> Contract below (`#### SetVesselOrbit`).

> Update (KrashPractice, 2026-12-28): one ADDITIVE verb, `KrashPractice op=start|restart|end|over`,
> taking the table to **80 implemented / 4 reserved** (TrackingStationWarpToSpawn took it to 79).
> A KRASH practice flight through KRASH's own calls (lane KRASH-1). Full contract below
> (`#### KrashPractice`).

> Update (Alarms, 2026-12-29): one ADDITIVE verb, `Alarms op=add|delete|list`, taking the table to
> **81 implemented / 4 reserved**. Alarms of the stock Alarm Clock set, deleted and read back
> (lanes RF-34 to RF-36: a rewind keeps every alarm). Full contract below (`#### Alarms`).

> Update (RaceCommand, 2026-12-22): one ADDITIVE verb, `RaceCommand action=status`, taking the
> table to **82 implemented / 4 reserved**: what Parsek knows of the multiplayer race of the loaded
> save, and the seats of its shared folder (multiplayer R1-08, R1-09). Full contract below
> (`#### RaceCommand`). T-12 adds `action=set-folder` and T-19 `action=sync`, `offline` and `online`
> (2026-12-23) and `sync now=true` (2026-12-24), no verb.

> Update (RaceSetup, 2026-12-22): one ADDITIVE verb, `RaceSetup action=create`, taking the table
> to **83 implemented / 4 reserved**: a multiplayer race made in a shared folder, with the save it
> is played in (multiplayer R1-10). R1-11 adds `action=join`, no verb. Full contract below
> (`#### RaceSetup`).

> Update (MenusKey, 2026-12-14): one ADDITIVE verb, `MenusKey op=press|bind|status`, taking the
> table to **75 implemented / 4 reserved** (CheatTeleport took it to 74). The Parsek menus key
> pressed as a real key (a posted WM_KEYDOWN / WM_KEYUP read back through Unity's input),
> rebound as stock's Settings Apply rebinds it, and read (todo PARSEK-MENUS-KEY, lanes KEY-1 /
> KEY-2). Full contract below (`#### MenusKey`).

> Update (CheatTeleport, 2026-12-08): one ADDITIVE verb, `CheatTeleport op=orbit body= sma=
> [confirm=]`, taking the table to **74 implemented / 4 reserved** (FrameProbe took it to 73). A player's Set Orbit teleport
> through the teleport test mode's player scope and intercept, so its confirm dialog opens as for
> the Alt+F12 button; `confirm=1` presses Teleport and answers once the replay ran off the
> timeline (todo CHEAT-TELEPORT-TEST-MODE, lane CHEAT-2). Full contract below
> (`#### CheatTeleport`).

> Update (CheatTeleport, 2026-12-09): one ADDITIVE op, `op=orbit-direct` (the same call outside
> the player scope; single-phase; no implemented-verb count change).

> Update (CheatTeleport, 2026-12-28): one ADDITIVE op, `op=position-direct body= at= [alt=]` (stock's Set Position to the pad, the
> runway, the grounds beside the pad or a named surface object, outside the player scope; single-phase; no implemented-verb count change).

> Update (CleanVessel, 2026-12-02): one ADDITIVE verb, `CleanVessel pid= guid=`, taking the
> table to **72 implemented / 4 reserved** (Rewatch took it to 71). Stock's own auto-clean of a
> named non-active, unloaded vessel on the home world in FLIGHT: the one recovery a game makes
> while a Re-Fly session is live, so a lane can recover a stage during a Re-Fly (todo
> ABANDONED-STAGE-REFLY-RECOVERY-LANE). Full contract below (`#### CleanVessel`).

> Update (FrameProbe, 2026-12-08): one ADDITIVE verb, `FrameProbe label= [frames=]`, taking
> the table to **73 implemented / 4 reserved**. N frames of frame time, the ghost map vessel
> count, the engine ghost states and the per-frame cost of the map presence drive, the
> map-render Director and the icon placement pass, logged as one `frameprobe` line (map icons
> plan step 12, the cost check; lane GUI-9, todo MAP-ICON-COST-CHECK). Full contract below
> (`#### FrameProbe`).

> Update (PlaceBeside, 2026-11-30): one ADDITIVE verb, `PlaceBeside targetPid= | crew=
> distance=`, taking the table to **70 implemented / 4 reserved**. The active vessel put in
> orbit a few metres from another vessel through stock's own Rendezvous cheat, so a rescue
> lane reaches a stranded pod without a rendezvous flight (lane RSQ-5). Full contract below
> (`#### PlaceBeside`).

> Update (KscMarkerRecover, 2026-10-04): one ADDITIVE verb, `KscMarkerRecover pid=`, taking
> the table to **48 implemented / 4 reserved**. The third recovery a player makes, from the
> Space Center without entering the Tracking Station: the vessel's stock KSC marker, opened
> and its Recover pressed. Full contract below (`#### KscMarkerRecover`).

> Update (TrackingStationRecover, 2026-10-03): one ADDITIVE verb, `TrackingStationRecover
> pid=`, taking the table to **47 implemented / 4 reserved**. `Recover` presses the flight
> scene's button, which only ever recovers the ACTIVE vessel; a lane that spawns a chain
> tip, leaves flight and then recovers the spawned vessel the way a player does from the
> Space Center needs the stock Tracking Station path. Full contract below
> (`#### TrackingStationRecover`).

> Update (the D18 player-action pair, 2026-10-01): two ADDITIVE verbs, `RealSpawn rec=`
> and `Recover pid=` (the reserved envelope never carried a spawn or a recovery verb),
> taking the table to **46 implemented / 4 reserved**. They give the D18 cells where the
> PLAYER acts on a ghost chain a driven subject (todo D18-REALSPAWN-RECOVER-SEAM-VERB-PAIR):
> `RealSpawn` presses the Real Spawn Control row's "Warp" (a `Ready` row) for one recording and
> answers the spawned vessel's pid, `Recover` presses the flight scene's stock Recover
> button for the active vessel. Full contract below (`#### RealSpawn / Recover`).

> Update (DeleteRecording, 2026-09-02): one further ADDITIVE verb, `DeleteRecording
> index=<n>` - the SaveGame / EVA / ExportRenderManifest shape, never in the reserved
> envelope (which carried no recording-deletion verb). It takes the table to **31
> implemented / 5 reserved**; the reserved list is unchanged.
>
> **What it closes: AUTOMATION-GAP-KSC-TABLE-DELETE.** The Space Center delete path
> (`RecordingStore.DeleteRecordingFull`, whose Removing / Removed notifications the
> `ParsekKSC` host shifts its index-keyed ghost state from) had no driven caller: the
> subscriber that stopped a KSC delete from leaving every ghost above the row playing its
> neighbour's trajectory was pinned headlessly and never exercised in the scene it was
> written for. The Recordings table's delete is an IMGUI button, and the seam had no
> recording-mutation verb below `DiscardTree`.
>
> **Deliberately wider than the button on one axis.** The table's "X" was offered only on
> ghost-only rows, which no fixture carries and no driven step can make. The removal the
> lane exists to drive is a MID-LIST one under living ghosts, which an appended ghost-only
> row can never be, so the verb takes any committed index. It is NOT wider in what it calls: every route is a
> production entry point (see the contract below).
>
> Full contract below (`#### DeleteRecording`). **REMOVED 2026-09-26** with the table's
> delete button (recordings are never player-deletable); the section below records the
> removal.

> Update (the GUI census, 2026-09-10): TWO further ADDITIVE verbs, `CaptureScreenshot
> label=<name> [superSize=<1-4>]` and
> `UiAction op=<open|close|tab|complexity|rect|describe> ...` - the
> SaveGame / ExportRenderManifest / ListHandles / WarpToUT shape, never in the reserved
> list above, so neither is a promotion and the implemented table moves alone: **35
> implemented / 5 reserved**.
>
> They exist because a GUI review had no evidence surface AT ALL, and both halves of that
> gap are measured rather than argued. First: the always-collect leg has copied
> run-window files out of `<instance>/Screenshots/` into `results/<runId>_shots/` since V3
> (`hlib.select_run_screenshots`, 64-file / 256 MB caps) and `tools/contact_sheet.py` has
> rendered whatever it found there - but nothing ever WROTE a file, because the only
> screenshot path in the game is the player's F1 key. That tool's own empty-state text
> ("no screenshots captured (the V4 capture verbs feed this)") has been the literal truth
> on every run to date. Second: every Parsek window's open flag is only ever written by a
> player click - the toolbar callback for the main window, then one button per sub-window -
> so an unattended run draws NOTHING and a capture verb on its own would have photographed
> an empty scene. One verb without the other buys nothing.
>
> `CaptureScreenshot` is the only TWO-PHASE verb in the seam whose completion is a FILE
> poll, and the two-phase shape is not optional: `ScreenCapture.CaptureScreenshot` returns
> immediately and Unity encodes the PNG at the end of a later frame, so a single-phase OK
> would claim a file that may not exist and the NEXT step (another capture, a window close,
> a scene exit) would race the write. `UiAction` was two-phase in exactly two of its six
> ops - `open` and `rect`, whose read-back only means something after a frame has been
> DRAWN - and single-phase in the other four, including the one that LOOKS deferred; the
> census-ops update above takes it to twelve ops, eleven of them state-changing and
> therefore two-phase, with only `describe` and `dialog` (which write nothing) single-phase
> alongside `close` / `tab` / `complexity`. See its section for all of it. Full contracts
> below (`#### CaptureScreenshot`, `#### UiAction`).
>
> NO NEW PLAYER-FACING SURFACE, which is a house rule rather than a preference: `UiAction`
> writes the same fields the existing buttons write and reads them back. It adds no window,
> no button and nothing reachable in a normal game; the only production entry points it
> calls are `ParsekUI.SetUiComplexityMode` and `ApplyPendingUiComplexityModeIfAny`.

> Update (the GUI census, the missing ops, 2026-09-11): SIX further `UiAction` OPS and
> one new arg on an existing verb - and **NO new verb, so the table does not move: 36
> implemented / 5 reserved**. `UiAction` goes from six ops to twelve:
> `op=<open|close|tab|complexity|rect|describe|pointer|find|expand|target|picker|dialog>`,
> and `AnswerMergeDialog` gains `dialog=<merge>`.
>
> WHY, measured rather than argued. A code-derived inventory of every player-facing
> surface (105 of them) against the two census runs found 22 with a picture. The missing
> ones fall into three classes, and only one of them is a lane problem: (1) the fixture
> lacked the data, (2) the state needs a CLICK the seam cannot make - an expanded row, a
> populated Structure window, a group picker, the Logistics link picker, (3) the surface is
> outside the GUI-tree recorder by construction - 21 stock `PopupDialog`s, the overlays,
> and every tooltip, which only paints with a pointer over a control. Classes 2 and 3 are
> what these ops close.
>
> `pointer` is the only op in the seam that reaches OUTSIDE the process, and there is no
> alternative: `Input.mousePosition` is read-only and `Event.current.mousePosition` is
> filled from it, so the four hover-dependent surfaces (the IMGUI hover style,
> `GUI.tooltip`, the `TooltipEchoBox` strip, `DisabledHoverEcho`) cannot be reached from
> managed code at all. It moves the OS cursor with `user32!SetCursorPos` and then confirms
> from `Input.mousePosition` that the move reached Unity. `find` exists because a spec
> cannot know a control's pixels (layout depends on the rect, the complexity mode, the
> save's row counts and the skin), so a lane asks by TEXT and chains the answer's centre
> into `pointer` through the R10 `${stepN.cx}` mechanism. `expand` / `target` / `picker`
> poke the same fields and call the same openers the buttons do - the `UiAction` argument,
> unchanged. `dialog` is the read-only half a PNG cannot carry.
>
> AND ONE DEFECT FIXED, found by the same inventory: three `MergeDialog` spawn sites shared
> one popup NAME while `AnswerMergeDialog` selects its button BY ORDER, so a live
> pre-switch decision dialog could have had its merge action invoked by a step that
> believed it was concluding a re-fly. The pre-switch dialog now carries
> `MergeDialog.PreSwitchDialogName`, and `FindPopupByName` looks up exactly the dialog the
> arg names.
>
> `preswitch` is deliberately NOT an answerable `dialog=` value, checked in the mirror
> direction rather than assumed: that verb completes on answer-applied AND the post-answer
> scene settling out of FLIGHT (`TestCommandMergeAnswer.DecideAnswerCompletion`), while the
> pre-switch buttons end in `FlightGlobals.SetActiveVessel`, which for a LOADED target
> changes no scene at all - so answering it through that verb would hold the FIFO head
> until the budget expired and then report a timeout over an answer that landed. The popup
> is reachable for INSPECTION through `UiAction op=dialog`, which is what a census needs of
> it. Risk 8 in `design-autotest-seam-verbs-c1.md` is the entry this closes.
>
> Update (GUI-P1, the playback tick box, 2026-09-14): ONE further `UiAction` OP and **NO
> new verb and no new arg KEY, so neither table moves: 36 implemented / 5 reserved**.
> `UiAction` goes from twelve ops to thirteen with
> `op=playback state=<true|false> [recording=<id>]`.
>
> It exists because the GUI-P1 ruling gave the per-recording playback tick box of the
> Recordings tab a MUCH wider meaning - "no ghost appears ANYWHERE": the flight ghost, the
> map icon, the orbit line, the Tracking Station row, the TS non-proto atmospheric marker
> and the map trajectory polyline. Five of those six are surfaces a unit test cannot see,
> so the only proof available is a lane that unticks the box and then looks - and nothing
> in the seam could tick it. The box is a plain `GUILayout.Toggle` whose handler calls
> exactly one method, so this op calls the same one: `RecordingStore.
> SetRecordingPlaybackEnabled`, THE single writer of `Recording.PlaybackEnabled` that all
> four affordances (per-row, select-all header, the two group / chain-block headers) route
> through. The `UiAction` argument, unchanged - no synthesised input, no new surface, and
> no second writer of the field.
>
> `state=` is REQUIRED here, unlike on `op=expand` where an absent one means `true`: this
> op is driven BOTH ways by design (off to prove a hidden ghost stays hidden, on to prove
> it comes back), so a defaulted direction would silently run the opposite half of a
> lane's check. `recording=` is OPTIONAL and its absence is the affordance that buys the
> lane: it flips EVERY recording, the select-all header's own path, which is the only form
> a COMMITTED spec can write because a RecordingId is save-specific - the
> `op=expand key=all` rule exactly. Full contract below (`#### UiAction`).

> Update (the GUI census, half two, 2026-09-11): ONE further ADDITIVE verb,
> `DumpGuiTree label=<name>`, the same shape again - never in the reserved list, so the
> implemented table moves alone: **36 implemented / 5 reserved**.
>
> It closes the half a picture cannot carry. An IMGUI window has no retained widget tree,
> no `GameObject` hierarchy and no accessibility surface: the only artefact of a window is
> the pixels it drew that frame, so a screenshot cannot say which rows a filter left
> visible, which control was disabled, what nests inside what, or which tooltip a control
> published. `GuiTreeRecorder` (`docs/dev/design-gui-tree-dump.md`) records exactly that
> for ONE Repaint pass and writes it as `Screenshots/<label>.gui.json`, which
> `hlib.ARTIFACT_SHOTS_SUFFIXES` already harvests alongside the PNGs and
> `harness/tools/gui_tree_view.py` renders as boxes over the matching screenshot. The
> recorder shipped with NO seam verb on purpose - its API is `internal` and a verb was a
> separate change on a sibling branch - so until now nothing unattended could arm it.
>
> TWO-PHASE, and not optionally: arming asks for the NEXT Repaint pass, which the recorder
> records and then assembles + serialises + writes from the FOLLOWING `LateUpdate`. A
> single-phase OK would claim a file that does not exist yet, and the next step would not
> merely race the write - it would change the very UI the pending capture is about to
> record. Full contract below (`#### DumpGuiTree`).

> Update (WarpToUT scene-agnostic, TC-1, 2026-10-07): no new verb and no new argument.
> `WarpToUT` moves from `RequiresFlight` to the new `RequiresWarpScene` row (FLIGHT, the
> Space Center, the Tracking Station), so `maxRate=1` is a deterministic 1x wait in all
> three, and stock's transient post-load `physicsHold` becomes a bounded DEFER
> (`warp-physics-hold`) instead of a `warp-locked` refusal. One new refusal,
> `physics-warp-not-in-flight` (`ladder=phys` outside FLIGHT). FLIGHT behaviour is
> otherwise unchanged. Full contract below (`#### WarpToUT`).

> Update (WarpToUT, 2026-09-09): one further ADDITIVE verb, `WarpToUT ut=<absolute UT>
> [maxRate=<float>]` - the SaveGame / ExportRenderManifest / ListHandles shape, never in
> the reserved envelope (which carried no warp verb). It takes the table to **33
> implemented / 5 reserved**; the reserved list is unchanged.
>
> **What it closes: RF12-NO-SEAM-PATH-CONCLUDES-A-REFLY-IN-FLIGHT.** RF-6 measured that
> nine of the twelve session-gated in-game `Rewind` cells skip on a precondition a live
> re-fly session alone cannot supply, and four of them name the same one: the re-fly must
> be CONCLUDED - landed or crashed, so a terminal state is stamped - not merely flown.
> RF-12 was authored to supply it and its reading run refuted BOTH candidate routes.
> `CommitTree` answers `no-active-tree`, because a re-fly's provisional is an in-place
> fork attached to a PENDING tree while `CommitTreeImpl` commits `ParsekFlight.activeTree`.
> And `TimeJump` - the seam's only clock verb - is an EPOCH SHIFT, not a warp:
> `ParsekFlight.TimeJumpTo` -> `TimeJumpManager.ExecuteJump` stops warp and moves the
> clock instantly with frozen relative positions, so a jump "past the impact" leaves the
> same vessel in the same place with a later clock. There was no wait verb either, so a
> crash that has to happen in real time could not be sequenced against a batch.
>
> **Why it is not a second spelling of TimeJump.** The two drive different mechanisms and
> a spec's wire token has to say which one it used - the identical argument that kept
> `InvokeRewindToLaunch` separate from `InvokeRewind` and that keeps `FlySlot` reserved.
> `TimeJump` moves the clock and freezes the world; `WarpToUT` drives the stock rails rate
> ladder (`TimeWarp.SetRate`) so the world SIMULATES forward and the vessel really flies
> its trajectory, re-enters, and can impact. Both stay implemented; neither is deprecated,
> because a lane that wants a chain tip spawned across a long span without moving the
> vessel still wants the epoch shift, and paying real seconds for it would be a
> regression.
>
> **Deliberately GENERAL, first consumer notwithstanding.** Nothing about the contract is
> re-fly-shaped: any lane that wants real elapsed game time (a decaying orbit, a descent,
> a coast between burns) drives it the same way. The first consumers are RF-12W and
> RF-12L.
>
> Full contract below (`#### WarpToUT`).

> Update (`InvokeRewindToLaunch tree=latest`, 2026-09-02): ONE optional ARGUMENT VALUE,
> no new verb and no table movement (still 31 implemented / 5 reserved). Additive under
> the "readers ignore unknown keys" clause; every existing spec is byte-unaffected.
> Contract below (`#### D12/A2`).

#### D12/A2 - `InvokeRewindToLaunch tree=latest`

**Contract.** The `tree=` argument gains exactly one non-id spelling. `tree=latest`
(matched ORDINAL-IGNORE-CASE, so `latest` or `LATEST`) selects the MOST RECENTLY COMMITTED
tree - last in `RecordingStore.CommittedTrees`, which is append-ordered on commit, so
last-in-list is the definition rather than an approximation. With no committed tree it
answers `REJECTED no-committed-tree` (the world-state verdict the bare call gives for the
same world), never `unknown-tree`, which would blame the argument for an empty save.
Everything else is unchanged: an explicit id still resolves by ordinal-exact match, an
unknown id is still `unknown-tree`, and the BARE no-arg call still refuses
`ambiguous-tree` over several committed trees.

**Two ordering guarantees, both tested.** (1) The id path is untouched: the keyword is
tested only AFTER the exact-id scan fails, so a committed tree literally named `latest`
would still be selected BY ID (`ResolveTarget_ExplicitIdStillWins_EvenForATreeNamedLatest`).
Real ids are 32-hex `Guid` "N" strings, so the collision is unreachable in practice and
the ordering makes it harmless anyway. (2) The keyword does NOT relax the ambiguity rule
(`ResolveTarget_TheKeywordDoesNotRelaxTheAmbiguityRule`): "the operator did not say" and
"the operator said: the newest one" are different intents, and only the second is an
explicit choice. No other near-miss word is accepted - `newest`, `last`, `active`, `first`
all stay `unknown-tree`.

**Why it exists, and it is a MEASURED wall rather than a convenience.** Rewind-to-Launch
needs a subject carrying a launch quicksave: `RewindLauncher.CanRewind` resolves the owner
through `GetRewindRecording`, which wants a non-empty `Recording.RewindSaveFileName` on the
recording or its tree ROOT. Every committed recorded fixture ships that field EMPTY by
harvest policy (`harvest_bdock_station.py` prunes `Parsek/Saves` and clears the hint;
`build_rover_route_recorded.py` gates the absence in both directions, with INV9's
dangling-hint WARN as the rationale), so NO committed fixture can ever be the subject. The
one remaining road is for a lane to produce its own subject in-run - `StartRecording` ->
`CommitTree`, which does write the quicksave (`FlightRecorder.CaptureRewindSave` runs at
every non-promotion recording start) - and that road was closed too: a fresh tree's id is a
runtime `Guid`, the harness had exactly one spec-side substitution (`${runSave}`; no
step could consume a prior step's payload until R10's `${step.field}` capture, see
`#### ListHandles`), and on any host that already carries committed
trees the auto-select then refuses `ambiguous-tree`. GS-4 escapes only because its host
fixture has ZERO committed trees, so its mission's own launch leaves exactly one. This
keyword is that gap and nothing else; it is what makes `H58-route-rewind-to-launch` a lane
in which a rewind actually fires. See ROUTE-REWIND-TO-LAUNCH-UNREACHABLE-ON-COMMITTED-FIXTURES.

**Observability.** The applier logs the choice on its own line before the gate:
`invokerewindtolaunch target resolved tree=<id> resolvedBy=<ExplicitId|LatestKeyword|AutoSingle> arg=<raw> committedTrees=<n>`.
The `invoking` line names the tree and root recording but not the RULE, and on a `latest`
run this line plus `committedTrees=` is the only proof the lane rewound the tree it had
just committed rather than one the fixture shipped. Pure decision in
`TestCommandRewindToLaunch.ResolveTarget` (keyword const `LatestTreeKeyword`, resolution
enum `RewindToLaunchTargetResolution`), xUnit-covered in
`TestCommandRewindToLaunchTests.cs`.

#### R12/A1 - `LoadGame scene=<spacecenter|trackstation>`

**Contract.** `LoadGame` gains one optional argument. ABSENT is the pre-R12 contract
verbatim: the SAVE's shape derives the route (focusable active vessel -> FLIGHT, otherwise
the no-vessel SPACECENTER resume). PRESENT, the route is caller-chosen:
`scene=trackstation` boots to TRACKSTATION regardless of vessels; `scene=spacecenter`
forces the KSC resume even on a save that would otherwise fly. Game VALIDITY still outranks
the request - a null / incompatible / flight-state-less game is `ERROR msg=load-failed` on
every route, because a requested scene cannot rescue a save that did not parse.

Do not go BACK in time with `scene=trackstation` in one session: Parsek's Tracking Station map
vessels are made before stock sets the loaded save's clock, so they are made at the old one, and no
player can load that way (todo TRACKING-STATION-LOAD-FROM-A-LATER-CLOCK). Load with
`scene=spacecenter`, then `GoToTrackingStation`.

**Why an argument and not a verb.** Cause C is that scene ENTRY is two-valued; the fix is
making the ENTRY three-valued. No consumer needs a live transition INTO the tracking
station - a TRACKSTATION batch spec boots straight there - and boot-route parity with the
SPACECENTER route is exactly what known-gate 6 demands. The argument is additive under the
"readers ignore unknown keys" clause, so every existing spec is byte-unaffected.

**Parse is fail-closed and case-sensitive**, matching `RunTests`' `isolated=`: only the
lowercase literals `spacecenter` / `trackstation` are accepted, anything else (including
an EMPTY value, `TRACKSTATION`, `ts`, `ksc`, `flight`) is `REJECTED msg=scene-arg-invalid
scene=<raw>`, validated BEFORE the save is read so a bad ARG never presents as a bad SAVE.
This strictness is the B10-shaped fail-open guard: a silently-ignored `scene=` would boot
the DEFAULT route while the spec believes it asked for another one, and a wrong-scene boot
reads GREEN through a batch whose tests all scene-skip. A TRACKSTATION spec must
additionally pin `scene=TRACKSTATION` in its whole `BATCH_COMPLETE` tally.

**`flight` is deliberately NOT an accepted value.** A forced FLIGHT boot is not
expressible (the focusable route needs an in-range `activeVesselIdx` only the save can
supply, so `scene=flight` on a vessel-less save could only mean "fail", which
`load-failed` already says), and it would inherit known-gate 6 - the FLIGHT route
deliberately does not run `UpdateScenarioModules` - a documented product asymmetry that
must not be widened as a side effect of adding a scene argument.

**Boot sequence, VERIFIED against the KSP 1.12.5 decompile rather than assumed** (known-gate
6's own lesson is that each route owns its boot contract and must be re-derived): the
TRACKSTATION route is byte-for-byte the SPACECENTER route's bootstrap with a different
`startScene` - `HighLogic.CurrentGame = game` -> `game.startScene = TRACKSTATION` ->
`GamePersistence.UpdateScenarioModules(game)` ->
`GamePersistence.SaveGame(game, "persistent", save, OVERWRITE)` -> `game.Start()`. Evidence:
`Game.Start()` sends any `startScene` that is neither EDITOR nor FLIGHT to
`HighLogic.LoadScene(startScene)` (the same branch SPACECENTER takes; only FLIGHT gets
`FlightDriver.StartAndFocusVessel`), and `SpaceTracking.Start()` calls
`GamePersistence.LoadGame("persistent", HighLogic.SaveFolder, ...)` then `st.Load()` ->
`HighLogic.CurrentGame = this; ScenarioRunner.SetProtoModules(scenarios)` on THAT disk
game - identical in shape to `SpaceCenterMain.Start()`. So the tracking station also throws
our in-memory game away and re-reads `persistent.sfs`, which makes the pre-`Start()` disk
write just as LOAD-BEARING here: without it `SetProtoModules` instantiates a scenario set
with no `ParsekScenario`, `OnLoad` never runs, and a TRACKSTATION batch runs against a
Parsek that never woke up. **ZERO deltas from the SPACECENTER route were found.**

**Where the steps live.** The load itself (`HighLogic.SaveFolder` + `GamePersistence.LoadGame`),
the `playerLoad=true` fire of `onGameStatePostLoad` and the SPACECENTER boot preparation
(adopt, `startScene`, `UpdateScenarioModules`, the `persistent.sfs` write) are the production
steps `NewSaveStarter.LoadSave` / `FirePlayerLoad` / `PrepareSpaceCenterStart`
(`Source/Parsek/LogIO/NewSaveStarter.cs`, the load-and-start route a player-facing load can
reuse). They write no log line; the verb calls them in the order above and keeps every
`loadgame` line, the `game.Start()` and the TRACKSTATION and FLIGHT routes itself.

**Completion.** The pre-R12 two-valued `bool expectSpaceCenter` became an expected
`TestCommandScene` (`TestCommandLoadGame.ExpectedSceneFor(route)`), so each route completes
ONLY on its own settled scene; a MAINMENU settle and the budget expiry keep their meanings
on all three. The success payload's existing `scene` key now reports the landing scene.
Budget unchanged (`LoadGameSeconds = 300`).

#### R12/A2 - `ExitToSpaceCenter` (optional `quitWithoutSaving=true|altimeter`)

**Contract.** FLIGHT-only (dispatch precondition `RequiresFlight`). Drives the live
FLIGHT -> SPACECENTER transition through the stock Space Center exit-button path
(`SceneExitInterceptor.SafeWritePersistent(SPACECENTER)` then
`HighLogic.LoadScene(SPACECENTER)`), so the normal finalize / stash / auto-commit pipeline
runs. Two-phase, LoadGame-style: the terminal is deferred until SPACECENTER settles with a
game loaded -> `OK scene=SPACECENTER`; a MAINMENU settle -> `ERROR
msg=exit-failed-returned-to-menu`; budget expiry -> `ERROR msg=exit-timeout`. Budget
`ExitToSpaceCenterSeconds = 120`, sized for a driven scene exit and its settle rather than
like `LoadGame`, which additionally parses a cold save off disk.

**`quitWithoutSaving=true` (2026-11-01, lane QWS-1).** Drives stock's Esc-menu Quit without
saving instead (`PauseMenu.drawExitWithoutSaveOptions`): `onSceneConfirmExit`, then
`HighLogic.LoadScene(SPACECENTER)`, no save. The wedge gate proceeds whenever the LoadScene
prefix follows the save on that exit (`NoSaveSceneExit.ShouldFollowTheSave`: no rewind, Re-Fly
or merge journal), since the prefix then shows no dialog; otherwise the saving exit's gate
decides. `quitWithoutSaving=altimeter` (2027-01-01, lane LVF-4) takes the same exit as the player
does on a ladder: it presses the altimeter's Space Center button, then the first button (Leave
Anyway) of the dialog stock opens; no dialog is `ERROR
msg=exittospacecenter-altimeter-dialog-missing`. Closed arg; any other value is `REJECTED
msg=exittospacecenter-quitwithoutsaving-arg-invalid` (hlib `VERB_SCOPED_CLOSED_ARGS`,
`ExitQuitWithoutSavingSourceSyncTests`). Logs `exittospacecenter quit-without-saving
followsTheSave=<bool> gate=<decision>` and `exittospacecenter driving quit-without-saving
dest=SPACECENTER`.

**Why a narrow verb and not a generic `LoadScene`.** CL-1 needs the live FLIGHT exit WITH
its side effects: all four pending-tree auto-commit routes are gated on
`HighLogic.LoadedScene != GameScenes.FLIGHT`, and no seam verb produced that transition -
a destroyed active recorded vessel stashes its tree as PENDING and nulls `activeTree`, so
`CommitTree` fails its `HasActiveTree` guard and `FlushAndQuit` saves and quits from inside
FLIGHT (hence that run's final `saving 0 committed tree(s)`). A generic scene loader would
over-promise EDITOR / MAINMENU (MAINMENU asked with the merge dialog under an active
tree, by design) and under-specify this gauntlet.

**WEDGE GUARD (the load-bearing part).** Parsek's own `HighLogic.LoadScene` prefix BLOCKS a
flight exit and spawns a `ControlTypes.All`-locking modal whenever a merge decision is
outstanding, and nothing re-invokes `LoadScene` except that dialog's own `postChoice` - so
a driven exit into that state does not fail, it WEDGES until the step budget expires.
`AnswerMergeDialog` cannot rescue it: it finds its popup through `FindReFlyMergePopup`,
which is `markerLive`-gated to the re-fly dialog alone, so a plain whole-tree merge popup
is structurally unmatchable (that exact combination already cost one
deterministically-INVALID S4.1 run). The verb therefore evaluates the SAME live predicates
the prefix will, against the same destination, BEFORE initiating anything, and refuses with
a typed `REJECTED msg=dialog-required variant=<token>`. Three refusal shapes:

- `variant=RegularMerge` - autoMerge OFF with a live (or pending) tree.
- `variant=ReFlyAttempt` - a live re-fly session marker, which forces the modal even under
  autoMerge.
- `variant=SwitchSegmentSession` - an armed `SwitchSegmentSession` with NO live active
  tree. This one has no `DialogVariant` of its own: the prefix's Bug-C branch routes the
  dialog to the SESSION'S tree without consulting the decision matrix at all. Since
  2026-11-01 it follows autoMerge unless a re-fly is live (`ShouldSessionExitFollowAutoMerge`,
  passed to the gate as `sessionFollowsAutoMerge`), so this refusal is autoMerge OFF or a live
  re-fly. A guard built only on `ShouldShowDialogBeforeSceneChangeLive` would read `None`
  here and wedge.

Plus two dispatch-level rejects mirroring `InvokeRewind`: `load-in-flight` and
`merge-journal-in-flight` (a driven transition must not race the
`MergeJournalOrchestrator` finisher). NOTE the deliberate ABSENCE of a `recording-active`
reject, the one place this verb diverges from `LoadGame`: exiting WITH a live recorder is
the whole point, since the exit is what finalizes the tree and reaches the auto-commit.

The guard is deliberately CONSERVATIVE - a SUPERSET of the wedging states. Three prefix
fast paths (the no-op switch-segment auto-discard, the no-op no-session committed-resume
auto-discard, and the idle-on-pad auto-discard) can convert a would-be-modal into a silent
pass-through, so the guard can refuse an exit the prefix would in fact have allowed. It
stays conservative because all three fast paths both DETECT AND MUTATE: probing them from
a refusal check would tear down a live tree as a side effect of asking a question. A false REJECTED is a typed, side-effect-free answer the orchestrator
classifies immediately; a wedge is an input lock held to the budget.

**Persist-before-LoadScene is mandatory**, for the reason `AnswerMergeDialog` documents
in-code: a raw `HighLogic.LoadScene` models a scene exit that no stock UI route performs
(stock `saveAndExit` saves before the prefix fires), and driving one already produced a
FIXTURE-shaped divergence that presented as a product defect.

**v1 supported shape** (document this for spec authors): `SetSetting autoMerge=true`
earlier in the spec, record something, `ExitToSpaceCenter`, observe the auto-commit. With
autoMerge OFF the verb correctly REJECTS rather than wedging, which is a refusal, not a
regression. The downstream commit outcome is proven through the existing grep-stable
commit / auto-commit log lines, not through this verb's payload.

**Diagnostic logging** (extending the "Per verb specifics" list below):

- `LoadGame` gains `requestedScene=<Unspecified|SpaceCenter|TrackingStation>` on its
  `Info` "loadgame start" line and `expected=<scene>` on all three completion lines; the
  KSC route's line is now `Info` "loadgame spacecenter route (<requested|no-vessel>): ..."
  (it names WHICH selector fired) and the new route logs `Info` "loadgame trackstation
  route: booting to TRACKSTATION save=<folder> protoVessels=N activeVesselIdx=N" plus the
  same persist-result Info/Warn pair the KSC route emits. A bad arg is `Warn` "loadgame
  rejected reason=scene-arg-invalid scene=<raw>".
- `ExitToSpaceCenter`: `Info` "exittospacecenter start scene=<current> autoMerge=<bool>
  hasActiveTree=<bool> hasPendingTree=<bool> switchSegmentSession=<bool>
  activeTreeVariant=<v> pendingTreeVariant=<v>" (the whole guard input set, so a refusal is
  reconstructable from the log alone), then either `Warn` "exittospacecenter refused
  reason=dialog-required variant=<token> gate=<decision> ..." or `Info` "exittospacecenter
  driving scene-exit dest=SPACECENTER persisted=<bool> ...", closing with `Info`
  "exittospacecenter complete scene=SPACECENTER game-loaded=true elapsed=<n>s", `Error`
  "exittospacecenter failed-returned-to-menu ...", or `Error` "exittospacecenter timeout
  ...".

#### R12/A3 - `ExitToMainMenu` (2026-11-23, lanes QTM-1 / RFQ-2)

**From the Space Center (2026-12-23, multiplayer T-43, lane RACE-19).** The verb also runs at the
Space Center, whose pause menu has the same button (`RequiresRewindScene`; any other scene defers
`not-in-rewind-scene`). It leaves the way `NewGame` and `RaceSetup` leave it, through the same two
helpers (`DecideLeaveSpaceCenter`, `SaveBeforeLeavingSpaceCenter`): refused with their reasons, the
save written, then `LoadScene(MAINMENU)` and the completion below. Log: `Info` "exittomainmenu
driving scene-exit dest=MAINMENU from=SPACECENTER persisted=true save=<save>", or `Warn`
"exittomainmenu rejected reason=...". What follows is the FLIGHT half.

**Contract.** FLIGHT (`RequiresRewindScene` with the Space Center above), two-phase, budget 120 s (the
`ExitToSpaceCenter` size). Drives stock's flight Esc-menu Quit to Main Menu
(`saveAndExit(MAINMENU)`): `SceneExitInterceptor.SafeWritePersistent(MAINMENU)` (confirm-exit,
the pid dictionaries, the save), then `HighLogic.LoadScene(MAINMENU)`, so the LoadScene
prefix's main-menu branch runs. Terminal `OK scene=MAINMENU persisted=true` once the scene is
MAINMENU with no game loaded and the `MainMenu` object present for
`TestCommandNewGame.MinMenuSettlePolls` consecutive polls; `ERROR msg=exittomainmenu-timeout`
at the budget; `ERROR msg=exittomainmenu-save-failed` when the pre-exit save threw (the
prefix hard-blocks that exit, so no load is requested). The addon is `DontDestroyOnLoad` and
its pump runs at the main menu, so the two-phase state crosses the game unload; the next
step is typically `LoadGame` (a Cold load, `coldReason=main-menu`).

**Wedge gate.** The same shape as `ExitToSpaceCenter`'s, read for MAINMENU
(`TestCommandExitToMainMenu.DecideExitGate`): the session branch first (an armed
`SwitchSegmentSession` refuses unless `ShouldSessionExitFollowAutoMerge`), then the live tree,
then the pending tree; a tree proceeds only when
`SceneExitInterceptor.ShouldCommitMainMenuExitWithoutDialog` is true for its variant (auto-merge
on, a RegularMerge, no merge journal), since that is the branch that commits without the
dialog. Everything else is `REJECTED msg=dialog-required variant=<token>`; a live Re-Fly
always refuses (`ReFlyAttempt` keeps its dialog at the main menu too) and a lane concludes it
with `AnswerMergeDialog exit=mainMenu`. Dispatch-level rejects: `load-in-flight`,
`merge-journal-in-flight`; no `recording-active` reject.

**Logging.** `Info` "exittomainmenu start scene= autoMerge= hasActiveTree= hasPendingTree=
switchSegmentSession= reFly= activeTreeVariant= pendingTreeVariant=
activeCommitsWithoutDialog= pendingCommitsWithoutDialog=", then `Warn` "exittomainmenu
refused reason=dialog-required variant= gate= ..." or `Info` "exittomainmenu driving
scene-exit dest=MAINMENU persisted=true ...", closing `Info` "exittomainmenu complete
scene=MAINMENU game-loaded=false elapsed=<n>s" or `Error` "exittomainmenu timeout ...".

**`AnswerMergeDialog exit=quitWithoutSaving|mainMenu`.** The Re-Fly conclusion's exit (the
route that LEAVES flight so the prefix shows the Re-Fly dialog) is the saving exit to the
Space Center by default. `exit=quitWithoutSaving` takes stock's no-save exit instead
(`onSceneConfirmExit`, then `LoadScene(SPACECENTER)`, no save); `exit=mainMenu` takes the
saving exit to MAINMENU. Completion is OK on any settled non-FLIGHT, non-LOADING scene, so
MAINMENU qualifies. Closed arg (`VERB_SCOPED_CLOSED_ARGS`); any other value is `REJECTED
msg=answermergedialog-exit-arg-invalid`. The drive lines are "answermergedialog driving
re-fly conclusion quit-without-saving dest=<d> (sess=<s>) ..." and "answermergedialog
driving re-fly conclusion scene-exit (persisted=<bool> sess=<s> exit=<token> dest=<d>) ...".
hlib gates both verbs' literals (`ExitToMainMenuSourceSyncTests`,
`AnswerMergeExitSourceSyncTests`).

#### R12/B - `SimulateStockSwitchClick` (the promoted reserved verb)

**What it closes.** kRPC's `active_vessel` setter calls `FlightGlobals.SetActiveVessel`
DIRECTLY and bypasses the patched stock handler entirely, so a switch-segment scenario
driven through the mission driver certifies the WRONG code path: no
`StockActionIntentMarker` is armed, the consume site reads `NoIntent`, no segment starts,
and the scenario goes green while `MapFocusObjectOnSelectPatch` rots. This verb reproduces
the CLICK's own contract - the marker, then the same `SetActiveVessel` the patched handler
performs. It is the first PROMOTION out of the reserved list since M-C1 (implemented
20 -> 21, reserved 11 -> 10); the wire token is byte-identical before and after, only the
response changes.

**Contract.** The site picks the scene: the dispatch row is `AnyScene` and a per-site
sub-gate (`TestCommandSimulateSwitchClick.DecideDispatchScene`) DEFERS the wrong scene with
the site's own token: `site=map` (or absent) `not-in-flight` (the map view is a FLIGHT
overlay), `site=ts` `not-in-trackstation`, `site=ksc` `not-at-space-center`; an unparseable
`site=` executes so the executor rejects it at once. The two cross-scene sites are
two-phase and have their own contract below (`site=ts` / `site=ksc`); the rest of this
paragraph is the map site's. SINGLE-phase: after the unloaded-target refusal below the whole path is
synchronous - `SetActiveVessel` fires `onVesselSwitching` -> `MakeActive` ->
`onVesselChange` (hence Parsek's consume) INSIDE the call - so there is nothing left to
wait for and a two-phase terminal would hold the FIFO head polling for an event that
already happened. At-most-once is unaffected: the pump journals CLAIMED before invoking ANY
executor, so a crash mid-switch replays as INTERRUPTED and never re-switches. Its budget
(`DeferralBudget.SimulateStockSwitchClickSeconds`, 300 s, one per verb and sized for the fly
sites' FLIGHT load) therefore only ever bounds the map site's `not-in-flight` DEFER. Two
dispatch-level rejects mirror `ExitToSpaceCenter`: `load-in-flight` and
`merge-journal-in-flight`. There is deliberately NO `recording-active` reject - a live
recorder is the PRECONDITION for the switch-segment cases the verb exists to exercise.

**Arguments.**

| arg | values | meaning |
|---|---|---|
| `site` | `map` \| `ts` \| `ksc` | absent = `map`. `ts` = the Tracking Station's Fly, `ksc` = a Space Center vessel marker's Fly (two-phase, below). |
| `vessel` | exact vessel name (percent-encoded ON THE WIRE; a spec carries the RAW name - `run.py` encodes) | target by name. |
| `pid` | `persistentId` (uint) | target by pid. WINS when both are given. |

`vessel=` exists because live pids are not spec-addressable - a TOML author cannot know the
pid a launch will get - the same stable-addressing problem `InvokeRewind` solved. `pid=`
wins when both are supplied because it is the unambiguous selector (KSP dedups
`persistentId` among CURRENTLY-LIVE vessels; names are freely duplicated), so a spec that
supplies both gets the precise one rather than a refusal to debug. The `site=` parse is
fail-closed and case-sensitive like `LoadGame`'s `scene=`; the `pid=` parse is
`NumberStyles.Integer` + `InvariantCulture`, the seam's one numeric-arg style (shared with
`EvaBoard`'s `targetPid`), which tolerates surrounding whitespace. The asymmetry is
deliberate: a mis-spelled site silently drives the wrong click, stray whitespace around a
number cannot mis-target anything. Target resolution sweeps `FlightGlobals.Vessels` (NOT
`VesselsLoaded` - the unloaded case must be DETECTED and refused with its own reason, not
read as "no such vessel") and excludes Parsek ghosts, which are real entries in that list.

**Typed-error taxonomy.** Every refusal below happens BEFORE any side effect and therefore
rides `REJECTED`, per the seam's existing verdict split (a no-side-effect refusal is
`REJECTED`, a terminal after the verb ACTED is `ERROR`). The two `ERROR`s are the only
post-arm outcomes.

| verdict | `msg` | when |
|---|---|---|
| REJECTED | `site-arg-invalid site=<raw>` | `site=` present and not one of the three spellings (incl. empty, `MAP`, `trackstation`) |
| REJECTED | `target-arg-missing` | neither `vessel=` nor `pid=` |
| REJECTED | `pid-arg-invalid pid=<raw>` | `pid=` present and not a uint |
| REJECTED | `vessel-arg-invalid vessel=` | `vessel=` present but empty |
| REJECTED | `target-not-found <pid=N\|vessel=X>` | no live vessel matched |
| REJECTED | `target-name-ambiguous vessel=<name> matches=<n>` | more than one live vessel carries that name |
| REJECTED | `target-is-ghost <pid=N\|vessel=X>` | the only matches were Parsek ghost map vessels |
| REJECTED | `scenario-not-ready` | `ParsekScenario.Instance` is null (nothing can hold the marker) |
| REJECTED | `cannot-switch-vessels-far` | the Prefix's gate 5 is off, so stock would not arm at all |
| REJECTED | `target-already-active` | the target IS the active vessel (a guaranteed no-op) |
| REJECTED | `dialog-required case=<A-session\|B-unloaded\|C-loaded-separate-committed>` | a pre-switch merge dialog would spawn |
| REJECTED | `dialog-pending` | a merge dialog is already open (the Prefix's re-entry branch) |
| REJECTED | `target-unloaded` | the target is out of the physics bubble (v1 scope) |
| ERROR | `switch-threw` | `SetActiveVessel` threw |
| ERROR | `switch-refused-by-stock` | the call returned but the active vessel is not the target |

**`site=ts` / `site=ksc` (two-phase, test-gaps Batch 3, lanes FLY-1..FLY-3).** Both stock
handlers (`SpaceTracking.FlyVessel`, `KSCVesselMarkers.FlyVessel`) save `persistent` and call
`FlightDriver.StartAndFocusVessel("persistent", FlightGlobals.Vessels.IndexOf(v))`, and
Parsek's patches on them arm the intent (`TrackingStationFly` / `KscMarkerFly`) and strip the
ghost map vessels from the live list BEFORE that save. So the verb arms nothing and loads
nothing itself: it PRESSES the stock control in a player's order - Tracking Station:
`SpaceTracking.SetVessel(v, true)` (a list-row click), then the public `FlyButton`'s own
`onClick`; Space Center: the vessel's `KSCVesselMarker`, its `Marker` button (expand) and its
`FlyButton` (`Dismiss(Fly)`, stock's `FlyVessel` one frame later). Target resolution and the
Re-Fly switch block are the map site's (with the `tsFly` / `kscMarkerFly` path token). The
pre-press gate, in order: `scenario-not-ready`; Tracking Station only `cannot-fly-vessel`
(the game's `TrackingStation.CanFlyVessel` is off, stock locks Fly) and `target-not-owned`
(stock's FlyVessel refuses a non-Owned discovery); Space Center only
`target-has-no-ksc-marker` (stock marks only a vessel landed or splashed on the home world
that is not a deployed science part or dropped part). It logs `switchclick fly gate site=
targetPid= targetName= situation= scenarioReady= canFlyVessel= owned= homeWorld= kscMarker=
decision=` and answers PENDING. The completion polls: it waits up to 300 frames for the
control (`fly-control-missing`, REJECTED; the KSC markers spawn 15 frames after the scene
wakes), selects (TS; `fly-select-failed`, ERROR, after 120 frames), refuses a
non-interactable Fly (`fly-button-locked`, REJECTED), presses (`switchclick fly pressed
site= targetPid= targetName= control=trackingstation-fly|ksc-marker-fly framesWaited=`),
then LISTENS to `onGameSceneLoadRequested` (FLIGHT): GameEvents fire the newest listener
first, so it reads the intent the patch armed before stock's `ScenarioRunner` destroys the
scenario (`switchclick fly observed FLIGHT load request site= targetPid= intentArmed=
intentId= action= markerTargetPid=`). No load within 120 frames of the press is ERROR
`fly-no-scene-load` (stock refused); a load with no intent of the site's action, source scene
and target is ERROR `fly-intent-not-armed`. Then it waits for the NEW flight to settle (its
`ParsekFlight` saw `onFlightReady`, the active vessel unpacked) and for the armed intent to be
SPENT (cleared by the consume or a refusal): OK, payload as the map site's with
`route=stock-fly-control` and the OBSERVED `activeVesselPid` / `switched`; a different active
vessel is ERROR `fly-wrong-vessel` (the ghost-index desync the strip prevents), an intent still
armed 600 frames after the settle ERROR `fly-intent-not-consumed`, a fall back to the main
menu ERROR `fly-returned-to-menu`, the budget ERROR `fly-timeout`. As for the map site, the
consume ROUTE (committed clone, standalone, the on-surface defer) stays in the
`[SwitchSegment]` / `[SwitchIntent]` lines. A KSC marker can only name a landed or splashed
vessel, so its consume always takes the on-surface defer (FLY-2); the BG-member branch is
not reachable from either site, because a fresh FLIGHT load has no live tree. Pure half
`TestCommandSimulateSwitchClick.FlySites.cs`, applier
`ParsekTestCommandAddon.SimulateSwitchClickFly.cs`, mirrored by
`SwitchClickFlySourceSyncTests` (`hlib.SWITCHCLICK_FLY_*`).

**`loadStallSeconds=<1..60>`** (both Fly sites, lane FLY-7, todo FLY-INTENT-EXPIRES-ON-SLOW-LOAD)
plays a slow PC: the verb sleeps the main thread that many whole seconds inside its own
`onGameSceneLoadRequested` listener, after stock saved the armed intent and before the flight
loads. Real time passes, game time does not. It logs `switchclick fly load stalled site=
seconds= heldS=`. Absent = no stall. Any other value, or the argument on the map site, is
REJECTED `load-stall-arg-invalid`.

Three of the map site's refusals deserve their reasons stated:

- **The dialog cases are refusals, never driven dialogs.** The real Prefix has three dialog
  branches - Case A (armed `SwitchSegmentSession`, different target), Case B (no session, an
  in-flight recording, unloaded target), Case C (no session, an in-flight recording, a
  LOADED separate previously-committed target) - plus a re-entry branch when a popup is
  already open. A seam verb cannot answer a `ControlTypes.All`-locking modal
  (`AnswerMergeDialog` is `markerLive`-gated to the re-fly popup alone), so each is a typed
  refusal naming the case. The classification comes from the patch's OWN
  `DecidePreSwitchDialogAction`, called with the same seven inputs the Prefix computes,
  including the Case C committed-tree lookup - a restatement of the predicate would drift
  out of step with the product's case analysis, and Case C would have been missed entirely.
  The case tokens are byte-identical to the Prefix's own `openCase` log string.
- **`target-already-active` and `switch-refused-by-stock` exist to prevent a green no-op.**
  Stock `SetActiveVessel` returns false without switching for an already-active vessel, six
  `ClearToSave` reasons (not in atmosphere, under acceleration, moving over surface, about
  to crash, on a ladder, throttled up), and a non-`Owned` discovery level. The first is
  knowable before arming and refuses; the rest are caught AFTER the call by comparing the
  OBSERVED active vessel against the target.
- **`target-unloaded` is v1 scope, not a bug.** An unloaded target sends stock through
  `onVesselSwitchingToUnloaded` + `FlightDriver.StartAndFocusVessel` - a FLIGHT scene reload
  that the 2 s `MapSwitchTo` TTL cannot survive, and which by DESIGN starts no segment (the
  patch's Postfix clears `refused-no-switch` and the new scene has no in-scene marker). It
  would also make an otherwise-synchronous verb straddle a scene load. Refusing keeps v1
  in-bubble and honest. `dialog-required case=B-unloaded` outranks it when a recording is
  live, so the design's named case is what a spec sees.

**Marker fidelity (the load-bearing guarantee).** The marker is built FIELD-FOR-FIELD as
`MapFocusObjectOnSelectPatch` builds it at both of its arm sites: `Action = MapSwitchTo`,
`SourceScene = Flight`, `TargetVesselPersistentId` = the target's pid, `CapturedRealtime` =
`Time.realtimeSinceStartup`, `CapturedUT` = `Planetarium.GetUniversalTime()` behind the same
null guard, `ProcessSessionId` = `ParsekProcess.ProcessSessionId`, `IntentId` = a fresh
GUID. **The TTL is not an input and must never become one**: it is derived from `Action`
(2 s for `MapSwitchTo`) and re-evaluated by the consume site's `EvaluateStaleness` on every
path. Lengthening it, or arranging to skip that evaluation, would certify a marker lifetime
no player click can produce - which is the very failure the verb exists to close. A unit
cell pins the marker's field SET so an eighth field added later cannot be silently left at
its default by the factory.

The verb also performs the patch's **Postfix-equivalent cleanup itself** - it has no Harmony
Postfix - clearing the marker with the identical `refused-no-switch` reason under the
identical "still armed under MY IntentId" guard. Without it a refused switch would leave an
armed marker for the NEXT switch in the same 2 s window to mis-consume.

**Consume-outcome contract.** The payload reports what was ARMED (`intentId`, `targetPid`,
`targetName`, `site`, `route`) and what was OBSERVED after the call (`activeVesselPid`,
`switched`) - never what the consume site DECIDED. The consume runs synchronously inside
`SetActiveVessel` and is already fully instrumented (`TryConsumeStockActionIntent` logs its
route, and on a refusal `FormatRefusalDiagnostic` plus the clear reason), so re-deriving the
outcome into the payload would duplicate a grep-stable signal and invite the two to
disagree. The verb does not wait for it. The observed pair is not optional decoration: a
payload that reported only "we armed and called" would be a commanded-not-observed claim,
and `switched=false` is what turns a stock refusal into a red.

**NOTE FOR SPEC AUTHORS - the surface-target trap.** The consume REFUSES surface targets by
design (`Refused_OnSurfaceTarget` / clear reason `on-surface-defer-to-trigger`, deferring to
the normal auto-record trigger): the switch still happens and the verb still reports
`OK switched=true`, but NO segment arms. Every existing harness fixture launches from the
pad, so a switch-segment scenario that targets a landed/pre-launch/splashed vessel will read
green and certify nothing. A live proof of segment-arming must target a genuinely FLYING /
ORBITING vessel and assert on the consume LOG line, not on this verb's verdict.

**What v1 leaves for later**: `site=ts` / `site=ksc` (both cross scenes into a fresh FLIGHT
load and must go through their own patched handlers - the TS one runs
`RemoveAllGhostVesselsBeforeStockFly`, a live-list/saved-file index desync fix a hand-rolled
`FlightDriver.StartAndFocusVessel` would reintroduce), unloaded targets, and any
dialog-driving route.

**Diagnostic logging**: `Info` "switchclick start site=<token> selector=<pid=N|vessel=X>
scene=<current> activeVesselPid=<n>", then `Info` "switchclick gate targetPid=<n>
targetName=<name> scenarioReady=<bool> canSwitchVesselsFar=<bool> targetIsActiveVessel=<bool>
targetIsUnloaded=<bool> hasActiveRecording=<bool> hasActiveSession=<bool> priorFocusedPid=<n>
anotherDialogOpen=<bool> targetIsSeparateCommittedVessel=<bool> dialogDecision=<d>" (the
whole gate input set on one line, so a refusal is reconstructable from the log alone). Then
one of: `Warn` "switchclick rejected reason=<msg> ..." (arg / site / resolution), `Warn`
"switchclick refused gate=<decision> reason=<msg> targetPid=<n> ...", or the action pair
`Info` "switchclick armed intent: intentId=<guid> action=MapSwitchTo targetPid=<n>
sourceScene=Flight capturedUT=<R> ttl=2s route=plain-arm-and-switch" followed by `Info`
"switchclick complete site=map targetPid=<n> targetName=<name> intentId=<guid>
route=plain-arm-and-switch activeVesselPid=<n> switched=true". Failure tails: `Info`
"switchclick cleared own marker intentId=<guid> reason=refused-no-switch ...", `Warn`
"switchclick failed reason=switch-refused-by-stock targetPid=<n> activeVesselPid=<n>
setActiveVesselReturned=<bool> ...", `Error` "switchclick SetActiveVessel threw ...", and the
Case C `Verbose` pair.

#### SealSlot (the fifth promoted reserved verb)

**Contract.** Precondition `RequiresGameLoaded` - NOT `RequiresFlight`, and the choice is
load-bearing rather than permissive. The verb reads and mutates SAVE-scoped stores only
(`RecordingStore.CommittedTrees`, `ParsekScenario.RewindPoints`) and touches no vessel,
camera or scene; the Unfinished Flights window it reproduces is open in FLIGHT and at the
KSC alike, and the lane that needs it most runs AFTER an `ExitToSpaceCenter`, where a
`RequiresFlight` row would defer to its budget and `TIMEOUT`. SINGLE-PHASE: `TrySeal` and
its persist are synchronous, so the read-back (recount the tree) is a final answer - no
`TryComplete*` counterpart, no `DeferralBudget` row, the 60 s default bounding only the
game-not-loaded defer. Two dispatch-level rejects mirror `ExitToSpaceCenter`:
`merge-journal-in-flight` and `load-in-flight`. There is deliberately NO `recording-active`
reject - the verb acts on COMMITTED state and the fly -> commit -> seal -> create lane runs
with a recorder live.

**It drives the production path, and that is the whole point.** Every seal goes through
`UnfinishedFlightSealHandler.TrySeal`, which is what the UI button calls: resolve the
recording's rewind point + child slot, flip the slot's EFFECTIVE chain+supersede tip to
`Immutable`, mark the tip's sidecars dirty, call
`ParsekScenario.BumpSupersedeStateVersionLive()` (the ERS-cache invalidation AND the
`RouteStore.RevalidateSources` call, in one), persist the game, and only then reap a
now-orphaned rewind point. A seam that flipped the enum itself would skip all five and
leave the very candidacy sweep this verb exists to unblock reading a stale cache.

**Arguments - two spellings, one verb.**

| arg | values | meaning |
|---|---|---|
| `tree` | committed `RecordingTree.Id` | seal EVERY open member of the tree |
| `rp` | `RewindPointId` | the D9 slot spelling, with `slot=` |
| `slot` | slot index (int >= 0) | `ChildSlot.SlotIndex` under `rp=` |

The reserved NAME is a slot verb (the D9 unfinished-flights lifecycle, beside `StashSlot`
/ `FlySlot`), so `rp=` + `slot=` is kept and reuses `InvokeRewind`'s `unknown-rp` /
`unknown-slot` vocabulary verbatim - including that verb's documented choice that an
ABSENT arg is just an unresolvable target rather than a separate missing-arg reason. The
CONSUMER that forced the promotion is tree-scoped, though: a fixture typically carries
more than one open provisional and candidacy needs them all closed, so `tree=` seals the
whole tree in one command. **`rp=` wins when both are supplied**, mirroring
`SimulateStockSwitchClick`'s `pid=`-beats-`vessel=` rule and for the same reason: a caller
who supplies both gets the precise selector rather than a refusal to debug.

**IDEMPOTENT, and a spec must be written against that.** An already-sealed tree answers
`OK sealed=0 alreadySealed=true`, never a reject - the RVR-2 roadmap sketch uses
`SealSlot` as a no-op guard over fixtures whose trees are already sealed, and a refusal
there would red a healthy lane.

**Payload.** Tree mode: `tree`, `mode=tree`, `total`, `sealed`, `failed`, `remaining`,
`alreadySealed`, `fullySealed`. Slot mode: `mode=slot`, `rp`, `slot`, `tip`, `sealed`,
`alreadySealed`, `fullySealed`. `sealed` counts what THIS command flipped and
`alreadySealed` says whether anything needed flipping, so a lane can tell "my step sealed
it" from "it was already sealed" rather than from an absent key (the map-view pair's rule).

**Typed-error taxonomy.**

| verdict | `msg` | when |
|---|---|---|
| REJECTED | `target-arg-missing` | neither `tree=` nor `rp=` |
| REJECTED | `unknown-slot` | `rp=` present and `slot=` absent / unparseable / negative / unmatched |
| REJECTED | `unknown-rp` | no rewind point carries that id |
| REJECTED | `unknown-tree` | no committed tree carries that id |
| ERROR | `seal-incomplete <firstReason>` | the tree pass ran and left members open |
| ERROR | `seal-refused <handlerReason>` | slot mode: the production handler declined (`tip-unresolvable`, `slot-index-invalid`, ...) |
| ERROR | `no-scenario` | slot mode with no `ParsekScenario.Instance` |

The three ERRORs are the post-act-or-product-declined half of the seam's verdict split, not
the "no side effect yet" half REJECTED owns. `seal-incomplete` is literally post-act
(earlier members may already be sealed and the game persisted). `seal-refused` and
`no-scenario` fire before any flip, and they are ERROR for the OTHER half of the same rule:
the verb reached the production handler (or found the scenario singleton absent) and
something that is not the seam declined - `InvokeRewind`'s own `no-scenario` row and the
`switch-refused-by-stock` precedent. A REJECTED on either would claim the seam declined to
act.

**One tree-mode outcome deserves its own reading, because it looks like a handler failure
and is not.** `TrySeal` never seals the recording it is handed - it flips that recording's
slot's EFFECTIVE chain+supersede tip. A tree can carry a member that is not its own slot's
tip and stays `CommittedProvisional` for good (`TreeCommitService.CommitTree` demotes both a
qualifying HEAD and a chain tip, and the optimizer split copies the state onto the new tip),
so the pass, like `RouteCandidateFinder.IsTreeFullySealed` (a report since 2026-12-27, no longer the route gate), reads every member through its
own effective tip (`EffectiveState.ResolveMemberSealState`): a split chain head of a sealed
slot reads sealed and is neither listed nor counted as remaining (todo
SEAL-LEAVES-SPLIT-CHAIN-HEAD-PROVISIONAL; before that fix it read open, and AST-3's run
`2026-11-17_1636` red on it). What can still end `ERROR seal-incomplete member-not-slot-tip`
with `failed=0 remaining=N` is a member whose own walk ends on an open recording the seals
did not reach. The distinct token exists so an operator does not go hunting a refusal that
never happened; it is a tree-shape answer, and the UI's Seal button leaves the same state.

**No new `_SEAM_REFUSAL_SUBKINDS` rows are needed**, and that is a property of the design
rather than an oversight: every REJECTED token above is already mapped for another verb,
and the table is keyed by msg token alone, never by (verb, msg). The two ERRORs stay
UNMAPPED on purpose (the `switch-refused-by-stock` precedent).

**Diagnostic logging:** `Info` "sealslot start mode=<m> rp= slot= tree=", then per-member
`Warn` "sealslot member-refused tree= rec= reason=" on a decline, closing with `Info`
"sealslot complete mode=<m> ... alreadySealed=<bool>" or `Error` "sealslot incomplete
tree= total= sealed= failed= remaining= firstReason=" / "sealslot refused rp= slot= tip=
reason=". The production handler's own `Sealed slot=... mergeState=X->Y ... reaped=N` line
still fires per seal, so a lane pins THAT for the state change and this verb's line for
the command outcome.

#### RouteCommand (the sixth promoted reserved verb)

**Contract.** Precondition `RequiresGameLoaded` and the same two dispatch rejects, for the
reasons `SealSlot` states above (a merge journal mid-finalize is rewriting the supersede
list a candidacy walk reads; a `LoadGame` would swap the stores out between the gate read
and the mutation). SINGLE-PHASE: build + store + orchestrator arm are all synchronous
state mutation, so the read-back (the route's own status) is a final answer. Sub-commands
dispatch on an `action=` arg, exactly like `KscAction`.

**Every action drives the production path.** `create` goes through
`RouteCreationService.CreatePausedFromCandidate` - a new `internal static` funnel holding
the build + store + manual-loop-clear sequence that used to live inline in
`LogisticsWindowUI.CreateRouteFromCandidate`, a PRIVATE instance method on a UI window.
The window now calls the same funnel, so the two cannot drift: identical
`RouteBuilder.BuildRoute` call shape (`initialStatus: Paused`,
`allowIntervalBelowTransit: true`), identical `RouteStore.AddRoute`, identical
`RouteTreeGuard.ForceClearManualLoopForRoute`. What stayed in the window is presentation
only - the interval resolve, the one-shot "manual loop turned off" toast (the funnel
returns the cleared count so that decision is unchanged), and its own grep-stable
`Logistics: Create Route from candidate ...` Info line. The three operations go through
`RouteOrchestrator.TrySendOneCycleNow` / `TryPause` / `TryActivate`, which are what the
window's row buttons and the in-game `RouteRewindTimeline` cells call.

**Arguments.**

| arg | values | meaning |
|---|---|---|
| `action` | `create` \| `send-once` \| `pause` \| `activate` \| `link` \| `unlink` \| `set-cadence` \| `rescan` \| `delete` \| `trim` \| `sections` \| `goto` \| `watch` \| `cancel` \| `cargo` \| `warp-next` | required; fail-closed and case-sensitive |
| `tree` | committed `RecordingTree.Id` | `create` only; the candidate tree |
| `name` | route name (percent-encoded ON THE WIRE; a spec carries the RAW name) | `create` only; absent lets `RouteBuilder` generate one |
| `interval` | seconds, InvariantCulture, finite and > 0 | `create` only; absent = the route's snapped minimum |
| `route` | route id, unique id PREFIX, or exact name | the three operations |
| `start` | `default` \| `stop:<n>` \| `mining` | `trim` (required) and `create` (optional); where the trimmed run starts |
| `end` | `<n>` | `trim` and `create`, optional; the stop the trimmed run ends at |
| `item` | resource name or KSP part name | `cargo`, required; an item some stop recorded a delivery of |
| `stop` | stop index from 0 | `cargo`, optional; absent = the first stop that recorded a delivery of the item |
| `deliver` | `true` \| `false` | `cargo`; the item's tick |
| `spaces` | whole number 1 to 99 | `cargo`, stored parts only; the inventory spaces the part type may fill |

`interval=` absent resolves through `RouteCreationDialog.ComputeRootToUndockSpan`, the SAME
helper both production create paths funnel their default through, so a driven create and a
player create produce the identical interval for one analysis. Whatever is passed is then
snapped by the builder to `N * TransitDuration` with `N >= 1`.

**The `route=` selector is three-tiered** - exact `Id`, then unique `Id` PREFIX, then
unique exact `Name` - and a tier matching more than once is `route-ambiguous` rather than
an arbitrary pick. The prefix tier exists because a route id is a bare
`Guid.NewGuid().ToString("N")` minted at create time and therefore not spec-pinnable; what
a lane HAS is the 8-char short id every log line prints (`RouteIds.Short`) or the create
step's own OK payload. The exact-id tier runs first and alone, so an id that IS a route
wins even if it also prefixes another - the only way a precise handle can never be made
ambiguous by an unrelated route appearing later. Duplicate NAMES still happen (a default
name is numbered `Name [2]` against the stored routes, but an explicit `name=` and a player
rename are taken verbatim), which is why the name tier refuses an ambiguity instead of
picking.

**Typed-error taxonomy.**

| verdict | `msg` | when |
|---|---|---|
| REJECTED | `missing-arg` | `action=` absent |
| REJECTED | `unknown-action` | `action=` present and not one of the four |
| REJECTED | `tree-arg-missing` | `create` without `tree=` |
| REJECTED | `interval-arg-invalid` | `interval=` present and not a finite positive double |
| REJECTED | `unknown-tree` | no committed tree carries that id |
| REJECTED | `candidate-dismissed` | the candidate was dismissed in the Logistics window |
| REJECTED | `tree-not-finished` | a recording is not committed, or a Re-Fly of the flight is running (until 2026-12-27 `tree-not-sealed`: an open Re-Fly slot refused too) |
| REJECTED | `candidate-ineligible <RouteAnalysisStatus>` | route analysis rejected the tree |
| REJECTED | `candidate-already-promoted` | a stored route already claims the source recording |
| REJECTED | `route-build-rejected <builderReason>` | `RouteBuilder` declined (nothing was stored); e.g. `source-no-longer-eligible`, `endpoint-missing`. NOT `interval-below-transit`: the funnel passes `allowIntervalBelowTransit: true`, so a short interval is CLAMPED rather than refused |
| REJECTED | `route-arg-missing` | an operation without `route=` |
| REJECTED | `unknown-route` | no stored route matched the selector |
| REJECTED | `route-ambiguous` | more than one stored route matched |
| REJECTED | `rescan-not-offered` | `rescan` on a route whose row draws no enabled Re-scan button |
| REJECTED | `trim-arg-invalid` | `start=` / `end=` misspelled, numbered past the cargo windows, or `start=` absent on `trim` |
| REJECTED | `trim-not-eligible <reason>` | the recorded flight cannot be repeated from that start or to that end; the tail is the analysis `TrimRefusal` token (e.g. `start-window-no-load`) or the builder reason |
| REJECTED | `trim-route-not-paused` / `trim-run-in-flight` / `trim-route-dormant` / `trim-route-missing` / `trim-source-missing` / `trim-breaks-link` | `trim` only: the `RouteTrimService.Apply` gates, in that service's order (missing, not Paused, run in flight, dormant, source missing, then the analysis, then the link check) |
| REJECTED | `cargo-arg-invalid` | `cargo` without `item=`, with neither `deliver=` nor `spaces=`, or with a value outside its range (`spaces=` on a resource included) |
| REJECTED | `cargo-item-unknown` | no stop, or not the named one, recorded a delivery of the item |
| REJECTED | `cargo-unchanged` | the settings already have those values; nothing was written |
| ERROR | `route-action-refused <action>` | the orchestrator declined (wrong status for the action); for `delete`, `RouteStore.RemoveRoute` found no route between resolve and remove |

**`cancel`** (added 2026-12-27) is the route row's Cancel button:
`RouteOrchestrator.TryCancelSendOnce`, the call the Logistics window's click makes. The
window draws the button while a Send is armed and `RouteOrchestrator.IsSendRunLaunched` is
false, and the method reads the same predicate, so a refusal is the answer "the button is
not there". It takes only `route=`, answers the status payload of `send-once` / `pause` /
`activate` (`status=Paused` on success, no route event written), and ERRORs
`route-action-refused cancel` with no Send pending, on a Paused route, or once the run has
left. A run has left while some of its cargo is taken and still to be delivered, which only a
route with two or more stops shows between ticks: a one-stop run is dispatched and delivered
in one tick.

**`cargo`** (added 2026-12-27) is a cargo row of the route's details: its tick (`deliver=`) and its
`Slots: - N +` stepper (`spaces=`), either or both, through the click body the window uses
(`RouteCargoConfig`). It works in every route status, a ship under way included, and answers with
`stop`, `item`, `isPart`, `deliver` and `spaces` as they are afterwards. The settings read back
through `ListHandles kind=routes` (`route<i>cargo`).

**`delete`** (added 2026-11-20) is the Logistics window's Delete button AFTER its confirm:
`RouteStore.RemoveRoute`, the one call the "Confirm: Delete Route" Delete callback makes
(`UiAction op=raise` raises that dialog but cannot press Delete). It takes only `route=`,
adds no refusal token of its own, dirties the legibility cache like the other row actions,
and answers OK with `applied`, `statusBefore`, `midCycle` (the route had an open cycle: a
`RouteDispatched` row under the current cycle id, `RouteStore.DescribeAbandonedCycle`) and
`remaining` (stored routes left). Today a mid-cycle delete loses the cargo already taken
(nothing returns it and the undelivered windows never fire); the store logs
`RemoveRoute: route <id> removed mid-cycle: cycle=... pickups=N deliveries=M` naming it.

**A flight only a part of which can be a route** (since 2026-12-22) is created with `start=` / `end=`
naming that part: when the whole flight is refused and either arg is given, the gate analyses the
asked-for part instead, and refuses `trim-not-eligible <reason>` when that is refused too. Without
the args it is `candidate-ineligible <RouteAnalysisStatus>` as before. The gate line ends with
`trimEligible=true|false|<not-asked>`. The Logistics window finds the part by itself (`UiAction
op=target window=routetrim mission=`); the seam never picks one.

**The create refusals are walked in `RouteCandidateFinder.DeriveCandidates`' OWN gate
order** (dismissed -> finished -> eligible -> already-promoted) so the token names the FIRST
gate that closed and a lane's fix is the right one: `tree-not-finished` wants the
flight merged or discarded first, `candidate-ineligible` means the FLIGHT did not produce a promotable
supply run and is a fixture question. The analysis status rides as a compound tail
(`candidate-ineligible%20MissingRouteProof` on the wire, the `refly-gate` shape) so a lane
learns WHY the analysis rejected rather than merely that it did; the harness classifies off
the head token, so the tail costs nothing there.

**`route-action-refused` is ERROR while every create refusal is REJECTED**, and the line is
drawn exactly where `SimulateStockSwitchClick` draws it: the create refusals all happen
BEFORE any side effect, whereas the operation refusal happens because the verb reached the
production call and the PRODUCT declined (`TryActivate` is Paused-only;
`TrySendOneCycleNow` refuses `InTransit` / `EndpointLost` / `SourceChanged` /
`MissingSourceRecording`; `TryPause` refuses an already-Paused route). A REJECTED there
would claim the seam declined to act. NOTE for spec authors: `pause` on an already-paused
route is therefore an ERROR, not a green no-op - deliberately, because an OK would make the
assertion vacuous.

**Payload.** `create`: `action`, `created=true`, `route`, `name`, `tree`, `status`,
`intervalSeconds`, `transitSeconds`, `cadence`, `stops`, `manualLoopsCleared`. Operations:
`action`, `route`, `name`, `match` (which selector tier hit), `applied`, `statusBefore`,
`status`. The before/after status pair is not decoration - it is what turns a silent
no-op into something a lane can assert on.

**`action=rescan route=<sel>` (added 2026-10-25 for lane RS-1)** is the Logistics window's
"Re-scan for endpoint" button. The button's click body moved into
`LogisticsEndpointRescan.Run` (`UI/LogisticsEndpointRescan.cs`) and both the button and
this action call it, so they print the same `[UI]` `Logistics: endpoint re-scan route=...`
line and hand a full hit to the same `RouteOrchestrator.TryRecoverEndpointLostAfterRescan`.
A single-stop route re-scans its one stop; a multi-stop route re-scans every stop and
recovers only when all resolve. The action is refused `REJECTED rescan-not-offered`
(gate-class, `driver-gate`) when the route's row would not draw the ENABLED button
(`LogisticsEndpointRescan.IsOffered`: not EndpointLost, or no surface stop with a body). A
scan that misses is still OK: it is a press the player can make. Payload: `action`, `route`,
`name`, `match`, `stops`, `resolved` (stops found), `allResolved`, `recovered` (the recovery
accepted the route), `statusBefore`, `status`; closing line `Info` "routecommand complete
action=rescan route= name= match= stops= resolved=N/M allResolved= recovered= statusBefore=
status=". It dirties the window's legibility cache like the other actions.

**`action=trim route=<sel> start=<s> [end=<n>]` and `action=sections route=<sel>`
(added 2026-12-12, plan `docs/dev/done/plans/plan-route-loop-start-choice.md` step B).** `trim`
is the Trim window's Apply button: `RouteTrimService.Apply`, which re-runs the route
analysis and builder for the chosen start and end and copies the definition fields onto
the stored route (identity and runtime fields kept, caches reset, escrow dropped, a
`RouteTrimmed` history row). The window numbers are the route's CARGO WINDOWS in dock
order, 1-based, over the UNTRIMMED run (`RouteTrimService.CargoWindowIds`: a mid-tree
origin's own dock window is number 1, then every stop): `start=stop:<n>` starts the run at
that window's undock, `start=default` is the untrimmed start, `start=mining` starts it at
the first mining window that fed the delivered tanks (refused `trim-not-eligible
no-contributing-harvest` when nothing mined is delivered); `end=<n>` ends at that window,
and `end=` at the last window is the untrimmed end. `start=default` with no `end=` undoes a
trim. The same two args on `create` hand the choice to
`RouteCreationService.CreatePausedFromCandidate`, so a created-trimmed route and a
created-then-trimmed route carry the same definition; its OK payload then adds `start` and
`end`. `trim` answers OK with `action`, `route`, `name`, `match`, `start`, `end`,
`spanStartUT`, `spanEndUT`, `stops`, `transit`, `status`; the service logs one `[Route]`
`Trim applied: route= old=[...] new=[...] oldSpan= newSpan= ... stops=a->b` line, or `Trim
refused: route= reason= detail=`. `sections` is read-only: `RouteTrimService.BuildSections`,
the Trim window's rows; OK payload `action`, `route`, `name`, `match`, `count`,
`cargoWindows`, then per row `section<i>` (kind: `LaunchLeg`, `DockedStop`, `Flight`,
`Mining`, `Tail`), `section<i>window` (cargo window number, `-` for none),
`section<i>startUT`, `section<i>canStart`, `section<i>canEnd`, `section<i>ticked`, and one
`routecommand sections` Info line per row. It refuses with the service's token
(`trim-source-missing`, `trim-not-eligible`). Both dirty nothing but the legibility cache
(`trim` only).

**`action=goto route=<sel>` and `action=watch route=<sel>` (added 2026-12-23, plan
`docs/dev/done/plans/plan-routes-1-0-6.md` T5.5).** The route row's Go to and Watch buttons, through
the press bodies the drawn buttons call. Refused `logistics-window-closed` while the Logistics
window is closed, and `press-greyed <reason>` where the row draws the button greyed (Watch is
live in flight only, while the route's ghost flies). Payload `action`, `route`, `name`, `match`,
`status`, then `recording` (the recording whose mission the Missions tab opens on) or `watching`
(read back after the press; a second press stops the watch and answers `false`). Closing line
`Info` "routecommand complete action= route= name= match= status= recording=|watching=".

**`action=warp-next route=<sel>` (added 2027-01-01, todo ROUTE-WARP-TO-NEXT-RUN).** The route
details' Warp to next... button, through the press body the drawn button calls
(`LogisticsWindowUI.TryPressRouteWarpToNext`), with the same two refusals. Payload as above, then
`warp=start`, or `warp=stop` when this route's warp was running. It answers at the press: the warp
starts with the next Update and its end is the log line `[RouteWarp] Warp arrived route= '' stop= ut=
targetUT= errS= launchInS= maxRate= realS=` (or `Warp ended route= reason=`). A lane waits for it in real time
with `FrameProbe`, never with `WarpToUT`, which would set the rate itself.

**What v1 leaves for later:** `delete` / `dismiss` / `link` / cadence edits. Each is a
separate production surface with its own confirmation dialog and none is on the
create-and-run path this verb exists to unblock; all are additive under the seam's
"readers ignore unknown keys" clause.

**Diagnostic logging:** `Info` "routecommand start action= tree= route= name= interval= start= end=",
then for `create` the whole gate input set on one line - `Info` "routecommand create gate
tree= treeFound= dismissed= sealed= eligible= status= alreadyPromoted= refusal=", so a
refusal is reconstructable from the log alone - closing with `Info` "routecommand complete
action=... " or `Warn` "routecommand rejected reason=..." / "routecommand refused action=
route= statusBefore= status=". The shared funnel emits its own `[Route]`
"CreatePausedFromCandidate created tree= route= name= status= interval= transit= cadence=
manualLoopsCleared=" line, which is what a spec pins for the creation itself.

#### StashSlot (the seventh promoted reserved verb)

**Contract.** `SealSlot`'s dispatch row verbatim: precondition `RequiresGameLoaded` (the
verb reads and mutates SAVE-scoped state only - `ParsekScenario.RewindPoints` and one
committed recording's `MergeState` - and the Recordings table it reproduces is open in
FLIGHT and at the KSC alike), the two dispatch rejects `load-in-flight` and
`merge-journal-in-flight` (a merge journal mid-finalize walks and rewrites the same
supersede list and tip `MergeState`), and NO `recording-active` reject (a player can press
Stash with a recorder running). SINGLE-PHASE on the 60 s default budget: `TryStash` is
synchronous, so the read-back is a final answer.

**The button is gone (owner, 2026-12-26).** A safely ended ship's row shows `Fly`, which needs
no open slot, so nothing a player can press reaches this path any more. The verb stays because
lanes use it to hold a rewind point and to stand for saves that carry a stashed slot.

**It drives the production path.** The stash goes through
`UnfinishedFlightStashHandler.TryStash`, which the per-row Stash button called. The handler
re-runs the resolver that now decides the row's `Fly`
(`UnfinishedFlightClassifier.TryResolveStashableRewindPointForRecording`: visibility, slot
resolution, the not-yet-stashed guard, a default verdict that must be a stash override -
`stableTerminal`, `stableTerminalFocusSlot` or `noFocusSignalOrbiting` - a terminal in
{Landed, Splashed, Orbiting, SubOrbital} and no retry-blocking recording action), then sets
the monotonic `ChildSlot.Stashed` bit and `StashedRealTime`, demotes the slot's effective
chain+supersede tip `Immutable -> CommittedProvisional` with its sidecars dirty, and bumps
`ParsekScenario.BumpSupersedeStateVersionLive()`. Every resolver refusal precedes the first
write. The verb persists NOTHING: a lane that reloads from disk after it
must take an explicit `SaveGame` step, as a player would have to save.

**Arguments - one spelling.**

| arg | values | meaning |
|---|---|---|
| `rp` | `RewindPointId` | the rewind point (a `${h.rp0}` capture from `ListHandles kind=rewindpoints`) |
| `slot` | slot index (int >= 0) | `ChildSlot.SlotIndex` under `rp=` |

`SealSlot`'s slot-mode vocabulary verbatim, including that an ABSENT `slot=` is just an
unresolvable target. There is no `tree=` mode: stashing is a per-slot player intent, and a
tree-wide stash would open slots nobody asked for. The recording handed to the handler is
the slot's EFFECTIVE tip (`ChildSlot.EffectiveRecordingId` over `RecordingSupersedes` - the
slot-vessel walk, so on RF-20 it is the pod stack re-boarded after its own EVA), the same
recording the handler demotes and `SealSlot`'s slot mode hands `TrySeal`; it is always
visible, so it is a row a player could click.

**The read-back.** After a successful `TryStash` the verb checks (1) that the ADDRESSED slot
now carries the Stashed bit (the handler resolves its slot from the recording, so a tip that
also belongs to another rewind point's slot could land the stash elsewhere) and (2) that the
slot's row reads as an Unfinished Flight through the predicate the table's Fly button reads,
`UnfinishedFlightClassifier.IsVisibleUnfinishedFlight` - on the slot's origin recording
first, then on the tip, because the Unfinished Flights list draws ONE row per slot on that
anchor (`EffectiveState.TryResolveUnfinishedFlight`'s dedupe: the tip row of a slot whose
origin is visible is a suppressed peer). An OK therefore means "the player would now see
Fly on this slot's row", and `unfinishedRow=` names the row.

**NOT idempotent, unlike `SealSlot`.** A second press is refused by the same resolver that
hides the button (`alreadyStashed`), because `ChildSlot.Stashed` is monotonic and the
handler refuses it; a spec that re-stashes must `expect = "ERROR"`.

**Payload.** `rp`, `slot`, `tip`, `stashed` (the addressed slot's bit after the call),
`tipMergeStateBefore`, `tipMergeState`, `unfinishedFlight`, `unfinishedRow` (empty unless
the read-back found the row).

**Typed-error taxonomy.**

| verdict | `msg` | when |
|---|---|---|
| REJECTED | `target-arg-missing` | no `rp=` |
| REJECTED | `unknown-slot` | `slot=` absent / unparseable / negative / unmatched under `rp=` |
| REJECTED | `unknown-rp` | no rewind point carries that id |
| ERROR | `no-scenario` | no `ParsekScenario.Instance` |
| ERROR | `stash-refused <handlerReason>` | the production handler declined (`alreadyStashed`, `alreadyUnfinishedFlight`, `downstreamBp`, `evaCrewJoinedForeignVessel`, `unsafeTerminal:<t>`, `recordingAction:<summary>`, `recording is superseded`, ...) or the seam found no tip (`tip-unresolvable`) |
| ERROR | `stash-resolved-other-slot` | the handler stashed, but not the addressed slot |
| ERROR | `stash-not-unfinished <reason>` | the handler stashed, but neither the origin nor the tip row reads as an Unfinished Flight |

`stash-refused` is ERROR for `SealSlot`'s `seal-refused` reason: the verb reached the
production handler and something that is not the seam declined. The last two are post-act
product inconsistencies. **No new `_SEAM_REFUSAL_SUBKINDS` rows**: every REJECTED token is
already mapped for `SealSlot` / `InvokeRewind`, and the ERRORs stay unmapped on purpose.

**Harness roles.** `world-mutating` on the tail axis (a monotonic bit plus a tip demotion
that keeps the rewind point alive and puts a new Unfinished Flight on the table) and
`recording` on the post-mission gating axis (the OK is a read-back of Parsek's own merge
state, never a claim about a kerbal).

**Diagnostic logging:** `Info` "stashslot start rp= slot=", then `Info` "stashslot complete
rp= slot= tip= tipMergeState=<before>-><after> stashed=true unfinishedFlight=true
unfinishedRow=<id>", or `Warn` "stashslot refused rp= slot= tip= msg=stash-refused <reason>"
(the refusal changed nothing and is the outcome the player gets as a screen message), or
`Error` "stashslot readback-failed rp= slot= tip= msg=<...>" / "stashslot tip-unresolvable
...". The handler's own `[UnfinishedFlights]` line "Stashed slot= rec= bp= rp= tip=
tipMergeState= tipDemoted= terminal= reaperBlocked=" (or "Stash unavailable rec= reason=")
still fires, so a lane pins THAT for the state change and this verb's line for the command
outcome.

#### DeleteRecording (REMOVED 2026-09-26)

The verb, its applier (`ParsekTestCommandAddon.DeleteRecording.cs`) and its lane
`S0.11-ksc-table-delete` were removed with the Recordings table's delete button, by the
operator ruling that recordings are never player-deletable (a deletion breaks the timeline
and the ledger). The table goes back to **43 implemented / 5 reserved**. The `ParsekKSC`
committed-list subscriber the verb existed to drive stays pinned headlessly by
`CommittedListNotificationTests`, and its only remaining single-row removers are internal
(the merge-journal rollback of a session-provisional Re-Fly recording, Re-Fly and
load-time sweeps). A spec that names the verb is refused
pre-launch by `validate_spec`, and the seam answers it as an unknown verb.

#### ListHandles (additive; the R10 handle-list verb)

**What it closes.** Until R10 nothing a driven run could read named a LIVE object. Every
verb that addresses one - `InvokeRewind rp=`, `SealSlot rp=`, `SimulateStockSwitchClick
pid=`, `DeleteRecording index=` - took an id the spec author had to know in advance, and a
live id is a fresh `Guid` (RewindPoints, recordings, trees) or a launch-assigned
`persistentId` (vessels). S1.5's own header names the wall exactly: "a seam channel
exposing the live RewindPoint id (InvokeRewind matches RewindPointId EXACTLY and live ids
are fresh GUIDs ...; RecordingState's payload is recording/tree/points/scene only)". The
harness half of the answer is the `${step.field}` substitution in
`design-autotest-harness-core.md` ("Runtime handles"); this verb is the seam half: an
OBSERVATION verb whose payload is a flat, index-suffixed enumeration of one handle
family, so a later step can name a member by `${<step>.rp0}` and the harness carries the
live id onto the wire.

**Why a new verb rather than a wider `RecordingState`.** `RecordingState` is a
FLIGHT-flavoured four-field snapshot that eleven committed lanes and the R1 mission
machine read by exact key; widening it would put an unbounded list on every one of those
lines and every one of those readers. A list verb with a REQUIRED `kind=` keeps each
family on its own bounded line and leaves the four-field payload byte-identical. It is
the `ExportRenderManifest` shape: ADDITIVE (31 -> 32 implemented, reserved unchanged at
5), never in the reserved envelope, read-only with respect to the game world.

**Contract.** `RequiresGameLoaded` (`ParsekScenario.Instance` and the committed store
exist in every loaded scene; the `active` family answers with an empty tree outside a
live FLIGHT rather than deferring). SINGLE-PHASE (a synchronous walk of in-memory state),
so it rides the 60 s default budget, which only ever bounds the game-not-loaded defer.
No side effects, so every refusal is `REJECTED` and there is no `ERROR` terminal.

| arg | values | meaning |
|---|---|---|
| `kind` | `rewindpoints` \| `committed` \| `active` \| `chains` \| `routes` \| `timeline` \| `sites` \| `rivals` \| `board` | REQUIRED. Which handle family to enumerate. Fail-closed, case-sensitive (the `LoadGame scene=` rule): absent is `REJECTED kind-arg-missing`, anything else is `REJECTED kind-arg-invalid kind=<raw>`. Mirrored in `hlib.VERB_SCOPED_CLOSED_ARGS` so a typo is INVALID(spec-invalid) before a boot. |
| `expectSite` | `0` to `3` | OPTIONAL, `kind=sites` only, together with `tolerance`: compares the reading with that slot of the race site table (see `kind=sites`). On any other family `REJECTED expect-site-kind-mismatch`; no slot of the table, or missing beside a `tolerance`, `REJECTED expect-site-invalid`. Checked pre-launch by `hlib.validate_list_handles_expect_site`. |
| `tolerance` | metres above 0 | OPTIONAL, with `expectSite`. Missing beside it, not a finite number or not above 0: `REJECTED tolerance-invalid`. |
| `expectDigest` | eight lowercase hex digits | OPTIONAL, `kind=chains` only. The digest of an earlier chains capture, normally `${<label>.digest}`; the answer then carries `expected=` and `match=`. On any other family `REJECTED expect-digest-kind-mismatch`; any other shape (including an unsubstituted `${...}`) `REJECTED expect-digest-invalid`. Checked pre-launch by `hlib.validate_list_handles_expect_digest`. |

**Payload grammar.** Every value is `InvariantCulture` and percent-encoded on the wire
like every other payload; keys are `<family><i>` and `<family><i><attr>` with `i`
zero-based in a DEFINED order, so a spec can name the first / the newest member without
knowing its id. Each family carries `count=<total>` and `truncated=<bool>`: the payload
is CAPPED (16 rewind points x 8 slots, 32 committed recordings, 16 background members)
because a seam line is a single wire token list, and `truncated=true` is the reader's
signal that `count` exceeds what was enumerated - never a silent cut.

- `kind=rewindpoints count=<n> truncated=<b> rp<i>=<RewindPointId> rp<i>ut=<UT>
  rp<i>provisional=<b> rp<i>corrupted=<b> rp<i>slots=<m> rp<i>slot<j>=<OriginChildRecordingId>
  rp<i>slot<j>open=<b>` in `ParsekScenario.RewindPoints` list order (append order, so
  `rp<count-1>` is the newest). `open` is true iff the slot's EFFECTIVE tip
  (`ChildSlot.EffectiveRecordingId` over `RecordingSupersedes`, the SealSlot lookup)
  resolves to a committed recording that is not `MergeState.Immutable`; an unresolvable
  tip reads `open=false`, since nothing could be invoked or sealed through it. The
  family's single `truncated` flag covers BOTH caps (a slot cut cannot show in `count`,
  so it raises the flag too), and `rp<i>slots` always reports the untruncated total.
- `kind=committed count=<n> truncated=<b> rec<i>=<RecordingId> rec<i>tree=<TreeId>
  rec<i>pid=<VesselPersistentId> rec<i>spawnedPid=<SpawnedVesselPersistentId or 0>
  rec<i>name=<vessel name> rec<i>spawned=<b> rec<i>state=<MergeState>` walking
  `RecordingStore.CommittedTrees` in list order and each tree's recordings
  ordinal-sorted by id (a dictionary walk has no order contract). Two pids per row on
  purpose: `pid` is the craft-baked `persistentId`, reused by every launch of the same
  craft, while `spawnedPid` is the KSP-unique pid of the really-spawned vessel (0 until a
  spawn). This is the family a D18 `committed-interaction-claiming` lane reads, and
  `rec<i>spawnedPid` (never `rec<i>pid`) is the `SimulateStockSwitchClick pid=` a
  committed-spawned-clone switch needs.
- `kind=active tree=<TreeId or empty> activeRec=<RecordingId or empty> activePid=<pid or 0>
  bg=<n> truncated=<b> bg<i>pid=<pid> bg<i>rec=<RecordingId>` from the live
  `ParsekFlight` tree's `BackgroundMap`, members sorted by pid ascending. This is the
  family the D5 `chain-continuation-switch` lane reads: `bg<i>pid` is the switch target
  the consume site's bg-member-continuation route requires
  (`activeTree.BackgroundMap.ContainsKey(newPid)`, ParsekFlight `TryConsumeStockActionIntent`).
- `kind=chains count=<n> truncated=<b> evaluated=<b> digest=<hex8> [expected=<hex8>
  match=<b>] chain<i>pid=<claimed vessel pid> chain<i>links=<n> chain<i>tip=<TipRecordingId>
  chain<i>spawnUT=<UT, "R"> chain<i>terminated=<b> chain<i>trees=<n>
  chain<i>treeIds=<id,id,...>` from `ParsekFlight.ActiveGhostChains`
  (the chains the flight scene KEEPS after `FilterAndGhostChains`: future spawn UT, not
  terminated - so `terminated` reads false on every member today and is carried for the
  day that filter changes), sorted by pid ascending, capped at 16. `evaluated` is
  whether this flight-scene instance has run `EvaluateAndApplyGhostChains` at all
  (`ParsekFlight.GhostChainEvaluationCount > 0`), which is what separates "derived an
  empty set" from "never derived one"; outside FLIGHT the answer is the empty,
  unevaluated one. `digest` is FNV-1a 32 over `pid|links|tip|spawnUT(R)|terminated;` per
  chain in pid order, covering EVERY chain (not only the enumerated ones); the empty set
  is `811c9dc5`; `trees` / `treeIds` (the DISTINCT tree ids among the chain's links,
ordinal-sorted, comma-joined) are outside the digest, so a digest pinned before they existed
still holds, and each enumerated chain also writes one Info line `listhandles chain index=<i>
pid=.. links=.. trees=.. treeIds=.. tip=..` read out of the built payload, which is what the D18
`cross-tree-chain-linking` lane (CI-4) pins: one chain pooled by pid from two committed trees.
The digest exists so the D18 `chain-state-rederived` readback can be compared
  BY THE SEAM: a capture before `SaveGame` + `LoadGame` is labelled, and the capture
  after passes `expectDigest=${<label>.digest}`, so the answer's `match=` is the
  comparison and the Info line carries it into KSP.log. This family carries ONE
  readiness defer: in FLIGHT, before `OnFlightReady` (`ParsekFlight.FlightReadyObserved`
  false, or no `ParsekFlight` yet), the dispatcher answers `DEFER ghost-chains-pending`,
  because `LoadGame` completes on the scene switch a second or more before
  `OnFlightReady` derives the chains, and an undeferred read would observe the previous
  instant. The other families are untouched by it.
- `kind=routes count=<n> truncated=<b> dormant=<n> route<i>=<RouteId> route<i>name=<name>
  route<i>status=<RouteStatus> route<i>completed=<n> route<i>skipped=<n>
  route<i>cursor=<LastObservedLoopCycleIndex> route<i>windowAnchor=<n>
  route<i>loopAnchorUT=<UT, "R"> route<i>segment=<n> route<i>pendingStop=<n>
  route<i>cycleStartUT=<UT or none> route<i>pendingDeliveryUT=<UT or none>
  route<i>sendOnce=<b> route<i>pauseAfter=<b> route<i>origin=<pid or ksc> route<i>stops=<m>
  route<i>stopPids=<pid,...> route<i>stopFired=<LastFiredCycleIndex,...>
  route<i>dispatched= debited= pickedUp= delivered= paused= resumed= held=<n>
  route<i>sources=<m> route<i>sourceIds=<short id,...>
  route<i>sourceEpochs=<captured/live,...> route<i>sourceDrift=<token>
  route<i>cargo=<stop:item=off|spaces,...>` from
  `RouteStore.CommittedRoutes` in store order, capped at 16 routes and 8 listed stops and 8
  listed sources per route (a stop or source cut raises `truncated`; `stops` and `sources`
  are the full counts); the seven event counts are the route event log rows carrying the
  route's id, by type. The source keys are the route's fixed source set read against the
  current ERS by `RouteStore.DescribeSourceState` (read-only, no status change, no
  per-route log): each ref's short recording id, its captured sidecar epoch beside the
  live recording's effective epoch (a pending advance counted, as the revalidation
  compares it; `missing` when the recording is not in ERS), and the first problem the
  next `RevalidateSources` would see: `none`, `missing:<id>`, `<field>:<id>` (the drift
  field, e.g. `sidecar-epoch`) or `no-sources`. RSF-1 reads them to show a reflight of
  the route's transport left the sources unchanged. Scene-agnostic:
  the route store is a process static every scene ticks. The `cargo` key (2026-12-27) lists the
  cargo settings that are not at their default, e.g. `0:LiquidFuel=off,0:evaChute=2`, or `none`. This is the route read-back the
  reload lanes take right after a load and before the next tick (roadmap C2, IR-1 / IR-2):
  the cursor and the event counts separate "the load put the route back where the loaded
  save had it" from "the abandoned future's cursor swallowed the next crossing" and from
  "the cycle ran twice". There is no pending recovery credit field: supply routes carry no
  money since 2026-10-21. Each enumerated route also writes one Info line `listhandles
  route index=<i> id=.. name='..' status=.. completed=.. ...` (the keys in
  `TestCommandListHandles.RouteLogLineKeys` order, read out of the built payload), and the
  summary line gains ` dormant=<n>`.
- `kind=timeline count=<n> truncated=<b> recordingRows=<n> actionRows=<n> legacyRows=<n>
  milestoneRows=<n> legacyMilestoneRows=<n> retired=<n> retiredWithTwin=<n>
  retiredTwinCopies=<n> retiredTwinRows=<n> retired<i>type=<GameActionType>
  retired<i>subject=<twin key subject or empty> retired<i>ut=<UT, "R"> retired<i>twinCopies=<n>
  retired<i>twinRows=<n>` (`TestCommandListHandlesTimeline.cs`, pure `TestCommandTimelineReadback`).
  `count` and the `*Rows` counts are over the Timeline the window would draw, built by
  `TimelineWindowUI.BuildFromLiveState` (the window's own call: ERS, ELS, the milestone store,
  `GameStateStore.IsEventVisibleToCurrentTimeline`, the game mode, the tombstoned rows), split by
  `TimelineEntry.Source`; `legacyMilestoneRows` counts legacy rows whose event is
  `MilestoneAchieved`. `retired` is `EffectiveState.ComputeRetiredLedgerActions` (the ledger
  minus the ELS), `retiredWithTwin` those with a legacy-twin key
  (`TimelineBuilder.GetLegacyDuplicateKey`). `retiredTwinCopies` is computed from the STORE,
  not from the built rows: committed milestone-store events that would be legacy-row candidates
  (`TimelineBuilder.IsLegacyRowCandidate`), carry a retired twin key and no effective row's key;
  `retiredTwinRows` is the built legacy rows carrying a retired twin key
  (`TimelineEntry.LegacyKey`). So copies > 0 with rows = 0 is the phantom fix observed
  (todo TIMELINE-PHANTOM-MILESTONE-AFTER-REFLY-OF-LATER-SEGMENT; rows > 0 is the phantom).
  Retired rows are listed in ledger order, capped at 16 (`truncated`; the counts cover all);
  the per-row twin counts are attributed to the first retired row carrying that twin. The
  summary Info line is `listhandles timeline <the summary keys in
  TestCommandTimelineReadback.TimelineLogLineKeys order>` and each listed row writes `listhandles
  timeline retired index=<i> type=.. subject=.. ut=.. twinCopies=.. twinRows=..`, both read out of
  the built payload and mirrored in `hlib.LISTHANDLES_TIMELINE_LOG_KEYS` /
  `LISTHANDLES_TIMELINE_RETIRED_LOG_KEYS` (`ListHandlesSourceSyncTests`). Scene-agnostic (every
  input is a process static). First consumer: TL-1.

- `kind=sites count=<n> truncated=<b> body=<home body or none> scLat=<deg> scLon=<deg>
  scAlt=<m> recoveryLat=<deg> recoveryLon=<deg> site<i>=<site name> site<i>point=<spawn point
  name> site<i>kind=<facility|alternate> site<i>editor=<EditorFacility> site<i>lat=<deg>
  site<i>lon=<deg> site<i>alt=<m> site<i>src=<cache|transform|none> samples=<m>
  sample<j>=<name> sample<j>lat=<deg> sample<j>lon=<deg> sample<j>height=<m>`
  (`TestCommandListHandlesSites.cs`, pure `TestCommandSitesReadback`; multiplayer T-07). The
  stock site baseline of design-competitive-multiplayer 7.3: `sc*` is the working space
  center's position read from its live transform (`SpaceCenter.Instance.SpaceCenterTransform`
  through the body), `recovery*` the latitude / longitude the space center cached at its start
  (what stock's recovery distance is measured from); `site<i>` is one row per spawn point of
  every stock launch site, the space center's own facilities
  (`PSystemSetup.SpaceCenterFacilityLaunchSites`, the pad and the runway) first and then the stock alternate
  sites set up in this game (`PSystemSetup.LaunchSites` filtered by `IsStockLaunchSite`), each
  group ordinal by site name then point name, capped at 16 (`count` is the full total);
  `src=cache` reads the spawn point's own cached position (what stock spawns from),
  `transform` its transform when the cache is not set, `none` neither. `sample<j>` is the
  terrain height (`CelestialBody.TerrainAltitude`, negative allowed) at the fixed sample points
  `TestCommandSitesReadback.SamplePoints`: `pad` (-0.0972, -74.5575), `runwayWest`
  (-0.0502, -74.7300) and `runwayEast` (-0.0502, -74.5000), then `siteOnePad`, `siteTwoPad` and
  `siteThreePad`, the pads of race sites 1 to 3 off `SiteTable` (R2-12). Degrees are `F7` and metres `F3`, invariant: the positions come from world
  transforms whose last bits move with the floating origin, so a round-trip format could not
  be pinned. A value that cannot be read is `none`; nothing is refreshed or written (no stock
  cache is recomputed by the read). Any scene. The summary line gains ` body=<b>
  samples=<m>`, and the read writes one Info line per fact, read out of the built payload:
  `listhandles sites spaceCenter body=.. lat=.. lon=.. alt=..`, `listhandles sites recovery
  lat=.. lon=..`, one `listhandles sites launchSite index=<i> name='..' point='..' kind=..
  editor=.. lat=.. lon=.. alt=.. src=..` per enumerated spawn point and one `listhandles sites
  terrain index=<j> name=.. lat=.. lon=.. height=..` per sample, mirrored in
  `hlib.LISTHANDLES_SITES_*` (`ListHandlesSourceSyncTests`). `expectDigest=` is refused on it
  like every non-chains family. First consumer: RACE-0-stock-sites-baseline.

  With `expectSite=<slot> tolerance=<m>` (multiplayer T-46; pure `TestCommandSitesCheck`) the read is
  also compared with that slot's row of `SiteTable`, and the payload gains `expectSite=<slot>
  tolerance=<m> mismatches=<n>` and, per compared fact, `check<i>=<name> check<i>off=<m or none>
  check<i>result=<ok|mismatch>`: `spaceCenter` (place and height), `recovery` (place), both held to
  stock's place of the `SpaceCenter` object or both to the one Kopernicus gives it (the middle of the
  KSC, 312 m further east), whichever the object is nearer to, `pad` and
  `runway` (the place of the launch points; their height goes with the building's level, and the
  runway counts from the nearest of the three levels' start spots) and `ground` (the terrain height at
  the site's pad). `off` is the distance in metres; on the tolerance is `ok`, and a fact that could not
  be read, or another home world, is `mismatch`. The table's own
  numbers are rounded and a site is lifted flat, so a right one reads up to 2.4 m off (the pad at
  site 3): 3 m is the tolerance to use. The answer is OK either way; a lane pins the log:
  `listhandles sites check index=<i> name=.. site=.. off=.. tolerance=.. result=..` per fact, then
  `listhandles sites checked site=.. tolerance=.. mismatches=..`. Consumer: SITES-1-four-sites.

- `kind=rivals count=<n> truncated=<b> lane=<no-race|none|on|stopped> rival<i>=<first 8 of the player
  id> rival<i>slot=<site slot> rival<i>look=<look> rival<i>seq=<share number> rival<i>recs=<recordings>
  rival<i>files=<here>/<all> rival<i>ghosts=<m> ghosts=<total> ghost<j>=<recording id>
  ghost<j>player=<first 8> ghost<j>body=<body> ghost<j>alt=<m> ghost<j>verdict=<verdict>
  ghost<j>mesh=<b> ghost<j>vessel=<b> ghost<j>colliders=<n> ghost<j>commNet=<b> ghost<j>iconBody=<body>
  ghost<j>iconAlt=<m> ghost<j>fromShip=<m>`
  (`TestCommandListHandlesRivals.cs`, pure `TestCommandRivalsReadback`; multiplayer T-20). The rivals
  this PC knows, read from its own files now (never the shared folder), by player id, at most 8, and the
  rival flights that have a ghost in the flight scene, by player id then recording id, at most 16.
  `slot` and `look` come from the standing in effect, else the join record, else `none`; `seq` is 0 with
  no standing in effect. `lane` is `no-race` in a save with no running race, `none` in a scene that
  draws no rivals, `stopped` after a fault. `verdict` is what the lane decided about the flight this
  frame (`play`, `not-drawn`, ...); `body` and `alt` are `none` until the ghost is placed, and those of a
  ghost too far to be drawn (50 km and more) can be old: it is placed only around some events and, on a
  recorded orbit, under warp. `iconBody` and `iconAlt` are where its icon stands on the map now, `none` without
  one (debris): a lane that reads a far flight's height pins these. `fromShip` is how far it is drawn from
  the player's ship, `none` without a mesh. What a rival's
  ghost must never be: `vessel` (a vessel hangs on it, or one that is no map marker stands exactly where
  it is), `colliders` (enabled ones), `commNet` (it relays). Any scene. The summary line gains
  ` lane=<token> ghosts=<n>`, and the read writes `listhandles rival index=<i> player=.. slot=..
  look=.. seq=.. recs=.. files=.. ghosts=..` per listed rival and `listhandles rivalGhost index=<j>
  rec=.. player=.. body=.. alt=.. verdict=.. mesh=.. vessel=.. colliders=.. commNet=.. iconBody=.. iconAlt=.. fromShip=..`
  per listed ghost,
  mirrored in `hlib.LISTHANDLES_RIVALS_*` (`ListHandlesSourceSyncTests`). First consumer: RACE-3 (T-26).

- `kind=board count=<rows> truncated=false ladder=<ladder id or none> testGame=<b> players=<p>
  held=<h> player<i>id=<player id> player<i>name=<display name> player<i>seq=<share number or 0>
  player<i>points=<total, two decimals> player<i>held=<n> row<j>id=<ladder milestone id>
  row<j>holders=<player ids, comma-joined, or none> row<j>names=<their names> row<j>ut=<the
  earliest date that counts, "R", or none> row<j>points=<what each holder gets>
  row<j>marks=<player id>@<ut>:<mark> ...` (`TestCommandListHandlesBoard.cs`, pure
  `TestCommandBoardReadback`; multiplayer T-30). The board of design-competitive-multiplayer 7.8 as
  the session's last run of the exchange worked it out (`RaceRuntime.Board`); the read computes
  nothing. Players are in player id order, this PC's own among them; `seq` is the share whose dates
  they are listed with. A row is a ladder milestone that some player has a date for, in ladder order;
  `held` counts the rows that have a holder. The marks: `bad-date`, `unverified:<why>`
  (`no-flight`, `flight-not-listed`, `not-covered`), `tool:<kind>` (a `ToolKind` name; R6-01),
  `parts:<part names, comma-joined, "=changed" behind one with changed values>` and
  `save-mark:<kind>@<its ut>` (R6-12), `not-in-orbit` (a docking, R7-04), and
  `seen-first:<rival's player id>@<the rival's ut>` (no retakes; R6-02), which
  take the score from that date, and `test-tools` (the test tools in a test game), `history-incomplete`
  (no retakes cannot be checked), `after-the-end` (R6-03), `arrived-late` (R6-04), `not-checked-here`
  and `cannot-watch-here`, which do not. Outside a race, before
  the first run and for an unknown ladder the answer is `ladder=none` with no players and no rows.
  Any scene, no defer. The summary line gains ` ladder=.. testGame=.. players=.. held=..`, and the
  read writes one Info line per player, `listhandles board player index=<i> id=.. name='..' seq=..
  points=.. held=..`, and one per row, `listhandles board row index=<j> id=.. holders=.. names='..'
  ut=.. points=.. marks='..'`, read out of the built payload and mirrored in
  `hlib.LISTHANDLES_BOARD_*` (`ListHandlesSourceSyncTests`).

- `kind=racetimeline count=<events> truncated=false today=<own game day> players=<p> launches=<l>
  milestones=<m> player<i>id=<player id> player<i>name=<display name> player<i>rank=<place, 0 without
  a point> player<i>points=<total, two decimals> player<i>day=<last day flown, 0 for none>
  player<i>synced=<the share's UTC time, or none> event<j>day=<game day> event<j>player=<player id>
  event<j>what=launch|milestone event<j>id=<recording id, or milestone id> event<j>place=<1 to 4, 0
  for none> event<j>points=<..> event<j>ship=<name, or none> event<j>site=<launch site, or none>`
  (`TestCommandListHandlesRaceTimeline.cs`, pure `TestCommandRaceTimelineReadback`; multiplayer
  R7-06). What the Ranking and Timeline tabs of the Space Race window are drawn from
  (`RaceTimeline.Build` over the view the window builds, the final score after the end), with no day
  folded and no launch gathered, whether the window is open or not. After an end the window's own Timeline
  tab shows the current state instead (R9-05). Players from the left column on, events by day
  and column. Not `kind=timeline`, which is the single-player Timeline window. Outside a race and before
  the first run: `today=0`, no players, no events. Any scene, no defer. The summary line gains ` today=..
  players=.. launches=.. milestones=..`; one Info line per player, `listhandles racetimeline player
  index=<i> id=.. name='..' rank=.. points=.. day=.. synced=..`, and one per event, `listhandles racetimeline
  event index=<j> day=.. player=.. what=.. id=.. place=.. points=.. ship='..' site='..'`, mirrored in
  `hlib.LISTHANDLES_RACETIMELINE_*` (`ListHandlesSourceSyncTests`). First consumer: RACE-6.

**Observability.** One Info line per call, `listhandles kind=<k> count=<n>
truncated=<b>`, with the chains family appending ` evaluated=<b> digest=<hex8>` and, when
compared, ` expected=<hex8> match=<b>`, the routes family ` dormant=<n>` and the sites
family ` body=<b> samples=<m>`, the rivals family ` lane=<token> ghosts=<n>`, the board ` ladder=<id> testGame=<b> players=<p> held=<h>`, the race timeline ` today=<d> players=<p> launches=<l> milestones=<m>` (a refusal logs `listhandles rejected reason=<r> kind=<raw>` at Warn,
with ` expectDigest=<raw>` appended when the refusal is of that arg, the
way every other verb's refusal does). The enumerated ids themselves are NOT in
KSP.log (the pump's `exec id=<id> verdict=OK` line carries no payload): they live in
the response channel `parsek-test-responses.txt`, which the harness collects with the
run, and in the harness's own `captured` / `substituted` log lines and result-record
rows. The consumer verb's log is what puts the ACTED-ON id into KSP.log (`invokerewind
start rp=<id> slot=<n>` and `Re-Fly (Rewind-to-Separation) StartInvoke: sess=<s>
rp=<id>` for the first consumer), so the identity proof is the response line's `rp0=`
against those two, measured on `2026-09-08_0844_RH-1-live-rp-handle-rewind`.

**Pure decision.** `TestCommandListHandles` (`ParseKind`, `ParseExpectDigest`,
`ChainsDigest`, the four `Build*Payload` builders over plain DTO rows, `ChainsLogTail`,
the caps as named constants), xUnit-covered in `TestCommandListHandlesTests.cs`; the
chains defer in `TestCommandC1DispatchTests.cs`. The partial `ParsekTestCommandAddon.ListHandles.cs`
only walks the live objects into DTOs. ERS note: the walk reads `CommittedTrees`, the
un-audited tree surface SealSlot already walks, never the audited flat lists.

**Role tables.** `SEAM_VERB_TAIL_ROLE`: `inert` (RecordingState's reason: a read that
changes nothing, safe on an unmet tail). `SEAM_VERB_POST_MISSION_ROLE`: `recording` (its
OK is a read-back of Parsek's own store).

**First consumer.** `RH-1-live-rp-handle-rewind` (absorbed 2026-12-22 into `CI-2-refly-claim-tip-pid`, the same handle read and invoke): `bdock-recorded` (three harvested
RewindPoints with real `Guid` ids and their quicksaves on disk, three
`CommittedProvisional` slot tips), `ListHandles kind=rewindpoints` labelled `handles`,
then `InvokeRewind rp=${handles.rp0} slot=<the open slot>` - the first driven rewind
whose target id was never written into a spec.

#### WarpToUT (additive; the REAL rails warp)

**What it closes.** See the Update note above:
RF12-NO-SEAM-PATH-CONCLUDES-A-REFLY-IN-FLIGHT. The short form is that the seam could move
the CLOCK but not the WORLD, and every terminal-gated in-game `Rewind` cell needs a
provisional that reached an ending.

**Contract.** `RequiresWarpScene` (TC-1, 2026-10-07; `RequiresFlight` before): FLIGHT,
the Space Center or the Tracking Station, the three scenes with a stock `TimeWarp`
controller (decompiled KSP 1.12.5: the KSC / TS warp widgets and `UIWarpToNextMorning` call
`TimeWarp.fetch` in both non-flight scenes, and stock's `setRate` applies its vessel clamps
only under `HighLogic.LoadedSceneIsFlight`). In FLIGHT the ACTIVE VESSEL travels while the
clock advances, exactly as before (ladder, physics mode, refusals and log lines unchanged).
Outside FLIGHT the clock advances with no vessel to clamp it: the applier's rails ceiling is
the top of the ladder, FlightGlobals is not read, and one extra Info line
`warptout scene=<scene> outside FLIGHT: rails ladder, no vessel ceiling, maxRate=<c>`
follows the start line. **With `maxRate=1` the verb is the seam's deterministic 1x wait in
any of the three scenes**: the clock runs at 1x until it reaches `ut`, independent of how
fast the harness polls (todo HARNESS-FAST-POLLS-SHRINK-INERT-STEP-WAITS: since PR #2017 an
inert step costs one frame, so a run of inert steps is no longer a time wait). In any other
scene (main menu, editor) it is a DEFER `not-in-warp-scene`, bounded by the budget, for every
FLIGHT-only verb's reason. `ladder=phys` outside FLIGHT is `REJECTED
physics-warp-not-in-flight` (physics warp is a flight mode).

**The post-load physics hold is a DEFER, not a refusal.** Stock's `Vessel.Load` /
`Vessel.Initialize` register the `physicsHold` input lock (its mask covers TIMEWARP) and
`GoOffRails` removes it at the unpack, measured 1.0-1.2 s after OnFlightReady. A WarpToUT
sent inside that window used to be `REJECTED warp-locked holders=physicsHold`, so specs
padded inert steps before it. The dispatcher now DEFERS a WarpToUT head with
`warp-physics-hold` while TIMEWARP is locked and `physicsHold` is the ONLY holder
(`TestCommandWarpToUT.IsTransientPhysicsHoldOnly`, over the same sorted holder list the
refusal line prints), for at most `PhysicsHoldDeferMaxSeconds` (30 s) per head
(`ShouldDeferForPhysicsHold`; the addon samples the bits for a WarpToUT head only and logs
`warptout waiting out the post-load physics hold id=<id> holders=physicsHold maxWait=30s`
once per head). Any other holder (a modal dialog), a lock with no stack entry (`none`), or a
hold that outlives the bound executes and is refused `warp-locked` exactly as before.

The same hold defers a `FarWatch op=start` head (`far-watch-physics-hold`,
`TestCommandFarWatch.ShouldDeferStartForPhysicsHold`, same 30 s bound). The far watch keeps
the ship packed, so a watch started inside the hold would keep stock's lock, warp included,
set until the hand-back; the controller refuses that start `pending-physics-hold` (design
`design-far-watch.md` 8.3). The addon samples `Vessel.HoldPhysics` of the active ship for
that head only, with no watch running, and logs `farwatch start waiting out the ship's
post-load physics hold id=<id> maxWait=30s` once per head. A hold past the bound executes
and is rejected `pending-physics-hold`.

**The 1x wait goes past every TIMEWARP lock.** A WarpToUT whose cap is exactly 1
(`maxRate=1`, `TestCommandWarpToUT.OneXWaitIgnoresTimeWarpLock`) requests rate index 0 and
nothing else (`SelectRateIndex` returns 0 for it on any ladder), so no input lock on
TIMEWARP can change what it does. Its feasibility gate
(`EvaluateFeasibility(present, locked, cap)`) therefore never refuses `warp-locked`, the
dispatcher never defers it on the physics hold (`IsOneXWaitArg`), and the applier logs one
`warptout 1x wait ignores TIMEWARP lock holders=<ids> ut=<t>` line instead. A missing
`TimeWarp` controller still refuses. Measured why: RF-7T's Tracking Station dwell
(`2026-10-07_2159`, `_2200_a2`) met `holders=intro_TS`, stock
`ScenarioNewGameIntro.TSTutorialSetup`'s TRACKINGSTATION_ALL lock for the new-game
tutorial popup, which holds until a player dismisses it. The popup does not stop the clock
(decompiled: it is spawned non-modal and neither it nor `TutorialScenario` touches the time
scale or pauses; RF-7T's green `2026-09-09_0100` TS dwell ran UT 701.56 -> 705.60 in 4 s of
wall time on the same fixture). Every cap other than exactly 1 keeps the gate above
unchanged.

TWO-PHASE, and its completion is a genuine POLL rather than a settle:
`TimeJump` lands its clock synchronously and only watches the spawn queue drain, while
this verb watches a clock that advances over many frames. Budget 540 s
(`DeferralBudget.WarpToUTSeconds`), which is the harness's own
`MAX_DEFERRED_STEP_BUDGET_SECONDS` and is MEASURED rather than guessed: RF-12W's first
reading run covered 270 game-seconds in 73 real seconds while the re-flown craft was above
~30 km, and then stock's altitude ceiling dropped to rate index 0 with the craft still
descending, so the remainder ran at 1x. An initial 300 s (InvokeRewind's size) could not
cover that and would have ERRORed `warp-timeout` on a warp working exactly as designed. It
is a `DEFERRED_SEAM_VERB` on the harness side, so the same 540 s per-step cap governs any
budget a spec declares.

| arg | values | meaning |
|---|---|---|
| `ut` | InvariantCulture float | REQUIRED, ABSOLUTE, and strictly in the future. Absent / unparseable is `REJECTED missing-warp-target` (a locale comma such as `600,0` fails: InvariantCulture only); non-finite or beyond 1e12 is `REJECTED target-out-of-range`; at or before now is `REJECTED backward-warp`. |
| `maxRate` | InvariantCulture float `>= 1` | OPTIONAL cap on the rails rate the ladder may select. Absent means uncapped. Present-but-unparseable or below 1 is `REJECTED max-rate-invalid` - FAIL-CLOSED rather than ignored, so a mis-typed cap can never read as an uncapped warp. |
| `detach` | `true` | OPTIONAL. Absent keeps the blocking form above. `true` runs the SAME warp (same ladder, cap, physics mode and refusals) but answers OK as soon as the first ladder step is applied, so later steps run while the clock is still warping. See "detach=true" below. Any other value (a TOML bool reaches the wire as `True`) is `REJECTED warp-detach-invalid`, fail-closed. The harness validates it pre-launch through `hlib.VERB_SCOPED_CLOSED_ARGS`. |
| `ladder` | `phys` | OPTIONAL (coverage wave 5, D14 `warp-phys`). Absent keeps the behaviour below: whichever ladder stock is on, re-read every frame. `phys` drives stock PHYSICS warp for the whole span: it writes `TimeWarp.Mode = LOW`, selects against `physicsWarpRates` with the physics ceiling, re-asserts LOW before any rung above 1x if stock switched back (stock's `TimeWarp.Update` returns LOW to HIGH by itself at or below `maxModeSwitchRate_index` in vacuum or landed-and-still), and restores the starting mode once the rate is back at index 0 on every terminal. Any other value is `REJECTED warp-ladder-invalid`; a game whose difficulty forbids physics warp (`GameParameters.Flight.CanTimeWarpLow`, the gate stock's own physics button reads) is `REJECTED physics-warp-disallowed`. Pure halves: `ResolveWarpMode`, `EvaluateModeFeasibility`, `ShouldAssertPhysicsMode`. Logged as `ladder=phys` on the `warptout start` / `warptout complete` lines (the latter also carries `modeAsserts=N`), plus `warptout mode asserted physics ...` / `warptout mode restored ...`. The harness validates it pre-launch through `hlib.VERB_SCOPED_CLOSED_ARGS`. |

**detach=true: the warp the next steps run inside.** A player toggles an ISRU on and off and
switches radiators while the game is in rails warp; the blocking form holds the FIFO head until
the target, so no later step could act during it. With `detach=true` the executor passes every
refusal above, arms the warp state, takes the first ladder step on that frame and answers OK at
once with `detached=true target=<ut> startUT=<now> requested=<i> applied=<j> rate=<r>`
(`TestCommandWarpToUT.BuildDetachedPayload`; stock's `setRate` moves the rung on the call, the rate
eases up over the next frames, so `applied=` is the proof the warp engaged). From then on the
addon's Update steps the same ladder every safe-point frame, whatever the FIFO head is doing
(`TickDetachedWarp`, before the two-phase and batch gates), so a `PartAction`, a
`ReadVesselResources` or any other step runs during the warp. Each frame
`TestCommandWarpToUT.DecideDetachedWarp` answers Continue, Arrived (the blocking form's one-sided
latch) or Timeout (the 540 s WarpToUT budget, measured from the detached start; Arrived wins on
the same frame). Arrival forces rate 0, restores a forced physics mode and logs the blocking
form's completion line with `detached=true id=<id>` appended. Every other exit lowers the warp
too: the timeout (`warptout detached timeout reason=warp-timeout ...` at Warn), a throw (Error,
rate forced 0), a scene change request or level load (LoadGame, a scene exit), and a verb that
moves the clock itself (`DetachedWarpYieldsTo`: `TimeJump`, `StartLoopPlayback`, `RealSpawn`,
whose epoch shift a still-stepping ladder would undo the frame after), each logged
`warptout detached ended reason=<scene-change|yield> ... lowered=true`. A later `WarpToUT`,
blocking or detached, TAKES THE WARP OVER once its own args pass (a refused one leaves the first
warp running): `warptout detached ended reason=superseded ... lowered=false by=<id> newUt=<t>
newDetach=<bool>`, then its own `warptout start` and ladder from the rung stock is at, dropping to
1x at its own target. The one takeover that lowers first is a `ladder=phys` detached warp taken
over by a ladder-auto one (an auto warp never restores a mode itself); a physics warp taking over
a physics warp keeps the mode captured before the first. Only one warp is ever live: both forms
share the applier's warp state.

**Why `ut` is absolute-only, unlike `TimeJump`'s `ut` / `deltaSeconds` pair.** A warp's own
duration depends on the clamps stock applies, so a delta-relative target would land
somewhere the spec author cannot name in a log contract. An absolute target is a number a
`required` row can pin.

**There are TWO ladders, and the applier picks the live one.** Stock keeps `warpRates`
(rails) and `physicsWarpRates` (physics warp, `TimeWarp.Modes.LOW`) as separate arrays
sharing one index space with very different values: rails index 3 is 50x, physics index 3
is 4x. RF-12W's reading run 2 logged `rate=4 rateIndex=3` inside the atmosphere, which is
what surfaced the pair. `SafeWarpRates` re-reads `TimeWarp.WarpMode` every frame (stock
switches ladders on its own as a vessel climbs out of the atmosphere) and hands the live
array to the pure selector, which never looks either up itself; `SafeMaxRateIndexForActiveVessel`
answers with the whole physics ladder (`physicsWarpRates.Length - 1`, the tail of stock's
`setRate`) in LOW mode, because the altitude limits are a RAILS concept that does not
apply to the physics ladder (`maxPhysicsRate_index` is a HIGH-mode gate that indexes the
rails array, so it is not the physics ceiling).

**A ship still moving on the ground waits at 1x first (2026-12-30).** Stock's
`TimeWarp.Update` keeps a landed ship in physics warp while its surface speed squared is over
`GThreshold` (0.1, so about 0.32 m/s) and returns it to rails below that. A `WarpToUT` sent
right after a load met the rover while it still settled on its suspension, picked rung 3 of the
physics ladder, and the 4x physics threw it on its wheels until they broke (RLH-9, todo
LANDED-ROVER-HOST-BREAKS-WHEELS-AT-LOAD); the whole span then ran at 4x too. With the auto
ladder the applier now asks for no rung while stock is in physics mode at 1x and the active ship
touches the ground or did within the last second (`TestCommandWarpToUT.ShouldWaitForGroundRest`),
for at most `GroundRestMaxWaitSeconds` (15 s of wall time, one budget per warp); a ship that
still moves then gets the physics ladder as before. It logs `warptout waits at 1x for the ship
to come to rest on the ground mode= landed= srfSpeed= reachedUT= ut= maxWait=` and `warptout
ground wait over waited=<s>s gaveUp=<bool> ...`. Not held back: `ladder=phys`, a warp already
above 1x, a ship in the air or on water, a kerbal on foot, and a far watch's drone. A
`detach=true` start that waits answers `requested=-1 applied=0`.

**The ladder is advisory; the read-back is truth.** Stock owns the real clamps - a body's
rails altitude limit, a vessel under acceleration, an SOI-transition guard - and applies
them inside `TimeWarp.SetRate`. The pure `TestCommandWarpToUT.SelectRateIndex` picks the
highest rung whose rate is within the optional cap AND can still run for its margin before
the target arrives, bounded by the ceiling stock publishes
(`TimeWarp.GetMaxRateForAltitude`, lifted for a landed vessel and for no active vessel).
The margin depends on the direction (`MinRealSecondsForRung`, against the live rung the applier
reads back): `MinRealSecondsAtRate` (2.5 s, stock's own `WarpTo` default `minTimeWarping`) to go
UP to a rung, `HoldMinRealSeconds` (0.5 s since 2026-12-22, 2.5 before) to STAY on one or step
down to one. The entry margin decides which rungs a span reaches, so every warp keeps the peak
rate it always had; the hold margin decides only how early the way down starts. At 2.5 s a
tenfold step held the lower rung 22.5 real seconds (now 4.5) and the way down from 1000x took
42 s (now 10). It cannot overshoot, by the bottom rung's argument below: a frame at rung R would
have to advance 0.5 - 0.25 / R real seconds (0.475 s at 10x, 0.417 s at the physics 3x) to reach
the arrival latch, and the longest advance in 1,835 step-downs of the archived flights is 0.040 s
on rails, 0.060 s in physics warp. The way down still spends about 5.5 real seconds at or under
50x (50x from 50 game-s out, 10x from 25, 5x from 5, 1x from 2.5), which is where ghosts are drawn
and the warp-deferred work runs; that, and an eighth of the gain, is why it is not lower.
The BOTTOM rung alone (`BottomRungIndex`: the lowest rate above 1x on the ladder handed in,
rails 5x, physics 2x) uses `BottomRungMinRealSeconds` (0.5 s) instead, so the 1x tail of a
warp is 2.5 game-s on rails and 1.0 on the physics ladder (it was 12.5 and 5.0, measured
12.2-12.3 s and 4.8 s). It cannot overshoot: the last frame at the bottom rung R starts at
least `R * 0.5` game-s out and advances `R * dt`, so reaching the 0.25 s arrival latch at R
takes a frame of `(R * 0.5 - 0.25) / R` = 0.45 s at 5x or 0.375 s at 2x, more than ten times
the per-frame cap Unity applies (`Time.maximumDeltaTime` = `GameSettings.PHYSICS_FRAME_DT_LIMIT`,
default 0.04 s, 0.03 s on the harness instance; rails warp advances UT per fixed step, so a
hitch cannot skip game time); the final approach is a 1x frame, as before. A span under the
bottom rung's threshold, and every `maxRate=1` wait, runs at 1x. Every DOWNSHIFT is requested
with stock's instant rate change (`ShouldSetRateInstantly`; the eased ramp kept a 5x stretch
reading 9.9x); upshifts keep stock's ramp.
The applier then reads `TimeWarp.CurrentRateIndex` back and logs `requested=` beside
`applied=` and `clamped=`. **A clamp is therefore NOT a refusal.** It is a slower warp, and
in the limit (a vessel under drag inside the atmosphere, pinned to 1x) the verb degrades
into a real-time wait that the budget bounds. That is deliberate: refusing there would make
the verb useless on the exact lane it was built for, and `maxRate=1` in the terminal
payload is how a reader tells a waited span from a warped one. Only a warp that cannot be
driven AT ALL is `REJECTED`: no `TimeWarp` controller (`warp-unavailable`) or a stock input
lock on `ControlTypes.TIMEWARP` (`warp-locked`; stock's transient post-load `physicsHold`
alone is waited out first, see the Contract).

**The warp is always lowered, and the OK is the proof.** The mirror-direction obligation
(CLAUDE.md: a fix derived from an asymmetry must be checked in the mirror direction) for a
verb that RAISES warp is that it must LOWER it deterministically. Three mechanisms, in
increasing order of bluntness: the ladder selector walks itself down on approach and
returns rung 0 inside the last 2.5 game-s purely as a function of the shrinking span; the
applier force-sets rate 0 the instant the target is reached; and the timeout and exception
paths force rate 0 BEFORE their terminal, so a run that classifies INVALID off this verb
cannot hand a warped game to whatever runs next. Crucially the SUCCESS predicate itself
requires `currentRateIndex <= 0`
(`TestCommandWarpToUT.DecideWarpCompletion`), so an OK terminal is evidence the rate came
down rather than an assumption about it - mutating that clause out reds exactly one xUnit
cell, `DecideWarpCompletion_StillWaitingWhileTheGameIsStillWarped`.

**Terminal payload.** `ut=<reached UT> target=<captured target> delta=<target - startUT>
maxRate=<highest rate actually observed>`, all InvariantCulture round-trip ("R"). The
timeout terminal is `ERROR msg=warp-timeout`.

**Observability.** All at `[Parsek][INFO][TestCommands]`, InvariantCulture:
`warptout start ut=<t> delta=<d>s maxRate=<c> rate=<r> ceilingIndex=<i>` once;
`warptout rate requested=<i> applied=<j> rate=<r> mode=<m> ceilingIndex=<c> clamped=<bool>
remaining=<s>s ut=<t> instant=<bool>` on each ladder CHANGE (bounded by the ladder's own length, so it is
plain Info rather than rate-limited); `warptout dewarp reason=<r> fromIndex=<i> rate=<r>`
whenever the rate is forced down; and `warptout complete reachedUT=<u> ut=<t> rate=<r>
maxRate=<m> elapsed=<e>s` on success. Refusals log `warptout refused reason=<r> ...` at
Warn and the timeout logs at Error. A `detach=true` warp adds, after the unchanged `warptout
start` line, `warptout detached start id=<id> ut=<t> delta=<d>s requested=<i> applied=<j>
rate=<r> ladder=<l> mode=<m> maxRate=<c>` once; `warptout detached progress id= ut= reachedUT=
remaining= rate= rateIndex= elapsed=` rate-limited per rung; on arrival `warptout complete
reachedUT=<u> ut=<t> rate=<r> maxRate=<m> ladder=<l> modeAsserts=<n> elapsed=<e>s detached=true
id=<id>`; otherwise `warptout detached ended reason=<superseded|scene-change|yield> id= ut=
reachedUT= rate= maxRate= lowered=<bool> elapsed=` (plus `by= newUt= newDetach=` or `verb= by=`)
or the Warn `warptout detached timeout reason=warp-timeout id= ut= reachedUT= maxRate= elapsed=`.
A lane proves a press landed inside the warp with the `PartAction` line's `warpIndex=[1-9]`
between `warptout detached start` and the detached `warptout complete`.

**Pure decision.** `TestCommandWarpToUT` (`ResolveTargetUt`, `ResolveMaxRate`,
`IsForwardWarp`, `EvaluateFeasibility`, `EvaluateSceneFeasibility`,
`IsTransientPhysicsHoldOnly`, `ShouldDeferForPhysicsHold`, `HasReached`, `SelectRateIndex`,
`BottomRungIndex`, `MinRealSecondsForRung`, `ShouldSetRateInstantly`, `ShouldWaitForGroundRest`, `DecideWarpCompletion`, `BuildCompletePayload`,
`ResolveDetach`, `DecideDetachedWarp`, `DetachedWarpYieldsTo`, `BuildDetachedPayload`, and the refusal-reason constants) plus
`TestCommandDispatcher.IsWarpScene` and the `WarpToUT` dispatch case,
xUnit-covered in `TestCommandWarpToUTTests.cs`. The partial
`ParsekTestCommandAddon.WarpToUT.cs` only samples live KSP state and calls
`TimeWarp.SetRate`.

**Role tables.** `SEAM_VERB_TAIL_ROLE`: `world-mutating`, and in the strongest sense in
that table - it does not merely move a clock, it simulates the world forward, so a vessel
can re-enter, break up or impact inside the verb. `SEAM_VERB_POST_MISSION_ROLE`:
`recording`, deliberately, even though the verb can end a vessel: its OK means "the clock
reached the target and warp came back down", a statement about the SEAM rather than about
a kerbal's physical in-world state, which is the whole content of the `outcome` set. What
the warp did to the vessel is asserted from the terminal-state log lines a spec pins - the
`ExitToSpaceCenter` carve-out verbatim.

**First consumers.** `RF-12W-rewind-batch-after-warp-crash` (warp a re-flown atmospheric
half past its impact so `ApplyTerminalDestruction` stamps `Destroyed` in flight, then run
the 39-cell `Rewind` batch inside the still-live session) and
`RF-12L-rewind-batch-after-landing` (the same shape against a conclusion the mission
library flies).

#### RF-3/A1 - `LoadGame allowLiveRecorder=refly`

**Contract.** `LoadGame` gains one optional argument. ABSENT is the pre-RF-3 contract
verbatim, including the `recording-active` dispatch reject. PRESENT and equal to the
literal `refly`, the load is admitted past that reject - and ONLY when the runtime state
also carries a live re-fly session marker (`DispatchState.ActiveReFlyMarker`, the bit
`AnswerMergeDialog` already reads). With the arg and NO marker, a live recorder still
refuses `recording-active`, unchanged and with the same token: the argument buys nothing
on its own. `load-in-flight` is untouched on every path.

**The second value, `quickload` (2026-12-22, todo item 426.1).** The player's F9 during an
ordinary recording: nothing stops the recorder first in play, and every quickload lane had to,
so that load was never flown. `allowLiveRecorder=quickload` admits the load past
`recording-active` only when the same step says `playerLoad=true` (without it the step is
`REJECTED allow-live-recorder-needs-player-load` in any state, and `run.py` refuses the spec
before a boot) and only when NO re-fly session marker is live: a re-fly's F9 stays `refly`'s,
so a lane always names the state it means to abandon. The pure decision is
`TestCommandLoadGame.AdmitsLiveRecorder`. First lane: `QL-22-quickload-with-recorder-running`.

**Why the guard needed an opening at all.** A quickload taken while a re-fly session is
live is a state ORDINARY PLAY reaches - CLAUDE.md's `ReFlyProvisionalBinding` entry lists
it explicitly ("reachable from ordinary play (rewind, F5/F9, conclude without flying)"),
the in-game cell `F5MidReFlyResume` exists for it, and the todo entry
`REFLY-BATCH-BASELINE-DISCARDS-LIVE-SESSION` has held the question of what it does open
since 2026-08-11. The seam could not reach it: `S4.4-refly-quicksave-mid-session`'s
reading run 1 measured `reject id=0005 cmd=LoadGame reason=recording-active` and its
header recorded the boundary in the spec's own words - the seam "cannot reproduce
F9-mid-refly without either stopping the recorder first (which changes the experiment) or
a guard-bypass the seam deliberately does not offer".

**Why not just `StopRecording` first,** which needs no C# at all: because a load WITH a
live recorder is the event the guard exists to describe. Stopping the recorder produces a
different event that happens to reach the same disk, and the whole subject is what the
product does to a session across a reload it did not expect. The alternative was
considered and rejected on exactly that ground.

**Why an argument and not a verb** (R12/A1's reasoning, verbatim in shape): the fault
being fixed is that the dispatch guard is two-valued when the state it guards is
three-valued - no recorder, a recorder, and a recorder running while a re-fly session
marker is live. Said precisely, because the code says no more than this: the guard reads
marker PRESENCE (`DispatchState.ActiveReFlyMarker`, the same bit `AnswerMergeDialog`
reads), NOT that the live recorder belongs to that session. A stale or synthetic marker
would therefore admit a load over an unrelated recorder. That is accepted rather than
overlooked: the whole surface is seam-only (`PARSEK_TEST_COMMANDS=1`), and `LoadTimeSweep`
culls zombie markers at OnLoad. A binding check would need the marker's tree id, which is
`ReFlySessionMarker.ResolveInPlaceContinuationTarget`'s own guard and not this verb's. The argument is additive under the "readers ignore unknown
keys" clause, so every existing spec is byte-unaffected, and the guard's strength for
every caller that does not pass it is literally unchanged code.

**Parse is fail-closed and case-sensitive**, matching `scene=` and `RunTests`' `isolated=`
(`TestCommandLoadGame.TryParseAllowLiveRecorder`): only the lowercase literal `refly` is
accepted; anything else - including an EMPTY value, `ReFly`, `true`, `1` - is `REJECTED
msg=allow-live-recorder-arg-invalid`, evaluated BEFORE the recorder term so a typo can
never be masked by a state in which the opt-in would not have been needed. There is
deliberately no `true` / `any` spelling: the value names WHICH live-recorder state it
excuses, so a future second case is a second value carrying its own state term rather than
a widening of this one.

**Where it lives.** Entirely inside the pure `TestCommandDispatcher.DecideDispatch`
`case "LoadGame"`. No executor change, no payload change, no new wire token beyond the
argument itself and its one refusal reason. Mirrored harness-side by
`hlib.LOADGAME_ALLOW_LIVE_RECORDER_KEY` in `VERB_SCOPED_CLOSED_ARGS` (so a case-variant
key, a bad value or the arg on the wrong verb is INVALID(spec-invalid) before a boot) and
by an `allow-live-recorder-arg-invalid` row in the reject-reason class map. Adding it
required lowering that validator's case-variant comparison on BOTH sides - it is the
table's first non-lowercase key, and `key.lower() == arg_key` could never have fired for
it.

**Diagnostics.** The refusal side Warns with its reason like every other dispatch reject.
The ADMIT side is logged on `loadgame start`, which carries `allowLiveRecorder=<raw|(none)>`
and `recorderLive=<true|false>` unconditionally - without them a load admitted past the
guard is indistinguishable in `KSP.log` from a load taken with no recorder at all, which is
exactly the guard-condition-skip the logging rule exists for. It is also what lets a spec
pin the F9 half on a token instead of on a step verdict.

**Coverage.** `TestCommandDispatchTests` walks the conjunction one leg at a time (arg with
marker executes; arg without marker still refuses `recording-active`; marker without arg
still refuses; three bad values and one bad value with no recorder at all refuse
`allow-live-recorder-arg-invalid`; the arg does not relax `InvokeRewind`'s identical token
or `LoadGame`'s own `load-in-flight`), and `TestCommandLoadGameTests` pins the parse.

**First consumer.** `S4.4-refly-quicksave-mid-session`, re-shaped into the F5+F9
experiment its header describes: the bare reload keeps `expect = "REJECTED"` as a live
negative control for the guard, and the very next step reloads the same quicksave with the
opt-in. The pair is the mutation test carried inside the flight.

#### LoadGame playerLoad=true

**Contract.** `LoadGame` gains one optional argument. ABSENT is the old contract verbatim: a
fixture load through `GamePersistence.LoadGame`, which fires no stock event, so the next
`OnLoad` sees a scene-change-shaped load and keeps memory. PRESENT and equal to the literal
`true`, the load is the PLAYER's load of a save file: once `GamePersistence.LoadGame` returned
a game, the focus rewrite (`focusPid=`) is applied and the route is not `Failed`, the applier
logs `loadgame player-load: firing onGameStatePostLoad save= name= route=` and calls
`GameEvents.onGameStatePostLoad.Fire(game.config)`, then makes the route's scene request
(`FlightDriver.StartAndFocusVessel` on the FLIGHT route, `Game.Start()` on the SPACECENTER
and TRACKSTATION routes). That is where stock's `QuickSaveLoad` (F9), the pause-menu Load and
the main-menu Load fire it, so `SaveFileLoadIntent` arms exactly as for the player and the
next `OnLoad` classifies `Cold` with `coldReason=save-file`
(`docs/dev/design-load-restores-the-save.md` 4.1).

**Why an argument.** Most mid-run `LoadGame` steps stage a fixture, pick a scene or focus a
vessel, and their log contracts encode the in-session load; only the lanes that mean "the
player pressed F9 / Load" opt in (the `QL-*` lanes and the other F9 lanes). It relaxes no
guard: a live recorder still refuses `recording-active` unless `allowLiveRecorder=`
admits it, and `load-in-flight` is untouched.

**Parse** (`TestCommandLoadGame.TryParsePlayerLoad`) is fail-closed and case-sensitive like
`allowLiveRecorder=`: only the lowercase literal `true`; an EMPTY value, `True` (what a TOML
bool becomes on the wire), `false` or `1` is `REJECTED msg=player-load-arg-invalid`,
refused in `TestCommandDispatcher.DecideDispatch` BEFORE the recorder and load-in-flight
terms so a typo is never masked by a state refusal. `false` is not a spelling: omit the arg.
`loadgame start` gains a trailing `playerLoad=<true|false>`.

**Mirrors and coverage.** `hlib.LOADGAME_PLAYER_LOAD_KEY` / `_VALUES` in
`VERB_SCOPED_CLOSED_ARGS` (case-variant key, bad value or wrong verb is INVALID(spec-invalid)
before a boot), a `player-load-arg-invalid` row in the refusal class map (driver-arg,
deterministic); `LoadGamePlayerLoadSourceSyncTests` keeps the key, value and reason byte-equal
to the C# and pins the applier's single guarded fire after the load and before every scene
request. `TestCommandLoadGameTests` pins the parse, `TestCommandDispatchTests` the refusal
order and that the valid value relaxes no guard.

#### LoadGame backupFault=fail

**Contract.** `LoadGame` gains one more optional argument. ABSENT is the old contract
verbatim. PRESENT and equal to the literal `fail`, the applier calls
`PreParsekBackup.ArmAutomationFaultForNextAttempt` after the last refusal (`load-failed`,
the `focusPid=` refusals, a failed route), just before the scene request, so a refused load
arms nothing (logged `Backup fault armed by the automation seam (LoadGame backupFault=fail):
the next backup attempt fails`). The fault belongs to the next `ParsekScenario.OnLoad`. On a
cold load, `PreParsekBackup.MaybeBackupOnFirstColdContact` consumes it whatever it decides:
when the load needs a backup, `PerformBackup` creates its staging directory and then throws
an `IOException` inside its own try, so the real failure path runs (staging cleaned, the
`FAILED to back up` Error, the backup hold armed); when it needs none (a footprint, a
brand-new save, a backup folder), the fault is dropped. A load that makes no attempt (an
in-session load, a held or inert save) drops it too. Every drop logs the Warn `Backup fault
disarmed unused`, so an armed fault never survives into a later load.

**Flight-ready in an inert game.** A held save is inert, so `ParsekFlight` destroys itself
in `Start` before it subscribes `onFlightReady`, and the FLIGHT completion's usual signal
(`ParsekFlight.FlightReadyObserved` on a new instance) can never come true: PPB-3's first
flight (`2026-11-06_1317`) timed out `load-flight-ready-timeout` on exactly that. The seam
addon therefore observes `GameEvents.onFlightReady` itself (a flag reset at each FLIGHT
load start), and `TestCommandLoadGame.ResolveFlightReady` reads that flag whenever
`ParsekGameModeGate.IsInertForCurrentGame` holds (the backup hold or a mission game), and
`ParsekFlight`'s per-load signal otherwise. The unpacked-vessel half is unchanged. PPB-3's re-flight `2026-11-06_1331` completed both inert loads on it (PASS).

**Parse** (`TestCommandLoadGame.TryParseBackupFault`) is fail-closed and case-sensitive like
`playerLoad=`: only the lowercase literal `fail`; an empty value or any other spelling is
`REJECTED msg=backup-fault-arg-invalid`, refused in `TestCommandDispatcher.DecideDispatch`
after the `playerLoad=` term and before the recorder and load-in-flight terms.

**Mirrors and coverage.** `hlib.LOADGAME_BACKUP_FAULT_KEY` / `_VALUES` in
`VERB_SCOPED_CLOSED_ARGS`, a `backup-fault-arg-invalid` row in the refusal class map
(driver-arg, deterministic); `LoadGameBackupFaultSourceSyncTests` keeps the key, value and
reason byte-equal to the C#. `TestCommandLoadGameTests` pins the parse,
`TestCommandDispatchTests` the refusal. The only spec that passes it is
`PPB-3-backup-failure-hold`. Automation-only: nothing in a player build arms the fault.

#### LoadGame of a save waiting for its rewatch put-back

A save that a crashed Mission Rewatch left and that is not put back yet
(`RewatchPutBackGate.IsWaiting`, `design-mission-rewatch.md` 6.4) does not load. The verb's own
`GamePersistence.LoadGame` would walk past the gate a player meets, so at MAINMENU, for
`name=persistent` of such a save, the applier presses stock's own Load callback instead
(`MainMenu.OnLoadDialogFinished(save)` by reflection, `TryPressStockLoadOfAWaitingSave`), where
`MainMenuLoadRewatchGatePatch` sits. Refused: `REJECTED msg=rewatch-put-back-waiting`
(`TestCommandLoadGame.RewatchPutBackWaitingReason`; deterministic for a held file, so a spec
expects it) and `loadgame stock-load press refused save=<s> stillWaiting=<bool>`. Put back on that
press: stock reads the save, `loadgame stock-load press accepted save=<s> startScene=<scene>`, and
the step completes when that scene is loaded (the save's own start scene; `scene=` and the fault
arguments are not used). Every other LoadGame is unchanged. Lane MRW-19.

#### LoadGame loadFault=<phase>

**Contract.** `LoadGame` gains one more optional argument. ABSENT is the old contract
verbatim. PRESENT, it must be one of the Cold-only OnLoad phases that load a save-scoped
store before the last one (`TestCommandLoadGame.LoadFaultPhases`: `vessel-names`,
`recording-trees`, `missions`, `milestones`, `ledger-load`, `routes`), and the load must
start at the main menu, so it lands on a Cold load. The applier calls
`PreParsekBackup.ArmAutomationLoadFault` beside the `backupFault=` arm, after the last
refusal and just before the scene request, so a refused load arms nothing; it refuses (Warn
`Load fault arm refused:`) unless the seam addon is armed (`PARSEK_TEST_COMMANDS=1`), and
logs `Load fault armed by the automation seam (LoadGame loadFault=<phase>)`. The next
`ParsekScenario.OnLoad` takes it in its `OnLoadContext` constructor (`Load fault taken by
this OnLoad`), and the context's `Phase` setter throws `InvalidOperationException` the first
time the load enters the armed phase (Warn `Load fault fired by the automation seam`), so
OnLoad's own catch runs the load-fault hold. The `Load phases:` trace line carries
`injectedFault=<phase>:fired|not-reached`. An inert load (a held or mission save) drops it
with `Load fault disarmed unused`, so an armed fault never survives into a later load.

**Parse** (`TestCommandLoadGame.TryParseLoadFault`) is fail-closed and case-sensitive:
an empty value or any other spelling is `REJECTED msg=load-fault-arg-invalid`; outside
MAINMENU it is `REJECTED msg=load-fault-not-from-main-menu`
(`TestCommandLoadGame.DecideLoadFaultScene`). Both are refused in
`TestCommandDispatcher.DecideDispatch` right after the `backupFault=` term.

**Mirrors and coverage.** `hlib.LOADGAME_LOAD_FAULT_KEY` / `_VALUES` in
`VERB_SCOPED_CLOSED_ARGS`, both reasons in the refusal class map (driver-arg,
deterministic); `LoadGameLoadFaultSourceSyncTests` keeps the key, values and reasons
byte-equal to the C#, and `hlib.validate_load_fault_steps` refuses a spec that passes it on
a step not at the main menu (step 0, after a relaunch, or after `ExitToMainMenu`).
`TestCommandLoadGameTests` pins the parse and that every value is a Cold-only phase before
the last store load, `TestCommandDispatchTests` the refusals, `PreParsekBackupHoldTests` the
arm gate and the one-shot take, `ParsekScenarioOnLoadStepOrderTests` the fire, the hold and
the main-menu retry. The only spec that passes it is `LFH-1-load-fault-hold`.
Automation-only: nothing in a player build arms the fault.

#### S4.4 - `RecordingState awaitRecorderLive=refly` (a named-condition wait)

**Contract.** `RecordingState` gains one optional argument. ABSENT is the read verbatim:
no guard, no defer, the four-field payload. PRESENT and equal to the literal `refly`, the
dispatcher DEFERS the head with `refly-recorder-not-live` until a recorder is live AND a
re-fly session marker is live (`DispatchState.Recording && DispatchState.ActiveReFlyMarker`,
the pure `TestCommandRecordingState.ShouldDeferForReFlyRecorder`), then executes the
ordinary read on that frame. The wait is bounded by the verb's default 60 s deferral budget;
a recorder that never starts ends `TIMEOUT msg=refly-recorder-not-live`. Any other value -
an EMPTY value, `true`, `ReFly` - is `REJECTED msg=await-recorder-live-arg-invalid`,
evaluated before the state terms (`TestCommandRecordingState.TryParseAwaitRecorderLive`,
fail-closed and case-sensitive like `allowLiveRecorder=`).

**Why it exists.** The re-fly recorder starts asynchronously: `InvokeRewind` completes on
the marker landing, and `RewindInvoker.RestoreActiveTreeFromPending` resumes the tree (and
the recorder) later, from the re-fly scene's `OnFlightReady`. Since PR #2017 an inert step
costs one frame, so a lane that needs the recorder live before its next step raced it
(S4.4's bare reload was admitted `recorderLive=false` on three of the four unpadded attempts flown 2026-10-07), and a pad
of inert steps long enough to win the race let the recorder take its first samples, which
broke S4.4's unflown-provisional premise (todo
REFLY-UNFLOWN-PROVISIONAL-LANES-RACE-THE-RECORDER-START). A wait on the condition itself
returns as early as the condition allows and no earlier.

**Why the condition is the conjunction.** The recorder bit is the one `LoadGame`'s
`recording-active` guard reads (`ParsekFlight.HasLiveRecorderForTagging`), so the step after
a satisfied wait sees the recorder state the wait saw; the marker term names WHICH recorder
is awaited, the same state `allowLiveRecorder=refly` admits a load in. The value follows
`allowLiveRecorder=`'s grammar: it names the awaited state, so a future second state is a
second value rather than a widening of `refly`.

**Why a wait on `RecordingState` and not a new verb.** It is a read that may hold the head,
the shape `ListHandles kind=chains` (`ghost-chains-pending`) already has, and it keeps the
verb's tail roles (`inert`, non-mutating for FlushAndQuit) and its payload byte-identical.
The executor's log line gains ` awaitRecorderLive=<raw> reFlyMarker=<bool>` only when the
argument is present, so a held read is distinguishable from a plain one and every existing
line is unchanged.

**Mirrors.** `hlib.RECORDINGSTATE_AWAIT_RECORDER_LIVE_KEY` / `_VALUES` in
`VERB_SCOPED_CLOSED_ARGS` (a case-variant key, a bad value or the arg on another verb is
INVALID(spec-invalid) before a boot); `await-recorder-live-arg-invalid` in the reject-reason
class map (`driver-arg`) and in `DETERMINISTIC_SEAM_ERROR_REASONS`; the defer reason in
neither (a wait that ran out keeps its retry). `RecordingStateAwaitSourceSyncTests` reads
`TestCommandRecordingState.cs` and the dispatcher's `RecordingState` case to keep them
byte-equal. Unit coverage: `TestCommandRecordingStateTests` (parse, decision table, wire
tokens) and `TestCommandDispatchTests` (one leg of the conjunction per cell, the bad values,
and the S4.4 sequence: the state that ends the wait refuses a bare `LoadGame` and admits the
opt-in one).

**First consumer.** `S4.4-refly-quicksave-mid-session`, right after `InvokeRewind` and
before its SaveGame. The premise that the provisional is still empty when the save follows
rests on FlightRecorder's Re-Fly post-load settle (`EvaluateReFlyPostLoadSettle`), which
holds every trajectory sample while the restored vessel is packed and for two unpacked
frames after; measured on S4.4's `2026-10-07_1947` log as 1.05 s of `points=0` after the
recorder went live. The lane pins `points=0` on the wait's own log line.

#### CaptureScreenshot (additive; one PNG into the harvested directory)

`CaptureScreenshot label=<filename-safe name> [superSize=<1-4>] [distance=<m>] [pitch=<deg>] [heading=<deg>] [side=<deg>] [above=<deg>]`.
`distance` / `pitch` / `heading` (the `EnterWatchMode` parses and reject tokens) set the flight camera, so a real ship
can be photographed from where its replay is. The camera glides there, so the NEXT picture has the view, not this one;
outside flight they answer `REJECTED no-flight-camera`.

`side` makes THIS picture a portrait (EVA-33): of the watched replay, or of the flown ship when nothing is
watched, from `distance` (5 m) at `side` degrees round its own axes (0 in front, 90 at its right hand) and `above`
(20) degrees towards its top, with its top up. So a live picture and its replay's lie side by side however the ship
has turned. The scene's own cameras draw it into a texture, so no window of the game or a mod is in it; a weak fill
light keeps the night side readable, and the player's camera does not move. Bad values are `REJECTED side-arg-invalid`
/ `above-arg-invalid` (also `above` without `side`), and `pitch` or `heading` beside it
`portrait-with-pitch-or-heading`; `superSize` is ignored. Log: `capturescreenshot portrait label= subject=watched|flown
index= side= above= distance= cameras= ut=`.

Precondition
`AnyScene`, the `ExportRenderManifest` row: a screenshot is meaningful in every settled
scene (a census walks KSC and FLIGHT), and the dispatcher's safe-point gate already
refuses to dispatch during LOADING, a scene transition or the settle window - which is
exactly when a capture would photograph a black frame. Rides the 60 s DEFAULT budget and
is deliberately absent from `DEFERRED_SEAM_VERBS`, the `EnterWatchMode` shape: it IS
two-phase, but its completion lands in a frame or two, and a capture that has not landed
within a minute is broken rather than slow.

**The target directory is not a choice.** `run.py`'s artifact leg harvests
`<instance>/Screenshots/` and nowhere else, so the path is derived from
`KSPUtil.ApplicationRootPath` + `Screenshots` and the directory is created when absent (a
fresh provisioned instance may not have one until the first F1). A capture written
anywhere else would exist on the operator's disk and never reach a result folder. The
payload reports the RELATIVE path (`Screenshots/<label>.png`, forward slashes) because the
absolute one names a machine.

**Two agreeing size samples before OK.** A first sighting can be a partially written file -
Unity encodes the PNG into the same path the poll reads - so "exists and non-empty" is not
proof of a complete image, and a truncated PNG in a contact sheet reads as a Parsek render
defect rather than as a harvest artifact. The poll therefore requires the same non-zero
size on two consecutive frames. `Settled` is decided BEFORE the budget, so a capture that
landed on the very frame the budget expired is a success rather than a red over a file
sitting in the artifact folder.

**A colliding label is overwritten, not refused.** Re-running a census over the same
instance re-uses the labels, so the applier DELETES a colliding target before calling the
engine - otherwise the poll would see a settled file immediately and report OK for the OLD
image - and reports `overwrote=true`. A REJECTED there would make every second run
useless.

**`superSize` defaults to 1 on purpose.** Unity's supersize path re-renders through the
cameras at the multiplied resolution, and screen-space IMGUI is not guaranteed to survive
that - which would silently drop the very windows a census exists to photograph. The arg
is offered for a scene shot that wants the detail; the census lanes stay at 1 until a run
proves otherwise.

**The engine call is a plain compile-time call.** `UnityEngine.ScreenCapture` lives in
`UnityEngine.ScreenCaptureModule.dll`, and `Parsek.csproj` now references it as an
eleventh Unity module. The worry that made the first draft reflective was real but
UNMEASURED: the cloud / CI build resolves its reference DLLs from the PRIVATE
`vl3c/ksp-refs` repo rather than from a KSP install, and a reference that repo does not
carry is a hard compile error on the required `tests` check. That repo DOES carry it
(`KSP_x64_Data/Managed/UnityEngine.ScreenCaptureModule.dll`, checked with `gh api` over
the repo contents, and `cloud-test.sh` copies the whole `Managed` directory next to the
test host so runtime resolution is covered too), so the reflection bought nothing and
cost something: a missing API could only ever surface as a run-time `REJECTED` after a
whole KSP boot, and a real build dependency was hidden behind a string. There is
therefore NO `screenshot-api-unavailable` terminal - a missing API is a build failure.

**Terminals.** `REJECTED`: `label-arg-missing` (required, never defaulted - an invented
name would collide across steps and silently overwrite an earlier capture),
`label-arg-invalid` (the label becomes a filename in the harvested directory, so the rule
is `^[A-Za-z0-9]([A-Za-z0-9._-]*[A-Za-z0-9-])?$`, max 96 - the harness's own filename-safe
id shape at the head, which excludes every path separator, `..`, whitespace and every
non-ASCII byte, plus one TIGHTENING at the tail: no trailing `.` or `_`, because the paired
`DumpGuiTree`'s writer runs `GuiTreeRecorder.SanitizeLabel`, which trims exactly those two,
so `ksc-settings_` would name three different files across the pair. A trailing `-` is not
trimmed and stays legal), `supersize-arg-invalid` (rejected rather than clamped: a typo that
silently captured at 1x would read as a resolution problem),
`screenshot-dir-unavailable`. `ERROR`:
`screenshot-not-written` (the budget expired with no settled file) and `screenshot-threw`
(kept apart from the silent paths for the reason `SimulateStockSwitchClick` keeps
`switch-threw` apart from `switch-refused-by-stock` - a throw is a different
investigation). `OK` payload: `label`, `path`, `bytes` (the SETTLED size, so a reader tells
a real capture from a 0-byte stub without opening the folder), `superSize`, `overwrote`
(always present, both values - the `EnterMapView alreadyOpen` rule).

**Pure decision.** `TestCommandCaptureScreenshot` (`IsValidLabel`, `TryParseLabel`,
`TryParseSuperSize`, `DecidePoll`, `RelativePathFor`, `BuildPayload`), xUnit-covered in
`TestCommandCaptureScreenshotTests.cs`. The partial
`ParsekTestCommandAddon.CaptureScreenshot.cs` owns the path resolution, the pre-delete, the
reflective invoke and the `FileInfo` polls, and nothing else.

**Tail / post-mission roles.** `inert` and `recording`. `inert` is not a borderline call:
it writes ONE file under the KSP root and touches no vessel, no save, no career and no
Parsek persisted state - the `ExportRenderManifest` row exactly. Mirrored in the C#
`NonMutatingVerbs` set (so `FlushAndQuit`'s save suppression is not cleared by a capture),
and a harness cell reads that set out of the source to keep the two from drifting.

#### UiAction (additive; drive the Parsek windows for a capture)

`UiAction
op=<open|close|tab|complexity|rect|describe|pointer|find|expand|target|dialog|playback|raise|dismiss|run|state|sort|select|edit|mock>
[window=] [tab=] [mode=] [x= y= w= h=] [park=] [focus=] [nudge=] [text=] [ctrl=] [index=]
[key=] [state=] [value=] [column=] [dir=] [include=] [field=] [draft=] [commit=]
[mission=] [route=] [group=] [recording=] [popup=] [press=] [category=] [await=]
[mockState=] [describe=]`.
Precondition `RequiresGameLoaded`, NOT `RequiresFlight`, and the choice is
the `ListHandles` one: the Parsek UI is hosted in SPACECENTER as well as FLIGHT, so a KSC
census under a flight row would defer to its budget and TIMEOUT. A scene that hosts no
Parsek UI at all - the Tracking Station draws markers only (`ParsekTrackingStation.OnGUI`)
and no editor host exists - is the verb's own `REJECTED ui-host-unavailable`, not a defer:
the dispatcher already waited for a loaded game, and waiting longer cannot make a host
appear.

**It drives internal state rather than synthesising clicks.** Each window's open flag is a
plain field behind `IsOpen` that the main window's own buttons write; the tab selectors are
plain ints. Faking a click would need an IMGUI event injected into a specific window's
layout at a specific rect - not reproducible, and not better proof of anything, because
the button handler's whole body IS the field write. The seam writes the same fields and
READS THEM BACK.

**EVERY OP THAT CHANGES DRAWN STATE IS TWO-PHASE** (`TestCommandUiAction.OpIsTwoPhase`):
`open`, `rect`, the four census ops `pointer` / `find` / `expand` / `target`,
`playback`, the two modal ops `raise` / `dismiss`, and `run`. `close`, `tab` and
`complexity` are single-phase for the reasons below, and `describe` / `dialog` are
single-phase because they write nothing at all.

THREE OF THOSE OWN THEIR OWN POLL rather than counting one drawn frame, because a drawn
frame is not their completion signal: `find` waits for a CAPTURE to arrive (the recorder
flushes from `LateUpdate`, so the tree is not assembled until the frame after the one that
drew it), `pointer` waits for Unity's input state to AGREE with the OS cursor move, and
`run` waits for a BATCH TO END, which takes as many frames as the tests take. Reporting
`run` on a frame count would photograph a half-run table under a label claiming results.

WHAT THE SETTLE CHECKS is NOT uniform, and the asymmetry is deliberate
(`TestCommandUiAction.SettleChecksHostShowUi`). The host-visibility gate
(`window-host-hidden`) applies to `open` and `rect` ALONE, because those two read back a
FIELD: a frame that never reached the window compares the written value with itself. The
eight later ops do not have that hole - `find` reads a captured TREE, in which an undrawn
window is simply absent (`find-window-not-drawn`); `pointer` reads
`Input.mousePosition`, which no window draws; `expand` / `target` read a
collection or an open flag whose only other writer is a player click the seam never
synthesises; `playback` reads a field on the `Recording`, which no window owns; and
`raise` / `dismiss` read whether a NAMED `PopupDialog` stands, which is a uGUI object
drawn outside either host's `showUI` gate entirely - a Parsek surface hidden by that gate
neither draws the modal nor can fake it, so the host question does not arise for those two
in the first place. Applying the gate to them would refuse correct work: a `pointer park`
issued with the Parsek surface deliberately hidden is exactly the hover-free capture a
census wants, and a modal raised over a hidden host is still the modal a player would see.

**`open` AND `rect`** were the original two, and both write a value whose read-back only means something after an
OnGUI pass has run, so before a frame is DRAWN both read back exactly what was just
written and prove nothing. For `open` that is not academic: `SpawnControlUI.DrawIfOpen`
force-closes itself on its FIRST draw whenever `ResolveAutoCloseReason` fires - and
"ZERO nearby spawn candidates" is the normal state of any craft with no ghost close by - so a single-phase OK let a census photograph empty scenery under the
label `flight-spawncontrol-advanced`, which a reviewer reads as a render defect. For
`rect` it was worse in a quieter way: the tolerance predicate below was comparing a field
with the value assigned to it one line earlier, so it could not fail on ANY input. Both
ops hold the FIFO head for ONE drawn frame (`DecideSettlePoll`, `SettleFrames = 1`;
Unity runs `Update` - where the pump lives - before `OnGUI`, so one advanced frame
guarantees a full IMGUI pass) and then read the live state back.

**`close`, `tab`, `complexity` and `describe` stay SINGLE-PHASE.** `close` is out of the
two-phase set after walking the MIRROR DIRECTION rather than by symmetry: a drawing window
can LOWER its own flag UNPROMPTED, while nothing raises one WITHOUT A PLAYER CLICK. Draw
paths DO raise open flags - the RouteRunPrompt banner's "Open Logistics" button inside
`ParsekUI.DrawWindow` (`ParsekUI.cs:809`), `RecordingsTableUI.ShowMissionForRecording` /
`ScrollToRecording` (`:467` / `:521`, reached from the Missions Docked partner rows' Go to
and the two Timeline GoTo buttons), and `StructureListWindowUI.OpenForMission` (reached from
the Missions "Log" and the Logistics route "Log" buttons) - but every one of those sites is a
`GUILayout.Button` handler,
and the seam synthesises no clicks. So no drawn frame in an unattended run raises a flag
the seam just lowered, and there is no self-opening window a settled close read-back could
catch. `tab` is out because its one
live clamp (`RecordingsTableUI`'s Basic tab clamp) runs from the complexity LATCH, which
the applier drives synchronously in `Update`, not from a draw. `complexity` is the one
that LOOKS deferred: `ParsekUI.SetUiComplexityMode` persists the value and only QUEUES the
draw-visible one, which a later `Update` latches through
`ApplyPendingUiComplexityModeIfAny`. The seam pump runs in `Update`, which is exactly
where that latch is contractually allowed to be called (never from OnGUI), so the applier
calls it directly and reads back `AppliedUiComplexityMode`. The production latch stays the
only path that applies a mode, and the op needs no `TryComplete*` counterpart.

**`op=complexity`'s no-op test reads BOTH the latch and the persisted setting**
(`IsComplexityAlreadySatisfied`), because `SetUiComplexityMode` no-ops on the SETTING: a
save that persisted Basic under the fail-open Advanced latch (a `ParsekUI` constructed
before `ParsekSettings.Current` existed) looked "not already satisfied" on a Basic
request, called a setter that queued nothing, and then ERRORed `complexity-not-applied` on
the mode the save actually carried. When the setting is already right and only the latch
has drifted, the applier calls the new `ParsekUI.TryRequeuePersistedUiComplexityMode()` -
which can only ever queue the value the settings object already holds, so it adds no way
to apply a mode the save does not carry.

**The window vocabulary is a table, in the main window's own button order** (so a describe
payload reads down the same list a reviewer sees on screen): `main`, `missions`,
`timeline`, `kerbals`, `logistics`, `structure`, `routehistory` (the Route History, the
second instance of the log-table window `StructureListWindowUI`), `profile` (the Mission
Profile, `MissionProfileWindowUI`, since 2026-11-23), `routetrim` (the Route Trim window,
`RouteTrimWindowUI`, since 2026-12-12), `spacerace` (the Space Race window of a multiplayer game,
`SpaceRaceWindowUI`, tabs `milestones` and `dates`, since 2026-12-23), `settings`,
`spawncontrol`, `testrunner`, and LAST `testrunnerglobal` - fourteen rows, so every
`describe` reads `windows=14` today. The census specs do not pin that count: each describe
pattern regexes it as `windows=\d+` (the TOML spelling is `windows=\\d+`) and pins only
`scene=`, `complexity=`, `open=` and `openWindows=`, because the count is the table's length
and does not depend on the scene or the save. The derivation lives in hlib's
`GuiCensusSeamVerbTests`: `hlib.UIACTION_WINDOW_VALUES` is held equal to the C# table row
for row, and `test_no_census_pattern_pins_the_window_count` reds on any digit window count
in a committed spec. `testrunnerglobal` is last because it is the one window the
main window has no button for at all. `main` is in it because every sub-window draw in both hosts sits
inside the host's `showUI` gate, so a sub-window with `IsOpen = true` and the main window
hidden is invisible - `op=open window=main` is the first step of any census, and the only
op that touches the scene host rather than `ParsekUI`. `spawncontrol` is FLIGHT-ONLY
(`ParsekKSC.OnGUI` does not draw it), and asking for it at the Space Center is a
`REJECTED window-not-in-scene` NAMING THE SCENE: an "opened" Real Spawn Control there
would produce a capture of the scene without it, which reads as a render defect rather
than as a spec that asked for the wrong scene. `op=open window=spacerace` without a running race
is a `REJECTED window-race-only` for the same reason: that window closes itself at its next draw.

**`testrunnerglobal` IS THE GLOBAL Ctrl+Shift+T RUNNER**, and it is the last row
(GUI-12). It carries the same TITLE as `testrunner` and is a different window: a separate
MonoBehaviour (`InGameTests/TestRunnerShortcut.cs`) with its own open flag, its own input
lock, its own window id key `ParsekTestRunnerGlobal`, no complexity gate, and the only
draw in the program that goes through raw `GUILayout.Window`. Its row reaches that
class's own singleton, which makes it the SECOND row not to reach `ParsekUI` (`main` is
the other, and that one reaches the scene host). It is also the only row EXEMPT from the
host-visibility settle gate together with `main`, through the named predicate
`TestCommandUiAction.WindowDrawsOutsideHostShowUi`: its draw is in its own `OnGUI`, so
neither host's `showUI` is in its path and a settled read-back over it describes a frame
that really did draw it. Refusing it on a hidden host would refuse correct work.

The `windows=` count on every `op=describe` line is the seam's whole TABLE and not the
scene's drawn set, so a row added or removed re-pins every census spec's describe echo in
the same commit.

NO WINDOW HOST IS EXCLUDED, by a grep of every `ClickThruBlocker.GUILayoutWindow` /
`GUILayout.Window` site under `Source/Parsek` rather than from memory. Two were, each a popup
over a SELECTION (a row), which a bare flag would photograph empty, and both are gone from the
game: the Recordings tab's group picker (owner ruling 2026-12-09, todo MANUAL-FOLDERS-REMOVED)
and the Logistics round-trip link picker (owner ruling 2027-01-01, todo ROUTE-LINK-REMOVED).

**Tabs, and the two windows that only look tabbed.** Four windows carry a selector:
`missions` (`missions`, `recordings`), `timeline` (`overview`, `details`, `rewindff`,
`refly`, `contracts`, `strategies`, `facilities`, `milestones`, `tech` - its views,
mutually exclusive, which is the same thing as tabs for a census; the five Career categories
are appended after `refly` so the first four indices never moved, and a category the loaded
GAME mode does not draw - Contracts / Strategies in Science, all five in Sandbox - is
`REJECTED tab-hidden-in-game-mode window=timeline tab=<t> gameMode=<mode>` pre-call),
`kerbals` (`roster`, `outcomes`); the `career` window's two tabs went with the window
on 2026-09-27. Settings has six SECTIONS that all draw in one
pass, three of them Basic-hidden, so the Advanced/Basic capture PAIR is its section
coverage; Logistics' Active / Paused / Dormant / Candidate bubbles are expand-collapse
rather than a selector. `op=tab` on either is `REJECTED window-has-no-tabs`, deliberately
distinct from `tab-unknown`: "this window has no tabs" and "this window has tabs but not
that one" send an author to different fixes.

**`op=rect` CLAMPS to the window's own minimum before it writes.** Every minimum in
Parsek is enforced in ONE place, `ParsekUI.HandleResizeDrag`, and that runs only during a
resize DRAG - so nothing clamped a rect written straight into the field, which is exactly
what this op does. The census commanded `w = 1280` (its instance width) on the Logistics
window, whose `MinWindowWidth` is 1410, and photographed a squeezed layout no player can
produce; a reviewer counting columns reads that as a layout defect. The op now raises each
axis to that window's own floor, reports `clamped= minW= minH=` in the payload and on the
log line, and `op=describe` carries every window's floor as `w<i>min=` so a spec author can
size a capture without reading the source. A REJECT was the alternative and is worse: the
honest answer to "this window does not fit 1280 px" is a CLIPPED picture of the real
layout, not no picture. The floors are read LIVE from each class's own `MinWindowWidth` /
`MinWindowHeight` through the one window-handle resolver, so no number is duplicated in the
seam; `main` and `settings` have no resize handle and therefore report `min=-` and clamp
nothing.

**`op=rect` and its ASYMMETRIC read-back.** The op exists so a census can place and
enlarge a window and show more rows than the default size fits. All four of `x/y/w/h` are
required - a partial rect mixes a commanded position with a stale size, so the capture
would not be reproducible - and each is a finite invariant-culture float in range (a
zero-width window photographs as a MISSING window, which is the exact false reading a
census must not produce). The read-back happens after the settle frame, on the rect the
window's own draw resolved - which is what makes the predicate a measurement rather than
an echo - and it checks POSITION to a 1 px tolerance but BOTH SIZE AXES AS FLOORS, because
every one of these is a `GUILayout` window and resolves to `Max(passed, contentMin)` on
each axis: a window whose content does not fit the commanded box legitimately grows, and
strict equality would ERROR on a rect that was applied exactly as asked. The MAIN window
is exempt from the size half entirely (BOTH hosts pass a fixed `GUILayout.Width(250)` and
BOTH zero its height every frame - `ParsekFlight.OnGUI` and `ParsekKSC.OnGUI` each open
with `windowRect.height = 0f`), so only its position can be commanded. The
asymmetry is walked in the mirror direction too: a size BELOW either commanded floor is
still a failure, and that half is what keeps the settle honest - an UNRESOLVED rect reads
back the commanded value exactly, so the floor is the only thing left that can catch a
window which came back smaller than it was asked for.

WIDTH WAS TWO-SIDED UNTIL THE CENSUS'S FIRST FLIGHT, on the belief that only height grows
from content. GUI-1's `2026-09-10_2255` measured otherwise at step index 74:
`ERROR rect-not-applied window=settings want=270,8,360,700 after=270,8,375,718` - the
Settings window grew 15 px WIDE and 18 px tall in one layout pass, to its own content
minimum, and the 1 px width band refused a rect that had been applied. One window's content
being wider than the commanded box is the same fact about the same layout pass as its
content being taller, so the two axes are now treated identically. (The Basic-mode Settings
capture later in the same lane passed at the same commanded 360, which is what a per-mode
content minimum looks like; both census sites now command `w = 400`, above either.)

**`op=describe` is the reviewer's inventory**, and it is what a supervising agent reads
next to the images: `op=describe scene=<token> complexity=<mode> count=<n>` then, per
window in table order, `w<i>`, `w<i>avail`, `w<i>open`, `w<i>rect`, `w<i>min`,
`w<i>tabs`, `w<i>tab`.
Its LOG line carries a second, coarser form that the payload does not need and a SPEC
does: `open=<n> openWindows=<comma-joined names, or ->`. The per-window keys are on the
WIRE, which never reaches `KSP.log`, so an `[expectations.logContracts]` regex could not
assert which windows were open at all. Paired with the count, the list is an EXACT claim -
`open=2 openWindows=main,missions` cannot match a scene with a third window open, because
the count would differ - which is what makes a `describe`-after-`open` step a cheap in-run
check that the four window-token -> live-object mappings are wired to the windows they
name. The labelled screenshot is still the final instrument; this catches a mis-wire
before anyone opens the folder.
EVERY window gets a row including the ones this scene does not draw, and every row carries
all seven keys: an absent row would be indistinguishable from an older seam build, and a
reader comparing a KSC describe with a FLIGHT one needs the flight-only rows
present-and-unavailable rather than missing. Absent values report a `-` sentinel rather
than an empty value, because a trailing `key=` on the wire is easy to misread as a
truncated line. An unmeasured rect (a window whose rect field is still all-zero before its
first draw seeds the default from the main window's position) reports `rect=-` rather than
`0,0,0,0`, which would send a reader hunting an off-screen window. A window with no resize
handle reports `min=-` rather than `0,0`, which would read as a real floor of zero. The
list is NOT capped,
unlike `ListHandles`: this one is bounded BY CONSTRUCTION at the table's length, a
compile-time literal.

**`op=pointer` MOVES THE REAL OS CURSOR**, and it is the only op in the seam that reaches
outside the process. There is no alternative: `Input.mousePosition` is read-only and Unity
fills `Event.current.mousePosition` from it, so the four hover-dependent surfaces (the
IMGUI hover style, `GUI.tooltip`, the per-window `TooltipEchoBox` strip, and
`DisabledHoverEcho`'s "why is this greyed out?" sentence) cannot be reached from managed
code at all. Synthesising an IMGUI event instead would have to be injected into one
window's layout at one rect and would prove nothing about the hit test a player's cursor
drives.

THREE COORDINATE FRAMES, and the conversion is the whole hazard. The WIRE is game-client
pixels with y DOWN from the top-left, because that is the frame the GUI-tree dump's `rect`
reports and therefore the frame an `op=find` answer produces. `SetCursorPos` takes DESKTOP
pixels, reached by adding the window's client origin through `ClientToScreen`.
`Input.mousePosition` is client pixels with y UP, converted back for the read-back with
`TestCommandUiPointer.GuiYFromUnityMouseY` - the same `height - y` expression Unity applies
when it fills an IMGUI pass. Getting any one of the three wrong lands the cursor somewhere
plausible and photographs a hover of the wrong control, which is why the op CONFIRMS
instead of assuming: two-phase, and `ERROR pointer-not-applied` when the settled
`Input.mousePosition` is more than 2 px away.

HOW THE WINDOW IS FOUND, in order, with the answer reported as `via=`: `GetActiveWindow()`
(the calling thread's active window - Unity's main thread owns the game window, so this is
it whenever the game has focus, and `IntPtr.Zero` when it does not); then this process's
own top-level window by pid (`OwnProcessWindowFinder`: `EnumWindows` +
`GetWindowThreadProcessId` == own pid, unowned, `UnityWndClass` visible first; `via=own-process`;
a title lookup would name another KSP's window when several run, parallel harness slots or the
operator's own game); then, as a last resort, an ASSUMED client origin of (0,0), which is exactly right
for exclusive fullscreen and is safe to guess ONLY because the read-back catches it when it
is not. `GetForegroundWindow()` is deliberately absent from the chain: it answers with
whatever window is foreground, including another process's, and nothing could check that
against anything.

THE FOCUS ASYMMETRY, checked in both directions. A foreground window belonging to ANOTHER
process does NOT block the move - `SetCursorPos` is machine-wide, so the cursor lands over
the game either way. What focus governs is whether Unity UPDATES `Input.mousePosition`, and
that is the same condition that decides whether the hover would have painted. So the
read-back is not a proxy for the move; it is the actual question, and an unfocused game is
an honest ERROR rather than a capture of an unhovered control.

THE OPERATOR CAVEAT, recorded rather than guarded. A harness run happens on the operator's
own desktop, so this op yanks his cursor mid-run; a cursor is a single machine-wide
resource and there is no way to hover without doing that. The op therefore logs an Info
line EVERY time it moves the pointer (not rate-limited, not verbose-gated), naming the
client and desktop points and saying that an operator using the mouse will see it jump and
that his own next move invalidates the hover. A run whose captures look wrong is then
readable back against "someone was using the mouse", and the number of moves in a lane is
recoverable from `KSP.log` alone. A lane that uses the op says so in its header. Also
`op=pointer park=true`, which parks at the client corner so later captures are hover-free.

**`focus=` AND `nudge=`, BOTH DEFAULTING FALSE**, are the two opt-in flags added for
GUI-CENSUS-POINTER-LANDS-BUT-HOVER-DOES-NOT-PAINT: on three wave-2 lanes and four captures
the cursor landed within 1 px of the resolved control and IMGUI painted no hover, no
`GUI.tooltip` and no disabled-hover echo. NEITHER IS A DEFAULT, and the reason is the same
one that makes this op singular: it already reaches outside the process, and these reach
further. `focus=true` STEALS the foreground from whatever the operator is doing on his own
desktop; `nudge=true` synthesises input at the system level. Both are also, on the
evidence, not obviously the missing half - all four failed captures READ BACK their cursor
position, which by this op's own contract means the game was sampling input - so they ship
as a measurement a lane asks for, with the outcome reported either way, rather than as a
behaviour change under every lane written before them.

`focus=true` climbs a THREE-RUNG ladder and reports which rung answered
(`TestCommandUiPointer.ClassifyFocus` / `UiPointerFocusOutcome`, wire tokens `already` /
`direct` / `attached` / `refused` / `no-window` / `not-requested`). Rung 0 is
ALREADY-FOREGROUND, which costs no call and is the expected reading on an operator desktop
that just launched the game - and it is the answer that makes a still-unpainted hover NOT a
foreground problem. Rung 1 is a plain `SetForegroundWindow`. Rung 2, used only when rung 1
was refused, is the documented `AttachThreadInput` workaround: Windows permits
`SetForegroundWindow` from a process that does not own the foreground only under conditions
a mid-run harness may not meet, and attaching this thread's input queue to the current
foreground thread supplies one of them. The attach is detached in a `finally`, because
leaving two input queues attached would couple the game's input to another process's for
the rest of the session. `SwitchToThisWindow` was REJECTED as undocumented and because it
restores / animates the window (which would move the very geometry a census pins), and
`AllowSetForegroundWindow` because it must be called by the CURRENT foreground process, not
by us. A refused foreground is never an ERROR: the move and the read-back remain the op's
verdict, and the refusal is itself the measurement.

`nudge=true` IS THE DISCRIMINATOR, and it is about the EVENT rather than the position.
`SetCursorPos` WARPS the cursor: Unity's per-frame position sample follows a warp, while
the window's mouse EVENT stream - which is what an IMGUI hover is computed during - sees
nothing. A relative `SendInput` (`MOUSEEVENTF_MOVE` with no `ABSOLUTE` flag) produces a
real `WM_MOUSEMOVE`, so the flag sends one `(+1,0)` then `(-1,0)` pair, AFTER the move and
in ONE `SendInput` call so another process's input cannot be interleaved between them. The
pair cancels, so the cursor ends where the move put it: the resolved control is still the
hovered one and the read-back still compares against the commanded point. A partially
accepted send (UIPI, an input block) reports `nudge=false` rather than failing the step.

FIVE NEW PAYLOAD KEYS, and they are APPENDED AFTER `via=` rather than slotted in beside the
coordinates: the wave-2 census lanes' log contracts pin `uiaction pointer at=<x>,<y>
park=<b> via=` and stop there, so appending keeps every one of those regexes matching.
`focus=` / `nudge=` are what was asked for (the second is what was actually SENT),
`fgOutcome=` names the rung, `fg=` is the direct question `GetForegroundWindow() == the
game hwnd` after the call, and `tooltip=` is `TooltipEchoStripLatch.LastText` - the
hover-echo strip's text as of the settled frame, `-` when the strip is empty, which is the
reading the whole flag pair exists to make non-empty. That latch is the observability half:
`TooltipEchoBox` calls it on its Repaint pass, it logs one Info line per DISTINCT strip text
(capped per session), and `op=pointer` arms its `Event.current.mousePosition` versus
`Input.mousePosition` probe on EVERY move - the op's read-back already proves the second,
and only the first decides a hover.

**`op=find` turns a control's TEXT into a rect and a centre.** `op=pointer` takes pixels
and a spec cannot know them: a window's layout depends on its rect, its complexity mode,
the save's row counts and the skin, so a hard-coded coordinate would hover whatever moved
into that spot. A lane therefore asks for the control by the words a reviewer can see and
chains the answer - `${stepN.cx}` / `${stepN.cy}`, the R10 runtime-handle mechanism -
straight into the pointer step. Every payload key is a bare `[A-Za-z0-9_]` identifier for
that reason: `hlib.HANDLE_REF_RE` cannot capture a field whose name carries a dash or a
dot.

It captures ONE GUI tree in memory to answer. A control's rect exists only inside the IMGUI
pass that drew it, and the GUI-tree recorder already intercepts exactly that pass and
already converts every rect to screen space - so the honest way to answer "where is the
Close button" is to record a frame and read it. The arm is
`GuiTreeRecorder.ArmForNextRepaint(label, writeToDisk: false)`, a mode added for this op:
the capture is identical (same funnels, same assembler, same `LastTree`) and only the JSON
write is skipped, because a census calls find several times per lane and each dump would
otherwise land a file beside the ones a reviewer is reading. `GuiTreeRecorder.CaptureSeq`
is the completion signal in that mode, since the written-path pair deliberately does not
move; the poll reuses `TestCommandDumpGuiTree.DecidePoll`, which already models exactly
this wait (the recorder flushes from `LateUpdate` on a CHANGED frame number, so a tree
armed in frame N is assembled during frame N+1 - one frame after the shared one-frame
settle would have read a null tree).

THE WINDOW IS SCOPED BY ID. Every window node the recorder emits carries the `windowId`
Unity was handed, and each Parsek window class now publishes the key that id is hashed from
(`WindowIdKey`, used at BOTH its own `GUILayoutWindow` call and the seam's resolver, so
there is no second literal to drift). Matching on the TITLE would break on the Structure
window, whose title is built from its target; matching on the RECT would race the one-frame
skew between a window's rect field and the rect `GUILayout` resolved.

THE MATCH IS A LADDER, not one rule: exact, then prefix, then contains, and the FIRST rung
with any hit wins OUTRIGHT rather than all three being pooled. A window with both a "Close"
and a "Close all" button must answer the exact one for `text=Close`; pooling would make the
answer depend on draw order, and a spec pinned against it would silently re-aim the moment
a row was added. Case-sensitive, like every other token in this grammar. `index=`
disambiguates WITHIN the winning rung in draw order - how a lane addresses the third row's
`G` button - and past the end is its own error naming the count rather than a clamp to the
last one. `ctrl=` filters by the dump's own kind names (`GuiTreeAssembler.KindName`), and is
spelled `ctrl` rather than `kind` because `VERB_SCOPED_CLOSED_ARGS` allows one owner verb
per arg key and `kind=` is `ListHandles`'. Text-less and zero-area nodes are skipped by the
flattener: a spec addresses a control by its words, and a rect with no centre would produce
a pointer step that hovers whatever is behind it. The window node ITSELF is included, which
is the only way to aim at a window's title-bar drag strip.

**`op=expand` drives a window's own set-of-expanded-keys.** A whole class of missing census
surfaces is not missing data and not outside the recorder: it is drawn only when some set
contains the right string. `op=expand window=<missions|logistics|kerbals|testrunner|testrunnerglobal> key=<...>
[state=]` reaches them the way the rest of `UiAction` does, by writing the field the caret
click writes.

THE KEY GRAMMAR IS NAMESPACED because the sets are. The Missions window alone keeps five
independent collections with overlapping key shapes - `expandedGroups` (group NAMES),
`expandedChains` (block ids), `expandedVessels` and `collapsedLegs` (both
`missionId:headId`, identical in shape) - so a flat key could not say which one it meant
and two of them are indistinguishable. The wire key is `<prefix>:<value>` split at the
FIRST colon (`group` / `chain` / `vessel` / `leg` for the Missions window, which covers BOTH
its tabs - a fifth, `digest`, keyed the Events foldout until Missions Model 1 removed that
foldout on 2026-09-29, and is now REJECTED like any unknown prefix; `row` for Logistics, whose
one set holds route ids, `cand:` keys and three fixed section keys; `roster` / `flights`
for the Kerbals window, one per TAB; and `category` for BOTH test-runner windows, which
keep one fold per in-game test category each - the prefix is shared because it names the
same collection shape in both and `window=` is what says which set is driven). `collapsedLegs` is
INVERTED on the production side and the op hides that: the wire always speaks "expanded"
and the polarity flip lives once in the accessor rather than in every spec.

`key=all` / `key=none` is the affordance that actually buys the pictures. A census wants
"every group folder open", not one, and the ids it would otherwise have to name are
save-specific so a committed spec cannot carry them. ON THE TWO RUNNER WINDOWS THE
LOAD-BEARING DIRECTION IS `key=none`: both open with EVERY category expanded (each seeds
its fold set from its own discovery at lazy init), so the COLLAPSED category list is the
state no capture could previously exist for - GUI-12 measured `changed=113 expanded=0
total=113` on each window, and then `changed=1 expanded=1` for a single
`key=category:GuiTree`. Each window class enumerates its own
keys - only the class knows which collection is keyed by what, and the enumeration has to
agree with the tree the player sees, so the group list is the folder names the committed
recordings and the folder nesting carry and the chain list routes through ERS. The payload
reports `changed=` alongside `expanded=` / `total=`: `changed=0` on a `key=all` step means
the window was already in that state, which reads differently from `changed=16` in a
capture that came out looking the same. A well-formed key naming something the live window
does not have is a REJECTED that LISTS what it does have (capped at eight with a counted
tail, because the list is unbounded in the save and the response is one line).

**`op=target` opens a window ON a target.** `op=open window=structure` raises `IsOpen` and
nothing else, so the window draws its "Nothing to show." chrome - the census's
`ksc-structure-advanced` label is a picture of an empty box. The populated forms are built
by `StructureListWindowUI.OpenForMission`, which sets the target AND rebuilds before raising
the flag, so the op calls it and reports the row count it produced (`steps=`). `mission=`
resolves on rungs - the id itself, the display NAME, then the tree's own name - because a
census spec names what a reviewer can read off the window while a `${step.field}` chain
carries an id. `mission=` tries the Mission's OWN id
first, then the tree id (the tree's one mission); the Log it
opens is that ONE mission's, its excluded intervals' rows dropped, and the reported `id=`
stays the tree id. `route=` is REFUSED as `target-route-retired` (alone or beside
`mission=`): the route Log was retired 2026-10-01 and a route's `Log` button opens the Log of
its source tree's original mission, so a lane names that mission by its tree id. Refused
rather than ignored, since an ignored selector would photograph something else under the
caller's label. `window=profile` (since 2026-11-23) takes the same `mission=` on the same rungs and opens
the Mission Profile through `MissionProfileWindowUI.OpenForMission`, the Profile button's opener;
its `steps=` is the profile's row count (the Summary block included), and `route=` there is
refused the same way. `window=routetrim` (since 2026-12-12) takes exactly one of `route=` (a
stored route by id or name: the Trim form, through `RouteTrimWindowUI.OpenForRoute`, the
detail Trim... button's opener) or `mission=<tree id>` (the Create form, through
`RouteTrimWindowUI.OpenForCandidate`, for a candidate out of the Logistics window's OWN drawn cache,
the Create route button's opener); both is `target-route-and-mission`, a tree with no drawn
candidate `target-not-a-candidate`, an opener refusal `target-open-refused`. Two-phase like the
others; the completion line names `mode=trim|create`.

**`op=picker` is REMOVED (2027-01-01).** It opened a popup that a ROW arms: the Recordings
tab's group picker until 2026-12-09 and the Logistics round-trip link picker until 2027-01-01.
Both popups went from the game (todos MANUAL-FOLDERS-REMOVED, ROUTE-LINK-REMOVED), so the op
had nothing to open. A step naming it answers `REJECTED op-arg-invalid`.

**`op=playback` flips the per-recording playback tick box.** `state=<true|false>` is
REQUIRED (there is no default direction: the op is driven both ways, so guessing one would
silently run the opposite half of a lane's check), and `recording=<id>` is OPTIONAL - its
absence flips EVERY recording, which is the select-all header toggle's own path and the
only form a COMMITTED spec can write, since a RecordingId is save-specific. It names NO
window, so it is absent from `OpNeedsWindow` / `hlib.UIACTION_OPS_NEEDING_WINDOW` and a
`window=` beside it is a pre-launch spec error: the flag lives on the `Recording`, and the
six surfaces it gates are drawn by three different hosts, none of which owns it.

The write goes through `RecordingStore.SetRecordingPlaybackEnabled`, THE single writer of
`Recording.PlaybackEnabled` - never a field assignment, which would bypass the writer's log
line and its `RecordingPlaybackEnabledChanged` raise (the raise is what pulls the Tracking
Station's quarter-second lifecycle tick forward to the same frame, so the icon, the orbit
line and the TS row come back together rather than up to 250 ms apart). The writer no-ops
on an unchanged value, so an ALREADY-CORRECT recording is a no-op and not a failure:
`changed=0 total=7` is the honest report of a save already in the requested state, and the
read-back counts AGREEING against CONSIDERED rather than against `changed`.

The considered set is `EffectiveState.ComputeERS()`, not the raw committed list the
select-all header walks. The header can read the raw list because `RecordingsTableUI` is
on the ERS allowlist; a seam file is not, and the routing rule is the point rather than the
paperwork - a superseded recording is not something a lane can see, photograph or assert
on, so flipping its box would be a write no read-back could witness. `ComputeERS` returns
the same `Recording` REFERENCES, so the flip reaches the real objects.

TWO-PHASE, for the `op=expand` reason rather than the `op=open` one: the flag gates DRAWN
state, so a same-`Update` read-back would compare the field with the value just written to
it. It is NOT host-gated (`SettleChecksHostShowUi` is `open` / `rect` alone), because the
value read back lives on the `Recording` rather than on a window host - a hidden Parsek
surface cannot fake it, and driving the box with that surface closed is a legitimate thing
for a lane to do. The settle re-resolves BY ID, so a recording that went away between the
write and the drawn frame reads as `playback-not-applied` instead of being counted correct.
Phase 1 logs `uiaction playback initiated recording=<id|all> state=<bool> (awaiting one
drawn frame)`; phase 2 logs and pays out
`op=playback recording=<id|all> state=<bool> changed=<n> total=<n>`.

**`op=dialog` is the read-only half a PNG cannot carry.** Every Parsek modal is a stock
`PopupDialog`, which is uGUI, and `GuiTreeRecorder` patches `GUI.DoWindow` - the IMGUI
funnel - so a dialog is structurally invisible to `DumpGuiTree` and visible only in an
image. That made a dialog capture the one census step with no machine-readable half. This
op reports `open= count= name= title= buttons= nbuttons=`, read out of the live
`MultiOptionDialog`, so a lane can run `op=dialog` -> `CaptureScreenshot` ->
`AnswerMergeDialog` and PIN what it photographed. It is the only new op that is
single-phase, and for the rule rather than against it: it writes nothing, so no drawn frame
could disagree.

IT DOES NOT HOLD THE DIALOG OPEN, and nothing needs to: a `PopupDialog` stands until
something dismisses it, and the only dismissers are its own buttons, Esc, and
`MergeDialog.DismissAndClearPendingFlag` - none of which the seam presses between a report
and a capture. Ownership is a NAME-PREFIX scan (`Parsek`) rather than a list of the
twenty-odd spawn sites: a list would go stale the first time a dialog was added, and its
failure mode is "no dialog open" reported over a live modal, the worst possible answer from
a verb whose job is to say what is on screen. The scan's own cost is that the PREFIX has to
be there on every site, which one was not - see follow-up 3 below and the source-derived
gate that now holds the premise. `count=` is separate from `nbuttons=` so a reader can see
that a two-modal state was reported as one arbitrarily; Parsek's own contract is that at
most one stands, so `count > 1` is itself a finding.

**`op=raise` AND `op=dismiss` CLOSE THE HALF `op=dialog` COULD NOT.** That op is the
READ-ONLY report, and nothing in the seam could put a modal up: after census wave 2 the
`modal dialogs` row of `design-gui-inventory.md` section 2 stood at 0 of 21 and all six
wave-2 lanes answered `open=false count=0`, because the three verbs that come close each
refuse BY DESIGN and none of them should change - `ExitToSpaceCenter` answers
`REJECTED dialog-required` rather than driving an exit into an outstanding merge decision,
`AnswerMergeDialog` raises AND presses inside one completion pass (and is `markerLive`-gated
on top), and `SimulateStockSwitchClick` turns all three pre-switch cases into typed
REJECTEDs. `op=raise popup=<name>` is the different door: it calls ONE dialog's own
production spawn site and STOPS, so the modal stands for `op=dialog` to report and
`CaptureScreenshot` to photograph; `op=dismiss popup=<name> [press=]` takes it down.
Nothing here builds a `MultiOptionDialog` of its own - a seam-authored popup would
photograph a screen the game cannot be in, and would additionally have to satisfy
`ParsekDialogNamePrefixSourceGateTests` for a name no production path writes.

THE CLOSED SET IS THE DESIGN, not a backlog. `popup=` took one of SEVEN tokens when this
section was written, read off `TestCommandUiDialogRaise`'s own table in its cheapest-first
order: `actionblocked` and `savefailed` (the two informational popups, no host state at all,
a single `OK` each), `wiperecordings` and `wipemilestones` (a count and
`ParsekUI.ActiveInstance`), and `rewind` / `fastforward` / `seal` (a committed recording from
the effective set; `rewind` additionally needs one whose rewind OWNER resolves). Wave 6 added
the three Logistics confirms (below), and on 2026-09-26 the two wipe rows left with the
Settings Data Management section, by the ruling that recordings are never player-deletable,
so the table now holds EIGHT. A row is in the table only
when its spawn is reachable by a pure in-process call with data the host already carries -
no scene transition, no live Re-Fly marker, no synthesised `Vessel`. The rest stay FILED
with their reason in `docs/dev/todo-and-known-bugs.md`: the tree merge dialog's spawn takes
a `RecordingTree` and BOTH its buttons act on it, so a synthetic one's commit would write
invented history into the fixture; the pre-switch decision dialog needs a live `Vessel` and
RE-SPAWNS ITSELF on any non-button teardown, so a dismiss-without-press cannot close it;
the ghost icon context menu is spawned inside a Harmony Prefix over a live ghost
ProtoVessel in map view, so there is no method to call; the Tracking Station ghost popup's
host scene runs no `ParsekUI` and therefore no `UiAction`; Re-Fly invoke and revert need a
RewindPoint with a child slot and a live session marker; and the three Logistics confirms
need a live `Route` / `RouteCandidate` (the Disband Group confirm went with the manual
folders, 2026-12-09).

SPELLED `popup` AND NOT `dialog`, for the reason `op=find` spells its control filter `ctrl`
rather than `kind`: `hlib.VERB_SCOPED_CLOSED_ARGS` admits exactly ONE owner verb per arg
key, `dialog=` is already `AnswerMergeDialog`'s, and a second owner would make every
`UiAction` step carrying it a hard PRE-LAUNCH error reading "only the AnswerMergeDialog
verb reads it". The house answer to that collision is a different word.

DISMISS WITHOUT PRESSING IS THE DEFAULT and `press=` is opt-in, because most of these
confirms MUTATE the save - `Seal Permanently` is permanent, `Fast-Forward` warps UT - so a census
lane that pressed them would destroy the fixture it is photographing. `op=dismiss` with no
`press=` calls `PopupDialog.DismissPopup`, and a `press=` must name a button the dialog's
own `UiDialogPressPolicy` allows: `AnyButton` on the two informational popups (whose only
button is `OK`), `SafeButtonOnly` on every confirm, where the ONE allowed label is the
row's `Cancel`. Every mutating confirm but one is therefore refused (`press-not-allowed`): a lane
may press `Fast-Forward` (2027-01-01, LVF-2), which only moves the clock, and that raise takes the
first flight still ahead. The
refusal is the point rather than a convenience, since a lane must be UNABLE to wipe its own
host by naming the wrong button. The press itself goes through the button's own
`OptionSelected` callback (`AnswerMergeDialog`'s entry point) and is selected BY LABEL, not
by position, so "press Cancel" cannot become "press Seal Permanently" when a dialog's button order
changes. Both closed vocabularies are space-free by construction, which is load-bearing:
the wire is space-separated `key=value` pairs and `TestCommandProtocol` encodes only `%`
and `=`, so a future safe button reading "No, cancel" needs the encoder widened rather than
a second spelling.

ONE MODAL AT A TIME. A raise while ANY Parsek popup stands is
`REJECTED dialog-already-open` naming what is up. Parsek's own contract is that at most one
modal is up (every spawn site dismisses first), so raising a second would both violate it
and make the following `op=dialog` report an arbitrary one of two - exactly the `count > 1`
state that op flags as a finding.

THE INPUT LOCK, carried per row rather than blanket-cleared. Exactly one spawn site in the
table takes a `ControlTypes.All` lock that only its own button callbacks release
(`UnfinishedFlightSealHandler`, the `seal` row's `OwnsInputLock`), so a dismiss WITHOUT a
press releases it explicitly and logs that it did - otherwise every later step in the lane
runs behind a lock nothing will ever lift. The other six rows take no lock, and the two
`MergeDialog` sites that do are not in the table. A blanket "clear every Parsek lock" would
reach locks this op did not set.

BOTH ARE TWO-PHASE for the `op=open` reason exactly. A `PopupDialog` is instantiated
through uGUI, so the frame after the spawn is the first in which it exists as a drawn
surface, and the settle is what separates "the production spawn site ran" from "its own
guard returned silently" - every one of those spawn sites has such a guard. The raise
settle confirms the standing popup's name equals the table's `PopupName` EXACTLY, so a
silent early return cannot read as a success over some other Parsek modal that happened to
be up. Dismissal is the mirror: `DismissPopup` destroys through Unity, so an immediate
read-back would still find the popup. Payloads deliberately echo `op=dialog`'s shape so a
lane's raise step and its following report step are comparable key for key -
`op=raise popup= name= title= buttons= nbuttons= pressable=` and
`op=dismiss popup= name= pressed= open=` (`pressed=` is the label or `-`, and `open=` is
the settled read-back, always `false` on an OK).

**Terminals.** `REJECTED`: `op-arg-missing` / `op-arg-invalid` (the message carries the
valid op list), `window-arg-missing` / `window-unknown` (the message carries the whole
valid window list, which is the only place a spec author learns the spelling without
reading the source), `window-not-in-scene`, `window-race-only`, `tab-arg-missing` / `tab-unknown` (message
carries THAT window's tabs) / `window-has-no-tabs` / `tab-hidden-in-game-mode` (a
Timeline career category the loaded game mode hides; the message names the mode),
`mode-arg-missing` /
`mode-arg-invalid`, `rect-arg-missing` / `rect-arg-invalid`, and `ui-host-unavailable`.
`op=complexity` has no production refusal: neither mode is ever refused. `ERROR`, all
post-call:
`window-not-toggled` (the flag read back wrong IMMEDIATELY, i.e. the window's own setter
declined the value outright), `window-self-closed` (the flag WAS raised and a window that
drew itself put it back down - kept apart from the previous one because they send an
operator to different places: a setter refusing is a Parsek-side defect in the window
class, while a window self-closing is a statement about the SCENE the lane is flying,
whose remedy is a different host), `tab-not-applied` (reachable live - Basic clamps the
Missions window's tab back to index 0, so `tab=recordings` cannot hold there, and a census
that believed it photographed the Recordings tab in Basic photographed Missions),
`complexity-not-applied`, `rect-not-applied`, `ui-action-not-settled` (the budget expired
before a single frame was drawn: the renderer stopped or the pump never reached another
safe point - NOT a refusal, which is why it is not spelled like one),
`window-host-hidden` (see below - and it applies to `open` / `rect` ALONE, see
`SettleChecksHostShowUi` above), `ui-action-threw`.

THE NINE LATER OPS ADD, all typed and all distinct from the above - the six the census
shipped with, plus `playback`, `raise` and `dismiss` (the "six" this paragraph used to count
stopped being the number the moment `playback` landed). `op=pointer`:
`REJECTED pointer-arg-missing` (neither `park=true` nor BOTH `x` and `y` - a lone
coordinate is a missing arg, not a half-move) / `pointer-arg-invalid` (also a `focus=` or
`nudge=` outside {`true`,`false`} - a `focus=1` is REJECTED rather than silently ignored,
the `park=` rule) /
`pointer-arg-conflict` (`park=true` AND a coordinate: refused rather than resolved by
precedence, since the two say different things about where the cursor ends up) /
`pointer-off-screen` (a cursor parked off the game window hovers nothing, so every later
capture would be silently hover-free under a step that claims otherwise);
`ERROR pointer-unsupported-platform` (the move is a `user32` P/Invoke; named so a Linux
reader does not hunt a Parsek defect) / `pointer-window-unresolved` /
`pointer-not-applied`. `op=find`: `REJECTED find-text-arg-missing` /
`find-ctrl-arg-invalid` / `find-index-arg-invalid`; `ERROR find-capture-failed` (the
recorder refused, gave up with no Repaint, or faulted - one token, three causes separated
on the log line) / `find-window-not-drawn` (the capture succeeded and this window is not
in it: kept apart from the next because the fix is to open the window, not to fix the
text) / `control-not-found` (the message carries how many text-carrying candidates were
searched, so "0" - a window drawn but empty - reads differently from "231" - a typo) /
`find-index-out-of-range` ("there are 2 of these, you asked for the 5th").
`op=expand`: `REJECTED expand-unsupported-window` / `expand-key-arg-missing` /
`expand-key-invalid` (message carries THAT window's prefixes) / `expand-key-unknown`
(message lists what does exist) / `state-arg-invalid` / `expand-state-with-bulk-key`
(`state=` beside `key=all` / `key=none`, which already CARRY their direction - refused
rather than resolved by precedence, the `op=pointer` park-versus-coordinates rule, because
letting the token win silently would make a step reading "collapse everything" expand
everything). `op=target`:
`REJECTED target-unsupported-window` / `target-arg-missing` / `target-route-retired` /
`target-not-found` (message lists the missions or routes that exist);
`ERROR target-not-opened`.
`op=playback`: `REJECTED state-arg-missing` (REQUIRED, no
default direction) / `state-arg-invalid` (REUSED from `op=expand` - `state=` is one arg key
with one closed vocabulary, so a per-op sibling would be a second thing to learn about the
same refusal) / `recording-unknown` (a named id in no effective recording; the message
carries how many DO exist, so `known=0` on an empty save reads differently from `known=7`
on a typo - and it is a REJECTED rather than a cheerful `changed=0`, which is the one
answer a lane cannot act on); `ERROR playback-not-applied`. `op=run`: `REJECTED run-unsupported-window` (message names the two windows that own a
runner) / `run-category-arg-missing` (REQUIRED, and a blank one is a typo rather than
"run everything", the `RunTests` `IsEmptyCategoryArg` rule) / `run-category-unknown` (zero
tests of that category in THAT runner's own discovery - refused rather than dispatched,
because an empty batch reports `total=0`, leaves the table untouched and photographs
exactly like a batch that never started) / `run-runner-not-ready` (the window has never
drawn, so its runner does not exist yet: both windows build one lazily on the first drawn
frame, and the remedy is an `op=open` step, which settles on a drawn frame) /
`run-already-running`; `ERROR run-not-finished` (the batch was dispatched and is slower
than the verb's bound - not a refusal). `op=dialog` has none: it writes nothing and reports
`open=false` with `-` sentinels when no Parsek popup stands, because a lane that asserts
"no dialog is up" needs a key to assert on. `op=raise` and `op=dismiss` share a
`popup=` vocabulary and therefore share its two rejects:
`REJECTED popup-arg-missing` (no default modal - guessing one would photograph a dialog the
lane never asked for) / `popup-unknown` (the message carries the whole valid list, so a spec
author learns the spelling without reading the source). `op=raise` adds
`REJECTED dialog-already-open` (a raise while any Parsek popup stands; see ONE MODAL AT A
TIME above) / `dialog-target-unavailable` (the raise needs something the host does not carry
- no effective recording, or no rewind owner among the ones it has - refused PRE-CALL rather
than calling a spawn site that silently returns and then reporting a modal that is not
there) and `ERROR dialog-not-raised` (the production spawn site ran and no popup of the
expected name stands after a drawn frame: its own guard returned, or something dismissed it
before the settle). `op=dismiss` adds `REJECTED dialog-not-open` (no popup of that name is
up - a cheerful OK over nothing would let a lane's raise fail silently and its capture
photograph an empty screen under a dialog label) / `press-unknown` (a `press=` naming no
button of that dialog) / `press-not-allowed` (a `press=` naming a button the dialog's policy
forbids, i.e. a confirm that would wipe, seal or warp; kept apart from the previous because
a typo and a forbidden confirm send an author to different fixes, and the message carries
what IS pressable), and `ERROR dialog-not-dismissed` (the popup is still standing after the
settle). `AnswerMergeDialog` gains
`REJECTED dialog-arg-invalid` (message carries the valid set).

**REVIEW FOLLOW-UPS (2026-09-11).** Five defects and two residues, found reviewing the six
ops above.

1. **The find-then-pointer chain did not validate.** `hlib.validate_ui_action_step` ran its
   per-value SHAPE checks (`x`/`y`/`w`/`h` as dot-decimal, `index` as an integer, `key` as
   `<prefix>:<value>`, and the two label verbs' filename regex) on the value as AUTHORED -
   before run.py's `substitute_step_args` replaces an R10 `${step.field}` with the
   referenced payload field. So `op=pointer x=${f1.cx} y=${f1.cy}` - the chain this
   document documents - was a PRE-LAUNCH validation error with no workaround. The rule now:
   a per-value shape check is SKIPPED when `hlib.value_is_handle_templated(value)`, and
   nothing else changes. Requiredness still applies (a templated `x` with no `y` is still
   `pointer-arg-missing`), the token is still checked by the R10 static pass (malformed
   `${}`, and a ref naming a later or non-OK step), and the CLOSED-VALUE rows (`op=`,
   `window=`, `ctrl=`, `state=`, `park=`, `dialog=`) stay fail-closed on purpose: those
   vocabularies are fixed at authoring time, so a handle in one would mean a spec that does
   not know which op it is running.
2. **`op=pointer` read its confirmation once.** The op settled on the shared frame poll and
   then read `Input.mousePosition` a single time. The OS cursor move and Unity's next input
   sample are different pipelines, so a one-frame lag between them was a hard
   `pointer-not-applied` ERROR over a move that was about to be correct - and
   indistinguishable, from one sample, from the unfocused game that reason describes. It
   now POLLS (`TestCommandUiPointer.DecidePoll`, routed from `TryCompleteUiAction`'s head
   beside `find`'s): frames become a FLOOR and landing is the signal, with the
   settled-beats-budget ordering the other polls use. A budget expiry with the cursor still
   elsewhere is still `pointer-not-applied`, now with the poll count on `frames=`.
3. **One Parsek modal was invisible to `op=dialog`.** The prefix scan's premise - that every
   Parsek-spawned `MultiOptionDialog` carries the `Parsek` name prefix - was false:
   `Patches/GhostVesselLoadPatch.cs` named the flight-map ghost icon menu `GhostIconMenu`,
   so `op=dialog` answered `open=false` over a live modal. Renamed `ParsekGhostIconMenu`,
   and the premise is now kept mechanically true by a source-derived gate
   (`ParsekDialogNamePrefixSourceGateTests`) that walks `Source/Parsek` for every
   `new MultiOptionDialog(...)` - comments stripped first, both the literal and the
   `const string` argument shapes resolved - and asserts each name passes
   `IsParsekDialogName`.
4. **`nbuttons=` read only the top level.** `GetDialogButtons` scanned
   `MultiOptionDialog.options` without descending, so a dialog that wraps its buttons in a
   `DialogGUIHorizontal/VerticalLayout` - the ordinary way to put two buttons on one row -
   reported `nbuttons=0` over a popup that plainly has some. It now walks
   `DialogGUIBase.children` recursively (`TestCommandUiDialog.CollectButtons`), depth-first
   left-to-right so `AnswerMergeDialog`'s by-position selection still means what it says,
   not descending into a button's own children, and depth-bounded because `children` is a
   mutable public field on a stock type.
5. **The logistics candidate rows were not enumerable.** `EnumerateRowKeysForTesting`
   listed the three fixed sections and the committed routes and omitted the candidate rows,
   so `op=expand key=all` left every candidate collapsed and `key=row:cand:<treeId>` was
   `REJECTED expand-key-unknown` - over rows the window was drawing. The key is now built at
   one site (`LogisticsWindowUI.CandidateRowKey`) that both the draw path and the
   enumeration call, and the keys come from the window's OWN cached candidate list rather
   than a fresh `DeriveCandidates()` (which would answer rows the window is not drawing and
   would derive candidates off the ~1 Hz throttle the cache exists to enforce).

Three applier tables that no cell could reach are now mirrored from their SOURCE against
the pure side's own tables (`GuiCensusApplierSourceGateTests`, comments stripped first):
`ResolveExpandSets`' per-window prefix list against `TestCommandUiState.ExpandPrefixesFor`
(ordered), `ResolveWindowHandle`'s per-window `MinW`/`MinH` against each window class's own
`MinWindowWidth`/`MinWindowHeight` (with the three deliberately minimum-less rows named as a
claim rather than tolerated as an absence), and
`MergeDialog.DismissAndClearPendingFlag` dismissing BOTH dialog names through one iterated
call site.

**RESIDUE: `op=expand` answers OK over a surface the complexity mode is not drawing.** The
host-visibility gate is per OP (`SettleChecksHostShowUi`: `open` and `rect` alone), so in
Basic - where the missions window's Recordings tab is hidden - a `key=group:...` expand
toggles the set and reads back a changed count. That is the honest answer for what the op
does; a lane that pairs it with a capture gets a picture in which nothing moved. The fix
belongs in the LANE (`op=complexity mode=advanced`, or select the tab, before expanding).
Closing it in the seam would need a model of which surface each expansion PREFIX belongs to,
and would refuse the legitimate case of arranging state now and photographing it after a
later mode switch. No behaviour change; the note beside `SettleChecksHostShowUi` is the
whole treatment.

**THE SETTLE'S HOST-VISIBILITY GATE (`window-host-hidden`).** A frame count says a frame
HAPPENED, never that this window was in it. Both hosts gate the WHOLE Parsek surface
behind their own `showUI` - `ParsekKSC.OnGUI` returns at `if (!showUI) return;` (`:229`,
with the pause gate right after at `:234-235`) and `ParsekFlight.OnGUI` draws the window
only inside `if (showUI)` (`:2096` / `:2108`) - and every sub-window draw sits inside that
gate. So with `main` closed, a settled `open` or `rect` on a SUB-window read back a value
no draw pass had touched, which is the "comparing a field with itself" defect the
two-phase settle exists to remove. `rect` is the worse half: an unresolved rect still
holds exactly the commanded value, so `RectAppliedWithinTolerance` PASSES and the census
then photographs a scene with no Parsek window in it. The settle therefore refuses a
non-`main` `open` / `rect` while the host's `showUI` is false, as a terminal `ERROR
window-host-hidden` (its own token rather than folded into `ui-action-not-settled`,
because the remedy is different: open `main` first, not "the renderer stopped"). `main`
itself is EXEMPT and must be - its open flag IS that `showUI`, so gating it would refuse
the op that turns the surface on. Decision: `TestCommandUiAction.SettleRefusedForHiddenHost`
(pure, and it fails CLOSED on an unrecognised token). Both settle log lines now carry
`hostShowUi=<true|false>`, so a reader can tell a settled read-back's premise from the
log alone. NOT gated: the PAUSE overlay, which suppresses the `main` draw too and so is a
different shape from this window-scoped refusal - and nothing an unattended run drives
opens the Esc menu. Both census specs open `main` as their first `UiAction` step, which
is now a stated PRECONDITION of any non-`main` `open` / `rect` rather than a convention.

**Pure decision.** `TestCommandUiAction` (the window / op / mode / tab tables,
`TryParseOp`, `TryResolveWindow`, `IsAvailableInScene`, `TryResolveTab`, `TryParseMode`,
`TryParseRect`, `RectAppliedWithinTolerance`, `OpIsTwoPhase`, `DecideSettlePoll`,
`SettleRefusedForHiddenHost`, `IsComplexityAlreadySatisfied`, `FormatOpenWindowList`,
and every payload builder),
xUnit-covered in `TestCommandUiActionTests.cs`.

The partial `ParsekTestCommandAddon.UiAction.cs` owns ONE resolver -
`ResolveWindowHandle(ui, window)`, returning a small `UiWindowHandle` adapter (open
get/set, rect get/set, tab get/set, the last pair null for a window with no selector) -
plus the settle completion and nothing else. The first draft had FOUR parallel switches
over the same eleven names, which is the shape to avoid here for a specific reason: a
mapping error (the kerbals arm reaching the career window's field) lived in one of eight
arms while the other seven stayed right, and the whole xUnit suite passed either way,
because the pure half never touches a live window and nothing headless could witness it.
One row per window makes that class of error a single site - and the spec-side
`describe`-after-`open` step above is the in-run check that the rows point where they say.
The mapping cannot live on the pure side at all: that half must stay free of
`UnityEngine` / `ParsekUI` references, which is what lets xUnit exercise it without KSP.

**Accessors added** (all `internal`, no new player-facing surface): a
`WindowRectForTesting` get/set on each window class (`SettingsWindowUI`
already had the getter), `SelectedTabForTesting` + `TabCountForTesting` on
`KerbalsWindowUI`, `TierFilterModeIndexForTesting` on `TimelineWindowUI` (an INT over the
private filter-mode enum, so the enum stays private), `GetLogisticsUI()` /
`GetStructureListUI()` (the two sub-windows with no accessor, because
neither is in the Advanced -> Basic close set; every window accessor now lives on
`ParsekWindowSet`, reached as `ParsekWindowSet.Of(ui)`),
`ParsekUI.PersistedUiComplexityMode` + `ParsekUI.TryRequeuePersistedUiComplexityMode()`
(the setting-vs-latch pair the `complexity` no-op test needs; the second is deliberately
not a general mode setter - it can only queue the value the settings object already
holds, and its decision is the pure
`ParsekUI.TryDecidePersistedUiComplexityRequeue(applied, persisted, out queue)`,
xUnit-covered in `UiComplexityModeCloseHandlerTests.cs` along with the live wrapper's
drift / agree / no-settings arms. The REQUESTED mode is not an input: the only caller
that has one calls `SetUiComplexityMode` first, so the setting already equals the request
by the time it gets here),
`ParsekFlight.MainWindowRectForTesting`, and `ShowUIForTesting` +
`MainWindowRectForTesting` on `ParsekKSC` (whose `showUI` had no accessor at all - only
the two toolbar callbacks wrote it).

THE CENSUS OPS ADD, all `internal`, still no player-facing surface: `WindowIdKey` on each
of the ten sub-window classes (a const used at BOTH its own `GUILayoutWindow` call and the
seam's resolver, so the id is single-sourced) plus `MainWindowIdForTesting` on both scene
hosts; `MinWindowWidth` / `MinWindowHeight` widened from `private` to `internal` on the
eight classes that have a resize clamp, so `op=rect`'s floor is read live rather than
copied; the expansion accessors and key enumerations on `MissionsWindowUI`
(`Set`/`Is`-VesselExpanded, the INVERTED leg pair (the digest pair went with the Events
foldout in Missions Model 1), and the `Enumerate*ForTesting` walks over the SAME flattened row model the draw uses),
`RecordingsTableUI` (group / chain set+get, `EnumerateGroupNamesForTesting` over the
committed recordings' folder names and the folder nesting, and `EnumerateChainIdsForTesting`
through ERS) and
`LogisticsWindowUI` (`Set`/`Is`-RowExpanded, `EnumerateRowKeysForTesting`, the three
published section-key constants); `StepCountForTesting` + `TargetModeForTesting` on
`StructureListWindowUI`; and, on the recorder,
`GuiTreeRecorder.ArmForNextRepaint(label, writeToDisk)` + `GuiTreeRecorder.CaptureSeq`
(the in-memory arm `op=find` needs, and its completion signal). The KSC host is found with
`FindObjectOfType<ParsekKSC>()` rather than a new static `Instance`: a UiAction step runs
a few times per run, and adding a static plus its lifecycle would be a bigger change - and
a new stale-reference risk across scene loads - than this caller justifies.

**`op=run` RUNS ONE IN-GAME TEST CATEGORY THROUGH A RUNNER WINDOW'S OWN RUNNER**, and the
reason it is not the `RunTests` verb is the whole of its justification.
`op=run window=<testrunner|testrunnerglobal> category=<name>` calls that window's category
header "Run" button body - `ResetCategory` then `RunCategory` - on the
`InGameTestRunner` the window already owns.

BOTH RUNNER WINDOWS CONSTRUCT THEIR OWN RUNNER, and each runner does its OWN reflection
discovery, so the `InGameTestInfo` objects a window's table draws are that runner's
instances and `Status` lives on them. The `RunTests` verb drives a THIRD runner (the
addon's `ownedRunner`). A `RunTests` batch therefore leaves BOTH windows' tables reading
"not run", which makes a capture labelled "results" a table of dots - the dishonest
picture this op exists to avoid. GUI-12 measured the honest one: the summary label moved
from `idle | 0 passed  0 failed  0 skipped  (624 total)` to
`idle | 1 passed  0 failed  0 skipped  (624 total)` and the category header from
`GuiTree (0/1)` to `GuiTree (1/1)`.

THE FOUR NUMBERS ON THE WIRE ARE THAT CATEGORY'S ROWS, not the runner's whole-discovery
counters (`TestCommandUiState.TallyCategory`). `InGameTestRunner.RecountResults` recomputes
`Passed` / `Failed` / `Skipped` over EVERY discovered test while `ResetCategory` clears only
the named category, so on a runner that has run two categories those counters carry both -
and a lane whose second `op=run` step gated on `failed=0` would have been reading the first
step's failure. `total` is the CONSIDERED count (`Status != NotRun`), the same quantity the
runner's own `BATCH_COMPLETE` line calls `total`, and `discovered=` on the log line is the
pre-dispatch count of that category's rows, so a category whose cells were all scene-skipped
reads `discovered=N total=N skipped=N` rather than a silent zero. The window's summary LABEL
still draws the whole-runner counters, so wire and label agree only on a runner that has run
one category - which is the census shape, and why the log line carries both.

ONE CATEGORY, NEVER "ALL". `category=` is REQUIRED and a blank one is a typo rather than
an omission: the full batch is minutes of tests, half of which mutate the save, and a
census step must not be able to ask for that by leaving an arg out. The ISOLATED entry
points are deliberately unreachable from here too - an `[isolated]` FLIGHT cell restores a
quicksaved baseline between cells, which no lane has asked a census step to do.

THE BATCH BASELINE IS THE RUNNER'S OWN. `RunCategory` captures a clean `persistent.sfs`
baseline and reverts from it at teardown (`InGameTestRunner.CaptureBatchBaseline`),
exactly as under a player's click and under `RunTests`; nothing here duplicates or
bypasses it. Two consequences a lane has to plan for: every capture that depends on
arranged window state belongs BEFORE the run (the GUI-1 ordering rule, for the same
reason), and a `describe` step AFTER the run is the cheap proof the window survived the
teardown - without it a window closed under the lane would be photographed as an empty
scene.

THE SAFE-POINT GATE GREW A THIRD RUNNER with this op. `IsBatchRunning` read the addon's
own runner and the global shortcut's; the SETTINGS-launched window's runner was reachable
only by a human clicking Run in a window an unattended run never opened, so its absence
was unreachable rather than wrong. It is reachable now, so both that gate and
`CommandRunnerIsRunningForGating` (the autorun fire gate's mirror) read it. Two-phase
completion is checked BEFORE the batch gate in the pump, which is what lets this op
complete on the very batch it started.

THE IN-GAME BOUND IS 60 s, AND IT IS NOT THE STEP'S `budget`. Every `UiAction` op reads
`DeferralBudget.BudgetSeconds("UiAction")`, which has no row in that table and therefore
takes `DefaultSeconds = 60.0`; a step's `budget = <n>` is the HARNESS's own wait and never
reaches the seam. So a category that takes longer than a minute answers
`ERROR run-not-finished` while its batch keeps running - the batch is not cancelled, the
widened `IsBatchRunning` simply holds the pump until it ends. A lane therefore names a
category sized in SECONDS (GUI-12 names `GuiTree`: one scene-agnostic cell, ~0.14 s
measured), and a lane that genuinely needs a multi-minute batch wants the `RunTests` verb
- which carries the 600 s `RunTestsFallbackSeconds` and takes the scenario's declared
budget - plus the knowledge that its results will not appear in either runner window's
table.

THE LANE PINS `uiaction run ok ... failed=0` AND NOT THE `BATCH_COMPLETE` TALLY. The batch
does emit one (`category=GuiTree`), but a spec that pins the tally must OWN a batch in the
harness's sense - a `RunTests` step XOR an `[driver.autorun]` block
(`hlib.validate_spec`) - and `op=run` is neither. Pinning the seam's own line is also the
better instrument here: it names the WINDOW whose runner ran the batch, which the tally
cannot, and regexing the counts beside a literal `failed=0` reds the lane on a failing
cell without pinning a number that moves when a test is added to the category.

**Harness-side validation.** `op` / `window` / `mode` are `VERB_SCOPED_CLOSED_ARGS` rows
(taking that table from five to eight; the census ops add `ctrl` / `state` / `park` under
`UiAction` and `dialog` under `AnswerMergeDialog`, taking it to twelve), and two dedicated validators own what a flat table
cannot express: `validate_ui_action_step` holds the per-op REQUIREDNESS (`op` itself, the
window for the four window-ops, `tab` for `op=tab`, `mode` for `op=complexity`, all four
coordinates for `op=rect`), flags an arg an op does not read, and validates `tab` against
THAT WINDOW's own vocabulary - the typo class this exists for is
`tab = "recordings"` on the `career` window, a real tab name on a DIFFERENT window, which
a flat closed set over the union of every tab token would pass and which would then cost a
whole boot. `validate_capture_screenshot_step` mirrors the label and superSize parses;
`label` is deliberately NOT a closed-arg row because `MissionMark` already owns that arg
name and that table asserts one owner verb per key.

The mirror itself is checked rather than trusted:
`GuiCensusSeamVerbTests.test_the_window_and_op_vocabularies_mirror_the_c_sharp_tables`
PARSES the C# `WindowTable` - anchored to the uncommented array assignment, with `//`
comments stripped from the region, because that table's header comment quotes window
names, tab names and window titles verbatim - and pins `UIACTION_WINDOW_VALUES` against it
as an ORDERED list and each window's tab tuple against its `NewSpec` row IN ORDER. Order
is load-bearing twice: the window order is the order a describe payload and a census's
capture labels read in, and each tab's INDEX is the value the live selector field takes,
so a reordered vocabulary would photograph the wrong tab under the right label. A sibling
cell drives the parse over a SYNTHETIC source carrying decoy `NewSpec(...)` text inside
comments, so the comment-stripping half cannot go vacuous.

ONE MIRROR GAP WAS CLOSED with the census ops:
`test_the_ops_needing_a_window_mirror_the_c_sharp_predicate` now reads
`OpNeedsWindow`'s BODY out of the C# and compares it to
`hlib.UIACTION_OPS_NEEDING_WINDOW`. Until then nothing checked WHICH ops require a
`window=`: only that each op token appeared somewhere in the file, so an op added on one
side alone validated as legal here and was REJECTED by the seam after a whole KSP boot.
Comments are stripped first for the same reason as the table parse - that method's own doc
comment NAMES `pointer` and `dialog` as the two ops deliberately absent from the set, so a
regex that read comments would report them as members and pass GREEN against a source
saying the opposite - and a sibling synthetic-source cell keeps that half non-vacuous. The
per-op REQUIREDNESS of the new args (`text` for find, `key` for expand, one selector for
target, a pair-or-park for pointer, `popup` for raise and dismiss) lives in
`validate_ui_action_step` alongside
the originals, including the one shared-key subtlety: `x` / `y` belong to BOTH `op=rect`
and `op=pointer`, so the stray-rect-arg branch narrows to `w` / `h` on a pointer step
rather than flagging the two coordinates the op actually reads. The four newest args carry
STRAY branches in the mirror direction as well, because an arg only one op reads is
silently ignored by every other one and a spec author would never learn it: `park` / `focus`
/ `nudge` on anything but `op=pointer`, and `popup` / `press` on anything but `op=raise` /
`op=dismiss`, are pre-launch errors naming the op that would have ignored them. `category=`
is the one arg with TWO owner verbs and so is NOT a closed-arg row (that table allows one
owner per key, and this key has no closed vocabulary either - the categories come from the
assembly's attributes): `validate_ui_action_step` instead REQUIRES it on `op=run`, refuses
a `window=` that owns no runner against `hlib.UIACTION_RUNNABLE_WINDOWS`, and flags it as
silently-ignored on any other `UiAction` op, saying in the message that the `RunTests`
VERB reads the same key - which is what makes the arg easy to misplace in the first
place. `press=` on
an `op=raise` is its own branch rather than a stray: a raise that pressed would dismiss the
modal it exists to leave standing - the exact defect that made `AnswerMergeDialog` unusable
for the census. Both closed vocabularies (`UIACTION_POPUP_VALUES`,
`UIACTION_PRESS_VALUES`, alongside the two boolean `UIACTION_FOCUS_VALUES` /
`UIACTION_NUDGE_VALUES`) are `VERB_SCOPED_CLOSED_ARGS` rows owned by `UiAction`, which is
what makes `popup=` and not `dialog=` the only spelling available.

**WAVE 6 ADDED FOUR OPS, ONE RUN MODE, THREE RAISE ROWS AND THREE ROUTE ACTIONS.** A read-only audit of every
IMGUI draw branch (`docs/dev/research/`, 2026-09-21) enumerated about 380 visibly distinct
window states against about 150 captured, and found the gap concentrated in authoring
controls, filters and in-progress states rather than spread evenly. Three of the four ops
below are pure view state; the fourth writes mission selection and says so.

`op=state window=<timeline|missions|kerbals|settings|spacerace> key=<name> state=|value=` drives a window's SCALAR
view state - the sibling of `op=expand` for the states that are a single named field with
no enumeration behind them, so there is nothing for `key=all` to mean and nothing for a
candidate list to list. ONE op rather than the three the audit proposed (`op=columns`,
`op=filter`, `op=state`): all three would have been the same four lines - parse a name,
write a bool, read it back after a drawn frame - so they are one op with a per-window key
table, and a fourth such state is one row rather than a fourth op.

THE GRAMMAR IS TWO-SHAPED AND EACH HALF REFUSES THE OTHER. A BOOL key takes
`state=true|false` and answers `state-value-arg-not-for-key` to a `value=`; a VALUE key
(`preset`, `scrollY`, `scrollX`, and the three race keys of `settings` below) takes `value=` and answers `state-bool-arg-not-for-key` to a
`state=`. Refused rather than resolved by precedence, the `expand-state-with-bulk-key`
rule: a step carrying the wrong half has misunderstood the key, and silently applying the
other half would report OK over a state nobody asked for. Neither half has a default
direction - every key here is driven BOTH ways by a census (a filter ON is one picture, OFF
is another), which is `op=playback`'s argument verbatim.

`archived` IS THE RECORDINGS TAB'S ARCHIVE FILTER, IN THE POSITIVE SENSE. It drives the
persisted bool behind that tab's Archive header checkbox (`GroupHierarchyStore.HideActive`)
inverted: `state=true` means archived recordings are listed, like every other bool key here,
where true means "show this", while the checkbox's own label means "hide archived". It is a
`missions`-window key only: the Timeline has no archive control and never lists archived
recordings (`design-ui-basic-advanced.md` section 4.4), so `window=timeline key=archived`
is the typed `state-key-invalid` REJECTED. (The Missions tab's own "hide archived missions" filter, once the
key `archivedMissions`, was removed by Missions Model 1 on 2026-09-30: the per-mission mark
became the collapse caret, which `op=expand key=mission:<id>` drives.) `archived` is
PERSISTED, so a lane that sets it runs on a throwaway staged save - the op cannot enforce
that and does not pretend to.

ONE COMBINATION IS REFUSED PRE-WRITE RATHER THAN WRITTEN AND REPORTED.
`key=srcRecordings state=false` while the Timeline's tier filter is Rewind/FF or Re-Fly:
that tab's own draw pass FORCES the toggle back on and draws it disabled
(`TimelineWindowUI.DrawFilterBar`'s `actionFilterMode` arm), so the write would be undone
by the very frame the settle waits for. `state-clamped-by-tab` names the live tab, so the
remedy - an `op=tab` step first - is readable from the answer. Reported as a REFUSAL and
not as an applied-then-disagreeing ERROR because the game is not failing to follow: the
lane asked for a state that tab does not have.

`window=settings` HAS FOUR READ-ONLY KEYS (2026-12-23, multiplayer T-43 and R4-09): what the Multiplayer
section drew last. `raceFolder` is `set` or `none` (never the path), `raceStatus` what the last look of a setup page at it found (drawn only for a problem), `raceSync` the line on the sharing (empty without a folder),
`racePlayer` the player's line (`You: <name>`). `value=` is the text the lane expects to stand there
after one drawn frame; another one, or no section, is ERROR `state-not-applied want= after=`. The
section's buttons are pressed by `op=setup`. `settings` also takes `scrollY` (2026-12-23): its
sections scroll only while the window is taller than the screen, and elsewhere it reads back 0.

`window=spacerace` HAS ONE READ-ONLY KEY (2026-12-24, multiplayer T-40): `racePlayers`, the players
of the window's header as it drew them last, joined with `; `: the name, then the header's own words, as in
`Ada, day 4, not scoring; Bela, at day 1` (`other settings` and `files changed` stand in the same place).
The names are those of the tab that is open: on Ranking, which the window opens on, each has its place, as in
`1. Ada, day 4, not scoring`, and after an end the players are those of the final score.

`scrollY` AND `scrollX` ARE THE TWO KEYS WHOSE `after=` MAY DIFFER FROM `want=`. A scroll
view clamps its offset to its own content during the draw, so `want=9000 after=412` is the
honest report of a list shorter than the offset asked for, and the payload carries the
SETTLED read-back rather than echoing the request. `scrollX` (Missions window, 2026-09-26)
is the window's HORIZONTAL offset, which exists only while a narrow screen caps the window
below its natural width (`WideWindowScroll`): on a screen the window fits, a write is
dropped and the read-back is 0; at 1280 px `want=100000` settles at `after=95`, the
overflow of the 1355 px content. `scrollY` on the Missions window (2026-12-26) is the
Missions tab's list offset. Every other key is a plain bool or the window's own stored
preset name, and for those a disagreement is `state-not-applied`.

`key=preset` RUNS THE BUTTON'S OWN CLICK BODY, and the arithmetic behind it moved rather
than being copied. The four ranged presets' bounds are now
`TimeRangeFilterLogic.TryResolvePresetRange` (pure, unit-covered), which BOTH the preset
row and this op call, and the clamp to the slider bounds plus the `SetRange` under the
preset name live in `TimelineWindowUI.ApplyTimeRangePreset`, extracted from
`DrawPresetButton` so the seam calls the same method. A seam that had recomputed the
year-boundary expression for itself would have produced a filter no button can produce,
which is exactly the drift that makes a census capture prove nothing about the control.

`op=sort window=<missions|logistics|spawncontrol> column= dir=` writes the two fields a
sortable header click writes AND that window's own cache invalidation. The invalidation is
the load-bearing half: the Recordings tab keys its `sortedIndices` on
`RecordingStore.StateVersion`, so without `InvalidateSort()` the table keeps the OLD row
order under the NEW arrow until the next store mutation - a capture that would have read as
a sort defect. Logistics needs both section row counts cleared; the Missions tab and Spawn
Control re-sort from the live tuple and need nothing. Each window's accessor carries its
own, so the op cannot forget one.

ON `window=missions` THE OP APPLIES TO THE SELECTED TAB, and the reason is a collision
rather than a convenience: that ONE window hosts two tabs whose column sets both contain an
index and a name column, so a flat per-window vocabulary could not say which table a step
meant. The seam reads the live tab, narrows the vocabulary to it, answers
`sort-column-not-on-tab` for the other tab's column and reports `tab=` in the payload. The
harness cannot know the live tab pre-launch, so `hlib.UIACTION_SORT_COLUMNS` validates the
UNION and the seam owns the narrowing - the `op=expand` division of labour exactly: shape
pre-launch, state at the seam.

`op=select window=missions key=<vessel:|link:|leg:|all|none> include=` is one of the two ops
in this family that write state PERSISTED WITH THE SAVE (`Mission.ExcludedIntervalKeys` and
`Mission.IncludedForeignDockLinkIds`, both serialized by the Mission codec). A census lane
using it runs on a THROWAWAY staged copy of its fixture; that is a lane rule, stated in the
op's own header and in `harness/README.md`, because nothing in the seam can enforce it. It
calls the production appliers (`MissionVesselRowBuilder.ApplyVesselInclusion`, which
returns a changed count, and the link set's add / remove) and REPRODUCES the production
click's conditional tail - `MissionStore.ClearLoopsConflictingWith` when a link is included
on a looping mission - because a write without it leaves two conflicting loops armed. The
on-screen announcement beside that clear is deliberately NOT reproduced: a screen message
is for a player who clicked, and it would land in the census capture.

`key=leg:<intervalKey>` (coverage wave 6, D11 `leg-trim`) drives ONE composition interval
(`MissionCompositionNode.HeadLegId`: the vessel's head recording id for its first
interval, then `/segN` and `@dockM` suffixes) - the interval checkbox of an expanded vessel
row - where `vessel:` resolves a ROW and writes all of that row's own keys, so it can only
produce an `All` or `None` vessel. The applier calls the checkbox's own body,
`MissionsWindowUI.ApplyIntervalInclusion` (extracted from the click handler so both callers
share it): the one-key write, the selection-generation stamp and the production line
`Mission '<name>' interval '<key>' included=<True|False>`. It is idempotent (a matching
state writes and logs nothing), resolves against the same flattened rows `vessel:` reads
(an unknown key is `select-key-unknown` listing the live interval keys), and its settle
check reads the one key's own membership. Unticking a vessel's launch interval start-trims
the loop: the loop unit keeps the vessel but its span starts at the separation.

`op=clone` (coverage wave 6, the Missions tab's Clone button body) was removed on
2026-11-22 with the Clone button itself: a mission can no longer be cloned, and
`MissionStore.Load` drops a legacy clone. The token now parses as an unknown op.

`op=edit window=missions field= key= [draft=] [commit=]` puts one of the in-place rename
editors into edit mode. Every one of these editors is a LAYOUT change and not a restyle - a
label becomes a `GUILayout.TextField`, so the row's control count and widths move - and the
arming gesture is a double-click this seam does not synthesise. The arm goes through a
wrapper ON THE WINDOW CLASS rather than three field writes from the applier, because the
three writes have to agree: the row key, the draft, and the focus sentinel the next draw
pass consumes with a single `GUI.FocusControl`. A seam that wrote two of the three would
draw a text field with no keyboard focus, which photographs as an ordinary label. The
wrappers also carry the refusals the ARMING GESTURE carries - an unknown row, and a
permanent root group, whose double-click is blocked - so the seam refuses exactly what a
player's double-click refuses.

`commit=` DEFAULTS TO FALSE, the opposite of how every other write op in the seam defaults,
and the asymmetry is the point: none of these commits is "write a name". A group rename of a
tree root and a mission-title rename both run `MissionGroupLink.RenameMissionGroup`, which
renames the root group plus its auto `/ Debris` and `/ Crew` subgroups plus `Mission.Name`
ATOMICALLY and rejects BOTH halves on a collision; a recording rename silently DROPS if the
id has left the committed list. A census wants the mid-edit picture, and a lane that only
wanted the picture must not be able to rename the fixture's history by omitting an arg. A
lane asserts on the payload's `armed=`, the settled read-back of the row-key sentinel; a
commit step reports `armed=false` by design, its own body having cleared it, which is why
`committed=` is reported beside it rather than inferred from it.

THREE OF THE NINE IN-PLACE EDITORS ARE DRIVEABLE, and the six absences are the design
rather than a backlog. The three share the one idiom a seam can arm completely. The two
Logistics editors (route rename, interval) need their route's detail panel expanded first
and are mutually exclusive with each other, and the interval commit is not a number write
at all - `RouteCadence.ApplyMultiplier` reads live UT, changes `DispatchInterval` as well
as `CadenceMultiplier`, and rebases the dispatch clock. The four period / auto-loop / warp
editors use a DIFFERENT idiom whose edit mode is entered only when Unity's focused control
name ALREADY matches, so writing their two fields draws an unfocused box - a picture no
click produces. Both are filed in `docs/dev/todo-and-known-bugs.md`.

ALL FOUR ARE TWO-PHASE AND NONE IS IN `SettleChecksHostShowUi`, for `op=expand`'s reasons
in both directions: each changes DRAWN state, so the read-back means nothing until a frame
has run, and each writes model state whose only other writer is a button handler this seam
never synthesises, so a hidden host cannot fake it. The residue recorded for `op=expand`
applies verbatim - an `op=sort` over a tab the current complexity mode is not drawing
answers OK and photographs nothing, and the fix belongs in the LANE.

**`op=run await=false` RETURNS ONCE THE BATCH IS DISPATCHED**, which is the only way a
capture can show the runner's RUNNING control bar: the default form polls `!IsRunning`, so
the table it photographs is always a finished one. ABSENT MEANS TRUE, so every lane written
before it is byte-identical. A category whose cells are all scene-ineligible finishes INSIDE
`RunCategory` (`RunBatch` has no unconditional yield before `isRunning = false`), and that
is an OK with `finished=true`, never an ERROR. The payload is its OWN builder
(`op=run window= category= started= finished= discovered= running=`) rather than the tally
one: mid-batch a `TestStatus.Running` row increments `TallyCategory`'s `total` and none of
`passed`/`failed`/`skipped`, so the four numbers a finished lane gates on would not add up.
The one new refusal is `run-await-arg-invalid`.

**THE BATCH-GATE RELAXATION IS THE PART THAT COST MORE THAN AN ARG PARSE.** `Update` used to
return before the pump while any batch ran, and `BuildDispatchState` fed the dispatcher a
`BatchRunning` bit that deferred every head - two gates, so relaxing only the first would
have bought nothing. Armed, `ResolveBatchGateForHead` answers PER VERB from
`TestCommandVerbs.NonMutatingVerbs` MINUS `FlushAndQuit`: the six that run mid-batch are
`CaptureScreenshot`, `DumpGuiTree`, `RecordingState`, `MissionMark`, `ExportRenderManifest`
and `ListHandles`. `UiAction` itself is held (its `op=complexity` persists a setting, and a
second `op=run` must not slip in), `RunTests` is held, and `FlushAndQuit` is held although
the shared set lists it - it ENDS THE PROCESS, which mid-batch skips the runner's baseline
revert and leaves the batch marker for the next process's crash reconcile. Holding it costs
a lane nothing: the batch stops, the relaxation clears, the quit runs next frame.

THE RELAXATION CARRIES THE RUNNER IT WAS ARMED FOR, not a bare bool, because
`IsBatchRunning()` answers true for any of three runners: a flag plus "some batch is
running" would keep the gate open if the seam's batch ended in the same frame an interactive
Ctrl+Shift+T batch started. `ClearDetachedBatchRelaxation` is the single clear site and every
teardown path routes through it - the armed runner stopping (`batch-stopped`), a scene load
(`scene-change`, which destroys the runner before its `IsRunning` could ever read false
here), an executor throw (`executor-threw`) and the quit scheduler (`flush-and-quit`).

A HELD VERB DOES NOT RUN OUT OF TIME, and this is the defect the first cut shipped. Armed,
a held head reaches the dispatcher, defers on `batch-running`, and `HandleDefer` would run
out the 60 s default budget - so `op=run await=false` on a category longer than a minute
ended the closing `FlushAndQuit` as a TIMEOUT and the process never quit. `HandleDefer` now
PINS the deferral clock for exactly the pair (`detachedBatchArmed` AND the reason equals
`TestCommandDispatcher.BatchRunningDeferReason`, one literal both sides name). Pinned by
moving the start rather than by skipping the timeout check, so the moment the relaxation
clears the ordinary budget resumes from now instead of from a start already minutes old.

**THREE LOGISTICS MODALS JOINED `op=raise`**: `deleteroute`, `deletedormantroute` and
`createroute` (`createroute` left on 2026-12-12 with the confirm itself; the Route Trim window's
Create form replaced it, reached by `op=target window=routetrim mission=`). Each needs a live object, which is why they were filed as unreachable until
the resolvers landed: the first committed route (`RouteStore.CommittedRoutes`), the first
dormant one (`RouteStore.DormantRoutes`) and the first candidate out of the window's OWN
drawn cache rather than a fresh `RouteCandidateFinder.DeriveCandidates()` - deriving off the
throttle is the one thing that cache exists to prevent. Their PRE-CALL
`dialog-target-unavailable` details are `no-committed-routes`,
`no-usable-committed-route-among=N`, `no-dormant-routes`, `no-usable-dormant-route-among=N`,
`no-logistics-window`, `no-drawn-route-candidates` and `no-usable-route-candidate-among=N`.
`deletedormantroute` answering unavailable on a fixture with no dormant route is the normal
shape: that bubble only grows on a rewound save. All three are `SafeButtonOnly` with
`Cancel`; `Delete`, `Create Paused` and `Create and Activate` stay refused
`press-not-allowed`.

**`RouteCommand` GREW FROM FOUR ACTIONS TO SEVEN.** `link` calls
`RouteStore.LinkRoutes(idA, idB)`, `unlink` `RouteStore.UnlinkRoute(id)`, and `set-cadence`
`RouteCadence.ApplyMultiplier(route, N)`; the last two are what the window's own buttons call.
`link` has no button since 2027-01-01 (todo ROUTE-LINK-REMOVED): it is how a lane gets the
pair an older save may hold. It takes a second selector `partner=` (the same three-tier `ResolveRoute` as
`route=`), and an ABSENT `partner=` means the first
other route that has no partner (`TestCommandRouteCommand.FirstUnlinkedPartner`), which is the only form a
committed spec can write. `set-cadence` takes `cadence=<int N >= 1>` and NOT `interval=`:
that key already means "seconds passed to the builder" on `action=create`, and one key with
two meanings is how a spec author picks the wrong one. All three then dirty the window's
throttled legibility cache exactly as the production handlers do - without it the Interval,
Next and Destination cells (whose sort keys live in that cache) keep drawing their
pre-action values for up to a refresh period, so a capture taken straight after would
photograph the old row under a label claiming the new one.

Nine new refusals, split the way the rest of the taxonomy splits. ARG half, where the fix is
a better selector in the spec: `unknown-partner`, `partner-ambiguous`, `cadence-arg-missing`,
`cadence-arg-invalid`. GATE half, where the fix is an earlier step or a different fixture:
`link-self`, `link-already-linked` (wants an `unlink` first), `link-no-candidate` (no
eligible partner exists at all), `route-not-linked` (wants a link first), `cadence-unchanged`.
All nine are mapped in `hlib._SEAM_REFUSAL_SUBKINDS`; without those rows each collapses to
the coarse `driver-verdict-mismatch` and an operator cannot tell a spelling problem from a
missing step. `route-action-refused` stays unmapped on purpose - it is a POST-ACT ERROR, so
claiming a refusal subkind would name a refusal that never happened.

**THE CAREER WINDOW JOINED `op=expand`** (REMOVED 2026-09-27 with the window; the paragraph is the record) with a `pending:` prefix over its two
`Accepted later` / `Activated later` folds. ONE prefix because the window keeps ONE fold collection, and
the wire VALUES are the TAB (`pending:contracts` / `pending:strategies`) rather than the
dotted production key (`Contracts.Pending`) the set is keyed by: a spec author already knows
the tab. The set is INVERTED (membership means FOLDED), so the window gained an absolute
`SetSectionFolded` behind its existing `ToggleSection` - a commanded write must not flip an
already-correct fold. Both folds only DRAW under the divergence layout, which needs a career
whose timeline ends later than now. (2026-09-22: the Milestones tab gained the same split,
so the prefix now takes a third value, `pending:milestones`; removed again 2026-09-24 with the Milestones tab.)

**THE GUI-TREE DUMP CARRIES `selectedIndex`** on a `buttongrid`, an ADDITIVE key at the
unchanged `parsek-gui-tree/1`. The value was already being recorded and mislabelled as
`controlId` on a control that has no id, which is why an audit of the dumps concluded the
index was absent; buttongrid now emits `selectedIndex` and no `controlId`. Contract:
`docs/dev/design-gui-tree-dump.md`.

REFUSAL VOCABULARY. `op=state`: `REJECTED state-unsupported-window` (message names the
windows that have scalar state) / `state-key-arg-missing` / `state-key-invalid` (message
carries that window's key list) / `state-value-arg-not-for-key` /
`state-bool-arg-not-for-key` / `state-value-arg-missing` / `state-value-arg-invalid`
(message carries the preset list or the offset bound) / `state-arg-missing` and
`state-arg-invalid` (both REUSED - `state=` is one arg key with one closed vocabulary
across every op that reads it) / `state-clamped-by-tab`; `ERROR state-not-applied`.
`op=sort`: `REJECTED sort-unsupported-window` / `sort-column-arg-missing` /
`sort-column-invalid` / `sort-column-not-on-tab` / `sort-dir-arg-missing` /
`sort-dir-arg-invalid` / `sort-tab-unresolved` (the live selector index the window table
does not model - fail-closed, because defaulting to tab 0 would resolve a column against a
table the window is not drawing); `ERROR sort-not-applied`. `op=select`: `REJECTED
select-unsupported-window` / `select-key-arg-missing` / `select-key-invalid` /
`select-key-unknown` (message lists what does exist, through the shared
`FormatCandidates`) / `select-include-arg-missing` / `select-include-arg-invalid` /
`select-include-with-bulk-key` / `select-no-mission` (no Mission over a committed tree, so
there is nothing to drive and a cheerful `changed=0` beside a capture of an empty window is
the shape these gates exist to prevent); `ERROR select-not-applied`. `op=edit`: `REJECTED
edit-unsupported-window` / `edit-field-arg-missing` / `edit-field-invalid` /
`edit-key-arg-missing` / `edit-commit-arg-invalid` / `edit-target-unavailable`; `ERROR
edit-not-armed` / `edit-not-drawn`.

THE THREE PICTURE OPS ALSO REFUSE A CLOSED WINDOW (`REJECTED window-not-open`, PRE-CALL so a
refused step leaves nothing written) and are in `SettleChecksHostShowUi`. Both halves exist
because those ops answered OK by comparing a field with the value they had just written:
with the host's `showUI` down or the window shut, `op=edit` reported `armed=true` over a
plain label. `op=edit` additionally reads a SECOND, draw-produced signal at settle - each
editor's focus sentinel, set only when its text field really draws - and answers
`edit-not-drawn` when the row key survived but nothing drew, which is what a row inside a
collapsed group or on the unselected tab produces. The payload carries `drew=` beside
`armed=` and `drew` is the field a lane asserts on. `op=select` stays exempt from both: it
writes MISSION state rather than view state, and arranging a selection now to photograph it
after a later tab switch is a legitimate lane.

**Tail / post-mission roles.** `world-mutating` and `recording`, and the tail role is NOT
about opening windows: `op=complexity` PERSISTS `uiComplexityMode` through
`ParsekSettingsPersistence` and then runs the Advanced -> Basic gated-window close set and
the Missions tab clamp, which is `SetSetting`'s own row. The other ops are weaker (a
window open flag is transient), but the table is per-VERB and its fail-safe direction is
world-mutating, so the honest label costs nothing - the unmet tail skips `inert` too.

**`op=mock` - the GUI state gallery primitive (P1, 2026-09-22).** It hands ONE window a
synthetic VIEW MODEL from a catalogue compiled into `Parsek.dll` while the real IMGUI draw
code computes every rect and every string, so a census can photograph states no save
reaches. Full design: `docs/dev/design-gui-state-gallery.md`. Three forms:

```
UiAction op=mock window=<token> mockState=<catalogue id>   - apply (two-phase)
UiAction op=mock window=<token> mockState=none             - clear (the paired op)
UiAction op=mock describe=true                             - report the catalogue
```

PAIRED, in the `raise` / `dismiss` shape, because this seam has no saved-previous-value
machinery and no automatic restore anywhere: the house pattern is an explicit pair plus an
unconditional clear on every exit path (`ReleaseRaisedDialogInputLock`). Scene change, level
loaded and `FlushAndQuit` all clear; an exception in apply, settle or capture clears; and a
process that dies mid-mock leaves nothing, because every injected member is a UI-layer field
no save path reads (the grep gate `scripts/grep-audit-gui-mock-writeset.ps1` keeps that
true). `SaveGame` additionally answers `REJECTED save-refused-gui-mock` while a scope is
live - lane hygiene, not the data guard.

**SPELLED `mockState=` AND NOT `state=`**, which the design sketched. `state=` is ONE arg key
with ONE closed vocabulary across `expand` / `playback` / `op=state` (`true` / `false`,
mirrored by `hlib.UIACTION_STATE_VALUES` and enforced pre-launch by
`VERB_SCOPED_CLOSED_ARGS`), so a catalogue id in it is a validation error before any boot.
The same rule made `op=find`'s control filter `ctrl=` rather than `kind=`: one key, one
vocabulary, and an open-valued selector gets its own key.

**ABSENT FROM `OpNeedsWindow`, and that is the fifth deliberate absence there** - for a
different reason from `pointer` / `dialog` / `raise` / `dismiss`, which name no window at
all. `op=mock` needs one for apply AND CLEAR and must NOT need one for `describe=true`,
which reports the whole catalogue, so the requirement is per-INTENT and lives in the applier
(mirrored by the harness's own `op=mock` branch, which reads the same rule). The CLEAR reads
it too: a clear naming a window other than the live scope's is
`mock-state-window-mismatch` rather than a teardown of whatever happened to be live.

**THE READ-BACK IS DRAW-PRODUCED, and that is the load-bearing part.** Reading back the
field the applier just wrote is the vacuous read-back `op=rect` was first written with and
had to be fixed for: it compares a value with itself and cannot fire on any input. Only the
DRAW witnesses a data swap. So the settle arms
`GuiTreeRecorder.ArmForNextRepaint(label, writeToDisk: false)` - the `op=find` mechanism -
and asserts that every WITNESS string appears in the tree that frame produced. The witnesses
are DERIVED from the payload through the same pure per-column formatters the draw method
calls (`KerbalsPresentation` row text, `CareerStateWindowUI.FormatFacilityRow_Level`,
`MissionCompositionBuilder.TerminalName`), never typed - so a witness is a string that can
only be in the tree because the window drew THIS model. The match is a CONTAINS (a fold
header draws as `<arrow> ` plus its text), an EMPTY witness list answers not-applied, and
the catalogue unit suite refuses a state that produces none.

**IT IS THREE-PHASE, which is one more than any other op in this family.** Phase 1 applies
the window's CHROME (open flag, rect, tab) and captures it WITHOUT the mock; phase 2
installs the data and captures again; the read-back then requires every witness to be
PRESENT in the second capture and ABSENT from the first. The pre-apply baseline is what
turns "this string was on screen" into "only the mock put it there" - a witness the real
window already draws witnesses nothing, and it is the one check that catches that. The tree
walk is additionally scoped to the TARGET WINDOW's own subtree (matched by the same
`windowId` `op=find` uses), because a whole-tree walk would accept a witness some other
window drew.

Because the capture IS the read-back, `mock` owns its own poll exactly as `find` does (the
recorder flushes from `LateUpdate`, one frame after the shared settle would have declared
victory over a null tree) and is deliberately NOT in `SettleChecksHostShowUi`: an undrawn
window is simply absent from the tree, which the witness check already answers.

OK payloads, `k=v` and InvariantCulture throughout:

```
uiaction mock window=kerbals mockState=kerbals.roster.lost applied=true
         covers=2 witness=3 label=mock-kerbals-roster-lost-advanced
         mode=advanced frame=184122
uiaction mock mockState=none cleared=true window=kerbals state=kerbals.roster.lost
uiaction mock describe=true catalogue=gui-mock/1 states=46
         windows=kerbals,structure supported=kerbals,structure
         live=- s0=... s1=...
```

`label=` is on the wire because a step-driven lane and the P2 batch verb both need the SAME
derivation (`TestCommandUiMock.DeriveLabel`), and a spec that typed its own label would drift
from the mirror's parse. `witness=` is how many draw-produced strings the settle asserted, so
a reader of a passing run can see the read-back had something to check. A CLEAR with nothing
live is an OK with `cleared=false`, not a refusal - the `already=` rule: a lane's teardown
step must stay safe after a state that never applied.

Refusals, each an `internal const string ...Reason` on `TestCommandUiMock` with a doc comment
classifying it, and mirrored by `hlib.UIACTION_MOCK_REFUSALS`:

| reason | class | when |
| --- | --- | --- |
| `mock-arg-missing` | PRE-CALL | neither `mockState=` nor `describe=true` (or both) |
| `mock-state-unknown` | PRE-CALL | `mockState=` names no catalogue id |
| `mock-window-unsupported` | PRE-CALL | the window has no injection seam in THIS build |
| `mock-state-window-mismatch` | PRE-CALL | the id's window is not the `window=` arg |
| `mock-refused-scene` | PRE-CALL | the state declares a scene the game is not in |
| `mock-refused-session-live` | PRE-CALL | a scope is already live; one at a time by design |
| `mock-refused-mode` | PRE-CALL | the CURRENT complexity mode hides that window's launcher, so no player can have it on screen |
| `mock-not-applied` | POST-SETTLE | the frame did not draw the mocked model, the capture failed, or a witness was ALREADY in the pre-apply baseline |
| `mock-restore-failed` | POST-CALL | restore threw; Error, force-close, drop the session |
| `mock-scope-broken` | POST-SETTLE | the scope is live and the window LOST its mocked model - something outside the declared suppression set wrote the injected member |

`mock-scope-broken` is deliberately not folded into `mock-not-applied`: not-applied means
the frame never drew the model, while this means it was there and went AWAY, which sends an
author to a MISSING SUPPRESSION SITE rather than to the state or the lane. The case is real
rather than defensive - the (since removed) Career State window's cached view model had two
writers, and suppressing only the rebuild predicate left the other one able to null a mocked
VM mid-scope.

**Three OTHER verbs refuse while a scope is live**, all answering
`save-refused-gui-mock`: `SaveGame`, `LoadGame` and `RunTests`. Uniform on purpose - a test
batch quicksaves and reverts `persistent.sfs`, a load destroys the window instances the
scope injected into, and a lane that runs either with a mock live is asking for a picture it
will not get. It is lane hygiene either way: nothing injected is read by a save path.

**Tail role, unchanged:** `UiAction` is already `world-mutating` because `op=complexity`
persists a setting, so `op=mock` adds nothing to that row - and it genuinely persists
nothing, which is the whole crash-safety argument.

**Supported windows:** `kerbals`, `structure` (`career` and its states were removed
2026-09-27 with the window). Any other window
answers `mock-window-unsupported` NAMING the supported set, because a phase adds windows and
the refusal has to say what this build carries rather than what the design plans.

**NEVER FLOWN.** P1 ships no lane, so the op is unflown by construction and the five in-game
`GuiMock` cells are driven by no committed spec. An hlib gate additionally REFUSES any
committed spec that drives `op=mock` until `gui_mirror.py` reads the dump's `mock` block -
without that, a mocked capture files under a real fixture's name and can pair against a real
capture in Compare.

**`op=warp` - the Real Spawn Control row button (2026-09-25).** `UiAction op=warp
window=spawncontrol` presses the candidate table's FIRST row warp button (first in the
window's current sort order, which `op=sort` sets) through the button's own click body,
`SpawnControlUI.ExecuteRowWarp`; the drawn button and the op share that one method, so the
`Real Spawn Control: warp to ...` line and the `WarpToRecordingEnd` / `WarpToDeparture` jump
are the player's. It needs the window OPEN (`OpRequiresWindowOpen`), has no read-back frame (the jump
is synchronous; the spawn that follows is the playback loop's and is asserted by log
contracts), and refuses without pressing on `warp-no-candidate-row`, on
`warp-button-disabled` (the row is drawn greyed - outside the 100 m / 1 m/s gates, past
its UT, or never real - and a greyed button cannot be clicked; the refusal carries the button's own
disabled-hover text), and on `warp-unsupported-window` for any other window
(`TestCommandUiAction.WindowHasWarpButton`, mirrored by `hlib.UIACTION_WARP_WINDOWS`).
The spawncontrol form takes one optional arg, `slow=` (below); a Timeline-only arg on it is REJECTED `warp-arg-unsupported`, and so is `slow=` on the timeline form. First consumer: `RSC-1-real-spawn-control-warp`.

**When it is pressed (2026-12-31).** The `spawncontrol` form presses right after the next physics step
and answers in the `Update` after it, because a player's click comes there too: Unity hands a window its
events after the frame's physics steps and before any `Update`, so the clock is a step ahead of the orbits
stock measured. Pressed in the seam's own `Update`, the two agree, and a jump that mixed them read right in
every lane while it was 43 m off in the owner's game (todo WARP-TO-REAL-ONE-STEP-OFF). With no physics step
within the verb's budget (a paused game) the answer is `ERROR ui-action-not-settled`. The `timeline` form and
`RealSpawn` still press in `Update`.

**`slow=<ms>`, 40 to 250 (2026-12-31).** The game runs at a low frame rate for 5 s, every frame held for that
long (so the window's scans run at it too), and the press comes in a frame of several physics steps, after all
of them: stock's `TimingManager` stage `ObscenelyEarly`, the first `Update` of the frame, before
`VesselPrecalculate` measures the ships again. The most physics time of one frame is 0.12 s meanwhile, the upper
end of stock's own setting, so 100 ms gives about 5 steps and 250 ms 6. A bad value is REJECTED
`warp-slow-arg-invalid`. Line: `uiaction warp slow=<n>ms frames=<n> physicsStepsInFrame=<n> pressUT= lastUpdateUT=`.
Pure half `TestCommandUiWarpSlow`; first consumer `RSC-10-three-warps-in-a-row`.

**`op=warp window=timeline` - the Timeline "Warp to time" button (2026-11-20).** `UiAction op=warp
window=timeline year=<n> day=<n> hour=<n> minute=<n> confirm=warp|cancel` commits the four warp
boxes through their own parse (`WarpToTimeMath.TryParseField`, same floors), resolves the button
state through the draw's own resolver (`TimelineWindowUI.ResolveWarpToTimeButtonState`), refuses a
greyed button (`warp-button-disabled` with its disabled-hover text), and otherwise runs the drawn
button's own click body (`ExecuteWarpToTimeClick` -> `WarpToTimeController.RequestWarp`). That click
spawns the `ParsekWarpToTimeConfirm` dialog synchronously; the op presses the button `confirm=` names
through its own `OptionSelected` (callback plus dismiss-on-select). All five args are REQUIRED
(`warp-date-arg-missing` / `-invalid`, `warp-confirm-arg-missing` / `-invalid`). Still one-phase: the
pure verdict `TestCommandUiWarpTime.DecideConfirmOutcome` reads what the confirm left behind
synchronously and answers ERROR `warp-rewind-not-launched` (a Space Center backward warp left no
pending forward warp), `warp-forward-not-applied` (the clock missed the target) or
`warp-not-deferred` (in flight, no deferred Space Center warp); `warp-confirm-not-shown` /
`warp-confirm-button-missing` name a missing dialog or button. A rewind's Space Center load then
holds the NEXT step at the safe point. The OK payload echoes the date, `targetUT`, `plan`
(forward / rewind), `rewindKind` (none / launch / career-start), the confirm and the standing
`pending` / `deferredKsc` requests. This confirm MUTATES the save, which `op=dismiss` deliberately
never presses; this op exists to press it. Mirrors: `hlib.UIWARP_DATE_KEYS` / `UIWARP_CONFIRM_*`
(`GuiCensusSeamVerbTests`). First consumers: `WTT-1-timeline-warp-across-committed-rows`,
`WTT-2-timeline-warp-to-career-start`.

**`op=trim` - the Route Trim window (2026-12-12, todo ROUTE-LOOP-TRIM).** `UiAction op=trim
window=routetrim` is one-phase and has three forms. No argument READS the open window: `mode`,
`target`, `rows`, the `ticks` token (one `1` / `0` per row), the `tickable` token, whether the
confirm button is enabled (`confirm=`), `open=`, the choice it would apply (`choice=[...]`), the
title and the summary, result and warning lines. `trimRow=N trimTick=true|false` ticks or clears
one section through the row's own click body (`RouteTrimWindowUI.ClickRow`, which normalizes the
ticks the way a click does; a malformed row is `trim-row-invalid`, a row past the table
`row-out-of-range`, a greyed one `row-not-tickable`). `trimPress=apply|
createpaused|createactivate|cancel` presses one button through `RouteTrimWindowUI.Press`, the
drawn buttons' body: a greyed confirm is `press-greyed`, a button of the other mode
`press-wrong-mode`. `trimRow` without `trimTick` is `trim-tick-arg-missing`, a tick together with
a press `trim-arg-conflict`, and every form needs an open window (`routetrim-not-open`). The
payload is read before a press closes the window, so it names the form pressed. Mirrors:
`hlib.UIROUTETRIM_*` (`GuiCensusSeamVerbTests`). The `Create Supply Route?` confirm and its
`op=raise popup=createroute` row left in the same change: the Create form replaced it. First
consumer: `GUI-26-census-createroute-and-running-batch` (read, photograph, cancel).

**`op=setup` - the multiplayer setup pages (2026-12-23, multiplayer T-43).** The Start New window, the
Create, Join and Continue pages and the two pages of the Settings section are stock popups. This op
drives the one that stands through its own controls and says all it shows. It is the one `UiAction` op
that is dispatched at the MAIN MENU with no game loaded, and it needs no Parsek window
(`TestCommandUiSetup.NeedsNoGame`). A page is found by its name, a control by its text (the whole of it,
or a part that fits only one control), or as `#<n>`, the n-th of its kind on the page.

| `setupAct=` | reads | does |
|---|---|---|
| `open` | `setupFrom=startNew\|settingsFolder\|settingsPlayer\|settingsSync` | presses Start New once Parsek has the button and the menu answers, or a button of the Settings section (greyed there: `setup-greyed`; `settingsSync` also while the window has no need to show Sync now) |
| `read` | | nothing |
| `type` | `setupLabel=` `setupText=` | writes into the field of the row with this label |
| `pick` | `setupLabel=` | turns a switch, a suit or a save on; `#3` is the third one of the page (a suit has stock's name, in stock's language) |
| `press` | `setupLabel=` | presses a button; `Cancel` is stock's in every language |
| `escape` | | closes the window as stock answers the key |

`setupThen=` is optional on each act: the page the step must end on, a name of `RaceSetupPage`,
`Move` (the question before a game goes to another folder), `StockNewGame` (stock's own window), `Closed` (none), or
`Game`: no page, and the Space Center of a running race has settled. `Game` is waited for up to 240 s,
so the step carries `budget = 300` (hlib refuses less).

Two-phase: read 5 frames after the act, later while the search for saves runs (60 s). Each step checks
the lock as well: ours is held exactly while one of our pages stands, stock's `newGameDialog` while
stock's window does, and with no page neither is, and Start New answers. The payload and the line
`uiaction setup ok act= on=[] then= page= lock= stockLock= live=[] greyed=[] picked=[] offered=[]
fields=[] says=[] frames=` list the buttons, choices, fields and texts of the page, items split by
`|`, lines of one text by ` / `. No path is repeated: a field with one shows `(path)`.

REJECTED (nothing was done): `setup-act-arg-invalid`, `setup-from-arg-invalid`,
`setup-then-arg-invalid`, `setup-arg-missing <key>`, `setup-arg-unused <key>`, `setup-wrong-scene`,
`setup-no-race`, `setup-no-page`, `setup-not-found`, `setup-ambiguous`, `setup-greyed` (it is there and
a player could not use it), `setup-page-differs` (an `open` over a page that stands). ERROR (done, and
the page did not follow): `setup-page-differs`, `setup-two-windows`, `setup-lock-left`,
`setup-lock-missing`, `setup-menu-dead`, `setup-timeout`. Mirrors: `hlib.UISETUP_*`
(`GuiCensusSeamVerbTests`). A lane may type no folder but `${raceShared}`. First consumer:
RACE-19-setup-screens.

**First consumers.** `GUI-1-census-ksc` (nine KSC windows, 22 captures across Advanced and
Basic) and `GUI-2-census-flight` (the flight-only windows plus the flight form of the main
window). Both on an OPERATOR-LOCAL fixture, both never flown; see
`harness/fixtures/local-saves/README.md` for why a census host cannot be committed.

#### DumpGuiTree (additive; one IMGUI control tree beside the PNG)

`DumpGuiTree label=<filename-safe name>`. Precondition `AnyScene`, `CaptureScreenshot`'s
row and for a slightly different reason: the recorder intercepts the PROCESS's IMGUI
funnels rather than Parsek's, so a dump is meaningful wherever anything draws, and the
safe-point gate already excludes LOADING, a transition and the settle window - which is
when nothing worth recording is on screen. Deliberately NOT `RequiresGameLoaded` like its
census partner `UiAction`: that verb drives PARSEK's windows and needs a save behind them.
Rides the 60 s DEFAULT budget and is absent from `DEFERRED_SEAM_VERBS`, the
`CaptureScreenshot` shape.

**What it is for.** `CaptureScreenshot` gave a GUI review pixels; this gives it structure,
and the two are driven as a PAIR under one label so a reviewer can read the tree beside the
image. The recorder's own design doc (`design-gui-tree-dump.md`) owns the mechanism - 17
opt-in Harmony interceptions of UnityEngine IMGUI funnels, applied at arm and removed when
the capture flushes, so a disarmed recorder costs the process nothing.

**The `label` rule is `CaptureScreenshot`'s, by delegation rather than by copy.**
`TestCommandDumpGuiTree.IsValidLabel` CALLS the capture verb's predicate and re-exports its
two reject tokens (`label-arg-missing`, `label-arg-invalid`). A census pairs one dump with
one PNG under one label, so a label one verb accepted and the other refused would leave a
PNG with no tree beside it. The rule is also strictly TIGHTER than the recorder's own
`SanitizeLabel` AT BOTH ENDS - it requires an alphanumeric first character and refuses a
trailing `.` or `_`, which is exactly what `SanitizeLabel`'s closing `.Trim('.', '_')`
removes - so an accepted label survives sanitisation unchanged and the path the payload
reports is the path the recorder writes. Pinned in the mirror direction by two unit cells
rather than argued in a comment: an accepted label is unchanged by the sanitiser, and a
label the sanitiser WOULD change is refused by both verbs.

**No pre-delete, and no two-sample size rule** - the two places this verb deliberately
differs from its sibling. `CaptureScreenshot` needs both because UNITY writes its PNG
asynchronously into the path the poll reads: a stale file would settle immediately, and a
first sighting can be half a file. Here the completion signal is the recorder's own
`LastCaptureWritten` + `LastWrittenPath` pair, which the arm clears before anything else
(so a stale file cannot satisfy it), and the writer is Parsek's own `FlushCapture`, whose
`File.WriteAllText` has RETURNED before the flag is set (so the file cannot be partial).

**The poll's first rule is that a FAULT beats a written dump.** `GuiTreeRecorder.Fault`
clears `ArmedFlag` but leaves an OPEN capture for the pump to flush, so a faulted arm can
leave a real file on disk describing a frame the recorder stopped following. The file is
left in place - it is evidence about the fault - but the verdict refuses to call it a
product, because a partial control tree in a census folder reads as a Parsek UI defect
rather than as a recorder fault. `Settled` is then decided BEFORE the budget, the
`CaptureScreenshot.DecidePoll` rule.

**Terminals.** `REJECTED`: `label-arg-missing`, `label-arg-invalid` (the same two tokens
the capture verb emits, deliberately). `ERROR`: `gui-tree-arm-refused reason=<why>` (the
recorder refused to arm and named why - today the only reason is `inside-gui-pass`. ERROR
rather than REJECTED because the seam pump runs in `Update`, which Unity runs BEFORE the
frame's `OnGUI`, so the refusal is unreachable by construction: if it fires, the dispatch
moved), `gui-tree-timeout` (NO dump - either the recorder gave itself up on its own
900-frame `armed-no-repaint` bound because nothing drew IMGUI through a patched funnel, or
the verb's budget expired first; ONE token because the actionable fact is identical and the
log line carries `gaveUp=` plus the recorder's own reason), and `gui-tree-faulted` (a patch
body threw during the captured frame, or applying the patches threw).

**`OK` payload: `label`, `path`, `bytes`, `windows`, `nodes`, `patched`, `hits`.** The last
four are the capture's own reading, on the WIRE rather than only in the file because a spec
can only regex what reaches the response line and the log, and they answer three different
failures: `windows` / `nodes` say the capture has CONTENT (a dump of an empty frame is a
valid file and a useless product), `patched=<ok>/<of>` says the interceptions were
INSTALLED (the recorder's arm-time `Harmony.GetPatchInfo` reading, owner-scoped to its own
Harmony id - a flush-time reading would report false for everything, because the capture
removes its own patches), and `hits` says they FIRED (the sum of the per-funnel body-run
counters; a funnel Mono inlined reads `patched: true, hits: 0`). `patched` is one token
rather than two because the reading only means anything as a pair - which is what lets a
census lane pin `patched=17/17` as a literal while leaving `hits` to a reader, since a hit
count is a property of whatever the frame happened to contain.

**Pure decision.** `TestCommandDumpGuiTree` (`IsValidLabel`, `TryParseLabel`, `DecidePoll`,
`RelativePathFor`, `FormatPatched`, `BuildPayload`), xUnit-covered in
`TestCommandDumpGuiTreeTests.cs`. The partial `ParsekTestCommandAddon.DumpGuiTree.cs` owns
the arm, the recorder polls and the `FileInfo` stat, and nothing else. Three per-arm
readings were added to the recorder for it - `LastArmRefusalReason`, `LastDisarmReason`,
`FaultsSinceArm` - because the recorder previously reported all three only to the log,
which is enough for a person and not for a verb whose terminal a spec reads.

**Tail / post-mission roles.** `inert` and `recording`, `CaptureScreenshot`'s pair exactly:
it writes ONE file under the KSP root and touches no vessel, no save, no career and no
Parsek persisted state. The Harmony interceptions are the one thing that could argue
otherwise and they do not - applied at arm, removed at flush, observation-only, and none of
them on a Parsek method at all. Mirrored in the C# `NonMutatingVerbs` set, which a harness
cell reads out of the source.

**First consumers.** `GUI-1-census-ksc` (22 dumps, one after every capture) and
`GUI-2-census-flight` (3). Both pin `patched=17/17` on every dump's OK line, which is what
makes the census's first flight a MEASUREMENT of the interception layer rather than only a
picture gallery.

## Behavior

#### StockScreen (additive; the stock KSP screens Parsek annotates)

**Why.** The stock-screen annotation program (docs/dev/research/stock-ui-reservation-overlays-2026-09-25.md)
greys stock controls and appends Parsek's reason to stock tooltips, reason fields and row
labels. Those are uGUI surfaces behind stock buildings: no `UiAction` op reaches them
(`UiAction` drives Parsek's IMGUI windows and is refused `ui-host-unavailable` in the
editor), and the GuiTree recorder cannot see them. This verb is the census route onto them.

**Grammar.** `cmd=StockScreen screen=<s> act=<a> [item=<id>] [part=<name>] [pane=<tab>]`.

| screen | acts | item / part / pane | entry point |
|---|---|---|---|
| `rnd` | open, close, select, hover | select `item=<techId>`; hover `item=<techId>` (node tooltip) or `part=<name>` (the selected node's part list) | `RnDBuilding.EnterBuilding`; select runs the node's own click body (`RDNode.NodeInput`) |
| `astronaut` | open, close, hover | hover `item=<kerbal>` | `AstronautComplexFacility.EnterBuilding` at the KSC; in the VAB the crew panel's own `CrewAssignmentDialog.ButtonAstronautComplex` |
| `missioncontrol` | open, close, select | open `[pane=]`; select `item=<contract guid> [pane=]` | `MissionControlBuilding.EnterBuilding`; `SetDisplayMode*`; the row's own radio button |
| `administration` | open, close, select | select `item=<strategy config name>` | `AdministrationFacility.EnterBuilding`; the strategy row's own radio button |
| `facilitymenu` | open, close, hover | open `item=<facility id>`; hover = the Upgrade button, or `item=repair` the Repair button (shown only while a building of the facility is down; refused `stockscreen-item-not-found control=Repair (not shown)` otherwise) | the building's own `OnRightClick`; close `KSCFacilityContextMenu.Dismiss(None)` |
| `launchsite` | open, close, select, hover | select `item=<craft name>`; hover `item=<kerbal>` | the VAB launch site's `EnterBuilding` (the craft picker); select runs `VesselSpawnDialog.SelectVesselDataItem`; close is the dialog's own Close button |
| `editor` | open, close, hover | open `item=<craft name>` (the save's `Ships/VAB`); hover `part=<name>` | open saves `persistent` then `EditorDriver.StartAndLoadVessel` (the VAB building's own sequence); close runs `EditorLogic.onExitConfirm` |
| `crewdialog` | open, hover | hover `item=<kerbal>` | `EditorLogic.SelectPanelCrew` |

**Precondition.** `RequiresGameLoaded` (the `UiAction` row). The scene each call needs is
the verb's own typed REJECTED `stockscreen-wrong-scene`: the Space Center for every screen
but these - `astronaut` in both scenes, `crewdialog` and the editor's hover / close in the
editor. The mode gate is per screen (2026-09-28, so the Science and Sandbox census
passes can photograph what those modes can open): `missioncontrol` and `administration` are
Career-only, `rnd` needs Career or Science, every other screen opens in any mode
(`TestCommandStockScreen.IsAvailableInMode`); a refused mode is `stockscreen-career-only`.

**Phases.** TWO-PHASE on the 60 s default budget (NOT a `DEFERRED_SEAM_VERB`). Each call
arms the screen's own readiness signal (the screen's singleton exists and its rows are
built, the selected row is the named one, stock's current tooltip is the named control, the
scene is EDITOR with the craft loaded) and completes once it holds AND three frames have
drawn, so a following `CaptureScreenshot` sees the rows stock builds after the spawn event.

**Hover.** Stock tooltips follow the EventSystem, which reads `Input.mousePosition`, and that
tracks the OS cursor. So a hover moves the REAL cursor onto the control's rect centre
(writing the machine-wide operator Info line `op=pointer` writes) and, once a frame has
passed, spawns the control's own tooltip controller through `UIMasterController.SpawnTooltip`
when the pointer alone did not; the OK payload's `tooltip=<type>/<pointer|direct>/<move>`
says which. Every NON-hover call first despawns stock's current tooltip and parks a cursor
its own hover moved, so a capture after an open or a select shows the screen and not the
previous hover.

**Nothing is pressed.** No accept, decline, cancel, hire, dismiss, research, purchase,
upgrade or strategy button is invoked, and no career state changes.

**Records at capture time.** `CaptureScreenshot` logs, beside its `capturescreenshot ok
label=` line, the decision records of every stock screen open in that frame
(`TestCommands/StockScreenRecords.cs`): `[StockUiOverlay] record label=<l> screen=<S>
tab=<T> items=N marked=M blocked=B` per screen and tab, then one
`record label=<l> screen= tab= item=<id> kind= marked= blocked= why="..."` per marked or
blocked item, or `record label=<l> screens=none`; then one `control label=<l> screen=<S>
name=<control> state=<UIStateButton state> interactable=<b> visible=<b>` per stock control
those decisions act on (R&D's action button, Mission Control's Accept / Decline / Cancel,
Administration's Accept / Cancel, a facility menu's Upgrade, the part tooltip's purchase
buttons, every Astronaut Complex and crew-panel row button), so a button that LOOKS enabled
can be told apart from one that IS. Each record is read from the decision the screen
itself draws from (the R&D / Astronaut Complex snapshot, `MissionControlStockUi.DecideNow`,
the strategy gate, `StockUiCrewDialogDecoration.DescribeCurrent`, `ForFacilityMenu`,
`StockUiPartPurchase.DecideLive`), never from the drawn text.

**Refusals.** `stockscreen-screen-arg-missing|invalid`, `-act-arg-missing|invalid`,
`-act-unsupported`, `-item-arg-missing`, `-pane-arg-invalid`, `-pane-not-for-screen`,
`-part-not-for-screen`, `-item-not-found` (arg-class) and `-wrong-scene`, `-not-open`,
`-already-open`, `-entry-not-found`, `-no-tooltip`, `-career-only` (gate-class) are
REJECTED; `-open-failed` and `-not-settled` are ERROR. hlib mirrors the vocabularies
(`STOCKSCREEN_*`, pinned by `StockScreenSourceSyncTests`) and `validate_stock_screen_step`
catches a missing or mis-scoped arg pre-launch.

#### GoToEditor / LaunchFromEditor (additive; the editor scene route)

**Why.** `DecideLoadRoute` reaches FLIGHT, SPACECENTER and TRACKSTATION only, so no run could
stand in the VAB or SPH or launch from there: the Space Center -> editor -> launch
transition a player makes most often had never run under the harness (D14 `scene-editor`).
`StockScreen screen=editor` also reaches the VAB, but it is a CAREER-only census verb and
skips the building click. These two are the mode-agnostic player route. They are NOT a
generic `LoadScene` (the `ExitToSpaceCenter` argument): each drives one stock click and
refuses up front the modals that click can raise.

**Grammar.**
`cmd=GoToEditor facility=<VAB|SPH> [craft=<name>]` and `cmd=LaunchFromEditor [site=<name>]`.

| verb | scene | stock entry point |
|---|---|---|
| `GoToEditor` | SPACECENTER | the building's own `SpaceCenterBuilding.OnLeftClick` (damage check, `EnterBuilding` -> `OnClicked`, which saves `persistent` and calls `EditorDriver.StartEditor`); then, with `craft=`, the craft browser's Normal load `EditorLogic.LoadShipFromFile` once the editor is up |
| `LaunchFromEditor` | EDITOR | the Launch button's handler `EditorLogic.launchVessel()` (`launchBtn.onClick`), or the launch-site picker's `launchVessel(siteName)` with `site=`; stock runs its pre-flight checks and `FlightDriver.StartWithNewLaunch` |

`craft=` is a bare file stem, looked up the way the load dialog lists it: the save's
`Ships/<facility>`, the save's other folder, then the stock `Ships/<facility>` and other
folder under the KSP root (the Stock tab). A VAB craft loads into the SPH as it does from
the dialog's VAB tab.

**Precondition.** `RequiresGameLoaded`; the scene is the verb's own typed REJECTED
(`goeditor-wrong-scene` / `launchfromeditor-wrong-scene`), the `StockScreen` shape.

**Guards (typed REJECTED before anything is clicked).** GoToEditor: the facility closed by
the game parameters (`CanGoInVAB` / `CanGoInSPH`, the "FacilityLocked" popup), a closed
building, or damage >= 70% (OnLeftClick opens the repair menu instead) ->
`goeditor-facility-closed`. LaunchFromEditor, in the order a player meets them: no ship
(`-no-ship`), the `EDITOR_LAUNCH` lock held (the button is greyed; `-launch-locked`), a site
`EditorDriver.ValidLaunchSite` rejects (`-site-invalid`), and vessels standing on the site
(`-site-obstructed`, read with stock's own `ShipConstruction.FindVesselsLandedAt`, the
predicate `LaunchSiteClear.Test` uses). The obstruction guard matters on every recorded
fixture: launch-clamp debris stands on the LaunchPad, and stock's dialog would RECOVER it.

**The launch-lock wait.** Stock holds `EDITOR_LAUNCH` for short stretches the seam cannot
foresee (the 2026-10-09 nightly refused RR-1 and SE-1 `-launch-locked` 105-120 ms after
`goeditor complete`, with no Parsek lock up; the holder was not logged, so the cause is
unproven). So when that lock is the ONLY blocker (the same gate with the lock released
would proceed: `LaunchLockIsOnlyBlocker`), LaunchFromEditor goes two-phase WITHOUT pressing
Launch and re-samples the whole gate every frame for up to `LaunchLockWaitSeconds` (10 s,
inside the 180 s budget): the frame the lock clears it presses Launch and logs one Info
`launchfromeditor lock-wait cleared waited=<s> frames=<n>`; another blocker appearing, or the
window ending, ends the step `REJECTED` with that gate's reason (nothing was clicked). The
pure decision is `DecideLaunchLockWait(gate, lockIsOnlyBlocker, waited, max)`. A lock in
front of another blocker still refuses `-launch-locked` at once (the gate order is
unchanged). Every `-launch-locked` refusal appends `lockHolders=<id>:0x<mask>,...` (the
`InputLockManager.lockStack` entries whose mask covers `ControlTypes.EDITOR_LAUNCH =
0x1000000000`, sorted, at most 8, `lockHolders=-` when none) and, after a wait, `waited=`.
The first holder a refusal named (the 2026-10-09 re-flights) was not transient at all:
`TutorialScenarioWindow`, the pointer lock (`DialogMouseEnterControlLock`, mask
`ControlTypes.TUTORIALWINDOW`, which covers `EDITOR_LAUNCH`) stock's tutorial window holds
while the OS cursor rests over it. A save whose `ScenarioNewGameIntro` reads
`editorComplete = False` (`kerbin-splashdown-recorded`) opens the new-game intro window in the
editor, so whether the lock holds depends on where the cursor happens to be. While the lock
wait runs and that pointer lock is the SOLE `EDITOR_LAUNCH` holder
(`LockHeldOnlyByTutorialWindow`), the verb presses the intro page's own button once
(`ShouldPressEditorIntro`; the button whose callback `ScenarioNewGameIntro` built, found the
way the Tracking Station recover verb finds the `intro_TS` one). Its callback sets
`editorComplete`, closes the window (removing the lock) and saves persistent, what a
player's click does; the verb logs `launchfromeditor dismiss intro` and the wait then
proceeds. Any other holder, or no intro window, leaves the wait to refuse as before.

**Phases.** Both TWO-PHASE, in the `ExitToSpaceCenter` budget class (a scene change that
parses no save off disk), so neither is a `DEFERRED_SEAM_VERB`: GoToEditor 120 s,
LaunchFromEditor 180 s (the FLIGHT bootstrap of a new vessel). GoToEditor completes when
the scene is EDITOR with a started `EditorLogic`, no side panel sliding and (with `craft=`)
the craft on the stage by the name in its header, three frames after the last phase began;
the load is issued ONCE, after the editor is up. LaunchFromEditor completes on FLIGHT with a
loaded game, the launched vessel active AND the new scene's ParsekFlight past
`onFlightReady` (`TestCommandLoadGame.IsFlightReadyForThisLoad` against the instance live
when Launch was pressed). Stock's `FlightDriver.PostInit` debits the career rollout
(`OnVesselRollout` -> `Funding.AddFunds(-cost, VesselRollout)`) and then fires
`onFlightReady`, ~15 frames after the vessel is active, so a step issued on the completion
always sees a paid-for launch whose flight-ready reset has run; a wait of one frame or more
prints `launchfromeditor flight-ready wait: waited frames=N seconds=S ...` before the
complete line (HC-2-ROLLOUT-CHARGE-NOT-RECORDED). MAINMENU is the fast failure of both.

**Payloads.** GoToEditor `scene facility craft parts ship`; LaunchFromEditor `scene vessel
pid site situation`. Log lines `goeditor start|loading|complete ...` and `launchfromeditor
start|complete ...` (both world-mutating, both `recording` post-mission role).

**Refusals.** Arg-class: `goeditor-facility-arg-missing|invalid`, `-craft-arg-invalid`,
`-craft-not-found`, `launchfromeditor-site-invalid`. Gate-class: the wrong-scene pair,
`goeditor-building-not-found`, `-facility-closed`, `launchfromeditor-no-ship`,
`-launch-locked`, `-site-obstructed`. ERROR (post-click, unmapped): `-returned-to-menu` and
`-not-settled` for each verb. hlib mirrors the tokens (`EDITORROUTE_*`, pinned by
`EditorRouteSourceSyncTests`); `validate_go_to_editor_step` checks `facility=` and `craft=`
pre-launch (the `facility` arg name is KscAction's `VERB_SCOPED_CLOSED_ARGS` row, so the
spelling check lives in the validator). First consumer: `SE-1-editor-round-trip`.
#### EvaGroundScience (additive; EVA ground-science place and pick-up)

**Why.** The recorder's two inventory part-event families (`InventoryPartPlaced` /
`InventoryPartRemoved`) hook only `GameEvents.onGroundSciencePartDeployed` / `Removed`, and
kRPC 0.5.4 has no inventory or construction API, so nothing unattended could reach them.
The verb drives the stock player actions that make stock fire those events. It fires no
GameEvent itself.

**Grammar.** `cmd=EvaGroundScience action=<place|pickup|take> part=<name> [faceAway=true]` (place also
takes `[holdSeconds=<0..20>] [then=<place|hold>]`), or
`cmd=EvaGroundScience action=step anchor=<vessel pid> distance=<metres> [bearing=<degrees>]` (no `part`).
`cmd=EvaGroundScience action=attach part=<name> target=<part name> node=<attach node id> [heldNode=<attach node id>]`, or
`cmd=EvaGroundScience action=detach target=<part name> [then=<stow|drop>]` (no `part`), or
`cmd=EvaGroundScience action=swap part=<name> target=<part name>`.
`part` is the cfg part name (underscores become the runtime dots).

**Place** (decompiled KSP 1.12.5). The inventory PAW slot icon calls
`UIPartActionInventory.StartPartPlacement`, which calls the public
`ModuleInventoryPart.DeployInventoryItem(slot)`; that builds the placement preview straight
ahead of the kerbal. `ModuleInventoryPart.OnUpdate` then places the part only when
`GameSettings.EVA_Jump.GetKeyDown()` reads true and the preview is on terrain, inside the
ground-offset cap and collision-free. The verb (1) waits for stock's own `AbleToPlaceParts`
(EVA, landed, active, no preview up), a standing kerbal and the inventory UI controller;
(2) with `faceAway=true`, turns the kerbal about its up axis away from the nearest other
loaded vessel (a kerbal off a ladder faces the hull, and the preview would land on it);
(3) opens the kerbal's part window when its inventory control is not built, as a
right-click does - stock's placement cooldown calls `grid.pawInventory.ResetPlacePartIcons`
about a second after the placement with no null check; (4) calls `DeployInventoryItem`;
(5) once the preview is built and placeable, presses the EVA jump key for exactly ONE frame
through a Harmony prefix on `KeyBinding.GetKeyDown` scoped to the `EVA_Jump` instance,
which honours the binding's input lock and is installed only for the press (never a
`[HarmonyPatch]` class, so it is absent from every other run); up to five presses 10 frames
apart. With `holdSeconds=<s>` (place only; invariant seconds, 0 to 20, else refused
`hold-seconds-invalid`) the first press waits until the preview has been up that long in
real time, so the kerbal visibly holds the part (the held-part lane check, EVA-5). With `then=hold`
(place only; the default is `place`, anything else is refused `place-then-unknown`) the verb never
presses the key: it answers OK once the preview is built and placeable and the hold is over, and
leaves the placement open with the part in the kerbal's hand, logging `evagroundscience place held
part=.. slot=.. heldSeconds=.. inventory=..` (payload `partPid` is the preview's, `vesselPid` and
`presses` are 0). Stock keeps the part in its inventory slot until the confirm, so a save written
then holds it in the inventory and no open placement (lane EVA-26, F5 with a part in the hand). A
construction-mode hold has no such option: stock's own F5 puts that part back first
(`onGameAboutToQuicksave`), which the seam's `SaveGame` does not fire. Without `then=hold` stock runs `DeployGroundPart` -> `HighLogic.CurrentGame.AddVessel`, and the new
vessel's `ModuleGroundSciencePart.OnStart` fires `onGroundSciencePartDeployed` (not for a
Central Station). OK once the preview is gone, the slot is empty and the new vessel is
loaded, held 30 frames; payload `action part partPid vesselPid slot presses distance`.

**Pick up.** The nearest loaded ground part named `part` within its `RetrievePart` event's
`unfocusedRange` (4 m), with a free kerbal inventory slot (stock's own conditions for
showing the button), gets its `RetrievePart` KSPEvent invoked through its `BaseEvent`, as
the PAW button does. Stock fires `onGroundSciencePartRemoved` inside it (and again from
`OnRetractCompleted`), then kills the ground vessel. OK once the vessel is gone and the
inventory holds the part again, held 30 frames.

**Take** (added 2026-09-28 for the ground-science cluster lanes EVA-8 / EVA-9 / EVA-10). A
stock kerbal carries 2 slots / 40 L / 0.065 t and every Breaking Ground part is 25-35 L, so a
cluster rides in a container and the kerbal takes each part out before placing it. The verb
moves the part named `part` from the NEAREST loaded non-EVA vessel's `ModuleInventoryPart`
slot holding it (lowest slot on a tie) into the kerbal's first empty slot, through the two
calls stock's `UIPartActionInventorySlot` makes at the ends of that drag: `ClearPartAtSlot` on
the source, then `StoreCargoPartAtSlot` on the kerbal with the source's own stored
`ProtoPartSnapshot` (so the part keeps its identity; a refused store puts it back). Gated by
stock's own limits: the container part (measured to the nearest point of its colliders) must
be within `GameSettings.EVA_INVENTORY_RANGE` (5 m in `settings.cfg`), and the kerbal needs a
free slot and `HasCapacity` for the part's prefab. Logs `evagroundscience take start ...
source=<vessel> sourcePart=<part> sourceSlot=<i> sourceInventory=<slots> kerbalSlot=<j>
inventory=<slots> distance=<m> range=<m>` and, once the kerbal holds the part and the source
slot is empty for 30 frames, `evagroundscience take complete ... inventory=<slots>
sourceInventory=<slots>`; payload `action=take part partPid vesselPid=<source vessel> slot
presses=0 distance`. The seam fires no GameEvent; stock's own `ClearPartAtSlot` /
`StoreCargoPartAtSlot` fire `onModuleInventorySlotChanged`, which the recorder reads only when
the source is a vessel outside the recorded tree (a foreign cargo partner, flight recorder
design 4.12). Optional `from=<kerbal name>` (added 2026-10-23 for EVA-12) makes another kerbal
on EVA the ONLY source: his own personal inventory, matched by exact crew name, the inventory
window a player opens on a second kerbal standing next to him; a miss refuses
`not-stored-nearby ... from=<name>`. Pure half `TestCommandEvaGroundScience.ChooseTakeSource` /
`IsTakeSourceVessel` / `DecideTakeCompletion`.

**Step** (added 2026-09-29 for EVA-10; `bearing=` added the same day for the spread-out
cluster layouts of EVA-8 / EVA-9 / EVA-10). A kerbal off a Mun lander's ladder stands ON the
lander, where every placement preview hits its hull (EVA-10's first flights: `placement-timeout
... reTurns=8`), and a cluster built from a container needs the kerbal to walk between the
container and each part's own spot. The verb sets the EVA kerbal down on the terrain at
`distance` metres (horizontal, `(0, 100]`, InvariantCulture) from the loaded anchor vessel's
origin. With `bearing=<degrees>` (unsigned InvariantCulture, `[0, 360)`, 0 north, 90 east) the
spot is that compass bearing from the anchor on the body's latitude / longitude grid
(`OffsetLatLonAlongBearing`, the local tangent-plane offset), so a lane's layout does not depend
on which way the anchor or the kerbal faces; without it he moves straight out along his own
horizontal bearing from the anchor (an anchor-local east/north basis; no bearing falls back to
the anchor's right axis). The move (logged `method=anchor-release+rb-pose`) first releases
KerbalEVA's ground anchor, then sets `framesToSkip` (5) on every part's `CollisionEnhancer`,
then `IgnoreGForces(240)`, `SetPosition` at the PQS `TerrainAltitude` + 0.5 m,
`SetWorldVelocity(zero)`, and writes every rigidbody's pose to its transform with velocities
zeroed; gravity settles him. THE ANCHOR (decompiled KSP 1.12.5 `KerbalEVA.AnchorUpdate`, run
from `LateUpdate`): a kerbal landed, slower than ~0.3 m/s and in an idle ground state
(`st_idle_gr` / `st_idle_b_gr`, construction, weld) for 0.5 s (`kerbalAnchorTimeThreshold`)
gets a `FixedJoint` with no connected body - a joint to the world at his pose - via the private
`AddRBAnchor`; the private `RemoveRBAnchor` destroys it and resets the counter. A transform
teleport of an anchored kerbal is pulled straight back by that joint (EVA-8
`2026-09-29_1711_a2`: the first step, taken seconds after the ladder release, landed; every later
step left him at the same 13.04 m for all three moves). The seam calls `RemoveRBAnchor` by
reflection (`wasAnchored=` / `anchorReleased=` on the move line); stock re-anchors him at the
new spot once he stands idle there. THE SET-DOWN HEIGHT puts his feet on the GROUND COLLIDER,
not on the analytic PQS height (EVA-9 `2026-09-29_1931`: set 0.53 m over PQS 151.36 he ended
half inside the ground; 1.93 m over PQS 150.42 elsewhere he fell and stumbled): a ray cast down
onto layer 15 (the terrain collider the placement preview hits) at the target gives the ground,
and the origin goes the kerbal's measured feet depth (origin to his lowest collider point,
measured before the move) + 0.05 m above it (`StepSetDownAltitude`; a missed ray falls back to
the PQS height, an unbelievable depth to a 0.5 m lift). CRASH GUARD: stock destroys a vessel that
is not landed once its `altitude` reads below its cached `terrainAltitude` ("crashed through
terrain"; EVA-8 `2026-09-29_1729`), so the origin is never set below the target's PQS height or
the cached value + 0.05 m. The move line carries `terrain= setDownAlt= groundAlt= feetDepth=
groundSource= crashGuard=`. Completion also requires his feet within 0.25 m of the ground
collider under him (a landed kerbal outside that is moved again), logged once as
`evagroundscience step ground kerbal=<name> feetClearance=<m> originClearance=<m>
tolerance=0.25 groundSource=<raycast|pqs> ok=<bool>`. A set-down that drops him more
than ~0.6 m lands faster than `stumbleThreshold` (3.5 m/s) and ragdolls him, and decompiled
`KerbalEVA.CanRecover` lets the ACTIVE kerbal up only on a movement input (`tgtRpos != 0`), so
he would lie there for good (EVA-8 `2026-09-29_1759`: the Go-ob place waited 120 s on
`standing=false`). Completion therefore requires him STANDING (landed and not ragdolled); a
ragdolled kerbal lying landed, slower than 0.6 m/s, for 0.5 s is got up by stock's own
`On_recover_start` FSM event, the transition that input triggers (`ShouldRecoverFromRagdoll`, at
most 3, logged `evagroundscience step ragdoll-recover ...`); a step that starts on a ragdolled
kerbal defers the move until he is up (`step deferred ... reason=ragdolled`), since moving one of
his jointed bodies tore him apart and killed him (`_1807_a2`). The collision skip is load-bearing too: every
`FixedUpdate` in which a part moved more than 0.1 m, `CollisionEnhancer` (stock, and the
KSPCommunityFixes `CollisionEnhancerFastUpdate` override the harness instance runs, which logs
`[Collision Enhancer] TRANSLATE_BACK on "kerbalEVA"`) linecasts old -> new position against the
terrain layer and puts the part back at the hit point; a kerbal standing on the ground starts
that segment at the terrain, so without the skip every step from a standing kerbal was put
straight back (EVA-8 `2026-09-29_1618`: all seven steps stuck at 9.79 m, `step-timeout`). A
skipped frame only re-reads `lastPos`, and both implementations honour `framesToSkip` before
the linecast. Completion is measured against the TARGET SPOT (horizontal distance within 1.5 m,
landed, held 30 frames), not the distance from the anchor; a kerbal still more than 1.5 m off
it 20 frames after a move is moved again, at most 3 moves (`ShouldReapplyStep`), each logged
`evagroundscience step move kerbal=<name> move=<n> collisionEnhancersSkipped=<k> skipFrames=5`
(and `step off-target ... moving again` before a repeat). KSP has no walk API a seam can
drive, so this is a teleport. Inside a live recording it leaves a jump in the kerbal's
trajectory, replayed by the ghost as a fast slide; no recorder path or analyzer rule reads a
same-body position jump as a boundary or a defect, and the 0.5 m drop is a brief airborne run
the optimizer's surface-graze rule should suppress (the lanes' recording-count pins would show a
split). The `anchor=` may be a `${label.vesselPid}`
capture of an earlier place step (a lane steps up to the part it is about to pick up). Logs
`evagroundscience step start ... anchorPid=<pid> from=<m> to=<m> lat= lon= terrain= situation=
bearing=<deg|own>` and, once he is landed within 1.5 m of the target spot for 30 frames,
`evagroundscience step complete kerbal=<name> anchor=<name> horizontal=<m> situation=<sit>
offTarget=<m> moves=<n>` (a timeout carries the same `offTarget=` / `moves=`). Pure half
`TryParseStepArgs` / `TryParseStepBearing` / `OffsetLatLonAlongBearing` /
`StepHorizontalOffset` / `ShouldReapplyStep` / `DecideStepCompletion`.

**Step from a ladder** (added 2026-10-15 for EVA-11). A step that starts on a kerbal still on
a ladder defers (`evagroundscience step deferred kerbal=<name> reason=on-ladder fsm=<state>`) and
fires stock's `On_ladderLetGo` FSM event when `TestCommandEvaExit.DecideLadderRelease` and
`IsLadderLetGoReceptiveState` allow it, logged `evagroundscience step ladder let-go kerbal=<name>
attempt=<n> fsm=<a>-><b> stillOnLadder=<bool>`; a kerbal still on the ladder after the attempts
fails `step-on-ladder`.

**Attach / Detach** (added 2026-10-15 for EVA-11, the live proof of
EVA-CONSTRUCTION-ON-FOREIGN-VESSEL-UNCLAIMED). Stock EVA construction fires
`OnEVAConstructionModePartAttached` / `Detached` only from `EVAConstructionModeEditor.AttachInput`
/ `DetachInput`, which read the mouse (decompiled KSP 1.12.5), so the verb runs stock's own input
methods and answers only their input reads. Preconditions: an EVA kerbal with
`RepairSkill >= 0` (an Engineer, stock's `CanOpenConstructionPanel`), the construction controller,
an `EventSystem`, and every stock member the verb reads by reflection
(`TestCommandEvaConstruction` pins the names; `stock-member-missing` names the absent ones).
(1) `EVAConstructionModeController.OpenConstructionPanel()`, logged `evagroundscience
construction panel open mode= held= softLock=`. (2) ATTACH: a real
`UIPartActionInventorySlot.OnPointerClick` (left button) on the kerbal's slot holding `part`, which
stock's `SlotClicked` -> `CreatePartFromThisSlot` turns into the held part (`attach slot clicked
inventoriesSeen= slot= volumeCapacityReached= massCapacityReached= held=`, then `attach held
part= heldPid= freeNodes= heldNode= requested=`; the held node defaults to the target node's
opposite, `ChooseHeldNode`). A runtime-only postfix on `UpdatePartPlacementPosition` poses the
held part each frame: rotated so its node faces against the target node, translated so the two
node points meet, then stock's own `CheckAttach` (surface attach off for the call) decides, and
the stock `cargoColliders` veto is counted. Each check logs `evagroundscience attach check n=
verdict=<Ready|NoHeldPart|NotPossible|...> possible= potentialParent= potentialParentPid= callerNode=
otherNode= want=<target>/<node> heldNode= attachDistance= range= blockers=` (Info on a verdict
change, else rate-limited Verbose). After `ReadyChecksBeforePress` (5) consecutive Ready checks the
verb arms ONE frame (`attach press armed n= frame= consecutiveReady= lastCheck=`), in which
`AttachInput` reads `Input.GetMouseButtonUp(0)` true and `EventSystem.IsPointerOverGameObject()`
false; stock then runs its own weight check, `AttachPart` and the attached event. Up to 3
presses 15 frames apart. `attach attached part= partPid= target= node= vesselPid= vesselParts=
presses= lastCheck=`, then the weld (stock's welding animation, at least 30 frames, capped at 900:
`attach weld settled frames= capped= welding=`). DETACH: the nearest loaded part named `target`
within `GameSettings.EVA_CONSTRUCTION_RANGE` (7 m) that stock would let him edit
(`ChooseDetachTarget`; `detach start ... partPid= vessel= vesselPid= vesselParts= distance= range=
kerbalSlot= inventory=`), with a free kerbal slot; one armed frame answers `Mouse.HoveredPart` with
that part, `GetMouseButtonUp(0)` true, and `IsCursorOverAnyPAWOrCargoPane`, the panel's `Hover`
and `IsPointerOverGameObject()` false (`detach press armed n= frame= target= partPid= distance=`);
stock's `DetachPart` holds the part and fires the detached event (`detach detached part= partPid=
vesselPid= vesselParts= presses=`), and a slot click on the kerbal's empty slot stows it
(`detach stowed part= slot= inventory=`). With `then=drop` (lane EVA-16; any other value refuses
`detach-then-unknown`; a drop needs no free slot) the held part is posed 2 m from the kerbal on the
side away from the vessel it came off and the panel is closed in the same call, which is stock's
own road for a held part (`ClosePanel` -> `ForceDrop` -> `DropAttachablePart`, decompiled KSP
1.12.5): the part becomes its own `DroppedPart` vessel (`detach drop posed part= heldPid= offset=
mode=`, `detach drop requested panelOpen= held=`, then `detach dropped part= droppedVesselPid= type=
distance= panelOpen=` once nothing is held and one new single-part vessel of that part is loaded,
`drop-failed` otherwise; pure `TryParseDetachFollowUp` / `IsDropSettled`); the complete line ends
`then=drop droppedVesselPid=` and the payload adds `droppedVesselPid`. Both close the panel only with nothing held (stock
re-attaches or drops a held part on close; `panel left open held=` otherwise), settle 30 frames and
log `evagroundscience <attach|detach> complete part= partPid= vesselPid= vesselParts= presses= slot=
weldCapped= inventory=`; payload `action part partPid vesselPid slot presses distance vesselParts`.
THE INJECTION is never a `[HarmonyPatch]` class: `EvaConstructionInputInjection` (Harmony id
`com.parsek.testseam.evaconstruction`) installs a transpiler on the one input method for the
verb's lifetime and removes it on completion and in `ClearTwoPhase`. Before patching it pre-scans
the stock IL and requires every input site exactly once (`AttachInput`:
`GetMouseButtonUp:1,IsPointerOverGameObject:1`; `DetachInput`: `HoveredPart:1,GetMouseButtonUp:1,
IsCursorOverAnyPAWOrCargoPane:1,Hover:1,IsPointerOverGameObject:1`), refusing
`injection-site-count` otherwise, so a KSP build whose input reads moved fails loudly instead of
clicking somewhere else; each site becomes a call to a shim that returns stock's own answer on
every frame but the armed one. Logged `evagroundscience construction injection installed id=
method=<AttachInput|DetachInput> sites=<counts> postfix=<bool>` / `... removed id= answered
mouseUp= pointer= pane= hover= hoveredPart=`. Pure half `TestCommandEvaConstruction`
(`TryValidateAttachArgs` / `TryValidateDetachArgs`, `ChooseHeldNode`, `DecideCheck`,
`DecidePress`, `ChooseDetachTarget`, `IsWeldSettled`, `DecideCompletion`, `CountSites`,
`FormatAttachCheckLine`); the stock-IL site counts are pinned headless in
`TestCommandEvaConstructionTests`.

**Swap** (added 2026-12-09 for EVA-20, the live proof of PR #3082, todo
EVA-CONSTRUCTION-PICKUP-MULTIPART-LANE). The held-part pick-up: in Place mode stock's
`EVAConstructionModeEditor.Update` runs `AttachInput`, `DetachInput`, `DropPartInput`,
`PickupPartInput` on one mouse-up (decompiled KSP 1.12.5). While a part is HELD, `DetachInput`
returns at its first line and `AttachInput` does nothing with no attachment, so a click on a part
of a loose (`Debris` / `DroppedPart`) vessel drops the held part (`DropAttachablePart`, a new
`DroppedPart` vessel) and, in the same frame, `PickupPart` takes the hovered part and calls
`Die()` on its WHOLE vessel. The verb reproduces that click. Preconditions: attach / detach's,
plus `DropPartInput`, `PickupPartInput`, the `isPlacementValid` field and the static
`Mouse.HoveredPart` (`stock-member-missing` otherwise) and both methods' input sites
(`injection-site-count`). TARGET: the nearest part named `target` on a loaded loose vessel that
stock lets a kerbal pick up (no children, a cargo part, no crew) within
`GameSettings.EVA_CONSTRUCTION_RANGE` (`ChooseSwapTarget`; refusals `swap-target-missing`,
`swap-target-not-found`, `swap-target-not-loose`, `swap-target-not-pickable`, `out-of-range`),
logged `evagroundscience swap start kerbal= part= slot= inventory= target= partPid= vessel=
vesselPid= vesselType= vesselParts= distance= range=`. Then the construction panel opens and a
slot click takes `part` (the attach road), logged `swap held part= heldPid= srfAttach=
allowSrfAttach= allowStack= target= targetAllowsSrfAttach=`; a target that would take the held
part by surface attach (`IsSurfaceAttachTarget`) fails `swap-target-takes-surface-attach` with
the part left held, because a real click there attaches. A runtime-only postfix on
`UpdatePartPlacementPosition` poses the held part 2 m beside the kerbal, away from the target's
vessel and 0.5 m up (bearing 0, then 90, then -90 degrees every 60 checks that are not Ready),
runs stock's own `CheckAttach` (surface attach off for the call) and writes `attachment`,
`attachmentPossible` and `isPlacementValid` from stock's placement rule for a hovered part
(`IsPlacementValidForHover`) and its `cargoColliders` veto; each check logs `evagroundscience swap
check n= verdict=<Ready|NoHeldPart|AttachPossible|PlacementInvalid|Blocked> attachPossible=
potentialParent= placementValid= blockers= blockerNames= bearing= offset= hovered= hoveredPid=`
(Info on a verdict change). After 5 consecutive Ready checks ONE frame is armed (`swap press
armed n= frame= target= partPid= consecutiveReady= lastCheck=`): `Input.GetKeyUp(KeyCode.Mouse0)`
reads true in both methods, the pointer / pane / panel-hover reads false, and a prefix on
`PickupPartInput` writes `Mouse.HoveredPart` with the target (a field write, not a read swap,
because `PickupPartInput` reads it twice and `PickupPart` and Parsek's
`EvaConstructionPickupScopePatch` read it again). Up to 3 presses 15 frames apart. Taken when the
target's vessel is gone and the kerbal holds the target part (`swap swapped part= partPid=
heldPid= vessel= vesselPid= vesselAlive=false vesselPartsBefore= dropped= droppedVesselPid=
presses= lastCheck=`); the injection is removed at once. The dropped vessel is the one new
single-part vessel of the held part's name (`swap dropped part= droppedVesselPid= type=
distance=`). A slot click on the kerbal's first empty slot stows the picked part (`swap stowed
part= slot= inventory=`), the panel closes with nothing held, and after 30 settled frames with
the picked part stored, the vessel gone and the drop seen: `evagroundscience swap complete part=
partPid= vessel= vesselPid= vesselPartsBefore= dropped= droppedVesselPid= presses= slot=
inventory=`; payload `action part partPid vesselPid slot presses distance vesselParts dropped
droppedVesselPid` (part = the PICKED part). The injection sites (`DropPartInput`:
`GetKeyUp:1,IsPointerOverGameObject:1`; `PickupPartInput`: `GetKeyUp:1,
IsCursorOverAnyPAWOrCargoPane:1,Hover:1,IsPointerOverGameObject:1`, the `GetKeyUp` site matched
on its `KeyCode` overload only) are logged `evagroundscience construction injection installed id=
method=DropPartInput+PickupPartInput sites=<drop counts>;<pickup counts> prefix=hoveredPart
postfix=true`. Every other guard (the weight checks, `CanPartBeEdited`, the range test, the
vessel-type gate) stays stock's, and stock fires every GameEvent. Pure half
`TestCommandEvaConstructionSwap` (`TryValidateSwapArgs`, `ChooseSwapTarget`,
`IsPlacementValidForHover`, `IsSurfaceAttachTarget`, `DecideSwapPose`, `PoseBearingDegrees`,
`DecideSwapProgress`, `FormatSwapCheckLine`, `BuildCompletePayload`), pinned with the stock IL
of both methods in `TestCommandEvaConstructionSwapTests`. A multi-part loose vessel on a fixture
comes from the harness liveState key `vesselType = "Debris"` (`harness/lib/savepatch.py`).

**Phases.** TWO-PHASE on a 30 s budget (measured 2026-10-06, see the budget table), NOT a `DEFERRED_SEAM_VERB`;
`RequiresFlight` plus the EVA family's `not-eva` defer. hlib tail role world-mutating,
post-mission role `outcome`.

**Refusals.** REJECTED `bad-action`, `missing-part`, `not-eva`, `no-inventory`,
`hold-seconds-invalid`, `place-then-unknown`,
`part-not-in-inventory`, `not-deployable`, `no-ground-part`, `no-retrieve-event`,
`out-of-range`, `inventory-full`, and for a take `not-stored-nearby`, `over-capacity`,
`no-stored-snapshot`, `take-store-refused`, and for a step `step-anchor-invalid`,
`step-distance-invalid`, `step-bearing-invalid`, `step-anchor-not-loaded`, `step-body-mismatch`, and for an
attach / detach `no-construction-controller`, `not-engineer`, `stock-member-missing`,
`injection-site-count`, `no-event-system`, `panel-refused`, `attach-target-not-found`,
`attach-node-not-found`, `attach-node-taken`, `attach-target-missing`, `attach-node-missing`,
`detach-target-missing`, `detach-target-not-found`, `detach-target-not-detachable`, and for a
swap `swap-target-missing`, `swap-target-not-found`, `swap-target-not-loose`,
`swap-target-not-pickable`; ERROR
`step-on-ladder`, `panel-closed`, `already-holding`, `construction-slot-missing`,
`construction-pick-failed`, `held-node-unavailable`, `held-part-lost`, `attach-not-taken`,
`detach-not-taken`, `detach-held-other`, `detach-target-lost`, `stow-slot-missing`, `stow-failed`,
`swap-target-takes-surface-attach`, `swap-target-lost`, `swap-not-taken`, `swap-pickup-not-taken`,
`swap-held-other`, `swap-settle-timeout`, `swap-timeout`, `swap-threw`, `injection-target-missing`,
`injection-patch-threw`,
`attach-timeout` / `detach-timeout`, `attach-threw` / `detach-threw`, `attach-settle-timeout` /
`detach-settle-timeout`, `place-gate-timeout`, `inventory-window-timeout`,
`placement-mode-refused`, `key-injection-unavailable`, `placement-not-accepted`,
`placement-timeout`, `preview-timeout`, `placed-vessel-timeout`, `pickup-threw`,
`pickup-timeout`, `take-threw`, `take-timeout`, `step-threw`, `step-timeout`, `kerbal-lost`, each with an
`evagroundscience failed reason=` Error line. A kerbal that dies mid-step ends the step
earlier still, through the shared `active-vessel-lost` guard (see "Active-vessel loss
fails a pending step" below).

**Known product consequence.** The recorder keys the Placed event to the placed part's pid,
which is its OWN vessel, so the kerbal's recording carries a pid its snapshot lacks
(analyzer `INV4-PARTEVENT-PID unresolved-pid`) and the ghost never shows the part. Lane
`EVA-5-ground-science-place-pickup` is EXPECTED-FAIL on todo
EVA-GROUND-SCIENCE-PLACED-PART-PID-NOT-ON-VESSEL.

#### SafeWriteCrash (additive; D16 `safe-write` crash-after-temp, one boot)

**Why.** Catalog item F5 asks for a driven witness that a crash after
`FileIOUtils.SafeWrite*` wrote `<path>.tmp` but before the swap leaves the previous file
intact and the next load recovers. A real crash needs a relaunch the harness does not have;
this verb injects the crash inside one boot (supervisor ruling 2026-09-25).

**Grammar.** `cmd=SafeWriteCrash phase=<arm|probe|coldreload> [recording=<id>]`
(`recording=` is required by `arm` and read by nothing else).

- `arm recording=<id>`: the committed recording (looked up in the committed trees) must
  have a `.prec` on disk. Records its SHA-256 prefix and point count, calls
  `FileIOUtils.ArmCrashAfterTemp("<id>.prec", seamArmed: <addon armed>)` and marks the
  recording dirty so the next save rewrites it. Line: `safewritecrash armed recording=
  pattern= baselineDigest= baselinePoints=`.
- `probe`: read-only. `safewritecrash probe recording= fired= armed= digest= unchanged=
  residue= loaded= loadFailed= points= baselinePoints=`; `residue` counts the recording's
  `.prec` transient artifacts by `RecordingFileJanitor.IsTransientSidecarArtifactFile`.
- `coldreload`: runs `ParsekScenario.PrepareForIsolatedBatchFlightBaselineRestore` (the
  in-game runner's isolated-restore prep), so the NEXT `LoadGame` takes the cold OnLoad
  path (sidecars re-read from disk, `CleanOrphanFiles`). A same-process `LoadGame` of the
  same save otherwise keeps the in-memory store and runs no sweep.

**The hook.** `FileIOUtils.MaybeInjectCrashAfterTemp` runs in `SafeWriteBytes` and
`SafeWriteConfigNode` after the temp file is verified and before `ReplaceOrDiscardTemp`.
Armed only through `ArmCrashAfterTemp` with `seamArmed == true` (the addon's own
`PARSEK_TEST_COMMANDS=1` flag), so no player build can arm it. It fires once on the first
destination path containing the pattern, disarms itself BEFORE throwing, logs `[SafeWrite]
crash-after-temp fired phase=after-temp path= tmp= tmpBytes= destExists= destUntouched=
pattern=` and throws `SafeWriteInjectedCrashException`. The product's own catch path
handles it; the one in-process cleanup a dead process would never run,
`SidecarFileCommitBatch.StageWrite`'s staged-file delete, lets that exception type pass, so
the orphan `<id>.prec.stage.<guid>.tmp` survives to the next load like real crash residue.

**Phases.** SINGLE-PHASE, `RequiresGameLoaded`, default budget. **Refusals** (REJECTED):
`safewritecrash-phase-arg-missing|invalid`, `-recording-arg-missing`,
`-recording-not-found`, `-no-sidecar` (arg-class) and `-already-armed`, `-arm-refused`,
`-no-baseline` (gate-class). hlib mirrors them (`SAFEWRITECRASH_*`, pinned by
`SafeWriteCrashSourceSyncTests`) and `validate_safe_write_crash_step` checks the arg shape
pre-launch. Lane: `ST-4-safe-write-crash-after-temp`.

#### SpinVessel (additive; D17 `persistent-rotation`, a spinning vessel to put on rails)

**Why.** Parsek's PersistentRotation interaction (the go-on-rails angular-velocity capture
in `FlightRecorder.CreateOrbitSegmentWithRotation` and the spin-forward replay in
`ParsekFlight.ComputeOrbitalRotation`) needs a vessel that is genuinely rotating when it
goes on rails. No earlier verb moves a vessel's attitude, and a raw-input kRPC mission
would be a whole mission library entry for one impulse.

**Grammar.** `cmd=SpinVessel rate=<rad/s>`, rate in (0, 2] (invariant culture; NaN,
infinities, zero and negatives refused). Always a roll spin: about the active vessel's
control reference `up` (the nose).

**Behavior.** Refuses unless there is an active, loaded, unpacked vessel. Turns SAS off
first (SAS would damp the spin, and PersistentRotation reads the SAS group to pick its
stability mode), then gives every part rigidbody the same world angular velocity plus the
tangential velocity `omega x (partCoM - vesselCoM)` a rigid body turning about the vessel
CoM carries, so the joints see one rigid spin. Line: `spinvessel applied: vessel= pid=
rate=<F4> axis=roll parts= sasWasOn=`; payload `spun=true parts= sasWasOn=`.

**Phases.** SINGLE-PHASE, `RequiresFlight`, default budget. **Refusals** (REJECTED):
`spinvessel-rate-arg-missing|invalid` (arg-class) and `spinvessel-no-active-vessel`,
`-vessel-packed`, `-no-rigidbodies` (gate-class). World-mutating tail role, `recording`
post-mission role. Pure half `TestCommandSpinVessel`. Lane: `MC-5-persistent-rotation`.

#### RealSpawn / Recover (additive; the D18 player-action pair)

**Why.** D18's open player-action cells need a chain the PLAYER acted on: a ghost spawned
as a real vessel through Real Spawn Control, and a real vessel recovered (todo
D18-REALSPAWN-RECOVER-SEAM-VERB-PAIR; the recovery half of
`chain-terminated-destruction-recovery` and the spawn-side `Terminated chain spawn
suppressed:` line, todo D18-TERMINATED-CHAIN-RECOVERY-HALF-AND-SPAWN-SUPPRESSION-UNWITNESSED).
No earlier verb drives either action. `UiAction op=warp window=spawncontrol` presses the
same row button, but only the row that sorts FIRST, and it answers at the press; a lane
that must name the chain tip it spawns, and hand the spawned pid to the next step, needs
a recording-addressed verb that answers the spawn.

Both verbs drive the PRODUCTION entry point a player's click reaches and fire nothing the
click does not fire.

**RealSpawn grammar.** `cmd=RealSpawn rec=<recordingId>`, usually a handle:
`${chains.chain0tip}` (`ListHandles kind=chains`) or a `kind=committed` row.

**RealSpawn production path.** The Real Spawn Control window has two spawn controls, the
per-row "Warp" button (to the spawn on a `Ready` row, to just before the departure on a
`Leaves` row) and the bottom "Warp to Next Spawn" (which picks the earliest live row and
calls the same two methods). The row button's click
body is one method, `SpawnControlUI.ExecuteRowWarp`, already shared with `UiAction
op=warp`. The verb finds the recording's row through
`SpawnControlUI.TryFindRowForRecordingForTesting` (by the recording that becomes real, else by the one
drawn beside the player; the draw pass's own
`ParsekFlight.NearbySpawnCandidates` list and `SpawnControlPresentation.BuildRowPresentation`
row model) and presses it through `SpawnControlUI.PressRowWarpForTesting` ->
`ExecuteRowWarp` -> `ParsekFlight.WarpToRecordingEnd` -> `TimeJumpManager.ExecuteJump`
(the synchronous jump to the `EndUT` of the recording that becomes real, whose spawn the verb then
waits for). The spawn itself is the
playback loop's, as for a player: the end-of-recording spawn, or for a chain tip
`VesselGhoster.SpawnAtChainTip`; both write `Recording.VesselSpawned` and
`SpawnedVesselPersistentId`, which is what the verb waits on. The row exists only while the
active vessel is within `NearbySpawnRadius` (200 m) of the ship's drawn ghost and under
`MaxListRelativeSpeed` (20 m/s), and its button is live only within `SpawnWarpRadius` (100 m) and
under `MaxRelativeSpeed` (1 m/s): a lane must put the active vessel next to the ghost first.
Lines: `realspawn pressed rec= index= vessel= endUT= utBefore=`, then `realspawn complete
rec= pid= vessel= loaded= elapsed=`.

**RealSpawn refusals** (REJECTED, decided before any side effect, in this order):
`realspawn-rec-arg-missing` (arg), `realspawn-host-unavailable` (no `ParsekFlight`),
`realspawn-unknown-recording` (arg: no committed recording has the id),
`realspawn-already-spawned` (with `pid=`), `realspawn-not-a-candidate` (the table draws no
row for it: no drawn ghost, outside the list's radius or speed, or its vessel is already real;
`candidates=` in the log), `realspawn-button-disabled`
(the row is listed but its button is greyed: too far, too fast, leaving now, past its UT, a move
that is not safe, or a craft that never becomes real; the
button's own disabled-hover text in the log), and `realspawn-row-warps-to-departure` (a
`Leaves` row, whose "Warp" jumps to just before the ghost's departure and spawns nothing).
Post-press ERROR: `realspawn-warp-not-applied` (the clock did not reach `EndUT` after the
press: `WarpToRecordingEnd` only logs an invalid jump), `realspawn-spawn-abandoned`
(`SpawnAbandoned` or `TerminalSpawnCannotSpawnSafely`), `realspawn-spawn-timeout`.

**RealSpawn OK payload.** `rec= pid= vessel= endUT=(R) loaded=`. `pid` is the spawned
vessel's KSP-unique persistentId (for a chain tip the original pid, the
`chain-tip-original-pid` contract), the handle a following `SimulateStockSwitchClick
pid=${spawn.pid}` or `Recover pid=${spawn.pid}` consumes.

**Recover grammar.** `cmd=Recover pid=<persistentId> [mergeDialog=refly]`. The pid must be
the ACTIVE vessel's: the stock button only recovers the active vessel, so a spec switches first
(`SimulateStockSwitchClick pid=`) and names the vessel it means. `mergeDialog` is optional and
closed (one value, case-sensitive; hlib `VERB_SCOPED_CLOSED_ARGS`); see the wedge guard.

**Recover production path** (decompiled, KSP 1.12.5 `Assembly-CSharp.dll`):
`KSP.UI.Screens.AltimeterSliderButtons` wires
`vesselRecoveryButton.onClick.AddListener(recoverVessel)`. `recoverVessel()` reads
`FlightGlobals.ClearToSave()`; on `CLEAR` and
`HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter` it fires
`GameEvents.OnVesselRecoveryRequested.Fire(FlightGlobals.ActiveVessel)`; on
`NOT_WHILE_ON_A_LADDER` it pops a leave dialog; otherwise it does nothing.
`VesselRetrieval.onVesselRecoveryRequested` adds `v.id`, runs
`GamePersistence.SaveGame("persistent", ...)` and `HighLogic.LoadScene(SPACECENTER)`; its
`OnLevelLoaded(SPACECENTER)` waits 8 frames and `recoverVessels()` fires
`GameEvents.onVesselRecovered.Fire(v.protoVessel, false)` and destroys the vessel. Stock
locks the button (`UIExtensions.Lock` is `interactable = false`) except in `setUnlock(2)`,
which `UnlockRecovery` reaches only for the active vessel landed or splashed on the home
world, `horizontalSrfSpeed < 0.3`, not paused, and recovery allowed by the mission
parameters. The verb finds the live `AltimeterSliderButtons`, refuses unless
`vesselRecoveryButton.interactable`, re-checks the two conditions `recoverVessel` reads,
and calls `vesselRecoveryButton.onClick.Invoke()`: the listener is stock's own
`recoverVessel`. Parsek's handlers then run as for a player:
`ParsekScenario.OnVesselRecoveryRequested` arms `InFlightRecoveryRequest` (the scene-exit
finalize commits the recording `Recovered`, operator ruling 2026-10-01), and
`ParsekScenario.OnVesselRecovered` stamps a pending-tree recording, routes the payout and
closes crew reservations. kRPC's `Vessel.Recover` fires the same request event. The
Tracking Station's Recover (`SpaceTracking.OnRecoverConfirm`, behind a confirm popup) fires
`onVesselRecovered` directly; it is a separate verb, `TrackingStationRecover pid=`
(`#### TrackingStationRecover` below), because it starts at the Space Center and recovers
a vessel that is not the active one.

**The wedge guard.** Stock's `LoadScene(SPACECENTER)` passes Parsek's scene-exit prefix,
which raises a merge modal when a merge decision is outstanding. Before clicking, the verb
evaluates `TestCommandExitToSpaceCenter.DecideExitGate` on the same live predicates
`ExitToSpaceCenter` reads and refuses `REJECTED dialog-required variant=<v>` (reused
verbatim, already `driver-gate`). The supported shape is `SetSetting autoMerge=true`
earlier in the spec, as for `ExitToSpaceCenter`. The one exception is a press INSIDE a Re-Fly
attempt, where autoMerge does not suppress the Re-Fly modal: with `mergeDialog=refly`
(`TestCommandRecover.DecideWedge`) a wedge that is exactly the active tree's `ReFlyAttempt`
dialog under a live Re-Fly marker is pressed into (`recover wedge accepted variant= gate=
pid=`). The verb answers OK the frame `FindReFlyMergePopup` sees the modal (in the click
frame or a later poll), with payload `pid= vessel= scene= recovered=false mergeDialog=open`
and the line `recover pressed into re-fly merge dialog pid= vessel= ut=`; its listeners are
detached there, so the recovery itself is read from the product's own lines. The spec's next
step is `AnswerMergeDialog`, whose choice runs the dialog's post-choice (persist, then the
bypassed `LoadScene(SPACECENTER)`), and stock's `VesselRetrieval` recovers the vessel 8 frames
after the Space Center settles. Every other wedge (a regular merge modal, an armed switch
session, a pending-tree modal, a Re-Fly variant with no marker) is still refused.

**Recover refusals** (REJECTED, in this order): `recover-pid-arg-missing`,
`recover-pid-arg-invalid` (arg: not a positive decimal uint), `recover-mergedialog-arg-invalid`
(any `mergeDialog=` value but `refly`), `recover-no-active-vessel`,
`recover-not-active-vessel` (with `activePid=`), `recover-button-unavailable` (no live
altimeter button), `recover-button-locked` (situation, home world, horizontal speed and
pause in the log), `recover-not-clear-to-save` (with the stock status),
`recover-cannot-leave-to-space-center`, then the wedge guard's `dialog-required`. The two
refusals a craft coming to rest clears by itself (`recover-button-locked`,
`recover-not-clear-to-save`) are waited on first: the verb goes two-phase without pressing,
re-samples the gate every frame for up to 15 s (`TestCommandRecover.UnlockWaitSeconds`), presses
the frame it opens (`recover unlock-wait cleared pid= waited= frames=`) and otherwise answers a
LATE REJECTED with the reason that still holds. A craft that touched down sliding over 0.3 m/s is
the case (QL-2 `2026-10-21_2220`).
Post-press ERROR: `recover-request-not-fired` (the click fired no
`OnVesselRecoveryRequested` for the pid; events fire synchronously, so this is read inside
the call), `recover-failed-returned-to-menu`, `recover-timeout`.

**Recover completion.** The verb listens to `OnVesselRecoveryRequested` and
`onVesselRecovered` (added at the press, removed in `ClearTwoPhase`); it fires neither. OK
needs a settled SPACECENTER with a game loaded AND `onVesselRecovered` observed for the
vessel (Guid or pid): the recovery runs 8 frames after the scene settles, so a scene read
alone would answer early. Payload `pid= vessel= scene= recovered=true`; lines `recover
pressed pid= vessel= situation= ut=`, `recover observed onVesselRecovered pid= vessel=
quick=`, `recover complete pid= vessel= scene= elapsed=`.

**Phases and roles.** Both TWO-PHASE, `RequiresFlight`, 120 s (`RealSpawn` the TimeJump
size, `Recover` the ExitToSpaceCenter size), NOT `DEFERRED_SEAM_VERBS`. Dispatch rejects
`load-in-flight` and `merge-journal-in-flight` (the ExitToSpaceCenter pair); no
recording-active guard, the product's jump and recovery paths own a live recorder. Tail
role world-mutating for both (a real vessel put into or taken out of the world).
Post-mission role `recording` for both: `RealSpawn`'s OK is Parsek's own spawn
bookkeeping, `Recover`'s is "stock recovered the pid and the Space Center settled";
whether Parsek stamped `Recovered` is asserted from the log lines a spec pins. hlib mirrors
the reasons (`REALSPAWN_REASONS` / `RECOVER_REASONS`, pinned by
`RealSpawnRecoverSourceSyncTests`) and `validate_real_spawn_recover_step` checks the
required arg pre-launch. Pure halves `TestCommandRealSpawn` / `TestCommandRecover`. Lane:
`CI-6-chain-tip-recover-no-respawn` (both verbs, on the `chain-tip-recovery` injected host;
first flown 2026-10-03, quarantined on CHAIN-TIP-RECOVER-AFTER-SWITCH-RESPAWNS-DUPLICATE).

#### TrackingStationRecover (additive; the Tracking Station recovery)

**Why.** `Recover` presses the flight scene's altimeter button, which only ever recovers
the ACTIVE vessel and leaves flight as it does so. The other recovery a player makes is
from the Space Center: open the Tracking Station, pick the vessel, press Recover. A lane
that RealSpawns a chain tip, `ExitToSpaceCenter`s, recovers the spawned vessel that way and
then launches again (`GoToEditor` + `LaunchFromEditor`) to check the tip does not respawn
needs that path driven, with no active vessel involved.

**Grammar.** `cmd=TrackingStationRecover pid=<persistentId>`, issued at the Space Center.
The pid is usually `${spawn.pid}` from an earlier `RealSpawn`.

**Production path** (decompiled, KSP 1.12.5 `Assembly-CSharp.dll`), every step a stock
control in a player's order:
- `SpaceCenterBuilding.OnLeftClick()` on the live `TrackingStationBuilding`: under 70%
  structural damage it calls `EnterBuilding()` -> `TrackingStationBuilding.OnClicked()`,
  which (unless the game is `SCENARIO_NON_RESUMABLE`) saves `persistent` and
  `HighLogic.LoadScene(TRACKSTATION)` when `Parameters.SpaceCenter.CanGoInTrackingStation`,
  else spawns the "FacilityLocked" popup.
- `SpaceTracking.SetVessel(Vessel v, bool keepFocus)` with `keepFocus = true` (what a
  list-row click reaches). Stock drops a second call in the same frame
  (`lastSetVesselFrame`), so the seam reads `SpaceTracking.SelectedVessel` back on the next
  poll and retries. For a recoverable owned vessel it unlocks `RecoverButton` when
  `Parameters.TrackingStation.CanAbortVessel` and the mission allows recovery.
- `RecoverButton.onClick.Invoke()`: the listener is `BtnOnclick_RecoverSelectedVessel`,
  which `lockUI()`s and spawns `MultiOptionDialog("Recover Vessel", ...)` with two
  buttons, confirm -> `OnRecoverConfirm`, cancel -> `OnDialogDismiss`.
- The confirm button's own `DialogGUIButton.OptionSelected()`: its `onOptionSelected` is
  `OnRecoverConfirm` combined with the popup's `Dismiss` (`DismissOnSelect`), exactly what
  the `UnityEngine.UI.Button` listener runs on a click. The seam picks the button whose
  invocation list names `OnRecoverConfirm`, never by position or localized label, and
  never calls `OnRecoverConfirm` itself, so Parsek's `GhostTrackingRecoverPatch` prefix
  runs. `OnRecoverConfirm` fires `GameEvents.onVesselRecovered.Fire(vessel.protoVessel,
  false)`, destroys the vessel and saves.
- **The bool is stock's `quick` flag.** `VesselRecovery.
  OnVesselRecovered(ProtoVessel pv, bool quick)` skips the summary only when it is true;
  the Tracking Station path passes FALSE, so in any game with `Funding`, `Reputation` or
  `ResearchAndDevelopment` (or a crewed vessel) stock opens a `MissionRecoveryDialog`
  (`CreateFullDialog`). While it is up, `SpaceTracking` keeps its buttons locked
  (`onSummaryDialogSpawn` sets `summaryScreen`, so `OnDialogDismiss` skips `unlockUI`).
  The seam closes it with `Object.Destroy(dialog.gameObject)`, the whole body of the
  dialog's private `dismissDialog` (its Escape-key path); `OnDestroy` fires
  `onGUIRecoveryDialogDespawn`, which unlocks the Tracking Station. (`Recover`'s
  `recover observed onVesselRecovered ... quick=` log key prints the same
  bool.)
- `LeaveBtn.onClick.Invoke()` once it is interactable: `BtnOnClick_LeaveTrackingStation`
  saves and loads SPACECENTER (`Parameters.TrackingStation.CanLeaveToSpaceCenter`).

No wedge guard: Parsek's scene-exit `HighLogic.LoadScene` prefix acts only when the loaded
scene is FLIGHT, and neither load starts there.

**Refusals** (REJECTED, in this order, all but the last decided at the Space Center before
the click): `tsrecover-pid-arg-missing`, `tsrecover-pid-arg-invalid` (Recover's parse: a
positive ASCII decimal uint), `tsrecover-wrong-scene` (not SPACECENTER),
`tsrecover-target-is-ghost` (`GhostMapPresence.IsGhostMapVessel`),
`tsrecover-vessel-not-found` (no real vessel in `FlightGlobals.Vessels` has the pid),
`tsrecover-not-recoverable` (`Vessel.IsRecoverable`: landed or splashed on the home world;
situation in the log), `tsrecover-building-not-found`, `tsrecover-facility-closed` (the
GoToEditor trio: `IsOpen()`, `CanGoInTrackingStation`, damage under 70%), and
`tsrecover-button-locked`, a LATE REJECTED decided in the Tracking Station once the vessel
is selected (the PlantFlag `flag-lock-stable` precedent): stock left `RecoverButton`
non-interactable (`CanAbortVessel` off, or the mission forbids recovery), and
`Button.onClick.Invoke` ignores `interactable`, so the seam must not click.
Post-click ERROR: `tsrecover-select-failed` (30 frames of `SetVessel` without the
selection landing), `tsrecover-confirm-not-found` (no "Recover Vessel" popup within 30
frames, or no button carrying `OnRecoverConfirm`), `tsrecover-not-recovered` (the confirm
fired no `onVesselRecovered` for the vessel; events fire synchronously, so this is read
inside the call), `tsrecover-returned-to-menu`, `tsrecover-timeout`.

**Completion.** Phases `EnteringTrackingStation` (TRACKSTATION with
`SpaceTracking.Instance` up for 15 frames) -> `Selecting` -> `Confirming` -> `Recovered`
(summary closed, then Leave) -> `Leaving`. OK needs the recovery observed (by Guid or pid)
AND a settled SPACECENTER with a game loaded. Payload `pid= vessel= scene=SPACECENTER
recovered=true quick=<bool> leaveForced=<bool>` (plus `leaveLocks=` when forced); lines `tsrecover enter pid= vessel= situation= ut=`,
`tsrecover pressed pid= vessel= framesInTs=`, `tsrecover confirm`, `tsrecover observed
onVesselRecovered pid= vessel= quick=`, `tsrecover dismiss MissionRecoveryDialog`,
`tsrecover leave`, `tsrecover leave forced pid= ... TRACKINGSTATION_UI locks= lockMask=` (Warn), `tsrecover complete pid= vessel= scene= quick= leaveForced= elapsed=`.
Stock re-enables Leave from `unlockUI`, which runs inside `OnRecoverConfirm` and only while no
control lock covers `TRACKINGSTATION_UI` (it re-runs when such a lock is removed). If Leave stays
locked `LeaveWaitFrames` (60) frames after the recovery with no summary dialog up, the seam names
the covering locks, invokes the Leave button's own click handler, and answers `leaveForced=true`;
a lane forbids that line so a lock that would strand a player still reads red.
Stock's new-game intro (`ScenarioNewGameIntro`, `tsComplete = False` on 51 committed fixtures)
sets control lock `intro_TS` over `TRACKINGSTATION_ALL` on a save's first Tracking Station
visit and holds it until the player presses the intro page's button; while it holds, Leave never
re-enables (CI-7 `2026-10-03_1548` measured it held from arrival). After the settle, while that
lock is held, the seam presses the intro's own button (`tsrecover dismiss intro`, the callback
that sets `tsComplete`, closes the window and saves) before selecting, and answers ERROR
`tsrecover-intro-not-dismissed` if the lock survives `IntroWaitFrames` (60). Each stage logs a
`tsrecover locks at=<stage>` snapshot (every control lock id:mask, the TS-UI ones, the confirm
popup, the summary dialog, Leave's state).

**Phases and roles.** TWO-PHASE, `RequiresGameLoaded` (the GoToEditor row: one valid
scene, refused typed elsewhere), 120 s (the `Recover` size: two scene loads that re-read no
save), NOT `DEFERRED_SEAM_VERBS`. Dispatch rejects `load-in-flight` and
`merge-journal-in-flight` (the Recover pair). Tail role world-mutating, post-mission role
`recording` (Recover's reasons). hlib mirrors the reasons (`TSRECOVER_REASONS`, pinned by
`TrackingStationRecoverSourceSyncTests`) and `validate_tracking_station_recover_step`
checks the pid pre-launch. Pure half `TestCommandTrackingStationRecover`; applier
`ParsekTestCommandAddon.TrackingStationRecover.cs`. Lane: `CI-7-chain-tip-ts-recover-no-respawn` (armed).

#### KscMarkerRecover (additive; the Space Center marker recovery)

**Why.** A player standing at the Space Center can recover a vessel landed or splashed on
Kerbin without opening the Tracking Station: every such vessel carries a marker over the
KSC view, and its expanded panel has a Recover button. That route reaches
`onVesselRecovered` through different stock code (no confirm popup, no scene load), so a
recovery fix proven on `TrackingStationRecover` is not proven on it.

**Grammar.** `cmd=KscMarkerRecover pid=<persistentId>`, issued at the Space Center. The
pid is usually `${spawn.pid}` from an earlier `RealSpawn`.

**Production path** (decompiled, KSP 1.12.5 `Assembly-CSharp.dll`):
- `KSP.UI.Screens.KSCVesselMarkers` (static `fetch`, private `List<KSCVesselMarker>
  markers`): `Awake` schedules `SpawnVesselMarkers` 15 frames later, which creates one
  `KSCVesselMarker` per vessel in `FlightGlobals.Vessels` that is `LandedOrSplashed` on
  `Planetarium.fetch.Home` and is neither `DeployedSciencePart` nor `DroppedPart`. Opening
  a facility screen clears the markers; closing it spawns them again.
- `KSCVesselMarker` (an `AnchoredDialog`; private `v`, `Marker`, `RecoverButton`,
  `expanded`, `locked`, `panelCtrls`): `AnchoredDialog.Start` -> `CreatePanel` ->
  `CreateWindowContent` adds the button listeners, then `OnPanelSetupComplete` sets
  `panelCtrls`, which the seam reads as "wired". `Marker.onClick` ->
  `OnMarkerButtonInput` -> `Expand()` (ignored while `locked`, the KSC_UI input-lock
  state). In MISSION mode with `preventVesselRecovery` stock sets
  `RecoverButton.interactable = false`.
- `RecoverButton.onClick` -> `OnRecoverButtonInput` -> `Dismiss(Recover)` -> `Collapse()`
  + `KSCVesselMarkers.OnMarkerDismiss`, which one frame later runs the private
  `RecoverVessel(v)`: `ShipConstruction.RecoverVesselFromFlight(v.protoVessel,
  HighLogic.CurrentGame.flightState)` (fires `GameEvents.onVesselRecovered.Fire(pv,
  false)` first, then removes the vessel), `GamePersistence.SaveGame("persistent", ...,
  SPACECENTER)`, and a `RefreshMarkers` one frame after that. `OnVesselRecoveryRequested`
  is NOT fired. The bool is stock's `quick` flag, FALSE here, so
  `VesselRecovery.OnVesselRecovered` opens a `MissionRecoveryDialog` (synchronously,
  `CreateFullDialog`) in a game with Funding / Reputation / R&D or for a crewed vessel; the
  seam closes it with `Object.Destroy(dialog.gameObject)`, as `TrackingStationRecover` does.

The seam presses both buttons a player presses, in one poll: `Marker.onClick.Invoke()`,
reads `expanded` back, then `RecoverButton.onClick.Invoke()`. No wedge guard: no scene
load happens.

**Refusals** (REJECTED, in this order): `kscrecover-pid-arg-missing`,
`kscrecover-pid-arg-invalid` (Recover's parse), `kscrecover-wrong-scene` (not
SPACECENTER), `kscrecover-target-is-ghost`, `kscrecover-vessel-not-found`,
`kscrecover-not-recoverable` (stock gives the vessel no marker: not landed or splashed on
the home world, or a deployed science part / dropped part), and two decided by the poll
before anything is pressed: `kscrecover-marker-not-found` (no marker for the pid with its
buttons wired within 180 frames, or a private field no longer resolves) and
`kscrecover-button-locked` (the marker is `locked`, `RecoverButton` is not interactable, or
the marker refused to expand; `Button.onClick.Invoke` ignores both, so the seam must not
click). Post-press ERROR: `kscrecover-not-recovered` (no `onVesselRecovered` for the vessel
within 60 frames of the press, or by the budget), `kscrecover-returned-to-menu`,
`kscrecover-timeout`.

**Completion.** Phases `FindingMarker` -> `Recovering`. OK needs the recovery observed (by
Guid or pid), 2 frames since (stock's same-call save and its next-frame marker refresh), no
`MissionRecoveryDialog` open, and SPACECENTER with a game loaded. Payload `pid= vessel=
scene=SPACECENTER recovered=true quick=<bool>`; lines `kscrecover start pid= vessel=
situation=`, `kscrecover pressed pid= vessel= situation= markers= framesWaited= ut=`,
`kscrecover observed onVesselRecovered pid= vessel= quick=`, `kscrecover dismiss
MissionRecoveryDialog`, `kscrecover complete pid= vessel= scene= quick= elapsed=`,
`kscrecover rejected reason=` (Warn) / `kscrecover error reason=` (Error).

**Phases and roles.** TWO-PHASE, `RequiresGameLoaded` (the TrackingStationRecover row), 60 s
(the default size, named), NOT `DEFERRED_SEAM_VERBS`. Dispatch rejects `load-in-flight` and
`merge-journal-in-flight` (the Recover pair). Tail role world-mutating, post-mission role
`recording`. hlib mirrors the reasons (`KSCRECOVER_REASONS`, pinned by
`KscMarkerRecoverSourceSyncTests`) and `validate_ksc_marker_recover_step` checks the pid
pre-launch. Pure half `TestCommandKscMarkerRecover`; applier
`ParsekTestCommandAddon.KscMarkerRecover.cs`. Lane:
`CI-10-chain-tip-ksc-marker-recover-no-respawn` (CI-7's host and steps; never flown).

#### GoToTrackingStation / LeaveTrackingStation (additive; the Tracking Station route)

**Why.** A player at the Space Center who clicks the Tracking Station building, looks at the
ghosts there and presses Leave makes two IN-SESSION scene changes (`LoadReconcilePolicy`:
`Load classified: early=InSession refined=InSessionOther scene=TRACKSTATION`). The only seam
route into the Tracking Station was `LoadGame scene=trackstation`, a COLD save load, so a
defect that lives on the in-session path (stale Tracking Station ghosts after a rewind and
fast-forward, PR #2903) had no driven subject. `TrackingStationRecover` walks the same two
clicks but only as part of a recovery.

**Grammar.** `cmd=GoToTrackingStation` (no args), issued at the Space Center;
`cmd=LeaveTrackingStation` (no args), issued in the Tracking Station. Two verbs, not a
`scene=` arg on `ExitToSpaceCenter`: that verb is `RequiresFlight` (a defer while FLIGHT
settles) with a flight wedge gate, and each of these is one stock click in its own scene, the
`GoToEditor` / `LaunchFromEditor` shape.

**Production path** (decompiled, KSP 1.12.5 `Assembly-CSharp.dll`):
- Enter: `SpaceCenterBuilding.OnMouseDown` / `OnMouseUp` return while a control lock covers
  `ControlTypes.KSC_FACILITIES` (0x800000000000); otherwise `OnLeftClick` (structural damage
  under 70%, else the repair context menu) -> `EnterBuilding` (a game scene) ->
  `TrackingStationBuilding.OnClicked`: returns in `SCENARIO_NON_RESUMABLE` (`IsOpen` false),
  pops "FacilityLocked" when `Parameters.SpaceCenter.CanGoInTrackingStation` is false, and
  otherwise runs `GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, OVERWRITE)`
  then `HighLogic.LoadScene(GameScenes.TRACKSTATION)`. No `onSceneConfirmExit`.
- Leave: `SpaceTracking.LeaveBtn` -> `BtnOnClick_LeaveTrackingStation`: `SaveGame("persistent",
  ...)`, then (not a mission-builder game) `LoadScene(SPACECENTER)` when
  `Parameters.TrackingStation.CanLeaveToSpaceCenter`, else `LoadScene(MAINMENU)` when
  `CanLeaveToMainMenu`. Stock greys Leave (`LeaveBtn.Lock`) while a lock covers
  `TRACKINGSTATION_UI` and on a game that may not leave to the Space Center.

The seam presses what a player presses: `TrackingStationBuilding.OnLeftClick()` and
`LeaveBtn.onClick.Invoke()`. Neither passes Parsek's scene-exit prefix (it acts only when the
loaded scene is FLIGHT), so there is no wedge gate.

**Refusals** (REJECTED, nothing pressed, in this order). GoToTrackingStation:
`gototrackingstation-wrong-scene` (not SPACECENTER), `-merge-dialog-pending`
(`ParsekScenario.MergeDialogPending`: a Parsek merge dialog is up and its input lock would
swallow the click), `-building-not-found`, `-facility-closed` (`IsOpen` false,
`CanGoInTrackingStation` false, or damage >= 70%), and, from the poll,
`-facilities-locked` (a `KSC_FACILITIES` lock held for 120 frames; the holders are named in
the log line). LeaveTrackingStation: `leavetrackingstation-wrong-scene` (not TRACKSTATION or
no `SpaceTracking`), `-merge-dialog-pending`, `-not-allowed` (`CanLeaveToSpaceCenter` false or
a mission-builder game), and, from the poll, `-leave-locked` (Leave not interactable for 120
frames; the `TRACKINGSTATION_UI` holders are named). Post-press ERROR: `-returned-to-menu`,
`-timeout`, `-intro-not-dismissed`.

**Completion.** Phases `AwaitingControl` -> `Transitioning`. A new-game Tracking Station intro
(`ScenarioNewGameIntro`, lock `intro_TS`) is closed through its own page button, as
`TrackingStationRecover` does: on arrival for Enter, before the press for Leave. Enter answers
OK once TRACKSTATION is loaded with `SpaceTracking` up for 15 frames and no intro lock; Leave
once SPACECENTER is loaded with a game. Payload `scene= introDismissed=`. Lines (TestCommands
tag): `<verb> start scene= ...`, `<verb> driving scene change dest=<TRACKSTATION|SPACECENTER>
persistBy=<TrackingStationBuilding.OnClicked|SpaceTracking.BtnOnClick_LeaveTrackingStation>
from= waitedFrames= ut=`, `<verb> dismiss intro ...`, `<verb> complete scene= introDismissed=
elapsed=`, `<verb> rejected reason=` (Warn) / `<verb> error reason=` (Error), where `<verb>`
is `gototrackingstation` / `leavetrackingstation`.

**Phases and roles.** Both TWO-PHASE, `RequiresGameLoaded` (the GoToEditor row: one valid
scene each, the wrong one a typed REJECTED), 120 s (`DeferralBudget.TrackingStationRouteSeconds`),
NOT `DEFERRED_SEAM_VERBS`. Dispatch rejects `load-in-flight` and `merge-journal-in-flight`
(the Recover pair). State-mutating (each writes persistent.sfs), tail role world-mutating,
post-mission role `recording`, lane-catalog op `scene-change`. hlib mirrors both reason arrays
(`TSROUTE_REFUSAL_REASONS` / `TSROUTE_POST_ACT_REASONS`, pinned by
`TrackingStationRouteSourceSyncTests`); every refusal maps to `driver-gate`. Pure half
`TestCommandTrackingStationRoute`; applier `ParsekTestCommandAddon.TrackingStationRoute.cs`;
xUnit `TestCommandTrackingStationRouteTests`. No lane flies it yet.

#### MemoryProbe (additive; one memory and footprint reading for a leak soak)

**Why.** "No memory or storage leak however many times we cycle rewind and fast-forward"
(V, 2026-11-30) needs numbers taken at the same point of every cycle; no log line carried
them. Precedent: `PartParitySweepRunner.LogMemory`.

**Grammar.** `cmd=MemoryProbe label=<label> [collect=true|false]`. `label` is REQUIRED,
`CaptureScreenshot`'s filename-safe rule by delegation (`label-arg-missing`,
`label-arg-invalid`), so it is one token of the line. `collect` is optional, exactly `true`
(the default) or `false` (`memoryprobe-collect-invalid`). No other arg (the pre-launch
validator rejects any other key).

**Behavior.** Dispatcher class `RequiresGameLoaded`: any settled scene with a loaded game. With
`collect=true` the applier runs `GC.Collect`, `GC.WaitForPendingFinalizers`, `GC.Collect`,
then `Resources.UnloadUnusedAssets()`, and the poll waits for that operation to report done
and then 5 more frames (`TestCommandMemoryProbe.SettleFrames`) before it collects once more
and measures, so the reading is the live set, not the garbage of the last scene change. With
`collect=false` it measures at once (single-phase). Each read is guarded: one that throws is
logged `memoryprobe read failed key= ...` (Warn) and reads `-1`, so one missing number never
loses the line. Measured, in line order: `gcBytes` (`GC.GetTotalMemory(false)`),
`unityAllocated` / `unityReserved` / `monoUsed` / `monoHeap` (`Profiler.Get*Long`),
`textureMemory` (`Texture.currentTextureMemory`); `gameObjects`
(`FindObjectsOfType<GameObject>`, active only), `gameObjectsAll` / `meshes` / `materials` /
`textures` (`Resources.FindObjectsOfTypeAll`, inactive objects and prefabs included),
`vessels` (`FlightGlobals.Vessels.Count`), `ghostMapVessels`
(`GhostMapPresence.RegisteredGhostMapVesselCount`), `mapStateEntries`
(`GhostMapPresence.CountRetainedMapStateEntries`, the per-ghost tables held across frames,
summed), `ghostStates` (the flight engine's in FLIGHT, the KSC playback's at the Space
Center, else `-1`); `recordings` / `trees` (the RAW committed lists, `[ERS-exempt]`: a leak is
what the store holds), `ledgerActions` (raw), `gameStateEvents`, `contractSnapshots`,
`baselines`, `milestones`, `rewindPoints`, `supersedes`, `retirements`, `tombstones`,
`logRateKeys` / `logOnChangeKeys` (ParsekLog's rate-limit and on-change tables); then the
save folder `saves/<HighLogic.SaveFolder>` listed recursively and folded by the pure
`SummarizeFootprint`: `saveBytes` / `saveFiles`, `saveBytesNet` / `saveFilesNet` (without the
save-root files other than `persistent.sfs` / `persistent.loadmeta` and without stock's
`Backup/`), `namedSaveBytes` / `namedSaveFiles`, `persistentBytes`, `parsekBytes` /
`parsekFiles`, and bytes / files under `Parsek/Recordings`, `Parsek/Saves`,
`Parsek/GameState`, `Parsek/RewindPoints`. A footprint that cannot be listed reads `-1`
(`memoryprobe footprint failed ...`, Warn).

**Line and phases.** One Info line on the TestCommands tag, invariant culture, keys in the
fixed order above: `memprobe label=<l> collect=<true|false> k=v ... elapsed=<s>s`
(`TestCommandMemoryProbe.FormatLine`), preceded by `memoryprobe armed label= collect=true
frame=` on a collecting probe. OK payload `label=` plus `gcBytes unityAllocated textureMemory
gameObjectsAll vessels recordings ledgerActions saveBytes saveBytesNet saveFilesNet`. ERROR
`memoryprobe-timeout` (the unload did not settle in the default 60 s budget) or
`memoryprobe-measure-failed reason=threw-<Type>`. TWO-PHASE with collect, single-phase
without; NOT `DEFERRED_SEAM_VERBS`; NON-mutating (`NonMutatingVerbs`, so FlushAndQuit does not
save again after it: the collection and the unload free only what nothing references), tail
role `inert`, post-mission role `recording`; the collect refusal maps to `driver-arg`. hlib
mirrors the reasons (`MEMORYPROBE_REASONS` / `MEMORYPROBE_ERROR_REASONS`) and
`soakcheck.METRIC_KEYS` mirrors the keys (`MemoryProbeSourceSyncTests`). Pure half
`TestCommandMemoryProbe`; applier `ParsekTestCommandAddon.MemoryProbe.cs`; xUnit
`TestCommandMemoryProbeTests`. The judge over the lines is the harness's `soak` row
(`harness/README.md` -> "The soak row"); lane `RFF-8-c1-soak-ten-cycles`.

A second line follows from the second probe on: `memprobe-materials label=<l> since=<label before>
added=<n> removed=<n> names=<n> grown: '<name>'+<n>, ...` (at most 40 names, the largest growth first).
It says whose materials stay when `materials` grows; the soak row does not read it.

#### FrameProbe (additive; per-frame cost of three map passes over N frames)

**Why.** Map icons plan step 12 compares frame time, the ghost map vessel count and the
map-render Director's per-frame cost between an old build and today's main on the
243-recording GUI-9 corpus. The mod logged no per-frame timing: only over-budget frames
(`harness/lib/runindex.py`, "NOT logged").

**Grammar.** `cmd=FrameProbe label=<label> [frames=<N>]`. `label` is REQUIRED, MemoryProbe's
rule (`label-arg-missing`, `label-arg-invalid`). `frames` is optional, ASCII digits in
[30, 3000], default 600 (`frameprobe-frames-invalid`). No other arg.

**Behavior.** Dispatcher class `RequiresGameLoaded`, its own 300 s budget
(`DeferralBudget.FrameProbeSeconds`: 3000 frames at 10 fps), NOT `DEFERRED_SEAM_VERBS`. The
applier arms `FrameCostProbe` (`Source/Parsek/Diagnostics/FrameCostProbe.cs`), records the
`GC.CollectionCount(0)` start and logs `frameprobe armed label= frames= frame=`. Each polled
frame after that, the first one discarded (see "Stock-cost timers" below), adds one sample: `Time.unscaledDeltaTime` in ms,
`GhostMapPresence.RegisteredGhostMapVesselCount`, the engine ghost state count (MemoryProbe's
`ReadGhostStateCount`: FLIGHT engine, Space Center playback, else `-1`) and the frame's timed
sections, which `FrameCostProbe.TakeFrame` copies and zeroes. Three sections are timed, each
by a two-line `Begin` / `End` pair around one call: `presence`
(`MapViewScene.DriveMapPresence` in `ParsekFlightPlaybackHost`), `director`
(`ShadowRenderDriver.RunFrame`, FLIGHT in `ParsekFlightPlaybackHost` and the Tracking Station
in `ParsekTrackingStation`) and `placement` (`GhostIconPlacementPass.RunPass`). Unarmed,
`Begin` is one static bool read and `End` returns on `t0 == 0`; nothing allocates armed or
not (the sample arrays are sized at arm). A frame the seam does not poll (a scene settle)
folds its sections into the next sample. When the window is full the pure half summarizes
(nearest-rank P50 / P95) and the applier logs one Info line on the TestCommands tag,
invariant culture, ms with 3 decimals:
`frameprobe label=<l> frames=<N> scene=<scene> mapView=<True|False> frameMsAvg= frameMsP50=
frameMsP95= frameMsMax= ghostMapVesselsMax= ghostStatesMax= presenceMsAvg= presenceMsMax=
directorMsAvg= directorMsMax= placementMsAvg= placementMsMax= gcGen0= iconDriveMsAvg=
iconDriveMsMax= iconDriveCallsAvg= orbitLineMsAvg= orbitLineMsMax= orbitLineCallsAvg=
orbitArcMsAvg= orbitArcMsMax= orbitArcCallsAvg= vesselPatchesMsAvg= vesselPatchesMsMax=
vesselPatchesCallsAvg= probedMsAvg= stk...= stkEntryGhostMsAvg= stkEntryAllMsAvg= stkTimers=`
(`TestCommandFrameProbe.LineKeys`; the keys after `gcGen0` were appended 2026-12-10, todo
MAP-ICON-FRAME-COST, so a reader keyed on the old ones still matches). A pass's average and
maximum are over the frames that entered it; a section never entered prints `n/a`, so a build
without the placement pass reads `placementMsAvg=n/a`. `gcGen0` is the generation-0
collection delta over the window. Four more sections time the Parsek code stock runs per
vessel through Harmony patches, each patch body wrapped in a try / finally: `iconDrive` (the
`OrbitDriver.updateFromParameters` Prefix, every vessel every physics tick), `orbitLine` (the
`OrbitRendererBase.LateUpdate` Postfix, every orbit renderer every frame), `orbitArc` (the
`UpdateSpline` Prefix) and `vesselPatches` (the small per-vessel patches: `CheckKill`,
`updateSituation`, `CheckDominantBody`, `SplineOpacityUpdate`, `OrbitCast`, and the
recorders' `CalculatePhysicsStats` hook, whose time includes the active recorder's sampling
while a recording runs). Their average, maximum and `CallsAvg` (calls a frame, 1 decimal) are
over EVERY sampled frame, since a physics-tick patch runs zero, one or two times a frame.
Every section is SELF time: a section timed inside another (an icon drive stock runs while the
presence drive builds a map vessel) is charged to the inner one only, so the sections of a
frame add up without counting time twice, and `probedMsAvg` is their sum averaged over every
sampled frame; `frameMsAvg - probedMsAvg` is the time outside every timed Parsek body.

**Stock-cost timers** (appended 2026-12-10, todo MAP-ICON-FRAME-COST third round). The arm
also puts Harmony timing patches on fifteen WHOLE stock methods
(`Source/Parsek/Diagnostics/StockCostTimers.cs`, accumulator `StockCostProbe.cs`), and the
window's close takes them off, so outside a window stock runs its original methods at zero
cost. The patching costs the arm frame a hitch, so the first polled frame after the arm is
discarded (its sample, its timed sections and its stock totals) and the window starts on the
frame after it. The patches are NOT a `[HarmonyPatch]` class (the startup sweep would apply
them); they use Parsek's own Harmony id (`ParsekHarmony.HarmonyId`) and come off with
`Harmony.Unpatch(original, patchMethod)`, which removes exactly the patch whose method is the
given one, so Parsek's static patches on the same methods (`GhostOrbitLinePatch`,
`GhostOrbitArcPatch`, `GhostOrbitIconDrivePatch`) stay; never `UnpatchAll`. The shared prefix
runs first (`Priority.First`) and each postfix last (`Priority.Last`), so a timed call includes
every other patch on the method. One Info line each when they go on and off:
`frameprobe stock timers on label=<l> patched=<n>/15 failed=<k> [<method>:<reason>, ...] ms=`
and `frameprobe stock timers off unpatched=<n> failed=<k> ms=`. The times are INCLUSIVE (the
whole method, Parsek's patch bodies on it and any timed stock method it calls included), so
they are never added to `probedMsAvg`. Each call adds to the `All` bucket (every instance,
body orbit renderers and nodes included) and, when its vessel is a ghost map vessel
(`GhostMapPresence.IsGhostMapVessel`, through the renderer's, driver's, node's
`mapObject.vessel` or precalculate's vessel), to the `Ghost` bucket. Per-vessel methods print
`stk<Name>GhostMsAvg= stk<Name>GhostCallsAvg= stk<Name>AllMsAvg= stk<Name>AllCallsAvg=`, the
once-a-frame singletons only the two `All` keys, all averaged over every sampled frame (ms 3
decimals, calls 1); a method whose patch did not go on prints `n/a`. The methods, in line
order: the seven Unity entry points, never nested in each other, `OrbitRenderer`
(`OrbitRendererBase.LateUpdate()`), `VesselUpdate` / `VesselLateUpdate` / `VesselFixedUpdate`
(`Vessel.Update()` / `LateUpdate()` / `FixedUpdate()`), `PrecalcFixed`
(`VesselPrecalculate.FixedUpdate()`, which is `MainPhysics(true)`), `PrecalcUpdate`
(`VesselPrecalculate.Update()`), `OrbitDriverFixed` (`OrbitDriver.FixedUpdate()`); four parts
of them, `DrawOrbit` (`OrbitRenderer.DrawOrbit(DrawMode)`, inside `OrbitRenderer`),
`UpdateSpline` (`OrbitRendererBase.UpdateSpline()`, inside `DrawOrbit`), `NodeUpdate`
(`MapNode.NodeUpdate()`, the icon update, inside `OrbitRenderer`'s node draw) and
`UpdateFromParams` (`OrbitDriver.updateFromParameters(bool)`, inside `PrecalcFixed` or
`OrbitDriverFixed`, and Parsek's presence drive); and four singletons, `MapUpdate`
(`MapView.UpdateMap(bool)`), `MapNodeSpread` (`MapNode.MoveAwayFromEachOthers()`),
`FloatingOrigin` (`FloatingOrigin.FixedUpdate()`) and `CanvasUpdate`
(`UnityEngine.UI.CanvasUpdateRegistry.PerformUpdate()`, every UI layout and graphic rebuild).
`stkEntryGhostMsAvg` / `stkEntryAllMsAvg` add the seven entry timers that were on (`n/a` when none
was on) and `stkTimers` counts the timers that went on. The timers' own cost (two
timestamp reads, the Harmony wrapper and one set lookup per call; the `stk*AllCallsAvg` keys say
how many calls) lands in the window's frame time, so compare frame times between windows that
both ran them. OK payload: the same keys and values. ERROR `frameprobe-timeout` when the budget expires before
the window fills (a full window on the expiry frame is still OK). The disarm also runs from the
addon's two-phase clear, so a completion that throws never leaves the timers armed.

**Roles.** NON-mutating (`NonMutatingVerbs`), tail role `inert`, post-mission role
`recording`; the frames refusal maps to `driver-arg`. hlib mirrors the verb, the frames key and
range, the reasons and the line keys (`FrameProbeSourceSyncTests`); the run index reads the line
as its `frame` fact. Pure half `TestCommandFrameProbe` (with `FrameProbeSamples`); applier
`ParsekTestCommandAddon.FrameProbe.cs`; xUnit `TestCommandFrameProbeTests`,
`StockCostProbeTests` (the stock timers: accumulator, fold, key table, every target resolved
against the referenced game DLL, the never-`UnpatchAll` source rule). Lane
`GUI-9-playback-toggle-map-scope` (`all-on` and `all-off`, required by label and frame count
only).

#### ReFlyRevert (additive; the Esc menu's Revert during a Re-Fly)

**Why.** During a Re-Fly session a player who presses Esc and Revert reaches Parsek's 3-option
dialog (`ReFlyRevertDialog`) instead of a stock revert, and its Discard Re-Fly runs a real
`GamePersistence.LoadGame` plus a scene load that the in-session staged-list handoff, the load
classification and the owner partition all act on. No seam path reached it: the in-game
`ReFlyRevertDialog*` cells stub the load and the scene change. Roadmap lane QL-5 and TA-5 need
the real thing.

**Grammar.** `cmd=ReFlyRevert choice=<discard|retry|cancel> target=<launch|prelaunch>`, issued
in FLIGHT with a live Re-Fly session. Both args REQUIRED, closed and case-sensitive.

**Production path** (decompiled, KSP 1.12.5 `Assembly-CSharp.dll`):
- `PauseMenu.Display()` (the Esc key's action) pauses the game and spawns the "GamePaused"
  popup. Its Revert Flight button (`#autoLOC_360545`) is interactable on
  `FlightDriver.CanRevert`, which `ReFlyRevertButtonGate` forces true during a session (it sets
  `CanRevertToPostInit`), and spawns the "RevertingFlight" popup.
- `PauseMenu.drawStockRevertOptions` fills that popup in order: Revert to Launch when
  `FlightDriver.CanRevertToPostInit` and the game's `CanRestart`; Revert to VAB / SPH when
  `CanLeaveToEditor`, `FlightDriver.CanRevertToPrelaunch`, `ShipConstruction.ShipConfig != null`
  and a VAB / SPH `ShipType`; then a back button. An option's callback dismisses the pause popup
  and calls `FlightDriver.RevertToLaunch()` / `RevertToPrelaunch(facility)`.
- `RevertInterceptor.Prefix` (Harmony, on both) blocks the stock body while a marker is live and
  spawns "ParsekReFlyRevert" with Retry from Rewind Point / Discard Re-Fly / Continue Flying
  (Discard is omitted while a merge journal is live). The buttons run `RetryHandler`,
  `DiscardReFlyHandler` and `CancelHandler` synchronously.
- A Re-Fly session is a resumed flight (the rewind point's quicksave), and `FlightDriver.Start`
  sets `CanRevertToPrelaunch` only for a PRELAUNCH vessel that is the post-init vessel with a
  ship config and a pre-launch state. So the Revert to VAB / SPH option is normally absent in a
  session, and `target=prelaunch` answers `reflyrevert-option-unavailable` instead of calling a
  stock method no player can reach.

The seam presses each button through its own `DialogGUIButton.OptionSelected` (the callback
plus, for a dismiss-on-select button, the popup's own dismiss) after reading its
`OptionInteractableCondition`. The stock option is picked by the order and predicates above,
cross-checked by the button count (a mismatch is a moved layout, refused, never a guess); the
dialog button by its label (`ReFlyRevertDialog.RetryButtonText` / `DiscardButtonText` /
`ContinueButtonText`). Before the Esc menu, the verb waits for the Re-Fly resume to make the
restored tree active (`TestCommandMergeAnswer.DecideConclusionDrive`'s rule, 30 s cap), as a
player cannot reach the menu sooner.

**Refusals** (REJECTED, in this order): `reflyrevert-choice-arg-missing`,
`reflyrevert-choice-arg-invalid`, `reflyrevert-target-arg-missing`,
`reflyrevert-target-arg-invalid`, `reflyrevert-wrong-scene` (not FLIGHT),
`reflyrevert-no-session` (no `ActiveReFlySessionMarker`), then five decided by the poll before
any dialog button is pressed, each after the exit cleanup below:
`reflyrevert-pause-menu-unavailable` (no `PauseMenu`, or no "GamePaused" popup within 120
frames), `reflyrevert-revert-unavailable` (Revert Flight missing or greyed, or no
"RevertingFlight" popup), `reflyrevert-option-unavailable` (stock does not offer the target's
option, or it is greyed), `reflyrevert-dialog-not-shown` (no "ParsekReFlyRevert" within 120
frames of the option press: the prefix did not block) and `reflyrevert-choice-unavailable` (the
dialog lacks the chosen button; the seam backs out with Continue Flying). Post-press ERROR:
`reflyrevert-discard-not-dispatched` (Discard armed no load intent: the handler bailed),
`reflyrevert-retry-not-started` (no pending invocation and no fresh session 300 frames after
Retry), `reflyrevert-session-changed` (Cancel did not keep the session),
`reflyrevert-wrong-destination`, `reflyrevert-returned-to-menu`, `reflyrevert-timeout`.
Every terminal that leaves the game in FLIGHT (a REJECTED, a post-press ERROR such as
`discard-not-dispatched` or `retry-not-started`, a timeout before the load) runs one exit
cleanup first: Continue Flying on a Re-Fly revert dialog still up (releasing its input lock),
then `PauseMenu.Close` on a menu this command opened (`TestCommandReFlyRevert.
ShouldBackOutOfDialogOnExit` / `ShouldCloseMenusOnExit`: FLIGHT only, the verb's own menu
only), so the next step never inherits a paused flight; line `reflyrevert exit cleanup
scene= menuOurs= menuOpen= dialogOpen= closedMenu= backedOutOfDialog= - <why>`.

**Completion.** Phases `AwaitingResume` -> `OpeningMenu` -> `ChoosingRevertOption` ->
`AwaitingDialog` -> `Settling`. OK: Discard once the destination (SPACECENTER for launch, EDITOR
for prelaunch) has a loaded game, `DiscardReFlyLoadIntent` is consumed (its OnLoad ran) and two
polls passed; Retry once FLIGHT holds a fresh session with no invocation pending; Cancel once
the dialog closed with the same session (the seam then closes the pause menu, which stock
leaves open and paused). Payload `choice= target= scene= session= rp= rpKept= slot= slotListed=
unfinishedFlights= marker=`: `rpKept` is the session's rewind point in
`ParsekScenario.RewindPoints`, `slotListed` whether a member of `UnfinishedFlightsGroup` resolves
(`EffectiveState.TryResolveUnfinishedFlight`) to that point and the slot whose origin is the
session's `OriginChildRecordingId`, `marker` the session live after the outcome (`none` after
Discard). Lines: `reflyrevert start choice= target= sess= rp= slot=`, `reflyrevert opened the Esc
menu (PauseMenu.Display) ...`, `reflyrevert pressed revert-flight|revert-option|dialog button='...'
...`, `reflyrevert exit cleanup ...`, `reflyrevert complete choice=
target= scene= sess= rp= rpKept= slot= slotListed= unfinishedFlights= marker= elapsed=`,
`reflyrevert rejected reason=` (Warn) / `reflyrevert error reason=` (Error).

**Phases and roles.** TWO-PHASE, `RequiresGameLoaded` (the wrong scene is its own REJECTED, not
a 300 s defer), 300 s (the `InvokeRewind` / `InvokeRewindToLaunch` size), a
`DEFERRED_SEAM_VERB`. Dispatch rejects `load-in-flight` and `merge-journal-in-flight`; no
recording-active guard (the re-fly's own recorder is live). Tail role world-mutating,
post-mission role `recording`. hlib mirrors the keys, both value sets and the reasons
(`REFLYREVERT_*`, pinned by `ReFlyRevertSourceSyncTests`, which also pins the dialog labels),
and `validate_refly_revert_step` checks both args pre-launch (not `VERB_SCOPED_CLOSED_ARGS`:
`choice` is `AnswerMergeDialog`'s key too). Pure half `TestCommandReFlyRevert`; applier
`ParsekTestCommandAddon.ReFlyRevert.cs`. Lane: `QL-5-discard-refly-keeps-unfinished-flight`
(never flown).

#### RenameVessel (additive; a player's accept in the stock rename dialog)

**Why.** Parsek captures a stock rename only through its Harmony Prefix / Postfix pair on the
private `Vessel.onVesselRenameAccept(string, VesselType)` (`VesselRenameAcceptCapturePatch`;
it never listens to `onVesselRename`, which stock also fires from automation). Writing
`vesselName` directly renames the vessel and records nothing, so a lane that proves the
vessel-names feature needs the accept itself (vessel names design 15.3).

**Grammar.** `cmd=RenameVessel name=<new name> [pid=<persistentId>]`, issued in FLIGHT or the
Tracking Station (since 2026-10-12; the TS vessel info header's rename, on an UNLOADED vessel,
where the capture writes the naming part on the proto part snapshots, `namingPart=proto-part`;
the TS has no active vessel, so a TS rename names its `pid=`). `name=`
REQUIRED, passed to stock verbatim; absent or empty is `renamevessel-name-arg-missing`, blank
is `renamevessel-name-arg-invalid`. `pid=` OPTIONAL (absent: the active vessel), Recover's
grammar (`uint.TryParse(NumberStyles.None)`, nonzero) else `renamevessel-pid-arg-invalid`.

**Behavior.** Resolves the vessel among `FlightGlobals.Vessels` by pid (else the active one),
refuses a ghost map vessel, then invokes the accept by reflection with the vessel's CURRENT
type (`VesselRenameAcceptCapturePatch.ResolveTargetMethodForTesting`), so stock renames it,
fires `onVesselRename` and the capture pair records a StockDialog decision when the vessel's
identity is recorded. It reads the name back (`renamevessel-not-applied` ERROR when stock did
not take it; `renamevessel-accept-threw` ERROR on an exception) and reports the identity's leg
count and its decision without side effects (the highest-seq decision over the identity's
guids). Line: `renamevessel applied pid= old='..' new='..' type= active= changed= legs=
decision= decisionName='..'`; payload `pid old new type active changed legs decision
decisionName` (`decision=none` when the store holds none). `old` is the live stock name just
before the accept, so a rename doubles as a read of what a load or a write-through left on the
vessel.

**Phases.** SINGLE-PHASE (the ghost rename below is two-phase), `RequiresVesselScene` (FLIGHT or the Tracking Station; elsewhere the
bounded DEFER `not-in-vessel-scene`; `RequiresFlight` before 2026-10-12), default budget (60 s).
**Refusals** (REJECTED): the three arg reasons above and `renamevessel-vessel-not-found` / `-target-is-ghost`
(arg-class), `renamevessel-no-active-vessel` / `-accept-unavailable` (gate-class). The three
arg reasons are deterministic (`DETERMINISTIC_SEAM_ERROR_REASONS`). World-mutating tail role,
`recording` post-mission role; state-mutating for the FlushAndQuit save. Pure half
`TestCommandRenameVessel`, mirrored by `RenameVesselSourceSyncTests`. Lanes:
`VN-1-stock-rename-staging-f9`, `VN-2-refly-rename-discard`, `VN-3-spawn-rename-rewind`, the
wave-2 lanes `VN-4` .. `VN-8` (`VN-6-ts-rename-then-decouple` renames from the Tracking Station)
and the wave-3 lanes `VN-9` .. `VN-13`.

**Part naming** (2026-10-13, additive within the verb, no verb-count change). `part=<part
name> priority=<n>` (both or neither) drives the stock PART naming dialog instead: the PAW
"Name Vessel" button (`Part.SetVesselNaming`, shown in flight on a part whose
`AvailablePart.showVesselNaming` holds, a command part or a seat by default, while
`GameSettings.SHOW_VESSEL_NAMING_IN_FLIGHT`) whose accept is the private
`Part.onVesselNamingAccept(string, VesselType, int)` that `PartVesselNamingAcceptCapturePatch`
wraps. The applier invokes it by reflection on the one part of the (loaded) vessel whose runtime
name is `part=` (dot form, PartAction's rule), with the type the dialog opens on (the part's
own naming type, else the vessel's: `VesselRenameDialog.SpawnNameFromPart` in flight) and
`priority=` (the slider, 0..`GameSettings.VESSEL_NAMING_PRIORTY_LEVEL_MAX`, 20 in stock). Stock
then re-derives the vessel's name (`Vessel.UpdateVesselNaming`: the part with the strictly
highest priority above 0 names it), so the accept either renames the vessel (a capture with
source `StockPartNaming`) or only pre-sets the name the part's side takes at a future split
(the vessel keeps its name; the capture logs `Stock rename ignored: source=StockPartNaming ...
reason=name-unchanged`). It reads the part's naming back (`renamevessel-not-applied` when it
does not carry the requested name and priority). Line: `renamevessel applied part='..' partId=
priority= requested='..' pid= old='..' new='..' type= active= changed= legs= decision=
decisionName='..'` (the vessel line's tail; `new` is the VESSEL's name after the accept, so
`changed=false` is the pre-set case, and a pattern anchored on `renamevessel applied pid=` never
matches a part accept); the payload appends `part partId priority requested`. Refusals, in
gate order after the vessel half: `renamevessel-priority-arg-missing` (part without priority),
`-priority-arg-invalid` (not 0..max), `-priority-without-part` (all three arg-class and
deterministic), then `renamevessel-vessel-unloaded` (gate-class: no part menu on an unloaded
vessel), `-part-not-found` / `-part-ambiguous` (arg-class), `-part-naming-unavailable`
(gate-class: the part's menu shows no naming button) and `-accept-unavailable`. Lane:
`VN-11-part-naming-accept`.

**Ghost rename** (2026-12-08, additive within the verb, no verb-count change; vessel names
design ruling 11 and 7.12, todo VN-GHOST-RENAME-TS). `rec=<recording id> [type=<ship type>]`
renames the ghost of a committed recording through the player's own route, the stock rename
dialog opened from the Vessel Info panel, in FLIGHT (map view open) or the Tracking Station.
`rec=` excludes `pid=` (`renamevessel-rec-with-pid`) and the part-naming pair
(`renamevessel-rec-with-part`); `type=` needs `rec=` (`renamevessel-type-without-rec`) and is one
of `Ship`, `Plane`, `Lander`, `Probe`, `Relay`, `Rover`, `Station`, `Base`, case-sensitive
(`renamevessel-type-arg-invalid`; the types whose button a ghost's dialog may show), mirrored by
`hlib.RENAMEVESSEL_GHOST_TYPES`. All four are arg-class and deterministic. Gate, before any side
effect (REJECTED, gate-class): `renamevessel-ghost-map-closed` (FLIGHT with the map view
closed), `-ghost-not-found` (no ghost map vessel with a map object for the recording in this
scene: the ghost not created yet, or past its window), `-ghost-panel-unavailable` (no stock
Vessel Info app, or no focus route: no `SpaceTracking` in the Tracking Station, no
`PlanetariumCamera` in FLIGHT), `-accept-unavailable`.

Phase 1 focuses the ghost as the player does (Tracking Station: `SpaceTracking.SetVessel(v,
true)`, which Parsek's ghost block turns into the camera focus with Fly / Recover / Delete
locked; FLIGHT: `PlanetariumCamera.fetch.SetTarget(v.mapObject)`), checks that the Vessel Info
app (`KbApp_VesselInfo`, in `KnowledgeBase.Instance`'s private `apps`) now holds the ghost in its
protected `vessel` field, and double-clicks its header (`KbAppVessel.OnPanelHeaderTap` with a
`PointerEventData` of `clickCount = 2`, which runs `Vessel.RenameVessel`). ERROR
`renamevessel-ghost-panel-not-showing` when the app does not hold the ghost,
`-ghost-dialog-not-opened` when the ghost's private `renameDialog` stays null (the line logs
whether the `EDITOR_EDIT_NAME_FIELDS` control was locked; a `vesselRenameDialog` lock left by a
throw is removed). Line `renamevessel ghost dialog opened rec= pid= scene= ghost='..'
panelLive= seedName='..' seedType= allowType=`. Then PENDING.

Phase 2 (completion, default 60 s budget): waits until the dialog's `Start` built its controls
(its `nameField` shows the seeded name, on a frame after the open); ERROR `-ghost-dialog-lost`
(the dialog was destroyed first) or `-ghost-timeout`. It checks the seed against the ship
(`IsGhostSeedOk`: the recording's display name with no `Ghost: ` prefix, and the ship's type
when `VesselNameStore.TryResolveRowShipType` knows it; else ERROR `-ghost-seed-mismatch`),
clicks the `type=` button (the `TypeButton` among the dialog's ship toggles whose `type` matches;
its `toggle.isOn = true` runs stock's `OnToggle`; ERROR `-ghost-type-unavailable` when the type
buttons are hidden, the button is absent or inactive, or the dialog's `vesselType` did not
follow), types the name into `nameField` (its change event runs stock's `OnNameFieldModified`;
called directly if the dialog's `vesselName` did not follow) and presses the dialog's own
`buttonAccept` (`OnButtonAccept`: the accept callback, then `Terminate`). It then reads back the
ghost accept's outcome for this ghost (`VesselNameGhostRename.LastAccept`, cleared before the
press), whether the `vesselRenameDialog` lock is still held, the proto's name and type, the
identity's decision and, in the Tracking Station, the Fly / Recover / Delete buttons'
`interactable`. ERROR `-ghost-not-recorded` (outcome not `recorded`), `-ghost-lock-held`,
`-ghost-stock-actions-unlocked`, `-accept-threw`; a dialog still open on any ERROR or teardown
is closed the way Cancel closes it (`Terminate`, and the lock removed). OK line `renamevessel
ghost applied rec= pid= scene= seedName='..' seedType= typeButtons=shown|hidden new='..'
type=<type|n/a> outcome= proto='..' protoType= lockHeld= decision= decisionName='..'
decisionType= fly= recover= delete=` (`locked` / `unlocked`, `n/a` in FLIGHT); the payload
carries the same keys in that order. Lane: `VN-16-ghost-rename-ts-and-map`.

#### PartAction (additive; one button of one part's stock right-click menu)

**Why.** Three vessel-name claims hinge on a stock part event no mission or verb drove: an
undock after a dock (the dock-absorb row turning into an UndockReturn link), a decouple after a
load (stock's `onVesselWasModified` re-derives the name from the priority naming part, so a
rename that left the part behind reverts), and Control From Here on a part below a decoupler
(the staging race where `ModuleDecouple.WaitAndSwitchFocus` renames the OLD vessel one Update
after the split). The PAW buttons are `KSPEvent`s; the verb invokes the module's own
`BaseEvent`, exactly what the button does. The ISRU / lab buttons let a lane drive a drill
(`MiniDrill`), a converter (`MiniISRU`), a science lab (`Large.Crewed.Lab`) and an experiment the
way a player clicks them, and read the part's module state back.

**Grammar.** `cmd=PartAction button=<undock|decouple|controlfrom|deploy|retract|startconverter|
stopconverter|experiment|labprocess|labtransmit|inspect|radiatoron|radiatoroff|activate|explode|chute|
transfer|servomax|servomin|rotoron|rotoroff|rotorbrake|breakpanel|breakwheel|takedata|collectall|takeall|
jettison|wildbluetransmit|menu|repaint|deploylimit|drainvalve>
[part=<part name>] [event=<event name>]
[converter=<ConverterName>] [experiment=<experimentID>] [all=true] [pid=<persistentId>] [partPid=<part persistentId>]
[resource=<R>] [expectSnapshot=true|false rec=<recordingId> tolerance=<abs>]`, issued in FLIGHT. `button=` REQUIRED, closed,
case-sensitive (`partaction-button-arg-missing` / `-arg-invalid`); `part=` is the part's runtime
name (dot form, `Decoupler.1`), REQUIRED for every button but `undock`
(`partaction-part-arg-missing`), OPTIONAL for `undock`; `converter=` OPTIONAL and only for
`startconverter` / `stopconverter` (on any other button `partaction-converter-arg-unexpected`):
it keeps the converter modules whose `BaseConverter.ConverterName` equals it (exact, ordinal), so
a part with several converters (the Convert-O-Tron's four) names one; `experiment=` OPTIONAL and only
for `experiment` (on any other button `partaction-experiment-arg-unexpected`): it keeps the
`ModuleScienceExperiment` whose `experimentID` equals it, so an EVA kerbal, whose part carries the
surface sample and every EVA kit experiment, names one, and an id no module on the named part
carries is `partaction-experiment-not-found`; `all=` OPTIONAL, closed to
the string `true` (any other value, a TOML bool included since step args are sent with
`str(value)`, is `partaction-all-arg-invalid`), allowed on every button but `undock`,
`decouple` and `controlfrom`, whose one press reshapes or re-points the vessel
(`partaction-all-arg-unexpected`); on `inspect` it reads every part carrying the name; `pid=`
OPTIONAL (absent: the active vessel), Recover's grammar (`partaction-pid-arg-invalid`).
`expectSnapshot=` (the string `true` or `false`, else `partaction-expect-snapshot-arg-invalid`),
`rec=` and `tolerance=` are for `inspect` only: any of them on another button, or `rec=` /
`tolerance=` without `expectSnapshot=true`, is `partaction-snapshot-arg-unexpected`;
`expectSnapshot=true` needs `rec=` (`partaction-expect-snapshot-needs-rec`), a recording id
`RecordingPaths.ValidateRecordingId` accepts (`partaction-rec-arg-invalid`); `tolerance=` is a
plain decimal >= 0 (`partaction-tolerance-arg-invalid`), default 0.01 (ReadVesselResources').
`partPid=` OPTIONAL on every button, a part `persistentId` (`partaction-part-pid-arg-invalid`):
only that part of the vessel is a candidate, so a lane names one of several same-named parts
(a docked vessel's two sets of ore tanks).

**Transfer (2026-11-07, lane MINE-5b).** `button=transfer part=<name> resource=<R>
[partPid=<p>]` is the stock resource transfer a player makes between the tanks of a docked
vessel: every OTHER part of the vessel holding `R` gives, in part order, until the one named part
is full; the amounts move directly (`PartResource.amount`), so the vessel total is unchanged.
`resource=` is REQUIRED on `transfer` (`partaction-resource-arg-missing`) and refused on any
other button (`partaction-resource-arg-unexpected`); `all=` is refused (one destination). The
candidates are the named parts that hold `R` (none: `partaction-resource-not-found`); more than
one is `partaction-part-ambiguous`, so `partPid=` picks the destination. The transfer is planned
before anything changes, and a plan that moves nothing (the destination full, or no other part
holding any) is `partaction-transfer-nothing-moved`, gate-class. The applied line adds
`resource= moved= sources= destBefore= destAfter= destMax=` (F4), and so does the payload.
`amount=<units>` (2026-12-18, the RDK lanes' partial take-back, todo ROUTES-FINISH-1-0-6 A7)
caps the move at that many units: transfer only (`partaction-amount-arg-unexpected`
elsewhere), a plain positive invariant decimal, no sign or exponent
(`partaction-amount-arg-invalid`); absent, the destination fills as before. A capped press
appends ` cap=<F4>` to the applied line (after `destMax=`) and to a `transfer-nothing-moved`
refusal line; the payload is unchanged.

**Servo (2026-11-20, lane SRV-1).** `button=servomax|servomin part=<name>` invokes the named
part's `ModuleRoboticServoHinge` / `ModuleRoboticRotationServo` `MaximumAngleAction` /
`MinimumAngleAction` (a `KSPAction`, not a `KSPEvent`: `module.Actions[name].Invoke(new
KSPActionParam(KSPActionGroup.None, KSPActionType.Activate))`, what a bound action group does),
setting `targetAngle` to the upper / lower soft limit; candidates are those modules whose action
is `active`, `all=true` presses every one, and named parts carrying neither module refuse
`partaction-servo-not-found` (driver-arg). The servo moves over later frames at its
`traverseVelocity`; `state=` reads `servo:target=<F2>`, the commanded angle. A locked servo
ignores the action and stock posts its own message.

**Rotor (2026-11-21, lane SRV-2).** `button=rotoron|rotoroff part=<name>` invokes the named
part's `ModuleRoboticServoRotor` `MotorOnAction` / `MotorOffAction` (BaseServo's `KSPAction`s,
invoked exactly as the servo pair), engaging / disengaging the motor (`servoMotorIsEngaged`);
candidates are the rotor modules whose action is `active`, `all=true` presses every one, and
named parts carrying no rotor refuse `partaction-rotor-not-found` (driver-arg). The rotor spins
up to its `rpmLimit` or down over later physics frames; `state=` reads
`rotor:engaged=0|1 rpmLimit=<F2> torqueLimit=<F2>`, the commanded motor state. A repeated press is a
stock no-op. Stock zeroes a rotor's torque limit (`servoMotorLimit`) in `OnStart` whenever the scene
is FLIGHT (KSP 1.12.5 decompiled), so an engaged motor with no torque never turns (SRV-2's first
flight, 2026-11-21): `rotoron` then also presses the rotor's own `MotorPowerAction`
(`ToggleMotorPower`, which sets the limit to 100), as a player raises the Torque Limit before a
rotor spins, and logs Info `partaction rotor torque raised: button=rotoron pid= part= partId=
action=MotorPowerAction servoMotorLimit=0.00->100.00` (a limit above 0 is kept: Verbose
`partaction rotor torque kept:`; no such action: Warn `partaction rotor torque not raised:`).
`button=rotorbrake part=<name>` (2026-11-21, SRV-2's second flight) presses the rotor's own
`BrakeAction` (the action stock binds to the Brakes group) as `Activate`: a disengaged rotor COASTS
(stock holds it with a drive of 1 toward zero speed, so SRV-2 read 30 RPM three seconds after
`rotoroff`), the brake drives it to zero with `brakeTorque * brakePercentage` (60 on the EM-16) and
it stops. Candidates and refusals are the rotor pair's.
`button=breakpanel|breakwheel part=<name>` (2026-11-23, test-gap batch 4, lane PBR-1) breaks a part
the way physics does, since no player control and no other verb can break a panel or a wheel on a
parked craft: candidates are the named parts' `ModuleDeployablePart` modules not already
`deployState = BROKEN` (solar panels, antennas, deployable radiators) or `ModuleWheelDamage`
modules not yet `isDamaged`; the press calls stock's own `ModuleDeployablePart.breakPanels()` /
`ModuleWheelDamage.DamageWheel()` (KSP 1.12.5 decompiled: the methods the collision, aero-load and
stress checks call; `DamageWheel` is `SetDamaged(true)`), `event=breakPanels` / `DamageWheel`.
Named parts carrying no such module refuse `partaction-deployable-not-found` /
`partaction-wheel-not-found` (driver-arg); an already broken one is `event-unavailable`. For these
two buttons only, `state=` adds `deployable:state=<deployState>` / `wheel:damaged=0|1`, so every
other button's state string is unchanged. `breakPanels()` returns without breaking on a PACKED part,
with the NoCrashDamage cheat on, or on a module with neither a pivot nor a break transform, so a
lane pins `state='deployable:state=BROKEN'` rather than trusting the OK.
`button=takedata|collectall part=<name>` (2026-11-29, todo SCIENCE-DATA-MOVES, lane SDM-1) move science data the
way a player does. `takedata` invokes a `ModuleScienceExperiment`'s own `CollectDataExternalEvent` (the EVA "Take
Data" button, unfocused-only, so `guiActive` is not read): candidates are the named parts' experiments holding data
whose event is `active`; the target vessel is `pid=` (an EVA kerbal takes from ANOTHER vessel), and stock transfers to
the ACTIVE vessel's first `ModuleScienceContainer`, so the active vessel must be an EVA kerbal with a container
(`partaction-takedata-not-eva`). A non-rerunnable experiment with `GameSettings.SCIENCE_EXPERIMENT_SHOW_TRANSFER_WARNING`
set would pop stock's confirm dialog instead of moving the data, so it is refused
(`partaction-takedata-needs-confirm`). `collectall` invokes a `ModuleScienceContainer`'s own `CollectAllAction`
(`KSPAction`, invoked as the servo pair), which gathers every other `IScienceDataContainer` module of that vessel into it;
stock offers it on the active vessel only (`partaction-collect-not-active-vessel`), and named parts carrying no container
refuse `partaction-container-not-found` (driver-arg). `all=` is refused on both (one receiver). The receiving container is
counted around the press: the applied line and payload add `dataBefore=<n> dataAfter=<m>`, and a press after which the
receiver holds no more than before answers ERROR `partaction-science-not-moved` (KSP.log `partaction error reason=`).
`button=jettison part=<name>` (2026-12-28, lane PP-93) presses the `Jettison` event of a shroud, the same name on stock's
`ModuleJettison` and on Decoupler Shroud's `ModuleDecouplerShroud`; a shroud already thrown is `partaction-event-unavailable`.
`button=repaint part=<name>` (2026-12-28, lane PP-158) paints the part through Textures Unlimited's own
`enableTextureSet` and `setSectionColors` on its `KSPTextureSwitch`, the calls Lazy Painter makes: the module's last
texture set, magenta at the first press and yellow on a part that is magenta. A part without that module is
`partaction-event-unavailable`. A test batch cannot do this for a lane: it puts the ship back when it ends.
`button=deploylimit part=<name>` (2026-12-30, lane BAY-1) drags the Deploy Limit slider of an animated part or cargo bay
in one step, by writing `ModuleAnimateGeneric.deployPercent`, the only thing the slider does (stock's `FixedUpdate`
moves the clip): from any limit to 100 percent, from there to 20, then to 0, then to 100 again. Line
`partaction deploy limit: part= pid= percent=<before>-><after>`. A part without the slider (`allowDeployLimit` false)
is `partaction-event-unavailable`.
`button=drainvalve part=<name>` (2027-01-01, lane DRV-1) presses a drain valve's Drain button (`ModuleResourceDrain`): a
shut valve is set to let out everything its tank holds (`TogglePartResource`) and opened (`TurnOnDrain`), an open one is
shut (`TurnOffDrain`). Line `partaction drain valve: part= pid= open=<before>-><after> rate= resources=`. A valve on a
part with nothing to let out is `partaction-event-unavailable`.
`button=takeall part=<name>` (2026-12-27, lane SDM-2) is the EVA kerbal's "Take Data (n)" on a pod or a science
container of the vessel `pid=` names: the `ModuleScienceContainer`'s own `CollectDataExternalEvent`, the same event name
as the experiment's. One press takes the data of EVERY `IScienceDataContainer` module on that part (KSP 1.12.5
decompiled, `TransferToContainer`: only a `CollectOnlyOwnData` container gives its own store alone), so a pod gives its
crew report and its stored results together, where `takedata` takes one experiment's. Stock sets the button live in
`updateModuleUI`, which it runs when the part menu opens and when the container's own store changes, not when an
experiment beside it gains data, so the verb runs that private refresh first and then reads `active`. The gates and the
tail are `takedata`'s (`partaction-takedata-not-eva`, `dataBefore= dataAfter=`, `partaction-science-not-moved`); a part
without a container is `partaction-container-not-found`, one holding nothing `partaction-event-unavailable`. Stock asks
no confirmation on this route, so `takedata-needs-confirm` never applies. No distance check, as on `takedata`: stock
shows the button within the container's `storageRange` only, so a lane presses it from the ladder.
`button=wildbluetransmit part=<name>` (2026-12-28, lane WBI-1) is the Transmit button of a Wild Blue laboratory's
results window (MOLE, Pathfinder): it calls the laboratory's own `TransmitResults()`, found by name, because no
part-menu event sends the science. A part without such a laboratory is `partaction-event-unavailable`. The transmission
runs on for some seconds; `inspect` reads `wildblue:science=<waiting> cycleStart=<UT>`, 0.00 once it was paid.

**Menu (2026-12-28, the frozen kerbal lane).** `button=menu part=<name> event=<event name>` presses the
live part-menu event whose `BaseEvent.name` is exactly that, on the part's own event list or on one of its
modules: the buttons mods add (DeepFreeze puts `Freeze <kerbal>` and `Thaw <kerbal>` on the part, USI's
`CryoFreeze` is a module event). `event=` is REQUIRED on `menu` (`partaction-event-arg-missing`) and
refused elsewhere (`partaction-event-arg-unexpected`); an event that is not there or not live is
`partaction-event-unavailable`. Stock buttons keep their own tokens, whose gates this one does not have.

**Behavior.** Resolves a LOADED, non-ghost vessel (`-no-active-vessel`, `-vessel-not-found`,
`-target-is-ghost`, `-vessel-unloaded`), then collects the candidate buttons: every module on the
named part (or on any part, for an undock without `part=`) whose event for the button
(`Undock`; `Decouple`; `MakeReference`, else `MakeReferenceTransform`; `DeployModule` /
`RetractModule` on `ModuleAnimationGroup`; `StartResourceConverter` / `StopResourceConverter` on
any `BaseConverter`, i.e. a harvester, an ISRU converter or a lab's research;
`DeployExperiment`; `TransmitScience` on `ModuleScienceLab`; `Activate` / `Shutdown` on
`ModuleActiveRadiator` only; `Activate`, "Activate Engine", on `ModuleEngines` only, which
`ModuleEnginesFX` inherits) is `active` and `guiActive`, after the `converter=` filter. Stock
leaves an unignited engine's `Activate` inactive at a PRELAUNCH `OnStart` and sets it active
again on every non-warped `FixedUpdate` (`ThrustUpdate`), so the button is live a frame after
the vessel loads; `Activate()` sets `EngineIgnited` and touches no staging. An undock folds the two ports of a docked pair into one candidate.
Exactly one candidate is pressed; none is `partaction-part-not-found` (a named part the vessel
lacks), `partaction-converter-not-found` (a `converter=` no converter module on the named part
carries, whatever its event state), `partaction-radiator-not-found` (a radiator button on named
parts carrying no `ModuleActiveRadiator`, whatever its event state),
`partaction-engine-not-found` (`activate` on named parts carrying no `ModuleEngines`) or
`partaction-event-unavailable` (no live button: stock shows only the radiator button that changes
`IsCooling`, so `radiatoron` on a cooling radiator lands here, and neither on a deployable
radiator, which its own Extend / Retract drives; likewise `activate` on an ignited engine),
more than
one `partaction-part-ambiguous` (a multi-converter part without `converter=` included, never a
silent first pick). With `all=true` one or more candidates proceed and every one is pressed in
vessel part order, each with the same press as alone; zero refuses exactly as without it. A
press that throws stops the walk: ERROR `partaction-event-threw`, the Error line naming
`presses=<succeeded>/<candidates>`. `labprocess` is the experiment results dialog's "process in lab": its
candidates are the named part's `ModuleScienceExperiment`s holding data (`GetScienceCount() > 0`;
an experiment module with none is `partaction-experiment-no-data`), and the target must be the
ACTIVE vessel (`partaction-lab-not-active-vessel`, checked before any press: stock's
`ExperimentResultDialogPage.UpdatePageLabValue` values the datum against
`FlightGlobals.ActiveVessel`'s lab and situation). Why the press is more than a callback
(KSP 1.12.5, decompiled): the lab stores `ScienceData.labValue` (`ModuleScienceLab.StoreData`
adds it to `dataStored`), whose ONLY writer is `UpdatePageLabValue`, whose only caller is
`ExperimentsResultDialog.SetPage`, and only when the page's lab search found a lab; nothing saves,
loads or copies it. A datum that never went through `SetPage` with a lab aboard (after a load or
an F9, inside the experiment's `dialogDelay`, a page shown before the lab was attached) holds 0,
and a send then stores 0 data while still taking the subject's one lab slot
(`ExperimentData.Add`) and ending the experiment. So each press: (1) uses the dialog's current
page when it is this part's page for the module's OWN datum object (`page.host == part`,
`OnSendToLab` set, `ReferenceEquals(page.pageData, GetData()[0])`; `labRoute=page`), else calls the
experiment's public `ReviewDataEvent()` (its "Review Data" PAW button:
`ExperimentsResultDialog.DisplayResult` opens or re-points the dialog synchronously) and takes
`ExperimentsResultDialog.Instance.currentPage` (`labRoute=review`; not a matching page:
`partaction-lab-page-missing`); (2) calls `page.UpdatePageLabValue()` explicitly (a page that
already existed for the datum is only re-pointed by `DisplayResult`, without `SetPage`) and
refuses `partaction-lab-value-zero` when it is not positive; (3) runs stock's own
`new ScienceLabSearch(vessel, page.pageData)` (the search `sendDataToLab` runs; it reads
`labValue` for the space check) and refuses `partaction-lab-unavailable` when it finds no lab
(the detail names `labError=<SearchError>:labs=,manned=,space=,notResearched=,idle=`); (4) only
then invokes `page.OnSendToLab(page.pageData)` (`event=OnSendToLab`): the experiment's
`sendDataToLab`, then the dialog's `dismissCurrentPage`, which closes the dialog with its last
page. A refusal at (1)-(3) closes what the press opened: the whole dialog
(`ExperimentsResultDialog.Dismiss()`, whose `OnDestroy` keeps every page's data) when none was up
before, the one page the review added through the page's Keep callback when a dialog was up,
nothing on `labRoute=page` (refusal detail `cleanup=None|DismissDialog|KeepPage`). A refusal
before any press of the walk has sent is REJECTED with the typed reason; with `all=true`, a
refusal on a later candidate after earlier presses already sent (their lab slots taken) is the
ERROR `partaction-lab-walk-stopped`, a terminal after the verb acted, its Error line
`partaction error reason=partaction-lab-walk-stopped cause=<typed reason> <detail>` ending in
`presses=<k>/<n>` (not a refusal subkind, not deterministic). Every member
used is public; nothing is reflected. `inspect` presses nothing; its candidate is the
one part carrying the name (`event=` empty). With `expectSnapshot=true rec=<id>` the recording is
resolved first (`RecordingStore.TryFindCommittedRecordingById`, ReadVesselResources'
resolution; none: `partaction-unknown-recording`) and each inspected part (every one with
`all=true`) is compared with the same part in its `VesselSnapshot`: the PART with the live
flight id (`uid`), else the live part persistentId, else the same index and name in a snapshot of
the same part count (a Parsek spawn regenerates both ids and keeps the PART order), else the one
same-name PART carrying a lab (`matchedBy=uid|persistentId|index|name`). The live
`ModuleScienceLab`'s `dataStored` and `storedScience` must lie within `tolerance` of the snapshot
module's, compared at float precision (both are stock float fields and the snapshot holds the
float's round-trip text, so each side is rounded through float first and `tolerance=0` means
exact float equality), and its `ExperimentData` subject set must equal the union of the snapshot module's
EXPERIMENT_DATA `experiment` values. A part without a live lab answers `none`; a lab part with no
snapshot, no mapped PART or a mapped PART without a lab answers `false`
(`reason=no-snapshot|part-not-in-snapshot|no-lab-in-snapshot`). Lines, invariant:
`partaction snapshot rec=<id> partId=<flightID> field=part matchedBy=<by> snapshotIndex=<i>
match=true` (or `field=part matchedBy=<by> match=false reason=<r>`, or `field=part match=none
reason=no-lab-module`), then per field `partaction snapshot rec= partId= field=dataStored|storedScience
live=<F4> snapshot=<F4> diff=<F4> match=true|false` and `... field=experiments live=<n>
snapshot=<n> diff=<symmetric difference> match= onlyLive='<ids>' onlySnapshot='<ids>'`, then
`partaction snapshot complete rec= parts= compared= snapshotParts= tolerance= snapshotMatch=
mismatches='..'` (Warn when false). The answer's `snapshotMatch` folds the parts: `false` if any
is, else `true` if any lab was compared, else `none`. `BaseEvent.Invoke()` runs synchronously, so the
vessel an undock or a decouple creates exists on return: it is the pid present after the call
and absent before. A converter's output, an experiment's data and a lab's processing move on
later frames, so `state=` is the state right after the click (read it again with `inspect`).
Line `partaction applied button= pid= part='..' partId= event= newPid= newName='..'
vessels=N->M activePid= activeName='..' converter='..' state='..' count= packed= warpIndex=
warpRate= ut=`; payload `button pid part partId event newPid newName vesselsBefore vesselsAfter
activePid activeName converter state count packed warpIndex warpRate ut` (the newer fields last,
so every earlier anchor still matches). `packed` is the target vessel's `Vessel.packed` (1 on
rails), `warpIndex` / `warpRate` the stock warp rung and rate and `ut` the game clock, all read
right after the press (`TestCommandPartAction.AppendWarpContext`). `count` is how many
candidates were pressed (inspect: read), 1 without `all=true`; with it `part` / `partId` /
`event` are the first candidate's. `converter` is the given
filter (empty when none); `state` is the target part's relevant modules, in module order, read
after the press and joined by `;` (invariant culture): a converter `<ConverterName>:active=0|1`,
a science lab `lab:storedScience=<F2> dataStored=<F2>`, an experiment `exp:data=<count>`, an
animation group `deployed=0|1`, an active radiator `radiator:cooling=0|1`, an engine
`engine:ignited=0|1` (`ModuleEngines.EngineIgnited`). With `all=true`, `state` is every acted-on part in vessel part
order as `<flightID>:<that part's segments>`, joined by ` | `
(`123:Surface Harvester:active=1;deployed=1 | 456:...`). Names are read at once, so stock's one-Update rename after a
staging split is NOT in them (VN-8 reads it from the save). A `labprocess` line appends
` labRoute=page|review labValue=<F2>` and its payload `labRoute labValue` (one comma-joined entry
per press); an `inspect` line appends ` snapshotMatch=true|false|none` and its payload
`snapshotMatch snapshotMismatches` (`<partId>:<field or reason>`, comma-joined), after the warp
fields.

**Packed (on-rails) vessels.** Nothing refuses a packed vessel: in rails warp a landed vessel
stays LOADED (only `packed`), its part modules and their `KSPEvent`s exist, and the vessel gate
checks `loaded` only, so a press during a `WarpToUT detach=true` warp invokes the same `BaseEvent`
a player's PAW click invokes in warp. Stock applies the click at once (`BaseConverter.IsActivated`,
`ModuleActiveRadiator.IsCooling`, both persistent fields) and simulates the effect itself: a
converter's `FixedUpdate` catches the warped span up from its `lastUpdateTime`, and core heat
drains only into radiators with `IsCooling` set. The answer's `packed=1 warpIndex=<i>` says the
press landed on rails.

**Phases.** SINGLE-PHASE, `RequiresFlight`, default budget (60 s); an exception from the event is
the ERROR `partaction-event-threw`; an `all=true` labprocess walk stopped by a gate after an
earlier send is the ERROR `partaction-lab-walk-stopped`.
The twelve arg reasons are deterministic (`DETERMINISTIC_SEAM_ERROR_REASONS`);
`-converter-not-found`, `-radiator-not-found`, `-unknown-recording` and `-lab-not-active-vessel`
are arg-class but retried like `-part-not-found`, and `-experiment-no-data`, `-lab-page-missing`,
`-lab-value-zero` and `-lab-unavailable` are gate-class. A labprocess press inside the
experiment's `dialogDelay` (between `DeployExperiment` and stock opening the results page) races
stock's delayed `reviewData()`, which reads the module's datum after the send cleared it; a lane
waits for the page before pressing. World-mutating tail role, `recording` post-mission role;
state-mutating for the FlushAndQuit save. Pure half `TestCommandPartAction`, applier
`ParsekTestCommandAddon.PartAction.cs`, mirrored by `PartActionSourceSyncTests`; xUnit
`TestCommandPartActionTests` and `TestCommandPartActionLabTests`. Lanes:
`VN-4-dock-undock-rename` (undock), `VN-6-ts-rename-then-decouple` (decouple),
`VN-8-control-part-leaves-staging` (controlfrom + decouple).

#### RevertToLaunch (additive; stock's Revert to Launch outside a Re-Fly)

**Why.** The plain revert (load kind StockRevert, the `MemoryUndoRevertedFlight` cell of the
`VesselNames` policy row) had no driver: `ReFlyRevert` refuses `reflyrevert-no-session`
outside a Re-Fly, and the only other caller of `FlightDriver.RevertToLaunch` is the isolated
in-game `RevertFlow` cell, which restores its batch baseline afterwards.

**Grammar.** `cmd=RevertToLaunch [target=launch|prelaunch]`, issued in FLIGHT. `target` is
optional and defaults to `launch`; any other value refuses `reverttolaunch-target-arg-invalid`
(deterministic, arg-class).

**Behavior.** Refuses a live Re-Fly marker (`reverttolaunch-refly-session`: the prefix would
answer with Parsek's Re-Fly dialog, which is `ReFlyRevert`'s job) and a flight stock offers no
Revert to Launch in (`reverttolaunch-unavailable`: `FlightDriver.CanRevertToPostInit` false, no
`PostInitState`, or the game's `CanRestart` off; loading a PRELAUNCH vessel sets
`CanRevertToPostInit`). Otherwise it logs `reverttolaunch start pid= name='..' situation=
recording= hasActiveTree=` and calls `FlightDriver.RevertToLaunch()`, the Esc menu option's
callback, so stock fires `OnRevertToLaunchFlightState` and reloads the post-init flight state.
It completes once a NEW flight is ready (LoadGame's flight-ready rule: a `ParsekFlight` other
than the starting one that observed its `onFlightReady`, and an unpacked active vessel): line
`reverttolaunch complete pid= name='..' situation= elapsed=`, payload `scene activePid
activeName situation`.

**Phases.** TWO-PHASE, `RequiresFlight`, 180 s (`DeferralBudget.RevertToLaunchSeconds`, the
`LaunchFromEditor` size: a flight bootstrap that reads no save; NOT a `DEFERRED_SEAM_VERB`).
Dispatch refuses it over a LoadGame in flight or a merge journal (the `ExitToSpaceCenter` pair).
ERRORs: `reverttolaunch-threw`, `revert-failed-returned-to-menu`, `revert-timeout`. Both REJECTED
reasons are gate-class. World-mutating tail role, `recording` post-mission role. Pure half
`TestCommandRevertToLaunch`, applier `ParsekTestCommandAddon.RevertToLaunch.cs`, mirrored by
`RevertToLaunchSourceSyncTests`. Lane: `VN-5-stock-revert-cancels-rename`.

**`target=prelaunch` (Revert to VAB / SPH).** Added 2026-10-31 for the test-gap audit's B5.
Calls `FlightDriver.RevertToPrelaunch(ShipConstruction.ShipType)`, the Esc menu option's
callback: stock writes its `PreLaunchState` to persistent.sfs, fires
`OnRevertToPrelaunchFlightState` and starts the editor, whose `EditorDriver.Start` reloads that
file. Gate, in order: a live Re-Fly marker (`reverttolaunch-refly-session`), then the four
conditions `PauseMenu.drawStockRevertOptions` offers the option under, `CanLeaveToEditor`,
`FlightDriver.CanRevertToPrelaunch`, a ship config and a VAB / SPH ship type
(`reverttolaunch-prelaunch-unavailable`, gate-class: only a flight launched from the editor has
it). Start line `reverttolaunch start target=prelaunch pid= ... facility=<VAB|SPH>`. It
completes in EDITOR once the editor is up and settled for `TestCommandEditorRoute.MinSettleFrames`
frames and the revert's OnLoad consumed `RevertDetector.PendingKind` (so the revert branch ran):
line `reverttolaunch complete target=prelaunch facility= ship='..' elapsed=`, payload `scene
facility ship`. MAINMENU and the budget end it with the same ERRORs as the launch target. Lane:
`REV-1-revert-to-vab-in-rewound-timeline`.

#### DriveVessel (additive; D4 `hysteresis`, a rover that moves on the surface)

**Why.** EnvironmentDetector's debounced `SurfaceStationary -> SurfaceMobile` transition needs a
vessel LANDED or SPLASHED above 0.1 m/s for more than 3.0 s while a recording is live. No other
verb moves a vessel along the ground: a lit launch leaves the pad at once (the immediate
Atmospheric branch), and `SpinVessel` only rotates.

**Grammar.** `cmd=DriveVessel wheelThrottle=<f> seconds=<s>`, issued in FLIGHT. `wheelThrottle`
is a finite invariant-culture float in [-1, 1] and not 0 (`drivevessel-throttle-arg-missing` /
`-invalid`); `seconds` is GAME seconds in (0, 30] (`drivevessel-seconds-arg-missing` /
`-invalid`). All four arg refusals are deterministic. An optional `maxSpeed=<m/s>` in (0, 10]
(`drivevessel-maxspeed-arg-invalid`; 2026-12-28, lane RVR-36) holds the throttle only below that
speed: a rover at 28 m/s spins round when the brakes go on, one at 6 m/s keeps its line, so it
can be driven back to its place.

**Behavior.** Refuses with no active vessel (`drivevessel-no-active-vessel`), a packed or unloaded
one (`drivevessel-vessel-packed`), one not LANDED / SPLASHED / PRELAUNCH
(`drivevessel-not-on-surface`; PRELAUNCH since 2026-12-24, for a rolled-out rover, MINE-17) and one
with no `ModuleWheelMotor` (`drivevessel-no-wheel-motor`); these are gate-class. Otherwise it
releases the Brakes action group when it is on, subscribes a `Vessel.OnFlyByWire` callback that
sets `FlightCtrlState.wheelThrottle` every physics frame (stock's `FlightInputHandler` feeds the
vessel's input chain, and `ModuleWheelMotor` reads `wheelThrottle + wheelThrottleTrim`; the motors
still need ElectricCharge), and logs `drivevessel start: vessel= pid= situation= wheelThrottle=
seconds= wheelMotors= brakesWereOn= startUT= srfSpeed=`. The callback samples the maximum
srfSpeed and integrates the path (`srfSpeed * fixedDeltaTime`).

**Phases.** TWO-PHASE, `RequiresFlight`, default 60 s budget, world-mutating tail role,
`recording` post-mission role. The completion runs once `seconds` of game time have passed:
OK when the maximum srfSpeed reached 0.5 m/s (`drivevessel end: outcome=moved ...`, payload
`moved gameSeconds maxSrfSpeed pathMeters displacementMeters situation`), else ERROR
`drivevessel-did-not-move`; a vessel that went DEAD, unloaded or packed is ERROR
`drivevessel-vessel-lost`, and a span the wall budget cannot cover is ERROR `drivevessel-timeout`.
`ClearTwoPhase` always removes the callback and restores the Brakes, so no exit path leaves the
throttle held. Pure half `TestCommandDriveVessel`, applier `ParsekTestCommandAddon.DriveVessel.cs`,
mirrored by `DriveVesselSourceSyncTests`. Lane: `RVR-21-rover-drive-surface-hysteresis`.

**Settle mode (2026-10-22, todo RVR-21-START-SPEED-ABOVE-STATIONARY).** `cmd=DriveVessel
settleBelow=<m/s> seconds=<s>` in place of `wheelThrottle=`: `settleBelow` is a finite
invariant-culture float in (0, 0.1], the SurfaceStationary bound (`drivevessel-settle-arg-invalid`),
and giving it with `wheelThrottle` is `drivevessel-settle-arg-conflict`; both are deterministic.
The gate is the drive's minus the wheel-motor check. It touches no control (no callback, the
Brakes as they are), logs `drivevessel settle start: vessel= pid= situation= settleBelow=
seconds= brakesOn= startUT= srfSpeed=`, and the completion samples srfSpeed every poll: OK once
it has stayed below `settleBelow` for 0.5 game s (`drivevessel settle end: outcome=settled ...`,
payload `settled gameSeconds srfSpeed situation`), ERROR `drivevessel-did-not-settle` once the
game clock covered `seconds` with the vessel still moving, and the drive's vessel-lost / timeout
terminals otherwise. A lane puts it before `StartRecording` so the recorder's environment
hysteresis initializes SurfaceStationary.

**Dock mode (2026-11-07, lane MINE-5b, todo MINING-ISRU-UNTESTED-END-TO-END).** `cmd=DriveVessel
wheelThrottle=<t> seconds=<s> untilDocked=true [maxSpeed=<m/s>]` drives into a docking port on
the surface. `untilDocked` is closed to the string `true` (`drivevessel-dock-arg-invalid`) and
cannot pair with `settleBelow` (`drivevessel-dock-arg-conflict`); `maxSpeed` is a finite
invariant-culture float in (0, 1], default 0.25 (`drivevessel-maxspeed-arg-invalid`); a settle
and a crash drive take none (`drivevessel-maxspeed-arg-unexpected`); all deterministic. The gate adds
`drivevessel-no-docking-port` (no `ModuleDockingNode` on the vessel whose FSM state is `Ready`,
gate-class). The callback holds the throttle at 0 while srfSpeed is above `maxSpeed` (stock's
capture refuses a relative speed above `captureMaxRvel`, 0.3 m/s for the stock ports), and a
`GameEvents.onPartCouple` hook marks the dock when either side of the couple is one of the Ready
ports captured at the start (stock fires it inside `Part.Couple`, before the merge, so the
partner's vessel is still its own: `drivevessel dock couple: port= partnerPart= partnerPid=
partnerName= ut=`). The completion checks the couple first: OK `docked=true gameSeconds=
maxSrfSpeed= pathMeters= dockUT= partnerPid= partnerName= activePid= activeName= activeParts=`
(`drivevessel dock start:` / `drivevessel dock end: outcome=docked ...`); `seconds` of game time
with no couple is ERROR `drivevessel-did-not-dock`, so a lane whose geometry misses reads a fast
driver INVALID, not a PARSEK-FAIL. The hook is removed and the Brakes restored on every exit;
when the driven vessel did not survive the dock (it was the absorbed side) the Brakes go back
on the active vessel.

**Crash mode (2026-11-16, lane RVC-1, todo NEXT-TESTS-TO-BUILD-2026-11-11 item 3a).**
`cmd=DriveVessel wheelThrottle=<t> seconds=<s> untilCrash=true` drives into another vessel on
the surface. `untilCrash` is closed to the string `true` (`drivevessel-crash-arg-invalid`) and
cannot pair with `settleBelow` or `untilDocked` (`drivevessel-crash-arg-conflict`); both are
deterministic. The gate is the drive's. A `GameEvents.onPartDie` hook (stock fires it inside
`Part.Die`, after `Part.explode` on an impact, while the part still names its vessel) counts
every part death during the drive, split into the driven vessel's own parts (their `flightID`s
at the start) and every other part; the first one is the crash: `drivevessel crash hit: part=
partPid= vesselPid= vesselName= own= impactSrfSpeed= ut=`, where `impactSrfSpeed` is the driven
vessel's surface speed sampled by the fly-by-wire hook in the physics frame before the death.
From then on the callback writes a zero throttle, so the wheels stop pushing the wreck. The
completion checks the crash first, so a crash that destroyed the driven vessel itself still
ends OK `crashed=true gameSeconds= maxSrfSpeed= impactSrfSpeed= pathMeters= crashUT=
firstPart= firstPartVesselPid= ownPartsLost= otherPartsLost= activePid= activeName=`
(`drivevessel crash start:` / `drivevessel crash end: outcome=crashed ...`); `seconds` of game
time with no part death is ERROR `drivevessel-did-not-crash`, so a drive that misses its target
reads a fast driver INVALID. The hook is removed and the Brakes restored on every exit, except
on a driven vessel the crash destroyed or unloaded.
Flown on RVC-1 2026-11-17 (`_1411`, `_1531`, `_1534_a2`): a rover driven at full throttle into
another rover hits it at about 15 m/s and pushes it without breaking a part on either, so the
mode ended OK only once, on a later terrain wreck, and ERROR `drivevessel-did-not-crash` twice.
RVC-1 now drives a plain timed run and destroys its parts with `PartAction button=explode`; no
lane flies the crash mode.

#### ReadVesselResources (additive; the tank read, roadmap TC-1)

**Why.** Every lane before it checked Parsek's own log lines about resources; none read a tank.
A conservation claim (what one vessel lost, another gained) needs the game's own numbers.

**Grammar.** `cmd=ReadVesselResources pid=<p1,p2,..>` or `rec=<id1,id2,..>` (exactly one of the
two, at most 8 targets; `readvesselresources-target-arg-missing` / `-target-arg-conflict` /
`-pid-arg-invalid` / `-rec-arg-invalid` / `-too-many-targets`), optional `resources=<R1,R2>`
(the resources the lines and payload report; default every resource the targets hold),
`expect=<R:amount;R:amount>` (invariant decimals, at least 0, no repeats), `tolerance=<t>`
(default 0.01) and `expectSnapshot=true|false` (only with `rec=`; `-expect-snapshot-needs-rec`).
Every arg refusal is deterministic.

**Behavior.** SINGLE-PHASE and read-only, `RequiresVesselListScene` (FLIGHT, Space Center,
Tracking Station; Defer elsewhere). A `pid=` target must be a live non-ghost vessel
(`readvesselresources-vessel-not-found`, `-target-is-ghost`). A `rec=` target names a committed
recording (`readvesselresources-unknown-recording`) and reads the vessel it spawned
(`SpawnedVesselPersistentId`); a recording whose vessel is not live is NOT a refusal, it is
`found=false` and counts in `missing=`, because that is a Parsek outcome a lane must be able to
red on. A loaded vessel is read from its parts' `PartResource`s, an unloaded one from its proto
part snapshots. It logs one `readvesselresources vessel index= rec= found= pid= name= loaded=
parts= R=amount/max ...` line per target, one `readvesselresources total vessels= R=amount/max`
line, one `readvesselresources expect resource= expected= actual= diff= tolerance= match=` line
per expectation (a missing vessel fails every one), one `readvesselresources snapshot rec= pid=
resource= live= snapshot= diff= match=` line per vessel and resource with `expectSnapshot=true`
(each vessel against its recording's `VesselSnapshot`; ElectricCharge and IntakeAir are never
compared, they change with time), and `readvesselresources complete vessels= missing=
uidCollisions= uidDigest= match= snapshotMatch=` (Info when clean, Warn otherwise).
`uidCollisions` counts the targets' part uids (`flightID`) also held by another live non-ghost
vessel; `uidDigest` is an FNV-1a digest of the targets' sorted uids. A mismatch is an OK answer
carrying `match=false`, never a refusal, so a lane gates it with a `forbidden` regex as
PARSEK-FAIL instead of reading a driver INVALID that a retry would hide (the `ListHandles
expectDigest` precedent). The payload carries `vessels pids names loaded parts uidDigest
uidCollisions missing resources`, `<R>` / `<R>Max` per reported resource, and `match mismatches
snapshotMatch snapshotMismatches` (`match` / `snapshotMatch` read `none` when not asked). Inert tail role, `recording`
post-mission role. Pure half `TestCommandReadVesselResources`, applier
`ParsekTestCommandAddon.ReadVesselResources.cs`, mirrored by `ReadVesselResourcesSourceSyncTests`.
The offline half is `harness/lib/resourceq.py` (snapshot sidecar decode, dock-window
conservation). Lane: `RC-1-docked-transfer-rewind-tanks`.
#### CrewTransfer (additive; crew moved inside a docked pair)

**Why.** A kerbal moved between two crewed parts of one vessel (the two pods of a docked pair) is
how a player hands crew over before an undock; nothing else in the seam moves a kerbal between
parts, and a roster write would skip the stock events Parsek's crew bookkeeping sees.

**Grammar.** `cmd=CrewTransfer kerbal=<full name> part=<runtime part name>`, issued in FLIGHT. Both
args are REQUIRED (`crewtransfer-kerbal-arg-missing` / `-part-arg-missing`, deterministic).
`part=` is the dot-form runtime name of the destination; exactly one of stock's valid destinations
for that kerbal must carry it, so two identical pods are told apart by the source being one of them.

**Behavior.** Refuses with no active vessel (`crewtransfer-no-active-vessel`), a packed or unloaded
one (`-vessel-not-ready`), a kerbal in none of its parts (`-kerbal-not-aboard`) and another stock
item transfer open (`-transfer-running`); then opens stock's transfer
(`CrewTransfer.Create(srcPart, crew, onDismiss)`, which builds the same valid-destination list the
highlighted-part prompt shows) and picks the destination: several valid matches is
`-part-ambiguous`, a matching part that is full or refuses transfers is `-transfer-unavailable`, no
matching part is `-part-not-found` (the prompt is dismissed on every refusal). It logs
`crewtransfer start kerbal='..' pid= from= fromId= to= toId= valid=` and selects the part through
the transfer's own protected `OnPartSelect(Part)` (the click on a highlighted part): stock fires
`onCrewTransferSelected`, moves the kerbal, fires `onCrewTransferred` and `Vessel.CrewWasModified`,
and one frame later dismisses itself with `ItemMoved`. A veto from an `onCrewTransferSelected`
handler is ERROR `crewtransfer-vetoed`; an exception is ERROR `crewtransfer-threw`.

**Phases.** TWO-PHASE, `RequiresFlight`, default 60 s budget, world-mutating tail role, `recording`
post-mission role. OK once the dismiss came with `ItemMoved` and the kerbal sits in the destination:
line `crewtransfer applied kerbal='..' pid= from= fromId= to= toId= crewFrom= crewTo=`, payload in
that key order. Otherwise ERROR `crewtransfer-timeout`. `ClearTwoPhase` dismisses any open prompt,
which holds a control lock. Pure half `TestCommandCrewTransfer`, applier
`ParsekTestCommandAddon.CrewTransfer.cs`, mirrored by `CrewTransferSourceSyncTests`.

#### CycleVessel (additive; GC-4, the stock vessel cycle and a loaded ghost marker)

**Why.** Inside physics range a ghost's map marker (a `GhostMapPresence` ProtoVessel) is a LOADED
vessel of the recorded type, and decompiled `VesselSwitching.Update` (the only reader of
`FOCUS_PREV_VESSEL` / `FOCUS_NEXT_VESSEL`) collects every loaded vessel that is not the active one,
not a `DeployedSciencePart` and not `vesselType <= SpaceObject`, then switches with
`ForceSetActiveVessel`. GC-4 (PR #2156) fronts it with `VesselCycleReFlySwitchPatch` and backs it
with `GhostVesselForceSwitchPatch`; no seam can press a key, so neither was ever flown.

**Grammar.** `cmd=CycleVessel direction=next|prev [forceGhost=true|false] [key=true|false]`, issued
in FLIGHT.
`direction=` is REQUIRED and exact (`next` is `]`, `prev` is `[`; `cyclevessel-direction-arg-missing`
/ `-direction-arg-invalid`, deterministic); `forceGhost=` is `true` / `false` (case-insensitive,
`cyclevessel-forceghost-arg-invalid`, deterministic), absent means false; `key=` the same (`cyclevessel-key-arg-invalid`, deterministic,
also for `key=true` together with `forceGhost=true`).

**The key itself (`key=true`, 2026-12-27).** A press the Prefix leaves to stock switches nothing
under the plain verb, and that is the player's ordinary press: two ships in range and nothing to drop.
`key=true` makes the press stock's own: `CycleKeyInputPatch` (automation only, `Prepare` gated on the
seam env var like `EvaMoveInputPatch`), a Postfix on `KeyBinding.GetKeyDown(bool)`, answers true for
the one armed binding (`GameSettings.FOCUS_NEXT_VESSEL` / `FOCUS_PREV_VESSEL`) unless that binding is
input-locked, and the applier calls the live `VesselSwitching`'s `Update` by reflection. Parsek's
Prefix reads the key, runs `RunCycle(prev, null)`, and stock's own Update then switches
(`ForceSetActiveVessel` + `ResumeVesselCtrlState`), in the order of a real press. Lines `cyclevessel
key press direction= active= vessel=` and the result line with `outcome=key-press detail=key-read`
(`key-not-read` when nothing read the key as down) and `before= after= switched=`; the candidate
fields are empty. No `VesselSwitching` in the scene is REJECTED `cyclevessel-no-stock-switcher`
(gate-class).

**Behavior.** Refuses with no active vessel (`cyclevessel-no-active-vessel`, gate-class). Otherwise
logs `cyclevessel press direction= active= vessel= forceGhost=`, runs the game-mode gate and then
`VesselCycleReFlySwitchPatch.RunCycle(previous, report)`, the Prefix's own body after its key read:
the Prefix itself is now `key read -> CheckInert -> RunCycle(prev, null)`, and the report (null on
the key path) is the only difference. A press the Prefix handles (a ghost marker or a
Re-Fly-refused candidate dropped) switches exactly as a key press does, logging the Prefix's own
lines (`Vessel cycle skipped N ghost marker(s) ...` Verbose, `Vessel cycle found only ghost map
markers (N) - no switch` Info). A press the Prefix leaves to stock (nothing dropped, an empty
candidate list, or one of stock's early returns: `map-view`, `switch-locked`, `paused`, `no-game`,
`not-flight`, `switch-near-off`) moves nothing under the seam, because stock's Update finds no key
down; `stockWouldPick=` names what stock's final step would take from the unfiltered list. With
`forceGhost=true` the verb then calls `FlightGlobals.ForceSetActiveVessel` on the first ghost
marker among the press's candidates and logs `cyclevessel forceGhost: ForceSetActiveVessel(ghost
pid= vessel=) returned= activeBefore= activeAfter= result=`; the backstop answers with its own
`Refused ForceSetActiveVessel to ghost map vessel '..' pid=..` Info line. Since todo
GHOST-MAP-VESSEL-NEVER-LOADED (2026-12-05) a ghost map marker is never loaded, so it never reaches
stock's candidate list (`CollectStockCandidates` admits only loaded vessels): on a live host a
press reads `ghostPids=none ghostsDropped=0` and `forceGhost=true` answers `no-ghost`; the drop
and the backstop stay as belts, pinned headlessly, and lane GC-4 now pins the never-seen shape. A press that lands on a
vessel needing the map Switch-To's pre-switch handling (an armed switch segment focused on another
vessel, or a live recording and a loaded, separately committed target; owner ruling 2026-11-18)
answers `outcome=pre-switch-handoff`, `picked=` that vessel and `detail=auto-resolved` (the Merge /
Discard handler already merged or discarded the recording and switched, so `after=` is the target
unless the handler refused), `detail=dialog-open` (the dialog's buttons switch; `after=` is
`before=`) or `detail=refused-not-clear-to-save` (stock was not clear to save: refused like the map
Switch-To, nothing committed, `after=` is `before=`, plus `pre-switch refused: vessel cycle press
needs case=`), logging `Vessel cycle handed to pre-switch handling: targetPid= take= directRoute=`.

**Phases.** SINGLE-PHASE (decompiled `FlightGlobals.setActiveVessel` sets `activeVessel` inside the
call for a loaded target), `RequiresFlight`, default 60 s budget, world-mutating tail role,
`recording` post-mission role. OK payload in this order: `direction outcome detail before after
switched candidates candidatePids ghostPids ghostsDropped refusedDropped leftToStock picked
stockWouldPick stockWouldPickGhost forceGhost forceGhostPid`; `outcome` is one of `stock-early-return
no-active-vessel no-candidates left-to-stock only-ghosts only-refused switched set-active-fallback
pre-switch-handoff inert key-press`, `forceGhost` one of `skipped no-ghost refused switched unexpected`, pid lists comma-joined
in stock's candidate order (`none` when empty). Line `cyclevessel result` plus the payload as
`key=value`. Pure half `TestCommandCycleVessel`, applier `ParsekTestCommandAddon.CycleVessel.cs`,
mirrored by `CycleVesselSourceSyncTests`.

#### PlaceBeside (additive; the active vessel put beside another in orbit)

**Why.** A rescue contract's stranded pod sits in low orbit, and a lane that boards its kerbal
onto the player's craft needs the two side by side. Flying a rendezvous is minutes of autopilot
the lane does not test. Stock already has the shortcut: the Alt+F12 cheat menu's Set Orbit
"Rendezvous" page calls `FlightGlobals.SetShipOrbitRendezvous(target, relPosition, relVelocity)`
(decompiled), which puts the ACTIVE vessel on rails at the target's orbital position plus the
offset (in the basis cross(velocity, normal) / velocity / normal) with the target's velocity plus
the relative one, through stock's own `PrepForOrbitSet` / `PostOrbitSet`.

**Grammar.** `cmd=PlaceBeside targetPid=<persistentId> | crew=<full kerbal name>
distance=<m>`, issued in FLIGHT. Exactly one selector (`placebeside-target-arg-missing` /
`-target-arg-conflict`); `targetPid=` a positive uint (`-target-pid-arg-invalid`); `crew=` names
the one vessel carrying that kerbal, ordinal (a contract's pod, whose pid no spec can know);
`distance=` REQUIRED, metres in [2, 200] (`-distance-arg-missing` / `-distance-arg-invalid`). The
five arg reasons are deterministic.

**Behavior.** Refuses with no active vessel (`placebeside-no-active-vessel`), and an active vessel still
packed on the ground (`placebeside-still-packed-on-the-ground`, added 2026-12-31: stock unpacks a ship just
rolled out with the orbit it was given, its position turns NaN and stock deletes it; wait a few seconds of
game time after `LaunchFromEditor`). Collects every live
vessel that is not a Parsek ghost map vessel and picks the target: none matches
(`-target-not-found`), two carry the kerbal (`-target-ambiguous`), the match is the active vessel
(`-target-is-active`), or it is not ORBITING / SUB_ORBITAL / ESCAPING (`-target-not-in-flight`);
all gate-class. Otherwise calls `SetShipOrbitRendezvous(target, (0, distance, 0), zero)`: the
active vessel `distance` metres AHEAD along the target's velocity with the target's velocity, and
logs `placebeside applied: vessel= pid= target= targetPid= targetSit= distance= before= ut=`
(`before=` the metres between the two before the move); a refusal logs `placebeside rejected
reason=`.

**Phases.** SINGLE-PHASE (the orbit is set inside the call; stock packs the vessel until physics
resumes, so a lane waits to `settleUT` before the next physical step), `RequiresFlight`, default
60 s budget, world-mutating tail role, `recording` post-mission role. OK payload in this order:
`pid targetPid target distance ut settleUT` (`settleUT = ut + 5`). Pure half
`TestCommandPlaceBeside`, applier `ParsekTestCommandAddon.PlaceBeside.cs`, xUnit
`TestCommandPlaceBesideTests`, mirrored by `PlaceBesideSourceSyncTests`.

#### CleanVessel (additive; stock's auto-clean, a recovery during a live Re-Fly)

**Why.** A recovery made while a Re-Fly session is live is noted on the session marker and
reaches the ledger only on Merge (todo ABANDONED-STAGE-CRASH-PASS-SKIPPED-RECOVERY). No other
verb can make one: the post-flight `Recover`, `TrackingStationRecover` and `KscMarkerRecover`
all need the flight to end, which concludes the session through the Merge / Discard modal
first, and kRPC's `Vessel.Recover()` refuses a vessel that is not landed. Stock does make one
in FLIGHT: `Vessel.Update` calls `Vessel.Clean(autoCleanReason)` on an unloaded vessel
`FlightState` marked `SetAutoClean` (debris landed at the Space Center or a launch site).
`ProtoVessel.Clean` (decompiled KSP 1.12.5) fires `onVesselRecovered(pv, true)` when the
vessel's reference body is the home world (stock's `quick` flag, so no recovery dialog),
removes the proto vessel from `FlightState` and destroys the vessel, all inside the call;
away from the home world it removes the vessel with no event; a loaded vessel is unloaded
first and the active vessel is left alone.

**Grammar.** `cmd=CleanVessel pid=<persistentId> guid=<launch guid>`, issued in FLIGHT. Both
REQUIRED: `pid=` is Recover's parse (`cleanvessel-pid-arg-missing` / `-pid-arg-invalid`),
`guid=` the vessel's `Vessel.id` in any `Guid` format, not the empty guid
(`-guid-arg-missing` / `-guid-arg-invalid`). A `persistentId` is craft-baked, so the vessel is
named by both. The four arg reasons are deterministic.

**Behavior.** Finds the real (non-ghost) vessel with the pid and refuses, in this order, before
any side effect: none and the pid is a ghost map vessel (`cleanvessel-target-is-ghost`), none
(`-vessel-not-found`), its `Vessel.id` is another launch (`-launch-mismatch`), the far watch's
camera drone (`-target-is-drone`), the active vessel (`-target-is-active`), a loaded vessel
(`-target-loaded`), a reference body that is not the home world (`-not-home-world`); all
gate-class. Otherwise logs `cleanvessel cleaning pid= guid= vessel= situation= body= altitude=
ut=` and calls `Vessel.Clean("Parsek test seam CleanVessel")`, the auto-clean's own call. It
listens to `onVesselRecovered` for that launch guid (`cleanvessel observed onVesselRecovered
pid= guid= vessel= quick=`). Post-clean ERROR: `cleanvessel-not-recovered` (no event within 30
frames), `-not-removed` (recovered but still in `FlightGlobals.Vessels` 30 frames later),
`-returned-to-menu`, `-timeout`. Parsek's own recovery handler runs inside the event: during a
Re-Fly it logs `Committed predicted-ending recovery deferred for guid=` and notes the recovery
on the session marker.

**Phases.** TWO-PHASE (OK once the recovery was observed, the vessel is gone and 2 frames have
passed, in a loaded FLIGHT scene), `RequiresFlight`, default 60 s budget, refused while a load
or a merge journal is in flight (`load-in-flight`, `merge-journal-in-flight`), world-mutating
tail role, `recording` post-mission role. OK payload in this order: `pid guid vessel situation
recovered quick ut` (`ut` the recovery UT). Lines `cleanvessel complete pid= guid= vessel=
quick= elapsed=`, `cleanvessel rejected reason=` (Warn) / `cleanvessel error reason=` (Error).
Pure half `TestCommandCleanVessel`, applier `ParsekTestCommandAddon.CleanVessel.cs`, xUnit
`TestCommandCleanVesselTests`, mirrored by `CleanVesselSourceSyncTests`
(`CLEANVESSEL_REASONS`, `validate_clean_vessel_step`).

#### CheatTeleport (additive; a player Set Orbit teleport through the teleport test mode)

**Why.** The teleport test mode (`docs/dev/design-teleport-test-mode.md`) takes over a teleport
only when a stock player entry point called it: the Alt+F12 Set Orbit / Rendezvous / Set Position
buttons and the console's `/rendezvous` open a player scope around their own body, and the
`FlightGlobals` intercepts act only inside it. A direct `SetShipOrbit` (PlaceBeside) stays outside
it on purpose. A lane needs the player path to drive the dialog, the entry, the inert reload, the
replay and the return.

**Grammar.** `cmd=CheatTeleport op=orbit body=<body name> sma=<metres> [confirm=0|1]`, issued in
FLIGHT. `op=orbit` is the Set Orbit page with eccentricity, inclination and the angles 0 (a
circular equatorial orbit). Arg reasons (deterministic): `cheatteleport-op-arg-missing` /
`-op-arg-invalid`, `-body-arg-missing`, `-sma-arg-missing` / `-sma-arg-invalid` (not a positive
finite invariant-culture number), `-confirm-arg-invalid`. `confirm` defaults to 0.

**Behavior.** Refuses, gate-class, before any side effect: no active vessel
(`cheatteleport-no-active-vessel`), no body of that `bodyName` / `name` (`-body-not-found`), an
`sma` not above the radius plus the atmosphere depth (`-sma-below-surface`), Parsek inert in this
game (`-not-intercepted`: the intercept would let stock teleport at once). Otherwise opens
`CheatTeleportPlayerScope` with the label `Set Orbit button (seam)` and calls
`FlightGlobals.fetch.SetShipOrbit(bodyIndex, 0, sma, 0, 0, 0, 0, 0)` in a try / finally that
closes it. A refusal at the intercept (rule 7) answers REJECTED `cheatteleport-refused`; a call
that opened no dialog `-not-intercepted`. It logs `cheatteleport intercepted: dialog=shown vessel=
op= body= bodyIndex= sma= confirm= ut=`. `confirm=0` answers OK at once with the dialog left open.
`confirm=1` finds `ParsekCheatTeleportConfirm`, presses its `Teleport` button through
`DialogGUIButton.OptionSelected` (`cheatteleport confirm pressed: button= outcomeSeq=`) and polls
`CheatTeleportTestMode.OutcomeSeq` / `LastOutcome`: `replayed` answers OK; `refused:<reason>`
ERROR `cheatteleport-entry-refused`; `entry-failed:<what>` or `intent-dropped:<verdict>`
`-entry-failed`; `replay-failed:<why>` or `replay-gave-up` `-replay-failed`; the main menu
`-returned-to-menu`; the budget `-timeout`. A dialog or button not found is ERROR
`-dialog-missing` (the dialog is dismissed).

**Phases.** TWO-PHASE with `confirm=1` (single-phase with `confirm=0`), `RequiresFlight`, 240 s
(`TestCommandCheatTeleport.BudgetSeconds`, unmeasured), refused while a load or a merge journal
is in flight, world-mutating tail role, `recording` post-mission role. OK payload in this order:
`op body sma dialog confirmed`, plus `outcome vessel ut` when confirmed. Lines `cheatteleport
complete: outcome= vessel= ut= elapsed=` / `cheatteleport failed: reason= ...` (Error),
`cheatteleport rejected reason=` (Warn). Pure half `TestCommandCheatTeleport`, applier
`ParsekTestCommandAddon.CheatTeleport.cs`, xUnit `TestCommandCheatTeleportTests`, mirrored by
`CheatTeleportSourceSyncTests` (`CHEATTELEPORT_REASONS`, `validate_cheat_teleport_step`).

**op=orbit-direct** (additive, 2026-12-09, todo CHEAT-TELEPORT-ONRAILS-CROSSBODY-SPLIT-V4, lane
CHEAT-3). The same `FlightGlobals.fetch.SetShipOrbit(bodyIndex, 0, sma, 0, 0, 0, 0, 0)` call made
OUTSIDE the player scope, which is what another mod's direct call is: no intercept and no dialog,
stock moves the active vessel, the game stays on the timeline, and Parsek's `PostOrbitSet` postfix
hands the teleport to the recorder (`FlightRecorder.OnCheatTeleport`, the cross-body marker). It
shares the arg reasons and the active-vessel, body and `sma` refusals; `confirm=1` is refused
`cheatteleport-confirm-arg-invalid` (no dialog to press); the inert refusal does not apply (the
call is made before it, as a mod's would be). SINGLE-PHASE: once the call returns it logs
`cheatteleport direct: stock SetShipOrbit ran outside the player scope vessel= from= to=
bodyIndex= sma= ut=` (Info) and answers OK with the payload `op body sma vessel from to ut`
(`from` / `to` the active vessel's main body before and after the call).
The optional `axisUT=<date>` (2026-12-27, lane RACE-36) says when the ship crosses the direction the orbit's angles
are counted from (without it that is now, the mean anomaly 0), so a lane that knows where another ship is can be put
at a fixed distance from it whatever the frame its step runs in. Refused `cheatteleport-axisut-arg-invalid` when it is
no finite number or the op is `orbit`.
The optional `inc=<0 to 180>` and `lan=<degrees>` (2026-12-27, lane RACE-50) tilt that orbit. The angles are then counted from
its ascending node, so `axisUT` is when the ship is there. With them the player's ship flies along with a ship whose orbit
the lane knows. Refused `cheatteleport-angle-arg-invalid` when one is no such number or the op is `orbit`.

**op=position-direct** (additive, 2026-12-28, multiplayer R7-15, lane RACE-54). Grammar `cmd=CheatTeleport op=position-direct body=<body name> at=<place>
[alt=<metres>]`: stock's own `FlightGlobals.SetVesselPosition`, the call of the Set Position page, outside the player scope like `orbit-direct`. `at=pad` and `at=runway` are the
launch points of the game's own space center, moved or not, and `at=grounds` is its level ground nearest to the pad, with the ship near enough for the ground to be loaded (`SpaceCenterGrounds`, which
logs the ground's tags); any other `at=` is the name of an object stock puts on that body's surface (`Monolith01`, case-sensitive).
`alt=` (0 when absent, at most 1000000) is the height of the ship's lowest part over that point, standing on its tail; below 1000 m stock's ease-in lets it down at a tenth of its weight.
Refused `cheatteleport-body-arg-missing`, `-at-arg-missing`, `-alt-arg-invalid` (deterministic), `-place-not-found`, `-body-not-found`, `-no-active-vessel`. SINGLE-PHASE: logs `cheatteleport
position: stock SetVesselPosition ran outside the player scope vessel= body= at= alt= lat= lon= ut=` (Info) and answers OK with the payload `op body at alt vessel lat lon ut`. The ship is
packed at first and then comes down, so a lane waits before it reads where it stands. Pure half `TestCommandCheatTeleportPosition`, applier `ParsekTestCommandAddon.CheatTeleportPosition.cs`.

**op=escape-direct** (additive, 2027-01-02, todo ESCAPE-END-SHIP-NOT-SHOWN-WHILE-IT-WAITS, lane
WSH-17). `orbit-direct` onto an open orbit: eccentricity 3, the ship at the low point and on its way
out. `sma` is the length of the semi-major axis (stock gets it negative), so the low point is twice
`sma`. Same args, refusals, line (its `sma=` is the negative one) and payload.

#### Alarms (additive; alarms of the stock Alarm Clock added, deleted, read)

**Why.** A Rewind, a Warp back and a Re-Fly keep every alarm (`docs/parsek-flight-recorder-design.md`
14.1). `AlarmJump` and `FarWatch op=alarm` set scaffold alarms of their own and read none.

**Grammar.** `cmd=Alarms`, `RequiresVesselListScene` (FLIGHT, Space Center, Tracking Station),
SINGLE-PHASE, default budget, world-mutating tail role, `recording` post-mission role, refused while
a load or a merge journal is in flight:

- `op=add title=<text> dt=<seconds> [type=raw|maneuver] [ship=active|none]`: rings `dt` seconds from
  now (up to the next whole second of game time), silent, no message, no warp stop, kept in the list
  after it rang. `raw` (default) belongs to no ship, or to the active one with `ship=active`.
  `maneuver` adds a zero delta-v node to the active ship and sets stock's maneuver alarm a minute
  before it. One title names one alarm.
- `op=delete title=<text>`; `op=list [title=<text>]`.
- `clock=kac` on any of the three (default `stock`): the list of the mod Kerbal Alarm Clock (lane KAC-2),
  `type=raw` only. Its `alarmId` is the mod's own, `pid` is read back from the launch guid the alarm names,
  and its lines end in `clock=kac`. `-no-alarm-clock` when the mod is not installed.

OK payload `op count` and, for the alarm `title=` names, `alarmId type ut pid ship node triggered`:
`ship` is `none` (the alarm names no ship), `missing` (it names one that is not in the world) or
`here`; `node=true` when stock's maneuver alarm holds its node, which stock looks for on the active
ship only. Lines `alarms entry title='...'` (one for each alarm in the list) and `alarms complete:`.
REJECTED `alarms-op-arg-missing`, `-op-arg-invalid`, `-title-arg-missing`, `-dt-arg-invalid`,
`-type-arg-invalid`, `-ship-arg-invalid`, `-clock-arg-invalid` (deterministic), `-no-alarm-clock`, `-title-taken`,
`-title-not-found`, `-no-active-ship`, `-no-node-solver`; ERROR `alarms-add-failed`. Pure half
`TestCommandAlarms`, applier `ParsekTestCommandAddon.Alarms.cs` (the mod's list: `KerbalAlarmClockTestList`), xUnit
`TestCommandAlarmsTests`, mirrored by `AlarmsSourceSyncTests`.

#### KrashPractice (additive; a KRASH practice flight started, restarted, ended)

**Why.** Parsek switches off while a KRASH practice flight runs
(`docs/dev/design-teleport-test-mode.md` section 14). Nothing else in the seam can start one.

**Grammar.** `cmd=KrashPractice op=start|restart|end|over`, `RequiresGameLoaded`, TWO-PHASE,
240 s, world-mutating tail role, `recording` post-mission role, refused while a load or a merge
journal is in flight. Every step is a call one of KRASH's own buttons makes, reached by name:

- `start`, in an editor with a ship: the toolbar button (`LaunchGUI.GUIToggle`), 30 frames of the
  window, then `LaunchSim` and `SetVisible(false)`. OK once the practice flies.
- `restart`, in a practice: `FlightDriver.RevertToLaunch` and `KRASH.DestroyModules`. OK once a new
  flight scene stands.
- `end`, in a practice: `SimulationPauseMenu.TerminateSimNoDialog`; the results window it shows is
  closed after 30 frames. OK once the editor is back.
- `over`, any scene: OK once the loaded game has no practice running. KRASH ends one left by a
  killed game itself, with a reload at the first Space Center.

Each waits for 120 frames in a row of the settled scene, in which KRASH also takes its price.
OK payload `op scene running parsekOff ut funds`, line `krashpractice complete:`. REJECTED
`krashpractice-op-arg-missing` / `-op-arg-invalid` (deterministic), `-not-installed`,
`-shape-unknown`, `-wrong-scene`, `-no-ship`, `-already-running`, `-not-running`; ERROR
`krashpractice-threw`, `-returned-to-menu`, `-timeout`. Pure half `TestCommandKrashPractice`,
applier `ParsekTestCommandAddon.KrashPractice.cs`, xUnit `TestCommandKrashPracticeTests`, mirrored
by `KrashPracticeSourceSyncTests`.

#### MenusKey (additive; the Parsek menus key pressed as a real key, rebound, read)

`cmd=MenusKey op=press key=<KeyCode> | op=bind primary=<KeyCode> [secondary=<KeyCode|None>] |
op=status`, `RequiresGameLoaded`, world-mutating (todo PARSEK-MENUS-KEY, lanes KEY-1 / KEY-2).
The menus key's contract is its READ (the host's `KeyBinding.GetKeyDown`, its skip rules and
every stock reader of the same key), so the verb presses the key the way a keyboard does instead
of calling the toggle. A key is a `KeyCode` member NAME, exact and case-sensitive (a number or a
comma list is refused).

**op=press** (TWO-PHASE, default 60 s budget, Windows only). `key=` must be A-Z, Alpha0-Alpha9,
F1-F12 or a stock warp key, Comma, Period, Slash (virtual keys 0x41-0x5A, 0x30-0x39, 0x70-0x7B, 0xBC,
0xBE, 0xBF; `TestCommandMenusKey.TryMapVirtualKey`; the warp keys since 2026-12-30, lane KEY-3).
The applier finds KSP's own top-level window by pid (`OwnProcessWindowFinder.FindOwnWindow`) and
posts `WM_KEYDOWN` with `wParam` the virtual key and `lParam` repeat count 1 plus the scan code
from `MapVirtualKey` (`MenusKeyNative`); posting takes no focus. Each Update it reads
`Input.GetKeyDown(code) || Input.GetKey(code)`; once the key reads held, or after 120 polls, it
posts `WM_KEYUP` (previous-state and transition bits set), then waits at most 120 polls for the
key to read released. A key posted down is always posted up again, by the poll or by
`ClearTwoPhase` (`ResetMenusKeyState`). OK payload `op key vk seen=true frames releaseFrames
menus=open|closed binding scene` (`menus` the scene host's main window after the press, `frames`
the polls to the key-down read). ERROR `menuskey-key-not-seen` when Unity never read the key
(the lane then reds plainly instead of reading as a press Parsek ignored), `menuskey-key-not-
released` when it never read the release. Line `menuskey press key= seen= frames= menus= scene= map= binding=
[reason=]` (Info on OK, Error otherwise).

**op=bind** (SINGLE-PHASE): builds a binding from `primary=` (not `None`) and `secondary=`
(absent is `None`), assigns it to `ParsekKeyBindings.TOGGLE_MENUS` (the field stock's Settings
row writes) and calls stock's `GameSettings.SaveSettings()`, whose Parsek postfix stores the key
(`Parsek menus key saved: K/None reason=stock-settings-save`, only when the stored value
changes), exactly as Settings Apply does. OK `op=bind key=<P/S> stored=<P/S or ->`; line
`menuskey bind key= stored=`.

**op=status** (SINGLE-PHASE, read-only): OK `op=status key=<binding> menus=open|closed scene=
stored=<P/S or ->`; line `menuskey status key= menus= scene= stored=`.

**Refusals** (REJECTED, Warn `menuskey rejected reason=`): `menuskey-op-arg-missing`,
`-op-arg-invalid`, `-key-arg-missing`, `-key-arg-invalid`, `-primary-arg-missing`,
`-primary-arg-invalid`, `-secondary-arg-invalid` (the spec's fault, `driver-arg`),
`menuskey-wrong-scene` (press and status run only in FLIGHT, map view included, and at the Space
Center, the scenes whose host reads the key; no scene requirement kind names exactly those two,
so the dispatcher row is `RequiresGameLoaded` and the executor refuses), `menuskey-not-windows`,
`menuskey-window-not-found` (`driver-gate`); ERROR `menuskey-post-failed` when the key-down post
failed. A far watch refuses the verb (`far-watch-active`); a Mission Rewatch lets it through
(`IsAllowedDuringRewatch`), so F2 can clear the screen for a picture there. Pure half `TestCommandMenusKey`, applier `ParsekTestCommandAddon.MenusKey.cs`, natives
`MenusKeyNative`, xUnit `TestCommandMenusKeyTests`, mirrored by `MenusKeySourceSyncTests`
(`MENUSKEY_REASONS`, `MENUSKEY_PRESS_KEYS`, `validate_menus_key_step`).

**Unproven:** whether Unity's legacy input reads a posted (not sent) key message on every build
the harness flies, focused or not; the first KEY-1 flight answers it.

#### TrackingStationTerminate (additive; Terminate in the Tracking Station)

`cmd=TrackingStationTerminate pid=<persistentId>`, issued IN the Tracking Station
(`GoToTrackingStation` first, `LeaveTrackingStation` after), `RequiresGameLoaded`, world-mutating,
never over a load in flight or a merge journal (lanes TSD-1 / TSD-2).

**Production path** (decompiled, KSP 1.12.5): `SpaceTracking.SetVessel(v, true)` (what a list-row
click reaches; retried when stock drops a second call in one frame), `DeleteButton.onClick`, which
spawns `MultiOptionDialog("TerminateMission", ...)`, and the confirm button's own
`DialogGUIButton.OptionSelected()`. The button is found by its callback, `OnVesselDeleteConfirm`,
never by position or label (the finder is shared with `TrackingStationRecover`). Parsek's
`GhostTrackingDeletePatch` prefix runs as for a click. Stock unlocks Delete only for an owned vessel it
can NOT recover (`CanAbortVessel`), so a ship landed on Kerbin is refused here and belongs to
`TrackingStationRecover`; a ship Parsek holds for a committed later flight has the button greyed.
`OnVesselDeleteConfirm` fires `onVesselTerminated`, calls `StartRespawnPeriod()` for each kerbal
aboard (Missing, not dead), deletes the ship and saves `persistent`. It moves no pool.

**Answers.** TWO-PHASE. OK once `onVesselTerminated` was observed for the pid and the ship is gone
for 5 frames: `pid vessel crew terminated=true ut` (`ut` round-trip, for `${t.ut+30}`). REJECTED
before a press: `tsterminate-pid-arg-missing` / `-pid-arg-invalid` (deterministic), `-wrong-scene`,
`-target-is-ghost`, `-vessel-not-found`, `-not-owned`, `-button-locked` (the line says
`recoverable=` and `canAbort=`, which tell stock's reason from Parsek's hold). ERROR:
`tsterminate-select-failed`, `-confirm-not-found`, `-not-terminated`, `-not-removed`,
`-left-tracking-station`, `-timeout`. Lines `tsterminate pressed pid= vessel= situation= crew= ut=`,
`tsterminate observed onVesselTerminated pid= vessel=`, `tsterminate complete pid= vessel= ut=
crew=[<name>:<roster status>@<respawn UT>] elapsed=`, `tsterminate rejected|error reason= ...`.

#### TrackingStationWarpToSpawn (additive; a ghost's popup and its button)

`cmd=TrackingStationWarpToSpawn rec=<recordingId>`, issued IN the Tracking Station
(`GoToTrackingStation` first), `RequiresGameLoaded`, world-mutating, never over a load in flight or a
merge journal (lane TSW-1).

**Production path.** The ghost of `rec=` is clicked through stock's own icon click handler,
`SpaceTracking.onVesselIconClick(Vessel)` (decompiled KSP 1.12.5: private, the icon's click callback),
which `GhostTrackingStationPatch` turns into Parsek's popup. Once `ParsekTrackingStation` has that popup
open for that ghost (at most 120 frames), the seam reads the one button's own
`OptionInteractableCondition` and presses it with `DialogGUIButton.OptionSelected()`: the callback is
`MaterializeSelectedGhost` (forward jump to the recording's end, the spawn, the selection). The seam
calls none of those itself.

**Answers.** TWO-PHASE, default 60 s. OK once the recording's ship is in the world and is
`SpaceTracking.SelectedVessel`: `rec ghostPid promisedUT landedUT onTime pid vessel selected=true fly`.
`promisedUT` is the recording's end (what the label counts down to), `landedUT` the clock right after
the press, `onTime` whether they agree to 0.05 s, `fly` whether stock's Fly button is live. REJECTED:
`tswarp-rec-arg-missing` (deterministic), `-wrong-scene`, `-recording-not-found`, `-no-ghost`,
`-click-unavailable`, and `-button-greyed` (decided once the popup is open; nothing pressed, the
selection cleared). ERROR: `tswarp-popup-not-opened`, `-not-spawned`, `-not-selected`,
`-left-tracking-station`, `-timeout`. Lines `tswarp click icon rec= ghostPid= vessel=`, `tswarp pressed
rec= ghostPid= label='..' ut= promisedUT=`, `tswarp complete` plus the payload, `tswarp rejected|error
reason= ...`. Pure half `TestCommandTrackingStationWarpToSpawn`, mirrored by
`TrackingStationWarpToSpawnSourceSyncTests`.

#### DifficultySettings (additive; the career's sliders in stock's difficulty dialog)

`cmd=DifficultySettings [fundsGain=<m>] [scienceGain=<m>] [repGain=<m>] [fundsLoss=<m>] [repLoss=<m>]
[crewRespawn=true|false] [allowNegative=true|false]`, `RequiresGameLoaded`, FLIGHT or the Space Center,
career only (lanes DIF-1 to DIF-3). A multiplier is 0.1 to 10 in steps of 0.1, as stock's sliders are.
It exists for the owner's ruling on these settings: Parsek's own rewinds, a Re-Fly and a Discard keep
the current ones, F9 and Load restore the save's, "allow negative funds / science" is locked.

**With no argument** it is SINGLE-PHASE and read-only: OK `op=read fundsGain scienceGain repGain
fundsLoss repLoss crewRespawn allowNegative allowNegativeLock=<on|off|none> preset`, the live
`HighLogic.CurrentGame.Parameters`; line `difficultysettings op=read ...` with the same pairs.

**With a change** it is TWO-PHASE and goes the way of the pause menu's Difficulty Options button
(decompiled `MiniSettings.OpenDifficultyOptions`): `DifficultyOptionsMenu.Create` on the live game
parameters, the values written to the object that dialog edits, then its own Accept button. Accept
runs `Dismiss(true)`, which fires `GameEvents.OnDifficultySettingsDismiss(menu, true)`; it does not
fire `OnGameSettingsApplied`. Parsek's `AllowNegativeCurrencyLockPatch` works on the open dialog, so
a changed `allowNegative` reads the dialog's own switch: when it is greyed the verb presses Cancel,
nothing changes, and it answers REJECTED `difficultysettings-allow-negative-locked`. OK `op=set` with
the values read back after the dialog closed. Other REJECTED: `-multiplier-arg-invalid` /
`-switch-arg-invalid` (deterministic), `-wrong-scene`, `-not-career`, `-dialog-already-open`. ERROR:
`difficultysettings-dialog-not-found`, `-button-not-found`, `-not-applied`, `-dialog-not-closed`,
`-timeout`. A change also logs `difficultysettings open difficultysettings op=before ...`.

#### SetVesselOrbit (additive; a non-active orbiting vessel moved off its orbit or along it on rails, and back)

**Why.** A supply route or a looped mission that docks with a station outside it holds while that
station is off the orbit it was recorded on, and resumes when it is back. A lane has to move the
station without flying it: a part on the station (LSD-5's Sepratron) gave no push in two flights
(todo LSD5-SEPRATRON-NO-PUSH), `CheatTeleport` and `PlaceBeside` move only the ACTIVE vessel, and
no other verb puts a vessel back on its recorded orbit for the resume half.

**Grammar.** `cmd=SetVesselOrbit pid=<persistentId> op=shift|restore|phase|lift [dSma=<m>]
[dInc=<deg>] [dDeg=<deg>] [alt=<m>]`, issued in FLIGHT. `pid=` required, a positive uint (`setvesselorbit-pid-arg-missing` /
`-pid-arg-invalid`); `op=` required, ordinal `shift`, `restore`, `phase` or `lift`
(`-op-arg-missing` / `-op-arg-invalid`). `op=shift` reads `dSma=` (metres, finite, |dSma| <= 1,000,000) and `dInc=`
(degrees, finite, |dInc| <= 90), both optional, InvariantCulture (`-dsma-arg-invalid` /
`-dinc-arg-invalid`), and needs at least one non-zero (`-shift-arg-missing`); `op=phase` reads only `dDeg=` (degrees
of mean anomaly, finite, |dDeg| <= 180, InvariantCulture, `-ddeg-arg-invalid`), required and
non-zero (`-phase-arg-missing`); `op=lift` reads only `alt=` (metres above the surface, above 0,
at most 10,000,000, `-alt-arg-invalid`), required (`-alt-arg-missing`); `op=restore` ignores them
all. The eleven arg reasons are deterministic.

**Behavior.** Collects every live vessel that is not a Parsek ghost map vessel and picks the
target: none with that pid (`-vessel-not-found`), the active vessel (`-vessel-is-active`), landed,
splashed or prelaunch (`-vessel-landed`), or any situation but ORBITING, or no orbit
(`-vessel-not-orbiting`). `op=shift` keeps the mean anomaly at the current UT (the new elements'
epoch is now) and adds the deltas to the semi-major axis and inclination, keeping the
eccentricity, LAN and argument of periapsis; it refuses an inclination outside [0, 180]
(`-inclination-out-of-range`), an orbit that is not closed or whose periapsis is under the
atmosphere top (the surface on an airless body) plus 1 km (`-periapsis-too-low`), or whose
apoapsis reaches the SOI (`-apoapsis-past-soi`). `op=phase` keeps every element and moves the
vessel `dDeg` degrees of mean anomaly ahead on it (the new epoch is now, the mean anomaly the
current one plus `dDeg`, wrapped to [0, 360)): the vessel passes every point of its orbit
`dDeg / 360` of a period earlier, which is how a lane puts two stations out of step without a
burn; it remembers the first orbit like a shift. `op=restore` puts back the orbit the FIRST shift
of that vessel remembered, at its own epoch, so the vessel sits where it would have been had
nobody moved it; it refuses with nothing remembered (`-no-saved-orbit`) or a vessel now orbiting
another body (`-restore-body-changed`), and forgets the memory once applied. `op=lift` takes only
a landed, splashed or prelaunch vessel (`-vessel-not-landed` for any other) and puts it on a circular
equatorial orbit `alt` metres up (`-periapsis-too-low` / `-apoapsis-past-soi` as for a shift): the
vessel is packed first, still standing, then let go of the ground as `PrepForOrbitSet` does for the
active one (`Landed` / `Splashed` / `SetLandedAt`, the ground contacts of a loaded one) and its orbit
driver set going again (`Vessel.GoOnRails` idles it on the ground). It is not remembered
(`memory=none`), so a restore does not put it back on the ground. The memory is per
pid on the addon (runtime only; it survives scene changes and loads, not a restart); a second
shift or phase keeps the first orbit (`memory=kept`). The orbit is set the stock cheat's way
(`FlightGlobals.SetShipOrbit` decompiled: `PrepForOrbitSet` / `Orbit.SetOrbit` /
`PostOrbitSet`), on the target alone: an unpacked target goes on rails first (`-pack-failed` if
it does not), then `Orbit.SetOrbit` with the new elements, `orbitDriver.updateFromParameters()`
and `OrbitPhysicsManager.HoldVesselUnpack` for 10 fixed updates; an unloaded target's next save
writes the new orbit (`Vessel.BackupVessel`). No recording, ledger or Parsek store is touched: a
route or loop sees the station where it now is, as after a player's burn. It logs
`setvesselorbit applied: op= pid= vessel= body= ut= loaded= packedBefore= dSma= dInc= smaBefore=
smaAfter= incBefore= incAfter= ecc= peAfter= apAfter= posDelta= memory=new|kept|restored|none dDeg= ahead=<s>s`
(`posDelta=` the metres the vessel moved at this instant; `dDeg=` the phase move, 0 for a shift or
restore, and `ahead=` its share of the period in seconds); a refusal logs Warn `setvesselorbit
rejected reason=`. All values are InvariantCulture.

**Phases.** SINGLE-PHASE (the orbit is set inside the call), `RequiresFlight`, default 60 s
budget, world-mutating tail role, `recording` post-mission role. OK payload in this order: `op
pid vessel body ut sma inc ecc pe ap posDelta settleUT` (`settleUT = ut + 2`). The gate reasons
are driver-gate, the arg reasons driver-arg. Pure half `TestCommandSetVesselOrbit`, applier
`ParsekTestCommandAddon.SetVesselOrbit.cs`, xUnit `TestCommandSetVesselOrbitTests`, mirrored by
`SetVesselOrbitSourceSyncTests`.

#### RaceCommand (additive; the multiplayer race of the loaded save)

**Why.** A race lane has to read what Parsek made of the save's race mark, this PC's race settings
and the shared folder without a window to look at.

**Grammar.** `cmd=RaceCommand action=status`, `cmd=RaceCommand action=set-folder path=<absolute
path>`, `cmd=RaceCommand action=sync [now=true]`, `cmd=RaceCommand action=offline|online`,
`cmd=RaceCommand action=clock ahead=<seconds>` or `cmd=RaceCommand action=press button=<text>`. `action=` required
(`missing-arg`), exact and case-sensitive (`unknown-action`); both are driver-arg, and so are `missing-arg` with
`path`, `ahead` or `button`, `racecommand-now-arg-invalid` (`now=` with another value than `true`) and `racecommand-ahead-arg-invalid`.
SINGLE-PHASE but for `sync` and `press`, `RequiresGameLoaded`, default 60 s budget. World-mutating tail role, because
`set-folder` writes; `recording` post-mission role.

**`set-folder`.** In a running race it names the shared folder again, as the player does in Settings
(R1-18), through the same checks (`RacePlayerSettings.TrySetFolder`): the path rules, a folder that
takes a write, and this very race in it. It writes this save's `Parsek/Race/local.cfg` whole in
place of the old one, and into the folder only what is missing there: this player's join record, and
the race file when his own player folder is there without it. An empty folder is refused
(`folder-no-race`): moving the race takes the player's yes, which the verb does not give. The session uses the new folder at once. OK
payload: `action raceId folder` (`ok`) `changed` (whether it is another path than before); the log
line is `racecommand set-folder:` and the same fields. REJECTED: `racecommand-no-race` (no race
runs), `other-race`, and `RaceSetup`'s words for the rest (`folder-path-unsafe`,
`folder-characters`, `folder-path-too-long`, `folder-missing`, `folder-not-writable`,
`folder-unreadable`, `folder-no-race`, `folder-has-players`, `race-unreadable`, `race-format-newer`,
`file-not-readable`, `race-frozen`), `own-files-unreadable <file>` (the save lost the copy the
folder needs) and `local-format-newer` (a newer Parsek wrote `local.cfg`). ERROR: `local-not-written <why>`, `folder-not-written <why>`. In a spec `path` takes `${raceShared}` only.

**`sync` (TWO-PHASE).** Waits until the exchange of this scene (`RaceSyncDriver`) has nothing left to
do. It starts no poll and shares nothing by itself: a scene begins with a poll, and one second after
the player did something the exchange sees it, so a lane issues `sync` after a load and after each such
step. It answers when all of this holds: `local.cfg` has another `lastSyncRealTime` than the scene
began with (the scene's first poll reached the folder and is over), 1.5 s have passed since the verb
began (one more look was taken), the driver has no work, and the player's own numbers (Statistics and Records, plan R9) are
counted and shared: they follow a flight in a share of their own, so what the payload names is this player's last share. OK payload, all read from this PC's race
directory: `action`, `lastSync`, `ownSeq` and `ownFlights` (the newest own standing; 0 with none),
`rivals`, and `rival1`.. as `<player id>,<share number in effect>,<its flights>,<files here>/<files it
names>`. The log line is `racecommand sync:` with the same fields. REJECTED: `racecommand-no-race`,
`folder-missing` (none named), `racecommand-in-flight` (a flight leaves the shared folder alone) and
`race-frozen <why>` (a Mission Rewatch, or a race that is not active). ERROR: `racecommand-sync-timeout` after 60 s, which is also
what a folder that is away gives, and `racecommand-no-race` when the race ended meanwhile. In a
scene in which `set-folder` was used it waits for the next poll, up to a minute.

**`sync now=true`.** Asks for a poll first, as Sync now in Settings does (`RaceSyncDriver.RequestSyncNow`, log line
`Sync now requested`), and answers when that poll has begun and is over and 1.5 s have passed. Whether the poll reached
the folder does not matter, so it answers OK offline too: `lastSync` then keeps the stamp of the last poll that did, or
is `none`. The payload, the log line and the refusals are those of `sync`.

**`offline` and `online`.** One switch of the exchange's transport (`RaceMainThreadTransport.HeldOffline`),
for the whole process and across loads: while it is off, every shared folder reads as gone, so the
exchange does what it does for a folder that is away, and no file of it is touched. A lane may use it
before a race is joined, so that the new race save never sees a rival. `RaceSetup`, `status` and
`set-folder` read the folder by themselves and are not held; `sync` runs into its timeout, `sync now=true` does not. After
`online` the exchange looks again with the next scene, the next poll (a minute) or `sync now=true`. OK payload: `action`,
`changed`.

**`clock` (R7-16).** Sets how far the clock a multiplayer game reads (`RaceClock`) is ahead of the PC's: whole seconds, 0 to a year. The end of a
game is a real date, so this lets it pass without a wait of days. A date (`2026-12-22T18:45:00Z`) sets the clock to that time, also backwards (RACE-61). It holds for the process, across loads, and `ahead=0` takes it back. The game's dates, stock's clock and
the files' own times are not touched; what is shared meanwhile is stamped with the moved time, so only a lane's own folder may see it. OK payload: `action`, `ahead`, `now` (the time the
game reads from now on). REJECTED `racecommand-ahead-arg-invalid` for anything else.

**`press` (R7-16, TWO-PHASE).** Waits until an open popup of the setup dialog (its name begins with `ParsekRaceSetup`) has a button with exactly this text that
can be pressed, then runs that button's own code, as a click does: `Play another stage`, `Choose`, `Play on without points`, `Stop here`. A greyed button is waited for like
one that is not there. `Stop here` answers once the main menu is up. OK payload: `action`, `dialog` (the popup's name), `button`; the log line comes before
what the button does. REJECTED: `racecommand-no-race`. ERROR: `racecommand-press-timeout` after 60 s. Buttons of the Space Race window are none of a
popup, and it does not press them. It also presses the one button of KSP's welcome window of a new career
(`button=Thanks, I've got it`, `dialog=ScenarioNewGameIntro`), because the dialog at the end of a stage does not come over another window.

**`status`.** Read-only. It reads the
shared folder's `race.cfg` and each `players/<player id>/player.cfg` once, on the main thread, and
writes nothing. A save that is no race answers OK with `mark=false`. No path is printed: a path
holds the player's PC user name.

OK payload, in this order; a field with nothing to say reads `none`:

| Field | When | Value |
|---|---|---|
| `action` | always | `status` |
| `mark` `active` `reason` | always | the race gate's two answers and its reason (`race`, `no-mark`, `inert`, `inactive-mode`, `link-newer`, `link-invalid:<why>`) |
| `raceId` `playerId` `slot` | with a readable mark | the race mark's ids and this save's site, 0 to 3 |
| `session` | always | whether a race session is attached; false ends the payload |
| `race` | session | the race's name from the local `race.cfg` copy |
| `testGame` | session | whether the race is a test game, from the same copy (`none` without one) |
| `name` `look` | session | this player's display name and look (0 to 3, -1 unknown) |
| `lastSync` | session | the stamp of the last sync |
| `folder` | session | `ok`, `missing` (none named, or its path is not safe), `other-race`, `no-race:<why>` (its `race.cfg` does not read); after `missing` and `other-race` come the last four fields |
| `players` | only when `players/` cannot be listed | why; the last four fields follow |
| `seats` | folder | how many of the four seats are taken |
| `seat1` .. `seat4` | one per taken seat, in join order | `<player id>,<site>,<look>,<name>`; the name is last and may hold a comma |
| `ignored` | folder | ids of players who joined a full race at the same moment |
| `otherRace` | folder | ids of players whose record names another race, made in this folder at the same moment; they take no seat |
| `refused` `firstRefused` | folder | player folders whose record does not read, and the first one's `<player id>:<why>` |
| `freeSlot` `freeLooks` | folder | the site (1 to 3; 0 is the creator's) and the looks a joiner would get (-1, `none`: the race is full, refused folders counted) |
| `seated` | folder | whether this player has a seat |
| `sameSiteAs` `laterAtSite` `moveToSlot` | seated | the player on the same site, whether this one joined later, and the site he moves to before his first launch (-1: he stays). The move is made at the next sync and shows in `slot` from the next scene on |
| `settledLook` `lookChanged` | seated | this player's look once clashes are settled, and whether it is not the chosen one |
| `nameTaken` | folder | whether another seat has this display name |
| `content` | session | the race's content table against this install: `unchecked` (the race names no table), `same`, or what differs, comma-joined |
| `notScoring` | session | whether this game scores nothing as it is now (R1-20) |
| `saveMark` | session | `<kind>@<ut>` of the first debug action that marks this save (R3E-09), else `none` |
| `debugCompleted` | session | how many milestones were completed through the debug menu |

The last four (multiplayer T-40, 2026-12-24) are read from the same places as a share
(`ParsekRaceBoot.OwnDisclosure`), for the game as it is now: a share looks at the end of its last
flight, so what was done after that flight can stand here first. Nothing is shared to read them.

This player's own seat shows the save's site and the name and look he has now, not the ones of
his join record. The log line is `racecommand status:` and the same fields as `key=value`. Pure
half `TestCommandRaceCommand`, applier `ParsekTestCommandAddon.RaceCommand.cs`, xUnit
`TestCommandRaceCommandTests`, `RaceSessionTests` and `RacePlayerSettingsTests`, mirrored by `RaceCommandSourceSyncTests`
(`RACECOMMAND_*`, `validate_race_command_step`).

#### LoadGame and RaceSetup unscoredConfirm=

**Contract.** A race save, or a race about to be made or joined, whose content table differs from
this install's tech tree or parts asks the player before it goes on, when the race allows play
without scoring. While the seam is armed no dialog opens: `unscoredConfirm=continue` goes on and
`unscoredConfirm=cancel`, also when the argument is left out, stops, so a lane that did not expect
the warning fails at once instead of waiting for a click. Each answer logs
`[Race] Content warning: choice=<continue|cancel> source=seam`, after
`[Race] Content check: result=warn table=<id> differences=<n> first=<up to three> tree=<same|differs>
changedParts=<n> physics=<same|differs> planets=<same|differs> mods=<same|differ>`. The result is `pass` when nothing differs and `refuse` in a race that does not
allow it, which no argument changes.

- `RaceSetup` asks before it leaves the loaded game (REJECTED `mods-missing <names>`, `mods-not-allowed <names>`, `content-differs <what differs, in the
  player's words>` or `content-not-confirmed`) and again at the main menu (the same words as ERROR),
  so a `continue` logs twice. Nothing is written before the answer, and the game it starts is not
  asked about once more.
- `LoadGame` answers ERROR `load-refused` for a refusal and for a cancel. Only the Space Center and
  Tracking Station routes ask: the FLIGHT route is `FlightDriver.StartAndFocusVessel`, which like
  stock's own quickload does not go through `Game.Start`. A load of the race that is running asks
  nothing, whatever the argument says.

**Parse** (`TestCommandRaceSetup.TryParseUnscoredConfirm`) is fail-closed and case-sensitive:
REJECTED `unscored-confirm-arg-invalid` from `LoadGame`, `racesetup-arg-invalid unscoredConfirm=<v>`
from `RaceSetup`. Mirror `hlib.UNSCORED_CONFIRM_KEY` / `_VALUES` (`RaceSetupSourceSyncTests`), xUnit
`TestCommandRaceSetupTests` and `RaceContentGateTests`.

#### RaceSetup (additive; a multiplayer race created or joined with its save)

**Why.** A race lane has to make a race the way the setup dialog does, and to drive each refusal the
dialog can show. The verb and the dialog share one core (`ParsekRaceSetup`) and its words.

**Grammar, create.** `cmd=RaceSetup action=create race=<name> name=<display name> folder=<absolute path>
mode=<M> preset=<P>`, all required (`missing-arg <key>`; another action is `unknown-action`), with
`NewGame`'s mode and preset tokens. Optional: `look=0..3` (0), `sites=on|off` (alternate launch
sites, off), `noRetakes=on|off` (off; there is no `parts=` since 2026-12-30, every part scores),
`unscored=on|off` (on: a game that differs from the race content
table may play without scoring), `mods=` (a comma list of `GameData` folders, two levels for a vendor's, `none`,
or `all`, also when left out: every gameplay mod of this install, the dialog's first offer; MechJeb2 only when it is
named), `endDate=yyyy-MM-ddTHH:mm:ssZ` (never ends), `as=<save folder>` (`<race> - <name>`). Both actions
take `unscoredConfirm=continue|cancel` (above). A bad value is `racesetup-arg-invalid <key>=<value>`.

**Grammar, join.** `cmd=RaceSetup action=join folder=<absolute path> name=<display name>`, both
required. Optional: `look=0..3` (the first free one), `anyway=on|off` (off: `players-arriving`
refuses while a player's record has not arrived), `as=` as above. To start over in a player's seat,
`startOverPlayerId=<player id>` takes the place of `name=` and `look=`: the seat keeps its own, so
either beside it is `racesetup-arg-invalid`. The race file gives the mode, the difficulty, the part
sets and the sites, and the site is the first free one of 1 to 3 (0 is the creator's).

**Test game.** Every race this verb creates is one (`testGame = True` in `race.cfg`, multiplayer
R1-23): its flights score although a tool flew them, and every player sees "- Test game" after its
name. There is no argument for it, and nothing a player can reach sets it
(`GrepAuditTests.RaceTestGame_OnlyTheAutomationSeamAsksForOne`).

**Behavior.** TWO-PHASE on `NewGame`'s machinery, `RequiresGameLoaded`, 300 s. At the Space Center
it asks the race's own checks first, so a refusal leaves the loaded game alone, and then `NewGame`'s
gate (its `newgame-*` reasons, verbatim). It quits to the main menu, runs `ParsekRaceSetup.Create`
there (the checks again, the new save with the race mark and its `Parsek/Race/` files, then the
shared folder, `race.cfg` last) and answers once the Space Center has settled on the new save and
the race gate says that very race is active. It never overwrites: a save or a race that is there is
a refusal. A step that fails removes what the create had written.

A join does the same with `ParsekRaceSetup.Join`: the new save is whole (the race's copy of
`race.cfg` byte for byte, `own/player.cfg`, `local.cfg` with `firstImportDone = False`) before
`players/<player id>/player.cfg` takes the seat, its one shared write. It then reads the players
again: when somebody who joined at the same moment has that seat, everything is undone and the join
is tried again with what is free now, three times at most (`seat-taken` after the third). Starting
over writes nothing to the shared folder and always makes a new save (`<race> - <name> 2` and up
when the name is taken).

**Reasons.** `RaceSetupReasons.All`, one token, a cause after a space where one is known:

- REJECTED, nothing happened: `race-name-empty|too-long|characters|invisible`,
  `display-name-empty|too-long|characters|invisible|reserved`, `look-invalid`, `mode-unsupported`, `end-date-past`,
  `part-set-unknown`, `making-history-missing`, `date-unit-not-second`, `calendar-unknown`,
  `file-not-readable`,
  `folder-path-unsafe`, `folder-characters`, `folder-path-too-long`, `folder-missing`,
  `folder-not-writable`, `folder-unreadable`, `folder-has-race`, `folder-has-players`,
  `mods-missing <names>`, `mods-not-allowed <names>` (with `unscored=off`, or with some of the installed mods named and others not), each before anything is compared,
  `content-differs <what differs>`, `content-not-confirmed`, `install-unreadable`, `save-path-too-long`, `save-name-unusable`, `save-exists`, `race-frozen`.
- REJECTED, of a join: `folder-no-race`, `race-unreadable <why>` (still arriving, or damaged),
  `race-format-newer`, `difficulty-unreadable <key or digest>`, `ladder-unknown`,
  `site-table-unknown`, `content-table-unknown`, `content-table-missing <why>` (the game's `content.cfg` has not
  arrived, or is not the one the race names), `players-arriving [<player id>:<why>]` (a player folder that does not read,
  or the creator's not there), `race-full`, `display-name-taken <player id> [nothing-shared]` (that
  player's seat can be started over; the suffix when he has shared no flight yet), `look-taken`,
  `player-unknown`, `player-unreadable <player id>:<why>`. A folder that does not read counts as a
  seat, so `anyway=on` can still answer `race-full`.
- The same words are an ERROR when the check at the main menu gives them.
- ERROR: `save-not-created`, `save-not-written`, `folder-not-written`, `seat-taken` (all undone;
  `left-behind` is added when something could not be removed), `start-failed` (the race and its save are whole),
  `racesetup-not-active gate=<reason>`, and `NewGame`'s waits (`newgame-exit-timeout`,
  `newgame-returned-to-menu`, `newgame-mismatch`, `newgame-start-timeout`).

OK payload: `action raceId playerId slot sites partSets contentTable mods unscored` (`contentTable=none`: the
race names no table; `mods`: how many gameplay mods the game has), then of a join `look startedOver late`
(somebody has shared a flight) `onlyUntouchedFirsts` (late in a race without retakes: only
milestones nobody has count) `setsMissing modsMissing modsExtra modsChanged` (the installs'
differences by name, at most 20 each and `+<n>`, `none` when there is none; a changed one reads
`<mod> <creator's version> (here <own>)`) and `gameModsChanged` (the game's gameplay mods here in another
version, the same way), then `NewGame`'s (`mode preset save scene seed` and the
mode's pools). No path is printed: a path holds the player's PC user name.

**In a spec.** `folder` takes `${raceShared}` only; `as` is required, `<runSaveName>-<suffix>`, and
listed in `[fixture] snapshotSaves`, which removes the save an earlier flight left. World-mutating
tail role, `recording` post-mission role. Pure half `TestCommandRaceSetup`, applier
`ParsekTestCommandAddon.RaceSetup.cs`, xUnit `TestCommandRaceSetupTests`, `RaceCreatePlanTests`,
`RaceSetupRunTests`, `RaceJoinPlanTests` and `RaceJoinRunTests`, mirrored by `RaceSetupSourceSyncTests` (`RACESETUP_*`,
`validate_race_setup_step`).

#### EvaSeatBoard / EvaSeatLeave (additive; the external command seat, a dismount is an EVA)

**Why.** Owner ruling 2026-10-24: a kerbal leaving an external command seat ends as a vehicle and
a kerbal, so it is an EVA; undock is vehicle + vehicle. Stock reaches Parsek with a seat dismount
only through `onVesselsUndocking` (no `onCrewOnEva`), and no seam could seat a kerbal or unseat
one, so the recorder fix had no lane.

**Stock ground truth (decompiled KSP 1.12.5).** `KerbalEVA.BoardSeat(KerbalSeat)` runs the FSM's
`On_seatBoard` (accepted from the idle, ladder and swim states; anything else returns false with a
screen message only), whose body moves the kerbal onto the seat pivot, `part.Couple(seat.part)`
(the EVA vessel is destroyed and the kerbal part joins the seat's vessel, which Parsek records as
a dock merge) and `ForceSetActiveVessel` on the merged vessel. `KerbalEVA.OnDeboardSeat()` (the
seat's "Leave Seat" button) refuses a tourist with a screen message; otherwise `On_seatDeboard`
runs `EjectFromSeat` (`part.Undock`, so `onVesselsUndocking(vehicle, kerbal)`) and then
`ForceSetActiveVessel(kerbal)`. `IsSeated()` is the FSM's seated-command state; a seated kerbal's
`KerbalEVA` lives on the kerbal's part inside the vehicle. `KerbalSeat.BoardSeat()` (the seat's
"Board" part action, the player's click) checks the seat bounds, calls `KerbalEVA.BoardSeat(this)`
and only when that returns true sets the seat's `occupant`; `KerbalSeat.OnSave` writes `occupantID`
only for a non-null occupant, so a board through `KerbalEVA.BoardSeat` alone saves an EMPTY seat
(SEAT-2's first flight 2026-10-24: `seatOccupantsRemapped=0`). The seam therefore boards through
`KerbalSeat.BoardSeat` and reads a non-null `Occupant` as acceptance.

**Grammar.** `cmd=EvaSeatBoard` and `cmd=EvaSeatLeave`, issued in FLIGHT, no args (the pre-launch
validator rejects any key, which the verb would silently ignore).

**Behavior.** `EvaSeatBoard` dispatch defers `split-pending` while a Parsek split is pending (the
preceding hatch EVA's deferred branch) and `not-eva` until the active vessel is an EVA kerbal. It
picks the nearest seat (a part with a `KerbalSeat` whose `Occupant` is null) on a loaded, non-EVA,
non-ghost vessel and refuses (REJECTED, gate-class) `evaseatboard-not-eva`, `-no-free-seat`,
`-not-near-seat` (beyond 10 m inclusive, the seam's bound over `BoardSeat`'s missing range check)
and `-refused` (the seat's `Occupant` stayed null: the FSM state declined or the seat bounds were
obstructed, nothing moved). It logs `evaseatboard start kerbal='..' targetPid= seatPart= seatId=
dist=` and calls `KerbalSeat.BoardSeat`; a throw
is ERROR `evaseatboard-threw`. `EvaSeatLeave` dispatch defers `split-pending` (a pending split
would make the dismount's undock skip its branch). It finds the kerbals of the active vessel's
parts whose `KerbalEVA.IsSeated()` and refuses `evaseatleave-no-active-vessel`, `-not-seated`,
`-seated-ambiguous` (two or more) and `-tourist`; then logs `evaseatleave start kerbal='..'
vehiclePid= seatPart=` and calls `OnDeboardSeat`; a throw is ERROR `evaseatleave-threw`.

**Phases.** Both TWO-PHASE, `RequiresFlight`, default 60 s budget, world-mutating tail role,
`recording` post-mission role. The board completes once the EVA vessel is gone, the kerbal is
seated, his part is on the seat's vessel, that vessel is active, Parsek has no split and no board
merge pending, and the scene settled; the leave once the active vessel is the kerbal's own EVA
vessel, unseated and off the vehicle, with the same quiescence. Both hold their conjuncts for 10
consecutive polls first (`TestCommandEvaSeat.HeldPollsRequired`): Parsek's dock confirmation window
(5 frames) has no seam-readable bit, and a next FIFO command must not land inside it. OK lines
`evaseatboard complete kerbal='..' vesselPid= seatPart= seatId=` (payload `kerbal vesselPid seatPart
seatId`) and `evaseatleave complete kerbal='..' kerbalPid= vehiclePid=` (payload `kerbal kerbalPid
vehiclePid`); otherwise ERROR `evaseatboard-timeout` / `evaseatleave-timeout`. Pure half
`TestCommandEvaSeat`, applier `ParsekTestCommandAddon.EvaSeat.cs`, mirrored by
`EvaSeatSourceSyncTests`.

#### NewGame (additive; a genuine stock New Game over the run's own save)

**Why.** Stage CS-0 of the scripted campaign program needs a career (or science / sandbox game)
created the way the player creates one, at a named difficulty preset, so every later stage starts
from stock's own default parameters, pools and facility levels instead of a hand-built fixture.

**Stock ground truth (decompiled KSP 1.12.5).** The Space Center pause menu's "Quit to Main Menu"
saves `persistent` (`GamePersistence.SaveGame("persistent", HighLogic.SaveFolder,
SaveMode.OVERWRITE)`) and calls `HighLogic.LoadScene(GameScenes.MAINMENU)`; it is offered only when
`GameParameters.SpaceCenter.CanLeaveToMainMenu`. The New Game dialog's Start button, for a save
name that already exists, confirms an overwrite that runs `MainMenu.DeleteDirectory` over
`saves/<name>` (clear attributes, delete files, recurse, remove the directory), then
`MainMenu.CreateAndStartGame`: `HighLogic.CurrentGame = GamePersistence.CreateNewGame(name, mode,
parameters, flagURL, GameScenes.SPACECENTER, EditorFacility.None)`, an internal analytics call
(`AnalyticsUtil.LogSaveGameCreated`), `GameEvents.onGameNewStart.Fire()` and
`HighLogic.CurrentGame.Start()`. `CreateNewGame` writes `persistent.sfs`, including every
`AddToAllGames` scenario module (ParsekScenario among them), and `SpaceCenterMain.Start` reads it
back from disk.

**Grammar.** `cmd=NewGame mode=<M> preset=<P> save=<S>`, issued at the Space Center. `mode` is one
of `SCIENCE_SANDBOX`, `CAREER`, `SANDBOX` and `preset` one of `Easy`, `Normal`, `Moderate`, `Hard`
(stock's `Game.Modes` / `GameParameters.Preset` names, case-sensitive, fail-closed: `Custom` and
the other modes are refused). `save` is required and must equal the loaded save folder, so the verb
can only replace the run's own save; the pre-launch validator accepts `${runSave}`, the literal
run save name or an entry of the spec's `snapshotSaves` (the loaded game after a step that created
it, SITES-2) and nothing else, and rejects any other key. NewGame's `mode` shares a key name with
`UiAction`'s closed `mode` row; hlib's closed-args loop exempts NewGame's own keys and
`validate_new_game_step` owns them.

**`as=` (the main-menu save switch, added 2026-10-31 for the test-gap audit's B4).** Optional
`as=<folder>`: the new game is created in that folder instead, after the same quit to the main
menu, so the loaded save (`save=`, still required and still the loaded folder) is persisted by the
quit and left as it is: stock's New Game under a different name. The folder is overwritten the way
stock's New Game overwrite does (the same delete, `Ships/` kept). The executor refuses
`newgame-as-arg-invalid` (arg-class) for an unsafe name or the loaded save's own name; the
validator holds `as` to `<runSaveName>-<suffix>` with a `[A-Za-z0-9_]` suffix, so a lane can only
ever overwrite a folder named after its own run save, and run.py's staging reaps that folder's
pre-Parsek backup sibling, should one be written, with the run save's own
(`hlib.is_run_save_backup_entry`). The start line gains ` as=<folder>` before ` scene=`; the
create, completion and payload name the new folder. The way back is `LoadGame save=${runSave}`.
Lane: `SWS-1-save-switch-through-main-menu`.

**Behavior.** Dispatch is `RequiresGameLoaded` and rejects `load-in-flight`. The executor refuses
(REJECTED, no side effect) in this order: the arg reasons `newgame-mode-arg-missing`,
`-mode-arg-invalid`, `-preset-arg-missing`, `-preset-arg-invalid`, `-save-arg-missing`,
`-save-arg-invalid` (a path separator, `..`, `:`, a leading `#`, surrounding spaces or an invalid
filename char), then the gates `newgame-wrong-scene` (not SPACECENTER), `-save-mismatch`,
`-main-menu-locked` (`CanLeaveToMainMenu` false), `-recorder-live`, `-active-tree`, `-pending-tree`,
`-merge-dialog-pending`, `-refly-session`, `-switch-segment-session`, `-merge-journal`. The
SPACECENTER -> MAINMENU exit raises no Parsek modal (the scene-exit interceptor handles exits from
FLIGHT only); the Parsek-state gates are quiescence checks, so a run never throws away a recording
or a merge in flight without saying so. A live GUI mock session refuses `save-refused-gui-mock`.
Accepted, it logs the start line, runs the pause menu's save and scene request, and waits.

**Ships/ is kept.** The only deviation from stock's overwrite: the top-level `Ships/` folder of
`saves/<save>` survives the delete. The harness stages the fixture's craft and the shared ship
library into `saves/<runSave>/Ships/VAB`, which `GoToEditor craft=` reads; stock would delete
them, and a later stage could not build anything. Nothing else the harness needs lives in the save
folder (the command channel files sit at the KSP root, the seed baseline in the results dir), so
everything else is deleted, Parsek's sidecars included: a new game has no recordings. The applier's
four delete sites are pinned in `scripts/parsek-file-deletes-allowlist.txt` (the one whole-folder
entry there: every save that could name a sidecar goes with the folder, so `ParsekFileCollector`'s
rule has nothing left to protect).

**Phases.** TWO-PHASE, 300 s budget, a `DEFERRED_SEAM_VERB`, world-mutating tail role, `recording`
post-mission role. Exiting: the completion polls until the main menu is up (MAINMENU loaded, no
current game, a `MainMenu` object) for 5 consecutive settled polls, then deletes the save, takes the
menu's `DefaultFlagURL` (fallback `Squad/Flags/default`), runs stock's calls (the analytics call
skipped, it is internal) and moves to Starting. Starting: OK once the Space Center is loaded with a
game whose save folder, mode and preset match, ParsekScenario present and the mode's pools up
(Funding, R&D and Reputation in CAREER, R&D in SCIENCE_SANDBOX), held 12 consecutive polls: stock's
`SpaceCenterMain.Start` saves a game with no flight state 10 frames into its first Space Center, into
whatever save folder is current then, so an earlier OK lets the next command's save be overwritten. A
return to the main menu, read only once KSP has left the one it starts from (`LoadGame`'s rule), is
ERROR `newgame-returned-to-menu`, a game of another mode or preset
`newgame-mismatch`; other failures are `newgame-delete-failed`, `newgame-create-failed`,
`newgame-exit-timeout` and `newgame-start-timeout`. `ParsekScenario.OnMainMenuTransition` resets the
save-folder tracking on the way out, so the next OnLoad is Cold and the first-contact backup skips
with `brand-new-empty`.

**Lines and payload.** `newgame start mode= preset= save= scene=SPACECENTER - quitting to the main
menu the way the Space Center's pause menu does`; `newgame quit to main menu: persisted= save=
analytics=skipped(internal) - requesting MAINMENU`; `newgame create mode= preset= save= flag=
deletedFiles= deletedDirs= preserved=Ships|none`; `newgame created title='..' saveFolder= seed=
onGameNewStart=fired - starting the game (Game.Start -> SPACECENTER)`; the rate-limited `newgame
wait phase= ...`; and `newgame complete mode= preset= save= scene=SPACECENTER seed= [funds=]
[science=] [rep=] elapsed=X.Xs` (pools in `R` invariant form, CAREER all three, SCIENCE_SANDBOX
science only). OK payload keys: `mode preset save scene seed`, plus `funds science rep` in CAREER
and `science` in SCIENCE_SANDBOX (`-` when the pool could not be read). A refusal logs `newgame
rejected reason=<reason> ...`; an error logs `newgame error <reason> ... elapsed=X.Xs`. Pure half
`TestCommandNewGame`, applier `ParsekTestCommandAddon.NewGame.cs`, xUnit `TestCommandNewGameTests`,
mirrored by hlib's `NewGameSourceSyncTests`.

#### AlarmJump (additive; GC-13, the stock alarm dialog's Jump)

**Why.** Decompiled `AlarmClockMessageDialog.OnJump` (KSP 1.12.5) calls
`FlightGlobals.SetActiveVessel(alarm.Vessel)` in FLIGHT and `GamePersistence.SaveGame` +
`FlightDriver.StartAndFocusVessel(FlightGlobals.Vessels.IndexOf(alarm.Vessel))` elsewhere, and none
of Parsek's switch patches sat on that path. The fix (`Patches/AlarmJumpSwitchPatch.cs`) prefixes
`OnJump` and postfixes `Spawn` (the button mark); no seam could fire an alarm or press its Jump, so
neither was ever flown.

**Stock ground truth (decompiled KSP 1.12.5).** An alarm is an `AlarmTypeBase` holding only the
vessel's pid (`vesselId`); `AlarmTypeRaw` is the plain timed one. `AlarmClockScenario.AddAlarm`
lists it; the scenario's update loop fires a due alarm through the internal
`AlarmTypeBase.TriggerAlarm`, which spawns `AlarmClockMessageDialog.Spawn(alarm, ActionAlarm)`
(kept in the private `dialogObject`) when the alarm shows a message. `Spawn` shows the Jump button
only when the pid is in `FlightGlobals.PersistentVesselIds` and is not the active vessel's; the
button's listener, `OnJump`, is added in `Start`, a frame later. `OnDeleteOnClose` (the Delete
button) sets `deleteWhenDone`, runs `ActionAlarm` (which deletes the alarm) and destroys the dialog.

**Grammar.** `cmd=AlarmJump vessel=<exact name>|pid=<persistentId> [jump=shown|always|never]`,
issued in FLIGHT, at the Space Center or in the Tracking Station. Exactly one of `vessel=` / `pid=` (`alarmjump-target-arg-missing`,
`-target-arg-conflict`; a pid is a positive base-10 uint, `-pid-arg-invalid`); `jump=` exact and
lower-case (`-jump-arg-invalid`), absent means `shown`. All deterministic, arg-class.

**Behavior.** Refuses with no running Alarm Clock scenario (`alarmjump-no-alarm-clock`,
gate-class). Resolves the target over `FlightGlobals.Vessels` WITH ghost map vessels counted (an
alarm on a ghost's orbit node is a case the fix refuses): none is `alarmjump-target-not-found`, two
or more `-target-ambiguous` (arg-class). Logs `alarmjump start targetPid= vessel='..' targetIsGhost=
targetLoaded= active= stockWouldShowJump= decision= jump=`, where `decision` is
`AlarmJumpSwitchPatch.DecideLive(pid, log: false)` (`leave-to-stock`, `refuse-ghost`,
`refuse-refly`, or `inert` under the game-mode gate). It builds an `AlarmTypeRaw` an hour ahead
(so the scenario's own loop cannot fire it a second time) with warp `DoNothing`, message `Yes`, no
sound and delete-when-done, adds it with `AddAlarm` (false or a throw is ERROR
`alarmjump-add-failed`), fires it through `TriggerAlarm` (a throw is ERROR `-trigger-failed`, no
dialog `-no-dialog`), and reads `jumpButton.gameObject.activeSelf` after Parsek's Spawn postfix ran.
`jump=shown` presses only a shown button, `always` presses it even hidden (the block behind the
mark), `never` never. The press logs `alarmjump press OnJump alarmId= targetPid= jumpShown=` and
invokes `OnJump` directly (the listener is not attached yet in the spawn frame), so the Harmony
Prefix runs as on a click; `onGameSceneLoadRequested` is watched during the call (a far switch
REQUESTS a scene load, which `after=` alone cannot see); a throw is ERROR `-jump-threw`. Every
path then closes the dialog through `OnDeleteOnClose` and deletes the alarm if it is still listed.
Outside FLIGHT stock's Jump saves `persistent` before it loads FLIGHT, so the verb deletes its own
alarm BEFORE the press there (`alarmjump deleted the seam alarm before the press alarmId= scene=
removed=`; the dialog keeps its alarm reference and `OnJump` reads only the vessel) and afterwards
only closes the dialog (`CloseDialog`, no second delete). The verb never calls `SetActiveVessel`
itself.

**Phases.** SINGLE-PHASE, `RequiresVesselListScene` (FLIGHT, the Space Center, the Tracking
Station; 2026-11-20, lanes FLY-4 / FLY-5). Outside FLIGHT the press only REQUESTS the FLIGHT load
(`sceneLoadRequested=true`), AlarmJumpSwitchPatch having armed the scene's Fly intent first; the
next step waits for FLIGHT on its own gate (`ListHandles kind=chains` holds until OnFlightReady,
where the consume runs). Default 60 s budget, `load-in-flight` / `merge-journal-in-flight` refused at dispatch as for
`SimulateStockSwitchClick`, world-mutating tail role, `recording` post-mission role. OK payload in
this order: `targetPid targetIsGhost targetLoaded alarmId stockWouldShowJump jumpShown decision
jump pressed before after switched sceneLoadRequested alarmRemoved`. Line `alarmjump result` plus
the payload as `key=value`. `clock=kac` (2026-12-28; absent or `stock` is the above, anything else
`-clock-arg-invalid`) presses the Jump to Ship of the mod Kerbal Alarm Clock instead, through
`JumpToVessel(target)`, the call its alarm window makes: no alarm, no dialog, `alarmId=0
jumpShown=true`, `alarmjump-no-kac` (gate-class) when the mod is not running; in FLIGHT the mod
switches a moment after the press (lane KAC-1). Pure half `TestCommandAlarmJump`, applier
`ParsekTestCommandAddon.AlarmJump.cs`, mirrored by `AlarmJumpSourceSyncTests`.

#### LaunchSiteProbe (additive; stock's launch-site-clear dialog, read and pressed)

**Why.** Stock recovers every vessel landed at the launch site from its launch-site-clear dialog,
and GC-9 holds that recovery for a vessel a committed future flight claims. `LaunchFromEditor`
refuses an obstructed site (`launchfromeditor-site-obstructed`, its proceed branch recovers) and
`StockScreen screen=launchsite` cannot press Launch, so nothing reached the dialog.

**Stock ground truth (decompiled KSP 1.12.5).** Editor: `EditorLogic.launchVessel` builds a
`PreFlightCheck` whose last test is `LaunchSiteClear`; a failed test spawns
`MultiOptionDialog("TestWarning", GetWarningDescription(), GetWarningTitle(), ...)` with a proceed
button (`GetProceedOption()`, Recover and launch) and an abort button (`GetAbortOption()`), or the
abort button alone when `GetProceedOption()` is null. Space Center: the building click opens the
picker (`VesselSpawnDialog`); its Launch button reaches `LaunchSiteFacility.shipSelected`, which runs
the same test and on a failure spawns `"LaunchSiteWarning"` with three buttons in a fixed order (go
to the obstructing vessel, the proceed button running `ClearSite` then `launchChecks`, Cancel).
`DialogGUIButton.OptionSelected()` is the button's own click body minus the interactable check.

**Grammar.** EDITOR: `cmd=LaunchSiteProbe [answer=abort|proceed]`, the craft on the stage at the
editor's selected site. SPACECENTER: `cmd=LaunchSiteProbe facility=VAB|SPH craft=<name>
[answer=abort|proceed]` (facility default VAB; `craft` matches a picker row's listed name or
its craft file's stem, since stock lists a stock craft as its localized name plus "(Stock)"). `answer`
defaults to `abort`; `answer=proceed` presses the proceed button even when it is greyed (the
click-blocks behind it are what the press meets), and presses abort when there is none. Both
spellings are exact. The key is `answer`, not UiAction's scoped `press`.

**Behavior.** Every gate refuses before anything is pressed (REJECTED): the arg spellings
(`launchsiteprobe-answer-arg-invalid`, `-facility-arg-invalid`, `-craft-arg-invalid`), an arg the
scene does not take (`-arg-not-for-scene`, `-craft-arg-missing`), `-wrong-scene`, and the live
gates `-no-ship`, `-launch-locked` (an `EDITOR_LAUNCH` lock that is the only blocker is waited out
for 10 s first), `-site-clear` (a clear site launches, so it is never pressed; at the Space Center
read off the picker's site after the row is selected), `-facility-not-found`, `-picker-open`,
`-craft-not-found` (the row not listed within 10 s; the reply names up to 8 listed rows). The obstruction count is stock's own
`ShipConstruction.FindVesselsLandedAt`. Lines: `launchsiteprobe start path= scene= [facility=
craft=] answer= site= obstructing= first=`; `launchsiteprobe dialog path= name= buttons= labels=[..]
interactable=1,0,1 proceedOffered= proceedInteractable= title= description=` (text on one line, line
breaks as a literal `\n`, capped); `launchsiteprobe press path= requested= pressed= label=
interactable=`; `launchsiteprobe complete path= site= dialog= buttons= proceedOffered=
proceedInteractable= pressed= outcome=stayed|launched obstructingBefore= obstructingAfter= firstAfter=
lockHeld= elapsed=`. The interactable state is stock's own `OptionInteractableCondition`. A launch
with no dialog completes OK `dialog=none outcome=launched`. ERROR only when Launch was pressed and
the dialog could not be read or settled: `-no-dialog` (10 s), `-other-dialog` (another pre-flight
test failed first; its last button is pressed), `-dialog-shape`, `-not-settled`, `-threw`. The
picker is closed through its own Close button whenever the probe ends with it still open.

**Phases.** TWO-PHASE, `RequiresGameLoaded` (the scene is the parse's gate), default 60 s budget,
world-mutating tail role, `recording` post-mission role. After the press the probe settles until
the dialog is gone and the scene stayed 30 frames and 1 s (`outcome=stayed`), or the scene left
(`outcome=launched`). OK payload `path site dialog buttons proceedOffered proceedInteractable
pressed outcome obstructingBefore obstructingAfter`: the facts; the lane judges them. Pure half
`TestCommandLaunchSiteProbe`, applier `ParsekTestCommandAddon.LaunchSiteProbe.cs`, mirrored by
`LaunchSiteProbeSourceSyncTests`.

#### PickUpFlag (additive; a kerbal takes down a flag, the recorded pick-up)

**Why.** A pick-up on a recorded flight is a `SegmentEventType.FlagPickedUp` event the replay
applies after a rewind (`GhostPlaybackLogic.ApplyFlagPickUps`), and no seam verb could take a flag
down, so the capture (`Patches/FlagPickUpCapturePatch.cs` + `ParsekFlight.OnVesselWillDestroy`)
had no lane.

**Stock ground truth (decompiled `FlagSite`, KSP 1.12.5).** `FlagSite.PickUp()` (the toppled
flag's "Pick Up" event; the standing flag's "Take Down" event calls it) reads
`FlightGlobals.ActiveVessel.GetComponent<KerbalEVA>()`, returns silently when there is none or the
kerbal `isRagdoll`, and otherwise calls `KerbalEVA.AddFlag()` and the flag vessel's `Die()`, which
fires `onVesselWillDestroy`, sets `state = DEAD` and (for a non-active vessel) removes it from
`FlightGlobals` inside the call. Both events carry `unfocusedRange = 2`, a range on the right-click
menu only: the method itself has no distance check.

**Grammar.** `cmd=PickUpFlag`, issued in FLIGHT, no args (the pre-launch validator rejects any
key).

**Behavior.** Dispatch defers `not-eva` until the active vessel is an EVA kerbal (PlantFlag /
EvaBoard's defer). The target is the nearest loaded `VesselType.Flag` vessel that is not a ghost
map vessel. REJECTED (gate-class, nothing pressed): `pickupflag-not-eva`, `pickupflag-no-flag`,
`pickupflag-not-near-flag` (beyond 5 m inclusive, the seam's bound over `PickUp`'s missing range
check). Logs `pickupflag start kerbal='..' flag='..' flagPid= dist=`.

**Phases.** TWO-PHASE, `RequiresFlight`, default 60 s budget, world-mutating tail role, `outcome`
post-mission role (PlantFlag's, mirrored), watched by the active-vessel-loss guard. Each poll waits
out a ragdolled kerbal (stock would ignore the press), presses `FlagSite.PickUp()` once (`pickupflag
press flagPid= fire=`), and presses again at most three times in all when the flag still stands 30
polls later. OK once the flag vessel is gone (Unity-null, DEAD or out of the vessel list) and the
scene settled: `pickupflag complete kerbal='..' flag='..' flagPid= fires=`, payload `flag flagPid
kerbal dist fires`. ERROR `pickupflag-threw`, `pickupflag-flag-lost` (the flag went before any
press) or `pickupflag-timeout`. Pure half `TestCommandPickUpFlag`, applier
`ParsekTestCommandAddon.PickUpFlag.cs`, mirrored by `PickUpFlagSourceSyncTests`.

#### EvaMove (additive; an EVA kerbal moved by the player's own input, jetpack or walk)

**Why.** No seam verb could fly a jetpack or walk a kerbal, so the recorder's EVA poll
(`EvaJetpackDeployed` / `EvaJetpackThrustStarted` / `Stopped`) and the ghost's jetpack plume had
no lane (todo EVA-JETPACK-LIVE-LANES-2026-11-23).

**Stock ground truth (decompiled `KerbalEVA`, KSP 1.12.5).** `FixedUpdate` zeroes the movement
targets, calls the protected virtual `HandleMovementInput()` (where the `EVA_Pack_*` keys write
the protected `packTgtRPos`) and then runs the state machine, so a value written after that call
is the one the FSM reads that frame. `ToggleJetpack()` is a silent no-op outside `st_idle_gr`,
`st_idle_b_gr`, `st_idle_fl` and `st_weldAcquireHeading`. `SetWaypoint(Vector3)` drives the walk.
`JetpackIsThrusting` is recomputed every frame.

**Grammar.** `cmd=EvaMove mode=jetpack|walk|hull|jump|flag|hold dir=forward|back|left|right|up|down
seconds=<0.1..30> [stow=true|false] [lamp=on|off] [helmet=on|off]`, issued in FLIGHT. `walk` takes no `up` / `down`.
The last four are for the mod G3 Magnet Boots: `hull` puts him on that side of the nearest ship, boots on, and proves that they hold him:
a second on the hull without a break, at no more than 1 m/s against the ship (`evamove held since= puts= refDist= refSpeed=`). Boots that
hold him elsewhere are switched off and he is moved once he floats; off again, he is put back once (`evamove not held, put back`), then
`evamove-no-effect`. `hold` is the same proof where he stands, and puts him on side `dir` only when he is off the hull. `jump dir=up` jumps off
it; `flag dir=forward` plants a flag on it, couples it to the ship and presses the flag's Take Down, with the ship and the flag still there as its proof
(`evamove flag take down pressed ship= pid= partsBefore= parts= kept=`). `jump` and `flag` refuse `evamove-not-on-hull` off a hull.
`lamp` switches the helmet lamp as he sets off, by the lights key's own call (`KerbalEVA.ToggleLamp()`),
unless it already is as asked. `helmet` takes the helmet off or puts it on before he sets off, by the part menu's own call
(`KerbalEVA.ToggleHelmet(bool)`); where stock refuses (no air to breathe) the step is REJECTED `evamove-helmet-refused`.
Arg-class refusals: `evamove-helmet-invalid`, `evamove-mode-invalid`, `evamove-dir-invalid`, `evamove-seconds-invalid`,
`evamove-stow-invalid`, `evamove-lamp-invalid`.

**Behavior.** Dispatch defers `not-eva` until the active vessel is an EVA kerbal. REJECTED
(gate-class, nothing moved): `evamove-not-eva`, `evamove-no-jetpack`, `evamove-no-fuel`,
`evamove-ragdoll`, `evamove-not-on-ground` (a walk off the ground), `evamove-pack-refused` (the
jetpack toggle left the pack stowed). The direction is frozen in world space at the arm, from the
kerbal's own axes, so paired bursts cancel. The drive is `EvaMoveInputPatch`, a Harmony postfix
on `HandleMovementInput` whose `Prepare` reads `PARSEK_TEST_COMMANDS`, so a player build never
patches; it acts only on the armed kerbal's part flight id. Logs `evamove start kerbal='..'
evaPid= mode= dir= seconds= stow= startUT= packBefore= ` and the nearest loaded non-ghost vessel
as the reference.

**Phases.** TWO-PHASE, `RequiresFlight`, 90 s budget (30 s cap plus 60), world-mutating tail role,
`outcome` post-mission role (the EVA verbs'). It owns its kerbal-lost terminal, so it is not in the
active-vessel-loss watched set. After `seconds` the drive is released (`evamove released ...`);
with `stow=true` the pack is toggled off, re-pressed at most three times 30 polls apart (`evamove
stow press ...`). OK: `evamove complete kerbal='..' evaPid= mode= dir= effect= deployed= moved=
refPid= refDistEnd= refSpeed= stowFires=`, payload `kerbal evaPid mode dir seconds startUT endUT
effect deployed refPid refDistStart refDistEnd refSpeed` (handles: `${label.startUT}` is the
burst's start, the replay target). ERROR `evamove-threw`, `evamove-kerbal-lost`,
`evamove-ragdolled`, `evamove-no-effect` (no thrust frame for a jetpack, under 0.2 m for a walk),
`evamove-stow-refused` or `evamove-timeout`. Pure half `TestCommandEvaMove`, applier
`ParsekTestCommandAddon.EvaMove.cs`, mirrored by `EvaMoveSourceSyncTests`.

#### DumpMapGeometry (additive; the map's drawn geometry, one frame, to a json)

**Why.** A map or Tracking Station screenshot shows WHERE a ghost line went wrong but not WHICH
line it is, which body frame it was drawn in or which vertices stock received; the
`mapRenderTracing` tiers log decisions, not the drawn picture. This verb writes the picture as
data. Full contract (schema `parsek-map-geometry/1`, every field's source, caps, decimation, axes):
`docs/dev/design-map-geometry-dump.md`.

**Grammar.** `cmd=DumpMapGeometry label=<label>`. `label` is REQUIRED and filename-safe,
`CaptureScreenshot`'s rule by delegation (`label-arg-missing`, `label-arg-invalid`), so a PNG and
its geometry pair under one label. No other arg (the pre-launch validator rejects any other key).

**Behavior.** Dispatcher class `RequiresMapScene`: FLIGHT or TRACKSTATION executes, every other
scene DEFERS `not-in-map-scene`. REJECTED (nothing armed): the two label tokens,
`map-view-closed` (FLIGHT with the map closed: an `EnterMapView` step first) and
`not-in-map-scene` (the applier's belt for a scene that changed under the dispatch). On admission
the applier arms two taps together, the marker-position tap
(`MapMarkerRenderer.SetDrawnMarkerTapArmed`) and the orbit arc-clip tap
(`GhostOrbitArcPatch.SetDrawnArcTapArmed`), both observation-only and both cleared when the
capture ends, and starts a coroutine that waits for a LATER
frame and then `WaitForEndOfFrame`, so stock's orbit lines (LateUpdate), Parsek's polylines
(OnPreCull) and the markers (OnGUI) of that one frame are all drawn before it reads them. The
capture writes `<KSP root>/Screenshots/<label>.map.json` through `FileIOUtils.SafeWriteBytes`.

**Phases.** TWO-PHASE, default 60 s budget, `inert` tail role (and `NonMutatingVerbs`, so
FlushAndQuit does not save again after it), `recording` post-mission role. OK
`label= path=Screenshots/<label>.map.json scene=FLIGHT|TRACKSTATION bytes= frame= ghosts= lines=
points= truncated=`, logged `dumpmapgeometry ok ...` (plus a WARN `dumpmapgeometry truncated ...`
naming every dropped total when a cap fired). ERROR `map-geometry-capture-failed reason=<token>`
(`scene-changed`, `map-view-closed` or `threw-<ExceptionType>`) or `map-geometry-timeout`. Pure
half `TestCommandDumpMapGeometry`, applier `ParsekTestCommandAddon.DumpMapGeometry.cs`, recorder
`MapGeometryRecorder` + pure writer `MapGeometryJson`; mirrored by
`MapGeometrySeamVerbSourceSyncTests`, harvested by `ARTIFACT_SHOTS_SUFFIXES` (`.map.json`).

#### MapCamera (additive; frame the stock map camera on a body or a ghost)

**Why.** A map picture is only comparable across runs when the camera is in the same place; the
player's last framing (or stock's default) is not.

**Stock ground truth (decompiled `PlanetariumCamera`, KSP 1.12.5).** `camPitch` / `camHdg` are
radians. `SetDistance(float)` takes SCALED-space units and clamps to `[minDistance, maxDistance]`;
`LateUpdate` clamps the pitch to `[minPitch, maxPitch]`, keeps the camera at least two radii from
the target body (`minRadiusDistance`), and lerps the distance and SmoothDamps the pivot over
several frames. `SetTarget(MapObject)` acts only in FLIGHT or TRACKSTATION; the string / index
overloads fall back to the ACTIVE VESSEL on an unknown name, so the applier targets
`body.MapObject` directly and reads `cam.target` back.

**Stock's orbit-line fade (KSP 1.12.5 IL).** `OrbitRendererBase.DrawOrbit` returns before
`UpdateSpline` / `DrawSpline` while `lineOpacity` is 0, and `SplineOpacityUpdate` moves that
opacity toward 1 or 0 by `0.25 * Time.deltaTime` a frame depending on the camera-distance to
orbit-size ratio, so a full fade takes 4 s at 1x. A picture taken on the settle frame can catch a
line the new framing shows still fading in (or one it hides still fading out). Details:
`docs/dev/design-map-geometry-dump.md` -> "Stock's orbit-line fade".

**Grammar.** `cmd=MapCamera (focus=<body> | recording=<id> [copy=oldest|newest]) [pitch=<deg>]
[heading=<deg>] [distance=<metres>] [hold=<seconds>]`. Exactly one of `focus` / `recording` is
REQUIRED. `focus` is a `FlightGlobals.Bodies` name, exact match first, else the single
case-insensitive match. `recording` is a committed recording's id (`ListHandles kind=committed`,
`rec<i>`): the camera goes onto that recording's ghost map vessel, as a double click on its icon
does. A looped mission that overlaps itself has one map vessel per launch still flying; `copy`
takes the `newest` launch (the default) or the `oldest`, picked once at the apply. `pitch` in [-90, 90] (90 = looking straight down, 0 =
edge-on), `heading` in [-360, 360], `distance` in (0, 1e13] metres from the body's centre, `hold`
in [0, 10] real seconds (default 0); each optional (absent keeps the camera's current value),
invariant-culture, finite. The first failing arg in the order focus, recording, copy, pitch,
heading, distance, hold decides the refusal.

**Behavior.** Dispatcher class `RequiresMapScene` (as `DumpMapGeometry`). REJECTED (nothing
moved): `mapcamera-focus-arg-missing`, `mapcamera-unknown-body`, `mapcamera-recording-invalid`
(blank, or beside `focus`), `mapcamera-copy-invalid` (another word, or without `recording`),
`mapcamera-pitch-invalid`,
`mapcamera-pitch-out-of-range`, `mapcamera-heading-invalid`, `mapcamera-heading-out-of-range`,
`mapcamera-distance-invalid`, `mapcamera-distance-out-of-range`, `mapcamera-hold-invalid`,
`mapcamera-hold-out-of-range`, `map-view-closed`, `not-in-map-scene`,
`mapcamera-no-ghost-vessel` (the recording has no ghost map vessel now: an unknown id, no launch in
flight, or a stretch the map draws no orbit for). ERROR at apply: `mapcamera-no-camera` (no `PlanetariumCamera.fetch`),
`mapcamera-focus-not-targetable` (no `MapObject`), `mapcamera-focus-not-applied` (stock did not
take the target). The applier then sets `camPitch` / `camHdg` (radians) and `SetDistance(metres /
ScaledSpace.ScaleFactor)`.

**Phases.** TWO-PHASE, default 60 s budget, `world-mutating` tail role (it moves the live map
camera; `EnterMapView`'s reasoning), `recording` post-mission role. Each poll measures the
camera-to-target scaled distance; settled once at least one LateUpdate ran and that distance is
within 0.1 % of the distance stock holds, or it has stayed still for 3 frames (stock's clamp may
hold it away from the request). With `hold` above 0 the settled camera then holds the head that
many WALL-CLOCK seconds (logged `mapcamera settled, holding focus= hold= frames=`), checking only
that the scene is still a map scene, and reads the camera back at the end. Wall clock, because
the fade runs on `Time.deltaTime`, which is scaled time: at 1x the two agree, under physics warp
the fade runs faster per real second, at on-rails warp `timeScale` stays 1, and paused
(`timeScale` 0) the fade does not run at all, so no hold finishes it. Game time moves during the
hold. The settle gets the 60 s budget MINUS the hold
(`TestCommandMapCamera.SettleBudgetSeconds`), so settle plus hold never outruns the step budget
the harness sizes the step by. OK `focus= pitch= heading= distance= pitchClamped=
distanceClamped= frames= hold=` with the values stock HOLDS after its clamps (degrees, metres)
and whether each differs from the request; logged `mapcamera ok ...` with stock's `minPitch` /
`maxPitch` and the hold; `focus` is then the ghost's vessel name (`Ghost: <ship>`) for a
`recording=` request, which also logs `mapcamera ghost focus recording= copy= cycle= pid= copies=
vessel=` before the move. ERROR `mapcamera-scene-lost` (the map closed or the scene left, while
settling or holding) or `mapcamera-not-settled`. Pure half `TestCommandMapCamera`, applier
`ParsekTestCommandAddon.MapCamera.cs`, mirrored by `MapGeometrySeamVerbSourceSyncTests`.

#### PartParitySweep (additive; one time-boxed step of the part ghost parity capture)

**Why.** A ghost part that draws differently from the real part (a missing mesh, a wrong skin, a
shroud the real part hides) is only seen today when someone happens to look. The part ghost
parity tool spawns every part as a real one-part vessel beside its Parsek ghost, photographs the
pair and measures the difference. Full contract (cases, capture, files, measures, lanes):
`docs/dev/design-part-ghost-parity.md`, section 7 for the verb.

**Grammar.** `cmd=PartParitySweep label=<label> [op=reset|run] [filter=<csv of globs>] [source=<csv>]
[skins=default|all] [states=none|all|<csv>] [contexts=none|<csv>] [fx=none|all|<csv>]
[views=required|all|<csv>] [tile=256..1024] [shard=<k>/<n>] [limit=<n>] [controls=true|false] [maxSeconds=60..480]
[settleProbe=true|false]`. `label`
is REQUIRED and filename-safe, `CaptureScreenshot`'s rule by delegation. `states=` / `contexts=`
(both default `none`) select the deployed-state and context cases instead of the stowed sweep
(part ghost parity design, Appendix D.2; `air` stands alone in `contexts=`). `fx=` (default
`none`; words `plume`, `rcs`, `heat`, `plate`) selects the visual-effect cases instead (Appendix
E.5) and names no `states=` and at most `contexts=air` beside it. `settleProbe=true` (default false)
adds the report-only settle measurement to the log (4.1 of that design). Every present arg
that does not parse is REJECTED with its own token, never clamped: `label-arg-missing`,
`label-arg-invalid`, `op-arg-invalid`, `filter-arg-invalid`, `source-arg-invalid`,
`skins-arg-invalid`, `states-arg-invalid`, `contexts-arg-invalid`, `fx-arg-invalid`,
`views-arg-invalid`,
`tile-arg-invalid`, `shard-arg-invalid`, `limit-arg-invalid`, `controls-arg-invalid`,
`maxseconds-arg-invalid`, `settleprobe-arg-invalid` (the parse order). A well-formed `contexts=air` step parses like any
other (the interim `air-runs-not-built` refusal was dropped when design D.10 S7 built the air
context), and so does an `fx=` one, in orbit or with `contexts=air` (the interim
`fx-runs-not-built` refusal was dropped once Appendix E.9 pieces F3 and F7 built both).

**Behavior.** Dispatcher class `RequiresFlight` (other scenes DEFER `not-in-flight`). After the
arg parse the applier admits the host (`PartParityAirContext.DecideAdmission`, the runner's own
rule over `TestCommandPartParitySweep.DecideHostAdmission(args, ...)`):
REJECTED `no-active-vessel` or `host-not-orbiting` (the active vessel's situation is not
`ORBITING`; the co-orbital spawns need an orbiting host). An air run (`contexts=air`) instead
needs a host PRELAUNCH or LANDED within 500 m of the pad, else REJECTED `host-not-at-pad`
(detail `situation=<s> distanceToPad=<m>m`; design D.4). On admission it starts the capture
engine's step coroutine (`PartParitySweepRunner.RunStep`), driving its enumerator by hand so a
throw inside it ends the step at once. `op=reset` clears `<KSP root>/parsek-partparity/<label>/`;
`op=run` processes cases in the stable order until its `maxSeconds` time box ends and resumes
from the files on the next step.

**Phases.** TWO-PHASE, 540 s budget (`DeferralBudget.PartParitySweepSeconds`, the largest time
box plus the last wave's teardown), a `DEFERRED_SEAM_VERB` (a spec's step budget stays at or under
540 s), `world-mutating` tail role (it spawns and removes vessels; absent from `NonMutatingVerbs`,
so FlushAndQuit saves after it), `recording` post-mission role. OK `label= done=true|false next=
cases= complete= crashed= setupFaults= controls=ok|bad|pending|off wall=`, the engine's payload,
logged `partparitysweep complete label= elapsed= ...`. ERROR `partparity-step-failed
reason=<token>[ detail=<detail>]` (the engine reported a failure, threw `threw-<ExceptionType>`,
or ended without reporting, `no-result`) or `partparity-timeout` (the budget ran out; the
coroutine is stopped and fenced). Pure halves `TestCommandPartParitySweep` (args, refusals,
admission, payload) and `PartParitySweepCompletion` (poll decision, ERROR vocabulary), applier
`ParsekTestCommandAddon.PartParitySweep.cs`; mirrored by `PartParitySweepSourceSyncTests`
(`validate_part_parity_sweep_step` pre-launch).

#### FarWatch op=markermenu / op=markerwatch (additive; the flight map ghost marker menu)

**Why.** A ghost with no map ProtoVessel is drawn in the flight map as a Parsek marker, and a
left click on it opens `ParsekFlightGhostMarkerMenu` with one Watch entry (todo
MAP-MARKER-GHOST-MENU). A lane proves that menu only when the seam reaches it the way a click
does: through the marker's own click handler and the menu button's own callback, never by
calling `HandleWatchRequest` itself. The rest of the `FarWatch` verb (`start` / `stop` /
`status` / `cycle` / `node` / `alarm` / `autosave`) is in `design-far-watch.md` 17.4.

**Grammar.** `cmd=FarWatch op=markermenu (index=<n> | tree=<id|handle> | rec=<recording id>)`
(exactly one target; the start path's resolver) and `cmd=FarWatch op=markerwatch` (no args).
`mode=`, `via=` and `dt=` on either op, and any target on `markerwatch`, are REJECTED
`marker-arg-unread`; a missing or doubled target is `target-missing` / `target-ambiguous`, a
bad index `index-invalid` (pure `TestCommandFarWatch.TryParseArgs`, mirrored by hlib's
`validate_far_watch_step` and `FarWatchSourceSyncTests.test_the_marker_menu_ops`).

**`op=markermenu` (two-phase, `MarkerMenuBudgetSeconds` = 10 s).** REJECTED
`no-map-markers` (no `ParsekFlight.MapMarkers`) or `map-closed` (`MapView.MapIsEnabled`
false). Otherwise it logs `farwatch marker menu requested index= recId= tree= open=` and arms
one click on that committed index (`[MapMarker] Ghost marker seam click armed: rec=`). The
click runs inside `DrawMapMarkerAt`, after `MapMarkerRenderer.DrawMarkerAtScreen` and before
the drawing scope resets, on the marker's next Repaint pass only
(`ParsekFlightMapMarkers.ShouldRunSeamGhostMarkerClick`): it calls the cached marker click
handler with a left-click `MarkerClickContext`, so `ShouldOpenGhostMarkerMenu` decides and
`OpenGhostMarkerMenu` opens, exactly as for a player; only the pointer hit test is skipped
(`[MapMarker] Ghost marker seam click: rec= key= label='' screen=(x,y) handled=`). The poll
(`TestCommandFarWatch.DecideMarkerMenuCompletion`) answers OK as soon as the menu stands for
the index, with payload `index recId ghost label enabled reason` read off the live entry
(its label function, `OptionInteractableCondition`, its tooltip reason; logged `farwatch
marker menu opened index= recId= ghost='' label= enabled= reason= elapsed=`). ERROR
`map-closed` (the map closed under the wait), `marker-menu-not-opened` (the click ran and no
menu stands for the ghost: the handler declined) or `marker-not-drawn` (no marker for that
index drew within 10 s); each disarms the click (`Ghost marker seam click disarmed: rec=
reason=`) and logs `farwatch marker menu error reason= index= open= elapsed=`.

**`op=markerwatch` (single-phase).** REJECTED `marker-menu-not-open` (no menu stands),
`marker-entry-missing` (no button to press), or `marker-entry-refused:<reason or label>` when
the entry is greyed (`TestCommandFarWatch.MarkerEntryRefusal`: the hover reason, else the
label, else `(none)`). An enabled entry is logged `farwatch marker entry index= recId= label=
enabled= reason=` and pressed through `DialogGUIButton.OptionSelected` (the menu's press
body, `[MapMarker] Ghost marker menu Watch pressed: ... action=`, then stock's dismiss on
select). A near watch is entered inside the press and a far start begun (read it with
`op=status`); OK `farwatch marker watch pressed index= label= watched=<before>-><after>
farState= menuOpen=`, payload the open payload plus `watchedBefore watchedAfter state`.
Pure halves in `TestCommandFarWatch`, applier `ParsekTestCommandAddon.FarWatch.cs`, xUnit
`FlightGhostMarkerMenuSeamTests` (it also source-gates the click's place in the draw scope
and that the seam never opens the menu or watches by itself). Lane `FW-21-marker-menu-watch`.

#### FarWatch op=iconmenu / op=iconwatch (additive; the ghost icon menu in flight)

**Why.** A ghost with a map vessel (the map icon steps: every ghost but a Recovered, Boarded
or Disassembled one gets one) is drawn in the flight map by stock's own icon, and a left
click on that icon opens the ghost icon menu (`GhostIconClickPatch.OpenGhostIconMenu`:
Focus, Set As Target, Watch). It is the player's usual way to watch a ghost from the map. A
lane proves it only when the seam reaches it the way a click does: through the icon's own
click and the Watch button's own callback, never by calling `OpenGhostIconMenu` or
`HandleWatchRequest` itself.

**Grammar.** `cmd=FarWatch op=iconmenu (index=<n> | tree=<id|handle> | rec=<recording id>)`
and `cmd=FarWatch op=iconwatch`, with the marker ops' argument rules and refusals
(`marker-arg-unread`, `target-missing`, `target-ambiguous`, `index-invalid`; hlib's
`FARWATCH_MARKER_OPS` / `FARWATCH_MENU_OPEN_OPS`, `FarWatchSourceSyncTests.test_the_icon_menu_ops`).

**`op=iconmenu` (single-phase).** REJECTED `map-closed` (`MapView.MapIsEnabled` false),
`icon-map-vessel-missing` (`GhostMapPresence.TryGetGhostMapVesselForRecording` finds no map
vessel for the index) or `icon-click-missing` (no orbit renderer, or the stock method is not
found). Otherwise it logs `farwatch icon menu requested index= recId= tree= pid= ghost=''
mapObject= open=` and invokes stock's `OrbitRendererBase.objectNode_OnClick(null,
Mouse.Buttons.Left)` on the map vessel's orbit renderer, so the Harmony prefix
`GhostIconClickPatch` takes the click with all its gates (`[GhostMap] Ghost icon clicked: ''
pid= recIndex= via=icon click`); only the pointer hit test is skipped. OK when the menu then
stands for the index (`GhostIconClickPatch.CurrentGhostMenuRecordingIndex`), with the marker
menu's payload `index recId ghost label enabled reason` read off the live Watch entry
(`farwatch icon menu opened index= recId= ghost='' label= enabled= reason=`); else REJECTED
`icon-menu-not-opened` (`farwatch icon menu error reason=`, or `farwatch icon click threw:`).

**`op=iconwatch` (single-phase).** REJECTED `icon-menu-not-open` (no icon menu stands),
`icon-entry-missing`, or `icon-entry-refused:<reason or label>` on a greyed entry
(`TestCommandFarWatch.IconEntryRefusal`). An enabled entry is logged `farwatch icon entry
index= label= enabled= reason=` and pressed through `DialogGUIButton.OptionSelected` (the
menu's press body: `HandleWatchRequest` via `icon menu`, then stock's dismiss on select); OK
`farwatch icon watch pressed index= label= watched=<before>-><after> farState= menuOpen=`,
payload the open payload plus `watchedBefore watchedAfter state`. Applier
`ParsekTestCommandAddon.FarWatch.cs`, xUnit `FlightGhostIconMenuSeamTests`. Lane
`FW-36-icon-menu-watch`.

#### FarWatch op=pausemenu (additive; stock's pause menu during a far watch)

**Why.** During a far watch stock's pause menu greys only Save; Load, Revert, Space Center,
Tracking Station, Quit and Main Menu stay live, and their click ends the far watch first,
then runs stock's own button from a freshly drawn menu (`design-far-watch.md` 9.3). A lane
proves that only when the seam reaches the menu the way Esc and a click do: stock's own
`PauseMenu.Display()` (so `FarWatchPauseMenuPatch`'s `draw` postfix wraps the buttons) and
the button's own `onOptionSelected`, never by calling `FarWatchController.EndFromPauseMenu`.

**Grammar.** `cmd=FarWatch op=pausemenu button=<revert|load|save|spacecenter|tracking|quit|mainmenu>
[press=true|false]` (`press` absent = false). Any other key on it, and `button=` / `press=` on
any other op, is REJECTED `pausemenu-arg-unread`; a missing or unknown button is
`button-missing` / `button-invalid`, a press other than `true` / `false` `press-invalid` (pure
`TestCommandFarWatch.TryParseArgs`, mirrored by hlib's `validate_far_watch_step` and
`FarWatchSourceSyncTests.test_the_pausemenu_op`). The button maps onto
`FarWatchPauseMenuButtons.LabelKeys` (`IsPauseMenuButtonLabelIndex`; Save carries both of its
label keys).

**Behaviour.** REJECTED `no-pause-menu` when stock's menu does not exist. The menu is opened
with `PauseMenu.Display()` when closed, the named `DialogGUIButton` found in its dialog by the
label key (REJECTED `pausemenu-button-missing`, menu closed again), and its
`OptionInteractableCondition` read; logged `farwatch pausemenu button= labelIndex= label=""
interactable= farWatch=<state> press= wasOpen= tooltip=""`. Without a press the menu closes
again (when the op opened it) and the answer is OK at once with payload `button labelIndex
interactable farWatch pressed=False`. With `press=true` a greyed button is REJECTED
`pausemenu-button-disabled` (a click cannot land on it); otherwise `onOptionSelected` runs (the
click body) and the op logs `farwatch pausemenu press button= labelIndex= farWatchBefore=
farWatchAfter= menuOpen= awaitScene=`. Space Center, Tracking Station and Main Menu are
TWO-PHASE (120 s, the verb's budget): OK once that scene has drawn
`PauseMenuSceneSettleFrames` = 15 frames (`DecidePauseMenuPressCompletion`; logged `farwatch
pausemenu complete button= scene= farWatchAtPress= elapsed=`, payload plus `scene`), ERROR
`pausemenu-timeout` past the budget (for example stock's leave-without-saving popup when the
ship is not clear to save). The other buttons open a stock dialog in the flight or run after
the hand-back, so they answer OK at once with `pressed=True`; read the rest from the log
(`pause menu button=<label> after the far watch ended (<s>): stock's button ran`). Pure halves
in `TestCommandFarWatch`, applier `ParsekTestCommandAddon.FarWatch.cs`, xUnit
`FarWatchLaneSeamTests`. Lane `FW-32-far-watch-pause-menu-exit`.

### Addon lifecycle

`ParsekTestCommandAddon` mirrors `TestRunnerShortcut`: `[KSPAddon(KSPAddon.Startup.Instantly, true)]`
with `DontDestroyOnLoad(gameObject)` in `Awake`, a singleton guard (destroy the duplicate),
and per-frame work in `Update`. It subscribes `GameEvents.onGameSceneLoadRequested` to
set a `sceneTransitioning` flag and a small settle counter (cleared a couple of frames
into the new scene), exactly the scene-scoped-state pattern `TestRunnerShortcut` uses for
its input lock.

`Awake` env gate: if `Environment.GetEnvironmentVariable("PARSEK_TEST_COMMANDS") != "1"`
(exact match, fail-closed), the addon logs one Verbose line and disables itself (no
polling, no file access). Only the literal `1` arms it.

Two more automation-only behaviours ride on the same arm (both inert unless
`PARSEK_TEST_COMMANDS=1`):

- Focus-lock suppression (`TestCommands/AutomationFocusLockSuppressionPatch.cs`). A Harmony
  prefix on the private `OnApplicationFocus(bool focus)` of `FlightDriver`, `EditorDriver`,
  `SpaceCenterMain`, `KSP.UI.Screens.UISpaceCenter` and `MainMenu` skips the stock body when
  `focus == false`, so an unfocused automation KSP never takes the `ControlTypes.All` locks
  `flightDriver_ApplicationFocus`, `EditorDriver_AppFocus`, `ksc_ApplicationFocus` and
  `applicationFocus` (which made the seam refuse `WarpToUT` with `warp-locked` and stalled the
  editor launch). `focus == true` runs stock, which removes
  the lock as before. Its `Prepare()` reads the env itself (the two Instantly addons wake in
  no fixed order), so a player build applies zero targets. No lock can predate the patch:
  it is applied in the LOADING scene, before any of the five owners exists. Log: one
  `Info` `focus lock suppression armed targets=5` at patch time (a `Warn` naming the count when
  fewer resolve) and, per suppression, a rate-limited (30 s per lock id) `Info`
  `focus lock suppressed scene=<scene> owner=<type> lockId=<id> ...`.
- Boot window placement (`TestCommands/AutomationWindowPlacement.cs`, pure;
  `AutomationWindowPlacementNative.cs`, the OS calls; `ParsekTestCommandAddon.WindowPlacement.cs`,
  the coroutine Awake starts). Env, read once: `PARSEK_AUTOMATION_DESKTOP_ID` (a virtual
  desktop GUID) and `PARSEK_AUTOMATION_RETURN_FOREGROUND` (a decimal HWND). The run finds
  this process's window by pid (waiting up to 10 s for it to be shown), moves it with the
  documented `IVirtualDesktopManager.MoveWindowToDesktop` (a raw vtable call, no
  `[ComImport]`; retried every 0.25 s within the same 10 s, because the desktop manager can
  refuse a window it has not registered yet), then, if this window is foreground (waiting up
  to 2 s for the launch focus grab) and the return window still exists, calls
  `SetForegroundWindow(returnHwnd)`. It ends with exactly one `Info` line, also on failure:

  ```
  [Parsek][INFO][TestCommands] window placement desktop=<moved|failed hr=0xXXXXXXXX|skipped|no-window> foreground=<returned|not-foreground|failed|skipped> hwnd=0x<hex> moveAttempts=<n> elapsedSec=<s.ss>[ desktopEnv=invalid][ returnEnv=invalid][ fgReason=<return-window-gone|set-foreground-refused|not-windows|exception>][ error=<ExceptionType>]
  ```

  With neither env var set it logs `desktop=skipped foreground=skipped` at once and touches
  no window. Report-only: the harness minimises the window itself whenever the line does not
  say `desktop=moved`.

On first armed frame: acquire/inspect the lock (`DecideLockOwnership`), replay the journal
into the in-memory phase map, reconcile any `CLAIMED`/`EXECUTED` leftovers (crash
recovery, above), and seed the in-memory processed-id set + command-file byte offset.

### The pump (per `Update`, main thread)

1. If not armed, return. If `HighLogic.LoadedScene == LOADING`, `sceneTransitioning`, or
   the settle counter > 0, return (no safe point).
2. If an in-game test batch is running, return - do not execute other commands mid-batch.
   The gate is an OR of BOTH runners that can own a batch: the runner the addon owns for
   `RunTests`, AND the interactive Ctrl+Shift+T runner (via
   `TestRunnerShortcut.ActiveRunnerForGating`). Both share the campaign-isolation baseline
   machinery, so a command overlapping either batch could corrupt the save under test; the
   pure `DecideDispatch` re-checks this via `DispatchState.BatchRunning`.
3. Read any whole new lines appended since the last byte offset. Parse each into the
   pending FIFO queue (skipping ids already terminal per the journal / processed set). The
   addon opens the command file for reading with `FileShare.ReadWrite` so the external
   orchestrator (which holds its own share-all append handle) can keep appending while the
   addon reads; neither side takes an exclusive lock on the command file.
4. Look at the head command only. Build a `DispatchState` snapshot from Unity
   (scene, `HighLogic.CurrentGame != null`, `ParsekSettings.Current != null`, recorder
   recording, `activeTree != null`, transitioning, batch running, journal phase for this
   id) and call the pure `DecideDispatch(parsed, state)`:
   - `Reject(reason)`: write terminal `REJECTED`, journal `CLAIMED`+`EXECUTED`+`DONE`
     (no side effect), advance.
   - `Interrupted`: write terminal `INTERRUPTED`, journal `DONE`, advance (crash recovery).
   - `Defer(reason)`: leave at head; if it has exceeded its per-command deferral budget,
     convert to `TIMEOUT` terminal and advance; else return and retry next frame.
   - `Execute`: journal `CLAIMED`, run the verb handler (below), journal `EXECUTED`, write
     the terminal response, journal `DONE`, advance. `RunTests` and `FlushAndQuit` are
     multi-frame/terminal-process and handled specially (below).

Per-poll logging follows the batch-counting convention (one summary line: lines read, N
parsed, N deferred), with bounded per-command Info lines (command counts are small).

### Verb handlers and their preconditions

| Verb | Scene/state precondition | Action | Success payload |
|---|---|---|---|
| `SetSetting` | game loaded (`ParsekSettings.Current != null`), any scene; else Defer | typed whitelist setter mutates `ParsekSettings.Current` | `name`, `value` echoed |
| `StartRecording` | FLIGHT with a loaded, unpacked active vessel, not restoring/re-fly/merge-journal; else Defer | `ParsekFlight.StartRecording(...)`, then RE-SAMPLE `HasLiveRecorderForTagging()`; a refusal (vessel not ready / packed / guard blocked) is `ERROR msg=start-refused`, never a false OK (F4) | `recordingId`, `already=true` if a recorder was live |
| `StopRecording` | FLIGHT; else Defer | `ParsekFlight.StopRecording()` (idempotent: OK with `idle=true` if no recorder) | `stopped` bool |
| `CommitTree` | FLIGHT with `activeTree != null`; if no tree -> `ERROR msg=no-active-tree` (mirrors `CommitTreeFlight`'s guard). In a SETTLED non-FLIGHT scene it is `REJECTED msg=not-in-flight` at once rather than the usual FLIGHT-verb defer (`TestCommandDispatcher.RejectOutsideFlightVerbs`, below) | `ParsekFlight.CommitTreeFlight()` | `committed=true` |
| `DiscardTree` | FLIGHT; if no active tree -> OK `nothing=true` | stop recorder if live, then `ParsekFlight.AutoDiscardActiveTreeWithMessage(reason, screenMessage, ledgerRecalcReason)` (the wrong-context-caller entry point) with test-command-specific strings | `discarded` bool |
| `RecordingState` | any scene (read-only); with the optional `awaitRecorderLive=refly`, Defer `refly-recorder-not-live` until a recorder AND a re-fly session marker are live (S4.4; a bad value Rejects `await-recorder-live-arg-invalid`) | snapshot recorder/tree state (reuses `RecorderStateLog.FormatRecState` inputs) | `recording`, `tree` (the `RecordingTree.Id` of the active tree, empty when none - adjudication B), `points`, `scene` |
| `RunTests` | any scene the runner supports; else Defer | `InGameTestRunner.RunAll()` (no `category`) or `RunCategory(category)`; with `isolated=true` (R5) the `*IncludingFlightRestore` variant instead, which also admits `RestoreBatchFlightBaselineAfterExecution` tests and restores a flight baseline after each. An `isolated` value other than the exact lowercase `true`/`false` is REJECTED `isolated-arg-invalid` (fail-closed: a silent fallback would run the ordinary filter and print an all-skipped tally that reads like a Parsek defect). Response deferred until `IsRunning` goes true->false and `ExportResultsFile` ran | `passed`, `failed`, `skipped`, `results=parsek-test-results.txt` |
| `LoadGame` | any scene incl. MAINMENU (the BOOT CHANNEL); Reject if a recorder is live (`msg=recording-active`, unless `allowLiveRecorder=refly` is passed AND a re-fly session marker is live, or `allowLiveRecorder=quickload playerLoad=true` is passed and none is - RF-3/A1) or a load is already in flight (`msg=load-in-flight`) | long-running two-phase (like `RunTests`): journal `CLAIMED` -> initiate load (`HighLogic.SaveFolder = dir`; `GamePersistence.LoadGame(...)`; `FlightDriver.StartAndFocusVessel(...)` - the same Assembly-CSharp-only sequence as v0.5.4 `TestingTools.LoadSave`, no kRPC types); response deferred until the new scene settles (pure `TestCommandLoadGame.DecideLoadCompletion`): a settled FLIGHT scene with `HighLogic.CurrentGame != null`, Parsek's `onFlightReady` observed by the NEW scene's `ParsekFlight` and the active vessel unpacked -> journal `EXECUTED` + terminal `OK` (the waited frames / seconds logged as `loadgame flight-ready wait:`); a FLIGHT scene that does not become flight-ready and unpacked within 60 s (`TestCommandLoadGame.FlightReadyWaitMaxSeconds`) or the load budget -> `ERROR msg=load-flight-ready-timeout`; a settle-back to MAINMENU -> `ERROR msg=load-failed-returned-to-menu` (a failed flight boot, e.g. an NRE in `FlightDriver.Start` on an incompatible save); the LoadGame budget expiring -> `ERROR msg=load-timeout`. A null / incompatible game detected up front (before two-phase) is still `ERROR msg=load-failed`; a race save turned back at the main menu (`ParsekRaceBoot.AllowsStart`, multiplayer R2-02; not on the flight route) is `ERROR msg=load-refused` | `scene`, `save`, `allowLiveRecorder`, `focusPid`, `playerLoad`, `backupFault`, `loadFault`, `unscoredConfirm` |
| `MissionMark` | any scene | emit a stable `[Parsek][Info][TestCommands] MISSIONMARK label=<label> ut=<ut>` log line (H3-style correlation) | `label` echoed |
| `CaptureScreenshot` | any scene (the `ExportRenderManifest` row; the safe-point gate already excludes LOADING / a transition / the settle window, which is when a capture would photograph a black frame) | pre-delete a colliding target, then the reflectively-resolved `UnityEngine.ScreenCapture.CaptureScreenshot(<KSP root>/Screenshots/<label>.png, superSize)`; TWO-PHASE, holding the head until the file reports the same non-zero size on two consecutive polls | `label`, `path` (relative), `bytes` (settled), `superSize`, `overwrote` |
| `UiAction` | game loaded, any scene that HOSTS the Parsek UI (FLIGHT / SPACECENTER); a scene with no host is `REJECTED ui-host-unavailable`, never a defer | per `op`: write a window's `IsOpen`, write a tab selector, `ParsekUI.SetUiComplexityMode` + the production `Update` latch, write a window rect (CLAMPED to that window's own resize floor), walk the window table read-only, move the OS cursor (`user32!SetCursorPos` after `ClientToScreen`), capture one in-memory GUI tree and locate a control by text, drive a window's set-of-expanded-keys, call `StructureListWindowUI.OpenForMission`, or report the live `PopupDialog`. Every op read-back-verified - and every op that changes drawn state TWO-PHASE, holding the head for one DRAWN frame (or, for `find`, for one CAPTURE) so the read-back describes what the game did rather than the value just written | per op: `op window open already` / `op window tab index already` / `op mode already` / `op window rect clamped minW minH` / the describe inventory (`scene complexity count` + seven keys per window) / `op x y park sx sy via` / `op window text ctrl match matches x y w h cx cy` / `op window key state changed expanded total` / `op window target id title steps open` / `op open count name title buttons nbuttons` |
| `DumpGuiTree` | any scene (the `CaptureScreenshot` row) | `GuiTreeRecorder.ArmForNextRepaint(label)` from the Update-phase pump (the recorder REFUSES to arm from inside an IMGUI pass), then TWO-PHASE, holding the head until the recorder reports THIS arm's dump written to `<KSP root>/Screenshots/<label>.gui.json` | `label`, `path` (relative), `bytes`, `windows`, `nodes`, `patched` (`<ok>/<of>`, the arm-time reading), `hits` |
| `FlushAndQuit` | any scene (incl. menus) | if a game is loaded, force a scenario/game save so committed data is durable, THEN `Application.Quit()` deferred one frame; response + journal `DONE` written and flushed BEFORE quitting. Deliberately replaces kRPC master's `Quit()` RPC (a bare `Application.Quit()`, not commit-safe). `stay=` is the harness's own argument for a shared boot (`run.py --shared-boot`; refused in a spec): `flush` saves the same way and keeps the process; `menu` saves nothing, unloads to the main menu past the scene-exit interceptor, and arms the read cursor to start over once the command file is shorter than what was read. | `saved` bool; `scene` for `stay=menu` |

Notes:
- `StartRecording` when already recording relies on `FlightRecorder`/`ParsekFlight`
  guards (`CanStartRecorderWithActiveTreeHead`); the handler reports `OK already=true`
  rather than forcing a second recorder.
- `DiscardTree` entry point: there is no whole-tree UI "Discard" button to reuse, so the
  handler calls `ParsekFlight.AutoDiscardActiveTreeWithMessage(reason, screenMessage,
  ledgerRecalcReason)`, which exists precisely for wrong-context callers and lets the
  command supply test-command-specific strings. It deliberately does NOT call
  `AutoDiscardIdleActiveTree`, which hardcodes an "idle on pad" screen toast and the wrong
  ledger-recalc reason for a scripted discard.
- `RunTests` and `LoadGame` are the two long-running verbs: each is `CLAIMED` + started,
  then the pump gates all other commands until the operation settles. For `RunTests`, when
  the batch finishes and results export, the handler reads `Passed/Failed/Skipped`, writes
  the terminal response, and marks `EXECUTED`+`DONE`. A crash mid-batch leaves it `CLAIMED`
  -> reported `INTERRUPTED` on restart (the batch's own `TestBatchMarker` crash-reconcile
  handles the save side).
- `LoadGame` is the BOOT CHANNEL: it is the seam's way to boot the automation instance into
  a specific save without any kRPC linkage (kRPC RPCs are not available at the main menu).
  Its `save=<folder> name=<file>` values are percent-encoded like every other arg. It
  executes at `MAINMENU` because the pump's safe-point gate permits any non-`LOADING`,
  settled scene, and `LoadGame` declares no FLIGHT/game precondition. It is two-phase like
  `RunTests`: `CLAIMED` when the load is kicked off, then the pump defers all other commands
  until the new scene settles with `HighLogic.CurrentGame != null`, at which point the
  handler writes the terminal response (`scene=`, `save=`) and marks `EXECUTED`+`DONE`. A
  crash mid-load leaves it `CLAIMED` -> reported `INTERRUPTED` on restart (the journal file
  survives the scene load). Mid-flight, `LoadGame` is Rejected while a recorder is live
  (`recording-active`); the orchestrator must `CommitTree` / `DiscardTree` first, so the
  verb never silently discards an in-flight recording. THE ONE EXCEPTION is RF-3/A1's
  `allowLiveRecorder=`: `refly` admits the load while a re-fly session marker is live, and
  `quickload` admits a `playerLoad=true` load while none is, so the seam can drive the
  player's F9 with the recorder running; in any other state the reject is unchanged.
- `FlushAndQuit` does NOT auto-commit an in-flight recording. Committing is done only by
  explicit `CommitTree` or a real scene-exit; a bare quit from flight has never persisted
  a live uncommitted recorder, and the command preserves that. To keep an in-flight
  recording, the orchestrator sends `CommitTree` before `FlushAndQuit`.

### Deferral budgets (per-command TIMEOUT)

Each command carries a deferral budget: the maximum wall-clock time it may sit at the head
of the queue in `Defer` before the pump converts it to a `TIMEOUT` terminal and advances
(so a never-satisfiable command never wedges the run). The DEFAULT budget is 60 s
wall-clock. Some verbs need a different bound and override the default:

| Verb | Deferral budget | Rationale |
|---|---|---|
| (default) | 60 s | covers ordinary scene-settle / game-loaded waits |
| `StartRecording` | scene-wait budget | may wait for FLIGHT with an unpacked active vessel; sized to the scene-arrival wait rather than a fixed 60 s |
| `RunTests` | batch budget from the scenario spec | a full in-game batch can run minutes; the budget comes from the scenario's declared runtime budget, not a fixed default |
| `LoadGame` | load budget (e.g. 300 s) | a cold `GamePersistence.LoadGame` + scene settle can take minutes on a large save; longer than the default, shorter than an infinite hang |
| `CaptureScreenshot` | (default) 60 s | TWO-PHASE but deliberately NOT in `DEFERRED_SEAM_VERBS`, the `EnterWatchMode` shape: the completion is a file poll that lands in a frame or two, so a capture still unwritten after a minute is broken rather than slow, and a longer budget would only delay the diagnosis |
| `DumpGuiTree` | (default) 60 s | TWO-PHASE and NOT in `DEFERRED_SEAM_VERBS`, the `CaptureScreenshot` shape: the wait is one Repaint pass plus the `LateUpdate` that flushes it, and the RECORDER gives the arm up on its own after 900 frames (`GuiTreeRecorder.ArmTimeoutFrames`, ~15 s at 60 fps) - so this budget is a backstop behind a shorter bound, not the primary one |
| `UiAction` | (default) 60 s | bounds the game-not-loaded dispatch defer AND the one-frame settle wait of its two two-phase ops. A settle that has not landed in a minute means the game stopped drawing, not that it is slow, so the default is the right size and the terminal is named `ui-action-not-settled` rather than spelled like a refusal |
| `GoToEditor` | 120 s | TWO-PHASE, the `ExitToSpaceCenter` class: the building click's persist + the EDITOR scene load, then (with `craft=`) the in-scene editor restart of the craft load; no save is parsed off disk, so NOT a `DEFERRED_SEAM_VERB` |
| `LaunchFromEditor` | 180 s | TWO-PHASE: stock's pre-flight checks, the craft save and the FLIGHT bootstrap of a NEW vessel; `StartRecording`'s scene-wait size, NOT a `DEFERRED_SEAM_VERB` |
| `RealSpawn` | 120 s | TWO-PHASE, the `TimeJump` size: the row press runs the epoch-shift jump synchronously and the wait is the playback loop's spawn at the new UT; NOT a `DEFERRED_SEAM_VERB` |
| `Recover` | 120 s | TWO-PHASE, the `ExitToSpaceCenter` size: stock's save, the Space Center load and the 8-frame delay before `VesselRetrieval.recoverVessels`; NOT a `DEFERRED_SEAM_VERB` |
| `TrackingStationRecover` | 120 s | TWO-PHASE, the `Recover` size: the Tracking Station load, a few frames of select / confirm / summary dismissal, and the Space Center load back; NOT a `DEFERRED_SEAM_VERB` |
| `CheatTeleport` | 240 s | TWO-PHASE with `confirm=1`: the return save's write, the entry reload's flight start, stock's PostInit and the unpack wait (at most 10 s); unmeasured; NOT a `DEFERRED_SEAM_VERB` |
| `KrashPractice` | 240 s | TWO-PHASE: KRASH's own save and one or two scene loads, then 120 settled frames; unmeasured; NOT a `DEFERRED_SEAM_VERB` |
| `MenusKey` | (default) 60 s | TWO-PHASE for `op=press` only: at most 120 polls for the key-down read and 120 for the release, a few frames when the post lands; the completion answers ERROR `menuskey-key-not-seen` / `-key-not-released` before the budget runs out; NOT a `DEFERRED_SEAM_VERB` |
| `TrackingStationTerminate` | (default) 60 s | TWO-PHASE: already in the Tracking Station, so a few frames for the selection, the confirm popup and the removal; no scene change; NOT a `DEFERRED_SEAM_VERB` |
| `DifficultySettings` | (default) 60 s | TWO-PHASE for a change only: a few frames for the dialog to open, Accept or Cancel, and close; a read answers at once; NOT a `DEFERRED_SEAM_VERB` |
| `TrackingStationWarpToSpawn` | (default) 60 s | TWO-PHASE: at most 120 frames for the popup and 1500 for the ship and its selection (Parsek retries the selection for 20 s); the jump is one step and changes no scene; NOT a `DEFERRED_SEAM_VERB` |
| `CleanVessel` | (default) 60 s | TWO-PHASE: stock's clean is synchronous; the wait is the recovery read-back and the vessel's removal, a few frames; NOT a `DEFERRED_SEAM_VERB` |
| `KscMarkerRecover` | 60 s | TWO-PHASE, the default size named: no scene load, the 180-frame marker wait, stock's one-frame recovery and a summary dismissal; NOT a `DEFERRED_SEAM_VERB` |
| `RevertToLaunch` | 180 s | TWO-PHASE, the `LaunchFromEditor` size: stock's flight reload from the post-init state plus LoadGame's flight-ready wait; no save is parsed off disk, so NOT a `DEFERRED_SEAM_VERB` |
| `DriveVessel` | (default) 60 s | TWO-PHASE, at most 30 game seconds of drive; the completion ends ERROR `drivevessel-timeout` rather than letting the pump convert it |
| `CrewTransfer` | (default) 60 s | TWO-PHASE: stock moves the kerbal synchronously and dismisses one frame later; the completion ends ERROR `crewtransfer-timeout` rather than letting the pump convert it |
| `CycleVessel` | (default) 60 s | SINGLE-PHASE: the press and a switch between loaded vessels run inside the call; the budget only bounds the not-in-flight dispatch defer |
| `AlarmJump` | (default) 60 s | SINGLE-PHASE: the alarm is added, fired, its Jump pressed and its dialog closed inside the call; a far switch, or any Jump from the Space Center or the Tracking Station, only requests its scene load there |
| `SimulateStockSwitchClick` | 300 s | the LoadGame size, for its TWO-PHASE `site=ts` / `site=ksc`: stock's Fly saves `persistent` and loads FLIGHT from it, then the completion waits for the consume to spend the intent; the single-phase map site only spends it on a `not-in-flight` defer |
| `EvaSeatBoard` / `EvaSeatLeave` | (default) 60 s | TWO-PHASE: stock's board and leave land within a frame and the completion holds 10 polls past Parsek's dock merge; each ends ERROR `-timeout` rather than letting the pump convert it |
| `NewGame` | 300 s | TWO-PHASE, the `ReFlyRevert` size: the pause menu's save and the main menu load, a 5-poll menu settle, the delete and stock's create, then the Space Center load from the new `persistent.sfs`; a `DEFERRED_SEAM_VERB` |
| `RaceSetup` | 300 s | TWO-PHASE: `NewGame`'s path and size, plus the race's few small files and a second save write; a `DEFERRED_SEAM_VERB` |
| `LaunchSiteProbe` | (default) 60 s | TWO-PHASE: no scene load on the designed path; the picker list wait, the dialog wait (each up to 10 s) and a 1 s settle; a settle that never ends is ERROR `-not-settled` |
| `PartParitySweep` | 540 s | TWO-PHASE, the `WarpToUT` size: the engine time-boxes a step to `maxSeconds` (at most 480 s) and starts a wave only when it expects to finish inside the box, so the 60 s over the box covers the last wave's teardown and the case files' write; a `DEFERRED_SEAM_VERB` |
| `ReFlyRevert` | 300 s | TWO-PHASE, the `InvokeRewind` / `InvokeRewindToLaunch` size: the resume settle (up to 30 s) and the stock menus, then Discard's quicksave `LoadGame` plus the Space Center / editor load or Retry's flight reload; a `DEFERRED_SEAM_VERB` |
| `AnswerMergeDialog` | 60 s | MEASURED 2026-10-06 over 859 collected runs (2026-09-10 to 2026-10-05): OK n=65, p50 3.3 s, p99 6.6 s, max 7.2 s. 4x the OK max is 29 s; the floor is twice `TestCommandMergeAnswer.ReFlyResumeSettleBudgetSeconds` (30 s), which the re-fly fallback spends before the driven exit (unit-guarded). Was 120 s; all 6 non-OK outcomes (4 `no-refly-dialog` TIMEOUT, 2 `answer-timeout` ERROR) waited the full 120 s and none was a slow success |
| `EvaGroundScience` | 60 s | MEASURED 2026-10-06 over the same corpus: OK n=412, p50 0.9 s, p99 5.5 s, max 5.5 s (step 3.3, take 0.5, place 3.6, pickup 5.5). Each action is its own command, so the budget bounds one action. 4x the OK max is only 22 s, but the place ladder counts frames (about 1,000 worst case), so 60 s keeps it inside the budget down to about 17 fps. Was 120 s (the EvaExit size); all 37 timeouts (27 `step-timeout`, 5 `placement-timeout`, 3 `place-gate-timeout`, 2 `pickup-timeout`) waited the full 120 s, 4,440 s in all |

Budgets are measured from when the command first reaches the head and begins deferring. On
expiry the pump writes `TIMEOUT` with `msg` carrying the last defer reason and advances.

**CommitTree rejects outside FLIGHT instead of deferring (2026-10-03).** Every
`RequiresFlight` verb defers `not-in-flight` in a non-FLIGHT scene, except the verbs in
`TestCommandDispatcher.RejectOutsideFlightVerbs`, which answer `REJECTED msg=not-in-flight`
at once. The set is `CommitTree` alone. Its post-mission use after a stock recovery (L3 / L5
/ L6) reached the head in a settled SPACECENTER with no tree to commit and could only end
`TIMEOUT` after 60 s, with the KSC "Mission Summary" dialog up the whole time. Nothing can
bridge that wait into FLIGHT: the head blocks every other seam verb, and a scene load
requested by anything else (a kRPC launch, a revert) sets the transition flag synchronously,
so a pending transition still defers `not-safe-point` before the scene check runs. The
collected record agreed before the change: of 217 runs that sent `CommitTree`, 213
dispatched straight to OK and all 10 that deferred `not-in-flight` ended `TIMEOUT`. The
other FLIGHT verbs keep the defer, because their wrong-scene case is the bounded
scene-arrival wait their budgets are sized for.

**Active-vessel loss fails a pending step (2026-10-03).** A two-phase verb in
`TestCommandActiveVesselLoss`'s watched set (`EvaGroundScience`, `PlantFlag`) captures the
active vessel when its executor returns PENDING. Every completion poll checks that vessel
BEFORE the verb's own completion runs, and a vessel that is gone ends the step on that poll
with `ERROR msg=active-vessel-lost` and one Warn line, `active-vessel lost id= cmd= vessel=
pid= state=dead|destroyed elapsed= reason=active-vessel-lost`. Gone means a Unity-null
reference OR `Vessel.State.DEAD`: stock `Vessel.Die` destroys a non-active vessel's
GameObject but leaves the dead ACTIVE vessel in place as `FlightGlobals.ActiveVessel`, so a
dead kerbal never reads null. That is why the EVA-8 step-move runs of 2026-09-29 each sat
their full 120 s `step-timeout` after Jeb died. Not watched: `EvaChuteDeploy` (its own
debounced `eva-chute-kerbal-lost`), `EvaBoard` (boarding removes the EVA vessel by design),
`EvaExit` (switches focus), the scene-leaving verbs, and `WarpToUT` (a crash under warp is
a spec's own subject, asserted from log lines). The guard is part of the seam, so it exists
only when `PARSEK_TEST_COMMANDS=1` arms the addon.

### Reserved / phase-3 forward map (design only, not implemented)

The reserved verbs are recognized so the envelope is stable. Two carry
implementation notes for when they land, because they touch documented traps:

- `AnswerMergeDialog(choice)`: the merge dialog's buttons run their action IN the
  `DialogGUIButton` callback (`MergeDialog.ShowTreeDialog` wires `MergeCommit` /
  `MergeDiscard` directly inside the button lambdas). Per the project's deferred-field
  PopupDialog callback trap, `AnswerMergeDialog` must locate the live popup by
  `MergeDialog.DialogName` ("ParsekMerge") and invoke the chosen button's action
  directly, NOT set a `pendingChoice` field that some `DrawWindow` reads later. NOTE:
  `MergeDialog.DialogName` is a PRIVATE `const` today; the phase-3 implementation of
  `AnswerMergeDialog` must internal-ize `DialogName` (make it `internal const`) so the
  addon can look the live popup up by name. This is a phase-3 change, not a v1 one.
- `InvokeRewind(rpId)`: must surface the `RewindInvoker.CanInvoke(rp, out reason)` gate
  (scene invokable, no pending invocation, not corrupted, quicksave present on disk, no
  active re-fly marker, deep-parse precondition) in the response `msg` when it declines,
  so the orchestrator sees WHY a rewind was refused rather than a bare failure.

## Edge Cases

Exhaustive. Each: scenario -> expected behavior -> v1 or deferred.

1. **Command file appears mid-scene-transition.** Pump is gated off during
   `sceneTransitioning` and the settle counter; commands are read but the head defers
   until the scene settles. -> Deferred-until-safe. v1.
2. **Malformed line (unparseable kv, garbage).** `ParseLine` returns `ParseOk=false`;
   terminal `REJECTED msg=malformed`, journaled through to `DONE`, pump advances. If an
   `id` token was present it is used; otherwise the response uses `id=line#<n>` so the
   orchestrator can correlate by position. v1.
3. **Line missing `id`.** Treated as malformed; response `id=line#<n>
   verdict=REJECTED msg=missing-id`. v1.
4. **Line missing `cmd`.** `REJECTED msg=missing-cmd` under the real id. v1.
5. **Unknown command name.** `REJECTED msg=unknown-command`. v1.
6. **Reserved (phase-3) command in a v1 addon.** `REJECTED msg=not-implemented-v1`
   (distinct from unknown-command so the orchestrator can detect capability). v1.
7. **Duplicate id in the command file.** The journal/processed-set already has the id;
   the second occurrence is skipped with a Warn and NO second response line (one response
   per id). v1.
8. **KSP crashes after the side effect but before the response is written.** Journal is at
   `EXECUTED`. On restart the addon does NOT re-execute; it writes the response and marks
   `DONE`. At-most-once preserved (ran exactly once). v1.
9. **KSP crashes after `CLAIMED` but before/partway through the side effect.** Journal at
   `CLAIMED`. Addon does NOT re-execute; writes `INTERRUPTED`. The command ran zero or a
   partial number of times; the orchestrator treats `INTERRUPTED` as "unknown outcome" and
   reconciles (e.g. sends `RecordingState`). At-most-once preserved (never twice). v1.
10. **Response file append fails (locked by the orchestrator's reader).** The guarded
    append retries with bounded backoff; the journal is only marked `DONE` after the line
    lands, and the side effect is guarded by `EXECUTED`, so a persistent failure leaves the
    id at `EXECUTED` and the response is (re)written next frame or next restart WITHOUT
    re-executing. An ack is never silently dropped. v1.
11. **Two KSP instances sharing the same KSP root/files.** The lock file records
    `ProcessSessionId` and `pid`. A second instance decides ownership by probing the
    recorded `pid`'s liveness: a live foreign pid -> stand down (Warn, does not consume); a
    dead foreign pid (previous owner crashed) -> reclaim with a Warn. `t` is not used as the
    staleness bound. This configuration is out of scope by design (the plan uses one
    dedicated automation instance) but is detected, not silently double-executed, and a
    crashed owner does not wedge a fresh run. v1.
12. **FlushAndQuit during active recording.** FlushAndQuit forces a save of committed
    state then quits; the in-flight uncommitted recorder is discarded by design (a bare
    quit never persisted one). Orchestrator sends `CommitTree` first to keep it. v1
    (behavior documented, not a bug).
13. **StartRecording when already recording.** Underlying guards prevent a second
    recorder; handler reports `OK already=true`. v1.
14. **CommitTree with no active tree.** `ERROR msg=no-active-tree`, mirroring
    `CommitTreeFlight`'s existing "No active tree to commit" guard. v1.
15. **DiscardTree with no active tree.** `OK nothing=true` (idempotent no-op). v1.
16. **SetSetting mid-recording.** Allowed. Live-read settings (e.g. `samplingDensity`
    thresholds, tracing flags) take effect immediately for subsequent samples; launch-only
    settings (`autoRecordOnLaunch`) are inert until the next launch. Does not corrupt the
    in-flight recording. v1.
17. **SetSetting before any game is loaded (main menu).** `ParsekSettings.Current` is
    null; the command Defers until a game loads, or `TIMEOUT`s if the orchestrator
    sequenced it wrong. v1.
18. **SetSetting non-whitelisted name / out-of-range value.** `REJECTED
    msg=setting-not-whitelisted` or `setting-value-invalid`; the field is never touched.
    v1 (security-critical).
19. **RunTests while a batch is already running.** Strict FIFO plus the `IsRunning` gate
    defers the next command until the batch finishes. v1.
20. **StartRecording issued in a scene that never becomes FLIGHT.** Defers until its
    per-command budget expires -> `TIMEOUT`, pump advances so the run is not wedged. v1.
21. **Env var set to something other than `1`** (`0`, `true`, empty). Fail-closed: addon
    stays inert. v1 (security).
22. **Partial trailing line** (orchestrator mid-write when the pump polls). The pump only
    processes newline-terminated lines; the fragment is left for the next poll. v1.
23. **Value with spaces / `=` (e.g. a MissionMark label or a path).** Percent-encoded by
    the orchestrator, decoded by the parser onto one token; a bad encoding is `REJECTED
    msg=malformed`. v1.
24. **Command file grows large over a long run.** Steady state uses the in-memory byte
    offset + processed-set (O(new lines) per poll); only startup does a full rescan +
    journal replay. The orchestrator rotates the files between runs. v1.
25. **Orchestrator forgot to truncate files between runs.** Leftover `DONE` journal makes
    all old ids no-ops; the addon logs "no fresh commands". If the orchestrator reuses old
    ids it must truncate; monotonic-across-run ids avoid the issue entirely (documented
    contract). v1.
26. **Response line torn by a crash mid-append.** A response line is written in a single
    append call ending in `\n`; the orchestrator ignores any trailing line without a
    newline. The journal `DONE` combined with the terminal response is the source of truth
    (a torn response with no `DONE` is rewritten on restart from `EXECUTED`). v1.
27. **LoadGame naming a nonexistent / incompatible save.** Two failure surfaces. (a) The
    up-front `GamePersistence.LoadGame` returns a null / version-incompatible game or an
    out-of-range active-vessel index: `IsLoadedGameFocusable` fails, the handler never
    initiates the flight boot and writes `ERROR msg=load-failed` + `DONE` (single-phase).
    (b) The save PARSED and was focusable but the flight boot fails at runtime -- e.g.
    `FlightDriver.Start()` throws a `NullReferenceException` because a mod-part active
    vessel is absent from the instance (the first-live-run failure, F2). The two-phase
    completion now detects this via `TestCommandLoadGame.DecideLoadCompletion`: the scene
    settles back at MAINMENU with no flight -> terminal `ERROR msg=load-failed-returned-to-menu`;
    a load that never settles anywhere -> terminal `ERROR msg=load-timeout` once the LoadGame
    budget (300 s) expires, rather than the completion polling PENDING to the harness run
    budget. The scene says nothing before KSP has left the old one (the scene request or the
    level load, seen since the command began): a mod can hold the request back and keep the
    main menu open meanwhile (Seamless), and a reload into the same kind of scene would be
    answered by the scene it leaves. A load that never requests one ends `load-timeout`.
    Either terminal ERROR lets the harness classify a driver-INVALID (fixture). The
    instance stays at the menu; the orchestrator reconciles. v1.
    (c) The FLIGHT scene settles but never becomes flight-ready: `ParsekFlight`'s
    `onFlightReady` never fires for this load, or the active vessel never unpacks. The
    completion waits `AwaitingFlightReady` and ends `ERROR msg=load-flight-ready-timeout`
    after 60 s from the scene's arrival (or at the LoadGame budget, whichever is first),
    never a silent OK; the Error line names which leg was missing (`flightReady=`,
    `unpacked=`). Distinct from `load-timeout` because the scene DID arrive.
28. **KSP crashes mid-LoadGame (during the scene load).** The journal is at `CLAIMED`
    (the load was initiated, the settle never completed). On restart the addon does NOT
    re-initiate the load; it writes `INTERRUPTED` and marks `DONE`. The journal file
    survives the scene load, so at-most-once is preserved and the orchestrator treats the
    outcome as unknown and re-issues `LoadGame`. v1.
29. **LoadGame at MAINMENU (the boot path).** This is the intended boot channel: the first
    command an orchestrator sends after process start selects the save. The pump's
    safe-point gate permits execution at `MAINMENU` (not `LOADING`, settled), and `LoadGame`
    declares no game precondition, so it executes there rather than deferring. v1.
30. **LoadGame mid-flight with a live recorder or active tree.** Rejected with
    `msg=recording-active` (a live recorder) so the load never silently discards an
    in-flight recording; the orchestrator must send `CommitTree` or `DiscardTree` first.
    A second `LoadGame` while one is already in flight is Rejected `msg=load-in-flight`.
    v1 (behavior documented, not a bug).

## Deferred Items and Open Questions

Tracked follow-ups deliberately NOT implemented in the M-A2 fix round (reviewer nits + a
design deferral). None blocks the seam; each is recorded so it is not lost.

- **Vessel-ready Defer for `StartRecording` (F4 follow-up).** The v1 handler contains a
  refusal by RE-SAMPLING the recorder after `ParsekFlight.StartRecording` and returning
  `ERROR msg=start-refused` (better than a false OK). The cleaner long-term fix is a new
  `DispatchState` readiness bit (active vessel loaded + unpacked + not restoring/re-fly/
  merge-journal) so the command DEFERS until FLIGHT is genuinely ready and only executes
  when `StartRecording` will succeed, converting a transient refusal into a normal wait
  rather than a terminal error. Deferred because it widens the dispatch state and wants its
  own decision-matrix coverage; not done in this pass.
- **N1: deferral-budget timing uses wall-clock.** `WallClockSeconds()` is
  `DateTime.UtcNow`-based; an NTP / clock adjustment mid-run could distort a per-command
  deferral budget. A monotonic source (`Stopwatch` / `Time.realtimeSinceStartup`) would be
  more robust. Low impact on a dev PC; tracked.
- **N2: `line#<n>` fallback id is per-process.** The `FallbackId(lineNumber)` correlation id
  for an id-less malformed line resets its line counter each process, so the same
  `line#<n>` can denote a different line across a restart. Only affects malformed, id-less
  lines (which are REJECTED); tracked.
- **N4: command-file byte offset is not persisted.** `commandByteOffset` is in-memory and
  resets to 0 on restart, forcing one full command-file rescan on the first post-restart
  poll (deduped by the processed-set, so correct, but O(file)). A persisted offset would
  avoid the rescan on very long runs. Tracked.
- **N5: startup multi-id recovery shares one retry slot.** The `headPendingResponse` slot
  holds a single deferred ack; if several startup recovery acks fail their append in the
  same session, only the last retries within that session (the rest are backstopped by
  cross-restart re-recovery, since no `DONE` is written until the append lands). Acceptable
  given the restart durability, but tracked.
- **R1: LoadGame completion predicate [RESOLVED, F2].** Completion now runs through the
  pure `TestCommandLoadGame.DecideLoadCompletion(elapsed, scene, currentGameNonNull, budget)`
  -> `{StillWaiting, CompleteOk, LoadTimeout, LoadFailedMenu}`. Success requires a settled
  FLIGHT scene with a loaded game (no longer `CurrentGame != null` at any scene); a
  post-initiation failure that dumps back to MAINMENU surfaces as `ERROR
  msg=load-failed-returned-to-menu` (fast, before the budget), and a never-settling load as
  `ERROR msg=load-timeout` against the LoadGame budget. Relies on the same invariant that
  made the old predicate safe -- the scene-transition flag is raised synchronously at
  initiation and the pump only polls completion at settled scenes -- so a MAINMENU
  observation reliably means the load bounced (no grace period needed).
- **R1b: the FLIGHT route waits for flight readiness [RESOLVED 2026-10-09, todo
  LOADGAME-COMPLETES-BEFORE-ONFLIGHTREADY].** A settled FLIGHT scene with a game is reached
  before stock fires `onFlightReady` (~0.3 s later) and before the active vessel unpacks
  (1.0-1.2 s after that), so an OK there let the next step race
  `ParsekFlight.ResetFlightReadyState` (EVA-6's boot `DiscardTree` found the tree dropped,
  or discarded a live one) and, once PR #2017's 25 ms polls brought the steps forward, act
  on a packed vessel (CI-1 started recording on rails). `DecideLoadCompletion` now takes
  three more inputs -- `flightReadyObserved`, `activeVesselUnpacked`,
  `flightReadyWaitSeconds` -- and on the FLIGHT route answers `AwaitingFlightReady` until
  both hold, `FlightReadyTimeout` (`ERROR msg=load-flight-ready-timeout`) once the wait
  reaches 60 s or the load budget expires, `CompleteOk` otherwise. `flightReadyObserved` is
  `TestCommandLoadGame.IsFlightReadyForThisLoad`: the `ParsekFlight` instance must differ
  from the one live when the load started (a FLIGHT -> FLIGHT reload's old instance had seen
  its own event) and have `FlightReadyObserved`. SPACECENTER and TRACKSTATION routes ignore
  both inputs, and the two other completions that reuse the decision (`ExitToSpaceCenter`,
  `LaunchFromEditor`) pass the readiness defaults (true) and read unchanged. When the
  completion waited, one Info line reports it: `loadgame flight-ready wait: waited frames=N
  seconds=S ...`. No opt-out: no committed spec acts in the pre-flight-ready window after a
  `LoadGame` (grep of every spec's steps and required tokens, 2026-10-09). The response
  grammar is unchanged (same OK payload; one new ERROR msg).
- **R2: lock Unknown-liveness tie-break effectively always reclaims.** When the pid probe
  returns Unknown (e.g. access denied on a live foreign process), `DecideLockOwnership`
  compares the existing lock's t against now, which an existing lock always loses, so the
  channel can be stolen from a live-but-unprobeable instance. Acceptable on a single-user
  dev box; an age threshold would harden it.
- **R3: scenarioBudgetSeconds is never wired.** `DeferralBudget.BudgetSeconds` accepts a
  scenario-spec budget parameter that no caller supplies yet; the design's
  "budget from the scenario spec" is deferred to the M-A5 harness integration.
- **R4: no strict-FIFO unit test.** The queue/timeout mechanics live in the MonoBehaviour;
  the dispatch-decision half is pure-tested but head-only ordering itself is not. A future
  pure pump-step extraction would make it unit-testable.

## What Doesn't Change

- No recording format, schema generation, sidecar, tree, ledger, or save-file field
  changes. `RecordingStore.CurrentRecordingFormatVersion` /
  `CurrentRecordingSchemaGeneration` are untouched; no migration path is added.
- No gameplay behavior in normal play. The addon is env-gated and inert unless
  `PARSEK_TEST_COMMANDS=1`; it is never shipped enabled and adds no Settings-UI toggle.
- `TestRunnerShortcut` and the `Ctrl+Shift+T` runner are unchanged; `RunTests` reuses the
  existing `InGameTestRunner.RunAll` / `RunCategory` / `ExportResultsFile` surface.
- `ParsekSettings` serialization is unchanged; `SetSetting` mutates existing fields
  through their existing persistence routes - `GameParameters.CustomParameterNode` for
  GameParameters-only settings, and additionally `ParsekSettingsPersistence.Record*` for
  the 8 sidecar-authoritative settings (mirroring `UI/SettingsWindowUI.cs`). No new
  serialization format is added.
- No kRPC reference is added; no assembly is linked that would create a GPL entanglement.
- No new `GameEvents` subscriptions that affect gameplay - the addon only tracks scene
  transitions for its own safe-point gating, matching `TestRunnerShortcut`.
- Recording lifecycle policy (plan 3.3) is unchanged; this module supplies the control
  verbs the policy assumes (pin auto-record off via `SetSetting`, `StartRecording` /
  `CommitTree` deliberately).

## Backward Compatibility

- The channel files are ephemeral test artifacts, not versioned save data, so there is no
  save migration concern. They exist only in the automation instance.
- **Protocol forward/backward compatibility.** The command line carries an optional `v=`
  field (default 1) and readers ignore unknown keys, so phase-3 verbs may add keys without
  breaking a v1 parser; a v1 addon `REJECT`s (does not crash on) reserved and unknown
  verbs. A future response consumer ignores unknown payload keys the same way. New
  verbs and new whitelist entries are additive.
- **Cross-run reuse.** The orchestrator either (a) uses ids that are unique across process
  restarts within a run and truncates all four files when starting a fresh logical run, or
  (b) uses globally unique ids (GUIDs). The addon trusts the journal for at-most-once; it
  never rewrites or deletes the orchestrator's command file.
- No existing recordings, saves, or settings files are read or rewritten by this module
  beyond the live `ParsekSettings.Current` mutation, which round-trips through the
  unchanged parameters-save path.

## Diagnostic Logging

Subsystem tag: `TestCommands`. Format is the standard `[Parsek][LEVEL][TestCommands]
message` (`ParsekLog.Write`). Per-poll iteration uses the batch-counting convention;
per-command lines are bounded (few commands) so per-command Info is allowed. Numeric
values use InvariantCulture.

Env gate and lifecycle:
- Awake gate decision: `Info` "armed" (with `PARSEK_TEST_COMMANDS=1`) or `Verbose`
  "inert: PARSEK_TEST_COMMANDS=<value-or-unset>".
- Boot window placement: exactly one `Info` "window placement desktop=... foreground=..."
  (grammar under "Addon lifecycle"); focus-lock suppression: rate-limited `Info` "focus lock
  suppressed scene=<scene> owner=<type> lockId=<id>".
- Lock: `Info` "lock acquired session=<id> pid=<n>", or `Warn` "standing down: foreign
  live lock session=<other> pid=<n> (alive) t=<t>", or `Warn` "reclaimed crashed lock
  session=<other> pid=<n> (dead) t=<t>". `t` is logged for context; pid liveness is the
  decision.
- Startup journal replay: `Info` summary "journal replay: N done, N executed-not-done
  (rewriting response), N claimed-not-executed (INTERRUPTED)".

Per poll:
- `Verbose` (rate-limited, shared key) one summary line: "poll: read=N lines, parsed=N,
  deferred-head=<verb/none>".

Per command (Info unless noted):
- Receipt: "recv id=<id> cmd=<verb> args=<count>".
- Dispatch decision: one line per decision path, never silent -
  "dispatch id=<id> -> EXECUTE", "dispatch id=<id> -> DEFER reason=<r>" (rate-limited per
  id while it keeps deferring), "dispatch id=<id> -> REJECT reason=<r>",
  "dispatch id=<id> -> INTERRUPTED (journal=<phase>)".
- Journal writes: `Verbose` "journal id=<id> phase=CLAIMED|EXECUTED|DONE".
- Execution: "exec id=<id> cmd=<verb> start" then "exec id=<id> verdict=<v> <payload>".
- Response append: `Verbose` "response appended id=<id> verdict=<v>"; on IO failure
  `Warn` "response append failed id=<id> attempt=<n>: <ex>" and, if exhausted, `Error`
  "response append giving up this frame id=<id>; will retry (journal=EXECUTED)".
- Timeout: `Warn` "timeout id=<id> cmd=<verb> deferred=<seconds>s reason=<lastDeferReason>".
- Duplicate id: `Warn` "duplicate id=<id> ignored".
- Malformed / unknown / reserved: `Warn` "reject id=<id> cmd=<verb> reason=<malformed|
  unknown-command|not-implemented-v1>".

Per verb specifics:
- `SetSetting`: `Info` "setting name=<name> old=<old> new=<new>", or `Warn`
  "setting rejected name=<name> reason=<not-whitelisted|value-invalid> raw=<value>".
- `StartRecording`/`StopRecording`/`CommitTree`/`DiscardTree`: `Info` with the resulting
  tree/recording id and whether it was a no-op (already/idle/nothing).
- `RunTests`: `Info` "runtests start category=<cat|all> isolated=<true|false>" (the
  `isolated=` token added by R5) and "runtests complete passed=N
  failed=N skipped=N results=<path>".
- `LoadGame`: `Info` "loadgame start save=<folder> name=<file> scene=<current>" and
  "loadgame complete scene=<new> save=<folder> game-loaded=<bool>", or `Warn`
  "loadgame rejected reason=<recording-active|load-in-flight>", or `Error`
  "loadgame failed save=<folder>: game null/incompatible". The start/complete pair brackets
  the boot channel so a KSP.log reader can see the instance booted into the intended save.
- `MissionMark`: `Info` "MISSIONMARK label=<label> ut=<ut>" (stable, grep-able for
  orchestration correlation).
- `FlushAndQuit`: `Info` "flushandquit: saved=<bool> game-loaded=<bool>; quitting" -
  logged and flushed BEFORE `Application.Quit`.

Goal: a developer reading KSP.log can reconstruct, for every command id, that it was
received, which dispatch branch it took and why, whether it executed, and the terminal
verdict - without the source.

## Test Plan

Pure core (`TestCommandParser`, `DecideDispatch`, whitelist setters, response/journal
formatters, `DecideLockOwnership`, percent codec) is `internal static` and xUnit-tested
without Unity. Only the thin addon (`ParsekTestCommandAddon`) touches Unity/KSP and is
exercised in-game.

Unit tests (each: input -> expected -> what makes it fail):

- **Parse valid line round-trip.** `id=0001 cmd=SetSetting name=x value=false` ->
  id/verb/args populated. Fails if the parser mis-splits `key=value` tokens or drops args.
- **Parse malformed lines.** Missing `id`, missing `cmd`, a bare token with no `=`, a
  value with an illegal raw space. Each -> `ParseOk=false` with the right reason. Fails if
  a malformed line is accepted and later executed as a real command.
- **Percent codec round-trip.** `mun%20landing`/`a%3Db`/`50%25` decode to the literals and
  re-encode back. Fails if a `MissionMark` label with spaces is split across tokens or a
  `%` value is corrupted.
- **Whitelist accept + type/range.** Each whitelisted name parses to the typed value;
  `samplingDensity=1` sets 1, `samplingDensity=5` -> reject, `ghostAudioVolume=0,7`
  (comma locale) -> reject (InvariantCulture only), `autoMerge=yes` -> reject. Fails if an
  out-of-range or locale-broken value is written, or a non-bool passes a bool setting.
- **Whitelist rejects arbitrary field.** `name=someOtherField` -> `REJECTED
  not-whitelisted`; assert no reflective set occurs. Fails if the dispatcher can set a
  non-whitelisted field (the security-critical test - proves commands are data, not code).
- **Tracked-setting persistence route.** Each of the 7
  `ParsekSettingsPersistence`-authoritative names (`verboseLogging`, `samplingDensity`,
  `ghostAudioVolume`, `writeReadableSidecarMirrors`, `ghostRenderTracing`,
  `mapRenderTracing`, `ledgerTracing`)
  routes through the matching `ParsekSettingsPersistence.Record*` call (asserted via the
  persistence seam / a spy), and the 5 GameParameters-only names do NOT. Fails if a tracked
  setting is written only to the live field, which `ParsekScenario.OnLoad`'s `ApplyTo`
  would silently revert at the next save load (the exact bug this column fixes).
- **Dispatch decision matrix.** For each verb x state
  (scene, game-loaded, recording, has-tree, transitioning, batch-running, journal-phase)
  assert `Execute` / `Defer(reason)` / `Reject(reason)` / `Interrupted`. Key rows:
  `StartRecording` outside FLIGHT -> Defer; `CommitTree` with no tree -> the handler's
  `no-active-tree` error path; `SetSetting` with no game -> Defer; `RunTests` while a
  batch runs -> Defer; `LoadGame` at MAINMENU with no recorder -> Execute (boot channel);
  `LoadGame` with a live recorder -> Reject(`recording-active`); `LoadGame` while another
  load is in flight -> Reject(`load-in-flight`). Fails if a command executes in an unsafe
  scene/state, or if `LoadGame` silently discards an in-flight recording.
- **Three-phase journal at-most-once.** Given a journal with an id at `CLAIMED` ->
  decision `Interrupted` (no execute). At `EXECUTED` -> skip execute, rewrite response,
  `DONE`. At `DONE` -> skip entirely. Fresh id -> `Execute`. Fails if a mid-execution
  crash re-runs a non-idempotent command (the core correctness guarantee).
- **LoadGame journal at-most-once (long-running boot).** A `LoadGame` id at `CLAIMED`
  (crashed mid-scene-load) -> `Interrupted`, never re-initiate the load; at `EXECUTED`
  (loaded, response not written) -> rewrite response, `DONE`; at `DONE` -> skip. Fails if
  a crash mid-boot re-triggers `GamePersistence.LoadGame` or double-acks the boot.
- **Duplicate id.** Two lines with the same id -> second returns "already handled", no
  second response. Fails if a command is executed or acked twice.
- **Strict FIFO / no reordering.** A deferring head command blocks a later ready command
  until it times out. Fails if the pump jumps ahead and violates ordering.
- **Timeout conversion.** A command deferred past its budget -> `TIMEOUT` terminal, pump
  advances. Fails if a never-satisfiable command wedges the run forever.
- **Reserved vs unknown verb.** A reserved phase-3 name -> `not-implemented-v1`; a
  gibberish name -> `unknown-command`. Fails if v1 silently executes or mis-buckets a
  future command.
- **Response formatter stability.** Assert the exact grep-able shape (`id=`, `cmd=`,
  `verdict=`, `seq=` present; payload keys percent-encoded; InvariantCulture floats).
  Fails if a field is dropped or a locale comma leaks into `ut`.
- **Lock ownership decision.** Own-session lock -> reclaim; foreign lock with a LIVE pid ->
  stand down; foreign lock with a DEAD pid -> reclaim-with-warn; the injected pid-liveness
  probe is the primary, `t` only a tie-break/log detail. Fails if two instances both
  consume, if a live foreign lock is stolen (pid-liveness ignored in favor of a fresh `t`),
  or if a crashed instance's lock wedges a fresh run (dead pid not reclaimed because `t`
  looked recent).
- **Env gate predicate.** `"1"` -> armed; `null`/`"0"`/`"true"`/`""` -> inert. Fails if
  the addon consumes commands without the exact gate (ships enabled by accident).

Log-assertion tests (via `ParsekLog.TestSinkForTesting`, per `RewindLoggingTests`):

- Every dispatch branch (Execute/Defer/Reject/Interrupted) emits a `[TestCommands]` line
  with the id and reason. Fails if a decision branch is silent (a debugging blind spot),
  or if the receipt/verdict lines lose their grep-able shape under refactor.
- `MissionMark` emits the stable `MISSIONMARK label= ut=` line. Fails if the orchestration
  correlation marker format drifts.

In-game tests (`InGameTests`, live KSP only - the addon's Unity side):

- With `PARSEK_TEST_COMMANDS` unset, `ParsekTestCommandAddon` performs no file access and
  no polling (assert inert). Fails if the shipped default is not fully inert.
- A `StartRecording` -> `RecordingState` -> `CommitTree` -> `RecordingState` sequence
  through the file channel produces the expected verdicts and a committed tree in FLIGHT.
  Fails if the addon's main-thread execution or safe-point gating is wrong. (This is the
  end-to-end path M-A5 depends on; per the plan and MEMORY note on in-game sweeps, it is
  delivered as an automated in-game test plus a PENDING-OPERATOR runbook, since an agent
  cannot pilot KSP.)
- A cold-boot `LoadGame` -> `RecordingState` sequence: the addon armed at process start,
  the first command a `LoadGame save=<folder> name=<file>` issued at `MAINMENU`, drives the
  instance into FLIGHT and a following `RecordingState` returns `OK` with the loaded
  scene/save. Fails if the boot channel does not execute at the menu or the safe-point gate
  wrongly defers it (the automation instance would never leave the menu). Delivered as an
  automated in-game test plus a PENDING-OPERATOR runbook.
