using System;
using System.Collections.Generic;

namespace Parsek
{
    // The recorded instant each per-instance overlap map vessel replays, and the orbit re-seed that
    // keeps a live copy on the segment that covers that instant
    // (todo OVERLAP-COPIES-FOLLOW-ONE-ORBIT-ON-MAP).
    //
    // [ERS-exempt] The one committed read is positional: overlapInstanceVessels is keyed by
    // committed index, like every other per-index store of this class.
    internal static partial class GhostMapPresence
    {
        /// <summary>A copy's loop shift may drift this far from its schedule before it is re-seeded.</summary>
        internal const double OverlapShiftRefreshToleranceSeconds = 1.0;

        /// <summary>
        /// The recorded UT the overlap copy <paramref name="pid"/> replays at
        /// <paramref name="liveUT"/>. False when the pid is not a per-instance overlap vessel: the
        /// caller then samples the recording's span clock. True for every overlap copy, the
        /// boundary-overlap secondary and the older launches of a falling member included;
        /// <paramref name="sampleUT"/> is NaN when the copy's own instant cannot be resolved, which the sampler renders as nothing. A copy is never
        /// answered with the span clock, which gives one head for all copies of a recording.
        /// </summary>
        internal static bool TryResolveOverlapCopySampleUT(
            uint pid, double liveUT, GhostPlaybackLogic.LoopUnitSet units, out double sampleUT)
        {
            sampleUT = double.NaN;
            if (!TryGetOverlapCycleForPid(pid, out int recIdx, out long cycle))
                return false;

            // The registered shift is the clock the icon drive and the arc clip replay this copy at,
            // so the seed chosen from it and the point drawn on it cannot disagree.
            if (ghostOrbitEpochShift.TryGetValue(pid, out double shift))
            {
                sampleUT = MapLiveUTToEffUT(liveUT, shift);
                return true;
            }

            // A state-vector or terminal-orbit copy registers no shift (CreateOverlapInstanceVessel).
            var committed = PlaybackRows.All;
            if (committed == null || recIdx < 0 || recIdx >= committed.Count)
                return true;
            Recording rec = committed[recIdx];
            if (companionInstancePids.Contains(pid))
                sampleUT = ResolveOverlapCycleSampleUT(rec, recIdx, cycle, true, liveUT, committed, units);
            else if (TryGetOverlapScheduleThisFrame(rec, recIdx, committed, units, out OverlapScheduleOfFrame s))
                sampleUT = GhostPlaybackLogic.ComputeOverlapCyclePlaybackUT(
                    liveUT, s.ScheduleStartUT, s.PlaybackStartUT, s.Duration, s.CycleDuration, cycle);
            return true;
        }

        /// <summary>One recording's resolved overlap schedule, good for the frame it was resolved in.</summary>
        private struct OverlapScheduleOfFrame
        {
            /// <summary>The recording and loop-unit set it answers for, compared by reference only.</summary>
            public object Recording, Units;
            public bool Resolved;
            public double PlaybackStartUT, ScheduleStartUT, Duration, CycleDuration;
        }

        private static readonly Dictionary<int, OverlapScheduleOfFrame> overlapScheduleByIndex =
            new Dictionary<int, OverlapScheduleOfFrame>();
        private static int overlapScheduleFrame = -1;

        private static void ClearOverlapScheduleFrameCache()
        {
            overlapScheduleByIndex.Clear();
            overlapScheduleFrame = -1;
        }

