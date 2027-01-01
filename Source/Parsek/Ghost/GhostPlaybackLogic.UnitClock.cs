namespace Parsek
{
    // The span clock as a question about one loop unit. A scene, the routes and the diagnostics ask
    // these; the clock functions with one parameter per setting are the bodies underneath, for the unit
    // tests and for a unit's own parts.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The frame of <paramref name="unit"/>'s clock at <paramref name="ut"/>. The ONE place that reads
        /// the unit's settings into <see cref="ComputeSpanLoopFrame"/>: a reader that copied them itself and
        /// left one out ran a second clock (gated by <c>ArrivalTurnSourceWiringTests</c>). A new setting of
        /// the clock is added here and reaches every reader. Pure.
        /// </summary>
        internal static SpanLoopFrame ComputeUnitLoopFrame(in LoopUnit unit, double ut)
            => unit.Launches?.EndedLaunch >= 0
                ? new SpanLoopFrame(true, unit.SpanEndUT, unit.Launches.EndedLaunch, true, false, unit.SpanStartUT, 0)
                : WithSecondWait(unit, ut, ComputeUnitLoopFrameWithoutSecondWait(unit, ut));

        private static SpanLoopFrame ComputeUnitLoopFrameWithoutSecondWait(in LoopUnit unit, double ut)
        {
            if (ut == lastFrameUT && SameClock(unit, lastFrameUnit))
                return lastFrame;
            lastFrame = unit.PathClock != null ? unit.PathClock.FrameAt(ut) : ComputeSpanLoopFrame(
                ut, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                unit.RelaunchSchedule, unit.LoiterCuts,
                unit.ArrivalHoldSeconds, unit.ArrivalHoldAtUT, unit.ArrivalAlignPeriodSeconds,
                unit.LaunchBodyRotationPeriodSeconds, unit.LaunchHoldEngaged, unit.RecordedSoiExitUT,
                unit.ArrivalJointSecondaryPeriodSeconds, unit.ArrivalJointSecondaryToleranceSeconds,
                unit.ArrivalJointMaxWholeHoldPeriods, unit.ArrivalTurnSource, unit.MoonLaunch);
            lastFrameUnit = unit;
            lastFrameUT = ut;
            return lastFrame;
        }

        // The last answer: a scene asks for every member of a unit at the same instant, and a flight with
        // twenty ships has hundreds of members. Every input of the clock is compared, so it is never another's.
        private static LoopUnit lastFrameUnit;
        private static double lastFrameUT = double.NaN;
        private static SpanLoopFrame lastFrame;

        private static bool SameClock(in LoopUnit a, in LoopUnit b)
            => a.PhaseAnchorUT.Equals(b.PhaseAnchorUT) && a.SpanStartUT.Equals(b.SpanStartUT) && a.SpanEndUT.Equals(b.SpanEndUT)
                && a.CadenceSeconds.Equals(b.CadenceSeconds)
                && ReferenceEquals(a.RelaunchSchedule, b.RelaunchSchedule) && ReferenceEquals(a.LoiterCuts, b.LoiterCuts)
                && a.ArrivalHoldSeconds.Equals(b.ArrivalHoldSeconds) && a.ArrivalHoldAtUT.Equals(b.ArrivalHoldAtUT)
                && a.ArrivalAlignPeriodSeconds.Equals(b.ArrivalAlignPeriodSeconds)
                && a.LaunchBodyRotationPeriodSeconds.Equals(b.LaunchBodyRotationPeriodSeconds)
                && a.LaunchHoldEngaged == b.LaunchHoldEngaged && a.RecordedSoiExitUT.Equals(b.RecordedSoiExitUT)
                && a.ArrivalJointSecondaryPeriodSeconds.Equals(b.ArrivalJointSecondaryPeriodSeconds)
                && a.ArrivalJointSecondaryToleranceSeconds.Equals(b.ArrivalJointSecondaryToleranceSeconds)
                && a.ArrivalJointMaxWholeHoldPeriods == b.ArrivalJointMaxWholeHoldPeriods
                && ReferenceEquals(a.ArrivalTurnSource, b.ArrivalTurnSource) && ReferenceEquals(a.MoonLaunch, b.MoonLaunch)
                && ReferenceEquals(a.PathClock, b.PathClock);

        /// <summary>The recorded time <paramref name="unit"/> plays at <paramref name="ut"/> and the launch
        /// it belongs to, with <paramref name="isInInterCycleTail"/> for the wait between two launches.
        /// False (span start, launch 0) before the first launch. The launch in the air, never the next one
        /// leaving early (<see cref="DecideUnitSecondaryRenderAt"/>). Pure.</summary>
        internal static bool TryComputeUnitLoopUT(
            in LoopUnit unit, double ut, out double loopUT, out long cycle, out bool isInInterCycleTail)
        {
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, ut);
            loopUT = frame.LoopUT;
            cycle = frame.CycleIndex;
            isInInterCycleTail = frame.IsInInterCycleTail;
            return frame.Resolved;
        }

        internal static bool TryComputeUnitLoopUT(in LoopUnit unit, double ut, out double loopUT, out long cycle)
            => TryComputeUnitLoopUT(unit, ut, out loopUT, out cycle, out _);

        /// <summary>Whether a member of <paramref name="unit"/> with this window is drawn at
        /// <paramref name="ut"/> (<see cref="DecideMemberRender"/>), with the clock it was decided on.
        /// Pure.</summary>
        internal static UnitMemberRenderDecision DecideUnitMemberRenderAt(
            in LoopUnit unit, double ut, double memberStartUT, double memberEndUT,
            out double spanLoopUT, out long unitCycle, out bool isInInterCycleTail)
        {
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, ut);
            spanLoopUT = frame.LoopUT;
            unitCycle = frame.CycleIndex;
            isInInterCycleTail = frame.IsInInterCycleTail;
            return DecideMemberRender(frame, memberStartUT, memberEndUT);
        }

        /// <summary>
        /// Turns the answer of <see cref="DecideUnitMemberRenderAt"/> for a member between two recordings of its flight
        /// (<see cref="LoopUnit.IsHeldAtSeam"/>): it is drawn at its last sample. For the scenes seen from afar, where the ship
        /// moves less than a pixel in that time; the flight engine carries it on by its motion (<see cref="SeamCarry"/>). Pure.
        /// </summary>
        internal static void HoldAtSeam(
            in LoopUnit unit, int memberIndex, ref UnitMemberRenderDecision decision, ref double spanLoopUT)
        {
            if ((decision != UnitMemberRenderDecision.HiddenOutsideWindow && decision != UnitMemberRenderDecision.Render)
                || !unit.IsHeldAtSeam(memberIndex, spanLoopUT, out double heldUT))
                return;
            decision = UnitMemberRenderDecision.Render;
            spanLoopUT = heldUT;
        }

        /// <summary>The same for the next launch, when it has left early while this one still flies
        /// (<see cref="DecideMemberSecondaryRender"/>). Only a unit with a launch hold has one. Pure.</summary>
        internal static BoundaryOverlapSecondaryDecision DecideUnitSecondaryRenderAt(
            in LoopUnit unit, double ut, double memberStartUT, double memberEndUT,
            out double secondaryLoopUT, out long secondaryCycleIndex)
        {
            return DecideMemberSecondaryRender(
                ComputeUnitLoopFrame(unit, ut), unit.SpanStartUT, memberStartUT, memberEndUT,
                out secondaryLoopUT, out secondaryCycleIndex);
        }

        // Inter-cycle tail (the "wait" between cycles when cadence > span): render nothing. Under the
        // borrow-at-launch / repay-at-SOI-exit launch alignment there is NO pre-launch absence: the launch
        // is EARLIER (at L_N - delta_N) and the delta_N repay is a COAST hold at the SOI-exit boundary
        // (rendered in-window), so a resolved loopUT is always >= the span start and the ghost is never
        // absent on the pad.
        private static UnitMemberRenderDecision DecideMemberRender(
            in SpanLoopFrame frame, double memberStartUT, double memberEndUT)
        {
            if (!frame.Resolved)
                return UnitMemberRenderDecision.SpanClockUnresolved;
            if (frame.IsInInterCycleTail)
                return UnitMemberRenderDecision.HiddenInterCycleTail;
            return IsLoopUTInMemberWindow(frame.LoopUT, memberStartUT, memberEndUT)
                ? UnitMemberRenderDecision.Render
                : UnitMemberRenderDecision.HiddenOutsideWindow;
        }

        private static BoundaryOverlapSecondaryDecision DecideMemberSecondaryRender(
            in SpanLoopFrame frame, double spanStartUT, double memberStartUT, double memberEndUT,
            out double secondaryLoopUT, out long secondaryCycleIndex)
        {
            secondaryLoopUT = spanStartUT;
            secondaryCycleIndex = 0;
            if (!frame.Resolved || !frame.HasSecondary)
                return BoundaryOverlapSecondaryDecision.NoSecondary;

            secondaryLoopUT = frame.SecondaryLoopUT;
            secondaryCycleIndex = frame.SecondaryCycleIndex;
            return IsLoopUTInMemberWindow(secondaryLoopUT, memberStartUT, memberEndUT)
                ? BoundaryOverlapSecondaryDecision.Render
                : BoundaryOverlapSecondaryDecision.HiddenOutsideWindow;
        }
    }
}
