using System;
using System.Collections.Generic;

namespace Parsek
{
    // Loop falls: a loop-unit member (or ride-along debris) whose predicted tail outlasts the unit's
    // recorded span. The span clock, the cadences and the first-play floor read the recorded span
    // (LoopUnit.SpanEndUT); the member's window keeps its predicted tail, so the fall is drawn past
    // the span end and never changes the loop's timing (owner ruling 2026-11-24).
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The cycle index of the FIRST RUN's fall kept beside the loop copies: the ordinary ghost of
        /// a member still falling when its unit goes live. It replays on the real clock, never on a
        /// loop clock. Distinct from -1 (no cycle) and from the watch camera's -2 (explosion hold), so
        /// neither a fresh state nor a hold is read as one.
        /// </summary>
        internal const long FirstRunFallCycleIndex = -3;

        /// <summary>
        /// The cycle index of a ghost no loop path created (a first run's ordinary ghost):
        /// <see cref="GhostPlaybackState.loopCycleIndex"/>'s default. A scene host stamps it on the
        /// ghosts it draws on the real clock, so the loop's first-run handover tells them from cycle 0.
        /// </summary>
        internal const long OrdinaryGhostCycleIndex = -1;

        /// <summary>
        /// A unit whose cycles are not uniform: true when the slot's copy (of cycle
        /// <paramref name="slotCycle"/>) is read on the fall clock this frame, an older cycle's, or this
        /// cycle's in the wait between cycles. Before that the span clock draws it. Pure.
        /// </summary>
        internal static bool NonUniformSlotFalls(long slotCycle, long unitCycle, bool inWait)
        {
            return slotCycle < unitCycle || (inWait && slotCycle == unitCycle);
        }

        /// <summary>
        /// A unit whose cycles are not uniform: true when the slot's copy moves into the fall copies,
        /// where it plays its fall to its own end beside the next launch: an older cycle's fall, or this
        /// cycle's fall already past its end in the wait (<paramref name="decisionAfterFall"/> is the
        /// decision after <see cref="TryExtendRenderIntoFall"/>), which the copies expire with its ending.
        /// A ghost of no cycle never moves. Pure.
        /// </summary>
        internal static bool NonUniformSlotJoinsFallCopies(
            long slotCycle, long unitCycle, bool inWait, UnitMemberRenderDecision decisionAfterFall)
        {
            return slotCycle >= 0
                && (slotCycle < unitCycle
                    || (inWait && decisionAfterFall != UnitMemberRenderDecision.Render));
        }

        /// <summary>
        /// True when a member's drawn window outlasts its unit's timing span, which only a predicted
        /// tail can do (<see cref="LoopUnit.SpanEndUT"/> is the latest RECORDED member end). False on
        /// every unit with no such member, whose handling is then unchanged. Pure.
        /// </summary>
        internal static bool MemberHasLoopFall(in LoopUnit unit, double memberEndUT)
        {
            return unit.HasLoopFalls && memberEndUT > unit.SpanEndUT + LoopTiming.BoundaryEpsilon;
        }

        /// <summary>
        /// True when ride-along debris carries a predicted tail past its parent unit's timing span.
        /// Recorded debris data past the span end does not count: it keeps the span-clock cut. Pure.
        /// </summary>
        internal static bool DebrisHasLoopFall(in LoopUnit unit, IPlaybackTrajectory debris)
        {
            return unit.SpanEndUT > unit.SpanStartUT
                && HasPredictedDataPast(debris, unit.SpanEndUT + LoopTiming.BoundaryEpsilon);
        }

        /// <summary>
        /// True when the trajectory holds predicted data (a predicted orbit segment, or a predicted
        /// descent section) ending after <paramref name="ut"/>. Pure.
        /// </summary>
        internal static bool HasPredictedDataPast(IPlaybackTrajectory traj, double ut)
        {
            if (traj == null)
                return false;
            List<OrbitSegment> segments = traj.OrbitSegments;
            if (segments != null)
                for (int i = segments.Count - 1; i >= 0; i--)
                    if (segments[i].isPredicted && segments[i].endUT > ut)
                        return true;
            List<TrackSection> sections = traj.TrackSections;
            if (sections != null)
                for (int i = sections.Count - 1; i >= 0; i--)
                    if (sections[i].source == TrackSectionSource.Predicted && sections[i].endUT > ut)
                        return true;
            return false;
        }