        /// <summary>
        /// <see cref="ResolveOverlapSchedule"/> once per recording and frame: every copy of a
        /// recording flies one schedule, and an auto-queue loop builds the whole launch queue as a
        /// list to resolve it. An answer is reused only for the same recording object and loop-unit
        /// set. False when the recording has no overlap schedule.
        /// </summary>
        private static bool TryGetOverlapScheduleThisFrame(
            Recording rec, int recIdx, IReadOnlyList<Recording> committed,
            GhostPlaybackLogic.LoopUnitSet units, out OverlapScheduleOfFrame schedule)
        {
            int frame = MapRenderTrace.CurrentFrameCount();
            if (frame != overlapScheduleFrame)
            {
                overlapScheduleByIndex.Clear();
                overlapScheduleFrame = frame;
            }
            if (!overlapScheduleByIndex.TryGetValue(recIdx, out schedule)
                || !ReferenceEquals(schedule.Recording, rec) || !ReferenceEquals(schedule.Units, units))
            {
                schedule = new OverlapScheduleOfFrame { Recording = rec, Units = units };
                schedule.Resolved = ResolveOverlapSchedule(
                    rec, recIdx, committed, units,
                    out schedule.PlaybackStartUT, out schedule.ScheduleStartUT,
                    out schedule.Duration, out _, out schedule.CycleDuration);
                overlapScheduleByIndex[recIdx] = schedule;
            }
            return schedule.Resolved;
        }

        /// <summary>
        /// The recorded UT launch cycle <paramref name="cycle"/> of a recording replays at
        /// <paramref name="liveUT"/>, from the schedule that created the copy: the overlap schedule
        /// for an overlap copy, and for one that flies beside the recording's own map vessel
        /// (<paramref name="isCompanion"/>) the unit's borrow-window clock (the boundary-overlap secondary)
        /// or its launch's own fall clock (an older launch).
        /// NaN when that schedule no longer resolves, or no longer names this cycle.
        /// </summary>
        internal static double ResolveOverlapCycleSampleUT(
            Recording rec, int recIdx, long cycle, bool isCompanion, double liveUT,
            IReadOnlyList<Recording> committed, GhostPlaybackLogic.LoopUnitSet units)
        {
            if (rec == null)
                return double.NaN;

            if (isCompanion)
            {
                GhostPlaybackLogic.ResolveTrackingStationSampleFrame(
                    recIdx, rec.StartUT, rec.EndUT, liveUT, units,
                    out _, out bool hasSecondary, out double secondaryUT, out long secondaryCycle);
                return hasSecondary && secondaryCycle == cycle
                    ? secondaryUT : ResolveOlderLaunchSampleUT(rec, recIdx, cycle, liveUT, units);
            }

            if (!ResolveOverlapSchedule(
                    rec, recIdx, committed, units,
                    out double playbackStartUT, out double scheduleStartUT,
                    out double duration, out _, out double cycleDuration))
                return double.NaN;
            return GhostPlaybackLogic.ComputeOverlapCyclePlaybackUT(
                liveUT, scheduleStartUT, playbackStartUT, duration, cycleDuration, cycle);
        }

        /// <summary>
        /// Pure: must a live copy's applied orbit be re-seeded? Only when a recorded segment covers
        /// <paramref name="effUT"/> (a gap keeps the last orbit) and the applied one does not serve
        /// that instant: it was never a segment (no shift or no bounds), the copy's schedule moved,
        /// or the copy has flown out of it. Stored bounds are in the live frame, shifted by
        /// <paramref name="storedShift"/>.
        /// </summary>
        internal static bool ShouldReseedOverlapCopy(
            bool hasShift, double storedShift, bool hasBounds, double storedStartUT, double storedEndUT,
            double effUT, double shift, OrbitSegment? covering)
        {
            if (!covering.HasValue || effUT < covering.Value.startUT || effUT > covering.Value.endUT)
                return false;
            if (!hasShift || !hasBounds)
                return true;
            if (Math.Abs(storedShift - shift) > OverlapShiftRefreshToleranceSeconds)
                return true;
            return effUT < storedStartUT - storedShift || effUT > storedEndUT - storedShift;
        }

