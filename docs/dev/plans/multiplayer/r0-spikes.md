# R0 spikes - implementation plan

Status line: IN PROGRESS (2026-11-14; reviewed 2026-12-22 against the merged main). **S4a, S4b, S5
and S6 flew on 2026-12-22: the space center can move, at a scene change, and the Start New window
works. S9 flew on 2026-12-23: every debug tool it could press is seen.** Their answers are in "As flown"
under each spike. S0 is done with them. S10a's half over the committed saves is done. S1b, S2, S3, S7 and S11
flew by 2026-12-23 (S7's report is not merged yet); left are the rest of S10a, S10b, S12, the close-out S13, and
S8 last. Design sections covered: 12 (feasibility table and
"still to prove"), 15.11 (S8 to S10), 7.3 (sites), 7.4 (looks), 7.7 (flag replica, launch areas), 7.12
(observable debug actions), 15.9 (file access on sync clients), 15.5 (flattened relative stretches),
15.13 (costs). Phase R0.

## 1. Goal and scope

R0 turns every "still to prove" cell of design section 12 and every spike of 15.11 into a
measured answer before feature code starts, except S8, which runs last (section 5, "S8 runs
last"). A spike is throwaway code run on the owner's
Windows PC inside KSP, or a plain script, that answers one question with numbers. Its
product is a spike report in `docs/dev/research/`, not code.

Built in R0:

- one never-merged spike branch `spike/mp-r0` that holds every spike's code (task S0);
- one dedicated spike KSP instance and one copy of it without the DLCs, so the dev install
  and the harness instances stay untouched (S0);
- one small tooling pull request that does merge: a high-resolution mode for the committed
  terrain scan tool, because its numbers become the site table (S1b);
- one spike report per spike (docs-only pull requests), and a close-out that writes the
  results back into the design (S13).

Explicitly not built: no feature code, no prerefactor, no change to production code on
`multiplayer` or on main (the spike branch is never merged and never opened as a pull
request), no harness lane on `multiplayer`, no co-op feature, no release, version bump or tag.
Every pull request of R0 (the S1b tooling and the reports) targets `multiplayer`, like every
other task of this plan (README rule 10); none targets main.

The spikes and what waits on them:

| Spike | Question it settles | Design decision it settles | Waiting downstream |
|-------|---------------------|----------------------------|--------------------|
| S1b | Exact centre of sites 1 to 3 with the whole KSC footprint dry | 7.3 site table rows | R2-12 (the lane pins the final numbers); soft: R2-01, which starts on the provisional sites S4b measured dry |
| S2 | Does KSC science (buildings, pad, runway, KSC area) work at a moved site; does a copy give none | 7.3 science parity, biome override yes or no | R2-09, R2-10, R2-15 |
| S3 | The four looks, the colors, replacement sets, a DLC suit on a no-DLC game, a suit on a ghost kerbal | 7.4 look table and colors; A4 shape | R5-08, R5-10, R5-11, R5-12; soft: R5-02 (A4), R5-04, R5-07, R5-09; R4-10 (colors) |
| S4 (done 2026-12-22) | Can the working KSC move (launch, recovery, Space Center, camera) and when | 7.3 moving checklist, the reconcile hook: YES, at the scene request only | nothing any more; it fed R2-01 to R2-04, R2-08, R2-11, R2-15, R1-20 |
| S5 (done 2026-12-22) | Can stripped KSC copies stand as inert scenery, at what cost; same heights in two processes | 7.3 scenery, 15.13 scenery row: YES, full copies, no measurable cost | nothing any more; it fed R2-02, R2-03, R2-06, R2-07, R2-15 |
| S6 (done 2026-12-22) | (Does an unknown scenario node survive: yes, by decompile, 3.3); the Start New window in place of stock's new game dialog; create a save from code; where the loaded tech tree and the part values are readable | 6.2 race mark, 7.2 menu and setup, 7.2 race content table: YES on every step; ReStock changes more than looks (Q-27, answered: both versions count) | nothing any more; it fed R1-14, R1-15, R1-17, R1-19, R1-20, R1-26 and R4-09 |
| S7 | Flag replica cloned from the stock `flag` part, with the stock plaque dialog and supplied text; click range | 7.7 readable rival flags | R3W-24, R3W-25 |
| S8 (runs last) | What a sync client costs a file open; is a copy worker thread needed | 15.9 worker thread (owner yes or no) | R6-10, R3E-23 (both run last too); R3E-16 and T-02 proceed without it |
| S9 (done 2026-12-23) | Which debug actions a mod can observe, with no false positives, including milestones completed outside a flight | 7.12 tool list and disclosure: YES for all it could press; the comet tools are not measured | nothing any more; it fed R3E-09 and R6-01 |
| S10 | How many relative stretches have a usable body-fixed copy; how far a flattened stretch drifts | 15.5 flatten rule | soft: R3W-04 (built without it) |
| S11 (new) | What one ghost costs per frame at race scale | 15.13 per-frame budget | the cap of R3W-14 (A5 budget) |
| S12 (new, optional) | Do SHA-256 and the signing classes work and how fast inside KSP's Mono | 12 last row, 7.15 signed standings | R7 only |

S11 and S12 are added because the design names their risk without a spike: 15.13 says the
costs are "to be measured in the spikes" but only S5 measures one, and the last row of
section 12 asks to "prove the runtime's signing classes work inside KSP" with no spike id.

## 2. Starts after

- Version 1.0.2 is released and the owner says go (brief; design 14).
- Nothing from another slice. No prerefactor (P1 to P12) or addition (A1 to A7) is needed
  first: every spike runs on `multiplayer` as it stands at the cut (equal to main at the go
  commit, README rule 10) plus throwaway code.
- Inside R0: S0 first (spike branch and instances; done). S4a, S4b, S5 and S6 are done, so S1b's
  scoring, S2 and S7's last step can run. S10a before S10b. S13 closes the day
  plan. S8a and S8b are not in the day plan: they run last, after the race works end to end
  on a plain shared folder (section 5, "S8 runs last"), S8a before S8b.

Tasks in other slices that depend on this one (final ids, `task-index.md` section A):

- S1b: R2-12, whose lane pins the final site numbers; soft for R2-01.
- S4a, S4b, S5, S6: done 2026-12-22; nothing waits on them. What S6 decided is in R1-14, R1-15,
  R1-17, R1-19, R1-20, R1-26 and R4-09.
- S2: R2-09, R2-10, R2-15.
- S3: R5-08, R5-10, R5-11, R5-12, R4-10; soft: R5-02, R5-04, R5-07, R5-09.
- S7: R3W-24, R3W-25.
- S8a, S8b: R3E-23, R6-10, which run last with them. R3E-16 and T-02 were soft on S8; they
  now proceed without it (main-thread form, the design's default poll numbers, the fake
  store's own cases).
- S9: done 2026-12-23; nothing waits on it. What it decided is in R3E-09 and R6-01.
- S10a, S10b: soft for R3W-04, which is built (2026-12-22).
- S11: R3W-14 (the cap of the A5 budget).
- S12: R7 only (no plan yet).

## 3. What the code looks like today

### 3.1 Hosting: what already exists to run a spike cheaply

- In-game tests are discovered by reflection over Parsek's own assembly only
  (`Source/Parsek/InGameTests/InGameTestRunner.cs:320`, `Assembly.GetExecutingAssembly()`),
  so a spike test must live in Parsek's source on the spike branch. The attribute takes
  `Category`, `Scene` and `AllowBatchExecution`
  (`Source/Parsek/InGameTests/InGameTestAttribute.cs:13`, `:18`, `:38`).
- The command seam is armed by `PARSEK_TEST_COMMANDS=1`, read once in Awake
  (`Source/Parsek/TestCommands/ParsekTestCommandAddon.cs:39`, `:55`). Verbs a spike can
  reuse: `RunTests` (`Source/Parsek/TestCommands/TestCommandVerbs.cs:64`, dispatched at
  `ParsekTestCommandAddon.cs:1799`, any scene per `TestCommandDispatcher.cs:518`),
  `LoadGame` (`TestCommandVerbs.cs:65`), `PlantFlag` (`:75`), `CaptureScreenshot` (`:207`),
  `GoToEditor` (`:247`), `LaunchFromEditor` (`:248`), `DriveVessel` (`:352`),
  `LaunchSiteProbe` (`:396`), `NewGame` (`:405`). So a spike drives its actions as an
  in-game test of category `SpikeSx` run through `RunTests`; no new verb is needed (a new
  verb would also red the hlib vocabulary sync tests).
- `NewGame` already creates and starts a save from code:
  `Source/Parsek/TestCommands/ParsekTestCommandAddon.NewGame.cs:254-304` calls
  `GamePersistence.CreateNewGame(p.Save, stockMode, parameters, p.FlagUrl,
  GameScenes.SPACECENTER, EditorFacility.None)`, fires `GameEvents.onGameNewStart` and
  calls `HighLogic.CurrentGame.Start()`. A seam lane using it: `harness/scenarios/
  CS-0-new-career-game.toml` (steps `LoadGame`, `SetSetting`, `NewGame`, `SaveGame`,
  `FlushAndQuit`; tier operator).
- Harmony: `ParsekHarmony` applies every type in the assembly that carries `[HarmonyPatch]`
  (`Source/Parsek/Controllers/ParsekHarmony.cs:51-57`). A spike patch must therefore NOT carry the
  attribute; it is applied by hand from a separate Harmony id only when its spike is armed,
  or it would run in every session of the spike DLL.
- The terrain scan tool `harness/tools/kerbin_equator_scan.py` (kRPC `surface_height`,
  `biome_at`; arguments at `:393-402`: `--coarse-step 0.1`, `--fine-step 0.025`,
  `--search-deg 30`, `--shortlist 4`, `--selftest`) writes to `<umbrella>/logs/terrain/
  <date>/` (`:385`), documented at `harness/README.md:3087`. It is not a lane and has no
  test file; its only self-check is `--selftest` (`:343`). It defines the KSC centre as the
  midpoint of pad and runway, not the KSC `PQSCity` origin.
- The survey's fine grids exist only for the tool's shortlist: `fine_opposite_1` spans lon
  106.575 to 108.025, `quarter_east_3` 18.075 to 19.525, and none lies near -162.3; the fine
  step 0.025 deg is about 262 m (`docs/dev/research/kerbin-equator-survey-2026-11-14/`).
  The survey's 11 latitude rows run -0.5737 to 0.4263; none is the KSC row -0.074 exactly.
- Harness instances: profiles `stock-minimal`, `stock-tree`, `modded-compat`
  (`harness/provision/profiles/`). `stock-minimal` copies KSPCommunityFixes, CommunityTechTree
  and ProbesBeforeCrew from the dev install, adds kRPC, TestingTools, MechJeb2 and Parsek
  (`stock-minimal.toml:14-29`) and pins low graphics (`:34-40`). `Squad` and `SquadExpansion`
  are junctioned to the dev install at CLONE (`harness/provision/provlib.py:47-48`), so a
  provisioned instance has the DLCs exactly when the dev install has them. kRPC's default
  ports are 50000 / 50001. Before every launch `run.py` stamps the instance's kRPC
  `settings.cfg` with its install slot's own pair (stock-minimal 50000, stock-tree 50020,
  modded-compat 50040, `+2` per extra copy; `harness/README.md`, "Install slots"), but a
  spike instance launched by hand keeps whatever its `settings.cfg` holds, so two of them on
  default settings cannot run kRPC at once.
- Output rule (`.claude/CLAUDE.md` hard rules): nothing is written into the repo tree or
  the umbrella root; captures go under `<umbrella>/logs/<kind>/`. Curated results go to
  `docs/dev/research/` through a docs pull request (the survey folder is the precedent).

### 3.2 Parsek readers each spike must check

- KSC constants: `SpawnCollisionDetector.cs:216` `KscPadLatitude = -0.0972`, `:219`
  `KscPadLongitude = -74.5575`, `:222` `KscRunwayLatitude = -0.0502`, `:225`
  `KscRunwayLongitude = -74.7300`, `:232` `DefaultKscExclusionRadiusMeters = 50.0`.
- Alternate sites: `LaunchSiteExclusionZones.cs:133` declares `cachedRuntimeCircles`, read at
  `:240`, set at `:275`, cleared only by a test hook at `:359`; the cache survives a move.
- Cheat observation already in place: `Patches/CheatTeleportPatch.cs:16` postfixes
  `FlightGlobals.PostOrbitSet`; `GravityHackDetector.cs:81` reads `HackGravity` widgets via
  `Resources.FindObjectsOfTypeAll<HackGravity>()` (`Patches/HackGravityPatch.cs:14`);
  `GameStateRecorder.cs:1333` `IsCheatCurrencyReason` keys on `TransactionReasons.Cheating`.
- Ghost visuals: `GhostVisualBuilder.PartInfoBuilders.cs:766` copies
  `smr.sharedMaterials` from the prefab (a suit swap must not edit a shared material);
  `GhostPlaybackEngine.GhostVisuals.cs:166` `CreateGhostSphere` is the fallback when a part
  cannot be built; `GhostVisualBuilder.cs:1803` `SpawnFlagVessel(FlagEvent)`.
- Flattening: `GhostPlaybackEngine.SectionPositioning.cs:103`
  `TryPositionRelativeSectionAtPlaybackUT`, `:118` `bool parentAnchored =
  IsParentAnchoredBodyFixedPrimaryCandidate(traj);` is the one switch that sends a relative
  section to its body-fixed copy; `ParsekFlightGhostPositioner.BodyFixedPrimary.cs:24`
  `TryPositionFromBodyFixedPrimary`. The body-fixed copy is written only when the caller
  passes one: `FlightRecorder.PointCommit.cs:236-243`; `TrackSection.cs:59`
  `bodyFixedFrames`; `TrajectoryTextSidecarCodec.cs:676` treats a relative section with
  `frames` but no `bodyFixedFrames` as an incomplete substitution.
- A manual xUnit pattern that reads a save from an env var and skips when unset:
  `Source/Parsek.Tests/Analyzer/OfflineAnalyzerTests.cs:252`
  `Manual_AnalyzeEnvSave_WritesReports`.
- Sidecar hashing today: `SidecarVersions.cs:28` `HexLength = 16`, `:36` SHA1.
- The background-thread gate's allowlist is empty (`scripts/background-threads-audit-
  allowlist.txt`, comments only), so S8b's worker thread can exist only on the spike branch.

### 3.3 Stock facts checked without the game

Read from `ikdasm` of `/home/user/ksp-refs/KSP_x64_Data/Managed/Assembly-CSharp.dll`
(KSP 1.12.5). Signatures and field names are reliable; bodies are noisy. Each line names
what the spike still proves in game.

- `SpaceCenter`: private `latitude`, `longitude`, `srfNVector`; public `AreaRadius`, `cb`,
  `spaceCenterAreaTrigger`; public `Start()` computes `cb.GetLatitudeAndLongitude(
  transform.position, false)` and `GetRelSurfaceNVector` once. Calling `Start()` again after
  a move is the refresh (S4b proves it is enough).
- `PQSMod_MapDecalTangent`: public `radius`, `position`, `angle`, `heightMap`, `absolute`,
  `absoluteOffset`, `smoothHeight`, `removeScatter`; `OnSetup`. `PQSCity`: public `lat`,
  `lon`, `alt`, `repositionRadial`, `repositionRadiusOffset`, `reorientFinalAngle`,
  `reorientToSphere`, `launchSite`, `spaceCenterFacility`, `lod`; `OnSetup`,
  `Orientate(bool)`, `ResetCelestialBody`.
- `SpaceCenterCamera2`: public `pqsName`, `initialPositionTransformName`, `altitudeInitial`,
  public `ResetCamera()`.
- Launch sites: `LaunchSite` public constructor; `PSystemSetup.AddLaunchSite(LaunchSite)`,
  `RemoveLaunchSite`, `GetLaunchSite`, `IsFacilityOrLaunchSite`, `StockLaunchSites`,
  `SpaceCenterFacilities`. There are TWO spawn-point classes, `LaunchSite.SpawnPoint` and
  `PSystemSetup.SpaceCenterFacility.SpawnPoint`, each with `latitude`, `longitude`,
  `altitude`, `latlonaltSet` and a public `SetSpawnPointLatLonAlt()`. `LaunchSite` has
  `requiresPOIVisit` / `poiName`; `GameParameters.DifficultyParams.AllowOtherLaunchSites`.
- Mini-biomes: `CelestialBody.MiniBiomes`; `ResearchAndDevelopment.minibiomesbyUnityTag`
  (private static); `Vessel.SetLandedAt(string, GameObject, ...)` tests the collider tag
  against "Untagged" and `PSystemSetup.IsFacilityOrLaunchSite`. The biome map read is
  `CBAttributeMapSO.GetAtt(lat, lon)` (virtual), called by `ScienceUtil.GetExperimentBiome`
  (which multiplies degrees by 0.0174533, so `GetAtt` takes radians),
  `ScienceUtil.GetExperimentBiomeLocalized`, `ResourceUtilities.GetBiome`,
  `Contracts...ReachBiome.checkVesselWithinBiome`, `KerbNetModeBiome` and one vessel
  tracking coroutine. A biome override patched at `GetAtt` covers all six.
- Suits: `ProtoCrewMember.KerbalSuit` Default = 0, Vintage = 1, Future = 2, Slim = 3;
  private `_suit`, `suitTexturePath`, `comboId`; `SuitCombo` (suit type, gender, textures,
  sprite, primary color), `SuitCombos` (`ExtraCombos`, `GetCombo`), config node
  `SUITCOMBOS`. EVA part names: `kerbalEVA`, `kerbalEVAfemale`, `kerbalEVAVintage`,
  `kerbalEVAfemaleVintage`, `kerbalEVAFuture`, `kerbalEVAfemaleFuture`, `kerbalEVASlimSuit`,
  `kerbalEVASlimSuitFemale`. Which GameData folder holds the slim parts is not in the DLL.
- `MainMenu`: public `TextProButton3D` fields (`newGameBtn`, `continueBtn`, `trainingBtn`,
  `scenariosBtn`, ...), private lists `stageOneBtn` / `stageTwoBtn`; `TextProButton3D` has
  public `onTap` / `onPressed`, `SetEnable`, `Lock`.
- `ProtoScenarioModule(ConfigNode)` keeps `moduleValues` and `Save` writes them back;
  `ScenarioRunner.AddModule` logs "Cannot find a Module of typename" when the type is
  missing. The node survives (answered from the decompile, 2026-12-22): `Game(ConfigNode)` puts
  every `SCENARIO` child in the list (the one exception is `DeployedScience` without Breaking
  Ground); `ScenarioRunner.GetUpdatedProtoModules` refreshes only an entry with a live module;
  `Game.Save` writes every entry with no filter; and the create option is read only where stock
  ADDS or REMOVES a module (`GamePersistence.UpdateScenarioModules`, `CreateNewGame`), where
  `None` is 0 and does neither. It also survives with the assembly absent. Two traps for the
  writer: `OnLoad` must copy the node before anything can throw, and a proto needs its `name` and
  `scene` keys, which `Game.AddProtoScenarioModule(Type, params GameScenes[])` writes. Not covered
  by the reading: KSP's save upgrade pipeline and KSPCommunityFixes' save patches; R1-03's in-game
  cell `RaceModeTests.MarkSurvivesSaveLoad` is the live proof.
- `FlagSite`: `PlaqueText`, `ReadPlaque()`, `TakeDown`, `PickUp`;
  `KSP.UI.Screens.Flight.Dialogs.FlagPlaqueDialog.Spawn(string siteName, string plaqueText,
  Callback onDismiss)` is public static, so the stock dialog takes supplied text directly.
- `CheatOptions` public static bools: `PauseOnVesselUnpack`, `UnbreakableJoints`,
  `NoCrashDamage`, `IgnoreMaxTemperature`, `InfinitePropellant`, `InfiniteElectricity`,
  `BiomesVisible`, `AllowPartClipping`, `NonStrictAttachmentOrientation`,
  `IgnoreAgencyMindsetOnContracts`, `IgnoreEVAConstructionMassLimit`,
  `IgnoreKerbalInventoryLimits`, `MiddleMouseClickSetPosition`. No gravity field: gravity
  is the `HackGravity` widget's own state.
- Debug cheat widgets (namespace of `HackGravity`): `AllowPartClipping`,
  `BiomesVisibleInMap`, `CheatsCareer`, `CheatsComets`, `CheatsObjectThrower`,
  `HackGravity`, `IgnoreEVAConstructionMassLimit`, `IgnoreKerbalInventoryLimits`,
  `IgnoreMaxTemperature`, `InfiniteElectricity`, `InfinitePropellant`, `MaxProgression`,
  `MiddleMouseClickSetPosition`, `NoCrashDamage`, `NonStrictPartAttachment`,
  `PauseOnVesselUnpack`, `SetOrbit`, `SetPosition`, `UnbreakableJoints`. No type that fills
  resources was found.
- Entry points behind those widgets: `CheatsCareer` max tech -> `ResearchAndDevelopment.
  CheatTechnology()` (the Mission Builder calls it too, so it is no proof of a cheat, S9);
  science buttons -> `ResearchAndDevelopment.CheatAddScience(float)`;
  max facilities -> `ScenarioUpgradeableFacilities.CheatFacilities()`; max XP ->
  `KerbalRoster.CheatExperience()`; repair -> `ModuleDeployablePart.CheatRepair()`;
  `MaxProgression` -> `ProgressTracking.CheatEarlyProgression()` / `CheatProgression()` ->
  `ProgressNode.CheatComplete()`, which sets the manned / unmanned flags and calls
  `ProgressNode.Complete()`: a milestone completes outside any flight. The console
  (`ConsoleCommands`) adds `funds` / `science` / `reputation` (direct `Set*` calls),
  `rendezvous` (`SetShipOrbitRendezvous`) and `b4d455` (tech, facilities, XP, early
  progression in one command). Every `SetShipOrbit`, `SetShipOrbitRendezvous` and
  `SetVesselPosition` calls `FlightGlobals.PostOrbitSet` once. Other debug screens:
  Physics (`ScreenPhysics` load / save of `PhysicsGlobals`), Difficulty, Kerbal create,
  contract tools, resources (heat).
- Game start (added 2026-11-15 for R2-02's refused load). Every way into a saved game sets
  `HighLogic.CurrentGame` and then calls `Game.Start()`: main menu new game
  (`MainMenu.CreateAndStartGame`, MainMenu.cs:1252-1257), the load dialog behind Resume
  Saved (`OnLoadDialogPipelineFinished`, MainMenu.cs:1478-1501), scenarios
  (`OnScenarioLoadPipelineFinished`, MainMenu.cs:1583-1633), the in-game quickload and its
  load dialog (`QuickSaveLoad.quickLoad`, IL `IL_0191`), and Parsek's own seam `LoadGame` and
  `NewGame` (`ParsekTestCommandAddon.cs`, `game.Start()`). `Game.Start()` is what calls
  `HighLogic.LoadScene` or `FlightDriver.StartAndFocusVessel` (Game.cs:1752-1865), so a
  prefix that returns false there stops the first scene. A scene request made from inside
  `onGameSceneLoadRequested` cannot stop the scene being loaded: `HighLogic.LoadScene` fires
  the event (HighLogic.cs:795) and then calls `SceneManager.LoadScene` itself (:690-705).
  Stock writes `persistent.sfs` from the game it just read BEFORE `Game.Start()` on two ways
  in: the load dialog (`GamePersistence.SaveGame(..., "persistent", ...)`, MainMenu.cs:1497)
  and the quickload (`GamePersistence.SaveGame` at IL `IL_0182`, just before `Game::Start`);
  and on a flight entry `FlightDriver.PostInit` writes it again (FlightDriver.cs:918). Which
  of these rewrites change the file's bytes, and what `HighLogic.CurrentGame` must hold at
  the main menu after a turn-back, is S4a's turn-back step.
- Setup (added 2026-11-15; these answer three VERIFY items of `r1-mode-and-setup.md` 3.8).
  `GamePersistence.UpdateScenarioModules` adds or removes a proto only for a scenario type
  whose attribute carries an `AddToExisting*` or `RemoveFrom*` create option for the game's
  mode (GamePersistence.cs:525-700), so `ScenarioCreationOptions.None` neither adds nor
  removes one. On the main menu ways in above, `HighLogic.CurrentGame` is the game being
  entered when `onGameSceneLoadRequested` fires, because it is set before `Game.Start()`
  and the event fires inside the `LoadScene` that `Game.Start()` calls (HighLogic.cs:690,
  795). `DifficultyOptionsMenu.Create(Game.Modes, GameParameters, bool,
  Callback<GameParameters, bool>)` is public static (IL of `DifficultyOptionsMenu::Create`);
  whether it opens from a mod dialog and hands its values back is S6's step (d).
- `GamePersistence.CreateNewGame(string, Game.Modes, GameParameters, string, GameScenes,
  EditorFacility)` is public static (and is what the `NewGame` verb calls, 3.1).

## 4. Tasks

Common to every spike task below:

- **Code lives** on branch `spike/mp-r0` in worktree `../Parsek-spike-mp-r0`, under
  `Source/Parsek/InGameTests/Spikes/<Sx>/` (C#, module InGameTests by its first folder) or
  `spikes/r0/<Sx>/` (scripts), never merged.
- **Armed** only when the env var `PARSEK_SPIKE` names the spike (S0); unarmed, the spike
  DLL behaves as `multiplayer`.
- **Logs** use the tag `Spike.<Sx>` (`[Parsek][INFO][Spike.S4] ...`); every measurement is
  one log line plus a CSV row.
- **Artifacts**: raw output (KSP.log, CSVs, screenshots, `parsek-test-results.txt`) goes to
  `<umbrella>/logs/spikes/<Sx>/<YYYY-MM-DD>/`; the report and small curated data (CSV and
  PNG, under 2 MB per spike) go to `docs/dev/research/mp-spike-<Sx>-<YYYY-MM-DD>/README.md`
  through a docs-only pull request against `multiplayer` from a fresh worktree off
  `origin/multiplayer` (template in 6.4; README rule 10).
- **Proof** of a spike is its report: the measurements table against the pass numbers
  stated here, the build it ran (spike commit sha and the deployed DLL hash), and the
  verdict PASS / FAIL / PARTIAL. A spike changes no test on `multiplayer`.
- **Registers** for every spike: its report folder; nothing in CHANGELOG, todo, CLAUDE.md
  or the GUI inventory (no player-visible change). S13 writes the results into the design.

### S0 Spike branch and spike instances

- **Change:** worktree `../Parsek-spike-mp-r0`, branch `spike/mp-r0` from
  `origin/multiplayer` at the cut (README rule 10; question Q-02). Add
  `Source/Parsek/InGameTests/Spikes/SpikeArming.cs`: reads `PARSEK_SPIKE` once (a
  comma list, `S4,S5`) in a `[KSPAddon(Startup.Instantly, true)]` `SpikeHost` that calls
  `DontDestroyOnLoad`, logs `[Spike] armed: <list> build=PARSEK-SPIKE-R0`, and owns a
  Harmony instance `com.parsek.spike` that applies a spike's patches by hand
  (`harmony.Patch(...)`) only when that spike is armed (3.1: attribute patches would apply
  always). `SpikeCsv.cs`: writes rows to `<KSP root>/parsek-spike/<Sx>/<name>.csv` with
  invariant culture. Add `harness/provision/profiles/spike-r0.toml` on the branch: a copy of
  `stock-minimal.toml` with `instanceDir = "automation/spike-r0"` and no graphics overrides
  in `[settings]` (frame-cost spikes need the owner's normal graphics). Add
  `harness/provision/profiles/spike-r0-content.toml` too: a copy of `stock-tree.toml` (the
  profile without CommunityTechTree and ProbesBeforeCrew, so the stock tech tree loads) with
  `instanceDir = "automation/spike-r0-content"`, for S6 step (f) only. Add
  `spikes/r0/README.md` naming each spike's entry point and env var.
- **Instances** (the owner runs these; never provisioned autonomously):
  `python provision/provision.py --profile spike-r0 --parsek-dll <spike bin/Debug DLL>`
  from the spike worktree's `harness/`. Then the no-DLC copy for S3: copy the folder to
  `automation/spike-r0-nodlc/` and remove the `SquadExpansion` junction there with
  `rmdir` (cmd) or `Remove-Item` without `-Recurse` on the link itself. A recursive delete
  would follow the junction and delete the dev install's DLC files. Verify with
  `dir /AL` that `Squad` is still a junction and `SquadExpansion` is gone, and that the dev
  install's `GameData/SquadExpansion` still exists.
- **Procedure:** after each spike build, copy the DLL into the spike instance and verify
  the deployed DLL carries the literal `PARSEK-SPIKE-R0` in UTF-16 and the spike's class
  name in UTF-8 (CLAUDE.md "Verify the deployed DLL"); pin the deployed SHA-256 in the
  spike's raw folder.
- **Proof:** one session with `PARSEK_SPIKE` unset logs no `[Spike` line and loads a career
  save; one with `PARSEK_SPIKE=S0` logs the armed line; the no-DLC copy's KSP.log shows the
  one stock line `No Expansions detected` and no `Expansion <name> detected in path` line.
  KSP logs no per-expansion "not installed" line: `Expansions.ExpansionsLoader` logs that
  one line when `GameData/SquadExpansion` is absent.
- **Size:** S. **Depends on:** go. **PC:** yes (provisioning, about 1 hour).
- **Risk:** medium; a careless delete of the no-DLC junction would destroy the dev
  install's DLC content, so the procedure names the exact command and the check after it.
- **As flown (2026-12-22): done.** The arming host works in the game: seven unattended spike lanes
  ran on it. They flew as harness lanes on leased copies of `stock-tree` and `stock-minimal`, so the
  two spike instances above are not needed any more; a leased copy with its own DLL takes their
  place. Only the copy without the expansions is still to be made, as S3's first step. The code of
  S3, S6, S9, S10a, S11 and S12 waits on `spike/mp-r0`, each with a run sheet
  (`spikes/r0/<Sx>/PC-RUN.md`).

### S1b Finer terrain scan of the three spots

- **Question:** the exact centre (lat, lon) of sites 1 to 3 such that the buildings' footprint
  (a disk of 3 km) lies on dry ground at the KSC row latitude and the KSC orientation, nearest to
  each ideal point (105.36E, 15.36E, 164.64W), and how far the natural ground under the whole
  terrain patch (radius 7.5 km, measured by S4a) deviates from a flat patch. Settles the 7.3 site
  table rows. Waits: R2-12, whose lane pins the final numbers. R2-01 starts without it: S4b stood
  the space center on the three provisional sites, and their 3 x 3 km footprints are dry (lowest
  ground 50.7, 485.4 and 639.2 m) and close to the building level (29.6, 14.5 and 1.7 m off, limit
  50). What S1b still adds is the ground out to 7.5 km and a better centre, if there is one.
- **Change (merges, unlike the rest):** a tooling pull request against `multiplayer`
  (README rule 10) that extends
  `harness/tools/kerbin_equator_scan.py` with `--spot LAT,LON --spot-radius-km R
  --spot-step DEG` (a dense square grid around a point, default step 0.001 deg, about
  10 m) and `--row-lat`, plus pure scoring functions: `footprint_dry(grid, centre, radius)`
  (every sample under the disk above sea level by at least 5 m), `ring_jump(grid, centre,
  r_in, r_out, flat_h)` (height difference between the flattened level and the natural
  ground on the ring R to R + 500 m: max, mean, p95), and `best_on_row`. The scoring works
  offline on saved CSVs (`--rescore <dir>`), so S4a's radius can change without a new
  scan. `--selftest` grows cells for the new functions on a synthetic height field.
  `harness/README.md:3087` section gains the new flags.
- **Procedure:** spike instance at the Space Center with kRPC up, machine lock held by
  the owner (no `run.py` / `provision.py` in flight). Every scan call passes the spike
  profile's ports, `--rpc-port 50140 --stream-port 50141`: the tool defaults to 50000 /
  50001, and the spike profiles use kRPC ports 50140 and 50160, away from the harness
  profiles' ports (50060 and 50080, written here first, belong to `modded-restock` and
  `c1-career` now, and 50100 and 50120 are taken too, `harness/lib/slots.py`). One degree of Kerbin
  is about 10.5 km. (1) Stock KSC grid: `--spot -0.0737,-74.6438 --spot-radius-km 9 --spot-step
  0.002` (about 21 m, about 730,000 samples, about 90 s at the measured 8,000 samples/s; the ring
  metric needs 7.5 km plus 500 m). (2) Each target: a 1-D pass
  along the KSC row latitude at 0.005 deg over +-3.5 deg of longitude around the ideal, then a dense
  square at 0.002 deg, radius 9 km, around the provisional centre and each of the two best row
  candidates. Total under 25 minutes of game time. (3) Offline: score with the measured 7.5 km and
  the stock KSC's own ring jump as the reference.
- **As built (2026-12-23):** the tool got `--rescore <dir>` and the scoring functions, over height bands
  that a scratch in-game test writes in a leased run (`PQS.GetSurfaceHeight` at 0.004 deg, about
  42 m, over +-4.8 deg by 14 km around each ideal place and 14 km around the stock KSC, in a
  single-player save). The edge is read around the patch itself, not around the space center: stock's
  patch is a square of 15 km a side (`PQSMod_MapDecalTangent.OnVertexBuildHeight` tests u and v in 0..1),
  turned, and centred 2.3 km south of the KSC, and each site's copy keeps that offset, so it reaches
  12.2 km south of the KSC's latitude and 7.7 km north (12.9 and 8.3 km with the 500 m ring outside it). The report gives the share of sea in the patch
  and the lowest ground within 4 km, not a distance to the nearest water. No
  kRPC scan flags: a leased run needs no machine lock and reads a whole band in one go. Rule for the
  table: a centre it has now that passes stays, since the spikes and the R2 lanes flew there; else the
  passing centre with the smallest step at the patch's edge.
- **Pass:** for each site a centre on the KSC row with (a) every sample of the 3 km footprint dry,
  (b) ring-jump p95 no worse than 1.5 times the stock KSC's own p95 at the same ring, (c)
  no sea within 1 km of the footprint edge, (d) within 3.5 deg of the ideal. Sea inside the 7.5 km
  patch is reported and does not fail a site: the stock patch reaches the sea too. The report
  gives each row: lat, lon, the decal's flatten height, ring metrics, nearest water.
- **Fail / fallback:** if a site has no centre meeting (b), relax (b) to 2.5 times and
  report the visible terrain step; if none meets (a), the design's site moves further from
  the ideal (raise in the report; the 3.4 deg survey margin suggests this will not happen).
- **Result (2026-12-23, `logs/terrain/2026-12-23-s1b-final/score.txt` on the owner's PC):** stock KSC: step
  p95 251 m at the patch's edge. **Site 1 stays** at 106.7 E, 135 m: it passes (step 305 m, 0.7% sea in the
  patch, lowest ground within 4 km 33 m); 117 of 351 centres pass. **Site 2 stays** at 18.8 E, 520 m, by the
  fallback: no centre passes, nine are dry, 18.70 to 18.86 E, and all have the sea at the patch's edge, so
  the step is the site's whole height (514 to 529 m, 2.1 times stock); the least one has ground 17 m high
  within 4 km where this one has 222 m. **Site 3 moves** from 162.3 W, 676 m (step 785 m) to 166.56 W, 716 m:
  the smallest step of the 186 centres that pass, 157 m, no sea.
- **Artifacts:** `<umbrella>/logs/terrain/<date>/` (the tool's own default); curated CSVs
  and one height-map PNG per site in the report folder.
- **Duration:** half a day of agent work, 1 hour on the PC.
- **Proof:** `--selftest` (no game) in the tooling PR; the report.
- **Registers:** `harness/README.md` section of the tool (same PR). No hlib test file
  exists for the tool; the PR does not add one to a discovery root so CI stays unchanged.
- **Size:** S. **Depends on:** S0 (instance), S4a (decal radius, for scoring only); both done.
  **PC:** yes. **Risk:** low; read-only sampling, re-scorable offline.

### S2 KSC science at a moved site, and none from a copy

- **Question:** do the building mini-biomes, the pad and runway landed-at names and the
  KSC-area biome follow the working KSC when it moves (S4b), what biome a moved site
  reports from the biome map, and does a stripped copy (S5) give none. Settles 7.3 science
  parity and whether a biome override is built. Waits: R2-09, R2-10, R2-15.
- **Change:** `Source/Parsek/InGameTests/Spikes/S2/SpikeS2Science.cs` with in-game tests of category
  `SpikeS2`, `Scene = FLIGHT` or `SPACECENTER`, `AllowBatchExecution = false`:
  `DumpTaggedColliders` (every collider under the KSC transform whose tag is not
  "Untagged": tag, path, world position converted to lat/lon/alt); `SampleBiomeGrid`
  (calls stock `ScienceUtil.GetExperimentBiome(body, lat, lon)` on a 250 m grid +-5 km
  around the stock KSC and around the moved KSC); `ReadLandedAtOnPad` (spawn a probe core
  through `LaunchFromEditor`, read `vessel.landedAt`, `ScienceUtil.GetExperimentBiome` and
  the subject id of a crew report). A prototype override:
  `SpikeS2BiomeOverride` patches `CBAttributeMapSO.GetAtt` by hand (prefix) for Kerbin
  when the point lies within R of the moved centre and returns the attribute at the stock
  KSC plus the same offset; it counts hits per caller (stack frame name, sampled 1 in 100).
- **Procedure:** on the S4b build, Science mode save. (1) At the stock site: run the three
  tests, then a crew report on pad, runway and beside two buildings. (2) Move to site 1
  (S4b). Repeat. (3) Arm the override; repeat (2). (4) With S5's copy at site 2, stand a
  rover on the copy's pad and runway; read `landedAt` and the biome.
- **Pass:** the tag set under the KSC is identical before and after the move and every
  tagged collider keeps its offset from the KSC origin within 1 m; pad and runway subject
  ids equal at both sites; with the override, at least 99 percent of the +-5 km grid
  matches the stock grid shifted by the offset and all six callers reach the override; on
  a copy `landedAt` is empty or the ground biome, never a KSC name.
- **Fallback:** without the override the moved site reports its own map biome: R2 builds
  the override (cost known from this spike). If the override cannot reach a caller (an
  inlined call), restrict it to the science paths and list the rest under disclosure.
- **Artifacts:** CSVs of colliders and grids, crew-report screenshots, KSP.log excerpt.
- **Duration:** 1 day of agent work, 2 hours on the PC.
- **Proof:** report; the in-game test results file.
- **Registers:** report folder only.
- **Size:** M. **Depends on:** S4b (S5 for step 4); both done. S2 reuses their mover, copy builder
  and lanes (`mp/spike-s4-s5`), so it can start now. S5 already saw that a rocket on a copy does not
  count as at the KSC. **PC:** yes.
- **Risk:** medium; science identity may hide in a third place (a facility name check),
  which the subject-id comparison would show.

### S3 The four looks, replacement sets, a missing DLC, a suit on a ghost kerbal

- **Question:** what each of the four stock suits looks like on the player's own roster;
  the four UI colors; whether two `SUITCOMBOS` replacement sets load; how a game without a
  DLC loads a kerbal saved with that DLC's suit; how to put a suit's texture on a ghost
  kerbal without editing shared materials. Settles 7.4 (table, colors) and A4's shape.
  Waits: R5-08, R5-10, R5-11, R5-12, R4-10; soft: R5-02 (A4), R5-04, R5-07, R5-09.
- **Change:** `Source/Parsek/InGameTests/Spikes/S3/SpikeS3Looks.cs`: tests `ApplySuitToRoster`
  (sets `KerbalSuit` and `comboId` per crew member and saves), `ListSuitCombos` (logs every
  combo: suit type, gender, texture path, from which config), `BuildGhostKerbal` (builds
  the EVA ghost through the existing builder for each of the eight EVA parts and logs part
  found / sphere fallback, build time, material count), and a prototype A4 swap that clones
  the material per ghost (`renderer.materials`, never `sharedMaterials`, see
  `GhostVisualBuilder.PartInfoBuilders.cs:766`) and sets the suit texture. Two test
  `SUITCOMBOS` config files in `spikes/r0/S3/gamedata/` (copied by hand into the spike
  instance's GameData, never the dev install), each with the stock layout and a recolored
  texture.
- **Procedure:** (1) Spike instance (DLCs present): four kerbals, one per suit, IVA, EVA,
  and astronaut complex screenshots; pick four colors by sampling the suit main color from
  the screenshots. (2) Install the two combo sets; check the suit picker and the loaded
  count. (3) Save; copy the save to the no-DLC instance; load; log each kerbal's suit,
  combo and what the EVA part resolves to; go EVA with the Vintage kerbal. (4) Ghost
  kerbals: play a recorded EVA (fixture `eva2-lko-crewed`) in each suit on both instances.
- **Pass:** all four suits show; four colors with pairwise contrast ratio at least 3:1
  against the map background and each other's hue at least 30 deg apart; both combo sets
  load (ExtraCombos grows by the set size); the no-DLC load keeps the save loadable and
  logs a deterministic fallback suit (the report names it); the ghost swap gives the right
  texture with no change to the prefab's shared material (its instance id and texture
  unchanged after 10 ghost builds) and adds at most 2 ms per ghost build.
- **Fallback:** if the no-DLC game drops or rewrites the suit on load, the race stores the
  look separately (`player.cfg`) and re-applies it; if a DLC EVA part is missing, the ghost
  uses the base suit model with the color only (A4 records the substitution).
- **Artifacts:** 16 or more screenshots, the combo log, ghost build timings.
- **Duration:** 1 day of agent work, 3 hours on the PC across two instances.
- **Proof:** report with the color table and screenshots.
- **Registers:** report folder only.
- **Size:** M. **Depends on:** S0 (both instances). **PC:** yes.
- **Risk:** low; looks are cosmetic and every failure has a working fallback.
- **Result (2026-12-23, branch `mp/spike-s3`, never merged):**
  - All four suits show outside, on ghosts and in the Astronaut Complex; texture sets load. Colors were
    chosen by hand (design 7.4): sampling a suit's texture finds its trim, not what a player sees.
  - A suit whose expansion is missing loads as the base suit, the same every time; stock writes that back
    with the old suit name kept. The kerbal parts of the missing expansions are listed but never set
    up, which broke the ghost builder (fixed with R5-08).
  - The dresser's texture swap takes 0.03 ms per kerbal, leaves the shared materials alone and leaks none.
  - Stand-ins without the expansions: stock's orange base suit reads as the Future look, front and back.
    Its blue one is clearly blue from behind (large blue helmet panels), but from the front a white
    suit with blue stripes. The pale blue one is taken for white.
  - Inside the cabin and on the portraits stock's suits do not match the outside, expansions or not: the
    Vintage kerbal has orange sleeves there, the Future one a white-gray suit.

### S4a Probe: where the KSC is and what reads it

- **Question:** the KSC `PQSCity` origin, its decal's fields, the facility and launch-site spawn
  points, the pad and runway footprints, and the order of the scene and save events on each way
  into a save. Feeds S1b (decal radius, true origin), S4b (what to move, when), P1-01 (offsets) and
  R2-01's `SiteRow.LaunchAreas` (7.7, OV-41); and whether a race save can be turned back at the
  main menu before its first scene loads (the refused load of R2-02, question Q-10). Waits: R2-01
  (is the new `Game` set at the scene load request, OV-51), R2-02 and R1-20 (the turn-back).
- **Change:** `Source/Parsek/InGameTests/Spikes/S4/SpikeS4Probe.cs`, test `DumpKscState`
  (SPACECENTER): logs every `PQSCity` and `PQSMod_MapDecalTangent` on Kerbin (name, all
  public fields of 3.3), `SpaceCenter.Instance` latitude / longitude (by reflection),
  `SpaceCenterCamera2` fields, every `PSystemSetup.SpaceCenterFacilities` entry and every
  `LaunchSite` with each spawn point's lat / lon / alt and `requiresPOIVisit`; samples the
  pad and runway collider bounds (world corners to lat / lon) for the KSC and each Making
  History site. `SpikeS4EventOrder` (armed by `PARSEK_SPIKE=S4a`):
  logs, with frame number and `HighLogic.CurrentGame` title, `onGameSceneLoadRequested`,
  `onGameStateLoad`, `onGameStatePostLoad`, `onLevelWasLoaded`, `SpaceCenter.Start` (a
  hand-applied postfix), `PQSCity.OnSetup` for "KSC", and `ParsekScenario.OnLoad` entry.
  `SpikeS4TurnBack` (armed by `PARSEK_SPIKE=S4a-turnback`): a hand-applied prefix on
  `Game.Start()` that, when `HighLogic.CurrentGame.Title` starts with `SPIKE-REFUSE`, logs
  `[Spike.S4a] turn-back scene=<loaded scene>`, posts one screen message, sets
  `HighLogic.CurrentGame` to null and returns false. It rests on the game start facts of
  3.3 (every way into a saved game calls `Game.Start()`, which loads the first scene; a
  request from inside `onGameSceneLoadRequested` cannot stop a scene; stock rewrites
  `persistent.sfs` before `Game.Start()` on two ways in).
- **Procedure:** (1) Main menu -> Resume Saved; (2) main menu -> New Game; (3) seam
  `LoadGame` from the Space Center into a different save, so the main menu is bypassed (the
  race to single-player route of OV-51); (4) quickload in flight; (5) revert to launch.
  After each, run `DumpKscState`. With and without `AllowOtherLaunchSites`. (6) Turn-back:
  copy a career save to `SPIKE-REFUSE-1`; take the SHA-256 of its `persistent.sfs`; main
  menu -> Resume Saved -> `SPIKE-REFUSE-1`; then the hash again; then load a normal save
  from the same main menu, to show the menu still works.
- **Pass:** this is a measuring spike: it passes when every field above is in the CSV and
  the event order is logged for all five ways in. The report answers, each with a yes or
  no per way in:
  - does `PQSCity.OnSetup` for the KSC run before `onGameStateLoad` (if yes, a move must
    re-run it);
  - is the new `Game` already in `HighLogic.CurrentGame` at `onGameSceneLoadRequested`.
    R1-04's `ParsekRaceBoot` decides the race gate there, and its one scene-request
    handler `ParsekRaceBoot.OnSceneRequest` calls `RaceSites.Reconcile` (filled in by R2-01)
    on every request, the main menu included (OV-51); R2-04 applies at that point. If the
    answer is no on a way in, the report names the first event at which it is set (R1-04
    decides again after the load, so only R2's apply point depends on the answer);
  - the turn-back (R2-02): the player stays at the main menu with the message shown, no
    scene loads (no `Scene Change` line after the prefix's line), a second save then loads
    normally, and the hash of `persistent.sfs` is unchanged. If the hash changed, the report
    diffs the two files: a difference made only by stock's own rewrite before `Game.Start`
    (the load dialog's `SaveGame`, same content re-serialized) is a PARTIAL that R2-02
    states as "the save's content is untouched"; any other difference, a scene that still
    loads or a broken main menu is a FAIL, and R2-02 takes its fallback.
- **Fallback:** none needed; a missing field is read with a debugger-free reflection dump.
- **Artifacts:** `ksc_state.csv`, `event_order.csv`, footprints CSV, the two hashes and a
  screenshot of the message at the main menu.
- **Duration:** half a day of agent work, 1.5 hours on the PC (the turn-back adds half an
  hour).
- **Proof:** report; event order table.
- **Registers:** report folder only.
- **Size:** S. **Depends on:** S0. **PC:** yes.
- **Risk:** low; read-only.
- **As flown (2026-12-22, run `2026-12-22_0831_SPIKE-S4A-WAYS`): answered.**
  - **The hook is `onGameSceneLoadRequested`.** On every way in that was flown it fires before the
    space center is set up. `onGameStateLoad` is too late on every way except a launch from the
    editor.
  - **Which game is being entered.** At the request into the Space Center or another scene it is
    `HighLogic.CurrentGame`. At the request into FLIGHT that is still the OLD game (launch,
    quickload, revert); for a quickload and a revert the new one is in
    `FlightDriver.FlightStateCache`, which is what R1-04's `ParsekRaceBoot` reads there
    (`EntersFlightCache`). The spike's own check `s4a.game-at-request` passes 7 of 7, but for the
    four flight rows it only proves that some game exists.
  - **Turning a race save back works.** With the prefix on `Game.Start()` the player stays at the
    main menu, can read the message, and loads another save. Stock has already rewritten
    `persistent.sfs` by then; the two files differ in the timestamp and one empty message node only.
  - The KSC's ground patch has a radius of 7500 m. The `SpaceCenter` object rides with the city.

### S4b Move the working KSC

- **Question:** can the working KSC move to a site from S1b (provisional coordinates from
  the survey until S1b lands) and give a working launch, recovery and Space Center visit,
  with Parsek's own readers behaving, and can it move back. Settles the 7.3 moving
  checklist and the hook; waits: R2-03, R2-04, R2-08, R2-11, R2-15.
- **Change:** `Source/Parsek/InGameTests/Spikes/S4/SpikeS4Move.cs`, armed by `PARSEK_SPIKE=S4b` with
  `PARSEK_SPIKE_SITE=<lat>,<lon>`. Order (to check against KSCSwitcher's source on the PC,
  which the report cites): set the KSC `PQSCity` reposition fields so its origin is the
  site; `OnSetup` and `Orientate`; move the decal (`position`, `absoluteOffset` from S4a's
  flatten height rule: natural height at the site); rebuild the Kerbin PQS; call
  `SpaceCenter.Instance.Start()`; for every facility and launch site of the KSC call
  `SetSpawnPointLatLonAlt()` on both spawn-point classes; `ResetCamera()` on the Space
  Center camera. Applied at the hook S4a found earliest; logs each step with time taken. A
  `Restore` path reverses it with the values captured before the move. A check pass logs
  what Parsek reads: `SpawnCollisionDetector` constants (3.2, still stock: expected
  wrong), `LaunchSiteExclusionZones` cached circles (expected stale), the recorded
  `LaunchSiteName` of a launch, the optimizer's departure rule result on the launch's
  recording, and KSC-scene ghost positions of a recording made at the site.
- **Procedure:** career save, site 1. (1) Move; enter Space Center: camera, click every
  building, day and night (warp 6 hours). (2) Launch a probe from the pad and an aircraft
  from the runway (seam `GoToEditor`, `LaunchFromEditor`); fly 60 s; recover each 1 km
  away and on the pad. (3) Space Center again; restore; enter flight at the stock pad.
  (4) Three move-restore cycles in one process. (5) Sites 2 and 3 once each.
- **Pass:** pad and runway spawn within 5 m of the moved spawn point and the vessel
  stays intact for 60 s; Space Center camera starts within 200 m of its stock relative
  position; every building opens; recovery funds within 1 percent of the same recovery at
  the stock site; apply takes under 2 s; after restore, heights at 20 fixed points equal
  the stock heights bit for bit; three cycles with no exception in KSP.log.
- **Fallback:** if a move after the scene builds fails but one before the PQS setup works,
  R2 moves at that earlier hook (the report names it). If no in-process move works, the
  options are a Kopernicus-style config dependency or a new launch site with the Space
  Center left at the stock KSC; the second breaks owner ruling "every player's home is a
  full KSC" and goes to the owner.
- **Artifacts:** step timings CSV, readers CSV, screenshots of each site.
- **Duration:** 2 days of agent work, 3 hours on the PC.
- **Proof:** report; KSP.log excerpts of each step.
- **Registers:** report folder only.
- **Size:** M. **Depends on:** S4a. **PC:** yes.
- **Risk:** high; it is the largest unknown of the race world, and KSCSwitcher's order may
  rely on a hook Parsek does not have.
- **As flown (2026-12-22, runs `2026-12-22_0833_SPIKE-S4B-SITE1`, `_0842_SPIKE-S4B-SITES23`,
  `_0847_SPIKE-S4B-LIVE`): the space center moves, at a scene change only.**

  | Measure | Limit | Site 1 | Site 2 | Site 3 |
  |---------|-------|--------|--------|--------|
  | time of the move, ms | 2000 | 0.25 to 0.92 | 0.75 | 0.20 |
  | city off its place, m | 2 | 0.18 | 0.13 | 0.09 |
  | worst launch point off, m | 5 | 0.2 | 1.04 | 1.35 |
  | rocket off, pad / runway, m | 5 | 0.02 / 0.14 | 0.21 / 1.02 | 0.37 / 1.34 |
  | building level against the ground, m | 50 | 29.6 | 14.5 | 1.7 |
  | lowest ground of the 3 x 3 km, m | 0 | 50.7 | 485.4 | 639.2 |
  | camera off, as stock leaves it, m | 200 | 55 to 56 | 363 | 488 |
  | camera off, lowered by the height difference, m | 200 | 0.1 to 1.2, once 55.5 | 0.07 | 0.28 |

  - Heading right to 0 degrees, the rocket whole, no exception after the move, the 10 facility and
    49 building ids unchanged, far ground untouched. Recovery pays in full (1.0000 on the pad; 0.9792
    at 1 km, computed, as in stock).
  - **Moving back is exact:** 0.13 to 0.29 ms, and 0 of 20 heights and 0 of 441 ground points differ
    by a bit. A race and a single-player save can share one session of the game.
  - **A live move does not work.** Inside a loaded Space Center it takes 1277 ms and leaves the
    camera 1200 km away, after moving back too.
  - The move changes fields only. Stock's own scene setup then places the city and the patch
    (`PSystemSetup.SetSpaceCentre`, `FlightDriver.setStartupNewVessel`); no terrain rebuild is asked
    for. The Tracking Station starts no terrain, so there the mover calls the patch's `OnSetup` and
    the city's `Orientate` itself.
  - Still open, each a check on the task that builds it (R2-04, R2-08): the one 55.5 m camera
    reading, at site 1 after a runway recovery, whose cause was not found; `ground-shape`, which read
    434.6, 447.8 and 442.8 m against a limit of 0.5 m, most likely sea floor against land, not
    proven point by point; Parsek's own pad position, which still names the stock pad (918 to 1871 km
    off) until R2-05 feeds it the site; whether a launch from the Space Center's own window takes the
    same stock path as one from the editor.
  - Two more red checks are faults of the checks, red on the stock KSC too: `buildings` 9 of 10 (the
    flag pole has no facility) and `terrain-loops` 2 against 1.
  - Not covered: the player's own resolution and mods; a second PC; the map and the Tracking Station
    still show the stock KSC in Kerbin's texture.

### S5 KSC copies as scenery, cost, terrain parity

- **Question:** can a copy of the KSC buildings at full level stand at another site,
  solid but inert (no facility, no click, no destruction, no science, no launch-site
  trip); what three copies cost; does a cloned decal give the same heights in two
  processes on one PC (that is the gate; a second machine is a cross-check when a second
  tester exists, DC-091). Settles 7.3 scenery and the 15.13 scenery row; waits: R2-02,
  R2-03, R2-06, R2-07, R2-15.
- **Change:** `Source/Parsek/InGameTests/Spikes/S5/SpikeS5Scenery.cs`: `CloneKsc(siteLat, siteLon)`
  instantiates the KSC hierarchy at the max-level prefabs; strips `UpgradeableFacility`,
  `DestructibleBuilding`, click handlers, `SpaceCenter` and its area trigger; sets every
  collider tag to "Untagged"; clones the decal mod at the site. Tests `MeasureClone`
  (time, `Profiler.GetTotalAllocatedMemoryLong` before and after), `FrameCost` (mean and
  p99 of `Time.unscaledDeltaTime` over 600 frames at a fixed camera, copies hidden vs
  shown), `HeightProbe` (writes `pqs.GetSurfaceHeight` at 50 fixed points per site).
- **Procedure:** (1) Space Center at site 0, build three copies at sites 1 to 3; measure.
  (2) Flight: fly a probe over each copy, land on its pad (seam `DriveVessel` for a
  rover), run `LaunchSiteProbe` from the editor at site 0 to confirm the copy did not add
  a launch site. (3) Crash a probe into a copy building. (4) Two processes on one PC: run
  `HeightProbe` in the spike instance and in the no-DLC copy (or two runs of the same
  instance) and diff the CSVs. A run on a second machine, when one exists, is a
  cross-check reported beside the gate, not part of it.
- **Pass:** clone time under 3 s for three copies; added memory under 150 MB; frame time
  with copies in view at most 1 ms above copies hidden at p99; `landedAt` on a copy is not
  a KSC name; a crash gives terrain-crash behaviour with no facility damage logged; heights
  identical to the last bit at all 150 points across the two processes on one PC (R2-02
  takes this reading). These budgets are
  proposed here; the owner may move them (they are the 15.13 numbers).
- **Fallback:** over budget: simplified meshes and box colliders, a copy built only when
  the camera is within 50 km (15.13 already allows "a copy far from the camera is not
  built"), or merged meshes. Heights differ: ship explicit height data instead of cloning
  the decal.
- **Artifacts:** cost CSV, height CSVs, screenshots.
- **Duration:** 2 days of agent work, 3 hours on the PC.
- **Proof:** report.
- **Registers:** report folder only.
- **Size:** M. **Depends on:** S4a; S4b for the decal move code. **PC:** yes.
- **Risk:** medium; a stock component that survives the strip (a hidden trigger) would
  show up only in the landed-at and crash checks, which the procedure runs.
- **As flown (2026-12-22, runs `2026-12-22_0849` and `_0855_SPIKE-S5-COPIES`,
  `_0852_SPIKE-S5-HEIGHTS`, `_0853_SPIKE-S5-HEIGHTS-MINIMAL`): full copies, at no measurable cost.**
  - Three copies: 19.4 to 20.1 ms to build, plus one terrain restart of about 1.3 s (limit 3 s); 3.7
    to 3.8 MB (limit 150); p99 frame time +0.06 and +0.10 ms on low graphics, -0.32 and -0.48 ms on
    top graphics (limit +1).
  - Each copy holds 0 scripts, 172 meshes and 272 solid shapes. Stock's lists and the stock KSC's
    ground are unchanged, a rocket on a copy does not count as at the KSC, and removing the copies
    restores the ground bit for bit.
  - **The 150 ground heights are the same to the last bit** in every process and on both installs
    (digest `A36747401BD1EB76`), so R2-03 clones the stock ground patch. No mirrored patch was
    seen on the far side of Kerbin, but the look was at the wrong point: a height query does find one
    (R2-03, as built).
  - Recovery on a copy pays by the distance to the real KSC (0.107 at site 1).
  - **The one visible flaw:** the grass plates under the buildings are pale yellow-green with hard
    edges against the darker natural grass, strongest at site 1. Recolouring them is polish (R2-16).
  - Still open, each a check on R2-06 or R2-07: a crash at the copy reported no building damage (6
    reports on the real VAB), but the log does not say whether it hit the copy or the ground; site 3
    and the copy at site 1 were seen at night only; the copies at sites 2 and 3 were not
    photographed; copies beside a MOVED space center were not flown.
  - The red `copy-solid` is a fault of the test: it drops the rocket from 1 m, and the rocket tips
    over and loses a fin on the copy's pad.
  - The three PARSEK-FAIL verdicts of these flights and S4's come from the spike's own lane files.
    Code: `mp/spike-s4-s5` (d8bd95388), a reference, never merged. Evidence on the PC:
    `logs/spikes/S4/2026-12-22/`, `logs/spikes/S5/2026-12-22/`, `ANSWERS.md` there.

### S6 The Start New window, create a save, difficulty panel, content table

The first question of this spike (does the race mark survive) is answered from the decompile
(3.3, 2026-12-22), so steps (a) and (b) below are not needed before any task; run them only if
R1-03's in-game cell fails. The owner's ruling of 2026-12-22 (README rule 8) replaced the main menu
entry with a window behind Start New that comes before the career type selection, and asked for a
stock look everywhere, so step (c) changed with it, step (d) swaps the dialog out while the
difficulty panel is up, and step (g) proves the skin copy the Space Race window needs.

- **Question:** what is the earliest hook that can read the mark, can
  stock's Start New button open a Parsek window with keyboard navigation and still reach stock's
  own new game dialog, can a race save be created and
  started from a typed dialog, can the stock difficulty panel be opened from that dialog, the
  dialog come back after it, and the panel's values be read back, can an IMGUI window wear
  stock's own look, and where the tech tree the game loads and each part's gameplay
  values can be read. Settles 6.2 and 7.2; waits: R1-10, R1-14 (R1-15, R1-17 and R1-26 through
  it), R4-09, R1-19, R1-20. It also
  answers the in-game VERIFY items of `r1-mode-and-setup.md` section 3.8 (the decompile
  answered the others there).
- **Change:** (a) a template save: `spikes/r0/S6/template/` holding a career `persistent.sfs` with
  an extra `SCENARIO { name = ParsekRaceSpikeMark  scene = 5, 7, 8 race { id = spike-1  slot = 2 }
  }`, staged by hand into the spike instance's `saves/`. (b) A seam lane on the spike branch
  `harness/scenarios/SPIKE-S6-mark-survives.toml` (driver seam: `LoadGame`, `SaveGame`, quicksave
  and quickload, a launch and a Revert, `InvokeRewindToLaunch`, `FlushAndQuit`; tier operator),
  plus a Python checker `spikes/r0/S6/check_mark.py` that diffs the node in every written file
  (`persistent.sfs`, `quicksave.sfs`, rewind-point `.sfs`). (c)
  `Source/Parsek/InGameTests/Spikes/S6/SpikeS6Menu.cs`: a `MAINMENU` addon that replaces the
  `onTap` callback of `MainMenu.newGameBtn` (public; stock sets it to its private `NewGame` in
  `Start`, decompiled) with one that opens a window drawn with stock's own skin
  (`MainMenu.guiSkinDef.SkinDef`, a `PopupDialog` like stock's `CreateNewGameDialog`) holding
  Singleplayer, Multiplayer and Cancel. While any Parsek page is up it holds one input lock with
  the mask stock's own dialog uses (`ControlTypes.MAIN_MENU`), and every way out releases it.
  Singleplayer calls the callback stock had set, and Multiplayer opens a `MultiOptionDialog` 500
  wide with a `DialogGUITextInput` (folder path, paste with Ctrl+V), Next and Back between two
  pages, and on the second a Create button that calls `GamePersistence.CreateNewGame`, adds a
  `ProtoScenarioModule` for the mark before `HighLogic.CurrentGame.Start()`, and starts the game
  (reusing the `NewGame` verb's sequence, 3.1). Logs the earliest hook at which the mark is
  readable from `HighLogic.CurrentGame.scenarios`. (d) In the same dialog a "Difficulty" button
  that dismisses the page (keeping what was typed), opens the stock difficulty panel alone, and
  opens the page again from the panel's own callback, the way stock's new game dialog hides itself
  while the panel is up: `DifficultyOptionsMenu.Create(mode, initialParams, newGame: true,
  onDismiss)` (public static, `il/acs.il` 530080-530102 of the spike decompile) on a copy of the
  mode's default `GameParameters`; `onDismiss` logs `[Spike.S6] difficulty accepted=<bool>` and all
  forty-three values of R1-10's difficulty list (`RaceDifficulty.Keys`: the `DifficultyParams`
  fields, three `FlightParams` fields (`CanRestart`, `CanLeaveToEditor`, `CanQuickLoad`), the
  `CareerParams` values and the named fields of the two stock custom nodes, read with
  `CustomParams<AdvancedParams>()` and `CustomParams<CommNetParams>()`) from the `GameParameters`
  the callback hands back, one `key=value` per line, and the Create button passes that object to
  `CreateNewGame`; the same values are logged again from `HighLogic.CurrentGame.Parameters` once
  the created game reaches the Space Center. The decompile says the panel edits the very object it
  is given (`Create` keeps it as `gPars`, il/acs.il:530151, with a backup copy at :530160) and
  builds its Advanced and CommNet sections from `GameParameters.ParameterTypes` and
  `CustomParams(Type)` on it (:531408-531419), so all five parts should come back in that one
  object; the step proves it. (e) At the main menu, log `FlightGlobals.Bodies` count and the home
  body's radius (the Kerbin check of R2-02 runs there). (f) The race content table (design 7.2,
  owner, 2026-11-15). At the main menu, write a dump of: the game database's `TechTree` nodes (the
  read stock's `RDTechTree.LoadTechTree` makes when `loadFromDatabase` is true, through the private
  `GetTechNodesFromDB`, il/acs.il:2287593, :2287995; the file at `TechTreeUrl` only when there are
  none) and the stock file `GameData/Squad/Resources/TechTree.cfg` read raw (the default
  `TechTreeUrl`, GameParameters.cs:230); the top-level folders of `GameData`; every
  `PartLoader.LoadedPartsList` entry (public, il/acs.il:449033) with `name`, `partUrl`,
  `TechRequired`, its entry cost and its `partConfig` text as ModuleManager left it; every
  `PARTUPGRADE` node; every `EXPERIMENT_DEFINITION` node; each body's `scienceValues`. Then, in the
  Space Center of a created Career game, open the R&D building and log
  `AssetBase.RnDTechTree.GetTreeNodes()` in the same canonical form; it must equal the main-menu
  read. Step (f) does NOT run on `spike-r0`: that instance is a copy of `stock-minimal`, which
  loads CommunityTechTree and ProbesBeforeCrew and so a different tree. It runs on
  `automation/spike-r0-content`, provisioned with `python provision/provision.py --profile
  spike-r0-content --parsek-dll <spike DLL>` (from `stock-tree`: `Squad` and `SquadExpansion`
  junctioned from the dev install, so both expansions are present; check that `GameData` holds no
  `CommunityTechTree` and no `ProbesBeforeCrew` folder before each run). Run it there clean (base
  game and both expansions), then with ReStock copied into that instance's `GameData` by hand, then
  with ReStock and ReStock+ (with the dependencies their own install notes name), then with one
  `@TechTree` patch (one node's cost) and one stat patch (one stock engine's thrust) added to its
  `GameData` and removed again after the run: the two patches must each show as a difference, and
  the ReStock run must change no gameplay value of a stock part and move no node (if it does, the
  report lists what, and the owner decides before the table is frozen). Record which ReStock+ parts
  have variants that change gameplay values, and whether stock ships any `PARTUPGRADE` node. (g)
  The skin copy (R4-09). `SpikeS6Skin.cs`, a small `OnGUI` window in the Space Center and in
  flight, drawn twice side by side: with `HighLogic.Skin`, which Parsek's windows use today, and
  with a new `GUISkin` whose window, button, toggle, label, box, text field and scroll bar styles
  are filled from `HighLogic.UISkin` (a `UISkinDef`: per style a sprite, a text color, a font size
  and an alignment for each state). A sprite is copied out of its atlas into its own texture, with
  the sprite's border as the style's border. Log, per style, the sprite name, its rectangle, its
  border and whether its texture can be read directly or needs a render-texture copy; the time and
  memory the whole copy costs; and whether `MainMenu.guiSkinDef.SkinDef` and `HighLogic.UISkin` are
  the same asset. Open a stock dialog (the pause menu's Settings) beside the window for the
  comparison pictures.
- **Procedure:** run the lane once with Parsek's normal DLL path and once with
  KSPCommunityFixes removed from a copy of the instance (KSPCF patches save code and the
  dev install runs it). Then by hand: Discard Re-fly (`RevertInterceptor` writes
  persistent.sfs), main menu -> Start New -> Multiplayer -> create -> quit -> Resume Saved;
  Start New -> Singleplayer must open stock's own dialog, unchanged, with its mode buttons, its
  keyboard navigation and its Cancel. The lock: leave by Cancel, by Escape, by Back from each page,
  through Singleplayer and its Cancel, and with the difficulty panel up; after each, every main
  menu button must answer. Difficulty
  panel, by hand: main menu -> Start New -> Multiplayer -> Difficulty; change one value in each of the
  five parts: a `DifficultyParams` field ("allow other launch sites" off), a `FlightParams` field
  ("allow quickloading" off), a `CareerParams`
  value (the funds reward percentage to 80), an `AdvancedParams` value (the G limits for
  kerbals on) and a `CommNetParams` value (plasma blackout on); accept; read the
  logged values; Create; read them logged again at the Space Center, and in the
  created save open the stock difficulty window and look at the same five values. Repeat
  once with Cancel (the values must stay the defaults). Look at the dialog and the panel at
  UI scale 1.0 and 1.5.
- **Pass:** the window opens in place of stock's dialog, looks like a stock window, takes a
  mouse click and arrow keys plus Enter, and leaves the main menu's controls unlocked after
  every way out (stock's dialog locks them under `newGameDialog`); Singleplayer reaches stock's
  dialog; the dialog's text field takes a pasted 200-character path;
  the created save loads with the mark present at the reported hook (a proto added before
  `Game.Start` is instantiated in its target scenes); the difficulty panel opens in
  place of the page, and the page comes back with everything typed on it, after Accept and after
  Cancel; all five changed values, one per part, come back in the `onDismiss` lines, the
  other thirty-eight keep their defaults, and all five are the values of the created game's
  parameters at the Space Center; Cancel leaves the defaults; and the panel and the dialog
  follow the stock UI scale; `FlightGlobals.Bodies` is populated at the main menu; the
  tree read at the main menu equals the one the R&D building shows, both patches show as
  differences, and the dump holds every part of the four sets; and in step (g)'s pictures the
  copied window cannot be told from a stock dialog at UI scale 1.0 and 1.5 at a normal look (same
  background, borders, button states and text colors), made once in under 50 ms with under 5 MB
  of textures.
- **Fallback:** another mod replaces the same callback, or the button is not reachable: a Harmony
  prefix on `MainMenu.NewGame` opens the window and Singleplayer lets the original run. Difficulty
  panel fails (it does not open from a mod dialog, or its `DifficultyParams`, `FlightParams` and
  `CareerParams` values do not come back): the setup dialog offers the four stock presets instead
  (Easy, Normal, Moderate, Hard; owner, 2026-11-15, question Q-17), and R1-15 takes that shape. If
  only the two custom nodes do not come back in the callback's object, the panel stays (it covers
  the first three parts) and R1-10 reads the two nodes with `CustomParams<T>()` from the callback's
  `GameParameters`, which the decompile shows is the object the panel edits; the spike re-runs the
  step with that read. If they still do not come back, or do not reach the created game, the
  presets replace the panel, because a race cannot leave part of its difficulty unrecorded; the
  spike report says which case holds. Tree read (f) differs from the R&D building's: the check of
  R1-20 moves to the first Space Center entry, before any save is written, and reads
  `AssetBase.RnDTechTree.GetTreeNodes()` there. Skin copy (g) does not look right: R4-09 copies the
  styles that do and keeps `HighLogic.Skin` for the rest, and the report says which; if the window
  background itself cannot be copied, the owner sees both pictures and picks.
- **Artifacts:** checker diff output, lane result JSON, screenshots of the menu and dialog,
  the skin pictures of step (g) at both scales,
  the content dump of each run of step (f) (the input of R1-19's generator).
- **Duration:** 2 days of agent work, 4 hours on the PC (the skin copy half an hour; the difficulty
  panel step adds
  half an hour; four values instead of two take minutes, so the hours stay; step (f) adds
  an hour for its four runs, 2026-11-15).
- **Proof:** report; lane result.
- **Registers:** report folder only (the lane exists only on the spike branch).
- **Size:** M. **Depends on:** S0. **PC:** yes.
- **Risk:** medium; the difficulty panel opened from a mod dialog and the sprite copy are the least
  known steps.
- **As flown (2026-12-22, 13:46Z to 14:18Z, branch `mp/spike-s6` 2f1025745): answered, everything
  works.** Final runs, all PASS (checks passed / failed / notes): `_1416_S6-WINDOW` at 1280x720 and
  `_1418_S6-WINDOW-1080` 91 / 0 / 10 each, `_1407_S6-CREATE` 10 / 0 / 2, `S6-CONTENT` 3 / 0 / 2 four
  times (`_1409` clean, `_1411` with two planted changes, `_1412` with ReStock, `_1414` with ReStock
  and ReStock+), and `_1346_S0-UNARMED`. Earlier red runs were faults in the spike's own test code.
  Pictures and `ANSWERS.md`: `logs\spikes\S6\2026-12-22` on the PC. Steps (a) and (b) were not flown
  (answered by decompile, 3.3), and no person sat at the screen: the clicks and keys were scripted.
  - **The window.** It opens in place of stock's, takes arrow keys and Enter, and Singleplayer leads to
    stock's own window, unchanged. The main menu sleeps behind it and wakes on every way out. A path of
    200 characters pastes and stays; reading the clipboard can fail once while another program holds it.
    `PopupDialog.OnDismiss` fires only on Escape, so every button releases the lock itself.
  - **The difficulty panel.** All five edits come back, Cancel keeps the old values, Escape returns to
    our page. A click on a preset and Cancel both hand back another settings object, so only the object
    the panel returns may be used. Stock's own panel runs off the screen at UI scale 1.5 on 1280x720 and
    at scale 2 on both sizes: Accept and Cancel are then out of reach and only Escape leaves it.
  - **The pages** fit at UI scale 1.5 and 2. Their layout faults are listed at R1-14.
  - **Create.** A game with the edited difficulty is created; a bad folder is refused and leaves no save;
    Continue returns to the game.
  - **The skin copy** takes 6 to 10 ms and 0.19 MB, once. The switch style is wrong (R4-09).
  - **The content.** The tech tree at the main menu equals the R&D building's (63 nodes). The check
    caught both planted changes and nothing else.
  - **ReStock changes more than looks.** Base cost, mass and thrust stay as in stock. What differs:
    attach nodes move on four parts (`mk1-3pod` bottom 16 cm, `HeatShield2` top 11.5 cm,
    `LiquidEngineLV-T91` bottom 8 cm, `liquidEngine` bottom 4 cm; computed from the part files, not
    measured in the game); 11 engines can also be surface attached; `Size4.EngineAdapter.01` has
    switchable nodes in place of four fixed ones; `HeatShield0` gains a node and the three kv pods an
    airlock node; `InflatableAirlock` gains a decoupler; the `Thoroughbred` booster's gimbal range goes
    from 2 to 1 (the dumps of 2026-12-23; the Clydesdale is the same with and without ReStock); 16 engines
    swivel with a delay. ReStock+ adds 124 parts and also changes stock ones:
    `miniFuelTank` (cost 70 to 18, less fuel and mass), `LiquidEngineLV-T91` (gimbal 4 to 2) and a
    decoupler on `LaunchEscapeSystem`. 61 parts have variants that change cost, mass, nodes or modules
    with ReStock+, 36 in stock. Players may mix: both versions count (owner, 2026-12-22, Q-27).

### S7 Flag replica with the stock plaque dialog

- **Question:** can a rival's flag be drawn as a replica (flag model, flag texture, click
  target) that is not a vessel, cloned from the stock `flag` part, and open the stock
  plaque dialog with supplied text; what click range feels right. Settles 7.7 readable
  flags and how R3W-24 builds the model; waits: R3W-24, R3W-25.
- **Change:** `Source/Parsek/InGameTests/Spikes/S7/SpikeS7FlagReplica.cs`. Changed
  2026-12-22: the `flag` part does have a model. Stock's `FlagSite.CreateFlag` instantiates
  `PartLoader.getPartInfoByName("flag").partPrefab` (decompiled); `FlagDecalBackground` is the 1.12
  flag PANEL module and the comment in `GhostVisualBuilder.SpawnFlagVessel` that says otherwise is
  wrong. The spike therefore makes an ordinary ghost clone of the part, painted by the code that
  paints flags on ghosts today (`GhostVisualBuilder.FlagDecals.cs`). The two variants below are
  dropped and kept here only as the record:
  - (a) `FlagDecalBackground` outside a vessel: instantiate the `flag` part prefab as a
    plain GameObject (no `Vessel`, no `ProtoVessel`, no `FlagSite` state), set the flag
    URL, let `FlagDecalBackground` generate the meshes, then strip every component but the
    renderers (log which components the prefab carries and which had to go);
  - (b) a real flag vessel as the source: spawn one through the same `ProtoVessel` path
    `SpawnFlagVessel` uses, copy the meshes, materials and transforms `FlagDecalBackground`
    built into a plain GameObject, then remove the vessel in the same frame, before any
    save can see it.
  On the kept replica it sets the texture from a flag URL, adds a trigger collider and a
  click handler (`OnMouseUpAsButton` with the camera's `queriesHitTriggers` checked) that
  calls `FlagPlaqueDialog.Spawn(siteName, plaqueText, onDismiss)` with a control lock set
  before it and cleared in `onDismiss`, as stock's own caller does. Test
  `PlaceReplicaNearActive` (FLIGHT) places it 20 m from the active vessel at ground height.
- **Procedure:** place a replica; compare it on screen with a real
  planted flag beside it; check `FlightGlobals.Vessels` and the next save for it; after closing
  the dialog check that the vessel's controls answer again; click it from 2,
  10, 50 and 100 m on foot and from a rover; drive a rover through it; fly 10 km away and
  back (floating origin shifts); place one at the moved site of S4b.
- **Pass:** the replica looks like the real flag beside it (pole,
  flag and texture); the dialog shows the supplied site name and text; the replica is in
  no vessel list and no save; it stays within 0.1 m of its lat / lon / alt after 10 km of
  travel; a rover passes through with zero contacts. The report recommends a click range from the
  four distances (provisional: clickable within 50 m).
- **Fallback:** the clone does not give the flag model: a simple pole and quad carrying the
  flag texture, raised to the owner as a look change of 7.7. The stock dialog cannot take
  the text: a `PopupDialog` with the same layout; clicks unreliable: a proximity prompt
  (on EVA within the range).
- **Artifacts:** screenshots (replica beside a real flag), the component list
  of the flag prefab, position drift CSV.
- **Duration:** half a day of agent work, 1 hour on the PC.
- **Proof:** report.
- **Registers:** report folder only.
- **Size:** S. **Depends on:** S0, S4b (the last step only). **PC:** yes.
- **Risk:** low; the dialog's entry point is public (3.3) and the model is a stock prefab.
- **Result (2026-12-23, branch `mp/spike-s7`, never merged): passed, with the part's model and not with a
  ghost of the part.** A planted flag on the pad, with copies beside it:
  - **The ordinary ghost clone fails:** the prefab is folded up, stock opens it with the planting animation,
    and the ghost builder does not play that, so the flag lies on the ground as a bundle.
  - **The copy that works:** the children of `partPrefab` under an inactive object, so that nothing of them
    starts; `FlagSite.flagDeployAnimation.SampleAnimation(...)` at its length on the copy of
    `FlagSite.animationRoot`; every component but transforms, mesh filters and renderers removed; the flag
    picture on `FlagDecal.textureQuadName`. All 8 meshes stand within 0.1 mm of the planted flag's, and in the pictures it
    looks the same. No collider, no vessel, nothing in the save.
  - **The dialog** shows the given name and text and gives the controls back with stock's own lock (id
    `FlagPlaqueDialog`). It reads text tags (`<b>`) as formatting, so a rival's text needs its tags taken out.
  - **Clicks:** 512 px wide at 2 m, 83 at 10 m, 16 at 50 m, 8 at 100 m (1280x720). Recommended: up to 50 m, with
    a target of at least 24 px, by the pointer's ray against the flag's box. That needs no collider, so
    nothing can touch the flag.
  - **Place:** as a child of the planet it stays within 3 cm of its latitude and longitude, also after the
    origin was moved by 400 m, 2 km and 10 km.
  - **Not done:** a rover driven through it (there is nothing to touch), a real 10 km trip (the origin was
    moved by the test instead), and a flag at a moved site; R3W-24's own game run has the last.

### S8a File access cost on sync clients (no game)

- **Question:** how long a file open, read, stat, listing and rename take in a folder kept by a
  sync client, for files that are local, cloud-only (placeholder) and being synced, and on an
  unreachable network share. It answers the three risks R3E's main-thread guards are built against
  before S8 runs (r3e section 8): an on-demand placeholder whose first open blocks while the client
  downloads it (R3E-16 asks for it to be kept on the PC first and opens it only when that did not
  help, outside flight: how long does that open stall the Space Center, and does the attribute
  clear once the open is done?); conflict copies the client writes beside a file with a changed
  name; and small-file throttling, where a client uploads a burst of many small files slowly or in
  a different order. Settles 15.9: is a copy worker thread needed (the owner's yes), and the poll
  numbers. Waits: R6-10, R3E-23 (the copy worker), which run last with it. R3E-16 (the copy-out)
  and T-02 proceed without it.
- **Change:** `spikes/r0/S8/fileaccess.py` (stdlib, Windows): for sizes 10 KB, 1 MB,
  10 MB creates files, waits for upload, sets them cloud-only (the client's own "free up
  space"), then times `os.stat`, `os.scandir`, first `open`, first 4 KB read, full read,
  `os.replace` over an existing file, and reads `FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS`
  (0x400000), `RECALL_ON_OPEN` (0x40000) and `OFFLINE` (0x1000) via `os.stat().
  st_file_attributes`. Also: open on `\\10.255.255.1\x` (unreachable) and on a share whose
  host is asleep; rename while the client holds the file; how conflict copies are named;
  a burst of 50 files of 2 KB written at once, timed until the last one is uploaded and
  the order they arrive in. Three checks added 2026-12-22, for R3E-16's "keep on this PC" mark
  (`FILE_ATTRIBUTE_PINNED`, 0x80000): does each program download an online-only file once its
  file or its folder carries the mark (OneDrive's documentation says yes; the others are
  unknown); does a new file in a marked folder inherit it; and does setting it through the game's
  Mono (`File.SetAttributes`) reach the file system, which S8b runs in the game.
  Writes `<umbrella>/logs/spikes/S8/<date>/fileaccess.csv`.
- **When:** last in the plan, after the race works end to end on a plain shared folder (a
  local or network folder with no sync program; section 5, "S8 runs last"). Question 10.1
  (Q-03) is asked only then.
- **Procedure:** owner installs or uses the clients chosen (question 10.1), points each at
  a test folder, runs the script three times per client (cold after a reboot, warm,
  during a large upload).
- **Pass (decision rule, both outcomes are answers):** if any operation the copy step does
  (stat, list, open, read of a payload up to 10 MB) blocks over 250 ms in any client, and
  the attribute check cannot predict it, the copy step needs a worker thread (owner's yes
  to the one allowlisted site, 15.9). If every operation is under 50 ms once the
  attributes show "local", and the attributes are always readable without a block, the
  main thread may do it with an attribute check first.
- **Fallback:** none needed; the answer is the measurement.
- **Artifacts:** CSV per client, the conflict-name list.
- **Duration:** half a day of agent work, 2 hours on the PC.
- **Proof:** report with a table per client and the decision.
- **Registers:** report folder only.
- **Size:** S. **Depends on:** S0 (only the branch); runs after the end-to-end race on a plain
  folder (`task-index.md`, T-28). **PC:** yes (Windows and the clients).
- **Risk:** low; plain script, no game.

### S8b A blocking read in KSP versus a worker thread

- **Question:** what a blocking file read does to KSP's frame time, and whether a worker
  thread with a main-thread queue keeps frames smooth under Unity's Mono. Confirms S8a's
  decision in the game.
- **Change:** `Source/Parsek/InGameTests/Spikes/S8/SpikeS8Io.cs`: test `MainThreadRead` (reads a
  list of files with `File.ReadAllBytes` in `Update`, one per frame) and `WorkerRead` (a `Thread`
  reads into a `ConcurrentQueue` that `Update` drains; the thread only reads files and touches no
  Unity or KSP object). The background-thread gate does not run on the spike branch; S13 notes that
  the real worker needs the allowlist entry.
- **Procedure:** in flight with the owner's normal graphics, point at a sync folder with
  cloud-only files and at the unreachable share; 600 frames each.
- **Pass:** worker variant p99 frame time within 5 ms of the idle baseline in every case;
  record the main-thread variant's worst frame for the report.
- **Fallback:** if the worker stalls frames too (a Mono or file-system lock), the copy step
  runs between scenes only (a loading screen), raised to the owner.
- **Artifacts:** frame-time CSVs.
- **Duration:** half a day of agent work, 1 hour on the PC.
- **Proof:** report.
- **Registers:** report folder; S13 has closed by the time S8 runs, so S8b's report pull
  request also writes the 15.9 decision into the design's "still to prove" cell.
- **Size:** S. **Depends on:** S8a. **PC:** yes. **Risk:** low.

### S9 Which debug actions a mod can observe

- **Question:** for every stock debug action and switch, can Parsek see it happen, once per
  press, with no false positives from normal play; and for every way a milestone completes
  outside a flight, can a mod observe it. Settles the 7.12 tool list, its out-of-reach
  list and the disclosure wording; waits: R3E-09, R6-01. Owner decision D3 (design 13.A)
  already rules that a debug tool means no score (OV-34): R3E-09 records a save-level
  debug-completion fact for every completion S9 shows a mod can observe (persisted in
  R3E-15's race facts child), the standing carries it as `DISCLOSURE` rows
  `DEBUG_COMPLETION` with the milestone id and UT (codec member
  `Standing.DebugCompletions`), and R6-01 drops those rows from the board and gives the
  player the `DebugCompleted` mark. A completion S9 cannot observe is listed as out of
  reach in design 7.12.
- **The physics screen needs no event:** R1-20 reads the 43 numbers of `RaceWorldValues.Settings` at every
  load, and R3E-09 can read them again at record start and record end. Nothing in stock play writes them,
  so a difference is the debug menu (or a mod).
- **Change:** `Source/Parsek/InGameTests/Spikes/S9/SpikeS9Cheats.cs`: hand-applied postfixes, one
  log line each (`[Spike.S9] observed: <entry> args=...`), on `ResearchAndDevelopment.
  CheatTechnology`, `CheatAddScience`, `ScenarioUpgradeableFacilities.CheatFacilities`,
  `KerbalRoster.CheatExperience`, `ProgressTracking.CheatProgression`, `CheatEarlyProgression`,
  `ProgressNode.CheatComplete`, `ModuleDeployablePart.CheatRepair`, `FlightGlobals.PostOrbitSet`
  (already observed by `CheatTeleportPatch.cs:16`), the console's `funds` / `science` / `reputation`
  commands (patch the `ConsoleCommands` handlers), the contract tools buttons, `ScreenPhysics` load,
  the difficulty screen's apply, `CheatsComets` and `CheatsObjectThrower` actions; a 1 Hz poll that
  logs any change of the `CheatOptions` statics (3.3) and of `HackGravity.gravityFactor` (as
  `GravityHackDetector.cs:81` reads it). Plus a normal-play control: the same patches stay armed
  through a scripted ordinary career session.
  Smaller since 2026-12-22, because main already handles three of them: hack gravity is refused
  in a Parsek save, the three teleport buttons lead into the teleport test mode (which writes no
  mark, R3E-08), and debug-menu funds, science and reputation are ledger rows with the reason
  `Cheating`. For those the spike only confirms what main logs.
- **Procedure:** (1) Press each debug action N = 3 times; toggle each switch on and off.
  (2) Run the control session: a launch, a contract accept and complete, a science
  transmit, a facility upgrade bought normally, a tech bought normally, a recovery, a
  quickload. (3) Use the console `b4d455`, `funds 1000000`, `rendezvous`. Each way that
  completes milestones runs from a fresh career copy, so its nodes are not already done.
- **Pass:** every action logs exactly N lines for N presses; the control session logs zero
  `observed` lines; the report's table classifies each tool: observed by an entry point,
  observed by polling only (with the delay), not observable. A second table lists every
  way a milestone completes outside a flight (`MaxProgression` through
  `CheatEarlyProgression` / `CheatProgression`, `ProgressNode.CheatComplete`, the console's
  `b4d455`, the legacy cheat window, and any other caller of `ProgressNode.Complete` the
  presses reach): for each, the progress node ids it completed (the milestone id, UT and
  action a `DEBUG_COMPLETION` row of R3E-09 carries), whether a mod observes it
  (by which entry point or event, at which UT) and whether it fires the same `GameEvents`
  a real completion fires (the A3 risk of 9.2). This table is R3E-09's list of observable
  completions and design 7.12's out-of-reach list (S13 writes the latter).
- **Fallback:** an action with no clean entry point: observed by its effect (a ledger
  jump with `TransactionReasons.Cheating`, `GameStateRecorder.cs:1333`) or listed as not
  observable in the disclosure. Mod teleports (HyperEdit and similar) are out of reach and
  stay a disclosure line.
- **Artifacts:** the observed-lines CSV, the classification table.
- **Duration:** 1 day of agent work, 2 hours on the PC.
- **Proof:** report.
- **Registers:** report folder only.
- **Size:** M. **Depends on:** S0. **PC:** yes.
- **Risk:** low; patches only log, and the callers were checked in the decompile.
- **As flown (2026-12-23, branch `mp/spike-s9` 29ab19aa07, never merged): answered.** KSP 1.12.5, seven
  unattended lanes on a leased `stock-tree` copy, no hook missing. `ANSWERS.md`, the CSV files, pictures
  and logs: `logs\spikes\S9\2026-12-23` on the PC. Nobody sat at the screen: the clicks were sent by code.

  | Lane (run id) | Verdict | Why red |
  | --- | --- | --- |
  | `2026-12-23_1219_SPIKE-S9-KSC` | PASS | |
  | `_1221_SPIKE-S9-FLIGHT` | red | the comet page is not in this copy |
  | `_1222_SPIKE-S9-MS-RIGHT` | PASS | |
  | `_1223_SPIKE-S9-MS-LEFT` | stopped by its time limit | the slowdown below |
  | `_1235_SPIKE-S9-MS-CONSOLE` | PASS | |
  | `_1236_SPIKE-S9-CONTROL-A` | PASS | |
  | `_1240_SPIKE-S9-CONTROL-B` | red | the test expected the wrong science label |

  - **Seen at the control's own entry point, once per press: 54 tools.** The cheat switches, the object
    thrower's arming switch, heat generation, hack gravity (switch, slider, reset), repair, the
    teleports, the career buttons, the contract screens, Max Tech, Max Facilities, Max XP, create
    kerbal, the physics Load and the console commands. R3E-09 has the list with each entry point.
  - **Seen only by looking once a second: 7,** the switches of the Difficulty page, about 0.9 s
    late and 1.02 s at most. The lead decided on 2026-12-23 that this counts as observed. The
    `CheatOptions` switches show in the same look too, 0.3 to 1 s late.
  - **No false alarm.** Two ordinary career sessions (launch, milestone, contract accepted and completed,
    facility, technology, recovery, quickload) left 0 debug lines.
  - **Milestones completed outside a flight:** every one had its own debug line, so none is out of reach.

    | Way | Milestones | Events |
    | --- | --- | --- |
    | Max Progression, right click | 4: `FirstLaunch`, `ReachedSpace`, `Kerbin/Orbit`, `Kerbin/Science` | Reached and Complete, NO Achieved |
    | console `b4d455` | the same 4 | Reached and Complete, NO Achieved |
    | Max Progression, left click | 392 (counted from the log) | 392 Reached, 392 Complete, 3614 Achieved |
    | for comparison: reached in a real flight | - | Reached, Achieved and Complete |

    The missing Achieved cannot serve as the test, because a left click brings Achieved events too. The
    test is the call of `ProgressNode.CheatComplete`.
  - **Not measured:** all comet tools (no page in this copy; their handlers took the hooks), a
    rendezvous with a target (the presses were seen, there was no comet to aim at), repair of a broken
    part (the button was seen, `CheatRepair` did not run), the physics Save and the console's `targetv`
    (hooked, not pressed).
  - **Out of reach:** a thrown object (its arming switch is seen) and a mod that moves a vessel without
    stock's teleport methods. The old cheat window is gone in 1.12.5; only its class is left in the DLL.
  - **What the text above had wrong.**
    - `CheatTechnology` is not a debug entry point: the Mission Builder calls it too
      (`Expansions.Missions.Mission.OnEditorStarted`, decompiled). The debug button is
      (`CheatsCareer.OnMaxTechClick`), and the console's `b4d455`.
    - The Difficulty page has no apply: each switch writes its setting at once.
    - A cheat fires fewer events than the real thing: Max Tech no `OnTechnologyResearched`, Max XP no
      `onKerbalLevelUp`. Max Facilities does fire `OnKSCFacilityUpgraded`, and the debug menu's contract
      accept and complete fire the normal `Contract.onAccepted` and `onCompleted`.
    - A science transmission at full value is booked as `VesselRecovery`: stock's `SubmitScienceData`
      uses `ScienceTransmission` only when the transmit value is not 1. The label does not tell a
      transmission from a recovery.
  - **A slowdown of Parsek itself:** after the left click Parsek queued 1176 full career recalculations of
    4 to 5 s each. #3569 fixed it on main (2026-12-23): a burst of milestones shares its recalculations.

### S10a Count the relative stretches and their body-fixed copies (no game)

- **Question:** in real saves, how many `Relative` track sections have a complete
  body-fixed copy (at least two samples covering the section), a partial one, or none, by
  recorder source (active, background, parent-anchored debris, docking, EVA). Settles
  whether 15.5's "fewer than two samples: not drawn" rule is rare; soft for R3W-04.
- **Half done (2026-11-16, the committed saves):** 351 relative sections in 74 saves, every one with a
  body-fixed copy of one sample per frame. 83.2 percent of their seconds are covered end to end; the
  rest is short gaps at section ends (19.08 s in all, three undocking gaps of 2 to 6 s among them),
  which R3W-04 now closes. The owner's own saves are still to be counted.
- **Change:** a manual xUnit test on the spike branch,
  `Source/Parsek.Tests/Spikes/RelativeCopyCensusTests.cs`, shaped like
  `OfflineAnalyzerTests.cs:252` (reads `PARSEK_SPIKE_S10_SAVE`, skips when unset): loads
  every recording sidecar of the save through the production codec, and for every
  `Relative` section counts `frames`, `bodyFixedFrames`, coverage of the section's UT range
  and the recording's flags; writes `relative_census.csv` to the folder named by
  `PARSEK_SPIKE_OUT` (under `<umbrella>/logs/spikes/S10/`).
- **Procedure:** run over every committed fixture save with recordings (docking:
  `bdock-recorded`, `bdock-recorded-career`, `bdock-second-dock-recorded`; EVA:
  `eva2-lko-crewed`, `eva-construct-pad`; `mun-landing-recorded`) in a cloud session, then
  over the owner's own career saves on the PC (read-only: the test opens copies).
- **Pass (decision rule):** if at least 95 percent of relative seconds in the owner's saves
  have a complete copy, R3W-04 keeps "not drawn" for the rest. If fewer, the report names
  the producers that skip the copy (the seam points of `FlightRecorder.PointCommit.cs`
  pass none, 3.2) and R3W-04 needs either a recorder change on `multiplayer` first (a new
  task for the owner to place; a defect single-player players need goes to main by rule 10)
  or the small anchor resolver.
- **Fallback:** none needed; the answer is the count.
- **Artifacts:** census CSV per save.
- **Duration:** half a day of agent work; 30 minutes on the PC.
- **Proof:** report.
- **Registers:** report folder only.
- **Size:** S. **Depends on:** S0 (branch only). **PC:** only for the owner's saves.
- **Risk:** low; read-only.

### S10b How far a flattened stretch drifts from its partner

- **Question:** when a docking or an EVA beside a lander plays from body-fixed copies
  instead of the anchor, how far apart do the two ghosts drift at contact. Settles 15.5's
  accepted error; soft for R3W-04, which is built and measured without the game (within 0.5 m of the own
  ghost and 0.05 m a frame at contact, over nine committed saves): S10b is now the look at it.
- **Change:** `Source/Parsek/InGameTests/Spikes/S10/SpikeS10Flatten.cs`: under
  `PARSEK_SPIKE=S10b`, a hand-applied patch forces the candidate check at
  `GhostPlaybackEngine.SectionPositioning.cs:118` to true for every recording (so each
  relative section plays from its body-fixed copy when it has one); a test logs, every
  frame of the contact window, the world distance between the two docking ports (part
  persistent ids from the fixture) or between the kerbal and the lander hatch, for the
  normal and the flattened playback.
- **Procedure:** fixture `bdock-recorded` (docking) and `eva2-lko-crewed` (EVA) on the spike
  instance; watch each contact twice (normal, flattened), the fixture's own ghosts through
  the existing single-player Watch (no rival watching, which waits with P3b);
  `CaptureScreenshot` at contact.
- **Pass:** flattened port-to-port distance within 0.5 m of the normal playback's at
  contact and frame-to-frame jitter under 0.05 m; no visible gap in screenshots at 10 m
  camera distance.
- **Fallback:** drift too large: a small anchor resolver over one player's own flights
  (rivals' flights resolve their anchor inside the same player's tree), or a general
  anchor resolver (size L, raised in the report).
- **Artifacts:** distance CSVs, contact screenshots.
- **Duration:** half a day of agent work, 1 hour on the PC.
- **Proof:** report.
- **Registers:** report folder only.
- **Size:** S. **Depends on:** S10a. **PC:** yes. **Risk:** medium; the forced path may
  hit a section the production code never sends there and break for an unrelated reason,
  which the normal run beside it separates.

### S11 Ghost cost per frame at race scale (new)

- **Question:** what N ghosts cost per frame in flight and map view, so R3W-14 (A5) can set
  the cap of its ghost budget for "up to three more players' worth of ghosts" (15.13
  per-frame row). Rivals are seen on the map, in the Tracking Station and as ghosts nearby;
  watching a rival flight is deferred with P3b, so no step here uses the Watch camera.
- **Change:** test `GhostCostSweep` in `Source/Parsek/InGameTests/Spikes/S11/SpikeS11Cost.cs`: with
  synthetic recordings injected into a copy save (`InjectAllRecordings` pattern, into the
  spike instance's save only), measures mean and p99 frame time with 0, 8, 16, 32 and 64
  ghosts visible near the camera and in map view, plus the first-open time of one
  trajectory sidecar (the lazy open of 7.6) on the main thread.
- **Procedure:** owner's normal graphics; 600 frames per step; nothing else running.
- **Pass:** a measuring spike: the report gives ms per ghost (slope) and the first-open
  time; the cap itself is set in R3W-14 from these numbers.
- **Fallback:** none.
- **Artifacts:** cost CSV.
- **Duration:** half a day of agent work, 1 hour on the PC.
- **Proof:** report.
- **Registers:** report folder only.
- **Size:** S. **Depends on:** S0. **PC:** yes. **Risk:** low.
- **Result (2026-12-23, branch `mp/spike-s11`, never merged):** copies of a 73-part Kerbal X 80 m apart beside the
  player, 600 frames a step, 1280x720 at the lowest quality preset, Ryzen 7 9800X3D and RTX 5080. One or two
  other games ran meanwhile (the two empty steps read 2.4 and 4.5 ms).

  | Ghosts | Frame in flight, ms (mean / p99) | Frame in the map | Parsek's own step |
  | --- | --- | --- | --- |
  | 0 | 2.4 / 4.9 | 3.3 | 0.0 |
  | 8 | 5.3 / 10.1 | 6.2 | 2.1 |
  | 16 | 9.8 / 16.6 | 11.0 | 4.8 |
  | 32 | 21.2 / 30.3 | 20.1 | 12.6 |
  | 64 | 42.9 / 54.9 | 41.2 | 28.1 |

  - About 0.6 ms a ghost, the map no cheaper than the flight view. 60 frames a second end at about 24 to 26
    ghosts near the player: R3W-14's cap is 24. A slower PC or higher settings end sooner.
  - The step per ghost grows with their number (0.26 ms at 8, 0.44 at 64); the cause is not looked for
    (todo MP-GHOST-STEP-GROWS).
  - The first open of a file is one small step a frame since R3W-10, the longest 4.2 ms.

### S12 Hashing and signing inside KSP's Mono (new, optional)

- **Question:** does `System.Security.Cryptography` SHA-256, `RSACryptoServiceProvider`
  and `ECDsa` work in KSP 1.12.5's Mono, how fast, and is the key container writable.
  Only R7 (signed standings) waits on it.
- **Change:** test `CryptoProbe` in `Source/Parsek/InGameTests/Spikes/S12/SpikeS12Crypto.cs`:
  SHA-256 of 1 MB and 10 MB buffers; RSA 2048 and ECDsa P-256 key creation, sign and verify of a 1
  KB blob; export and import of the key as XML / parameters; each wrapped so a
  `PlatformNotSupportedException` is logged, not thrown.
- **Procedure:** rides in the S10b session on day 4 (session C4), after S10b's runs; it is a
  10 minute check and needs no file or sync setup, so it no longer waits for S8b, which
  runs last.
- **Pass:** SHA-256 over 10 MB under 100 ms; at least one signing algorithm creates,
  signs, verifies and round-trips its key with no exception.
- **Fallback:** a managed implementation shipped in the mod (R7 sizes it).
- **Artifacts:** results lines in `<umbrella>/logs/spikes/S12/<date>/`.
- **Duration:** 2 hours of agent work, 10 minutes on the PC.
- **Proof:** a short report of its own.
- **Registers:** report folder only.
- **Size:** S. **Depends on:** S0. **PC:** yes. **Risk:** low.

### S13 Close-out: results into the design

- **Change:** one docs pull request against `multiplayer` from a fresh worktree off
  `origin/multiplayer` (README rule 10): design section
  12 "Still to prove" cells replaced by each spike's verdict and report link; the 7.3 site
  table rows from S1b and S4a; the 7.4 colors from S3; the 7.12 tool list from S9, with
  the milestone completions S9 found a mod cannot observe listed as out of reach; the
  15.13 budget numbers from S5 and S11 (the 15.9 decision waits for S8, which runs last
  and writes it with S8b's report); every correction of
  section 9 below that a spike confirmed. Notes that the spike branch stays unmerged.
- **Proof:** the reports it links exist; `test_doc_spec_sync.py` (it reads `docs/dev`)
  stays green.
- **Registers:** design doc; `scripts/build-design-pdfs.py` rerun if the design is in its
  `DOCS` table.
- **Size:** S. **Depends on:** every spike report of the day plan (S0 to S12 except S8a and
  S8b, which run last). **PC:** no.
- **Risk:** low; docs only.

## 5. Parallel tracks

Sessions (one KSP process each, on the spike instance unless named):

| Session | Spikes | Game | Notes |
|---------|--------|------|-------|
| A | S10a (fixtures), S1b tooling PR, KSCSwitcher source read | none | agent work |
| B | S1b scan | spike-r0, kRPC | needs one kRPC port pair (spike-r0's 50140 / 50141: `--rpc-port 50140 --stream-port 50141`) |
| C1 | S4a, S4b, S5 (done 2026-12-22); S2 | a leased `stock-tree` copy | Space Center and flight |
| C2 | S6 (done 2026-12-22), S9 (done 2026-12-23); S7 | second copy (spike-r0-nodlc is fine; S6 lane can use any, except step (f), which runs on spike-r0-content, a `stock-tree` copy) | no kRPC needed; seam only |
| C3 | S3 | spike-r0 then spike-r0-nodlc | needs both instances |
| C4 | S10b with S12, S11 | spike-r0 | frame-cost sessions run with nothing else open |
| D (last) | S8a, then S8b | none for S8a (the owner's PC and its sync clients); spike-r0 for S8b | after the end-to-end race on a plain folder; S8b is a frame-cost session |

Which run at the same time on two or three game copies:

- B (kRPC) on one copy while C2 (seam, no kRPC) runs on another. Two kRPC sessions cannot
  share one port pair, so at most one kRPC session at a time unless the second copy's
  `settings.cfg` is stamped with its own pair, the way `run.py` stamps a slot.
- C1 and C2 on two copies (S4a is done).
- Never in parallel: S8b and S11. Their numbers need an otherwise idle PC.
- The harness machine lock covers `run.py`, `provision.py` and `harness/tools/parallel_runner.py`,
  and slot children hold slot locks (`automation/.ksp-slot-<slot>.lock`); spike sessions launched by
  hand take neither, so the owner does not run a harness tier while a spike session runs (the zombie
  preflight would refuse it anyway while a KSP process is alive).

Agent work in parallel (different files on the spike branch, so no conflicts):
`InGameTests/Spikes/S2`, `S3`, `S4`, `S5`, `S6`, `S7`, `S8`, `S9`, `S10`, `S11`, `S12` are separate
folders. Hot files: `Source/Parsek/InGameTests/Spikes/SpikeArming.cs` (S0 only; every spike
registers its patches through one list there, so S0 lands first and each spike adds one line);
`harness/tools/kerbin_equator_scan.py` (S1b alone, on `multiplayer`).

Order that unblocks the most downstream planning:

1. Done 2026-12-22: S0, S4a, S4b, S5, S6, unattended, in about an hour of flights.
2. S2 with its step 4. S9 is done (2026-12-23).
3. Then S1b (before R2-12 pins the site numbers), S7, S3.
4. Then S10b with S12, S11 and the owner-saves half of S10a.
5. Then S13.

About 12 hours on the PC are left by the Duration lines. The first four spikes took a small part of
theirs, because they ran as unattended lanes; writing the rest that way is worth the agent time.

**S8 runs last.** The owner's instruction (2026-11-14, on question 10.1 / Q-03): "leave this
at the end, its an external dependency". S8a and S8b leave the day plan and become the last
piece of the plan, run after the race works end to end on a plain shared folder (a local or
network folder with no sync program): the two-saves lane RACE-6 (T-28) is that proof.
Question 10.1 is asked only when S8 is about to run. Until then the race builds the
main-thread form with the design's default poll numbers, and what waits on S8 moves with it:
R3E-23 (the copy worker, also gated on question Q-18) and R6-10 (poll tuning). S8 adds about
3 hours on the PC (S8a 2 h with no KSP, S8b 1 h).

S4a, S4b and S5 came first (full review, 2026-12-22), because moving the space center was the one
part of the race with no agreed second choice. It works. S6 followed the same day and works too, so
R1's screens wait for no spike. S9 is done, so the A3 capture (R3E-09)
waits for no spike either. S7 runs after S4b, which its last step needs.

## 6. Tests and proof

### 6.1 Unit tests

None on `multiplayer`. The spike branch carries one manual xUnit test (S10a) that skips unless
its env var is set, and the S1b tooling PR extends the scan tool's `--selftest`.

### 6.2 In-game tests

Categories `SpikeS2`, `SpikeS3`, `SpikeS4`, `SpikeS5`, `SpikeS7`, `SpikeS8`, `SpikeS9`,
`SpikeS10`, `SpikeS11`, `SpikeS12`, all `AllowBatchExecution = false`, run one at a time
through Ctrl+Shift+T or the `RunTests` seam verb; results land in
`parsek-test-results.txt`, copied to the spike's raw folder. They exist only on the spike
branch, so no committed batch tally moves (the hlib tally gate reads the committed specs of
`multiplayer`).

### 6.3 Harness

The spike lanes exist on the spike branches only (`SPIKE-S4A-WAYS` to `S6-CONTENT`; the planned
`SPIKE-S6-mark-survives` was not needed). S1b uses the
existing scan tool. Nothing lands in `harness/scenarios/` on `multiplayer`.

What needs the owner's PC: every spike except S10a over committed fixtures and the S1b
tooling PR. S8a (run last) needs the PC and its sync clients but no KSP.

### 6.4 Spike report template

One page, `docs/dev/research/mp-spike-<Sx>-<YYYY-MM-DD>/README.md`:

```
# Spike <Sx>: <question in a few words> (<YYYY-MM-DD>)

Verdict: PASS | FAIL | PARTIAL. One sentence.

## Question
<the question from r0-spikes.md, verbatim>

## Decides
<design section and the downstream task ids that waited>

## Build
spike/mp-r0 at <sha>; deployed DLL sha256 <hash>; instance <spike-r0 | spike-r0-nodlc>;
KSP 1.12.5, DLCs <yes/no>, mods <list from the instance manifest>

## Procedure as run
<numbered steps; any change from the plan says why>

## Measurements
| Measure | Value | Pass number | Result |
|---------|-------|-------------|--------|

## What the design must change
<section, old wording, new wording; or "nothing">

## Fallback taken
<none, or which one and why>

## Raw artifacts
<umbrella>/logs/spikes/<Sx>/<YYYY-MM-DD>/ (list the files); curated files in this folder

## Follow-ups
<new todo or owner question, if any>
```

## 7. Gates and registrations

- Architecture map, layers, forbidden edges, lifetimes, headless pins: not touched on
  `multiplayer`. On the spike branch the `InGameTests/Spikes/` files are placed in the InGameTests
  module by their first folder (no `modules.toml` edit), but the lifetime gate would red on
  `SpikeArming`'s statics; the branch never
  opens a pull request, so CI never runs on it. Nothing from it is merged.
- Grep-audit gates: the background-thread gate (`scripts/grep-audit-background-threads.ps1`)
  would red on S8b's thread; it is a spike-branch-only fact, recorded in the S8 report as
  "the real copy worker needs one allowlist line and the owner's yes".
- Save format: no change. The S6 mark lives only in a hand-staged spike save.
- GUI gates: no change on `multiplayer`. S6's windows exist only on the spike
  branch; the real ones are R1's and carry the GUI registrations of 15.14.
- S1b tooling PR: `harness/README.md` tool section in the same PR; no CHANGELOG entry
  (no player-visible change); no todo item.
- Docs: each report is its own docs-only pull request (no review cycle needed per
  CLAUDE.md); S13 updates the design doc and reruns `scripts/build-design-pdfs.py` if the
  design is listed there.
- No CHANGELOG, todo, CLAUDE.md or `design-gui-inventory.md` change in R0.

## 8. Risks

- The spike DLL is deployed to the dev install by accident (a `dotnet build` from the
  spike worktree's `Source/Parsek` deploys). Mitigation: build with
  `-p:SkipKspDeploy=true` and copy to `automation/spike-r0/` by hand; S0's proof greps the
  dev install's DLL for `PARSEK-SPIKE-R0` and expects zero.
- The no-DLC copy deletes the dev install's DLC through the junction. Mitigation: the exact
  `rmdir` command and the check after it (S0).
- Spike sessions and harness runs collide on one PC. Mitigation: section 5 (no tier while
  a spike session runs; kRPC one at a time).
- KSPCommunityFixes changes a stock behaviour a spike measures (save writing).
  Mitigation: S6 runs with and without it; other spikes record the mod list in the report.
- A spike passes on low graphics and fails on the owner's normal settings. Mitigation: the
  spike profile drops the graphics overrides; frame-cost spikes record the settings.
- (Did not happen, 2026-12-22: the scene request is early enough.) S4b works only from a hook Parsek
  does not own, so R2 needs a different design.
- A spike's numbers are read from the wrong DLL. Mitigation: every report names the
  deployed DLL hash pinned in S0's procedure.
- Survey coordinates drift from S1b's final rows after other spikes ran at the provisional
  site. Mitigation: S2, S5 and S7 rely on relative offsets, not on the exact site; S13
  records the final coordinates once.

## 9. Corrections and gaps

1. **Gravity is not a `CheatOptions` switch.** 7.12 lists "hack gravity" with the stock
   cheat options; `CheatOptions` has no such field (3.3). It is the `HackGravity` widget's
   state, which Parsek already reads (`GravityHackDetector.cs:81`). The plan assumes the
   widget read.
2. **Debug actions complete milestones outside flights.** `MaxProgression`, the console's
   `b4d455` and the legacy cheat window reach `ProgressNode.CheatComplete()`, which calls
   `ProgressNode.Complete()` (3.3). The design is silent; a world-first recorded this way
   could be credited to whatever flight A3 names as covering it. S9 measures whether it
   fires the normal events; A3 must classify it. Owner question 10.3. Settled: owner
   decision D3 (design 13.A) means no score; R3E-09 records a save-level debug-completion
   fact for each completion S9 shows observable, the standing carries it (`DISCLOSURE`
   rows `DEBUG_COMPLETION`, `Standing.DebugCompletions`), R6-01 drops those rows and marks
   the player `DebugCompleted`, and the rest go to 7.12 as out of reach (OV-34). Answered 2026-12-23:
   every such completion is seen, at `ProgressNode.CheatComplete`, and there is no rest.
3. **No stock "fill resources" debug action was found** among the 1.12.5 cheat types (3.3),
   though 7.12 lists one. The plan assumes it does not exist; S9 pressed no such tool.
4. **7.12 misses tools.** `IgnoreEVAConstructionMassLimit`, `IgnoreKerbalInventoryLimits`,
   `IgnoreAgencyMindsetOnContracts`, `MiddleMouseClickSetPosition`, max tech, max
   facilities, max XP, repair, the console's direct `funds` / `science` / `reputation`
   sets, the Physics, Difficulty, Kerbal and contract-tool screens, comets and the object
   thrower (3.3). S9 saw all of them but the comets, whose page its copy lacked.
5. **The survey cannot give the site table.** No fine grid covers 106.7E's surroundings
   fully or any point near -162.3, the fine step is about 262 m, and no row is the KSC
   latitude (3.1). S1b scans at about 40 m on the KSC row (agrees with `r2-sites.md`
   item 11).
6. **Survey biome data is unverified.** The survey README itself calls `biomes.csv`
   unreliable, and states that stock Kerbin has no Badlands biome, which I could not
   confirm from the DLL (biome names live in the planet's config, not the code). kRPC's
   `biome_at` may differ from stock `ScienceUtil.GetExperimentBiome` (radians, 3.3). The
   plan takes biomes from the stock function in game (S2), never from the survey.
7. (Answered 2026-12-22: identical to the last bit.) **"Sample heights on two machines"** (section 12,
   S5) is planned as two processes on one PC; heights are a function of the same data and code. A second
   machine is a cross-check when a second tester exists, not a gate. Settled: two processes on one PC
   gate it; R2-02 takes that reading (DC-091).
8. **"The KSC area biome is in the biome map"** (section 12) is a hypothesis: the KSC
   science names may come from tagged colliders (`SetLandedAt`) and mini-biomes rather than
   the map. S2 measures both; R2-09 and R2-10 wait on it.
9. **Two spawn-point classes.** The 7.3 moving checklist says "launch site spawn points";
   stock has `LaunchSite.SpawnPoint` and `PSystemSetup.SpaceCenterFacility.SpawnPoint`,
   each caching lat / lon / alt (3.3). Only the second belongs to the KSC and moves with it
   (`SetSpawnPointsLatLonAlt`); S4b's launch points were right to 1.35 m with it.
10. **The plaque dialog takes supplied text.** `FlagPlaqueDialog.Spawn(siteName,
    plaqueText, onDismiss)` is public static (3.3), so S7 is smaller than section 12
    suggests. Settled for the model half: the flag part has no mesh file, so S7 builds the
    replica through `FlagDecalBackground` or from a real flag vessel, never from a prefab
    model (OV-55). Reversed 2026-12-22: the part has a model and S7 clones it.
11. (Settled 2026-12-22 by the decompile, 3.3: every one of these paths keeps the node.) **S6
    as written covers stock only.** Parsek itself rewrites saves (rewind save copies,
    the Discard Re-fly persistent.sfs write, the crash reconcile). S6 checks those too.
12. **15.13 costs have no spike except S5.** S11 measures per-ghost frame cost and the
    lazy first open.
13. **The signing proof of section 12's last row has no spike id.** S12 (optional).
14. **The scan tool's "KSC centre" is the pad-runway midpoint**
    (`kerbin_equator_scan.py` KSC_CENTER), not the KSC `PQSCity` origin that a move uses.
    The site table offsets come from S4a's measured origin.
15. **The slim suit's DLC home is not proven.** 7.4 says look 1 (slim) needs nothing; the
    slim EVA parts exist by name, but which GameData folder ships them is not in the DLL.
    S3 checks on the no-DLC copy.
16. **Reference DLL path.** `CLAUDE.md` names `/workspace/ksp-refs`; this session found
    the references at `/home/user/ksp-refs`. The decompile facts of 3.3 come from there.

## 10. Questions for the owner

1. **Which sync clients should S8 measure?** Deferred by the owner (2026-11-14): "leave this
   at the end, its an external dependency". Asked only when S8 is about to run, last in the
   plan (section 5, "S8 runs last"). The answer decides whether the race's
   background copy needs its own thread. Options: (a) OneDrive only; (b) OneDrive plus
   Dropbox or Google Drive, plus an unreachable network share; (c) every client you use.
   Recommendation: (b); friends will use a mix, and the unreachable share is the worst
   case. The S8 result is also the input to `r3-export-and-exchange.md` question 2 (the
   copy worker, R3E-23): one decision, not two (OV-58).
2. **May the spikes use their own KSP copy?** S0 provisions `automation/spike-r0/` and a
   copy without the DLCs, so the dev install and the harness instances stay as they are.
   Options: (a) yes; (b) run spikes in the dev install. Recommendation: (a); it costs about
   one hour once and keeps your own game clean. Answered 2026-11-16 by the owner: (a), the
   spikes run on their own separate game copies, not on the dev game and not on the harness
   copies.
3. **A milestone completed with the debug menu (Max Progression, the console's
   b4d455):** should the race (a) drop those completions from the board and mark the
   player as having used debug tools, (b) only mark the player, or (c) ignore it?
   Recommendation: (a); otherwise a debug click can take every world-first at once.
   Settled by owner decision D3 (design 13.A, a debug tool means no score): (a). What remains
   was S9's finding of which completions a mod can observe (OV-34): all of them (2026-12-23).
4. **Keep the spike branch?** Options: (a) push `spike/mp-r0` to GitHub as a record, never
   merged and never opened as a pull request; (b) keep it local only. Recommendation: (a);
   the reports cite its commits. Answered 2026-11-16 by the owner: (a), the branch is pushed
   to GitHub and kept there, never merged; it exists as `spike/mp-r0`, cut from
   `multiplayer`.
