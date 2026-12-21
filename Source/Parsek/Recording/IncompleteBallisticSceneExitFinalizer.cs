using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Scene-exit seam for incomplete-ballistic finalization. The built-in path
    /// snapshots the vessel's patched-conic coast chain, then extrapolates the
    /// remaining ballistic tail when the stock solver does not provide a final
    /// terminal endpoint. Tests can still replace the implementation via the
    /// hook / override delegates below.
    /// </summary>
    internal struct IncompleteBallisticFinalizationResult
    {
        public TerminalState? terminalState;
        public double terminalUT;
        public List<OrbitSegment> appendedOrbitSegments;
        // A predicted chute descent to touchdown (owner ruling Q4), null otherwise.
        public List<TrajectoryPoint> predictedDescentPoints;
        public int patchedSegmentCount;
        public int extrapolatedSegmentCount;
        public ConfigNode vesselSnapshot;
        public ConfigNode ghostVisualSnapshot;
        public SurfacePosition? terminalPosition;
        public double? terrainHeightAtEnd;
        public RecordingFinalizationTerminalOrbit? terminalOrbit;
        public ExtrapolationFailureReason extrapolationFailureReason;
        public string subSurfaceDestroyedBodyName;
        public double subSurfaceDestroyedAltitude;
        public double subSurfaceDestroyedThreshold;
        // Owner ruling 2026-11-22: an Orbiting ending where the ground scan stopped checking
        // (ExtrapolationResult.endedAtGroundScanEnd); stamped as Recording.GroundScanEndOrbit.
        public bool groundScanEndOrbit;
    }

    internal struct PredictedTailReseedDiagnostics
    {
        public bool Applied;
        public int SegmentIndex;
        public double AnchorUT;
        public string AnchorSource;
        public double GapSeconds;
        public double OriginalStartUT;
        public double NewStartUT;
        public double RawOffsetMeters;
        public double ResidualOffsetMeters;
        public string Reason;
    }

    internal static class IncompleteBallisticSceneExitFinalizer
    {
        // This is not a sampling-cadence tolerance. It only admits the "fresh split"
        // signature where the first authored sample and live fallback state land on
        // effectively the same physics moment.
        private const double SubSurfaceRecordedPointContradictionWindowSeconds = 0.5;
        private const double PredictedTailReseedAnchorMaxGapSeconds = 5.0;

        // Generous slack added to a parent-anchored recording's authored coverage span
        // when deciding whether a recorded body-fixed surface point may contradict a
        // bogus live-orbit sub-surface start. A parent-anchored recording's live vessel
        // orbit is the origin-collapse NullSolver fingerprint (alt ~= -bodyRadius), so
        // its own body-fixed surface is authoritative and the tight fresh-split window
        // must not gate it. The slack only bounds against pathological out-of-recording
        // points; the live-orbit UT itself carries no meaning for these recordings.
        private const double ParentAnchoredRecordedPointCoverageSlackSeconds = 5.0;

        private static bool? flightGlobalsRuntimeAvailableForTesting;
        internal static Func<(bool runtimeAvailable, bool cacheResult, string diagnostic)> FlightGlobalsRuntimeAvailabilityOverrideForTesting;

        internal delegate bool TryFinalizeDelegate(
            Recording recording,
            Vessel vessel,
            double commitUT,
            out IncompleteBallisticFinalizationResult result);

        internal delegate bool TryBuildStartStateProvider(out BallisticStateVector startState);
        internal delegate ExtrapolationResult ExtrapolateProvider(
            BallisticStateVector startState,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies);
        internal delegate bool TryBuildReseededPredictedTailSegmentProvider(
            TrajectoryPoint anchorPoint,
            OrbitSegment originalSegment,
            out OrbitSegment reseededSegment,
            out double rawOffsetMeters,
            out double residualOffsetMeters,
            out string reason);

        internal static TryFinalizeDelegate TryFinalizeHook;
        internal static TryFinalizeDelegate TryFinalizeOverrideForTesting;
        // Override seam so xUnit can exercise the sub-surface-suppression
        // recovery path without a Unity FlightGlobals runtime. Real callers
        // route through TryBuildRecoveryStartStateFromRecordedPoint which
        // resolves the body via FlightGlobals + OrbitReseed.
        internal static Func<TrajectoryPoint, IReadOnlyDictionary<string, ExtrapolationBody>, BallisticStateVector?>
            TryBuildRecoveryStartStateOverrideForTesting;
        private static readonly HashSet<string> subSurfaceDestroyedClassificationLogs =
            new HashSet<string>(StringComparer.Ordinal);

        internal static void ResetForTesting()
        {
            flightGlobalsRuntimeAvailableForTesting = null;
            FlightGlobalsRuntimeAvailabilityOverrideForTesting = null;
            TryFinalizeHook = null;
            TryFinalizeOverrideForTesting = null;
            TryBuildRecoveryStartStateOverrideForTesting = null;
            ResetLifecycleDiagnostics();
        }

        internal static void ResetLifecycleDiagnostics()
        {
            subSurfaceDestroyedClassificationLogs.Clear();
        }

        internal static bool TryApply(
            Recording recording,
            Vessel vessel,
            double commitUT,
            string logContext,
            RecordingTree recordingTree = null)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            if (IsAlreadyClassifiedDestroyed(recording))
            {
                LogAlreadyClassifiedDestroyedSkip(recording, logContext ?? "SceneExitFinalizer", "try-apply");
                return false;
            }

            var finalize = TryFinalizeHook ?? TryFinalizeOverrideForTesting;
            bool usingHook = TryFinalizeHook != null;
            bool usingDefaultFinalize = finalize == null;
            IncompleteBallisticFinalizationResult result;
            try
            {
                bool finalized = finalize != null
                    ? finalize(recording, vessel, commitUT, out result)
                    : TryFinalizeRecording(recording, vessel, commitUT, recordingTree, out result);
                if (!finalized)
                {
                    if (usingHook)
                    {
                        double currentEndUT = recording != null ? recording.EndUT : double.NaN;
                        ParsekLog.Verbose("Extrapolator",
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "{0}: incomplete-ballistic finalization hook declined for '{1}' " +
                                "(commitUT={2:F1}, currentEndUT={3:F1}, vesselFound={4})",
                                logContext ?? "SceneExitFinalizer",
                                recording?.RecordingId ?? "(null)",
                                commitUT,
                                currentEndUT,
                                vessel != null));
                    }
                    return false;
                }
            }
            catch (Exception ex)
            {
                if (usingDefaultFinalize
                    && TryHandleHeadlessFlightGlobalsFailure(recording != null ? recording.RecordingId : null, ex))
                {
                    return false;
                }

                throw;
            }

            if (!ValidateResult(recording, commitUT, result, logContext))
                return false;

            Apply(recording, result, logContext);

            int appendedSegments = result.appendedOrbitSegments?.Count ?? 0;
            ParsekLog.Info("Extrapolator",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: scene-exit finalization applied to '{1}' " +
                    "(patched={2}, extrapolated={3}, appendedSegments={4}, terminal={5}, terminalUT={6:F1}, vesselFound={7}, elapsedMs={8:F1})",
                    logContext ?? "SceneExitFinalizer",
                    recording?.RecordingId ?? "(null)",
                    result.patchedSegmentCount,
                    result.extrapolatedSegmentCount,
                    appendedSegments,
                    result.terminalState.Value,
                    result.terminalUT,
                    vessel != null,
                    stopwatch.Elapsed.TotalMilliseconds));
            return true;
        }

        private static bool TryFinalizeRecording(
            Recording recording,
            Vessel vessel,
            double commitUT,
            out IncompleteBallisticFinalizationResult result)
        {
            return TryFinalizeRecording(recording, vessel, commitUT, null, out result);
        }

        private static bool TryFinalizeRecording(
            Recording recording,
            Vessel vessel,
            double commitUT,
            RecordingTree recordingTree,
            out IncompleteBallisticFinalizationResult result,
            bool warnOnSubSurfaceStart = true)
        {
            result = default(IncompleteBallisticFinalizationResult);
            try
            {
                if (!IsFlightGlobalsRuntimeAvailable(recording != null ? recording.RecordingId : null))
                    return false;

                if (recording == null || vessel == null || vessel.orbit == null)
                    return false;

                CelestialBody referenceBody = vessel.orbit.referenceBody;
                if (referenceBody == null || string.IsNullOrEmpty(referenceBody.name))
                {
                    ParsekLog.Warn("Extrapolator",
                        $"TryFinalizeRecording: '{recording.RecordingId}' missing reference body; skipping scene-exit extrapolation");
                    return false;
                }

                double cutoffAltitude = GetBallisticCutoffAltitude(referenceBody);
                // An EVA kerbal on the ground that stock reports FLYING / SUB_ORBITAL
                // (RecordingTree.ResolveEvaSurfaceJitterSituation) reads LANDED, so its
                // sub-surface live orbit never reaches the ballistic path.
                if (!BallisticExtrapolator.ShouldExtrapolate(
                        RecordingTree.ResolveTerminalSituation(vessel, "TryFinalizeRecording"),
                        vessel.orbit.eccentricity,
                        vessel.orbit.PeA,
                        cutoffAltitude))
                    return false;

                // Owner ruling Q4: a vessel left under open parachutes descends at chute
                // speed to touchdown; the drag-free tail below would read it as an impact.
                if (TryBuildParachuteDescentResult(recording, vessel, commitUT, out result))
                {
                    ConfigNode chuteSnapshot = FlightRecorder.TryBackupSnapshot(vessel);
                    if (chuteSnapshot != null)
                    {
                        result.ghostVisualSnapshot = chuteSnapshot.CreateCopy();
                        if (result.terminalPosition.HasValue)
                        {
                            RecordingFinalizationCacheApplier.ApplyPredictedTouchdownToSnapshot(
                                chuteSnapshot,
                                result.terminalPosition.Value,
                                result.terminalState.Value,
                                recording.RecordingId,
                                "TryFinalizeRecording");
                        }
                        result.vesselSnapshot = chuteSnapshot;
                    }
                    return true;
                }

                if (!TryBuildExtrapolationBodies(recording.RecordingId, commitUT, out var bodies))
                    return false;

                var snapshot = PatchedConicSnapshot.SnapshotPatchedConicChain(
                    vessel,
                    commitUT,
                    PatchedConicSnapshot.PatchedConicSolverCaptureLimit,
                    TryReadCareerPatchedConicsUnlocked);

                ConfigNode snapshotNode = FlightRecorder.TryBackupSnapshot(vessel);

                if (!TryCompleteFinalizationFromPatchedSnapshot(
                        recording,
                        snapshot,
                        bodies,
                        vessel.transform != null ? vessel.transform.rotation : UnityEngine.Quaternion.identity,
                        delegate(out BallisticStateVector startState)
                        {
                            return TryBuildStartStateFromVessel(vessel, commitUT, out startState);
                        },
                        (startState, extrapolationBodies) => BallisticExtrapolator.Extrapolate(
                            startState,
                            extrapolationBodies,
                            ResolveLiveExtrapolationLimits(),
                            warnOnSubSurfaceStart: false),
                        recordingTree,
                        out result,
                        warnOnSubSurfaceStart,
                        IsLiveVesselAlive(vessel),
                        ReadLiveVesselSpin(vessel)))
                {
                    return false;
                }

                if (snapshotNode != null)
                {
                    result.vesselSnapshot = snapshotNode;
                    result.ghostVisualSnapshot = snapshotNode.CreateCopy();
                }
                return true;
            }
            catch (Exception ex)
            {
                string diagnostic = TryDescribeHeadlessFlightGlobalsFailure(ex);
                if (diagnostic == null)
                    throw;

                flightGlobalsRuntimeAvailableForTesting = false;
                ParsekLog.Verbose("Extrapolator",
                    $"TryFinalizeRecording: FlightGlobals runtime unavailable for '{recording?.RecordingId ?? "(null)"}' " +
                    $"({diagnostic}) — skipping default scene-exit extrapolation");
                return false;
            }
        }

        private static bool TryHandleHeadlessFlightGlobalsFailure(string recordingId, Exception ex)
        {
            string diagnostic = TryDescribeHeadlessFlightGlobalsFailure(ex);
            if (diagnostic == null)
                return false;

            ParsekLog.Verbose("Extrapolator",
                $"TryFinalizeRecording: FlightGlobals runtime unavailable for '{recordingId ?? "(null)"}' " +
                $"({diagnostic}) — skipping default scene-exit extrapolation");
            return true;
        }

        internal static bool TryBuildDefaultFinalizationResult(
            Recording recording,
            Vessel vessel,
            double commitUT,
            out IncompleteBallisticFinalizationResult result)
        {
            return TryBuildDefaultFinalizationResult(recording, vessel, commitUT, null, out result);
        }

        internal static bool TryBuildDefaultFinalizationResult(
            Recording recording,
            Vessel vessel,
            double commitUT,
            RecordingTree recordingTree,
            out IncompleteBallisticFinalizationResult result)
        {
            // Side-effect-free: the finalization-cache producer calls this on the
            // periodic refresh path, so all recording mutation must stay in Apply().
            if (IsAlreadyClassifiedDestroyed(recording))
            {
                result = default(IncompleteBallisticFinalizationResult);
                LogAlreadyClassifiedDestroyedSkip(recording, "TryBuildDefaultFinalizationResult", "cache-refresh");
                return false;
            }

            // Background / periodic-refresh path: a sub-surface Destroyed verdict
            // here is frequently a transient solver-teardown artifact that the next
            // refresh self-corrects, so log it at Verbose (not WARN). The one-shot
            // scene-exit caller (TryApply...) keeps the authoritative WARN default.
            return TryFinalizeRecording(
                recording, vessel, commitUT, recordingTree, out result,
                warnOnSubSurfaceStart: false);
        }

        internal static bool IsAlreadyClassifiedDestroyed(Recording recording)
        {
            return recording != null
                && recording.TerminalStateValue.HasValue
                && recording.TerminalStateValue.Value == TerminalState.Destroyed;
        }

        /// <summary>
        /// Clears a stale <c>Destroyed</c> terminal verdict on a recording that
        /// is being re-armed for active recording (Re-Fly resume / quickload).
        /// The earlier verdict came from <c>TryFinalizeRecording</c>'s sub-surface
        /// path firing on a transient <c>NullSolver</c> live-orbit fallback (e.g.
        /// during stage decouple). Once the player rewinds and resumes flight,
        /// the vessel is alive again, but the cached verdict makes
        /// <see cref="IsAlreadyClassifiedDestroyed"/> short-circuit every
        /// FinalizerCache refresh thereafter. Clearing
        /// <c>TerminalStateValue</c> + <c>ExplicitEndUT</c> releases that
        /// short-circuit so the next refresh observes the live (now orbiting)
        /// state. It also clears <see cref="Recording.VesselDestroyed"/>: a recorder flush
        /// (<c>ParsekFlight.PropagateRecorderDestructionToTreeRecording</c>, e.g. the Limbo stash
        /// on F9) can leave it set with no terminal yet, and finalization reads it as a
        /// destroyed leaf. Returns <c>true</c> when a stale verdict or flag was actually cleared,
        /// so callers can attribute the log line to a real state change.
        /// </summary>
        internal static bool ClearStaleDestroyedTerminalForResume(
            Recording recording,
            string logContext)
        {
            bool clearedFlag = false;
            if (recording != null && recording.VesselDestroyed)
            {
                recording.VesselDestroyed = false;
                recording.MarkFilesDirty();
                clearedFlag = true;
                ParsekLog.Info("Extrapolator",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}: cleared recorder destruction flag for resume rec={1} terminal={2}",
                        string.IsNullOrEmpty(logContext) ? "ResumeRecording" : logContext,
                        recording.RecordingId ?? "(null)",
                        recording.TerminalStateValue.HasValue
                            ? recording.TerminalStateValue.Value.ToString()
                            : "null"));
            }

            if (!IsAlreadyClassifiedDestroyed(recording))
                return clearedFlag;

            string recordingId = recording.RecordingId ?? "(null)";
            double previousTerminalUT = !double.IsNaN(recording.ExplicitEndUT)
                ? recording.ExplicitEndUT
                : recording.EndUT;

            // Retraction: the seam deliberately keeps the existing crew end states
            // (see KerbalsModule.InvalidateCrewEndStatesForTerminalStamp).
            recording.StampTerminalState(null, "ClearStaleDestroyedTerminalForResume");
            recording.ExplicitEndUT = double.NaN;
            recording.MarkFilesDirty();

            ParsekLog.Info("Extrapolator",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: cleared stale Destroyed terminal for resume rec={1} previousTerminalUT={2:F1}; " +
                    "FinalizerCache will re-evaluate on next refresh",
                    string.IsNullOrEmpty(logContext) ? "ResumeRecording" : logContext,
                    recordingId,
                    previousTerminalUT));
            return true;
        }

        internal static void LogAlreadyClassifiedDestroyedSkip(
            Recording recording,
            string context,
            string reason)
        {
            string recordingId = recording?.RecordingId ?? "(null)";
            double terminalUT = double.NaN;
            if (recording != null)
                terminalUT = !double.IsNaN(recording.ExplicitEndUT)
                    ? recording.ExplicitEndUT
                    : recording.EndUT;
            ParsekLog.VerboseRateLimited("Extrapolator", $"subsurface-destroyed-skip.{recordingId}",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: already classified Destroyed at terminalUT={1:F1}; skipping re-run " +
                    "(rec={2}, reason={3})",
                    string.IsNullOrEmpty(context) ? "TryFinalizeRecording" : context,
                    terminalUT,
                    recordingId,
                    reason ?? "(none)"),
                5.0);
        }

        internal static bool LogSubSurfaceDestroyedClassificationOnce(
            string recordingId,
            double terminalUT,
            string bodyName,
            double altitude,
            double threshold,
            bool warnOnSubSurfaceStart = true)
        {
            string key = string.IsNullOrEmpty(recordingId) ? "(null)" : recordingId;
            if (!subSurfaceDestroyedClassificationLogs.Add(key))
                return false;

            string rejectedMessage = string.Format(
                CultureInfo.InvariantCulture,
                "Start rejected: sub-surface state rec={0} body={1} ut={2:F3} alt={3:F1} " +
                "(threshold={4:F1}); classifying recording as Destroyed",
                key,
                bodyName ?? "(unknown-body)",
                terminalUT,
                altitude,
                threshold);
            string classifiedMessage = string.Format(
                CultureInfo.InvariantCulture,
                "TryFinalizeRecording: classified Destroyed by sub-surface path " +
                "rec={0} terminalUT={1:F1} body={2} alt={3:F1} threshold={4:F1}",
                key,
                terminalUT,
                bodyName ?? "(unknown-body)",
                altitude,
                threshold);

            // The sub-surface Destroyed verdict is authoritative on the one-shot
            // scene-exit path (warnOnSubSurfaceStart: true) but is a transient,
            // self-correcting artifact on the per-refresh background path: at the
            // backgrounded_loaded frame the live orbit solver is briefly torn down,
            // the start-state collapses to the body origin (alt ~ -Radius), and the
            // next refresh re-reads the real (e.g. Landed) state. The background
            // caller passes warnOnSubSurfaceStart: false so that expected transient
            // logs at Verbose, per the logging convention (self-correcting per-frame
            // transients are not WARN). The classification itself is unchanged.
            if (warnOnSubSurfaceStart)
            {
                ParsekLog.Warn("Extrapolator", rejectedMessage);
                ParsekLog.Info("Extrapolator", classifiedMessage);
            }
            else
            {
                ParsekLog.Verbose("Extrapolator", rejectedMessage);
                ParsekLog.Verbose("Extrapolator", classifiedMessage);
            }
            return true;
        }

        internal static bool TryCompleteFinalizationFromPatchedSnapshotForTesting(
            Recording recording,
            PatchedConicSnapshotResult snapshot,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            TryBuildStartStateProvider buildLiveStartState,
            ExtrapolateProvider extrapolate,
            out IncompleteBallisticFinalizationResult result)
        {
            return TryCompleteFinalizationFromPatchedSnapshotForTesting(
                recording,
                snapshot,
                bodies,
                buildLiveStartState,
                extrapolate,
                null,
                out result);
        }

        internal static bool TryCompleteFinalizationFromPatchedSnapshotForTesting(
            Recording recording,
            PatchedConicSnapshotResult snapshot,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            TryBuildStartStateProvider buildLiveStartState,
            ExtrapolateProvider extrapolate,
            RecordingTree recordingTree,
            out IncompleteBallisticFinalizationResult result)
        {
            return TryCompleteFinalizationFromPatchedSnapshot(
                recording,
                snapshot,
                bodies,
                UnityEngine.Quaternion.identity,
                buildLiveStartState,
                extrapolate,
                recordingTree,
                out result);
        }

        /// <param name="liveVesselConfirmedAlive">The production caller's liveness read of the
        /// vessel the live-orbit fallback samples (<see cref="IsLiveVesselAlive"/>); false
        /// keeps the unconfirmed no-solver classification.</param>
        /// <param name="spinAngularVelocityVesselLocal">The live vessel's spin in the
        /// <see cref="OrbitSegment.angularVelocity"/> contract (zero = not spinning).</param>
        internal static bool TryCompleteFinalizationFromPatchedSnapshotForTesting(
            Recording recording,
            PatchedConicSnapshotResult snapshot,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            TryBuildStartStateProvider buildLiveStartState,
            ExtrapolateProvider extrapolate,
            RecordingTree recordingTree,
            bool liveVesselConfirmedAlive,
            UnityEngine.Vector3 spinAngularVelocityVesselLocal,
            out IncompleteBallisticFinalizationResult result)
        {
            return TryCompleteFinalizationFromPatchedSnapshot(
                recording,
                snapshot,
                bodies,
                UnityEngine.Quaternion.identity,
                buildLiveStartState,
                extrapolate,
                recordingTree,
                out result,
                warnOnSubSurfaceStart: true,
                liveVesselConfirmedAlive: liveVesselConfirmedAlive,
                spinAngularVelocityVesselLocal: spinAngularVelocityVesselLocal);
        }

        private static bool TryCompleteFinalizationFromPatchedSnapshot(
            Recording recording,
            PatchedConicSnapshotResult snapshot,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            UnityEngine.Quaternion frozenWorldRotation,
            TryBuildStartStateProvider buildLiveStartState,
            ExtrapolateProvider extrapolate,
            RecordingTree recordingTree,
            out IncompleteBallisticFinalizationResult result,
            bool warnOnSubSurfaceStart = true,
            bool liveVesselConfirmedAlive = false,
            UnityEngine.Vector3 spinAngularVelocityVesselLocal = default(UnityEngine.Vector3))
        {
            result = default(IncompleteBallisticFinalizationResult);
            string recordingId = recording?.RecordingId ?? "(null)";
            var appendedSegments = new List<OrbitSegment>();

            if (snapshot.Segments != null && snapshot.Segments.Count > 0)
            {
                appendedSegments.AddRange(snapshot.Segments);
                if (TryReseedFirstPredictedTailSegmentFromRecordedAnchor(
                        recording,
                        appendedSegments,
                        (TrajectoryPoint anchor, OrbitSegment original, out OrbitSegment reseeded,
                            out double rawOffset, out double residualOffset, out string buildReason) =>
                            TryBuildReseededPredictedTailSegmentFromRecordedAnchor(
                                recording,
                                anchor,
                                original,
                                out reseeded,
                                out rawOffset,
                                out residualOffset,
                                out buildReason),
                        out PredictedTailReseedDiagnostics reseedDiagnostics))
                {
                    ParsekLog.Info("Extrapolator",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Predicted orbit-tail reseeded: rec={0} segmentIndex={1} anchorUT={2:F3} " +
                            "source={3} gap={4:F3}s originalStartUT={5:F3} newStartUT={6:F3} " +
                            "rawMeters={7:F2} residualMeters={8:F2}",
                            recordingId,
                            reseedDiagnostics.SegmentIndex,
                            reseedDiagnostics.AnchorUT,
                            reseedDiagnostics.AnchorSource ?? "(unknown)",
                            reseedDiagnostics.GapSeconds,
                            reseedDiagnostics.OriginalStartUT,
                            reseedDiagnostics.NewStartUT,
                            reseedDiagnostics.RawOffsetMeters,
                            reseedDiagnostics.ResidualOffsetMeters));
                }
                else
                {
                    ParsekLog.Verbose("Extrapolator",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Predicted orbit-tail reseed skipped: rec={0} reason={1}",
                            recordingId,
                            reseedDiagnostics.Reason ?? "(unknown)"));
                }

                SeedPredictedSegmentOrbitalFrameRotations(
                    recordingId,
                    appendedSegments,
                    frozenWorldRotation,
                    bodies,
                    spinAngularVelocityVesselLocal);
                result.patchedSegmentCount = snapshot.CapturedPatchCount;
            }
            else if (snapshot.FailureReason != PatchedConicSnapshotFailureReason.None)
            {
                // #576: rate-limit per (recordingId, failureReason). NullSolver
                // is the expected no-solver path for destroyed stock debris/EVA
                // vessels and still falls through to the live-orbit fallback.
                // Other snapshot failures are unexpected enough to stay WARN.
                string key = $"finalize-snapshot-failed-{recordingId}-{snapshot.FailureReason}";
                string message =
                    $"TryFinalizeRecording: patched-conic snapshot failed for '{recordingId}' " +
                    $"with {snapshot.FailureReason}; falling back to live orbit state";
                if (snapshot.FailureReason == PatchedConicSnapshotFailureReason.NullSolver)
                {
                    ParsekLog.VerboseRateLimited("Extrapolator",
                        key,
                        message,
                        minIntervalSeconds: 30.0);
                }
                else
                {
                    ParsekLog.WarnRateLimited("Extrapolator",
                        key,
                        $"TryFinalizeRecording: patched-conic snapshot failed for '{recordingId}' " +
                        $"with {snapshot.FailureReason}; skipping live orbit fallback",
                        minIntervalSeconds: 30.0);
                }
            }

            // Early ascent / transient patched-conic failures (`MissingPatchBody`,
            // `PatchLimitUnavailable`, `UpdateFailed`, `NonFinitePatchElements`)
            // mean the vessel is alive
            // but its patched-conic chain isn't fully populated yet — e.g. a
            // freshly-launched rocket in its first 30 s where KSP has not yet
            // computed a full coast chain. The live-orbit fallback via
            // `vessel.orbit.getPositionAtUT(commitUT)` returns origin-adjacent
            // coordinates for those vessels, so the sub-surface guard in
            // `BallisticExtrapolator.Extrapolate` misfires and classifies a
            // perfectly healthy ascending rocket as `Destroyed`. That terminal
            // then gets cached by the finalization cache producer (refresh
            // accepted: terminal=Destroyed) and risks poisoning every live
            // recording within the first few seconds of flight.
            //
            // Only `NullSolver` (vessel has no patched-conic solver at all) or
            // `None` (snapshot succeeded) are safe to extrapolate from:
            // NullSolver is the destroyed-vessel fingerprint the sub-surface
            // guard was designed for, and None means we have real segments.
            // Everything else: bail out without touching the recording; the
            // next refresh (or scene-exit finalizer) will try again once the
            // patched-conic chain is valid.
            if (snapshot.FailureReason != PatchedConicSnapshotFailureReason.None
                && snapshot.FailureReason != PatchedConicSnapshotFailureReason.NullSolver
                && appendedSegments.Count == 0)
            {
                ParsekLog.Verbose("Extrapolator",
                    $"TryFinalizeRecording: skipping live-orbit fallback for '{recordingId}' " +
                    $"because patched-conic failure {snapshot.FailureReason} " +
                    "indicates transient early-ascent state, not a destroyed vessel");
                return false;
            }

            if (snapshot.EncounteredManeuverNode && appendedSegments.Count > 0)
            {
                // The snapshot stops at the patch that ends at the node, so the stock coast up
                // to it is real; a vessel nobody flies never makes the burn, so the tail
                // continues from the node on the unburned conic (the propagation below starts
                // at the last kept patch's end).
                ParsekLog.Info("PatchedSnapshot", string.Format(
                    CultureInfo.InvariantCulture,
                    "TryFinalizeRecording: maneuver-node boundary detected for '{0}'; keeping {1} stock " +
                    "patch(es) up to the node at UT={2:F1} and propagating the unburned coast from there",
                    recordingId,
                    appendedSegments.Count,
                    appendedSegments[appendedSegments.Count - 1].endUT));
            }

            if (TryShortCircuitSolverPredictedImpact(
                recordingId,
                appendedSegments,
                bodies,
                out double impactTerminalUT))
            {
                result.appendedOrbitSegments = appendedSegments;
                result.terminalState = TerminalState.Destroyed;
                result.terminalUT = impactTerminalUT;
                return true;
            }

            BallisticStateVector startState;
            // Set only on the live-vessel-orbit fallback branch below (no predicted tail to
            // propagate from). It is one half of the no-solver destroyed fingerprint - see
            // IsNoSolverDestroyedFallback.
            bool usedLiveOrbitFallback = false;
            // Set when the propagation starts at the last kept patch's end on that patch's own
            // conic, so a final-conic ending there can be moved back to the patch start.
            bool startedAtLastPatchEnd = false;
            if (appendedSegments.Count > 0
                && BallisticExtrapolator.TryFindAtmosphericReentryClip(
                    (IReadOnlyList<OrbitSegment>)appendedSegments,
                    bodies,
                    out int reentryClipIndex,
                    out double atmosphereEntryUT))
            {
                // The captured patched-conic tail re-enters an atmospheric body:
                // its periapsis is below the periapsis floor (deletion altitude or
                // highest terrain), so KSP's transition-less closed ellipse would run
                // underground or through stock's deletion zone on playback. Clip the
                // predicted segments at the descending atmosphere-entry crossing and
                // hand the atmospheric descent to the ballistic extrapolator, which
                // terminates at the ground impact (or at the first low point under the
                // deletion altitude) instead of looping the ellipse.
                OrbitSegment clipSegment = appendedSegments[reentryClipIndex];
                for (int i = appendedSegments.Count - 1; i > reentryClipIndex; i--)
                    appendedSegments.RemoveAt(i);
                if (atmosphereEntryUT > clipSegment.startUT + 1e-6)
                {
                    // Segment has an above-atmosphere arc before re-entry: keep it,
                    // truncated to the atmosphere-entry crossing.
                    clipSegment.endUT = atmosphereEntryUT;
                    appendedSegments[reentryClipIndex] = clipSegment;
                }
                else
                {
                    // Segment is entirely a re-entry (started at/below the boundary):
                    // drop it so no zero-length predicted segment is left behind; the
                    // ballistic descent below covers it from its start.
                    appendedSegments.RemoveAt(reentryClipIndex);
                }
                result.patchedSegmentCount = appendedSegments.Count;

                ParsekLog.Info("Extrapolator",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "TryFinalizeRecording: clipped re-entering predicted orbit for '{0}' at atmosphere-entry " +
                        "UT={1:F1} (kept {2} predicted segment(s)); handing atmospheric descent to ballistic extrapolator",
                        recordingId ?? "(null)",
                        atmosphereEntryUT,
                        appendedSegments.Count));

                if (!TryBuildStartStateFromSegment(clipSegment, bodies, atmosphereEntryUT, out startState))
                {
                    ParsekLog.Warn("Extrapolator",
                        $"TryFinalizeRecording: failed to propagate clipped re-entry segment for '{recordingId}' " +
                        $"(body={clipSegment.bodyName ?? "(null)"}, atmosphereEntryUT={atmosphereEntryUT:F1})");
                    return false;
                }
            }
            else if (appendedSegments.Count > 0)
            {
                OrbitSegment lastSegment = appendedSegments[appendedSegments.Count - 1];
                if (!TryBuildStartStateFromSegment(lastSegment, bodies, out startState))
                {
                    ParsekLog.Warn("Extrapolator",
                        $"TryFinalizeRecording: failed to propagate terminal predicted segment for '{recordingId}' " +
                        $"(body={lastSegment.bodyName ?? "(null)"}, endUT={lastSegment.endUT:F1})");
                    return false;
                }
                startedAtLastPatchEnd = true;
            }
            else if (buildLiveStartState == null || !buildLiveStartState(out startState))
            {
                ParsekLog.Warn("Extrapolator",
                    $"TryFinalizeRecording: failed to sample live vessel orbit for '{recordingId}'");
                return false;
            }
            else
            {
                usedLiveOrbitFallback = true;
            }

            ExtrapolationResult extrapolated = extrapolate != null
                ? extrapolate(startState, bodies)
                : BallisticExtrapolator.Extrapolate(startState, bodies);

            // COMPENSATING CLASSIFICATION for the site-2 frame fix (calibration run
            // 2026-08-04_2142). Before it, this fallback's absolute-world seed collapsed to
            // |r| ~ 0 under KSP's vessel-centred floating origin, so every no-solver
            // fallback reached `SubSurfaceStart` and every one of them was classified
            // Destroyed (subject to the recorded-point suppression below). With the seed in
            // the extrapolator's own frame that accident is gone, and the same population
            // must keep its verdict on the honest signal - otherwise `ParsekFlight`'s
            // fallback `DetermineTerminalState(v.situation, v)` silently overwrites it with
            // SUB_ORBITAL (see `ShouldApplyExtrapolatorResult`'s docstring). Overriding
            // BEFORE the segment append keeps the pre-fix shape exactly: no appended
            // segments, terminal at the fallback's own UT, and the same
            // populate -> suppress -> recover machinery downstream.
            if (usedLiveOrbitFallback
                && liveVesselConfirmedAlive
                && snapshot.FailureReason == PatchedConicSnapshotFailureReason.NullSolver
                && extrapolated.failureReason != ExtrapolationFailureReason.SubSurfaceStart)
            {
                // Only the active vessel carries a patched-conic solver (decompiled
                // Vessel.MakeActive / MakeInactive), so a NullSolver snapshot is every debris
                // stage, EVA kerbal and undocked craft the player is not flying. Its live orbit
                // is its real coast; follow it to its natural ending.
                if (extrapolated.terminalState == TerminalState.Destroyed
                    && TryFindOpenParachuteAtUT(recording, startState.ut, out uint liveChutePid))
                {
                    // No drag model: a descent under canopy would read as a ballistic impact.
                    ParsekLog.VerboseRateLimited("Extrapolator",
                        "no-solver-live-chute." + recordingId,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "TryFinalizeRecording: solver-less live vessel '{0}' has an open parachute " +
                            "(pid={1}) at UT={2:F3}; declining the ballistic tail",
                            recordingId,
                            liveChutePid,
                            startState.ut),
                        minIntervalSeconds: 30.0);
                    return false;
                }

                ParsekLog.VerboseRateLimited("Extrapolator",
                    "no-solver-live-coast." + recordingId,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "TryFinalizeRecording: solver-less live vessel '{0}' follows its live orbit " +
                        "(body={1}, startUT={2:F3}, startAlt={3:F1}) -> terminal={4} terminalUT={5:F1} segments={6}",
                        recordingId,
                        startState.bodyName ?? "(null)",
                        startState.ut,
                        ResolveStartAltitude(startState, bodies),
                        extrapolated.terminalState,
                        extrapolated.terminalUT,
                        extrapolated.segments != null ? extrapolated.segments.Count : 0),
                    minIntervalSeconds: 30.0);
            }
            else if (IsNoSolverDestroyedFallback(
                    snapshot.FailureReason,
                    usedLiveOrbitFallback,
                    extrapolated.failureReason))
            {
                extrapolated = BuildNoSolverDestroyedResult(startState);
                string noSolverMessage = string.Format(
                    CultureInfo.InvariantCulture,
                    "TryFinalizeRecording: no-solver live-orbit fallback for '{0}' classifies Destroyed " +
                    "(snapshotFailure={1}, body={2}, startUT={3:F3}, startAlt={4:F1}); " +
                    "predicted tail discarded",
                    recordingId,
                    snapshot.FailureReason,
                    startState.bodyName ?? "(null)",
                    startState.ut,
                    ResolveStartAltitude(startState, bodies));
                if (warnOnSubSurfaceStart)
                {
                    ParsekLog.WarnRateLimited("Extrapolator",
                        "no-solver-destroyed-fallback." + recordingId,
                        noSolverMessage,
                        minIntervalSeconds: 30.0);
                }
                else
                {
                    ParsekLog.VerboseRateLimited("Extrapolator",
                        "no-solver-destroyed-fallback." + recordingId,
                        noSolverMessage,
                        minIntervalSeconds: 30.0);
                }
            }

            if (startedAtLastPatchEnd)
            {
                TryMoveFinalConicEndingToPatchStart(
                    recordingId,
                    appendedSegments,
                    ref extrapolated,
                    startState.ut,
                    bodies,
                    recording == null ? double.NaN : recording.EndUT);
            }

            if (extrapolated.segments != null)
            {
                for (int i = 0; i < extrapolated.segments.Count; i++)
                {
                    OrbitSegment segment = extrapolated.segments[i];
                    if (segment.endUT > segment.startUT)
                        appendedSegments.Add(segment);
                }
            }
            StampPredictedSegmentSpin(recordingId, appendedSegments, spinAngularVelocityVesselLocal);

            result.appendedOrbitSegments = appendedSegments.Count > 0 ? appendedSegments : null;
            result.extrapolatedSegmentCount = extrapolated.segments != null
                ? extrapolated.segments.Count
                : 0;
            result.terminalState = ApplyPeriapsisFloorToExtrapolatedTerminal(
                extrapolated.terminalState,
                appendedSegments,
                bodies,
                recordingId,
                extrapolated.endedAtGroundScanEnd);
            result.groundScanEndOrbit = IsGroundScanEndOrbit(result.terminalState, extrapolated);
            result.terminalUT = extrapolated.terminalUT;
            result.extrapolationFailureReason = extrapolated.failureReason;
            if (IsDestroyedVesselStartFingerprint(extrapolated.failureReason))
            {
                PopulateSubSurfaceDestroyedDetails(
                    startState,
                    extrapolated,
                    bodies,
                    ref result);

                if (ShouldSuppressSubSurfaceDestroyedFromRecordedPoint(
                    recording,
                    snapshot,
                    startState,
                    result,
                    recordingTree,
                    out TrajectoryPoint recordedPoint,
                    out string recordedPointSource,
                    out double recordedPointDeltaUT,
                    out double recordingStartUT))
                {
                    // Before falling through to suppression, try to extrapolate
                    // forward from the recorded point itself. The recorded
                    // sample is body-fixed and above ground (the suppression
                    // check filtered for that), and when it carries a recorded
                    // velocity we can reseed an orbit + propagate it through
                    // the same downstream extrapolator path that the working
                    // PatchedConicSnapshot branch uses. Without this recovery,
                    // a sub-orbital recording whose vessel solver was torn down
                    // (NullSolver fingerprint) stays at the recorder's
                    // instantaneous SubOrbital tag even though its predicted
                    // trajectory dives well below atmosphere — leaving the
                    // crash invisible to the STASH / Unfinished Flights gate.
                    //
                    // Skip recovery when the recorded point came from a
                    // parent's EVA structural snapshot: that velocity belongs
                    // to the parent vessel at EVA-UT, not the EVA child's
                    // post-separation jetpack trajectory, so reseeding from
                    // it would commit a wrong terminal on the child. The
                    // pre-fix suppression behaviour was correct for that
                    // population — preserve it.
                    //
                    // Skip it too when a parachute is open at the recorded point: the
                    // extrapolator has no drag model, so a slow descent under canopy
                    // always reads as a ballistic impact. The suppression below keeps
                    // the recorder's SubOrbital verdict for that vessel.
                    BallisticStateVector recoveryStartState = default(BallisticStateVector);
                    string recoveryFailureReason = "parent-structural-eva-source";
                    bool recoveryEligible =
                        !IsParentEvaStructuralRecoverySource(recordedPointSource);
                    if (recoveryEligible
                        && TryFindOpenParachuteAtUT(recording, recordedPoint.ut, out uint openChutePid))
                    {
                        recoveryEligible = false;
                        recoveryFailureReason = string.Format(
                            CultureInfo.InvariantCulture,
                            "open-parachute pid={0}",
                            openChutePid);
                    }
                    bool recoveryBuilt = recoveryEligible
                        && TryBuildRecoveryStartStateFromRecordedPoint(
                            recording,
                            recordedPoint,
                            bodies,
                            out recoveryStartState,
                            out recoveryFailureReason);

                    if (recoveryBuilt)
                    {
                        ExtrapolationResult recovered = extrapolate != null
                            ? extrapolate(recoveryStartState, bodies)
                            : BallisticExtrapolator.Extrapolate(recoveryStartState, bodies);

                        // Only adopt the recovery if it produced something
                        // strictly better than the sub-surface verdict it was
                        // meant to replace. Anything still SubSurfaceStart means
                        // the reseeded orbit also collapses underground (a
                        // pathological recorded velocity); fall through to the
                        // existing suppression in that case.
                        if (recovered.failureReason != ExtrapolationFailureReason.SubSurfaceStart)
                        {
                            appendedSegments.Clear();
                            if (recovered.segments != null)
                            {
                                for (int i = 0; i < recovered.segments.Count; i++)
                                {
                                    OrbitSegment seg = recovered.segments[i];
                                    if (seg.endUT > seg.startUT)
                                        appendedSegments.Add(seg);
                                }
                            }

                            result.appendedOrbitSegments = appendedSegments.Count > 0 ? appendedSegments : null;
                            result.extrapolatedSegmentCount = recovered.segments != null
                                ? recovered.segments.Count
                                : 0;
                            result.terminalState = ApplyPeriapsisFloorToExtrapolatedTerminal(
                                recovered.terminalState,
                                appendedSegments,
                                bodies,
                                recordingId,
                                recovered.endedAtGroundScanEnd);
                            result.groundScanEndOrbit = IsGroundScanEndOrbit(result.terminalState, recovered);
                            result.terminalUT = recovered.terminalUT;
                            result.extrapolationFailureReason = recovered.failureReason;
                            // Recovery replaces the sub-surface-Destroyed verdict
                            // wholesale; clear every field the SubSurfaceStart
                            // branch populated so the result is self-contained
                            // against future callers reading them.
                            result.subSurfaceDestroyedBodyName = null;
                            result.subSurfaceDestroyedAltitude = 0.0;
                            result.subSurfaceDestroyedThreshold = 0.0;
                            result.terminalPosition = null;
                            result.terrainHeightAtEnd = null;
                            result.terminalOrbit = null;

                            if (IsTerminalOrbitFromLastSegment(result.terminalState, recovered)
                                && appendedSegments.Count > 0)
                            {
                                result.terminalOrbit = RecordingFinalizationTerminalOrbit.FromSegment(
                                    appendedSegments[appendedSegments.Count - 1]);
                            }

                            ParsekLog.Info("Extrapolator",
                                string.Format(
                                    CultureInfo.InvariantCulture,
                                    "TryFinalizeRecording: recovered sub-surface live-orbit fallback for '{0}' " +
                                    "by extrapolating recorded surface point (pointUT={1:F3}, source={2}, " +
                                    "recordedAlt={3:F1}) -> terminal={4} terminalUT={5:F1} appendedSegments={6}",
                                    recordingId,
                                    recordedPoint.ut,
                                    recordedPointSource ?? "(unknown)",
                                    recordedPoint.altitude,
                                    recovered.terminalState,
                                    recovered.terminalUT,
                                    appendedSegments.Count));

                            double recordingEndUTForRecovery = recording == null
                                ? double.NaN
                                : recording.EndUT;
                            return ShouldApplyExtrapolatorResult(
                                appendedSegments.Count,
                                result.terminalUT,
                                recordingEndUTForRecovery,
                                recovered.failureReason);
                        }

                        // Rate-limit per (recordingId, decline-category): a
                        // recording stuck in this failure mode would otherwise
                        // re-log every cache-refresh tick. 30s window matches
                        // the suppression WARN that fires alongside.
                        ParsekLog.VerboseRateLimited(
                            "Extrapolator",
                            "subsurface-destroyed-recovery-stillsubsurface." + recordingId,
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "TryFinalizeRecording: recorded-point recovery for '{0}' also produced " +
                                "SubSurfaceStart (pointUT={1:F3}, source={2}); falling through to suppression",
                                recordingId,
                                recordedPoint.ut,
                                recordedPointSource ?? "(unknown)"),
                            minIntervalSeconds: 30.0);
                    }
                    else
                    {
                        ParsekLog.VerboseRateLimited(
                            "Extrapolator",
                            "subsurface-destroyed-recovery-declined." + recordingId,
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "TryFinalizeRecording: recorded-point recovery declined for '{0}' " +
                                "(pointUT={1:F3}, source={2}, reason={3}); falling through to suppression",
                                recordingId,
                                recordedPoint.ut,
                                recordedPointSource ?? "(unknown)",
                                recoveryFailureReason ?? "(none)"),
                            minIntervalSeconds: 30.0);
                    }

                    ParsekLog.WarnRateLimited(
                        "Extrapolator",
                        "subsurface-destroyed-recorded-start-contradiction." + recordingId,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "TryFinalizeRecording: suppressing sub-surface Destroyed for '{0}' " +
                            "because a nearby recorded surface point contradicts the live-orbit fallback " +
                            "(snapshotFailure={1}, startUT={2:F3}, recordingStartUT={3:F3}, " +
                            "pointUT={4:F3}, deltaUT={5:F3}, source={6}, recordedBody={7}, " +
                            "liveBody={8}, recordedAlt={9:F1}, liveAlt={10:F1}, threshold={11:F1})",
                            recordingId,
                            snapshot.FailureReason,
                            startState.ut,
                            recordingStartUT,
                            recordedPoint.ut,
                            recordedPointDeltaUT,
                            recordedPointSource ?? "(unknown)",
                            recordedPoint.bodyName ?? "(null)",
                            startState.bodyName ?? "(null)",
                            recordedPoint.altitude,
                            result.subSurfaceDestroyedAltitude,
                            result.subSurfaceDestroyedThreshold),
                        minIntervalSeconds: 30.0);
                    return false;
                }
            }

            if (IsTerminalOrbitFromLastSegment(result.terminalState, extrapolated) && appendedSegments.Count > 0)
                result.terminalOrbit =
                    RecordingFinalizationTerminalOrbit.FromSegment(appendedSegments[appendedSegments.Count - 1]);

            double recordingEndUT = recording == null ? double.NaN : recording.EndUT;
            bool applied = ShouldApplyExtrapolatorResult(
                appendedSegments.Count,
                result.terminalUT,
                recordingEndUT,
                extrapolated.failureReason);
            if (!applied)
            {
                ParsekLog.Warn("Extrapolator",
                    $"TryFinalizeRecording: no extended lifetime produced for '{recordingId}' " +
                    $"(terminal={result.terminalState}, terminalUT={result.terminalUT:F1}, failure={extrapolated.failureReason})");
            }
            else if (extrapolated.failureReason == ExtrapolationFailureReason.SubSurfaceStart)
            {
                LogSubSurfaceDestroyedClassificationOnce(
                    recordingId,
                    result.terminalUT,
                    result.subSurfaceDestroyedBodyName,
                    result.subSurfaceDestroyedAltitude,
                    result.subSurfaceDestroyedThreshold,
                    warnOnSubSurfaceStart);
            }

            return applied;
        }

        /// <summary>
        /// Pure: does the finalized terminal orbit come from the last appended segment? An
        /// Orbiting ending always; a SubOrbital one when it is a final-conic ending (owner
        /// ruling Q8: an open conic around a body with no parent, which spawns on its path
        /// through <see cref="EscapeTrajectoryTerminal"/>).
        /// </summary>
        internal static bool IsTerminalOrbitFromLastSegment(
            TerminalState? terminalState,
            ExtrapolationResult extrapolated)
        {
            if (!terminalState.HasValue)
                return false;
            if (terminalState.Value == TerminalState.Orbiting)
                return true;
            return terminalState.Value == TerminalState.SubOrbital && extrapolated.endedOnFinalConic;
        }

        /// <summary>
        /// Pure: when the propagation started at the last kept stock patch's end
        /// (<paramref name="propagationStartUT"/>) and ended at once on that same conic as its
        /// final conic (owner ruling Q8), the flight entered its final conic at the patch START
        /// (the sphere-of-influence entry the stock solver already found), not at the patch
        /// end a period or more later. Trims that patch to the settle span from its start
        /// (never before <paramref name="recordingEndUT"/>), drops the extrapolator's own
        /// settle segment and moves the terminal UT there. False (and nothing changed) for
        /// any other result.
        /// </summary>
        internal static bool TryMoveFinalConicEndingToPatchStart(
            string recordingId,
            List<OrbitSegment> appendedSegments,
            ref ExtrapolationResult extrapolated,
            double propagationStartUT,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            double recordingEndUT)
        {
            if (!extrapolated.endedOnFinalConic
                || appendedSegments == null
                || appendedSegments.Count == 0
                || !IsFinite(extrapolated.finalConicStartUT)
                || Math.Abs(extrapolated.finalConicStartUT - propagationStartUT) > 1e-6)
            {
                return false;
            }

            OrbitSegment last = appendedSegments[appendedSegments.Count - 1];
            if (!string.Equals(last.bodyName, extrapolated.terminalBodyName, StringComparison.Ordinal))
                return false;

            double period = double.NaN;
            if (last.semiMajorAxis > 0.0
                && last.eccentricity < 1.0
                && bodies != null
                && bodies.TryGetValue(last.bodyName, out ExtrapolationBody body)
                && body != null
                && body.GravitationalParameter > 0.0)
            {
                period = 2.0 * Math.PI * Math.Sqrt(
                    last.semiMajorAxis * last.semiMajorAxis * last.semiMajorAxis / body.GravitationalParameter);
            }

            double newEndUT = last.startUT + BallisticExtrapolator.ResolveFinalConicSettleSeconds(period);
            if (IsFinite(recordingEndUT) && newEndUT < recordingEndUT)
                newEndUT = recordingEndUT;
            if (!(newEndUT < last.endUT - 1e-6) || !(newEndUT > last.startUT))
                return false;

            double oldEndUT = last.endUT;
            last.endUT = newEndUT;
            appendedSegments[appendedSegments.Count - 1] = last;
            extrapolated.segments = new List<OrbitSegment>();
            extrapolated.terminalUT = newEndUT;
            extrapolated.finalConicStartUT = last.startUT;
            ParsekLog.Info("Extrapolator", string.Format(
                CultureInfo.InvariantCulture,
                "TryFinalizeRecording: final conic of '{0}' is the last stock patch; ending moved to its " +
                "entry (body={1} enteredUT={2:F3} terminalUT={3:F3} patchEndUT={4:F3} ecc={5:F5})",
                recordingId ?? "(null)",
                last.bodyName ?? "(null)",
                last.startUT,
                newEndUT,
                oldEndUT,
                last.eccentricity));
            return true;
        }

        /// <summary>
        /// The destroyed-vessel start fingerprint, in either of its two forms:
        /// <see cref="ExtrapolationFailureReason.SubSurfaceStart"/> (the live orbit's own
        /// state really is below the surface) and
        /// <see cref="ExtrapolationFailureReason.NoSolverStart"/> (KSP had torn the
        /// patched-conic solver down and there was no predicted tail). Both classify
        /// Destroyed at the start UT with no appended segments, and both must therefore
        /// force-apply past <see cref="ShouldApplyExtrapolatorResult"/>'s
        /// "did it advance anything?" test and be offered to the recorded-point
        /// suppression / recovery path.
        /// </summary>
        internal static bool IsDestroyedVesselStartFingerprint(ExtrapolationFailureReason failureReason)
        {
            return failureReason == ExtrapolationFailureReason.SubSurfaceStart
                || failureReason == ExtrapolationFailureReason.NoSolverStart;
        }

        /// <summary>
        /// True when the finalizer fell back to the LIVE vessel orbit because KSP had torn
        /// the vessel's patched-conic solver down and no predicted tail existed — the
        /// destroyed-vessel fingerprint, stated on the signal that carries it rather than on
        /// the origin-collapsed coordinates the pre-calibration site-2 seed manufactured
        /// (measurement run <c>2026-08-04_2142</c>).
        /// <para>
        /// Deliberately yields to <see cref="ExtrapolationFailureReason.SubSurfaceStart"/>:
        /// when the live orbit is genuinely collapsed the extrapolator's own guard still
        /// fires first and owns the verdict, keeping that path (and every test pinned on it)
        /// byte-for-byte unchanged.
        /// </para>
        /// </summary>
        internal static bool IsNoSolverDestroyedFallback(
            PatchedConicSnapshotFailureReason snapshotFailureReason,
            bool usedLiveOrbitFallback,
            ExtrapolationFailureReason extrapolationFailureReason,
            bool liveVesselConfirmedAlive = false)
        {
            return usedLiveOrbitFallback
                && !liveVesselConfirmedAlive
                && snapshotFailureReason == PatchedConicSnapshotFailureReason.NullSolver
                && extrapolationFailureReason != ExtrapolationFailureReason.SubSurfaceStart;
        }

        /// <summary>
        /// Whether the career has unlocked patched conics, read as stock's private
        /// <c>Vessel.patchedConicsUnlocked()</c> does (decompiled KSP 1.12.5; it gates
        /// <c>Vessel.AttachPatchedConicsSolver</c>, so below it no vessel has a solver): no
        /// upgradeable-facilities scenario (sandbox) means unlocked, else the orbit display mode
        /// of the Tracking Station level must be <c>PatchedConics</c>. Null when the game state
        /// cannot be read. Kept out of line so callers JIT headless.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool? TryReadCareerPatchedConicsUnlocked()
        {
            try
            {
                if (ScenarioUpgradeableFacilities.Instance == null)
                    return true;
                if (GameVariables.Instance == null)
                    return null;
                float level = ScenarioUpgradeableFacilities.GetFacilityLevel(
                    SpaceCenterFacility.TrackingStation);
                return GameVariables.Instance.GetOrbitDisplayMode(level)
                    == GameVariables.OrbitDisplayMode.PatchedConics;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Live: the vessel the live-orbit fallback samples is still a living vessel (stock
        /// <c>Vessel.Die</c> sets <c>State.DEAD</c> before it tears the parts down). Only the
        /// active vessel has a patched-conic solver, so a missing solver alone says nothing
        /// about destruction. An UNLOADED vessel (on rails beyond the load range) has no
        /// loaded parts at all (stock <c>Vessel.Unload</c> clears <c>parts</c>); its parts live
        /// in its protoVessel, so it counts as alive through them. So does one stock is unloading
        /// right now, which still reads loaded (<see cref="VesselUnloadState"/>). Kept out of line
        /// so callers JIT headless.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool IsLiveVesselAlive(Vessel vessel)
        {
            try
            {
                if (vessel == null)
                    return false;
                int loadedPartCount = vessel.parts != null ? vessel.parts.Count : 0;
                int protoPartCount = vessel.protoVessel != null
                    && vessel.protoVessel.protoPartSnapshots != null
                    ? vessel.protoVessel.protoPartSnapshots.Count
                    : 0;
                return IsVesselAliveCore(
                    vessel.state == Vessel.State.DEAD,
                    vessel.loaded && !VesselUnloadState.IsMidUnload(vessel),
                    loadedPartCount,
                    protoPartCount);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Pure: the liveness rule <see cref="IsLiveVesselAlive"/> reads. A dead vessel is never
        /// alive; a loaded one is alive while it still has parts; an unloaded one (no loaded
        /// parts by construction) is alive while its protoVessel still carries part snapshots.
        /// </summary>
        internal static bool IsVesselAliveCore(
            bool stateDead,
            bool loaded,
            int loadedPartCount,
            int protoPartCount)
        {
            if (stateDead)
                return false;
            if (loadedPartCount > 0)
                return true;
            return !loaded && protoPartCount > 0;
        }

        /// <summary>
        /// Live: the vessel's spin in the <see cref="OrbitSegment.angularVelocity"/> contract
        /// (vessel-local, <see cref="TrajectoryMath.ComputeSpinAngularVelocityVesselLocal"/>),
        /// or zero when it is not spinning above <see cref="TrajectoryMath.SpinThreshold"/>.
        /// Kept out of line so callers JIT headless.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static UnityEngine.Vector3 ReadLiveVesselSpin(Vessel vessel)
        {
            try
            {
                if (vessel == null || vessel.transform == null)
                    return UnityEngine.Vector3.zero;
                UnityEngine.Vector3 referenceLocal = vessel.angularVelocity;
                if (!(referenceLocal.magnitude > TrajectoryMath.SpinThreshold))
                    return UnityEngine.Vector3.zero;
                UnityEngine.Transform reference = vessel.ReferenceTransform != null
                    ? vessel.ReferenceTransform
                    : vessel.transform;
                return TrajectoryMath.ComputeSpinAngularVelocityVesselLocal(
                    vessel.transform.rotation,
                    reference.rotation,
                    referenceLocal);
            }
            catch
            {
                return UnityEngine.Vector3.zero;
            }
        }

        /// <summary>
        /// Pure: stamps <paramref name="spin"/> on every predicted segment that carries no spin
        /// of its own, so a tumbling stage keeps tumbling through its tail (playback spins a
        /// segment forward from its boundary attitude, <see cref="TrajectoryMath.IsSpinning"/>).
        /// A spin at or below <see cref="TrajectoryMath.SpinThreshold"/> stamps nothing.
        /// Returns the number of segments stamped.
        /// </summary>
        internal static int StampPredictedSegmentSpin(
            string recordingId,
            IList<OrbitSegment> segments,
            UnityEngine.Vector3 spin)
        {
            if (segments == null || segments.Count == 0)
                return 0;
            float magnitude = spin.magnitude;
            if (float.IsNaN(magnitude) || float.IsInfinity(magnitude) || !(magnitude > TrajectoryMath.SpinThreshold))
                return 0;

            int stamped = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment segment = segments[i];
                if (!segment.isPredicted || TrajectoryMath.IsSpinning(segment))
                    continue;
                segment.angularVelocity = spin;
                segments[i] = segment;
                stamped++;
            }

            if (stamped > 0)
            {
                ParsekLog.VerboseOnChange("Extrapolator",
                    "predicted-spin|" + (recordingId ?? "(null)"),
                    string.Format(CultureInfo.InvariantCulture, "stamped={0}|total={1}", stamped, segments.Count),
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "TryFinalizeRecording: stamped live spin |angVel|={0:F4} rad/s on {1}/{2} predicted segments for '{3}'",
                        magnitude,
                        stamped,
                        segments.Count,
                        recordingId ?? "(null)"));
            }
            return stamped;
        }

        /// <summary>
        /// Pure: the longitude-of-ascending-node shift (degrees) that moves elements built from
        /// a recorded body-fixed sample with the body's CURRENT orientation back to the
        /// orientation it had at the sample's UT: the body turned by 360 * age / rotationPeriod
        /// since, eastward, so the sample's inertial position then lay that far west
        /// (body-fixed lon = inertial lon - rotationAngle(ut), rotationAngle growing with UT).
        /// A rotation about the spin axis moves only the node. 0 for a body that does not
        /// rotate or unusable inputs.
        /// </summary>
        internal static double ComputeHistoricalRotationLanShiftDegrees(
            double sampleUT,
            double currentUT,
            double rotationPeriod,
            bool bodyRotates)
        {
            if (!bodyRotates
                || !IsFinite(sampleUT)
                || !IsFinite(currentUT)
                || !IsFinite(rotationPeriod)
                || Math.Abs(rotationPeriod) <= double.Epsilon)
            {
                return 0.0;
            }
            return -((currentUT - sampleUT) * 360.0) / rotationPeriod;
        }

        /// <summary>Pure: a KSP-native LAN (degrees) shifted and wrapped into [0, 360).</summary>
        internal static double ShiftLongitudeOfAscendingNodeDegrees(double lanDegrees, double shiftDegrees)
        {
            double shifted = (lanDegrees + shiftDegrees) % 360.0;
            if (shifted < 0.0)
                shifted += 360.0;
            return shifted;
        }

        /// <summary>
        /// Live: <see cref="ExtrapolationLimits.Default"/> with the horizon counted in the
        /// game's own calendar year (<c>KSPUtil.dateTimeFormatter.Year</c>: the Kerbin or Earth
        /// calendar the player chose, or a planet pack's), falling back to the stock home
        /// body's year when it cannot be read. Kept out of line so callers JIT headless.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static ExtrapolationLimits ResolveLiveExtrapolationLimits()
        {
            ExtrapolationLimits limits = ExtrapolationLimits.Default;
            try
            {
                IDateTimeFormatter formatter = KSPUtil.dateTimeFormatter;
                int year = formatter != null ? formatter.Year : 0;
                if (year > 0)
                    limits.calendarSecondsPerYear = year;
            }
            catch
            {
                limits.calendarSecondsPerYear = 0.0;
            }
            return limits;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadCurrentUniversalTime()
        {
            return Planetarium.GetUniversalTime();
        }

        /// <summary>
        /// Live: shifts a reseeded orbit, built from a recorded sample through this frame's
        /// <c>GetWorldSurfacePosition</c> (the body as it is NOW), back to the body orientation
        /// at the sample's UT (<see cref="ComputeHistoricalRotationLanShiftDegrees"/>), and
        /// logs the shift. Returns the applied shift in degrees.
        /// </summary>
        private static double ApplyHistoricalBodyRotationToReseededSegment(
            ref OrbitSegment segment,
            CelestialBody body,
            double sampleUT,
            string context,
            string recordingId)
        {
            double currentUT = ReadCurrentUniversalTime();
            double shift = ComputeHistoricalRotationLanShiftDegrees(
                sampleUT,
                currentUT,
                body != null ? body.rotationPeriod : double.NaN,
                body != null && body.rotates);
            if (shift != 0.0)
            {
                segment.longitudeOfAscendingNode = ShiftLongitudeOfAscendingNodeDegrees(
                    segment.longitudeOfAscendingNode,
                    shift);
            }
            ParsekLog.VerboseRateLimited("Extrapolator",
                "historical-rotation." + (context ?? "(null)") + "." + (recordingId ?? "(null)"),
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Reseed body rotation: context={0} rec={1} body={2} sampleUT={3:F3} currentUT={4:F3} " +
                    "lanShift={5:F4}deg",
                    context ?? "(null)",
                    recordingId ?? "(null)",
                    body != null ? body.name : "(null)",
                    sampleUT,
                    currentUT,
                    shift),
                minIntervalSeconds: 30.0);
            return shift;
        }

        /// <summary>
        /// The Destroyed-at-the-start-UT result shape the pre-calibration sub-surface
        /// accident produced for the no-solver live-orbit fallback: no segments, terminal at
        /// the seed's own UT and body, carrying <see cref="ExtrapolationFailureReason.NoSolverStart"/>.
        /// </summary>
        internal static ExtrapolationResult BuildNoSolverDestroyedResult(BallisticStateVector startState)
        {
            return new ExtrapolationResult
            {
                terminalState = TerminalState.Destroyed,
                terminalUT = startState.ut,
                terminalBodyName = startState.bodyName,
                terminalPosition = startState.position,
                terminalVelocity = startState.velocity,
                segments = new List<OrbitSegment>(),
                failureReason = ExtrapolationFailureReason.NoSolverStart
            };
        }

        private static double ResolveStartAltitude(
            BallisticStateVector startState,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies)
        {
            if (string.IsNullOrEmpty(startState.bodyName)
                || bodies == null
                || !bodies.TryGetValue(startState.bodyName, out ExtrapolationBody body)
                || body == null)
            {
                return double.NaN;
            }

            return Magnitude(startState.position) - body.Radius;
        }

        private static bool ShouldSuppressSubSurfaceDestroyedFromRecordedPoint(
            Recording recording,
            PatchedConicSnapshotResult snapshot,
            BallisticStateVector startState,
            IncompleteBallisticFinalizationResult result,
            RecordingTree recordingTree,
            out TrajectoryPoint recordedPoint,
            out string recordedPointSource,
            out double recordedPointDeltaUT,
            out double recordingStartUT)
        {
            recordedPoint = default(TrajectoryPoint);
            recordedPointSource = null;
            recordedPointDeltaUT = double.NaN;
            recordingStartUT = double.NaN;

            if (recording == null)
                return false;
            if (snapshot.FailureReason != PatchedConicSnapshotFailureReason.NullSolver)
                return false;
            if (!IsDestroyedVesselStartFingerprint(result.extrapolationFailureReason))
                return false;
            if (!IsFinite(startState.ut))
                return false;
            // The altitude check is the SUB-SURFACE route's own proof that the live-orbit
            // start really is the origin-collapse fingerprint. The NoSolverStart route makes
            // no altitude claim at all - its fingerprint is the torn-down solver (see
            // IsNoSolverDestroyedFallback), and after the site-2 frame calibration
            // (2026-08-04_2142) its start altitude is the vessel's REAL altitude, which
            // would fail this gate and take away the recorded-point protection this
            // population (EVA children, decoupled debris) has always had.
            if (result.extrapolationFailureReason == ExtrapolationFailureReason.SubSurfaceStart
                && (!IsFinite(result.subSurfaceDestroyedAltitude)
                    || result.subSurfaceDestroyedAltitude > result.subSurfaceDestroyedThreshold))
            {
                return false;
            }

            recordingStartUT = recording.StartUT;
            string bodyName = !string.IsNullOrEmpty(result.subSurfaceDestroyedBodyName)
                ? result.subSurfaceDestroyedBodyName
                : startState.bodyName;
            if (TryFindNearestRecordedSurfacePoint(
                recording,
                startState.ut,
                bodyName,
                result.subSurfaceDestroyedThreshold,
                out recordedPoint,
                out recordedPointSource,
                out recordedPointDeltaUT))
            {
                if (IsRecordedSurfaceContradictionAccepted(
                        recording,
                        recordedPoint,
                        recordedPointDeltaUT,
                        recordedPointSource,
                        startState,
                        result))
                {
                    return true;
                }
            }

            if (!TryFindParentEvaStructuralSurfacePoint(
                recording,
                recordingTree,
                startState.ut,
                bodyName,
                result.subSurfaceDestroyedThreshold,
                out recordedPoint,
                out recordedPointSource,
                out recordedPointDeltaUT))
            {
                return false;
            }

            return IsRecordedSurfaceContradictionAccepted(
                recording,
                recordedPoint,
                recordedPointDeltaUT,
                recordedPointSource,
                startState,
                result);
        }

        /// <summary>
        /// Decides whether a recorded body-fixed surface point may contradict a
        /// sub-surface live-orbit start. The recorded point's lat/lon/alt are the
        /// recording's authoritative body-fixed surface (for a Relative
        /// <see cref="TrackSection"/> the contradiction search reads
        /// <c>bodyFixedFrames</c>, never the anchor-local metre offsets in
        /// <c>frames</c>), so the altitude here is a real geocentric altitude.
        /// <para>
        /// For a non-parent-anchored recording the live-orbit altitude is trustworthy,
        /// so only the tight "fresh split" window admits the contradiction. For a
        /// parent-anchored recording the live vessel orbit ALTITUDE/POSITION cannot be
        /// trusted, even though the live-orbit UT (commitUT) is fine: the body-fixed
        /// surface is authoritative and acceptance widens to the recording's own
        /// authored coverage span. (Before the 2026-08-04_2142 frame calibration the
        /// untrustworthy read was literally the origin-collapse fingerprint,
        /// alt ~= -bodyRadius; on the post-calibration
        /// <see cref="ExtrapolationFailureReason.NoSolverStart"/> route it is a REAL
        /// altitude read off an orbit whose solver KSP had already torn down, which is
        /// no more authoritative — the widening stands either way.) This is the mechanism
        /// fix for parent-anchored debris being classified Destroyed off a -bodyRadius
        /// live-orbit read instead of its genuine body-fixed altitude.
        /// </para>
        /// </summary>
        internal static bool IsRecordedSurfaceContradictionAccepted(
            Recording recording,
            TrajectoryPoint recordedPoint,
            double recordedPointDeltaUT,
            string recordedPointSource,
            BallisticStateVector startState,
            IncompleteBallisticFinalizationResult result)
        {
            if (recording == null || !IsFinite(recordedPointDeltaUT))
                return false;

            if (recordedPointDeltaUT <= SubSurfaceRecordedPointContradictionWindowSeconds)
                return true;

            // Parent-anchored widening: the live-orbit start ALTITUDE/POSITION is the
            // origin-collapse fingerprint, so the recorded body-fixed surface is
            // authoritative even outside the tight fresh-split window. Bound only
            // against pathological points that fall outside the recording's own
            // authored coverage.
            // Deliberately keyed on ParentAnchorRecordingId alone, NOT on IsDebris:
            // the two are orthogonal (see CLAUDE.md), so this covers both genuine
            // debris (IsDebris=true) and controlled-decoupled children (IsDebris=false)
            // that come off a parent through a decoupler. Do not tighten to debris-only.
            bool parentAnchored = !string.IsNullOrEmpty(recording.ParentAnchorRecordingId);
            if (!parentAnchored)
                return false;

            double recordingStartUT = recording.StartUT;
            double recordingEndUT = recording.EndUT;
            if (!IsFinite(recordingStartUT) || !IsFinite(recordingEndUT))
                return false;

            double lowerBound = recordingStartUT - ParentAnchoredRecordedPointCoverageSlackSeconds;
            double upperBound = recordingEndUT + ParentAnchoredRecordedPointCoverageSlackSeconds;
            bool withinAuthoredCoverage =
                IsFinite(recordedPoint.ut)
                && recordedPoint.ut >= lowerBound
                && recordedPoint.ut <= upperBound;
            if (!withinAuthoredCoverage)
                return false;

            ParsekLog.Verbose("Extrapolator",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Sub-surface contradiction accepted via parent-anchored body-fixed surface: " +
                    "rec={0} parentAnchorRec={1} source={2} recordedPointUT={3:F3} recordedAlt={4:F1} " +
                    "(body-fixed) liveStartUT={5:F3} liveAlt={6:F1} (origin-collapse) deltaUT={7:F3} " +
                    "exceeds freshSplitWindow={8:F1}s but within authoredCoverage=[{9:F3},{10:F3}]",
                    recording.RecordingId ?? "(null)",
                    recording.ParentAnchorRecordingId ?? "(null)",
                    recordedPointSource ?? "(unknown)",
                    recordedPoint.ut,
                    recordedPoint.altitude,
                    startState.ut,
                    result.subSurfaceDestroyedAltitude,
                    recordedPointDeltaUT,
                    SubSurfaceRecordedPointContradictionWindowSeconds,
                    lowerBound,
                    upperBound));
            return true;
        }

        private static bool TryFindNearestRecordedSurfacePoint(
            Recording recording,
            double targetUT,
            string bodyName,
            double subSurfaceThreshold,
            out TrajectoryPoint nearestPoint,
            out string nearestSource,
            out double nearestDeltaUT)
        {
            return TryFindNearestRecordedSurfacePoint(
                recording,
                targetUT,
                bodyName,
                subSurfaceThreshold,
                requireStructuralEventSnapshot: false,
                sourcePrefix: null,
                out nearestPoint,
                out nearestSource,
                out nearestDeltaUT);
        }

        private static bool TryFindParentEvaStructuralSurfacePoint(
            Recording recording,
            RecordingTree recordingTree,
            double targetUT,
            string bodyName,
            double subSurfaceThreshold,
            out TrajectoryPoint nearestPoint,
            out string nearestSource,
            out double nearestDeltaUT)
        {
            nearestPoint = default(TrajectoryPoint);
            nearestSource = null;
            nearestDeltaUT = double.NaN;

            if (recording == null
                || recordingTree == null
                || recordingTree.Recordings == null
                || recordingTree.BranchPoints == null
                || string.IsNullOrEmpty(recording.EvaCrewName)
                || string.IsNullOrEmpty(recording.ParentBranchPointId))
            {
                return false;
            }

            BranchPoint branchPoint = null;
            for (int i = 0; i < recordingTree.BranchPoints.Count; i++)
            {
                BranchPoint candidate = recordingTree.BranchPoints[i];
                if (candidate != null
                    && string.Equals(candidate.Id, recording.ParentBranchPointId, StringComparison.Ordinal))
                {
                    branchPoint = candidate;
                    break;
                }
            }

            if (branchPoint == null || branchPoint.Type != BranchPointType.EVA)
                return false;
            if (!ContainsOrdinal(branchPoint.ChildRecordingIds, recording.RecordingId))
                return false;
            if (branchPoint.ParentRecordingIds == null || branchPoint.ParentRecordingIds.Count == 0)
                return false;

            bool found = false;
            double bestDelta = double.MaxValue;
            for (int i = 0; i < branchPoint.ParentRecordingIds.Count; i++)
            {
                string parentRecordingId = branchPoint.ParentRecordingIds[i];
                if (string.IsNullOrEmpty(parentRecordingId))
                    continue;
                if (!recordingTree.Recordings.TryGetValue(parentRecordingId, out Recording parentRecording)
                    || parentRecording == null)
                {
                    continue;
                }

                TrajectoryPoint candidatePoint;
                string candidateSource;
                double candidateDelta;
                if (!TryFindNearestRecordedSurfacePoint(
                    parentRecording,
                    targetUT,
                    bodyName,
                    subSurfaceThreshold,
                    requireStructuralEventSnapshot: true,
                    sourcePrefix: "parent-structural-eva:" + parentRecordingId,
                    out candidatePoint,
                    out candidateSource,
                    out candidateDelta))
                {
                    continue;
                }

                if (!found || candidateDelta < bestDelta)
                {
                    found = true;
                    bestDelta = candidateDelta;
                    nearestPoint = candidatePoint;
                    nearestSource = candidateSource;
                }
            }

            if (!found)
                return false;

            nearestDeltaUT = bestDelta;
            return true;
        }

        private static bool TryFindNearestRecordedSurfacePoint(
            Recording recording,
            double targetUT,
            string bodyName,
            double subSurfaceThreshold,
            bool requireStructuralEventSnapshot,
            string sourcePrefix,
            out TrajectoryPoint nearestPoint,
            out string nearestSource,
            out double nearestDeltaUT)
        {
            nearestPoint = default(TrajectoryPoint);
            nearestSource = null;
            nearestDeltaUT = double.NaN;

            bool found = false;
            double bestDelta = double.MaxValue;

            if (recording.TrackSections != null && recording.TrackSections.Count > 0)
            {
                for (int i = 0; i < recording.TrackSections.Count; i++)
                {
                    TrackSection section = recording.TrackSections[i];
                    if (section.referenceFrame == ReferenceFrame.Absolute)
                    {
                        InspectRecordedSurfacePoints(
                            section.frames,
                            "TrackSection[" + i.ToString(CultureInfo.InvariantCulture) + "].frames",
                            targetUT,
                            bodyName,
                            subSurfaceThreshold,
                            requireStructuralEventSnapshot,
                            sourcePrefix,
                            ref found,
                            ref bestDelta,
                            ref nearestPoint,
                            ref nearestSource);
                    }
                    else if (section.referenceFrame == ReferenceFrame.Relative)
                    {
                        InspectRecordedSurfacePoints(
                            section.bodyFixedFrames,
                            "TrackSection[" + i.ToString(CultureInfo.InvariantCulture) + "].bodyFixedFrames",
                            targetUT,
                            bodyName,
                            subSurfaceThreshold,
                            requireStructuralEventSnapshot,
                            sourcePrefix,
                            ref found,
                            ref bestDelta,
                            ref nearestPoint,
                            ref nearestSource);
                    }
                }
            }
            else if (recording.Points != null
                && !RefuseFlatPointsAsBodyFixed(recording, "surface-point-search"))
            {
                InspectRecordedSurfacePoints(
                    recording.Points,
                    "Points",
                    targetUT,
                    bodyName,
                    subSurfaceThreshold,
                    requireStructuralEventSnapshot,
                    sourcePrefix,
                    ref found,
                    ref bestDelta,
                    ref nearestPoint,
                    ref nearestSource);
            }

            if (!found)
                return false;

            nearestDeltaUT = bestDelta;
            return true;
        }

        /// <summary>
        /// Pure: whether a recording's flat <c>Points</c> list may be read as body-fixed
        /// lat/lon/alt. The readers here fall back to that list only when the recording has
        /// no track sections, which for a live background recording means none has been
        /// flushed yet: the recorder keeps its open and closed sections to itself until a
        /// flush (commit, scene exit, going on rails, leaving the background). The list
        /// mirrors their frames, and a parent-anchored recording's first section is Relative
        /// to its parent whenever the seed opened in range, so its flat points carry
        /// anchor-local metre offsets that cannot be told apart from body-fixed values (a
        /// booster 300 m up reads as altitude 0.0). The background cache refresh hands the
        /// readers the unflushed sections through a read-only view
        /// (<see cref="RecordingFinalizationCacheProducer.WithUnflushedTrackSections"/>), so
        /// it does not reach this fallback while a section is held; this refusal is the
        /// backstop for any other caller, where such a recording offers no recorded point
        /// and the live-orbit verdict stands for that pass.
        /// </summary>
        internal static bool CanReadFlatPointsAsBodyFixed(Recording recording)
        {
            return recording != null
                && string.IsNullOrEmpty(recording.ParentAnchorRecordingId);
        }

        private static bool RefuseFlatPointsAsBodyFixed(Recording recording, string reader)
        {
            if (CanReadFlatPointsAsBodyFixed(recording))
                return false;
            if (recording != null && recording.Points != null && recording.Points.Count > 0)
            {
                ParsekLog.VerboseRateLimited(
                    "Extrapolator",
                    "flat-points-refused." + reader + "." + (recording.RecordingId ?? "(null)"),
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Recorded-point read refused flat Points for parent-anchored recording " +
                        "rec={0} parentAnchorRec={1} reader={2} points={3}: no closed track " +
                        "section, so the points may be anchor-local Relative offsets",
                        recording.RecordingId ?? "(null)",
                        recording.ParentAnchorRecordingId ?? "(null)",
                        reader,
                        recording.Points.Count),
                    minIntervalSeconds: 30.0);
            }
            return true;
        }

        private static bool ContainsOrdinal(IList<string> values, string value)
        {
            if (values == null || string.IsNullOrEmpty(value))
                return false;

            for (int i = 0; i < values.Count; i++)
            {
                if (string.Equals(values[i], value, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static void InspectRecordedSurfacePoints(
            IList<TrajectoryPoint> points,
            string source,
            double targetUT,
            string bodyName,
            double subSurfaceThreshold,
            bool requireStructuralEventSnapshot,
            string sourcePrefix,
            ref bool found,
            ref double bestDelta,
            ref TrajectoryPoint nearestPoint,
            ref string nearestSource)
        {
            if (points == null || points.Count == 0)
                return;

            for (int i = 0; i < points.Count; i++)
            {
                TrajectoryPoint point = points[i];
                if (requireStructuralEventSnapshot
                    && (((TrajectoryPointFlags)point.flags & TrajectoryPointFlags.StructuralEventSnapshot)
                        != TrajectoryPointFlags.StructuralEventSnapshot))
                {
                    continue;
                }
                if (!IsFinite(point.ut) || !IsFinite(point.altitude))
                    continue;
                if (requireStructuralEventSnapshot
                    && (!IsFinite(point.latitude) || !IsFinite(point.longitude)))
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(bodyName)
                    && !string.IsNullOrEmpty(point.bodyName)
                    && !string.Equals(bodyName, point.bodyName, StringComparison.Ordinal))
                {
                    continue;
                }
                if (point.altitude <= subSurfaceThreshold)
                    continue;

                double delta = Math.Abs(point.ut - targetUT);
                if (!found || delta < bestDelta)
                {
                    found = true;
                    bestDelta = delta;
                    nearestPoint = point;
                    nearestSource = string.IsNullOrEmpty(sourcePrefix)
                        ? source
                        : sourcePrefix + ":" + source;
                }
            }
        }

        internal static bool TryReseedFirstPredictedTailSegmentFromRecordedAnchor(
            Recording recording,
            IList<OrbitSegment> appendedSegments,
            TryBuildReseededPredictedTailSegmentProvider buildReseededSegment,
            out PredictedTailReseedDiagnostics diagnostics)
        {
            diagnostics = new PredictedTailReseedDiagnostics
            {
                SegmentIndex = -1,
                Reason = "not-evaluated",
                RawOffsetMeters = double.NaN,
                ResidualOffsetMeters = double.NaN,
                AnchorUT = double.NaN,
                GapSeconds = double.NaN,
                OriginalStartUT = double.NaN,
                NewStartUT = double.NaN
            };

            if (recording == null)
            {
                diagnostics.Reason = "recording-missing";
                return false;
            }
            if (appendedSegments == null || appendedSegments.Count == 0)
            {
                diagnostics.Reason = "segments-missing";
                return false;
            }
            if (buildReseededSegment == null)
            {
                diagnostics.Reason = "builder-missing";
                return false;
            }

            int segmentIndex = -1;
            OrbitSegment originalSegment = default(OrbitSegment);
            for (int i = 0; i < appendedSegments.Count; i++)
            {
                OrbitSegment candidate = appendedSegments[i];
                if (!candidate.isPredicted)
                    continue;
                if (candidate.endUT <= candidate.startUT)
                    continue;

                segmentIndex = i;
                originalSegment = candidate;
                break;
            }
            if (segmentIndex < 0)
            {
                diagnostics.Reason = "predicted-segment-missing";
                return false;
            }

            diagnostics.SegmentIndex = segmentIndex;
            diagnostics.OriginalStartUT = originalSegment.startUT;
            if (!TryFindRecordedPredictedTailAnchorPoint(
                    recording,
                    originalSegment,
                    PredictedTailReseedAnchorMaxGapSeconds,
                    out TrajectoryPoint anchorPoint,
                    out string anchorSource,
                    out double gapSeconds))
            {
                diagnostics.Reason = "anchor-point-missing";
                return false;
            }

            diagnostics.AnchorUT = anchorPoint.ut;
            diagnostics.AnchorSource = anchorSource;
            diagnostics.GapSeconds = gapSeconds;
            if (!buildReseededSegment(
                    anchorPoint,
                    originalSegment,
                    out OrbitSegment reseededSegment,
                    out double rawOffsetMeters,
                    out double residualOffsetMeters,
                    out string buildReason))
            {
                diagnostics.Reason = "builder-" + (buildReason ?? "failed");
                return false;
            }

            reseededSegment.startUT = anchorPoint.ut;
            reseededSegment.endUT = originalSegment.endUT;
            reseededSegment.bodyName = !string.IsNullOrEmpty(originalSegment.bodyName)
                ? originalSegment.bodyName
                : anchorPoint.bodyName;
            reseededSegment.isPredicted = true;
            reseededSegment.angularVelocity = originalSegment.angularVelocity;

            if (reseededSegment.endUT <= reseededSegment.startUT)
            {
                diagnostics.Reason = "reseeded-segment-empty";
                return false;
            }
            if (!IsFiniteOrbitElements(reseededSegment))
            {
                diagnostics.Reason = "reseeded-elements-non-finite";
                return false;
            }

            appendedSegments[segmentIndex] = reseededSegment;
            diagnostics.Applied = true;
            diagnostics.NewStartUT = reseededSegment.startUT;
            diagnostics.RawOffsetMeters = rawOffsetMeters;
            diagnostics.ResidualOffsetMeters = residualOffsetMeters;
            diagnostics.Reason = "applied";
            return true;
        }

        internal static bool TryFindRecordedPredictedTailAnchorPoint(
            Recording recording,
            OrbitSegment segment,
            double maxGapSeconds,
            out TrajectoryPoint anchorPoint,
            out string anchorSource,
            out double gapSeconds)
        {
            anchorPoint = default(TrajectoryPoint);
            anchorSource = null;
            gapSeconds = double.NaN;
            if (recording == null || segment.endUT <= segment.startUT)
                return false;

            bool found = false;
            double bestUT = double.NegativeInfinity;
            if (recording.TrackSections != null && recording.TrackSections.Count > 0)
            {
                for (int i = 0; i < recording.TrackSections.Count; i++)
                {
                    TrackSection section = recording.TrackSections[i];
                    if (section.referenceFrame == ReferenceFrame.Absolute)
                    {
                        InspectPredictedTailAnchorCandidates(
                            section.frames,
                            "TrackSection[" + i.ToString(CultureInfo.InvariantCulture) + "].frames",
                            segment,
                            maxGapSeconds,
                            ref found,
                            ref bestUT,
                            ref anchorPoint,
                            ref anchorSource,
                            ref gapSeconds);
                    }
                    else if (section.referenceFrame == ReferenceFrame.Relative)
                    {
                        InspectPredictedTailAnchorCandidates(
                            section.bodyFixedFrames,
                            "TrackSection[" + i.ToString(CultureInfo.InvariantCulture) + "].bodyFixedFrames",
                            segment,
                            maxGapSeconds,
                            ref found,
                            ref bestUT,
                            ref anchorPoint,
                            ref anchorSource,
                            ref gapSeconds);
                    }
                }
            }
            else if (!RefuseFlatPointsAsBodyFixed(recording, "predicted-tail-anchor"))
            {
                InspectPredictedTailAnchorCandidates(
                    recording.Points,
                    "Points",
                    segment,
                    maxGapSeconds,
                    ref found,
                    ref bestUT,
                    ref anchorPoint,
                    ref anchorSource,
                    ref gapSeconds);
            }

            return found;
        }

        private static void InspectPredictedTailAnchorCandidates(
            IList<TrajectoryPoint> points,
            string source,
            OrbitSegment segment,
            double maxGapSeconds,
            ref bool found,
            ref double bestUT,
            ref TrajectoryPoint anchorPoint,
            ref string anchorSource,
            ref double gapSeconds)
        {
            if (points == null || points.Count == 0)
                return;

            for (int i = 0; i < points.Count; i++)
            {
                TrajectoryPoint point = points[i];
                if (!IsFiniteRecordedTailAnchor(point))
                    continue;
                if (!string.IsNullOrEmpty(segment.bodyName)
                    && !string.IsNullOrEmpty(point.bodyName)
                    && !string.Equals(segment.bodyName, point.bodyName, StringComparison.Ordinal))
                {
                    continue;
                }

                double gap = segment.startUT - point.ut;
                if (gap < -1e-6 || gap > maxGapSeconds + 1e-6)
                    continue;
                if (found && point.ut <= bestUT)
                    continue;

                found = true;
                bestUT = point.ut;
                anchorPoint = point;
                anchorSource = source;
                gapSeconds = Math.Max(0.0, gap);
            }
        }

        /// <summary>
        /// Pure: the sample before <paramref name="point"/> in the recording list that holds it,
        /// searched in the shape the anchor and surface-point searches read (Absolute section
        /// <c>frames</c>, Relative section <c>bodyFixedFrames</c>, or the flat <c>Points</c>
        /// when there are no sections). Only a predecessor in the SAME list, on the same body
        /// and strictly earlier counts: a section seam can be a frame or session seam a
        /// velocity pair must not straddle.
        /// </summary>
        internal static bool TryFindRecordedPointPredecessor(
            Recording recording,
            TrajectoryPoint point,
            out TrajectoryPoint previous)
        {
            previous = default(TrajectoryPoint);
            if (recording == null)
                return false;

            if (recording.TrackSections != null && recording.TrackSections.Count > 0)
            {
                for (int i = 0; i < recording.TrackSections.Count; i++)
                {
                    TrackSection section = recording.TrackSections[i];
                    IList<TrajectoryPoint> list = section.referenceFrame == ReferenceFrame.Absolute
                        ? section.frames
                        : section.referenceFrame == ReferenceFrame.Relative
                            ? section.bodyFixedFrames
                            : null;
                    if (TryFindPredecessorInList(list, point, out previous))
                        return true;
                }
                return false;
            }

            return CanReadFlatPointsAsBodyFixed(recording)
                && TryFindPredecessorInList(recording.Points, point, out previous);
        }

        /// <summary>
        /// Pure: the sample after <paramref name="point"/> in the same recording list, on the
        /// same body and strictly later; the mirror of
        /// <see cref="TryFindRecordedPointPredecessor"/>, used when the point opens its list.
        /// </summary>
        internal static bool TryFindRecordedPointSuccessor(
            Recording recording,
            TrajectoryPoint point,
            out TrajectoryPoint next)
        {
            next = default(TrajectoryPoint);
            if (recording == null)
                return false;

            if (recording.TrackSections != null && recording.TrackSections.Count > 0)
            {
                for (int i = 0; i < recording.TrackSections.Count; i++)
                {
                    TrackSection section = recording.TrackSections[i];
                    IList<TrajectoryPoint> list = section.referenceFrame == ReferenceFrame.Absolute
                        ? section.frames
                        : section.referenceFrame == ReferenceFrame.Relative
                            ? section.bodyFixedFrames
                            : null;
                    if (TryFindSuccessorInList(list, point, out next))
                        return true;
                }
                return false;
            }

            return CanReadFlatPointsAsBodyFixed(recording)
                && TryFindSuccessorInList(recording.Points, point, out next);
        }

        private static bool TryFindSuccessorInList(
            IList<TrajectoryPoint> points,
            TrajectoryPoint point,
            out TrajectoryPoint next)
        {
            next = default(TrajectoryPoint);
            if (points == null)
                return false;

            for (int i = 0; i + 1 < points.Count; i++)
            {
                TrajectoryPoint candidate = points[i];
                if (candidate.ut != point.ut
                    || candidate.latitude != point.latitude
                    || candidate.longitude != point.longitude
                    || candidate.altitude != point.altitude)
                {
                    continue;
                }

                TrajectoryPoint after = points[i + 1];
                if (after.ut > point.ut
                    && string.Equals(after.bodyName, point.bodyName, StringComparison.Ordinal))
                {
                    next = after;
                    return true;
                }
                return false;
            }
            return false;
        }

        private static bool TryFindPredecessorInList(
            IList<TrajectoryPoint> points,
            TrajectoryPoint point,
            out TrajectoryPoint previous)
        {
            previous = default(TrajectoryPoint);
            if (points == null)
                return false;

            for (int i = 1; i < points.Count; i++)
            {
                TrajectoryPoint candidate = points[i];
                if (candidate.ut != point.ut
                    || candidate.latitude != point.latitude
                    || candidate.longitude != point.longitude
                    || candidate.altitude != point.altitude)
                {
                    continue;
                }

                TrajectoryPoint before = points[i - 1];
                if (before.ut < point.ut
                    && string.Equals(before.bodyName, point.bodyName, StringComparison.Ordinal))
                {
                    previous = before;
                    return true;
                }
                return false;
            }
            return false;
        }

        private static bool IsFiniteRecordedTailAnchor(TrajectoryPoint point)
        {
            return IsFinite(point.ut)
                && IsFinite(point.latitude)
                && IsFinite(point.longitude)
                && IsFinite(point.altitude)
                && IsFinite(new Vector3d(
                    point.velocity.x,
                    point.velocity.y,
                    point.velocity.z));
        }

        private static bool TryBuildReseededPredictedTailSegmentFromRecordedAnchor(
            Recording recording,
            TrajectoryPoint anchorPoint,
            OrbitSegment originalSegment,
            out OrbitSegment reseededSegment,
            out double rawOffsetMeters,
            out double residualOffsetMeters,
            out string reason)
        {
            reseededSegment = default(OrbitSegment);
            rawOffsetMeters = double.NaN;
            residualOffsetMeters = double.NaN;
            reason = null;

            string bodyName = !string.IsNullOrEmpty(originalSegment.bodyName)
                ? originalSegment.bodyName
                : anchorPoint.bodyName;
            if (string.IsNullOrEmpty(bodyName))
            {
                reason = "body-missing";
                return false;
            }

            CelestialBody body = FlightGlobals.Bodies?.Find(b => b != null && b.name == bodyName);
            if (body == null)
            {
                reason = "body-unresolved";
                return false;
            }

            try
            {
                Vector3d anchorWorld = body.GetWorldSurfacePosition(
                    anchorPoint.latitude,
                    anchorPoint.longitude,
                    anchorPoint.altitude);
                Vector3d anchorVelocity = new Vector3d(
                    anchorPoint.velocity.x,
                    anchorPoint.velocity.y,
                    anchorPoint.velocity.z);
                if (!IsFinite(anchorWorld) || !IsFinite(anchorVelocity))
                {
                    reason = "anchor-state-non-finite";
                    return false;
                }

                Orbit originalOrbit = new Orbit(
                    originalSegment.inclination,
                    originalSegment.eccentricity,
                    originalSegment.semiMajorAxis,
                    originalSegment.longitudeOfAscendingNode,
                    originalSegment.argumentOfPeriapsis,
                    originalSegment.meanAnomalyAtEpoch,
                    originalSegment.epoch,
                    body);
                Vector3d originalWorld = originalOrbit.getPositionAtUT(anchorPoint.ut);
                if (IsFinite(originalWorld))
                    rawOffsetMeters = Magnitude(anchorWorld - originalWorld);

                // Same session as the recording: only the vector's frame is unknown
                // (surface-relative below the inverse-rotation altitude).
                Orbit reseededOrbit = new Orbit();
                OrbitReseed.FromLatLonAltAndSameSessionRecordedVelocity(
                    reseededOrbit,
                    body,
                    TryFindRecordedPointPredecessor(recording, anchorPoint, out TrajectoryPoint anchorPrevious)
                        ? (TrajectoryPoint?)anchorPrevious
                        : null,
                    anchorPoint,
                    "predicted-tail-reseed",
                    recording?.RecordingId,
                    TryFindRecordedPointSuccessor(recording, anchorPoint, out TrajectoryPoint anchorNext)
                        ? (TrajectoryPoint?)anchorNext
                        : null);

                reseededSegment = originalSegment;
                reseededSegment.inclination = reseededOrbit.inclination;
                reseededSegment.eccentricity = reseededOrbit.eccentricity;
                reseededSegment.semiMajorAxis = reseededOrbit.semiMajorAxis;
                reseededSegment.longitudeOfAscendingNode = reseededOrbit.LAN;
                reseededSegment.argumentOfPeriapsis = reseededOrbit.argumentOfPeriapsis;
                reseededSegment.meanAnomalyAtEpoch = reseededOrbit.meanAnomalyAtEpoch;
                reseededSegment.epoch = reseededOrbit.epoch;
                reseededSegment.bodyName = body.name;
                reseededSegment.isPredicted = true;
                // The residual is the reseed's own fit, read in this frame's orientation
                // (before the shift) against the anchor rebuilt in the same orientation.
                OrbitSegment unshiftedReseed = reseededSegment;
                ApplyHistoricalBodyRotationToReseededSegment(
                    ref reseededSegment,
                    body,
                    anchorPoint.ut,
                    "predicted-tail-reseed",
                    recording?.RecordingId);

                if (!IsFiniteOrbitElements(reseededSegment))
                {
                    reason = "orbit-elements-non-finite";
                    return false;
                }

                Orbit residualOrbit = new Orbit(
                    unshiftedReseed.inclination,
                    unshiftedReseed.eccentricity,
                    unshiftedReseed.semiMajorAxis,
                    unshiftedReseed.longitudeOfAscendingNode,
                    unshiftedReseed.argumentOfPeriapsis,
                    unshiftedReseed.meanAnomalyAtEpoch,
                    unshiftedReseed.epoch,
                    body);
                Vector3d residualWorld = residualOrbit.getPositionAtUT(anchorPoint.ut);
                if (IsFinite(residualWorld))
                    residualOffsetMeters = Magnitude(anchorWorld - residualWorld);

                reason = "applied";
                return true;
            }
            catch (Exception ex)
            {
                reason = ex.GetType().Name;
                return false;
            }
        }

        private static bool IsFiniteOrbitElements(OrbitSegment segment)
        {
            return IsFinite(segment.startUT)
                && IsFinite(segment.endUT)
                && IsFinite(segment.inclination)
                && IsFinite(segment.eccentricity)
                && IsFinite(segment.semiMajorAxis)
                && IsFinite(segment.longitudeOfAscendingNode)
                && IsFinite(segment.argumentOfPeriapsis)
                && IsFinite(segment.meanAnomalyAtEpoch)
                && IsFinite(segment.epoch);
        }

        private static void PopulateSubSurfaceDestroyedDetails(
            BallisticStateVector startState,
            ExtrapolationResult extrapolated,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            ref IncompleteBallisticFinalizationResult result)
        {
            string bodyName = !string.IsNullOrEmpty(extrapolated.terminalBodyName)
                ? extrapolated.terminalBodyName
                : startState.bodyName;
            double altitude = double.NaN;
            double threshold = BallisticExtrapolator.SubSurfaceDestroyedAltitude;
            if (!string.IsNullOrEmpty(bodyName)
                && bodies != null
                && bodies.TryGetValue(bodyName, out ExtrapolationBody body)
                && body != null)
            {
                bodyName = body.Name ?? bodyName;
                altitude = Magnitude(extrapolated.terminalPosition) - body.Radius;
                // The same lowered line the extrapolator's start guard uses on a body without
                // an ocean, where the ground can sit below the datum.
                threshold += body.SurfaceFloorAltitude;
            }

            result.subSurfaceDestroyedBodyName = bodyName;
            result.subSurfaceDestroyedAltitude = altitude;
            result.subSurfaceDestroyedThreshold = threshold;
        }

        private static string TryDescribeHeadlessFlightGlobalsFailure(Exception ex)
        {
            for (Exception current = ex; current != null; current = current.InnerException)
            {
                // SecurityException: .NET Framework's spelling of an unresolvable
                // Unity ECall.
                if (current is System.Security.SecurityException)
                    return current.GetType().Name;

                // Mono (Linux test runs) spells the same headless condition as
                // FlightGlobals' static initializer failing on its Quaternion.Euler
                // ECall: TypeInitializationException("FlightGlobals") wrapping
                // MissingMethodException. Accept ONLY that exact shape - a bare
                // MissingMethodException from inside the finalization pass is a
                // genuine failure (e.g. a version-mismatched KSP install) and must
                // keep propagating, because this walker guards a try that spans the
                // whole default finalization and its handler latches finalization
                // off for the rest of the session.
                if (current is TypeInitializationException typeInit
                    && typeInit.TypeName != null
                    && typeInit.TypeName.EndsWith("FlightGlobals", StringComparison.Ordinal)
                    && typeInit.InnerException is MissingMethodException)
                    return "TypeInitializationException(FlightGlobals)";
            }

            return null;
        }

        internal static bool IsFlightGlobalsRuntimeAvailable(string recordingId)
        {
            if (flightGlobalsRuntimeAvailableForTesting.HasValue)
            {
                if (!flightGlobalsRuntimeAvailableForTesting.Value)
                {
                    ParsekLog.Verbose("Extrapolator",
                        $"TryFinalizeRecording: FlightGlobals runtime unavailable for '{recordingId ?? "(null)"}' — " +
                        "skipping default scene-exit extrapolation");
                }
                return flightGlobalsRuntimeAvailableForTesting.Value;
            }

            bool runtimeAvailable;
            bool cacheResult;
            string diagnostic;
            if (FlightGlobalsRuntimeAvailabilityOverrideForTesting != null)
            {
                (runtimeAvailable, cacheResult, diagnostic) = FlightGlobalsRuntimeAvailabilityOverrideForTesting();
            }
            else
            {
                try
                {
                    bool hasFetch;
                    bool ready;
                    ProbeFlightGlobalsRuntimeCore(out hasFetch, out ready);
                    runtimeAvailable = hasFetch && ready;
                    cacheResult = runtimeAvailable;
                    diagnostic = $"fetch={hasFetch}, ready={ready}";
                }
                catch (Exception ex)
                {
                    runtimeAvailable = false;
                    cacheResult = true;
                    diagnostic = ex.GetType().Name;
                }
            }

            if (cacheResult)
                flightGlobalsRuntimeAvailableForTesting = runtimeAvailable;
            if (!runtimeAvailable)
            {
                ParsekLog.Verbose("Extrapolator",
                    $"TryFinalizeRecording: FlightGlobals runtime unavailable for '{recordingId ?? "(null)"}' " +
                    $"({diagnostic}) — skipping default scene-exit extrapolation");
            }
            return runtimeAvailable;
        }

        // NoInlining keeps the FlightGlobals references out of the caller's JIT
        // unit: mono initializes FlightGlobals when compiling a method that calls
        // its statics, and a failed initializer (headless xUnit) would then
        // surface at the caller of IsFlightGlobalsRuntimeAvailable, outside its
        // try. Same pattern as RecordingStore.ReadUnityApplicationIsPlayingCore.
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ProbeFlightGlobalsRuntimeCore(out bool hasFetch, out bool ready)
        {
            hasFetch = FlightGlobals.fetch != null;
            ready = FlightGlobals.ready;
        }

        private static bool ValidateResult(
            Recording recording,
            double commitUT,
            IncompleteBallisticFinalizationResult result,
            string logContext)
        {
            string context = logContext ?? "SceneExitFinalizer";
            string recordingId = recording?.RecordingId ?? "(null)";
            if (!result.terminalState.HasValue)
            {
                ParsekLog.Error("Extrapolator",
                    $"{context}: rejected incomplete-ballistic finalization for " +
                    $"'{recordingId}' because terminalState was unset/default");
                return false;
            }

            if (!Enum.IsDefined(typeof(TerminalState), result.terminalState.Value))
            {
                ParsekLog.Error("Extrapolator",
                    $"{context}: rejected incomplete-ballistic finalization for " +
                    $"'{recordingId}' because terminalState=" +
                    $"{(int)result.terminalState.Value} was invalid");
                return false;
            }

            if (double.IsNaN(result.terminalUT))
            {
                ParsekLog.Error("Extrapolator",
                    $"{context}: rejected incomplete-ballistic finalization for " +
                    $"'{recordingId}' because terminalUT was NaN");
                return false;
            }

            double currentEndUT = recording != null ? recording.EndUT : double.NaN;
            double floorUT = GetTerminalUtFloor(commitUT, currentEndUT);
            if (!double.IsNaN(floorUT) && result.terminalUT < floorUT)
            {
                ParsekLog.Error("Extrapolator",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}: rejected incomplete-ballistic finalization for '{1}' because terminalUT={2:F1} " +
                        "moved backward before max(commitUT={3:F1}, currentEndUT={4:F1})",
                        context,
                        recordingId,
                        result.terminalUT,
                        commitUT,
                        currentEndUT));
                return false;
            }

            return true;
        }

        private static double GetTerminalUtFloor(double commitUT, double currentEndUT)
        {
            if (double.IsNaN(commitUT))
                return currentEndUT;
            if (double.IsNaN(currentEndUT))
                return commitUT;
            return Math.Max(commitUT, currentEndUT);
        }

        // internal rather than private so the IncompleteBallistic FRAME PROBE in-game
        // cell can measure the SITE-1 resolver through the production builder instead
        // of a reimplementation of it.
        internal static bool TryBuildExtrapolationBodies(
            string recordingId,
            double referenceUT,
            out Dictionary<string, ExtrapolationBody> bodies)
        {
            bodies = new Dictionary<string, ExtrapolationBody>(StringComparer.Ordinal);
            if (FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0)
            {
                ParsekLog.Warn("Extrapolator",
                    $"TryFinalizeRecording: no FlightGlobals bodies available for '{recordingId ?? "(null)"}'");
                return false;
            }

            for (int i = 0; i < FlightGlobals.Bodies.Count; i++)
            {
                CelestialBody body = FlightGlobals.Bodies[i];
                if (body == null || string.IsNullOrEmpty(body.name))
                    continue;

                Orbit bodyOrbit = body.orbitDriver != null ? body.orbitDriver.orbit : null;
                bodies[body.name] = new ExtrapolationBody
                {
                    Name = body.name,
                    ParentBodyName = body.referenceBody != null ? body.referenceBody.name : null,
                    GravitationalParameter = body.gravParameter,
                    Radius = body.Radius,
                    AtmosphereDepth = body.atmosphereDepth,
                    MaxTerrainAltitude = OrbitClearance.ResolveMaxTerrainAltitude(body),
                    DeletionAltitude = OrbitClearance.ResolveDeletionAltitude(body),
                    TerrainBelowDatum = ResolveTerrainBelowDatum(body),
                    MinTerrainAltitude = ResolveMinTerrainAltitude(body),
                    SphereOfInfluence = body.sphereOfInfluence,
                    SurfaceCoordinates = (double ut, Vector3d position, out double latitude, out double longitude) =>
                        ResolveBodyFixedSurfaceCoordinates(body, referenceUT, ut, position, out latitude, out longitude),
                    TerrainAltitude = (double latitude, double longitude, out double altitude) =>
                    {
                        try
                        {
                            altitude = body.TerrainAltitude(latitude, longitude);
                            return !double.IsNaN(altitude) && !double.IsInfinity(altitude);
                        }
                        catch
                        {
                            altitude = 0.0;
                            return false;
                        }
                    },
                    // FRAME SITE #3, FIXED (calibration run 2026-08-04_2142) - see
                    // todo-and-known-bugs.md "BallisticExtrapolator frame mismatches".
                    // CONTRACT: both halves are Zup-swizzled PARENT-relative, matching the
                    // extrapolator's own state-vector frame. `getPositionAtUT` would return
                    // ABSOLUTE Y-up world (it is
                    // `getRelativePositionAtUT(ut).xzy + referenceBody.position`) while
                    // `getOrbitalVelocityAtUT` is already Zup parent-relative, so the old
                    // pair carried two frames inside one state. The consumers are the SOI
                    // reframes in BallisticExtrapolator (`currentState.position ± bodyPosition`
                    // at the ParentExit / ChildEntry branches), where the vessel side is Zup
                    // body-relative.
                    ParentFrameState = bodyOrbit != null
                        ? (ParentFrameStateResolver)((double ut, out Vector3d position, out Vector3d velocity) =>
                        {
                            position = bodyOrbit.getRelativePositionAtUT(ut);
                            velocity = bodyOrbit.getOrbitalVelocityAtUT(ut);
                        })
                        : null
                };
            }

            if (bodies.Count == 0)
            {
                ParsekLog.Warn("Extrapolator",
                    $"TryFinalizeRecording: failed to build extrapolation bodies for '{recordingId ?? "(null)"}'");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Live: the body's lowest terrain relative to the sea-level datum (PQS
        /// <c>radiusMin - radius</c>, 0 or negative) when the body has no ocean, so the ground
        /// below the datum is the surface; 0 for an ocean body (its surface there is the sea),
        /// a body without PQS, or a value that is not finite. Kept out of line so callers JIT
        /// headless.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static double ResolveMinTerrainAltitude(CelestialBody body)
        {
            try
            {
                if (body == null || body.ocean)
                    return 0.0;
                PQS pqs = body.pqsController;
                if (pqs == null)
                    return 0.0;
                double depth = pqs.radiusMin - pqs.radius;
                return !double.IsNaN(depth) && !double.IsInfinity(depth) && depth < 0.0 ? depth : 0.0;
            }
            catch
            {
                return 0.0;
            }
        }

        /// <summary>
        /// Live: true when the body has no ocean, so its terrain may sit below the datum.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool ResolveTerrainBelowDatum(CelestialBody body)
        {
            try
            {
                return body != null && !body.ocean;
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryShortCircuitSolverPredictedImpact(
            string recordingId,
            IList<OrbitSegment> appendedSegments,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            out double terminalUT)
        {
            terminalUT = double.NaN;

            if (appendedSegments == null || appendedSegments.Count == 0 || bodies == null)
                return false;

            OrbitSegment lastSegment = appendedSegments[appendedSegments.Count - 1];
            if (string.IsNullOrEmpty(lastSegment.bodyName)
                || !bodies.TryGetValue(lastSegment.bodyName, out ExtrapolationBody body)
                || body == null
                || body.HasAtmosphere)
            {
                return false;
            }

            double periapsisRadius = lastSegment.semiMajorAxis * (1.0 - lastSegment.eccentricity);
            if (double.IsNaN(periapsisRadius) || double.IsInfinity(periapsisRadius) || periapsisRadius <= 0.0)
                return false;

            double cutoffAltitude = 0.0;
            double closestApproachAltitude = periapsisRadius - body.Radius;
            if (closestApproachAltitude > cutoffAltitude)
                return false;

            terminalUT = lastSegment.endUT;
            ParsekLog.Info("PatchedSnapshot",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "TryFinalizeRecording: solver-predicted impact short-circuit for '{0}' body={1} " +
                    "closestApproachAlt={2:F1} cutoffAlt={3:F1} terminalUT={4:F1}",
                    recordingId ?? "(null)",
                    body.Name ?? lastSegment.bodyName ?? "(null)",
                    closestApproachAltitude,
                    cutoffAltitude,
                    terminalUT));
            return true;
        }

        // THE ZUP -> WORLD AXIS MAP MOVED. It is now
        // `TrajectoryMath.SwizzleZupBodyRelativeToWorld`, next to
        // `TrajectoryMath.ComputeOrbitalFrameRotation` and the orbital-frame contract banner
        // (branch `orbital-rotation-frame`, 2026-08-05). It was never finalizer-specific: the
        // playback consumer `ParsekFlight.ComputeOrbitalRotation` needs the same map, and a
        // rendering path referencing a scene-exit finalizer for a frame swizzle is the wrong
        // shape. Same implementation, same calibration provenance (measurement run
        // 2026-08-04_2142), same self-inverse property - only the home changed.

        // ------------------------------------------------------------------
        // THE ELEMENT FRAME CROSSING NO LONGER LIVES HERE
        // ------------------------------------------------------------------
        // For the extrapolator and everything it feeds, it lives at exactly ONE boundary:
        // TwoBodyOrbit's segment I/O (TwoBodyOrbit.TryCreateFromSegment in / CreateSegment
        // out), whose contract, sign derivation, Zup time-dependence and headless gate are
        // stated on BallisticExtrapolator.GetStockElementFrameZupAngleRadians. Generalised
        // there 2026-08-05, branch `twobody-element-frame`; see
        // docs/dev/todo-and-known-bugs.md "TwoBodyOrbit's element-seeded propagation works
        // in KSP's raw element frame, not stock Orbit's" (FINDING A). Scoped deliberately:
        // GhostExtender.PropagateOrbital reaches KSP-native elements by another route and is
        // still a raw-frame reader (frame-naive longitude) - pre-existing, recorded in that
        // entry, NOT covered here.
        //
        // WHAT USED TO BE HERE, and why it had to go. FRAME SITE #5 (ELEMENT FRAME) shipped
        // as a local `ToStockOrbitFrame` that applied `Planetarium.Zup.WorldToLocal` on top
        // of raw `BallisticExtrapolator.TryPropagate` output, because the element-seeded
        // propagator worked in KSP's raw element frame while its consumers decode against a
        // LIVE stock orbit. It closed the site-4 residual (angleError 131.066 deg in H9 run
        // 2026-08-04_2224 -> 0.000 in 2026-08-04_2323) but only for that one seam. Now that
        // `TryPropagate` itself returns stock-frame state, applying a second rotation here
        // would DOUBLE-rotate and re-break exactly that probe - so the seam, its
        // `TryApplyCelestialFrame` orthonormality gate and the `TryPropagateInStockOrbitFrame`
        // wrapper are gone, and the two call sites in
        // `SeedPredictedSegmentOrbitalFrameRotations` use plain `TryPropagate` plus their own
        // finiteness checks.
        //
        // NAMING, unchanged: "site 5" means THIS element-frame crossing. It is NOT the
        // "ComputeOrbitalRotation mixes a Zup velocity with a world radial" finding, which an
        // older todo entry also calls "the fifth frame mismatch" - a DIFFERENT finding, fixed
        // separately on branch `orbital-rotation-frame` (2026-08-05) by moving the whole
        // orbital-frame family onto the recorder's WORLD/WORLD convention. That fix changed
        // the VELOCITY half of this file's site-4 encode/decode; it did not touch the
        // element-frame crossing described above.

        private static void ResolveBodyFixedSurfaceCoordinates(
            CelestialBody body,
            double referenceUT,
            double ut,
            Vector3d position,
            out double latitude,
            out double longitude)
        {
            try
            {
                // FRAME SITE #1, FIXED (calibration run 2026-08-04_2142) - see
                // todo-and-known-bugs.md "BallisticExtrapolator frame mismatches".
                // CONTRACT: `position` arrives in the extrapolator's Zup-swizzled
                // body-relative frame (BallisticExtrapolator's TwoBodyOrbit contract
                // comment); `body.position` is Y-up world, so the offset added to it must be
                // unswizzled first. The convention was MEASURED, not derived: the site-1
                // in-game probe read lat=34.204133 for a vessel at lat=-0.097208, and
                // asin(zup.y / |zup|) = 34.21 deg reproduces that reading exactly while the
                // z-polar (i.e. `.xzy`) reading reproduces the vessel's true latitude.
                Vector3d worldPos = body.position + TrajectoryMath.SwizzleZupBodyRelativeToWorld(position);
                latitude = body.GetLatitude(worldPos);
                longitude = body.GetLongitude(worldPos);

                if (!double.IsNaN(referenceUT)
                    && !double.IsNaN(ut)
                    && !double.IsNaN(body.rotationPeriod)
                    && !double.IsInfinity(body.rotationPeriod)
                    && Math.Abs(body.rotationPeriod) > double.Epsilon)
                {
                    longitude -= ((ut - referenceUT) * 360.0) / body.rotationPeriod;
                }

                longitude = NormalizeLongitudeDegrees(longitude);
            }
            catch
            {
                GetApproximateLatitudeLongitude(position, out latitude, out longitude);
            }
        }

        /// <summary>
        /// Seeds the extrapolation loop from a SEGMENT's elements.
        /// <para>
        /// FRAME: no correction needed here, and none must be added. Plain
        /// <c>BallisticExtrapolator.TryPropagate</c> returns stock <c>Orbit</c>'s frame since the
        /// element-frame boundary moved inside <c>TwoBodyOrbit.TryCreateFromSegment</c>
        /// (2026-08-05, FINDING A - see
        /// <see cref="BallisticExtrapolator.GetStockElementFrameZupAngleRadians"/>). That is what
        /// makes a segment-seeded tail land at the same longitude a vessel-seeded one does
        /// (site 2) and share a frame with the site-3-corrected SOI ephemerides.
        /// </para>
        /// </summary>
        internal static bool TryBuildStartStateFromSegment(
            OrbitSegment segment,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            out BallisticStateVector startState)
        {
            return TryBuildStartStateFromSegment(segment, bodies, segment.endUT, out startState);
        }

        /// <inheritdoc cref="TryBuildStartStateFromSegment(OrbitSegment, IReadOnlyDictionary{string, ExtrapolationBody}, out BallisticStateVector)"/>
        internal static bool TryBuildStartStateFromSegment(
            OrbitSegment segment,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            double atUT,
            out BallisticStateVector startState)
        {
            startState = default(BallisticStateVector);
            if (string.IsNullOrEmpty(segment.bodyName)
                || !bodies.TryGetValue(segment.bodyName, out ExtrapolationBody body)
                || !BallisticExtrapolator.TryPropagate(
                    segment,
                    body.GravitationalParameter,
                    atUT,
                    out Vector3d position,
                    out Vector3d velocity)
                || !IsFinite(position)
                || !IsFinite(velocity))
                return false;

            startState = new BallisticStateVector
            {
                ut = atUT,
                bodyName = segment.bodyName,
                position = position,
                velocity = velocity,
                orbitalFrameRotation = segment.orbitalFrameRotation
            };
            return true;
        }

        internal static void SeedPredictedSegmentOrbitalFrameRotations(
            string recordingId,
            IList<OrbitSegment> segments,
            UnityEngine.Quaternion frozenWorldRotation,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            UnityEngine.Vector3 spinAngularVelocityVesselLocal = default(UnityEngine.Vector3))
        {
            if (segments == null || bodies == null)
                return;
            StampPredictedSegmentSpin(recordingId, segments, spinAngularVelocityVesselLocal);

            int seededCount = 0;
            UnityEngine.Quaternion currentWorldRotation = frozenWorldRotation;
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment segment = segments[i];
                if (string.IsNullOrEmpty(segment.bodyName)
                    || !bodies.TryGetValue(segment.bodyName, out ExtrapolationBody body)
                    || body == null)
                {
                    continue;
                }

                bool hasOrbitalFrameRotation = BallisticExtrapolator.HasOrbitalFrameRotation(segment.orbitalFrameRotation);
                if (!hasOrbitalFrameRotation
                    && BallisticExtrapolator.TryPropagate(
                        segment,
                        body.GravitationalParameter,
                        segment.startUT,
                        out Vector3d startPosition,
                        out Vector3d startVelocity)
                    && IsFinite(startPosition)
                    && IsFinite(startVelocity))
                {
                    // FRAME SITE #4, FIXED (calibration run 2026-08-04_2142, completed by the
                    // site-5 element-frame correction after the confirm run 2026-08-04_2224,
                    // and MOVED TO WORLD/WORLD on branch `orbital-rotation-frame`) - see
                    // todo-and-known-bugs.md "BallisticExtrapolator frame mismatches" and
                    // "ComputeOrbitalRotation mixes a Zup velocity with a world radial".
                    // CONTRACT: the orbital frame is built WORLD RADIAL + WORLD VELOCITY -
                    // both halves unswizzled - matching `ParsekFlight.ComputeOrbitalRotation`
                    // verbatim now that the consumer lifts its Zup velocity to world before
                    // building the frame. THIS PRODUCER AND THAT CONSUMER MOVE IN LOCKSTEP:
                    // the H9 `Site4AttitudeRoundTrip` probe runs one against the other, so it
                    // still reads 0.000 - swizzling only one of the two would red it by the
                    // Zup-vs-world angle.
                    // The propagated state arrives from PLAIN `BallisticExtrapolator.TryPropagate`,
                    // which since 2026-08-05 (branch `twobody-element-frame`, FINDING A) already
                    // returns stock `Orbit`'s frame: the element-frame crossing is applied ONCE,
                    // inside `TwoBodyOrbit.TryCreateFromSegment`. Encoding off the RAW
                    // element-frame state was the whole remaining site-4 residual - 133.123 deg
                    // before the radial half was corrected, 131.066 deg after, 0.000 once both
                    // halves live in stock's frame. DO NOT re-introduce a `Zup.WorldToLocal` here:
                    // it would double-rotate and red `Site4AttitudeRoundTrip` again.
                    segment.orbitalFrameRotation = BallisticExtrapolator.ComputeOrbitalFrameRotationFromState(
                        currentWorldRotation,
                        TrajectoryMath.SwizzleZupBodyRelativeToWorld(startPosition),
                        TrajectoryMath.SwizzleZupBodyRelativeToWorld(startVelocity));
                    segments[i] = segment;
                    hasOrbitalFrameRotation = true;
                    seededCount++;
                }

                if (!hasOrbitalFrameRotation
                    || !BallisticExtrapolator.TryPropagate(
                        segment,
                        body.GravitationalParameter,
                        segment.endUT,
                        out Vector3d endPosition,
                        out Vector3d endVelocity)
                    || !IsFinite(endPosition)
                    || !IsFinite(endVelocity))
                {
                    continue;
                }

                // Same calibrated contract as the seeding call above: the stored rotation is
                // relative to a WORLD radial + WORLD velocity frame, so the decode that
                // carries the attitude across to the next segment unswizzles BOTH halves -
                // off a state that is already in stock's orbit frame (the propagator's own
                // segment boundary put it there), which is the frame the stored rotation is
                // relative to. Unswizzling only the position here would carry a rotation
                // across the segment boundary in a frame no producer writes.
                currentWorldRotation = BallisticExtrapolator.ResolveWorldRotation(
                    segment.orbitalFrameRotation,
                    TrajectoryMath.SwizzleZupBodyRelativeToWorld(endPosition),
                    TrajectoryMath.SwizzleZupBodyRelativeToWorld(endVelocity));
            }

            if (seededCount > 0)
            {
                ParsekLog.VerboseOnChange("Extrapolator",
                    "seed-predicted-ofr|" + (recordingId ?? "(null)"),
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "seeded={0}|total={1}",
                        seededCount,
                        segments.Count),
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "TryFinalizeRecording: seeded orbital-frame rotation on {0}/{1} predicted segments for '{2}' frame={3}",
                        seededCount,
                        segments.Count,
                        recordingId ?? "(null)",
                        TrajectoryMath.OrbitalFrameConventionTag));
            }
        }

        /// <summary>
        /// Decides whether the extrapolator's result should be committed to the
        /// recording. A normal ballistic extrapolation applies when it produced
        /// new segments or advanced the terminal UT past the recording's last
        /// known endpoint. A destroyed-vessel start fingerprint —
        /// <see cref="ExtrapolationFailureReason.SubSurfaceStart"/> or
        /// <see cref="ExtrapolationFailureReason.NoSolverStart"/>, see
        /// <see cref="IsDestroyedVesselStartFingerprint"/> — is a terminal
        /// classification (Destroyed): segment emission and UT advancement are
        /// intentionally skipped because the vessel's live orbit state is
        /// unusable, so the committed verdict must survive even without
        /// segments. Without this carve-out,
        /// <see cref="ParsekFlight"/>'s fallback
        /// (<c>DetermineTerminalState(v.situation, v)</c>) overwrites the
        /// Destroyed verdict with KSP's last known situation — typically
        /// <c>SUB_ORBITAL</c>, which silently undoes the fix.
        /// </summary>
        internal static bool ShouldApplyExtrapolatorResult(
            int appendedSegmentCount,
            double terminalUT,
            double recordingEndUT,
            ExtrapolationFailureReason failureReason)
        {
            if (IsDestroyedVesselStartFingerprint(failureReason))
                return true;
            if (appendedSegmentCount > 0)
                return true;
            if (double.IsNaN(terminalUT))
                return false;
            return double.IsNaN(recordingEndUT) || terminalUT > recordingEndUT;
        }

        private static bool TryBuildStartStateFromVessel(
            Vessel vessel,
            double commitUT,
            out BallisticStateVector startState)
        {
            startState = default(BallisticStateVector);
            if (vessel?.orbit == null || vessel.orbit.referenceBody == null)
                return false;

            // FRAME SITE #2, FIXED (calibration run 2026-08-04_2142) - see
            // todo-and-known-bugs.md "BallisticExtrapolator frame mismatches".
            // CONTRACT: both halves Zup-swizzled body-relative, the extrapolator's own
            // state-vector frame. `getPositionAtUT` would be ABSOLUTE Y-up world (it
            // includes `referenceBody.position`) against a Zup body-relative velocity.
            //
            // THE DESTROYED-VESSEL CLASSIFICATION MOVED WITH THIS SEED. Under KSP's
            // vessel-centred floating origin the old absolute-world read collapsed to
            // |r| ~ 0 for anything near the active vessel, manufacturing alt ~ -Radius -
            // which is what `SubSurfaceStart` classified destroyed `NullSolver` vessels on
            // (see the early-ascent note in TryCompleteFinalizationFromPatchedSnapshot,
            // which documents the same accident misfiring on healthy ascending rockets).
            // A genuinely collapsed live orbit still trips `SubSurfaceStart` honestly from
            // this seed; the rest of that population is carried by
            // `IsNoSolverDestroyedFallback` + `ExtrapolationFailureReason.NoSolverStart`.
            Vector3d position = vessel.orbit.getRelativePositionAtUT(commitUT);
            Vector3d velocity = vessel.orbit.getOrbitalVelocityAtUT(commitUT);
            if (!IsFinite(position) || !IsFinite(velocity))
                return false;

            startState = new BallisticStateVector
            {
                ut = commitUT,
                bodyName = vessel.orbit.referenceBody.name,
                position = position,
                velocity = velocity,
                // WORLD radial + WORLD velocity, the site-4 calibrated contract as moved to
                // world/world on branch `orbital-rotation-frame`: both halves are unswizzled,
                // which is the frame `ParsekFlight.ComputeOrbitalRotation` decodes in and the
                // frame `FlightRecorder` has always encoded in. NO element-frame (site-5)
                // correction here, deliberately: `position` / `velocity` came straight off the
                // LIVE orbit above, so they are already in stock's orbit frame. Only the
                // ELEMENT-seeded path crosses that boundary, and it now does so inside
                // `TwoBodyOrbit.TryCreateFromSegment` - see
                // `BallisticExtrapolator.GetStockElementFrameZupAngleRadians`.
                orbitalFrameRotation = BallisticExtrapolator.ComputeOrbitalFrameRotationFromState(
                    vessel.transform.rotation,
                    TrajectoryMath.SwizzleZupBodyRelativeToWorld(position),
                    TrajectoryMath.SwizzleZupBodyRelativeToWorld(velocity))
            };
            return true;
        }

        /// <summary>
        /// The chute descent branch of the live finalizer (owner ruling Q4): reads the live
        /// vessel's open parachutes and, when one is open in an atmosphere, predicts the
        /// descent to touchdown. False (with nothing logged) when no chute is open.
        /// </summary>
        private static bool TryBuildParachuteDescentResult(
            Recording recording,
            Vessel vessel,
            double commitUT,
            out IncompleteBallisticFinalizationResult result)
        {
            result = default(IncompleteBallisticFinalizationResult);
            if (!ParachuteDescentLiveReader.TryRead(vessel, commitUT, out ParachuteDescentInput input, out _))
                return false;
            return TryBuildParachuteDescentFinalizationResult(
                recording?.RecordingId, recording != null ? recording.VesselPersistentId : 0u, input, out result);
        }

        /// <summary>
        /// Pure: the finalization result of a predicted chute descent: a Landed / Splashed
        /// terminal at the touchdown UT, the descent points, and the touchdown as the terminal
        /// surface position (the vessel's attitude kept). False when the planner declines
        /// (logged, rate-limited), so the caller falls through to the drag-free tail.
        /// </summary>
        internal static bool TryBuildParachuteDescentFinalizationResult(
            string recordingId,
            uint vesselPid,
            ParachuteDescentInput input,
            out IncompleteBallisticFinalizationResult result)
        {
            result = default(IncompleteBallisticFinalizationResult);
            if (!ParachuteDescentPlanner.TryPlan(input, out ParachuteDescentPlan plan, out string declineReason))
            {
                ParsekLog.VerboseRateLimited("Extrapolator",
                    "chute-descent-declined." + (recordingId ?? vesselPid.ToString(CultureInfo.InvariantCulture)),
                    string.Format(CultureInfo.InvariantCulture,
                        "Chute descent declined: rec={0} pid={1} canopy={2} reason={3} alt={4:F1} terrain={5:F1}",
                        recordingId ?? "(pending)", vesselPid, input.Canopy, declineReason ?? "(none)",
                        input.Altitude, input.TerrainAltitude),
                    minIntervalSeconds: 30.0);
                return false;
            }

            bool splashed = plan.Terminal == TerminalState.Splashed;
            result.terminalState = plan.Terminal;
            result.terminalUT = plan.TouchdownUT;
            result.predictedDescentPoints = plan.Points;
            result.extrapolationFailureReason = ExtrapolationFailureReason.None;
            if (!plan.SurvivesTouchdown)
            {
                // Owner ruling 2026-11-21: too fast under its canopies, it crashes at the
                // ground like a fall (no surface ending, no spawn).
                LogParachuteDescentDecision(recordingId, vesselPid, input, plan);
                return true;
            }
            result.terminalPosition = new SurfacePosition
            {
                body = input.BodyName,
                latitude = input.Latitude,
                longitude = input.Longitude,
                altitude = plan.TouchdownAltitude,
                rotation = input.SurfaceRelativeRotation,
                rotationRecorded = true,
                situation = splashed ? SurfaceSituation.Splashed : SurfaceSituation.Landed
            };
            result.terrainHeightAtEnd = plan.GroundAltitude;
            LogParachuteDescentDecision(recordingId, vesselPid, input, plan);
            return true;
        }

        private static void LogParachuteDescentDecision(
            string recordingId,
            uint vesselPid,
            ParachuteDescentInput input,
            ParachuteDescentPlan plan)
        {
            ParsekLog.VerboseRateLimited("Extrapolator",
                "chute-descent." + (recordingId ?? vesselPid.ToString(CultureInfo.InvariantCulture)),
                string.Format(CultureInfo.InvariantCulture,
                    "Chute descent predicted: rec={0} pid={1} canopy={2} openChutes={3} chutePid={4} " +
                    "body={5} startUT={6:F3} startAlt={7:F1} verticalSpeed={8:F2} deployAgl={9} {10} " +
                    "dragToWeight={11} chuteDragNow={12} chuteDragFull={13} rhoAlt={14} rhoGround={15} " +
                    "chuteDragSource={16}",
                    recordingId ?? "(pending)",
                    vesselPid,
                    input.Canopy,
                    input.OpenChuteCount,
                    input.ChutePartPersistentId,
                    input.BodyName,
                    input.StartUT,
                    input.Altitude,
                    input.VerticalSpeed,
                    double.IsNaN(input.FullDeployAltitudeAgl)
                        ? "-"
                        : input.FullDeployAltitudeAgl.ToString("F0", CultureInfo.InvariantCulture),
                    ParachuteDescentPlanner.Describe(plan),
                    FormatChuteEstimateInput(input.DragToWeightRatio, "F3"),
                    FormatChuteEstimateInput(input.OpenChuteDragNow, "F2"),
                    FormatChuteEstimateInput(input.OpenChuteDragFull, "F2"),
                    FormatChuteEstimateInput(input.DensityAtAltitude, "F4"),
                    FormatChuteEstimateInput(input.DensityAtTouchdown, "F4"),
                    input.OpenChuteDragSource ?? "-"),
                minIntervalSeconds: 10.0);
        }

        private static string FormatChuteEstimateInput(double value, string format)
        {
            return double.IsNaN(value) || double.IsInfinity(value)
                ? "-"
                : value.ToString(format, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Pure: true when the recording's part events leave at least one parachute open
        /// (deployed or semi-deployed, and not since cut, destroyed, repacked or decoupled) at
        /// <paramref name="ut"/>. Events at exactly <paramref name="ut"/> count. The first
        /// open chute's part pid is returned for the log line.
        /// </summary>
        internal static bool TryFindOpenParachuteAtUT(Recording recording, double ut, out uint partPid)
        {
            partPid = 0;
            List<PartEvent> events = recording?.PartEvents;
            if (events == null || events.Count == 0 || double.IsNaN(ut))
                return false;

            // Keyed per canopy (pid, moduleIndex): a RealChute part's canopies open and cut on
            // their own (a stock chute is canopy 0). A part-wide close (destroyed, decoupled)
            // closes every canopy of the part seen so far and any reported before it.
            var open = new Dictionary<ulong, bool>();
            var lastUT = new Dictionary<ulong, double>();
            var partClosedUT = new Dictionary<uint, double>();
            var order = new List<ulong>();
            for (int i = 0; i < events.Count; i++)
            {
                PartEvent evt = events[i];
                if (evt.ut > ut)
                    continue;
                bool? state = null;
                bool partWide = false;
                switch (evt.eventType)
                {
                    case PartEventType.ParachuteDeployed:
                    case PartEventType.ParachuteSemiDeployed:
                        state = true;
                        break;
                    case PartEventType.ParachuteCut:
                    case PartEventType.ParachuteRepacked:
                        state = false;
                        break;
                    case PartEventType.ParachuteDestroyed:
                    case PartEventType.Destroyed:
                    // A chute that is the root of a piece that came off no longer slows
                    // this vessel; the recorder writes no chute event for a departed part.
                    case PartEventType.Decoupled:
                        state = false;
                        partWide = true;
                        break;
                }
                if (!state.HasValue)
                    continue;
                uint pid = evt.partPersistentId;
                if (partWide)
                {
                    if (!partClosedUT.TryGetValue(pid, out double closed) || evt.ut > closed)
                        partClosedUT[pid] = evt.ut;
                    for (int k = 0; k < order.Count; k++)
                    {
                        ulong key = order[k];
                        if ((uint)(key >> 8) != pid || lastUT[key] > evt.ut)
                            continue;
                        lastUT[key] = evt.ut;
                        open[key] = false;
                    }
                    continue;
                }
                ulong canopyKey = FlightRecorder.EncodeEngineKey(pid,
                    evt.moduleIndex >= 0 && evt.moduleIndex <= 255 ? evt.moduleIndex : 0);
                // The latest event at or before ut wins; list order breaks a UT tie.
                if (partClosedUT.TryGetValue(pid, out double partClosed) && evt.ut < partClosed)
                    continue;
                if (lastUT.TryGetValue(canopyKey, out double seenUT))
                {
                    if (evt.ut < seenUT)
                        continue;
                }
                else
                {
                    order.Add(canopyKey);
                }
                lastUT[canopyKey] = evt.ut;
                open[canopyKey] = state.Value;
            }

            for (int i = 0; i < order.Count; i++)
            {
                if (open[order[i]])
                {
                    partPid = (uint)(order[i] >> 8);
                    return true;
                }
            }
            return false;
        }

        // Parent-EVA structural-event recovery is unsafe: the recorded point
        // carries the PARENT vessel's velocity at EVA-UT, not the EVA child's
        // post-separation trajectory. The decline keyword `parent-structural-eva:`
        // is appended by `TryFindParentEvaStructuralSurfacePoint` via the
        // `TryFindNearestRecordedSurfacePoint` sourcePrefix.
        private static bool IsParentEvaStructuralRecoverySource(string recordedPointSource)
        {
            return !string.IsNullOrEmpty(recordedPointSource)
                && recordedPointSource.StartsWith("parent-structural-eva:", StringComparison.Ordinal);
        }

        // Recovery start state built from a recorded above-surface trajectory
        // point. Routed through when the live-orbit fallback would otherwise
        // poison the extrapolator with origin-collapsed coordinates (the
        // destroyed-vessel `NullSolver` fingerprint) but the recording itself
        // still carries a fresh body-fixed sample with a real recorded
        // velocity. `TrajectoryPoint.velocity` is a Y-up world vector that is
        // surface-relative below the inverse-rotation altitude (see OrbitReseed's
        // class summary); its frame is resolved before the reseed
        // (`OrbitReseed.FromLatLonAltAndSameSessionRecordedVelocity`), so the
        // resulting reseeded orbit + propagated start state lives in the same
        // frame the extrapolator's working path (`TryBuildStartStateFromSegment`)
        // produces - letting the same downstream extrapolation loop integrate
        // it through atmosphere / terrain instead of mis-classifying as
        // sub-surface and bailing into the recording's stale `SubOrbital`
        // verdict.
        private static bool TryBuildRecoveryStartStateFromRecordedPoint(
            Recording recording,
            TrajectoryPoint point,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            out BallisticStateVector startState,
            out string failureReason)
        {
            startState = default(BallisticStateVector);
            failureReason = null;

            if (TryBuildRecoveryStartStateOverrideForTesting != null)
            {
                BallisticStateVector? overrideResult =
                    TryBuildRecoveryStartStateOverrideForTesting(point, bodies);
                if (overrideResult.HasValue)
                {
                    startState = overrideResult.Value;
                    return true;
                }
                failureReason = "override-declined";
                return false;
            }

            if (!TryBuildReseededSegmentFromRecordedPoint(
                    recording,
                    point,
                    "recovery-start",
                    out OrbitSegment segment,
                    out failureReason))
            {
                return false;
            }

            try
            {
                if (!TryBuildStartStateFromSegment(segment, bodies, out startState))
                {
                    failureReason = "segment-propagation-failed";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                failureReason = ex.GetType().Name;
                return false;
            }
        }

        /// <summary>
        /// Live: the orbit a recorded above-surface sample was on, reseeded from its body-fixed
        /// position and recorded velocity (frame resolved through its neighbours,
        /// <see cref="OrbitReseed.FromLatLonAltAndSameSessionRecordedVelocity"/>) and turned back
        /// to the body orientation at the sample's UT. The segment starts and ends at the
        /// sample. False, with the reason, when the sample has no body, a non-finite position
        /// or velocity, no motion, an unknown body, or the reseed fails.
        /// </summary>
        internal static bool TryBuildReseededSegmentFromRecordedPoint(
            Recording recording,
            TrajectoryPoint point,
            string context,
            out OrbitSegment segment,
            out string failureReason)
        {
            segment = default(OrbitSegment);
            failureReason = null;

            if (string.IsNullOrEmpty(point.bodyName))
            {
                failureReason = "body-missing";
                return false;
            }
            if (!IsFinite(point.ut)
                || !IsFinite(point.latitude)
                || !IsFinite(point.longitude)
                || !IsFinite(point.altitude))
            {
                failureReason = "position-non-finite";
                return false;
            }

            Vector3d recordedVel = new Vector3d(
                point.velocity.x,
                point.velocity.y,
                point.velocity.z);
            if (!IsFinite(recordedVel))
            {
                failureReason = "velocity-non-finite";
                return false;
            }
            // TwoBodyOrbit.TryCreate rejects a zero-speed state; an orbit
            // cannot be derived from a single position with no motion. Bail
            // explicitly so the caller falls through to the existing
            // suppression path (sentinel / zero-velocity recorded points keep
            // their current behaviour).
            double speedSquared = recordedVel.x * recordedVel.x
                + recordedVel.y * recordedVel.y
                + recordedVel.z * recordedVel.z;
            if (speedSquared <= 1e-8)
            {
                failureReason = "velocity-zero";
                return false;
            }

            CelestialBody body = FlightGlobals.Bodies?.Find(b => b != null && b.name == point.bodyName);
            if (body == null)
            {
                failureReason = "body-unresolved";
                return false;
            }

            try
            {
                // Same session as the recording: only the vector's frame is unknown
                // (surface-relative below the inverse-rotation altitude).
                Orbit reseededOrbit = new Orbit();
                OrbitReseed.FromLatLonAltAndSameSessionRecordedVelocity(
                    reseededOrbit,
                    body,
                    TryFindRecordedPointPredecessor(recording, point, out TrajectoryPoint pointPrevious)
                        ? (TrajectoryPoint?)pointPrevious
                        : null,
                    point,
                    context,
                    recording?.RecordingId,
                    TryFindRecordedPointSuccessor(recording, point, out TrajectoryPoint pointNext)
                        ? (TrajectoryPoint?)pointNext
                        : null);

                segment = new OrbitSegment
                {
                    startUT = point.ut,
                    endUT = point.ut,
                    inclination = reseededOrbit.inclination,
                    eccentricity = reseededOrbit.eccentricity,
                    semiMajorAxis = reseededOrbit.semiMajorAxis,
                    longitudeOfAscendingNode = reseededOrbit.LAN,
                    argumentOfPeriapsis = reseededOrbit.argumentOfPeriapsis,
                    meanAnomalyAtEpoch = reseededOrbit.meanAnomalyAtEpoch,
                    epoch = reseededOrbit.epoch,
                    bodyName = body.name,
                    isPredicted = true
                };
                ApplyHistoricalBodyRotationToReseededSegment(
                    ref segment,
                    body,
                    point.ut,
                    context,
                    recording?.RecordingId);

                if (!IsFiniteOrbitElements(segment))
                {
                    failureReason = "orbit-elements-non-finite";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                failureReason = ex.GetType().Name;
                return false;
            }
        }

        /// <summary>
        /// Pure: an extrapolated Orbiting verdict whose last appended segment's periapsis does
        /// not clear the body's periapsis floor (<see cref="OrbitClearance"/>) is a decaying
        /// flight, so it becomes SubOrbital. The extrapolator can end Orbiting at its horizon or
        /// SOI cap on an airless-body orbit whose periapsis sits under the highest terrain but
        /// whose sampled ground track missed it; commit classification and spawn safety read the
        /// same floor, so every Orbiting verdict produced here spawns. The one exception is an
        /// ending where the ground scan stopped checking (<paramref name="groundScanEnd"/>,
        /// owner ruling 2026-11-22): its low point sits among the peaks by construction, it
        /// stays Orbiting and spawns there, and stock decides from then on.
        /// </summary>
        internal static TerminalState ApplyPeriapsisFloorToExtrapolatedTerminal(
            TerminalState terminalState,
            List<OrbitSegment> appendedSegments,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            string recordingId,
            bool groundScanEnd = false)
        {
            if (terminalState != TerminalState.Orbiting
                || appendedSegments == null
                || appendedSegments.Count == 0
                || bodies == null)
            {
                return terminalState;
            }

            if (groundScanEnd)
            {
                ParsekLog.Info("Extrapolator", string.Format(
                    CultureInfo.InvariantCulture,
                    "TryFinalizeRecording: extrapolated Orbiting for '{0}' kept - the tail ends where the " +
                    "ground scan stopped checking (reason={1}); it spawns there and stock decides",
                    recordingId ?? "(null)",
                    BallisticExtrapolator.TerminalReasonGroundScanEnd));
                return terminalState;
            }

            OrbitSegment last = appendedSegments[appendedSegments.Count - 1];
            if (string.IsNullOrEmpty(last.bodyName)
                || !bodies.TryGetValue(last.bodyName, out ExtrapolationBody body)
                || body == null)
            {
                return terminalState;
            }

            double periapsisFloor = body.PeriapsisFloorAltitude;
            double periapsisRadius = last.semiMajorAxis * (1.0 - last.eccentricity);
            if (OrbitClearance.IsBoundOrbitClear(
                    last.eccentricity,
                    periapsisRadius,
                    body.Radius,
                    periapsisFloor))
            {
                return terminalState;
            }

            ParsekLog.Info("Extrapolator", string.Format(
                CultureInfo.InvariantCulture,
                "TryFinalizeRecording: extrapolated Orbiting for '{0}' downgraded to SubOrbital - " +
                "periapsis {1:F0}m on {2} is not above the periapsis floor {3:F0}m (ecc={4:F4})",
                recordingId ?? "(null)",
                periapsisRadius - body.Radius,
                body.Name ?? "(null)",
                periapsisFloor,
                last.eccentricity));
            return TerminalState.SubOrbital;
        }

        /// <summary>
        /// Pure: is the finalized ending the ground-scan-end Orbiting ending (owner ruling
        /// 2026-11-22)? Only when the extrapolator ended there and the verdict stayed Orbiting.
        /// </summary>
        internal static bool IsGroundScanEndOrbit(TerminalState? terminalState, ExtrapolationResult extrapolated)
        {
            return extrapolated.endedAtGroundScanEnd && terminalState == TerminalState.Orbiting;
        }

        // The ORBITING-situation extrapolation line is the shared periapsis floor
        // (OrbitClearance: deletion altitude or highest terrain), not the atmosphere top, so
        // an orbit whose low point clears it stays a stock Orbiting vessel (owner ruling Q3).
        private static double GetBallisticCutoffAltitude(CelestialBody body)
        {
            if (body == null)
                return 0.0;

            return OrbitClearance.ResolvePeriapsisFloorAltitude(body);
        }

        private static bool IsFinite(Vector3d value)
        {
            return !(double.IsNaN(value.x) || double.IsNaN(value.y) || double.IsNaN(value.z)
                || double.IsInfinity(value.x) || double.IsInfinity(value.y) || double.IsInfinity(value.z));
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static double Magnitude(Vector3d value)
        {
            // Avoid Vector3d.magnitude here so headless seam tests do not depend on Unity operator internals.
            return Math.Sqrt(value.x * value.x + value.y * value.y + value.z * value.z);
        }

        /// <summary>
        /// The catch-path fallback for <see cref="ResolveBodyFixedSurfaceCoordinates"/>, and
        /// a second copy of <see cref="BallisticExtrapolator"/>'s resolver of the same name:
        /// geodetic coordinates read straight off a Zup-swizzled body-relative position
        /// (z polar, longitude <c>atan2(y, x)</c>). After the 2026-08-04_2142 frame
        /// calibration the two copies and the calibrated site-1 path all agree on the same
        /// vector. <c>internal</c> for the headless agreement test.
        /// </summary>
        internal static void GetApproximateLatitudeLongitude(
            Vector3d position,
            out double latitude,
            out double longitude)
        {
            double radius = Math.Max(1e-8, position.magnitude);
            latitude = Math.Asin(Math.Max(-1.0, Math.Min(1.0, position.z / radius))) * 57.29577951308232;
            longitude = Math.Atan2(position.y, position.x) * 57.29577951308232;
        }

        private static double NormalizeLongitudeDegrees(double longitude)
        {
            if (double.IsNaN(longitude) || double.IsInfinity(longitude))
                return longitude;

            double normalized = longitude % 360.0;
            if (normalized <= -180.0)
                normalized += 360.0;
            else if (normalized > 180.0)
                normalized -= 360.0;

            return normalized;
        }

        private static void StampTerminalOrbit(
            Recording recording,
            RecordingFinalizationTerminalOrbit terminalOrbit)
        {
            if (recording == null || string.IsNullOrEmpty(terminalOrbit.bodyName))
                return;

            recording.TerminalOrbitInclination = terminalOrbit.inclination;
            recording.TerminalOrbitEccentricity = terminalOrbit.eccentricity;
            recording.TerminalOrbitSemiMajorAxis = terminalOrbit.semiMajorAxis;
            recording.TerminalOrbitLAN = terminalOrbit.longitudeOfAscendingNode;
            recording.TerminalOrbitArgumentOfPeriapsis = terminalOrbit.argumentOfPeriapsis;
            recording.TerminalOrbitMeanAnomalyAtEpoch = terminalOrbit.meanAnomalyAtEpoch;
            recording.TerminalOrbitEpoch = terminalOrbit.epoch;
            recording.TerminalOrbitBody = terminalOrbit.bodyName;
        }

        private static void Apply(
            Recording recording,
            IncompleteBallisticFinalizationResult result,
            string logContext)
        {
            if (recording == null)
                return;

            int predictedTailSegments = 0;
            if (result.appendedOrbitSegments != null && result.appendedOrbitSegments.Count > 0)
            {
                List<OrbitSegment> kept = ClipAppendedSegmentsToLastAuthoredUT(
                    recording, result.appendedOrbitSegments, logContext);
                predictedTailSegments = RecordingFinalizationCacheApplier.CountPredicted(kept);
                recording.OrbitSegments.AddRange(kept);
            }

            int descentPoints = ApplyPredictedDescent(recording, result, logContext);

            recording.StampTerminalState(
                result.terminalState.Value,
                (logContext ?? "SceneExitFinalizer") + ".Apply",
                predicted: (descentPoints > 0 && result.terminalState != TerminalState.Destroyed)
                    || result.groundScanEndOrbit,
                groundScanEnd: result.groundScanEndOrbit);
            RecordingFinalizationCacheApplier.MarkPredictedFinalOrbit(
                recording, predictedTailSegments, (logContext ?? "SceneExitFinalizer") + ".Apply");
            recording.ExplicitEndUT = result.terminalUT;
            if (result.terminalOrbit.HasValue)
                StampTerminalOrbit(recording, result.terminalOrbit.Value);

            bool ghostOnlySnapshot = result.vesselSnapshot == null && result.ghostVisualSnapshot != null;
            ApplyTerminalSnapshots(recording, result, logContext);

            GhostSnapshotMode recomputedGhostSnapshotMode = RecordingSidecarStore.DetermineGhostSnapshotMode(recording);
            if (recording.GhostSnapshotMode != recomputedGhostSnapshotMode)
            {
                ParsekLog.Verbose("Extrapolator",
                    $"{logContext ?? "SceneExitFinalizer"}: updated ghost snapshot mode for " +
                    $"'{recording.RecordingId}' {recording.GhostSnapshotMode}->{recomputedGhostSnapshotMode} " +
                    "after applying terminal snapshot");
            }
            recording.GhostSnapshotMode = recomputedGhostSnapshotMode;

            ApplyTerminalSurfaceMetadata(recording, result, ghostOnlySnapshot, logContext);

            recording.MarkFilesDirty();
        }

        /// <summary>
        /// The predicted segments the scene-exit apply appends, clipped so none starts
        /// before the recording's last authored UT (the cache apply does the same,
        /// <c>RecordingFinalizationCacheApplier.BuildRetainedPredictedSegments</c>). A tail
        /// reseeded from an earlier recorded point starts inside the recorded payload, and
        /// the merge's predicted-suffix rule (<c>SessionMerger</c>) drops a suffix that does
        /// not start at or after the payload end, so the tail would be lost at commit. A
        /// segment that ends at or before that UT is dropped; one that straddles it starts
        /// there (its elements are unchanged). Without a last authored UT the list is kept.
        /// </summary>
        internal static List<OrbitSegment> ClipAppendedSegmentsToLastAuthoredUT(
            Recording recording,
            IList<OrbitSegment> appended,
            string logContext)
        {
            var kept = new List<OrbitSegment>();
            if (appended == null || appended.Count == 0)
                return kept;
            if (recording == null
                || !RecordingFinalizationCacheApplier.TryGetLastAuthoredUT(recording, out double lastAuthoredUT)
                || !IsFinite(lastAuthoredUT))
            {
                kept.AddRange(appended);
                return kept;
            }

            int dropped = 0;
            int clipped = 0;
            double firstOriginalStartUT = double.NaN;
            for (int i = 0; i < appended.Count; i++)
            {
                OrbitSegment segment = appended[i];
                if (!segment.isPredicted)
                {
                    kept.Add(segment);
                    continue;
                }
                if (segment.endUT <= lastAuthoredUT + ClipUtEpsilon)
                {
                    dropped++;
                    if (double.IsNaN(firstOriginalStartUT))
                        firstOriginalStartUT = segment.startUT;
                    continue;
                }
                if (segment.startUT < lastAuthoredUT - ClipUtEpsilon)
                {
                    if (double.IsNaN(firstOriginalStartUT))
                        firstOriginalStartUT = segment.startUT;
                    segment.startUT = lastAuthoredUT;
                    clipped++;
                }
                kept.Add(segment);
            }

            if (dropped > 0 || clipped > 0)
            {
                ParsekLog.Info("Extrapolator",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}: predicted tail clipped to the last authored UT for '{1}' " +
                        "(lastAuthoredUT={2:F3}, firstOriginalStartUT={3:F3}, clipped={4}, dropped={5}, kept={6})",
                        logContext ?? "SceneExitFinalizer",
                        recording.RecordingId ?? "(null)",
                        lastAuthoredUT,
                        firstOriginalStartUT,
                        clipped,
                        dropped,
                        kept.Count));
            }

            return kept;
        }

        private const double ClipUtEpsilon = 1e-6;

        /// <summary>
        /// Appends a predicted chute descent the result carries (a Landed / Splashed touchdown)
        /// after the recording's last real sample, replacing one an earlier apply left. Returns
        /// the number of flat points appended (0 when the result carries none).
        /// </summary>
        private static int ApplyPredictedDescent(
            Recording recording,
            in IncompleteBallisticFinalizationResult result,
            string logContext)
        {
            if (result.predictedDescentPoints == null || result.predictedDescentPoints.Count == 0
                || (result.terminalState != TerminalState.Landed
                    && result.terminalState != TerminalState.Splashed
                    && result.terminalState != TerminalState.Destroyed))
            {
                return 0;
            }

            string context = (logContext ?? "SceneExitFinalizer") + ".Apply";
            RecordingFinalizationCacheApplier.RemovePredictedDescent(recording, context);
            if (!RecordingFinalizationCacheApplier.TryGetLastAuthoredUT(recording, out double lastAuthoredUT))
                lastAuthoredUT = result.predictedDescentPoints[0].ut;
            return RecordingFinalizationCacheApplier.AppendPredictedDescent(
                recording, result.predictedDescentPoints, lastAuthoredUT, result.terminalUT, context);
        }

        /// <summary>
        /// Applies the terminal vessel / ghost-visual snapshots from the finalization result
        /// onto the recording: copies a vessel snapshot (synthesizing or preserving the ghost
        /// visual snapshot) or, with no vessel snapshot, applies a ghost-only snapshot. Runs
        /// before the ghost-snapshot-mode recompute, which reads the GhostVisualSnapshot this
        /// sets. Mutates the recording.
        /// </summary>
        private static void ApplyTerminalSnapshots(
            Recording recording,
            in IncompleteBallisticFinalizationResult result,
            string logContext)
        {
            if (result.vesselSnapshot != null)
            {
                recording.VesselSnapshot = result.vesselSnapshot.CreateCopy();
                if (recording.GhostVisualSnapshot == null)
                {
                    recording.GhostVisualSnapshot = result.ghostVisualSnapshot != null
                        ? result.ghostVisualSnapshot.CreateCopy()
                        : recording.VesselSnapshot.CreateCopy();
                }
                else if (result.ghostVisualSnapshot != null
                    && !RecordingSidecarStore.ConfigNodesEquivalent(recording.GhostVisualSnapshot, result.ghostVisualSnapshot))
                {
                    ParsekLog.Verbose("Extrapolator",
                        $"{logContext ?? "SceneExitFinalizer"}: preserved existing ghost visual snapshot for " +
                        $"'{recording.RecordingId}' while applying terminal vessel snapshot");
                }
            }
            else if (result.ghostVisualSnapshot != null)
            {
                if (recording.GhostVisualSnapshot == null)
                {
                    recording.GhostVisualSnapshot = result.ghostVisualSnapshot.CreateCopy();
                    ParsekLog.Verbose("Extrapolator",
                        $"{logContext ?? "SceneExitFinalizer"}: applied ghost-only scene-exit finalization for " +
                        $"'{recording.RecordingId}' without a vessel snapshot");
                }
                else if (!RecordingSidecarStore.ConfigNodesEquivalent(recording.GhostVisualSnapshot, result.ghostVisualSnapshot))
                {
                    ParsekLog.Verbose("Extrapolator",
                        $"{logContext ?? "SceneExitFinalizer"}: preserved existing ghost visual snapshot for " +
                        $"'{recording.RecordingId}' while applying ghost-only terminal snapshot");
                }
            }
        }

        /// <summary>
        /// Sets the recording's terminal surface metadata (TerminalPosition / TerrainHeightAtEnd):
        /// for a Landed/Splashed terminal state, copies the result's surface position when present,
        /// warns-and-keeps for a ghost-only snapshot with no surface data, else nulls both; for any
        /// other terminal state, nulls both. Mutates the recording.
        /// </summary>
        private static void ApplyTerminalSurfaceMetadata(
            Recording recording,
            in IncompleteBallisticFinalizationResult result,
            bool ghostOnlySnapshot,
            string logContext)
        {
            if (result.terminalState.Value == TerminalState.Landed
                || result.terminalState.Value == TerminalState.Splashed)
            {
                if (result.terminalPosition.HasValue)
                {
                    recording.TerminalPosition = result.terminalPosition;
                    recording.TerrainHeightAtEnd = result.terrainHeightAtEnd.HasValue
                        ? result.terrainHeightAtEnd.Value
                        : double.NaN;
                }
                else if (ghostOnlySnapshot)
                {
                    bool hadSurfaceMetadata = recording.TerminalPosition.HasValue
                        || !double.IsNaN(recording.TerrainHeightAtEnd);
                    ParsekLog.Warn("Extrapolator",
                        $"{logContext ?? "SceneExitFinalizer"}: ghost-only surface finalization for " +
                        $"'{recording.RecordingId}' supplied no terminalPosition/terrainHeight — " +
                        (hadSurfaceMetadata
                            ? "keeping existing surface metadata"
                            : "surface metadata remains unavailable"));
                }
                else
                {
                    recording.TerminalPosition = null;
                    recording.TerrainHeightAtEnd = double.NaN;
                }
            }
            else
            {
                recording.TerminalPosition = null;
                recording.TerrainHeightAtEnd = double.NaN;
            }
        }
    }
}
