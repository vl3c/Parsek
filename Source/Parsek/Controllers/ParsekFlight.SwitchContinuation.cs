using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using ToolbarControl_NS;
using UnityEngine;

namespace Parsek
{
    // Stock-action intent consume, switch continuation segments, missed-switch recovery and no-op
    // segment evaluation.
    public partial class ParsekFlight
    {
        internal struct MissedVesselSwitchRecoveryDiagnosticContext
        {
            public bool IsRecovery;
            public uint ActiveVesselPid;
            public uint RecorderVesselPid;
            public bool HasRecorder;
            public bool RecorderIsRecording;
            public bool RecorderIsBackgrounded;
            public bool RecorderChainToVesselPending;
            public bool ActiveVesselTrackedInBackground;
            public bool ActiveVesselAlreadyArmedForPostSwitchAutoRecord;
            public string ActiveTreeRecordingId;
            public int ActiveTreeBackgroundMapCount;

            internal string BuildRecStateRateLimitKey()
            {
                if (!IsRecovery) return null;

                return string.Format(CultureInfo.InvariantCulture,
                    "missed-vessel-switch|activePid={0}|recorderPid={1}|hasRecorder={2}|rec={3}/{4}|chain={5}|tracked={6}|armed={7}|activeRec={8}|bgCount={9}",
                    ActiveVesselPid,
                    RecorderVesselPid,
                    HasRecorder ? 1 : 0,
                    RecorderIsRecording ? 1 : 0,
                    RecorderIsBackgrounded ? 1 : 0,
                    RecorderChainToVesselPending ? 1 : 0,
                    ActiveVesselTrackedInBackground ? 1 : 0,
                    ActiveVesselAlreadyArmedForPostSwitchAutoRecord ? 1 : 0,
                    string.IsNullOrEmpty(ActiveTreeRecordingId) ? "-" : ActiveTreeRecordingId,
                    ActiveTreeBackgroundMapCount);
            }
        }

        /// <summary>
        /// Stock fires <c>onVesselSwitchingToUnloaded</c> inside <c>FlightGlobals.setActiveVessel</c>
        /// right before it saves and focuses the target by its LIVE index (map Switch-To, the alarm
        /// Jump in FLIGHT, any other caller of that path). Strips the ghost map vessels from the live
        /// list first so that index matches the ghost-free game the reload starts from.
        /// </summary>
        internal void OnVesselSwitchingToUnloaded(Vessel from, Vessel to)
        {
            GhostMapPresence.RemoveAllGhostVesselsBeforeFarSwitch(to);
            // As there: a switch to a ghost is refused elsewhere, and none dies under stock's feet.
            if (to != null && !GhostMapPresence.IsGhostMapVessel(to.persistentId))
                rivalLane?.ClearMapForFarSwitch();
            if (Patches.KonstructionShipyardPatch.NoteBeforeStockSaves(to))
                LeaveRecordedShipyardBeforeStockSaves(to);
        }

        /// <summary>
        /// The base that just built a ship is being recorded, and stock saves and reloads the scene to
        /// give the ship the focus. The reload resumes the tree that save holds, and with the base still
        /// its flown vessel it would wait for the base to come back, which never happens. So the base
        /// goes to the background before the save, as on a switch to a ship in sight; the reload then
        /// resumes the tree around the new ship. Every other far switch settles its recording before it
        /// (MapFocusObjectOnSelectPatch), and never gets here with one running.
        /// </summary>
        internal void LeaveRecordedShipyardBeforeStockSaves(Vessel ship)
        {
            if (activeTree == null || recorder == null || !recorder.IsRecording || recorder.IsBackgrounded
                || recorder.RecordingVesselId == ship.persistentId)
                return;
            if (!CanPreTransitionForVesselSwitch())
            {
                ParsekLog.Warn(ShipyardBuilds.Tag, "The base's recording stays the flown one: a dock, a split or a "
                    + "boarding is still being written; tree=" + activeTree.Id);
                return;
            }
            SplitBrancher.RecordFiredShots("shipyard-build");
            string baseRecordingId = activeTree.ActiveRecordingId;
            MoveLiveRecorderToBackground("OnVesselSwitchingToUnloaded(shipyard)");
            ParsekLog.Info(ShipyardBuilds.Tag, "The base's recording goes on in the background: rec="
                + baseRecordingId + " tree=" + activeTree.Id + " ship='" + ship.vesselName + "'");
        }

