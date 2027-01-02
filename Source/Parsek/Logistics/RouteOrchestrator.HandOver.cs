using System;

namespace Parsek.Logistics
{
    // A route that already ran when its launch timing changed (owner ruling 2026-12-23): the run under way is
    // finished, and paid out, on the clock it was started with (LoopUnit.EarlierRun, built by
    // MissionLoopUnitBuilder.HandOver); then the route starts counting on today's.
    internal static partial class RouteOrchestrator
    {
        /// <summary>
        /// The clock <paramref name="route"/>'s cursors count at <paramref name="currentUT"/>, and the UT to
        /// read it at: the unit itself now, or, until the hand-over is settled
        /// (<see cref="SettleHandOver"/>), the earlier clock, which owes nothing past the end of the run it
        /// finishes. Pure.
        /// </summary>
        internal static GhostPlaybackLogic.LoopUnit CursorClock(
            in GhostPlaybackLogic.LoopUnit unit, double currentUT, out double clockUT)
        {
            GhostPlaybackLogic.EarlierLoopRun earlier = unit.EarlierRun;
            clockUT = earlier == null ? currentUT : Math.Min(currentUT, earlier.UntilUT);
            return earlier == null ? unit : earlier.Unit;
        }

        /// <summary>
        /// Starts the route on today's clock once the earlier one owes nothing more: the loop anchor moves
        /// to the first UT a new launch may stand at and the cursors restart there, so no window of the
        /// earlier clock is delivered again and none of the new clock is lost. True when the route moved,
        /// and then its unit must be resolved again; false while the earlier run is in the air or still
        /// owes a window. A route that stood still (<see cref="Route.CursorSeedPending"/>) owes its newest
        /// dock alone, so with one passed on today's clock the earlier clock owes nothing and the request
        /// moves on.
        /// </summary>
        internal static bool SettleHandOver(Route route, in GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            GhostPlaybackLogic.EarlierLoopRun earlier = unit.EarlierRun;
            if (earlier == null || currentUT < earlier.UntilUT)
                return false;
            bool stoodStill = route.CursorSeedPending && !IsLoopCycleUnderWay(route)
                && NewestPassedCycleDockIndex(route, unit, currentUT, out _) >= 0;
            if (!stoodStill && NextOwedWindow(route, earlier.Unit, earlier.UntilUT, out _))
                return false;
            long observed = route.LastObservedLoopCycleIndex;
            double anchorUT = route.LoopAnchorUT;
            RestartLoopObservation(route, earlier.LaunchesFromUT);
            MissionLoopUnitBuilder.CountOnFromItsFirstWindow(RouteBackingMission.MissionIdFor(route), unit);
            // A launch chain goes on with the launches it has had since: built again at this tick it would
            // own none before it, and a time jump over the hand-over would lose their cargo.
            MissionRelaunchSchedule chain = unit.Launches.StationLadder;
            if (chain != null && chain.ResolvedStationLaunches != null)
            {
                chain.TryGetLadderLaunchAfter(currentUT, out _);
                StationLaunchCommitment.Publish(
                    RouteBackingMission.MissionIdFor(route), chain.MinSpacingSeconds, chain.ResolvedStationLaunches);
            }
            // The restart counts the new clock from its first launch: no change of basis is left to re-baseline.
            route.ReaimWindowBasisEngaged = RouteLoopClock.DeriveWindowBasis(unit) == RouteWindowBasis.ReaimWindows;
            // The interval timed the earlier clock until now (RouteCadence.ApplyMultiplier).
            route.DispatchInterval = RouteCadence.DeriveDispatchInterval(route.CadenceMultiplier, route.RunSeconds);
            if (stoodStill)
                MarkCursorSeedPending(route, "timing-hand-over");
            ParsekLog.Info(Tag,
                $"Route timing hand-over: route {ShortIdForLog(route)} earlier clock done at " +
                $"{earlier.UntilUT.ToString("R", IC)} lastObserved={observed.ToString(IC)} " +
                $"cadence={earlier.Unit.CadenceSeconds.ToString("R", IC)} " +
                $"loopAnchorUT {anchorUT.ToString("R", IC)}->{route.LoopAnchorUT.ToString("R", IC)} " +
                $"ut={currentUT.ToString("R", IC)}");
            return true;
        }

