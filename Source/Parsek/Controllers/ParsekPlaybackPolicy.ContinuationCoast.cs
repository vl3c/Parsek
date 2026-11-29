using System;
using System.Collections.Generic;
using System.Globalization;

// [ERS-exempt] The coasting slot and the later recording are resolved by INDEX in the raw
// committed list, the space of the engine's index-keyed ghost slots (as in ParsekPlaybackPolicy.cs).
// Whether a later recording may take the vessel over is decided over EffectiveState.ComputeERS().
namespace Parsek
{
    /// <summary>
    /// One recording's ghost kept past its end, coasting on the orbit it ended on, because a
    /// later recording of the same vessel owns the continuation (the whole mission is one
    /// continuous ghost playback, owner ruling 2026-11-29). Keyed by recording id, so a
    /// committed-list shift needs no reindex; the slot index is resolved each frame.
    /// </summary>
    internal sealed class ContinuationCoast
    {
        public string RecordingId;
        public string VesselName;
        public string TakeoverRecordingId;
        public double EndUT;
        public double TakeoverUT;
        public double TakeoverEndUT;
        public OrbitSegment Segment;
        public string SegmentSource;
        public bool EncodeEndAttitude;
        public long OrbitCacheKey;
        public GhostPlaybackState State;
        public float ReachedTakeoverRealTime = float.NaN;
        public bool PositionFailureLogged;
    }

    /// <summary>One frame's decision for a coasting ghost.</summary>
    internal enum ContinuationCoastStep
    {
        Hold,
        HandOver,
        ReleaseInsideRecording,
        ReleaseGhostLost,
        ReleaseTakeoverMissed,
        ReleaseTakeoverLost,
    }

    internal partial class ParsekPlaybackPolicy
    {
        /// <summary>
        /// Real seconds a coast waits at the takeover UT for the later recording's ghost to be
        /// built before it gives up (the deferred watch transfer's window).
        /// </summary>
        internal const float ContinuationCoastTakeoverWaitSeconds = DeferredWatchTransferHoldSeconds;

        /// <summary>Real seconds of the plain end hold a watched coast falls back to.</summary>
        internal const float ContinuationCoastFallbackHoldSeconds = 3f;

        // Below every int-derived orbit cache key (the ~base keys stop at -2^31) and far above
        // the checkpoint key space (long.MinValue plus recording-index strides of 1e12).
        private const long ContinuationCoastOrbitCacheKeyBase = -(1L << 32);

        internal readonly Dictionary<string, ContinuationCoast> continuationCoasts =
            new Dictionary<string, ContinuationCoast>(StringComparer.Ordinal);

        private long continuationCoastSerial;

        internal Func<ContinuationCoast, double, bool> PositionContinuationCoastOverrideForTesting;
        internal Func<int, bool> TransferWatchOverrideForTesting;
        internal Action<float> StartWatchHoldOverrideForTesting;
        internal Func<int, bool> IsGhostDrawnOverrideForTesting;
        internal Func<int, Recording, int> FindNextWatchTargetOverrideForTesting;
        internal Action<ContinuationCoast, bool> ApplyContinuationCoastVisibilityOverrideForTesting;
        internal Func<float> WarpRateOverrideForTesting;
        internal Action<float, double, float> StartEndWatchHoldOverrideForTesting;

        /// <summary>The chain / tree auto-follow target of a watched completion (-1 when none).</summary>
        private int FindNextWatchTargetOnCompletion(int index, Recording rec)
        {
            return FindNextWatchTargetOverrideForTesting != null
                ? FindNextWatchTargetOverrideForTesting(index, rec)
                : host.FindNextWatchTargetFromPolicy(index, rec);
        }