        /// <summary>The flown vessel's recorder ends and its recording goes on in the background: the tree
        /// has no flown vessel until something starts one.</summary>
        private void MoveLiveRecorderToBackground(string reason, bool farWatchHandover = false)
        {
            SplitBrancher.EmitPendingSplitBeforeFocusLeaves(reason);
            recorder.TransitionToBackground(farWatchHandover: farWatchHandover);
            HoldFarWatchRunCarry();
            FlushRecorderToTreeRecording(recorder, activeTree);
            CopyRewindSaveToRoot(activeTree, recorder, logTag: reason);

            string oldRecId = activeTree.ActiveRecordingId;
            Recording oldRec = null;
            if (oldRecId != null && activeTree.Recordings.TryGetValue(oldRecId, out oldRec)
                && oldRec.VesselPersistentId != 0)
            {
                activeTree.BackgroundMap[oldRec.VesselPersistentId] = oldRecId;
            }
            activeTree.ActiveRecordingId = null;
            recorder.IsRecording = false;
            uint oldPid = recorder.RecordingVesselId;
            RecordingFinalizationCache cache = oldRec != null
                ? recorder.GetFinalizationCacheForRecording(oldRec)
                : recorder.FinalizationCache;
            recorder = null;
            backgroundRecorder?.OnVesselBackgrounded(oldPid, inheritedFinalizationCache: cache);
        }

