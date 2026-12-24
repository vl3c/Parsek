using System;
using System.Collections.Generic;

namespace Parsek
{
    // A loop or route that was already running when its timing rules changed (owner ruling 2026-12-23):
    // the run under way is finished on the timing it was started with, and every later launch is timed by
    // the rules of today. One unit carries both; every reader asks which one flies at an instant.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The run a <see cref="LoopUnit"/> finishes before its own first launch
        /// (<see cref="LoopUnit.EarlierRun"/>, decided by <c>MissionLoopUnitBuilder.HandOver</c>).
        /// Runtime-only, never persisted.
        /// </summary>
        internal sealed class EarlierLoopRun
        {
            internal EarlierLoopRun(in LoopUnit unit, double untilUT, double launchesFromUT)
            {
                Unit = unit;
                UntilUT = untilUT;
                LaunchesFromUT = launchesFromUT;
            }

            /// <summary>The same members on the clock the run was started with.</summary>
            internal LoopUnit Unit { get; }

            /// <summary>The live UT that run ends, or the UT the new timing counts from when no run was under
            /// way: before it <see cref="Unit"/> is the clock, from it on the unit carrying this is.</summary>
            internal double UntilUT { get; }

            /// <summary>No launch of the new timing stands before this UT: at or after
            /// <see cref="UntilUT"/>, and far enough from the last earlier launch that one window never
            /// flies twice.</summary>
            internal double LaunchesFromUT { get; }
        }

        /// <summary>
        /// The live UT the unit's next launch leaves at, strictly the launch the clock draws: a scheduled
        /// unit's next launch, a moon launch's next window, or the uniform clock's next instance with the
        /// time it leaves early taken off. The interval is the overlap cadence where the mission overlaps
        /// itself, else the span clock's. While an earlier run is being finished
        /// (<see cref="LoopUnit.EarlierRun"/>) its unit's launches count until it ends. NaN when the unit has
        /// none; a degenerate interval names the anchor. Pure.
        /// </summary>
        internal static double NextLoopLaunchUT(in LoopUnit unit, double nowUT)
        {
            if (unit.EarlierRun != null && nowUT < unit.EarlierRun.UntilUT)
            {
                double earlier = NextLoopLaunchUT(unit.EarlierRun.Unit, nowUT);
                return earlier < unit.EarlierRun.UntilUT
                    ? earlier : NextLoopLaunchUT(unit, unit.EarlierRun.UntilUT);
            }
            // A scheduled unit relaunches at non-uniform UTs; NaN when its schedule names no launch.
            if (unit.RelaunchSchedule != null)
                return unit.RelaunchSchedule.NextLaunchAfter(nowUT);

            double anchor = unit.PhaseAnchorUT;
            if (double.IsNaN(anchor) || double.IsInfinity(anchor))
                return double.NaN;

            // A flight that starts at a moon launches at its own offsets, not on the even step.
            if (unit.MoonLaunch != null)
                return unit.MoonLaunch.NextLaunchUT(anchor, nowUT);

            double interval = OverlapsItself(unit) ? unit.OverlapCadenceSeconds : unit.CadenceSeconds;
            if (double.IsNaN(interval) || double.IsInfinity(interval) || interval <= 0.0)
                return anchor;

            // Clamped at 0 so a loop still waiting for its first window names the anchor.
            double n = Math.Max(0.0, Math.Ceiling((nowUT - anchor) / interval - 1e-9));
            double next = anchor + n * interval;
            if (next < nowUT - 1e-6)
                next += interval;

            // The launch hold leaves the pad early by each window's own advance; once that launch has
            // passed, the next window's is the next one. The countdown and the warp both aim at it; the
            // warp's own lead is added at the warp site, not here.
            if (unit.LaunchHoldEngaged)
            {
                long win = (long)Math.Round((next - anchor) / interval);
                next -= ComputeLoopInstanceLaunchAdvanceSeconds(unit, win, interval);
                if (next < nowUT - 1e-6)
                    next = anchor + (win + 1) * interval
                        - ComputeLoopInstanceLaunchAdvanceSeconds(unit, win + 1, interval);
            }
            return next;
        }

        /// <summary>
        /// The members whose clock went from an earlier run (<see cref="LoopUnit.EarlierRun"/>) straight to
        /// their unit's own between two pushed sets, with no frame in the pause between them: a clock jump
        /// from one run into the other. Both clocks count their runs from 0, so the cycle number alone does
        /// not tell a ghost that its run is another one. Pure.
        /// </summary>
        internal static List<int> MembersHandedOver(LoopUnitSet previous, LoopUnitSet current)
        {
            var handedOver = new List<int>();
            if (previous == null || current == null || ReferenceEquals(previous, current))
                return handedOver;
            foreach (KeyValuePair<int, LoopUnit> kv in current.UnitsByOwner)
            {
                EarlierLoopRun earlier = kv.Value.EarlierRun;
                if (earlier != null && previous.UnitsByOwner.TryGetValue(kv.Key, out LoopUnit was)
                    && was.EarlierRun == null
                    && was.PhaseAnchorUT == earlier.Unit.PhaseAnchorUT && was.CadenceSeconds == earlier.Unit.CadenceSeconds)
                    handedOver.AddRange(kv.Value.MemberIndices);
            }
            return handedOver;
        }

