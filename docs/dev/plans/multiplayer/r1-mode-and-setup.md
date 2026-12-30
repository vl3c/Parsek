# Race mode, mark and setup - implementation plan

Status: IN PROGRESS (resumed 2026-12-21; reviewed against today's main 2026-12-22). All tasks are
merged by 2026-12-23 but three: R1-19 (its table is left), R1-26 (its folder and copy notes are left)
and R1-27. Spike S6 is flown and holds nothing any more.
Task status is in
`task-index.md`. Design sections covered: 6.1, 6.2, 7.1, 7.2, 7.3
(slot assignment only), 7.4 (look assignment only), 7.12 (the progression settings and the
launch warning, R1-21 and R1-22), 15.1 to 15.4, 15.7, 15.8, 15.12, 15.14, addition A7, and
the 2026-11-15 rulings on the tech tree and the counted parts (R1-19 to R1-22), and the
2026-12-22 reviews (R1-24, R1-25, R1-26, R1-27, the Start New window in R1-14). Phase: R1
("a race save that plays as single player").

Design: `docs/dev/design-competitive-multiplayer.md` (cited as "design").
Inventory: `docs/dev/research/multiplayer-base-refactoring-2026-11-14.md` (cited as
"inventory").

## 1. Goal and scope

R1 makes a race save exist. At the end of R1 a player can press Start New, choose Multiplayer,
create a race in a shared folder, join it (also late, also "start over in my seat"),
continue a race save, and change the folder, name and look in Settings. The race save then
plays exactly like a single-player save: no sites, no rivals, no board. A single-player save
never constructs a race object.

Built here:

- The `RaceCore` module (R1-03): its folder rule, layer, headless entry and the forbidden
  edges of design 15.4 whose two ends exist when it lands. `RaceWorld` (R3W-02, runtime
  coupled) and `RaceExport` (R3E-02) register the same way with their first files (R1-01
  is dropped); the 71 edges of design 15.4 are all declared once the last of the three
  lands (design 15.2, 15.4).
- The 15.4 grep-audit gates that R1's own files can trip, on one shared race source scanner
  (T-08 merged into R1-06, OV-10): no store in the rules, one no-writer gate (OV-11), the
  one recorder ban, `Recording` types only in the loader files of `RaceWorld` (an arch cell
  reading `scripts/race-loader-files-allowlist.txt`, OV-12), and the race log tag list
  (OV-57). The rival-store gate lands with the store's types (R3W-27, on R1-06's scanner).
- The race mark: `RaceLink` (design 6.1) in its own scenario node, held by the second
  scenario module `ParsekRaceScenario` (design 6.2), with child Save / Load hooks for the
  children later tasks add (OV-28).
- `RaceGate`, decided from the game's scenario node list before any scene is built and again once
  the scene is loaded (design 7.1, 15.8), with two answers: `HasRaceMark` (this is a race save)
  and `IsRaceActive` (and Parsek is running in it) (R1-24). The one process-lifetime host
  `ParsekRaceBoot` evaluates it, at every scene request in its one handler `OnSceneRequest`;
  R2-01 adds its `RaceSites.Reconcile` call there (OV-51, A4).
- The race freeze (R1-25): nothing under `Parsek/Race/` or in the shared folder is written while
  a Mission Rewatch runs or Parsek is inert.
- The `LoadReconcilePolicy` row for the mark, the static lifetimes of every new static, and
  the `SaveFormat` registration of the mark and of the exchange files with one new frozen
  golden folder (design 15.7, 15.14).
- `race.cfg`, `player.cfg` and `local.cfg` codecs, the fixed timestamp format (design 6.5),
  the local race directory `saves/<save>/Parsek/Race/` (`IRaceFolder`, `RaceFolder`,
  `RaceTimestamp`, `RaceIds`, which R3E-01 extends, OV-22, OV-24), and a minimal
  `RaceSession` and `RaceRuntime` (one static, OV-26) built per scene from the mark and
  `local.cfg` (design 15.7).
- Slot and look assignment (design 7.3, 7.4): first free slot in 0, 1, 2, 3; first free look; the
  simultaneous-join clash rules (R1-09, R1-27); the fifth folder ignored; the unique display name;
  late join; "start over in my seat".
- The shared folder checks of design 7.2 and 6.3 (exists, writable, empty or same race, path
  budget) and the install checks (newer `raceFormat`, `dateUnit` other than SECOND under
  R4-01's rule name and reason (OV-30; dates compare to the exact second, owner,
  2026-11-15), missing Making History for `alternateSites`, and an
  empty modified-Kerbin slot that R2-02 fills (OV-31)).
- Create, Join, Start over and Continue as one production setup core; Create and Join are
  reachable from the seam verb `RaceSetup action=create|join` and the session from
  `RaceCommand action=status` before any UI exists (the uncalled-method ratchet, design
  15.14; verb names and argument names are the test-and-harness ones, OV-01).
- The Start New window (`ParsekRaceMenu`): stock's Start New opens a small window that asks
  Singleplayer or Multiplayer before the stock window that picks the game type (owner,
  2026-12-22; it replaces the separate main menu entry of the first plan). Always there on the
  `multiplayer` branch, with nothing that hides it (question 1, owner, 2026-11-15; no player sees
  the branch before the final merge). Then the setup dialog `RaceSetupDialog`, and the
  Multiplayer section of the Settings window (design 7.1, 7.2, 15.14). All of it looks like
  stock KSP's own windows (owner, 2026-12-22); the pages and how they are built are
  in R1-14.
- Addition A7 (design 15.11): the shared "find a scenario node" helper, the log bundle and
  the test-batch reconcile leaving `Parsek/Race/` alone.
- The `.claude/CLAUDE.md` edit (and its `AGENTS.md` copy) recording the three firm owner UI
  exceptions as entries of the list "The other owner-ruled exceptions", with the full rulings in
  `docs/dev/design-gui-inventory.md` section 8, in the task that builds the first one (R1-14 owns
  it, OV-42); the fourth, conditional one (the plaque popup) joins only if S7 fails (R3W-25).