        /// <summary>
        /// Primary detection mechanism for vessel switches in tree mode.
        /// Handles the old-vessel transition to background and, when Parsek is idle,
        /// arms the post-switch watcher for the new active vessel instead of starting
        /// immediately on focus change alone. A vessel of a committed tree does not wait for
        /// that watcher when no tree is live: the committed-tree restore of the next frame starts it
        /// (design 5.4 "When recording starts after a switch"). Fires regardless of on-rails state,
        /// unlike OnPhysicsFrame.
        /// </summary>
        internal void OnVesselSwitchComplete(Vessel newVessel)
        {
            bool newVesselIsGhost =
                newVessel != null && GhostMapPresence.IsGhostMapVessel(newVessel.persistentId);
            if (newVesselIsGhost) return;
            // The far-watch camera drone (design-far-watch.md 7.1 step 5): the old recorder
            // still goes to the background, but the drone gets no landed seed, no intent
            // consume, no boarding branch and above all no post-switch auto-record arm.
            bool newVesselIsDrone = newVessel != null && CameraDrone.Is(newVessel);
            uint previousChangePid = lastVesselChangePid;
            lastVesselChangePid = newVessel != null ? newVessel.persistentId : 0u;
            bool newVesselIsFreshEva = newVessel != null && newVessel.isEVA && newVessel.persistentId == freshEvaPid;
            if (!newVesselIsFreshEva && !newVesselIsDrone)
                freshEvaPid = 0u;

            // A switch made in map view: stock's MakeActive can hide the new vessel's map icon
            // until a map toggle (todo SPAWNED-VESSEL-NO-MAP-ICON-AFTER-SWITCH).
            MapViewSwitchRenderState.ApplyAfterVesselChange(newVessel, newVesselIsDrone, "onVesselChange");

            // Physics Range Extender borrows the focus for a far landed ship and gives it back
            // (BorrowedFocus): the player still flies his ship, so nothing of a switch applies. Only
            // a watch's camera goes back to its ghost, which stock's focus change took it from.
            BorrowedFocusSwitch focusChange = BorrowedFocus.OnFocusChanged(newVessel);
            if (focusChange == BorrowedFocusSwitch.Borrowed || focusChange == BorrowedFocusSwitch.Returned)
            {
                watchMode.OnVesselSwitchComplete();
                return;
            }

            if (farWatchRunCarry != null && !newVesselIsDrone)
            {
                if (newVessel == null || newVessel.persistentId != farWatchRunCarry.ShipPid)
                    DropFarWatchRunCarry("another-ship");
                else if (newVessel.loaded)
                    farWatchRunCarry.NoteReturn(
                        Planetarium.GetUniversalTime(), LiveVesselSnapshot.ExtractLiveResourceManifest(newVessel));
            }

            // #267: skip if restore coroutine is mid-yield — it owns activeTree/recorder
            if (restoringActiveTree)
            {
                ParsekLog.Warn("Flight",
                    $"OnVesselSwitchComplete: skipped — restore coroutine in progress " +
                    $"(vessel '{newVessel?.vesselName}')");
                return;
            }

            if (!newVesselIsDrone)
                SwitchContinuation.NoteVesselChange(previousChangePid, lastVesselChangePid);

            LogOnVesselSwitchCompleteRecState(
                "OnVesselSwitchComplete:entry",
                CaptureRecorderState(),
                currentVesselSwitchRecoveryDiagnosticContext);

            SplitBrancher.RecordFiredShots("vessel-switch");

            // Watch mode: re-target camera to ghost — KSP reparents pivot on vessel switch.
            // Don't early-return: tree vessel-switch logic below must still run so that
            // programmatic switches (e.g. docking absorbs a vessel) properly transition
            // the recorder state and background mapping.
            watchMode.OnVesselSwitchComplete();

            // Seed lastLandedUT when switching to a vessel already on the surface.
            // Spawned vessels (from recordings) are created directly in LANDED — no
            // onVesselSituationChange fires, so the settle timer is never initialized.
            // Without this, auto-record fails because settledTime computes as 0.
            if (newVessel != null && !newVesselIsDrone &&
                (newVessel.situation == Vessel.Situations.LANDED ||
                 newVessel.situation == Vessel.Situations.SPLASHED))
            {
                lastLandedUT = Planetarium.GetUniversalTime();
                // Rate-limit per vessel pid: the per-frame missed-switch recovery
                // (Update → ReplayVesselSwitchCompleteForMissedSwitchRecovery)
                // re-invokes this path every frame when the recovery loop is
                // stuck, and the unrate-limited Verbose used to emit ~120 lines
                // per second per landed vessel.
                ParsekLog.VerboseRateLimited("Flight",
                    $"seeded-landed-ut-{newVessel.persistentId}",
                    $"OnVesselSwitchComplete: seeded lastLandedUT={lastLandedUT:F1} (vessel '{newVessel.vesselName}' already {newVessel.situation})");
            }

            if (newVessel == null)
            {
                PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("active vessel became null");
                return;
            }

            // Before the intent consume below, which may restore the vessel's saved flight.
            NoteSwitchBackToFreshRollout(newVessel);

            // A piece that came off a background vessel less than a coalescing window ago is
            // not a background member yet: emit its window so the switch finds its recording.
            backgroundRecorder?.EmitSeparationWindowHoldingChild(newVessel.persistentId, "switch-to-held-piece");
            // Stock moves the focus onto the merged ship in the same call as the dock: its
            // recording is the one the dock starts.
            backgroundRecorder?.CompletePendingMemberDocks("vessel-switch");

            string freshStartParentRecordingId = activeTree != null
                ? activeTree.ActiveRecordingId
                : null;

            // Fix 1 (CRITICAL): Don't interfere with pending merge processing.
            // Dock-induced vessel switches must not arm/start before Update() runs the merge handler.
            if (pendingTreeDockMerge)
            {
                PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("pending tree dock merge");
                return;
            }

            // A claw moves the focus BEFORE the couple when the recorded ship is the one
            // absorbed (a port does it after): keep the recorder live for the OnPartCouple that
            // follows in the same stock call.
            if (recorder != null && recorder.IsRecording && !recorder.IsBackgrounded
                && ClawGrabScope.CoversSwitch(recorder.RecordingVesselId, newVessel.persistentId))
            {
                ParsekLog.Info("Flight",
                    $"OnVesselSwitchComplete: claw grab in progress (recordedPid={recorder.RecordingVesselId}, " +
                    $"newPid={newVessel.persistentId}) - recorder kept for the couple");
                PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("claw grab in progress");
                return;
            }

            // Don't arm/start during pending board merge — the board handler in Update() owns this.
            if (recorder != null && recorder.ChainToVesselPending)
            {
                PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("pending boarding merge");
                return;
            }

            // Boarding detection: onCrewBoardVessel fires before onVesselChange, but no
            // physics frame runs in between — so DecideOnVesselSwitch (in OnPhysicsFrame)
            // never gets a chance to set ChainToVesselPending. Detect this case here and
            // set the flag so HandleTreeBoardMerge runs in Update() (#248).
            if (!newVesselIsDrone
                && recorder != null && recorder.IsRecording
                && pendingBoardingTargetPid != 0
                && recorder.RecordingStartedAsEva
                && newVessel.persistentId == pendingBoardingTargetPid)
            {
                recorder.ChainToVesselPending = true;
                ParsekLog.Info("Flight",
                    $"OnVesselSwitchComplete: detected boarding from EVA " +
                    $"(evaPid={recorder.RecordingVesselId}, targetPid={pendingBoardingTargetPid}) " +
                    $"— set ChainToVesselPending");
                return;
            }

            // If the current recorder is still active (OnPhysicsFrame didn't catch the switch,
            // e.g. because isOnRails was true), transition it to background now
            if (activeTree != null
                && recorder != null && recorder.IsRecording && !recorder.IsBackgrounded
                && recorder.RecordingVesselId != newVessel.persistentId)
            {
                MoveLiveRecorderToBackground("OnVesselSwitchComplete(active)", farWatchHandover: newVesselIsDrone);
                Log($"Tree: onVesselSwitchComplete transitioned old recorder to background");
            }
            // OnPhysicsFrame already backgrounded the recorder (TransitionToBackgroundPending),
            // but Update() hasn't flushed it yet. Flush now so the post-switch watcher can
            // evaluate against committed recorder data and an up-to-date BackgroundMap.
            else if (activeTree != null
                && recorder != null && recorder.IsBackgrounded && recorder.TransitionToBackgroundPending)
            {
                HoldFarWatchRunCarry();
                SplitBrancher.EmitPendingSplitBeforeFocusLeaves("OnVesselSwitchComplete(bg)");
                FlushRecorderToTreeRecording(recorder, activeTree);
                CopyRewindSaveToRoot(activeTree, recorder,
                    logTag: "OnVesselSwitch(bg)");

                string oldRecId = activeTree.ActiveRecordingId;
                Recording oldRec = null;
                uint bgPid2 = 0;
                if (oldRecId != null && activeTree.Recordings.TryGetValue(oldRecId, out oldRec)
                    && oldRec.VesselPersistentId != 0)
                {
                    activeTree.BackgroundMap[oldRec.VesselPersistentId] = oldRecId;
                    bgPid2 = oldRec.VesselPersistentId;
                }
                activeTree.ActiveRecordingId = null;
                RecordingFinalizationCache bgCache2 = oldRec != null
                    ? recorder.GetFinalizationCacheForRecording(oldRec)
                    : recorder.FinalizationCache;
                recorder = null;
                if (bgPid2 != 0) backgroundRecorder?.OnVesselBackgrounded(bgPid2, inheritedFinalizationCache: bgCache2);
                Log($"Tree: onVesselSwitchComplete flushed backgrounded recorder (recId={oldRecId})");
            }

            uint newPid = newVessel.persistentId;

            if (newVesselIsDrone)
            {
                PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("far-watch drone arrival");
                ParsekLog.Info("FarWatch",
                    "OnVesselSwitchComplete: drone arrival dronePid=" + newPid.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    " activeRecId=" + (activeTree?.ActiveRecordingId ?? "<null>") +
                    " recorderNull=" + (recorder == null) +
                    " skipped=landed-seed,intent-consume,boarding,post-switch-arm");
                farWatch?.OnDroneArrival();
                LogOnVesselSwitchCompleteRecState(
                    "OnVesselSwitchComplete:post",
                    CaptureRecorderState(),
                    currentVesselSwitchRecoveryDiagnosticContext);
                return;
            }

            // Phase C consume: validate any armed stock-action intent marker
            // BEFORE the first-modification watcher arms, so a successful
            // immediate-start (committed-clone, BG-member, or standalone
            // continuation) disarms the watcher and the player gets exactly
            // one immediate-start path per UI click. The consume helper
            // returns NoIntent for `[`/`]` cycling, EVA, dock/undock — those
            // continue through the existing arm-decision flow below.
            var consumeResult = SwitchContinuation.TryConsumeStockActionIntent(newVessel);
            if (consumeResult.StartedSegment)
            {
                PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("consumed-by-stock-action-segment");
                LogOnVesselSwitchCompleteRecState(
                    "OnVesselSwitchComplete:post",
                    CaptureRecorderState(),
                    currentVesselSwitchRecoveryDiagnosticContext);
                return;
            }

            bool trackedInActiveTree = activeTree != null
                && activeTree.BackgroundMap.ContainsKey(newPid);
            var armDecision = ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchAutoRecordArmDecision(
                ParsekFlightPostSwitchAutoRecord.ShouldArmPostSwitchAutoRecord(
                    ParsekSettings.Current?.autoRecordOnFirstModificationAfterSwitch != false,
                    IsRecording,
                    hasNewVessel: true,
                    newVesselIsGhost || newVesselIsDrone),
                trackedInActiveTree,
                newVesselIsFreshEva);

            // Bug #585: in-place continuation Re-Fly suppression. When the live
            // marker pins the new active vessel as the in-place continuation
            // target, the restore coroutine fired by OnFlightReady will resume
            // into the marker's recording. Arming the post-switch outsider
            // watcher here would log a misleading "outsider while idle" line
            // and risk a brief race where the watcher's first physics frame
            // captures a baseline before the coroutine binds the recorder.
            // The watcher already gates on IsRecording / restoringActiveTree
            // via EvaluatePostSwitchAutoRecordSuppression, so this is mostly a
            // diagnostics-clarity fix: we explicitly skip arming and log the
            // marker reason so the post-mortem in KSP.log reads as expected.
            if (armDecision != PostSwitchAutoRecordArmDecision.None
                && IsInPlaceContinuationArrivalForMarker(newPid))
            {
                ParsekLog.Info("Flight",
                    $"Post-switch auto-record suppressed: vessel='{newVessel.vesselName ?? "<unnamed>"}' " +
                    $"pid={newPid} reason=marker-in-place-continuation " +
                    $"sess={ParsekScenario.Instance?.ActiveReFlySessionMarker?.SessionId ?? "<no-id>"}");
                RecorderStateLog.RecState("OnVesselSwitchComplete:post", CaptureRecorderState());
                return;
            }

            if (armDecision != PostSwitchAutoRecordArmDecision.None
                && ParsekFlightPostSwitchAutoRecord.IsRepeatedVesselChangeOnThePad(previousChangePid, newPid,
                    onThePad: ParsekFlightPostSwitchAutoRecord.WaitsForItsLaunch(newVessel.situation, newVessel.isEVA),
                    hasActiveTree: activeTree != null))
            {
                ParsekLog.Info("Flight",
                    $"Post-switch watch not armed: vessel='{newVessel.vesselName ?? "<unnamed>"}' pid={newPid} " +
                    "reason=same-ship-on-the-pad (the vessel change names the ship already flown)");
                LogOnVesselSwitchCompleteRecState(
                    "OnVesselSwitchComplete:post",
                    CaptureRecorderState(),
                    currentVesselSwitchRecoveryDiagnosticContext);
                return;
            }

            switch (armDecision)
            {
                case PostSwitchAutoRecordArmDecision.ArmTrackedBackgroundMember:
                    PostSwitchAutoRecorder.ArmPostSwitchAutoRecord(
                        newVessel,
                        "vessel switch to tracked background member while idle",
                        trackedInActiveTree: true,
                        freshStartParentRecordingId);
                    break;

                case PostSwitchAutoRecordArmDecision.ArmOutsider:
                    PostSwitchAutoRecorder.ArmPostSwitchAutoRecord(
                        newVessel,
                        "vessel switch to outsider while idle",
                        trackedInActiveTree: false,
                        freshStartParentRecordingId);
                    break;
            }
            LogOnVesselSwitchCompleteRecState(
                "OnVesselSwitchComplete:post",
                CaptureRecorderState(),
                currentVesselSwitchRecoveryDiagnosticContext);
        }

