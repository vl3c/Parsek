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
            internal EarlierLoopRun(in LoopUnit unit, double untilUT, double launchesFromUT, bool keepsItsShips = false)
            {
                KeepsItsShips = keepsItsShips;
                Unit = unit;
                UntilUT = untilUT;
                LaunchesFromUT = launchesFromUT;
            }

            /// <summary>The same members on the clock the run was started with. Where the ships of that run part
            /// (<see cref="LoopUnit.Parted"/>) it is the first of them, and each flies its own recordings, which may be other ones than
            /// those of the ship it is on today's timing (<see cref="LoopUnitSet.TimedAt"/>).</summary>
            internal LoopUnit Unit { get; }

            /// <summary>The live UT that run ends, or the UT the new timing counts from when no run was under
            /// way: before it <see cref="Unit"/> is the clock, from it on the unit carrying this is.</summary>
            internal double UntilUT { get; }

            /// <summary>No launch of the new timing stands before this UT: at or after
            /// <see cref="UntilUT"/>, and far enough from the last earlier launch that one window never
            /// flies twice.</summary>
            internal double LaunchesFromUT { get; }

            /// <summary>The unit after this run flies the same launches on, by the same numbers, and draws each ship
            /// where this one does (<see cref="LoopUnit.BeginningLater"/>): no ghost is another run's then.</summary>
            internal bool KeepsItsShips { get; }

            /// <summary>The recorded flight's unit as 1.0.6 had it, for a run finished because the rules of 1.0.7 began: the
            /// further ships of that flight (<c>MissionLoopUnitBuilder.Ships</c>) are read off it, each with a run of its own
            /// to finish. Null on every other run, and on those of the ships that part from the recorded flight's.</summary>
            internal LoopUnit? LoopOf106 { get; private set; }

            internal EarlierLoopRun OfLoopOf106(in LoopUnit loop)
                => new EarlierLoopRun(Unit, UntilUT, LaunchesFromUT, KeepsItsShips) { LoopOf106 = loop };

            /// <summary><see cref="LoopUnit.WithRowsMoved"/>.</summary>
            internal EarlierLoopRun WithRowsMoved(int by)
                => new EarlierLoopRun(Unit.WithRowsMoved(by), UntilUT, LaunchesFromUT, KeepsItsShips);

            /// <summary>The run with the ships of its flight among those it has as recorded, wherever the real ones are now
            /// (<see cref="LoopUnit.StationsAsRecorded"/>).</summary>
            internal EarlierLoopRun WithPidsOf(OwnShips ownShips)
                => new EarlierLoopRun(Unit.WithPidsOf(ownShips), UntilUT, LaunchesFromUT, KeepsItsShips) { LoopOf106 = LoopOf106 };

            /// <summary>The run as one of today's ships has it: <see cref="LoopUnit.WithRowsOf"/>, and of a run whose ships part the
            /// one that flew <paramref name="ownerIndex"/>.</summary>
            internal EarlierLoopRun WithRowsOf(int ownerIndex, int[] memberIndices, int flightOwnerIndex)
            {
                LoopUnit flown = Unit;
                if (Unit.Parted.Count > 0)
                {
                    if (ownerIndex == flightOwnerIndex)
                        return this;
                    foreach (LoopUnit ship in Unit.Parted)
                        if (System.Array.IndexOf(ship.MemberIndices, ownerIndex) >= 0)
                            flown = ship;
                }
                // The recorded flight's ship: the further ones are read off its run.
                return new EarlierLoopRun(flown.WithRowsOf(ownerIndex, memberIndices, flightOwnerIndex), UntilUT, LaunchesFromUT, KeepsItsShips)
                    { LoopOf106 = ownerIndex == flightOwnerIndex ? LoopOf106 : null };
            }
        }

        /// <summary>
        /// The live UT the unit's next launch leaves at (<see cref="LaunchTimings.NextLaunchUT"/>). While an
        /// earlier run is being finished (<see cref="LoopUnit.EarlierRun"/>) its unit's launches count until it
        /// ends. Pure.
        /// </summary>
        internal static double NextLoopLaunchUT(in LoopUnit unit, double nowUT)
        {
            if (unit.EarlierRun != null && nowUT < unit.EarlierRun.UntilUT)
            {
                double earlier = NextLoopLaunchUT(unit.EarlierRun.Unit, nowUT);
                return earlier < unit.EarlierRun.UntilUT
                    ? earlier : NextLoopLaunchUT(unit, unit.EarlierRun.UntilUT);
            }
            return unit.Launches.NextLaunchUT(nowUT);
        }

        /// <summary>
        /// When a ship that left at recorded time <paramref name="recordedUT"/> left in the run that is drawn: launch
        /// <paramref name="cycle"/> of the unit, or with none the one in the air at <paramref name="nowUT"/>, an
        /// earlier run being finished included. The laps and docked time cut before it are left out, and the waits
        /// before it count where the launches know them. NaN before the first launch. Pure.
        /// </summary>
        internal static double LiveUTOfARecordedLaunch(in LoopUnit unit, long? cycle, double nowUT, double recordedUT)
        {
            if (unit.EarlierRun != null && nowUT < unit.EarlierRun.UntilUT)
                return LiveUTOfARecordedLaunch(unit.EarlierRun.Unit, cycle, nowUT, recordedUT);
            long launch;
            if (cycle.HasValue)
                launch = cycle.Value;
            else if (!unit.Launches.TryGetActive(nowUT, out launch))
                return double.NaN;
            bool overlaps = UnitMemberOverlaps(unit);
            if (!overlaps && recordedUT > unit.SpanStartUT && unit.Launches.TryGetEventUT(launch, recordedUT, out double eventUT))
                return eventUT;
            double launchUT = overlaps ? unit.PhaseAnchorUT + launch * unit.OverlapCadenceSeconds : unit.Launches.LaunchUT(launch);
            return launchUT + CompressSpanUT(recordedUT, unit.LoiterCuts) - unit.SpanStartUT;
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
                if (earlier == null || earlier.KeepsItsShips)
                    continue;
                // A recording may have been another ship's in that run (LoopUnit.Parted), all of which were on one clock.
                foreach (int member in kv.Value.MemberIndices)
                    if (previous.TryGetUnitForMember(member, out LoopUnit was)
                        && (was.EarlierRun == null || was.EarlierRun.UntilUT < earlier.UntilUT)
                        && was.PhaseAnchorUT == earlier.Unit.PhaseAnchorUT && was.CadenceSeconds == earlier.Unit.CadenceSeconds)
                        handedOver.Add(member);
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
        /// but never past the next launch once the ship itself has arrived. Where ships part (<see cref="LoopUnit.Parted"/>) it is over
        /// when the last of them is there. <paramref name="lastLaunchUT"/>
        /// is also given in the pause after a run; NaN before the first. False when nothing is in the air,
        /// and for a mission that overlaps itself: it has no one run to finish
        /// (<c>MissionLoopUnitBuilder.TryFinishSeveralRuns</c>). Pure apart from the resolver's cache.
        /// </summary>
        internal static bool TryGetRunUnderWay(
            in LoopUnit unit, double ut, out double lastLaunchUT, out double endUT)
            => TryGetRunUnderWay(unit, ut, out lastLaunchUT, out endUT, out _);

        /// <summary>The same, with the recorded UT the run is at.</summary>
        internal static bool TryGetRunUnderWay(
            in LoopUnit unit, double ut, out double lastLaunchUT, out double endUT, out double recordedUT)
        {
            lastLaunchUT = double.NaN;
            endUT = double.NaN;
            recordedUT = double.NaN;
            if (double.IsNaN(ut) || double.IsInfinity(ut) || OverlapsItself(unit))
                return false;
            using (ParsekLog.SuppressScope())
            {
                SpanLoopFrame now = ComputeUnitLoopFrame(unit, ut);
                if (!now.Resolved)
                    return false;
                long cycle = now.CycleIndex;
                recordedUT = now.LoopUT;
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
                    overUT = Math.Min(
                        overUT + (unit.RenderSpanEndUT - unit.SpanEndUT), Math.Max(overUT, unit.Launches.FlightEndUT(cycle)));
                // Another ship of the flight may be on its way for long after this one is there, or part from it only then.
                double lastThereUT = unit.Parted.Count > 0 ? unit.Launches.FlightEndUT(cycle) : double.NegativeInfinity;
                if (lastThereUT > overUT && !double.IsInfinity(lastThereUT))
                    overUT = lastThereUT;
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
            if (unit.Launches.IsListed)
                return unit.Launches.TryGetActive(ut, out long launch) ? unit.Launches.LaunchUT(launch) : double.NaN;
            return unit.LaunchUTForCycle(cycle);
        }

        // The first live UT the clock is past the run of this cycle: in the pause after it, or in the next
        // one. Doubles a step until past, then bisects to 1 ms; false when no end lies within reach.
        private static bool TryFindClockEnd(in LoopUnit unit, double ut, long cycle, out double endUT)
        {
            double step = Math.Max(1.0, PlayedSpanSeconds(unit));
            double lo = ut, hi = ut + step;
            for (int i = 0; !IsPastRun(ComputeUnitLoopFrame(unit, hi), cycle); i++)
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
                if (IsPastRun(ComputeUnitLoopFrame(unit, mid), cycle))
                    hi = mid;
                else
                    lo = mid;
            }
            endUT = hi;
            return true;
        }

        private static bool IsPastRun(in SpanLoopFrame frame, long cycle)
            => frame.Resolved && (frame.CycleIndex > cycle || frame.IsInInterCycleTail);
    }
}