        /// <summary>
        /// True when the unit's cycles are all the same length and shape: launches at
        /// <c>PhaseAnchorUT + n * cadence</c> and recorded time 1:1 inside the span. A zero-drift
        /// schedule, loiter cuts, an arrival hold, the launch alignment and the descent trigger each
        /// break one of the two. Pure.
        ///
        /// <para>Static cuts (<see cref="CarriesStaticCuts"/>) are refused too, although every
        /// launch leaves out the same time: the overlap schedule this admits plays a member 1:1
        /// from <c>memberStart - spanStart</c> after the launch, so a member after a cut would
        /// run late by the cut. The per-cycle fall path reads the cuts.</para>
        /// </summary>
        internal static bool UnitHasUniformCycles(in LoopUnit unit)
        {
            return unit.Launches.EvenlySpaced
                && (unit.LoiterCuts == null || unit.LoiterCuts.Count == 0)
                && !(unit.ArrivalHoldSeconds > 0.0)
                && !unit.HasDescentTrigger;
        }

        /// <summary>
        /// The launch-to-launch period the unit flies: the overlap cadence when the mission overlaps
        /// itself, else the span-clock cadence. Pure.
        /// </summary>
        internal static double UnitLaunchCadenceSeconds(in LoopUnit unit)
        {
            return Math.Max(
                UnitMemberOverlaps(unit) ? unit.OverlapCadenceSeconds : unit.CadenceSeconds,
                LoopTiming.MinCycleDuration);
        }

        /// <summary>
        /// True when a member of a unit that does NOT overlap itself is still drawn as overlapping
        /// copies, because its fall runs on past the span: one copy per launch, each to its own
        /// impact. Uniform units only (<see cref="UnitHasUniformCycles"/>). Pure.
        /// </summary>
        internal static bool MemberFallUsesOverlapSchedule(in LoopUnit unit, double memberEndUT)
        {
            return MemberHasLoopFall(unit, memberEndUT)
                && !UnitMemberOverlaps(unit)
                && UnitHasUniformCycles(unit);
        }

        /// <summary>
        /// The oldest cycle drawn while <paramref name="newestCycle"/> is the newest: at most
        /// <see cref="GhostPlayback.MaxOverlapGhostsPerRecording"/> copies of one recording. Older
        /// copies end quietly; a fall never raises the cadence. Pure.
        /// </summary>
        internal static long OldestDrawnFallCycle(long newestCycle)
        {
            return newestCycle - GhostPlayback.MaxOverlapGhostsPerRecording + 1;
        }

        /// <summary>
        /// The live UT at which cycle <paramref name="cycle"/> of the unit reaches the timing span's
        /// end (<see cref="LaunchTimings.EndUT"/>), the instant every fall past it starts. False when the
        /// cycle has no launch. Pure apart from the arrival hold's rate-limited diagnostics.
        /// </summary>
        internal static bool TryComputeCycleSpanEndLiveUT(in LoopUnit unit, long cycle, out double liveUT)
        {
            liveUT = unit.Launches.EndUT(cycle);
            return !double.IsNaN(liveUT) && !double.IsInfinity(liveUT);
        }

        /// <summary>
        /// Where cycle <paramref name="cycle"/>'s fall stands: the recorded UT past the span end that
        /// plays at <paramref name="currentUT"/> (1:1 from the instant that cycle reached the span
        /// end). False before that instant. Pure.
        /// </summary>
        internal static bool TryComputeFallLoopUT(
            in LoopUnit unit, long cycle, double currentUT, out double fallLoopUT)
        {
            fallLoopUT = double.NaN;
            if (!TryComputeCycleSpanEndLiveUT(unit, cycle, out double spanEndLiveUT)
                || currentUT < spanEndLiveUT)
                return false;
            fallLoopUT = unit.SpanEndUT + (currentUT - spanEndLiveUT);
            return true;
        }