        internal static void LogOnVesselSwitchCompleteRecState(
            string phase,
            RecorderStateSnapshot snapshot,
            MissedVesselSwitchRecoveryDiagnosticContext recoveryDiagnosticContext)
        {
            if (!recoveryDiagnosticContext.IsRecovery)
            {
                RecorderStateLog.RecState(phase, snapshot);
                return;
            }

            RecorderStateLog.RecStateRateLimited(
                phase,
                snapshot,
                recoveryDiagnosticContext.BuildRecStateRateLimitKey(),
                MissedVesselSwitchRecoveryRecStateIntervalSeconds);
        }

        /// <summary>
        /// Bug #585: returns true when the live <see cref="ReFlySessionMarker"/>
        /// indicates an in-place continuation Re-Fly AND the just-activated
        /// vessel's <c>persistentId</c> matches the marker's active recording.
        /// In that state, post-switch auto-record arming is a no-op at best and
        /// a diagnostics nuisance at worst -- the
        /// <see cref="RestoreActiveTreeFromPending"/> coroutine will bind the
        /// recorder to the marker's recording once <see cref="OnFlightReady"/>
        /// fires.
        /// </summary>
        private bool IsInPlaceContinuationArrivalForMarker(uint newPid)
        {
            return IsInPlaceContinuationArrivalForMarker(
                newPid,
                ParsekScenario.Instance?.ActiveReFlySessionMarker,
                RecordingStore.CommittedRecordings);
        }

