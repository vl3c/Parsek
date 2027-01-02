using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    // The launch check (owner 2026-12-24): a ship leaves only when some stop has room that the cargo
    // already under way to that vessel will not fill, and its start station has what it brings there. A
    // launch is an event of the tick's run queue beside the dock windows, so each one sees the tanks and
    // the ships of its own UT, at any warp. While no ship leaves the scenes draw none (RouteLaunchGate).
    internal static partial class RouteOrchestrator
    {
        /// <summary>Two instants closer than this are one launch: the launch times are worked out again
        /// on every build of the loop unit.</summary>
        internal const double LaunchToleranceSeconds = 1e-3;

        /// <summary>Most runs of one route that count as in the air at once, the newest ones.</summary>
        internal const int MaxShipsInTheAirPerRoute = 20;

        /// <summary>How far ahead of the clock the next launch is looked at for the scenes: a tick is a second
        /// of game time, and a ship is drawn from its first moment.</summary>
        internal const double LaunchLookAheadSeconds = 2.0;

        /// <summary>The run whose own reservations do not count against the check being made: none for a
        /// launch, whose route may have an earlier run under way that still has to load.</summary>
        internal static string RunIdOfCheck(Route route) => route.JudgesLaunch ? "launching" : NextCycleId(route);

        /// <summary>
        /// The loop starts again at <paramref name="anchorUT"/>. A launch at or after it is checked, and
        /// what was held before it is gone with the clock it belonged to; an anchor put at the launch of
        /// a ship already in the air keeps that ship's answer.
        /// </summary>
        private static void RestartLaunchChecks(Route route, double anchorUT)
        {
            if (anchorUT < route.LaunchesCheckedUT)
                return;
            route.ClearLaunchChecks(checkedUT: anchorUT - 1.0);
            // Nothing flies until the first launch is checked.
            route.NextLaunchUT = anchorUT;
            route.NextLaunchWaitSeconds = 0.0;
            route.NextLaunchHeld = true;
        }

        /// <summary>
        /// Gives a route a point up to which its launches count as checked when it has none, or one its clock
        /// has not reached. Asked also before the first launch, which would else count as sent.
        /// </summary>
        private static void SettleLaunchChecks(Route route, in GhostPlaybackLogic.LoopUnit unit, double clockUT)
        {
            if (route.LaunchesCheckedUT <= clockUT)
                return;
            ParsekLog.Verbose(Tag,
                $"LaunchCheck: route {ShortIdForLog(route)} checked up to " +
                $"{route.LaunchesCheckedUT.ToString("R", IC)}->{clockUT.ToString("R", IC)} " +
                (double.IsNaN(route.LaunchesCheckedUT)
                    ? "(none recorded: a ship in the air counts as sent)" : "(time went back)"));
            CountLaunchesAsChecked(route, unit, clockUT);
        }

        /// <summary>
        /// Every launch up to <paramref name="ut"/> counts as checked without a check, so its ship as sent,
        /// except the held ones: those stay held while their dock is still ahead or they are the newest launch.
        /// </summary>
        private static void CountLaunchesAsChecked(Route route, in GhostPlaybackLogic.LoopUnit unit, double ut)
        {
            double tolerance = HeldLaunchTolerance(unit);
            List<HeldLaunch> held = WithLeftOutLaunches(route.HeldLaunches, unit, ut, tolerance);
            List<double> home = route.LaunchesAtHome;
            route.ClearLaunchChecks(checkedUT: ut);
            home?.RemoveAll(homeUT => homeUT > ut + tolerance);
            route.LaunchesAtHome = home?.Count > 0 ? home : null;
            if (held == null)
                return;
            double newestUT = NewestWindowUTAt(unit, ut);
            var kept = new List<HeldLaunch>();
            foreach (HeldLaunch entry in held)
            {
                HeldLaunch h = entry;
                h.Passed = newestUT > h.WindowUT + tolerance;
                if (!(h.LaunchUT <= ut) || !TryFindCycle(unit, h, tolerance, out long cycle))
                    continue;
                bool ahead = !h.Counted && FirstStopAhead(route, unit, cycle) >= 0;
                if (unit.Ships != null)
                {
                    // Not drawn until its ship's next launch, wherever the cursors are.
                    h.Counted = !ahead;
                    ahead |= !(unit.Launches.LaunchUT(cycle + unit.Ships.Count) <= ut);
                }
                if (ahead || (h.Counted && !h.Passed))
                    kept.Add(h);
            }
            if (kept.Count > 0)
                route.HeldLaunches = kept;
        }

        // held, with the launches of the ships now drawn that would have missed a station: no ship left at one, checked or not.
        private static List<HeldLaunch> WithLeftOutLaunches(
            List<HeldLaunch> held, in GhostPlaybackLogic.LoopUnit unit, double ut, double tolerance)
        {
            long newest = NewestLaunchAt(unit, ut);
            for (long cycle = Math.Max(0L, newest - (unit.Ships?.Count ?? 1) + 1L); cycle <= newest; cycle++)
            {
                if (!unit.Launches.LeavesOut(cycle) || FindHeld(held, unit, cycle, tolerance) >= 0)
                    continue;
                held = new List<HeldLaunch>(held ?? new List<HeldLaunch>()) { new HeldLaunch
                    { LaunchUT = unit.Launches.LaunchUT(cycle), WaitSeconds = unit.Launches.WaitSeconds(cycle), NotSent = true } };
                held.Sort((a, b) => a.LaunchUT.CompareTo(b.LaunchUT));
            }
            return held;
        }

        // The cycle of a held launch; the launch after the newest one may have left early, and with several ships an
        // earlier one days before it.
        private static bool TryFindCycle(
            in GhostPlaybackLogic.LoopUnit unit, in HeldLaunch held, double tolerance, out long cycle)
        {
            long newest = Math.Max(0L, NewestLaunchAt(unit, held.LaunchUT + tolerance));
            for (cycle = newest + 1L; cycle >= Math.Max(0L, newest - (unit.Ships?.Count ?? 1) + 1L); cycle--)
                if (Math.Abs(unit.Launches.WindowUT(cycle) - held.WindowUT) <= tolerance)
                    return true;
            return false;
        }

        // Where the launch of this cycle stands among the held ones; -1 when it is none of them.
        private static int FindHeld(
            List<HeldLaunch> held, in GhostPlaybackLogic.LoopUnit unit, long cycle, double tolerance)
        {
            if (held == null)
                return -1;
            double windowUT = unit.Launches.WindowUT(cycle);
            return held.FindIndex(h => Math.Abs(h.WindowUT - windowUT) <= tolerance);
        }

        // What the newest launch up at ut is known by; NaN before the first.
        private static double NewestWindowUTAt(in GhostPlaybackLogic.LoopUnit unit, double ut)
        {
            long newest = NewestLaunchAt(unit, ut);
            if (unit.Launches.LaunchUT(newest + 1L) <= ut)
                newest++;
            return newest < 0L ? double.NaN : unit.Launches.WindowUT(newest);
        }

        // Called with the run prepared: the unit and its clock are this tick's.
        private static void PrepareLaunchChecks(LoopRouteRun run)
        {
            SettleLaunchChecks(run.Route, run.Unit, run.ClockUT);
            run.HasLaunch = NextLaunchToCheck(run);
        }

        /// <summary>
        /// The run's earliest launch after <see cref="Route.LaunchesCheckedUT"/> that its clock has
        /// reached and whose cargo is still to come. False when there is none, and then everything up
        /// to the clock counts as checked, unless the list is still being worked out: a launch it finds
        /// before the clock is checked then.
        /// </summary>
        private static bool NextLaunchToCheck(LoopRouteRun run)
        {
            if (TryFindLaunch(run, run.ClockUT, out run.LaunchCycle, out run.LaunchUT))
                return true;
            if (!run.Unit.Launches.IsBeingWorkedOut(run.ClockUT))
                run.Route.LaunchesCheckedUT = Math.Max(run.Route.LaunchesCheckedUT, run.ClockUT);
            return false;
        }

        private static bool TryFindLaunch(LoopRouteRun run, double upToUT, out long cycle, out double launchUT)
        {
            double after = run.Route.LaunchesCheckedUT + LaunchToleranceSeconds;
            long newest = NewestLaunchAt(run.Unit, run.Route.LaunchesCheckedUT);
            if (newest < 0L)
            {
                // Nothing has left yet. The first launch need not be number 0: a list that goes on after a
                // break keeps its numbers, and the ones before its first have no time.
                newest = Math.Max(0L, NewestLaunchAt(run.Unit, upToUT));
                for (long before = newest - 1L; before >= 0L; before--)
                {
                    if (!RouteLoopClock.HasShip(run.Unit, before))
                        continue;
                    if (!(run.Unit.Launches.LaunchUT(before) >= after))
                        break;
                    newest = before;
                }
            }
            // The launch after the newest one may have left early, so it is passed too; two more are enough,
            // and as many as there are ships where some numbers have none yet.
            for (cycle = newest; cycle <= newest + 3L + (run.Unit.Ships?.Count ?? 0); cycle++)
            {
                launchUT = run.Unit.Launches.LaunchUT(cycle);
                if (launchUT >= after)
                    return launchUT <= upToUT;
            }
            launchUT = double.NaN;
            return false;
        }

        // -1 before the first launch.
        private static long NewestLaunchAt(in GhostPlaybackLogic.LoopUnit unit, double ut)
        {
            return RouteLoopClock.TryGetRouteLoopState(unit, ut, out _, out long cycle, out _) ? cycle : -1L;
        }

        // The earliest launch of all routes; at one instant the tick order decides.
        private static LoopRouteRun NextRunToLaunch(int runCount)
        {
            LoopRouteRun first = null;
            for (int i = 0; i < runCount; i++)
            {
                LoopRouteRun run = loopRunPool[i];
                if (run.HasLaunch && (first == null || run.LaunchUT < first.LaunchUT
                        || (run.LaunchUT == first.LaunchUT && run.Order < first.Order)))
                    first = run;
            }
            return first;
        }

        // A launch that cannot be checked leaves: its dock checks the run again.
        private static void LaunchNext(
            LoopRouteRun run, double currentUT, IRouteRuntimeEnvironment env, ref int errored)
        {
            try
            {
                CheckLaunch(run, currentUT, env);
            }
            catch (Exception ex)
            {
                errored++;
                ParsekLog.Error(Tag,
                    $"Tick: route {ShortIdForLog(run.Route)} threw {ex.GetType().Name} checking launch " +
                    $"cycle={run.LaunchCycle.ToString(IC)}: {ex.Message}");
            }
            if (RouteStatusPolicy.GhostDriving(run.Route.Status))
                run.HasLaunch = NextLaunchToCheck(run);
            else
                run.HasLaunch = run.HasWindow = false;
        }

        /// <summary>
        /// Checks one launch of the queue (<see cref="JudgeLaunch"/>). A ship that stays home shows its hold at
        /// once and is remembered (<see cref="Route.HeldLaunches"/>): its run is counted as held when its first
        /// dock passes. A ship that leaves is checked again on arrival.
        /// </summary>
        private static void CheckLaunch(LoopRouteRun run, double currentUT, IRouteRuntimeEnvironment env)
        {
            Route route = run.Route;
            long cycle = run.LaunchCycle;
            double launchUT = run.LaunchUT;
            route.LaunchesCheckedUT = launchUT;
            route.NextLaunchUT = double.NaN;
            // Launches are checked in order: a later one that stayed home did so in a time that was rewound.
            bool lastStayedHome = EndLaunchesHome(route.LaunchesHomeToTell, launchUT);
            bool lastWasHeld = route.HeldLaunches != null
                && (run.Unit.Ships == null || !route.HeldLaunches[route.HeldLaunches.Count - 1].Passed);
            PassHeldLaunches(run, cycle);
            // Also at a window "every Nth window" flies empty: its ship is not drawn either.
            bool missesAStation = WouldMissAStation(run, cycle);
            if (!missesAStation && !IsStillToFly(run, cycle))
                return;
            ForgetHeldLaunch(run, cycle);
            if (missesAStation || KeepsForTheLastRun(run, cycle, launchUT))
            {
                HoldLaunch(run, new HeldLaunch { LaunchUT = launchUT, WaitSeconds = run.Unit.Launches.WaitSeconds(cycle), NotSent = true }, lastStayedHome);
                ParsekLog.Info(Tag, $"LaunchCheck: route {ShortIdForLog(route)} loopCycle={cycle.ToString(IC)} not sent: " +
                    (missesAStation ? "it would miss a station round one of the moons, or a later one is there first" : "the route pauses after a run on its way") +
                    $" launchUT={launchUT.ToString("R", IC)} " +
                    $"at ut={currentUT.ToString("R", IC)}");
                return;
            }

            RouteDispatchEvaluator.EligibilityResult hold = JudgeLaunch(run, cycle, launchUT, env, out int ships);
            string about = $"LaunchCheck: route {ShortIdForLog(route)} loopCycle={cycle.ToString(IC)} ";
            string at = $"launchUT={launchUT.ToString("R", IC)} otherShipsUnderWay={ships.ToString(IC)} " +
                $"at ut={currentUT.ToString("R", IC)}";
            if (hold.Eligible)
            {
                // The ship is on its way, so what kept the one before it at home no longer holds. A reason that
                // is the dock's to judge stands until then: a lost end also frees the linked route.
                if (route.LastHoldKind == RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull
                    || (lastWasHeld
                        && route.LastHoldKind == RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo))
                    route.ClearHold("launch");
                if (lastWasHeld)
                    ParsekLog.Info(Tag, about + "leaves " + at);
                else
                    ParsekLog.VerboseRateLimited(Tag, "launch-go-" + route.Id, about + "leaves " + at, 5.0);
                return;
            }

            ParsekLog.Info(Tag, about + $"HELD kind={hold.Kind} reason={hold.Reason} " +
                $"shortfall={hold.Shortfall.ToString("R", IC)} {at}");
            // "Send once" and a pause after this run wait for a ship of their own: with none in the air this
            // launch was it.
            var own = new List<ShipInTheAir>();
            AddShipsInTheAir(run, cycle, launchUT, own);
            RouteDispatchEvaluator.EligibilityResult told = ToldHold(route, hold, launchUT, env);
            if (route.PauseAfterCurrentCycle && own.Count == 0 && told.Kind == hold.Kind)
            {
                RouteEventLog.BeginRunStamp(route.Id, launchUT);
                try
                {
                    BlockRun(route, cycle, hold, launchUT, currentUT);
                }
                finally
                {
                    RouteEventLog.EndRunStamp();
                }
                return;
            }
            HoldLaunch(run, new HeldLaunch { LaunchUT = launchUT, WaitSeconds = run.Unit.Launches.WaitSeconds(cycle), Hold = hold }, lastStayedHome);
            route.RecordHold(told.Kind, told.Reason, told.Shortfall, currentUT);
        }

        // A launch held before that has moved past the clock since is checked again: the new answer stands.
        private static void ForgetHeldLaunch(LoopRouteRun run, long cycle)
        {
            List<HeldLaunch> held = run.Route.HeldLaunches;
            double tolerance = HeldLaunchTolerance(run.Unit), windowUT = run.Unit.Launches.WindowUT(cycle);
            if (held?.RemoveAll(h => !h.Counted && Math.Abs(h.WindowUT - windowUT) <= tolerance) > 0 && held.Count == 0)
                run.Route.HeldLaunches = null;
            List<double> home = run.Route.LaunchesAtHome;
            if (home?.RemoveAll(ut => Math.Abs(ut - windowUT) <= tolerance) > 0 && home.Count == 0)
                run.Route.LaunchesAtHome = null;
        }

        // Nothing from launchUT on has stayed home yet. True when the launch before it did.
        private static bool EndLaunchesHome(List<LaunchAtHome> home, double launchUT)
        {
            home?.RemoveAll(h => h.LaunchUT >= launchUT - h.WithinSeconds);
            if (home == null || home.Count == 0)
                return false;
            LaunchAtHome last = home[home.Count - 1];
            bool goesOn = last.GoesOn;
            last.GoesOn = false;
            if (last.LastLaunchUT >= launchUT - last.WithinSeconds)
                // Rewound into the middle of them.
                last.LastLaunchUT = Math.Max(last.LaunchUT, launchUT - 3.0 * last.WithinSeconds);
            home[home.Count - 1] = last;
            return goesOn;
        }

        private static void HoldLaunch(LoopRouteRun run, HeldLaunch held, bool lastStayedHome)
        {
            Route route = run.Route;
            (route.HeldLaunches = route.HeldLaunches ?? new List<HeldLaunch>()).Add(held);
            (route.LaunchesAtHome = route.LaunchesAtHome ?? new List<double>()).Add(held.WindowUT);
            int over = route.LaunchesAtHome.Count - GhostPlayback.MaxOverlapGhostsPerRecording * (run.Unit.Ships?.Count ?? 1);
            if (over > 0)
                route.LaunchesAtHome.RemoveRange(0, over);
            List<LaunchAtHome> home = route.LaunchesHomeToTell = route.LaunchesHomeToTell ?? new List<LaunchAtHome>();
            var stays = new LaunchAtHome { LaunchUT = held.LaunchUT, LastLaunchUT = held.LaunchUT, WithinSeconds = HeldLaunchTolerance(run.Unit), GoesOn = true };
            if (lastStayedHome)
            {
                // One entry for all: after a long jump the oldest of hundreds is still one that was told ahead.
                stays.LaunchUT = home[home.Count - 1].LaunchUT;
                home.RemoveAt(home.Count - 1);
            }
            home.Add(stays);
            if (home.Count > Route.MostLaunchesHomeToTell)
                home.RemoveAt(0);
        }

        // "Send once" and a pause after this run end with the first ship to dock, so with one on its way no
        // further one leaves.
        private static bool KeepsForTheLastRun(LoopRouteRun run, long cycle, double launchUT)
        {
            if (run.Unit.Ships == null || !run.Route.PauseAfterCurrentCycle)
                return false;
            var own = new List<ShipInTheAir>();
            AddShipsInTheAir(run, cycle, launchUT, own);
            return own.Count > 0;
        }

        /// <summary>
        /// False for a run that brings nothing and is not counted: its number has no ship
        /// (<see cref="RouteLoopClock.HasShip"/>), its ship would miss a station (<see cref="RouteLoopClock.SendsShip"/>), or it
        /// was not sent (<see cref="HeldLaunch.NotSent"/>).
        /// </summary>
        private static bool FliesLaunch(LoopRouteRun run, long cycle, double runUT)
        {
            bool ship = RouteLoopClock.HasShip(run.Unit, cycle);
            if (ship)
            {
                List<HeldLaunch> held = run.Route.HeldLaunches;
                double windowUT = run.Unit.Launches.WindowUT(cycle);
                double tolerance = HeldLaunchTolerance(run.Unit);
                int index = held?.FindIndex(h => h.NotSent && Math.Abs(h.WindowUT - windowUT) <= tolerance) ?? -1;
                if (index < 0)
                {
                    if (RouteLoopClock.SendsShip(run.Unit, cycle))
                        return true;
                }
                else
                {
                    HeldLaunch notSent = held[index];
                    notSent.Counted = true;
                    held[index] = notSent;
                }
            }
            ParsekLog.VerboseRateLimited(Tag, "no-ship-" + run.Route.Id,
                $"LoopRoute: route {ShortIdForLog(run.Route)} loopCycle={cycle.ToString(IC)} brings nothing: " +
                (ship ? "its ship was not sent" : "no ship flies it") + $", runUT={runUT.ToString("R", IC)}", 5.0);
            return false;
        }

        /// <summary>What a held launch shows as its reason: its own, unless the run has one that is told before
        /// it (a lost end, a linked route's turn).</summary>
        private static RouteDispatchEvaluator.EligibilityResult ToldHold(
            Route route, RouteDispatchEvaluator.EligibilityResult held, double ut, IRouteRuntimeEnvironment env)
        {
            RouteDispatchEvaluator.EligibilityResult now = RouteDispatchEvaluator.CheckEligibility(route, ut, env);
            return now.Kind == RouteDispatchEvaluator.EligibilityFailureKind.SourcesStale
                || now.Kind == RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost
                || now.Kind == RouteDispatchEvaluator.EligibilityFailureKind.WaitingForPartner
                ? now
                : held;
        }

        // The next launch is being checked: the held ones before it are not the newest any more, and those
        // whose dock has passed are done, with several ships under way once their own ship launches again.
        private static void PassHeldLaunches(LoopRouteRun run, long cycle)
        {
            Route route = run.Route;
            List<HeldLaunch> held = route.HeldLaunches;
            if (held == null)
                return;
            double doneUT = run.Unit.Ships == null ? double.PositiveInfinity
                : run.Unit.Launches.WindowUT(cycle - run.Unit.Ships.Count) + HeldLaunchTolerance(run.Unit);
            held.RemoveAll(h => h.Counted && h.WindowUT <= doneUT);
            for (int i = 0; i < held.Count; i++)
            {
                HeldLaunch h = held[i];
                h.Passed = true;
                held[i] = h;
            }
            if (held.Count == 0)
                route.HeldLaunches = null;
        }

        /// <summary>
        /// Whether the ship of <paramref name="cycle"/> leaves at <paramref name="launchUT"/>. It stays home when
        /// nothing it brings fits anywhere, counted with the cargo already under way, or when its start station
        /// has less than the stops have room for, counted without what earlier ships still take from it and what
        /// it keeps for a more important route (<see cref="ReadKeptCargo"/>).
        /// Everything else (a lost end, a source on the way, a partner's turn) is the dock's to judge.
        /// Changes nothing on the route.
        /// </summary>
        private static RouteDispatchEvaluator.EligibilityResult JudgeLaunch(
            LoopRouteRun run, long cycle, double launchUT, IRouteRuntimeEnvironment env, out int ships)
        {
            Route route = run.Route;
            var earlier = new List<KeyValuePair<string, string>>();
            try
            {
                keptReadings = new KeptReadings();
                List<KeptDepot> kept = ReadKeptCargo(run, cycle, launchUT, env, atLaunch: true);
                RouteRoomClaims claims = ClaimsUnderWay(run, cycle, launchUT, env, out ships);
                ReserveForEarlierShips(run, cycle, launchUT, env, earlier);
                route.PendingRoomClaims = claims.IsEmpty ? null : claims;
                route.PendingCirclingFuel = RouteCirclingFuel.ForRun(route, run.Unit, cycle, ahead: true);
                route.JudgesLaunch = true;
                // An origin that does not resolve is a lost end, which the dock judges.
                if (!env.OriginHasCargo(route, out string lacking, out double shortfall)
                    && lacking?.StartsWith("origin-unresolved", StringComparison.Ordinal) != true)
                    return new RouteDispatchEvaluator.EligibilityResult(
                        RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo, lacking, shortfall);
                RouteRunCargo cargo = RouteRunCargo.NewRun(route);
                RouteRunForecast flies = RouteRunRoomReader.Forecast(route, cargo, 0, env, "launch");
                if (RouteDestinationCapacityCheck.HasRoom(flies, out string full, out _))
                    return kept == null ? RouteDispatchEvaluator.EligibilityResult.Ok()
                        : AskKeptCargo(kept, route, RunIdOfCheck(route), flies, launchUT, env);
                if (route.PendingRoomClaims != null)
                {
                    route.PendingRoomClaims = null;
                    RouteRunForecast open = RouteRunRoomReader.Forecast(route, cargo, 0, env, "launch-open");
                    if (RouteDestinationCapacityCheck.HasRoom(open, out full, out _))
                        full = RouteDestinationCapacityCheck.OnTheWayToken(open);
                }
                return new RouteDispatchEvaluator.EligibilityResult(
                    RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull, full, 0.0);
            }
            finally
            {
                route.JudgesLaunch = false;
                route.PendingRoomClaims = null;
                route.PendingCirclingFuel = null;
                keptReadings = null;
                DropEarlierShips(earlier);
            }
        }

        /// <summary>
        /// Looks at a launch just ahead of the clock, so that its ship is drawn from its first moment or not at
        /// all. The launch itself is checked in the queue when its time has come.
        /// </summary>
        private static void LookAtNextLaunch(LoopRouteRun run, double currentUT, IRouteRuntimeEnvironment env)
        {
            Route route = run.Route;
            route.NextLaunchUT = double.NaN;
            if (run.ClockUT < currentUT || !RouteStatusPolicy.GhostDriving(route.Status)
                || !TryFindLaunch(run, currentUT + LaunchLookAheadSeconds, out long cycle, out double launchUT))
                return;
            try
            {
                route.NextLaunchHeld = WouldMissAStation(run, cycle) || IsStillToFly(run, cycle) && (KeepsForTheLastRun(run, cycle, launchUT)
                    || !JudgeLaunch(run, cycle, launchUT, env, out _).Eligible);
                route.NextLaunchUT = launchUT;
                route.NextLaunchWaitSeconds = run.Unit.Launches.WaitSeconds(cycle);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "launch-look-ahead-" + route.Id,
                    $"LaunchCheck: route {ShortIdForLog(route)} threw {ex.GetType().Name} looking at launch " +
                    $"cycle={cycle.ToString(IC)}: {ex.Message}", 60.0);
            }
        }

        /// <summary>
        /// Counts the held launch of <paramref name="cycle"/> and forgets older ones, which nothing will ask for
        /// any more. False when that ship left.
        /// </summary>
        private static bool TakeHeldLaunch(
            LoopRouteRun run, long cycle, out RouteDispatchEvaluator.EligibilityResult hold)
        {
            hold = RouteDispatchEvaluator.EligibilityResult.Ok();
            run.LaterShipLeft = false;
            List<HeldLaunch> held = run.Route.HeldLaunches;
            if (held == null || held.Count == 0)
                return false;
            double windowUT = run.Unit.Launches.WindowUT(cycle);
            double tolerance = HeldLaunchTolerance(run.Unit);
            int index = FindHeld(held, run.Unit, cycle, tolerance);
            if (index >= 0)
            {
                HeldLaunch taken = held[index];
                hold = taken.Hold;
                run.LaterShipLeft = held[held.Count - 1].Passed;
                taken.Counted = true;
                if (taken.Passed && run.Unit.Ships == null)
                    held.RemoveAt(index);
                else
                    held[index] = taken;
            }
            held.RemoveAll(h => !h.Counted && h.WindowUT <= windowUT + tolerance);
            if (held.Count == 0)
                run.Route.HeldLaunches = null;
            return index >= 0;
        }

        /// <summary>
        /// The newest cycle that brings nothing more: the last one the route has done, or one after it whose
        /// ship stayed home. The countdown to the next delivery starts after it.
        /// </summary>
        private static long LastCycleWithoutDelivery(Route route, in GhostPlaybackLogic.LoopUnit unit)
        {
            long last = route.LastObservedLoopCycleIndex;
            for (int i = 0; route.HeldLaunches != null && i < route.HeldLaunches.Count
                && IsHeldLaunch(route, unit, Math.Max(0L, last + 1L)); i++)
                last = Math.Max(0L, last + 1L);
            return last;
        }

        private static double HeldLaunchTolerance(GhostPlaybackLogic.LoopUnit unit) =>
            MissionLoopUnitBuilder.HeldLaunchTolerance(unit);

        private static bool IsHeldLaunch(Route route, in GhostPlaybackLogic.LoopUnit unit, long cycle) =>
            FindHeld(route.HeldLaunches, unit, cycle, HeldLaunchTolerance(unit)) >= 0;

        private static bool WouldMissAStation(LoopRouteRun run, long cycle) =>
            run.Unit.Launches.LeavesOut(cycle) && FirstStopAhead(run, cycle) >= 0;

        // False for a run the cursors have passed and for one "every Nth window" flies empty.
        private static bool IsStillToFly(LoopRouteRun run, long cycle)
        {
            if (FirstStopAhead(run, cycle) < 0)
                return false;
            // A run between its stops was counted when it began, whatever the interval has become.
            if (run.NResidual <= 1 || IndexOfOpenRun(run.Route, cycle) >= 0)
                return true;
            long anchor = run.Route.WindowAnchorCycleIndex >= 0
                ? run.Route.WindowAnchorCycleIndex : AnchorToCome(run.Route, run.Unit);
            return anchor < 0 || RouteLoopClock.IsDeliverableWindow(cycle, anchor, run.NResidual);
        }

        // With no window counted yet, the next run to dock starts the count of "every Nth window"
        // (FlySingleStopWindow, FlyMultiStopWindow): the first number ahead that a ship flies and that was sent.
        // A flight with one ship has no second one in the air before that dock.
        private static long AnchorToCome(Route route, in GhostPlaybackLogic.LoopUnit unit)
        {
            if (unit.Ships == null || route.Stops == null || route.Stops.Count == 0)
                return -1L;
            long cycle = route.LastObservedLoopCycleIndex;
            if (route.Stops.Count > 1)
            {
                int first = FirstStopInSpan(route, unit);
                if (first < 0)
                    return -1L;
                cycle = route.Stops[first].LastFiredCycleIndex;
            }
            cycle = Math.Max(cycle, -1L) + 1L;
            long last = cycle + unit.Ships.Count + (route.HeldLaunches?.Count ?? 0);
            double tolerance = HeldLaunchTolerance(unit);
            for (; cycle <= last; cycle++)
            {
                if (!RouteLoopClock.SendsShip(unit, cycle))
                    continue;
                double windowUT = unit.Launches.WindowUT(cycle);
                if (route.HeldLaunches == null
                    || !route.HeldLaunches.Exists(h => h.NotSent && Math.Abs(h.WindowUT - windowUT) <= tolerance))
                    return cycle;
            }
            return -1L;
        }

        private static int FirstStopAhead(LoopRouteRun run, long cycle) => FirstStopAhead(run.Route, run.Unit, cycle);

        // The first stop, in dock order, that cycle has not fired yet; -1 when it is done, or did not begin at
        // the first stop when it passed there.
        private static int FirstStopAhead(Route route, in GhostPlaybackLogic.LoopUnit unit, long cycle)
        {
            if (route.Stops == null || route.Stops.Count == 0)
                return -1;
            if (route.Stops.Count == 1)
                return route.LastObservedLoopCycleIndex < cycle ? 0 : -1;
            int first = -1;
            for (int i = 0; i < route.Stops.Count; i++)
                if (route.Stops[i] != null && route.Stops[i].LastFiredCycleIndex < cycle
                    && RouteLoopClock.IsDockUTInSpan(unit, route.Stops[i].RecordedDockUT)
                    && (first < 0 || route.Stops[i].RecordedDockUT < route.Stops[first].RecordedDockUT))
                    first = i;
            return first == FirstStopInSpan(route, unit) || IndexOfOpenRun(route, cycle) >= 0 ? first : -1;
        }

        /// <summary>One ship that has left and has a dock ahead of it. Each run of a route is one, so
        /// copies of a route in the air at once count each for itself.</summary>
        private struct ShipInTheAir
        {
            internal LoopRouteRun Run;
            internal long Cycle;
            internal double LaunchUT;
            internal int FirstStop;
            /// <summary>Its first cargo has moved: its rows say what is aboard, and it is never held.</summary>
            internal bool Dispatched => CycleId != null;
            /// <summary>The id of its rows; null before it has any.</summary>
            internal string CycleId;
            /// <summary>Launch plus the recorded way to that stop: what orders the ships, no more.</summary>
            internal double NextDockUT;
        }

        /// <summary>
        /// The ships of every running route that left at or before <paramref name="ut"/> and still have a
        /// stop ahead, without cycle <paramref name="selfCycle"/> of <paramref name="self"/>, in the
        /// order of their next dock. <paramref name="wanted"/> picks the routes to look at. A paused or
        /// broken route has none: its remaining docks do not come.
        /// </summary>
        private static List<ShipInTheAir> ShipsInTheAir(
            LoopRouteRun self, long selfCycle, double ut, Func<LoopRouteRun, bool> wanted)
        {
            var ships = new List<ShipInTheAir>();
            foreach (LoopRouteRun run in loopRunPool)
                if (run.Route != null && RouteStatusPolicy.GhostDriving(run.Route.Status) && wanted(run))
                    AddShipsInTheAir(run, ReferenceEquals(run, self) ? selfCycle : -1L, ut, ships);
            ships.Sort((a, b) => a.NextDockUT != b.NextDockUT ? a.NextDockUT.CompareTo(b.NextDockUT)
                : a.Run.Order != b.Run.Order ? a.Run.Order.CompareTo(b.Run.Order) : a.Cycle.CompareTo(b.Cycle));
            return ships;
        }

        private static void AddShipsInTheAir(
            LoopRouteRun run, long withoutCycle, double ut, List<ShipInTheAir> ships)
        {
            Route route = run.Route;
            double leftBy = Math.Min(ut, route.LaunchesCheckedUT);
            long newest = NewestLaunchAt(run.Unit, leftBy);
            if (newest < 0)
                return;
            // An armed pause lets the runs under way be the last, or else the next one.
            bool openOnly = route.PauseAfterCurrentCycle && HasOpenRuns(route);
            for (long cycle = Math.Max(0L, newest - MaxShipsInTheAirPerRoute + 1); cycle <= newest + 1; cycle++)
            {
                int stop = FirstStopAhead(run, cycle);
                double launchUT = run.Unit.Launches.LaunchUT(cycle);
                int open = IndexOfOpenRun(route, cycle);
                if (stop < 0 || run.Unit.Launches.LeavesOut(cycle) || (openOnly && open < 0) || !(launchUT <= leftBy + LaunchToleranceSeconds)
                    || run.Unit.Launches.EndUT(cycle) < ut - 1.0)
                    continue;
                if (cycle != withoutCycle && IsStillToFly(run, cycle) && !IsHeldLaunch(route, run.Unit, cycle))
                    ships.Add(new ShipInTheAir
                    {
                        Run = run,
                        Cycle = cycle,
                        LaunchUT = launchUT,
                        FirstStop = stop,
                        CycleId = open < 0 ? null : route.OpenRuns[open].CycleId,
                        NextDockUT = launchUT + route.Stops[stop].RecordedDockUT - run.Unit.SpanStartUT,
                    });
                if (route.PauseAfterCurrentCycle && !openOnly)
                    break;
            }
        }

        /// <summary>Test seam: the runs of one route that are in the air at <paramref name="ut"/>.</summary>
        internal static List<long> CyclesInTheAirForTesting(
            Route route, GhostPlaybackLogic.LoopUnit unit, double ut)
        {
            var ships = new List<ShipInTheAir>();
            AddShipsInTheAir(new LoopRouteRun { Route = route, Unit = unit, NResidual = 1 }, -1L, ut, ships);
            return ships.ConvertAll(ship => ship.Cycle);
        }

        private static long HighestFiredCycle(Route route)
        {
            long highest = -1L;
            foreach (RouteStop stop in route.Stops)
                if (stop != null)
                    highest = Math.Max(highest, stop.LastFiredCycleIndex);
            return highest;
        }

        /// <summary>
        /// The room that the ships under way at <paramref name="launchUT"/> will fill on the vessels the
        /// launching run delivers to: each at its own forecast, in the order they arrive, the later ones
        /// with the room the earlier ones leave. A ship that has loaded brings what its rows say is
        /// aboard. One that has not reached its first stop counts only while its own checks pass, so a
        /// route that waits for its source or its partner does not keep others from a station it will
        /// not reach.
        /// </summary>
        private static RouteRoomClaims ClaimsUnderWay(
            LoopRouteRun self, long selfCycle, double launchUT, IRouteRuntimeEnvironment env, out int ships) =>
            ClaimsToward(DeliveryVessels(self, env), self, selfCycle, launchUT, env, askKept: true, out ships);

        // The same for the vessels mine. askKept as in WillFly.
        private static RouteRoomClaims ClaimsToward(
            HashSet<uint> mine, LoopRouteRun self, long selfCycle, double launchUT, IRouteRuntimeEnvironment env,
            bool askKept, out int ships)
        {
            var claims = new RouteRoomClaims();
            ships = 0;
            if (mine.Count == 0)
                return claims;
            foreach (ShipInTheAir ship in ShipsInTheAir(self, selfCycle, launchUT,
                         run => DeliveryVessels(run, env).Overlaps(mine)))
            {
                if (!ship.Dispatched && !WillFly(ship, launchUT, env, claims, orFull: true, askKept, out _))
                    continue;
                ships++;
                RouteRunRoomReader.ClaimDeliveries(ship.Run.Route,
                    ForecastOf(ship, env, claims), env, claims, "under-way");
            }
            return claims;
        }

        private static RouteRunForecast ForecastOf(
            ShipInTheAir ship, IRouteRuntimeEnvironment env, RouteRoomClaims claims)
        {
            Route route = ship.Run.Route;
            RouteRunCargo cargo = ship.Dispatched
                ? RouteRunCargo.FromRows(route, ship.CycleId, RouteEventLog.RowsForCycle(route.Id, ship.CycleId))
                : RouteRunCargo.NewRun(route);
            return RouteRunRoomReader.Forecast(
                route, cargo, ship.Dispatched ? ship.FirstStop : 0, env, "under-way", claims);
        }

        // Whether a ship that has not loaded yet would pass its checks now, with the room that the ships before
        // it leave (claims) and the propellant it burns to circle, which comes back in fuel. A full
        // destination is no reason against counting it for its stop's room, which is what is being worked out.
        // A route whose check throws is not counted: it must not stop the others. askKept: also whether a depot on
        // its way keeps the cargo for a more important route; that answer asks for the ships on their way itself.
        private static bool WillFly(
            ShipInTheAir ship, double ut, IRouteRuntimeEnvironment env, RouteRoomClaims claims, bool orFull,
            bool askKept, out Dictionary<string, double> fuel)
        {
            Route route = ship.Run.Route;
            RouteRoomClaims claimsBefore = route.PendingRoomClaims;
            Dictionary<string, double> fuelBefore = route.PendingCirclingFuel;
            fuel = null;
            try
            {
                route.PendingRoomClaims = claims;
                route.PendingCirclingFuel = RouteCirclingFuel.ForRun(route, ship.Run.Unit, ship.Cycle, ahead: true);
                RouteDispatchEvaluator.EligibilityFailureKind kind =
                    RouteDispatchEvaluator.CheckEligibility(route, ut, env).Kind;
                fuel = route.PendingCirclingFuel;
                if (kind != RouteDispatchEvaluator.EligibilityFailureKind.None
                    && !(orFull && kind == RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull))
                    return false;
                List<KeptDepot> kept = askKept ? ReadKeptCargo(ship.Run, ship.Cycle, ut, env, atLaunch: false) : null;
                return kept == null || AskKeptCargo(kept, route, NextCycleId(route),
                    RouteRunRoomReader.Forecast(route, RouteRunCargo.NewRun(route), 0, env, "under-way"), ut, env).Eligible;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "ship-under-way-" + route.Id,
                    $"LaunchCheck: route {ShortIdForLog(route)} cycle={ship.Cycle.ToString(IC)} threw " +
                    $"{ex.GetType().Name} as a ship under way: {ex.Message} - not counted", 60.0);
                return false;
            }
            finally
            {
                route.PendingRoomClaims = claimsBefore;
                route.PendingCirclingFuel = fuelBefore;
            }
        }

        // Read once per tick: resolving an endpoint can walk every vessel.
        private static HashSet<uint> DeliveryVessels(LoopRouteRun run, IRouteRuntimeEnvironment env)
        {
            if (run.DeliveryVessels != null)
                return run.DeliveryVessels;
            run.DeliveryVessels = new HashSet<uint>();
            foreach (RouteStop stop in run.Route.Stops)
                if (stop != null && HasCargo(stop.DeliveryManifest, stop.InventoryDeliveryManifest)
                    && TryResolvePid(stop.Endpoint, env, out uint pid))
                    run.DeliveryVessels.Add(pid);
            return run.DeliveryVessels;
        }

        private static HashSet<uint> SourceVessels(LoopRouteRun run, IRouteRuntimeEnvironment env)
        {
            if (run.SourceVessels != null)
                return run.SourceVessels;
            run.SourceVessels = new HashSet<uint>();
            if (RouteRunCargo.OriginPays(run.Route) && TryResolvePid(run.Route.Origin, env, out uint origin))
                run.SourceVessels.Add(origin);
            foreach (RouteStop stop in run.Route.Stops)
                if (stop != null && HasCargo(stop.PickupManifest, stop.InventoryPickupManifest)
                    && TryResolvePid(stop.Endpoint, env, out uint pid))
                    run.SourceVessels.Add(pid);
            return run.SourceVessels;
        }

        private static bool TryResolvePid(RouteEndpoint endpoint, IRouteRuntimeEnvironment env, out uint pid)
        {
            pid = 0u;
            try
            {
                if (env != null && env.TryResolveEndpointVessel(endpoint, out Vessel vessel, out _) && vessel != null)
                    pid = vessel.persistentId;
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited(Tag, "launch-endpoint-resolve",
                    $"LaunchCheck: endpoint resolve threw {ex.GetType().Name}: {ex.Message} - not counted");
            }
            return pid != 0u;
        }

        /// <summary>
        /// Reserves, for the check of the run <paramref name="cycle"/> that loads at
        /// <paramref name="runUT"/>, what the ships that left before it will take from the same sources
        /// and have not loaded yet, so a ship that left later and arrives first does not take an earlier
        /// one's cargo: what its stops still have room for when it docks, and what it burns to circle. A
        /// ship that has loaded holds its later payments itself (<see cref="ReserveCycleEscrow"/>). What was
        /// reserved is added to <paramref name="reserved"/>, which the caller drops right after the check.
        /// At a depot on its way a ship holds nothing against a more important run that asks, while a more
        /// important ship holds its load there whenever it left (design 6.5 rule 9).
        /// </summary>
        private static void ReserveForEarlierShips(
            LoopRouteRun self, long cycle, double runUT, IRouteRuntimeEnvironment env,
            List<KeyValuePair<string, string>> reserved)
        {
            HashSet<uint> mine = SourceVessels(self, env);
            if (mine.Count == 0)
                return;
            double launchUT = self.Unit.Launches.LaunchUT(cycle);
            int number = self.Route.DispatchPriority;
            HashSet<uint> onMyWay = null;
            bool LeftBefore(ShipInTheAir ship) =>
                ship.LaunchUT < launchUT || (ship.LaunchUT == launchUT && ship.Run.Order < self.Order);
            bool LoadsBefore(ShipInTheAir ship) => !ship.Dispatched && (LeftBefore(ship)
                ? SourceVessels(ship.Run, env).Overlaps(mine)
                : ship.Run.Route.DispatchPriority < number && SourceVessels(ship.Run, env).Overlaps(
                    onMyWay ?? (onMyWay = DepotsOnTheWay(self, env))));
            List<ShipInTheAir> ships = ShipsInTheAir(self, cycle, runUT, run => true);
            var stations = new HashSet<uint>();
            foreach (ShipInTheAir ship in ships)
                if (LoadsBefore(ship))
                    stations.UnionWith(DeliveryVessels(ship.Run, env));
            if (stations.Count == 0)
                return;

            // In the order they dock, each with the room the ones before it leave.
            var claims = new RouteRoomClaims();
            var loading = new List<KeyValuePair<ShipInTheAir, RouteRoomClaims>>();
            foreach (ShipInTheAir ship in ships)
            {
                bool loads = LoadsBefore(ship);
                if (!loads && !DeliveryVessels(ship.Run, env).Overlaps(stations))
                    continue;
                if (!ship.Dispatched && !WillFly(ship, runUT, env, claims, orFull: false, askKept: false, out _))
                    continue;
                // A load kept at a depot on its way may stop it there, so it fills no station then; what its start
                // depot promised it stays promised until it is there.
                if (loads)
                    loading.Add(new KeyValuePair<ShipInTheAir, RouteRoomClaims>(ship, claims.Copy()));
                if (!ship.Dispatched && MoreImportantRoutes(ship.Run.Route) != null
                    && !WillFly(ship, runUT, env, claims, orFull: false, askKept: true, out _))
                    continue;
                RouteRunRoomReader.ClaimDeliveries(ship.Run.Route,
                    ForecastOf(ship, env, claims), env, claims, "loads-before");
            }

            // In the order they left, each with the cargo the ones before it leave.
            loading.Sort((a, b) => a.Key.LaunchUT != b.Key.LaunchUT ? a.Key.LaunchUT.CompareTo(b.Key.LaunchUT)
                : a.Key.Run.Order.CompareTo(b.Key.Run.Order));
            foreach (KeyValuePair<ShipInTheAir, RouteRoomClaims> entry in loading)
            {
                ShipInTheAir ship = entry.Key;
                if (!WillFly(ship, runUT, env, entry.Value, orFull: false, askKept: false, out Dictionary<string, double> fuel))
                    continue;
                Route route = ship.Run.Route;
                bool lessImportant = route.DispatchPriority > number;
                List<KeyValuePair<uint, RouteCargoAmounts>> takes = TakesFromSources(route,
                    ForecastOf(ship, env, entry.Value), stop => !lessImportant || LoadsAtItsStart(route, stop, env), env, out _);
                if (takes != null && fuel != null && TryResolvePid(route.Origin, env, out uint origin))
                    takes.Add(new KeyValuePair<uint, RouteCargoAmounts>(origin, new RouteCargoAmounts().With(fuel)));
                if (!LeftBefore(ship))
                    takes?.RemoveAll(take => !onMyWay.Contains(take.Key));
                if (takes == null || takes.Count == 0)
                    continue;
                string runId = "in-the-air-" + ship.Cycle.ToString(IC);
                reserved.Add(new KeyValuePair<string, string>(route.Id, runId));
                Reserve(route.Id, runId, takes, out _);
            }
        }

        private static void DropEarlierShips(List<KeyValuePair<string, string>> reserved)
        {
            for (int i = 0; i < reserved.Count; i++)
                RouteStore.DropRouteEscrow(reserved[i].Key, reservedAgain: true, runId: reserved[i].Value);
        }
    }
}