        /// <summary>
        /// Pure: the orbit a coasting ghost is drawn on. A recording whose endpoint is its last
        /// orbit segment keeps that segment (the endpoint was drawn from it, so the coast starts
        /// where the ghost ended, with the segment's own attitude); otherwise the terminal orbit
        /// the end spawn would use, whose attitude is encoded from the ghost's end pose. Only an
        /// orbiting end coasts: any other end keeps today's end behaviour.
        /// </summary>
        internal static bool TryChooseContinuationCoastSegment(
            Recording rec, bool endsOnOrbitSegment,
            out OrbitSegment segment, out bool encodeEndAttitude, out string source)
        {
            segment = default(OrbitSegment);
            encodeEndAttitude = false;
            source = null;
            if (rec == null || rec.TerminalStateValue != TerminalState.Orbiting)
            {
                source = "terminal-not-orbiting";
                return false;
            }
            if (endsOnOrbitSegment && rec.OrbitSegments != null && rec.OrbitSegments.Count > 0)
            {
                OrbitSegment last = rec.OrbitSegments[rec.OrbitSegments.Count - 1];
                if (TrajectoryMath.HasUsableOrbitSegmentElements(last))
                {
                    segment = last;
                    source = "last-orbit-segment";
                    return true;
                }
            }
            if (string.IsNullOrEmpty(rec.TerminalOrbitBody))
            {
                source = "no-terminal-orbit";
                return false;
            }
            var terminal = new OrbitSegment
            {
                startUT = rec.EndUT,
                endUT = rec.EndUT,
                inclination = rec.TerminalOrbitInclination,
                eccentricity = rec.TerminalOrbitEccentricity,
                semiMajorAxis = rec.TerminalOrbitSemiMajorAxis,
                longitudeOfAscendingNode = rec.TerminalOrbitLAN,
                argumentOfPeriapsis = rec.TerminalOrbitArgumentOfPeriapsis,
                meanAnomalyAtEpoch = rec.TerminalOrbitMeanAnomalyAtEpoch,
                epoch = rec.TerminalOrbitEpoch,
                bodyName = rec.TerminalOrbitBody,
            };
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(terminal))
            {
                source = "terminal-orbit-unusable";
                return false;
            }
            segment = terminal;
            encodeEndAttitude = true;
            source = "terminal-orbit";
            return true;
        }

        /// <summary>
        /// Pure: one frame of a coast. The ghost or its slot is gone: release. The clock is back
        /// inside the recording (a jump back): release and let playback draw it. The later
        /// recording's ghost is drawn: hand over. Before the takeover UT: hold. Past the later
        /// recording's own end, or after the build wait at the takeover UT: the takeover was
        /// missed, release to today's end behaviour. The later recording is no longer a takeover
        /// candidate (toggled off, superseded, retired, suppressed by a Re-Fly session, or gone
        /// from the committed list): the takeover is lost, release to today's end behaviour.
        /// </summary>
        internal static ContinuationCoastStep DecideContinuationCoastStep(
            double currentUT, double endUT, double takeoverUT, double takeoverEndUT,
            bool ghostIntact, bool takeoverStillCandidate, bool takeoverGhostDrawn,
            float waitedAtTakeoverRealSeconds, float maxWaitRealSeconds)
        {
            if (!ghostIntact)
                return ContinuationCoastStep.ReleaseGhostLost;
            if (double.IsNaN(currentUT))
                return ContinuationCoastStep.Hold;
            if (currentUT <= endUT)
                return ContinuationCoastStep.ReleaseInsideRecording;
            if (!takeoverStillCandidate)
                return ContinuationCoastStep.ReleaseTakeoverLost;
            if (takeoverGhostDrawn)
                return ContinuationCoastStep.HandOver;
            if (currentUT < takeoverUT)
                return ContinuationCoastStep.Hold;
            if (!double.IsNaN(takeoverEndUT) && currentUT > takeoverEndUT)
                return ContinuationCoastStep.ReleaseTakeoverMissed;
            if (!float.IsNaN(waitedAtTakeoverRealSeconds) && waitedAtTakeoverRealSeconds >= maxWaitRealSeconds)
                return ContinuationCoastStep.ReleaseTakeoverMissed;
            return ContinuationCoastStep.Hold;
        }

        /// <summary>The engine's held test for a coasting slot.</summary>
        private bool IsContinuationCoastIndex(int index)
        {
            if (continuationCoasts.Count == 0)
                return false;
            var committed = RecordingStore.CommittedRecordings;
            if (index < 0 || index >= committed.Count || committed[index] == null
                || string.IsNullOrEmpty(committed[index].RecordingId))
                return false;
            return continuationCoasts.ContainsKey(committed[index].RecordingId);
        }