        /// <summary>
        /// Pure-static overload for unit testing: caller injects the marker
        /// and committed-recordings list rather than reading from
        /// <see cref="ParsekScenario.Instance"/> + <see cref="RecordingStore.CommittedRecordings"/>.
        /// Use raw committed-recordings read because the marker resolution at
        /// this point is a physical-identity correlation, not a supersede-aware
        /// ERS query (RewindInvoker.cs has the same ERS-exempt pattern in its
        /// FindRecordingById helper).
        /// </summary>
        internal static bool IsInPlaceContinuationArrivalForMarker(
            uint newPid,
            ReFlySessionMarker marker,
            System.Collections.Generic.IReadOnlyList<Recording> committedRecordings)
        {
            if (newPid == 0u) return false;
            if (marker == null) return false;
            // Accept both legacy in-place (active == origin) and the
            // post-#734 fork shape (InPlaceContinuation flag, active != origin).
            // Both keep the player on the SAME physical vessel; the
            // post-switch auto-record arming we want to suppress is the
            // same in either case.
            if (!ReFlySessionMarker.IsInPlaceContinuation(marker))
                return false;
            if (committedRecordings == null) return false;
            for (int i = 0; i < committedRecordings.Count; i++)
            {
                var rec = committedRecordings[i];
                if (rec == null) continue;
                if (!string.Equals(rec.RecordingId, marker.ActiveReFlyRecordingId, StringComparison.Ordinal))
                    continue;
                return rec.VesselPersistentId == newPid;
            }
            return false;
        }

        // ---------------------------------------------------------------------
        // Phase C: stock-action intent consume — validates an armed
        // StockActionIntentMarker on a confirmed focus change, picks one of
        // four entry branches (committed clone, BG member, ended-recording takeover, standalone),
        // mutates the live tree through SwitchSegmentBuilder, arms a fresh
        // SwitchSegmentSession, clears the consumed marker. The
        // OnVesselSwitchComplete and OnFlightReady call sites disarm the
        // first-modification watcher on every Started* route so the watcher
        // doesn't fire a second immediate-start path. See
        // docs/dev/plans/segment-scoped-switch-fly-autorecord.md.
        // ---------------------------------------------------------------------

        /// <summary>
        /// 1:1 mapping from the stock UI action that armed the intent to the
        /// segment session's entry reason. The two enums are kept separate so
        /// the type system reflects "intent fired" vs "session started", but
        /// the value mapping is direct.
        /// </summary>
        internal static SwitchSegmentEntryReason MapIntentActionToEntryReason(StockActionType action)
        {
            switch (action)
            {
                case StockActionType.TrackingStationFly: return SwitchSegmentEntryReason.TrackingStationFly;
                case StockActionType.KscMarkerFly: return SwitchSegmentEntryReason.KscMarkerFly;
                case StockActionType.MapSwitchTo: return SwitchSegmentEntryReason.MapSwitchTo;
                default: return SwitchSegmentEntryReason.MapSwitchTo;
            }
        }

