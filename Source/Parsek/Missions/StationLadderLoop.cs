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
        /// <summary>The longest a loop stands still for its two stations: 20 years of the stock home
        /// body. A pair that can take longer flies the closest launch of those years, with the start
        /// station in place (owner ruling 2026-12-24 11:15).</summary>
        internal const double LoopLongestWaitSeconds = 20.0 * BallisticExtrapolator.KerbinCalendarSecondsPerYear;

        /// <summary>How far one search of a turned ground launch goes: a pass that fits comes within days, and
        /// each step of it is tried on its own.</summary>
        private const double LoopOverheadSearchSeconds = BallisticExtrapolator.KerbinCalendarSecondsPerYear;

        internal const string LoopTwoLaterStations = "two-later-stations";

        /// <summary>
        /// The schedule of a loop from one station to another (and on from there) for a ladder
        /// constraint set. Null with <paramref name="reason"/> on an unusable input: the caller then
        /// keeps the timing it has. Where the first two stations do not line up at least every
        /// <see cref="LoopLongestWaitSeconds"/>, each launch is the closest one of that time
        /// (<see cref="StationLadderInput.LoopTakesClosest"/>). That is read from the stations' laps and
        /// tolerances, not from where they stand, so it stays what it is from launch to launch. With a
        /// later station, each launch is the one of that time that meets it too and is over soonest; only when there is
        /// none does the ship fly on to it as recorded.
        /// Pure apart from one Verbose line.
        /// </summary>
        internal static MissionRelaunchSchedule TryBuildLoopSchedule(
            IReadOnlyList<PhaseConstraint> constraints, double ut0, double floorUT, double minSpacingSeconds,
            string tag, out string reason, StationLadderStay stay = default,
            StationLadderCoast coastBack = null, IReadOnlyList<StationCommittedLaunch> committedLaunches = null, double buildUT = double.NaN,
            IReadOnlyList<StationLegOn> further = null, IReadOnlyList<StationUndock> undocks = null,
            LandingAfterLaps landing = null)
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
            input.LoopChain = true;
            input.Landing = landing;
            input.LongestLandingSeconds = landing?.Wait?.LongestNeeded() ?? 0.0;
            if (landing?.Wait != null)
                input.LandsFromSpace = TurnedStationsLaunch.PathTurnWith(null, landing.Wait.BodyName, double.NaN)
                    .Between(double.NaN, null, landing.TurnsFromUT, LoopPathTurn.WithGround);
            input.LoopTakesClosest = !(longest <= LoopLongestWaitSeconds);
            input.LoopSearchSeconds = LoopLongestWaitSeconds;
            // No launch is refused for a later station (MeetsNext is a route's rule), and two of
            // them would have to line up at once.
            input.MeetsNext = false;
            if (System.Array.FindAll(input.Strict, x => x.LaterPlaces > 0).Length > 1)
            {
                input.StayReason = LoopTwoLaterStations;
                input.SearchesLater = false;
            }
            ApplyUndocks(input, undocks);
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
                    $"longestWait={longest.ToString("F0", ic)}s{(input.LoopTakesClosest ? " (takes the closest launch)" : "")} stay=[{(stay.IsSet ? stay + " " + (input.StayReason ?? "used") : "none")}] " + FormatFurtherLegs(input) +
                    $"floor={floorUT.ToString("F2", ic)} minSpacing={schedule.MinSpacingSeconds.ToString("F2", ic)}s " +
                    $"era={schedule.LoopEraSeconds.ToString("F0", ic)}s firstLaunch={schedule.FirstLaunchUT.ToString("F2", ic)} " +
                    $"kept={schedule.CommittedLaunchesKept.ToString(ic)}");
            return schedule;
        }
    }
}
