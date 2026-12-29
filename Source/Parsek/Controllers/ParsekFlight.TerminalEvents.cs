using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    public partial class ParsekFlight
    {
        #region Terminal Event Detection (Destruction)

        /// <summary>
        /// Pure decision: should the disassembly stamp be applied to
        /// <paramref name="rec"/>? Separated from the live seam so the guards are
        /// testable headlessly.
        ///
        /// <para>A recording already carrying a terminal verdict is left alone -
        /// the pocket seam is a first-writer, never an override. In particular a
        /// recording sealed out of band (identity loss, an earlier destruction) keeps
        /// its verdict, and the value is idempotent when re-run.</para>
        /// </summary>
        internal static bool ShouldStampDisassembledTerminal(
            VesselDeathKind deathKind,
            Recording rec)
        {
            if (deathKind != VesselDeathKind.Disassembled) return false;
            if (rec == null) return false;
            if (rec.TerminalStateValue.HasValue) return false;
            return true;
        }

        /// <summary>
        /// Builds the Info line for a disassembly stamp. Pure so the grep-stable
        /// token set (<c>kind=Disassembled reason=last-part-stored</c>) is pinned by
        /// a headless test rather than by reading a flight log.
        /// </summary>
        internal static string FormatDisassembledTerminalLog(
            string vesselName, uint pid, int partCount, string recordingId, double ut,
            string reason = "last-part-stored")
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "Recording terminal: kind=Disassembled reason={5} vessel='{0}' " +
                "pid={1} parts={2} rec={3} ut={4:F3}",
                string.IsNullOrEmpty(vesselName) ? "(null)" : vesselName,
                pid,
                partCount,
                string.IsNullOrEmpty(recordingId) ? "(null)" : recordingId,
                ut,
                reason);
        }

        /// <summary>
        /// Live seam for the EVA-construction pocket, and for the pick-up of a placed
        /// ground part (docs/parsek-flight-recorder-design.md section 4.11). Called synchronously from
        /// <c>OnVesselWillDestroy</c> while the <see cref="Vessel"/> and the KSP UI
        /// singletons are still valid; the live reads sit behind
        /// <see cref="VesselDisassemblyClassifier.TryReadVesselDeathEvidenceCore"/>'s
        /// NoInlining core and the decision itself is pure.
        ///
        /// Returns true when a recording was stamped
        /// <see cref="TerminalState.Disassembled"/>.
        /// </summary>
        bool TryStampDisassembledTerminal(Vessel v)
        {
            if (v == null || activeTree == null) return false;

            // The pickup path is gated on VesselType DroppedPart / Debris, which is
            // never the active vessel (that is the EVA kerbal doing the picking). A
            // vessel this tree does not record is a foreign loose part: it joins the
            // tree as the kerbal's InventoryTransfer member, stamped at once. A deployed
            // ground part an earlier flight placed, retrieved by the kerbal, dies with the
            // construction panel closed and joins the same way.
            string recordingId;
            if (!activeTree.BackgroundMap.TryGetValue(v.persistentId, out recordingId))
                return SurfaceCapture.TryAdoptForeignConstructionPickup(v)
                    || SurfaceCapture.TryAdoptForeignGroundPartRetrieval(v);

            Recording rec;
            if (string.IsNullOrEmpty(recordingId)
                || activeTree.Recordings == null
                || !activeTree.Recordings.TryGetValue(recordingId, out rec)
                || rec == null)
                return false;

            VesselDeathEvidence evidence;
            VesselDeathKind deathKind =
                VesselDisassemblyClassifier.ClassifyLiveVesselDeath(v, out evidence);
            string stampReason = "EvaConstructionPocket";
            string logReason = VesselDisassemblyClassifier.PocketLogReason(evidence.PartCount);

            // A placed ground part picked up by a kerbal: stock stores it in the
            // kerbal's inventory and then calls vessel.Die() from OnRetractCompleted,
            // with the EVA construction panel closed, so the pocket classifier above
            // answers Destroyed.
            if (deathKind != VesselDeathKind.Disassembled && SurfaceCapture.IsGroundPartRetrievalDeath(v, rec))
            {
                deathKind = VesselDeathKind.Disassembled;
                stampReason = GroundPartPlacement.RetrievedTerminalReason;
                logReason = GroundPartPlacement.RetrievedLogReason;
            }

            if (!ShouldStampDisassembledTerminal(deathKind, rec))
                return false;

            double ut = Planetarium.GetUniversalTime();
            ApplyDisassembledTerminal(rec, ut, stampReason);

            ParsekLog.Info("Flight", FormatDisassembledTerminalLog(
                v.vesselName, v.persistentId, evidence.PartCount, rec.RecordingId, ut, logReason));
            return true;
        }

        /// <summary>
        /// The stamp itself, split out so its exact write-set is pinned headlessly.
        ///
        /// <para><b>Deliberately does NOT set <see cref="Recording.VesselDestroyed"/>.</b>
        /// The ordinary background destruction path sets it only later, in
        /// <c>DeferredDestructionCheck</c> (<see cref="ApplyTerminalDestruction"/>), and
        /// setting it here is actively harmful: this seam runs BEFORE
        /// <c>BackgroundRecorder.OnBackgroundVesselWillDestroy</c>, whose
        /// already-destroyed short circuit keys on exactly that bool. Tripping it
        /// would take the <c>RetireDestroyedBackgroundEntry</c> branch, which drops
        /// <c>loadedStates</c> WITHOUT flushing the accumulated TrackSections to the
        /// recording, skips the persist, and drains the <c>BackgroundMap</c> so
        /// <c>DeferredDestructionCheck</c> never runs - the pocketed debris would keep
        /// its terminal verdict and lose its frames. Nothing needs the flag: every
        /// spawn and termination gate this state touches reads the terminal value.</para>
        /// </summary>
        internal static void ApplyDisassembledTerminal(
            Recording rec, double ut, string reason = "EvaConstructionPocket")
        {
            if (rec == null) return;
            rec.StampTerminalState(TerminalState.Disassembled, reason);
            rec.ExplicitEndUT = ut;
        }

        /// <summary>
        /// Pure half of <c>DeferredDestructionCheck</c>'s finalization-cache gate. The
        /// cache for a pocketed vessel holds Destroyed - the background destroy refresh
        /// runs before anyone knows why the vessel died - so applying it would replace
        /// the Disassembled verdict stamped at the synchronous seam. A phantom terrain
        /// crash is excluded for the same reason: its override already re-stamped.
        ///
        /// <para>Extracted so the skip is driven by a headless cell instead of inferred
        /// from the <c>pending.disassembled</c> field alone; the coroutine itself needs
        /// live Unity and cannot be run in the suite.</para>
        /// <para>A stage StageRecovery recovered (<paramref name="stageRecovered"/>) keeps its
        /// Recovered ending, so its predicted fall is not applied over it; false without the
        /// mod, which leaves the answer as it was.</para>
        /// </summary>
        internal static bool ShouldApplyFinalizationCacheOnDeferredDestruction(
            bool isPhantomCrash,
            bool disassembled,
            bool stageRecovered,
            bool hasBackgroundRecorder)
        {
            if (isPhantomCrash) return false;
            if (disassembled) return false;
            if (stageRecovered) return false;
            return hasBackgroundRecorder;
        }

        /// <summary>
        /// A confirmed destruction sealed from the finalization cache sets
        /// <see cref="Recording.VesselDestroyed"/> like the live fallback
        /// (<see cref="ApplyTerminalDestruction"/>) does, so the two endings carry the same
        /// flag. Returns true when the flag was set.
        /// </summary>
        internal static bool MarkConfirmedDestroyedAfterCacheApply(bool cacheApplied, Recording rec)
        {
            if (!cacheApplied || rec == null || rec.TerminalStateValue != TerminalState.Destroyed)
                return false;
            if (!rec.VesselDestroyed)
            {
                rec.VesselDestroyed = true;
                rec.MarkFilesDirty();
            }
            return true;
        }

        /// <summary>
        /// Pure half of <c>DeferredDestructionCheck</c>'s terminal-destruction fallback:
        /// it runs only when neither override claimed the recording AND the finalization
        /// cache did not apply. <c>ApplyTerminalDestruction</c> stamps Destroyed and sets
        /// <see cref="Recording.VesselDestroyed"/>, so reaching it for a pocket would
        /// undo both halves of <see cref="ApplyDisassembledTerminal"/>'s contract, and for
        /// a stage StageRecovery recovered it would replace its Recovered ending
        /// (<paramref name="stageRecovered"/> is false without the mod).
        /// </summary>
        internal static bool ShouldApplyTerminalDestructionOnDeferredDestruction(
            bool isPhantomCrash,
            bool disassembled,
            bool stageRecovered,
            bool cacheApplied)
        {
            if (isPhantomCrash) return false;
            if (disassembled) return false;
            if (stageRecovered) return false;
            return !cacheApplied;
        }

        /// <summary>
        /// Called by <c>ParsekScenario.OnVesselRecovered</c> in FLIGHT: when the recovered
        /// vessel is one this flight's tree records in the background and StageRecovery is
        /// loaded, the recovery is noted for the deferred destruction check that follows it
        /// (StageRecovery recovers inside <c>Vessel.Die</c>, or right before it calls it). The
        /// assembly is read only for a background member, so a stock recovery reads nothing.
        /// </summary>
        internal void NoteStageRecoveryOfBackgroundVessel(
            uint vesselPid, string launchGuid, string vesselName, double recoveryUT,
            List<string> recoveredCrew)
        {
            bool member = activeTree != null && activeTree.BackgroundMap != null
                && activeTree.BackgroundMap.ContainsKey(vesselPid);
            if (!member)
                return;
            bool srLoaded = StageRecoveryCompat.IsStageRecoveryLoaded();
            if (!StageRecoveryCompat.ShouldNoteRecovery(true, member, srLoaded))
            {
                ParsekLog.Verbose(StageRecoveryCompat.Tag,
                    $"Background vessel '{vesselName ?? ""}' pid={vesselPid} recovered in flight, " +
                    "StageRecovery not loaded - not noted (the destruction path decides its ending)");
                return;
            }
            stageRecoveryNotes[vesselPid] = new StageRecoveryCompat.Note
            {
                VesselPid = vesselPid,
                LaunchGuid = launchGuid,
                VesselName = vesselName,
                RecoveryUT = recoveryUT,
                Crew = recoveredCrew != null ? new List<string>(recoveredCrew) : null,
            };
            ParsekLog.Info(StageRecoveryCompat.Tag,
                $"StageRecovery recovered background vessel '{vesselName ?? ""}' pid={vesselPid} " +
                $"rec={activeTree.BackgroundMap[vesselPid]} " +
                $"ut={recoveryUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"eventCrew={(recoveredCrew == null ? "unknown" : recoveredCrew.Count.ToString(CultureInfo.InvariantCulture))} - " +
                "noted for its destruction check (StageRecovery empties the crew before its event; " +
                "the ending reads the recording's crew)");
        }

        /// <summary>
        /// Ends <paramref name="rec"/> Recovered at the StageRecovery note's recovery UT through
        /// the stamp every other recovery of a not-yet-committed recording uses
        /// (<see cref="ParsekScenario.ApplyTerminalEventStamp"/>: end at the recovery, vessel
        /// snapshot dropped, crew recovered). Kept here, not on <see cref="StageRecoveryCompat"/>,
        /// so that class stays free of the recording and scenario types. The ghost-visual snapshot is kept first so the
        /// replay still has geometry. The recovered crew are resolved before the stamp drops the
        /// end snapshot (<see cref="StageRecoveryCompat.ResolveRecoveredCrew"/>): StageRecovery
        /// empties the vessel's crew before its event, so the note's list is usually empty.
        /// </summary>
        internal static void ApplyStageRecoveredEnding(
            Recording rec, StageRecoveryCompat.Note note, string context)
        {
            if (rec == null || note == null)
                return;
            TerminalState? before = rec.TerminalStateValue;
            List<string> crew = StageRecoveryCompat.ResolveRecoveredCrew(
                note.Crew, rec.VesselSnapshot, rec.GhostVisualSnapshot, out string crewSource);
            if (rec.GhostVisualSnapshot == null && rec.VesselSnapshot != null)
                rec.GhostVisualSnapshot = rec.VesselSnapshot.CreateCopy();
            ParsekScenario.ApplyTerminalEventStamp(
                rec, TerminalState.Recovered, note.RecoveryUT, "StageRecoveryCompat", crew);
            rec.VesselDestroyed = false;
            rec.MarkFilesDirty();
            ParsekLog.Info(StageRecoveryCompat.Tag, string.Format(CultureInfo.InvariantCulture,
                "Stage recovered by StageRecovery: rec={0} vessel='{1}' pid={2} terminal {3} -> Recovered " +
                "endUT={4:F1} crew={5} crewSource={7} eventCrew={8} context={6} (no predicted fall, no spawn, " +
                "no Re-Fly; its own payment pairs as the recovery row at commit)",
                rec.RecordingId ?? "(null)",
                rec.VesselName ?? note.VesselName ?? "",
                note.VesselPid,
                before.HasValue ? before.Value.ToString() : "<none>",
                note.RecoveryUT,
                crew == null ? "unknown" : crew.Count.ToString(CultureInfo.InvariantCulture),
                context ?? "(none)",
                crewSource,
                note.Crew == null ? "unknown" : note.Crew.Count.ToString(CultureInfo.InvariantCulture)));
        }

        private StageRecoveryCompat.Note TakeStageRecoveryNote(uint vesselPid)
        {
            if (!stageRecoveryNotes.TryGetValue(vesselPid, out StageRecoveryCompat.Note note))
                return null;
            stageRecoveryNotes.Remove(vesselPid);
            return note;
        }

        /// <summary>
        /// Pure decision method: determines whether a deferred destruction check should be started.
        /// Returns true if the vessel is in the BackgroundMap, not in dockingInProgress, and a tree exists.
        /// </summary>
        internal static bool ShouldDeferDestructionCheck(
            uint vesselPid,
            bool hasTree,
            HashSet<uint> dockingInProgress,
            Dictionary<uint, string> backgroundMap)
        {
            if (!hasTree) return false;
            if (dockingInProgress.Contains(vesselPid)) return false;
            return backgroundMap.ContainsKey(vesselPid);
        }

        internal enum DestructionMode { None, TreeDeferred, TreeAllLeavesCheck }

        /// <summary>
        /// Pure classification of vessel destruction handling mode.
        /// Matches the branching order in OnVesselWillDestroy: TreeDeferred is checked first,
        /// then TreeAllLeavesCheck (tree with active vessel).
        ///
        /// TreeDeferred requires shouldDeferForTree (vessel in BackgroundMap),
        /// while TreeAllLeavesCheck requires isActiveVessel. The active vessel
        /// is never in BackgroundMap, so at most one branch fires.
        ///
        /// TreeAllLeavesCheck intentionally does not require isRecording — the original checked
        /// recorder != null (embedded in vesselDestroyedDuringRecording) but not IsRecording.
        /// </summary>
        internal static DestructionMode ClassifyVesselDestruction(
            bool hasActiveTree,
            bool isRecording,
            bool vesselDestroyedDuringRecording,
            bool isActiveVessel,
            bool shouldDeferForTree,
            bool treeDestructionDialogPending)
        {
            if (hasActiveTree && shouldDeferForTree)
                return DestructionMode.TreeDeferred;

            if (hasActiveTree && vesselDestroyedDuringRecording && isActiveVessel
                && !treeDestructionDialogPending)
                return DestructionMode.TreeAllLeavesCheck;

            return DestructionMode.None;
        }

        internal enum PostDestructionMergeResolution
        {
            FinalizeNow,
            WaitForPendingCrashResolution,
            AbortAndKeepRecording,
        }

        internal static bool HasPendingPostDestructionCrashResolution(
            bool activeDestroyed,
            bool pendingSplitInProgress,
            bool hasPendingBreakup)
        {
            return activeDestroyed && (pendingSplitInProgress || hasPendingBreakup);
        }

        internal static PostDestructionMergeResolution ClassifyPostDestructionMergeResolution(
            bool activeDestroyed,
            bool allLeavesTerminal,
            bool onlyDebrisBlockersRemain,
            bool pendingCrashResolution)
        {
            if (activeDestroyed && pendingCrashResolution)
                return PostDestructionMergeResolution.WaitForPendingCrashResolution;

            if (allLeavesTerminal || (activeDestroyed && onlyDebrisBlockersRemain))
                return PostDestructionMergeResolution.FinalizeNow;

            return PostDestructionMergeResolution.AbortAndKeepRecording;
        }

        /// <summary>
        /// Pure decision method: determines whether a vessel is truly destroyed (not just unloaded
        /// or absorbed by docking) after the one-frame deferral.
        /// </summary>
        internal static bool IsTrulyDestroyed(
            uint vesselPid,
            HashSet<uint> dockingInProgress,
            bool vesselStillExists)
        {
            return ClassifyDeferredDestruction(vesselPid, dockingInProgress, vesselStillExists)
                == DeferredDestructionOutcome.ConfirmedDestroyed;
        }

        internal static DeferredDestructionOutcome ClassifyDeferredDestruction(
            uint vesselPid,
            HashSet<uint> dockingInProgress,
            bool vesselStillExists)
        {
            if (dockingInProgress != null && dockingInProgress.Contains(vesselPid))
                return DeferredDestructionOutcome.DockingInProgress;
            return vesselStillExists
                ? DeferredDestructionOutcome.FalseDestroyReattach
                : DeferredDestructionOutcome.ConfirmedDestroyed;
        }

        internal static bool ShouldReattachBackgroundRecorderAfterDeferredDestruction(
            DeferredDestructionOutcome outcome)
        {
            return outcome == DeferredDestructionOutcome.FalseDestroyReattach;
        }

        internal static bool TryHandleDeferredDestructionAbort(
            uint vesselPid,
            DeferredDestructionOutcome outcome,
            Action<uint> reattachBackgroundRecorder,
            Action<string> debugLog,
            Action<string> infoLog)
        {
            if (outcome == DeferredDestructionOutcome.ConfirmedDestroyed)
                return false;

            if (ShouldReattachBackgroundRecorderAfterDeferredDestruction(outcome))
            {
                debugLog?.Invoke(
                    $"DeferredDestructionCheck: pid={vesselPid} still exists — vessel unloaded, not destroyed");
                reattachBackgroundRecorder?.Invoke(vesselPid);
                infoLog?.Invoke(
                    $"DeferredDestructionCheck: reattached background recorder state for " +
                    $"pid={vesselPid} after false destruction signal");
            }
            else
            {
                debugLog?.Invoke(
                    $"DeferredDestructionCheck: pid={vesselPid} now in dockingInProgress — aborting");
            }

            return true;
        }

        /// <summary>
        /// Pure decision method: detects phantom terrain crashes. KSP sometimes crashes
        /// EVA vessels through terrain during pack/unload. Returns true if the vessel was
        /// in a safe situation (LANDED/SPLASHED) when packed and was destroyed within 5s.
        /// </summary>
        internal static bool IsPhantomTerrainCrash(
            string evaCrewName, double packUT, double destructionUT, Vessel.Situations prePackSituation)
        {
            if (string.IsNullOrEmpty(evaCrewName)) return false;
            bool wasSafe = prePackSituation == Vessel.Situations.LANDED
                        || prePackSituation == Vessel.Situations.SPLASHED;
            if (!wasSafe) return false;
            double elapsed = destructionUT - packUT;
            return elapsed >= 0 && elapsed < PhantomCrashWindowSeconds;
        }

        /// <summary>
        /// Pure decision method: if the vessel was destroyed during recording, ensures
        /// TerminalStateValue is Destroyed regardless of what situation-based inference produced.
        /// Returns true if the terminal state was overridden.
        /// </summary>
        internal static bool ApplyDestroyedFallback(
            bool wasDestroyed, Recording rec)
        {
            if (rec == null) return false;
            if (!wasDestroyed) return false;

            // Propagate the recorder's destruction knowledge to the VesselDestroyed
            // bool, which is the field the no-op auto-discard classifier reads
            // (SwitchSegmentNoOpClassifier gates on VesselDestroyed, not the
            // terminal). Without this, a destruction that does NOT also emit an
            // onPartDie Destroyed PartEvent (e.g. NaN/Kraken Vessel.Die cleanup)
            // would leave a destroyed resume looking like a boring no-op coast and
            // get auto-discarded. Set unconditionally (even when the terminal is
            // already Destroyed) so the bool can never drift from the terminal.
            rec.VesselDestroyed = true;

            if (rec.TerminalStateValue == TerminalState.Destroyed) return false;

            var prev = rec.TerminalStateValue;
            // A genuine X->Destroyed re-stamp: the crew-end-state seam re-infers any
            // Aboard/Unknown verdict inherited from the overridden terminal into Dead.
            rec.StampTerminalState(
                TerminalState.Destroyed, "ActiveRecorderDestructionOverride");
            ParsekLog.Info("Flight",
                $"Finalization override: active-recorder destruction override for " +
                $"'{rec.RecordingId ?? "(null)"}' — overriding TerminalState " +
                $"from {prev?.ToString() ?? "null"} to Destroyed");
            return true;
        }

        /// <summary>
        /// Pure static method: applies terminal destruction state to a recording.
        /// Sets TerminalStateValue = Destroyed, ExplicitEndUT, and copies orbital/surface data.
        /// </summary>
        internal static void ApplyTerminalDestruction(
            PendingDestruction pending,
            Recording rec)
        {
            // The same seal every other destroyed ending gets (Recording.MarkDestroyedAtTerminal,
            // also what the finalization-cache applier writes for Destroyed): VesselDestroyed set,
            // the end at the destroy UT, and no terminal orbit or surface position. The captured
            // orbit / position describe a vessel that no longer exists; keeping them gave the same
            // ending two different payloads depending on which path wrote it.
            // The destroy refresh's eager stamp already said whether the vessel exploded; it is why
            // the cache was refused (already finalized) and this path runs, so it is kept.
            rec.MarkDestroyedAtTerminal(pending.capturedUT, "ApplyTerminalDestruction",
                quietEnd: rec.QuietDestroyedEnd);
            ParsekLog.Verbose("Flight",
                $"Applied terminal destruction to recording {rec.RecordingId}: Destroyed at " +
                $"UT={pending.capturedUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"(captured orbit={pending.hasOrbit} surface={pending.hasSurface} not kept)");
        }

        /// <summary>
        /// Pure static helper: copies orbital/surface data from a PendingDestruction to a recording.
        /// </summary>
        internal static void ApplyTerminalData(
            PendingDestruction data,
            Recording rec)
        {
            if (data.hasOrbit)
            {
                rec.TerminalOrbitInclination = data.inclination;
                rec.TerminalOrbitEccentricity = data.eccentricity;
                rec.TerminalOrbitSemiMajorAxis = data.semiMajorAxis;
                rec.TerminalOrbitLAN = data.lan;
                rec.TerminalOrbitArgumentOfPeriapsis = data.argumentOfPeriapsis;
                rec.TerminalOrbitMeanAnomalyAtEpoch = data.meanAnomalyAtEpoch;
                rec.TerminalOrbitEpoch = data.epoch;
                rec.TerminalOrbitBody = data.bodyName;
            }
            if (data.hasSurface)
            {
                rec.TerminalPosition = data.surfacePosition;
            }
            ParsekLog.Verbose("Flight", $"Applied terminal data to recording {rec.RecordingId}: orbit={data.hasOrbit}, surface={data.hasSurface}");
        }

        /// <summary>
        /// Phase 1 capture: extracts vessel state before destruction for deferred processing.
        /// Called synchronously from OnVesselWillDestroy while the Vessel object is still valid.
        /// Handles ORBITING/SUB_ORBITAL/ESCAPING (orbit capture), LANDED/SPLASHED/PRELAUNCH
        /// (surface capture), and FLYING (orbit as best-effort approximation).
        /// </summary>
        PendingDestruction CaptureVesselStateForTerminal(Vessel v, string recordingId)
        {
            var pending = new PendingDestruction
            {
                vesselPid = v.persistentId,
                recordingId = recordingId,
                capturedUT = Planetarium.GetUniversalTime(),
                situation = v.situation
            };

            switch (v.situation)
            {
                case Vessel.Situations.ORBITING:
                case Vessel.Situations.SUB_ORBITAL:
                case Vessel.Situations.ESCAPING:
                case Vessel.Situations.FLYING:
                    // Capture orbit data (FLYING uses orbit as best-effort approximation)
                    if (v.orbit != null)
                    {
                        pending.hasOrbit = true;
                        pending.inclination = v.orbit.inclination;
                        pending.eccentricity = v.orbit.eccentricity;
                        pending.semiMajorAxis = v.orbit.semiMajorAxis;
                        pending.lan = v.orbit.LAN;
                        pending.argumentOfPeriapsis = v.orbit.argumentOfPeriapsis;
                        pending.meanAnomalyAtEpoch = v.orbit.meanAnomalyAtEpoch;
                        pending.epoch = v.orbit.epoch;
                        pending.bodyName = v.mainBody?.name ?? "Kerbin";
                    }
                    break;

                case Vessel.Situations.LANDED:
                case Vessel.Situations.SPLASHED:
                case Vessel.Situations.PRELAUNCH:
                    // Capture surface position (PRELAUNCH treated as LANDED)
                    pending.hasSurface = true;
                    pending.surfacePosition = new SurfacePosition
                    {
                        body = v.mainBody?.name ?? "Kerbin",
                        latitude = v.latitude,
                        longitude = v.longitude,
                        altitude = v.altitude,
                        rotation = v.srfRelRotation,
                        situation = v.situation == Vessel.Situations.SPLASHED
                            ? SurfaceSituation.Splashed
                            : SurfaceSituation.Landed
                    };
                    break;
            }

            ParsekLog.Verbose("Flight", $"Captured terminal state for {v.vesselName}: situation={v.situation}, body={v.mainBody?.name ?? "unknown"}");
            return pending;
        }

        /// <summary>
        /// Deferred destruction check coroutine. After one frame, verifies whether the vessel
        /// was truly destroyed (not just unloaded or absorbed by docking). If confirmed destroyed,
        /// applies terminal state and removes from BackgroundMap.
        /// </summary>
        IEnumerator DeferredDestructionCheck(PendingDestruction pending)
        {
            yield return null; // defer one frame for KSP to finalize the destroy

            // Fix 2: activeTree could become null during scene change
            if (activeTree == null) yield break;

            // Fix 3: another handler (merge, promotion) may have already processed this vessel
            if (!activeTree.BackgroundMap.ContainsKey(pending.vesselPid)) yield break;

            // Use pure decision method to determine if vessel is truly destroyed
            bool vesselStillExists = FlightRecorder.FindVesselByPid(pending.vesselPid) != null;
            DeferredDestructionOutcome destructionOutcome = ClassifyDeferredDestruction(
                pending.vesselPid,
                dockingInProgress,
                vesselStillExists);
            if (TryHandleDeferredDestructionAbort(
                    pending.vesselPid,
                    destructionOutcome,
                    pid =>
                    {
                        // The vessel is alive (only unloaded): take back a Destroyed the
                        // destroy refresh stamped eagerly before the recorder re-attaches.
                        backgroundRecorder?.ClearEagerDestroyStampAfterFalseDestroy(
                            pid, pending.recordingId);
                        backgroundRecorder?.OnVesselBackgrounded(pid);
                    },
                    Log,
                    message => ParsekLog.Info("Flight", message)))
            {
                yield break;
            }

            // Vessel is truly destroyed — apply terminal state
            Recording rec;
            if (!activeTree.Recordings.TryGetValue(pending.recordingId, out rec))
            {
                ParsekLog.Warn("Flight", $"DeferredDestructionCheck: recording '{pending.recordingId}' not found in tree");
                yield break;
            }

            // Phantom terrain crash detection: KSP sometimes crashes EVA vessels
            // through terrain during pack/unload. Detect by checking if the vessel
            // was in a safe situation (LANDED/SPLASHED) when packed and was destroyed
            // within a short time window. Override Destroyed → Landed/Splashed.
            bool isPhantomCrash = false;
            if (!string.IsNullOrEmpty(rec.EvaCrewName))
            {
                (double packUT, Vessel.Situations preSit) packState;
                if (packStates.TryGetValue(pending.vesselPid, out packState))
                {
                    isPhantomCrash = IsPhantomTerrainCrash(
                        rec.EvaCrewName, packState.packUT, pending.capturedUT, packState.preSit);
                    if (isPhantomCrash)
                    {
                        var safeTerm = packState.preSit == Vessel.Situations.LANDED
                            ? TerminalState.Landed : TerminalState.Splashed;
                        ParsekLog.Warn("Flight",
                            $"Suspected phantom terrain crash for EVA '{rec.VesselName}': " +
                            $"was {packState.preSit}, packed {pending.capturedUT - packState.packUT:F1}s " +
                            $"before destruction. Using {safeTerm} instead of Destroyed");
                        rec.StampTerminalState(safeTerm, "PhantomTerrainCrashOverride");
                        rec.ExplicitEndUT = pending.capturedUT;
                        ApplyTerminalData(pending, rec);
                    }
                }
            }

            // An EVA-construction pocket was already stamped Disassembled at the
            // synchronous seam. The finalization cache for this pid holds Destroyed
            // (the BG destroy refresh cannot know why the vessel died), so applying it
            // here would overwrite the verdict; take the same shape as the phantom
            // crash override and attach only the captured terminal data.
            if (pending.disassembled)
            {
                ApplyTerminalData(pending, rec);
                ParsekLog.Info("Flight",
                    $"DeferredDestructionCheck: keeping Disassembled terminal for " +
                    $"'{rec.RecordingId}' (pid={pending.vesselPid}) - finalization cache not applied");
            }

            // StageRecovery recovered (and paid for) this stage as it was deleted: the ending
            // is that recovery, not the predicted fall (todo
            // ABANDONED-STAGE-STAGERECOVERY-DOUBLE-PAY).
            StageRecoveryCompat.Note stageRecoveryNote = TakeStageRecoveryNote(pending.vesselPid);
            StageRecoveryCompat.EndingDecision stageRecoveryDecision = StageRecoveryCompat.DecideEnding(
                stageRecoveryNote, pending.vesselPid, pending.capturedUT, isPhantomCrash, pending.disassembled);
            bool stageRecovered = stageRecoveryDecision == StageRecoveryCompat.EndingDecision.EndRecovered;
            if (stageRecovered)
                ApplyStageRecoveredEnding(rec, stageRecoveryNote, "DeferredDestructionCheck");
            else
                StageRecoveryCompat.LogNotApplied(
                    stageRecoveryDecision, stageRecoveryNote, pending.vesselPid, pending.capturedUT, rec.RecordingId);

            bool cacheApplied = false;
            if (ShouldApplyFinalizationCacheOnDeferredDestruction(
                    isPhantomCrash, pending.disassembled, stageRecovered, backgroundRecorder != null))
            {
                RecordingFinalizationCacheApplyResult cacheResult;
                cacheApplied = backgroundRecorder.TryApplyFinalizationCacheForBackgroundEnd(
                    rec,
                    pending.vesselPid,
                    pending.capturedUT,
                    "DeferredDestructionCheck",
                    allowStale: true,
                    requireDestroyedTerminal: true,
                    confirmedDestroyed: true,
                    out cacheResult);
                MarkConfirmedDestroyedAfterCacheApply(cacheApplied, rec);
            }

            if (ShouldApplyTerminalDestructionOnDeferredDestruction(
                    isPhantomCrash, pending.disassembled, stageRecovered, cacheApplied))
                ApplyTerminalDestruction(pending, rec);

            packStates.Remove(pending.vesselPid);
            activeTree.BackgroundMap.Remove(pending.vesselPid);

            BackgroundRecorder.PersistFinalizedRecording(
                rec,
                $"DeferredDestructionCheck pid={pending.vesselPid}");
            backgroundRecorder?.ForgetFinalizationCache(pending.vesselPid);

            if (!string.IsNullOrEmpty(rec.EvaCrewName))
                ParsekLog.Info("Flight", $"Background EVA vessel ended: pid={pending.vesselPid} recId={pending.recordingId}");
            else if (stageRecovered)
                ParsekLog.Info("Flight", $"Background vessel recovered by StageRecovery: pid={pending.vesselPid} recId={pending.recordingId}");
            else if (pending.disassembled)
                // A designed outcome, not a loss: keep it off the WRN surface the log
                // validator reads.
                ParsekLog.Info("Flight", $"Background vessel disassembled: pid={pending.vesselPid} recId={pending.recordingId}");
            else
                ParsekLog.Warn("Flight", $"Background vessel destroyed: pid={pending.vesselPid} recId={pending.recordingId}");

            OfferMergeWhenAllLeavesEnded("background destruction");
        }

        /// <summary>
        /// When the last vessel of the flight has ended, the merge flow starts, as it does when the
        /// flown ship is lost last.
        /// </summary>
        private void OfferMergeWhenAllLeavesEnded(string cause)
        {
            if (!treeDestructionDialogPending)
            {
                bool activeDestroyed = recorder == null || !recorder.IsRecording
                    || recorder.VesselDestroyedDuringRecording;
                if (RecordingTree.AreAllLeavesTerminal(activeTree, activeDestroyed))
                {
                    treeDestructionDialogPending = true;
                    ParsekLog.Info("Flight",
                        $"All tree leaves now terminal after {cause} — triggering tree merge");
                    StartCoroutine(ShowPostDestructionTreeMergeDialog());
                }
            }
        }

        /// <summary>
        /// The player terminated <paramref name="pv"/> during a flight. Stock has no Terminate
        /// there, but a mod's ship list can (Haystack), with the Tracking Station's own steps:
        /// <c>onVesselTerminated</c>, then <c>DestroyImmediate</c>, which fires no
        /// <c>onVesselWillDestroy</c>. The recording of a ship this flight records in the
        /// background is closed here, while the ship still stands, and gets the ending a terminate
        /// in the Tracking Station gives a flight that waits for its merge
        /// (<see cref="ParsekScenario.StampTreeForTerminalEvent"/>). The ship the player flies is
        /// left to its own recorder. Returns true when a recording was ended.
        /// </summary>
        internal static bool EndTerminatedVessel(ProtoVessel pv, RecoveredVesselIdentity identity, double ut)
        {
            ParsekFlight flight = Instance;
            if (pv == null || flight == null || flight.activeTree == null) return false;
            uint pid = pv.persistentId;
            if (restoringActiveTree)
            {
                ParsekLog.Warn("Flight", $"Vessel terminated during a tree restore: recordings left as they are pid={pid}");
                return false;
            }
            if (flight.recorder != null && flight.recorder.IsRecording && flight.recorder.RecordingVesselId == pid)
            {
                ParsekLog.Info("Flight", $"Vessel terminated while it is the ship being flown: left to its recorder pid={pid}");
                return false;
            }

            RecordingTree tree = flight.activeTree;
            Recording member = null;
            string memberId = flight.backgroundRecorder?.EndTerminatedMember(pid, ut);
            if (!string.IsNullOrEmpty(memberId))
                tree.Recordings.TryGetValue(memberId, out member);
            bool ended = ParsekScenario.StampTreeForTerminalEvent(
                tree, "active", identity, TerminalState.Destroyed, ut, pid, member, keepCommitted: true);
            if (member != null)
            {
                flight.packStates.Remove(pid);
                BackgroundRecorder.PersistFinalizedRecording(member, $"EndTerminatedVessel pid={pid}");
                ParsekLog.Info("Flight",
                    $"Background vessel terminated by the player: pid={pid} recId={memberId} " +
                    $"terminal={member.TerminalStateValue?.ToString() ?? "null"} " +
                    $"ut={ut.ToString("F1", CultureInfo.InvariantCulture)}");
            }
            if (ended)
                flight.OfferMergeWhenAllLeavesEnded("a terminated vessel");
            return ended;
        }

        #endregion
    }
}