        /// <summary>
        /// Captures an initial boundary <see cref="TrajectoryPoint"/> for the
        /// just-activated vessel at the consume UT, delegating to the
        /// background recorder's well-tested absolute-point capture path.
        /// Returns a minimal stub when <paramref name="vessel"/> lacks a body
        /// (test fixtures, scene-load race) so the helper never throws.
        /// </summary>
        internal static TrajectoryPoint BuildSwitchSegmentBoundaryPoint(Vessel vessel, double ut)
        {
            if (vessel == null || vessel.mainBody == null)
            {
                return new TrajectoryPoint
                {
                    ut = ut,
                    bodyName = vessel?.mainBody?.name ?? "Unknown",
                    recordedGroundClearance = double.NaN,
                };
            }
            return BackgroundRecorder.CreateAbsoluteTrajectoryPointFromVessel(vessel, ut);
        }

        /// <summary>
        /// Pure: the focused pid the stock-action consume's duplicate-same-target guard reads.
        /// 0 (no duplicate) for no session and for the restore's own resumed-spawn session on
        /// the same vessel (<see cref="IsAdoptableResumedSpawnSession"/>), which the click
        /// adopts; otherwise the session's focused pid.
        /// </summary>
        internal static uint ResolveDuplicateGuardFocusedPid(
            SwitchSegmentSession session,
            string activeTreeId,
            string activeRecordingId,
            uint focusedPid)
        {
            if (session == null)
                return 0u;
            if (IsAdoptableResumedSpawnSession(session, activeTreeId, activeRecordingId, focusedPid))
                return 0u;
            return session.FocusedVesselPersistentId;
        }

        /// <summary>
        /// Pure: true when <paramref name="session"/> is the session
        /// <see cref="TryContinueRestoredSpawnInNewSegment"/> armed for the live tree's
        /// current active recording on <paramref name="focusedPid"/>, so a stock Fly /
        /// Switch-To consumed for the same vessel adopts that segment.
        /// </summary>
        internal static bool IsAdoptableResumedSpawnSession(
            SwitchSegmentSession session,
            string activeTreeId,
            string activeRecordingId,
            uint focusedPid)
        {
            return session != null
                && session.EntryReason == SwitchSegmentEntryReason.ResumedSpawnedVessel
                && focusedPid != 0
                && session.FocusedVesselPersistentId == focusedPid
                && !string.IsNullOrEmpty(activeTreeId)
                && string.Equals(session.TreeId, activeTreeId, StringComparison.Ordinal)
                && !string.IsNullOrEmpty(activeRecordingId)
                && string.Equals(session.ActiveSegmentRecordingId, activeRecordingId,
                    StringComparison.Ordinal);
        }

        /// <summary>
        /// Bug 5 (post-#876 playtest 2026-05-17): probes both the direct
        /// <see cref="Recording.VesselPersistentId"/> (live committed vessel)
        /// and <see cref="Recording.SpawnedVesselPersistentId"/> (Parsek-
        /// spawned vessel whose live PID was minted at spawn time and stored
        /// on the committed recording by the spawn-at-end pipeline). The
        /// downstream <see cref="TryRestoreCommittedTreeForSpawnedActiveVessel"/>
        /// pipeline already keys off <c>SpawnedVesselPersistentId</c> via
        /// <see cref="TryFindCommittedTreeForSpawnedVessel"/>, so a positive
        /// answer here lands in the same restore + clone path regardless of
        /// which field matched.
        ///
        /// <para>Before this fix, the lookup checked only
        /// <c>VesselPersistentId</c>, so a Switch-To on a Parsek-spawned
        /// vessel fell through to standalone routing rather than the
        /// committed-clone branch.</para>
        /// </summary>
        internal static bool TryFindCommittedTreeMatchingVessel(uint pid)
            => TryFindCommittedTreeMatchingVessel(pid, null, out _);

        // liveGuid is the focused live vessel's Vessel.id ("N" form, null = unknown). #976-class:
        // the VesselPersistentId branch matches the craft-baked pid, which a relaunch of the same
        // craft reuses, so it additionally requires the same launch (guid). The SpawnedVesselPersistentId
        // branch goes through VesselLaunchIdentity.LiveVesselIsRecordedSpawn: a genuine Parsek
        // spawn pid is KSP-unique and matches on the pid alone, but an adoption stamp
        // (spawned pid == recorded pid) is the craft-baked pid again and needs the same launch.
        // A null/unknown guid falls back to today's pid-only behavior.
        internal static bool TryFindCommittedTreeMatchingVessel(uint pid, string liveGuid)
            => TryFindCommittedTreeMatchingVessel(pid, liveGuid, out _);

