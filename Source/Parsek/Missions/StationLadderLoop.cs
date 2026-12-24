using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The station ladder as a looped mission flies it (owner ruling 2026-12-23, loops section of
    // docs/dev/route-and-loop-rules.md): the ship waits docked at the start station until the first
    // one lines up, and docked there until the next one does, or flies whole laps of the coast to
    // it. No circling, no changed laps on the way to the first, no launch with the start station off.
    internal static partial class StationLadder
    {
        /// <summary>The longest a loop stands still for its two stations: one year of the stock home
        /// body. A pair that can take longer is on almost equal orbits, and for those only the destination
        /// is timed (owner ruling 2026-12-23 19:15; the year is the planner's reading of it).</summary>
        internal const double LoopLongestWaitSeconds = BallisticExtrapolator.KerbinCalendarSecondsPerYear;

        internal const string LoopNeverLinesUp = "the stations never line up as recorded";
        internal const string LoopTwoLaterStations = "two-later-stations";

        /// <summary>
        /// The schedule of a loop from one station to another (and on from there) for a ladder
        /// constraint set. Null with <paramref name="reason"/> when the first two stations do not line
        /// up at least every <paramref name="longestWaitSeconds"/>, or on an unusable input: the caller
        /// then keeps the timing it has. That answer comes from the stations' laps and tolerances, not
        /// from where they stand, so it stays what it is from launch to launch. A launch whose later
        /// station no wait brings into place flies on to it as recorded.
        /// Pure apart from one Verbose line.
        /// </summary>
        internal static MissionRelaunchSchedule TryBuildLoopSchedule(
            IReadOnlyList<PhaseConstraint> constraints, double ut0, double floorUT, double minSpacingSeconds,
            string tag, out string reason, StationLadderStay stay = default,
            StationLadderCoast coastBack = null, IReadOnlyList<StationCommittedLaunch> committedLaunches = null, double buildUT = double.NaN,
            double longestWaitSeconds = LoopLongestWaitSeconds, IReadOnlyList<StationLegOn> further = null)
        {
            if (!TryBuildInput(constraints, ut0, tag, out StationLadderInput input, stay: stay, coastBack: coastBack, further: further))
            {
                reason = "not a pair of readable stations";
                return null;
            }
            StationLadderStrict destination = input.Strict[0];
            double longest = StationLineUp.LongestWaitSeconds(
                input.OriginPeriodSeconds, destination.PeriodSeconds, destination.HalfWidthSeconds);
            var ic = CultureInfo.InvariantCulture;
            if (!(longest <= longestWaitSeconds))
            {
                reason = LoopNeverLinesUp + " (longest wait " + longest.ToString("F0", ic) + "s)";
                return null;
            }
            input.LoopChain = true;
            input.LoopSearchSeconds = longestWaitSeconds;
            // No launch is refused for a later station (MeetsNext is a route's rule), and two of
            // them would have to line up at once.
            input.MeetsNext = false;
            if (System.Array.FindAll(input.Strict, x => x.LaterPlaces > 0).Length > 1)
            {
                input.StayReason = LoopTwoLaterStations;
                input.SearchesLater = false;
            }
            var schedule = new MissionRelaunchSchedule(
                input, floorUT, minSpacingSeconds, default, committedLaunches, buildUT);
            if (double.IsNaN(schedule.FirstLaunchUT))
            {
                reason = "no launch found";
                return null;
            }
            reason = null;
            if (!MissionPeriodicity.SuppressLogging)
                ParsekLog.Verbose("MissionPeriodicity",
                    $"station loop schedule: mission={input.Tag} origin={input.OriginPid.ToString(ic)} " +
                    $"T_S={input.OriginPeriodSeconds.ToString("F2", ic)}s dest={input.DestinationPid.ToString(ic)} " +
                    $"T_D={input.DestinationPeriodSeconds.ToString("F2", ic)}s tolD={destination.ToleranceSeconds.ToString("F2", ic)}s late={destination.LateLimitSeconds.ToString("F2", ic)}s " +
                    $"longestWait={longest.ToString("F0", ic)}s stay=[{(stay.IsSet ? stay + " " + (input.StayReason ?? "used") : "none")}] " + FormatFurtherLegs(input) +
                    $"floor={floorUT.ToString("F2", ic)} minSpacing={schedule.MinSpacingSeconds.ToString("F2", ic)}s " +
                    $"era={schedule.LoopEraSeconds.ToString("F0", ic)}s firstLaunch={schedule.FirstLaunchUT.ToString("F2", ic)} " +
                    $"kept={schedule.CommittedLaunchesKept.ToString(ic)}");
            return schedule;
        }
    }
}