Not built here: the sites, the terrain patches and scenery (R2: a joiner at slot 1, 2 or 3
plays at the stock KSC until R2 lands, which is still "plays as single player"); export,
import, the copy worker, the rival cache and own mirror contents, the post-sync clash
re-check (R3E-18, calling R1-09's rules); the board, the Space Race window, Sync now and the
sync status text (R4-09, in R1-18's Settings section); dressing kerbals in a look and the
look colors (R5); recorded opponents and the `kind` values RECORDED and AI (R8). R1 writes
and accepts only `kind = HUMAN`.

## 2. Starts after

- **P12-01** (design 15.11): the list form of `[forbidden]` in both parsers. R1-03 needs it,
  because it registers `RaceCore` with its first file and writes the race edges in list form.
  (P12-02 is dropped: since pull request #2611 the folder is the module, so each
  `ParsekRace*.cs` file is created in `Source/Parsek/Controllers/` and needs no rule.)
- **P7-01**: the floor id check with a fixed character set. R1-08 validates player and race
  ids with it. P7-02's public save-root accessor is not used (see section 9, item 11; R3E-01
  does not use it either).
- **P10-01**: the create-and-start core lifted out of `TestCommands`. R1-10 needs it, with a
  "before start" step (section 9, item 3).
- **Spike S6** flew on 2026-12-22 and gates nothing any more: the Start New window, the pages, the
  difficulty panel and back, a created game and the content reads all work (`r0-spikes.md` S6, "As
  flown"). What it decided is in R1-14, R1-15, R1-17, R1-19, R1-20 and R1-26, under "Decided by S6".
- **Spike S4a** flew on 2026-12-22 and gates nothing any more. It proved the turn-back R1-20 needs,
  and that at a request into FLIGHT `HighLogic.CurrentGame` is still the old game, which R1-04's
  `EntersFlightCache` already handles.
- **T-01** (test-and-harness): the headless `SaveWriterDriver` that R1-12's golden generator
  runs through (OV-15).
- **T-13** (test-and-harness): lane RACE-1, which carries the gate and join assertions of the
  dropped R1-13 (OV-02). R1-14 waits for it.
- Spike S8 (15.9) does not block R1; see section 9, item 9.
- The setup windows are stock popups with no IMGUI fallback (2026-12-22): when one cannot open,
  Start New does what stock does and the seam still creates and joins.

## 3. What the code looks like today

### 3.1 Scenario registration and the game-mode gate

- `ParsekScenario` is registered for every game:
  `[KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT,
  GameScenes.SPACECENTER, GameScenes.TRACKSTATION, GameScenes.EDITOR)]`
  (`Source/Parsek/Controllers/ParsekScenario.cs:31-33`). `OnSave` is at `ParsekScenario.cs:484`,
  `OnLoad` at `:1008`, `OnDestroy` at `:2531`.
- In an inert game mode or under the backup hold, `OnLoad` stashes the node verbatim and
  returns (`ParsekScenario.cs:1019-1021`, `ParsekGameModeGate.CheckInert` and
  `StashInertGameModeNode`); the stash copies the node as is
  (`ParsekScenario.InertPassthrough.cs:49`). `OnSave` checks the same gate
  (`ParsekScenario.cs:489`).
- `ParsekGameModeGate` (`Source/Parsek/Patches/ParsekGameModeGate.cs:35`) sits in `Patches/`,
  which places it in the `Patches` module. `IsActiveMode` (`ParsekGameModeGate.cs:54`),
  `IsInertForCurrentGame` (`:123`), log-once `CheckInert` (`:156`), live read kept in a
  `NoInlining` core (`:239-252`), the backup hold (`:141`). This is the pattern the race gate
  copies: a pure decision plus a live read in a no-inline core.
- The main-menu return is hooked with an INSTANCE handler, because a static handler throws
  inside stock's event delegate (`ParsekScenario.SceneTransitions.cs:230`, handler `:247`,
  MAINMENU branch `:249`).
- Existing `KSPAddon` hosts that live across scenes: `ParsekToolbarRegistration.cs:6`,
  `MapRenderProbe.cs:46`, `PostFlightDialogLog.cs:243` (all `Startup.Instantly`, once);
  `CurrencyReservationOverlay.cs:26` (`EveryScene`). One addon runs at `Startup.MainMenu` since
  2026-12-14: `UI/MainMenuVersionAddon.cs` draws the Parsek version line in the bottom right
  corner; it does not touch the stock menu entries.
- Since the plan was measured, `IsInertForCurrentGame` is also true in an ACTIVE game mode
  (2026-12-22, `Patches/ParsekGameModeGate.cs:152`): under a backup hold (`BackupFailed`,
  `LoadFault`, `BackupFolder`) and off the timeline (`OffTimelineMode`, teleport test mode,
  `docs/dev/design-teleport-test-mode.md`). So "inert" no longer means "not a race save" (R1-24).
- Mission Rewatch (`Controllers/RewatchSession.cs`, `docs/dev/design-mission-rewatch.md`) copies
  the whole save folder when it starts and puts every file back when it ends, `Parsek/Race/`
  included (`Controllers/RewatchReturnPoint.cs` `ListFolder`, `:245`). `RewatchSession.IsActive`
  is true from pressing Rewatch until the return is finished; `RewatchHooks.CallIsRunning()`
  (`Missions/RewatchContracts.cs`) is the same answer for code that may not name Controllers
  (R1-25).

### 3.2 Creating and loading a save from code

- `ParsekTestCommandAddon.NewGame.cs:253` `CreateAndStartNewGame`: deletes an existing save
  like stock overwrite (`:261`), builds parameters with
  `GameParameters.GetDefaultParameters(stockMode, ToStockPreset(p.Preset))` (`:279`), calls
  `GamePersistence.CreateNewGame(...)` into `HighLogic.CurrentGame` (`:280`), fires
  `GameEvents.onGameNewStart` (`:289`) and `HighLogic.CurrentGame.Start()` (`:296`). P10
  lifts this core into a production file.
- The seam's load route calls `GamePersistence.LoadGame(name, save, true, false)`
  (`ParsekTestCommandAddon.cs:2260`), fires `onGameStatePostLoad` like the stock load dialog
  (`:2314-2324`), and for SPACECENTER sets `HighLogic.CurrentGame`, runs
  `GamePersistence.UpdateScenarioModules`, `SaveGame(..., "persistent", ...)` and
  `game.Start()` (`:2384-2430`). Its comment states that `SpaceCenterMain.Start` re-reads
  `persistent.sfs` from disk, which is why the save is written before `Start`.
- `LoadReconcilePolicy.KnownLoadInitiators`
  (`Source/Parsek/Controllers/LoadReconcilePolicy.cs:242-280`) lists the files allowed to call
  `GamePersistence.LoadGame(`; `ParsekTestCommandAddon.cs` is one of them (after R1-16:
  `LogIO/NewSaveStarter.cs` instead, whose `LoadSave` the verb calls).

### 3.3 The copies of "find the Parsek scenario node" (A7)

Over a `ProtoScenarioModule` list (six):

- `PlaybackScopeTracker.UnionFromScenarios` (`Source/Parsek/Ghost/PlaybackScopeTracker.cs:229`)
- `RouteLoadReconcile.ReadSavedEventsFromScenarios` (`Logistics/RouteLoadReconcile.cs:738`)
- `RouteStore.ReadSavedRouteStateFloorUTFromScenarios` (`Logistics/RouteStore.cs:1205`)
- `RouteStore.ReadSavedCommittedRoutesFromScenarios` (`Logistics/RouteStore.cs:1253`)
- `RevertInterceptor.FindParsekScenarioProtoNode(Game)` (`RevertInterceptor.cs:853`, also
  called from `RewindLauncher.PersistentWrite.cs:101`)
- `LedgerHeldWindow.ReadSavedFromScenarios` (`GameActions/LedgerHeldWindow.cs:291`)

Over a GAME `ConfigNode` (three, plus one tooling copy):

- `PlaybackScopeTracker.UnionFromGameNode` (`PlaybackScopeTracker.cs:252`)
- `ParsekScenario.FindParsekScenarioNodeInGame` (`ParsekScenario.CommittedTreeCarry.cs:467`)
- `PreParsekBackup.HasParsekGameplayFootprint` (`PreParsekBackup.cs:286`), which walks every
  scenario node for "any populated Parsek node"
- `CareerSaveParser.FindScenario` (tooling, the ledger ground-truth parser), which is
  independent of production on purpose.

The scenario name literal is repeated at `SaveReferenceScanner.cs:84` and
`PreParsekBackup.cs:54`.

### 3.4 Folders under `Parsek/` that something sweeps whole

- `scripts/collect-logs.py:176-188` (`parsek_sidecar_dirs_to_copy`) returns every
  `Parsek/<dir>` beside the save; `:191` copies them into the bundle.
- `ParsekScenario.TestBatchReconcile.cs:170-195` deletes the live `Parsek/` folder and copies
  the batch snapshot back.
- `InGameTests/InGameTestRunner.cs:1965-1995` (`CaptureBatchFlightParsekSaveSnapshot`)
  copies the whole `Parsek/` folder at batch start, and `:2579`
  (`RestoreParsekSidecarsFromSnapshot`) swaps it back.
- The C# file collector does NOT sweep it: `ParsekFileCollector.cs:203, 235, 236` walk only
  `Recordings`, `RewindPoints` and `Saves`.
- `PreParsekBackup.MaybeBackupOnFirstColdContact` (`PreParsekBackup.cs:470`) takes no backup
  of a save that has a footprint (`:529`) or is brand new (`:535`); a race save created by
  the setup core is brand new at its first load.

### 3.5 Windows, dialogs and Settings

- `ParsekUiScale` (`Source/Parsek/UI/ParsekUiScale.cs:43`; `BeginHost` `:250/:255`, `Window`
  `:304`) scales IMGUI windows. `ParsekUiScaleTests.cs:257-312` gate it: only
  `ParsekUiScale` and `TestRunnerShortcut` call `GUILayout.Window`; every draw host opens a
  scale scope (`EachDrawHostOpensAScaleScope` list `:297-301`). Hosts: `ParsekKSC.cs:259`
  (`"KSC"`), `ParsekFlight.cs:1448` (`"Flight"`).
- `ParsekWindowSet` builds and holds the windows (`UI/ParsekWindowSet.cs:20, 36, 78`).
- Settings: `UI/SettingsWindowUI.cs` window key `:58`, tooltip budget comment (71
  characters, `TooltipEchoBudgetTests`) `:60`, `DrawIfOpen` `:94`, 280 x 600 window `:112`,
  `DrawSettingsWindow` `:349`, sections Interface, Ghosts, Looping, Sample density,
  Diagnostics gated by `UiSurfaceVisibility` (`:385-450`), `DrawInterfaceSettings` `:512`.
  A typed IMGUI field exists in Settings (the loop-period edit) and in
  `UI/LogisticsWindowUI.cs:524`.
- Stock `PopupDialog` is used by `MergeDialog.cs` (lock id `"ParsekMergeDialog"` `:41`),
  `CommittedActionDialog.cs`, `ReFlyRevertDialog.cs`. No Parsek dialog uses
  `DialogGUITextInput` today.
- Host interface precedent for a UI-side caller of entry-layer work:
  `ParsekFlightMergeFlow.cs:21` `IMergeFlowHost`, implemented by
  `ParsekFlight.MergeFlow.cs:13`.

### 3.6 Architecture map and ratchets

- `scripts/arch/modules.toml`: one `[[module]] name / folder` rule per module (`:26-130`; the folder
  is the module since pull request #2611, and no name rule exists); the Core rule stays last
  (`:126-130`, `archview --place` scores the module the last rule names); layers `:162-170`;
  `[headless.modules]` `:182-187` (Core, Trajectory, Missions, Timeline, Reaim);
  `[size].runtimeCoupled` `:211`; `[forbidden]` holds two edges (`:213-217`); `[allowed]` is empty.
- `scripts/arch/layers.py:71-77` declares a module from its rule name; `:225-254` reds a
  forbidden spec naming an undeclared module. A module cannot be committed before its first
  file: `test_archview.py` `test_modules_toml_places_every_module_by_its_folder` reds on a rule
  whose folder is not on disk (git keeps no empty folder) and
  `test_the_walk_sees_every_source_file` on a module with no files. So each race module
  registers in the task that creates its first file (section 4, after the R1-01 heading).
- `scripts/arch/test_archview.py` pins the knot sizes `[437, 9, 4, 3, 2]` on main ab1cc9478
  (re-derive before relying on it); `test_phase_two_catch_all_count` pins the Core kernel at 8
  files; `:4203` requires an atlas summary for every module
  (`missingSummaries == []`, summaries in `scripts/arch/atlas.toml:51-110`).
- `scripts/arch/facts.toml:18-31` lists inert types (`ConfigNode`, `Game/Modes`, `KSPAddon`,
  `KSPScenario`, `ScenarioCreationOptions`, `GameScenes`); `:49` does not follow calls into
  `ParsekLog`. `ProtoScenarioModule`, `Game`, `HighLogic` are not inert: a headless method
  that names them is a leak.
- `scripts/arch/facts_pins.toml` bounds the uncalled production methods at 374
  (`[uncalledInAssembly] bound`, `:75`); quote the pin file, not `docs/dev/arch/README.md`,
  whose figure lags. Tooling
  (`TestCommands`, `InGameTests`) is reachable from the roots, so a seam verb is a caller.
- `scripts/arch/lifetimes.toml:20-27` defines the lifetimes; the Cold roots are
  `ParsekScenario.OnAwake`, `OnLoad`, `ResetSaveScopedSessionState` and
  `ParsekSettings.OnLoad` (`:37-41`). `SaveScopedSessionResetTests.cs:25` holds the
  `InventoryTypes` list.

### 3.7 Save format and paths

- `Source/Parsek/Recording/SaveFormat.cs`: `CurrentSaveFormat` `:89`, rows `:92-117`, `All`
  `:118-122`, upgrade steps `:129`. `machine` files such as `settings.cfg`
  (`ParsekSettingsPersistence.cs:39`) have no row.
- `Fixtures/FormatGolden/README.md`: a `vN` folder is frozen; `v1/formats.txt` lists ten
  rows. `SaveFormatGoldenGateTests.cs:42-70` (`FindCoverageProblems`) reds when no golden
  folder carries each version from a row's baseline to its current.
- `RecordingPaths.SaveRootOverrideForTesting` `RecordingPaths.cs:65`, `ResolveSaveScopedPath` `:67`,
  `ValidateRecordingId` (asks the OS for invalid characters) `:302`, private
  `TryGetSaveContext` `:329`. `PreParsekBackup.SanitizeSaveName` `PreParsekBackup.cs:181` uses
  `Path.GetInvalidFileNameChars` too.
- `LaunchSiteExclusionZones.cs:121` checks Making History with
  `Expansions.ExpansionsLoader.IsExpansionInstalled("MakingHistory")`.

### 3.8 Grep gates and seam verbs

- `GrepAuditTests.cs:46-70` runs the pwsh gates with the managed fallback;
  `:153-212` holds the NotVacuous proofs. `scripts/grep-audit-gui-mock-writeset.ps1` is the
  shape of the "no writer of the own model" gate (type allowlist, comment-stripped, alias
  ban).
- `scripts/grep-audit-parsek-file-deletes.ps1` with its allowlist pins every `File.Delete`
  site by file and count (the NewGame file is pinned at 4).
- Seam verbs register in `TestCommands/TestCommandVerbs.cs` (NewGame at `:397-405`) and are
  mirrored in `harness/lib/hlib.py` (`NEWGAME_*` at `:4571`).
- Answered by decompile (2026-11-15, the reference assemblies at `/home/user/ksp-refs`;
  `r0-spikes.md` 3.3, "Setup" and "Game start"):
  `ScenarioCreationOptions.None` neither adds nor removes the proto in
  `UpdateScenarioModules`, which adds or removes one only for an `AddToExisting*` or
  `RemoveFrom*` create option (GamePersistence.cs:525-700); `HighLogic.CurrentGame` is the
  game being entered when `onGameSceneLoadRequested` fires on the main menu ways in (new
  game, the load dialog, scenarios) and the in-game quickload, since each sets it before
  `Game.Start()` and the event fires inside the `LoadScene` that `Game.Start()` calls
  (MainMenu.cs:1252-1257, 1478-1501, 1583-1633; HighLogic.cs:690, 795);
  `DifficultyOptionsMenu.Create(Game.Modes, GameParameters, bool,
  Callback<GameParameters, bool>)` is public static.
- Answered by decompile (2026-12-22, KSP 1.12.5), the two facts S6 and S4a were held for:
  - *A `ScenarioCreationOptions.None` module's node survives.* `Game(ConfigNode)` keeps every
    `SCENARIO` child as a proto (only `DeployedScience` is dropped, without Breaking Ground), and
    `ProtoScenarioModule(ConfigNode)` keeps a full copy. `ScenarioRunner` loads a proto in its
    saved scenes with no option check. A save refreshes only protos with a live module and writes
    the others back as loaded, also when the type is not installed (stock then logs `Cannot find a
    Module of typename`). The options are read only where stock adds or removes a module
    (`GamePersistence.UpdateScenarioModules`), and `None` is 0, so neither happens. A node with no
    `scene` value never runs, and an EMPTY `scene =` throws in the `Game` constructor: R1-10 adds
    the mark with `Game.AddProtoScenarioModule(Type, params GameScenes[])`, which writes both.
  - *Which game is current at the scene request.* The new one on every main menu way in
    (MainMenu.cs:1254, 1480, 1585). The OLD one when a flight save is loaded or a flight reverted:
    stock puts the new game in `FlightDriver.FlightStateCache`, sets `StartupBehaviour` to
    `RESUME_SAVED_CACHE` and asks for the scene (FlightDriver.cs:1107-1118, 1151-1155), and
    `CurrentGame` changes only in `FlightStateCache.Load()` in the next scene
    (FlightDriver.cs:343). Also the old one when a Space Center save is loaded in game: stock
    writes `persistent.sfs`, then asks for the scene (QuickSaveLoad.cs:893). And when a flight is
    reverted to the editor (`FlightDriver.RevertToPrelaunch` does the same). All of these load
    from the same save folder, so the mark is normally the same; the exceptions are a save copied
    in by hand and a move on or off the timeline.
- Stock's Start New button is `MainMenu.newGameBtn` (public `TextProButton3D`); `MainMenu` sets
  its public `onTap` once, to its private `NewGame`, which opens the window that picks the game
  type (decompiled 2026-12-22, MainMenu.cs:271, 875-906).
- VERIFIED in game by spike S6 (2026-12-22), all but the last, which its report does not name (R2-02
  checks it on its own lane): that a proto added to `game.scenarios` before
  `Game.Start` is instantiated in its target scenes (step (c), the created save; expected from the
  decompile); `DialogGUITextInput` behavior in a `MultiOptionDialog` at the main menu (step (c),
  the pasted path); that the stock difficulty panel opens over the setup dialog and hands back all
  forty-three `RaceDifficulty.Keys` values, the Advanced and CommNet ones included, and that they reach
  the created game (step (d)); the Start New window opened from `newGameBtn` and handing over to
  stock's own window (step (c)); whether `FlightGlobals.Bodies` is populated at the main menu, for
  R2-02's Kerbin check (step (e)).

## 4. Tasks

Every task: CHANGELOG and todo are touched only when it changes what a player sees. The Multiplayer
choice is never hidden (question 1, owner, 2026-11-15), so the R1 tasks a player can see (R1-14,
R1-15, R1-17, R1-18, R1-20, R1-21, R1-22, R1-26, R1-27) each write a CHANGELOG entry under the
branch's `1.1.0` heading (README rule 10); the others write todo entries only. Log lines use the
subsystem tag `Race` (`[Parsek][INFO][Race] ...`), one of the race tags fixed in R1-06's tag list
(OV-57); the report-only tag map `scripts/arch/log_tags.json` is refreshed in the task that first
logs.

### R1-01 Register the three race modules

Dropped (2026-11-15): a module rule cannot land before the module's first file
(`test_modules_toml_places_every_module_by_its_folder` and `test_the_walk_sees_every_source_file`
red on a rule with no folder or no files, and `layers.forbidden_problems` reds an edge naming a
module with no rule). Each race module registers in the commit that creates its first file:
RaceCore in R1-03, RaceWorld in R3W-02 (`RaceWorld/RivalFlight.cs`), RaceExport in R3E-02
(`RaceExport/RaceExportSource.cs`). That commit adds, in `scripts/arch/modules.toml`, the
`[[module]] name / folder` rule (before the Core rule), the `[layers.modules]` entry (RaceCore
model; RaceWorld, RaceExport features), the `[headless.modules]` line (RaceCore, with its reason;
re-pin `headless_pins.toml`, since a changed module list reds until re-pinned) or the
`[size].runtimeCoupled` line (RaceWorld), and every design 15.4 `[forbidden]` edge whose two ends
now exist, in P12-01's list form; plus its `scripts/arch/atlas.toml` summary and its rows in the
module and headless tables of `docs/dev/arch/README.md`. The 71 edges split as: R1-03 29 (the 13
lower modules -> RaceCore, RaceCore -> its 16 existing targets), R3W-02 21 (RaceWorld added to the
13 lists, RaceWorld -> its 8 existing targets), R3E-02 20 (RaceExport added to the 13 lists,
RaceCore -> RaceExport, RaceWorld -> RaceExport, RaceExport -> its 5 targets), and
RaceCore -> RaceWorld, added by whichever of R1-03 and R3W-02 lands second (neither waits for the
other). R3E-02 lands after both: it waits for R1-03 and R3W-02 through R3E-01 and R1-08.

### R1-02 One helper to find a scenario node (A7, part 3)

- **Change:** new file `Source/Parsek/LogIO/ScenarioNodeLookup.cs` (module LogIO; the folder
  places it, `modules.toml` is not edited). Three internal static methods:
  `FindInProtoList(IList<ProtoScenarioModule>, string moduleName)` returning the module's
  data node or null; `FindInGameNode(ConfigNode game, string moduleName)` over `SCENARIO`
  children; `EnumerateScenarioNodes(ConfigNode game)`. One constant
  `ParsekScenarioName = "ParsekScenario"`, pinned to `nameof(ParsekScenario)` by a test.
  Replace the six proto-list copies and the three GAME-node copies of section 3.3, each
  keeping its null handling and its log text; `PreParsekBackup.HasParsekGameplayFootprint`
  keeps its "any populated node" rule over `EnumerateScenarioNodes`. `CareerSaveParser`
  keeps its own reader (its independence is the point of the ground-truth harness). Each of
  the three methods has production callers in this pull request (the replaced copies), so
  the uncalled-method ratchet does not move (A1).
- **Proof:** xUnit `ScenarioNodeLookupTests` (found, absent, two nodes of one name takes the
  first as today, a node with no `name`); the existing tests of every replaced method stay
  green unchanged (`RouteLoadReconcile*`, `LedgerHeldWindow*`, `PlaybackScopeTracker*`,
  `PreParsekBackup*`, `RevertInterceptor*`, `CommittedTreeCarry*`). No new log line.
- **Registers:** none for placement; atlas unchanged. The knot canary DID move (measured at
  implementation, 2026-11-16): `nameof(ParsekScenario)` was the only knot reference of
  `LedgerHeldWindow` and `PlaybackScopeTracker`, so the text-scan knot fell 437 -> 435 and the
  first three cuts each land two lower; `test_archview` re-pinned in the same change.
- **As built:** the two pure finder wrappers (`RevertInterceptor.FindParsekScenarioProtoNode`,
  `ParsekScenario.FindParsekScenarioNodeInGame`) are deleted and their four call sites call the
  helper; the other copies keep their method and log text and call it.
  `SaveReferenceScanner.ParsekScenarioName` (a line scanner, not a lookup) and
  `PreParsekBackup`'s private literal now read the shared constant. Not replaced: the in-game
  test helpers in `Logistics*RuntimeTests` (test-side readers, like `CareerSaveParser`) and
  `CurrencyScenarioReadiness.IsScenarioModuleLoaded` (a different shape: it scans every match
  for a `moduleRef`).
- **Size:** S. **Depends on:** none (it no longer orders after P10-01: both only create a file in
  `LogIO/`). **PC:** no.
- **Risk:** low; a behavior-neutral replacement, but a caller that relied on "last match"
  would change, so the test pins today's order per caller.

### R1-03 The race mark: `RaceLink` and `ParsekRaceScenario`

- **Change:**
  - `RaceCore/RaceLink.cs`: sealed immutable value with the fields of design 6.1 (`raceId`,
    `playerId`, `siteSlot`, `siteTableId`, `ladderId`, `dateUnit`, `calendar`,
    `alternateSites`, `gameMode`, `difficultyDigest`) plus `raceLinkFormat`; codec
    `RaceLinkCodec.TryRead(ConfigNode, out RaceLink, out string reason)`, invariant
    culture, unknown keys ignored on read. `RaceLinkCodec.Write(RaceLink, ConfigNode)` is
    specified here and lands with its first production caller, R1-10's before-start step
    (A1, the uncalled-method ratchet).
  - `RaceCore/RaceFormat.cs`: constants `LinkCurrent = 1` (the mark's `raceLinkFormat`) and
    `Current = 1` (the exchange `raceFormat`) (OV-16), `ScenarioModuleName =
    "ParsekRaceScenario"`, `DateUnitSecond = "SECOND"`, the table ids `"kerbin-equator-1"` and
    `"standard-1"`; a `Classify(int?)` returning the same five classes as
    `SaveFormat.Classify` (RaceCore may not name `SaveFormat`). R3E-01 and R3E-04 use this
    file; they add no second constant or classifier.
  - `RaceCore/RaceScenarioChild.cs`: interface `IRaceScenarioChild` (child node name,
    `Load(ConfigNode)`, `Save(ConfigNode)`), the child hooks of OV-28.
  - `Source/Parsek/Controllers/ParsekRaceScenario.cs` (module Controllers, by its folder):
    `[KSPScenario(ScenarioCreationOptions.None, FLIGHT, SPACECENTER, TRACKSTATION, EDITOR)]`
    (S6). Instance state only: the loaded node copy, the parsed link and a list of
    `IRaceScenarioChild` handlers built in `OnAwake` (empty in R1). `OnLoad` keeps the node
    verbatim, hands each child node whose name has a handler to that handler, parses the
    link, logs one line; when Parsek is inert (`ParsekGameModeGate.CheckInert`) it stashes
    and stops. `OnSave` writes the kept node back verbatim (newer or unknown keys and every
    child without a handler survive) and lets each handler write its own child. R3E-15
    (disclosure, `testTooling`) adds its child through the hooks, with its
    `LoadReconcilePolicy` row (OV-28). R5-11 adds no child: no suit state is kept (design
    7.4, 15.7). No code
    path in single player creates the module: only a proto in `game.scenarios`
    instantiates it.
- **Proof:** xUnit `RaceLinkCodecTests` (read cells here, the round trip with R1-10's `Write`; every
  missing required key gives its reason; `raceLinkFormat` newer, missing, older classify; `de-DE`
  culture pin; unknown key kept by the verbatim path); `RaceScenarioChildTests` (an unknown child
  round-trips byte-equal; a child with a handler reaches its `Load` and is written by its `Save`);
  `RaceFormatPinTests`, the one pin class for the race formats that R1-12 and R3E-04 add cells to
  (`ScenarioModuleName == nameof(ParsekRaceScenario)`; `Classify` agrees with `SaveFormat.Classify`
  on a table of inputs). In-game test `RaceModeTests.MarkSurvivesSaveLoad` (category `RaceMode`,
  SPACECENTER, hosted by T-29's RACE-9, A2: a proto added to a scratch game round-trips byte-equal).
  Log: `[Race] Mark loaded: raceId=.. playerId=.. slot=.. format=..` and `[Race] Mark held verbatim:
  reason=..`.
- **Registers:** the `RaceCore` module, in this commit because `RaceCore/RaceLink.cs` is its
  first file (see the R1-01 heading): in `scripts/arch/modules.toml` the
  `[[module]] name = "RaceCore" folder = "RaceCore"` rule before the Core rule, `RaceCore` in
  `[layers.modules]` model and in `[headless.modules]` with its reason line, and the
  `[forbidden]` edges whose two ends exist now, in P12-01's list form (29: the 13 lower modules
  -> RaceCore and RaceCore -> its 16 existing targets; 30 with RaceCore -> RaceWorld if R3W-02
  landed first); `scripts/arch/atlas.toml` summary; the module
  and headless rows of `docs/dev/arch/README.md`; `headless_pins.toml` re-pinned (the module
  list changed; `RaceCore` should show no leak). Also: `lifetimes.toml` needs nothing (no
  static); `log_tags.json`; the lane catalog for the new `RaceMode` category
  (`python harness/tools/lane_catalog.py`).
- **As built (2026-11-17, branch `mp/r1-03-race-link-and-scenario`):**
  - `RaceFormat.Classify(int? stored, int current)` takes the current value as a second
    argument: the mark (`LinkCurrent`) and the exchange (`Current`) are two formats with one
    baseline, so each caller names its own current. `RaceFormatPinTests` checks it against
    `SaveFormat.Classify(stored, Baseline, current)` on a table of pairs, and pins the five class
    names and ordinals equal to `SaveFormatClass`'s.
  - `RaceLink` holds readonly fields, not properties (no getter joins the uncalled-method
    ratchet before R1-10 reads them); `RaceLinkCodec.Write` is not added. `TryRead` reads
    `raceLinkFormat` first (a newer mark is refused `format-newer` even with no other key), then
    the ten keys in design order; an empty value reads as `missing:<key>`, and `siteSlot` outside
    0..3 is `bad-value:siteSlot`. Unknown keys survive by the module's verbatim path, so that cell
    is in `RaceScenarioChildTests`, not the codec class.
  - The child dispatch and the write-back are the static `RaceScenarioChildren` in
    `RaceScenarioChild.cs`: values first (stock writes `name` and `scene` itself), then the
    children in their loaded order, the first child of a handler's name written by that handler
    in place, and a handler whose child the save lacks appending its own. When the mark is held
    (inert, or it does not read) no handler runs and the whole node is written back.
  - Closed by R3E-15 (2026-12-23: held until every handler has loaded, and held again when one throws).
    The open point was (review, 2026-12-22):
    `ParsekRaceScenario.OnLoad` clears `held` BEFORE it runs the children's load handlers. A handler
    that throws leaves the scenario not held, and the next save lets the half-loaded handler write
    its child in place, so the child could be lost. No handler exists yet, so nothing can fail
    today. That task clears `held` only after every handler has loaded (or holds the node again when
    one throws) and adds the cell with a throwing handler.
  - Log lines: `[Race] Mark loaded: raceId=.. playerId=.. slot=.. format=.. children=..
    handled=..` (Info), `[Race] Mark held verbatim: reason=.. values=.. nodes=..` (Info) and a
    Verbose `[Race] Mark saved: ..` per save.
  - `ParsekGameModeGateTests.GatedEntryPointNames` lists `ParsekRaceScenario.OnLoad`, so the
    IL check proves the scenario's load calls `ParsekGameModeGate.CheckInert`.
  - `SaveRoundTripCoverageGateTests.Exempt` has a row for `IRaceScenarioChild`: the gate counts
    any type with a `Save*` / `Load*` method over a ConfigNode, and the interface has no fields to
    round-trip. Each implementer is its own row or covered test when it lands (R3E-15 first).
    `RaceLinkCodec.TryRead` and `ParsekRaceScenario.OnLoad` / `OnSave` do not match the gate's
    name prefixes, and `RaceLinkCodec.Write` (R1-10) will not either, so R1-10's field-level
    round trip of `RaceLink` in `RaceLinkCodecTests` is required by this plan, not by the gate.
  - The 29 forbidden edges are 13 single edges into RaceCore and one list edge out of it with
    its 16 targets. `headless_pins.toml` gained only the RaceCore rows (measured: 13 methods,
    754 instructions, no reach, no leak). `ilanalysis.coupling_report` now writes zero reach
    counts for a module none of whose methods reach the game (RaceCore is the first; the
    measured headless row read a missing key). `log_tags.json` gained the `Race` and
    `RaceModeInGame` tags only. The uncalled count stays at its bound, 374.
  - `harness/lib/test_raceparse.RaceMarkSourceSyncTests` pins `raceparse.RACE_MARK_SCENARIO`
    and `RACE_MARK_PLAYER_KEY` to the C# constants; the category inventory has a `RaceMode`
    row (NOT DRIVEN, bucket B).
  - S6 PREDICTION, from the decompiled stock code (not a result): `Game(ConfigNode)` keeps every
    `SCENARIO` child as a proto with no type or option check; a proto's scenes come from its saved
    `scene` value; `GamePersistence.UpdateScenarioModules` adds or removes a proto only for the
    `AddTo*` / `RemoveFrom*` options; `ScenarioRunner` instantiates a proto in its scenes by type
    name with no option check; a proto with no live module is saved verbatim. So a `None` proto
    should survive load, update and save and be instantiated. R1-10 must write the `scene` value
    (or add the proto with `Game.AddProtoScenarioModule(Type, GameScenes[])`, which sets the
    scenes). S6 and `MarkSurvivesSaveLoad` on the PC confirm or refute it; neither has run.
- **Size:** M. **Depends on:** P12-01 (S6's mark step is answered from the decompile, section 3.8;
  `MarkSurvivesSaveLoad` is the live proof and may fly after the merge). **PC:** yes, the in-game
  test.
- **Risk:** medium; stock's save upgrade pipeline and KSPCommunityFixes' save patches were not
  read, so the live cell still matters.

### R1-04 `RaceGate` and its host

- **Change:**
  - `RaceCore/RaceGate.cs`: `Decide(ConfigNode raceNode, bool activeGameMode, bool parsekInert)`
    returning a `RaceGateDecision` (HasRaceMark, IsRaceActive, link, reason: `no-mark`,
    `inactive-mode`, `inert`, `link-invalid:<r>`, `link-newer`, `race`); the two answers are
    R1-24's rule, landed in this pull request. A static current decision with `Apply(decision)` and
    `Clear()` as the only writers (its own type; the cross-type static-write ratchet stays put);
    `Apply` and `Clear` return the transition from the previous decision (none, entered, left,
    switched race). `HasRaceMark` / `IsRaceActive` / `CurrentLink` readers, first called by the
    race scenario's cross-check below (A1). A newer or invalid link is "not a race save" and the
    node is still kept verbatim by R1-03.
  - `Source/Parsek/Controllers/ParsekRaceBoot.cs` (Controllers): `[KSPAddon(Startup.Instantly,
    true)]`, `DontDestroyOnLoad`, one instance handler `OnSceneRequest(GameScenes)` on
    `onGameSceneLoadRequested`, the one scene-request handler (OV-51, A4): R2 adds no
    second addon and there is no `ParsekRaceSitesHost`. On a request for any scene but
    MAINMENU it reads the game being ENTERED: when the target is FLIGHT and
    `FlightDriver.StartupBehaviour` is `RESUME_SAVED_CACHE`, `FlightDriver.FlightStateCache`,
    else `HighLogic.CurrentGame` (section 3.8). It reads that game's `scenarios` through
    `ScenarioNodeLookup.FindInProtoList` (in a `NoInlining` core, the
    `ParsekGameModeGate.ReadLiveModeCore` pattern), asks `ParsekGameModeGate` for the active
    mode and `IsInertForCurrentGame`, and applies the decision. On MAINMENU it clears.
  - The second decision, after the load: `ParsekRaceScenario.OnLoad` has the loaded node, decides
    again and wins. A loaded game with no race node has no `ParsekRaceScenario`, so the boot
    addon also decides again once the scene is loaded, from `HighLogic.CurrentGame`. A second
    answer that differs from the first is applied and logged (`[Race] Gate: corrected after
    load from=.. to=..`). It logs the transition `Apply` / `Clear` returns, so leaving shows on any race
    to non-race change by any route (main menu, the in-game load, a harness `LoadGame` that
    skips the main menu), as do entering and race A to race B. R2-01 adds one call in this
    handler, on every request (the main menu included): the wanted sites state from the
    decision, then `RaceSites.Reconcile`. R2-04 adds a scene-ready step to this addon (the
    launch points are read again and the Space Center camera is lowered). R1 adds neither the call
    nor the step and no empty hook method (A1).
  - `ParsekRaceScenario.OnLoad`: when `RaceGate.HasRaceMark`, cross-checks its parsed link
    against `RaceGate.CurrentLink` and warns on a mismatch. `ParsekRaceScenario.Link` is null
    while R1-03's module holds the node verbatim (Parsek inert, or the mark unreadable), so the
    cross-check runs only when it is not null; everything else that needs the link reads
    `RaceGate.CurrentLink`, which the gate parses itself and which is there while Parsek is inert.
- **Proof:** xUnit `RaceGateTests` (decision table over: no node, valid, invalid, newer, an
  inactive mode, inert in an active mode; which game is read per target scene and startup
  behaviour; a second decision that differs replaces the first; Apply then Clear; an inert load
  with a null `Link` warns of nothing; race A to race B gives the switched transition; race to a
  single-player save without the main menu gives left); a single-player inertness pin
  `RaceInertTests`: the `v1` golden `persistent.sfs` GAME node decides `no-mark`, and the R1 code
  adds no `SCENARIO` node to it. In-game test in `RaceMode` (SPACECENTER, RACE-9): the gate is true
  after loading a race fixture save. (The single-player side is not an in-game cell: RACE-9 runs
  only in a race save, and T-13 pins `reason=no-mark` in a stock save.) Logs: `[Race] Gate: race
  save raceId=.. slot=.. scene=..`, `[Race] Gate: not a race save reason=..` (once per game and
  scene, like `CheckInert`), `[Race] Gate: cleared at main menu`, `[Race] Gate: transition
  entered|left|switched from=.. to=..`.
- **Registers:** `lifetimes.toml`: `RaceGate`'s static is `process` ("recomputed at every
  scene request and cleared at every main menu return; never owned by a load");
  `headless_pins.toml` (RaceGate must show no leak); `log_tags.json`.
- **Size:** M. **Depends on:** R1-02, R1-03 (carries R1-24). **PC:** yes, the in-game tests.
- **Risk:** medium; a load path nobody read could still show the old game at the request. The
  second decision corrects the gate within that scene, and the in-game tests on each path (Resume,
  quickload, revert) show it. What moves the world (R2-01, R2-02) takes the first decision, because
  a late correction is too late for terrain; S4a showed that it comes in time (2026-12-22).
- **As built (2026-12-22, #3411, merged; carries R1-24):**
  - `RaceGate.Decide` is pure. `Apply(next, out previous)` and `Clear(out previous)` are the only
    writers and return a `RaceGateTransition`: `None`, `Entered`, `Left` or `Switched`. There is one
    `Switched`: a race save followed by a race save whose mark differs in ANY of its fields (the
    race, the player, the site slot, the difficulty digest and the rest), so another race and
    another seat of the same race read alike. R1-27's move of the site slot reads as `Switched` too.
  - The after-load decision runs one frame after `onLevelWasLoaded`, when the scene's `Start` methods
    have run: a load that turns Parsek off may do so after the race scenario loaded. It is dropped
    when a newer scene request overtook it. `[Race] Gate: corrected after load` is logged only when
    the two answers differ.
  - A revert to the editor shows the old game at the request too (section 3.8); it loads from the
    same save folder, so the mark is normally the same.
  - The predicates are `HasRaceMark` and `IsRaceActive`; design 15.8 says the same and there is no
    `IsRaceSave`. `GrepAuditTests.RaceGateReaders` is the table of every reader with its reason.
  - Tests: `RaceGateTests`, `RaceInertTests`; in-game category `RaceMode` (SPACECENTER)
    `GateIsTrueInARaceSave`, `InertKeepsTheMark` and `GateReadsTheGameBeingEntered`. The category
    passed on the PC on 2026-12-22, 4 of 4 in a save with a mark written by hand.

### R1-05 The race mark's row in `LoadReconcilePolicy`

- **Change:** `LoadReconcilePolicy.cs`: new `LoadStateCategory.RaceLink` (`:59-103`, measured
  before the row; `:59-106` with it); `Decide` returns `LoadReconcileAction.Save` for every load
  kind, with the reason "identity that never changes after creation; every load takes the loaded
  save's copy" (design 15.7).
- **Proof:** `LoadReconcilePolicyTests` (table shape covers the new category; `DecideEarly`
  consistency).
- **Registers:** none beyond the test.
- **As built (2026-11-17, branch `mp/r1-05-race-link-policy-row`):**
  - `LoadStateCategory.RaceLink` is the last member (`:59-106`); `Decide` dispatches it to
    `DecideRaceLink`, one `Save` cell per load kind with the reason `RaceLinkFromSave`, which
    names the reader (`ParsekRaceScenario.OnLoad`, `RaceLinkCodec.TryRead`) and carries the
    spec's wording. An unknown kind throws like every other row.
  - `IsConsumedEarly(RaceLink)` is true: the race scenario module's OnLoad reads the mark with
    no load kind at all, so the three refined in-session kinds share the cell and
    `DecideEarly(InSession, RaceLink)` answers `Save`. The method's comment says so. Marking it
    late would have needed the QuickloadFlight / InSessionOther suffix notes on two cells that
    differ from the rest, against the spec's one reason for every kind.
  - `LoadReconcilePolicyTests.RaceLinkCells_TakeTheLoadedSavesCopyOnEveryKind` pins the seven
    cells, the reason (the reader's names through `nameof`, so a rename reds), the early
    decision for every early kind, and that the mark is not a PARSEK staging node. The table
    shape cells (`EveryKindHasADecisionForEveryCategory`, `EarlyDecisionsAreIdentical...`,
    `DecideEarly_NonInSessionKind_IsDecideOfThatKind`, `DecideThrowsForUnknownMember`) cover
    the new member by enumeration. No wiring gate enumerates categories against staging nodes:
    the mark lives in its own scenario node, so `StagingNodeCategories` and
    `LoadReconcileWiringGateTests` are unchanged. No harness mirror or doc table lists the
    categories.
  - Additive enum member of a pure table: no save-format bump (nothing persisted changes) and
    no CHANGELOG entry. The new private method is reached through `Decide`; the unreached count
    stays 374.
- **Size:** S. **Depends on:** R1-03. **PC:** no.
- **Risk:** low; a table row with no behavior of its own.

### R1-06 The race grep-audit gates (design 15.4)

- **Change:** T-08 is merged into this task (OV-10): every race gate runs on one shared
  scanner, built here once and reused by the later race gates (R3W-27's rival-store gate).
  - `Source/Parsek.Tests/GrepAuditTests.Race.cs` (partial of the test class) with a managed
    `RaceSourceScan` over the files of `RaceCore/`, `RaceExport/`, `RaceWorld/` (the folders
    that exist when it runs: RaceWorld comes with R3W-02, RaceExport with R3E-02) and
    `Controllers/ParsekRace*.cs`: comment-stripped, string literals masked, `using X =`
    aliases banned, type references matched with the `GuiMockTypeRef` regex shape.
  - `scripts/grep-audit-race-core-no-store.ps1`: no file of `RaceCore` names a type whose
    name ends in `Store`.
  - `scripts/grep-audit-race-no-writer.ps1` + allowlist: the ONE no-writer gate (OV-11; T-15
    is dropped). No race file names a mutating entry point of a store or a persistence
    writer of the save (`GamePersistence`, `ScenarioModule` saves, the store mutators listed
    in the allowlist header). The allowlist states the two writes design 15.4 names
    (`RaceLooks`, `RaceSites`) for R2 and R5 to fill.
  - `scripts/grep-audit-race-no-recorder.ps1`: the one recorder ban (OV-12): no race file
    names `FlightRecorder`, `BackgroundRecorder`, `RecordingStore`, `PendingTreeSlot`,
    `TreeCommitService`, `TreeDiscardService`.
  - "`Recording` types only in the loader": a DLL-free cell in `scripts/arch/test_archview.py`
    over the text scan's type-to-module map (a grep cannot know module membership; the
    `Recording` type list comes from `modules.toml`, not typed by hand). The loader files
    are read from `scripts/race-loader-files-allowlist.txt`, one file per line with its
    reason. The file is created by whichever of this task and R3W-02 lands first (R3W-02,
    wave 1, adds `RaceWorld/RivalFlight.cs`; this task is wave 3): a data file that no cell
    reads yet breaks no rule, so R3W-02 may create it with its one line, and this task then
    adds the cell that reads it (or creates the file empty if R3W-02 has not landed).
    R3W-27 adds its loader entries to that file and writes no second script (OV-12; T-09 is
    dropped).
  - The freeze gate (2026-12-22) lands with R1-25, on this task's scanner: every race file that
    writes under `Parsek/Race/` or to the shared folder asks the one predicate first.
  - The race log tag list (OV-57): a constant `RaceLogTags` in `GrepAuditTests.Race.cs`,
    one plain tag per subsystem (A4; never a nested form like `[Race][RivalLane]`): `Race`
    (R1), `RaceSites` and `RaceLaunchGuard` (R2), `RaceExport` and `RaceSync` (R3E; every
    sync, import and poll line is `RaceSync`, never `RaceImport`), `RivalStore` and
    `RivalLane` (R3W), `RaceBoard` (R4, R6), `RaceLooks` (R5). A cell reds when a
    `ParsekLog` call in a race file uses a tag that is not on the list. This task creates
    the list with `Race` and `RivalLane`: R3W-06 (wave 2) logs the first `RivalLane` line
    and can land before this task (wave 3), so its tag is registered here, not by R3W-06.
    Every other tag joins the list in the task that first logs under it.
- **Proof:** for each gate: the gate fact on the tree; an anti-vacuity cell (the scan sees at
  least the race modules' file count and a minimum reference count, and counts the
  `Controllers/ParsekRace*.cs` files separately, so a glob that finds none reds); a
  planted-red cell (a
  temp copy with `MilestoneStore.` in a `RaceCore` file reds the no-store gate, a
  `RecordingStore.` line in a temp `RaceWorld` file reds the recorder ban and the loader
  cell); a mirror cell (the pwsh script and the managed scan agree on a fixed input). The
  no-writer gate also has T-15's cell: every persistence writer of a `save`-lifetime type
  in `scripts/arch/lifetimes.toml` is on its denylist. Mutation check by hand in the PR
  (plant one line, see red).
- **Registers:** `GrepAuditTests.Race.cs`; `scripts/race-loader-files-allowlist.txt` (created
  here only if R3W-02 has not created it);
  `docs/dev/arch/README.md` names the cell; CLAUDE.md's gate list if it names the family.
- **Size:** M (it absorbs T-08 and T-15's cell). **Depends on:** R1-03 (so the scan
  sees a race file). **PC:** no.
- **Risk:** low; a vacuous gate is the danger, closed by the anti-vacuity and planted-red
  cells.
- **As built (2026-11-17, branch `mp/r1-06-race-grep-audit-gates`, stacked on R1-03):**
  - The shared scan LEXES each race file rather than grepping lines: comments and the contents
    of string and char literals become blanks, interpolation holes stay code, line breaks are
    kept; a raw string literal or an unterminated literal or comment fails closed.
    A preprocessor line (`#` first on its line) is blanked like a comment, and the format clause
    of a hole (from a `:` outside every bracket of the hole to its `}`) is literal text; a quote
    or a line break in a format clause fails closed. `scripts/race-source-scan.ps1` is the same
    lexer in pwsh, dot-sourced by the three gate scripts. The format clause starts at the FIRST
    top-level `:`, even before a second one, as in the compiler (`{global::X}` does not compile,
    `{x::/*}` does, with format text `:/*`). Before any lexing each file is read as UTF-8 (one
    leading byte-order mark stripped) and every character outside tab, LF, CR and 0x20..0x7E
    is refused on its raw line (`[control] U+XXXX` below 0x80, `[non-ascii] U+XXXX` above) and
    read by the lexer as a blank: the compiler ends a line at U+0085, U+2028 and U+2029, takes
    U+001A, form feed and vertical tab as blanks (before a directive too), and drops a format
    character such as U+00AD from an identifier (`Recording<U+00AD>Store` is `RecordingStore`),
    and none of those reach the lexer's model. This replaces the first follow-up's non-ASCII
    check on the masked text, which a comment could hide. A preprocessor line is allowed only
    for `#region`, `#endregion`, `#pragma` and `#nullable` (blanks after the `#` allowed);
    every other directive word, the conditionals `#if` / `#elif` / `#else` / `#endif` first, is
    a `[directive] #<word>` hit on its line: the compiler does not lex a disabled branch and the
    lexer cannot know which branch is disabled, so a `/*` or `@"` inside `#if false` would hide
    the active code after `#endif`. No race file uses one today (the vacuity cell checks). Every
    gate also refuses a `using X =`
    (or `using @X =`) alias and a backslash in code (a unicode-escaped identifier). A member
    deny matches `.Name` and `.@Name`. These came from the R1-06 review and re-review, which
    found each let a real store reference through (the `#region notes /*` comment opener, the
    `{x:/*}` / `{x://}` / `{x::/*}` format clause, the format character, the verbatim member,
    U+2028 / U+0085 ending a line comment, U+001A before a `#region`, a `/*` or `@"` in an
    `#if false` branch); each is a lexer cell, a planted-red cell
    (`RaceGates_ReviewBypasses_AreRedInEveryGate`) and a line of the mirror fixture
    (`MirrorBypass.cs`, `MirrorDirective.cs`, `MirrorRaw.cs`, written as explicit UTF-8 bytes).
    A ban matches its identifier anywhere, so `Parsek.RecordingStore` counts; the
    `GuiMockTypeRef` shape counts the references for the anti-vacuity floor (30 today, floor 24).
  - The no-writer gate's denylist and allowlist are one data file,
    `scripts/race-no-writer-allowlist.txt` (`deny type|member <Name>`, `allow <file> <entry>`, a
    reason on every line; an allow line with no hit left reds). The stores are denied WHOLE: the
    30 `save`-lifetime types of `lifetimes.toml` (a name gate cannot tell a read from a write; a
    race file that reads one, RaceExport's names say, gets an allow line). Also denied:
    `GamePersistence`, `ScenarioRunner`, `ProtoScenarioModule` and a `.OnSave` member call (a
    scenario module's own `override void OnSave` has no dot, so R1-03's `ParsekRaceScenario`
    passes), and the stock state of the two design writes (`KerbalRoster`, `.suit`, `PQSCity`,
    `SpaceCenter`), so the allow lines the header reserves for R2-04 (`RaceSitesWorld.Move.cs`) and R5-11
    (`RaceLooks.cs`) carry weight. `Controllers/ParsekRace*.cs` is scanned by this gate too (the
    plan's race files; design 15.4 says "the three race modules"): R1-10's `ParsekRaceSetup`,
    which adds the race proto and saves the created game, adds its own allow lines with that
    reason. `deny member scenarios` (the stock list of scenario protos, `game.scenarios`) and
    `deny member moduleRef` (the live module behind a proto) close the two routes to a module's
    save that skip the denied type names; no race file has a hit. `.Save` is not denied (too
    many unrelated members share the name). T-15's cell reads `lifetimes.toml` in its real
    shape: a `[[type]]` block's `[type.fields]` table belongs to that type, so a type whose only
    save state is a field counts (none today; the parse gives the 30 that `tomllib` gives), and
    a line in a type it cannot read throws. Its reverse check reds a `deny type` line citing
    `lifetimes.toml` for a type that file gives no save lifetime.
  - What a name gate cannot see, and these gates do not claim: a `global using` alias, or a
    `<Using Alias=...>` item in the csproj, declared in a NON-race file (the alias name is all a
    race file shows), and a wrapper class outside the race folders that calls a store for the
    race file (the race file names only the wrapper). Review catches those.
  - The log tag cell is managed only. It finds the `ParsekLog` members that take a tag by
    reflection (a parameter named `subsystem`), and the tag must be a literal or a
    `const string` of a race file (the same file, or `Type.Name` in the race file declaring
    `Type`); `using static ParsekLog`, a method group and any other expression red. In-game test
    files (`InGameTests/`) are tooling, not race files, so they are not scanned and R1-03's
    `RaceModeInGame` tag is not on the list.
  - The mirror cell has a static half that runs everywhere (folder list, controller glob,
    recorder list, store pattern, the scripts' `MinTypeReferences` default) and a fixed input
    whose managed result is pinned line for line; the scripts are compared on it where pwsh
    exists (CI's runner, Windows). The cloud box that built this has no pwsh, so the pwsh arm
    runs only there.
  - `scripts/race-loader-files-allowlist.txt` is created empty (R3W-02 had not landed); the
    loader cell is `test_archview.RaceLoaderFilesTests`. CLAUDE.md is untouched: its gate list
    names the family by glob only.

### R1-07 Logs and test batches leave `Parsek/Race/` alone (A7, parts 1 and 2)

- **Change:** `scripts/collect-logs.py`: `parsek_sidecar_dirs_to_copy` skips `Race`, and a
  new step writes `race-listing.txt` (relative path, size, modified time; no contents).
  `InGameTestRunner.CaptureBatchFlightParsekSaveSnapshot` skips `Race/`;
  `RestoreParsekSidecarsFromSnapshot` and `ParsekScenario.TestBatchReconcile` keep the live
  `Race/` (move it aside before the delete, back after the copy). The folder name is one
  constant beside the other `Parsek/` subfolder names.
  Built (2026-11-16): the other subfolder names are literals, not constants, and
  `RecordingPaths.cs` is a P7 hot file, so the constant and the keep logic live in a new
  `Recording/RaceDirectoryKeep.cs` (`DirectoryName = "Race"`, `IsInRaceDirectory`,
  `MoveAside`, `MoveBack`; the move-aside goes to a sibling of `Parsek/` and never
  overwrites). Both copy loops of the runner and the reconcile skip `Race/`, so an older
  snapshot that holds one never restores it. The race folder is the one directory directly
  under `Parsek/` spelled exactly `Race` (ordinal), resolved once by
  `RaceDirectoryKeep.ResolveRaceDirectory`; the copy loops skip it only when it resolves on
  their source and the move-aside moves exactly that entry, so what a copy leaves out is
  what the move-aside keeps on a case-sensitive and a case-insensitive file system alike. A
  `race` folder or a file named `Race` is ordinary content, snapshotted and restored.
  `collect-logs.py` keys its copy selection and its listing on one `resolve_race_dir`
  with the same rule. `collect-logs.py` writes
  `race-listing.txt` at the bundle root (`RACE_DIR_NAME` there; the harness cell
  `test_collect_logs_race.py` keeps it equal to the C# constant). R1-08's `RaceFolder`
  can reuse `RaceDirectoryKeep.DirectoryName` for its root.
- **Proof:** harness `scripts` and `harness/lib` suites (`SnapshotSourceSyncTests` reads the
  collect-logs layout and must stay green); xUnit over the pure "which dirs" helpers of the
  runner and the reconcile with a temp folder holding `Race/`; log `[TestBatch] kept
  Parsek/Race/ (n files)`.
- **Registers:** `scripts/grep-audit-parsek-file-deletes` allowlist counts if a delete site
  moves; `CLAUDE.md` "Scripts" line for `collect-logs.py` (mentions the listing).
- **Size:** S. **Depends on:** none. **PC:** no.
- **Risk:** low; an in-game batch crash path is the one that cannot run headless, so the
  reconcile change keeps the existing code shape and only filters a directory name.

### R1-08 Read side: codecs, timestamps, local race directory, session

- **Change:** every member below has its first production or tooling caller in this pull
  request (the session, the race scenario, the `status` action); a member whose first caller
  comes later is specified here and lands with that caller, as an edit to this task's file
  (A1, the uncalled-method ratchet).
  - `RaceCore/RaceManifest.cs`: `RaceManifest`, `PlayerManifest`, `RaceLocal` values (design
    6.1) and their READ codecs over `ConfigNode` (`race.cfg`, `player.cfg`, `local.cfg`).
    `kind` other than HUMAN is refused (`kind-unsupported`). Callers here: the session
    reads `local.cfg` and the local `race.cfg` copy, and, when `local.cfg` is missing, the
    display name and look back from the newest own standing in the own mirror (R3E-01 adds that
    read), else from the local copy `Race/own/player.cfg` (design 15.7).
    `player.cfg` is a write-once join record (design 6.1, review 2026-12-22): ids, slot, join time
    and the name and look chosen when joining. A later name or look lives in `local.cfg` and in
    the player's next standing, so no shared file is ever edited in place.
    `RaceLocal` also carries four optional, additive keys from the start (OV-27; section 9,
    item 6), held as plain readonly fields so the read path stores them and R1-10's writer
    writes each back when present, with no accessor method of their own: `lastSyncRealTime`
    (written by R3E-17), `lastStandingDigest` (R3E-04), `firstImportDone` (false written by
    R1-11's join, true by R3E-18) and the `SHOW` block (kept as the node read). A typed
    reader, setter or accessor lands with its first caller (R3W-13 the SHOW reader, R4-10
    the SHOW setter, R3E-04 / R3E-17 / R3E-18 their keys). R1-10 added `PART_SETS` and the link's
    `partSets`; R1-19 adds `contentTableId` and `allowUnscoredPlay` to both files (design 6.1), to these
    codecs and to R1-10's writers, with their first callers.
  - `RaceCore/RaceTimestamp.cs`: parse `yyyy-MM-ddTHH:mm:ssZ` (design 6.5), called by the
    manifest reads. `Format` lands with R1-10's writers. A stamp is the PC clock as it is, in
    UTC; nothing corrects it (design 6.5, 2026-12-22; there is no `NextStamp`).
  - `RaceCore/RaceIds.cs`: `race_` / `p_` + 32 hex; validation through P7-01's floor check,
    called by the read codecs. R1-08 ships validation only; id generation lands with
    R1-10 (Create mints both ids). R3E-01 adds the 8-character short id with its
    collision check and collision lengthening (design 6.3, OV-24); no R1 task calls it.
  - `RaceCore/RacePorts.cs`: `IRaceFolder` under the LOCAL race directory (design 15.3).
    R1-08 ships `TryRead` (the session's reads); R1-10 adds `SafeWrite` (Create's local
    files). R3E-01 adds the rest, which no R1 task calls: `List`, `Move`, `Exists`, and
    `Delete` if it is its first caller (OV-22); there is no second folder port.
  - `RaceWorld/RaceFolder.cs`: the adapter over `FileIOUtils`, rooted at
    `<KSP root>/saves/<save>/Parsek/Race/`, computed in RaceWorld from
    `KSPUtil.ApplicationRootPath` and `HighLogic.SaveFolder` (section 9, item 11; OV-23).
  - `RaceWorld/RaceSession.cs` and `RaceWorld/RaceRuntime.cs` (R1 owns both, OV-26): the
    session holds the link, `RaceLocal` and the local `race.cfg` copy. The ONE static is
    `RaceSession.Current`, set only by the session's own `Attach` / `Detach`;
    `RaceRuntime` is the facade, and `RaceRuntime.Current` forwards
    (`RaceSession.Current?.Runtime`) with no backing static; its first caller is the
    `status` action below. R3W-08 and the R4 / R6 tasks
    extend these two types (the first caller of a facade member adds it: R4-09
    `CurrentBoard`, R4-10 the SHOW setter, R3W-26 `TryWatchRivalFlight`, R6-06 `KnownParts` /
    `KnownBodies`, OV-39). `ParsekRaceScenario.OnLoad` builds and attaches the session
    when the gate says `IsRaceActive`; `OnDestroy` detaches. A missing `local.cfg` gives a session
    with no folder ("ask for the folder again", design 15.7).
  - Test type `Source/Parsek.Tests/Generators/InMemoryRaceFolder.cs`: the one in-memory
    `IRaceFolder`, reused by every later race test (OV-17).
  - Seam verb `RaceCommand`, action `status` only (OV-01; E.6): new
    `TestCommands/TestCommandRaceCommand.cs` with a `KnownActions` table (the `RouteCommand` shape)
    and its applier partial. Single-phase, read-only, no arguments: prints, through
    `RaceRuntime.Current`, the gate decision, the race mark (race id, player id, slot), look, folder
    state and last sync of the current session. T-12 adds `set-folder`, T-19 `sync`, `offline` and
    `online`.
- **Proof:** xUnit `RaceManifestCodecTests`, `PlayerManifestCodecTests`,
  `RaceLocalCodecTests` (each required key's refusal reason; unknown blocks ignored; the four
  optional keys absent and present; `raceFormat` newer refused; `de-DE` pin),
  `RaceTimestampTests` (parse, bad stamps refused; the round trip with R1-10's `Format`),
  `RaceIdsTests` (the fixed character set on both platforms), `RaceSessionTests` over
  `InMemoryRaceFolder` (`local.cfg` missing reads name and look from `own/player.cfg`);
  `TestCommandRaceCommandTests` (parse, unknown action refused); a harness source-sync cell
  for `KnownActions` (it is not a closed-arg row, so no other gate sees it). Logs: `[Race]
  Session: raceId=.. folder=<set|missing> name=.. look=..`.
- **Registers:** `TestCommandVerbs.ImplementedVerbs` + the `hlib.py` rows and their sync
  test; `design-autotest-command-seam.md` (known-verb row and the `status` contract);
  `lifetimes.toml`: `RaceSession.Current` is `scene` ("attached by the race scenario's
  OnLoad, detached in its OnDestroy"); `headless_pins.toml`; `log_tags.json`.
- **Size:** M. **Depends on:** R1-04, P7-01, R3W-02 (the RaceWorld module registration, with
  `RivalFlight.cs`; R1-08's `RaceWorld/` files need the rule). Carries R1-09. **PC:** no (the
  session's in-game proof rides on T-13's lane RACE-1).
- **Risk:** medium; reading `local.cfg` on every scene's `OnLoad` is a small file read on
  the main thread from the LOCAL directory, which design 15.9 allows.
- **As built with R1-09** (`948d7b910`, `499c91a35`, #3439; later tasks follow this):
  - `race.cfg` and `player.cfg` must carry `raceFormat`, read first: a newer one is refused as
    `format-newer` before any other key is judged. `local.cfg` honours one when it is there.
    Reasons: `missing:<key>`, `bad-value:<key>`, `kind-unsupported`, `player-id-mismatch`. Look and
    slot are 0..3, the game's name is at most 64 characters (`MaxGameNameLength`) and a player's is cut to 8
    where it is read (`MaxPlayerNameLength`, owner ruling 2026-12-23). A file over 256 KB, 10000
    lines or 16 levels is not parsed.
  - The session is opened and dropped by `ParsekRaceBoot.ReconcileSession` after the load, not by
    `ParsekRaceScenario.OnLoad`: Parsek can turn off or on late in a load. A driver that needs "the
    session starts now" hooks there.
  - The ports are `IRaceFolder.TryRead(path, maxBytes, ...)` and `IRaceSharedFolder.TryList(dir,
    maxEntries, ...)` / `TryRead`; no member throws, each says why it could not. R1-10's write
    members and R3E-01's `List`, `Exists`, `Move`, `Delete` take the same form. Paths are checked by
    `RacePathRules`; `RacePlayerFolders` lists at most 256 entries and opens only exact player ids.
  - `RaceClash` carries `SameSiteAs`, `LaterAtSite`, `Look`, `LookChanged`.
  - `RaceIds` uses P7-01's floor check, which accepts `NUL`, `con` and trailing dots. The local ids
    (`race_`, `p_` and 32 hex) cannot be such a name; recording and tree ids from a rival can, so
    R3E-01 has a stricter check of its own.

### R1-09 Seats, slots, looks and names (`RaceSlots`)

- **Change:** `RaceCore/RaceSlots.cs`, pure over a list of `PlayerManifest` values: `OrderPlayers`
  (by `joinedRealTime`, ties by `playerId`); `RacePlayers` (the first four; a fifth and later
  folder is ignored and reported). **A seated player keeps the seat** (reviews of 2026-12-22): **seats
  are ranked by who has SHARED, never by who has launched.** From
  R3E-18 on, which can say who has shared, players with a complete standing come first in that
  order and the join time ranks only the rest. **The player of site 0 is always seated** (corrected
  2026-12-22, from R1-11's review): that is the creator, whose record can arrive last in a folder that
  is still syncing, and a race never loses the player who made it. Site 0 is never handed out to
  anybody else, also while its record cannot be read. A `player.cfg` that arrives late with an early join
  time, or one written by a slow clock, would otherwise push out somebody who has raced for days.
  Players who share have always imported first (`firstImportDone`), so a fifth learns that the game
  is full before writing any standing: told once, "This game already has four players.", and the
  own save plays on without sharing. The order decides seats only, never who moves at one site
  (R1-27, the one rule that asks about the first launch) or who changes a look, which stay with the
  join time; `FirstFreeSlot` (0, 1, 2, 3 order,
  design 7.3); `FreeLooks` and `FirstFreeLook` (design 7.4); `ResolveClashes` returning, for the
  local player, `SameSiteAs` and a changed look when this player is the later joiner with a taken
  look. A same-moment space center clash is only reported by this task; the rule is the owner's
  answer of 2026-12-22, the later one moves before the first launch, and R1-27 builds the move. The
  slot, look and name of another player are the ones in their newest standing's `LOOK` block when
  there is one, else the ones in `player.cfg` (R3E-18 passes them in; before R3 there is no
  standing); `IsNameTaken` (trimmed, case-insensitive, invariant). `StartOverSeat(playerId)` (keeps
  id, slot and look) is specified here and lands with its first caller, R1-11's `StartOver` (A1).
  Seats are always four, with no setting, and there is no member that removes a player: a player who
  stops playing keeps the seat, the space center, flights, flags and points (owner, 2026-11-15).
  - First caller (A1): `RaceCommand action=status` gains the session's shared folder: the
    seats (`OrderPlayers`, `RacePlayers`, a fifth folder reported), the free slot and free
    looks, the local player's clash outcome (`ResolveClashes`) and whether its display
    name is taken by another seat (`IsNameTaken`). To read the folder this task creates the
    read half of the shared-folder port, `IRaceSharedFolder` (`List`, `Read`) in
    `RaceCore/RacePorts.cs`, and its main-thread adapter `RaceWorld/RaceSharedFolder.cs`
    (section 9, item 9); R1-10 adds the write members and the checks.
- **Proof:** xUnit `RaceSlotsTests`: four joins in order give 0, 1, 2, 3; a seat taken out of order
  (slot 1 held) gives 0 then 2; two simultaneous joins on one slot: the later one gets the "same
  site" flag; a slot given by a standing wins over the one in `player.cfg`; two on one look: the
  later one gets the first free look; ties broken by player id; five folders: the latest is
  ignored; five folders of which the one with the EARLIEST join time has no standing and the others
  have: that one is ignored (lands with R3E-18); name clash rules; the start-over cell lands with
  R1-11; `status` output cells over `InMemoryRaceFolder` and a fake shared folder.
- **Registers:** the `status` contract text (seat lines); `headless_pins.toml`.
- **Size:** S to M. **Depends on:** R1-08. Lands in R1-08's pull request (2026-12-22). **PC:** no.
- **Risk:** low; pure rules. R3E-18 calls `ResolveClashes` again after each import.

### R1-10 Create a race (setup core, write side)

- **Change:**
  - Members specified earlier that Create is the first caller of (A1): WRITE codecs for
    `race.cfg`, `player.cfg`, `local.cfg` in `RaceCore/RaceManifest.cs` (the four optional
    `local.cfg` keys written back when present); `RaceLinkCodec.Write` (R1-03);
    `RaceTimestamp.Format` and the id generation of `RaceIds` (R1-08); `IRaceFolder.SafeWrite`
    and `RaceFolder`'s implementation (R1-08); the write members of R1-09's
    `IRaceSharedFolder` and `RaceSharedFolder`. `RaceCore/RaceModDiff.cs` (the joiner's
    informational diff) lands with its first caller, R1-11.
  - `RaceCore/RaceDifficulty.cs`: the race's difficulty list, `RaceDifficulty.Keys`, an
    explicit, ordered list of STOCK difficulty settings only, named field by field: forty-three
    keys, every one a gameplay setting of the stock difficulty panel, in five parts:
    - the three settings of `GameParameters.FlightParams` that the panel shows (full review F4,
      2026-12-22): `CanQuickLoad`, `CanRestart`, `CanLeaveToEditor` (:117, :137, :139). They are the
      panel's first two rows ("Allow Reverting Flights" sets `CanRestart` and copies it to
      `CanLeaveToEditor`, DifficultyOptionsMenu.cs:362-402), and the Hard preset turns all three
      off (:1866-1868). Without them only the creator of a Hard game would play without quickload
      and revert. The rest of `FlightParams` is not on the panel and is left out;
    - the eleven fields of `GameParameters.DifficultyParams` in declaration order
      (`AutoHireCrews`, `MissingCrewsRespawn`, `RespawnTimer`,
      `BypassEntryPurchaseAfterResearch`, `AllowStockVessels`, `IndestructibleFacilities`,
      `ResourceAbundance`, `ReentryHeatScale`, `EnableCommNet`, `AllowOtherLaunchSites`,
      `persistKerbalInventories`; decompiled GameParameters.cs:203-226);
    - the nine career values of `GameParameters.CareerParams` (`StartingFunds`,
      `StartingScience`, `StartingReputation`, `FundsGainMultiplier`, `RepGainMultiplier`,
      `ScienceGainMultiplier`, `FundsLossMultiplier`, `RepLossMultiplier`,
      `RepLossDeclined`; :228-249; `TechTreeUrl` is a file path, not a difficulty setting,
      and is left out);
    - thirteen settings of the stock custom node `GameParameters.AdvancedParams`
      (:251-364), in declaration order: `AllowNegativeCurrency`, `PressurePartLimits`,
      `GPartLimits`, `GKerbalLimits`, `KerbalGToleranceMult`,
      `ResourceTransferObeyCrossfeed`, `ActionGroupsAlways`, `BuildingImpactDamageMult`,
      `PartUpgradesInSandbox`, `PartUpgradesInCareer`, `EnableFullSASInSandbox`, then the
      two properties `EnableKerbalExperience` (:307) and `ImmediateLevelUp` (:364), which
      stock saves like the fields (a custom node writes its public fields and properties,
      :611, :920). Left out: `PartUpgradesInMission` and `EnableFullSASInMissions`, which
      stock shows only in a Mission game (`gameMode = MISSION`, :285, :291), and a race is
      Sandbox, Science or Career, so they cannot be changed in a race save;
    - the seven fields of the stock custom node `CommNet.CommNetParams`
      (il/acs.il:1917783-1917829), in declaration order: `requireSignalForControl`,
      `plasmaBlackout`, `rangeModifier`, `DSNModifier`, `occlusionMultiplierVac`,
      `occlusionMultiplierAtm`, `enableGroundStations`.
    Never the whole `GameParameters` node. A `CustomParameterNode` is included only when it
    is one of those two stock types, matched by exact type, and only for the fields named
    here; never Parsek's own (`ParsekSettings`) and never another mod's. The field names are
    unique across the five parts, so each key is the bare field name. The manifest's
    `DIFFICULTY` node holds exactly these keys in this order; `difficultyDigest` = SHA-256
    (hex) of their invariant `key = value` text in this order. Pure over strings (RaceCore
    is headless); the live read of the forty-three values from a game's `Parameters`
    (`Flight`, `Difficulty`, `Career`, `CustomParams<AdvancedParams>()`,
    `CustomParams<CommNetParams>()`) sits in `RaceWorld/RaceInstallFacts.cs`, and Join
    applies the forty-three values to the mode's default `GameParameters` (R1-11). R3E-15's
    standing copy and R6-05's mark use this one list.
  - `RaceCore/RaceFolderCheck.cs`: pure checks of design 7.2 and 6.3 over
    `IRaceSharedFolder` (exists, writable, empty, holds a race with id X, longest
    expected path under 250 characters for both the shared layout and the local cache).
    R1-10 creates the path-length check with a conservative constant for the longest
    expected path, held in this R1 file; R3E-01 (lands later) replaces the constant with
    the computed longest expected path and updates this call site. The port stays the
    setup's own beside R3E-16's `IRaceTransport` (R3E-16 as built).
  - `RaceCore/RaceCalendar.cs`: the minimal date rule under R4-01's name and reason
    (OV-30): `TryAcceptDateRule(dateUnit, out reason)` refuses a `dateUnit`
    other than `SECOND` with `date-unit-not-second`; R1 does not check `calendar`. R4-01
    extends this file (calendar rules, `calendar-unknown`, the second comparison and the
    display arithmetic) and adds no second rule.
  - `RaceCore/RaceInstallCheck.cs`: newer `raceFormat`, the date rule above, Making History
    missing with `alternateSites`, and an empty modified-Kerbin slot (a check that always
    passes in R1; R2-02 fills it with `RaceSites.CheckKerbinStock`, OV-31). Each refusal has
    its exact reason string. Create runs the whole check over the manifest it builds, so
    every rule, the date rule and the slot included, has its caller in this task (A1).
  - `RaceWorld/RaceInstallFacts.cs`: the live reads
    (`ExpansionsLoader.IsExpansionInstalled`, the loaded mod list from `AssemblyLoader`,
    `ParsekTimeFormat.Calendar` for the calendar), each in a `NoInlining` core. The Kerbin
    reads are R2-02's (`RaceWorld/RaceSitesWorld.Kerbin.cs`).
  - `Source/Parsek/Controllers/ParsekRaceSetup.cs` (Controllers): `Create(RaceCreateRequest)`
    validates, then makes the save first and writes the shared folder last (full review F11:
    the other way round a crash or a full disk in between leaves a race nobody plays, or takes
    one of the four seats for good). It calls P10-01's separate steps itself:
    `NewSaveStarter.CreateGame(saveFolder, mode,
    parameters, flagUrl)`; then its own before-start step on the returned game, which adds
    the `ParsekRaceScenario` proto with the link through stock's
    `Game.AddProtoScenarioModule(Type, params GameScenes[])` (it writes the scene list; a mark
    with an empty `scene =` throws at the next load, section 3.8), writes
    `Parsek/Race/local.cfg`, the local `race.cfg` copy and `Race/own/player.cfg`, and saves
    `persistent.sfs`; then the shared folder, `players/<id>/player.cfg` first and `race.cfg` last
    (safe-write), since `race.cfg` is what makes the folder a race; then
    `NewSaveStarter.StartGame(game)`. **All or nothing** (2026-12-22; it replaces "the save stays"):
    when any step fails, a shared write included, Create removes the new save and its own shared
    files, touches nothing that was there before, and the reason shows. P10-01 has no callback
    parameter; the step is plain code between the two calls (`onGameNewStart` has fired by
    then, as in stock's order). The save name is `<race name> - <display name>`, sanitized
    and capped by the path budget; an existing save folder (through
    `NewSaveStarter.ResolveSaveDirectory`) is refused, so the delete step is never called
    (no overwrite, no new delete site). Every write under `Parsek/Race/` and to the shared folder
    asks R1-25's `RaceFreeze.WritesAllowed` first; at the main menu nothing holds it.
  - Seam verb `RaceSetup`, action `create` (OV-01; T-11 is dropped and replaced by this task
    and R1-11): new `TestCommands/TestCommandRaceSetup.cs` (pure parse) and
    `ParsekTestCommandAddon.RaceSetup.cs` (applier). Two-phase like NewGame: quit to the
    main menu, then create through P10-01's core and `ParsekRaceSetup.Create`. Arguments
    (T-11's names): `action`, `race` (race name), `mode`, `preset`, `folder` (a lane passes
    T-03's `${raceShared}`), `name` (display name), `look`, `sites=on|off`
    (`alternateSites`), `endDate`, `noRetakes`, `as=<suffix>` (the created save's name, so a
    lane names it in advance). Refusal reasons are the setup dialog's (design 7.2) verbatim,
    so a lane can drive each. Budget 300 s. The verb marks nothing itself: R3E-08 marks the
    save as tool-used at seam arming (OV-33).
  - What the writers refuse, because the file would not read back (R1-08 as built): a typed name
    with a brace, `//`, a control character or more than 64 characters for the game and 8 for a player; `Ghost`
    as a player's name, which the player's own replays are labelled with; a folder path with `//` in it
    (a network share is written with backslashes). Also an invisible character in a name (zero-width
    characters, direction marks: Unicode's Format class), because two players' names could then look
    the same. Reasons `race-name-*`,
    `display-name-*` and `folder-characters`, the same words in the dialog (R1-15, R1-17, R1-18).
    Every file ends with a
    line end, or its last value is read as cut.
- **Proof:** xUnit `RaceFolderCheckTests`, `RaceCalendarTests` (the `date-unit-not-second` refusal;
  R4-01 adds its cells) and `RaceInstallCheckTests` (every refusal reason, path budget edges, the
  Kerbin slot passing), `RaceManifestWriteTests` (write then read gives the same value, the four
  optional `local.cfg` keys included; byte pin of a canonical `race.cfg`; each refused character, a
  game's name of 64 and 65 characters and a player's of 8 and 9, a network path with backslashes round trips), `RaceDifficultyTests`
  (the key list in its order, pinned against a reflection read of the stock classes' public
  fields and saved properties, less the named exclusions, `FlightParams` by its three names, so a
  new stock setting reds; the Hard preset's copy says False for those three; the digest of
  a fixed value set pinned; changing a `ParsekSettings` value, or adding a mod's
  `CustomParameterNode`, leaves the copy and the digest unchanged; changing an `AdvancedParams`
  value (`GKerbalLimits`) or a `CommNetParams` value (`plasmaBlackout`) changes the digest and names
  that key; `de-DE` culture gives the same digest), the `RaceLinkCodecTests` and
  `RaceTimestampTests` round trips (their writers land here), `RaceCreatePlanTests` (request to files
  plan) and `RaceSetupRunTests` (the write order, `race.cfg` last; a step that fails, a shared write
  among them, leaves neither a save nor a shared file and names the reason; an existing save or race is
  never touched), `TestCommandRaceSetupTests` (every arg, every refusal) and a harness
  `RaceSetupSourceSyncTests` cell like `NewGameSourceSyncTests`. Harness lane RACE-1 (T-13). Logs:
  `[Race] Create: raceId=.. folder=.. save=.. slot=0 look=..`, `[Race] Create refused: reason=..`.
- **Registers:** `TestCommandVerbs.ImplementedVerbs`; `design-autotest-command-seam.md`
  (known-verb row and a `#### RaceSetup` contract); the hlib rows beside the NewGame rows;
  the `lanecatalog.py` operation map; `TestCommands` placement is automatic (its folder
  rule); the delete gate (expect no change); `lifetimes.toml` (no statics expected);
  `headless_pins.toml` (`RaceCalendar`); `log_tags.json`.
- **Size:** M. **Depends on:** R1-08, R1-09, R1-25, P10-01; soft: S6 (steps (c) and (d)). **PC:**
  yes, through RACE-1 (T-13).
- **Risk:** high; the first Parsek code that creates a save, and the race mark must be on
  disk before `SpaceCenterMain` reads `persistent.sfs`; RACE-1 asserts the gate line in the
  Space Center scene of the new save.
- **As built** (`aa3c34860`, review fixes `9d3b1648e`, in review; todo id `MP-RACE-CREATE`):
  - `ParsekRaceSetup.TryPrepare` runs every check with nothing made; `Create` is that plus `Run`,
    the writes and their undoing. `RaceCreatePlan` (pure) holds the bytes of the three files.
  - Order: the save (stock's create, the three local files, the mark, `persistent.sfs` read back to
    see that it holds the mark), then the shared `player.cfg`, then `race.cfg`. `start-failed` is the
    one failure that undoes nothing: the race and its save are whole and open from the menu. Only a
    crash of the game between stock's first write of the save and ours leaves something, an ordinary
    save with no race.
  - Reasons: one token each in `RaceSetupReasons.All`, mirrored by `hlib.RACESETUP_CREATE_REASONS`,
    with a detail after a space where a cause is known; `left-behind` is added when the undoing
    could not remove everything. Names: `race-name-empty`, `-too-long`, `-characters`, `-invisible` and the
    same four for `display-name-`. No path is logged or sent over the seam.
  - **A folder with players but no `race.cfg` is refused** (`folder-has-players`): it is a race
    whose file is gone or still on its way, and R3E-20 puts it back.
  - `RaceCore/RacePartSets.cs` landed here, not later: `PART_SETS` in `race.cfg` and in the mark. A
    request that names no set gets the creator's installed ones; the seam's `parts=mh|bg|rsp|
    installed`.
  - The ports have ONE write member, `SafeWriteNew`: it creates a file and never replaces one, and
    `UndoWrites` removes only what the same object wrote. A task that must REPLACE a file (R1-18's
    `local.cfg`, R3E's own mirror) adds a replacing write with its first use.
  - **The undoing** (`RaceWriteTrail`): each file is noted before its rename, so one that happened and
    still reported a failure is taken back too; only files that hold our own bytes are removed; it waits
    out a brief lock (150 ms at most for each rename or removal) and never calls a drive or a share
    that has dropped out "clean".
  - **`player.cfg` carries `raceId`** (optional; a record without one counts as this race's). When two
    creators use one synced folder at the same moment, one `race.cfg` stays, and the record of the game
    that lost takes no seat, site, look or name in the one that stayed. `RaceCommand status` lists it
    as `otherRace`. The game that lost keeps an ordinary save whose race is not in the folder.

### R1-11 Join a race and start over in my seat

- **Change:** `ParsekRaceSetup.Join(RaceJoinRequest)`: anyone with the folder may join at any time
  while a seat is free, with no password (owner, 2026-11-15). It reads `race.cfg` and the player
  folders through `IRaceSharedFolder`, runs the install checks (Making History when the race shares
  launch sites), refuses a full race or a taken name, takes `FirstFreeSlot` and the chosen free
  look (a player folder that cannot be read yet may be a join still on its way: while there is one,
  its seat, site and look are not known to be free, so the page says so and Join waits for
  Check to read it, or for the player's "join anyway"), creates the save, and writes the new
  `players/<p_id>/player.cfg` with `joinedRealTime` last (full review F11: a seat is taken only when
  there is a save to play it). All or nothing like Create: a step that fails leaves no save and no
  player folder, and says why. It goes through R1-10's `Run` steps and `RaceSetupReasons`, whose
  words gain the join's own (`race-missing`, `race-full`, `display-name-taken` and the like). The
  folder check is the reverse of Create's: `race.cfg` must be there and read. A display name is
  compared with the taken ones after trimming and without regard to case, and a name with an
  invisible character is refused (R1-10), so two names never look alike. The save comes from the
  manifest's `gameMode` and `DIFFICULTY` node (the mode's default `GameParameters` with R1-10's
  forty-three `RaceDifficulty.Keys` values applied, S6) through the same P10-01 sequence as Create
  (`CreateGame`, its own before-start step, `StartGame`; no callback parameter); the `local.cfg` it
  writes carries `firstImportDone = false` (OV-27; R3E-18 sets it true). A display name that is taken by
  a player folder with no standing (a join that broke off, or a player who has not flown yet) is offered
  as "start over as" without the warning, because nothing is lost by it. `StartOver(playerId)`: same,
  with the existing id, slot and look, and a fresh save name; it touches none of the shared folder's
  player files (`player.cfg` is write-once). Seam verb `RaceSetup`, action `join` (OV-01), in the files
  R1-10 created: T-11's argument names `folder`, `name`, `look`, `as`, plus `startOverPlayerId` for
  start over (accepted departure, A3). First callers landing here (A1): `RaceSlots.StartOverSeat`
  (R1-09's file), `RaceCore/RaceModDiff.cs` (the mod differences, listed as information) and
  `RaceCore/RaceText.cs`: `Clean(string text, int maxLength, int maxLines)` for every text that comes
  from another player (PC review F11: a name `<size=80><color=red>Ana` would redraw labels, board and
  messages). It drops `<` and `>` (KSP's text and its `<<1>>` patterns read both), control characters
  and line breaks past `maxLines`, trims, and cuts at `maxLength`: 8 for a player's name, 64 for the
  game's, a mod's or a part's, 100 for
  a vessel, mission or site name, 400 in 8 lines for a plaque (default numbers). An empty result reads
  "(no name)". Here for the names the Join page shows; R3E-18 calls it for all the rest, and brings the
  file itself when it lands first.
- **Proof:** xUnit `RaceJoinPlanTests` (late join takes slot 1 then 2; the "no retakes"
  late-join note flag is set when the race has standings; full race; taken name; start
  over keeps the seat; the same name with an empty folder offers it without the warning; an
  unreadable player folder is reported and not passed over; `player.cfg`
  is written after the save; mod differences listed; `firstImportDone = false` written);
  `RaceSlotsTests` gains the start-over cell, `RaceModDiffTests` the diff, `RaceTextTests` the
  cleaning (tags, `<<1>>`, tabs, line breaks, lengths, an empty result);
  `TestCommandRaceSetupTests` gains the join cells. Harness lane RACE-1 (T-13). Logs:
  `[Race] Join: raceId=.. playerId=.. slot=.. look=.. late=..`, `[Race] Join refused:
  reason=..`.
- **Registers:** the `join` rows in the seam contract and hlib; `log_tags.json`.
- **Size:** M. **Depends on:** R1-10. **PC:** yes, through RACE-1 (T-13).
- **Risk:** medium; two machines joining at once is only provable with two installs; the
  pure clash rules carry it here, and R3's import re-check finishes it.
- **As built** (`3e30c15d0`, in review; the review's two findings are being fixed):
  - The save comes first, then the one shared write, the player's own `player.cfg`. After it the players
    are read AGAIN: when somebody who joined at the same moment holds the seat, everything is undone and
    the join runs once more, three times at most.
  - The seat order is R1-09's: who has shared, then join time, then player id, with site 0's player
    always in. The first build ranked by who had LAUNCHED; that was wrong. The first launch decides one
    thing only, whether the later of two at one site still moves (R1-27).
  - A player folder that does not read keeps its seat. Site 0 is never handed to a joiner.
  - Start over keeps seat, site, look and name, writes nothing to the shared folder and always makes a
    new save.
  - `RaceSetup action=join` has its harness mirror; `RaceCommand action=status` gains `moveToSlot`.

### R1-12 Register the race formats with a golden folder

- **Change:** this task registers BOTH race rows, because R1-10 already writes `race.cfg`
  and `player.cfg` carrying `raceFormat` (OV-15, supervisor decision). `SaveFormat.cs`:
  rows `race-link` (baseline 1, current 1) and `race-exchange` (baseline 1, current 1),
  each with a literal constant; cells in `RaceFormatPinTests` (R1-03's class) pin them equal
  to `RaceFormat.LinkCurrent` and `RaceFormat.Current`. New golden folder, the next free
  number when this task lands (expected today: `Fixtures/FormatGolden/v4/`, since main holds
  `v1` to `v3`; README rules 5 and 10: if main takes that number first, the branch renumbers at
  the next merge of main,
  and the folder is frozen only at the final merge): what R1 writes, by a skipped generator
  test
  (`FormatGoldenRaceGeneratorTests`, `PARSEK_WRITE_FORMAT_GOLDEN=v4`; the names say what the
  folder holds, because main owns `FormatGoldenV2Tests` and `V3Tests`) that runs through T-01's
  `SaveWriterDriver` and the production writers: a race save (the fresh-career save plus a
  `ParsekRaceScenario` node holding the link), `race.cfg`, `own/player.cfg` and
  `Parsek/Race/local.cfg`; its `formats.txt` names both rows at 1 and `save=2`;
  `checksums.txt` extended. `FormatGoldenRaceTests` load it through the production readers.
  R3E-04 registers nothing and bumps nothing; it adds golden `v5` (a standing, its payload
  and an own mirror at `race-exchange = 1`) through the same driver.
- **Proof:** `SaveFormatTests`, `SaveFormatGoldenGateTests`, `FormatGoldenRaceTests`,
  `RaceFormatPinTests`.
- **Registers:** `Fixtures/FormatGolden/README.md` gains a `v4` section.
- **Size:** S. **Depends on:** R1-03, R1-10, T-01. Must land before R1-14. **PC:** no.
- **Risk:** low; the one trap is editing a frozen folder, which the gate refuses.
- **As built** (`7396b273f`, reviewed clean, in review with R1-11): golden `v4` is the save of a race's
  creator, written once through the production writers; `FormatGoldenRaceTests` load it and join the
  race in it. The module may not name `RaceFormat`, so the numbers are repeated and `RaceFormatPinTests`
  holds them equal. **R1-23 is NOT in it** (corrected 2026-12-22): `v4` has no `testGame` key, which is
  the case R1-23 needs (a manifest without the key reads as False).

### R1-13 Harness lanes MP-1 and MP-2

Dropped: replaced by T-13 (OV-02).

### R1-14 The Start New window and the setup dialog shell

Owner, 2026-12-22: "the UI should look like stock KSP, and I was thinking of adding a new window for
Singleplayer / Multiplayer before the career type selection".

- **Change:**
  - The pages, each a stock `PopupDialog` over `MultiOptionDialog`, 500 wide like stock's new-game
    window, controls 200 x 30, bottom buttons 80 x 30, skin `MainMenu.guiSkinDef`. One dialog name
    per page, all with the prefix `Parsek`; going to another page closes one and opens the next in
    the same place. The typed values live outside the windows, because Escape closes any popup.

    | Page | About | What | Task |
    |---|---|---|---|
    | 1 Start New Game | 190 high | Singleplayer, Multiplayer, Cancel | R1-14 |
    | 2 Multiplayer | 230 high | Create a game, Join a game, Continue a game, Back, Cancel | R1-14 |
    | 3, 4 New Multiplayer Game (1/3), (3/3) | 540 (460 before R7-02), 470 high | the creator's choices | R1-15 |
    | between them (2/3) | 460 high | the gameplay mods of the game (since 2026-12-24) | R1-28 |
    | 5, 6 Join (1/2), (2/2) | 220 (180 before R7-02), 480 high and more with notes | the folder, then the race and your seat | R1-17 |
    | 7 Continue | 400 high | the saved multiplayer games | R1-26 |

    More than one page for Create and for Join, because one of about 650 would leave a 1080p screen at 200%
    UI scale. A popup shows no Parsek hover text, so everything a player needs is on the page.
  - `Source/Parsek/Controllers/ParsekRaceMenu.cs` (Controllers): `[KSPAddon(Startup.MainMenu,
    false)]`; implements `IRaceSetupHost`. It adds no menu entry (owner, 2026-12-22). Pressing
    stock's Start New opens a new window with two choices, Singleplayer and Multiplayer, and a way
    back. Singleplayer opens stock's own window that picks the game type, unchanged. Multiplayer
    opens the setup dialog. How: after `MainMenu` has set `newGameBtn.onTap`, keep that callback
    and put the addon's own in its place; Singleplayer calls the kept one (section 3.8), so
    another mod's change to stock's window still runs. No Harmony patch and no cloned button. The
    window holds a `ControlTypes.MAIN_MENU` lock while it is open and releases it on EVERY way out
    (both choices, Cancel, Escape through `OnDismiss`, a failure, the scene ending), as stock's
    `NewGame` does: Enter on a menu button keeps that button dead until such a lock is released
    (`MainMenu.KeyStrokeLock`), so a lock left behind, or none taken, would kill Start New.
  - The window's look: a stock `PopupDialog` in the skin of stock's own new-game window, the same
    width and buttons, and it works with the arrow keys and Enter as stock's does
    (`MenuNavigation.SpawnMenuNavigation`). The ruling is "visually similar to stock KSP UI"
    (owner, 2026-12-22), and it binds the setup dialog's pages too (R1-15, R1-17).
  - `UI/RaceSetupDialog.cs`: page 2 and the frame every page uses (open, close, next, back, the kept
    values). `IRaceSetupHost` is declared in the same file (the `IMergeFlowHost` precedent) so UI
    never names Controllers. Its members land with their first callers (A1): `Create` with R1-15's
    page, `Join` (a start over included) with R1-17's, `Continue` with R1-26's, the folder-only mode with
    R1-18's Change button. A button of page 2 whose page has not landed is greyed.
  - `.claude/CLAUDE.md` "Hard rules": new entries in the list "The other owner-ruled
    exceptions", touching no existing line (README rule 10), one per firm exception: the Start New
    window, the race setup dialog, the Space Race window (owner, 2026-11-14 and 2026-12-22,
    design section 0). The full ruling of each goes into `docs/dev/design-gui-inventory.md`
    section 8, as that list says. The fourth, the conditional plaque popup, joins only through
    R3W-25 (README rule 8). Then `cp
    .claude/CLAUDE.md AGENTS.md`. This task owns the edit (OV-42); R4-09 only checks that
    its window is named. `docs/dev/design-gui-inventory.md`: the window and the dialog. A
    todo entry and a CHANGELOG entry under `1.1.0` (README rule 10).
  - Nothing hides the choice (question 1, owner, 2026-11-15): Start New asks at every main
    menu; there is no later change that turns it on.
  - Resume Saved stays stock's: it lists race saves with all others and loads them as today.
- **Decided by S6** (flown 2026-12-22; `r0-spikes.md` S6):
  - Swapping `newGameBtn.onTap` works, and so do pages made of stock's dialog parts with stock's own
    keyboard navigation. Singleplayer then leads to stock's window, unchanged.
  - **Every button releases the lock itself.** `PopupDialog.OnDismiss` fires only on Escape, so one
    lock is shared by all pages and each way out gives it back.
  - The first page is the drawing with the picture box and Next, the closest to stock's window
    (supervisor's pick; the owner may still choose the one with three buttons).
  - Layout faults of the spike's pages, not to be repeated. The bottom buttons of Create 2, Join and an
    empty Continue floated in the middle: they stay at the bottom edge, Cancel left of the main button,
    as in stock. On Create 1 the mode rows stood further apart than stock's, the fields too far right,
    and the shared folder field at another left edge. Explanations were green on the first page and the
    Multiplayer page: stock's are white. Create 2 showed raw names ("making-history,
    breaking-ground", "folder-missing"): plain words. A long path showed its beginning: the player must
    see the folder it ENDS in.
  - The pages fit at UI scale 1.5 and 2.
- **Proof:** xUnit `RaceSetupFlowTests` (which page follows which button, every page has a way out),
  `RaceSetupDialogTests` (a page that cannot be built opens stock's window, every way out releases the
  lock, the search never replaces a window that is still opening, a greyed save never loads) and
  `RaceSaveListingTests`; `AgentInstructionMirrorTests`; in the game lane RACE-21 (category
  `RaceSetupMenu`: both choices and the way back, Singleplayer reaches stock's own window, the list
  opens at its first row, a picture of every page), and later T-43's lane RACE-19 over the seam
  (`UiAction op=raise` / `op=state` from a MAINMENU seam step, then `op=dialog` per page); the
  keyboard feel stays on the owner list (test-and-harness section 1). Logs, under `StartNew` and not
  `Race`, because every single-player session passes here: `[StartNew] Start New taken: kept=..`
  (verbose), `[StartNew] Setup page: from=.. to=.. act=..` for opening, every choice and every way
  out; only the Continue page logs under `[Race]`.
- **Registers:** `CLAUDE.md` + `AGENTS.md` (and the umbrella copies by hand after merge, a
  docs change); `design-gui-inventory.md` (dialog count; R1 posts no screen message: the
  clash note is posted by R3E-18 through the sync driver);
  stock popups scale with KSP's UI Scale by themselves, so there is no IMGUI host.
- **Size:** M. **Depends on:** R1-12, T-13. Built right after MS-1d (2026-12-22), so two people can try
  one evening; written ahead since S6 passed. **PC:** yes.
- **Risk:** medium; every new single-player game now passes through this window, so a failure to
  open it must fall back to stock's own window (catch, log, call the kept callback), and another
  mod may also replace `onTap` (one that did so before us is what we call; one that does so after
  us calls us).

### R1-15 The Create page

- **Change:** `RaceSetupDialog`'s two Create pages (R1-14's table). The creator's choices are the
  owner's rulings (2026-11-15).
  - **Page 3:** the game's name (shown later in the Join page, the Space Race window and each
    player's save name, `<race name> - <display name>`); your name; the type of game with stock's own
    icon and text (three toggles, picked once for everyone); an optional end date (typed in the
    creator's local time, stored in UTC; none means the game never ends); the shared folder, typed or
    pasted (`DialogGUITextInput`, no browse button and no folder picker), with, always shown under it,
    the sentence "Set this folder to always stay on this PC." (review 2026-12-22, design 7.2), and
    Check with its answer; Difficulty.
  - Difficulty opens the full stock panel in the page's place and the page comes back when it closes,
    as stock's own new-game window does it (S6 proved it, so the presets are only what is left when
    the panel fails to open; question 2). The stock panel shows its own "allow other launch sites"
    when the expansion is installed (DifficultyOptionsMenu.cs:2469) and there is one switch, not two
    (full review F13): the panel's own. Its value is taken when it closes and given back when it opens
    again (since 2026-12-29, owner; before that a toggle of ours showed the same value on page 4).
  - **Page 4:** (two rows since 2026-12-29, owner: `Your color:` and `Your suit:`, picked separately; what follows is the one row before)
    first **your color and suit**, in those words: a row of four PICTURES OF THE SUITS,
    each with its player color under it (`RaceLookTable.UiRgb`, with a dark edge) and stock's name of the suit; the player clicks one (owner,
    2026-12-22, about the spike's "Look of your space center: 1 of 4" with Previous and Next: "where
    does the player select their color?"). Then the part sets (on the mods' page since
    2026-12-29), "no retakes", the
    calendar line (question 3: read-only, the creator's own game setting; it only formats dates) and
    Create, with what it answered in stock's warning color.
  - Three part set checkboxes (Making History, Breaking Ground, ReStock+), and one line says that the
    base game's parts always count. The installed ones are ticked at first (owner, 2026-12-22); one
    that is not installed is not ticked and says "(not installed)", and an installed one the creator
    unticks says "(installed, earns no points)", because the choice is final. Gone since 2026-12-30: every part
    counts (owner, design 7.2), and the page says so in one text.
  - The line under "no retakes" follows the switch (owner, 2026-12-29; both texts in design 7.11): off, a rewind can
    take a first back; on, it cannot, and someone who joins late can win only firsts nobody has yet. The page says once that only the player's own name, color
    and suit can change after Create.
  - No seat-count field (always four), no password field (anyone with the folder may join) and no test
    game field (only the test tools make a test game, R1-23).
  - The form is pure (`RaceCore/RaceSetupForm.cs`: field values to a `RaceCreateRequest`). Create calls
    `IRaceSetupHost.Create`, which calls `ParsekRaceSetup.Create`; Check and Next call
    `ParsekRaceSetup.TryPrepare`, which makes nothing. Each `RaceSetupReasons` token has one line of
    plain text (`RaceCore/RaceSetupText.cs`), and a test finds a token without one. After a create that
    failed the form stays filled in, since nothing was left behind; after `start-failed` the page says
    that the game is ready and opens from Continue.
- **The suit pictures** (decompiled KSP 1.12.5; no stock art is in the repo). Stock's suit picker has
  no still pictures: `HelmetSuitPickerWindow.SetupPreview` photographs live `KerbalPreview` models with
  a camera of its own, only for the suits whose expansion is installed (`GetAvailableSuits`), and
  `SuitCombo.sprite` is only the crew list icon of extra suits from `SUITCOMBOS` configs. The first
  build showed the crew list's own icons; the owner found them "a bit squashed and unclear"
  (2026-12-23). `UI/RaceSuitPictures.cs` now takes photographs, once a scene, as stock's window does:
  its `previewTypes` models, a light and a camera each, for ten frames, then the models are destroyed
  and the last frame stays. The kerbal wears what `RaceLookDresser` puts on a rival's ghost, so a
  player without an expansion sees the replacement suit he will wear. A suit with no photograph shows
  its color as the whole tile, with its name, and is picked like any other; one line per scene
  names the suits (`[StartNew] Suit pictures: Base=default_male_2/276x348 ...`).
- **Decided while building** (2026-12-22):
  - The end date is on page 3, not on page 4, so both pages keep about one height, and everything that
    can be wrong is on the page whose Next checks it. Dates are typed `2027-01-31` (its last minute) or
    `2027-01-31 20:00`.
  - An untouched page passes the ticked sets by name, not "none": what the page shows is what the race
    gets, also if the install were read differently a second time.
  - **"Allow play without scoring"** stood under "no retakes", ticked at first (owner, 2026-11-15; off at first since 2026-12-29), with
    one line under it saying what each state does (design 7.2); since R1-28 it is the choice for players who
    differ, on the page of the mods. It goes into the request's
    `AllowUnscoredPlay` (R1-19); the check it governs is R1-20's.
  - R1-20 adds its question here (the warning dialog, and `content-differs` in the answer line).
  - Where a page is higher than the screen at this UI scale, all but its buttons scroll.
- **Decided by S6** (flown 2026-12-22):
  - Our page comes back straight from the panel's own callback. **Always take the settings object the
    panel hands BACK**: a click on a preset replaces the one we gave it, and Cancel returns another one.
    After Cancel the values are the old ones; Escape also returns to our page.
  - Stock's text field is enough for the folder: a path of 200 characters pastes with Ctrl+V and stays.
    No paste button. Reading the clipboard can fail once while another program holds it. A stock text
    field hands over its text when it loses the focus, so every button reads the fields first.
  - Create goes through `ParsekRaceSetup.Create`. A bad folder is refused and leaves no save.
  - Stock's own panel runs off the screen at UI scale 1.5 on 1280x720 and at scale 2 on both sizes the
    spike flew. Accept and Cancel are then out of reach and only Escape leaves it, with the old values.
    That is stock's own fault and the same in single player: the page says nothing about it.
- **Proof:** xUnit `RaceSetupFormTests`, `RaceSetupTextTests` (the request from every field, the
  installed sets ticked for an install with none, one and all three, the launch-sites value after the
  panel, an end that does not read, a line for every reason); in game `RaceSetupMenu`'s
  `CreatePagesOpen` (RACE-21: both pages, the pictures, the panel and back, a refusal, UI scale 1.5 and
  2, a picture of each); a create through the pages by T-43's RACE-19; RACE-1 (T-13) keeps proving the
  core.
- **Registers:** `design-gui-inventory.md` (the page); todo and a CHANGELOG entry under
  `1.1.0`.
- **Size:** M. **Depends on:** R1-14; its last row on R1-19. **PC:** yes.
- **Risk:** low to medium; S6 flew every part of it. Built right after R1-14 (milestone MS-1e).

### R1-16 Lift the load-and-start route beside P10's core

- **Change:** move the seam's SPACECENTER load route (`ParsekTestCommandAddon.cs:2260`,
  `:2314-2324`, `:2384-2430`) into the production file P10-01 created
  (`LogIO/NewSaveStarter.cs`); the seam verb calls it, logging unchanged.
  `KnownLoadInitiators` moves the `LoadGame(` count from `TestCommands/
  ParsekTestCommandAddon.cs` to that file.
  As built (2026-11-16): one `LoadAndStart(saveFolder)` cannot serve the verb, which loads
  before it picks a route (its FLIGHT and TRACKSTATION routes use the same load) and logs
  between the persist write and `game.Start()`. So the route lands as steps, like P10-01's:
  `Game LoadSave(saveFolder, slotName)` (the one `LoadGame(` call), `void
  FirePlayerLoad(game)` (`onGameStatePostLoad`) and `string PrepareSpaceCenterStart(game,
  saveFolder)` (adopt, `startScene`, `UpdateScenarioModules`, the `persistent.sfs` write;
  returns the path), then P10-01's `StartGame`. They write no log line (the verb's lines
  stay byte-identical, `TestCommands` tag); the verb keeps `game.Start()` itself so it adds
  no `NewSave` line. R1-26's Continue does not use them: it hands the save to stock's own
  Resume Saved code.
- **Proof:** `LoadReconcileWiringGateTests`, `LoadReconcilePolicyTests`,
  `NewSaveStarterWiringTests` (the one `onGameStatePostLoad` fire, the persist order, the
  verb's step order); every harness lane that loads a save through the seam (a flight tier
  on the owner's PC before merge).
- **Registers:** `KnownLoadInitiators`; the file-delete gate if a delete moves.
- **Size:** S. **Depends on:** P10-01. **PC:** yes (one tier run).
- **Risk:** medium; every harness load passes through this route.

### R1-17 The Join page and "start over in my seat"

- **Changed 2026-12-29 (owner):** the page no longer offers to start over as a player ("can't this overwrite the game of another
  player?"); the setup core and its lanes keep it. What this task says below about it is history.
- **Change:** `RaceSetupDialog`'s two Join pages (R1-14's table).
  - **Page 5:** the folder field with the same sentence under it as the Create page ("Set this folder
    to always stay on this PC."), and Check, which says how many players it found: "3 players found. If
    a friend is missing, wait until your sync program has finished, then check again." (PC review I3: a
    half-synced folder looks like free seats). Next reads the folder again.
  - **Page 6:** the game (name, type, end date in this player's local time, house rules, the part sets
    that count); your name; **your color and suit**, the same four pictures as on Create (owner,
    2026-12-22; color and suit in two rows since 2026-12-29), where a taken color is greyed and says who has it ("Dan has it"); the space center the
    player will get; the player count once more beside "Check again"; as information, a counted part set
    this install lacks, the late-join sentence when the race's `noRetakes` is set and somebody has
    shared (one fixed sentence, no list of rows, R6-09 is dropped) and the mod differences by name; "Lost
    your save? Start over as:" with a button per player; Join.
  - Starting over asks first through stock's confirmation dialog, with what it costs (design 7.2):
    that player's flights leave the game for everybody, or nothing is lost because nothing was shared.
    The folder is read again before the question.
  - Both go through one host member, `IRaceSetupHost.Join`: `RaceJoinRequest.StartOverPlayerId` already
    tells them apart in the core (R1-11), so a `StartOver` beside it would be the same call.
  - Page 6 is filled by `ParsekRaceSetup.TryReadRace`, which also runs the check whether this install can
    play the race at all, so a missing expansion is said on page 5 and not after everything is typed.
  - No password field: anyone with the folder may join while a seat is free (owner, 2026-11-15).
- **Decided while building** (2026-12-22):
  - A player whose files are still arriving: the page says that a color or a space center can turn out
    taken, and Join is live once "Join anyway" is ticked. The tick is for what he saw: another game, or
    the files being there now, takes it back.
  - A full game shows the page without a live Join; starting over works.
  - A refused join reads the folder again and shows the page over what is there now, with the reason.
  - Other players' names are cleaned and never read as text styles.
  - The summary says whether play without scoring is allowed (R1-19's `allowUnscoredPlay`);
    " - Test game" follows the name (R1-23's `RaceManifest.TitleOf`), as in the Continue rows; R1-20
    adds its refusal and its warning.
  - **For R1-27:** the page does not name the space center the player will get (owner, 2026-12-29: "redundant"; it did until then).
    The message that a player was moved counts them from 1 in the order of the seats (`RaceSetupText.NumberOfSlot`). The
    look of the page follows `RaceSlots.Settle`, so two players with one look are shown as
    the join will treat them.
- **Decided by S6** (flown 2026-12-22): the same dialog parts and the same folder field as Create (a
  pasted path of 200 characters stays, no paste button). The buttons stay at the bottom edge when the
  page is short, and the folder line shows the END of a long path (R1-14's list).
- **Proof:** xUnit `RaceJoinFormTests`; in game `RaceSetupMenu`'s `JoinPagesOpen` (RACE-21: a folder
  without a game, a game of the cell's own with its creator's suit taken, the question before a start
  over, UI scale 1.5 and 2, a picture of each; nothing is joined); a join through the pages by T-43's
  RACE-19 into the race it created, a second save on one install.
- **Registers:** `design-gui-inventory.md`; todo and a CHANGELOG entry under `1.1.0`.
- **Size:** M. **Depends on:** R1-14. **PC:** yes.
- **Risk:** medium; the page shows other players' text, so names are length-capped and
  rendered as plain text.

### R1-18 The Multiplayer section in Settings

- **Changed 2026-12-29 (owner):** the player stands first and on one line (the kerbal's picture, the color as a bar as high as the
  picture, the name, `Change player`), then the folder with `Change folder`, then the status; no `Check`, and `Sync now` only when
  sharing has stopped and waits for it; layout in the GUI inventory 3.8.
- **Change:** `UI/SettingsWindowUI.cs`: a Multiplayer section drawn only when
  `RaceGate.IsRaceActive` (no `UiSurface` key, design 15.14); during a Mission Rewatch its controls
  are greyed with the text "Not available while rewatching" (R1-25): the folder's end with
  more of it in the hover (71 characters, the hover strip's room) and a Change button that opens the
  dialog's folder page (`RaceSetupDialog.Settings.cs`, added here with its first caller, A1); display
  name, color and suit with a Change button that opens a second page with the suit pictures of Join (a
  taken one greyed under its player's name); a status line (folder reachable or the reason) and a
  Check button for it, because the folder is read on a button press only (design 15.9). The rules live in
  `RaceWorld/RacePlayerSettings.cs` over `RaceCore` checks: same race id accepted; empty folder
  accepted after the stock confirmation, writing `race.cfg` and `players/<id>/player.cfg` from the
  local copies (design 7.2 "move the race here"); a folder with no `race.cfg` that holds this
  player's own subfolder is accepted as this race, and the file is put back (full review F5, R3E-20);
  another race or not writable refused. The folder
  is typed or pasted into the same text field as the Create page and checked on Check (no browse
  button; owner, 2026-11-15). The Settings window opens 280 wide, too narrow for a path, so
  Settings itself shows the folder (shortened, the whole path in the hover) and a Change button,
  and the Change button opens that same typed field in the setup dialog: a page in
  `UISkinManager.GetSkin("MainMenuSkin")`, which stock's own save list wears in a running game
  (decompiled KSP 1.12.5, `KSCPauseMenu`; the main menu's skin object is gone there), with Parsek's
  own windows hidden while it is open (`ParsekDialogGate`), as for every Parsek popup. This is
  how the ruling "typed or pasted in the setup window and in Settings" is met: the field is reached
  from Settings, and it is the same field. A name or look change writes `local.cfg` and goes out
  with the player's next standing; `player.cfg` is a write-once join record and is not touched
  (2026-12-22). `local.cfg` exists already, so it is written through `IRaceFolder.Replace`
  (temporary file, then a swap, the old file whole until then, `RaceFreeze` asked first), which T-12
  added together with `RacePlayerSettings.TrySetFolder`: the same race in another folder, with its
  refusals. This task adds the other cases to that class. In a folder that holds the race without this
  player's join record, the record is put there too. The folder field uses R1-10's reason words. Nothing else is offered: mode,
  end date, "no retakes" and shared launch sites are fixed for good after Create, and the creator is a
  player like the others (owner, 2026-11-15). After its review (2026-12-23): the session opens with
  `IRaceFolder.RepairReplace`, which puts back a `local.cfg` a cut-off swap left aside; a `local.cfg`
  of a newer format is refused (`local-format-newer`) and never replaced; a change reads the file
  again and keeps what this build does not know; and a save that lost both its files takes the
  folder first and the name after. R4-09 adds the Sync now button (calling `RequestSyncNow`)
  and the sync status text to this section (OV-40); rivals' times are R4.
- **Proof:** xUnit `RacePlayerSettingsTests` (the four folder cases, name clash, look
  taken); `TooltipEchoBudgetTests` (hover text within 71 characters); the section's state
  read through `UiAction op=state` in SPACECENTER by T-43's RACE-19. Logs: `[Race] Folder changed:
  before=.. case=same-race|put-back|moved wrote=..` (no path: it holds the PC user's name), `[Race] Look
  changed: ..`.
- **Registers:** `design-gui-inventory.md` (Settings section); todo and a CHANGELOG entry
  under `1.1.0`.
- **Size:** M. **Depends on:** R1-08, R1-09, R1-10, R1-14, R1-25. **PC:** yes.
- **Risk:** medium; `SettingsWindowUI.cs` is shared by every Settings change, so this task
  keeps its additions in one draw method and one partial-free block.

### R1-19 The race content table and its generator

Owner rulings of 2026-11-15 (design 7.2): one versioned reference table shipped with Parsek,
the stock tree only in the first build, one checkbox per part set, and the creator setting
"allow play without scoring", ticked by default. Owner, 2026-12-22 (Q-27, card "Both versions
count"): anyone joins, with or without ReStock; ReStock's and ReStock+'s versions of stock parts
score like stock's own, and small differences such as side-mounted engines and moved attach points
are accepted. So the value list has no attach point, and the table keeps every known version.

**As built, 2026-12-22** (branch `mp/r1-19-content-table`). Everything but the table itself, whose
three dumps need the owner's PC ("Making the table" below).

- **What is compared:** `RaceCore/GameplayFingerprint.cs` (pure, over `ConfigNode`) reads the fixed
  list from a part's config as ModuleManager left it, as `key=value` lines in invariant numbers, and
  makes a hash of them (the first 16 hex digits of a SHA-256).
  - Of the part: cost, mass, crew capacity, each `RESOURCE`'s `maxAmount`, `maxTemp` and
    `skinMaxTemp`, `crashTolerance`, the drag, lift, buoyancy and center of mass fields
    (`PhysicsSignificance` too: a part without a body of its own has no drag), how heat is let in, held
    and given off, `breakingForce`, `breakingTorque`, `gTolerance`, `maxPressure` and whether fuel flows
    through (`fuelCrossFeed`, `NoCrossFeedNodeKey`). The cost is `AvailablePart.cost`: stock
    takes the key out of the config it keeps (decompiled `PartLoader.ParsePart`).
  - Of a module (field names from the decompiled stock modules of KSP 1.12.5):
    - engines, each mode a module of its own: thrust, every Isp, velocity, thrust and throttle curve,
      `atmChangeFlow`, `flowMultCap` and `flowMultCapSharpness`, `multFlow` and `multIsp` (they
      multiply the flow and the exhaust speed past the thrust and the Isp curve), `heatProduction`, `CLAMP`,
      `flameoutBar`, `disableUnderwater`, and `throttleLocked`, `allowShutdown` and `allowRestart`
      (a solid booster that throttles and lights again);
    - RCS: `thrusterPower`, its curves, `requiresFuel` (without it there is thrust from nothing);
    - propellants of both: ratio, `ignoreForIsp`, `ignoreForThrustCurve`, `minResToLeave` (what an engine
      leaves in the tanks, `Propellant.totalResourceAvailable`), `resourceFlowMode` (every
      rate below has its flow mode as well);
    - gimbals: the five range keys, `useGimbalResponseSpeed` and `gimbalResponseSpeed`;
    - wings, control surfaces and airbrakes: `deflectionLiftCoeff`, the lift and drag curves and which
      are used, the lift flags, `ctrlSurfaceRange`, `ctrlSurfaceArea`, `actuatorSpeed`, the airbrake's
      two heat limits;
    - parachutes (the EVA one too): the three drag values, opening pressure and height, deployment
      speeds, `autoCutSpeed`, `shieldedCanDeploy`, heat limit and heating;
    - heat shields: which resource burns off, the loss, heat and conductivity values, what it leaves;
    - decouplers: `ejectionForce`;
    - antennas: type, power, `antennaCombinable`, `antennaCombinableExponent`, range and science curves;
    - reaction wheel torques; the rates of generators, alternators, converters, drills, solar panels,
      reaction wheels, command modules, radiators, wheels, robot parts and the science lab, with what a
      converter or a panel multiplies them by;
    - air intakes, radiators, `ModuleDragModifier` and `ModuleDragAreaModifier`, a fairing's mass and
      size, a shroud's mass, room for cargo, robot motors, wheel motors, the kerbal's jetpack;
    - what a command module, a control point and an SAS unit can do (`RequireCrew` too: such a unit
      steers only while its command module is fully in control), and what an SAS unit that stands
      alone uses; an experiment's `xmitDataScalar`, `scienceValueRatio` (it multiplies the subject's
      science cap), `rerunnable`, `dataIsCollectable` and `experimentID`.
    `ModuleEnginesFX` is written as `ModuleEngines` and `ModuleRCSFX` as `ModuleRCS`: the two differ
    only in how the flame is played, and a visual mod that renames the one to the other would otherwise
    read as a missing engine. Any other module is its name alone. Modules that only draw, only work in the editor or only serve
    contracts are not read at all (`NotCounted`): a visual mod such as Waterfall removes them.
  - Of a module's `UPGRADES` block: per upgrade its name, how it joins the ones before it, the node
    that unlocks it when no `PARTUPGRADE` does, and every value above it sets. It counts because an
    unlocked upgrade is laid over the module's config and loaded again (`PartModule.LoadUpgrades`,
    `ApplyUpgrades`, `ApplyUpgradeNode`), so an edited block changes any listed value in play.
    `PartStatsUpgradeModule` is read for the same reason: it sets mass, cost and the part's limits.
  - Of a variant: only one that changes a value is listed, by name (`ModulePartVariants` mass and
    cost, its `baseMass` and `baseCost` under `baseName`, or `base` without one; the subtypes of
    `ModuleB9PartSwitch`).
  - A key written twice (a patch without its `@`) counts as stock reads it (each listed key checked
    against the decompiled readers, 2026-12-23). A `KSPField` or a field of `Part` ends as the last line,
    and a curve as its last node. What stock asks for by name (`GetValue`) is the first line: an engine's
    `maxThrust` and `minThrust`, a panel's `type` and `sunTracking`, an upgrade's `name__` and the keys
    that join and unlock it, everything inside a resource, a propellant or a variant. Of two
    `rescaleFactor` lines both count: the model takes the first, a fairing's shell the last. An upgrade
    that is neither exclusive nor additive is laid with stock's overwriting copy, so of two lines or two
    nodes of one name the last one is left.
  - A rate is read under the names its own reader has: `name`, `rate` and `resourceFlowMode`, the lab's
    `amount` for `rate`, and `ResourceName`, `Ratio` and `FlowMode` in converters and drills. Of what those make also
    `DumpExcess`: without it a converter stops when the tanks for its product are full, with it it goes
    on (decompiled `ResourceConverter.ProcessRecipe`, which asks it of the outputs only, 2026-12-23).
  - **NOT read, and why.** No value joins any more (the list is frozen, below).
    - Attach points: the owner's answer.
    - What a player sets on the part himself and his craft file holds: thrust limit, gimbal limit,
      ejection force percent, control authority.
    - How fast an engine starts and spools up and what its exhaust damages; a wheel's grip and springs,
      a dock's and a claw's reach, a converter's core heat, a light's electricity. They change how a
      part is handled more than how far it flies. The name alone counts.
    - Directions and shapes: which way a gimbal or a surface turns, the split of the thrust between
      nozzles (stock makes the shares add up to one), the side a decoupler pushes to.
    - Parachute safety colors, spread angle and EVA steering, ablator charring, antenna packet sizes:
      looks, hints and sending speed.
    - Fields stock declares and never uses: `ctrlRangeFactor`, `actuatorSpeedNormScale`.
    - `varyTime` of a module's resource: its one reader is `ModuleResource.PrintRate`, which picks by it
      whether the editor's text says per second, per minute or per hour (every read of the field in the
      stock DLL looked up, 2026-12-23).
- **The resources.** The table has a `resource` line for every resource of the stock game: density, unit
  cost, specific heat, flow mode and transfer mode, as `PartResourceLibrary` holds them after loading
  (of two definitions of one name stock keeps the first). They are no part's values, so they are in no
  part's hash. **The rule: a resource that has another value in this install, or is not there, makes
  every part that holds it, burns it, makes it or takes it "changed"** (`resource:<name>`), in whichever
  version the part is. `RaceContentTable.ChangedResources` compares, `GameplayValues.Resources` says what
  a part holds and uses, `RaceContentPart.Match` puts the two together. A lighter fuel changes each tank
  and each engine that burns it, and nothing else. A resource only this install has is no difference.
- **KSP's physics settings and the planets** (2026-12-23, `RaceCore/RaceWorldValues.cs`). They belong to
  no part and change every flight. One `physics` line each for 43 numbers of `PhysicsGlobals` and 23 curves,
  one `world` line for each body:
  - 43 numbers, by the name of their static property, a switch as 1 or 0: ten of the air (the drag, lift
    and drag cube multipliers and the four switches that turn drag off or work it out another way), 24
    of the heat (how it is made, radiated, conducted, taken up from the air, and the three switches), six of
    breaking (joint strength, crashes in water), three of the crew's mass.
  - 23 curves, each at the same 14 points from 0 to 1000 (`RaceWorldValues.Points`), which follow the
    curves' own keys: seven drag curves and the four curves of each of stock's four lifting sets
    (`Default`, `BodyLift`, `CapsuleBottom`, `SpeedBrake`). Points and not keys, so that a file KSP or
    ModuleManager wrote again with other spacing or rounding is no difference.
  - Nine numbers of a body: radius, gravity at sea level, rotation period, depth of its air, the air's
    density at sea level, whether it holds oxygen, and its orbit's size, eccentricity and inclination. Only
    the table's bodies are asked for: a planet more is no difference, a missing one is.
  - **The same value** means `|a - b| <= 0.001 * max(|a|, |b|) + 0.000001` (`RaceWorldValues.Near`). KSP
    writes these with 7 digits, a thousand times finer, and 0.1 percent of drag is under 1 m/s to orbit.
    One percent would be too wide for the heat's exponents (about 26 percent of the heating).
  - `RaceWorld/WorldValuesProbe.cs` reads what KSP has loaded, never the file: `Physics.cfg` is read once
    at start, and the debug menu's physics screen moves the loaded values. A property that is not there is
    an error that names it.
  - **Not compared:** flames, glow, gauges and camera; how the sums are done (integration steps, occlusion);
    `BuoyancyScalar` and the water's drag, which a common aerodynamics mod changes; the sunlight at home,
    which cancels out in a panel; kerbal friction and G limits, radio blackout, vessel ranges;
    `GraviticForceMultiplier`, which another mod switches in flight. `PartDatabase.cfg` holds each part's
    drag shapes, KSP writes it itself from the models of the install, and ReStock's give other ones: an edit
    there is not caught (design 7.15). Neither are terrain, oceans and the shape of the air above sea level.
- **The value list is frozen (2026-12-23): no value joins the parts', the resources', the physics' or the
  planets' lists any more, because the first table is made from them.**
- **One part, several versions.** A part of the table has one version for each of the three installs
  (stock, with ReStock, with ReStock and ReStock+) that differs, tagged with the installs it was found
  in. `RaceContentPart.Match(values, node, entryCost)` finds the closest one. The rule:
  - Any known version counts, whatever sets the race ticked and whatever is installed beside it.
  - A version is taken whole: the values of one with the modules of another are changed values.
  - **A module the version has and the part lacks is a change** (`missing:<module>`): the part no
    longer does for its player what it does for everyone else. Other values in it are one too
    (`changed:<module>`).
  - **One more module of a kind the version has is a change** (`added:<module>`), equal to the first
    or not: a second gimbal turns the engine further.
  - **A module of a kind the version does not have at all is named and is no change,** whatever it does
    (design 7.15, known limit).
  - A variant is judged alone: with values the version does not know it makes the part "changed" only
    for a flight that flew that variant. A missing variant is less choice and no change.
  - So `InflatableAirlock` with ReStock's decoupler and the `Thoroughbred` with half the gimbal range
    are ReStock's version, and stock's where ReStock is not; ReStock+'s `miniFuelTank`,
    `LaunchEscapeSystem`, `LiquidEngineLV-T91` and its five boosters with a gimbal are its own version.
    The Clydesdale is the same in all three installs.
  - Only KSP's own modules are in a table. The tools of the install a dump is made on (MechJeb), or a
    module of ReStock's plugin, would otherwise be asked of every player.
- **The table is a file inside the DLL,** `RaceCore/ContentTables/<id>.cfg`, embedded by a wildcard in
  `Parsek.csproj`; not generated C#, as planned first. `RaceContentTable` reads it: the stock nodes
  (id, cost, `anyToUnlock`, `hideEmpty`, parents), `PARTUPGRADE` nodes, experiments, the bodies'
  science multipliers, the resources, the physics settings, the planets' numbers, and the parts of the
  base set, `making-history`, `breaking-ground` and `restock-plus` (name in dot form, set, and per version the node, entry cost, hashes and module
  names). The base set also has the kerbal EVA parts in every suit, `flag` and the asteroid and comet
  parts. `RaceContentTables` answers `IsKnown(id)`, `TryGet(id)` and `CurrentId`, the highest number.
  A table is never edited once a committed game can name it: a change is a new id (design 7.2, 15.10).
- **The first table is `race-content-1`** (made 2026-12-23 from dumps of build 422c41a58b): 63 nodes, 10
  resources, 598 parts (353 base, 69 `making-history`, 52 `breaking-ground`, 124 `restock-plus`) with 690
  versions, 145 KB. Every new game names it. A race made before it has no `contentTableId` and is
  compared with nothing, for good; it keeps loading.
- **The dump:** in-game test `RaceDevTests.DumpRaceContent` (category `RaceDev`, MAINMENU) writes
  `<KSP root>/race-content-dump.cfg` through `RaceContentDump`: the `GameData` folders, the database
  `TechTree` nodes and the stock tree file read raw, upgrades, experiments, bodies, resources, the physics
  settings and the planets (dump format 3, `physics` and `world` lines, 7 digits), and of every loaded
  part its name, `partUrl`, node, entry cost, listed values and hashes. No config text of the game is in it, because dumps are committed and the repository is public. It also logs how the install stands
  against the newest table in the build. Lane RACE-22-content-dump runs it, so nobody has to click.
- **The script:** `scripts/race/build_content_table.py --id <id> --stock A --restock B --restock-plus C`
  (stdlib only) sorts the parts into sets by `partUrl`, merges equal versions and writes the table and
  the three dumps (`Source/Parsek.Tests/Fixtures/RaceContent/<id>/`). It computes no value. It writes
  nothing and names every cause for: a tree mod, a `GameData` folder it does not know, a dump given as
  another install's, more than one tree, a tree that is not the raw stock file's, three dumps that
  disagree about the tree, upgrades, experiments, bodies, resources, physics or planets, a kind of line that is missing or
  that the dump tool does not write, a dump of an older format, a part of no set, a set with no part, names
  twice or with an underscore, two variants of one name with different values in one part, and an id whose
  table exists. A variant listed twice with the same values is read once: ReStock+ does it with "Medium" in
  five structural tubes. The game's check reads both and finds each to be the table's one.
- **The keys** `contentTableId` and `allowUnscoredPlay` (design 6.1) in `race.cfg` and the race mark,
  both optional: absent reads as null and as allowed, so games made before load as they did.
  `RaceInstallCheck` refuses a table this build does not ship (`content-table-unknown`). The seam's
  `RaceSetup action=create` gains `unscored=on|off` (on), and both actions answer `contentTable=` and
  `unscored=`.
- **Proof:** xUnit `GameplayFingerprintTests` (each listed value changes the hash, nothing else does,
  the hash is pinned, `de-DE`), `RaceContentTableTests` (the dump tool's text of a made-up game in the
  three installs, `Fixtures/RaceContent/synthetic/`; every part of every install known; the module and
  variant rules; damaged tables refused; and for the synthetic and every shipped table: the hashes
  recomputed from the dump's listed values, every dumped part known, names in dot form),
  `RaceWorldValuesTests` (every listed setting is one of stock's; the tolerance just inside and outside),
  `RaceInstallCheckTests`, `RaceCreatePlanTests`, `RaceManifestWriteTests`, `RaceManifestCodecTests`,
  `RaceLinkCodecTests`, `RaceGateTests`, `FormatGoldenRaceTests`, `TestCommandRaceSetupTests`. Script:
  `scripts/race/test_build_content_table.py` (each refusal; every shipped table is byte for byte what
  its dumps give), a step of CI's `tests (arch map)` job. Log: `[Race] Content table: id=.. parts=..
  nodes=..` once per process.
- **Size:** M. **Depends on:** R1-10. **PC:** the dumps, once, on the `stock-tree` profile; never on
  `stock-minimal`, which loads CommunityTechTree and ProbesBeforeCrew and so another tree.

#### Making the table (on the owner's PC, about 20 minutes)

Commands are for Windows, from the worktree root unless a line says otherwise. `<copy>` is the folder
the claim prints, `<umbrella>\automation\stock-tree` or `stock-tree-<k>`.

1. `dotnet build Source\Parsek\Parsek.csproj -p:SkipKspDeploy=true`
2. In `harness`: `python tools\ksp_lease.py claim --owner r1-19 --profile stock-tree`, then
   `python provision\provision.py --profile stock-tree --lease`.
3. Stock: in `harness`, `python run.py --lease --id RACE-22-content-dump`. PASS leaves
   `<copy>\race-content-dump.cfg`. Copy it to `<umbrella>\logs\race-content\stock.cfg`.
4. ReStock: copy the folder `ReStock` from `<umbrella>\automation\modded-restock\GameData` into
   `<copy>\GameData`, fly the lane again, copy the file to `...\restock.cfg`.
5. ReStock+: copy `ReStockPlus` from the same place as well, fly again, copy to `...\restock-plus.cfg`.
   Copy nothing else: the script refuses a folder it does not know, B9PartSwitch and Waterfall
   included. First run `Get-ChildItem <copy>\GameData\ReStockPlus -Recurse -Filter *.cfg |
   Select-String B9PartSwitch`. A hit in a part's patch other than plumes (a tank switch) would be
   missing from the table: stop and report it.
6. Take `ReStock` and `ReStockPlus` out of `<copy>\GameData` again, then
   `python tools\ksp_lease.py release` in `harness`.
7. `python scripts\race\build_content_table.py --id race-content-1 --stock <stock.cfg> --restock
   <restock.cfg> --restock-plus <restock-plus.cfg>`. Read its summary and the table: 63 nodes; 10
   resources, LiquidFuel among them; 66 physics lines, 17 world lines, `DragMultiplier` 8, Kerbin
   600000; two `values` lines for `InflatableAirlock`, `miniFuelTank`, `LaunchEscapeSystem` and
   `LiquidEngineLV-T91`, one for the Clydesdale; no part without a node but `PotatoComet` and
   `PotatoRoid`. The list of ReStock versions is long and right: ReStock changes 79 stock parts, 52 of
   them in their drag shapes (35 in nothing else), because KSP works those out from the models; the other
   27 differ in a module, a scale or a variant, among them the `Thoroughbred`, whose gimbal range goes
   from 2 to 1. ReStock+ changes 89: the same 79 and ten more, and gives five boosters a gimbal
   (`MassiveBooster`, `Pollux`, `solidBooster.sm.v2`, `solidBooster.v2`, `solidBooster1-1`).
8. `python -m unittest discover -s scripts/race -q`, and in `Source\Parsek.Tests`
   `dotnet test --filter "FullyQualifiedName~RaceContentTableTests"`.
9. Commit the four new files. From then on new games name the id and it is frozen.
10. Optional: build and provision again and fly the lane once more. It must log
    `Race content compare: table=race-content-1 changedParts=0 treeLines=0`.
11. Optional: rename `Physics.cfg` in `<copy>`, fly the lane, compare the same log line, and put the file
    back. It answers what KSP uses without the file. With `treeLines` above 0 a player who deleted the file
    flies with other physics and is told so. Until this is known no text of ours advises deleting it.

- **Risk:** medium; the value list decides what "changed values" means.

### R1-20 The tree and part-value check at create, join and load

**As built, 2026-12-23** (branch `mp/r1-20-content-check`). Where it differs from the plan below:

- **No `IRaceSetupHost.ConfirmUnscored`.** A stock dialog answers later, so `Create` and `Join` of the
  host take the plan's `Func<string, bool> confirmUnscored`: the page answers no at first, keeps the text,
  asks (`RaceSetupDialog.AskUnscored`), and Continue calls again, accepting that text only.
- **The load gate is `Controllers/ParsekRaceContentGate.cs`,** called by `ParsekRaceBoot.RefuseStart` after
  the Kerbin check and before any site is moved. Its one-shot pass and the seam's answer
  (`StartAccepted`, `StartForSeam`) hold for the one `Game.Start` call they wrap, so nothing has to be
  cleared at the main menu. In an armed process no dialog opens: no answer is `cancel`.
- **Only the main menu asks.** Elsewhere a differing race save is turned back to the main menu
  (`content-not-confirmed`). The load of the race that is running asks nothing.
- **The comparison:** an extra tree node has no rule of its own, because a counted part, upgrade or
  table node it touches differs itself; an upgrade or experiment that is not installed is no
  difference, like a part; outside Career, and with the bypass, an upgrade is compared by its node alone.
- **`CheckCreate` leaves the content out** (the switch that decides is on the second page), and
  `TryReadRace` refuses a game that does not allow it on Join's first page. The seam asks through
  `ParsekRaceSetup.CheckContent` before it leaves the loaded game.
- **`RaceSession.ContentDiff` asks `ContentProbe` again** instead of being handed over: one read per
  process, the last answer held.
- **The physics settings and the planets are compared too** (same day, branch `mp/r1-followups`; the values
  and the tolerance are in R1-19). `RaceContentCheck.WithWorld` lays them over the answer about the content,
  in every mode, Sandbox included.
  - They are read again at every question; the tree and the parts stay once per process. A slider of the
    debug menu stays moved until KSP is closed.
  - Physics is one difference however many settings differ, and so is each planet. Physics comes
    first, since it touches every flight, then the planets, then the rest. `Describe` names the first
    setting with both values: `KSP's physics settings (DragMultiplier 4, stock 8, and 2 more).`,
    `Mun's gravity (0.1, stock 0.166).`, `Mun is missing.`
  - `RaceContentDiff.PhysicsDiffers` and `PlanetsDiffer` stand beside `TreeDiffers`, for R3E-25. What
    cannot be read sets both.
  - `Decide` is as it was. The refusal begins `This KSP is not the one this game was made for:`, and so
    does the warning, which without a tree difference ends `Flights do not score while this is so. Your
    save is not changed.`
  - In-game, `ContentProbeMatchesRnD` also finds the 66 settings and every planet, and no difference from
    the table once there is one; `RaceModeTests.PhysicsChangeIsNamed` halves `DragMultiplier`, asks, and
    puts it back.
- **What could not be read is asked again and keeps nobody out of his save** (the lead, 2026-12-23).
  `ContentProbe` holds no failed read, so the next question reads again. At load a check that found no
  difference but could not read everything (`RaceContentDiff.OnlyUnread`) takes the warning path whatever
  the setting, and its text begins `Parsek could not compare this KSP with the one this game was made
  for:`; outside the main menu the save starts with that text as a message. At Create and Join it still
  refuses when unscored play is off. A difference that was found decides as before.
- **What cannot be read differs** (`Unreadable`), so a race never scores on an unknown install; a
  dialog that cannot be built lets the save load, with the text as a screen message.
- **A game made before the first table names none,** so nothing is compared. `ContentProbeMatchesRnD`
  checks the probe against stock's tree and, now that there is a table, wants no difference from it.


- **Change:**
  - `RaceCore/RaceContentCheck.cs` (pure): `Compare(table, observed, mode, bypassOff,
    partSets) -> RaceContentDiff`: node ids, costs, parents, `anyToUnlock`, `hideEmpty`;
    each counted part through R1-19's `RaceContentPart.Match` (the node left out in Sandbox, the entry
    cost outside Career or with the race's entry purchase bypass on; the last argument is
    `RaceContentTable.ChangedResources` of the game's resources, so a changed resource makes the
    counted parts that hold or use it changed, and is a difference by itself in no other way:
    `Describe` names the resource once and not each part), whose `ExtraModules` are never a
    difference; upgrades; experiments; body multipliers. A race that names no table is not compared. Not a difference (design 7.2): an extra node holding no counted part and no
    upgrade of one that no table node needs; a counted part not installed. Sandbox compares
    no tree. `Describe(diff)`: the first three differences and a count, invariant.
    `Decide(diff, allowUnscoredPlay) -> Pass | Refuse | Warn`.
  - `RaceWorld/ContentProbe.cs`: the live reads in `NoInlining` cores, once per process
    (mods do not change without a restart): the database `TechTree` nodes, else the file at
    `KSPUtil.ApplicationRootPath` + `TechTreeUrl` (stock's order in
    `RDTechTree.LoadTechTree`, mirrored rather than called, since stock writes a static),
    the loaded parts through R1-19's fingerprint, `PartResourceLibrary`'s definitions through
    `RaceContentTable.ResourceValues` (as `RaceDevTests` reads them), the `PARTUPGRADE` and
    `EXPERIMENT_DEFINITION` nodes and `FlightGlobals.Bodies`' `scienceValues`.
  - Create and Join core (`ParsekRaceSetup.Create` / `Join`, R1-10's and R1-11's files, after
    `RaceInstallCheck`): `Refuse` is the refusal `content-differs` with `Describe`'s text and
    nothing written; `Warn` asks the answer the caller passed in (`Func<string, bool>
    confirmUnscored`) and writes nothing on Cancel. This task's caller is the seam (below), so the
    members land with it (A1). The pages of R1-15 (Create) and R1-17 (Join) get theirs here too,
    when they are in: a refusal in the page's problem line, and
    `IRaceSetupHost.ConfirmUnscored(text)`, which shows the warning in the stock confirmation
    dialog, 500 wide: the first three differences, that this game's flights will not score while it
    differs, Continue and Cancel. Whichever of this task and the pages merges last wires it. A
    Continue at Create or Join arms the load gate's one-shot pass for the save it starts, so it is
    not asked twice.
  - Load: an edit to R2-02's `Patches/RaceLoadGatePatch.cs` prefix, after its Kerbin check.
    `Refuse`: the same refusal as a modified Kerbin (screen message, back to the main menu,
    the save untouched). `Warn`: the prefix returns false and
    shows one stock `PopupDialog` with Continue and Cancel; Continue arms a one-shot pass for
    that game and calls `Game.Start()` again; Cancel stays at the main menu (the turn-back
    of S4a). A quickload or scene change inside the same race save in the same process does
    not warn again. In a race that allows play without scoring, the accepted difference is
    held for the session as `RaceSession.ContentDiff` (tree differs, the changed part
    names), which R1-22 and R3E-25 read; it is rebuilt by the check at every load, so it is
    not saved.
  - The seam's answer. `RaceSetup action=create|join` (R1-10's and R1-11's seam files) and the base
    `LoadGame` verb gain `unscoredConfirm=continue|cancel`, default `cancel`, so an unexpected
    warning in a lane fails fast with `[Race] Content warning: choice=cancel source=seam` instead of
    waiting on a dialog nobody clicks. The create and join appliers pass it as `confirmUnscored`;
    the `LoadGame` applier hands it to the load gate through
    `RaceLoadGatePatch.ArmSeamAnswer(choice)`, a one-shot value the gate reads, only while the seam
    is armed (`PARSEK_TEST_COMMANDS=1`), in place of showing its dialog, and clears on use or at the
    main menu (lifetime `process`). Without the seam the dialog shows.
  - Nothing else is blocked in either state: no launch, research or other stock button
    (owner, 2026-11-15).
  - **Decided by S6** (2026-12-22): the check runs at the main menu, before a save is written. There it
    found both planted changes (a node's cost, an engine's thrust) and nothing else.
- **Proof:** xUnit `RaceContentCheckTests`: each difference kind found and named; a changed resource
  named once, with its parts changed and every other part untouched; an extra branch, a
  missing counted part and a cosmetic change are not differences; entry cost compared in Career with
  the bypass off, not in Science or with it on; Sandbox compares no tree; `Describe` gives three
  and a count under `de-DE`; `Decide` for both states. `RaceCreatePlanTests` and `RaceJoinPlanTests`
  cells for both states: off refuses with no file written; on warns, Continue writes, Cancel writes
  nothing. R2-02's load gate cells: off refuses, on warns, the pass after Continue, no second
  warning in the session, the seam answer used once and the default `cancel` when none was armed.
  `TestCommandRaceSetupTests` and the `LoadGame` arg cells: `unscoredConfirm` parsed, default
  `cancel`, a bad value refused. In-game `RaceModeTests.ContentProbeMatchesRnD` (SPACECENTER,
  RACE-9, which flies on the `stock-tree` profile): the probe's tree equals
  `AssetBase.RnDTechTree.GetTreeNodes()`, and on that install the check passes with no difference.
  Lanes: every ordinary race lane runs on `stock-tree` and so passes the check; SITES-2 (R2-13)
  stays on `stock-minimal`, whose CommunityTechTree and ProbesBeforeCrew make the tree differ, and
  proves the Warn path (create, join and load answered with `unscoredConfirm=continue`, one load
  with `cancel` leaving the save unchanged, and a create with `unscored=off` refused
  `content-differs`). T-41's RACE-15 and T-42's RACE-17 add the launch with an uncounted part
  and the refused load with the setting off. Logs: `[Race] Content check: result=.. differences=..
  first=.. tree=.. changedParts=.. physics=.. planets=..`, `[Race] Content warning: choice=continue|cancel source=dialog|seam`.
- **Registers:** `design-gui-inventory.md` (the warning dialog; the refusal is R2-02's
  message with a second reason); the README's race screen message row; `headless_pins.toml`
  (`RaceContentCheck`); `log_tags.json`; the seam contract (`design-autotest-command-seam.md`)
  and the hlib arg tables with their source-sync cells for `unscoredConfirm`;
  `lifetimes.toml` (`RaceLoadGatePatch`'s seam answer, `process`).
- **Size:** M. **Depends on:** R1-19, R1-11, R2-02. **PC:** yes.
- **Risk:** medium; restarting a load after a dialog is new. S4a (2026-12-22) proved the turn-back and
  that another save loads after it; that `Game.Start()` can run again for the SAME game after
  Continue is this task's first check. Fallback: the save loads and the warning shows at the first
  Space Center entry.

### R1-21 The progression settings are held

- **Change:** `RaceCore/RaceDifficultyHold.cs` (pure): the nine progression settings of design
  7.12, named against R1-10's `RaceDifficulty` lists (`ScienceGainMultiplier`,
  `FundsGainMultiplier`, `RepGainMultiplier`, `BypassEntryPurchaseAfterResearch`,
  `ResourceAbundance`, `PartUpgradesInSandbox`, `PartUpgradesInCareer`, `EnableKerbalExperience`,
  `ImmediateLevelUp`), and the stock controls that show them in a running game.
  `Controllers/ParsekRaceDifficultyHold.cs`, called beside R2-08's hold at the same three points
  (the race scenario's load, the difficulty window shown, the window closed): sets the nine back to
  the race's values and greys their controls, with the reason after the control's own stock tooltip.
  A change it finds when the window closes is set back with one screen message ("Progression
  settings stay as this game was created"). The held settings follow `RaceGate.HasRaceMark`, so they
  stay held while Parsek is inert (R1-24). `AllowNegativeCurrency` is not one of the nine and has an
  owner already: single player's `Patches/AllowNegativeCurrencyLockPatch.cs` greys it once a career
  runs, race saves included, so this task leaves that key alone.
- **As built (2026-12-23, branch `mp/r1-21-progression-held`):**
  - At most five controls are grey at once, not nine. Decompiled
    `DifficultyOptionsMenu.CreateDifficultWindow` offers the entry purchase bypass, the resource
    abundance and kerbal experience in the new game window only, so a running game shows no control
    for them; their values are held all the same. Career: the three reward sliders, part upgrades,
    immediate level-up. Science: the science slider and the same two switches. Sandbox: its part
    upgrades switch and immediate level-up.
  - A stock slider has no name. It is found by the line of text above it, which stock writes from the
    setting's text key and value; that line is greyed too.
  - The window has run its first update when it is announced, so the Advanced section is hidden by
    then, and stock greys only what is shown. `ParsekRaceLaunchHold.Grey` therefore greys the
    control itself besides setting stock's condition.
  - The race's values come from the save's own `Parsek/Race/race.cfg`, checked against the
    difficulty digest in the race mark. A missing or edited copy sets nothing back (one log line per
    load); the controls are grey even then, since that goes by the mark alone.
  - "Allow Other Launch Sites" keeps R2-08's own hold: its value comes from the mark and needs no
    race file.
- **Proof:** xUnit `RaceDifficultyHoldTests` (the nine are of the race's list; each is set back and
  the other thirty-four stay, with Parsek on and inert; the message only after the window; a missing,
  foreign or edited race file; the switches' text keys and modes read from stock's own attributes).
  In-game `RaceDifficultyInGameTests.ProgressionSettingsHeld` (category `RaceMode`, SPACECENTER,
  RACE-9): the controls of both sections grey with their reason, and all nine changed and applied are
  set back. Log: `[Race] Difficulty held: keys=.. at=..`, `[Race] Difficulty controls greyed: keys=..`.
- **Registers:** `design-gui-inventory.md` (the stock-control annotations, one message);
  the README's race screen message row.
- **Size:** S. **Depends on:** R2-08, R1-10. **PC:** yes.
- **Risk:** low.

### R1-22 The launch warning

**As built, 2026-12-23** (branch `mp/r1-20-content-check`). Where it differs from the plan below:

- **The race session owns the handlers,** as it owns `RaceLooks`' (R5-11), and not `ParsekRaceBoot`: they are
  heard only between `Attach` and `Detach`, which an active race alone gets.
- **A launch is the active vessel leaving `PRELAUNCH`** (`onVesselSituationChange`), not `onLaunch`, which
  stock fires on a staging before lift-off only (decompiled `StageManager.ActivateNextStage`): a rover
  that drives off has none.
- **An engineer's part is heard by `OnEVAConstructionModePartAttached`** (2026-12-23), which names the
  ship: stock opens EVA construction for a kerbal outside only, who is the active vessel, so
  `onVesselWasModified` of the active vessel never tells it, and boarding fires none (decompiled
  `EVAConstructionModeEditor.AttachInput`). Only the attached part and what is stowed in it are looked
  at, so what stood on that ship before is no news, and other ships nearby are none of its business.
  At the launch site the part is told as the ship leaves.
- **What was aboard when a flight goes on** (F9, the Tracking Station's Fly) is not named again: it is read
  at `onFlightReady`, before which no vessel event is looked at.
- **The text** says `and 2 more`, as the join page does, and has the parts' titles; the log has their
  names, the changed ones apart: `[Race] Unscored flight warned: vessel=.. parts=.. changed=..`.
- `Classify` takes a variant as well, because `RaceSession.ContentDiff` names a changed variant by it.

- **Change:** `RaceCore/UncountedParts.cs` (pure): `Classify(parts, table, partSets, changedNames)
  -> (uncounted, changed)`, over `(name, isClamp)` pairs: names compared in dot form with the
  numeric suffix removed (the rule of `Ghost/GhostVisualBuilder.Parsing.cs:63-72`, copied, since
  RaceCore cannot name the Ghost module, and pinned equal by a test), the base set always counted, a
  part carrying stock's `LaunchClamp` module (`isClamp`) never reported.
  `RaceWorld/UncountedPartsWarning.cs`: for the active vessel, reads its part names and the stored
  parts of its inventories, takes the changed names from R1-20's `RaceSession.ContentDiff`, and
  posts one `ParsekLog.ScreenMessage` "This ship earns no points: <first three names> (+N)" ("no more points" after a dock or attach) when
  the vessel holds a name not yet warned for it this flight. It is called from two handlers this
  task adds to R1-04's `ParsekRaceBoot`, on `GameEvents.onLaunch` and
  `GameEvents.onVesselWasModified`, which act only while `RaceGate.IsRaceActive`.
- **Proof:** xUnit `UncountedPartsTests` (each set, the base always, kerbal EVA parts and the
  flag counted, a clamp never reported, a changed counted part reported as changed, the
  suffix and underscore forms; a cell pinning the copied rule against
  `GhostVisualBuilder.TryExtractPartName` on the same inputs) and
  `UncountedPartsWarningTests` over a fake vessel source (a launch warns, a dock adding a
  new name warns again, the same name twice warns once, a clean vessel never). Live: T-41's
  RACE-15 launches a craft with an uncounted part and pins the warning line. Log: `[Race] Unscored
  flight warned: vessel=.. parts=..`.
- **Registers:** `design-gui-inventory.md` (one screen message); the README's race screen
  message row; `log_tags.json`.
- **Size:** S. **Depends on:** R1-19, R1-20. **PC:** yes.
- **Risk:** low; `onVesselWasModified` fires often, so the warned set keeps the message to one
  per new name.

### R1-23 The test game key in the race manifest

Added 2026-11-15 (owner ruling: games the test tools create score as labelled test games;
design 7.12).

- **Change:** an additive manifest key `testGame` (bool, default `False`) in `race.cfg`,
  read by R1-08's manifest codec and written by R1-10's write codec, fixed at creation like
  every other setting (no reader changes it after Create). Only the test tools set it, and
  two of them can: the seam's create step in a running game (`RaceSetup action=create`), and
  the harness's fixture writer that stages a race save before the game starts (T-48's
  overlay writer in the test project, which calls the same manifest write codec). Both go
  through one member: `RaceCreateRequest.TestGame`, whose setter is `internal` (the test
  project reaches it as a friend assembly; in `Source/Parsek` only the seam's applier
  assigns it). The setup dialog's form (R1-15) has no such field, so the dialog path
  cannot set it by construction; a join copies the manifest and never sets it; no
  player-reachable code path sets the key. `RaceCommand action=status` reports
  `testGame=true|false` (lower case, as every switch of that line).
  `RaceManifest.Title` is the name with the words on it, for every surface that shows it (`TitleOf` over a
  name the surface cleaned first). The words "Test game" are shown by the surfaces that already show
  the race, after the race name ("<name> - Test game" in the Space Race window header,
  R4-09 / R4-10; after the name in the Join page's race summary, R1-17, and the Continue
  page's rows, which have it since this task); no new window, badge or message. The rule that uses it is R6-01's: in a
  test game the test-tools mark does not stop a flight from scoring. No format bump (an
  additive key, design save-format policy).
- **Proof:** `RaceManifestWriteTests` gains a round trip with the key and a cell that a
  manifest without it reads as `False`; `RaceCreatePlanTests`: a request that does not ask for
  one never carries `testGame`; `TestCommandRaceSetupTests` and the `RaceCommand status`
  formatter cells; RACE-1 (T-13) asserts it for the created race and each join. Log: the
  `[Race] Create:` line gains `testGame=..`. A grep cell in `GrepAuditTests.Race.cs`
  (`RaceTestGame_OnlyTheAutomationSeamAsksForOne`) lists every place in the mod's source that
  gives a `TestGame` member a value: the seam's applier, the plan's copy from the request to the
  manifest, and the codec's read. A window that sets one reds it.
- **Registers:** the seam contract (`#### RaceSetup`, `#### RaceCommand`), hlib rows,
  the golden race folder R1-12 wrote has no `testGame` key: it must still load, as False.
- **Size:** S. **Depends on:** R1-10, R1-06 (the lexer the grep cell uses). It lands in
  T-13's pull request (2026-12-22). **PC:** no (rides T-13).
- **Risk:** low; the one thing to keep true is that no player path can set the key, which
  `RaceCreatePlanTests` and the grep cell pin.

### R1-24 A race save is not the same as an active race

Added 2026-12-22 (review of the plan against main). Since the plan was written, Parsek can be
switched off inside an ordinary race save: teleport test mode, a load fault, a backup hold
(section 3.1). As planned, "inert Parsek means no race" would then put stock Kerbin back under the
player's space center, pad and parked vessels.

- **Rule for the player:** your space center, the launch rules and the locked settings of the race
  stay exactly as they are while Parsek is off. Only the race itself pauses: nothing is shared or
  received, no rival is drawn, and there is no Space Race window until Parsek is back.
- **Change:** `RaceGate` answers two questions (the shapes are in R1-04).
  - `HasRaceMark`: the save has a valid race mark and an active game MODE (Sandbox, Science,
    Career). It drives the sites (R2-01), the changed-Kerbin check (R2-02), the content check at
    load (R1-20), the launch rules (R2-08) and the held settings (R1-21).
  - `IsRaceActive`: `HasRaceMark` and Parsek is not inert. It drives the session, export, import,
    the board, the rival lanes, the disclosure facts, the looks and every race screen.
  There is no third predicate and no `IsRaceSave`.
- **Proof:** `RaceGateTests` gains the row "inert in an active mode: mark true, active false" and
  "inactive mode: both false"; a cell per kind of inert state (off the timeline, load fault, each
  backup hold). In-game `RaceModeTests.InertKeepsTheMark` (SPACECENTER, RACE-9): with the inert
  answer forced, `HasRaceMark` stays true. The race log line names both answers.
- **Registers:** none beyond R1-04's.
- **Size:** S. **Depends on:** R1-03. Lands in R1-04's pull request. **PC:** yes, with R1-04.
- **Risk:** low; a reader that asks the wrong question is the danger. R1-06's scan lists every
  reader of the two in a small table that says why it reads that one.

### R1-25 The race freeze: nothing is written during a Mission Rewatch or while Parsek is off

Added 2026-12-22 (the reviews' NEW-1, sync problem P4 and T-61, which are one task). A Mission
Rewatch copies the save folder, plays in an older copy of the world and puts every file back at the
end (section 3.1). A share sent in between would exist in the shared folder and not in the save.

- **Rule for the player:** from pressing Rewatch until you are back, nothing is shared and nothing
  new arrives; you see your rivals as they were known when you pressed it. Sharing continues at the
  first check after your return, and messages wait for it. "Sync now", the Multiplayer settings and
  the show / hide rival toggles are greyed with "Not available while rewatching". The same pause
  holds while Parsek is off.
- **Change:**
  - `RaceCore/RaceFreeze.cs` (pure): `WritesAllowed(out string reason)`, reasons `rewatch`,
    `inert`, `none`. `rewatch` comes from one probe the host sets: `Controllers/ParsekRaceBoot.cs`
    sets it from `RewatchHooks.CallIsRunning()` (`RaceCore` and `RaceWorld` may name neither Missions
    nor Patches). `CallIsRunning` is true from the first step of the entry, before the folder is
    copied, until the return is finished. `inert` means `RaceGate.HasRaceMark` and not
    `RaceGate.IsRaceActive`: a race save whose Parsek is off. Never read plain `!IsRaceActive`: it
    is true at the main menu and in single player, where Create (R1-10) and Join (R1-11) write
    their first files. There the answer is `none`.
  - `Parsek/Race/` IS in the rewatch copy, both ways, and stays there (traced 2026-12-22).
    `RewatchReturnPoint.ListFolder` lists every file of the save folder for the copy at the entry,
    for the return and for the recovery after a crash, and the return copies back what changed,
    deletes what the visit added and leaves the rest alone. With the freeze nothing under the race
    folder changes during a visit, so the return finds it unchanged and touches nothing. Leaving it
    out would need the same exclusion in all three places, and one missed place would delete race
    files; the only gain is a smaller copy.
  - Who asks: every writer under `Parsek/Race/` (`IRaceFolder`'s write members), every write to the
    shared folder, the sync tick, export and import (R3E-17), the disclosure facts and tool marks
    (R3E-06), the dressing pass (R5-11). None of them keeps a queue: the first tick after the
    return works from the state it finds.
  - A copy step already running is finished or stopped before the save folder is copied, and stays
    stopped until the return is done. With the main-thread form each step ends in its own frame;
    the copy worker, if it comes, drains here (R3E-23).
  - The sites and the held settings are not part of the freeze (R1-24).
  - The greyed controls read the same predicate: R1-18 (Settings), R4-09 (Sync now), R4-10 (the
    show / hide toggle).
  - What a rewatch shows of rivals is R3W-30's and R3W-19's: ghosts, icons and leftovers of the
    replayed date are drawn; `[` and `]` never land on a rival; Watch and Focus on one are refused
    with the existing text.
- **Proof:** xUnit `RaceFreezeTests` (each reason; allowed again after it; `none` in a
  single-player save and at the main menu with no game). A source gate in `GrepAuditTests.Race.cs`
  on R1-06's scanner: a race file that calls a write member of `IRaceFolder`, of the shared-folder
  port or of `FileIOUtils` also asks `RaceFreeze`, with an anti-vacuity and a planted-red cell.
  In-game `RaceModeTests.FrozenWhileRewatching` (SPACECENTER, RACE-9; the first caller, A1): with
  the rewatch probe forced on, a write is refused and logged; off again, it is allowed. The two-save
  proof is a later step of RACE-6 (T-28): share, rewatch, return, share; one unbroken sequence and
  no "two computers" message. Log: `[Race] Freeze: on reason=.. | off after=..s`, once per change.
- **Registers:** `lifetimes.toml` (the probe, `process`); `headless_pins.toml`;
  `design-mission-rewatch.md` (one line: a race save's race files are untouched during a visit).
- **Size:** S to M. **Depends on:** R1-04, R1-06. Before R1-10, the first task that writes a race
  file. **PC:** yes, in-game.
- **Risk:** medium; a writer that forgets to ask. The source gate is the answer.
- **As built** (`52cded0b5`, `38c3b8c0f`, #3447): `RaceFreeze.Install(Func<bool>)` takes the
  probe; the reasons are `none`, `rewatch`, `inert`. Two things for every later writer. A rewatch
  ends INSIDE `ParsekScenario.OnLoad`, so a write made from a load callback can still meet the
  freeze: writers run from ticks, never from `OnLoad`. And the freeze line is asked for at each scene
  request and after each load, so its log order is fixed there. The gate is
  `GrepAuditTests.RaceFreezeViolations`; the in-game cell `RaceMode.FrozenWhileRewatching` has not
  flown. Since `355dbf851` a fourth reason, `return-point`: a crashed rewatch whose recovery failed
  still owes the save its old files. A stream opened with `FileAccess.Read` is not a write for the
  gate, because R1-08's `RaceFolder` reads that way.

### R1-26 The Continue page

New 2026-12-22, split from R1-14 (owner's answer that day: a saved multiplayer game is reopened from
stock Resume Saved AND from Start New, Multiplayer).

- **What the player sees.** Page 7 lists the multiplayer saves on this PC, last played first. A row:
  the game's name (followed by "- Test game" for one, R1-23), your name and look in it, the mode,
  "Last played 21 Dec", "Shared 21 Dec 20:14", and one note when something is off. Pressing a row
  and Load, or double-clicking it, loads the game. No row: "No multiplayer games on this PC yet."
  Nothing is deleted from this page.

  | The save | Listed | Loads | Note on the row |
  |---|---|---|---|
  | in order | yes | yes | - |
  | the shared folder is missing or offline | yes | yes | "Shared folder not found. Sharing pauses until it is back." |
  | its `Parsek/Race/` folder, or `local.cfg` in it, is missing | yes, named after the save | yes | "Asks for the shared folder after loading." (design 15.7; R3E-29 brings the history back) |
  | the mark was written by a newer Parsek | yes, greyed | no | "Made by a newer Parsek. Update Parsek to play it." |
  | the mark cannot be read | yes, greyed | no | "Its multiplayer data cannot be read." |
  | a copy of another save here with the same race and player | yes | yes | "Same game and player as <save>. Play only one." (R3E-20 brings the paused sharing) |
  | a changed Kerbin or tech tree | yes | asks stock, then the load gate answers (R2-02, R1-20) | - |
  | no `persistent.sfs`, or a pre-Parsek backup copy | no | - | - |

- **As built (2026-12-23, branch `mp/r1-26-continue-notes`).**
  - The page opens with the last played save that has no note picked, or none; stock's own list picks
    none. The folders answer after the rows are up; once they have, the page picks again by the same rule,
    unless the player has picked a row himself. With no game in order the pick stays: a game whose folder is
    missing can be played, its sharing waits.
  - No file says which of two such saves is the copy until R3E-20 writes `saveFolder`, so each names
    the other.
  - The shared folder is asked for one row a frame, on the main thread. A folder on a network (`\\pc\..`
    or a mapped drive) is not asked for and gets no note: Windows can hold the question for many seconds,
    and rule 6 of the README gives no thread to ask it on (Q-18). The log counts them (`networkNotAsked=`).
    What a drive letter is comes from Windows' `GetDriveTypeW` for that one letter; a letter nothing has is
    a folder not found. .NET's `DriveInfo` is not used: Mono's asks every drive of the PC for its format
    first, so one mapped drive whose PC is off held the menu once per row, and it throws for a free letter.
  - "Shared 21 Dec, 20:14" shows once something writes `lastSyncRealTime` (the sync driver).
  - A missing race folder still says "Some of its multiplayer files are missing."; R3E-29 brings the
    question for the folder and with it the note of the table.
  - A `local.cfg` cut off in its swap is read from the old file under its `.bak.` name and put right only
    when the game starts: the main menu writes nothing.
- **Change:**
  - `RaceCore/RaceSaveListing.cs`: pure, directory facts in (folder name, write time, the mark's
    text, parsed `local.cfg`, parsed local `race.cfg`, folder reachable), rows out.
  - `RaceWorld/RaceSaveScanner.cs`: the saves stock lists (`saves/*` with a `persistent.sfs` that is
    not empty). The mark decides, not the folder: the scanner reads the file as text and cuts out the
    one `SCENARIO` whose name is `ParsekRaceScenario`, so it never parses a whole career; one save
    per frame, rows appearing as they are read. The shared folder is asked once per row, after the
    rows are up.
  - Loading goes through stock's own code: `ParsekRaceSetup.Continue(save)` hands the save's name to
    the menu's own `OnLoadDialogFinished(string)`, the method behind Resume Saved (private;
    `MainMenu.cs:1395-1503`: read, upgrade, `LoadGameCfg`, scenario modules, `onGameStatePostLoad`,
    `Game.Start`). So a game loads from either place in the same way, the load gate of R2-02 and R1-20
    meets it the same way, and no `LoadGame(` call is added. When the method is not found (another
    game version) the page says "Open it with Resume Saved." and logs a Warn.
- **Decided by S6** (2026-12-22): Continue comes back to a created game. The spike's list showed only
  the save folder's name; the row above (game, name, look, mode, dates) is what this page needs. It uses
  two of stock's sprites that stock's new game window does not. The buttons of an empty list stay at
  the bottom edge (R1-14's list).
- **Proof:** xUnit `RaceSaveListingTests` (a cell per row of the table; order; a test game's name; a
  save copied under another name is a second row; the mark cut out of a career fixture equals the
  parsed node; a single-player save gives no row); a pin that `MainMenu` still has
  `OnLoadDialogFinished(string)`; T-43's RACE-19 leaves its game, comes back through Continue and
  finds the same race id in the gate line, and sees a second save whose race folder was removed
  load with its note. Logs: `[Race] Continue: saves=N rows=M`, `[Race] Continue: save=.. raceId=..`.
- **Registers:** `design-gui-inventory.md` (the page); todo and a CHANGELOG entry under `1.1.0`.
- **Size:** M. **Depends on:** R1-14. **PC:** yes.
- **Risk:** low to medium; a private stock method, pinned by a test and with Resume Saved as the way
  round it.

### R1-27 The later of two same-moment joiners moves

New 2026-12-22; the owner decided it that day ("the later one moves before first launch"). Two
players who join at the same moment, before either's file has reached the other, can both be given
the same space center.

- **Built 2026-12-23** (branch `mp/r1-27-later-joiner-moves`, todo MP-LATER-JOINER-MOVES), otherwise than
  planned below in these points:
  - The mark is not rewritten by a `ParsekRaceScenario.MoveToSlot`. A quickload to before the move would
    have brought the old site back, with a second move and message, and with the folder saying the new one
    meanwhile. The move is a note in `local.cfg` (`MOVED`), and `RaceSession.MarkNow` puts it into each
    mark that is read from a game: the one place that changes a mark.
  - `RaceSlots.Settle` asked whether the later joiner has shared; it asks whether he has flown
    (`PlayerManifest.HasFlown`), because everybody shares an empty standing right after the join.
  - The message ends "from the next scene on", since the scene that stands does not move. It and all
    race messages go through `SettledSceneNotices`.
  - `RacePlayerFolders.Read` takes each player's name, look and site from his newest standing, so a new
    joiner is not given a mover's site, and starting over keeps the new one.
  - The simulator cases are in `RaceSyncSimulatorTests` (there is no `RaceSyncLoopbackTests`).
  - The cell on RACE-9 (`RaceExchange.AMoveCountsFromTheNextScene`) writes the note, asks what the next
    scene would do (`RestoreThenApply` to the new slot) and takes it back. It does not move the sites: the
    camera of a Space Center on screen stays behind (spike S4b). The reconcile itself is flown by
    RACE-1 and SITES-2, from one race save to another.
- **Rule for the player:** the earlier of the two keeps it. The later one, by the order everyone
  agrees on (`joinedRealTime`, then player id), moves to the first free space center, but only
  before their first launch. One message: "Dan joined at the same moment and has space center 3.
  Yours is now space center 4." After a first launch nobody moves: both keep it, and each is told
  once.
- **Change:** `RaceSlots.ResolveClashes` gains `MoveToSlot`, worked out for all later joiners in order,
  so three games that see the same files agree. "Before the first launch" is: the save has no
  committed flight, none waiting and no vessel of its own; for another player: their standing lists
  no recording. R3E-18's re-check after an import passes the outcome on. The move changes this
  player's own mark (`ParsekRaceScenario.MoveToSlot`, the one writer of `siteSlot` after the join)
  and shows at the next scene change through R2-01's reconcile. Nobody's `player.cfg` is touched:
  the new slot travels in the `LOOK` block of the next standing, which wins (R1-09), and a standing
  is written for that alone.
- **Proof:** `RaceSlotsTests` (two and three on one slot, the same answer from each player's side; one
  who has flown stays; a taken fourth slot); `RaceLinkCodecTests` (the moved mark round trips); a
  `RaceSyncLoopbackTests` case on T-18's simulator (both join offline, both come online, two
  different slots after two ticks and one message); in-game on RACE-9: the reconcile line after a
  forced move names the new slot.
- **Registers:** README's race screen message row; `design-gui-inventory.md` (the message under the
  driver's one site); log tags.
- **Size:** S. **Depends on:** R1-09, R2-04, R3E-18, T-18. **PC:** yes, in-game.
- **Risk:** low; the move changes the mark, so the gate reports it as `Switched` (R1-04).

### R1-28 The creator picks the gameplay mods of a game

New 2026-12-24. Owner, in words: "when creating a multiplayer game, we need a new page with the list of
all gameplay-altering mods with a checkbox for each so the creator can select the permitted mods for
that game; then when another player joins they have to have those mods installed to be able to play".
Owner, card "Let flights with ticked mods score points?", 2026-12-24: "Yes, parts and tech tree". For a
game with a ticked mod this replaces two rulings of 2026-11-15: the stock tree first, and that only the
base game and the counted sets score. Owner, in words, same day: only mods that alter gameplay are listed ("like
parts mods, strategia, mechjeb"), Kerbal Engineer Redux "is not even counted, any player can use it or
not", "trajectories would go on the list", and visual mods "which change the environment also don't go on
the list". Owner, in words, last: "if players want to enforce playing with the same mods, they can do
that. If they want to be relaxed and just allow other supported mods with scoring disabled, they can do
that also", with scoring for whoever has the same gameplay mods, and "if scoring is disabled, of course we
clearly state that and notify them". This replaces, as the only behaviour, the card "Cannot play until
removed" answered minutes before.

- **Rules:**
  - A player has the game's gameplay mods when every ticked one is installed and no other gameplay mod is. Who
    has them scores; it is judged for each player alone, at every create, join, start over and load.
  - The creator chooses what happens to everybody else, on the page of the mods: "Only players with
    exactly these mods can play" (chosen at first since 2026-12-29, owner) or "Others can play too, but do not score". It is R1-19's
    `allowUnscoredPlay`, so it also covers the tree, the counted parts and the physics settings; other planets are refused in every game since 2026-12-29 (owner).
  - Relaxed: the question of R1-20 names the mods and says that none of the player's flights score; the Join page
    says so before Join; each flight carries the mark `ContentDiffers` with `mods`, and the Space Race window
    says why the player is not scoring. Strict: no create, join, start over or load, and one message
    names the mods. A save is untouched in both.
  - Another version of a ticked mod is allowed and named. What it changes shows as different values,
    and those are judged as before (7.2).
  - Parts of ticked mods score like stock's, and the tech tree, upgrades, experiments, science
    multipliers and resources of the creator's game are the game's own.
  - KSP's physics settings and the stock planets stay those of the shipped table; a planet a ticked mod
    adds joins with the creator's values. The ladder does not grow: only stock worlds give points. Since R7-17
    (2026-12-29) only Kerbin and the physics settings do, and an added planet gives points.
  - Making History, Breaking Ground and ReStock+ stay what they are, counted sets a player may lack
    (owner, 2026-11-15), and are not on the page.
  - Without a ticked mod a game is compared with the shipped table, as before.
- **The list:** the gameplay mods installed on the creator's PC, all of them the game's (owner, 2026-12-29;
  ticked by the creator before). A mod is a folder of `GameData`; for the vendor folders that hold several mods it
  is the folder below. `RaceCore/RaceModCatalog.cs` (pure) says what a folder is:
  - known as visual, as a library or as a helper that changes no flight: never listed;
  - known as gameplay (autopilots, aerodynamics, life support, tech trees, teleport tools ...): listed;
  - else listed when the game database holds a `PART`, `RESOURCE_DEFINITION`, `TechTree`,
    `EXPERIMENT_DEFINITION`, `PARTUPGRADE` or Kopernicus `Body` config from it, or one of its files
    patches the tree, a resource, an experiment or an upgrade. ModuleManager takes patches out of the
    database, so those are read from the files;
  - anything else is unknown: named as today (7.12), never listed.
- **The game's table:** `RaceContentTables` ships stock's. When a mod is ticked, `RaceGameTable.Build`
  makes one more of the same text format from the shipped one and `ContentProbe`'s reading of the
  creator's game: his tree, upgrades, experiments, bodies and resources; every part of a ticked mod, in
  the set `game`, which always counts; a counted stock part keeps its shipped versions, unless the
  creator's values are none of them: then his is the only one. `mod = <folder>|<title>|<version>` lines
  list the ticked mods. Its id is `game-` and the first 16 hex digits of the SHA-256 of the rest, so
  the id names the contents and a changed file is not the game's.
  - It is written as `content.cfg` beside `race.cfg` in the shared folder, before it, and as a copy in
    the save's race folder. `contentTableId` in the race file and in the mark names it. It is read under
    limits of its own; `race.cfg` keeps its 256 KB.
  - Each reader gives `RaceContentTables` the bytes before it asks for the table: create, join, the load
    gate and the session's start. A save whose copy is gone or changed takes it from the shared folder
    again, and is refused by name when that has none either.
- **Pages:** Create has three: the game (1/3), the mods (2/3), the rules (3/3). The mod page has the part sets on top (moved from the rules, owner, 2026-12-29) and then is a
  scrolling list of plain rows with title, version and how many parts, one line that says that their parts count, one that says how to
  play without a mod, one that says which mods are never listed, and the two choices for players who differ (checkboxes until
  2026-12-29); and one line instead of the list when there is no gameplay mod. The Join page names the
  game's mods and those whose version differs, and says first whether the player will score.
- **Known limits:** ReStock moves nodes and modules of a few stock parts, so where a ticked mod patches
  one of those, a player with ReStock and one without have other values and one of them does not score
  with that part. A library a ticked mod needs is not asked for by name. Nothing checks the creator's own
  values, only that every player's match them.
- **Proof:** unit tests for the catalogue, the table builder (round trip, id, a changed file), the form,
  the page order, both plans, the load gate and the texts; the automation's create step takes `mods=`;
  a lane on an install with a part pack: create with it ticked, fly one of its parts for points, join
  from a second seat, a join without it, and a load with one more gameplay mod, each asked and refused. RACE-19 and RACE-21 walk and photograph the page.
- **As built (2026-12-24):**
  - `RaceModCatalog` (what a folder is), `RaceModProbe` in `RaceWorld` (reads the install once per process and
    logs one `Mods read:` line with counts and milliseconds; a file it cannot read is skipped and counted), `RaceModCheck`
    (`Missing` and `Extra`), `RaceContentCheck.WithMods` (puts them first among the differences, so R1-20's one question or
    refusal covers create, join, start over and load),
    `RaceGameTable` (`Build`, `IdOf`), `RaceContentTables.AddGame` (takes a table only under the id its bytes have) and
    `RaceGameTableFile.MakeKnown` (the save's copy, else the shared folder's, and puts the copy back).
  - The check comes after Kerbin's, so a changed Kerbin keeps its own reason. A game that names no table is not
    compared, as before.
  - Until 2026-12-29 the creator ticked the mods. The owner replaced the checkboxes by a plain list of all installed gameplay
    mods ("yes, that's more reliable"), so `mods-mixed` and the notes beside unticked rows are gone. Only the automation's
    `mods=` can still leave mods out: a strict game, or one with some of them named, then answers `mods-not-allowed`, because
    a node, a planet or a value of a mod left out would be in the table; with `mods=none` a relaxed game has the shipped table.
  - A strict game made before this change (`race-content-1`, `allowUnscoredPlay = False`) no longer loads while a gameplay
    mod is installed, also one that changes neither the tree nor a counted part. Its save is not touched, and it
    loads when the mod is out of GameData. Accepted: no release has multiplayer.
  - Patches of parts alone do not make an unknown folder a gameplay mod, because players keep small patches of
    their own; what one changes in a counted part is found by R1-20. A patch that copies or makes a part
    (`+PART`) does.
  - The mod page fits 1280x720 at every UI scale: its list is as high as the rest of the page leaves (220 units at most),
    and where that is under 120 the rows stand in the scroll list that then holds the whole page.
  - A setup page that scrolls shows its answer (a refusal, what Check found) above the buttons, outside the list, so it is
    seen wherever the list stands (`RaceSetupDialog.ToFit`).
  - The texts of R1-20 say "this game" where the game has a table of its own.
  - `content.cfg` that is gone from the shared folder together with `race.cfg` is put back with it, before it
    (`RaceSync.Heal`). One that is gone alone is not noticed; confirming the folder in Settings puts it back.
  - **MechJeb2 while the automation is armed:** it is in every profile of the harness, so it keeps nobody out there and is
    not on the page; `mods=MechJeb2` puts it into the game. In a player's game it is a gameplay mod like any other.
  - If reading the mods fails at a load, the player is asked, also in a strict game (as R1-20 does); a strict create or
    join is refused.
  - A ticked mod that moves a part of an expansion the creator lacks changes it for the others only, so with them
    that part does not score.
  - Harness: `RaceSetup action=create mods=`; `raceSave op=single` and `op=craft`; lane RACE-29 on `stock-minimal`. When it was written no profile had a
    part pack without Kopernicus, which was refused then (until R7-17), so MechJeb2 is the mod whose parts fly. Points and a refused join on a second
    install are not flown (its header says why); xUnit covers the join. SITES-2, RACE-17, RACE-19 and RACE-21
    changed. All five were green on 2026-12-24.
- **Depends on:** R1-15, R1-17, R1-19, R1-20. **PC:** yes.
### R1-29 Only a flight that is not merged yet can be loaded

New 2026-12-24, on the owner's ruling of that day (question 8 below; design 0 and 7.16). R1-28 is taken by
the page of permitted mods, which is planned on a branch of its own.

- **Built 2026-12-24** (branch `agent/project-thread-s0zvjg`, todo MP-LOAD-RULE).
- **Rule for the player:** design 7.16 has it whole, with every case. In short: F9 and both Load windows open a
  save only when it is of this game and player, was made in a flight, and has every merged flight of the
  running game as a merged one.
- **Change:** `RaceCore/RaceLoadRule.cs` (pure: the parsed save, the race link, the merged flights in; a
  reason and the missing flight out) and `Patches/RaceSaveLoadGuardPatch.cs` (prefixes on
  `QuickSaveLoad.onQuickloadPipelineFinished` and `KSCPauseMenu.onPipelineFinished`, and the running game's
  merged flights: the committed trees and the missions held because this build cannot read them; while Parsek is
  off, its node as loaded).
- **Not taken:**
  - a check in `ParsekRaceBoot.AllowsStart`: stock has written the loaded save over `persistent.sfs` by then;
  - a counter or token in the save: it cannot name the missing flight, and older race saves have none;
  - comparing with what was shared: a merged flight that waits for the sync could be taken back;
  - "every merged flight, whatever scene it was saved in": it would let newer Space Center saves in; the owner's
    words are the current unmerged session.
- **Proof:** xUnit `RaceLoadRuleTests` (each case of 7.16's table over nodes the real save code writes) and
  `Race28LaneLogTests`; in game `RaceSaveLoad` on RACE-28 (stock's own two methods with saves of the running
  game). A row per patch in `SinglePlayerInertnessTests` and one in `GrepAuditTests.RaceGateReaders`.
- **Registers:** README's race screen message row; `design-gui-inventory.md`; CHANGELOG; the harness registers of a
  new lane, category and D19 value (`load-rule`).
- **Size:** S. **Depends on:** R1-04. **PC:** yes, RACE-28.
- **Risk:** low; a wrong refusal would cost the player his F9, so the cell first checks that the quicksave of the
  flight in the air is let in.

### R1-30 The debris limit

New 2026-12-26, on the owner's ruling of that day (design 0, 7.12 and 13.A).

- **Rule for the player:** in a race save stock's "Max Persistent Debris" is at most 100 (vessels in all, and
  only debris is dropped, the oldest first); their own lower number stays, and their settings are not changed.
- **Change:** `RaceCore/RaceDebrisLimit.cs` (pure: the player's number in, the held one out; stock's -1, no
  limit, is over the limit) and `Patches/FlightStateGhostBudgetPatch.cs`, which already adds the map ghosts to
  that number for the one `FlightState()` build: the limit first, the ghosts on top. The debris piece being
  flown is kept by lending it another vessel type for the build. `Patches/RaceVesselFocusPatch.cs`: stock's
  Fly, far Switch-To, alarm and launch site "go to" save and then pass the vessel's place in the live list to
  `FlightDriver.StartAndFocusVessel`; in a race save that number is changed to the vessel's place in the saved
  list, found by its guid, and a debris target the save left out is saved again with it. A game read from a
  file, and the Mission Rewatch's with the camera drone put in front, pass their own number and are left alone.
- **Not taken:**
  - removing the dropped debris from the scene, or moving it to the end of the live list: a save would change
    the flight that is under way;
  - writing the setting: it would reach `settings.cfg` and the player's single-player games;
  - a patch of its own: two patches that change and restore one global can restore in the wrong order;
  - holding stock's `DECLUTTER_KSC` on as well: it is on unless `settings.cfg` was edited by hand, it pays funds
    for what it clears, and debris at a space center is not what piles up;
  - a count of debris alone: the setting would mean another thing than in stock.
- **Proof:** xUnit `FlightStateGhostBudgetPatchTests` and `RaceVesselFocusTests`; in game a required line on
  RACE-28, which runs with stock's limit turned off, and the cell `FlyReachesItsVesselPastTheDebrisLimit` on
  RACE-24 (stock's own save with debris left out, then the number Fly gets); RACE-20 forbids every line of the
  race's tag in single player. Two rows in `GrepAuditTests.RaceGateReaders`.
- **Size:** S. **Depends on:** R1-04. **PC:** yes, RACE-28 and RACE-24 again.
- **Risk:** medium: the focus number is changed on every stock way to another vessel, so a failure leaves
  stock's number and warns. A save made before with more vessels loses its oldest debris at its next save.

## 5. Parallel tracks

| Track | Tasks, in order | Files it owns |
|-------|-----------------|---------------|
| A, arch | R1-06 (after R1-03, which registers `RaceCore`) | `atlas.toml`, arch README, new `grep-audit-race-*` scripts, `GrepAuditTests.Race.cs`, `scripts/race-loader-files-allowlist.txt`, `test_archview.py` (the loader cell) |
| B, A7 | R1-02, R1-07 (any time) | `ScenarioNodeLookup.cs`, the nine callers of section 3.3; `collect-logs.py`, `InGameTestRunner.cs`, `ParsekScenario.TestBatchReconcile.cs` |
| C, mark and gate | R1-03, R1-04 with R1-24, R1-05, then R1-25 (after R1-06) | `modules.toml` and `atlas.toml` (the RaceCore registration, R1-03), `RaceCore/RaceLink.cs`, `RaceFormat.cs`, `RaceScenarioChild.cs`, `RaceGate.cs`, `RaceFreeze.cs`, `ParsekRaceScenario.cs`, `ParsekRaceBoot.cs`, `LoadReconcilePolicy.cs` |
| D, rules and setup | R1-08 with R1-09, R1-10, R1-11, R1-12, R1-23 | `RaceCore/RaceManifest.cs`, `RacePorts.cs`, `RaceTimestamp.cs`, `RaceIds.cs`, `RaceSlots.cs`, `RaceFolderCheck.cs`, `RaceCalendar.cs`, `RaceInstallCheck.cs`, `RaceWorld/*`, `ParsekRaceSetup.cs`, the `RaceCommand` and `RaceSetup` seam files, `InMemoryRaceFolder.cs`, `SaveFormat.cs`, the golden race folder (expected `v4`) |
| E, load route | R1-16 (any time after P10-01) | P10-01's file, `ParsekTestCommandAddon.cs`, `LoadReconcilePolicy.cs` (initiators) |
| F, UI | R1-14, then R1-15, R1-17, R1-18 and R1-26 in parallel, all right after MS-1d (milestone MS-1e); R1-27 with the sites | `ParsekRaceMenu.cs`, `UI/RaceSetupDialog.cs`, `SettingsWindowUI.cs`, `CLAUDE.md`, `AGENTS.md`, `design-gui-inventory.md` |
| G, content | R1-19 (after R1-10), then R1-20 and R1-21 in parallel, then R1-22 | `RaceCore/GameplayFingerprint.cs`, `RaceContentTable.cs`, `RaceContentTables.cs`, `ContentTables/`, `RaceContentCheck.cs`, `RaceDifficultyHold.cs`, `UncountedParts.cs`, `RaceWorld/ContentProbe.cs`, `UncountedPartsWarning.cs`, `scripts/race/build_content_table.py`, `Fixtures/RaceContent/`; edits to R1-08, R1-10 and R1-03's codecs, `RaceInstallCheck.cs`, R2-02's `Patches/RaceLoadGatePatch.cs` and R2-08's hold files |

Hot files that force an order:

- `scripts/arch/modules.toml`: R1-03 (the `RaceCore` registration); R3W-02 and R3E-02 add the
  other two race modules later (task index C). No other R1 task edits it.
- `LoadReconcilePolicy.cs`: R1-05 and R1-16. Independent rows; land in either order and
  rebase.
- `TestCommandVerbs.cs` and `harness/lib/hlib.py`: R1-08 (`RaceCommand action=status`),
  R1-10 (`RaceSetup action=create`), R1-11 (`action=join`), in that order; then T-12
  (`set-folder`) and T-19 (`sync`, `offline`, `online`) (OV-01, OV-48).
- `ParsekRaceBoot.cs`: R1-04 creates it; R2-01 adds the `RaceSites.Reconcile` call, R2-04
  the scene-ready step.
- `RaceCore/RacePorts.cs`, `RaceManifest.cs`, `RaceSlots.cs`: later tasks of this plan
  (R1-09, R1-10, R1-11) and R3E-01 add members to them with their first callers (A1).
- `UI/RaceSetupDialog.cs`: R1-15, R1-17 and R1-26 add pages to the shell of R1-14; each page is
  its own method, so they can be built at once and rebased.
- `SettingsWindowUI.cs`, `design-gui-inventory.md`, CHANGELOG, todo: shared with every other
  UI change in the repository; rebase at merge.
- R1-08's and R1-10's codecs and writers, `RaceInstallCheck.cs`: R1-19 adds the content keys
  and the `content-table-unknown` refusal after R1-10 lands; R4-02 adds the ladder refusal
  to the same check, so the two rebase.
- `Patches/RaceLoadGatePatch.cs` (R2-02) and R2-08's hold: R1-20 adds the content check after
  the Kerbin check; R1-21 holds its nine keys beside R2-08's one, in a file of its own.
- `SaveFormat.cs` and `Fixtures/FormatGolden/checksums.txt`: R1-12 registers both race rows
  and writes the next free folder (expected `v4`); R3E-04 registers nothing and adds the one after
  it (expected `v5`) at `race-exchange = 1`
  (OV-15).

The unblocking path is R1-03 (its draft waits for no spike), then R1-04. Track B and
track E can start on the first day.

What other phases wait for (final ids; R3 per task, task index E.3.5):

| Phase | Waits for | Why |
|-------|-----------|-----|
| R2 (sites) | R2-01: R1-03, R1-04 (and R3W-02 for the RaceWorld rule); R2-02, R2-08: R1-10; R2-12: R1-10, R1-11 | modules; `siteSlot` and `siteTableId` in the link; the one handler `ParsekRaceBoot.OnSceneRequest`, where R2-01 adds the `RaceSites.Reconcile` call (every request, the main menu included) and R2-07 its fallback scene-ready tick, so R2 adds no second addon (OV-51, A4); the modified-Kerbin refusal slot R2-02 fills (OV-31); R2's in-game proof at slots 1 to 3 needs R1-11 |
| R3E (export, exchange) | R3E-01: R1-03, R1-06, R1-07, R1-08, R1-10; R3E-04: R1-03, R1-08, R1-12; R3E-06: R1-04, R1-08; R3E-15: R1-03, R1-10; R3E-16: R1-08, R1-10; R3E-18: R1-08, R1-09 | modules and gates; `RaceFormat.Current` and the one pin class (OV-16); `IRaceFolder`, `RaceFolder`, `RaceTimestamp`, `RaceIds` to extend (OV-22, OV-24; no P7-02; R3E-01 adds the members R1 has no caller for, `List`, `Move`, `Exists`, `Delete` and the short id, A1); R1-10's path-budget constant, which R3E-01 replaces with the computed longest path; `RaceSession`; the `RaceLocal` keys it writes (OV-27); the second golden race folder after R1-12's (OV-15); the child hooks of the race scenario (OV-28); `IRaceSharedFolder` folded into `IRaceTransport` (OV-25); the clash rules re-run after import |
| R3W (rival world) | R3W-02: none of R1 (it registers RaceWorld); R3W-06: R3W-02; R3W-08, R3W-13: R1-08; R3W-09: R1-10; R3W-27: R1-06 | modules; R3W-08 extends R1's `RaceSession` / `RaceRuntime` (OV-26); the SHOW block in `RaceLocal` (OV-27); the shared scanner and the loader allowlist file R3W-27 adds entries to (OV-12, OV-13) |
| R4, R6 (board, window) | R4-01: R1-08, R1-10; R4-02: R1-08, R1-10; R4-07: R1-08; R4-09: R1-04, R1-08, R1-14, R1-18; R4-10: R1-10 | modules; R4-01 extends R1-10's `TryAcceptDateRule` (OV-30); `RaceSession` (R4-07); the CLAUDE.md exception R1-14 owns (OV-42); the Settings section where R4-09 adds Sync now (OV-40); the SHOW setter on R1-08's codec key; facade members added on R1's `RaceRuntime` (OV-39) |
| R5 (looks) | R5-07: R1-03; R5-11: R1-03, R1-08, R1-09 | look assignment; `local.cfg`'s look; `ParsekRaceScenario.OnLoad`, which calls R5-11's load pass (no child of its own; design 7.4, 15.7). The starting crew is dressed at R5-11's first load pass, not in R1-10's before-start step (OV-54), so R5 does not wait for R1-10 or R1-11 |
| T&H | T-10: R1-04; T-12: R1-08; T-13: R1-10, R1-11; T-16: R1-10 | `RaceGate`; T-12 adds `set-folder` to R1-08's `RaceCommand`; RACE-1 drives R1's `RaceSetup` actions and carries the dropped R1-13's assertions (OV-02) |

## 6. Tests and proof

Unit (xUnit, headless, `Source/Parsek.Tests/`):

| Test class | Proves |
|------------|--------|
| `ScenarioNodeLookupTests` | the helper finds what each old copy found, in the same order |
| `RaceLinkCodecTests`, `RaceFormatPinTests` | the mark's shape, refusals, version classes, constants pinned to the C# names and to `SaveFormat` |
| `RaceScenarioChildTests` | unknown children of the race scenario node kept verbatim; a child with a handler loads and saves through it |
| `RaceFreezeTests` | R1-25: no race write during a rewatch or while Parsek is inert |
| `RaceGateTests`, `RaceInertTests` | the decision table, with the mark kept true while Parsek is inert (R1-24); the left transition on any race to non-race change, switched on race A to race B; no mark in a single-player save means no race; R1 code adds nothing to a single-player save |
| `LoadReconcilePolicyTests` | the new row covers every load kind |
| `RaceManifestCodecTests`, `PlayerManifestCodecTests`, `RaceLocalCodecTests`, `RaceManifestWriteTests` | the exchange and local files read and write, invariant, with exact refusal reasons; the four optional `local.cfg` keys |
| `RaceTimestampTests`, `RaceIdsTests` | design 6.5 stamps; ids safe on Windows and Linux alike (the short id and its clash cells land with it in R3E-01) |
| `RaceSlotsTests` | design 7.3 and 7.4 assignment, simultaneous join, fifth folder, names, the `status` seat lines (R1-09); start over (R1-11) |
| `RaceFolderCheckTests`, `RaceCalendarTests`, `RaceInstallCheckTests` | every refusal of design 7.2; `date-unit-not-second` under R4-01's rule; the empty Kerbin slot; the 250-character budget |
| `RaceCreatePlanTests`, `RaceSetupRunTests`, `RaceJoinPlanTests`, `RaceModDiffTests` | the files and save a create or join will write, before any I/O; the joiner's mod differences |
| `TestCommandRaceCommandTests`, `TestCommandRaceSetupTests` | the `status`, `create` and `join` actions parse with T-11 / T-12's argument names; every refusal |
| `RaceSaveListingTests`, `RaceSetupFlowTests`, `RaceSetupDialogTests`, `RaceSetupFormTests`, `RaceJoinFormTests`, `RacePlayerSettingsTests` | the dialog and Settings logic without drawing |
| `SaveFormatTests`, `SaveFormatGoldenGateTests`, `FormatGoldenRaceTests`, `RaceFormatPinTests` (R1-12's cells) | the two rows at 1, pinned to `RaceFormat.LinkCurrent` and `RaceFormat.Current`, and the frozen race folder |
| `GameplayFingerprintTests`, `RaceContentTableTests` | R1-19: a cosmetic key changes nothing, each listed value changes the hash, nothing else does; an added module is named, a missing one is a change; the hashes are recomputed from each dump's listed values (that a table is what its dumps give byte for byte is the script's own test) |
| `RaceContentCheckTests` | R1-20: every difference kind; what is not a difference; Sandbox parts only; `Describe` invariant; `Decide` for the setting on and off |
| `RaceDifficultyHoldTests` | R1-21: the nine keys held, the other thirty-four free |
| `RaceLoadRuleTests` | R1-29: which saves F9 and the Load windows open |
| `UncountedPartsTests`, `UncountedPartsWarningTests` | R1-22: the counted sets, clamps never reported, changed parts, one warning per new name |
| `GrepAuditTests.Race.cs` | the shared `RaceSourceScan`; no store in `RaceCore`, the one no-writer gate (with the save-lifetime writers cell), the one recorder ban: each with anti-vacuity, planted-red and mirror cells; the race log tag list |
| arch suite | the edges whose two ends exist declared (all 71 once `RaceExport` registers); `RaceCore` headless with no leak; the loader-only cell reading `scripts/race-loader-files-allowlist.txt` |

Every class touching `ParsekLog` or a static uses `[Collection("Sequential")]` and captures
the log with the test sink (`RewindLoggingTests` pattern).

`InMemoryRaceFolder` (`Generators/`, R1-08) is the one in-memory `IRaceFolder`; later race
tests reuse it (OV-17). Harness: source-sync cells for `RaceCommand`'s `KnownActions` (R1-08)
and `RaceSetupSourceSyncTests` (R1-10).

In-game (category `RaceMode`, SPACECENTER, hosted only by T-29's RACE-9 (A2, OV-09); until
that lane pins it no committed spec pins it, so `CommittedBatchTallySourceSyncTests` stays
green):

- `MarkSurvivesSaveLoad` (R1-03), gate on and off across scenes (R1-04), `InertKeepsTheMark`
  (R1-24), `FrozenWhileRewatching` (R1-25),
  `ContentProbeMatchesRnD` (R1-20), `ProgressionSettingsHeld` (R1-21). The Start New window (R1-14)
  is driven through the seam by T-43 (RACE-19), since no race category runs at the main menu
  (A2). The one other R1
  in-game test is R1-19's dev tool `RaceDevTests.DumpRaceContent` (category `RaceDev`,
  MAINMENU), run by lane RACE-22-content-dump when a table is made.

Harness lanes (owner's PC): R1 owns none but R1-19's tool lane RACE-22, R1-14's RACE-21 and R1-29's RACE-28. T-13's RACE-1 (folder `${raceShared}` =
`<instance>/rs/<n>`, T-03) carries the dropped R1-13's assertions (OV-02): create, gate on in
the new save's Space Center, gate cleared at the main menu, a single-player fixture reads no
race mark (`reason=no-mark`), reloading the race save keeps the race (same `raceId`), and a
late join gets slot 1 and the first free look. One flight tier for R1-16.

Proofs that were manual (2026-11-15 audit, test-and-harness section 6): the Start New window, the
Create and Join pages and the Settings section are driven through the seam by T-43
(RACE-19); the content warning and refusal by SITES-2, T-41 (RACE-15) and T-42 (RACE-17); the
launch warning by T-41; the greyed settings by R1-21's cell on RACE-9; the content dump's
probe by `ContentProbeMatchesRnD` on RACE-9. What stays with the owner is on the one owner
list (test-and-harness section 1): keyboard navigation and the feel of the pages.

What needs the owner's PC: R1-03, R1-04 (in-game tests), R1-10, R1-11, R1-23 (through
RACE-1), R1-14 to R1-22 (through RACE-9, RACE-15, RACE-17, RACE-19 and SITES-2).

## 7. Gates and registrations

- **Architecture map:** a new file's module is the folder it is created in
  (`Source/Parsek/<Module>/<Name>.cs`); no `modules.toml` edit places it, and a file in the
  root of `Source/Parsek` reds the arch suite. `LogIO/ScenarioNodeLookup.cs` (R1-02) and
  `Controllers/ParsekRaceScenario.cs`, `ParsekRaceBoot.cs`, `ParsekRaceSetup.cs`,
  `ParsekRaceMenu.cs` need no registration for placement. The race modules register with
  their first files (the R1-01 heading): `RaceCore` here in R1-03 (rule, model layer,
  `[headless.modules]`, 29 edges); `RaceWorld` in R3W-02 (rule, features layer,
  `[size].runtimeCoupled`, 21 edges); `RaceExport` in R3E-02 (rule, features layer, 20
  edges); RaceCore -> RaceWorld comes with the second of R1-03 and R3W-02 (71 in all). Atlas
  summaries with each. Knot canary and layer pins: re-pin in the change that moves them, with the
  reason in the PR (none expected: race modules sit above the knot and are named only from
  entry and UI).
- **Headless pins:** `RaceCore` should carry no leak; every live read is in `RaceWorld` or
  Controllers. `headless_pins.toml` re-pinned when `RaceCore` first has files (R1-03).
- **Uncalled-method ratchet (A1):** no task adds a production member without a production
  or tooling caller in the same pull request: R1-02 (the replaced copies), R1-03 (stock
  calls `OnLoad` / `OnSave`), R1-04 (the boot addon's `OnSceneRequest`), R1-08 (the session
  and `RaceCommand action=status`), R1-09 (`status`'s seat lines), R1-10 and R1-11
  (`RaceSetup action=create`, `action=join`), R1-14 to R1-18 (the dialog and Settings), R1-19
(the install check and Create), R1-20 (Create, Join and the load prefix), R1-21 (R2-08's
holds), R1-22 (its two handlers on `ParsekRaceBoot`). A
  member another task first calls lands there as an edit to this plan's file: writers,
  `RaceLinkCodec.Write`, `RaceTimestamp.Format`, id generation and `IRaceFolder.SafeWrite`
  with R1-10; `StartOverSeat` and `RaceModDiff` with R1-11; each `IRaceSetupHost` member
  with its page; the short id and `IRaceFolder.List` / `Move` / `Exists` / `Delete` with
  R3E-01; the typed `SHOW` reader and setter and every `RaceRuntime` facade member with their
  first callers in R3 to R6 (OV-39). R1 adds no empty hook: R2-01 adds the
  `RaceSites.Reconcile` call and R2-07 the scene-ready tick to `ParsekRaceBoot`. R1-25's predicate
  has its in-game cell as first caller.
- **Cross-type static writes:** `RaceGate` and `RaceSession` write their statics only
  through their own methods; `RaceRuntime.Current` forwards and has no static (OV-26).
- **Static lifetimes:** `RaceGate` decision `process`; `RaceSession.Current` `scene`;
  `ParsekRaceScenario` keeps instance state only, so the Cold roots do not change (design
  15.14).
- **Grep audits:** the race gates on one shared scanner (R1-06): no store in `RaceCore`,
  the one no-writer gate, the one recorder ban, the race log tag list; the loader rule is
  the arch cell reading `scripts/race-loader-files-allowlist.txt`; the file-delete gate
  unchanged (Create refuses an existing folder); the background-thread gate unchanged (no
  worker in R1).
- **Save format:** `race-link` and `race-exchange` rows, both at 1, with one golden race folder
  (R1-12, expected `v4`); R3E-04 adds the next without a bump (OV-15); `local.cfg` is a machine
  file with no row (like `settings.cfg`), additive keys only.
- **Load policy:** `LoadStateCategory.RaceLink` (R1-05); each child of the race scenario
  node gets its own row in the task that adds it (R3E-15; OV-28);
  `KnownLoadInitiators` follows R1-16; R1-26 adds no `LoadGame(` call.
- **Seam:** `RaceCommand action=status` (R1-08), `RaceSetup action=create` (R1-10) and
  `action=join` (R1-11) in `TestCommandVerbs.ImplementedVerbs`, the hlib tables, their
  source-sync cells and `design-autotest-command-seam.md`; T-12 and T-19 add the other
  `RaceCommand` actions.
- **GUI:** `design-gui-inventory.md` (Start New window, dialog, Settings section); no
  `ParsekUiScaleTests` host (stock popups); no `UiSurface` key; tooltip budget for the Settings hover;
  `GuiCensusSeamVerbTests` vocabularies unchanged (no new Parsek window unless a fallback
  is used, then P11-01).
- **Docs:** `.claude/CLAUDE.md` + `AGENTS.md` (R1-14: the UI exceptions; R1-07: the
  collect-logs line); todo entries per task, and a CHANGELOG entry under the branch's
  `1.1.0` heading for R1-14, R1-15, R1-17 and R1-18 (question 1, owner, 2026-11-15: the
  choice is never hidden); FormatGolden README (R1-12); arch README (R1-03, R1-06).

## 8. Risks

- **The mark is not on disk when the Space Center reads it.** Seen as a missing `Gate: race
  save` line in RACE-1 (T-13). Answer: the before-start step saves `persistent.sfs` after
  adding the proto (R1-10).
- **Stock drops the `None` scenario's proto or never instantiates it.** Not so by the decompile
  (section 3.8); seen in R1-03's in-game test if it were. Answer: another creation option, or
  registering for the race saves' modes with an `OnLoad` that does nothing without a node.
- **A stale gate for one scene on some load path.** Known from the decompile (section 3.8): R1-04
  reads the game being entered and decides again after the load. Seen in its in-game tests.
- **The Start New window does not open, or another mod owns the button.** Seen by T-43 and by
  hand. Answer: any failure calls stock's own callback, so a single-player game can always be
  started.
- **A writer that ignores the freeze.** Seen in R1-25's source gate.
- **Freeze on a cloud placeholder or offline share during Check or Join.** Seen by S8's
  numbers. Answer: the port of section 9 item 9, which stays on the main thread; a button may
  wait for its folder.
- **A single-player regression from A7.** Seen in the existing suites of the replaced
  methods and in every harness lane. Answer: R1-02 keeps each caller's search order and log
  text.
- **The uncalled bound rises.** Seen in CI's `test_ilanalysis`. Answer: the task order in
  section 7.
- **Path budget too tight for long user paths.** Seen as a refusal at Check. Answer: the
  refusal names the longest path and its length.

## 9. Corrections and gaps

1. **Seven copies.** The inventory (line 142) and design A7 say seven copies of "find the
   scenario node". Measured: six over a proto list and three over a GAME node in production,
   plus `CareerSaveParser` in tooling (section 3.3). The plan replaces nine and keeps the
   tooling copy.
2. **"File collector".** `ParsekFileCollector` never copies `Parsek/Race/`
   (`ParsekFileCollector.cs:203, 235, 236`). The sweeps that do are `collect-logs.py`, the
   test-batch reconcile, and the in-game runner's batch snapshot and restore
   (`InGameTestRunner.cs:1965-1995`, `:2579`), which A7 does not name. R1-07 covers all three.
3. **Before-start step.** The design does not say when the mark is written for a new save.
   `SpaceCenterMain` re-reads `persistent.sfs` (`ParsekTestCommandAddon.cs:2384-2430`), so the
   proto must be added and the save written before `Game.Start`. P10's core must offer that
   step; the plan assumes it does. Settled: the overlaps audit found that P10-01's three
   steps leave room for it, and it stays for other uses now that the starting crew is
   dressed at R5-11's first load pass (OV-54).
4. **The mark has no version.** Design 6.1 gives `RaceLink` no version key and 15.7 registers
   only `raceFormat`. The plan adds `raceLinkFormat` and a `race-link` row. Settled: the
   constants are `RaceFormat.LinkCurrent` and `RaceFormat.Current` (OV-16).
5. **Golden folder for a non-save format.** A new `SaveFormat` row needs a frozen folder
   covering it (`SaveFormatGoldenGateTests.cs:42-70`); the folders are saves. The plan
   writes one golden race save holding the mark and the local files. Settled: R1-12 registers
   both rows and writes it (expected `v4`); R3E-04 adds the next (expected `v5`) without a bump
   (OV-15, supervisor decision).
6. **`RaceLocal` is short.** Continue shows "last sync" and Settings rebuilds the shared files
   "from its local copies" (7.2), but `RaceLocal` has no last-sync key and no local copy of
   `race.cfg` or the own `player.cfg` is listed. The plan adds `lastSyncRealTime` (written by
   R3), `Race/race.cfg` and `Race/own/player.cfg`. Settled: R1-08's codec carries
   `lastSyncRealTime`, `lastStandingDigest`, `firstImportDone` and `SHOW` as optional keys;
   R3E-17, R3E-04, R1-11 / R3E-18 and R4-10 write them (OV-27).
7. **Calendar.** 7.2's Create list has no calendar, yet the manifest carries one (6.6). The
   plan takes the creator's stock setting. Settled: question 3, answered (owner,
   2026-11-15).
8. **Who creates a save.** 15.4 has UI call the `RaceWorld` facade for create and join.
   Creating a save needs P10's core and `GamePersistence`, which are entry-layer work; a
   `RaceWorld` (features) call into Controllers is a backward edge. The plan puts the setup
   in `ParsekRaceSetup` (Controllers) behind an interface declared in UI. Settled: R1's
   reading (design-corrections DC-102).
9. **Setup touches the shared folder from a button.** 15.9 says the game never touches the
   shared folder from a Unity callback, but Check, Create, Join and the Settings folder
   change must, and R1 has no copy worker. The plan uses a port with 15.9's main-thread
   fallback adapter. Settled by R3E-16 as built: `IRaceSharedFolder`, its adapter and
   `RaceFolderCheck` stay as they are; `IRaceTransport` serves the running game.
10. **UI-scale hosts.** 15.14 says the main menu window and the dialog need their own UI-scale
    host. Built from stock uGUI (`PopupDialog`) they follow the stock scale
    and need none; there is no IMGUI fallback.
11. **Local race directory path.** P7 adds a save-root accessor on `RecordingPaths` for the
    local directory, but 15.4 limits `Recording` names inside `RaceWorld` to loader files.
    The plan computes the path in `RaceWorld` from `KSPUtil.ApplicationRootPath` and
    `HighLogic.SaveFolder`. Settled: R1's reading; R3E-01 uses R1-08's `RaceFolder` and not
    P7-02 (OV-23, supervisor order fixes).
12. **Continue needs a load route.** 15.14 says Continue is a load through a declared
    initiator, but the only production-quality load-and-start sequence is in the seam. The
    plan lifts it beside P10's core (R1-16) rather than writing a second copy. Settled
    2026-12-22: Continue uses the main menu's own Resume Saved code (R1-26), so both ways in are
    one; R1-16's lifted route serves the seam.
13. **"Recording types only in the loader" is not a grep.** A grep cannot know which module
    a type belongs to; the plan makes it an arch-suite cell over the text scan's map.
    Settled: R1-06's arch cell owns the rule and reads the allowlist file
    `scripts/race-loader-files-allowlist.txt`; T-09 and R3W-27's second script are dropped
    (OV-12).
14. **`RaceWorld` is runtime-coupled** (15.2) but 15.14 does not list `[size].runtimeCoupled`;
    R3W-02 adds it when it registers `RaceWorld`.
15. **The gate and inert modes.** The design does not say how the race gate composes with
    `ParsekGameModeGate`, which sits in `Patches` and cannot be named from `RaceCore` or
    `RaceWorld`. The host in Controllers passes the inert flag in. Settled 2026-12-22 (R1-24): an
    inert Parsek means no race activity; the sites and the race's held rules stay as the mark
    says, and the mark is kept verbatim.
16. **Path budget.** 6.3 fixes the local cache layout but not the shared folder's layout
    under `players/<id>/`. Settled: R1-10 creates the path-length check with a conservative
    constant in an R1 file; R3E-01 (lands later) replaces the constant with the computed
    longest expected path and updates R1-10's call site.
17. **Added by the full review of 2026-12-22** (its F numbers): the panel's three flight settings (F4,
    R1-10), the shared folder written last (F11, R1-10, R1-11), one switch for the launch sites (F13,
    R1-15), a folder without `race.cfg` accepted for its own players (F5, R1-18). From the owner's
    answers of that day: Continue is a page of its own (R1-26) and the installed part sets are
    ticked at first (R1-15).

## 10. Questions for the owner

1. **When does the player see Multiplayer?** After R1 a race save plays as single player:
   no rivals, no board. Options: (a) the menu entry stays hidden behind a developer switch
   until R3's rivals and R4's board land; (b) it is visible from R1. Recommendation: (a), so
   no player creates a race that shows nothing yet.
   Answered (owner, 2026-11-15): (b). The entry is always visible on the `multiplayer`
   branch, which no player sees before the final merge; the hiding and the later change
   that would show it are dropped. R1-14 adds it with no switch. Since 2026-12-22 it is a choice
   in the window that opens from Start New, not an entry of its own.
2. **If the stock difficulty panel cannot be opened from the Multiplayer dialog** (S6),
   what does the creator get? Options: (a) the four stock presets (Easy, Normal, Moderate,
   Hard) only, with custom settings later; (b) wait for a custom panel before Create ships.
   Recommendation: (a); the manifest stores the full settings either way.
   Answered (owner, 2026-11-15): the creator gets the full stock difficulty panel, and the
   four stock presets are the fallback if S6 shows the panel cannot be opened. S6 (2026-12-22): it
   opens and every value comes back, so the panel ships.
3. **Who chooses the length of a race day?** Options: (a) the creator's own stock calendar
   setting (Kerbin or Earth time) is used and shown in the dialog; (b) the dialog has a
   Kerbin day / Earth day choice. Recommendation: (a); it is one less field and the
   creator already chose it in stock settings.
   Answered (owner, 2026-11-15): (a), the creator's own game setting, shown in the setup
   window; no field.
4. **Two friends join at the same moment and both get the same space center.** Options: (a) the one
   who joined second moves to the next free space center, but only if they have not launched
   anything yet; (b) both keep the shared one. Recommendation: (a); four players then have four
   places, and nobody's flown history moves. Answered (owner, 2026-12-22): (a), the later one moves
   before the first launch (R1-27).
5. **Where does a player reopen a saved multiplayer game?** Answered (owner, 2026-12-22): from stock's
   Resume Saved and also from Start New, Multiplayer (R1-26).
6. **Which part sets are ticked when a game is created?** Answered (owner, 2026-12-22): the ones the
   creator has installed (R1-15). Replaced (owner, 2026-12-30): none is ticked, every part counts.
7. **May players in one multiplayer game mix ReStock and stock?** Answered (owner, 2026-12-22, card
   "Both versions count"): yes. ReStock's and ReStock+'s versions of stock parts score like stock's
   own, and small differences such as side-mounted engines and moved attach points are accepted (Q-27,
   R1-19).
8. **May a player load a save from before a merged flight?** Options: (a) never; (b) only when the creator allowed
   it at Create; (c) always, as in single player. Answered (owner, 2026-12-24): (a), "only if it's done from
   the current unmerged session"; no option (R1-29, design 7.16).
