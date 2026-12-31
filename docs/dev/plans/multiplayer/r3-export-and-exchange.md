# Race export and exchange - implementation plan

Status: IN PROGRESS (2026-11-14; reviewed 2026-12-22 against the merged main, see section 9 items 23
to 37). By 2026-12-23 merged: R3E-01 to R3E-04, R3E-06, R3E-07,
R3E-12, R3E-26, R3E-28, R3E-30. In review: R3E-08, R3E-10, R3E-11, R3E-15, R3E-16, R3E-27. Built on
branches: R3E-13, R3E-17, R3E-18 with R3E-22. The line numbers of section 3 are from 2026-11-14 and main has moved since: find a site by the name beside it. Design sections
covered: 4 (4.1 to 4.4), 6.1 (the standing, `RaceLocal`, the own mirror and the rival cache files),
6.2 (the two new facts), 6.3, 6.5, 7.5, 7.15 (the simple version), 9, 15.3, 15.9, and additions A1,
A2 and A3 of 15.11; 7.12's counted parts and save marks (R3E-25, owner rulings of 2026-11-15). Phase
R3, the export and exchange half (the rival world half is a sibling plan).

## 1. Goal and scope

Built by this plan:

- **The exchange vocabulary in `RaceCore`** (headless): content hashes (a 64-bit name hash and a
  SHA-256 proof), the strict file-name grammar of the shared folder, the path layout and the
  longest-path figures (the short cache directory names and their collision check join R1-08's
  `RaceIds`), the `Standing` model and its codec, the `PublicState` model and its digest.
  `raceFormat` is the race's own, at most R1-03's `RaceFormat.Current`.
- **The ports of 15.3** that the exchange needs, bundled as `SyncPorts` (R3E-04): R1-08's
  `IRaceFolder` (this plan adds list, exists, move and delete), `IRaceClock`,
  `IPublicStateSource`, the own half of `IRacePayload`, and `IRaceTransport` (joins the
  bundle with R3E-16).
- **The pure sync pipeline** `RaceSync.Run`: export (digest, payload first, standing last,
  the sequence, the chain, rows carried forward for a flight that cannot be read), copy-out
  oldest first, copy-in of rival standings and their
  payload, completeness, the witness log, the chain and receipt checks, the neutral mark,
  self-heal of the own subfolder, the own history rebuilt from the folder, the keep rule and
  pruning, the "flights left the game"
  message, and the just-joined exception.
- **`RaceExport`**: `RaceExportSource` over ERS and ELS through `EffectiveState`, the tree
  projection, the public ghost snapshot, the derived public trajectory, the own payload reader, the
  milestone, leftover, tool and disclosure blocks.