        /// <summary>
        /// What a declined re-seed was asked about: the covering segment, and the two inputs of the
        /// source resolve that can change while a loop copy stays in one segment (the player's
        /// playback tick, and the live vessel the recording docks to). Any of them changing asks again.
        /// </summary>
        private readonly struct DeclinedOverlapReseed
        {
            private readonly double startUT, endUT;
            private readonly string bodyName;
            private readonly bool playbackEnabled, liveAnchor;

            internal DeclinedOverlapReseed(OrbitSegment covering, bool playbackEnabled, bool liveAnchor)
            {
                startUT = covering.startUT;
                endUT = covering.endUT;
                bodyName = covering.bodyName;
                this.playbackEnabled = playbackEnabled;
                this.liveAnchor = liveAnchor;
            }

            internal bool Matches(in DeclinedOverlapReseed other)
            {
                return startUT == other.startUT && endUT == other.endUT
                    && string.Equals(bodyName, other.bodyName, StringComparison.Ordinal)
                    && playbackEnabled == other.playbackEnabled && liveAnchor == other.liveAnchor;
            }
        }

        private static readonly Dictionary<uint, DeclinedOverlapReseed> overlapReseedDeclinedByPid =
            new Dictionary<uint, DeclinedOverlapReseed>();

        /// <summary>
        /// Keep a live overlap copy on the segment covering its own instant. The copy is created on
        /// the segment it starts at and the per-index update passes never visit it, so without this
        /// its bounds stay those of the first segment and its line and arc go dark at the first
        /// orbit change. Re-seeds through <see cref="ApplyOrbitToVessel"/>, as the per-index update
        /// and the high-warp re-point do. A call that changes nothing costs one bounds compare and
        /// a segment lookup: the full source resolve runs once per segment the copy enters, and a
        /// segment the resolver declines is not asked about again until the copy is in another one
        /// (<see cref="DeclinedOverlapReseed"/>). Returns true when it re-seeded.
        /// </summary>
        private static bool RefreshOverlapCopyOrbit(
            int recIdx, Recording rec, long cycle, double effUT, double shift,
            bool liveLaunchMatchedAnchorOfActiveMember, List<OrbitSegment> copyWindowSegments = null)
        {
            if (!overlapInstanceVessels.TryGetValue((recIdx, cycle), out Vessel vessel)
                || vessel == null || vessel.orbitDriver == null)
                return false;

            uint pid = vessel.persistentId;
            bool hasShift = ghostOrbitEpochShift.TryGetValue(pid, out double storedShift);
            bool hasBounds = ghostOrbitBounds.TryGetValue(pid, out var bounds);
            OrbitSegment? covering = TrajectoryMath.FindOrbitSegmentForMapDisplay(
                copyWindowSegments ?? ResolveMapPresenceChainSegments(rec, ResolveLiveChainTipSegments, out _, out _),
                effUT);
            if (!ShouldReseedOverlapCopy(
                    hasShift, storedShift, hasBounds, bounds.startUT, bounds.endUT, effUT, shift, covering))
                return false;

            var asked = new DeclinedOverlapReseed(
                covering.Value, rec.PlaybackEnabled, liveLaunchMatchedAnchorOfActiveMember);
            if (overlapReseedDeclinedByPid.TryGetValue(pid, out DeclinedOverlapReseed declined)
                && declined.Matches(asked))
                return false;

            // No operation name: the resolver's own decision line is keyed per recording, and the
            // copies of one recording resolve different segments, so it would print on every call.
            int cachedStateVectorIndex = -1;
            TrackingStationGhostSource source = ResolveMapPresenceGhostSource(
                rec, false, IsMaterializedForMapPresence(rec), effUT, true, null,
                ref cachedStateVectorIndex, out OrbitSegment segment, out _, out _,
                recordingIndex: recIdx,
                loopMemberInWindow: true,
                liveLaunchMatchedAnchorOfActiveMember: liveLaunchMatchedAnchorOfActiveMember);
            if (copyWindowSegments != null)
                segment = covering.Value;
            if ((source != TrackingStationGhostSource.Segment
                    && source != TrackingStationGhostSource.EndpointTail)
                || effUT < segment.startUT || effUT > segment.endUT)
            {
                overlapReseedDeclinedByPid[pid] = asked;
                ParsekLog.Verbose(Tag,
                    string.Format(ic,
                        "Overlap copy keeps its orbit rec=#{0} \"{1}\" cycle={2} pid={3} source={4} " +
                        "effUT={5:F1} segmentUT={6:F1}-{7:F1} (declined, not asked again in this segment)",
                        recIdx, rec.VesselName ?? "(null)", cycle, pid, source, effUT,
                        covering.Value.startUT, covering.Value.endUT));
                return false;
            }
            overlapReseedDeclinedByPid.Remove(pid);

            // The propagate record belongs to the replaced orbit (TryRepointOverlapInstance).
            ghostIconDrivePropagation.Remove(pid);
            ApplyOrbitToVessel(vessel, segment,
                string.Format(ic, "overlap instance rec=#{0} cycle={1} (source={2}, own-clock refresh)",
                    recIdx, cycle, source),
                shift, rec);

            // Per recording, not per pid: under warp the copies of a recording cross segments in turn.
            ParsekLog.VerboseRateLimited(Tag, "overlap-own-clock-refresh-" + recIdx.ToString(ic),
                string.Format(ic,
                    "Overlap copy re-seeded at its own clock rec=#{0} \"{1}\" cycle={2} pid={3} source={4} " +
                    "body={5} effUT={6:F1} segmentUT={7:F1}-{8:F1} loopShift={9:F1}",
                    recIdx, rec.VesselName ?? "(null)", cycle, pid, source, segment.bodyName ?? "(null)",
                    effUT, segment.startUT, segment.endUT, shift),
                1.0);
            return true;
        }

