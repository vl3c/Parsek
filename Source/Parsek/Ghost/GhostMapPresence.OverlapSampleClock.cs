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
        /// boundary-overlap secondary included; <paramref name="sampleUT"/> is NaN when the copy's
        /// own instant cannot be resolved, which the sampler renders as nothing. A copy is never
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
            var committed = RecordingStore.CommittedRecordings;
            if (committed != null && recIdx >= 0 && recIdx < committed.Count)
                sampleUT = ResolveOverlapCycleSampleUT(
                    committed[recIdx], recIdx, cycle, boundaryOverlapSecondaryPids.Contains(pid),
                    liveUT, committed, units);
            return true;
        }

        /// <summary>
        /// The recorded UT launch cycle <paramref name="cycle"/> of a recording replays at
        /// <paramref name="liveUT"/>, from the schedule that created the copy: the overlap schedule
        /// for an overlap copy, the unit's borrow-window clock for the boundary-overlap secondary.
        /// NaN when that schedule no longer resolves, or no longer names this cycle.
        /// </summary>
        internal static double ResolveOverlapCycleSampleUT(
            Recording rec, int recIdx, long cycle, bool isBoundarySecondary, double liveUT,
            IReadOnlyList<Recording> committed, GhostPlaybackLogic.LoopUnitSet units)
        {
            if (rec == null)
                return double.NaN;

            if (isBoundarySecondary)
            {
                GhostPlaybackLogic.ResolveTrackingStationSampleFrame(
                    recIdx, rec.StartUT, rec.EndUT, liveUT, units,
                    out _, out bool hasSecondary, out double secondaryUT, out long secondaryCycle);
                return hasSecondary && secondaryCycle == cycle ? secondaryUT : double.NaN;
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
        /// Keep a live overlap copy on the segment covering its own instant. The copy is created on
        /// the segment it starts at and the per-index update passes never visit it, so without this
        /// its bounds stay those of the first segment and its line and arc go dark at the first
        /// orbit change. Re-seeds through <see cref="ApplyOrbitToVessel"/>, as the per-index update
        /// and the high-warp re-point do; a frame that changes nothing costs one bounds compare and
        /// a segment lookup. Returns true when it re-seeded.
        /// </summary>
        private static bool RefreshOverlapCopyOrbit(
            int recIdx, Recording rec, long cycle, double effUT, double shift,
            bool liveLaunchMatchedAnchorOfActiveMember)
        {
            if (!overlapInstanceVessels.TryGetValue((recIdx, cycle), out Vessel vessel)
                || vessel == null || vessel.orbitDriver == null)
                return false;

            uint pid = vessel.persistentId;
            bool hasShift = ghostOrbitEpochShift.TryGetValue(pid, out double storedShift);
            bool hasBounds = ghostOrbitBounds.TryGetValue(pid, out var bounds);
            if (!ShouldReseedOverlapCopy(
                    hasShift, storedShift, hasBounds, bounds.startUT, bounds.endUT, effUT, shift,
                    TrajectoryMath.FindOrbitSegmentForMapDisplay(
                        ResolveMapPresenceChainSegments(
                            rec, ResolveLiveChainTipSegments, out _, out _),
                        effUT)))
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
            if ((source != TrackingStationGhostSource.Segment
                    && source != TrackingStationGhostSource.EndpointTail)
                || effUT < segment.startUT || effUT > segment.endUT)
                return false;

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
