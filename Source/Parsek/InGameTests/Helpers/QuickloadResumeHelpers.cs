using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace Parsek.InGameTests.Helpers
{
    /// <summary>
    /// Utility methods for in-game quickload-resume tests (#269).
    /// Wraps KSP's quicksave and stock programmatic quickload path, then
    /// provides polling coroutines for waiting on scene transitions and
    /// recording state.
    /// </summary>
    internal static class QuickloadResumeHelpers
    {
        private const string QuicksaveSlotName = "quicksave";

        /// <summary>
        /// Triggers a stock save to the given slot name. Defaults to the
        /// standard "quicksave" slot used by the quickload-resume tests.
        /// </summary>
        internal static void TriggerQuicksave(string slotName = QuicksaveSlotName)
        {
            string saveName = HighLogic.SaveFolder;
            InGameAssert.IsTrue(!string.IsNullOrEmpty(slotName),
                "TriggerQuicksave failed: slotName was null/empty");

            string result = GamePersistence.SaveGame(slotName, saveName, SaveMode.OVERWRITE);
            InGameAssert.IsTrue(!string.IsNullOrEmpty(result),
                $"TriggerQuicksave failed for '{saveName}/{slotName}'");

            string quicksavePath = GetSavePath(saveName, slotName);
            long quicksaveBytes = EnsureQuicksaveFileReady(
                quicksavePath, saveName, caller: "TriggerQuicksave");
            ParsekLog.Info("TestHelper",
                $"TriggerQuicksave: saved to '{saveName}/{slotName}' ({result}, {quicksaveBytes} bytes)");
        }

        /// <summary>
        /// Saves the live game to the campaign "persistent" slot so a durable marker
        /// written into ParsekScenario is flushed to disk. FIRE-AND-FORGET: unlike
        /// <see cref="TriggerQuicksave"/> it does NOT assert on a non-empty result.
        /// <see cref="GamePersistence.SaveGame"/> returns string.Empty for the
        /// "persistent" slot when the player has autosave disabled
        /// (<c>Game.Parameters.Flight.CanAutoSave == false</c>); that is a no-op, not
        /// a failure, and must NOT throw out of batch capture (it would otherwise
        /// disable the in-memory + disk-.bak isolation too). A no-op simply means
        /// crash reconcile is unavailable this run.
        /// </summary>
        internal static void TriggerCampaignPersistentSave()
        {
            string saveName = HighLogic.SaveFolder;
            if (string.IsNullOrEmpty(saveName))
            {
                ParsekLog.Warn("TestHelper",
                    "TriggerCampaignPersistentSave: SaveFolder null/empty; skipped");
                return;
            }

            string result = GamePersistence.SaveGame("persistent", saveName, SaveMode.OVERWRITE);
            if (string.IsNullOrEmpty(result))
            {
                ParsekLog.Warn("TestHelper",
                    $"TriggerCampaignPersistentSave: SaveGame returned empty for '{saveName}/persistent' "
                    + "(autosave likely disabled) — durable crash marker NOT written this run");
                return;
            }
            ParsekLog.Info("TestHelper",
                $"TriggerCampaignPersistentSave: saved '{saveName}/persistent' ({result})");
        }

        /// <summary>
        /// Triggers a stock load from the given slot name. Defaults to the
        /// standard "quicksave" slot used by the quickload-resume tests.
        /// Uses KSP's stock programmatic flight-resume backend
        /// (FlightDriver.StartAndFocusVessel) instead of directly swapping the
        /// current game and calling LoadScene(FLIGHT).
        /// This destroys the current ParsekFlight instance and creates a new one
        /// after the scene reload. Callers MUST re-query ParsekFlight.Instance
        /// after yielding past this call.
        /// </summary>
        internal static void TriggerQuickload(string slotName = QuicksaveSlotName)
        {
            // Splitting validation from commit lets the batch-baseline-restore
            // flow run its prep wipe BETWEEN them: realise the .sfs into a
            // Game object first, then wipe in-memory state knowing the load
            // is committed-or-imminent, then commit the scene change.
            //
            // CAUTION: LoadAndValidateGameForQuickload is NOT non-destructive
            // -- GamePersistence.LoadGame clears FlightGlobals.PersistentLoaded
            // dictionaries as a stock-KSP side effect, even on validation
            // success. Callers that need a truly non-destructive pre-check
            // (no FlightGlobals mutation, no in-memory state wiped) before
            // any destructive batch work must use ValidateQuicksaveStructure
            // first; this wrapper retains the bundled "load + commit"
            // semantics for non-batch callers that always immediately
            // commit the scene change.
            ValidatedGameLoad load = LoadAndValidateGameForQuickload(slotName);
            CommitValidatedGameLoad(load);
        }

        /// <summary>
        /// Result of the load-and-validate half of a quickload: the .sfs
        /// has been realised into a <see cref="Game"/> object via
        /// <see cref="GamePersistence.LoadGame"/>, the active-vessel index
        /// is in range, and the scene change is ready to commit via
        /// <see cref="CommitValidatedGameLoad"/>. The <see cref="Game"/>
        /// reference is the one that <c>FlightDriver.StartAndFocusVessel</c>
        /// will adopt; do not mutate it between validation and commit.
        /// <para>
        /// This is NOT non-destructive: producing a <see cref="Game"/>
        /// instance requires <see cref="GamePersistence.LoadGame"/>, which
        /// clears <c>FlightGlobals.PersistentLoaded</c> persistent-id
        /// dictionaries as a stock-KSP side effect (verified by KSP
        /// decompilation, 2026-05-10). Callers that need pre-validation
        /// without any KSP-state mutation must use
        /// <see cref="ValidateQuicksaveStructure"/> instead.
        /// </para>
        /// </summary>
        internal struct ValidatedGameLoad
        {
            public Game Game;
            public int ActiveVesselIdx;
            public string SaveName;
            public string SlotName;
        }

        /// <summary>
        /// Result of the truly non-destructive structural pre-check on a
        /// quicksave slot. <see cref="ConfigNode.Load"/> parses the .sfs
        /// without touching <see cref="FlightGlobals"/> or any other live
        /// KSP state -- unlike <see cref="GamePersistence.LoadGame"/>,
        /// which clears FlightGlobals' persistent-id dictionaries before
        /// returning. Used by callers that need to fail-fast on bad slot
        /// shape BEFORE doing any other destructive work (in-memory wipe,
        /// on-disk swap).
        /// </summary>
        internal struct StructurallyValidatedSlot
        {
            public string SaveName;
            public string SlotName;
            public int ActiveVesselIdx;
            public int ProtoVesselCount;
        }

        /// <summary>
        /// Truly non-destructive structural validation of a quicksave
        /// slot. Calls <see cref="ConfigNode.Load"/> (XML parse only;
        /// does NOT call <see cref="GamePersistence.LoadGame"/>) and
        /// verifies:
        /// <list type="bullet">
        /// <item><description>The slot file exists and is non-empty.</description></item>
        /// <item><description>The .sfs parses as a ConfigNode tree.</description></item>
        /// <item><description>The tree has a <c>FLIGHTSTATE</c> node.</description></item>
        /// <item><description>FLIGHTSTATE has at least one VESSEL child.</description></item>
        /// <item><description>FLIGHTSTATE has an <c>activeVessel</c> field whose value is in range against the VESSEL child count.</description></item>
        /// </list>
        /// On failure throws / skips before any KSP state has been
        /// mutated -- in particular, FlightGlobals.PersistentLoaded
        /// dictionaries are NOT cleared (which the heavier
        /// <see cref="LoadAndValidateGameForQuickload"/> call would
        /// have done as a side effect of GamePersistence.LoadGame). Use
        /// this for the fail-closed pre-check before destructive batch
        /// FLIGHT baseline restore work; follow up with
        /// LoadAndValidateGameForQuickload when the .sfs needs to be
        /// realised into a Game object for the scene change.
        /// </summary>
        /// <param name="requireValidActiveVessel">
        /// When true (the FLIGHT-restore default), an out-of-range
        /// <c>activeVessel</c> index skips the restore -- the FLIGHT commit
        /// path (<c>FlightDriver.StartAndFocusVessel</c>) needs a focusable
        /// vessel. Pass false for a non-FLIGHT (Tracking Station / Space
        /// Center) baseline: those scenes return via
        /// <see cref="CommitNonFlightSceneLoad"/> (no vessel focus), and a
        /// save taken there can legitimately carry <c>activeVessel = -1</c>.
        /// </param>
        internal static StructurallyValidatedSlot ValidateQuicksaveStructure(
            string slotName, bool requireValidActiveVessel = true)
        {
            string saveName = HighLogic.SaveFolder;
            InGameAssert.IsTrue(!string.IsNullOrEmpty(slotName),
                "ValidateQuicksaveStructure failed: slotName was null/empty");

            string quicksavePath = GetSavePath(saveName, slotName);
            EnsureQuicksaveFileReady(quicksavePath, saveName, caller: "ValidateQuicksaveStructure");

            ConfigNode root = ConfigNode.Load(quicksavePath);
            InGameAssert.IsNotNull(root,
                $"ValidateQuicksaveStructure failed: ConfigNode.Load returned null for '{saveName}/{slotName}'");

            ConfigNode gameNode = root;
            if (gameNode.GetNode("FLIGHTSTATE") == null)
            {
                ConfigNode wrappedGameNode = root.GetNode("GAME");
                if (wrappedGameNode != null)
                    gameNode = wrappedGameNode;
            }

            ConfigNode flightStateNode = gameNode.GetNode("FLIGHTSTATE");
            InGameAssert.IsNotNull(flightStateNode,
                $"ValidateQuicksaveStructure failed: '{saveName}/{slotName}' has no FLIGHTSTATE node");

            ConfigNode[] vesselNodes = flightStateNode.GetNodes("VESSEL");
            int vesselCount = vesselNodes != null ? vesselNodes.Length : 0;
            InGameAssert.IsTrue(vesselCount > 0,
                $"ValidateQuicksaveStructure failed: '{saveName}/{slotName}' FLIGHTSTATE has no VESSEL nodes");

            int activeVesselIdx = -1;
            if (!flightStateNode.TryGetValue("activeVessel", ref activeVesselIdx))
            {
                InGameAssert.IsTrue(false,
                    $"ValidateQuicksaveStructure failed: '{saveName}/{slotName}' FLIGHTSTATE has no activeVessel field");
            }
            if (requireValidActiveVessel && (activeVesselIdx < 0 || activeVesselIdx >= vesselCount))
            {
                InGameAssert.Skip(
                    $"ValidateQuicksaveStructure skipped: '{saveName}/{slotName}' had invalid activeVesselIdx={activeVesselIdx} " +
                    $"for VESSEL node count={vesselCount}");
            }

            return new StructurallyValidatedSlot
            {
                SaveName = saveName,
                SlotName = slotName,
                ActiveVesselIdx = activeVesselIdx,
                ProtoVesselCount = vesselCount,
            };
        }

        /// <summary>
        /// Loads + validates a quicksave slot. NOT fully non-destructive:
        /// <see cref="GamePersistence.LoadGame"/> is called as part of
        /// validation, and stock KSP's LoadGame clears
        /// <c>FlightGlobals.PersistentLoaded</c> persistent-id
        /// dictionaries as a side effect (verified by KSP decompilation,
        /// 2026-05-10 review of PR #805). On a successful caller-side
        /// chain (validation succeeds → caller commits the scene change),
        /// the dictionaries are rebuilt by OnLoad / scene-load. On a
        /// failure between this call and CommitValidatedGameLoad, the
        /// FlightGlobals dictionaries stay cleared until the user manually
        /// reloads.
        /// <para>
        /// Callers that need fail-fast pre-validation BEFORE any KSP
        /// state mutation should call <see cref="ValidateQuicksaveStructure"/>
        /// first (which uses <see cref="ConfigNode.Load"/> and does NOT
        /// touch FlightGlobals). The current
        /// <c>InGameTestRunner.RestoreBatchFlightBaselineCore</c> path
        /// does that.
        /// </para>
        /// </summary>
        internal static ValidatedGameLoad LoadAndValidateGameForQuickload(string slotName)
        {
            string saveName = HighLogic.SaveFolder;
            InGameAssert.IsTrue(!string.IsNullOrEmpty(slotName),
                "LoadAndValidateGameForQuickload failed: slotName was null/empty");

            string quicksavePath = GetSavePath(saveName, slotName);
            EnsureQuicksaveFileReady(quicksavePath, saveName, caller: "LoadAndValidateGameForQuickload");

            Game game = GamePersistence.LoadGame(slotName, saveName, true, false);
            InGameAssert.IsNotNull(game,
                $"LoadAndValidateGameForQuickload failed: LoadGame returned null for '{saveName}/{slotName}'");
            InGameAssert.IsNotNull(game.flightState,
                $"LoadAndValidateGameForQuickload failed: loaded game for '{saveName}/{slotName}' had null flightState");
            InGameAssert.IsNotNull(game.flightState.protoVessels,
                $"LoadAndValidateGameForQuickload failed: loaded game for '{saveName}/{slotName}' had null protoVessels");

            int activeVesselIdx = game.flightState.activeVesselIdx;
            if (activeVesselIdx < 0 || activeVesselIdx >= game.flightState.protoVessels.Count)
            {
                InGameAssert.Skip(
                    $"LoadAndValidateGameForQuickload skipped: loaded quicksave '{saveName}/{slotName}' had invalid activeVesselIdx={activeVesselIdx} " +
                    $"for protoVessels.Count={game.flightState.protoVessels.Count}");
            }

            return new ValidatedGameLoad
            {
                Game = game,
                ActiveVesselIdx = activeVesselIdx,
                SaveName = saveName,
                SlotName = slotName,
            };
        }

        /// <summary>
        /// Commit half of <see cref="TriggerQuickload"/>: hands the
        /// validated game to <c>FlightDriver.StartAndFocusVessel</c>,
        /// which schedules the FLIGHT scene change. After this returns
        /// the caller should yield to <see cref="WaitForFlightReady"/>;
        /// <c>OnLoad</c> on every ScenarioModule (including
        /// ParsekScenario, which rebuilds RecordingStore + all the
        /// save-scoped Parsek stores from the loaded game) fires during
        /// the scene transition.
        /// </summary>
        internal static void CommitValidatedGameLoad(ValidatedGameLoad load)
        {
            // Stock Bug #4803 late-switch guard (2026-07-10 soft-freeze): arm BEFORE
            // StartAndFocusVessel, which synchronously fires onGameSceneLoadRequested
            // (stock FlightCamera.OnSceneSwitch re-pins the pivot onto the DDOL
            // PSystemSetup root INSIDE this call). A vessel switch landing AFTER this
            // call returns but before the old scene unloads re-parents the pivot under
            // a doomed vessel; while armed, every onVesselChange immediately re-pins.
            // Arming here (not at the call sites) covers ALL commit callers: the
            // runner's batch baseline restores AND TriggerQuickload's quickload-resume
            // tests. The window closes at the new scene's onLevelWasLoaded.
            FlightCameraReloadPin.Arm($"CommitValidatedGameLoad:{load.SaveName}/{load.SlotName}");
            FlightDriver.StartAndFocusVessel(load.Game, load.ActiveVesselIdx);
            ParsekLog.Info("TestHelper",
                $"CommitValidatedGameLoad: loading '{load.SaveName}/{load.SlotName}' via FlightDriver.StartAndFocusVessel(activeVesselIdx={load.ActiveVesselIdx})");
        }

        /// <summary>
        /// Realises a quicksave slot into a <see cref="Game"/> for a NON-FLIGHT
        /// scene restore (Tracking Station / Space Center). Unlike
        /// <see cref="LoadAndValidateGameForQuickload"/>, it does NOT require a
        /// focusable active vessel: a save taken in the Tracking Station can
        /// carry <c>activeVessel = -1</c>, and the non-flight commit
        /// (<see cref="CommitNonFlightSceneLoad"/>) does not focus a vessel.
        /// Like LoadGame everywhere, this clears
        /// <c>FlightGlobals.PersistentLoaded</c> as a stock side effect; the
        /// dictionaries are rebuilt by OnLoad on the imminent scene change.
        /// </summary>
        internal static Game LoadGameForSceneRestore(string slotName)
        {
            string saveName = HighLogic.SaveFolder;
            InGameAssert.IsTrue(!string.IsNullOrEmpty(slotName),
                "LoadGameForSceneRestore failed: slotName was null/empty");

            string quicksavePath = GetSavePath(saveName, slotName);
            EnsureQuicksaveFileReady(quicksavePath, saveName, caller: "LoadGameForSceneRestore");

            Game game = GamePersistence.LoadGame(slotName, saveName, true, false);
            InGameAssert.IsNotNull(game,
                $"LoadGameForSceneRestore failed: LoadGame returned null for '{saveName}/{slotName}'");
            InGameAssert.IsNotNull(game.flightState,
                $"LoadGameForSceneRestore failed: loaded game for '{saveName}/{slotName}' had null flightState");
            return game;
        }

        /// <summary>
        /// Commits a NON-FLIGHT (Tracking Station / Space Center) scene return
        /// for a baseline restore by replaying stock KSP's own in-game load
        /// sequence (decompiled <c>PauseMenu</c> Load button, KSP 1.12.5):
        /// adopt the freshly-loaded game as <c>HighLogic.CurrentGame</c>,
        /// <c>GamePersistence.UpdateScenarioModules</c> it (reconciles the
        /// game's proto-scenario-module list), set its <c>startScene</c> to the
        /// captured scene, then <c>Game.Start()</c> — which runs
        /// <c>CrewRoster.Init</c> + sets <c>Status = ONGOING</c> and dispatches
        /// the scene change (a non-flight <c>startScene</c> resolves to
        /// <c>HighLogic.LoadScene(startScene)</c>; only a FLIGHT start would go
        /// through <c>StartAndFocusVessel</c>, and this helper is non-FLIGHT
        /// only). The destination scene's ScenarioModule.OnLoad (incl.
        /// <c>ParsekScenario</c>) then runs against the in-memory restored game.
        /// <c>GamePersistence.LoadGame</c> (called by
        /// <see cref="LoadGameForSceneRestore"/>) has already cleared the stale
        /// FlightGlobals persistent-id dictionaries.
        /// <para>
        /// We deliberately do NOT use the <c>Game.Updated()</c> + <c>SaveGame</c>
        /// shape of <c>RuntimeTests.TriggerSaveAndExitToSpaceCenter</c>: that
        /// helper operates on the ALREADY-STARTED live game and wants to capture
        /// it. Here <paramref name="game"/> is a fresh, unstarted
        /// <c>LoadGame</c> result, and <c>Game.Updated()</c> (decompiled) does
        /// NOT round-trip the game it is called on — while in a planetarium
        /// scene it rebuilds <c>flightState</c> from the LIVE scene and pulls
        /// <c>scenarios = ScenarioRunner.GetUpdatedProtoModules()</c> (the live
        /// global modules), so it would publish the post-test session, and
        /// re-saving that into <paramref name="slotName"/> would corrupt the
        /// pristine baseline slot for every subsequent restore. The slot is
        /// written once at capture and is only ever READ here (the FLIGHT path
        /// likewise never re-saves it), so this commit leaves it untouched.
        /// We also deliberately do NOT fire <c>onSceneConfirmExit</c> (that
        /// simulates a player-initiated flight exit; this is a programmatic
        /// baseline reload).
        /// </para>
        /// </summary>
        internal static void CommitNonFlightSceneLoad(Game game, string slotName, GameScenes scene)
        {
            InGameAssert.IsNotNull(game, "CommitNonFlightSceneLoad requires a loaded Game");

            HighLogic.CurrentGame = game;
            GamePersistence.UpdateScenarioModules(HighLogic.CurrentGame);
            HighLogic.CurrentGame.startScene = scene;
            // Stock Bug #4803 late-switch guard: the post-test non-flight restore runs
            // FROM a FLIGHT scene (the test flew a vessel; this returns the player to
            // the captured Tracking Station / Space Center), so the same
            // commit-to-unload window exists here: a late vessel switch after
            // Game.Start()'s LoadScene dispatch would re-parent the persistent
            // FlightCamera pivot under a doomed old-scene vessel. The PRIME restore
            // commits from the non-flight scene itself (TS->TS), where the window is a
            // cheap no-op (no vessels to switch to, nothing to pin). Same arm/disarm
            // contract as CommitValidatedGameLoad.
            FlightCameraReloadPin.Arm($"CommitNonFlightSceneLoad:{slotName}->{scene}");
            HighLogic.CurrentGame.Start();
            ParsekLog.Info("TestHelper",
                $"CommitNonFlightSceneLoad: loading '{HighLogic.SaveFolder}/{slotName}' into {scene} "
                + "via HighLogic.CurrentGame.Start() (stock PauseMenu in-game load path)");
        }

        internal static string GetSavePath(string saveName, string slotName)
        {
            return Path.Combine(
                KSPUtil.ApplicationRootPath ?? string.Empty,
                "saves",
                saveName ?? string.Empty,
                (slotName ?? string.Empty) + ".sfs");
        }

        internal static void TryDeleteSaveSlot(string slotName)
        {
            if (string.IsNullOrEmpty(slotName)
                || string.IsNullOrEmpty(HighLogic.SaveFolder)
                || string.IsNullOrEmpty(KSPUtil.ApplicationRootPath))
            {
                return;
            }

            string savePath = GetSavePath(HighLogic.SaveFolder, slotName);
            string savesDir = Path.GetDirectoryName(savePath);

            try
            {
                if (File.Exists(savePath))
                {
                    File.Delete(savePath);
                    ParsekLog.Verbose("TestHelper",
                        $"Deleted temporary save slot '{HighLogic.SaveFolder}/{slotName}'");
                }
            }
            catch (IOException ioEx)
            {
                ParsekLog.Warn("TestHelper",
                    $"Failed to delete temporary save slot '{HighLogic.SaveFolder}/{slotName}': {ioEx.Message}");
            }
            catch (UnauthorizedAccessException accessEx)
            {
                ParsekLog.Warn("TestHelper",
                    $"Failed to delete temporary save slot '{HighLogic.SaveFolder}/{slotName}': {accessEx.Message}");
            }

            // KSP may write a sibling <slot>.loadmeta alongside the .sfs; sweep
            // it too so a test leaves no stray save-slot artifacts behind.
            FileIOUtils.DeleteSaveSidecarLoadMeta(savesDir, slotName, "TestHelper");
        }

        private static long EnsureQuicksaveFileReady(string quicksavePath, string saveName, string caller)
        {
            InGameAssert.IsTrue(!string.IsNullOrEmpty(saveName),
                $"{caller} failed: HighLogic.SaveFolder was null/empty");
            InGameAssert.IsTrue(!string.IsNullOrEmpty(KSPUtil.ApplicationRootPath),
                $"{caller} failed: KSPUtil.ApplicationRootPath was null/empty");
            InGameAssert.IsTrue(!string.IsNullOrEmpty(quicksavePath),
                $"{caller} failed: quicksave path was null/empty for save '{saveName}'");
            if (!File.Exists(quicksavePath))
            {
                InGameAssert.Skip($"{caller} skipped: quicksave file missing at '{quicksavePath}'");
            }

            long quicksaveBytes = new FileInfo(quicksavePath).Length;
            if (quicksaveBytes <= 0)
            {
                InGameAssert.Skip($"{caller} skipped: quicksave file '{quicksavePath}' was empty");
            }
            return quicksaveBytes;
        }

        /// <summary>
        /// Waits until the reloaded FLIGHT scene has a new ParsekFlight instance,
        /// FlightGlobals.ready is true, and FlightGlobals.ActiveVessel is
        /// non-null, or until timeout. Pass 0 when there is no previous
        /// ParsekFlight instance.
        /// </summary>
        internal static IEnumerator WaitForFlightReady(int previousFlightInstanceId, float timeoutSeconds = 10f)
        {
            float deadline = Time.time + timeoutSeconds;
            while (Time.time < deadline)
            {
                var flight = ParsekFlight.Instance;
                int currentFlightInstanceId = flight != null ? flight.GetInstanceID() : 0;
                if (IsReloadedFlightReady(
                    HighLogic.LoadedScene,
                    FlightGlobals.ready,
                    FlightGlobals.ActiveVessel != null,
                    currentFlightInstanceId,
                    previousFlightInstanceId,
                    flight != null && flight.FlightReadyObserved))
                    yield break;
                yield return null;
            }
            string activeVesselName = FlightGlobals.ActiveVessel != null
                ? FlightGlobals.ActiveVessel.vesselName
                : "null";
            var timedOutFlight = ParsekFlight.Instance;
            InGameAssert.IsTrue(false,
                $"WaitForFlightReady timed out after {timeoutSeconds:F0}s " +
                $"(scene={HighLogic.LoadedScene}, flightReady={FlightGlobals.ready}, activeVessel={activeVesselName}, " +
                $"parsekFlight={(timedOutFlight != null ? timedOutFlight.GetInstanceID().ToString() : "null")}, " +
                $"expectedDifferentFrom={previousFlightInstanceId}, " +
                $"onFlightReadyObserved={(timedOutFlight != null && timedOutFlight.FlightReadyObserved)})");
        }

        internal static bool IsReloadedFlightReady(
            GameScenes loadedScene,
            bool flightGlobalsReady,
            bool activeVesselPresent,
            int currentFlightInstanceId,
            int previousFlightInstanceId,
            bool flightReadyEventObserved)
        {
            // Unity GetInstanceID() uses non-zero values for valid objects; 0 is
            // the local sentinel for "no ParsekFlight instance".
            bool replacedFlight = currentFlightInstanceId != 0
                && (previousFlightInstanceId == 0
                    || currentFlightInstanceId != previousFlightInstanceId);
            // flightReadyEventObserved: FlightGlobals.ready goes true before
            // FlightDriver fires GameEvents.onFlightReady, and ParsekFlight's handler
            // for that event resets per-scene state (the post-switch auto-record
            // watch among it). A reload is not "ready" for the next cell until the
            // NEW ParsekFlight instance has seen the event, or the cell's first
            // frames race the reset (H68 / H69, 2026-09-07).
            return loadedScene == GameScenes.FLIGHT
                && flightGlobalsReady
                && activeVesselPresent
                && replacedFlight
                && flightReadyEventObserved;
        }

        /// <summary>
        /// Waits until ParsekFlight has an active recording (IsRecording == true),
        /// or until timeout. Must be called AFTER WaitForFlightReady.
        /// </summary>
        internal static IEnumerator WaitForActiveRecording(float timeoutSeconds = 10f)
        {
            float deadline = Time.time + timeoutSeconds;
            while (Time.time < deadline)
            {
                if (ParsekFlight.Instance?.IsRecording == true)
                    yield break;
                yield return null;
            }
            var flight = ParsekFlight.Instance;
            string activeRecId = flight?.ActiveTreeForSerialization?.ActiveRecordingId ?? "null";
            InGameAssert.IsTrue(false,
                $"WaitForActiveRecording timed out after {timeoutSeconds:F0}s " +
                $"(scene={HighLogic.LoadedScene}, flightReady={FlightGlobals.ready}, " +
                $"parsekFlight={(flight != null)}, isRecording={flight?.IsRecording == true}, " +
                $"hasActiveTree={flight?.HasActiveTree == true}, activeRecordingId={activeRecId})");
        }
    }
}