        /// <summary>
        /// The single-copy reading of a fall (units whose cycles are not uniform, at the Space Center
        /// and in the flight engine; the Tracking Station; the map outside flight; a uniform unit's
        /// falls take <see cref="MemberFallUsesOverlapSchedule"/> instead in flight and at the Space
        /// Center): in the wait between cycles, a member still falling
        /// is rendered at its fall UT instead of hidden, until its own end. The next relaunch takes
        /// the clock back; a longer fall goes on as a copy of its own from there. Changes <paramref name="decision"/> only
        /// from <see cref="UnitMemberRenderDecision.HiddenInterCycleTail"/> to
        /// <see cref="UnitMemberRenderDecision.Render"/>. A descent-set member and the descent's
        /// transfer member are driven by the descent trigger and left alone. Pure.
        /// </summary>
        internal static bool TryExtendRenderIntoFall(
            in LoopUnit unit, int memberIndex, double currentUT,
            double memberStartUT, double memberEndUT, long unitCycle,
            ref UnitMemberRenderDecision decision, ref double spanLoopUT)
        {
            if (decision != UnitMemberRenderDecision.HiddenInterCycleTail
                || !MemberHasLoopFall(unit, memberEndUT)
                || IsDescentDrivenMember(unit, memberIndex)
                || (StaysAfterTheSpan(unit, memberIndex) && currentUT > unit.Launches.FlightEndUT(unitCycle))
                || !TryComputeFallLoopUT(unit, unitCycle, currentUT, out double fallLoopUT)
                || !IsLoopUTInMemberWindow(fallLoopUT, memberStartUT, memberEndUT))
                return false;
            spanLoopUT = fallLoopUT;
            decision = UnitMemberRenderDecision.Render;
            return true;
        }

        /// <summary>
        /// True for a ship that is drawn on past its last recording (<see cref="LoopTails"/>) and past its unit's own timing:
        /// it waits where it is for the other ships of the flight (<see cref="LaunchTimings.FlightEndUT"/>). It is one copy,
        /// gone when they have arrived, and never a fall that plays on beside the next launch. Pure.
        /// </summary>
        internal static bool StaysAfterTheSpan(in LoopUnit unit, int memberIndex)
            => unit.TryGetDrawnTail(memberIndex, out double untilUT, out string next) && next == null
                && MemberHasLoopFall(unit, untilUT);

        /// <summary>
        /// The single-copy reading's ending: true once cycle <paramref name="unitCycle"/>'s fall has
        /// played past the member's own end inside the wait, the moment the copy that
        /// <see cref="TryExtendRenderIntoFall"/> drew through the wait reaches its impact.
        /// <paramref name="overshootSeconds"/> is how far past the end the fall clock stands. False for
        /// a member with no fall, a descent-driven member, and before the cycle reached its span end.
        /// Pure.
        /// </summary>
        internal static bool HasSingleCopyFallEnded(
            in LoopUnit unit, int memberIndex, double currentUT, double memberEndUT, long unitCycle,
            out double overshootSeconds)
        {
            overshootSeconds = double.NaN;
            if (!MemberHasLoopFall(unit, memberEndUT)
                || StaysAfterTheSpan(unit, memberIndex)
                || IsDescentDrivenMember(unit, memberIndex)
                || !TryComputeFallLoopUT(unit, unitCycle, currentUT, out double fallLoopUT)
                || !(fallLoopUT > memberEndUT + LoopTiming.BoundaryEpsilon))
                return false;
            overshootSeconds = fallLoopUT - memberEndUT;
            return true;
        }

        /// <summary>How the single fall copy of a unit whose cycles are not uniform ends this frame.</summary>
        internal enum SingleFallCopyEnd
        {
            /// <summary>Its fall has not reached its end: nothing to do.</summary>
            NotEnded,
            /// <summary>Placed at its end and given its ending (end events, the explosion of a
            /// Destroyed ending).</summary>
            AtItsEnd,
            /// <summary>High warp hides the ghosts: it ends quietly.</summary>
            QuietlyAtWarp,
        }

