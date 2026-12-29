using System;
using System.Globalization;

namespace Parsek
{
    // A supply route with several ships under way when the rules of 1.0.7 begin for it (Mission.LoopRules107FromUT; owner
    // ruling 2026-12-23: a run under way is finished as it was started, the next launch follows the new rules). Whoever counts
    // its launches counts on: one row of numbers, one ship at each window, whose timing changes from one number to the next
    // (GhostPlaybackLogic.FlightShips). A loop counts none, so its ships may change places (RunsOf106).
    internal static partial class MissionLoopUnitBuilder
    {
        private delegate string ShipBuild(
            ShipPlan of, int ship, long? atWindow, GhostPlaybackLogic.EarlierLoopRun finishes, out GhostPlaybackLogic.LoopUnit flying, out long number);

        /// <summary>
        /// The recorded flight's own unit of such a route, with the flight as 1.0.6 had it
        /// (<see cref="GhostPlaybackLogic.EarlierLoopRun.LoopOf106"/>), off which <see cref="AddShips"/> hands all its ships over.
        /// Where the new rules change nothing it is the plain unit. False for every other mission, and for a route with one ship.
        /// </summary>
        private static bool TryBuildRouteOfSeveralShips(
            Mission mission, UnitBuild Build, out GhostPlaybackLogic.LoopUnit unit, out int[] memberArray)
        {
            unit = default;
            memberArray = null;
            double fromUT = mission.LoopRules107FromUT;
            if (!LaunchSettings.For(mission).ShipsFollowTheFirst || double.IsNaN(mission.RouteShipsFromUT) || !(fromUT > mission.LoopAnchorUT))
                return false;
            if (!Build(default, out unit, out memberArray) || !RanBefore(mission, unit, fromUT) || unit.RelaunchSchedule?.HandsOverItself == true)
                return false;
            GhostPlaybackLogic.LoopUnit before;
            using (ParsekLog.SuppressScope())
                if (!Build(default(UnitTiming).AsOf106().AsTrial(), out before, out _))
                    return false;
            int ships = PlannedShips(before, out int windows, out int stride);
            if (ships <= 1)
                return false;
            bool asMany = PlannedShips(unit, out int windowsNow, out int strideNow) == ships && windowsNow == windows && strideNow == stride;
            // Other speed limits aim the ships another way, also where they leave at the same times.
            if (asMany && unit.Limits.AreStock && !TurnsItsLandingSince107(unit) && SameLaunchesFrom(before, unit, fromUT))
                return true;
            double untilUT = double.PositiveInfinity;
            // With another number of ships the launches could not be counted on: it flies as it did until it is started again.
            if (asMany && !TryGetRunUnderWay(before, fromUT, out _, out untilUT))
                untilUT = fromUT;
            return Build(
                UnitTiming.From(0.0, new GhostPlaybackLogic.EarlierLoopRun(before, untilUT, untilUT).OfLoopOf106(before)), out unit, out memberArray);
        }