- **`RaceWorld` adapters and driver**: move and exists on R1-08's `RaceFolder`, the system
  clock, the main-thread transport, the copy
  worker (only with the owner's yes), and `RaceSyncDriver`, which runs the pipeline at the
  sync ticks of 7.5, applies its result and is the one producer of race screen messages.
- **Base additions**, each additive, written in race saves only:
  A1 (milestone reach rows), A2 (a ledger row for a vessel that ended outside a recording,
  and the "stands from A until B" query), A3 (the per-flight tool-use fact and its capture,
  plus the save-level debug-completion fact), plus the neutral capture switch that keeps A2
  and A3 silent in single-player saves.
- The next free golden folder (expected `v5`) for the exchange format (the `race-exchange` row
  and the folder before it, expected `v4`, are R1-12's).

Explicitly not built here:

- Turning a verified rival standing into rival recordings, the rival store, the rival ghost
  lane, leftovers and flags on screen, launch areas, the isolation lanes (sibling plan
  "R3 rival world", called R3RW below). The seam: this plan hands R3RW one
  `RivalStandingVerdict` per rival (the standing to apply, its local cache directory, its
  status and marks). Everything from "a complete, verified rival standing is in the local
  cache" onward is R3RW's.
- The board, the milestone ladder, scoring, holder-change messages, the Space Race window
  (R4); disclosure display and the end date's final board (R6); signatures and flight checks
  (R7); the setup dialog, `race.cfg`, `player.cfg`, `local.cfg` codecs and the race mark (R1).
- Any co-op feature. Any release, version bump or tag.

## 2. Starts after

| Needed | Why | Blocks |
|--------|-----|--------|
| P7-01 (pure id check on the floor, fixed charset) | `RaceCore` validates every id that becomes a path (through R1-08's `RaceIds`); no P7-02: `RaceWorld` takes the local race directory from R1-08's `RaceFolder` (OV-23) | R3E-01 |
| P12-01 (`[forbidden]` list form; P12-02 is dropped, the folder places a file) | the race edges of 15.4 that this plan's files must respect, and R3E-02's `RaceExport` edges | R3E-01 |
| R1-07 (A7 parts 1 and 2: `collect-logs.py` lists `Parsek/Race/`, the test-batch crash reconcile leaves it alone) | the own mirror and rival cache hold other players' files | R3E-01 (first file under `Race/`) |
| R1-03 and R3W-02 (the `RaceCore` and `RaceWorld` registrations: rules, layers, `RaceCore` headless, forbidden edges; R1-01 is dropped and `RaceExport` registers in R3E-02 with its first file), R1-06 (the 15.4 grep gates and the log tag list) | every file of this plan lands in those modules | R3E-01 |
| R1-03 (race mark, `RaceFormat.Current` and `Classify`, `RaceFormatPinTests`, the scenario's child Save / Load hook `IRaceScenarioChild`), R1-04 (`RaceGate`) | the format number every standing carries; the persisted facts child | R3E-01, R3E-04, R3E-06, R3E-15 |
| R1-08 (`RaceSession` in `RaceWorld` and its Controllers composition point; `RaceLocal` codec with `lastStandingDigest`, `firstImportDone`, `lastSyncRealTime`; `RaceManifest` and `PlayerManifest` codecs; `IRaceFolder`, `RaceFolder` and the in-memory folder; `RaceTimestamp`; `RaceIds`) | the driver's owner and the place `RaceExportSource` is handed in; `sharedFolderPath`, rival ids, `endRealTime`; shared vocabulary R3E-01 extends | R3E-01, R3E-02, R3E-04, R3E-06, R3E-16, R3E-17, R3E-18, R3E-21 |
| R1-09 (`RaceSlots.ResolveClashes`) | the clash re-check after a sync (E.1.7) | R3E-18 |
| R1-10 (difficulty digest, `RaceFolderCheck`, `IRaceSharedFolder` and its adapter) | the disclosure digest; the shared-folder port of the setup, which stays beside `IRaceTransport` (R3E-16 as built); `RaceFolderCheck`'s path-length check, whose conservative constant R3E-01 replaces with `RacePaths.LongestExpected*` | R3E-01, R3E-15, R3E-16 |
| R1-11 (the join writes `firstImportDone = false`) | the just-joined exception | R3E-18 (soft) |
| R1-12 (both race format rows, golden `v4`) | `v5` follows it | R3E-04 |
| T-01 (`SaveWriterDriver`; merged) | the `v5` generator runs through it | R3E-04 |
| R1-25 (nothing of the race is written during a Mission Rewatch or while Parsek is inert) | the sync ticks ask it first | R3E-17 |
| T-02 (`FakeSyncedStore`, `FakeClock`) | the fake transport and the clock of the sync tests | R3E-16 |
| T-16 (`RaceFolderBuilder`) | the shared folders of the import tests | R3E-18 |
| T-18 (two-machine simulator) | the loopback tests, including their self-heal case | R3E-19, R3E-20 |
| R3W-05 (the verdict consumer) | R3E-18 hands verdicts to it; until it lands the driver only logs them | none (soft) |
| R3W-03 (the tree loader) | agrees the tree key list in R3E-02's pull request (OV-35) | none (soft) |
| Spikes S8a, S8b (stall of a first open on sync clients; they run last, after T-28) and the owner's yes on the worker | the copy worker | R3E-23 (runs last) |
| Spike S9 (which stock debug actions a mod can observe; done 2026-12-23) | the debug-action list of A3 and the debug-completion fact | none any more; its answers are in R3E-09 |

No other spike gates this plan. No task needs a flight before R3E-08.

## 3. What the code looks like today

Two things changed on main after this section was written (2026-12-22). A recording has one of two
trajectory layouts: format 1 (rows, `TrajectorySidecarBinary`) or format 2 (columns,
`TrajectorySidecarV2`); one save can hold both, and P6 (merged) decodes either into a
`RecordingTrajectoryPayload` without a `Recording`. And a tree whose sidecar is locked or torn at
load is set aside for that load (`ParsekScenario.TreeLoad.cs`, the `unreadableReason` branch, into
`InertRecordingTrees`), so it is not in ERS although the player still has it.

### 3.1 Sidecar files and their hashes

- A recording's hashed sidecars are `.prec`, `_vessel.craft`, `_ghost.craft`
  (`Source/Parsek/Recording/SidecarVersions.cs:14-20`, suffixes `:90-99`). The hash is the first 64
  bits of SHA-1 as 16 lower-hex characters, "identity, not security"
  (`SidecarVersions.cs:22-47`); `IsWellFormed` at `:55-68`.
- A head lives at `Parsek/Recordings/<id><suffix>`; a retained version at
  `Parsek/Recordings/_versions/<id>.<hash><suffix>` (`SidecarVersions.cs:71-81`,
  `VersionFileName` `:112-115`, `VersionPathForHead` `:128-132`). The design's payload naming
  is this same shape.
- Memory keeps per kind the hash of the bytes last written or read: `PrecHash`,
  `VesselSnapshotHash`, `GhostSnapshotHash` (`Recording.cs:89-97`). `FilesDirty` is at
  `Recording.cs:70`; the clone copies all three hashes (`Recording.cs:1130-1135`).
- The sidecar epoch is written INTO the `.prec` bytes (`TrajectorySidecarBinary.cs:225`,
  `:251`). `RecordingStore.FlushDirtyFiles` writes dirty recordings after a commit without
  advancing an existing epoch and sets `SidecarEpochAdvancePending`
  (`RecordingStore.OptimizerSupport.cs:43-71`, field doc `Recording.cs:80-87`); the next
  OnSave rewrites with epoch + 1, so the same trajectory gets new bytes and a new hash.
  A re-commit of a tree marks every recording in it dirty (`TreeCommitService.cs`), so this
  happens to flights nobody touched.
- Every trajectory point carries the player's funds, science and reputation
  (`FlightRecorder.PointCommit.cs`; both layouts write them), in the flat points and in the
  sections' `frames` and `bodyFixedFrames`.
- Ghost snapshot mode: `GhostSnapshotMode { Unspecified, Separate = 1, AliasVessel = 2 }`
  (`Recording.cs:7`). In alias mode no ghost file is kept and the ghost is a copy of the
  vessel snapshot (`RecordingSidecarStore.cs:638-643`); alias is chosen when the ghost is null
  or equal to the vessel snapshot (`RecordingSidecarStore.cs:1927-1945`). The ghost visual
  snapshot is a full vessel `ConfigNode` (`Recording.cs:433`); stock part nodes carry their
  kerbals as `crew` values (the key `CrewReservationManager.cs:53` reads).
- Save path: `SaveRecordingFiles` (`RecordingSidecarStore.cs:24`) stages prec, vessel and
  ghost writes as retained versions and deletes an alias ghost head
  (`RecordingSidecarStore.cs:1490-1552`). Snapshot files are PSN0 Deflate
  (`SnapshotSidecarCodec.cs:31-46`; `TryLoad` `:123`; `Write(path, node)` `:183`; there is no
  bytes-returning encoder).
- Relative paths: `RecordingPaths.BuildTrajectoryRelativePath` (`RecordingPaths.cs:14`),
  `BuildGhostSnapshotRelativePath` (`:38`), `ResolveSaveScopedPath` (`:67`).
- Id check: `RecordingPaths.ValidateRecordingId` (`RecordingPaths.cs:284-312`) refuses null,
  separators and `..`, then asks the OS for invalid characters at `:302` (P7 replaces that).
- Tree metadata codec: `RecordingTreeRecordCodec.SaveRecordingInto`
  (`RecordingTreeRecordCodec.cs:11`; hashes written at `:118`, `:122`) and `LoadRecordingFrom`
  (`:543`; hashes parsed at `:796-798`). `RecordingTree` has `Id`, `TreeName`, `RootRecordingId`,
  `BranchPoints` (`RecordingTree.cs:13-29`) and `Save(ConfigNode)` (`:148`).

### 3.2 Safe writes

- `FileIOUtils.SafeWriteTempSuffix = ".tmp"` (`FileIOUtils.cs:61`); `SafeWriteConfigNode`
  (`:256-306`), `SafeWriteBytes` (`:317-344`), `SafeMove` (`:483`), `ReplaceDestination` with
  `File.Replace` and a `.bak.<guid>` move-aside fallback (`:548-627`), `CopyDirectory`
  (`:654`). Every path logs through `ParsekLog`, so it is main-thread code. There is no retry
  and no backoff.
- `ParsekLog.ScreenMessage(string, float)` is at `ParsekLog.cs:605`; rate-limited Warn and
  Info at `:419` and `:470`.

### 3.3 The effective sets and the Re-Fly session

- `EffectiveState.ComputeERS` (`EffectiveState.cs:2096-2169`) keeps committed recordings that
  are not `NotCommitted`, visible (not superseded), not rewind-retired, and not in the active
  Re-Fly marker's suppressed subtree. A `CommittedProvisional` recording stays in ERS. The
  marker is read from `ParsekScenario.Instance.ActiveReFlySessionMarker` (`:2102`). The result
  is cached and the same list instance is returned until a version or the marker changes
  (`:2108-2114`).
- `EffectiveState.ComputeELS` (`EffectiveState.cs:2181-2242`) drops only tombstoned
  `ActionId`s (`:2219-2229`).
- `EffectiveState.ResolveOwningTree(rec, treeContext)` (`EffectiveState.cs:1259-1294`) scans
  `RecordingStore.CommittedTrees`, so `RaceExport` reaches trees without naming the store.
- `SessionSuppressionState.ActiveMarker` (`SessionSuppressionState.cs:50`) is in the
  Controllers module (it sits in `Controllers/`), the entry layer, so `RaceExport`
  (features) must not call it.
- `MissionStore.DisplayNameForTree(RecordingTree)` (`MissionStore.cs:825`) gives the mission
  name.

### 3.4 Milestone rows (A1) and the 7.8 VERIFY items

- `CommittedMilestoneReach.IsOnceEverMilestoneRow` (`GameActions/CommittedMilestoneReach.cs:
  101-107`): a `MilestoneAchievement` row that is not a repeatable world record.
  `CollectRowsAtOrBefore` (`:177-199`) is the existing clock-bounded collector.
- `MilestonesModule.ProcessAction` (`GameActions/MilestonesModule.cs:121-172`) credits the
  first hit; a later hit of the same id is marked `Effective = false`,
  `NotCountedReason = MilestoneAlreadyAchieved` (`:157-158`). The row stays in the ledger.
- `GameStateEventConverter.ConvertMilestoneAchieved` (`GameActions/GameStateEventConverter.cs:
  1184-1216`) sets `UT`, `RecordingId` and `MilestoneId`. Six other milestone row kinds carry
  no flight id (inventory report, A1).
- Supersede tombstones only eligible rows of the superseded subtree
  (`SupersedeCommit.RetireSet.cs:190-249`); `MilestoneAchievement` is eligible
  (`GameActions/TombstoneEligibility.cs:87`); a row with no `RecordingId` never is (`:59`).
- **VERIFY 7.8 (1), answered: yes.** After a rewind and an earlier re-earn, the later row
  stays in the effective ledger: `MilestonesModule` only flips it to not-effective
  (`MilestonesModule.cs:157-158`) and `ComputeELS` filters nothing but tombstones
  (`EffectiveState.cs:2219-2229`). So both dates are on record, as 6.1 expects.
- **VERIFY 7.8 (2), answered.** A Re-Fly merge tombstones the eligible milestone rows tagged
  to the superseded subtree and nothing else. What it leaves: the attempt's own row (new
  date), any row of the same milestone tagged to a flight in another tree (it becomes the
  earliest if it is), and every untagged row (never tombstoned, `TombstoneEligibility.cs:59`),
  which export resolves by covering range or lists as unverified (edge case 12).

### 3.5 Vessel ends outside a recording (A2)

- `ParsekScenario.SubscribeVesselLifecycleEvents` subscribes `onVesselTerminated`
  (`ParsekScenario.VesselLifecycle.cs:19-44`, `:30`). `OnVesselTerminated` (`:336-353`)
  updates pending-tree recordings only; committed recordings are never touched by terminal
  events (comment `:454-457`). The comment at `:346-347` says `onVesselTerminated` also fires
  after `onVesselRecovered` for the same vessel.
- The recovery precedent: `LedgerOrchestrator.OnRealVesselRecovered(ut, pid, guid, name)`
  (`GameActions/LedgerOrchestrator.Recovery.cs:331-409`) skips programmatic recoveries, pid 0
  and an active Re-Fly; owners come from `CrewRecoveryReservationClose.SelectOwnerRecordings`
  (`CrewRecoveryReservationClose.cs:52`); rows are deduplicated per owner recording
  (`LedgerOrchestrator.CommitRows.cs:461-464`); the row builder is at `Recovery.cs:415`.
- `GameActionType.VesselRecovered = 35` (`GameActions/GameAction.cs:184`, doc `:160-183`: no
  pool moves, an older build reads the unknown type with a Warn and loses it); the highest
  member is `KerbalDismissal = 41` (`:263`). The type is named in eleven switch sites,
  including `SupersedeCommit.cs:2218` (a NEW type that is missing there strict-blocks every
  supersede, comment `:2215-2217`), `TombstoneEligibility.cs:116`,
  `LedgerEventIdentityRegistry.cs:532`, `KscActionExpectationClassifier.cs:334`,
  `GameActionDisplay.cs:152`, `LedgerLoadMigration.cs:99`, `TimelineBuilder.cs:1219`
  (spawn evidence) and the codec (`GameAction.cs:1375`, `:1559`).
- `RecoveredRecordingEvidence` reads recovery rows for spawn decisions
  (`GameActions/RecoveredRecordingEvidence.cs:55-134`, `HasRecoveryRow` `:91`).
- Destruction events: `FlightRecorder.OnVesselWillDestroy` handles the active recorded vessel
  only (`FlightRecorder.cs:1899-1928`). Stock fires `onVesselDestroy` synchronously from
  `Vessel.Die()` (`GhostMapPresence.cs:203`) and also from `Vessel.OnDestroy` at quit
  (`Patches/GhostTrackingStationPatch.cs:225`), so a destroy event alone is not proof of a
  real destruction.
- Inputs of the stand query: `RecordingTree.IsSpawnableLeaf` (`RecordingTree.cs:950`),
  `VesselIdentity.Resolve` (`VesselIdentity.cs:467`, Missions module),
  `GhostChainWalker.ComputeAllGhostChains` (`GhostChainWalker.cs:34`, Ghost module).

### 3.6 Tool use (A3)

- Hack gravity: main now REFUSES the switch and the slider in a Parsek save
  (`GravityHackDetector.ShouldRefuseToggle`, `ShouldRefuseSlider`, `RestoreActiveHack`), and
  `CheckBodyGravity` logs a body whose gravity another mod changed. `NoteGravityHack` is gone.
- Cheat teleport (2026-12-08): the three stock buttons Set Orbit, Set Position and Rendezvous now
  lead into the teleport test mode (`Patches/CheatTeleportTestModePatches.cs`,
  `Controllers/CheatTeleportTestMode.cs`; design `docs/dev/design-teleport-test-mode.md`): Parsek
  writes a return save and is off until a save from before is loaded. A teleport that still
  reaches the recorder on the timeline (another mod's direct call) goes through
  `CheatTeleportPatch` (Postfix on `FlightGlobals.PostOrbitSet`,
  `Patches/CheatTeleportPatch.cs:17-41`) -> `ParsekFlight.HandleCheatTeleport`
  (`ParsekFlight.RecorderSession.cs:555`) -> `FlightRecorder.OnCheatTeleport(v, oldBody,
  cause)` (`FlightRecorder.CheatTeleport.cs:171`). `TeleportCause { CheatMenu, TimeJump }`
  (`:44-48`); Parsek's own time jump also calls it (`TimeJumpManager.Placement.cs:1056`).
- Cheat currency: a debug-menu change of funds, science or reputation is a ledger row now, filed
  live-only with the reason `Cheating` (`GameActions/LiveOnlyIncome.cs`,
  `GameActions/CheatLedgerScope.cs`; owner 2026-12-07, 2026-12-11): it survives Parsek's own
  rewind and is applied again when the clock reaches its date. `LogUnledgeredCheatCurrency` is
  gone.
- No code reads stock `CheatOptions` switches for capture today (the only read is a test
  command, `TestCommands/ParsekTestCommandAddon.EvaGroundScience.cs:741`).
- Test tooling entry points: `InGameTestRunner.RunAll` (`InGameTests/InGameTestRunner.cs:
  383`), `RunBatchSelector` (`:494`).
- Recordings change shape in `RecordingOptimizer.MergeInto` (`RecordingOptimizer.cs:1059`),
  `SplitAtUT` (`:1843`), the clone (`Recording.cs:1130`) and `SessionMerger` (`:13`).

### 3.7 Save format and golden folders

- `SaveFormatInfo(name, key, baseline, current)` (`SaveFormat.cs:31-51`), the registry rows
  and `All` (`:93-126`), `Classify` (`:139-151`). `SaveFormat.cs` is in the Recording
  module, which may not name `RaceCore` (15.4), so `raceFormat` needs its own literal there.
- `SaveFormatGoldenGateTests.FindCoverageProblems` (`Source/Parsek.Tests/
  SaveFormatGoldenGateTests.cs:42-71`) reds until some `vN/formats.txt` carries every version of
  every `All` row; every `vN` needs `formats.txt` and `persistent.sfs`
  (`SaveFormatGoldenGateTests.cs:133-145`); every file is pinned in `checksums.txt`
  (`SaveFormatGoldenGateTests.cs:149-157`). `v1` to `v3` exist (2026-12-22); a manifest lists every
  row (`Fixtures/FormatGolden/v1/formats.txt`). Folders are frozen
  (`Fixtures/FormatGolden/README.md`).

### 3.8 Gates the plan touches

- Background threads: `scripts/background-threads-audit-allowlist.txt` is empty by design; a
  file added needs its own culture handling and a rationale line. The scan is a raw substring
  match, comments included (`scripts/grep-audit-background-threads.ps1`, header), mirrored in
  `GrepAuditTests.GrepAudit_SourceParsekStartsNoBackgroundThreads`
  (`Source/Parsek.Tests/GrepAuditTests.cs:59`).
- ERS/ELS routing: `scripts/grep-audit-ers-els.ps1` matches `.CommittedRecordings` and
  `Ledger.Actions`; `RaceExport` reads only through `EffectiveState` and needs no entry.
- Layers (`modules.toml:156-170`): floor = LogIO, Config, Core, Trajectory; model =
  Recording, GameActions, Crew; features = Ghost, Rewind, Missions, ...; entry = Controllers,
  Patches. Headless modules (`:182-187`). Forbidden edges today: two (`:213-217`).
  `ConfigNode` is an inert type for the headless gate (`scripts/arch/facts.toml:18-19`).
- Placement: the folder is the module (pull request #2611); `modules.toml` has no name rules.
  Config is the folder `Source/Parsek/Config/`; `SettingWhitelist.cs` sits in `TestCommands/`.
- Lifetimes: categories and the Cold-load roots (`scripts/arch/lifetimes.toml:20-40`).

## 4. Tasks

File names are proposals; the shapes are what the tasks rest on. `RaceSync` is a static
partial class split by stage (`RaceSync.cs`, `.Export.cs`, `.CopyOut.cs`, `.Import.cs`,
`.Witness.cs`, `.Heal.cs`, `.Prune.cs`) so parallel tasks do not edit one file.
`RaceExportSource` is split the same way (`.Milestones.cs`, `.Leftovers.cs`, `.Tools.cs`,
`.Disclosure.cs`). Every log line uses a tag from {`RaceSync`, `RaceExport`, `RaceCopy`,
`RaceWitness`}, entered in R1-06's tag list (OV-57: the poll and the import
log under `RaceSync`, never `RaceImport`), or the tag `FactCapture`, which stays off that list
because no race file logs under it. Every line follows the batch counting convention.

The uncalled-method ratchet (second-pass ruling A1; `uncalledInAssembly`,
`docs/dev/arch/README.md:513-516`) counts every production method the roots do not reach,
so a member lands in the pull request of its first production caller. A task below that
names a member with a later first caller specifies it ("lands with R3E-NN"); that later
task adds it to the earlier task's file. Fields and enum members are not methods.

### R3E-01 Exchange vocabulary and the own-mirror scan

- **Change:**
  - `RaceCore/RaceHash.cs`: `Name64(byte[])` (16 lower hex, first 64 bits of SHA-1, the
    same function as `SidecarContentHash.Compute`, reimplemented because `RaceCore` cannot
    name Recording), `Proof256(byte[])` (64 lower hex SHA-256), `IsName64`, `IsProof256`
    (the codec's checks). The streaming variants over a `Stream` land with R3E-16's
    transport, their first caller.
  - No stamp rule here (2026-12-22): a standing is stamped with the PC clock as it is, UTC, and
    the sequence number alone gives the order. The earlier `NextStamp` = `max(now, previous + 1
    s)` is dropped: one evening with the clock a month ahead would have dated every later
    standing a month ahead too, and the end date would have cut them all. No reader refuses a
    stamp lower than the one before it.
  - `RaceCore/RaceFileNames.cs`: the strict grammar. Standing `^[0-9]{6,9}\.pstd$` written as
    `D6`; payload `<id>.<16 hex>.prec` and `<id>.<16 hex>_ghost.craft`; tree
    `trees/<treeId>.<16 hex>.cfg`. `TryParse(name, out RaceFileName)` returns a kind or an
    ignore reason (`conflict-copy` for names with ` (` or `conflicted`, `temp` for names the
    two transports and `FileIOUtils` leave behind, `unknown`). Ids pass the P7-01 floor
    check through R1-08's `RaceIds` and are at most 40 characters here (today's are 32 or 36;
    without a cap the longest-path figures below are no bound). The floor check is made for the
    player's own save and accepts names Windows cannot create or silently changes (found when R1-08
    was built): `NUL`, `con`, a trailing dot or space. So an id read from a shared file passes a
    stricter one here, `RaceFileNames.IsSafeSharedId`, before it becomes a file name: letters,
    digits, `_` and `-` only, and never a Windows device name (`con`, `prn`, `aux`, `nul`,
    `com0-9`, `lpt0-9`, any case).
  - R1-08's `RaceCore/RaceIds.cs` gains the 8-character short id with its collision check
    and collision lengthening (4 more characters on each collision with the taken set;
    design 6.3, OV-24); no R1 task calls it. This task's in-game cell is its first live
    caller (A5); R3E-18's rival cache directories are its first production caller.
  - `RaceCore/RacePaths.cs`: relative layout of `Parsek/Race/` own `standings/`, `payload/`,
    `index.cfg` (what the scan reads). Specified here, each landing with its first caller:
    the shared-folder layout (4.1) with R3E-16, the rival cache
    (`rivals/<short>/standings/`, `payload/`, `incoming/`, `rivals/index.cfg` mapping short
    names from `RaceIds` to ids) with R3E-18, and `witness.cfg` with R3E-19. This task adds
    `LongestExpectedSharedPath(sharedRoot)` / `LongestExpectedLocalPath(saveDir)` (from the
    maximum id, hash and suffix lengths of both layouts) and replaces the conservative
    constant R1-10 created in `RaceCore/RaceFolderCheck.cs` with them, updating R1-10's
    call site there, which is their production caller.
  - `RaceCore/Standing.cs`: the immutable model of 6.1 with the additions of section 9:
    `seq`, `playerId`, `exportedRealTime`, `prevSeq`, `prevHash`, `note`, `frontierUT`,
    `raceFormat`, `Look` (the player's name, look and site slot; first copied from `player.cfg`;
    it wins over that file, R1-09), `Trees` (`TREE { id hash proof }`), `Recordings`,
    `Milestones`, `Leftovers`, `Names`, `Disclosure`, `Seen`, `signature` (empty). There is no
    part manifest: no task wrote or read one. Members are readonly fields, so no getter waits for
    a caller (A1); a block task adds its block's fields.
  - `RaceCore/StandingRows.cs`: the per-recording rows live in the standing, as `REC { id tree
    startUT endUT prec ghost recordingFormatVersion recordingSchemaGeneration }`, later with
    `TOOL` and `UNCOUNTED` children, so the board is checked from ONE whole file and never waits
    for a tree file (full review 2026-12-22, which took back the same day's move of the rows into
    the tree files). What moves out are the two long proofs per recording: a tree file has two
    nodes, the tree in the production shape (R3E-02) and `PROOFS { P { id prec ghost } }`, the
    SHA-256 of each payload file the row names. The standing proves the tree file (`TREE { id
    hash proof }`), so nothing is lost and a row loses 128 characters. Format and generation are
    per recording, so a reader hides only the flight it cannot read.
  - `RaceCore/StandingCodec.cs`: `TryRead(byte[], out Standing, out string reason)` only. Root node
    `STANDING`. The self-proof line of R3E-28 is checked first (that task lands in R3E-04's pull
    request, with the writer). Refuses whole: unsafe id, unparseable stamp, missing `seq` or
    `playerId`, duplicate `REC` id, malformed hash or proof, truncated text, a number that is not
    finite (`bad-number`: a NaN date beats or loses to nothing, and an infinite one never ends), more
    than 20000 rows in all (`too-many-rows`, default number, R6-10). Unknown keys and
    blocks are ignored (additive rule), with one exception (full review F7): a kind this build
    does not know in a row that MARKS a date (`TOOL`, `UNCOUNTED`, `SAVE_MARK`) is kept as
    `Unknown` and still marks it, so an older build never scores what a newer one does not. The
    stored `raceFormat` is classified by R1-03's `RaceFormat.Classify` (the five classes of
    `SaveFormat.Classify`) against `RaceFormat.Current` (OV-16); this plan adds no format constant.
  - **A race keeps the format it was created with** (full review F7). `raceFormat` in the race's
    own `race.cfg` decides everything its players share, for the life of the race: a build whose
    `RaceFormat.Current` is higher writes the race's number, not its own. Otherwise one player's
    Parsek update would take their new flights away from the three who have not updated.
  - R1-08's `IRaceFolder` (`RaceCore/RacePorts.cs`: `TryRead` from R1-08, `SafeWrite` from
    R1-10; paths relative to the local race root) and its adapter `RaceWorld/RaceFolder.cs`
    (over `FileIOUtils`, rooted where R1-08 computes the local race directory, refusing any
    path that leaves the root) gain here the members no R1 task calls (OV-22, OV-23):
    `List` (the scan calls it), `Exists`, `Move` and `Delete`, each on the port, the adapter
    and R1-08's in-memory folder. Their first production callers come later in this plan:
    R3E-04's skip of a payload file already present (`Exists`), R3E-18's move out of
    `incoming/` (`Move`), R3E-21's prune (`Delete`).
  - `InGameTests/RaceExchangeTests.cs` (category `RaceExchange`, SPACECENTER; R3E-24 adds
    the exchange check to it): one cell that, in a race save, writes two files under a
    scratch directory of the local race root through the real `RaceFolder`, lists them,
    checks `Exists`, moves one, deletes both, and builds short ids for a set of ids made to
    collide; it skips naming the context in a single-player save. It is the live root (A5)
    that keeps `Exists`, `Move`, `Delete` and the short id whole in this task.
    `RaceCore/OwnMirror.cs`: `Scan(IRaceFolder)` -> seqs, latest, chain status (each
    standing's `prevSeq` / `prevHash` against the file it names).
  - `RaceWorld/RaceSyncDriver.cs`: created by R1-08's `RaceSession`; `OnSessionStart()` scans
    the own mirror and logs `[RaceSync] own mirror: standings=N latest=S chain=ok` (or
    `chain=broken at=K`). This is the production caller the uncalled-method ratchet needs:
    every member this task ships is reached from it (hash checks, file names, own paths,
    the codec's read, the scan), from the in-game cell (the folder members, the short id)
    or from R1-10's `RaceFolderCheck` (the longest-path figures).
- **Proof:** xUnit `RaceHashTests` (Name64 equals `SidecarContentHash.Compute` over random
  buffers), `RaceFileNamesTests` (every kind, conflict copies, `.tmp`, `.bak.<guid>`,
  uppercase hex refused; `NUL`, `con`, `a.`, `a ` refused as shared ids), `RacePathsTests` (own
  layout), `StandingCodecReadTests` (each refusal reason, a NaN and an infinite `ut`, one row too
  many, unknown blocks ignored, an unknown `TOOL`, `UNCOUNTED` or `SAVE_MARK` kind kept as a mark, a
  newer `raceFormat` classified Newer), `OwnMirrorScanTests` over R1-08's in-memory `IRaceFolder` (a
  stamp lower than the one before it is a good chain); `RaceIdsTests` gains the short id and its
  clash cells; `RaceFolderTests` gains list, exists, move and delete (temp dir); `RacePathsTests`
  the longest paths, and R1-10's `RaceFolderCheckTests` budget cells pass with the computed figures.
  The tests of the specified members move with them (streaming hashes to R3E-16). Log: the scan
  line.
- **Registers:** no new static; `RaceCore` headless pins unchanged (no leak: `ConfigNode` is
  inert, hashing is BCL); `scripts/arch/log_tags.json` refresh (report-only); the
  `RaceExchange` category's first cell (if T-29's RACE-9 spec is committed by then, its
  `total=` is re-pinned in the same pull request; `python harness/tools/lane_catalog.py`
  regenerates `docs/dev/flight-profiles.md` for the new category); a
  `grep-audit-parsek-file-deletes` allowlist entry for `RaceFolder.cs`'s delete unless it
  goes through a `FileIOUtils` helper.
- **Size:** M. **Depends on:** P7-01, P12-01, R1-03, R1-06, R1-07, R1-08, R1-10. **PC:** no (the
  cell's first run rides T-29's RACE-9 or the owner's PC).
- **Risk:** low; pure code plus a scan of an empty directory.
- **As built** (`0e642e738`, in review; todo id `MP-EXCHANGE-VOCABULARY`):
  - **The driver starts from `ParsekRaceBoot`, after the load**, where R1-08's session is opened
    (`ReconcileSession`), not from `ParsekRaceScenario.OnLoad`: stock loads the scenarios in the
    save's own order, so at `OnLoad` the recordings may not be there yet.
  - **Race files are not parsed by stock** (`RaceCfgText`): the time stock's reader takes grows with the
    square of the length. The layout is checked first and the nodes are built from that check. Every
    later reader of a race file goes through it.
  - A standing is used whole or not at all, one reason per refusal: 20000 rows and 16 MB at most.
  - A lower stamp is a good chain, a missing standing is a gap, and only a file that is there with other
    bytes breaks the chain.
  - **The number of a file that does not read counts as given out**, so the next standing goes after it.
    For R3E-04: a stray file with a very high number therefore pushes the own numbers up to it. Decide
    there what a number near the end of the name's nine digits does (a file nobody of this race wrote,
    or a player's typo), so that a player can never be left without a next number.

### R3E-02 Public state from the own model

Lands in R3E-01's pull request.

- **Change:**
  - `RaceCore/PublicState.cs`: immutable `PublicState { Recordings, Trees, FrontierUT, Names,
    ... }` with `PublicRecording { Id, TreeId, StartUT, EndUT, VesselName, PrecSource, Format,
    Generation }` (`PrecSource` = recording id and `PrecHash`, the key of the save's own bytes;
    R3E-26 turns it into the public name) and
    `PublicTree { Id, Name, Bytes, Name64, Proof }`; `PublicStateResult` = state or
    `NotReady(reason)`.
  - `RaceCore/IPublicStateSource.cs`: `PublicStateResult Snapshot()`. `object
    ChangeToken()` is specified here and lands with R3E-17, its first caller (A1): a value made
    from CONTENT, never from list instances (review of 2026-12-22).
  - `RaceCore/PublicStateDigest.cs`: SHA-256 over a canonical text (records sorted by id,
    doubles `"R"` invariant), excluding `seq`, stamps, `prevSeq`, `prevHash`, `note`, `SEEN`. The
    `LOOK` block is in it, so a new name or look goes out at the next tick, without a flight.
  - `EffectiveState.ExportReads.cs` (new partial, Rewind module): `HasActiveReFlySession()`,
    reading the marker the way `ComputeERS` does (`EffectiveState.cs:2102`), so `RaceExport`
    needs no edge to Controllers.
  - `RaceExport/RaceExportSource.cs`: reads `EffectiveState.ComputeERS()`; `NotReady` for the whole
    export only when a
    Re-Fly session is open (7.5; owner, 2026-11-15: nothing is sent to rivals while a Re-Fly
    is in progress, sharing waits until it ends). One recording that is not ready does not stop
    the others: a recording with `FilesDirty` or a malformed `PrecHash` marks its tree
    `TreeNotReady(treeId, reason)`, and the trees `InertRecordingTrees` holds for this load are
    listed with the reason `inert` (one summary line with the counts). R3E-27 decides what the
    export does with them; until it lands such a tree is left out and logged.
    `SidecarEpochAdvancePending` is no reason to wait: the public file carries no epoch
    (R3E-26). Otherwise one `PublicRecording` per ERS recording;
    trees through `EffectiveState.ResolveOwningTree(rec, null)`; names through
    `MissionStore.DisplayNameForTree` and the name the player sees (`Recording.VesselName`, the
    copy `VesselNameStore` keeps current; the tree node holds the recorded name, so the names
    travel in `NAMES`); frontier = max `EndUT`.
    Its `ChangeToken()` (R3E-17) is the set of the ERS recording ids and the ELS action ids (count
    and a hash over the sorted ids; `GameAction.ActionId` is saved with its row). The cached list
    instances serve only as a shortcut: the same two instances mean the same content, new ones mean
    the ids are read again. They cannot be the token themselves, because every `OnLoad` builds new
    lists, a plain scene change included.
  - `RaceExport/RaceTreeProjection.cs`: the public tree file in the production `RecordingTree` node
    shape (OV-35): a filtered copy of the tree holding only its ERS recordings and the branch points
    whose endpoints are all in ERS, written through the production writer (`RecordingTree.Save`,
    `RecordingTree.cs:148`, and `RecordingTreeRecordCodec.SaveRecordingInto`), then cut to one
    agreed list of keys AND child nodes, so nothing private leaves the save (`RECOVERED_CREW` and
    `GROUND_SCIENCE_CLUSTER` are nodes, and neither is on the list). The list keeps what
    `RecordingTree.Load` needs plus the terminal and endpoint keys R3W-03 reads (terminal state,
    terminal orbit, end position, endpoint body, isDebris; r3w section 9.2; `terminalPredicted` and
    `quietEnd`, and `mergedAwayUT` of a crash called off, which decide how an ending is drawn), and id, vesselName, startUT, endUT,
    parentAnchorRecordingId, chainId, chainIndex, chainBranch, `recordingFormatVersion` and
    `recordingSchemaGeneration`. `recordingFormatVersion` is the layout of the SHARED file (R3E-26),
    not of the save's own. `sidecarEpoch` is left out: an absent key reads as 0, which is what the
    public file carries. When the ROOT recording is of a format this build cannot read,
    `RecordingTree.Load` drops the whole tree, so R3W-03 judges each `REC` row first and loads the
    readable rest. R3E-02 and R3W-03 agree the one key list in R3E-02's pull request, so R3W-03
    loads the file with the production reader. R3E-25 adds `recordedVesselGuid` and
    `vesselPersistentId` (codec keys of `Recording.RecordedVesselGuid` and
    `Recording.VesselPersistentId`) to the list, so an importer can redo the part path walk through
    a merge (design 6.1, 7.12).
  - Composition: R1-08's Controllers composer builds `RaceExportSource` and hands it to the
    driver as `IPublicStateSource` (`RaceWorld` never names `RaceExport`). The driver's
    `OnSessionStart` logs `[RaceExport] public state: recordings=N trees=M frontierUT=X
    digest=D` or `notReady reason=R`.
- **Proof:** xUnit `[Collection("Sequential")]` `RaceExportSourceTests` over `RecordingBuilder`
  trees: superseded and `NotCommitted` excluded, `CommittedProvisional` included, Re-Fly
  marker -> notReady for the whole export, one dirty or inert tree -> that tree alone is not ready,
  epoch-pending -> ready; `PublicStateDigestTests`
  (order and culture invariant, SEEN excluded); `RaceTreeProjectionTests` (hidden recordings
  and their branch points dropped; the written file loads through `RecordingTree.Load`; a key or a
  child node outside the agreed list never appears; and a pinned shape: every key and node the
  production writer gives a fully filled recording is named as kept or cut, so a new one in the
  base reds until somebody decides).
- **Registers:** the `RaceExport` module, in this commit because `RaceExport/RaceExportSource.cs`
  is its first file (R1-01 is dropped; each race module registers with its first file): in
  `scripts/arch/modules.toml` the `[[module]] name = "RaceExport" folder = "RaceExport"` rule
  before the Core rule, `RaceExport` in `[layers.modules]` features, and the 20 `[forbidden]`
  edges whose two ends exist now (RaceExport added to the 13 lower modules' lists, RaceCore ->
  RaceExport, RaceWorld -> RaceExport, RaceExport -> Ghost, MapRender, Display, Rendering,
  RaceWorld; P12-01's list form); its `scripts/arch/atlas.toml` summary and its row in the
  module table of `docs/dev/arch/README.md`. Also R1-06's 15.4 grep gates (no `RecordingStore`
  in race files; test setup lives in the test project); layer pins (all new edges point down or
  sideways); log tags.
- **Size:** M. **Depends on:** R3E-01 (which brings P12-01, and R3W-02's `RaceWorld` rule
  through R1-08); R3W-03 agrees the key list (soft). **PC:** no.
- **Risk:** medium; the not-ready rules decide how often a flight can be shared.
- **As built** (`581ec6738`, in review with R3E-01; todo id `MP-PUBLIC-STATE`):
  - **The key list is `RaceTreeProjection.Shared`**, the one place both sides read. It has `chainBranch`
    beside `chainId` and `chainIndex`, because the tip of a chain is looked for within one branch;
    `TERMINAL_POSITION` and `SURFACE_POSITION` are its child nodes. Every key the save writes is named
    shared or private in `RaceExportSourceTests`, so a new one reds.
  - **A hidden root is replaced by the earliest shared flight.** The reader drops a tree whose root is
    not in it, so when the first recording of a mission is not shared, `rootRecordingId` names the
    earliest one that is.
  - The save's writer stamps what it writes, so it gets copies that hold only what is shared.
  - **The digest takes the look separately**: `PublicStateDigest.Compute(state, look)`. The public state
    knows flights and missions only; the caller (the driver, later R3E-04) hands in name, look and site.
  - **A kerbal outside is shared as "Kerbal on EVA"**, since such a vessel carries the kerbal's name.
    R3E-03 and R3E-26 follow the same rule for names inside the files.
  - A mission this build could not read is named with the reason `inert`; a flight with unsaved
    changes, no content hash, an unsafe id or a bad time holds back its own mission, whole.
  - **`PROOFS` is not written here.** R3E-04 writes it: only the export step has the bytes of both
    derived files (R3E-03, R3E-26) in hand. The tree file's name and proof are taken after that.

### R3E-03 The public ghost snapshot

- **Change:**
  - `RaceExport/PublicGhostProjection.cs`: source = the ghost visual snapshot in memory, or the
    vessel snapshot in alias mode; when not hydrated, loads the file whose hash equals the recorded
    `GhostSnapshotHash` / `VesselSnapshotHash` with `SnapshotSidecarCodec.TryLoad`
    (`SnapshotSidecarCodec.cs:123`); hash mismatch -> notReady. Builds the public node from a list
    of what is KEPT, never from a list of what is stripped (2026-12-22): the vessel keys, `PART`
    nodes, their modules and resources the ghost builder reads (`GhostVisualBuilder` and the walk
    of R3E-25), and nothing else. A strip list already missed one place: `PARSEK_CREW_INVENTORY {
    KERBAL { name } }` (`Crew/CrewInventorySnapshot.cs`) names every kerbal aboard, beside the
    `crew` values of the parts, and stored science data sits in module nodes. Encodes with a new
    bytes-returning `SnapshotSidecarCodec.Encode(ConfigNode)` that `Write` (`:183`) then calls, so
    the file format stays one code path.
  - **Every recording gets a ghost file, alias mode included** (R3W-04, 2026-12-22): when the ghost
    looks like the vessel Parsek writes no `_ghost.craft` (42 of 737 committed recordings), and the
    rival's loader reads that file only. So the public ghost of an alias recording is made from its
    vessel snapshot and written as `_ghost.craft` like any other; a recording with neither snapshot is
    `notReady`, never shared without its ghost.
  - `PublicRecording.GhostName` = `Name64` of the derived bytes. The source instance caches
    `(recordingId, kind, sourceHash) -> (name, bytes)` so the projection runs once per source
    version; bounded by the ERS size.
- **Proof:** `PublicGhostProjectionTests` (`VesselSnapshotBuilder` snapshot with crew, a crew
  inventory node and stored science -> none of the three; over the committed career fixtures, read
  through `FixtureCorpus`, no output holds a name of the save's roster and every recording with a
  snapshot has a ghost, the alias ones too; alias and separate give
  equal bytes for equal snapshots; two runs give equal bytes; a cache hit logs no re-encode);
  `SnapshotSidecarCodecTests` gains `Encode` equals the bytes `Write` puts on disk.
- **Registers:** none beyond log tags.
- **Size:** M. **Depends on:** R3E-02. **PC:** no.
- **Risk:** medium; a key missing from the kept list would draw a ghost without a part's look.

### R3E-04 Write a standing to the own mirror; golden v5

- **Change:**
  - `StandingCodec.Write(Standing, int raceFormat) -> byte[]`: UTF-8, no BOM, LF, fixed key
    order, doubles `"R"` invariant. The format is the one in the race's own `race.cfg` (R3E-01),
    never `RaceFormat.Current` as such. While 1 is the only format the two are equal; the commit
    that raises `Current` keeps the writer of every earlier format, frozen by its golden folder
    (README rule 5).
  - `RaceCore/IRacePayload.cs` (own half): `TryReadOwn(recordingId, kind, name, out byte[],
    out string reason)`. `RaceExport/OwnPayloadReader.cs` serves the derived bytes: the
    trajectory through R3E-26, ghost and tree from the source's caches. It never hands out a
    file of the save as it is. The rival read half of
    `IRacePayload` is R3W's (OV-37).
  - `RaceCore/SyncPorts.cs`: the port bundle `RaceSync.Run` takes (OV-18, E.1.10), as
    fields: R1-08's `IRaceFolder` (local), `IRaceClock` (`UtcNow`, the stamp's clock; T-02's
    `FakeClock` implements it), `IPublicStateSource`, and the own `IRacePayload`. The
    `Transport` slot and the `IRaceTransport` interface are specified here and land with
    R3E-16, their first caller and implementation (A1 over E.1.10: the early declaration
    served R3E-05's fake, which is dropped, and T-18 already depends on R3E-16). T-18 builds
    a `SyncPorts` from its simulated machine.
  - `RaceCore/RivalStandingVerdict.cs`: the value type of the import output (OV-37; A4: declared by
    this task), so R3W-05 and R3W-09 can build on it before the import lands: `{ playerId,
    cacheDir, appliedSeq, standing, filesDone, filesTotal (the payload still to come), manifest
    (the rival's `PlayerManifest` from the cached `player.cfg`, null when missing; the standing's
    `Look` wins over it), status (Applied, KeptPrevious, NewerFormat, Refused), marks,
    disagreements }`, a struct of public fields with no constructor or method, so it costs the
    ratchet nothing until R3E-18 builds the first value. `SyncResult.Verdicts` (a field, empty
    here) carries one per rival; R3E-18 fills it.
  - `RaceSync.cs` and `RaceSync.Export.cs`: `Run(SyncPorts, SyncInputs) -> SyncResult`. Export
    step: snapshot; notReady -> status only; digest equal to `lastStandingDigest` -> nothing,
    unless the newest own standing is stamped more than 5 minutes ahead of the clock: then a
    standing is written with nothing new to say, so one start of the game with a right clock dates
    the player's race correctly again; otherwise seq = max(own mirror) + 1 (R3E-16 adds the shared
    listing), the stamp of the next item, `prevSeq` and `prevHash` = the latest own standing; copy
    `PROOFS` (the SHA-256 of both derived files of each recording, R3E-02 as built) is added to each
    tree file before that file is named; copy each newly named payload file into `own/payload/` (skipped when R3E-01's `IRaceFolder.Exists`
    and an equal proof say it is present; its first production caller), hashing the COPY with
    `Proof256`; write the standing last; return the new digest. `SyncResult` carries the status, the
    verdicts and `Messages`, the one list of race screen messages. `RaceSync.Run` hosts the board
    call (R4-04 adds it after the import step) and appends every message to the list, R4-07's holder
    changes included. Here the list is a field only: the driver's posting of it lands with R3E-22
    (OV-38).
  - **The stamp** (full review F14, corrected by the review of 2026-12-22: the time of the FIRST
    waiting change could be older than something in the standing). The driver notes
    `IRaceClock.UtcNow`, as it is, at the tick that first sees each change
    (`SyncInputs.FirstSeenUtc`: one entry per recording id and ledger action id that the newest own
    standing does not have, one per id that left, one for everything else). A standing is stamped
    with the LATEST of the entries it includes; a tree that is not ready is not included and keeps
    its own entry for later. And never earlier than the standing before it, whose content it repeats,
    unless that one is stamped ahead of the clock (a wrong evening must not spread). So a flight
    ended at 19:58 whose files are ready at 20:03 is stamped 19:58, and when a second flight
    was seen at 20:03 and goes out with it, both are stamped 20:03: with an end at 20:00 that share
    is after the end, and nothing flown after the end ever counts as before it.
  - `RaceCore/OwnMirrorIndex.cs` (`own/index.cfg`): per payload file its proof, `copiedOut`
    (R3E-16) and `unkeptSince` (R3E-21); and per (recording id, `PrecHash`) the public name of
    its derived trajectory (R3E-26), so one version is derived once.
  - Driver: runs an export at session start and on Space Center entry (more ticks in
    R3E-17) and stores the digest as `lastStandingDigest` through R1-08's `RaceLocal` codec
    (this task is that key's writer, OV-27).
  - No `SaveFormat.cs` change and no bump (OV-15): R1-12 registers the `race-exchange` row at
    1 together with `race-link`. `RaceFormatPinTests` is R1-03's class; this task adds its
    cells (the standing codec writes the format it is handed and reads every format up to
    `RaceFormat.Current`; a standing at `Current + 1` classifies Newer).
  - Golden `Fixtures/FormatGolden/v5/` (the next free number after R1-12's folder when this
    task lands; expected today: `v5`, README rules 5 and 10), at `race-exchange = 1`, written
    once by `FormatGoldenRaceExchangeGeneratorTests` (skipped unless
    `PARSEK_WRITE_FORMAT_GOLDEN=v5`; main owns the class names `FormatGoldenV2Tests` and
    `V3Tests`) through T-01's `SaveWriterDriver`: `persistent.sfs` (a
    minimal race save with R1-03's race scenario node and two committed trees),
    `formats.txt` (every row at its current, both race rows at 1), `Parsek/Race/own/` with
    two chained standings, their payload and the own index, and the same files under
    `shared/players/<id>/`; `checksums.txt` additions; `FormatGoldenRaceExchangeTests` reads
    every standing through `StandingCodec`, checks the chain and every payload proof. README
    gains a `v5` section. A new folder without a bump is allowed: `SaveFormatGoldenGateTests` asks
    only that every version is carried by some folder and that frozen files keep their
    checksums. The golden may be a second pull request of this task (E.6).
- **Proof:** `StandingCodecRoundTripTests`; stamp cells (the clock set back a month: the next
  standing carries the lower stamp and the higher number; the newest own stamp 6 minutes ahead
  and nothing changed: one standing is written, and at 4 minutes none; a change seen at one tick
  and exported at a later one carries the first tick's stamp; with the end at 20:00, a change seen
  at 19:58 and one seen at 20:03 that go out together are stamped 20:03 and the last standing before
  the end is the one before them; the same two with the first alone ready: 19:58, then 20:03; a
  late-ready 19:58 change after a standing stamped 20:03 is stamped 20:03, not 19:58; `de-DE`
  culture);
  `RaceSyncExportTests` with R1-08's in-memory folder and a fake source (no change -> no
  write; change -> payload writes precede the standing in the recorded write order; seq
  rule; chain; a changed name alone -> one standing); `OwnPayloadReaderTests`
  (a hash mismatch of the source file is refused); the `RaceFormatPinTests` cells; the three
  golden gates. Logs: `[RaceSync] exported seq=S payload=N bytes=B digest=D` and the skip
  reasons.
- **Registers:** golden folder `v5`, `checksums.txt`, golden README (the format row and the
  save-format policy line naming the exchange format are R1-12's).
- **Size:** M (the golden folder may be its own pull request; R3E-28 lands in the first).
  **Depends on:** R3E-03, R3E-26, R1-03, R1-08, R1-12, T-01. **PC:** no.
- **Risk:** medium; golden folders are frozen, so the first one must be right.
- **As built** (branch `mp/r3e-04-write-standing`; todo id `MP-STANDING-EXPORT`), where the text above
  is wrong:
  - **No `IRacePayload`, no `OwnPayloadReader`.** R3E-03 and R3E-26 derive the files in small steps and
    keep no bytes, so each one is written in the callback of `IPublicStateSource.Derive(state, keep)`
    and has a name only once the own mirror holds it. A source file with other bytes than the recording
    names is refused by the job itself (`file-missing`, `RaceExportSourceTests`). R3E-20 puts a payload
    file back from the own mirror, and lets the next export derive one that is damaged there. R3W declares the rival read
    half when it needs one.
  - **The digest is `StandingCodec.Digest(Standing)`**, of standings that were READ, over the text of
    their public part; `PublicStateDigest` is gone. The newest own standing answers what was shared last.
    `lastStandingDigest` is asked only when that file is gone or does not read (T-18), so a game that ends between the
    standing and `local.cfg` writes no second one.
  - **A mission that is not ready and that the newest own standing lists** is not left out, as R3E-02 has
    it: it would read as withdrawn. Here it held the whole export back (`shared-tree:<reason>`); R3E-27
    shares it as it was. One that was never shared is left out.
  - **A mission that waits for its merge is not ready** (`not-merged`, `EffectiveState.TreesAwaitingMerge`):
    its committed flights are out of ERS until the merge.
  - **No export in the FLIGHT scene.** A quickload or a mission flown on takes that mission's committed
    flights out of ERS while it is flown. R3E-17's flight ticks need an answer to that first. Since R3E-27
    the source also asks the mission that is being flown and names it `not-merged`, and since R3E-17 the driver works in every scene.
  - **`own/index.cfg`** holds `indexVersion` and per file its name, proof and the save's bytes it comes from
    (`Prec:<hash>`, `Ghost:<hash>`, `Vessel:<hash>`). It is written at the end of a derive round and every
    64 files; losing it costs deriving again. `copiedOut` and `unkeptSince` come with their tasks. A
    change that derives other bytes from the same recording raises `OwnMirrorIndex.Version`.
  - **First seen** is keyed by flight id with its dates, by the id of a flight that left, and one key for
    everything else; ledger ids join with R3E-11. It lives in `SyncMemory`, which `ParsekRaceBoot` keeps
    across scenes until the main menu, with the one `RaceExportSource` of the visit.
  - **The number** skips a stray name more than 1,000,000 above the one before it
    (`OwnMirror.MaxSeqStep`), so `999999999.pstd` does not use up the numbers. R3E-16's shared
    listing needs the same rule.
  - `SyncPorts` has `Local`, `Clock` and `Own` (the public-state source); a result and a verdict say
    `Outcome`, not status: the text scan of the module map takes a member name for any type of that name. `SyncInputs.RaceFormat` is 0 when `race.cfg` did not
    read, and nothing is written then (`no-race-file`).
  - `IRaceFolder.Replace` is new, for `own/index.cfg` and `local.cfg` alone.

### R3E-05 Synthetic shared-folder builder (test only)

Dropped: replaced by T-16, R1-08, T-02 and R3E-16's tests (OV-17).

### R3E-06 The capture switch for race-only facts

- **Change:** `Source/Parsek/Config/FactCapture.cs` (module Config, by its folder; the old
  `ParsekConfig` name prefix only served the retired name rule): `internal static class
  FactCapture` with `Armed` (private setter) and
  `ArmForLoadedSave(bool raceSave, string reason)`, which logs `[FactCapture]` only when
  the state changes, comparing against `Armed`, so the getter is reached here (A1). The
  neutral name keeps the base modules free of race names (15.4). R1-08's race session
  build calls `ArmForLoadedSave` (this task adds the call; it does not always run after the Cold
  reset, see "As built"). `TestToolingUsed` and `NoteTestTooling` are specified here and land with
  R3E-08, their first caller; `NoteDebugCompletion` lands with R3E-09.
- **Proof:** `FactCaptureTests` (default false; arm and disarm log; no log without a change;
  the save-scoped reset clears it); a source wiring test that the arm call follows
  `ResetSaveScopedSessionState` on every load path R1-08 uses, reading OnLoad through
  `ParsekScenarioSourceFiles.ReadText`, which inlines the `OnLoadFlow*` calls (OnLoad is a
  skeleton since pull request #2598).
- **Registers:** `scripts/arch/lifetimes.toml` (`save`), `scripts/session-reset-allowlist.txt`,
  `SaveScopedSessionResetTests.InventoryTypes`; `scripts/race-no-writer-allowlist.txt` (a `deny
  type` line, which every `save` lifetime needs, and the `allow` line of the race host, the first
  race file that names the switch); the statics-written-by-another-type ratchet
  is satisfied because only `FactCapture` writes its fields.
- **Size:** S. **Depends on:** R1-04, R1-08. **PC:** no.
- **Risk:** low; an arm before the reset would silently disarm, which the wiring test catches.
- **As built** (in review; todo id `MP-FACT-CAPTURE`): the one arm call is the first line of
  `ParsekRaceBoot.ReconcileSession` and passes `RaceGate.IsRaceActive`, so capture is off while
  Parsek is off in a race save. Four things for the tasks that build on it:
  - The race module can load before `ParsekScenario` runs the Cold reset (stock loads the modules
    in the save's node order). The host's pass one frame after every load arms again, so the
    switch is right from there on, not earlier.
  - R3E-08 (settled there): the command seam arms when the game starts, before any save is loaded,
    so a `NoteTestTooling` that does nothing while disarmed misses it. The seam is remembered for
    the process and the save marked when the switch arms.
  - R3E-15: for the same reason as the first point, a `RACE_FACTS` child restored in the race
    module's `OnLoad` can be wiped by the Cold reset. Its restore must hold in both orders.
  - R3E-08 and R3E-13: leaving for the main menu disarms in the race host's own handler of the scene
    request, which is among the first to run. A fact noted by a later handler of that event is dropped.

### R3E-07 The tool-use fact on a recording (A3 data)

- **Change:**
  - `Recording.cs`: `List<ToolUse> ToolUses` (null by default);
    `ToolUse { ToolKind Kind; string Detail; double FirstUT }`;
    `ToolKind { GravityHack = 1, CheatTeleport = 2, CheatCurrency = 3, CheatOption = 4,
    DebugAction = 5, TestTooling = 6 }` with explicit numbers.
  - `RecordingTreeRecordCodec.SaveRecordingInto` writes `TOOL_USE { kind detail ut }`
    children only when the list is non-empty; `LoadRecordingFrom` reads them. An unknown
    kind number (written by a newer build) is KEPT and written back on the next save, with
    a Verbose count, never skipped: skipping would drop a newer build's mark on the next
    save, which the save-format policy forbids (section 4, "newer data is held"); a child
    with no positive integer kind or no finite `ut` is malformed and skipped.
  - Clone copies; `RecordingOptimizer.MergeInto` unions keeping the minimum UT per
    (kind, detail); `SplitAtUT` gives each half the uses inside its range (the first half
    also keeps uses before its start); `SessionMerger` carries them if it builds recordings
    field by field (VERIFY when implementing).
  - `RecordingBuilder.WithToolUse(...)` in the generators.
- **Proof:** codec round trip; a recording with no uses serializes byte-identical to today
  (the single-player promise); merge, split and clone tests.
- **Registers:** the post-change checklist (OnSave and OnLoad carry it through the tree
  codec, generators, a synthetic recording); no format bump (an optional child node, the
  additive rule); recording schema generation unchanged.
- **Size:** S. **Depends on:** none. **PC:** no. **Risk:** low.
- **As built (2026-11-16):** the types and the carry live in `Recording/ToolUse.cs`
  (`ToolKind`, `ToolUse`, `ToolUseFacts.SaveInto / LoadFrom / Union / PartitionAtUT`);
  `Recording.cs` holds only the field and its list copy in `ApplyPersistenceArtifactsFrom` (so
  `DeepClone` and the hydration repair carry it), and `ToolUseFacts` names no store: a first
  cut with a `Recording -> ToolUseFacts` edge and a `ToolUseFacts -> RecordingStore` one (the
  log-suppression flag) pulled `Recording` into the text-scan knot (measured: 437 -> 498);
  without them the knot is unchanged. The children are written last in the recording node. The
  split runs in `SplitAtSection`, the core both `SplitAtUT` and the optimizer's environment
  split call; a use at the cut goes to the second half, which also keeps uses after its end.
  VERIFY result: `SessionMerger.MergeTree` does build a recording field by field, but its one
  production consumer, `TreeCommitService.ApplySessionMergeToRecordings`, copies only the five
  trajectory fields back onto the original recording, so the uses stay on it and
  `SessionMerger` is unchanged (`CommitTree_KeepsTheUsesThroughTheSessionMerge`). No synthetic
  recording was added: the injected set lands in a single-player dev save, where A3 facts
  never occur; the generator round trip covers the builder. For R3E-08: if `NoteToolUse`
  writes to the recorder's capture rather than the tree recording,
  `ParsekFlight.AppendCapturedDataToRecording` and the capture builders must carry the list
  too (today they do not). R3E-10: a kept unknown kind is a number with no `ToolKind` member;
  the export writes it by number or filters it with `Enum.IsDefined`, its choice. Proof:
  `ToolUseFactTests`, and `SaveRoundTrip.ToolUseFactsSaveRoundTripTests`, the field-level
  round trip `SaveRoundTripCoverageGateTests` requires of every type with a save or load
  method (every `ToolKind` plus a newer-build kind number, through `ToolUseFacts` alone and
  through the whole RECORDING codec).

### R3E-08 Capture the tools Parsek already detects (A3)

- **Change:**
  - `FlightRecorder.ToolUse.cs` (Recording module): `NoteToolUse(ToolKind, string detail,
    double ut)`: no-op unless `FactCapture.Armed` and recording; first use per
    (kind, detail) on the active recording (the board's rule reads the whole tree, so the
    active recording is enough); one Info line per first use. Pure core
    `ToolUseDecision.ShouldRecord(armed, isRecording, kind, cause)`.
  - Sites: hack gravity where main's guard lets a changed gravity through (the refused stock switch
    marks nothing; `GravityHackDetector.CheckBodyGravity`'s changed-body line is the site left);
    `FlightRecorder.OnCheatTeleport` with `TeleportCause.CheatMenu` only (never `TimeJump`), which
    since the teleport test mode only another mod's direct call reaches; the `Cheating` rows of
    `GameActions/LiveOnlyIncome.cs` (a currency change while a recording runs marks that recording;
    the save-level mark is R3E-09's); test tooling at `InGameTestRunner.RunAll` /
    `RunBatchSelector`, the command seam's arming and the autorun hook, each calling
    `FactCapture.NoteTestTooling` and, when recording, `NoteToolUse(TestTooling)`. This task owns
    the test-tooling mark (OV-33, second-pass A3): the seam marks the save once, at its arming,
    which covers every verb; no seam verb (T-11's `RaceSetup` included) marks on its own; the
    in-game test runner and the autorun hook mark too.
  - `FactCapture` gains `TestToolingUsed` (private setter; the member the standing's key
    `testTooling` maps to, OV-28) and `NoteTestTooling(string what)`, which sets it while
    armed and logs `[FactCapture]` only for the first mark, reading `TestToolingUsed` (R3E-06
    specified both; this is their first caller, A1). The save-scoped reset clears it.
  - When a recording carries the test-tools mark (rule pinned 2026-11-15, so a harness flight
    scores exactly as the board rules say): a recording started while `TestToolingUsed` is
    set, which is every recording in a save where the seam was armed from boot, carries
    `ToolUse(TestTooling)` from its start (`NoteToolUse` at the recording's start, UT = its
    start UT); a recording already running when a tool is first used carries it from that
    UT. So a normal game flown by the harness scores 0 (R6-01), and a test game (R1-23)
    scores, because R6-01 skips only the test-tools mark there; every other mark of this
    task applies in both.
  - Teleport test mode writes no mark (2026-12-22; owner, 2026-12-08: "lets make sure we don't
    block it"): the three stock teleport buttons mark nothing on the click, on Cancel or on
    Teleport. The mode is a copy of the game that is thrown away: the flights and milestones
    that count come from the save loaded after it. A mark set at the click would come back with
    the return save, which is written after the click. While Parsek is off for it, no fact is
    captured, nothing is written under `Parsek/Race/` and nothing is shared (R1-25).
  - This is the first writer of `Recording.ToolUses`, so a cut must drop what came after it
    (2026-12-22): `ParsekScenario.TrimRecordingPastUT` (`ParsekScenario.Trim.cs`) and the tail trim
    (`RecordingOptimizer.TailTrim.cs`) remove the uses whose first UT is past the new end.
- **Proof:** a cell per trim (a use before the cut stays, one after it goes);
  `ToolUseDecisionTests` (including a recording started with `TestToolingUsed` set carries the mark
  from its start, and one started before the first use carries it from that UT), log assertions per
  site helper; a teleport into the test mode, cancelled and confirmed, leaves no mark; in-game test
  category `RaceFacts` (FLIGHT only, OV-09): file a debug-menu funds change during a recording in a
  race-armed save and read `ToolUses`; the single-player half (the same in a single-player save
  reads empty) runs on T-44's RACE-20, which runs a `RaceFacts` step in a single-player save.
- **Registers:** a new in-game category (regenerate the lane catalog,
  `python harness/tools/lane_catalog.py`), hosted by T-35's FLIGHT host lane RACE-10
  (OV-09) in a race save and by T-44's RACE-20 in a single-player save; RACE-20 (#3448) is
  committed before this task, so this pull request adds its `RaceFacts` step (or re-pins it
  if R3E-13 added it first); once a host's spec is committed, each later test in it re-pins
  that spec's `total=` (RACE-10's and RACE-20's both) in the same pull request
  (`CommittedBatchTallySourceSyncTests`); the `TestToolingUsed` field entry in
  `scripts/session-reset-allowlist.txt` and `lifetimes.toml`; log tags.
- **Size:** M. **Depends on:** R3E-06, R3E-07. **PC:** yes (the in-game test).
- **Risk:** medium; VERIFY with S9 that no non-cheat stock path calls `PostOrbitSet` on the
  timeline.
- **As built** (in review; todo id `MP-TOOL-CAPTURE`). VERIFY is answered: in KSP 1.12.5
  (decompiled) `FlightGlobals.PostOrbitSet` is called by `SetShipOrbit`, `SetShipOrbitRendezvous`
  and `SetVesselPosition` only, and those by the debug screens, the debug console and the legacy
  debug toolbar only. Where the code leaves the text above, and what the next tasks need:
  - **A flight carries the test-tools mark only while a tool is live** (design 7.12: a flight
    recorded with none running carries nothing, even in a save whose `testTooling` is set). So the
    start of a recording reads `FactCapture.LiveTestTooling()`, not `TestToolingUsed`. For a harness
    flight the two are the same, since the seam is live from boot to quit.
  - **What is live belongs to the process, the mark to the save.** The seam's arming and the running
    batch survive every load; `ArmForLoadedSave` marks the save with them. So a seam armed before
    any save is loaded marks a race save in both module orders. A batch is asked whether it still
    runs, since one whose host scene is unloaded never reaches its end.
  - `TestToolingUsed` is cleared by the save-scoped reset, not by a disarm, so it outlives a stretch
    with Parsek off in the same save.
  - The runner marks in `RunBatch`, which every entry point goes through, the single test included.
    The autorun hook starts its batch there too and gives the detail `autorun`.
  - `NoteToolUse` writes straight onto the active tree recording, not into a recorder buffer, so
    every stop, split and save carries it. A teleport of a vessel the recorder does not record marks
    nothing.
  - Three carries were missing. `TreeCommitService.HasRecordingPayloadDifference` compares the uses,
    else a recommit that differs only in a mark kept the old copy; the repair of a recording whose
    sidecar failed to load adds the loaded marks to the committed ones instead of dropping them; and
    the two trims. The merge, the split and the Re-Fly HEAD / TIP already kept them (R3E-07).
  - For R3E-09: a use inside a boring tail goes with the tail, as asked above. A stock switch is read
    again at the start of the next recording, so it is marked again; a cheated currency change in the
    tail is left to its ledger row, that is to the save mark. The debug menu's contract completion and
    Create kerbal rows carry the reason `Cheating` too but mark no flight here: they are debug actions.
  - For R3E-13 and R3E-15: `RaceFacts` has two cells (four since R3E-13, six since R3E-09). RACE-20 runs both (sandbox: the funds cell
    skips), pinned `total=2` (6 since R3E-09); RACE-10 is not committed yet. R3E-15 persists `TestToolingUsed`, which
    needs a way to set it from the save that holds in both module orders.

### R3E-09 Stock cheat switches and debug actions (A3)

S9 flew on 2026-12-23 (`r0-spikes.md`, "As flown"); this text is written to its answers.

- **Change:** `FlightRecorder.CheatOptions.cs`: reads the stock `CheatOptions` switches of the table
  below at record start and once per second of real time while recording; notes the first "on" of each
  as `CheatOption` with the field name as detail. A tool marks everything its flight reaches after it
  was first used, also after it is switched off (owner, 2026-11-15), so only the first "on" is kept and
  a later "off" is not recorded. The debug actions become `DebugAction` sites, each a hook on the
  CONTROL's own handler, by the table.
  - **Key on the debug button, never on what it calls or on an event** (S9). The Mission Builder calls
    `ResearchAndDevelopment.CheatTechnology` too; Max Tech and Max XP fire no event of their own; the
    debug menu's contract accept and complete fire the normal ones.
  - **The tools and the rule of each.** Page classes are those of stock's debug toolbar. "Mark" is a
    `DebugAction` on the recording that runs, with the detail given.

    | Tool | Entry point | Rule |
    | --- | --- | --- |
    | Infinite propellant and electricity, no crash damage, unbreakable joints, ignore max temperature, ignore EVA construction mass, ignore kerbal inventory, middle click set position | the `CheatOptions` field, in the look once a second | `CheatOption`, detail = the field |
    | Ignore agency mindset (Difficulty page) | `CheatOptions.IgnoreAgencyMindsetOnContracts`, the same look; the page has no entry point | `CheatOption`, detail = the field |
    | Part clipping, non-strict attachment, biomes visible | - | no mark (design 7.12) |
    | Pause on unpack | - | no mark: it only pauses the game (the lead, 2026-12-23) |
    | Difficulty page: stock vessels, crews respawn, revert to launch, revert to editor, quicksave, quickload | the six game parameters, in the same look; no entry point | mark `difficulty-<setting>`, see below |
    | Object thrower | `CheatsObjectThrower.OnArmedToggle` | mark `object-thrower` when armed, and from the start of a recording that starts while it is armed; the throw itself is not seen |
    | Heat generation (a tool: the lead, 2026-12-23) | `ScreenResources.OnHeatGenerationToggle` | mark `heat-generation` when a press switches it off, and from the start of a recording that starts while a press left it off |
    | Hack gravity: switch, slider, reset | `HackGravity.OnToggleChanged`, `OnSliderChanged`, `OnResetClick` | no mark: Parsek refuses the first two (R3E-08) |
    | Set orbit, set position, rendezvous, console `rendezvous` | `SetOrbit.OnSetOrbitClick`, `SetPosition.OnSetPositionClick`, `SetOrbit.OnRendezvousClick`, `ConsoleCommands.OnRendezvousCommand` | no mark: they lead into the teleport test mode. A teleport no button started passes `FlightGlobals.PostOrbitSet` once: R3E-08's `CheatTeleport` |
    | Repair | `CheatsCareer.FixRepairableParts` | mark `repair` |
    | Funds, science, reputation: 12 buttons, console `funds`, `science`, `reputation` | none needed: the ledger row with the reason `Cheating` | R3E-08's `CheatCurrency`; the save mark comes from the row |
    | Max Tech | `CheatsCareer.OnMaxTechClick` | mark `max-tech`; outside a recording a save mark |
    | Max Facilities, Max XP | `CheatsCareer.OnMaxFacilityClick`, `OnMaxXPClick` | mark `max-facilities`, `max-xp`; outside a recording a save mark (see below) |
    | Max Progression, right and left click | `MaxProgression.OnPointerClick`, then `ProgressNode.CheatComplete` per milestone | the debug-completion fact; mark `max-progression`; outside a recording a save mark |
    | Console `b4d455` | `ConsoleCommands.OnBadassCommand` | all of it in one command: the currency rows, technology, facilities, experience and four milestones; one mark `console-b4d455` |
    | Contracts: accept, complete, cancel, decline, remove | `ScreenContractExistingItem.OnLeftButtonClicked` (accept or complete, by the row's state), `OnRightButtonClicked` (the other three) | mark `contract-<what>`; what it pays is a ledger row with the reason `Cheating` |
    | Contracts: generate; reset weights, regenerate, clear current, clear finished | `ScreenContractNewItem.GenerateContract`; the four handlers of `ScreenContractTools` | mark `contract-<what>` |
    | Create kerbal | `ScreenKerbalCreate.OnSubmitClicked` | mark `create-kerbal` |
    | Physics page | `ScreenPhysics.OnLoadClicked`; the sliders by value | mark `physics-load`; the 43 numbers of `RaceWorldValues.Settings` are read again at the start and the end of a recording. Save only writes a file: no mark |
    | Comets: ten spawn buttons, kill | the handlers of `CheatsComets` (`OnRandomClick` and the like, `OnKillClick`) | mark `comet-<what>`, NOT MEASURED, see below |

  - **Comet tools.** S9's copy had no comet page, so no press was seen; its hooks did fit the handlers.
    They get the same rule and the same hooks on the decompile's word. Their in-game cell skips, with that
    reason, where the page is missing. Until one has been pressed in a game they count as not proven,
    not as out of reach.
  - **The Difficulty page is seen only once a second, and that counts as observed** (the lead,
    2026-12-23). Five of its six game parameters (all but quicksave) are also in stock's own settings
    window (decompiled, `DifficultyOptionsMenu`), where a player may change them freely: that is a
    difficulty difference (7.12), no tool. So a change is a mark only when it happens while that window is
    closed: take the values again at `GameEvents.OnDifficultySettingsShown` and
    `OnDifficultySettingsDismiss` (`ParsekRaceBoot` listens to both).
  - **Labels:** stock books a transmission at full value as `VesselRecovery`, so no rule here may tell a
    transmission from a recovery by the reason of its science row.
  - The switches are plain static fields that no load resets (decompiled, KSP 1.12.5: every
    writer of `CheatOptions` is a toggle of the debug menu), so a switch turned on inside the
    teleport test mode would still be on after the return and mark an honest flight. The task
    remembers the values when the test mode is entered (`CheatTeleportTestMode`) and puts them
    back when the timeline returns in the same game process, beside
    `GravityHackDetector.RestoreActiveHack` in `ParsekScenario.OffTimeline.cs`, with one Info
    line when a value changed. A switch used on the timeline still marks from its date.
  - The save-level debug-completion fact (OV-34; owner decision D3, design 13.A: a debug
    tool means no score). The hook is `ProgressNode.CheatComplete`: S9 saw every completion made
    outside a flight there, from Max Progression (either click) and from the console's `b4d455`, and
    nothing in ordinary play. In or out of a flight, `FactCapture.NoteDebugCompletion(milestoneId, ut,
    action)` records `{ milestoneId, ut }` while armed; the action is the button or command that is
    running. Two rules:
    - Only a node that was not complete yet: stock calls `CheatComplete` for a finished one too and
      returns (decompiled), and that one may have been reached honestly.
    - Not by the events: a right click and `b4d455` fire no `OnProgressAchieved`, a left click fires
      thousands.

    The id is the ledger's (`GameStateRecorder.QualifyMilestoneId`). One Info line per press with the
    action, the count and the first ids, not one per milestone: a left click completes 392. The list is
    persisted in R3E-15's race facts child (R1-03's
    `IRaceScenarioChild` hook). The standing carries it (A4): wire form `DISCLOSURE` rows
    `DEBUG_COMPLETION { id ut }` (the milestone id and its UT), written by
    `RaceExportSource.Disclosure.cs` and read by the codec into the codec member
    `Standing.DebugCompletions` (a list of `{ MilestoneId, UT }`, R4's input shape). R6-01
    drops the milestone rows that match one by id and UT from the board and gives the player
    the mark `DebugCompleted`. No completion is out of reach. Every member here is reached from a
    capture site or the export (A1).
  - The save marks (design 7.12, owner, 2026-11-15). Each debug action that adds science, funds or
    reputation or unlocks technology, used while no
    flight is being recorded (Space Center, Tracking Station, editor), calls
    `FactCapture.NoteSaveMark(kind, detail, ut)` with kind `debug-progression` and the
    action as detail; one Info line each. The list is kept in the same race facts child and
    written as `DISCLOSURE` rows `SAVE_MARK { kind detail ut }`, read into the codec member
    `Standing.SaveMarks` (a list of `{ Kind, Detail, UT }`). For funds, science and reputation
    the mark is not kept in a list at all: it is derived at export from the effective ledger
    rows filed with the reason `Cheating` (their UT is the mark's UT), so the cheat and its
    mark cannot part. Example: cheat on day 10, rewind to day 5: a first on day 6 scores; from
    day 10 the money is back, and so is the mark. The kept list holds only what has no such row
    (technology unlocked, progress completed). R3E-25 adds the second kind,
    `research-under-other-tree`. A use during a recording stays a `DebugAction` tool use on
    that recording (R3E-08's sites). Max Facilities and Max XP are pressed in the Space Center, where no
    flight runs, so each marks the save there (the lead, 2026-12-23), since a debug tool means no
    score (D3).
- **Proof:** a pure `CheatOptionsWatch.Diff(previous, current)` test; codec round trip of
  `DEBUG_COMPLETION` and `SAVE_MARK` rows into `Standing.DebugCompletions` and
  `Standing.SaveMarks`; a debug action outside a recording writes a save mark and one inside writes
  a tool use; the technology unlocked without the button (the Mission Builder's way) writes nothing; a
  difficulty setting changed in stock's window marks nothing, one changed while it is closed does; a
  milestone already complete adds no fact; the list survives a save and a load through the race facts
  child; a cheat row before
  and after a rewind gives the mark with the row's UT, and a save loaded from before the cheat has
  neither; the switch values of before the test mode are back after the return; a disarmed save
  records none; in-game test in `RaceFacts` that switches one option on during a recording, and one
  that completes milestones with a RIGHT click on Max Progression and reads the fact. A lane may
  left-click it only after a flight shows that it is fast in that save: its 392 milestones once made
  Parsek queue 1176 full recalculations of 4 to 5 s each (S9). Since #3569 one burst shares its
  recalculations (`CHEAT-4`, 2026-12-23: 392 milestones, two walks, 80 ms at most).
- **As built** (merged #3609; todo id `MP-DEBUG-TOOLS`). `Patches/DebugActionPatches.cs` (the
  hooks), `Recording/DebugActions.cs` (what a press marks), `Recording/CheatOptionsWatch.cs` with
  `FlightRecorder.CheatOptions.cs` (the look once a second), `Recording/CheatSwitchMemory.cs` (the switches around
  the test mode), `RaceExport/RaceExportSource.Disclosure.cs` (what is shared). Where the text above is wrong or silent:
  - The looks: at a recording's start, once a second of real time (a switch pressed in a paused game counts), before
    stock's settings window opens, and at both ends of a recording (the stop and the vessel switch), so what was
    switched on after the last look is not lost. The recorder listens to the settings window through `ParsekFlight`,
    not `ParsekRaceBoot`: only a recorded flight is marked by it.
  - The Physics page's sliders are read in the same look, not only at the start and the end. When one of the 43
    settings moved, the whole comparison with the race content table runs again, and a difference is R3E-25's
    `ContentDiffers` `physics` from that date. Only a race with a content table asks.
  - A press is a bracket around the button's handler (`DebugActions.Enter` / `Exit`): the outermost one names what
    happens inside, also when stock throws. A press that did nothing marks nothing: Max Tech without a tech tree,
    or a contract row whose state did not change because Parsek refused it.
  - The object thrower's and the heat switch's presses are followed in every save, because KSP keeps both until it is
    closed, also into a race, and at the main menu, where there is no clock: a press there has no date and no mark. The
    return from the test mode puts the heat back; a thrower that practice armed stays
    armed in KSP, so it goes on marking until it is disarmed.
  - The switches are kept around the test mode only in a race save. KSP's own menu goes on showing the box of a
    switch that was put back as ticked until its page is built again.
  - A completion made while no flight is recorded has the date of its ledger row, which is later than the clock for
    some seconds after a rewind to a launch (`LedgerHeldWindow`): the board finds the milestone by that date.
  - Outside a recording only the five that add technology, facilities, experience or progress mark the save. Every
    other press writes one Verbose line.
  - The marks from the ledger are one per currency at its first cheated row (`funds`, `science`, `reputation`), and
    `contract` for what a contract completed by the debug menu paid. The wage row of a kerbal made by the debug menu
    is none.
  - `SyncInputs.SaveMarks` is gone: marks and completions are part of `PublicState`, read when the flights are, and the
    export's change token counts the kept ones, so a press in the Space Center is shared without a flight.
  - At most 2000 completions are kept in a save (`FactCapture.MaxDebugCompletions`), each milestone and date once.
    Past that a Warn says so and the mark of the press still stands.
  - R6-01's drop and R6-05's note are built with it: see their "As built" in `r4-r6-board-and-rules.md`.
  - Cells: `DebugActionTests`, `DebugCompletionTests`, more in `FactCaptureTests`, `RaceExportSourceTests` and the
    standing's codec tests. `RaceFacts` has two more (`ACheatSwitchMarksARaceFlightOnly`,
    `MaxProgressionMarksARaceFlightOnly`): the single-player half is green on RACE-20 (`2026-12-24_0143`), the race half on RACE-10 (`2026-12-24_0236`). No
    in-game cell presses a comet button: no copy we have shows the page, so the comet tools stay not proven.
- **Registers:** log tags. The design's 7.12 already has the out-of-reach list (S9's report).
- **Size:** S-M. **Depends on:** R3E-08, R3E-15 (S9 is done). **PC:** yes. **Risk:** low.

### R3E-10 Tools in the standing

- **Change:** `RaceExportSource.Tools.cs` copies `ToolUses` into
  `PublicRecording.Tools`; the codec writes `REC { ... TOOL { kind detail ut } }`, the one
  wire form of tool data (OV-32: no `toolsFromUT` key); the digest includes them;
  `FactCapture.TestToolingUsed` goes to the disclosure block (R3E-15). Specified here,
  landing with R6-01 as an edit to the standing codec's file (its first caller, second-pass
  A1): the codec's derived view per recording for R4, `ToolsFromUT` = the least `ut` of its
  `TOOL` children (NaN when none) and `ToolIds` = their kinds, sorted (E.1.11). The `TOOL`
  read and write branches are live here (reached from the scan and the export). R3E-25 adds
  one rule here: a `ContentDiffers` use with a `part:` detail is not written as a `TOOL`
  child (it becomes an `UNCOUNTED` child); one with the detail `tree` is.
- **Proof:** export test with a builder recording carrying two uses; codec round trip. The
  view's tests (two uses, none) land with R6-01.
- **Registers:** none. **Size:** S. **Depends on:** R3E-04, R3E-07. **PC:** no.
- **Risk:** low.

- **As built** (2026-12-23, with R6-01 on branch `mp/r6-01-tool-marks`): `RaceExportSource` copies the
  uses into `PublicRecording.Tools` itself, no file of its own. The kind travels as the `ToolKind`
  member's name, one this build does not know as its number. A use noted on a flight whose files did
  not change is a change of its own, with the time it was first seen. The derived view is
  `FlightTools` (R6-01) over the rows; the codec stays as it was. `TestToolingUsed` goes out with
  R3E-15, the `ContentDiffers` rule with R3E-25.

### R3E-11 Milestone reach rows (A1) and the MILESTONES block

- **Change:**
  - `CommittedMilestoneReach.CollectReachRows(IReadOnlyList<GameAction> els)`: every
    once-ever row, effective or not, as `MilestoneReachRow { MilestoneId, UT, RecordingId,
    LedgerIndex }`, ordered by id, then UT, then ledger order; one Verbose summary.
  - `RaceExportSource.Milestones.cs`: reads `EffectiveState.ComputeELS()`, maps to the
    neutral `RaceCore` row `{ id, ut, recordingId, treeId }`; a row tagged to a recording that
    is not in ERS is dropped and counted (section 9).
  - `RaceCore/MilestoneTable.cs`, owned in full by this task (OV-29; R4-03 builds no copy):
    `Build(rows, recordings, ownKeptStandings, newSeq)` over the four-field reach rows: one entry
    per (id, ut); two rows of one (id, ut) tagged to different recordings keep the lowest recording
    id (R4's rule, the tie-break here); an untagged row takes the ERS recording whose range covers
    its UT (earliest start, then id), else stays empty (unverified, edge case 12); a row taken over
    from a time without Parsek (`GameAction.IsGapTakeoverRow`) never gets a recording id, also when
    a recording covers its UT: unverified, 0 points (design 7.8). `since` = the lowest `since` any
    kept own standing gives for the same (id, exact ut, recording id), else `newSeq` (full review
    F3): looking one standing back would date a first as new after the player loaded yesterday's
    save and came back, and under "no retakes" that loses it for good. `Build` takes the kept own
    standings of R3E-01's scan, which R3E-29 puts back when the local folder was lost. Every
    once-ever stock milestone id is exported, so a ladder retune needs no new export; the ladder
    filter is R4-03's, applied when the board is built (`RaceLadder.MemberOf`, R4-04).
  - Codec: `MILESTONES { M { id ut recordingId since } }`.
- **Proof:** `CommittedMilestoneReachCollectTests` (rewind plus earlier re-earn gives two rows and
  the later one is listed though not effective; repeatable records excluded; a tombstoned row is
  absent through ELS; a gap-takeover row stays unverified); `MilestoneTableTests` (since carried; a
  date that left for two standings and came back keeps its first `since`; the same date from
  another recording does not; a new date gets the new seq, covering resolution, unverified, the
  lowest-recording-id tie-break, a milestone on no ladder still exported); export test; T-52's
  real-ledger cells (the career campaign's flown ledgers through this table, T-16 and R4-04) prove
  it on real milestone rows, not only synthetic ones.
- **Registers:** none beyond log tags.
- **Size:** M. **Depends on:** R3E-04 (no R4 task). **PC:** no. **Risk:** low.
- **As built** (branch `mp/r3e-11-milestones`; todo id `MP-MILESTONE-DATES`):
  - **No collector of its own.** `CommittedMilestoneReach.CollectRowsAtOrBefore` with no clock bound and
    `IsOnceEverMilestoneRow` gives the rows already, so there is no `CollectReachRows` and no
    `MilestoneReachRow`. The source hands every row to `PublicState.Milestones` as `PublicMilestone { id,
    ut, recordingId, neverShown }`; no tree id, the state's own recordings say it.
  - **`MilestoneTable.Build(state, firstShared, nextSeq)` does all the dropping**, because "not among the
    shared flights" is one rule for a superseded flight and for one whose mission waits. An untagged row
    is looked up over the waiting flights too, and then waits with them instead of turning up unverified.
  - **A discarded flight's milestone names no flight either** (the review's find): the discard clears the
    row's recording id and keeps the row, because KSP paid it. `GameAction.FlightGone` (key `flightGone`)
    marks such a row, also of a retired Re-Fly attempt, while `FactCapture` is armed; the table treats it
    like a takeover row.
  - **Which flight an untagged date takes:** the one it was first shared with, then one that covers it
    before one that ends within a second of it, then a shared one before one that waits, then the
    earliest start, then the id. The first rule is
    new: without it a flight flown later that also covers the date would make the date a new one.
  - **`since` is not in the digest.** It follows from the standings before, not from the state, so a
    player whose own mirror was lost does not share an unchanged state again because of it.
    `OwnMirrorState.FirstShared` holds the lowest number of every date over all kept own standings;
    `OwnMirrorState.Add` is the one place that takes a standing in.
  - **The stamp:** a date of a flight that is new, other or gone, or whose mission waits, is no change of
    its own, so files that took a minute do not make it late; any other date that differs is.
  - An id that no race file can hold (a planet pack's own) is left out, or it would keep the whole
    standing from being shared. The reader refuses a `since` above the standing's own number and a date
    that is there twice.
  - One date in two flights keeps the one shared first, then the lowest recording id.

### R3E-12 The vessel-ended ledger row type (A2 data)

- **Change:** `GameActionType.VesselEnded` at the next free id when this task lands (expected
  today: 45, after `MilestoneRecordReached = 44`; README rules 5 and 10: if main takes the id
  first, the branch renumbers at the next merge of main, and test saves made on the branch
  with the old id are thrown away), with a doc block like `VesselRecovered`'s;
  fields: `RecordingId`, the vessel name (`EndedVesselName`, key `vesselName`),
  `EndCause` (`VesselEndCause { Unknown = 0, Destroyed = 1, Deleted = 2 }`, key `endCause`;
  `Unknown` is the unset default a missing or undefined value reads as).
  Serializer and deserializer next to `VesselRecovered`'s (`GameAction.cs:1375`, `:1559`).
  Every switch that names `VesselRecovered` handles it in the same group: no pool moves
  (`LedgerLoadMigration`, `KscActionExpectationClassifier`), `NoEffect` identity
  (`LedgerEventIdentityRegistry`), display text "Vessel lost: <name>" (`GameActionDisplay`),
  dedup key per owner recording (`LedgerOrchestrator.CommitRows`), tombstone eligible
  (`TombstoneEligibility`), the non-blocking list in `SupersedeCommit.cs:2218`. It is NOT
  spawn evidence (`TimelineBuilder.cs:1219`) and NOT read by `RecoveredRecordingEvidence`,
  so spawns, crew and every single-player decision stay as they are. It draws no timeline row
  (`TimelineBuilder.CollectGameActionEntries` skips it by type, with its own Verbose count,
  and `TimelineEntryDisplay.MapGameActionType` maps it, and `VesselRecovered`, which had no
  arm, to `LegacyEvent` so the unknown-type Warn never fires). Defaults it inherits, as `VesselRecovered` does: not a loss row
  (`SupersedeCommit.IsLossRow`), so a retire set holding it seals a Re-Fly slot, and the
  auto-seal preview names it `ChangedCareer` (`ReFlyAutoSealPreview.CollectSealingRowReasons`);
  every pool helper (`AffectsFunds` / `AffectsScience` / `AffectsReputation`, earning /
  spending type, `CommittedFutureIndex.TryClassify`) answers no. Landed at id 45. This task adds an
  enum member, fields and cases inside methods that are already live; the row builder
  (beside `Recovery.cs:415`'s) lands with R3E-13, its first caller (A1).
- **Proof:** a test enumerating every `GameActionType` member through each switch helper
  (if the registry's own completeness test exists it reds until done); serialization round
  trip; a supersede over a recording with such a row is not strict-blocked; ELS keeps it;
  tombstone eligibility.
- **Registers:** `docs/dev/design-save-format-policy.md` needs no bump (additive enum member,
  the accepted one-way downgrade of `GameAction.cs:160-183`); post-change checklist
  (ledger generator can build the row); `harness/lib/ledgeraudit.py` `GAME_ACTION_TYPES`
  gains the same id (expected today `45: "VesselEnded"`;
  `test_ledgeraudit.test_game_action_types_and_seeds` compares it with the C# enum).
- **Size:** M. **Depends on:** none. **PC:** no.
- **Risk:** medium; a missed switch falls into a default that may block or misclassify.

### R3E-13 Record a vessel's end outside a recording (A2 capture)

- **Change:**
  - `GameActions/LedgerOrchestrator.VesselEnded.cs`: `OnRealVesselEnded(ut, pid, guid, name,
    cause)` mirrors `OnRealVesselRecovered`: no-op unless `FactCapture.Armed`; skips
    programmatic events, pid 0, an active Re-Fly, `RewindContext.IsRewinding`, ghost map
    vessels; owners through `SelectOwnerRecordings`; skips an owner that has a recovery row
    at the same UT (`HasRecoveryRow`), because terminate follows recover; deduplicated.
  - Deleted: nothing to do. Main files `GameActionType.VesselTerminated` (42) for the Tracking
    Station's delete in every save (`LedgerOrchestrator.OnRealVesselTerminated`, called from
    `ParsekScenario.OnVesselTerminated`), so this task records only destroyed vessels;
    `VesselEndCause.Deleted` stays unwritten.
  - Already on main (2026-12-23, #3513): `GameActionType.VesselDestroyed` (47) is filed in every
    save when a flight destroys a ship another committed recording left in the world. Its
    `RecordingId` is the flight that did it; the lost ship is `LostRecordingId`. The facts read
    that row too, and this task writes no `VesselEnded` row for a loss that already has one, so
    what is left here is a loss main does not file.
  - Destroyed: `Patches/VesselEndCapturePatch.cs`, a Prefix on stock `Vessel.Die()` (the
    path that fires `onVesselDestroy` synchronously, `GhostMapPresence.cs:203`), because the
    destroy event also fires on scene unload and quit
    (`Patches/GhostTrackingStationPatch.cs:225`). It skips a vessel the active or a
    background recorder records (the recorder's own end handling, `FlightRecorder.cs:1899`).
    VERIFY by decompile that `Die` is the path for a loaded crash and for an unloaded
    vessel removed by the game, and that a Tracking Station delete does not also reach it (the
    vessel would get two rows).
- **Proof:** pure `VesselEndCaptureDecision` tests and log assertions; in-game tests, one
  scene per category (OV-09): `RaceFactsTrackingStation` (TRACKSTATION, hosted by T-36's
  RACE-11): terminate a spawned committed vessel -> main's `VesselTerminated` row and no
  `VesselEnded` row; `RaceFacts` (FLIGHT, RACE-10):
  leave and re-enter flight -> zero rows; crash an unrecorded spawned vessel -> one row;
  a single-player save -> zero rows in all three (those single-player halves run on T-44's
  RACE-20, which runs a `RaceFacts` step in FLIGHT and a `RaceFactsTrackingStation` step in
  TRACKSTATION in a single-player save).
- **Registers:** the lane catalog for the new `RaceFactsTrackingStation` category
  (`python harness/tools/lane_catalog.py`); on T-44's RACE-20 (#3448, committed before
  this task) a `RaceFactsTrackingStation` step added and the `RaceFacts` step added or re-pinned
  (R3E-08 lands in the same wave); RACE-10 and RACE-11 pin both from their own first flights
  (wave 3); `StartupNotices.cs` patch list; `ParsekHarmony`
  patch registration;
  `docs/dev/todo-and-known-bugs.md` entry for any destruction path the VERIFY finds
  unobservable.
- **Size:** M. **Depends on:** R3E-06, R3E-12. **PC:** yes.
- **Risk:** high; a false row on scene unload would end a rival's leftover early.
- **As built** (in review; todo id `MP-VESSEL-END`). VERIFY is answered from decompiled KSP 1.12.5:
  - **`Vessel.Die` is the path of a loss, loaded or not, and of nothing that only unloads.** Callers
    that are a loss: `Part.Die` of the vessel's root part (a crash, overheating, pressure, g-force,
    `CollisionEnhancer`, `PartBuoyancy`; the surviving children are decoupled first and become new
    vessels with new ids) and `Vessel.CheckKill` (from `VesselPrecalculate.MainPhysics`: on rails and
    not landed in more than 1 kPa outside the active vessel's pack range, or unloaded below the
    terrain), in any scene. `CheckKill` waits for `FlightGlobals.ready`.
  - Callers that are none, told apart by the vessel's type: `KerbalEVA.proceedAndBoard` (EVA),
    `FlagSite.PickUp` (flag), `EVAConstructionModeEditor.PickupPart` (a dropped part, or debris),
    `ModuleGroundPart.OnRetractCompleted` (a deployed part), `ScenarioDiscoverableObjects`
    `.ExpireDiscoveredObjects` and `CheatsComets.OnKillClick` (asteroids and comets).
  - The rest take a vessel out for good and count as its end: `FinePrint`
    `SystemUtilities.ExpungeVessel` (a kerbal the game drops, with his vessel) and Making History's
    `RecoverAsset.Cleanup` and mission fire.
  - Never through `Die`: a scene unload, a quit, a revert and every load (`Vessel.OnDestroy`, which is
    where `onVesselDestroy` fires), `Vessel.Unload` (range, warp), a docking, a claw and a seat
    (`Part.Couple` destroys the `Vessel` component), a recovery (`SpaceTracking.OnRecoverConfirm`,
    `ShipConstruction.RecoverVesselFromFlight`, `VesselRetrieval.recoverVessel`,
    `ProtoVessel.Clean`) and the Tracking Station's delete (`SpaceTracking.OnVesselDeleteConfirm`:
    `onVesselTerminated`, then `DestroyImmediate`). So a delete and a recovery cannot give two rows.
    The delete does not follow a recover either; the text above is older than that reading.
  - **Not observable:** a vessel stock drops for a broken orbit (`OrbitDriver.updateFromParameters`),
    and debris left out of a save by the persistent debris limit (`FlightState`).
  Where the code leaves the text above, and what the next tasks need:
  - The rules and the choice of the owners are `VesselEndCapture.OnVesselEnded` and
    `VesselEndCaptureDecision`; the ledger has only the row writer
    (`LedgerOrchestrator.AddVesselEndedRow`). With the choice inside `LedgerOrchestrator` the rule
    type joins the main dependency knot and raises the semantic residue, which may only fall.
  - The patch reads the facts in a Prefix and writes in a Postfix, only when the vessel is dead then.
    Before the body the recorders still hold the vessel; after it a mod that recovers a vessel inside
    `Die` (StageRecovery) has written its recovery row, and that row wins (within 1 s).
  - **Main's row comes first.** Main files the loss of a committed ship itself since #3513
    (`VesselDestroyed`, its `LostRecordingId` names the ship; with a flight running, an event the
    flight's commit turns into the row). Main's handler runs inside `Die`, so the Postfix sees both and
    writes no second row (`already-ended`, `the-running-flight-files-it`). While a piece with crew or a
    command part stands, main calls the ship damaged, and so does this task (`a-piece-stands`). What is
    left for `VesselEnded` is a ship that is lost right after Parsek put it back and is not put back
    again.
  - **A loss Parsek makes good is no end.** After a rewind to before a flight Parsek spawns its vessel
    again when it is lost, up to three times (`ParsekPlaybackPolicy.RunSpawnDeathChecks`), so only
    the loss that is not made good gets the row. In plain forward play, and for a vessel in orbit,
    that is the first one. The cell above "crash an unrecorded spawned vessel -> one row" holds with
    that limit.
  - Two more refusals: a committed flight still ahead (after a rewind) covers the vessel, so its
    leftover ends where that flight begins; another vessel stands for the recording.
  - **Loads.** A revert (and a backwards flight load no stock path announced) keeps the ledger in
    memory, and its prune reaches rows with no recording only, so the row of a loss it undoes is
    taken back by its own pass, `ParsekScenario.ReconcileVesselEndsAtLoad`
    (`LoadStateCategory.VesselEndedRows`). A quickload and the pause-menu Load read the save's own
    ledger. A rewind and a Re-Fly keep the row.
  - The lines go under `[FactCapture]`, which RACE-20 forbids: `Vessel end recorded`, `Vessel end not
    recorded ... reason=`, `Vessel end taken back`.
  - Cells: `RaceFacts` has two more (stock destroys a leftover in the air; its object is destroyed as
    a scene unload does it), `RaceFactsTrackingStation` its first (stock's own delete confirm).
    RACE-20 runs both, pinned `total=4` and `total=1`. A cell cannot leave its own flight, so "leave
    and re-enter flight -> zero rows" is for RACE-10's own steps: forbid `Vessel end recorded` over
    them. RACE-10 and RACE-11 are not committed yet.
  - For R3E-14: read `VesselDestroyed` by `LostRecordingId` too, its `RecordingId` is the flight that
    destroyed the ship. Take the EARLIEST of the owner's rows. After a rewind to before the end the row stays
    (design 6.2), so the vessel stands on in the owner's own world past a date at which its leftover
    ends for the rivals. No row is ever written for an EVA kerbal, a flag or a deployed part, so the
    query must list none of them. Two ends have no row: a loss while a Re-Fly runs, though the
    Re-Fly is merged later, and that of a ship docked, outside any recording, to a vessel that is
    then lost.

### R3E-14 The stand query (A2) and the LEFTOVERS block

- **Change:**
  - `EffectiveState.StandWindows.cs` (Rewind module): pure `StandWindowQuery.Compute(ers,
    trees, elsRows, sameVesselNextLeg)` returns, per spawnable non-debris leaf
    (`RecordingTree.IsSpawnableLeaf`; leftovers are flyable vessels only, landers,
    stations, rovers and bases, and rival debris is neither shared nor shown, owner,
    2026-11-15), `{ recordingId, fromUT = EndUT, untilUT? }`, where
    `untilUT` = the earliest of: the start of the next ERS leg of the same vessel
    (`VesselIdentity.Resolve`), the first recovery row of its owner recording, the first
    `VesselTerminated` or `VesselEnded` row, and a later committed claim of the vessel
    (`GhostChainWalker.ComputeAllGhostChains`; VERIFY that this is the claim A2 means). A
    live wrapper gathers the inputs.
  - `RaceExportSource.Leftovers.cs` -> `PublicState.Leftovers`; codec
    `LEFTOVERS { L { recordingId fromUT untilUT vtype } }`, `untilUT` empty while standing.
    `vtype` (additive, OV-36) is the vessel type of the leftover's own vessel snapshot (the
    value `ResolveVesselType` reads, `GhostMapPresence.ProtoVesselLifecycle.cs:2038`), so
    R3W can draw the right map icon at scene load (r3w section 9.3); empty when unknown.
  - `RaceExportSource.Flags.cs` -> `PublicState.Flags`; additive codec block
    `FLAGS { F { recordingId site placedBy plaque flagUrl body lat lon alt rot ut pickupUT } }`
    (OV-36, E.1.1): one row per flag planted in an ERS recording, read from that recording's
    flag events (the ones `TrajectorySidecarBinary.cs:316` reads), with `pickupUT` the UT of
    a matching pick-up when the own model holds one, else empty. The fields are those of
    r3w section 9.1 and R3W-23's `RivalFlagRecord`; R3W-23 reads this block, so its
    fallback (opening each past flight's trajectory) is not needed.
  - Both writers, the `vtype` key and the `FLAGS` block, are reached from the export and
    their read branches from the codec's read, so every member here is live (A1); the
    rival-side readers are R3W-11 / R3W-18 (`vtype`) and R3W-23 (`FLAGS`).
- **Proof:** `StandWindowQueryTests` table: standing, recovered, flown again, deleted,
  destroyed, debris skipped, superseded leaf absent; export block tests (`vtype` from the
  snapshot, empty when none; a planted flag gives one `F` row, a picked-up one carries
  `pickupUT`, a flag of a superseded recording is absent).
- **Registers:** layer pins (Rewind -> Missions and Rewind -> Ghost are same-layer pairs,
  reported only).
- **Size:** M. **Depends on:** R3E-04, R3E-12. **PC:** no. **Risk:** medium.
- **As built** (branch `mp/r3e-14-leftovers`; todo id `MP-STAND-WINDOWS`):
  - **`StandWindowQuery` is a class of its own** (`Rewind/StandWindowQuery.cs`), so `EffectiveState` does
    not name it and the dependency knot does not grow. It does not use the ghost chain walker, which
    answers for the world as it is now. What ends a stand is what ends a rewind hold
    (`ReFlyInvokeHold.CollectChangeClaimsInWindow` and `CollectLossClaims`, over all time) and what ends a
    ghost's CommNet stand (`GhostCommNetMath.ResolveContinuationTakeover`), plus the recovery, deletion and
    `VesselEnded` rows of the flight itself.
  - **A flight that was flown on later is in it:** the vessel stood in between. The middle pieces of one
    flight are not, nor is a stand of less than a second.
  - `vtype` is the type the player chose for the vessel, else the snapshot's.
  - **A flag is told by its place** (`Rewind/FlagStandQuery.cs`, by `RemovedReplayFlags.Matches`, 3 m), as the player's own replay tells
    it, because the kerbal who takes it is on another flight. `pickupUT` is the earliest recorded pick-up of
    any flight in effect, else the earliest removal the save has noted. A removal during a flight that is
    not merged is not told until that flight is shared.
  - A plaque is up to 1000 characters on many lines, so the typed texts of a flag go through
    `RaceCfgText.Escape`; the reader gives them back as typed.
  - **The stamp:** as with the milestones, a row that comes with its flight is no change of its own; a
    leftover or a flag of an unchanged flight that goes is.
  - **A mission that waits:** its rows are carried unchanged (R3E-27). While a mission cannot be read at
    all, the flight that ended another one's stand may be in it, so a date a stand or a flag was shared to
    end at is kept until every mission can be read again.

### R3E-15 Disclosure facts

- **Change, first half (built 2026-12-23 with R6-05's mods and settings):** the standing's
  `DISCLOSURE` gets the loaded plugins (`MOD_LIST { MOD { id version } }`, sorted) and the save's
  difficulty settings (`DIFFICULTY`, the forty-three keys of `RaceDifficulty.Keys` in order), both
  exactly as `race.cfg` writes the creator's. There is no digest of either: the window compares the
  values, so a digest would say the same twice. `RaceInstallFacts.ReadRunning` reads them once per
  exchange session and hands them in as `SyncInputs.Game`, as the look is; `RaceExportSource` reads
  only the recorded model. A change of either is a change of its own, with the time it was first
  seen. Both nodes are optional: a standing without them says nothing. (Owner, 2026-11-15: a player
  may change their own difficulty mid-game; nothing is blocked and a mark names the changed settings,
  R6-05; apart from the progression settings, which are locked, R1-21 / design 7.12.)
- **Change, second half (built 2026-12-23, branch `mp/r3e-15b-race-facts`):** `testTooling` from
  `FactCapture.TestToolingUsed` (key `testTooling`, member `TestToolingUsed`, OV-28 / OV-32; R4 adds
  nothing to the wire). Persistence: a race facts child
  (`RACE_FACTS { testTooling }`, later R3E-09's `DEBUG_COMPLETION` rows), an `IRaceScenarioChild`
  (R1-03's child Save / Load hook, A4) registered on the race scenario node, whose `Load` restores
  `FactCapture` through a restore member added here (its first caller) and whose `Save` writes it,
  so the fact holds across scene changes; its row in `LoadReconcilePolicy` lands here (2026-12-22):
  on a plain rewind, a Re-Fly start and a Discard Re-Fly the facts are the union of memory and the
  loaded save, because the player's state of the race goes on through them; a cold load and a
  quickload take the loaded save's own copy (section 9 item 8). This is the first
  `IRaceScenarioChild` handler, so it first closes R1-03's open point: `ParsekRaceScenario.OnLoad`
  clears `held` before the handlers run, and a handler that throws would let the next save overwrite
  its child with half-loaded facts.
- **As built, second half:** the child is `RaceCore/RaceFactsNode.cs`. `FactCapture` has no restore member:
  `ParsekRaceBoot.TakeFactsOfSave(session)` notes the save's fact through `NoteTestTooling`, once as the race
  module loads and once more in the host's pass after the load, so it holds in both module orders. The union
  row covers every in-session load, the revert and the scene change too: `FactCapture` lives on through all of
  them, and only a cold load empties it (F9 is one). The unannounced backwards load, which only a harness
  reaches, is a union as well, not the save's own copy. A child whose handler throws holds the whole node
  (`Mark held verbatim: reason=child-failed`). R3E-09's rows go into the same class; the node keeps what it
  does not know. The standing gets the value as the exchange of a scene begins, like the difficulty, so tools
  that first run in a scene are shared from the next one on.
- **Proof:** first half: `RaceSyncExportTests` (both lists shared and read back, a change of either
  shared once with its own time), `StandingCodecTests` (a standing without them), `RaceDifficultyTests`
  (the keys and their order), `RaceDisclosureTests`. Second half: the facts child round trips
  through the hooks; a handler that throws in `Load` leaves the child as it was in the next save;
  `LoadReconcilePolicyTests` cover the new row (union for the three in-session
  loads, the save's own copy for the other two).
- **Registers:** `LoadReconcilePolicy` row. **Size:** S. **Depends on:** R3E-04, R3E-06,
  R1-03, R1-10. **PC:** no. **Risk:** low.

### R3E-16 The main-thread transport and the copy-out

- **Change:**
  - `RaceCore/IRaceTransport.cs` and the `Transport` slot of R3E-04's `SyncPorts` land here,
    with their first caller (A1): `RequestCopy(direction, from, to)`,
    `RequestListing(sharedRelativeDir)`, `Drain()` -> arrivals (copied: path, proof,
    length; listed: names; failed: reason). `RequestProof(sharedRelativePath)` (arrival:
    proof value) is specified here and lands with R3E-20, its first caller. Requests are
    idempotent by key; the port is what the worker (R3E-23) also implements. The streaming
    hash variants and the shared-folder layout of R3E-01 land here too.
  - The fold (OV-25; not built, see below): `IRaceTransport` replaces R1-10's `IRaceSharedFolder`. R1-10's adapter
    `RaceWorld/RaceSharedFolder.cs` and its pure `RaceFolderCheck` move onto the transport in
    this pull request, and `IRaceSharedFolder` is deleted with its last caller.
  - `RaceWorld/RaceMainThreadTransport.cs`: at most one operation per frame with a byte
    budget (256 KB chunks into `<name>.parsek-part`, then rename; streaming SHA-256), retry
    with backoff across frames (three tries at about 0.2 s, 1 s, 5 s) on `IOException`, then
    the request fails until the next tick. It never runs inside `OnGUI`.
  - Order of the reads (2026-12-22): files that are already on the PC first, newest standing
    first, then the online-only ones.
  - Two speeds (2026-12-22, second review: at one file per poll the first sync of a long race takes
    hours). While requests for files that are on this PC or need no download are waiting, the
    transport goes on EVERY frame and starts no further operation in a frame once 8 ms of it are
    spent (default number, R6-10), so a catch-up of some thousands of files is minutes of a
    running game, not a stall and not hours of polls. The 60 s poll only asks for new listings.
    Online-only files keep the poll budget of (1) below, because each open may block.
  - Sync program guards on the main thread (S8 runs last, so these are built before any
    measurement; section 8 names the three risks). (1) A time budget per poll for the files that
    may block: the transport times every such operation and starts no further one in a poll once
    50 ms of real time are spent (default number; R6-10 tunes it after S8); what is left waits for
    the next poll. (2) Online-only files are asked for first and opened last: before it
    opens a shared file, the transport reads the file's attributes; a file marked offline or
    recall-on-open / recall-on-access (Windows `FILE_ATTRIBUTE_OFFLINE` 0x1000,
    `RECALL_ON_OPEN` 0x40000, `RECALL_ON_DATA_ACCESS` 0x400000, the on-demand placeholder
    marks S8a reads) is a placeholder. When a listing shows any, the transport sets the
    "always keep on this device" mark (`FILE_ATTRIBUTE_PINNED` 0x80000) on the race folder and
    on those files, once per session, with one Info line, and looks again at the next poll: a
    sync program that obeys the mark downloads them in its own process, without a stall. A
    file that is still a placeholder after 3 polls is opened, which makes the sync client
    download it; how many are opened in one poll is limited by the time budget of (1) alone,
    not by a count (one per poll would take 16 minutes for one mission of 7 recordings and
    days for a late joiner). All of it only at an import tick, which is always outside flight
    (the import never runs in flight, R3E-17; design 15.9); each open is logged with its path
    and how long it took (Info), and the file is copied into the local race directory. (3) An operation
    that took over 250 ms is logged with its path and that file is skipped on the next poll
    once. A budget can stop the transport from starting the next read; it cannot bound one
    open the operating system blocks (design 15.9). The stall of a placeholder open,
    and of a blocking open whose attributes did not warn, is the accepted risk
    until S8 measures it and the owner decides on the worker (R3E-23, question Q-18).
  - `RaceSync.CopyOut.cs`: seq = max(shared listing, own mirror) + 1 (6.3); every own
    standing not yet copied out goes oldest first, each after every payload file it names is
    confirmed in the shared folder; `copiedOut` marked in the own index. While the transport
    is the main-thread one, an export in FLIGHT writes the own mirror only and the copy-out
    waits for the next tick outside flight (section 9).
  - `SyncResult.Status` { offline, waiting <why>, exporting n, receiving n of m, up to date }.
    `waiting` is an export that is held, so a held one never reads "up to date": "waiting: Re-Fly in
    progress", "waiting: a flight is not merged yet", "waiting for the next save" (a recording not
    flushed), and R3E-17's held withdrawal, "waiting: this is an older save". `m` is every file
    the applied standings and their tree files name, `n` the ones proven here, so a long first
    sync shows how far it is (R4-09 draws it, R1-18 repeats it in Settings). One rate-limited Warn
    per failure kind.
- **Proof:** the test project gains `FakeRaceTransport`, a thin `IRaceTransport` over T-02's
  `FakeSyncedStore` (completes at once, on demand, or fails; OV-17). `RaceSyncCopyOutTests`
  with it, R1-08's in-memory folder and T-02's `FakeClock` (offline then back: oldest
  first, payload before standing; partial arrival; a higher seq in the shared folder);
  `RaceMainThreadTransportTests` on temp dirs (a destination held open with `FileShare.None`
  retries, then succeeds after release; 6000 small local files with a fake frame clock: all
  arrive without one poll passing, no frame starts work after its 8 ms, and the status counts
  up to `6000 of 6000`; with an injected slow file layer, no online-only file is opened after the
  poll budget is spent; a placeholder that a fake sync program downloads
  once it is pinned arrives without being opened; one that ignores the pin is opened at the
  fourth import poll with its open time logged; several are opened in one poll while the
  budget lasts; the pin is set once per session; files already on the PC are read first; and
  an operation over 250 ms is skipped once); R1-10's
  `RaceFolderCheckTests` pass over the transport.
- **Registers:** none beyond log tags.
- **Size:** M. **Depends on:** R3E-04, R1-08 (`sharedFolderPath`, the in-memory folder),
  R1-10 (`IRaceSharedFolder` and its adapter), T-02. **PC:** no. It proceeds without S8, which
  runs last; it builds the main-thread form with the design's default poll numbers.
  **Risk:** medium.
- **As built** (branch `mp/r3e-16-copy-out`; todo id `MP-COPY-OUT`), where the text above is wrong or
  the next tasks need to know more:
  - **`IRaceSharedFolder` stays.** The setup writes a race in one step that it can undo, from bytes in
    memory, at the main menu, where no save and no race directory exists. A port of requests that are
    answered later and copy from file to file cannot do that, and the worker would have to carry the
    setup's members for nothing. The two share `RaceFolder`'s path checks and listing.
  - **The port:** `BeginPoll()`, `RequestListing(directory, maxEntries)`,
    `RequestCopy(RaceCopyRequest)`, `Forget(path)` (R3E-18), `HasWork`, `Step()`, `Drain()`, `Stop()`. A request carries the most
    bytes it takes and the proof the file must have, or, where that is not known, the 64-bit hash in its
    name (`Name64`); it is checked before the file gets its name, so a file under its name is whole and
    right. The second is for a flight's file of an older standing after `own/index.cfg` was lost: the
    export makes only the newest standing's files again, so nothing else has their proofs.
    A copy to the shared folder never writes over a
    file: with the same bytes it was done, else `already-exists`. A copy to the PC replaces what is
    there. A folder that is not there answers everything with `offline` and is never made, not even when
    it goes away in the middle of a copy: `RaceFolder.MakeDirectories` asks for the shared root again
    before each level it makes. A listing has names only; R3E-18 adds
    lengths and write times when it judges by them.
  - **One tick:** the driver asks for `race.cfg` and the four listings of the own folder first, then
    exports, then copies out. The export waits for that answer (its files are derived after it). So
    the number is max(shared, own) + 1 with the own mirror alone: when the folder has a higher one, no
    standing is written at all. (Since R3E-20 it is written after that one, once the own history is here.)
  - **Two holds of a new standing** (`RaceSync.HoldNewStanding`), both before it enters the own
    mirror. While the folder can be read, the mirror therefore gets no number that is taken. With the folder
    away it can: a fresh save of a seat then writes its own 1, 2, ..., and once the folder is back
    `shared-newer:` or `conflict:` stopped it; R3E-29 brings the history back and R3E-20 renumbers (6.3).
    - `shared-newer:<file>`: the folder has a standing of this player above the own mirror's highest,
      as for a seat played on in a fresh save, an older one or on another PC. Nothing is copied out
      either. It ends by itself once the own mirror has that number: **R3E-29** copies the own history
      back into `own/standings/`, and the next tick writes on from it. **R3E-18**'s
      `firstImportDone` rule is one more reason in the same function; it is still needed for a player with no
      standing anywhere, whose first one goes out at once today. **R3E-20** writes a fresh standing after one that another
      computer wrote. A number BELOW the own highest that the own mirror lacks holds nothing, or a pruned mirror
      would wait for good.
    - `withdrawal`: every flight in the new standing was in the last one and at least one is gone, by id.
      A flight is new when NO own standing lists its id (`OwnMirrorState.Flights`), not when the last one
      does not: an older save holds flights that a merged Re-Fly has replaced since.
      **Replaced by R3E-17**, which has no `HoldWithdrawal`; what follows says why. This rule missed the
      wanted one on both sides. It holds more: a merged Re-Fly or an optimizer merge that only takes ids
      away waits for the next new flight too, and a change that is no flight (a milestone, a name) does not
      release it. It holds less: a look at an older save is taken for playing on when that save has a
      flight no own standing lists, because the flight was never shared or because R3E-21 pruned every
      standing that listed it. R3E-21's prune has to keep the ids.
  - **Whose folder it is** is asked at every tick: another race's `race.cfg` (`other-race`), one that
    does not read (`shared-race:<reason>`), or neither that file nor the own `players/<id>/`
    (`no-race`: a wrong folder, or an empty mount point) gets nothing.
  - **What is out** is marked by name in `own/index.cfg` (`copiedOut`, one line per file; standings too),
    and a file counts as out when it is marked AND listed. One that is listed and not marked is compared,
    not sent, so a lost index costs reading. R3E-21 drops the marks of what it prunes.
  - **An own standing that cannot go out whole is passed over**, when a file it names is gone from the own
    mirror or has other bytes: the next one says more, and a gap in the numbers means nothing (6.3). An own file with
    other bytes is deleted, so that the next export makes it again. The newest one passed over reads
    `own-files`, never up to date.
  - **`conflict:<file>`** stops the copy-out and is one WARN; since **R3E-20** the own standing is renumbered, and a wrong payload file is
    written over, so it stays only where neither can be done.
  - **Status:** `SyncResult.Share` (`NoFolder`, `Offline`, `Held`, `Sending`, `UpToDate`), `ShareReason`
    (a held export's reason too) and `ShareLeft`, the standings still to go. It has no text and no reader but the log line
    `shared folder: state=...`, one per change; R4-09 draws it. "receiving n of m" is R3E-18's, with
    its cell of a first sync that counts up.
  - **A file kept online** is asked for when it is wanted, not when it is seen in a listing: the own
    payload of a year is not downloaded again for nothing. It is opened in the fourth poll that finds
    it so. The transport counts per file and not per request, because `Stop` drops the requests at every
    scene request, and until R3E-17 a poll is a scene. A request's first look at such a file never opens it,
    so it comes after what is on this PC and within the 50 ms. One that is open is read to its end, over the 50 ms if need be.
  - **When:** the driver works in every scene but FLIGHT, and `ParsekRaceBoot` stops it at each scene
    request, so nothing of the folder is open in a flight. The transport lives as long as its folder, in
    `ParsekRaceBoot`: it remembers what it asked to be kept, and R3E-17's poll calls `BeginPoll`.
  - **A `.parsek-part` file** of a copy that is never asked for again stays; R3E-21 deletes such files
    in the own folder. The name grammar ignores them.
  - **Not proven here:** whether KSP's mono hands the pinned bit through `File.SetAttributes`, and what
    a sync program does with it. S8a looks at both. A refusal is logged and costs the mark alone.
  - **`own/index.cfg` that cannot be written** is one WARN per reason and visit of the save. It is tried
    again as the scene ends and then in the next one, never in the next frame.
  - **Repaired on the way:** R3E-04's driver noted the digest in `local.cfg` even when the standing could not be
    written, and with an empty own mirror that player's first share would never have been made.

### R3E-17 Sync ticks

- **Change:** `RaceSyncDriver.Tick(TickKind { Load, SceneEnter, Poll, Commit })`. Every tick
  asks R1-25's `RaceFreeze.WritesAllowed(out reason)` first and does nothing while it says no
  (a Mission Rewatch from the click to the end of its return, and Parsek inert: a backup hold,
  teleport test mode, a load fault); the first tick after it runs at once, so messages that
  waited come then.
  Controllers wiring (R1-08's composition files): session load, `ParsekKSC` and
  `ParsekTrackingStation` scene entry and a 60 s real-time poll there (logged under
  `RaceSync`, OV-57). Specified here, landing with R4-09 as an edit to this driver's file
  (its first caller, second-pass A1): `RequestSyncNow()` and `TickKind.SyncNow`, for the
  Sync now button R4-09 draws in R1-18's Settings section (OV-40). Commit ticks: once a
  second the driver compares `IPublicStateSource.ChangeToken()` (R3E-02 specified it; it
  lands here, its first caller) with the last one, by content (committed recording ids and ledger
  action ids), and, when it changed, runs an export-only tick; in FLIGHT every tick is export-only
  and no rival standing is applied. No new static event subscription. After each tick that reached
  the shared folder the driver writes `lastSyncRealTime` through R1-08's `RaceLocal` codec (this
  task is that key's writer, OV-27).
  - **No import before the own flight is out** (full review F2; the second review's "a flight flown
    before its player could see the rival's"). A tick imports nothing while (a) a flight waits for
    its merge or discard (`PendingTreeSlot`, asked through `IPublicStateSource.HasPendingFlight()`,
    which lands here), (b) a committed flight that no own standing lists yet could not be
    exported in this tick (dirty, or its hash malformed), or (c) the whole export is `NotReady`: an
    open Re-Fly session, whose attempt is flown just as blind. Otherwise the export one minute later
    would say the player had seen the rival's date, and "no retakes" would take a first that was
    flown blind. What a rival sent keeps arriving in the cache meanwhile; it is not applied and
    not in `SEEN`. A tree R3E-27 carries forward does not count for (b), nor does one that is
    inert for this load: a damaged file would stop imports for good (it is logged; when such a
    flight was never shared, its dates count from the standing that first lists it).
  - **A look at an old save costs nothing** (full review F3). After a load whose public state has
    lost flights the newest own standing lists, the withdrawal is held: no standing at all is
    written, R3E-04's clock correction and a new name included, until the player does something new
    in that timeline: a flight committed or discarded, a new ledger row. "New" is judged by content
    (review of 2026-12-22): the driver keeps the change token of the state the load left
    (`heldAtLoad`), and the hold ends when the token differs from it. `heldAtLoad` is taken only at
    a load of a saved game (`LoadReconcilePolicy`'s `Cold`, `QuickloadFlight`), never at a scene
    change, whose `OnLoad` renews every list with the same content and must neither end the hold nor
    move its base over a flight merged on the way. The game's own saves on a scene change do not
    count either. Loading today's save again before that leaves the shared state as it was. The
    owner's
    rule stands: once the player plays on from the older save, its state is what is shared, and
    R3E-22's message says how many flights left.
  - **Leaving a flight for the main menu** (2026-12-22, PC review). A flight export writes the own
    mirror only, so a player who merges and quits would share nothing until the next evening. On the
    scene request from FLIGHT to the main menu, before the session is dropped, one export-only tick
    runs with a copy-out held to 2 s of real time (default number, R6-10; `TickKind.Leave`). The
    vessel is gone by then, so no flight stutters. What did not fit goes out at the next Space
    Center. The standing is copied last as always, so a cut leaves no half share.
- **Proof:** driver tests with a fake source and T-02's `FakeClock` (token change -> one export
  tick; FLIGHT -> import never called; a rival's landing on day 30 waiting in the folder and the
  own landing on day 25 pending in the merge dialog, then committed but dirty: no import until it
  is exported, its standing's `SEEN` lacks the rival's, and `NoRetakes` (R6-02's cell) does not
  block it; the same with an open Re-Fly session; a carried or inert tree lets the import run; an
  older save loaded and left again writes nothing; an older save loaded, then three scene changes
  whose loads renew both lists with equal content: still nothing is written, then one new flight:
  one standing, which withdraws once; the flight merged DURING a scene change ends the hold too;
  leaving for the main menu copies out what fits in the budget and never a standing before its
  files; `lastSyncRealTime` written after a reaching tick,
  not after an offline one; a frozen driver ticks nothing and the tick after the thaw runs); a
  source gate test that `RaceWorld` calls no import step from a FLIGHT path.
- **Registers:** none. **Size:** M. **Depends on:** R3E-16, R3E-27, R1-25. **PC:** no.
  **Risk:** medium (the two holds decide what "had seen" means).
  The 60 s poll runs through R3E-16's transport, so its online-only files are held to the poll
  budget and the rest to the frame budget (R3E-16); every tick that imports (load, scene
  entry, the poll, Sync now) runs outside flight, so the stall of an open never hits a flight.
- **As built** (branch `mp/r3e-17-sync-ticks`; todo id `MP-SYNC-TICKS`; `RaceSyncDriver`, `RaceSync.Holds.cs`),
  where the text above is wrong or the next tasks need to know more:
  - **No `TickKind` and no scene hooks.** `ParsekRaceBoot.DecideWhenLoaded` starts the driver in every scene of
    a race save, FLIGHT and the editors included, and calls `Step()` in every frame until the scene ends. Once
    a second `Step` looks whether there is a reason to work: `ChangeToken()` differs from the last run's (a commit: one
    run, the folder is not asked again), or 60 s have gone by since the last poll and nothing is at work. The
    start of a scene and the first frame after a freeze are polls too. In FLIGHT there is no poll. A clock that is
    set back counts as time gone by. `ParsekKSC` and `ParsekTrackingStation` are not touched. R4-09 adds
    `RequestSyncNow()` as one more caller of `RaceSyncDriver.Poll`, R6-10 replaces `PollEvery`.
  - **The seams of the import (R3E-18).** "A poll begins" is `RaceSync.Ask`, reached when
    `SyncMemory.Shared` is null; the driver nulls it in `Poll` and nowhere else. The import itself goes into
    `RaceSync.Run`, after `HoldImport`, and only while `SyncResult.ImportHold` is null. Work over many frames
    goes beside `RaceSync.CopyOut` in `RaceSyncDriver.CopySome`, which is never called in flight. The planned
    source gate (no import step is called from a FLIGHT path) comes with the first import step: today
    `RaceSyncTickTests` proves that a flight never touches the transport and that `ImportHold` is `in-flight`
    there.
  - **`ImportHold`**: `asking`, `in-flight`, `leaving`, `deriving`, `not-merged` (`HasPendingFlight()`: a mission that is
    flown, pending or parked), the reason of a run that read no state (`re-fly`, `no-race-file`, `own-mirror:...`,
    `frozen:...`), or `own-flight:<reason>` for a flight of the state, or of a held mission whose reason can
    pass, that no own standing lists or that the newest lists with an earlier end. Can pass:
    `files-dirty`, `not-merged`, `file-unread`, `write:...` (`PublicTreeNotReady.CanPass`). **Not** a malformed hash
    (`no-trajectory`), against the text above, nor `file-missing`: neither is known to end, and the rivals would
    be kept away for good. A change of it is one log line, `import held: reason=...` / `import free`.
  - **The look at an older save.** `ChangeToken()` is a `ulong`: a sum of hashes over the effective recordings (id and
    end) and ledger rows (id), so it does not depend on the order. The end is in it because a flight that is flown on in place keeps
    its id. The rows a load books by itself are left out (the three `...Initial`, `StockPoolAdjustment`, `KerbalAssignment`,
    `KerbalStandIn`): a cold load gives them new ids. The base is `SyncMemory.LoadedContent`, taken in
    `OnSessionStart` after a load of kind `Cold` or `QuickloadFlight` (`ParsekScenario.LoadedAs`), before the
    folder is asked, so what the player does until it answers is a doing. It is dropped when the token
    differs and no mission is flown or waits for its merge: those take their flights out of ERS, which is no doing yet.
    A mission that the save was loaded WITH (`LoadedPending`: a quicksave in flight) drops it too when the player discards
    it, although a discard gives the token of the load again; the driver's look sees the end of a mission as well as the
    token. A mission begun after the load and discarded drops nothing. While an open Re-Fly holds everything the base is left alone.
  - **Which end of a mission is a doing** (review finding: a quicksave beside a station, loaded to look, and Parsek's own
    drop of the unchanged visit withdrew every later flight). `PendingTreeSlot.DiscardsByPlayer` is a count, raised where the
    player's choice runs and nowhere else, never reset and never logged; `IPublicStateSource.DiscardsByPlayer()` hands it out,
    and the base falls only when it moved since the load while `LoadedPending` stands. The end of that mission clears `LoadedPending`
    whatever ended it. Counted (5 calls, pinned by `RaceExportSourceTests.ThePlayersDiscards_AreCountedWhereHeChooses_AndNowhereElse`):
    - the merge dialog's Discard, before and after a scene change (`MergeDiscardRanToCompletion`): the whole mission, or the segment
      since a switch;
    - the end of a Re-Fly without a merge (`EndDiscardedReFlySession`): that Discard, the Esc menu's Discard Re-Fly, a rewind out of it;
    - a stock revert (`UnstashPendingTreeOnRevert`), also with an empty slot, as the scene exit can have dropped the mission before;
    - the Discard button of the dialog beside a switch (`ShowPreSwitchDecisionDialog`), in the button and not in its action.

    Not counted, because Parsek decides or nothing ends:
    - the scene exit's three (`SceneExitInterceptor`: an unchanged segment after Fly or Switch-To, on its own or in a copy of a
      committed mission; an unchanged visit to a mission; idle on the pad), and the switch in flight that runs the
      dialog's actions without asking (`TryAutoResolvePreSwitch`);
    - idle on the pad found by `OnLoad` (after a scene exit, and on a cold load outside a flight), and the pad failure or idle craft
      that `ShowPostDestructionTreeMergeDialog` drops;
    - the copy of a committed mission that a fresh rollout refuses (`DisposeFreshRolloutRefusedPendingTree`); a recorder that
      does not start; `ResetFlightReadyState`; `DiscardActiveTreeForSuppressedSceneExit`, which clears up after a Re-Fly that
      was counted at its end or a rewind;
    - what a load does (`DiscardStashedOnQuickload`, `DiscardStalePendingState`, the declined discarded trees, quit without
      saving, `ResetSaveScopedStateForLoad`): the load takes the base anew;
    - the hand-overs from the slot to a flight and back, and every commit, which moves the token;
    - the start of a Re-Fly and its Retry, as the end of the Re-Fly decides; the test command `DiscardTree`: a lane presses the dialog.

    Left open: an unchanged visit that a switch in flight drops, with the next mission begun before the game looks again (a
    second), is not seen to end; if the player then discards that next mission, it counts as the loaded one. After the
    dialog's Discard of a segment, an empty rest of its mission stays in the slot until the next load commits it, so the base falls then.
  - **What is held while the base stands** (`withdrawal`): any difference to the newest standing in the flights or
    their ends, when every flight of the next one was already out. So not only a standing that says less: after
    playing on from an older save, a look at the save that was left does not put its flights back. A new name or a clock
    correction waits with it, but in a save with the same flights they go out. A merged Re-Fly, an optimizer
    merge or a discard in today's save is not held.
  - **One exception:** a state with a flight that is not out is never held. The player played on in that save
    before, and the game ended before it could be shared; without this the next start would hold it until
    something new is done. "Out" is by id AND end (`IsNotOut`, which `HoldImport` asks too): `OwnMirrorState.Flights`
    keeps every end a flight was shared with, so one that was flown on in place and not shared yet is not out, and one from before it was
    flown on is. **R3E-21** must therefore keep the ids and the ends of what it prunes, or a look at an older save
    can pass for playing on. The same misreading is left where an older save holds a flight that could never be
    shared (its file did not read, or it was replaced before): such a look is shared. A number of the newest standing in the save
    itself would tell the two apart, and end the case below too.
  - **The newest own standing does not read** (found with T-18's simulator): `own-newest:<file>`. When rivals can have it, by the
    own notes, by the folder's listing, or because the folder does not answer, the digest in `local.cfg` stands in
    for it. If the state has that digest nothing happens, and the import is free. Else the new standing is held while the base
    stands or any mission is not ready: `Carry` and `NoteChanges` know only the older standing, so a
    flight that only the unread one lists would leave. `OwnMirror.ReadNewestAgain` tries the file again in every
    run. It is not fetched from the shared folder: nothing here but `local.cfg`'s digest proves which bytes are right, so
    the copy has to go to a file beside it and be checked first. That direction is R3E-29's, which brings back standings the mirror
    LACKS; a damaged one is not. So one case can last: this file damaged
    for good and a mission unreadable for good.
  - **What stays open there:** when the game ends between a doing without a new flight (a discard) and its export,
    which is about a second, the next start takes the save for a look and waits for the next doing.
  - **A kept flight and the save in flight.** `Recording.SidecarUnreadableKept` goes with a save in flight and
    with every load, while the committed copy still lacks the flight. `Snapshot(sharedFlights)` therefore gets the
    ids of the newest standing: a waiting copy that holds one of them which the committed copy lacks keeps
    the mission `not-merged` without the mark, unless a Re-Fly replaced it or a rewind retired it.
  - **In flight** the run is cut up: `IPublicStateSource.Prepare()` makes the tree file of one mission a call, 2 ms a frame,
    and the next `Snapshot` takes them (measured on 110 recordings in 18 missions: 11 ms in one piece, 2.5 ms
    prepared, the longest single mission 7 ms). What cannot be cut: one mission, one step of deriving (reading one
    sidecar file), and the write of the standing. The transport gets no call at all. `Share` says
    `Held reason=in-flight` while a standing waits, and the reason of the export when that is held. A run that fails with an
    exception is tried again at the next look: no poll would do it there.
  - **`not-asked`:** a game that begins in a flight has not asked the folder which numbers it holds. The new
    standing waits until the next scene; the flight files are made meanwhile, and it is dated by when it was first
    seen.
  - **Leaving for the main menu:** `RaceSyncDriver.Leave()`, up to 2 s for the export and the copy together.
    Called by `ParsekRaceScenario`'s own handler of `onGameSceneLoadRequested`, not by the race host: decompiled
    KSP 1.12.5, `EventData.Fire` runs the newest handler first, and `ScenarioRunner.OnGameSceneLoadRequested`
    destroys every scenario module. The host's handler is the oldest, so by then the session was detached: its
    `Sync.Stop()` could miss, and the supersedes and tombstones were gone. The new handler is always newer than
    `ScenarioRunner`'s. It is the one exception to OV-51 and decides nothing about the game being entered. The merge is done by then (`SceneExitInterceptor`, before stock fires the event). A flight that was
    left without a decision or without saving is still pending, so nothing of it goes out.
  - **`lastSyncRealTime`** is written at the end of a poll that found this race's folder, so not for `offline`,
    `no-race` or `other-race`, and not after a commit tick. `RaceSession.Local` keeps the value of the scene's start.
  - **The log** says each state once and then only when it changes, or a poll a minute would fill it. "public
    state" and "carried trees" came in every run before.

### R3E-18 Import: copy-in, completeness and the verdict

- **Change:**
  - `RaceSync.Import.cs`: for each rival id listed by the race's player manifests (rule 1 of
    7.15: only `players/<id>/`), list its standings and walk DOWN from the highest number to the
    first COMPLETE one (full review F1): copy a candidate into `rivals/<short>/incoming/`; parse
    (refused whole on an unsafe id, a bad stamp, a `playerId` that differs from the folder).
    Complete = its own bytes are whole (R3E-28) and every file it names is LISTED in the folder
    under its exact name (full review F8). An incomplete newer one shows "still arriving" and is
    asked again next tick (edge case 1), and never holds back an older complete one. A complete
    one applies at once, for the board and for `SEEN`: nothing the board reads is in a payload
    file.
  - The payload follows: tree files first, then trajectories and ghosts, newest flights first, at
    R3E-16's frame speed; each is proven (the tree file against `TREE`, the payload against the
    tree file's `PROOFS`) and moved into `payload/`, and its ghost appears at the next scene load.
    A sync program may still be writing a file under its final name, so a wrong proof is asked for
    again; only when it is wrong at three polls with the file's length and write time unchanged is
    the standing withdrawn as "changed" (R3E-19), and the last good one is in effect again, until
    that file changes: then the standing is judged anew. A newer
    `raceFormat` -> status `NewerFormat` with the milestone block parsed when it parses (6.3). The
    recording format is judged per `REC` row: a row of a newer format or generation is marked "not
    readable here" and only its ghost is missing, the rest of the standing applies (design edge
    case 14).
  - The share that counts at the end: when the newest standing of a rival is stamped after
    `endRealTime` and the cache does not hold the highest-numbered one stamped before it, the
    import walks back by `prevSeq` to the first standing stamped before the end and fetches it
    (its payload when R3E-21's rule keeps it). Without this a PC
    that did not sync between the two would show another final board than its rivals (design
    7.10). Only exact
    names are read: a standing whose file name is exactly the standing pattern and a payload
    file whose name is exactly one a standing names; every other file in a player's folder
    is ignored with a rate-limited Warn. That covers every sync program's conflict copies,
    whatever their naming (`name (1).cfg`, `name-conflict-...`, "conflicted copy"; edge
    case 2), without a list of their patterns. Every read goes through R3E-16's transport,
    so its budgets apply to the import too: a
    standing that is itself a placeholder stays "still arriving" until it is on the PC, and
    then applies; its payload follows. The first import after a join is a catch-up like any
    other: boards within the first seconds, ghosts frame after frame, "receiving n of m" on
    screen (R3E-16).
  - First production callers of R3E-01's `IRaceFolder.Move` (out of `incoming/`) and the
    `RaceIds` short id; the rival cache paths of `RacePaths`, which R3E-01 specified, land
    here with their tests (A1).
  - Applying a standing also copies the rival's `player.cfg` (the manifest read in this
    tick) to `rivals/<short>/player.cfg`, so the cache alone can name and dress a rival; when
    the new bytes do not parse, the cached copy stays. Name and look come from the standing's
    `Look` block when it has one (`player.cfg` is written once, at the join; R1-08).
  - Builds the values of R3E-04's `RivalStandingVerdict` (the type stays R3E-04's, A4; one
    per rival, in `SyncResult.Verdicts`; an Applied verdict is read back from the cache
    through R3W-05's `RaceCore/RivalCache.ReadVerdicts`, the same reader a scene load uses,
    which lands with whichever of R3W-05 and this task merges first) for
    R3W-05 (OV-37: it takes the verdict in place of `AppliedRival`; R4-04 builds
    `RacePlayerRecord` from verdicts and manifests); until R3W-05 consumes it the driver
    logs one line per rival.
  - Just joined: the key `firstImportDone` in `RaceLocal`, carried by R1-08's codec (R1-11's
    join writes false; this task is its writer of true, OV-27); export is skipped until, for
    every listed rival, its newest COMPLETE standing was applied or refused, or the rival has no
    complete one (7.5; full review F1). A rival who stopped playing with a half-sent share never
    keeps a newcomer from sharing.
  - Size limits (2026-12-22, second review): before a file is copied its listed length is checked,
    16 MiB for a standing or a tree file, 32 MiB for a trajectory, 16 MiB for a ghost, the two
    payload limits being the codecs' own (`TrajectorySidecarV2.MaxBodyBytes`,
    `SnapshotSidecarCodec.MaxPayloadBytes`). Over it the file is refused, `too-large`, with one
    Warn, before a byte is read. What it unpacks to is bounded by R3E-30.
  - Text from other players (2026-12-22, PC review F11): every name, vessel name, site name and
    plaque text a rival's file brings passes R1-11's `RaceText.Clean` once, here, on its way into the
    verdict and the store, so no label, board cell, message or plaque ever shows raw text. The files
    themselves stay as they are (their proofs would break).
  - Seats: `RaceSlots.OrderPlayers` gets, beside the manifests, which players have a complete
    standing (R1-09's rule: they come first). A player who turns out to be a fifth is told once and
    writes no standing.
  - Clash re-check (E.1.7): after the import, the driver calls R1-09's
    `RaceSlots.ResolveClashes` over the player manifests read in this tick and hands the
    result to R1-08's `RaceSession`; a "same site" or changed-look outcome becomes one
    message in `SyncResult.Messages`, posted by R3E-22's driver site.
  - Joined (design 7.2, "Dan joined the game"): when this tick applies the first standing of
    a rival whose cache has no `rivals/<short>/player.cfg` yet, one message "<display name>
    joined the game" in `SyncResult.Messages`, posted by R3E-22's site. Not on the player's
    own first import (`firstImportDone` false: every rival is new to a newcomer, and the
    board shows them). A rival is involved, so the message fits the ruling that messages
    come only when a rival is involved (Q-14, owner, 2026-11-15).
  - Order inside one tick: export, then import.
- **Proof:** `RaceSyncImportTests` with folders built by T-16's `RaceFolderBuilder`:
  half-synced (a rival with only a half-arrived standing: the newcomer still exports; a
  half-arrived newest over a complete older one: the older one applies), a standing whose ghost
  files never come (its rows score, its ghosts wait), a tree or ghost file whose proof fails
  after the standing applied (withdrawn, the last good one back), a file over its size limit
  (refused unread), unsafe id, newer format, conflict copies in three sync
  programs' namings (each ignored, never parsed), two payload files that are placeholders (the
  standing applies, their ghosts follow), a standing with one row of a newer recording
  format (applied, that row marked), the newest standing after the end with the last one before
  it never seen (fetched), a `player.cfg` that does not parse (the cached one stays), late
  joiner, export
  before import, a later joiner taking a seen look gets the clash outcome once, a joiner
  seen by an older player gives one "joined the game" message and the next tick none, and
  a newcomer's own first import gives none; a rival named `<size=80><color=red>Ana` with a line
  break reads as one plain short line in the verdict; a `player.cfg` that arrives late with an
  earlier join time than four players who have shared: they keep their seats and its owner is the
  one left out.
- **Registers:** log tags; `design-gui-inventory.md` (the clash note and the joined message
  under the driver's one screen-message site).
- **Size:** M (R3E-22 lands in this pull request). **Depends on:** R3E-16, R3E-22, R1-08,
  R1-09, T-16; R1-11 writes the false (soft).
  **PC:** no. **Risk:** medium.
- **As built** (branch `mp/r3e-18-import`; todo id `MP-IMPORT`), where the text above is wrong or the
  next tasks need to know more:
  - **Files:** `RaceSync.Import.cs` is the driver's side: `HasImportWork` and `ImportSome` (one work step,
    which also begins the import of a poll). `RivalImport` does the work (`RivalImport.cs` which standing is in
    effect, `.Files.cs` the files, `.Outcome.cs` seats, messages, index and verdicts) with one
    `RivalState` per rival; it lives in `SyncMemory`, for a visit of the save. `RivalStandingCheck.Judge`
    is the pure verdict over a standing's bytes, `RivalFile` the list of what a standing names.
  - **With R3E-17's holds:** no step runs while `SyncResult.ImportHold` says no, and a run that sets it drops
    what was asked for (`RivalImport.Pause`), in the transport too (`IRaceTransport.Forget`): nothing more
    reaches the cache. The next step after the hold asks anew and copies only what is not here. The end of
    a scene drops it the same way, or the next scene would wait for answers of a transport that is gone. `first-import` and `no-seat` do not hold
    the import: they end by it.
  - **The board and R4-07's news** are worked out again when the import of a poll is through
    (`IsConcludedAt`); before that a run's board stands on the cache, and nothing is told.
  - **Who is a rival:** every `players/<id>/` that is listed, and whoever is in the cache. One without a
    readable join record is not imported, since nothing says whose race he is in, and holds nobody up.
    Nothing is imported from a folder that is not known to be this race's: its `race.cfg` names this
    race, or it has none and this player's folder is there.
  - **In effect** is the highest complete standing, and never a lower one than the cache has. What the
    reader refuses is remembered by the proof of its bytes, so other bytes under the number are judged
    anew. A number that was taken is not read again: a standing CHANGED after it was seen is R3E-19's.
  - **Withdrawn** means the same wrong bytes in three polls, told apart by their SHA-256, which
    `OtherBytes` arrivals now carry; lengths and write times are not listed. Until a file changes or the
    standing's own bytes do, the last good one counts. This is remembered for the visit of the save only:
    after a restart the standing is in effect again for three polls. **R3E-19** keeps it in
    `witness.cfg`, sets the marks (the verdicts' `Marks` are empty here), and takes a row out once it is
    settled, since R3W-05's `RivalCache` marks the player for every row there is.
  - **A standing of a newer `raceFormat`** is kept in the cache, and the outcome is `NewerFormat` beside
    the last one this build can read. Its milestone block is not read: R6-06.
  - **Files at a time:** 64 are asked for at once (`MaxOpenFiles`), because the transport works in order
    and the next poll must not wait behind thousands. A file the tree file has no proof for is not
    fetched (`no-proof`).
  - **The cache is proven again once in a game** (a visit of the save). A file gets its name only with the
    right SHA-256 and after `Flush(true)`, but a disk can lose it later. So the import asks for the files that
    are here too, after everything that is not. For a copy to this PC with a `Proof` the transport reads the
    local file first, in parts and in the frame's 8 ms: with the right bytes it stays and the shared one is
    not looked at (nor pinned), else it is deleted and copied (`kept file is damaged, it is copied again:
    file=...`). The tree files come first, because they prove the rest. A check is not counted as receiving.
    With the shared folder away nothing is checked.
  - **Size:** the transport refuses by the length it finds when it opens a file, before it reads a byte;
    a listing has no lengths. The payload limits are `RacePayloadLimits.MaxTrajectoryFileBytes` and
    `MaxGhostFileBytes`, of the file; what it unpacks to keeps its own limits.
  - **`rivals/index.cfg`** is what `RivalCache.ReadVerdicts` reads, plus `told = ...` keys for what is
    said once (`no-seat`, `same-site:<id>`), which that reader passes over. It lists whoever has a
    standing in the cache and a seat. It is written without rivals too, so that the first one is news.
    Every poll reads the caches before it asks anything, so one that is cut short takes nobody out of the
    index, and the verdicts have their standings from its first frame on.
  - **`KeptPrevious`** goes by the newest number of the last poll that got an answer (`RivalState.NewestSeq`),
    so a poll that is still asking changes no verdict and logs no line.
  - **The verdicts** are filled from memory, not read back from the cache: that reader is on another
    branch. Names in them are as the files have them, and `RivalCache` cleans them (its author's rule: once,
    there); this task cleans the names it puts into messages. Once both are merged, a consumer takes
    `ReadVerdicts` or cleans. Against that reader, compiled in for a check, every folder of
    `RaceSyncImportTests` gave the same number, files and record.
  - **The first import** holds the first standing (`first-import`) until every rival's newest complete one is
    in effect or refused. One that is kept online holds it until it is here; what cannot be read for a reason of this
    PC (`io:`, `frozen:`) for three polls. The export then runs again in the same visit.
  - **Seats:** whether this player has shared is what the folder says; when his standings there could not be
    listed, it is whether one of the own mirror was seen there before (`copiedOut` in the own index). The
    fifth player's hold is `no-seat`; it ends when a poll finds him seated. A rival without a
    seat has no verdict and is not in the index.
  - **Clashes:** a look is changed in `local.cfg` and in the next standing, dressed at the next load
    (`<name> already has your look. Yours changes at the next load.`). A shared site is only told, and
    only when nobody will move (`<name> has the same space center as you. You both keep it.`): the move
    and its message are **R1-27**'s (built 2026-12-23); `RaceClash.MoveToSlot` is in the log line.
  - **"receiving n of m"** is `SyncResult.FilesDone` and `FilesTotal`, for all rivals; per rival it is in
    the verdict. The driver's last `SyncResult` has no reader yet: R4-09 adds it.
  - **T-16** has 18 more faults, one for every reason of `RaceCfgText`, `RaceLinkCodec` and
    `RivalFlightLoader` that a file can cause. The table of all is `RaceSyncImportTests.Expected`; each
    fault runs before the good standing was seen and after, and repaired.

### R3E-19 Witness log, chain, receipts and the neutral mark

- **Change:**
  - `RaceCore/WitnessLog.cs` + codec: `rivals/<short>/witness.cfg`,
    `SEEN_STANDING { seq proof firstSeenUtc }` per applied standing (6.1); the
    `witness.cfg` path R3E-01 specified lands here.
  - `RaceSync.Witness.cs`, before applying candidate N: a witnessed seq whose file now has
    another proof -> changed; N's `prevSeq` present with a proof that is not `prevHash` ->
    chain broken; `prevSeq` absent -> "history incomplete" and applied; the highest witnessed
    seq gone with no higher complete standing -> went backwards; two proofs seen for one seq
    -> the two-machine warning of edge case 3. On changed, broken or backwards: not applied,
    the last good standing stays, mark `FilesChanged(playerId, reason)`: a neutral mark,
    "files in <player>'s folder were changed", that every player sees, and no points move
    (owner, 2026-11-15).
  - **Refused stays refused, for as long as its cause is there** (2026-12-22, second review;
    corrected the same day: a refusal that outlived a repaired file would leave two players who
    hold the same files with two boards for good, only because one of them had looked while the file
    was bad). A refusal is written beside the seen rows, `REFUSED { seq proof reason file length
    writeUtc fileProof firstRefusedUtc }`, in the same `witness.cfg`; `file` is the file at fault.
    - The fault is in the standing's own bytes (unsafe id, bad stamp, wrong player, bad number,
      other bytes under a seen number, parts that contradict its own proven payload, R3E-25): `file`
      is empty and the refusal is permanent for those bytes. The same number with other bytes is
      judged anew.
    - The fault is in another file (a tree, trajectory or ghost file whose proof fails or which is
      too large; the standing `prevSeq` names, when the chain does not fit; the highest seen
      standing, gone from the folder): the refusal holds while that file is as it was. Each import
      compares the listed length and write time (gone or back counts); when they differ, the
      standing is judged again from the start, the file fetched anew, and the row goes if it passes.
      A heal by the writer's game (R3E-20) is such a change.
    Import asks for nothing else a row names, and R3W-05's `RivalCache.ReadVerdicts`, which a scene
    load uses with no shared folder at hand, leaves a standing with a row out and restores its mark.
    Without it a standing withdrawn after its payload failed would sit in the cache as the newest and
    apply again at the next scene load. A row also goes when the rival's chain has a good standing
    after it.
  - Receipts: export writes `SEEN { RIVAL { playerId seq hash } }` from the witness maxima
    taken before this tick's import; import checks a rival's `SEEN` against the own witness
    for third players and against the own mirror for this player, and records
    `ReceiptDisagreement(a, b, seq)`. Marks change no score.
- **Proof:** `RaceSyncWitnessTests` (edge cases 7b and 7c, pruned middle -> incomplete, deleted
  latest -> backwards, receipt disagreement, rebuilt cache applies and shows the disagreement; each
  refusal, then `ReadVerdicts` over the cache alone, twice: still refused, the same mark, the last
  good standing in effect; a tree file bad at three polls, then repaired: the standing applies at the
  next import and the mark is gone; the same with a chain fault whose older file is put back; a
  standing with a bad stamp whose write time changes but not its bytes: still refused);
  `RaceSyncLoopbackTests`: two players export and import each other for twenty ticks with edits
  injected, run on T-18's two-machine simulator (one shared `FakeSyncedStore`; OV-19: no second
  machine fake here). They test the feature's message flow; T-31 tests the board as a property on
  the same simulator. This pull request also adds the witness-log facet to T-21's `raceparse.py`
  (T-21 no longer waits for it), and T-37 (the changed-file scenario) follows it.
- **Registers:** none. **Size:** M. **Depends on:** R3E-18, T-18. **PC:** no.
  **Risk:** medium.
- **As built** (branch `mp/r3e-19-witness`; todo id `MP-WITNESS`), where the text above is wrong or the
  next tasks need to know more:
  - **Files:** `WitnessLog.cs` is what was seen and refused of one rival, with the one reader and writer of
    `witness.cfg` (`RivalCache` reads its `REFUSED` rows through it). The work is part of the import
    (`RivalImport.Witness.cs`), not of `RaceSync`: whether a standing is good depends on what the poll found.
  - **`REFUSED` has no `length` and no `writeUtc`.** A listing gives names only (R3E-16), and widening the port for
    it would make every listing open every file. A file at fault is copied again instead, one copy per row, and
    judged by its SHA-256: `fileProof` is the one it must have. So a file that is written again with the same bytes
    is still refused without a rule of its own. At most four rows of a rival have their turn in a poll, and at most four taken
    standings are read again (`MaxRereads`). `RequestProof` is there since R3E-20; it can take the place of these copies.
  - **A standing that was taken is read again once in a visit of the save**: the newest, the one before it and the last
    before the end date. So an edit made while a player sits in one save is noticed when he loads it next, or in that
    session if it was there before the check. While something is open about one, it is read in every poll.
  - **Three polls** (`PatientPolls`) have to find the same wrong bytes, the newest one gone, or an unseen standing
    before the newest that does not connect. Until then nothing is marked and the last good one stays. For wrong bytes and
    the chain polls less than 45 seconds apart count as one (`CountsAfter`): each scene begins with a poll, and a player goes through
    three scenes in less time than a file needs to arrive. **What is left:** a sync program that writes under the
    file's own name and loses its connection for minutes in the middle of it looks the same as an edit; the mark goes when the rest
    arrives (simulator `LostDirectory` 1631). A folder that is missing
    or not listed is never evidence, and neither is a missing newest one while a higher one is on its way.
  - **The chain.** One that contradicts a standing that was SEEN here is refused at once. When the one before it was never seen here, the
    newest applies at once (the older file can be kept online for minutes) and is withdrawn after three polls if
    they do not connect; then neither of the two is used, since nobody can tell which was changed, and the one before them is in effect.
  - **The marks** are `files-changed:` and a word: `changed`, `two-versions` (two whole standings under one number; the
    log adds that the player may be playing on two computers, edge case 3), `chain`, `backwards`, or the reader's reason
    for a fault in the standing's own bytes. **No task shows them yet:** the design's sentence in the window (7.15) is in none of
    R4's or R6's texts, so whoever next edits the board's rows (R4-10, R6-05, R6-06) has to take it, with the disagreements.
  - **A row goes** when the file is right again (with every other row for that file), when the file is gone and was not the
    newest seen, and when a later standing comes into effect. A standing file that still differs then is marked again as long as it is the one
    before the newest, since that one is read. A row that a kill left behind goes when the cache is read (`ClearSettled`).
  - **A later standing that names the file at fault is refused for it too** (`NamesFileAtFault`): every standing names all the
    flights, so taking it would undo the withdrawal while the file is as bad as before. The file is asked for once more in that poll,
    so a standing that comes together with the repair is taken at once. Only one that gives the file the SAME proof is refused:
    an edit can also have put a wrong proof into a standing or a tree file, and then the file is right and the others are too. A flight's
    proof is in its tree file, so when that is not here the standing waits for the tree file first (`ProofIn`). What was proven or opened by
    another proof is proven again (`ForgetOtherTrees`).
  - **`SEEN_STANDING` has `otherProof`**, which the plan has not. Without it the case of 7.15 where the writer's heal makes
    the boards agree cannot end: who took the changed file first would refuse the real one as a change for ever. It is
    set only while a standing is new here and a receipt in effect names other bytes, and it never moves who saw the real one.
    **Left open:** in a race of two, nobody else has a receipt. A game that joined on the changed file then keeps it until the
    writer has shared one or two standings more.
  - **Receipts** are `Standing.Seen` (player id to number) and `Standing.SeenProofs`; the block is optional, sorted by id, refused like every other block, and no
    part of the digest. An export runs before the import of its tick, so what is in effect when it writes is what was there before. A disagreement is
    `"<teller> <of> <number>"` in `RivalStandingVerdict.Disagreements`, in the import's verdicts only: `RivalCache.ReadVerdicts` has
    none, since it knows no own standings. A number that this PC does not know contradicts nothing, so a pruned file or a
    rebuilt cache makes none.
  - **`witness.cfg`** holds at most 2000 rows of each kind (the lowest numbers go first), and is written only when its text changed: once a
    poll and when the scene ends. One that another program holds is waited for, and the rival's folder is left alone in
    that poll; a damaged one is begun anew from the cache. One failed write is tried again at the next poll.
  - **`rivals/index.cfg`** lists a rival with nothing but a mark too, so his verdict can have no `Manifest`.
  - **`raceparse.py`** has the facet as `witness` in each save's entry of the `raceParse` row: seen, highest seen beside the
    newest in the folder, marks, what is not sound. T-21 is not built, so it is report-only and has no window to arm yet.
  - **For T-37:** its two mutations can be planted at `RivalImport.WriteWitness` and `CheckAgain`.

### R3E-20 Self-heal of the own subfolder

- **Change:** `RaceSync.Heal.cs`, each tick with the folder reachable: compare the own
  subfolder's listing and proofs (`RequestProof`, which lands here on `IRaceTransport`, the
  main-thread transport and the fake, its first caller; R3E-16 specified it) with the own
  mirror; a proof is asked for only when a file's size or write time changed since the last one
  (hashing every own file at every tick would download online-only files again). A changed or
  deleted standing is put back from the mirror; a payload file from the mirror or, while the save
  still holds those bytes, through `IRacePayload.TryReadOwn`; an unknown higher seq gets a
  fresh standing after it at once with `note = "replaces <a>..<b>"`; unpublished own
  standings that collide with an unknown file of the same seq are renumbered after it (they
  were never seen). One screen message per heal event through `SyncResult.Messages`. A file
  put back twice within three ticks is not put back again, and one screen message says that
  the race folder is being written from two computers (question 1, owner, 2026-11-15:
  restore twice, then stop and say so on screen), through `SyncResult.Messages` like the
  heal message.
  - The way out of that stop (full review F6): it lasts for the game session and is not saved. Sync
    now, or the next load of the save, tries again, twice, by the same rule. The message ends
    "Close the game on the other computer, then press Sync now in Settings.", and the status line
    says "paused: written from two computers" until then (R4-09).
  - A missing `race.cfg` (full review F5). It never changes and every player keeps its bytes. When
    the shared folder has none and holds this player's own subfolder, any player's game writes
    its local copy back, once per tick, and logs it; no message. When another race's `race.cfg`
    is there, nothing is written and nothing applied, as before (design section 9). An empty
    folder without the own subfolder is not healed: that is a wrong or fresh folder, and R1-18's
    "Move the race here" is the way.
  - **A copy of the save on the same PC** (2026-12-22, PC review I4). A race save copied under
    another name writes as the same player, and the two would fight as two computers do. `local.cfg`
    holds `saveFolder` (additive; written here when absent). At session start, when it names another
    folder that still holds a save with the same race and player id, nothing is exported, healed or
    copied out, and the status line says "paused: this save is a copy of <name>" (the Continue page
    shows the same note, R1-26); no screen message, since it is a standing condition. Sync now in
    the save the player wants to keep writes its own name and goes on. When the named folder is gone
    the save was renamed: the new name is written and nothing is said.
- **Proof:** `RaceSyncHealTests` (each case; the fight stop and its one message; after the stop a
  Sync now puts back twice more, and a new session does; `race.cfg` deleted: the first of two games
  to tick writes equal bytes back and the other changes nothing; another race's file is left alone;
  a folder without the own subfolder is left alone; a copied save pauses with its text, Sync now
  takes it over, a renamed one goes on at once);
  `RaceSyncLoopbackTests` gains its self-heal case on T-18's simulator (section 6).
- **Registers:** `docs/dev/design-gui-inventory.md`: the heal message and the two-computers
  message are listed under the driver's one screen-message site (R3E-22; no new site,
  OV-38).
- **Size:** M. **Depends on:** R3E-16, R3E-19, R3E-22, R3E-29, T-18. **PC:** no. **Risk:** medium.
- **As built** (2026-12-23, branch `mp/r3e-20-heal`; todo id `MP-SELF-HEAL`), where the text above is wrong or the next
  tasks need to know more:
  - **From `own/` to the shared folder only.** The other way is R3E-29's, and every deletion R3E-21's. An own file that is
    damaged here is not fetched from there; the next export makes a payload file again if the save still has the flight.
    There is no `IRacePayload`.
  - **When:** in the copy-out of a poll, after everything of the own mirror is out, so never in a flight, in a Mission
    Rewatch, on the way to the main menu, or before the own history is here. `RaceSync.Heal.cs` is the work, `OwnHeal.cs`
    what one visit of the save remembers of it.
  - **What is looked at:** the files `KeepRule` keeps, `player.cfg`, and `race.cfg` when it is not there; none that
    R3E-21 has noted as unkept. A kept standing older than the 3 newest goes back without its files. The standings go last.
  - **`RequestProof`** reads a file only when its stamp (length and write time, `RaceArrival.Stamps`) is another than when it was
    last found right (`rightAt` in `own/index.cfg`). A file kept online is answered with `kept-online` and not
    opened: one with wrong bytes waits until the sync program has it on this PC.
  - **Patience:** a file counts as gone or changed in the second poll that finds it so, 45 seconds later at the soonest. When one of the
    missing files comes by itself, the folder is still filling and the count begins anew.
  - **The fight:** "twice within three polls" never comes about, because the other game has the same patience. A
    file that was put back twice and is wrong again, each time within 10 polls, stops the sharing (`OwnHeal.AnswerPolls`).
    Fresh standings after unknown ones count the same way, and those wait for nothing.
  - **An unknown standing** is replaced only in a visit that already had the whole own history. One that is there when the
    save is loaded and does not fit the own chain holds the sharing as `shared-newer:`, as before.
  - **Renumbering** (`conflict:`) takes the own standings after the last one that is marked as out, rewrites their chain
    and their `since`, and keeps their stamps.
  - **`race.cfg`** is put back only when it is missing. A damaged one still holds as `shared-race:`.
  - **A copied save** is found in `RaceWorld/RaceSaveCopy.cs`, at the load. Nothing leaves it and nothing of the rivals
    comes in. When the named save cannot be read it counts as there.
  - **Messages** (`SyncResult.Messages`): files put back; "Another computer shared results in your name. ..." for a fresh standing after an
    unknown one; and the stop. The player's word is "game".
  - **Two PCs on one seat:** one goes on and the other is stopped or held. Now and then both stop; the next load of one goes on.
    A rival who took the other PC's file of a number goes by the own ones again from the second standing after it (R3E-19).
  - **Sync now** (`RaceSyncDriver.EndPauses`) puts a new `OwnHeal` in `SyncMemory.Heal`, only after a stop: a press while a
    file is waited for must not make the wait begin anew. In a copy it clears `SyncMemory.CopyOf` and writes the save's own name; `CopyAsked`
    stays, so that a name that could not be written is written in the next scene. The status texts are in `RaceSettingsText.Waits`.
    The copy's line does not name the other save.
  - **R1-26:** the Continue page's note for a copy.
  - **For T-25:** `sync` twice, with 45 seconds between, puts back a file that a step deleted from the own subfolder.
  - **Simulator:** the runs that fail on R3E-19's or R3E-21's side are in the todo entry.

### R3E-21 Keep and prune

- **Change:** `RaceCore/KeepRule.cs`: kept = the last 20 standings, every standing that is
  the `since` of a milestone date listed by the latest standing or by the last standing
  stamped before `endRealTime`, and that last pre-end standing (the highest-NUMBERED one whose
  stamp is before the end; stamps need not rise). Payload files, tree files
  among them, are kept only for the 3 newest standings and the last pre-end one: older standings
  are there for dates and receipts, and the rows those read are in the standing itself (R3E-01).
  `RaceSync.Prune.cs`: deletes unkept files of the own subfolder 3 days of real time after
  they became unkept (`unkeptSince` in the own index); the own mirror keeps the same set and
  the last pre-end standing's payload for good; the rival cache keeps the same set per rival,
  pruned only on import ticks outside FLIGHT.
- **Proof:** `KeepRuleTests`; prune tests with T-02's `FakeClock`; `endRealTime` from
  R1-08's `RaceManifest`.
- **As built, the own files (2026-12-23):**
  - **When:** once per poll, only while the share reads `UpToDate` (everything is out and nothing is held), never
    in a flight, on the way to the main menu, or while `race.cfg` does not read (it says whether there is an end).
  - **What is not known is kept.** When one of the 3 newest standings or the last before the end does not
    read, or one above that last one does not (it may be it), nothing is deleted.
  - **Order:** the file in the shared folder first (`IRaceTransport.RequestDeletion`), the own one when that is
    answered. So a file that is still there is always found again by the next poll, and a mark in
    `own/index.cfg` (`copiedOut`) goes with the last of the two. At most 100 files a poll.
  - **What a deleted standing said** stays in `own/index.cfg` (`OwnHistory`): every flight's id with its ends, which
    tells a look at an older save from playing on, and the number each date was first shared under. That is
    written before the first file goes; when it cannot be, nothing goes. It survives another `indexVersion`.
    The flights of the standings that are still here and went out are in it too (2026-12-24): one whose file does not read any
    more would otherwise make a look at an older save pass for playing on.
  - A file that is of use again (an older version of a flight came back) gets its three days anew, and a mark
    later than the clock counts from now.
  - `.parsek-part` files in the own shared subfolder go the same way. Other names there are left alone.
  - **For R3E-20** (done there)**:** a kept standing older than the 3 newest has no files here any more, so
    `TakeNext` passes it over where the shared folder lost it. To put it back it must go out without them.
- **As built, what this PC keeps of the rivals (2026-12-23, `RivalImport.Prune.cs`):**
  - **When:** once per poll, after the import has concluded for every rival, never in a flight and never while
    `RaceFreeze` holds the writes or `race.cfg` does not read (it says whether there is an end). No three days here: nobody is on the way to a file of the own cache. At most
    100 files a poll, for all rivals together.
  - **The same `KeepRule`**, over the standings up to the one in effect. The standing that counts at the end stays
    with its files, also when it is much older than the 3 newest.
  - **Nothing of a rival is deleted** while a standing that decides does not read, or while a newer standing is
    withdrawn for a wrong file: it still names the right ones.
  - Standings of a newer race format are kept for the update that reads them. A name that is not one of the
    exchange's is left alone; a `.parsek-part` file goes with the whole name it stands for.
  - A deleted standing is not fetched again in the same visit (`RivalState.AfterEnd`). In a later one it is not
    asked for either: the import asks for the newest one and, after the end, for the last one before it.
  - **The import also fetches what "no retakes" asks for:** in a race with that rule, every standing that a date
    of the rival's newest or counting one names as `since`, when this PC never had it (`IsFirstOfADate`). Its
    flights' files may be gone; only one that could count at the end waits for them.
  - `RivalStandingVerdict.BeforeEnd` and `.Kept` are filled from the same standings, each read once in a visit.
- **Registers:** none. **Size:** M. **Depends on:** R3E-11, R3E-18. **PC:** no.
- **Risk:** low.

### R3E-22 "N shared flights left the game"

Lands in R3E-18's pull request.

- **Change:** at a successful export, count tree ids present in the previous own standing
  and absent from the new one (a Re-Fly inside a tree is not counted, and neither is a tree
  R3E-27 carried forward because it could not be read); when above
  zero, one message ("2 shared flights left the game") in `SyncResult.Messages`.
  - The driver's one screen-message site lands here, in the first task with a message to
    post (OV-38): after each sync tick the driver posts every entry of
    `SyncResult.Messages` with `ParsekLog.ScreenMessage` and logs one Info line per message,
    `[RaceSync] Message posted: <text>` (a screen message writes no log line of its own;
    T-32's `logContract` reads this one). Every later race message
    (R3E-18's clash note and "<name> joined the game", R3E-20's heal and two-computers
    messages, R4-07's holder changes, R6-08's end-of-race messages) is appended to that list
    and uses this site; no other task adds one.
- **Proof:** tests for quickload-shaped, Re-Fly-shaped and unreadable-sidecar differences (the
  last posts nothing); a driver test that
  each message of a result is posted once.
- **Registers:** `design-gui-inventory.md` gains the driver's one screen-message site with
  this message under it (OV-38); CHANGELOG line when the feature becomes
  player-visible.
- **Size:** S. **Depends on:** R3E-04, R3E-27. **PC:** no. **Risk:** low.
- **As built** (branch `mp/r3e-18-import`): counted in the export, so it is told when the new standing is
  written into the own mirror and not when it is out. In a flight it waits for the first run after it
  (`SyncMemory.Left`), and a mission that came back by then is not counted (2026-12-23, found with RACE-6). It counts missions: one of three recordings that
  is gone is `1 shared flight left the game`. A mission that is not ready is not counted, also when none of
  its last shared flights is left to carry: it was flown again and waits for its files. If it is deleted
  before they are ready, nothing is said. The driver posts
  after the export and after each part of the import (`RaceSyncDriver.Post`), 10 s each. R4-07's news of
  the firsts goes out there too, only after an import that is through.

### R3E-23 The copy worker (only with the owner's yes)

- **Change:** `RaceWorld/RaceCopyWorker.cs`: one background thread with lock-protected
  request and result queues; copies to a temp name and renames, retries with backoff
  (sleeping on the worker), streams SHA-256, lists directories; touches no Unity object,
  calls neither `ParsekLog` nor `FileIOUtils`, formats only invariant numbers; its log
  records are queued and written by the main thread. `RaceWorkerTransport` implements
  `IRaceTransport` over it; the driver uses it when present. It stops at session end (join
  with a timeout) and on quit. With the worker, a FLIGHT export also copies out.
- **Proof:** xUnit over temp dirs with an injected slow file layer (a stalled open delays
  only the worker); owner PC: S8's sync clients rerun through the worker.
- **Registers:** `scripts/background-threads-audit-allowlist.txt` entry with its rationale;
  `.claude/CLAUDE.md` InvariantCulture paragraph names the one thread (then
  `cp .claude/CLAUDE.md AGENTS.md`); lifetimes (instance state only).
- **Size:** M. **Depends on:** R3E-16, S8a, S8b, owner's yes (question 2, Q-18). **PC:** yes.
- **When:** last, after S8a and S8b (wave 11), which run after the end-to-end race (T-28).
- **Risk:** high; a thread in a mod that has none.

### R3E-24 In-game exchange check

- **Change:** `InGameTests/RaceExchangeTests.cs`, category `RaceExchange` (SPACECENTER): in
  a race save, export to a temporary shared folder, read the standing back, check every
  proof, load the public ghost through `SnapshotSidecarCodec.TryLoad`; skip naming the
  context in a single-player save.
- **Proof:** the test itself; `parsek-test-results.txt` and `KSP.log` kept as evidence.
- **Registers:** the category (SPACECENTER only) is hosted by T-29's RACE-9 (OV-09); a later
  test in it re-pins that spec's `total=` in the same pull request.
- **Size:** S. **Depends on:** R3E-18, R3E-20. **PC:** yes. **Risk:** low.
- **As built (2026-12-24, branch `mp/r3e-24-exchange-check`):** the cell is
  `WhatIsSharedIsWholeForItsReader`. The save's own exchange runs into two temporary folders, a shared one and an own
  mirror, with this player's race and join record and the settings of someone who has shared nothing yet. What is in the
  shared one is then judged by its bytes alone: the standing reads and holds as many flights as the player shares, every
  file has the proof the standing or its tree file gives it, and every flight has a ghost with parts. The folders go
  again, but for a batch that is cancelled in the middle. RACE-9's save has no flight, so there an empty standing is shared; RACE-8 (T-25) runs the category over one
  (`2026-12-24_0207`: `seq=1 flights=1 files=3 ghosts=1`).

### R3E-25 Uncounted parts, save marks and `contentDiffers` in the standing

Owner rulings of 2026-11-15 (design 7.2, 7.12): a part outside the game's counted sets, or a
counted part with changed values in a race that allows play without scoring, on the path to
a milestone's vessel makes that date score 0; a tree that differs marks every recording
made while it differs; a node bought while it differs marks the save from its date.

- **Change:**
  - Base capture (neutral names, 15.4). `FactCapture` gains `ContentTreeDiffers` and
    `ChangedPartNames` (private setters), `ContentPhysicsDiffers` and `ContentPlanetsDiffer`, and
    `NoteContentDiffers(bool treeDiffers, bool physicsDiffers, bool planetsDiffer,
    IEnumerable<string> changedNames)`, which R1-08's race session build calls after R1-20's
    check, from `RaceSession.ContentDiff` (an edit to R1-08's file; empty in a race that
    refuses differences, since such a save never loads). R3E-07's `ToolKind` gains
    `ContentDiffers = 7` (additive; an older build keeps the unknown kind number and writes it
    back, R3E-07).
    `FlightRecorder.ToolUse.cs`: at record start, when `ContentTreeDiffers`,
    `NoteToolUse(ContentDiffers, "tree", startUT)`, and the same with the detail `physics` or `planets`
    when `RaceContentDiff.PhysicsDiffers` or `PlanetsDiffer` (R1-20) was noted: such a flight scores 0
    like one under another tree, but research bought meanwhile is stock research, so neither ever
    writes a save mark. At record start and at each
    `GameEvents.onVesselWasModified` of the recorded vessel, one
    `NoteToolUse(ContentDiffers, "part:<name>", ut)` per vessel part named in
    `ChangedPartNames` (the dot form, R1-22's rule). `GameStateRecorder.OnTechResearched`
    (`GameActions/GameStateRecorder.Handlers.cs`), on a successful research while
    `FactCapture.Armed` and `ContentTreeDiffers`, calls `FactCapture.NoteSaveMark(
    "research-under-other-tree", techId, ut)` (R3E-09's member), so the mark is dated and
    kept in the race facts child (R3E-15's rule: it goes with the player through a rewind and
    comes from the save on a cold load).
  - The walk. `RaceCore/UncountedPathWalk.cs` (pure, over a neutral node shape `PathNode { Id,
    ChainId, ChainIndex, VesselGuid, VesselPid, ParentIds, Parts (name, fromUT, isClamp) }`, so the
    exporter and the import check run the same code): for each recording, its path (design 7.12):
    itself, its chain predecessors (`ChainId`, `ChainIndex`), and its ancestors through each
    `BranchPoint` up to the launch; at a merge (`ParentRecordingIds` with two or more ids) only the
    parent whose vessel is the child's by launch identity, both when both or neither match. Launch
    identity is the rule of `VesselLaunchIdentity.RecordingsShareLaunch`
    (`Core/VesselLaunchIdentity.cs:101`): the same persistent id and launch guids that do not
    conclusively differ, so two vessels built from one craft file (which share the craft-baked
    persistent id) are told apart by their launch guids, and the persistent id alone decides only
    when a guid is unknown. `RaceCore` cannot name Core's recording type, so the rule is copied over
    the `PathNode` fields and a cell pins it equal to the original on the same inputs. A node's
    `Parts` come from its ghost snapshot (from the recording's start; a merged child's snapshot is
    taken at the merge, `Controllers/ParsekFlightSplitBrancher.cs:1078-1083`) and from each
    `InventoryPartPlaced` part event at its UT (the attach,
    `Controllers/ConstructionGhostShape.cs:58-91`). Names through R1-22's `UncountedParts.Classify`
    against the race's content table and part sets; a part whose snapshot `PART` holds a `MODULE`
    named `LaunchClamp` is never counted (`isClamp`). Output per recording: one `UNCOUNTED { name ut
    why }` child per name, `why` = `outside` or `changed` (the second from the path's
    `ContentDiffers` uses with a `part:` detail, which R3E-10 leaves out of the `TOOL` children),
    `ut` = the earliest date on the path.
  - Export. `RaceExportSource.Uncounted.cs` builds the nodes from the ERS recordings (the
    snapshot through R3E-03's projection cache) and writes the children;
    `RaceExportSource.Disclosure.cs` (R3E-15's file) writes `contentDiffers` from the
    composer's `RaceContentDiff` value (R1-20's RaceCore type, handed in by R1-08's
    composer, so `RaceExport` names no `RaceWorld` type) and the research `SAVE_MARK` rows
    through R3E-09's writer. The digest includes all three.
  - Tree file key list: `recordedVesselGuid` and `vesselPersistentId` added (R3E-02's list;
    design 6.1).
  - Import check (`RaceSync.Import.cs`, R3E-18's file, when the last payload file of an applied
    standing has arrived; until then its `UNCOUNTED` children are taken as written, so the board
    never waits for a ghost file): `RaceExport/PayloadPathNodes.cs` builds the nodes from the
    copied payload bytes (the tree file's keys, the ghost snapshots through
    `SnapshotSidecarCodec.TryLoad`, the part events through the production trajectory reader),
    reached as a port `IPayloadPathNodes` that R1-08's composer puts in `SyncPorts` (`RaceCore`
    names no Recording type); the walk is rerun for the `outside` children only; a name the payload
    shows on a path but the standing does not list, or one it lists that the payload does not show,
    is treated like a changed file: withdrawn, the last good standing is in effect again, and
    R3E-19's neutral mark `FilesChanged(playerId, "uncounted-parts-disagree")`. `changed` children
    are the writer's own finding and are not checked (design 7.12). A standing at a newer race
    format is taken as its children state (design 7.8).
  - Codec: `REC { ... UNCOUNTED { name ut why } }` read into `StandingRecording.Uncounted`
    (R4's input shape), `DISCLOSURE { ... SAVE_MARK { kind detail ut } contentDiffers }`;
    all additive, no bump.
- **Proof:** xUnit `UncountedPathWalkTests` over `PathNode` lists and over `RecordingBuilder`
  trees: a part on the named recording, a chain predecessor and a split ancestor marks; a sibling
  does not; a dock marks the merged vessel from the merge and never the absorbed partner's launch;
  a dock between two vessels of one craft file (same persistent id, different launch guids) follows
  only the continuing one; a guid unknown on one side falls back to the persistent id; both or
  neither parent matching walks both; the copied launch-identity rule equals
  `VesselLaunchIdentity.RecordingsShareLaunch` on a table of inputs; an attach counts from its
  event; a clamp never; dot names with the suffix removed. `FlightRecorderToolUseTests` gains the
  tree and part cells (none while disarmed or with no difference); a `GameStateRecorder` cell for
  the research save mark (only while the tree differs). `RaceSyncImportTests` gains: a standing
  missing an `UNCOUNTED` name, and one naming a part its payload lacks, are withdrawn once the
  payload is there and carry the mark; a `changed` child is not checked. Codec round trips; a
  single-player save and a race without differences serialize byte-identical to today. Logs:
  `[RaceExport] uncounted: recordings=N parts=M`, `[RaceSync] uncounted check failed player=..
  name=..`.
- **As built, the writer** (2026-12-23, branch `mp/r3e-15b-race-facts`; todo id `MP-UNCOUNTED-IN-STANDING`).
  The import check came later, see the next item. Where the text above is wrong or silent:
  - Capture. `ParsekRaceBoot.ReconcileSession` tells `FactCapture` what differs, in the host's pass one frame
    after each load and not as the race module loads, when the game is not whole yet. A race without a content
    table never asks the install. The recorder's own handler of `onVesselWasModified`
    (`FlightRecorder.OnVesselWasModified`) looks at the parts again. It is not told of the ship an EVA engineer
    builds on, because the kerbal is the recorded vessel then, so `ParsekFlightSurfaceCapture` notes the part on
    that ship's recording when it is one of the mission's. A detail names the part, never its variant.
  - A child recorded in the background starts without `NoteToolsOnAtStart`, so it says nothing of the tree. That
    changes no date: a `TOOL` marks the whole mission (`FlightTools`).
  - `FactCapture.NoteSaveMark` and the `SAVE_MARK` rows came with this task, not with R3E-09. A stock free
    unlock (a debug action or a gift) is no purchase and is not marked here; the debug half is R3E-09's.
  - Marks and the test tooling reach the standing alike: as the exchange of a scene begins
    (`SyncInputs.SaveMarks`), so a node bought in a scene is shared from the next one on. No flight can lie in
    between.
  - The walk goes through ALL recordings of the tree, also superseded ones, and gives marks to the visible ones.
    A Re-Fly's branch point can name the replaced half (TIP) as its parent, and the kept half with the launch
    (HEAD) is before that one in its chain. What was flown in the replaced half stays out by the next rule.
  - Through a branch point an ancestor counts only up to that branch point's date. A recording can go on past a
    separation, and what its vessel took on afterwards was never aboard what had left.
  - A branch point of the type `InventoryTransfer` is no ancestry: a foreign ship that a kerbal moved a part on
    joins the tree as a child of the kerbal, and did not come from him. Every other type is followed.
  - A merge whose branch point names ONE parent (the other vessel was in no recording of the mission) is
    followed like a split, whichever vessel the parent was: it is the only flight of this mission that led there.
  - A recording lists its four earliest parts (`UncountedPathWalk.MostListed`), not all: with all of them a long
    career with part mods passes `StandingCodec.MaxRows`, and then the player could share nothing any more. The
    board needs the first date only. So the import check may hold a name the standing does not list against a
    player only when the list is shorter than that, or when the part was there before the last one listed.
  - `contentDiffers` has at most 200 characters (`StandingCodec.MaxContentDiffers`), because the window reads it out.
  - A part attached by an engineer sits in the one ghost snapshot of the whole recording, which each piece of a
    later optimizer cut has, and the event is in one piece only. So the first attach or detach of a part is looked
    up over its whole chain: attached first, it counts from the attach; detached first, from the start. What is
    stowed in an attached container comes with it.
  - Two rows are never made for one name; of two reasons at one date `outside` stands, which everybody can check.
  - Snapshots. The committed recordings mostly keep their ghost snapshot in memory. When memory has neither (the
    craft's was dropped and was the ghost too), the file that is shared as the ghost is read; when that cannot be
    read, the mission is held back (`file-missing`), because its rivals would see parts the standing does not say.
    The parts that do not count are kept per snapshot content for as long as the exporter lives.
    A mission whose files did not load is not shared at all.
  - The log line is `[RaceExport] uncounted parts: tree=.. recordings=N marked=M`, for a mission that has any.
  - `contentDiffers` of the standing, the board and the window: R6-12, "As built".
  - For the import check, when it is built: a payload does NOT show everything the writer saw. The shared ghosts
    keep no `STOREDPARTS` except a kerbal's, and a tree file holds neither replaced recordings nor the branch
    points that name one. So only a name that the payload shows and the standing does not list can be held
    against a player; a listed name that the payload does not show proves nothing, against the text above. The
    tree file has `recordedVesselGuid` for it since this task (`vesselPersistentId` was there).
- **As built, the import check** (2026-12-23, branch `mp/r3e-25-import-check`). `RaceCore/RivalImport.Parts.cs`
  (when, and what is held against whom), `RaceExport/PayloadPathNodes.cs` (the reader, `SyncPorts.Payload`),
  `RaceCore/PathDates.cs` (from when a part was aboard; the writer dates its parts there too). Where the text
  above is wrong or silent:
  - What is compared is one date per recording: the first one the files show, less 0.01 s
    (`PathDates.Slack`), against the first one of the recording's rows, whatever their `why`. The board uses
    nothing else, and the list ends after four. Listed and not shown is nothing.
  - What the reader leaves out, because the owner's game could have another answer there and nobody may be
    accused for it:
    - The craft's parts of a recording in a chain that is not provably whole. An attached part is in the snapshot
      of every piece and its event in one, and a Re-Fly can have replaced that one: the kept half then shows a part
      it never had. Whole is: the numbers go from 0 without a hole or a double, every piece is in the standing with
      its files, and the last one ends with a fate of the vessel or as a parent of an undock, an EVA, a dock or
      a boarding at its end. A decoupler or a breakup proves no end, because the ship's recording goes on.
      A part that an event places by name counts in any chain.
    - The way through a merge when the file does not say the launch of the child or of one parent. The owner may
      have known which ship went on, and the reader would follow both.
    - Branch points of a type this build does not know, and `InventoryTransfer`, as in the writer.
  - Dates of the same thing are the same on both sides: the tree file's `explicitStartUT` / `explicitEndUT` are the
    model's `StartUT` / `EndUT` in a round trip format. An optimizer cut, a clamp, a removed part and a part
    attached later go through the one `PathDates.Fill`. The slack is for borders (a part at the second of a
    separation).
  - A mission of which one file is unreadable, of a newer format, over a limit or of another flight is left out
    whole; the other missions of the standing are checked. The files were proven against the tree file as they came;
    the tree file is hashed again, because it has no sum in it.
  - When. After the look at the shared folder is concluded and the verdicts are out, for the standing in effect and
    for the last one before the end date, once all of its files are here and proven. Not without a shared folder
    at hand, not in a flight. An older standing that is kept for its dates alone (no retakes) is not checked.
  - Cost. A frame gives it 2 ms and begins no second file; one step (a file's unpacking) can take longer. The
    limits are the loader's (`RacePayloadLimits`), with at most 5000 parts that do not count per craft and 1000
    changes to it per recording. A mission of more than 100,000 of the two together is left out: comparing one is a
    single step, a tenth of a second at that size. What was read of a file is kept by its proof for the visit of the save, so
    the next standing reads only the new files; past 200,000 flights, parts and changes everything kept is let go.
  - A file can be small and still take long to unpack. Of each step above 20 ms the rest counts against its player,
    and after 2 s of it no more of their files are read for this in the visit (`rival's files are not read for their
    parts any more`). Such a standing stays in effect unchecked.
  - Remembered. `partsChecked = True` on the standing's row in `witness.cfg`, when every mission of it could be
    read; else only for the visit of the save, since a later build may read it.
  - A mismatch: the standing is withdrawn as for a wrong file (`Withdraw`) and refused under
    `files-changed:uncounted-parts-disagree` with no file at fault. That row is left out of the two places that
    clear a refusal when the right bytes are seen again (`WitnessLog.IsForParts`), so it stays over looks and
    restarts until a later standing is in effect. The window has no words of its own for it: "Files in X's
    folder were changed."
  - A standing from a development build older than the writer has no `UNCOUNTED` rows, so this check withdraws it
    in a race with a content table until that player shares again. The mode is not released, so only a test race
    can hold one.
  - Logs: `[RaceSync] parts checked: player=.. seq=.. flights=N uncounted=M ms=..`, with ` missionsNotRead=K` when
    there are any; Warn `rival's flight has a part that its standing does not say: player=.. seq=.. recording=..
    part=.. ut=..`, then the `rival's standing withdrawn` line of every withdrawal.
  - Cells: `RaceSyncImportTests.Parts.cs`. `NoMission_ShowsMoreInItsFiles_ThanItsOwnerListed` flies 120 random
    missions through the real export and reads them back. Never seen in game.
- **Registers:** the post-change checklist for the new `ToolKind` member (R3E-07's codec,
  generators); `headless_pins.toml` (`UncountedPathWalk`); `log_tags.json`.
- **Size:** M. **Depends on:** R3E-03, R3E-04, R3E-08, R3E-09, R3E-10, R3E-15, R3E-18,
  R3E-19, R1-20, R1-22. **PC:** no.
- **Risk:** medium; the walk must give the same answer on both sides of the exchange, so
  both build the same `PathNode`s and call the one `UncountedPathWalk`; a cell builds the
  nodes both ways from one exported folder and compares them.

### R3E-26 The derived public trajectory

New 2026-12-22 (sync review P1, P2). The save's `.prec` is never shared as it is: every point in
it holds the player's funds, science and reputation, which design 4.3 lists under "never shared",
and its header holds a save counter that rises at every save, so its hash changes when the flight
did not (22 of 44 changed fixture files differ only there).

- **Change:**
  - `RaceExport/PublicTrajectoryProjection.cs`: decodes the head, or the retained version whose
    hash is `PrecHash` (`SidecarVersions`), into a `RecordingTrajectoryPayload` (P6;
    `TrajectorySidecarBinary.Decode` or `TrajectorySidecarV2.Decode` by the file's layout),
    sets funds, science and reputation to 0 in the flat points, in every section's `frames`
    and `bodyFixedFrames`, and encodes with epoch 0 in the ONE layout the race's `raceFormat`
    names: layout 2 for race format 1, whatever layout the save's own file has (full review F7; a
    later recording layout then never hides a flight from a friend with an older Parsek). Only the
    shared copy is laid out anew: the save's own file is never re-encoded. Layout 2 can hold any
    format-1 recording: a flat list its sections do not give is stored as it is
    (`FlatRuleStored`).
  - `TrajectorySidecarV2.Write` gets a form that takes the payload and returns bytes, with the
    file writer calling it, so the layout stays one code path (today it takes a `Recording` and a
    path). The bytes the save's own writes produce do not change.
  - The public name is `Name64` of the derived bytes; `own/index.cfg` maps (recording id,
    `PrecHash`) to it (R3E-04), so one version is derived once per save.
  - The event lists of the file are walked once for private text (R3E's section 8 "Privacy
    leak"): a kerbal name in a part or segment event detail is dropped; the flag events keep
    who planted them (design 7.6 shows it).
- **Proof:** `PublicTrajectoryProjectionTests` for both layouts: no point of the output holds a
  non-zero value, the output is always layout 2, everything else decodes equal bit for bit (a
  format-1 source against its own payload too), two epochs of one flight give one
  name, the save's file is untouched; over the committed career fixtures (`FixtureCorpus`) no
  output holds a roster name outside the flag events; the golden format cells stay green (the
  save's own bytes are unchanged).
- **Registers:** log tags; the persistence site pins if the bytes-returning form moves a writer.
- **Size:** M. **Depends on:** R3E-02 (P6-01 to P6-05 are merged). **PC:** no.
- **Risk:** medium; the flat points of a format-2 file are partly rebuilt from its sections
  (`TrajectorySidecarV2.ApplyFlatRule`), so all three places are zeroed before the encode, never
  after.

### R3E-27 A flight that cannot be read stays as it was last shared

New 2026-12-22 (sync review P3). Without it one locked file would stop all sharing for the
session, or take the flight and its milestones off the board although the player still has it.

- **Change:** `RaceSync.Export.cs`: for every tree that R3E-02 reports not ready (inert for this
  load, or holding a recording that is dirty or whose hash is malformed), the previous own
  standing's `TREE` row, its `REC` rows, and every milestone, leftover, flag and name row that
  names a recording of it, are written into the new standing unchanged, `since` included. The files
  they name are in the own mirror already. A tree that was never shared and is not ready is left
  out until it is. Readiness is judged per recording and applied per tree, because one tree is one
  file. Only a real discard, a rewind before the flight or a merged Re-Fly removes a row: a tree
  neither in the effective set nor on the not-ready list is gone. A block task that lands later
  (R3E-11, R3E-14) adds its rows to the carry. One Info line per export that carried anything
  (`[RaceSync] carried trees=N reasons=..`).
- **Proof:** export, lock one sidecar, cold load, export again: the standing is equal and the
  digest unchanged, so nothing is written; the same with a second, new flight: the new flight is
  in, the locked one unchanged, its milestones keep their `since`; a discarded tree leaves; the
  file readable again: the live rows return with the old `since`.
- **Registers:** none beyond log tags. **Size:** S-M. **Depends on:** R3E-04. **PC:** no.
- **Risk:** medium; a carried row must never outlive a real removal, so the test matrix is
  {inert, dirty, gone} x {shared before, new}.
- **As built** (branch `mp/r3e-27-carry-shared`; todo id `MP-SHARED-STAYS`; `RaceSync.Carry.cs`), where the
  text above is wrong or silent:
  - **What each reason does.** "Carried" is for a mission the newest own standing lists; one that was never
    shared is left out in every row below until it can be read.

    | Reason | What it means | A shared mission |
    | --- | --- | --- |
    | `inert` | set aside at the load: a file locked or damaged, or another build's | carried, without the flights a merged Re-Fly replaced or a rewind retired |
    | `files-dirty` | the next save writes it; also a mission just flown on or just re-flown | carried, without the flights that are out of ERS |
    | `not-merged` | flown on, waiting for its merge or discard, and its committed flights are away or one of them was lost at the load (below) | carried whole: which flights stay is not known before the merge |
    | `no-trajectory`, `no-ghost`, `file-missing`, `file-unread`, `write:...` | a file is not there, is held or could not be kept; can pass | carried, without the flights that are out of ERS |
    | `trajectory-...` and `ghost-...` (unreadable, a bad number or orbit, no parts), `too-large`, `bad-time`, `unsafe-id`, a tree file with a text or size no reader takes | damaged or unfit for good | the same, for good |
    | in no list | discarded, or not in the older save that was loaded | gone |
    | `re-fly` | an open Re-Fly; nobody knows what stays | the whole export waits (7.5), as before |
    | `no-race-file`, `own-mirror:...`, `frozen:...` | nothing can be written now | the whole export waits, as before |

  - **A flight that is gone leaves also from a mission that is held.** "Unchanged" would have kept a flight
    that a Re-Fly replaced, or that an older save does not have, for as long as another file of its mission
    is damaged. So the source says which flights are left (`PublicTreeNotReady.FlightIds`; null when it
    cannot tell), and the `REC` row and the name of any other one are not repeated. The `TREE` row stays
    as it is: the reader takes only the flights that have a `REC` row (R3W-03). A committed row of a race
    save is never merged into another one later (split rules version 4), so an id that is missing is a
    flight that is gone. With none of its shared flights left the `TREE` row goes too.
  - **A mission that a save holds twice.** A save made while a committed mission is flown on holds it as it was
    and as it is flown. A load that cannot read an older file drops that flight from the committed copy
    alone (`ResolveUnreadableSidecarSetAside`), while the other copy keeps it
    (`Recording.SidecarUnreadableKept`) and the merge reads the file again. The committed copy then looks
    ready, so the source asks the other one (`EffectiveState.HasFlightKeptForMerge`: waiting for its merge,
    parked beside an active one, or being flown) and names the mission `not-merged` before any other reason.
    With healthy files such a mission is shared as before. When the file is damaged for good the merge drops
    the flight, and then it leaves. A flight that both copies drop, which is the first one of the mission
    or the one that was being flown, leaves at once: the save has lost it.
  - **Between a Re-Fly's merge and the next save** the mission is `files-dirty`. A flight that the Re-Fly replaced
    whole has left, and the new one is not there yet, so rivals see neither end. When the Re-Fly splits a
    recording that spans the rewind point, the kept first half has the original id: its carried row still
    names the whole old trajectory, so rivals see the old end until the next save.
  - **The carried files are checked** before a standing is written: each is in the own mirror under its name
    with the bytes it is named after, the tree file by its proof. The bytes are read once a game
    (`SyncMemory.Verified`). One that is missing or other holds the whole export as before,
    `shared-tree:<reason>:<file>:<fault>` with the fault `not-found`, `other-bytes` or `io:...`. A missing
    one comes back from the shared folder at the next load (R3E-29); one with other bytes does not. While nothing is new,
    nothing is held.
  - **A carry is no change**: it has no entry in `FirstSeenUtc`, so it dates nothing, and a state that is
    carried whole has the digest of the standing it repeats. The waiting flight of a carried mission keeps
    its own entry when another change goes out, and also while the mission cannot be asked for its flights
    (`not-merged`).
  - **The log line** comes in every run that gets as far as comparing, so also with `nothing new`: it says
    each reason once, `[RaceSync] carried trees=2 reasons=files-dirty,inert`.
  - **For R3E-11 and R3E-14:** a block's rows of the flights in `CarriedRows.Recordings` are taken over from
    the newest standing in `Carry` and added in `AddCarried`, in the order the block's writer has them in.
  - **For R3E-17:** a carried mission can hold a flight that no standing lists yet (flown on, then dirty). It
    counts for (b) like any other; only what is carried unchanged does not.

### R3E-28 The self-proof line of a standing

New 2026-12-22 (sync review P5). `ConfigNode.Parse` returns a normal node for truncated text, and
the proof of a standing is only in the NEXT standing, so a half-arrived file could be applied, and
the full one then marked "changed" against an innocent player. Lands in R3E-04's pull request.

- **Change:** `StandingCodec.Write` ends the file with one line, `// parsek-proof <length>
  <64 hex>`: the byte count and SHA-256 of everything before it. `TryRead` checks it before it
  parses. Missing or wrong means "still arriving": the file is not applied, not witnessed, no
  mark is set, and the previous standing stays (R3E-18). The tree files and payload need none:
  their proof is in the standing.
- **Proof:** a standing cut at every line boundary and inside a number is "still arriving"; a
  good one reads; the proof line survives the `ConfigNode` reader as a comment.
- **Registers:** part of golden `v5`. **Size:** S. **Depends on:** R3E-01. **PC:** no.
- **Risk:** low.
- **As built** (with R3E-04): `StandingCodec.WithProof` adds the line and `TryRead` refuses with
  `still-arriving` before it parses. A file that is no standing at all reads the same way, since
  nothing tells it from a half one. The writer uses one line end (LF), and a sync program that changes
  line ends would make every standing unreadable, which is right: its bytes are what the chain proves.

### R3E-29 The own shared history comes back from the folder

New 2026-12-22 (full review F3; design 7.2 and section 9 promised it and no task built it). A
player who moves to a new PC and copies only the save, or deletes `Parsek/Race/`, would otherwise
share every date as new, and in a "no retakes" race lose each first a rival has seen since.

- **Change:** `RaceSync.Rebuild.cs`: before the first export of a session, when the own mirror
  holds no standing, or none as high as the highest one in `players/<own id>/`, every own
  standing the folder has is copied into the own mirror oldest first, with its files, through
  the transport. Each must be whole (R3E-28), carry the own `playerId` and fit the chain: its
  `prevSeq` names a standing with the hash it states, or one that is no longer in the folder.
  R3E-21 prunes older standings, so such a gap is the normal shape of a long race and fits
  ("history incomplete", R3E-19); only a `prevSeq` that IS there with another hash does not. The
  copy stops at the first that does not fit, and that one is treated as an unknown file by R3E-20. The
  own index is rebuilt from what was copied. No export and no heal runs until this is done: R3E-20
  would otherwise answer the player's own old files as a stranger's. A folder that is out of
  reach holds the first export of a mirror that is empty although the race mark says the player
  has shared before (`lastStandingDigest` in `local.cfg`; when `local.cfg` is gone too, whenever
  the mirror is empty and the save has committed flights) and the status says so. One Info line,
  `[RaceSync] own mirror rebuilt: standings=N files=M through=S`.
- **Proof:** `RaceSyncRebuildTests`: the local folder deleted: every date keeps its `since`, the
  next number follows, the heal puts nothing back and posts nothing; the folder offline: nothing
  is exported until it is back; a changed standing in the middle: the good ones before it are taken;
  a folder pruned by R3E-21 (kept: some old `since` standings and the last 20): every one is taken;
  R6-11 gains the "no retakes" row (a new PC loses no first).
- **As built (2026-12-23):**
  - **When:** it belongs to the first questions of a poll (`RaceSync.IsAsking`), so a run says `asking` until it is
    done, and the export sees the whole mirror. It ends for this visit of the save (`SyncMemory.HistoryIsHere`)
    once the mirror held all that the folder has. What comes after that is from another PC that plays the same save
    now: `shared-newer:` holds this one until R3E-20's fresh standing after it.
  - **A save from an older backup** goes the same way: only the standings that the mirror lacks are asked for.
  - **Judged before it counts:** a standing arrives in `incoming/own/`, and goes to `own/standings/` when it is whole, this
    player's and does not contradict the one before it. The oldest first, so a cut leaves a mirror to go on
    from. `prevSeq = 0` contradicts nothing: its writer could read none of the older ones. The first that does not
    come or fit ends it for this poll (`own mirror not rebuilt past:`, once), and the next poll tries again.
  - **The files of flights and missions** that `KeepRule` keeps are then asked for where the own mirror lacks them, at
    the first poll of every visit, so it also mends a mirror that lost one. They hold nothing up: what does not
    come is derived again. The index's notes of what they were derived from are not brought back.
  - **`race.cfg`** is put back from the shared copy when the save's own does not read. The session holds the
    race's settings from the next scene on.
  - **The hold is `own-history`:** the mirror is empty, this player shared before, and the folder does not answer.
    "Shared before" is the digest in `local.cfg`; `not-known` stands there when `local.cfg` was lost, also after Settings made
    it anew. An empty mirror no longer reads as "nothing new" by that digest.
  - **It also holds while the folder may still be arriving** (added after the review). A new PC's sync program
    brings the files one by one, and a standing written in between would take a number that is given out. So
    the save itself remembers the highest own number that was in the shared folder: `SHARED { through }` in the
    race scenario node (`RaceSharedMark`, the first `IRaceScenarioChild`, with its `LoadReconcilePolicy` row). While
    the mirror ends below it nothing is exported, and every poll asks again. A save that is older than the last
    share catches up from the folder: a number that is there and in the own mirror too was shared. One that is
    only in the folder can be anybody's file and raises nothing. Three days after the folder first
    answered without them (`RaceSync.HistoryArrivesIn`, `historyAwaitedSince` in `own/index.cfg`) it goes on with what is
    there, with one WARN: nobody has the rest. Not noticed: a standing that went out after the last save was
    written, or before this build. Its number may then be given out twice; R3E-20 renumbers the own one.
  - **The own join record** (`own/player.cfg`) comes back with the first look too, if it is this player's: the import reads it.
  - **An `own/index.cfg` that another program holds open** is asked for again at every run and not written until
    then (`own-index:`): it alone knows the dates of deleted standings.
- **Registers:** log tags; `RaceSyncDriver.cs` order of steps.
- **Size:** S. **Depends on:** R3E-11, R3E-16, R3E-18. **PC:** no.
- **Risk:** medium; it writes what the player's history is, so it accepts only a whole chain.

### R3E-30 A shared file cannot unpack to more than it says

New 2026-12-22 (second review). `SnapshotSidecarCodec` checks the declared length of a snapshot (16
MiB at most) but its `Decompress` copies the whole stream into memory first and compares after,
so a small file that declares little can unpack to gigabytes and take the game down.
`TrajectorySidecarV2` already stops one byte past the declared length.

- **Change:** `SnapshotSidecarCodec.Decompress` reads in chunks and stops one byte past
  `expectedLength`, as `TrajectorySidecarV2.Inflate` does, then refuses with the mismatch reason it
  has today. The format-1 `.prec` is not compressed, and a race shares layout 2 only (R3E-26). A
  neutral base change with a use in single player too (a damaged file).
- **Proof:** `SnapshotSidecarCodecTests`: a stream that unpacks to 64 MiB behind a declared 1 KB is
  refused and no more than one chunk past the declared length is held; every committed fixture
  still loads; `TrajectorySidecarV2`'s own cell stays green.
- **Registers:** none. **Size:** S. **Depends on:** nothing open. **PC:** no. **Risk:** low.
- **As built** (`595e68138`, #3440): simpler than planned. `TryInflate` fills one buffer of the
  declared length and then asks for one byte more; there are no chunks and no second copy, so a
  normal load also needs less memory. Todo id `MP-SNAPSHOT-UNPACK-LIMIT`.

## 5. Parallel tracks

| Track | Tasks | Notes |
|-------|-------|-------|
| Any time | R3E-30 | one Recording file, no race code |
| Core export | R3E-01 with 02 (after R1-10) -> 03 and 26 side by side -> 04 with 28 -> 27 | they share `RaceSync.cs`, `PublicState.cs`, `RaceExportSource.cs`; R3E-04's golden `v5` may follow as its second pull request |
| Base facts | R3E-07 and R3E-12 at once (no dependency); R3E-06 when R1-04 and R1-08 land; then R3E-08 (needs 06, 07), R3E-13 (needs 06, 12), R3E-09 (needs 08, 15) | run beside the core track from day one; 07 and 12 are merged |
| Blocks | after 04: R3E-10, 11, 14, 15, 22 together | each adds a `RaceExportSource.<Block>.cs` partial and one codec block (R3E-14 two: `LEFTOVERS` and `FLAGS`); they touch `PublicState.cs`, `Standing.cs` and `StandingCodec.cs` with small additive edits, so merge them one at a time |
| Exchange | after 04 (with T-02 and R1-10): R3E-16 -> 17 (also after 27 and R1-25); 16 -> 18 with 22 (with T-16, after 27) -> 19 (with T-18) and 29 -> 20; 21 after 11 and 18; 23 after 16; 24 after 20 | R3E-17 and R3E-18 can run together |
| Counted parts | R3E-25 after 09, 10, 15, 19 and R1-20, R1-22 | edits `FactCapture.cs`, `FlightRecorder.ToolUse.cs`, `GameStateRecorder.Handlers.cs`, the standing codec, `RaceExportSource.Disclosure.cs` and `RaceSync.Import.cs`; lands after the block tasks and R3E-19 |

Hot files that force an order: `RaceSync.cs` and `RaceSyncDriver.cs` (01, 02, 04, 16, 17, 18, 20,
22); `PublicState.cs`, `Standing.cs`, `StandingCodec.cs` (the block tasks and R3E-09);
`Recording.cs`, `RecordingTreeRecordCodec.cs`, `RecordingOptimizer.cs` (R3E-07, and any other slice
that adds recording fields); `GameAction.cs` and the ledger switch files (R3E-12);
`ParsekScenario.VesselLifecycle.cs` (R3E-13); `Fixtures/FormatGolden/` (R3E-04's `v5` after R1-12's
`v4`); R1-08's `RacePorts.cs`, `RaceFolder.cs`, `RaceTimestamp.cs`, `RaceIds.cs` (R3E-01) and
R1-10's `RaceFolderCheck.cs` (R3E-01),
`RaceExchangeTests.cs` (R3E-01, R3E-24), each after its R1 task; `Config/FactCapture.cs` (R3E-06,
09, 15, 25); `RaceSync.Import.cs` (R3E-18, 25); `LoadReconcilePolicy.cs` (R3E-15); `lifetimes.toml`
and the reset allowlist (R3E-06); the threads allowlist (R3E-23).

## 6. Tests and proof

- **xUnit, pure (`RaceCore`):** hash, time, file names, paths, standing codec (read, write,
  round trip, refusals, culture; the `ToolsFromUT` / `ToolIds` view's tests land with
  R6-01), digest, milestone
  table, keep rule, witness, every `RaceSync` stage against R1-08's in-memory `IRaceFolder`
  + `FakeRaceTransport` (R3E-16's tests, over T-02's `FakeSyncedStore`) + T-02's
  `FakeClock`, with shared folders built by T-16's `RaceFolderBuilder` (OV-17). They prove
  the protocol of 6.3 and 7.15 without a game.
- **xUnit, loopback:** `RaceSyncLoopbackTests` runs two or three players for many ticks on
  T-18's two-machine simulator with offline windows, edits, prunes and late joins (OV-19);
  it proves that no tick applies a changed file, every player converges on the others'
  latest complete standing, and no standing names a missing file. Its self-heal case (a
  player's shared subfolder edited or deleted between ticks is put back) depends on R3E-20
  and lands with it.
- **xUnit, export over the real model:** `RaceExportSourceTests`, `OwnPayloadReaderTests`,
  `PublicGhostProjectionTests` with `RecordingBuilder` / `VesselSnapshotBuilder` state in
  `RecordingStore` and the ledger (`[Collection("Sequential")]`, reset calls). They prove
  ERS / ELS are the only reads and the not-ready rules.
- **xUnit, base additions:** A1 collector, A2 row type switches and capture decision, stand
  query table, A3 codec / merge / split / clone, the debug-completion fact, the save marks
  (R3E-09, R3E-25), the `ContentDiffers` tool use and the part path walk (R3E-25); plus
  byte-identity of a single-player tree and ledger with the feature compiled in.
- **Golden:** the `v5` folder through `FormatGoldenRaceExchangeTests` and the three gate tests;
  R3E-04's cells in R1-03's `RaceFormatPinTests`.
- **In-game (owner's PC):** one scene per category (OV-09), hosted by T-29, T-35 and T-36:
  `RaceFacts` (FLIGHT, RACE-10: A2 and A3 capture, R3E-08, 09, 13),
  `RaceFactsTrackingStation` (TRACKSTATION, RACE-11: R3E-13's terminate) and `RaceExchange`
  (SPACECENTER, RACE-9: R3E-01's folder cell, R3E-24). They prove the stock events behave
  as the VERIFY items assume.
- **Owner's PC, not automated:** one two-machine session over a real sync client; at the end,
  after T-28, the S8 measurements and the worker over Dropbox, Google Drive and OneDrive
  placeholders (R3E-23).
- **Harness:** no lane of its own; the whole-save isolation lane is T-27 (RACE-4), the
  two-player lanes are T-28 (RACE-6) and T-32 (RACE-7), driving two race saves through T-19's
  `RaceCommand action=sync|offline|online`; the in-game categories ride the hosts of T-29,
  T-35 and T-36.

## 7. Gates and registrations

- **Architecture map:** a new file's module is the folder it is created in
  (`Source/Parsek/<Module>/<Name>.cs`); no `modules.toml` edit places it, and a file in the root
  of `Source/Parsek` reds the arch suite. One module registration: `RaceExport`, with its first
  file in R3E-02 (rule, features layer, atlas summary, 20 edges). Every other file sits in an
  existing module folder: `RaceCore/` (R1-03's rule), `RaceWorld/` (R3W-02's rule),
  `Config/FactCapture.cs`, `Rewind/EffectiveState.*.cs`, `Recording/FlightRecorder.*.cs`,
  `GameActions/`, `Patches/`. Re-pin knot, layer and facts pins only in a change that moves
  them.
- **Layers and forbidden edges:** `RaceExport` names only `RaceCore`, floor, Recording
  (paths, codecs, `Recording`), Rewind (`EffectiveState`), GameActions (`GameAction`,
  `CommittedMilestoneReach`), Missions (`MissionStore`, `VesselIdentity`); never Controllers
  (hence `EffectiveState.HasActiveReFlySession`). `RaceWorld` names no Recording type in this
  plan's files. Base files name nothing of the race (`FactCapture` is neutral).
- **15.4 grep gates (R1-06 creates them):** no `*Store` in `RaceCore`; no own-model writer in
  the race modules; no `RecordingStore`, recorder, pending slot or commit / discard service in
  race files.
- **Headless:** `RaceCore` stays leak-free; `headless_pins.toml` unchanged.
- **Uncalled-method ratchet (second-pass A1, third-pass A5):** every task lands only
  members its own production code (the driver's start, tick and log lines, the capture
  sites, the export) or its own in-game cell reaches; an xUnit test alone makes nothing
  live. A member with a later first caller is
  specified and lands there: `TestToolingUsed`,
  `NoteTestTooling` (R3E-08); `IRaceTransport`, the `Transport` slot, the streaming hashes
  and the shared layout (R3E-16); `ChangeToken` (R3E-17); the rival cache paths (R3E-18);
  `witness.cfg` (R3E-19); `RequestProof` (R3E-20); the driver's posting of
  `SyncResult.Messages` (R3E-22); the codec's `ToolsFromUT` / `ToolIds` view (R6-01);
  `RequestSyncNow` and `TickKind.SyncNow` (R4-09); the `VesselEnded` row builder (R3E-13);
  `FactCapture.NoteSaveMark` (R3E-09, its first caller); `NoteContentDiffers` and
  `IPayloadPathNodes` (R3E-25).
  `RivalStandingVerdict` and `Standing` are fields only. R3E-01's `List`, `Exists`, `Move`,
  `Delete` and short id are live through its `RaceExchange` cell (ruling A5), and
  `RacePaths.LongestExpected*` through R1-10's `RaceFolderCheck` call site it updates.
- **Statics:** one new static type (`FactCapture`, `save` lifetime, cleared by the reset,
  written only by itself, restored from R3E-15's race facts child through R1-03's hooks).
  Everything else is instance state held by the session.
- **Background threads:** one allowlist entry in R3E-23, only with the owner's yes.
- **ERS / ELS gate:** no allowlist entry.
- **Save format:** no row and no bump here: R1-12 registers `race-link` and `race-exchange` and
  writes `v4`; R3E-04 adds golden `v5` at `race-exchange = 1` and cells in R1-03's
  `RaceFormatPinTests` (OV-15, OV-16); the `FLAGS` block, `vtype`, `TOOL` and `DEBUG_COMPLETION`,
  `SAVE_MARK` and `UNCOUNTED` rows, `contentDiffers`, the `recordedVesselGuid` and
  `vesselPersistentId` tree keys and `ToolKind.ContentDiffers` are additive keys; A2 and A3 are
  additive (no bump); the post-change checklist for R3E-07 and R3E-12; R3E-15's
  `LoadReconcilePolicy` row for the race facts child (OV-28).
- **GUI gates:** no new surface. Screen messages: one site, the driver's (R3E-22), the one
  producer of race messages (OV-38); the heal and two-computers messages (R3E-20), the "left
  the game" message (R3E-22), the clash note and the "joined the game" message (R3E-18),
  R4-07's holder changes and R6-08's end-of-race messages are listed under it in
  `design-gui-inventory.md` (README, "Race screen messages", lists every race message).
- **Logs:** tags entered in R1-06's tag list (OV-57); `scripts/arch/log_tags.json` refreshed
  (report-only) when a task adds a tag.
- **Docs per commit:** `docs/dev/todo-and-known-bugs.md` entries for the gaps of section 9
  that stay open; CHANGELOG only when a race player can see the effect; `.claude/CLAUDE.md`
  (and `AGENTS.md`) only for the worker exception and a "Key source files" pointer to the
  exchange once R3E-04 lands.

## 8. Risks

- **Export churn from the epoch.** Settled by R3E-26: the public file carries no epoch, so a
  save that rewrites a `.prec` with a new counter changes no public name.
- **Main-thread stall and sync program behaviour.** S8 runs last (owner, Q-03), so R3E-16
  to R3E-22 are built before any sync program is measured. Three risks, each named in S8a's
  question list too:
  - on-demand placeholders: a cloud-only file whose first open blocks while the client
    downloads it, or an offline share that hangs an open for seconds (15.9). Mitigation:
    no import in flight; R3E-16's attribute check finds a file marked as a placeholder,
    asks the sync program to keep it on the PC, and opens it only when that did not help,
    only at an import tick outside flight, with its open time logged, and never skips it for
    good; a per-poll time budget; the setup dialog says to keep the folder on this PC (R1-15,
    R1-17); the stall of an open is the accepted risk until S8 and R3E-23;
  - conflict copies: a client writes a renamed copy beside a file two machines changed.
    Mitigation: the import reads exact names only (R3E-18), so a conflict copy is never
    parsed;
  - small-file throttling: a client uploads a burst of small files slowly or out of order.
    Mitigation: payload before standing on the way out, and on the way in a standing whose
    named files are not all listed stays "still arriving" and is retried (R3E-18, edge
    case 1), while the newest complete one is in effect; S8a measures how long a burst takes.
- **Privacy leak in a payload.** The `.prec` and the public ghost could carry a kerbal name or
  another private value. R3E-03 writes a kept list, R3E-26 derives the
  trajectory, and both scan their output over the career fixtures for every roster name.
- **False vessel ends.** Scene unload fires destroy events; R3E-13 hooks `Vessel.Die` and an
  in-game test leaves and re-enters flight expecting zero rows.
- **A missed ledger switch** for `VesselEnded` (eleven sites). The enumeration test reds.
- **ConfigNode text.** Vessel and mission names with `//`, braces or newlines may not round
  trip in a `.pstd`. A codec test with hostile names; such characters are escaped or the name
  is dropped with a log line.
- **Golden folder collision.** Settled by OV-15: R1-12's folder comes first (expected `v4`)
  and R3E-04's next (expected `v5`); each takes the next free number when it lands, and if
  main takes a number first the branch renumbers at the next merge of main (README rules 5
  and 10). The coverage gate names any missing version.
- **Two machines on one player** fight through the heal; the fight stop of R3E-20 and the
  edge-case-3 warning make it visible.
- **Witness loss.** A deleted cache restarts the witness log (section 9 of the design); the
  receipts of other players still show disagreements.
- **Clock skew.** A stamp is a reading of the PC clock as it is; a wrong clock dates only the
  standings of that evening wrongly, and the next start with a right clock writes a new one
  (R3E-04).

## 9. Corrections and gaps

1. **Ghost payload is always derived.** 4.3 never shares the roster, but a separate-mode ghost
   snapshot is a full vessel node whose parts carry `crew` values (`Recording.cs:433`,
   `CrewReservationManager.cs:53`). So every ghost payload is a stripped projection, not the
   save's bytes, and 6.3's "take each hash from the sidecar version" holds for `.prec` only.
2. **"Parts only" is undefined** (6.3). The plan strips `crew` and keeps parts, modules and
   resources; VERIFY against a real snapshot that nothing else private remains.
3. **`REC ... hash` is one field but a recording has two payload files**, and each needs a
   16-hex name and a SHA-256 proof. The plan writes `prec`, `precProof`, `ghost`,
   `ghostProof`, and `TREE { id hash proof }`. Since 2026-12-22 the SHA-256 of a payload file is in
   ONE place, the `PROOFS` node of its tree file; the row keeps the names, and the standing proves
   the tree file.
4. **The chain needs `prevSeq`.** With pruning, `prevHash` alone cannot tell "history
   incomplete" (the named standing is gone) from "chain broken" (a different file has that
   seq). The plan adds `prevSeq`.
5. **`IRaceTransport` cannot list or hash** in 15.3. Copy-out needs the folder's highest seq,
   import needs the standings list, heal needs proofs of shared files. The plan adds
   `RequestListing` and `RequestProof`. Settled: R3E-16 declares the port with its adapter and
   its slot in `SyncPorts`; R1-10's `IRaceSharedFolder` stays the setup's port (R3E-16 as built).
6. **`IRacePayload`'s adapter is split.** 15.3 places it in `RaceWorld` "over the save's
   sidecar versions", but reading the save's sidecars is reading the own model, which only
   `RaceExport` may do (15.2), and `RaceWorld` may name Recording only in its loader. The own
   half is in `RaceExport`; the rival-cache half is R3RW's. Settled: the port is
   `IRacePayload`, its rival read half R3W's (OV-37).
7. **A3's date rule reaches back inside one recording.** "A recording of its tree that begins
   at or before that date carries a tool" marks a date even when the tool was first used
   after it, contradicting "a tool used later does not reach back" (7.12). The plan stores
   the first-use UT per tool so R4 can use "tool UT <= date, same tree". Settled: the wire
   form is `TOOL` children with `ut`, and the codec derives `ToolsFromUT` and `ToolIds`
   (OV-32, DC-079).
8. **"Test tooling ran, for good" has no home.** It is a save-level fact; the plan keeps it in
   `FactCapture`, persisted on R1's race scenario node, and also marks flights recorded while
   it ran. A load from before it ran loses it; acceptable for a disclosure fact. Settled:
   key `testTooling`, member `TestToolingUsed`, persisted by R3E-15 through R1-03's child
   hooks (OV-28, DC-008).
9. **A2 lives in the ledger.** 6.2 says the ledger types gain nothing; A2's home was left to
   this plan. A new additive `GameActionType` follows ELS (tombstoned with a superseded
   flight), deduplication and the committed-future rules for free, like `VesselRecovered`.
   It is an enum member, not a new field on existing rows.
10. **A2 after a rewind.** A `VesselEnded` row is a committed fact like a recovery row; after a
    rewind before it the vessel stands again locally, yet the standing still ends its
    leftover there. The plan accepts this; VERIFY what single player does with a recovery row
    past the rewind UT and match it.
11. **The design's "destroyed outside a recording" needs a real-destruction signal.** Destroy
    events also fire on scene unload and quit (`GhostTrackingStationPatch.cs:225`); the plan
    hooks `Vessel.Die` (VERIFY).
12. **Milestone rows tagged to a flight outside ERS** are not covered by edge case 12. The plan
    drops them (logged) rather than crediting a different flight; VERIFY whether rewind-retired
    recordings leave such rows.
13. **Temporary files in the shared folder.** `FileIOUtils` leaves `.tmp` and `.bak.<guid>`
    names (`FileIOUtils.cs:61`, `:548-627`) that sync clients upload; the strict grammar
    ignores them, which the design does not say.
14. **`FileIOUtils` cannot serve the worker.** It logs through `ParsekLog` and has no retry
    (`FileIOUtils.cs:256-627`); the worker keeps its own small copy routine.
15. **Edge case 3 versus self-heal.** Two machines writing one player would heal over each
    other forever; 7.15 says put back, edge case 3 says only warn. The plan stops after the
    second put-back of one file and says so on screen. Settled: question 1, answered
    (owner, 2026-11-15).
16. **Unpublished standings colliding with an unknown same-seq file** (an own standing written
    offline while another machine published that number) is not covered. The plan renumbers
    the unpublished tail; it was never seen, so no receipt names it.
17. **Grace period** for pruning is unnamed in 6.3; the plan uses 3 days of real time.
18. **Export in flight** with the main-thread transport would touch the shared folder from a
    Unity callback; the plan writes the own mirror only and copies out after the flight.
19. **The commit tick has no event.** `MergeDialog.OnTreeCommitted` is a static delegate field
    (`MergeDialog.cs:73`) that `ParsekFlight` adds to (`ParsekFlight.cs:1194`); another adder
    would be a static written by another type. The plan polls the committed recording ids and ledger
    action ids (R3E-02's `ChangeToken`; first planned as the cached list instances, which every
    `OnLoad` renews).
20. **The Re-Fly check needs a Rewind-side read.** The marker accessor is in Controllers
    (`SessionSuppressionState.cs:50`); the plan adds `EffectiveState.HasActiveReFlySession`.
21. **`raceFormat` has two writers.** R1's `race.cfg` carries `raceFormat` too; there is one
    `SaveFormat` row and one golden folder. The plan registers the row in R3E-04 with
    `race.cfg`, `player.cfg` and standings in the folder; R1 should not register it first.
    Settled the other way: R1-12 registers both rows at 1 and writes its golden folder; R3E-04 registers
    nothing, bumps nothing and adds its golden folder with a standing, its payload and an own
    mirror (OV-15, DC-122).
22. **Tree payload shape** is not in the design; R3E-02's `RACE_TREE` key list must be agreed
    with R3RW's loader, including `sidecarEpoch`, which the `.prec` reader checks. Settled:
    the tree is exported in the production `RecordingTree` node shape through the production
    writer, with the terminal and endpoint keys, on one key list agreed with R3W-03 in
    R3E-02's pull request (OV-35). Since 2026-12-22 without `sidecarEpoch` (item 24).

Changed by the review of 2026-12-22 (the merged main read against this plan):

23. **The `.prec` is not shared verbatim.** It holds money, science and reputation in every
    point. R3E-26 derives a public file; item 1 above now holds for every payload kind.
24. **A public name changed when the flight did not** (the epoch in the header). Same task; the
    tree file omits `sidecarEpoch`; `SidecarEpochAdvancePending` no longer blocks an export.
25. **One unreadable flight stopped or emptied the share.** R3E-27 carries it forward; item 12
    does not apply to a carried tree.
26. **A Mission Rewatch puts the whole save folder back** (`RewatchReturnPoint.ListFolder` lists
    every file, `Parsek/Race/` too), so a standing shared during one would be lost from the own
    mirror and read as a second computer's. R1-25 freezes the race for the visit, and R3E-17 asks
    it. `Parsek/Race/` stays in the rewatch copy: nothing changes there during the visit, so the
    return finds it unchanged and leaves it alone (R1-25 has the trace).
27. **A half-arrived standing parsed as a whole one.** R3E-28.
28. **The standing grew with the career.** The two long proofs of each recording moved into its tree
    file; the rows themselves stay in the standing (R3E-01), so the board needs one file. A first
    answer moved the rows as well; the full review undid that, because every board check would
    then have waited for tree files.
29. **One flight of a newer format hid all of a rival's ghosts.** Format and generation are per
    recording (R3E-01, R3E-18, R3W-03), and a race shares one layout for its whole life (R3E-26).
30. **`NextStamp` moved every later stamp after one wrong evening** (R3E-01, R3E-04, R6-03).
31. **The final board could miss a counting share** nobody fetched (R3E-18).
32. **A cheat's mark and the cheat could part after a rewind.** Derived from the ledger rows
    where there are any (R3E-09), kept through a rewind where there are none (R3E-15).
33. **Main files `VesselTerminated` itself**, refuses hack gravity, files cheat currency as
    ledger rows and turns the stock teleport buttons into a test mode (3.6): R3E-08, R3E-09,
    R3E-13 and R3E-14 follow.

34. **What the full review of 2026-12-22 added** (its F numbers): the newest complete standing
    applies and a half-sent one holds nobody back (F1, R3E-18); no import before the own flight is
    out (F2, R3E-17); a date keeps its first `since`, the own history comes back from the folder, a
    look at an old save withdraws nothing (F3, R3E-11, R3E-29, R3E-17); `race.cfg` is put back by any
    game (F5, R3E-20); the two-computers stop has a way out (F6, R3E-20); a race keeps its format and
    layout (F7, R3E-01, R3E-04, R3E-26); the board does not wait for ghost files (F8, R3E-18); the
    stamp of the tick that saw the change (F14, R3E-04).
35. **What a second review of the same day added:** a refusal is remembered over a scene load
    (R3E-19, R3W-05); a limit on a file's size and on what it unpacks to (R3E-18, R3E-30); a flight
    flown blind is never "seen first" (R3E-17, R6-02); the first sync of a long race runs every frame
    and shows how far it is (R3E-16, R4-09).
36. **What the reviews of the plan itself corrected (2026-12-22):** "something changed" is judged by
    content, not by list instances, so a scene change does not release a held withdrawal (R3E-02,
    R3E-17); a refusal ends when the file at fault is repaired (R3E-19, T-37); a stamp is never older
    than anything in its standing (R3E-04); a pruned gap fits the own chain (R3E-29); a late file
    with an early join time takes nobody's seat (R1-09, R3E-18); ids from shared files pass a
    stricter check before they name a file (R3E-01).
37. **What the PC review of the same day added:** finite numbers and a row limit (R3E-01); the pinned
    shape of the tree file with its child nodes (R3E-02); `LOOK` in the digest (R3E-02); no import
    while the whole export is held (R3E-17); one copy-out on the way to the main menu (R3E-17); the
    waiting states (R3E-16); rival text is cleaned (R1-11, R3E-18); a copied save pauses (R3E-20).

## 10. Questions for the owner

1. **The same player plays one race on two computers at once.** Each game puts back the files
   the other wrote, so they keep overwriting each other. Options: (a) keep putting files back
   every time (as 7.15 says); (b) put back twice, then stop and say on screen "your race
   folder is being written from two computers". Recommendation: (b); it ends the fight and
   tells the player the cause.
   Answered (owner, 2026-11-15): (b).
2. **The background copy worker (15.9).** Shared folders on cloud drives can freeze the game
   for seconds when a file is opened the first time. Options: (a) allow one background
   worker that copies files and checks them, an exception to the "no threads" rule;
   (b) keep everything on the main thread, with copying paused during flights and a possible
   freeze in the Space Center. Recommendation: (a) if spike S8 shows freezes longer than one
   second on any common sync client; otherwise (b). The plan builds (b) first either way;
   S8 runs last, after the end-to-end race (T-28), so the answer comes at the end.