        /// <summary>
        /// The ending of the single fall copy once <see cref="HasSingleCopyFallEnded"/> holds, decided on the
        /// warp signal alone (<see cref="ShouldSuppressGhosts"/>), the one the KSC overlap expiry and the
        /// flight engine's ended-copy drop at warp read. The ghost's active state is no input: the KSC
        /// distance cull and a frame with no pose deactivate it too, and a far copy at low warp still gets
        /// its ending (the explosion applies its own distance rule above the FX-suppress rate). A copy an
        /// earlier warp frame hid gets its ending once the warp is low again, as an overlap copy does. Pure.
        /// </summary>
        internal static SingleFallCopyEnd ClassifySingleFallCopyEnd(bool fallEnded, float warpRate)
        {
            if (!fallEnded)
                return SingleFallCopyEnd.NotEnded;
            return ShouldSuppressGhosts(warpRate) ? SingleFallCopyEnd.QuietlyAtWarp : SingleFallCopyEnd.AtItsEnd;
        }

        /// <summary>True for a member the descent trigger positions (its set, or the transfer member
        /// that carries the icon to it). Pure.</summary>
        internal static bool IsDescentDrivenMember(in LoopUnit unit, int memberIndex)
        {
            return unit.HasDescentTrigger
                && (unit.IsDescentMember(memberIndex) || memberIndex == unit.TransferMemberIndex);
        }

        /// <summary>
        /// How far into its window (seconds) cycle <paramref name="cycle"/>'s copy of one recording has
        /// played at <paramref name="currentUT"/>: from its launch on the uniform schedule every overlap
        /// loop uses, or, with <paramref name="fallUnit"/> (a unit whose cycles are not uniform), from
        /// the instant the cycle reached the span end; negative infinity before it. The first run's kept
        /// fall replays on the real clock. Pure.
        /// </summary>
        internal static double OverlapCopyPhaseSeconds(
            double currentUT, long cycle, double scheduleStartUT, double cycleDurationSeconds,
            double playbackStartUT, LoopUnit? fallUnit = null)
        {
            if (cycle == FirstRunFallCycleIndex)
                return currentUT - playbackStartUT;
            if (!fallUnit.HasValue)
                return currentUT - (scheduleStartUT + cycle * cycleDurationSeconds);
            return TryComputeFallLoopUT(fallUnit.Value, cycle, currentUT, out double fallLoopUT)
                ? fallLoopUT - playbackStartUT
                : double.NegativeInfinity;
        }

        /// <summary>What an older launch's copy does at one moment (<see cref="DecideOlderCopy"/>).</summary>
        internal enum OlderCopy
        {
            /// <summary>It is under way and has to be drawn.</summary>
            UnderWay,
            /// <summary>There is no such launch, or its fall has not begun.</summary>
            NotThere,
            /// <summary>It played to its end, and so did every launch before it.</summary>
            Over,
        }

        /// <summary>
        /// Whether the launch of an older cycle is still under way <paramref name="phaseSeconds"/> into its window
        /// (<see cref="OverlapCopyPhaseSeconds"/>). A copy that is, and has no ghost, gets one: high warp takes the
        /// older copies away, and a load, a time jump or a scene change starts with none. Pure.
        /// </summary>
        internal static OlderCopy DecideOlderCopy(double phaseSeconds, double durationSeconds)
        {
            if (phaseSeconds > durationSeconds)
                return OlderCopy.Over;
            return phaseSeconds >= 0.0 ? OlderCopy.UnderWay : OlderCopy.NotThere;
        }

        /// <summary>
        /// Whether launch <paramref name="cycle"/> of the loop unit that row <paramref name="index"/> flies in, or its
        /// parent row for debris that rides along, never left (<see cref="LaunchTimings.StayedHome"/>). False for a row in
        /// no unit. Pure.
        /// </summary>
        internal static bool LaunchStayedHome(
            LoopUnitSet units, int index, int parentIndex, long cycle, double currentUT)
        {
            if (units == null
                || !(units.TryGetUnitForMember(index, out LoopUnit unit)
                    || (parentIndex >= 0 && units.TryGetUnitForMember(parentIndex, out unit))))
                return false;
            return unit.At(currentUT).Launches?.StayedHome(cycle) == true;
        }

