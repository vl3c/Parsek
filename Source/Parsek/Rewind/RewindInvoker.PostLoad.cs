using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Parsek
{
    // The post-load phase: ConsumePostLoad, the abandoned restore attempt discard and the flight-ready probe, deferral and wait coroutine.
    internal static partial class RewindInvoker
    {
        // One-shot automation fault (InvokeRewind reflyFault=ship-missing, todo
        // REFLY-FAILED-KEEPS-THE-OLD-WORLD's live proof): the next Re-Fly waits for a ship no save
        // holds, as it does when KSP does not load the slot's own. Taken by that Re-Fly's post-load
        // phase, dropped when the Re-Fly does not start. Only an armed command seam arms it.
        private const uint MissingShipPid = uint.MaxValue;
        private static bool automationShipMissing;

        /// <summary>Arms the fault above. Refused (Warn, false) unless the seam is armed.</summary>
        internal static bool ArmAutomationShipMissingFault(bool seamArmed)
        {
            if (!seamArmed)
            {
                ParsekLog.Warn(InvokeTag, "Ship-missing fault arm refused: the command seam is not armed");
                return false;
            }
            automationShipMissing = true;
            ParsekLog.Info(InvokeTag, "Ship-missing fault armed: the next Re-Fly's ship never loads");
            return true;
        }

        internal static bool TakeAutomationShipMissingFault()
        {
            bool taken = automationShipMissing;
            automationShipMissing = false;
            if (taken)
                ParsekLog.Info(InvokeTag, "Ship-missing fault taken: this Re-Fly waits for a ship that is not in the save");
            return taken;
        }

        // The slot's ship is known by its own id or by its root part's (SelectedSlotVesselIsPresent): neither may match.
        internal static ReFlySlotPidSets OfAShipNoSaveHolds(ReFlySlotPidSets slot)
        {
            slot.SelectedVesselPids = new HashSet<uint> { MissingShipPid };
            slot.SelectedRootPartPids = null;
            return slot;
        }

        internal static void ConsumePostLoad(ConfigNode loadedScenarioNode = null)
        {
            if (!RewindInvokeContext.Pending)
                return;

            string sessionId = RewindInvokeContext.SessionId;
            RewindPoint rp = RewindInvokeContext.RewindPoint;
            ChildSlot selected = RewindInvokeContext.Selected;
            ReconciliationBundle bundle = RewindInvokeContext.CapturedBundle;
            bool hasBundle = RewindInvokeContext.HasCapturedBundle;
            string tempPath = RewindInvokeContext.TempQuicksavePath;
            int slotIdx = selected?.SlotIndex ?? -1;

            ParsekLog.Info(InvokeTag,
                $"ConsumePostLoad begin: sess={sessionId} rp={rp?.RewindPointId ?? "<null>"} " +
                $"slot={slotIdx}");

            if (rp == null || selected == null)
            {
                ParsekLog.Error(InvokeTag,
                    "ConsumePostLoad: context missing rp or slot — aborting");
                ShowUserError("Rewind failed: invocation context corrupted");
                ReFlyReturnSave.AskForReturn();
                TryDeleteTemp(tempPath);
                RewindInvokeContext.Clear();
                ReturnOnceTheFlightHasLoaded();
                return;
            }

            // Step 1: reconcile. Runs now — it only touches scenario state and
            // does not depend on FlightGlobals.Vessels being populated.
            // Rec-1 (logistics<->time-rewind determinism): pass the POST-LOAD live UT
            // (= the loaded quicksave UT, computed just below) as the route-row retire
            // cutoff so abandoned-future free-standing route ledger rows are dropped here
            // (SUCCESS path only) — NOT rp.UT, which is a frame too early (see the inner
            // comment / edge-case finding #4). The failed-load rollback (TryRestoreBundle)
            // uses the parameterless overload, so it retires nothing and the pre-rewind
            // ledger is restored intact.
            // Rec-1's route-retire cutoff, hoisted so the #15 resurrected-recovery
            // retirement downstream reuses the identical value rather than recomputing a
            // slightly different one after the onFlightReady deferral.
            double liveUTForCutoff = SafeNow();
            double retireCutoffUT = liveUTForCutoff > 0.0 ? liveUTForCutoff : rp.UT;

            // The RP quicksave's own route copy and clock, for the loop-position restore that
            // follows the bundle's route reconcile. A failed read leaves the cursor reset.
            List<Logistics.Route> loadedSaveRoutes = null;
            double loadedSaveUT = double.NaN;
            double loadedClockUT = double.NaN;
            double loadedFloorUT = double.NaN;
            IReadOnlyList<Logistics.RouteEvent> loadedSaveEvents = null;
            if (hasBundle && loadedScenarioNode != null)
            {
                try
                {
                    loadedSaveRoutes = Logistics.RouteStore.ReadSavedCommittedRoutes(loadedScenarioNode);
                    loadedClockUT = KerbalsModule.ReadLoadedSaveUT();
                    // An RP quicksave written inside a go-back rewind's lead-time window carries
                    // that rewind's route state floor: its route copy is as of the floor.
                    loadedFloorUT = Logistics.RouteStore.ReadSavedRouteStateFloorUT(loadedScenarioNode);
                    loadedSaveUT = Logistics.RouteLoadReconcile.ApplyRouteStateFloor(loadedClockUT, loadedFloorUT);
                    loadedSaveEvents = Logistics.RouteEventLog.ReadSavedEvents(loadedScenarioNode);
                }
                catch (Exception ex)
                {
                    loadedSaveRoutes = null;
                    loadedSaveEvents = null;
                    ParsekLog.Warn(InvokeTag,
                        $"ConsumePostLoad: reading the RP quicksave's route copy threw {ex.GetType().Name}: " +
                        $"{ex.Message}; route loop cursors stay reset");
                }
            }

            if (hasBundle)
            {
                try
                {
                    // Rec-1 route-row retire cutoff = the UT the WORLD actually reverted
                    // to (the loaded quicksave's UT), which at this post-load point IS the
                    // live UT — the universe just loaded at it. This is preferred over
                    // rp.UT: rp.UT is captured at RewindPointAuthor.Begin one frame BEFORE
                    // the deferred quicksave save, so it is ~one frame EARLIER than the UT
                    // the .sfs embeds; using it could drop a route row in the
                    // (rp.UT, quicksaveUT] window whose physical effect IS in the reverted
                    // world, which the re-fly would then double-apply (edge-case review
                    // finding #4). Fall back to rp.UT if the live UT is unavailable
                    // (SafeNow returns 0.0 on failure).
                    double liveUT = liveUTForCutoff;
                    ParsekLog.Info(InvokeTag,
                        $"ConsumePostLoad: restoring bundle with route-retire cutoffUT={retireCutoffUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} (liveUT={liveUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, rp.UT={rp.UT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)})");
                    ReconciliationBundle.Restore(
                        bundle, retireCutoffUT, loadedSaveRoutes, loadedSaveUT,
                        loadedClockUT, loadedSaveEvents);
                    // Live-only income (design 3.15 step 9): the bundle was captured before the
                    // invoke, so it brings back the income OnLoad's drop just removed.
                    LiveOnlyIncome.DropAfterReFlyBundleRestore(loadedClockUT, retireCutoffUT);
                    // Only now is every committed mission back in the list, so a dock mark whose
                    // recording is missing really names a docking this load undid.
                    ParsekScenario.ClearDockMarksUndoneByReFlyStart(loadedScenarioNode);
                    if (loadedSaveRoutes != null)
                        Logistics.RouteLoadReconcile.InstallFloorAfterLoad(
                            loadedClockUT, loadedFloorUT, InvokeTag, "ConsumePostLoad");
                }
                catch (Exception ex)
                {
                    ParsekLog.Error(InvokeTag,
                        $"Invocation failed: reconciliation restore threw: {ex.Message}");
                    FailAfterLoad($"Rewind failed: reconcile error ({ex.Message})", retireCutoffUT);
                    TryDeleteTemp(tempPath);
                    RewindInvokeContext.Clear();
                    ReturnOnceTheFlightHasLoaded();
                    return;
                }
            }
            else
            {
                ParsekLog.Warn(InvokeTag,
                    "ConsumePostLoad: no captured bundle — skipping reconciliation");
            }

            // The Re-Fly's holds despawn vessels of the rewind point's world: an earlier
            // Rewind-to-Launch's copy of the same vessel shows another time's shape and orbit.
            ClaimedVesselHoldGhost.DropRewindSaveVessels("refly-start");

            // The pre-rewind flight is gone with the scene: drop a copy-on-write restore
            // attempt it armed (CI-3), after the bundle restore so its purge sticks.
            DiscardRestoreAttemptOfAbandonedFlight(sessionId);

            // Steps 2-5: Strip + Activate + AtomicMarkerWrite + LedgerRecalc.
            // These need FlightGlobals.Vessels populated. During an async
            // SPACECENTER→FLIGHT scene change, ParsekScenario.OnLoad (and
            // thus ConsumePostLoad) fires before KSP has loaded the save's
            // vessels into FlightGlobals — Strip would find zero candidates
            // and the invocation would bail with
            // "Activate failed: selected vessel not present on reload".
            // Defer to GameEvents.onFlightReady (or run now if the scene
            // never unloaded — e.g. synchronous reload tests). The atomic
            // invariant (§2.5: no yield / no await between CheckpointA and
            // CheckpointB) still holds because Strip + Activate +
            // AtomicMarkerWrite still run as one synchronous block when the
            // callback fires.
            //
            // Readiness is asserted against the SELECTED SLOT's pids, not against a
            // non-empty vessel list: the preserved fleet makes Vessels.Count > 0 true
            // before the slot's own vessel exists (#16 item 6).
            ReFlySlotPidSets readinessPids = BuildSlotPidSets(rp, slotIdx);
            if (TakeAutomationShipMissingFault())
                readinessPids = OfAShipNoSaveHolds(readinessPids);
            if (IsFlightReady(readinessPids))
            {
                RunStripActivateMarker(rp, selected, sessionId, slotIdx, tempPath, retireCutoffUT);
                ReturnOnceTheFlightHasLoaded();
            }
            else
            {
                ParsekLog.Info(InvokeTag,
                    $"ConsumePostLoad deferred to onFlightReady: sess={sessionId} " +
                    $"rp={rp.RewindPointId} slot={slotIdx} " +
                    $"selectedSlotUnmapped={readinessPids.SelectedSlotIsUnmapped} " +
                    "(selected slot's vessel not yet present after async scene load)");
                // Pass tempPath separately so the timeout branch in
                // `WaitForFlightReadyAndInvoke` can delete the root-level
                // Parsek_Rewind_*.sfs copy without reaching the action's
                // finally block. Otherwise a catastrophic flight-scene load
                // that never fires onFlightReady would leak the temp file
                // and leave RewindInvokeContext half-cleared.
                DeferUntilFlightReady(
                    () => RunStripActivateMarker(rp, selected, sessionId, slotIdx, tempPath, retireCutoffUT),
                    tempPath,
                    readinessPids,
                    retireCutoffUT);
            }
        }

        /// <summary>
        /// Discards a committed-tree restore attempt still armed when a Re-Fly's rewind point
        /// has loaded. The attempt guards the copy-on-write clone of the flight that was live
        /// before the rewind (<c>ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore</c>);
        /// the rewind replaced that flight, but the attempt is static and outlives the scene.
        /// Left armed it would treat the session tree's committed recordings as the stale
        /// attempt's members, holding back the session's events and writing the attempt's
        /// tree id into every save, so a save-file load re-arms an attempt nobody flies
        /// (CI-3). The clone's post-cutoff
        /// event tails are purged with it, as on every other discard of the clone. No-op when
        /// nothing is armed. Returns true when an attempt was discarded.
        /// </summary>
        internal static bool DiscardRestoreAttemptOfAbandonedFlight(string sessionId)
        {
            string armedTreeId = RecordingStore.CommittedTreeRestoreAttemptTreeId;
            if (string.IsNullOrEmpty(armedTreeId))
                return false;
            ParsekLog.Info(InvokeTag,
                $"ConsumePostLoad: discarding the committed-tree restore attempt of the pre-rewind " +
                $"flight tree={armedTreeId} sess={sessionId ?? "<none>"}");
            // The Re-Fly load reverted KSP to the rewind point: nothing of the attempt stays.
            RecordingStore.DiscardCommittedTreeRestoreAttempt(
                "refly-start: pre-rewind flight abandoned",
                preserveIrreversibleTails: null);
            return true;
        }

        /// <summary>
        /// Readiness gate for the Strip / Activate / Marker critical section.
        ///
        /// <para>
        /// <c>Vessels.Count &gt; 0</c> was a sufficient proxy for "the save's vessels are
        /// loaded" only while a Re-Fly load produced a ONE-vessel world. With the fleet
        /// preserved, the preserved population can be live several frames before the selected
        /// slot's own vessel is, so a non-empty list no longer implies the thing the caller
        /// actually needs; Strip then finds no candidate and the invocation bails with
        /// "Activate failed: selected vessel not present on reload". This now asserts the
        /// SELECTED SLOT specifically, by vessel pid or root-part pid (the same two keys
        /// <see cref="ClassifySlotAffinity"/> matches on).
        /// </para>
        /// <para>
        /// An RP whose selected slot maps no pid at all
        /// (<see cref="ReFlySlotPidSets.SelectedSlotIsUnmapped"/>) keeps the old count-only
        /// answer: there is nothing to assert, and refusing would turn a strip that declines
        /// cleanly into a wait that runs out the deferral budget first.
        /// </para>
        /// </summary>
        private static bool IsFlightReady(ReFlySlotPidSets selectedSlotPids)
        {
            if (FlightReadyProbeOverrideForTesting != null)
                return FlightReadyProbeOverrideForTesting();

            try
            {
                return IsFlightReadyCore(selectedSlotPids);
            }
            catch
            {
                return false;
            }
        }

        // NoInlining keeps the FlightGlobals references out of IsFlightReady's own
        // JIT unit: mono initializes FlightGlobals when compiling a method that
        // calls its statics, and a failed initializer (headless xUnit) would then
        // surface at IsFlightReady's CALLER, outside the try above. Same pattern
        // as RecordingStore.ReadUnityApplicationIsPlayingCore.
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool IsFlightReadyCore(ReFlySlotPidSets selectedSlotPids)
        {
            if (!FlightGlobals.ready) return false;
            var vessels = FlightGlobals.Vessels;
            if (vessels == null || vessels.Count == 0) return false;
            if (selectedSlotPids.SelectedSlotIsUnmapped) return true;

            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null) continue;
                uint rootPartPid = 0u;
                Part root = v.rootPart;
                if (root != null) rootPartPid = root.persistentId;
                if (SelectedSlotVesselIsPresent(v.persistentId, rootPartPid, selectedSlotPids))
                    return true;
            }
            return false;
        }

        private static void DeferUntilFlightReady(
            Action action, string tempPath, ReFlySlotPidSets selectedSlotPids, double retireCutoffUT)
        {
            if (DeferUntilFlightReadyOverrideForTesting != null)
            {
                DeferUntilFlightReadyOverrideForTesting(action, tempPath);
                return;
            }

            // Poll `FlightGlobals.ready` via a coroutine on the living
            // `ParsekScenario` MonoBehaviour. Subscribing to
            // `GameEvents.onFlightReady` directly from this static context
            // crashed inside `EventVoid.EvtDelegate..ctor` with a
            // `NullReferenceException` because KSP derefs `delegate.Target`
            // while building the subscription's internal name and a static
            // method has a null Target. A per-frame poll on the scenario's
            // MonoBehaviour sidesteps the EvtDelegate issue entirely and is
            // still deterministic: it fires on the first Unity frame after
            // `FlightGlobals.ready` plus the SELECTED SLOT's own vessel flips true
            // (a non-empty vessel list is no longer proof of that - see IsFlightReady).
            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario))
            {
                ParsekLog.Error(InvokeTag,
                    "DeferUntilFlightReady: no ParsekScenario.Instance — running action inline (best effort)");
                try { action?.Invoke(); }
                catch (Exception ex)
                {
                    ParsekLog.Error(InvokeTag,
                        $"Inline fallback handler threw: {ex.Message}");
                    FailAfterLoad($"Rewind failed: {ex.Message}", retireCutoffUT);
                    // The action owns its own finally-block cleanup; if it
                    // threw before reaching that block, we still need to
                    // drop the temp file to meet the ConsumePostLoad cleanup
                    // contract.
                    TryDeleteTemp(tempPath);
                    RewindInvokeContext.Clear();
                }
                ReturnOnceTheFlightHasLoaded();
                return;
            }

            scenario.StartCoroutine(
                WaitForFlightReadyAndInvoke(action, tempPath, selectedSlotPids, retireCutoffUT));
        }

        /// <summary>The shortest wait for the selected slot's vessel, in frames and in real seconds.</summary>
        internal const int FlightReadyWaitMinFrames = 300;
        internal const double FlightReadyWaitMinSeconds = 10.0;

        /// <summary>
        /// Whether the wait for the flight is over. Both limits must have passed: 300 frames alone
        /// are 2.5 s on a 120 fps screen, and seconds alone can pass inside one long loading frame.
        /// Pure.
        /// </summary>
        internal static bool IsFlightReadyWaitOver(int frames, double seconds)
        {
            return frames >= FlightReadyWaitMinFrames && !(seconds < FlightReadyWaitMinSeconds);
        }

        /// <summary>Test seam: when non-null, replaces the real clock of the wait for the flight.</summary>
        internal static Func<double> RealtimeSecondsForTesting;

        internal static double RealtimeSeconds()
        {
            return RealtimeSecondsForTesting != null ? RealtimeSecondsForTesting() : RealtimeSecondsCore();
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double RealtimeSecondsCore() => UnityEngine.Time.realtimeSinceStartup;

        /// <summary>
        /// The one exit of a Re-Fly that fails after its save has loaded: tells the player, and
        /// sees to the recalculation a started Re-Fly runs, because the loaded world holds the
        /// rewind point's older career and the game saves it soon after. Unless the marker was
        /// written already (sessionLive in the log line) no session is left to discard (todo
        /// REWIND-FAILURE-LEFTOVERS). Call it before <see cref="RewindInvokeContext.Clear"/>, which
        /// drops the career the recalculation is checked against. Never throws: the caller's
        /// cleanup follows it, then the way back to the game before the Re-Fly
        /// (<see cref="ReturnToGameBeforeReFly"/>) when that game was saved. The recalculation
        /// then waits for that way back and runs only when it fails: checked against a world that
        /// is about to be dropped, it would book the ships launched since as a loss of funds.
        /// </summary>
        private static void FailAfterLoad(string message, double retireCutoffUT)
        {
            ParsekLog.Error(InvokeTag,
                $"Re-Fly failed after its load: sess={RewindInvokeContext.SessionId ?? "<none>"} " +
                $"sessionLive={ParsekScenario.Instance?.ActiveReFlySessionMarker != null} message='{message}'");
            ShowUserError(message);
            if (ParsekScenario.Instance?.ActiveReFlySessionMarker == null)
                ReFlyReturnSave.AskForReturn();
            // The loaded save already lacks the separation's other ships; with no session to
            // replay them, only the replay scope brings them back.
            if (ParsekScenario.Instance?.ActiveReFlySessionMarker == null)
                ParsekScenario.KeepSessionTreeReplaying(
                    RecordingStore.TryFindCommittedRecordingById(
                        RewindInvokeContext.SelectedOriginChildRecordingId)?.TreeId,
                    RewindInvokeContext.RewindPoint?.UT ?? double.NaN,
                    null, duringLoad: false, sessionEnd: "refly-failed-after-load");
            EconomySnapshot? careerBefore = RewindInvokeContext.ReadbackPreRewind;
            recalculationOfFailedReFly = () => RecalculateLedgerAfterInvokeLoad(retireCutoffUT, careerBefore);
            if (ReFlyReturnSave.ReturnAsked)
                ParsekLog.Info(InvokeTag, "Recalculation left out: the game before the Re-Fly is loaded next");
            else
                RunRecalculationOfFailedReFly();
        }

        /// <summary>The recalculation a failed Re-Fly still owes the world it leaves the player in, or null.</summary>
        private static Action recalculationOfFailedReFly;

        private static void RunRecalculationOfFailedReFly()
        {
            Action recalculation = recalculationOfFailedReFly;
            recalculationOfFailedReFly = null;
            try
            {
                recalculation?.Invoke();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(InvokeTag,
                    $"Recalculation after a failed Re-Fly threw {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static System.Collections.IEnumerator WaitForFlightReadyAndInvoke(
            Action action, string tempPath, ReFlySlotPidSets selectedSlotPids, double retireCutoffUT)
        {
            // Bound the wait so a scene-load that never finishes (catastrophic
            // failure) doesn't leak the coroutine; an async load was observed to
            // complete in ~1.4 s.
            double waitStart = RealtimeSeconds();
            int frame = 0;
            while (!IsFlightReadyWaitOver(frame, RealtimeSeconds() - waitStart) && !IsFlightReady(selectedSlotPids))
            {
                frame++;
                yield return null;
            }

            if (!IsFlightReady(selectedSlotPids))
            {
                ParsekLog.Error(InvokeTag,
                    $"Deferred flight-ready wait timed out after {frame} frames and " +
                    $"{(RealtimeSeconds() - waitStart).ToString("F1", CultureInfo.InvariantCulture)} s — rewind aborted " +
                    $"(selected slot's vessel never appeared; selectedSlotUnmapped=" +
                    $"{selectedSlotPids.SelectedSlotIsUnmapped})");
                // The action's own finally block never runs on timeout, so
                // the temp quicksave (Parsek_Rewind_*.sfs at save root) would
                // be orphaned — user-visible clutter and a violation of the
                // ConsumePostLoad cleanup contract. Delete it explicitly
                // before clearing the context.
                FailAfterLoad("Rewind failed: the flight did not finish loading", retireCutoffUT);
                TryDeleteTemp(tempPath);
                RewindInvokeContext.Clear();
                LeaveFailedReFly();
                yield break;
            }

            ParsekLog.Verbose(InvokeTag,
                $"Deferred flight-ready wait completed after {frame} frame(s) — resuming rewind");
            try
            {
                action?.Invoke();
            }
            catch (Exception ex)
            {
                ParsekLog.Error(InvokeTag,
                    $"Deferred flight-ready handler threw: {ex.Message}");
                FailAfterLoad($"Rewind failed: {ex.Message}", retireCutoffUT);
                // If the action threw before reaching its own finally block
                // (e.g., crashed in Strip before the try/finally opened),
                // the temp quicksave is still ours to clean up.
                TryDeleteTemp(tempPath);
                RewindInvokeContext.Clear();
            }
            // The action reports its own failures and returns, so this runs after every end of it.
            LeaveFailedReFly();
        }

        /// <summary>The way out of a Re-Fly that failed after its load; no-op for one that started.</summary>
        private static void LeaveFailedReFly()
        {
            if (ReturnToGameBeforeReFly())
            {
                recalculationOfFailedReFly = null;
                return;
            }
            RunRecalculationOfFailedReFly();
            LeaveFlightWithoutShip();
        }

        internal const string GamePutBackMessage = "Rewind failed: the game is back as it was before the Re-Fly";

        /// <summary>
        /// Puts the game back as it was when the Re-Fly was clicked (todo
        /// REFLY-FAILED-KEEPS-THE-OLD-WORLD): the save made then becomes persistent.sfs again and
        /// the Space Center loads it as a save file, the way stock's quit without saving leaves a
        /// flight. Nothing of the failed Re-Fly's world is committed or saved. False when no return
        /// was asked for, or the file could not be put back: the player then keeps the rewind
        /// point's world. Runs after <see cref="RewindInvokeContext.Clear"/>.
        /// </summary>
        internal static bool ReturnToGameBeforeReFly()
        {
            if (!ReFlyReturnSave.ReturnAsked || HighLogic.LoadedScene != GameScenes.FLIGHT)
                return false;
            if (!ReFlyReturnSave.PutBackAsPersistent())
                return false;
            PreRewindWorldCapture.Drop("the game before the Re-Fly is loaded");
            using (SettledSceneNotices.SceneChangeFollows())
                SettledSceneNotices.Post(GamePutBackMessage, SettledSceneNotices.AfterLoadSeconds);
            ParsekFlight.LoadSpaceCenterFollowingTheSave("failed Re-Fly");
            return true;
        }

        /// <summary>
        /// For a failure inside <see cref="ParsekScenario.OnLoad"/>: the scene is still loading, so
        /// the return waits for the flight, at most as long as a Re-Fly does. No-op unless a return
        /// was asked for.
        /// </summary>
        private static void ReturnOnceTheFlightHasLoaded()
        {
            ParsekScenario scenario = ParsekScenario.Instance;
            if (!ReFlyReturnSave.ReturnAsked)
                return;
            if (object.ReferenceEquals(null, scenario))
            {
                RunRecalculationOfFailedReFly();
                return;
            }
            StartOnScenario(scenario, WaitForFlightAndReturn());
        }

        /// <summary>Test seam: when non-null, takes the return's wait instead of the scenario.</summary>
        internal static Action<System.Collections.IEnumerator> StartReturnWaitForTesting;

        private static void StartOnScenario(ParsekScenario scenario, System.Collections.IEnumerator wait)
        {
            if (StartReturnWaitForTesting != null)
                StartReturnWaitForTesting(wait);
            else
                StartOnScenarioCore(scenario, wait);
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void StartOnScenarioCore(ParsekScenario scenario, System.Collections.IEnumerator wait)
        {
            scenario.StartCoroutine(wait);
        }

        private static System.Collections.IEnumerator WaitForFlightAndReturn()
        {
            double waitStart = RealtimeSeconds();
            int frame = 0;
            do
            {
                frame++;
                yield return null;
            }
            while (!IsFlightReadyWaitOver(frame, RealtimeSeconds() - waitStart)
                && !IsFlightReady(default(ReFlySlotPidSets)));
            LeaveFailedReFly();
        }

        internal const string ShipDidNotLoadMessage = "Rewind failed: the ship did not load, so the flight was closed";

        /// <summary>Test seam: when non-null, replaces the read of the active vessel.</summary>
        internal static Func<bool> NoLiveShipForTesting;

        /// <summary>
        /// Takes the player out of a flight that has no ship after a Re-Fly that failed once its
        /// save had loaded (todo REFLY-FAILED-LEAVES-A-SHIPLESS-FLIGHT): stock's flight scene
        /// throws every frame there. The way out is <see cref="ClaimedPlayerVesselLeave"/>'s: one
        /// message, a save, the Space Center. Runs after <see cref="RewindInvokeContext.Clear"/>
        /// (the next scene's OnLoad would otherwise start the same Re-Fly again). Does nothing while
        /// a Re-Fly session is live or a ship is there to fly: then the pause menu works.
        /// </summary>
        private static void LeaveFlightWithoutShip()
        {
            if (ParsekScenario.Instance?.ActiveReFlySessionMarker != null
                || RewindInvokeContext.Pending
                || HighLogic.LoadedScene != GameScenes.FLIGHT)
                return;
            if (!HasNoLiveShip())
            {
                ParsekLog.Info(InvokeTag, "Failed Re-Fly: the flight has a ship, staying in it");
                return;
            }

            ParsekLog.Warn(InvokeTag, "Failed Re-Fly left a flight with no ship - leaving for the Space Center");
            // Before the save and the load: outside flight a pending tree is committed.
            ParsekScenario.DropResumeCopyOfCommittedTree("failed Re-Fly");
            using (SettledSceneNotices.SceneChangeFollows())
                SettledSceneNotices.Post(ShipDidNotLoadMessage, SettledSceneNotices.AfterLoadSeconds);
            ParsekFlight.SaveAndLoadSpaceCenter(InvokeTag, "reason=failed-refly");
        }

        private static bool HasNoLiveShip()
        {
            if (NoLiveShipForTesting != null)
                return NoLiveShipForTesting();
            Vessel ship = FarWatchPlayerVessel.Resolve();
            return ship == null || ship.state == Vessel.State.DEAD;
        }
    }
}