        /// <summary>
        /// The one call into GhostCommNet's continuation hold: does a later recording of the same
        /// vessel own this recording's continuation, and when and with which recording does it
        /// take over? Kept to this helper so it can move to the shared continuation core.
        /// Scoped as map presence and CommNet scope it: only a tip whose terminal spawn a later
        /// recording superseded (<see cref="GhostCommNetMath.ContinuationOwnsTerminalSpawn"/>),
        /// and only takeover candidates that will be drawn (<see cref="IsCoastTakeoverCandidate"/>),
        /// so a watch never waits on a hidden, superseded or rewind-retired recording.
        /// </summary>
        private bool TryResolveCoastTakeover(Recording rec, IReadOnlyList<Recording> committed,
            out double takeoverUT, out int takeoverIndex, out string reason)
        {
            takeoverUT = double.NaN;
            takeoverIndex = -1;
            bool superseded = !string.IsNullOrEmpty(rec.TerminalSpawnSupersededByRecordingId);
            bool owns = GhostCommNetMath.ContinuationOwnsTerminalSpawn(
                false,
                superseded,
                GhostPlaybackLogic.HasSpawnableTerminal(rec),
                string.IsNullOrEmpty(rec.ChildBranchPointId) || GhostPlaybackLogic.IsEffectiveLeafForVessel(rec),
                rec.IsDebris,
                rec.ChainBranch > 0,
                rec.VesselSpawned || rec.SpawnedVesselPersistentId != 0 || rec.VesselDestroyed);
            if (!owns)
            {
                reason = "terminal spawn not owned by a later recording";
                return false;
            }
            HashSet<string> effectiveIds = CurrentCoastEffectiveIds();
            coastCandidateScratch.Clear();
            int excluded = 0;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording other = committed[i];
                if (ReferenceEquals(other, rec) || IsCoastTakeoverCandidate(other, effectiveIds))
                    coastCandidateScratch.Add(other);
                else
                    excluded++;
            }
            if (!GhostCommNetMath.TryResolveContinuationHold(rec, coastCandidateScratch, null,
                    coastClaimScratch, coastCarrierScratch, out takeoverUT, out string source)
                || source != "later-recording-of-vessel")
            {
                reason = excluded > 0
                    ? string.Format(CultureInfo.InvariantCulture,
                        "no drawn later recording takes the vessel over after its end ({0} hidden or inactive left out)",
                        excluded)
                    : "no later recording takes the vessel over after its end";
                return false;
            }
            for (int c = 0; c < coastCandidateScratch.Count; c++)
            {
                Recording other = coastCandidateScratch[c];
                if (other == null || ReferenceEquals(other, rec)
                    || string.Equals(other.RecordingId, rec.RecordingId, StringComparison.Ordinal))
                    continue;
                bool carrier = (superseded && string.Equals(other.RecordingId,
                        rec.TerminalSpawnSupersededByRecordingId, StringComparison.Ordinal))
                    || VesselLaunchIdentity.RecordingsShareLaunch(rec, other);
                if (carrier && PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(other) == takeoverUT)
                {
                    takeoverIndex = FindCommittedIndexById(committed, other.RecordingId);
                    if (takeoverIndex < 0)
                        break;
                    reason = null;
                    return true;
                }
            }
            reason = "the takeover recording was not found";
            return false;
        }

        /// <summary>
        /// A recording the watch may wait for: in the Effective Recording Set
        /// (<see cref="EffectiveState.ComputeERS"/>: committed, not superseded, not rewind-retired,
        /// not suppressed by an active Re-Fly session; <paramref name="effectiveIds"/> holds its
        /// ids) and drawn by playback (its playback toggle on and no ghost-hide rule,
        /// <see cref="Recording.GhostVisible"/>).
        /// </summary>
        internal static bool IsCoastTakeoverCandidate(Recording rec, ICollection<string> effectiveIds)
        {
            return rec != null && !string.IsNullOrEmpty(rec.RecordingId) && rec.GhostVisible
                && effectiveIds != null && effectiveIds.Contains(rec.RecordingId);
        }

        private IReadOnlyList<Recording> coastEffectiveSource;
        private readonly HashSet<string> coastEffectiveIds = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// The ids of <see cref="EffectiveState.ComputeERS"/>'s cached set. The ERS returns the
        /// same list until the store, supersede or Re-Fly marker state changes, so the id set is
        /// rebuilt only then.
        /// </summary>
        private HashSet<string> CurrentCoastEffectiveIds()
        {
            IReadOnlyList<Recording> ers = EffectiveState.ComputeERS();
            if (!ReferenceEquals(ers, coastEffectiveSource))
            {
                coastEffectiveIds.Clear();
                if (ers != null)
                {
                    for (int i = 0; i < ers.Count; i++)
                    {
                        string id = ers[i]?.RecordingId;
                        if (!string.IsNullOrEmpty(id))
                            coastEffectiveIds.Add(id);
                    }
                }
                coastEffectiveSource = ers;
            }
            return coastEffectiveIds;
        }

        private readonly List<Recording> coastCandidateScratch = new List<Recording>();
        private readonly List<double> coastClaimScratch = new List<double>();
        private readonly List<KeyValuePair<double, double>> coastCarrierScratch =
            new List<KeyValuePair<double, double>>();

        /// <summary>
        /// At a recording's completion: keep its ghost coasting on its end orbit when a later
        /// recording of the same vessel owns the continuation. False (and the caller keeps
        /// today's end behaviour) for a loop, a ghost already gone, or no owning later recording.
        /// </summary>
        internal bool TryStartContinuationCoast(PlaybackCompletedEvent evt, bool watched)
        {
            var committed = RecordingStore.CommittedRecordings;
            if (evt == null || evt.LoopFirstRun || evt.Index < 0 || evt.Index >= committed.Count
                || engine.IsLoopUnitMember(evt.Index))
                return false;
            Recording rec = committed[evt.Index];
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)
                || !engine.TryGetGhostState(evt.Index, out GhostPlaybackState state) || state == null)
                return false;

            string why;
            if (!TryResolveCoastTakeover(rec, committed, out double takeoverUT, out int takeoverIndex, out why))
            {
                LogNoContinuationCoast(evt.Index, rec, watched, why);
                return false;
            }
            bool endsOnOrbitSegment = RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out _);
            if (!TryChooseContinuationCoastSegment(rec, endsOnOrbitSegment,
                    out OrbitSegment segment, out bool encode, out string segmentSource))
            {
                LogNoContinuationCoast(evt.Index, rec, watched, "no orbit to coast on (" + segmentSource + ")");
                return false;
            }

            Recording takeover = committed[takeoverIndex];
            continuationCoastSerial++;
            var coast = new ContinuationCoast
            {
                RecordingId = rec.RecordingId,
                VesselName = rec.VesselName,
                TakeoverRecordingId = takeover.RecordingId,
                EndUT = rec.EndUT,
                TakeoverUT = takeoverUT,
                TakeoverEndUT = takeover.EndUT,
                Segment = segment,
                SegmentSource = segmentSource,
                EncodeEndAttitude = encode,
                OrbitCacheKey = ContinuationCoastOrbitCacheKeyBase - continuationCoastSerial,
                State = state,
            };
            continuationCoasts[rec.RecordingId] = coast;
            ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                "{0} past its end for the later recording: #{1} \"{2}\" id={3} endUT={4:F1} until={5:F1} " +
                "takeover=#{6} id={7} orbit={8} body={9}",
                watched ? "Watch hold extended: the watched ghost coasts" : "Ghost coasts",
                evt.Index, rec.VesselName, rec.RecordingId, rec.EndUT, takeoverUT,
                takeoverIndex, takeover.RecordingId, segmentSource, segment.bodyName ?? "(none)"));
            return true;
        }

        private static void LogNoContinuationCoast(int index, Recording rec, bool watched, string why)
        {
            ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                "No continuation coast for #{0} \"{1}\" id={2} watched={3}: {4}; end behaviour unchanged",
                index, rec?.VesselName, rec?.RecordingId, watched, why));
        }

        /// <summary>
        /// Per frame, after the engine: draw each coasting ghost on its orbit, hand the watch to
        /// the later recording once its ghost is drawn, or release the coast.
        /// </summary>
        internal void UpdateContinuationCoasts()
        {
            if (continuationCoasts.Count == 0)
                return;
            var committed = RecordingStore.CommittedRecordings;
            double currentUT = CurrentUTOverrideForTesting != null
                ? CurrentUTOverrideForTesting()
                : CurrentUniversalTimeSafe();
            float now = CurrentHoldRealTime();
            int watchedIndex = CurrentWatchedRecordingIndex();
            HashSet<string> effectiveIds = CurrentCoastEffectiveIds();

            // Finishing a coast destroys ghosts, whose destroy handler edits this dictionary:
            // collect the finished ones first, remove them, then finish them.
            List<KeyValuePair<ContinuationCoast, ContinuationCoastStep>> done = null;
            foreach (var kvp in continuationCoasts)
            {
                ContinuationCoast coast = kvp.Value;
                int index = FindCommittedIndexById(committed, coast.RecordingId);
                int takeoverIndex = FindCommittedIndexById(committed, coast.TakeoverRecordingId);
                bool intact = index >= 0 && engine.TryGetGhostState(index, out GhostPlaybackState s)
                    && ReferenceEquals(s, coast.State);
                bool takeoverCandidate = takeoverIndex >= 0
                    && IsCoastTakeoverCandidate(committed[takeoverIndex], effectiveIds);
                bool takeoverDrawn = takeoverIndex >= 0 && (IsGhostDrawnOverrideForTesting != null
                    ? IsGhostDrawnOverrideForTesting(takeoverIndex)
                    : engine.HasActiveGhost(takeoverIndex));
                if (!double.IsNaN(currentUT) && currentUT >= coast.TakeoverUT && float.IsNaN(coast.ReachedTakeoverRealTime))
                    coast.ReachedTakeoverRealTime = now;
                float waited = float.IsNaN(coast.ReachedTakeoverRealTime) ? float.NaN : now - coast.ReachedTakeoverRealTime;
                ContinuationCoastStep step = DecideContinuationCoastStep(currentUT, coast.EndUT, coast.TakeoverUT,
                    coast.TakeoverEndUT, intact, takeoverCandidate, takeoverDrawn, waited,
                    ContinuationCoastTakeoverWaitSeconds);
                if (step == ContinuationCoastStep.Hold)
                {
                    PositionContinuationCoast(coast, index, currentUT);
                    ApplyContinuationCoastMeshVisibility(coast, index, currentUT);
                    continue;
                }
                if (done == null) done = new List<KeyValuePair<ContinuationCoast, ContinuationCoastStep>>();
                done.Add(new KeyValuePair<ContinuationCoast, ContinuationCoastStep>(coast, step));
            }
            if (done == null)
                return;
            for (int i = 0; i < done.Count; i++)
                continuationCoasts.Remove(done[i].Key.RecordingId);
            for (int i = 0; i < done.Count; i++)
            {
                ContinuationCoast coast = done[i].Key;
                int index = FindCommittedIndexById(committed, coast.RecordingId);
                FinishContinuationCoast(coast, done[i].Value, index,
                    FindCommittedIndexById(committed, coast.TakeoverRecordingId),
                    index >= 0 && index == watchedIndex, currentUT, now);
            }
        }

        private void PositionContinuationCoast(ContinuationCoast coast, int index, double currentUT)
        {
            bool placed = PositionContinuationCoastOverrideForTesting != null
                ? PositionContinuationCoastOverrideForTesting(coast, currentUT)
                : host.Positioner.TryPositionContinuationCoast(coast.State?.ghost, ref coast.Segment,
                    coast.EncodeEndAttitude, currentUT, coast.OrbitCacheKey, coast.RecordingId);
            coast.EncodeEndAttitude = false;
            if (!placed && !coast.PositionFailureLogged)
            {
                coast.PositionFailureLogged = true;
                ParsekLog.Warn("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Coasting ghost could not be placed on its orbit: #{0} id={1} orbit={2} ut={3:F1}; it stays where it is",
                    index, coast.RecordingId, coast.SegmentSource, currentUT));
            }
        }

        /// <summary>
        /// The engine's warp mesh hide, applied to a coasting ghost: the engine hides a moving
        /// ghost above the ghost-hide rate (unless a watch is on it) and shows it again only on a
        /// ghost it draws inside its recording, so a coasting ghost past its end would otherwise
        /// stay hidden after the warp drops. Same rule, read from the engine for this frame.
        /// </summary>
        private void ApplyContinuationCoastMeshVisibility(ContinuationCoast coast, int index, double currentUT)
        {
            bool hide = engine.IsWarpHidingGhostMesh(index, RecordingAt(index), currentUT);
            if (ApplyContinuationCoastVisibilityOverrideForTesting != null)
            {
                ApplyContinuationCoastVisibilityOverrideForTesting(coast, !hide);
                return;
            }
            if (GhostPlaybackEngine.SetCoastGhostMeshVisible(coast.State, !hide))
                ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Coasting ghost {0}: #{1} id={2} ut={3:F1}",
                    hide ? "hidden by the warp ghost hide" : "shown again below the ghost-hide rate",
                    index, coast.RecordingId, currentUT));
        }

        private void FinishContinuationCoast(ContinuationCoast coast, ContinuationCoastStep step,
            int index, int takeoverIndex, bool watched, double currentUT, float now)
        {
            string line = string.Format(CultureInfo.InvariantCulture,
                "Continuation coast {0}: #{1} \"{2}\" id={3} takeover=#{4} id={5} ut={6:F1} until={7:F1} watched={8}",
                step, index, coast.VesselName, coast.RecordingId, takeoverIndex, coast.TakeoverRecordingId,
                currentUT, coast.TakeoverUT, watched);
            switch (step)
            {
                case ContinuationCoastStep.HandOver:
                    if (watched && !TransferWatchForCoast(takeoverIndex))
                    {
                        ParsekLog.Info("Policy", line + " - watch transfer refused, falling back to the end hold");
                        StartWatchHoldForCoast(now + ContinuationCoastFallbackHoldSeconds);
                        return;
                    }
                    ParsekLog.Info("Policy", line + (watched ? " - watch handed to the later recording" : string.Empty));
                    if (index >= 0)
                        engine.DestroyGhost(index, RecordingAt(index), default(TrajectoryPlaybackFlags), reason: "continuation coast handed to the later recording");
                    return;
                case ContinuationCoastStep.ReleaseTakeoverMissed:
                case ContinuationCoastStep.ReleaseTakeoverLost:
                    if (watched)
                    {
                        // Fallback: today's end hold, which then destroys the ghost and exits.
                        ParsekLog.Info("Policy", line + " - fallback to the end hold");
                        StartWatchHoldForCoast(now + ContinuationCoastFallbackHoldSeconds);
                        return;
                    }
                    ParsekLog.Info("Policy", line);
                    if (index >= 0)
                        engine.DestroyGhost(index, RecordingAt(index), default(TrajectoryPlaybackFlags),
                            reason: step == ContinuationCoastStep.ReleaseTakeoverLost
                            ? "continuation coast takeover lost"
                            : "continuation coast takeover missed");
                    return;
                default:
                    // Inside the recording again (playback draws it) or the ghost is gone.
                    ParsekLog.Info("Policy", line);
                    return;
            }
        }

        private static IPlaybackTrajectory RecordingAt(int index)
        {
            var committed = RecordingStore.CommittedRecordings;
            return index >= 0 && index < committed.Count ? committed[index] : null;
        }

        private static int FindCommittedIndexById(IReadOnlyList<Recording> committed, string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return -1;
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null && string.Equals(committed[i].RecordingId, recordingId, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        private bool TransferWatchForCoast(int takeoverIndex)
        {
            if (TransferWatchOverrideForTesting != null)
                return TransferWatchOverrideForTesting(takeoverIndex);
            return host.TransferWatchToNextSegmentFromPolicy(takeoverIndex);
        }

        /// <summary>The watched end hold's warp read (test seam: a headless test has no TimeWarp).</summary>
        private float EndHoldWarpRate()
        {
            return WarpRateOverrideForTesting != null ? WarpRateOverrideForTesting() : CurrentWarpRate();
        }

        /// <summary>Starts the watched end hold (test seam: a headless test has no watch controller).</summary>
        private void StartEndWatchHold(float holdUntilRealTime, double pendingContinuationUT, float holdMaxRealTime)
        {
            if (StartEndWatchHoldOverrideForTesting != null)
                StartEndWatchHoldOverrideForTesting(holdUntilRealTime, pendingContinuationUT, holdMaxRealTime);
            else
                host.StartWatchHoldFromPolicy(holdUntilRealTime, pendingContinuationUT, holdMaxRealTime);
        }

        private void StartWatchHoldForCoast(float holdUntilRealTime)
        {
            if (StartWatchHoldOverrideForTesting != null)
                StartWatchHoldOverrideForTesting(holdUntilRealTime);
            else
                host.StartWatchHoldFromPolicy(holdUntilRealTime);
        }

        /// <summary>A destroyed ghost ends its coast (soft cap, scene teardown, a delete).</summary>
        private void DropContinuationCoastForDestroyedState(GhostPlaybackState state)
        {
            if (continuationCoasts.Count == 0 || state == null)
                return;
            string key = null;
            foreach (var kvp in continuationCoasts)
                if (ReferenceEquals(kvp.Value.State, state)) { key = kvp.Key; break; }
            if (key == null)
                return;
            continuationCoasts.Remove(key);
            ParsekLog.Verbose("Policy", "Continuation coast dropped: ghost destroyed id=" + key);
        }
    }
}