        /// <summary>
        /// True when cycle <paramref name="cycle"/>'s copy on the uniform schedule has played past its
        /// own end. A period longer than the window leaves a gap before the next launch in which the
        /// newest copy has ended. Pure.
        /// </summary>
        internal static bool HasOverlapCopyEnded(
            double currentUT, long cycle, double scheduleStartUT, double cycleDurationSeconds,
            double durationSeconds)
        {
            return cycle >= 0
                && currentUT - (scheduleStartUT + cycle * cycleDurationSeconds) > durationSeconds;
        }

        /// <summary>
        /// How far (seconds) a fall copy's clock may move under a rebuilt loop unit and still be the
        /// same copy: below the recorded sampling, far below any edit of a loop's period.
        /// </summary>
        internal const double FallClockShiftToleranceSeconds = 0.5;

        /// <summary>
        /// True when a fall copy belongs to a schedule its unit no longer flies, which an edit leaves
        /// behind (a raised or shortened period, a moved anchor, another relaunch schedule): its cycle is
        /// newer than the newest launch, or an overlap copy's cycle IS the newest (the slot draws that
        /// one), or its clock moved. A copy with no clock yet (the path never drove it) is stale when it
        /// would be read before its start or past its end. Such a copy ends quietly: read on the new
        /// schedule it would hang at its start for hours, or explode on the frame of the edit. The first
        /// run's fall and a ghost of no cycle are never stale. Pure.
        /// </summary>
        internal static bool IsStaleFallCopy(
            long cycle, long newestCycle, bool inSlot, double stampedOffsetUT, double offsetUT,
            double phaseSeconds, double durationSeconds)
        {
            if (cycle < 0)
                return false;
            if (cycle > newestCycle || (!inSlot && cycle == newestCycle))
                return true;
            if (double.IsInfinity(phaseSeconds))
                return !(inSlot && cycle == newestCycle);
            if (double.IsNaN(stampedOffsetUT))
                return phaseSeconds < 0.0 || phaseSeconds > durationSeconds;
            return FallClockMoved(stampedOffsetUT, offsetUT);
        }

        /// <summary>True when a stamped fall clock and the current one are not the same clock. Pure.</summary>
        internal static bool FallClockMoved(double stampedOffsetUT, double offsetUT)
        {
            return !double.IsNaN(stampedOffsetUT)
                && !(Math.Abs(stampedOffsetUT - offsetUT) <= FallClockShiftToleranceSeconds);
        }

        /// <summary>
        /// How close to its window end predicted data must reach to be what ends it: an explicit end
        /// stamped with the prediction may sit a sample step past the last predicted segment.
        /// </summary>
        internal const double PredictedEndReachSeconds = 1.0;

        /// <summary>
        /// True when the window ends in predicted data (a fall, a chute descent): a predicted orbit
        /// segment or predicted section covers its end. Every copy ends at its own end; this says whether
        /// the log calls it a fall. Pure.
        /// </summary>
        internal static bool EndsInPredictedTail(IPlaybackTrajectory traj, double windowEndUT)
        {
            if (traj == null)
                return false;
            double reachUT = windowEndUT - PredictedEndReachSeconds;
            List<OrbitSegment> segments = traj.OrbitSegments;
            if (segments != null)
                for (int i = segments.Count - 1; i >= 0; i--)
                    if (segments[i].isPredicted && segments[i].endUT >= reachUT
                        && segments[i].startUT < windowEndUT)
                        return true;
            List<TrackSection> sections = traj.TrackSections;
            if (sections != null)
                for (int i = sections.Count - 1; i >= 0; i--)
                    if (sections[i].source == TrackSectionSource.Predicted && sections[i].endUT >= reachUT
                        && sections[i].startUT < windowEndUT)
                        return true;
            return false;
        }

        /// <summary>
        /// True when the copy cap retires cycle <paramref name="cycle"/>: older than
        /// <paramref name="oldestDrawnCycle"/> (long.MinValue = no cap). The first run's fall precedes
        /// cycle 0, so it is the oldest copy of all. Pure.
        /// </summary>
        internal static bool IsFallCopyPastCap(long cycle, long oldestDrawnCycle)
        {
            return (cycle == FirstRunFallCycleIndex ? -1 : cycle) < oldestDrawnCycle;
        }
    }
}