        /// <summary>
        /// All ships of the route of <paramref name="plan"/>: each ends the run it left on by the rules of 1.0.6, and every launch
        /// after those is one of today's, at the window its number always had. A window whose ship has left by either timing when
        /// the rules change, or would have by today's, is flown as it was announced: none is lost, and no ship is found in
        /// the middle of a flight it never began. <paramref name="own"/>: the recorded flight's own ship. Where today's ships
        /// can not be built the route flies on as it did; null where it has no further ship either way.
        /// </summary>
        private static GhostPlaybackLogic.FlightShips ShipsOfRouteHandedOver(ShipPlan plan, ShipBuild Fly, out GhostPlaybackLogic.LoopUnit own)
        {
            GhostPlaybackLogic.LoopUnit first106 = plan.RouteBefore.Value;
            var before = new ShipPlan
            {
                Mission = plan.Mission, Recorded = first106, Clock = first106, Rows = plan.Rows, Trees = plan.Trees, IsOf106 = true,
                Ships = plan.Ships, Stride = plan.Stride, Windows = plan.Windows,
            };
            own = first106;
            var units = new GhostPlaybackLogic.LoopUnit[plan.Ships];
            var numbers = new long[plan.Ships];
            units[0] = first106;
            string refused = null;
            for (int ship = 1; ship < plan.Ships && refused == null; ship++)
                refused = Fly(before, ship, null, null, out units[ship], out numbers[ship]);
            if (refused != null)
            {
                LogRouteShips(plan, double.NaN, -1, "no further ships: " + refused);
                return null;
            }
            var flightBefore = new GhostPlaybackLogic.FlightShips(units, numbers);
            if (double.IsPositiveInfinity(plan.Recorded.EarlierRun.UntilUT))
            {
                LogRouteShips(plan, double.NaN, -1, "another number of ships");
                return flightBefore;
            }

            double fromUT = plan.Mission.LoopRules107FromUT, windowSeconds = plan.Clock.ReaimSchedule.Value.SynodicPeriodSeconds;
            long windowsLater = (long)Math.Round((WindowStartUT(plan.Clock) - WindowStartUT(first106)) / windowSeconds);
            string FlyToday(long number, GhostPlaybackLogic.EarlierLoopRun finishes, out GhostPlaybackLogic.LoopUnit flying)
            {
                // Its ship's place among the windows of one round, not `number * Stride`: the last ship may leave a shorter step.
                long window = number / plan.Ships * plan.Windows + number % plan.Ships * plan.Stride;
                return Fly(plan, (int)(number % plan.Ships), window - windowsLater, finishes, out flying, out _);
            }

            if (!first106.OfFlight(flightBefore).Launches.TryGetActive(fromUT, out long last))
                last = -1L;
            refused = FlyToday(last + 1L, null, out GhostPlaybackLogic.LoopUnit next);
            if (refused == null && next.Launches.LaunchUT(0) <= fromUT + SameClockSeconds)
                last++;

            var today = new GhostPlaybackLogic.LoopUnit[plan.Ships];
            var numbersToday = new long[plan.Ships];
            for (int i = 1; i <= plan.Ships && refused == null; i++)
            {
                long number = last + i;
                int ship = (int)(number % plan.Ships);
                GhostPlaybackLogic.EarlierLoopRun finishes = null;
                long cycle = (number - plan.Ships - numbers[ship]) / plan.Ships;
                if (cycle >= 0L && TryGetRunUnderWay(units[ship], units[ship].Launches.LaunchUT(cycle) + SameClockSeconds, out _, out double untilUT)
                    && untilUT > fromUT)
                    finishes = new GhostPlaybackLogic.EarlierLoopRun(units[ship], untilUT, untilUT);
                refused = FlyToday(number, finishes, out today[ship]);
                numbersToday[ship] = number;
            }
            LogRouteShips(plan, fromUT, last, refused);
            if (refused != null)
                return flightBefore;
            own = today[0];
            return new GhostPlaybackLogic.FlightShips(today, numbersToday, flightBefore, last);
        }

        private static void LogRouteShips(ShipPlan plan, double fromUT, long last, string keepsBecause)
        {
            if (SuppressLogging)
                return;
            var ic = CultureInfo.InvariantCulture;
            string line = $"MissionLoopUnit: mission='{plan.Mission.Name}' route ships={plan.Ships.ToString(ic)} ";
            if (keepsBecause != null)
                ParsekLog.InfoRateLimited("Reaim", "route-ships-kept|" + plan.Mission.Id + "|" + keepsBecause,
                    line + "keep the rules of 1.0.6 until the route is started again: " + keepsBecause, 60.0);
            else
                ParsekLog.InfoRateLimited("Reaim", "route-ships-handed-over|" + plan.Mission.Id + "|" + last.ToString(ic),
                    line + $"hand over from={fromUT.ToString("F1", ic)} lastLaunchBefore={last.ToString(ic)}: each ends its run as it left", 60.0);
        }
    }
}
