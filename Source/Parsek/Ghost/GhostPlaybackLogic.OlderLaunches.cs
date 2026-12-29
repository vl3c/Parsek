using System;
using System.Collections.Generic;

namespace Parsek
{
    // The older launches of a falling member of a unit whose cycles are not uniform, as the map draws them: which
    // are under way, where each one is, and which launch a drawn moment belongs to. The rules are the flight
    // engine's (GhostPlaybackEngine.UpdateNonUniformFall, AddMissingOlderCopies). The newest launch is never among
    // them: it is the recording's one span clock head.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// True when the launches before the newest one are drawn beside it on the map: the member falls past the
        /// unit's span on a unit whose cycles are not uniform (a uniform or self-overlapping unit has one map ghost
        /// per launch on its own schedule). Never for a member the descent trigger places, on a unit whose launch is
        /// held (its second ghost is the next launch, not an older one), or for a ship that waits for the others of
        /// its flight (<see cref="StaysAfterTheSpan"/>): the engine draws one copy of those. Pure.
        /// </summary>
        internal static bool DrawsOlderLaunches(in LoopUnit unit, int memberIndex, double memberEndUT)
        {
            return MemberHasLoopFall(unit, memberEndUT)
                && !UnitMemberOverlaps(unit)
                && !UnitHasUniformCycles(unit)
                && !unit.LaunchHoldEngaged
                && !IsDescentDrivenMember(unit, memberIndex)
                && !StaysAfterTheSpan(unit, memberIndex);
        }

        /// <summary>
        /// Every launch before the newest one that is under way at <paramref name="currentUT"/>, newest first, with
        /// the recorded moment it is at. At most <see cref="GhostPlayback.MaxOverlapGhostsPerRecording"/> launches are
        /// drawn, the newest included. A launch that stayed home (<see cref="LaunchStayedHome"/>) has no ship.
        /// Returns the newest launch, or -1 when none has left. Pure.
        /// </summary>
        internal static long CollectOlderLaunches(
            LoopUnitSet units, in LoopUnit unit, int memberIndex, double memberStartUT, double memberEndUT,
            double currentUT, List<(long cycle, double headUT)> outBuffer)
        {
            outBuffer.Clear();
            if (!DrawsOlderLaunches(unit, memberIndex, memberEndUT)
                || !TryComputeUnitLoopUT(unit, currentUT, out _, out long newest))
                return -1;
            for (long cycle = newest - 1; cycle >= Math.Max(0L, OldestDrawnFallCycle(newest)); cycle--)
            {
                double phase = OverlapCopyPhaseSeconds(currentUT, cycle, double.NaN, 0.0, memberStartUT, unit);
                OlderCopy older = DecideOlderCopy(phase, memberEndUT - memberStartUT);
                if (older == OlderCopy.Over)
                    break;
                if (older == OlderCopy.UnderWay && !LaunchStayedHome(units, memberIndex, -1, cycle, currentUT))
                    outBuffer.Add((cycle, memberStartUT + phase));
            }
            return newest;
        }

        /// <summary>
        /// What the map has to change to show exactly the launches in <paramref name="underWay"/>: those with no map
        /// ghost yet, in their order (newest first), and the ghosts of launches no longer among them. Pure.
        /// </summary>
        internal static void DecideOlderLaunchChanges(
            ICollection<long> existing, IReadOnlyList<(long cycle, double headUT)> underWay,
            out List<(long cycle, double headUT)> missing, out List<long> over)
        {
            missing = new List<(long cycle, double headUT)>();
            over = new List<long>(existing);
            for (int i = 0; i < underWay.Count; i++)
                if (!over.Remove(underWay[i].cycle))
                    missing.Add(underWay[i]);
        }

        /// <summary>How far a drawn moment may stand from a launch's clock and still be that launch's: a map ghost keeps
        /// its loop shift until it is off by <see cref="GhostMapPresence.OverlapShiftRefreshToleranceSeconds"/>.</summary>
        private const double LaunchOfHeadToleranceSeconds = 1.5;

        // Just inside the launch's own time: from its span end on, the next launch may be the one in the air.
        private const double BeforeSpanEndSeconds = 1e-3;

        /// <summary>
        /// The older launch that is at recorded moment <paramref name="headUT"/> at <paramref name="liveUT"/>. False when
        /// the newest launch is there, or none, and on every unit and member that draws no older launch. Pure.
        /// </summary>
        internal static bool TryFindOlderLaunchAt(
            in LoopUnit unit, int memberIndex, double liveUT, double headUT, out long cycle)
        {
            cycle = -1;
            // The head stands for the member's end here: past the span it is on a fall.
            if (!DrawsOlderLaunches(unit, memberIndex, headUT)
                || !TryComputeUnitLoopUT(unit, liveUT, out _, out long newest))
                return false;
            for (long c = newest; c >= Math.Max(0L, OldestDrawnFallCycle(newest)); c--)
            {
                if (!TryComputeFallLoopUT(unit, c, liveUT, out double fallUT)
                    || fallUT < headUT - LaunchOfHeadToleranceSeconds)
                    continue;
                if (fallUT > headUT + LaunchOfHeadToleranceSeconds)
                    return false;
                cycle = c;
                return c != newest;
            }
            return false;
        }

        /// <summary>
        /// Moves a pair of clocks that stands on an older launch's fall back to the end of that launch's own span,
        /// where it is the launch in the air. The readers that take the launch from the live time (the planet's turn,
        /// the waits, the cuts) then answer for the launch that is drawn, not for the one that has left since: both
        /// clocks move together and nothing of the flight is retimed past its span, so the answer is the same all
        /// through the fall. Leaves every other pair as it is. Pure.
        /// </summary>
        internal static void AskTheLaunchDrawn(
            in LoopUnit unit, int memberIndex, ref double liveUT, ref double headUT)
        {
            if (!TryFindOlderLaunchAt(unit, memberIndex, liveUT, headUT, out long cycle)
                || !TryComputeCycleSpanEndLiveUT(unit, cycle, out double spanEndLiveUT))
                return;
            liveUT = spanEndLiveUT - BeforeSpanEndSeconds;
            headUT = unit.SpanEndUT - BeforeSpanEndSeconds;
        }

        /// <summary><see cref="AskTheLaunchDrawn"/>'s live time for the unit that times row <paramref name="index"/>;
        /// <paramref name="liveUT"/> itself for a row in no unit. Pure.</summary>
        internal static double LiveUTOfTheLaunchDrawn(int index, LoopUnitSet units, double liveUT, double headUT)
        {
            if (units != null && units.TryGetUnitForMember(index, out LoopUnit unit))
                AskTheLaunchDrawn(unit, index, ref liveUT, ref headUT);
            return liveUT;
        }

        /// <summary>
        /// The body-fixed shift (seconds) of the map marker of one launch at its own head: an older launch's own
        /// (<see cref="ComputeUnitMemberBodyFixedShiftSeconds"/>, as its map orbit is turned), else
        /// <see cref="ResolveCopyMarkerShiftSeconds(int, double, LoopUnitSet)"/>. Pure.
        /// </summary>
        internal static double ResolveCopyMarkerShiftSeconds(
            int index, double headUT, LoopUnitSet units, double liveUT)
        {
            return units != null && units.TryGetUnitForMember(index, out LoopUnit unit)
                && TryFindOlderLaunchAt(unit, index, liveUT, headUT, out _)
                ? ComputeUnitMemberBodyFixedShiftSeconds(index, liveUT, headUT, units)
                : ResolveCopyMarkerShiftSeconds(index, headUT, units);
        }
    }
}