        /// <summary>
        /// Single implementation backing both bool overloads. Returns the
        /// matched committed <see cref="RecordingTree"/> via
        /// <paramref name="matchedTree"/> (null when no match), and the bool
        /// result is exactly <c>matchedTree != null</c>. The matching semantics
        /// are identical to the bool overloads: a direct
        /// <see cref="Recording.VesselPersistentId"/> match (gated by
        /// <see cref="VesselLaunchIdentity.LiveVesselIsRecordedLaunch"/> so a
        /// relaunch of the same craft does not collide on the baked pid), plus
        /// the <see cref="Recording.VesselSpawned"/> +
        /// <see cref="Recording.SpawnedVesselPersistentId"/> match through
        /// <see cref="VesselLaunchIdentity.LiveVesselIsRecordedSpawn"/> (a
        /// genuine Parsek spawn pid is KSP-unique; an adoption stamp is the
        /// craft-baked pid and also needs the same launch guid). When several
        /// trees match, the answer is the one the restore goes on in
        /// (<see cref="IsLaterMissionOfVessel"/>), so the switch gates and the
        /// restore never name different missions.
        ///
        /// <para>The out-param overload lets the Map Switch-To Prefix compare
        /// the matched committed tree id against the live active tree id, so a
        /// re-select of the vessel you are already flying (its own committed
        /// clone) does not trigger a pre-switch dialog.</para>
        /// </summary>
        internal static bool TryFindCommittedTreeMatchingVessel(
            uint pid, string liveGuid, out RecordingTree matchedTree)
            => TryFindCommittedTreeMatchingVessel(pid, liveGuid, SafeCurrentUtForResumeAnchor, out matchedTree);

        internal static bool TryFindCommittedTreeMatchingVessel(
            uint pid, string liveGuid, Func<double> readLiveUT, out RecordingTree matchedTree)
        {
            matchedTree = null;
            if (pid == 0u) return false;
            var trees = RecordingStore.CommittedTrees;
            if (trees == null) return false;
            int refusedOtherLaunchStamps = 0;
            bool severalMatch = false;
            for (int i = 0; i < trees.Count && !severalMatch; i++)
            {
                var tree = trees[i];
                if (tree == null || tree.Recordings == null) continue;
                foreach (var rec in tree.Recordings.Values)
                {
                    if (rec == null) continue;
                    // Bug 5: also match recordings whose Parsek-spawned vessel
                    // is the focused one. SpawnedVesselPersistentId is set by
                    // the spawn-at-end pipeline at the new live PID minted on
                    // spawn; VesselPersistentId still carries the original
                    // recording PID.
                    if ((rec.VesselPersistentId == pid
                            && VesselLaunchIdentity.LiveVesselIsRecordedLaunch(rec, pid, liveGuid))
                        || IsCommittedSpawnStampMatch(rec, pid, liveGuid))
                    {
                        severalMatch = matchedTree != null;
                        matchedTree = matchedTree ?? tree;
                        break;
                    }
                    if (IsOtherLaunchSpawnStamp(rec, pid, liveGuid))
                        refusedOtherLaunchStamps++;
                }
            }
            // Two saved missions recorded the vessel: the one the restore goes on in, or the first
            // when the restore takes none of them.
            if (severalMatch && TryFindCommittedTreeForSpawnedVessel(
                    trees, pid, out RecordingTree goesOn, out _, liveGuid, readLiveUT()))
                matchedTree = goesOn;
            ParsekFlightSwitchContinuation.LogRefusedOtherLaunchSpawnStamps(
                "TryFindCommittedTreeMatchingVessel", pid, liveGuid, refusedOtherLaunchStamps);
            return matchedTree != null;
        }

        /// <summary>
        /// Does the committed recording's spawn stamp name this live vessel? Requires
        /// <see cref="Recording.VesselSpawned"/> and
        /// <see cref="VesselLaunchIdentity.SpawnStampHeldBy"/>: a genuine Parsek spawn pid
        /// matches on the pid alone, an adoption stamp (the craft-baked pid) only when the
        /// launch guids do not conclusively differ or the live guid is linked to the
        /// recording's (a resumed spawned vessel), so a relaunch of the same craft never
        /// resumes the older launch's committed tree.
        /// </summary>
        internal static bool IsCommittedSpawnStampMatch(Recording rec, uint livePid, string liveGuid)
        {
            if (rec == null || !rec.VesselSpawned || livePid == 0u) return false;
            return VesselLaunchIdentity.SpawnStampHeldBy(rec, livePid, liveGuid);
        }

        /// <summary>
        /// Pure: the refusal half of <see cref="IsCommittedSpawnStampMatch"/>, counted for the
        /// summary line: the spawn pid equals the live pid but the stamp is an adoption stamp of
        /// a conclusively different launch.
        /// </summary>
        internal static bool IsOtherLaunchSpawnStamp(Recording rec, uint livePid, string liveGuid)
        {
            return rec != null
                && rec.VesselSpawned
                && livePid != 0u
                && rec.SpawnedVesselPersistentId == livePid
                && !VesselLaunchIdentity.SpawnStampHeldBy(rec, livePid, liveGuid);
        }