        // A cursor saved ahead of the earlier clock would lose the run under way, one far behind it would owe
        // runs that flew before the load.
        private static void ClampCursorsOntoEarlierClock(
            Route route, in GhostPlaybackLogic.LoopUnit earlier, double clockUT)
        {
            long observed = route.LastObservedLoopCycleIndex;
            int moved = ClampCursorsIntoCurrentCycle(
                route, earlier, clockUT, out long newest, route.TrueWindowsFromUT);
            if (moved > 0)
                ParsekLog.Info(Tag,
                    $"Route timing hand-over: route {ShortIdForLog(route)} cursors clamped onto the earlier clock " +
                    $"dockCycle={newest.ToString(IC)} lastObserved {observed.ToString(IC)}->" +
                    $"{route.LastObservedLoopCycleIndex.ToString(IC)} cursorsClamped={moved.ToString(IC)} " +
                    $"ut={clockUT.ToString("R", IC)}");
        }

        /// <summary>
        /// Says from when the further ships of a flight between planets count (<see cref="Route.ShipsFromUT"/>),
        /// once the route's unit runs today's timing: from the loop anchor on a route that starts, from now (the
        /// loaded clock after a load) on one that flew one ship until then. Forgotten when the flight has one ship
        /// again. True when it changed so that the unit has to be resolved again.
        /// </summary>
        internal static bool CountFurtherShips(Route route, in GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            if (unit.EarlierRun != null || !route.IsLoopRoute)
                return false;
            double before = route.ShipsFromUT;
            if (unit.Ships != null)
            {
                // The cursors count a flight with fewer ships: the others were not under way.
                if (!route.HasBackingClock || !(route.BackingCadenceSeconds > 1.5 * unit.CadenceSeconds))
                    return false;
                route.ShipsFromUT = currentUT;
            }
            else if (!StartsWithFurtherShips(unit))
                route.ShipsFromUT = double.NaN;
            else if (double.IsNaN(before))
            {
                bool ran = !HasNoConsumedCursor(route) || route.HasBackingClock;
                // Its cursors count the launches of one ship: a save that does not say so is settled on that clock
                // first, or a window it was paid for would count as one of another ship's.
                if (ran)
                    ReconcileCursorClock(route, unit, currentUT);
                route.ShipsFromUT = ran || route.TrueWindowsFromUT > route.LoopAnchorUT
                    ? (double.IsNaN(route.TrueWindowsFromUT) ? currentUT : route.TrueWindowsFromUT) : route.LoopAnchorUT;
            }
            if (SameUT(before, route.ShipsFromUT))
                return false;
            ParsekLog.Info(Tag,
                $"Route ships: route {ShortIdForLog(route)} further ships leave from " +
                $"{before.ToString("R", IC)}->{route.ShipsFromUT.ToString("R", IC)} " +
                $"loopAnchorUT={route.LoopAnchorUT.ToString("R", IC)} ut={currentUT.ToString("R", IC)}");
            return true;
        }

        /// <summary>Whether a route on <paramref name="unit"/>, its flight's own ship, gets further ones once their
        /// launches count (<see cref="Route.ShipsFromUT"/>): only a trip from one planet, or one of its moons, to
        /// another has several at once. Everything round one planet keeps one, a trip between two of its moons too
        /// (owner 2026-12-24).</summary>
        internal static bool StartsWithFurtherShips(in GhostPlaybackLogic.LoopUnit unit) =>
            unit.Ships == null && unit.EarlierRun == null && MissionLoopUnitBuilder.WindowsPerLaunch(unit) > 1
                && Reaim.OrbitArrivalTurn.IsSystemRoot(unit.ReaimPlan?.CommonAncestor,
                    (LoopUnitBodyInfoForTesting ?? FlightGlobalsBodyInfo.Instance).ReferenceBodyName);

        private static bool HasNoConsumedCursor(Route route)
        {
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
                if (route.Stops[i] != null && route.Stops[i].LastFiredCycleIndex >= 0)
                    return false;
            return route.LastObservedLoopCycleIndex < 0;
        }

        /// <summary>
        /// The clock and window anchor the route's next launch is counted down on: the earlier clock while
        /// the launch it still flies is ahead, else the unit's own, which adopts its first window.
        /// </summary>
        private static GhostPlaybackLogic.LoopUnit CountdownClock(
            Route route, in GhostPlaybackLogic.LoopUnit unit, double nowUT, out long windowAnchor)
        {
            windowAnchor = route.WindowAnchorCycleIndex;
            GhostPlaybackLogic.EarlierLoopRun earlier = unit.EarlierRun;
            if (earlier == null || (nowUT < earlier.UntilUT
                    && TryResolveNextReaimLaunch(route, earlier.Unit, windowAnchor, nowUT, out _, out double launchUT, out _)
                    && launchUT < earlier.UntilUT))
                return earlier == null ? unit : earlier.Unit;
            windowAnchor = -1;
            return unit;
        }
    }
}