        /// <summary>The cycle stamped on the ghost of a member that <see cref="MembersHandedOver"/> names:
        /// none a unit counts, so the next draw rebuilds it as at any other cycle change.</summary>
        internal const long HandedOverCycleIndex = long.MaxValue;

        /// <summary>True when the mission is drawn overlapping itself: launches come faster than one played
        /// run lasts. Pure.</summary>
        internal static bool OverlapsItself(in LoopUnit unit)
            => unit.OverlapCadenceSeconds < PlayedSpanSeconds(unit);

        /// <summary>
        /// The run of <paramref name="unit"/> in the air at <paramref name="ut"/>: its launch and the live UT
        /// it is over, which is where its span clock goes to the pause between runs (or to the next run),
        /// its landing clip has played out where that is timed on its own, and its falling pieces are down,
        /// but never past the next launch once the ship itself has arrived. <paramref name="lastLaunchUT"/>
        /// is also given in the pause after a run; NaN before the first. False when nothing is in the air,
        /// and for a mission that overlaps itself: it has no one run to finish. Pure apart from the
        /// resolver's cache.
        /// </summary>
        internal static bool TryGetRunUnderWay(
            in LoopUnit unit, double ut, out double lastLaunchUT, out double endUT)
        {
            lastLaunchUT = double.NaN;
            endUT = double.NaN;
            if (double.IsNaN(ut) || double.IsInfinity(ut) || OverlapsItself(unit))
                return false;
            using (ParsekLog.SuppressScope())
            {
                SpanLoopFrame now = FrameAt(unit, ut);
                if (!now.Resolved)
                    return false;
                long cycle = now.CycleIndex;
                lastLaunchUT = RunLaunchUT(unit, ut, cycle);
                double overUT = ut;
                bool clockRuns = !now.IsInInterCycleTail;
                if (clockRuns && !TryFindClockEnd(unit, ut, cycle, out overUT))
                    return false;

                if (unit.HasDescentTrigger)
                {
                    Parsek.Reaim.DescentTrigger.ComputeDescentTiming(
                        cycle, unit.PhaseAnchorForCycle(cycle), unit.CadenceSeconds, unit.SpanStartUT,
                        unit.RecordedDeorbitUT, unit.DestinationBodyRotationPeriodSeconds,
                        ResolveDescentCaptureShiftSeconds(unit, cycle), unit.LoiterCuts,
                        out _, out _, out double triggerUT, ResolveDescentSiteAlignOffsetSeconds(unit, cycle));
                    double landedUT = triggerUT + (unit.DescentEndUT - unit.RecordedDeorbitUT);
                    if (landedUT > overUT)
                        overUT = landedUT;
                }
                double arrivedUT = overUT;
                if (clockRuns)
                    overUT += unit.RenderSpanEndUT - unit.SpanEndUT;
                double nextUT = NextLoopLaunchUT(unit, arrivedUT);
                if (overUT > nextUT)
                    overUT = Math.Max(arrivedUT, nextUT);
                if (!(overUT > ut))
                    return false;
                endUT = overUT;
                return true;
            }
        }

        private static double RunLaunchUT(in LoopUnit unit, double ut, long cycle)
        {
            if (unit.RelaunchSchedule != null)
                return unit.RelaunchSchedule.TryResolveActiveLaunch(ut, out double launchUT, out _)
                    ? launchUT : double.NaN;
            return unit.LaunchUTForCycle(cycle);
        }

        // The first live UT the clock is past the run of this cycle: in the pause after it, or in the next
        // one. Doubles a step until past, then bisects to 1 ms; false when no end lies within reach.
        private static bool TryFindClockEnd(in LoopUnit unit, double ut, long cycle, out double endUT)
        {
            double step = Math.Max(1.0, PlayedSpanSeconds(unit));
            double lo = ut, hi = ut + step;
            for (int i = 0; !IsPastRun(FrameAt(unit, hi), cycle); i++)
            {
                if (i >= 32)
                {
                    endUT = double.NaN;
                    return false;
                }
                lo = hi;
                step *= 2.0;
                hi = ut + step;
            }
            while (hi - lo > 1e-3)
            {
                double mid = lo + (hi - lo) * 0.5;
                if (mid <= lo || mid >= hi)
                    break;
                if (IsPastRun(FrameAt(unit, mid), cycle))
                    hi = mid;
                else
                    lo = mid;
            }
            endUT = hi;
            return true;
        }

        private static bool IsPastRun(in SpanLoopFrame frame, long cycle)
            => frame.Resolved && (frame.CycleIndex > cycle || frame.IsInInterCycleTail);

        private static SpanLoopFrame FrameAt(in LoopUnit unit, double ut)
            => ComputeSpanLoopFrame(
                ut, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                unit.RelaunchSchedule, unit.LoiterCuts,
                unit.ArrivalHoldSeconds, unit.ArrivalHoldAtUT, unit.ArrivalAlignPeriodSeconds,
                unit.LaunchBodyRotationPeriodSeconds, unit.LaunchHoldEngaged, unit.RecordedSoiExitUT,
                unit.ArrivalJointSecondaryPeriodSeconds, unit.ArrivalJointSecondaryToleranceSeconds,
                unit.ArrivalJointMaxWholeHoldPeriods, unit.ArrivalTurnSource, unit.MoonLaunch);
    }
}