        /// <summary>
        /// Bug 1 (post-#876 playtest 2026-05-17): single dispatch point for the
        /// stock-action intent consume helper. Called at the top of
        /// <see cref="OnFlightReady"/> after the in-progress-restore-coroutine
        /// skip but before <see cref="ShouldIgnoreFlightReadyReset"/>, so the
        /// consume runs on EVERY OnFlightReady path that has a valid live active
        /// vessel — both the "live recorder/tree already own this flight"
        /// early-return path (TS Fly / KSC Fly after
        /// <see cref="TryRestoreCommittedTreeForSpawnedActiveVessel"/> pre-attached
        /// the recorder) and the full-reset path.
        ///
        /// <para>The consume helper's own gates (intent != null, freshness, target-
        /// PID match) keep this a no-op when no intent is armed.</para>
        ///
        /// <para>Skipped intentionally when <c>restoringActiveTree=true</c> because
        /// the restore coroutine is rebuilding <c>activeTree</c> and consume mutating
        /// tree state mid-restore would race that coroutine. The intent marker
        /// stays armed; the TTL (10 s from <c>onFlightReady</c> for a Fly) handles
        /// the leak.</para>
        ///
        /// <para>M1 (PR #876 final review): also skipped when
        /// <see cref="ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady"/>
        /// is non-<c>None</c> — i.e. when <c>OnLoad</c> has scheduled a restore
        /// coroutine that has not started yet. If the consume runs here it can
        /// install a fresh standalone <c>activeTree</c> and bind the recorder,
        /// then <see cref="ResetFlightReadyState"/> a few lines down nulls
        /// both, leaving <see cref="SwitchSegmentSession.TreeId"/> pointing at
        /// a dead tree. The restore coroutines themselves invoke this helper
        /// once they successfully install the restored tree, so the consume
        /// still runs — just deferred until the tree is alive. If the restore
        /// fails or aborts, the marker's TTL handles the leak.</para>
        /// </summary>
        private void DispatchConsumeIntentIfArmed()
        {
            // M1: defer the consume when a restore is pending — the restore
            // coroutines re-invoke this helper on success. Without this gate
            // the consume could install a fresh standalone tree right before
            // ResetFlightReadyState nulls it, leaving SwitchSegmentSession
            // pointing at a dead TreeId.
            var pendingRestoreMode =
                ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady;
            if (pendingRestoreMode != ParsekScenario.ActiveTreeRestoreMode.None)
            {
                var pendingScenario = ParsekScenario.Instance;
                var pendingMarker = !object.ReferenceEquals(null, pendingScenario)
                    ? pendingScenario.CurrentStockActionIntent
                    : null;
                string pendingIntentId = pendingMarker != null
                    ? pendingMarker.IntentId.ToString("D",
                        System.Globalization.CultureInfo.InvariantCulture)
                    : "<none>";
                ParsekLog.Verbose("SwitchIntent",
                    $"consume-deferred-pending-restore restoreMode={pendingRestoreMode} " +
                    $"intentId={pendingIntentId}");
                return;
            }

            var activeVesselForConsume = FlightGlobals.ActiveVessel;
            if (activeVesselForConsume == null
                || GhostMapPresence.IsGhostMapVessel(activeVesselForConsume.persistentId))
            {
                return;
            }
            var consumeResult = SwitchContinuation.TryConsumeStockActionIntent(activeVesselForConsume);
            if (consumeResult.StartedSegment)
            {
                PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("consumed-by-stock-action-segment");
            }
        }

        /// <summary>
        /// Pure guard for the Update() safety net that replays missed vessel switches.
        /// Runs only when tree state is active and stable enough that the normal
        /// <see cref="OnVesselSwitchComplete"/> path is safe to reuse.
        /// </summary>
        internal static bool ShouldRecoverMissedVesselSwitch(
            bool isRestoringActiveTree,
            bool hasActiveTree,
            bool pendingTreeDockMerge,
            bool hasPendingSplitRecorder,
            bool pendingSplitInProgress,
            bool hasRecorder,
            bool recorderIsRecording,
            bool recorderChainToVesselPending,
            uint recorderVesselPid,
            uint activeVesselPid,
            bool activeVesselTrackedInBackground,
            bool activeVesselAlreadyArmedForPostSwitchAutoRecord)
        {
            if (isRestoringActiveTree) return false;
            if (!hasActiveTree) return false;
            if (pendingTreeDockMerge) return false;
            if (hasPendingSplitRecorder || pendingSplitInProgress) return false;
            if (activeVesselPid == 0) return false;

            if (hasRecorder)
            {
                if (!recorderIsRecording) return false;
                if (recorderChainToVesselPending) return false;
                if (recorderVesselPid == 0) return false;
                return recorderVesselPid != activeVesselPid;
            }

            return activeVesselTrackedInBackground
                && !activeVesselAlreadyArmedForPostSwitchAutoRecord;
        }
    }
}