        /// <summary>
        /// May the marker of one overlap copy be drawn at the copy's own recorded place, off the
        /// shared trajectory line? A copy whose map vessel exists (<paramref name="instancePid"/>
        /// not 0; the caller asks only while that vessel's icon is hidden) has no other sign on the
        /// map, so yes. A copy with no map vessel is marked too (a climb has no orbit to give one),
        /// unless the vessel is missing on purpose: the player's playback tick is off, the recording
        /// is in <paramref name="suppressedIds"/>, the live vessel it stands for is loaded and
        /// docked to, or fast warp keeps one icon for the whole recording.
        /// </summary>
        internal static bool MayMarkOverlapCopyOffLine(
            Recording rec, int recIdx, uint instancePid, ICollection<string> suppressedIds,
            IReadOnlyList<Recording> committed, GhostPlaybackLogic.LoopUnitSet units,
            float? warpRateForTesting = null)
        {
            if (rec == null || IsMapPresenceHiddenByPlaybackToggle(rec))
                return false;
            if (instancePid != 0u)
                return true;
            if (suppressedIds != null && rec.RecordingId != null && suppressedIds.Contains(ShipRowId.Recorded(rec.RecordingId)))
                return false;
            if (RelativeAnchorResolver.WasLiveBoundThisOrLastFrame(rec.RecordingId)
                && GhostPlaybackLogic.RealVesselExistsForRecording(rec))
                return false;
            float warpRate = warpRateForTesting ?? ReadOverlapSweepWarpRate();
            return !(warpRate > WarpThresholds.GhostHide)
                || !TryGetOverlapScheduleThisFrame(rec, recIdx, committed, units, out OverlapScheduleOfFrame s)
                || !ShouldCollapseOverlapToSingleInstance(warpRate, lastOverlapSweepGameSeconds, s.CycleDuration);
        }

        /// <summary>
        /// Does the recording-wide drawn leg hide this ghost's own icon and orbit line? Always for a
        /// ghost that is the recording's one map vessel. The drawn-leg set is keyed by recording and
        /// holds the head's leg, so for an overlap copy it counts only while the copy itself is on a
        /// traced leg: a copy coasting on its own orbit keeps its icon and line.
        /// </summary>
        private static bool DrawnLegHidesGhost(uint pid)
        {
            return !IsOverlapInstanceVesselPid(pid)
                || Parsek.MapRender.ShadowRenderDriver.IsTracedPathOwnedThisFrame(
                    pid, MapRenderTrace.CurrentFrameCount());
        }
    }
}
