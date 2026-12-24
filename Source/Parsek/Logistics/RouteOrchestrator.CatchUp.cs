using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Parsek.Logistics
{
    // Warp catch-up step 2 (docs/dev/plans/plan-route-warp-catch-up.md 4.3 / 4.4): the tick's run
    // queue. Every run a route would have flown while time passed is flown, in time order across
    // all routes, whatever the warp speed (owner ruling R1, 2026-12-16), with a per-tick budget
    // and the rest carried to the next tick.
    internal static partial class RouteOrchestrator
    {
        /// <summary>Most windows one tick flies before it carries the rest over (plan 4.4).</summary>
        internal const int CatchUpMaxWindowsPerTick = 64;

        /// <summary>Wall-clock budget of one tick's run queue, in milliseconds (plan 4.4).</summary>
        internal const double CatchUpTimeBudgetMs = 4.0;

        /// <summary>Most windows one tick flies while a Parsek time jump's backlog drains (R7).</summary>
        internal const int CatchUpJumpMaxWindowsPerTick = 4096;

        /// <summary>Wall-clock budget per tick while a Parsek time jump's backlog drains (R7).</summary>
        internal const double CatchUpJumpTimeBudgetMs = 250.0;

        // Stable rate-limit keys of the per-tick summary lines (one line per key per 5 s).
        private const string CatchUpSummaryLogKey = "route-catch-up-summary";
        private const string CatchUpBudgetHitLogKey = "route-catch-up-budget-hit";

        /// <summary>
        /// Game seconds a ghost-driving route may go without a resolvable loop unit before the
        /// time without one is written off (a cursor seed, plan 4.2). Shorter gaps, such as the
        /// first frames after a load while the backing mission is built, keep every owed run:
        /// a save written in the middle of a backlog must continue that backlog after its load.
        /// </summary>
        internal const double NoLoopUnitSeedGraceSeconds = 60.0;

        /// <summary>
        /// The game clock's rate (1 = real time), handed in by the scenario before every tick: the
        /// runs flown while it is above 1 belong to one catch-up
        /// (<see cref="RouteEventLog.BeginCatchUp"/>). 1 in a test that does not set it.
        /// </summary>
        private static double clockRate = 1.0;

        /// <summary>Hands in the game clock's rate for the next tick.</summary>
        internal static void SetClockRate(double rate)
        {
            clockRate = rate;
        }

        // The pooled per-route run states of the tick (one per loop route; reused every tick).
        private static readonly List<LoopRouteRun> loopRunPool = new List<LoopRouteRun>();

        // True when the last tick left owed windows behind (budget hit): the scenario then
        // ticks every Update instead of once per second of game time until it drains.
        private static bool catchUpBacklogOpen;

        // True from a Parsek time jump until a tick leaves nothing owed: the raised budget.
        private static bool timeJumpDrainPending;

        // Route id -> the UT its first tick without a loop unit ran at (cleared when a unit
        // resolves, the route stops running, or the routes are loaded).
        private static readonly Dictionary<string, double> noLoopUnitSinceUT =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>
        /// Test seam: the milliseconds the run queue has spent so far, read between windows.
        /// Null in production (a <see cref="Stopwatch"/> timestamp). An xUnit fixture whose
        /// ticks fly several windows installs a clock that never advances
        /// (<see cref="FreezeCatchUpClockForTesting"/>), so its window count alone decides
        /// where a tick stops. The test reset and every route load null it, so an in-game
        /// test that resets the route store never leaves the live game without its budget.
        /// </summary>
        internal static Func<double> CatchUpElapsedMsForTesting;

        /// <summary>
        /// True while windows are owed that a tick's budget carried over, or a Parsek time
        /// jump's backlog is not yet drained. The scenario ticks every Update while it holds
        /// (<see cref="CurrentTickIntervalSec"/>).
        /// </summary>
        internal static bool HasOpenCatchUpBacklog => catchUpBacklogOpen || timeJumpDrainPending;

        /// <summary>
        /// The game-time interval the scenario paces route ticks at: one second
        /// (<see cref="TickIntervalSec"/>), or every Update while a catch-up backlog is open,
        /// so carried-over runs land within frames rather than one budget per game second.
        /// </summary>
        internal static double CurrentTickIntervalSec => HasOpenCatchUpBacklog ? 0.0 : TickIntervalSec;

        /// <summary>
        /// A Parsek time jump just moved the clock (owner ruling R7: it delivers every run in
        /// the skipped time, the same as a warp). The ticks that follow run under the raised
        /// budget until the jump's backlog is drained, so the runs land in the first frames
        /// after the jump. Called by both jump paths right after the clock is set.
        /// </summary>
        internal static void NoteTimeJump(string jumpKind, double fromUT, double toUT)
        {
            timeJumpDrainPending = true;
            ParsekLog.Info(Tag,
                $"Route catch-up: time jump {jumpKind ?? "<none>"} from ut={fromUT.ToString("R", IC)} " +
                $"to ut={toUT.ToString("R", IC)} - every run in the skipped time is owed; raised budget " +
                $"({CatchUpJumpMaxWindowsPerTick.ToString(IC)} windows, " +
                $"{CatchUpJumpTimeBudgetMs.ToString("R", IC)} ms per tick) until drained");
        }

        /// <summary>
        /// Drops the catch-up's session state when the routes are loaded from a save: the
        /// no-unit stretches belong to the routes before the load, and the loaded cursors say
        /// themselves what is owed (a saved backlog is recomputed, never stored).
        /// </summary>
        internal static void ResetCatchUpSessionState(string reason)
        {
            int noUnit = noLoopUnitSinceUT.Count;
            bool hadBacklog = catchUpBacklogOpen;
            bool hadJump = timeJumpDrainPending;
            bool hadClockOverride = CatchUpElapsedMsForTesting != null;
            noLoopUnitSinceUT.Clear();
            catchUpBacklogOpen = false;
            timeJumpDrainPending = false;
            CatchUpElapsedMsForTesting = null;
            if (noUnit > 0 || hadBacklog || hadJump || hadClockOverride)
            {
                ParsekLog.Verbose(Tag,
                    $"Route catch-up: session state reset ({reason ?? "<none>"}) noUnitRoutes={noUnit.ToString(IC)} " +
                    $"backlog={(hadBacklog ? "1" : "0")} jumpDrain={(hadJump ? "1" : "0")}" +
                    (hadClockOverride ? " clockOverride=cleared" : ""));
            }
        }

        /// <summary>
        /// The tick found no committed route: nothing can be owed, so an open backlog and a
        /// time jump's raised budget end (the scenario then paces ticks at one second again).
        /// </summary>
        internal static void CloseCatchUpBacklogWithNoRoutes(double currentUT)
        {
            RouteEventLog.EndCatchUp("no routes");
            if (!catchUpBacklogOpen && !timeJumpDrainPending)
                return;
            bool hadBacklog = catchUpBacklogOpen;
            bool hadJump = timeJumpDrainPending;
            catchUpBacklogOpen = false;
            timeJumpDrainPending = false;
            ParsekLog.Verbose(Tag,
                $"Route catch-up: no committed routes at ut={currentUT.ToString("R", IC)} - " +
                $"backlog closed (backlog={(hadBacklog ? "1" : "0")} jumpDrain={(hadJump ? "1" : "0")})");
        }

        /// <summary>
        /// Test isolation (RouteStore.ResetForTesting, which in-game tests call inside KSP too):
        /// the session state, and the elapsed-time clock back to the live one.
        /// </summary>
        internal static void ResetCatchUpStateForTesting()
        {
            clockRate = 1.0;
            noLoopUnitSinceUT.Clear();
            catchUpBacklogOpen = false;
            timeJumpDrainPending = false;
            CatchUpElapsedMsForTesting = null;
            for (int i = 0; i < loopRunPool.Count; i++)
                loopRunPool[i].Clear();
        }

        /// <summary>
        /// xUnit only: an elapsed-time clock that never advances, so the window count alone
        /// decides where a tick stops (a slow test host never cuts a tick short). Install it
        /// after <c>RouteStore.ResetForTesting</c>, which clears it.
        /// </summary>
        internal static void FreezeCatchUpClockForTesting()
        {
            CatchUpElapsedMsForTesting = () => 0.0;
        }

        /// <summary>
        /// In-game tests whose one tick must fly several windows: the production tick under a
        /// clock that never advances for that call only (a first-call JIT inside KSP can spend
        /// the 4 ms budget on one window), the live clock restored after it whatever happens.
        /// </summary>
        internal static void TickWithFrozenCatchUpClockForTesting(double currentUT)
        {
            FreezeCatchUpClockForTesting();
            try
            {
                Tick(currentUT);
            }
            finally
            {
                CatchUpElapsedMsForTesting = null;
            }
        }

        private static LoopRouteRun RentLoopRouteRun(int index)
        {
            while (loopRunPool.Count <= index)
                loopRunPool.Add(new LoopRouteRun());
            return loopRunPool[index];
        }

        /// <summary>
        /// A tick found no loop unit for a ghost-driving route. The first such tick starts a
        /// stretch; once it has lasted <see cref="NoLoopUnitSeedGraceSeconds"/> of game time the
        /// route asks for a cursor seed (plan 4.2, kind 2), so the time without a unit owes no
        /// backlog when the unit comes back. A short stretch (a frame after a load) asks for
        /// nothing and loses no owed run (open point "no unit after a load", Appendix B).
        /// </summary>
        internal static void NoteNoLoopUnit(Route route, double currentUT)
        {
            if (route == null)
                return;
            string id = route.Id ?? string.Empty;
            if (!noLoopUnitSinceUT.TryGetValue(id, out double since) || currentUT < since)
            {
                noLoopUnitSinceUT[id] = currentUT;
                return;
            }
            if (currentUT - since >= NoLoopUnitSeedGraceSeconds)
                MarkCursorSeedPending(route, "no-loop-unit");
        }

        /// <summary>The route has a unit again (or stopped running): its no-unit stretch ends.</summary>
        internal static void ForgetNoLoopUnit(Route route)
        {
            if (route != null && noLoopUnitSinceUT.Count > 0)
                noLoopUnitSinceUT.Remove(route.Id ?? string.Empty);
        }

        /// <summary>
        /// True while a multi-stop loop route has a cycle UNDER WAY: its dispatch is in the
        /// event log (the cycle <c>cycle-{Completed+Skipped}</c> was debited at its first window)
        /// and some of its stops are still to fire. A single-stop run is flown in one window and
        /// is never under way; <see cref="RouteStatus.InTransit"/> belongs to the legacy
        /// self-timer path, which a loop route never takes.
        /// </summary>
        internal static bool IsLoopCycleUnderWay(Route route)
        {
            if (route == null || route.Stops == null || route.Stops.Count < 2)
                return false;
            long lowest = long.MaxValue;
            long highest = long.MinValue;
            for (int i = 0; i < route.Stops.Count; i++)
            {
                RouteStop s = route.Stops[i];
                if (s == null)
                    continue;
                if (s.LastFiredCycleIndex < lowest) lowest = s.LastFiredCycleIndex;
                if (s.LastFiredCycleIndex > highest) highest = s.LastFiredCycleIndex;
            }
            if (highest <= lowest || highest <= route.LastObservedLoopCycleIndex)
                return false;
            string cycleId = "cycle-" + (route.CompletedCycles + route.SkippedCycles).ToString(IC);
            return IsDispatchAlreadyLogged(route.Id, cycleId, 0);
        }

        /// <summary>
        /// Applies a pending cursor seed (<see cref="SeedPendingCursors"/>) unless a run is under
        /// way (<see cref="IsLoopCycleUnderWay"/>): that run was dispatched and debited before the
        /// reset, so its remaining windows are flown first and the seed waits until it is done
        /// (open points "Send once mid-run" and "source recovery mid-run", Appendix B). The
        /// queue asks again after every window, so the seed lands in the same tick as the
        /// run's last window. Returns true when the seed was applied.
        /// </summary>
        internal static bool TrySeedPendingCursors(
            Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            if (route == null || !route.CursorSeedPending)
                return false;
            if (IsLoopCycleUnderWay(route))
            {
                ParsekLog.VerboseRateLimited(Tag, "seed-deferred-" + route.Id,
                    $"Route cursor seed: route {ShortIdForLog(route)} seed deferred - a run is under way " +
                    $"(cycle-{(route.CompletedCycles + route.SkippedCycles).ToString(IC)} " +
                    $"lastObserved={route.LastObservedLoopCycleIndex.ToString(IC)}) at ut={currentUT.ToString("R", IC)}",
                    5.0);
                return false;
            }
            return SeedPendingCursors(route, unit, currentUT);
        }

        private static double CatchUpElapsedMs(long startTimestamp)
        {
            Func<double> clock = CatchUpElapsedMsForTesting;
            if (clock != null)
                return clock();
            return (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;
        }

        // The earliest window of all routes; at one instant the tick order decides.
        private static LoopRouteRun NextRunToDock(int runCount)
        {
            LoopRouteRun first = null;
            for (int i = 0; i < runCount; i++)
            {
                LoopRouteRun run = loopRunPool[i];
                if (run.HasWindow && (first == null || run.Window.InstantUT < first.Window.InstantUT
                        || (run.Window.InstantUT == first.Window.InstantUT && run.Order < first.Order)))
                    first = run;
            }
            return first;
        }

        // Empties the pool after the queue. Returns how many routes the budget left something to do; with none,
        // the tanks are those of now, and the launches just ahead are looked at for the scenes.
        private static int CloseRunPool(int runCount, double currentUT, IRouteRuntimeEnvironment env)
        {
            int carried = 0;
            for (int i = 0; i < runCount; i++)
                if (loopRunPool[i].HasWindow || loopRunPool[i].HasLaunch)
                    carried++;
            for (int i = 0; i < runCount && carried == 0; i++)
                LookAtNextLaunch(loopRunPool[i], currentUT, env);
            for (int i = 0; i < runCount; i++)
                loopRunPool[i].Clear();
            return carried;
        }

        /// <summary>
        /// The tick's run queue (plan 4.3 steps 1-3). Each prepared loop route offers the
        /// earliest window it owes (<see cref="NextOwedWindow"/>); the queue flies the earliest
        /// window of all, keyed by (instant, tick order), with today's per-run code at the
        /// window's instant, then asks that route for its next window. It stops when nothing is
        /// owed or the budget (<see cref="CatchUpMaxWindowsPerTick"/> windows,
        /// <see cref="CatchUpTimeBudgetMs"/>; raised after a Parsek time jump) is spent; what is
        /// left stays owed in the cursors and the next tick continues from the earliest window,
        /// so nothing is dropped and a save in between keeps the backlog. One window or
        /// launch check always runs. The launches the clock has passed are checked in between
        /// (<see cref="CheckLaunch"/>), each before the first dock after it.
        /// </summary>
        private static void RunLoopRouteQueue(
            int runCount, double currentUT, IRouteRuntimeEnvironment env,
            ref int dispatched, ref int transitioned, ref int skipped, ref int errored)
        {
            // Time ran faster than 1x up to this tick (a warp, a time jump, or runs a budget carried
            // over): its runs belong to one catch-up. The first tick at 1x that leaves nothing
            // owed still flies the warp's last runs, so the catch-up closes after it.
            bool clockFast = clockRate > 1.0 || timeJumpDrainPending || catchUpBacklogOpen;
            if (clockFast)
                RouteEventLog.BeginCatchUp(currentUT);
            bool jumpDrain = timeJumpDrainPending;
            int maxWindows = jumpDrain ? CatchUpJumpMaxWindowsPerTick : CatchUpMaxWindowsPerTick;
            double budgetMs = jumpDrain ? CatchUpJumpTimeBudgetMs : CatchUpTimeBudgetMs;
            long start = Stopwatch.GetTimestamp();

            for (int i = 0; i < runCount; i++)
            {
                LoopRouteRun run = loopRunPool[i];
                run.HasWindow = NextOwedWindow(run.Route, run.Unit, run.ClockUT, out run.Window);
                if (!run.HasWindow)
                {
                    skipped++;
                    LogNoOwedWindow(run, currentUT);
                }
            }

            int flown = 0;
            int launches = 0;
            int held = 0;
            int routesFlown = 0;
            double firstRunUT = double.NaN;
            double lastRunUT = double.NaN;
            bool budgetHit = false;
            while (true)
            {
                LoopRouteRun best = NextRunToDock(runCount);
                // A dock at the instant of a launch comes first: that ship finds the station as filled.
                LoopRouteRun leaving = NextRunToLaunch(runCount);
                if (leaving != null && (best == null || leaving.LaunchUT < best.Window.InstantUT))
                {
                    if ((flown > 0 || launches > 0) && CatchUpElapsedMs(start) >= budgetMs)
                    {
                        budgetHit = true;
                        break;
                    }
                    launches++;
                    LaunchNext(leaving, currentUT, env, ref errored);
                    continue;
                }
                if (best == null)
                    break;
                if (flown > 0 && (flown >= maxWindows || CatchUpElapsedMs(start) >= budgetMs))
                {
                    budgetHit = true;
                    break;
                }

                OwedWindow window = best.Window;
                Route route = best.Route;
                WindowOutcome outcome;
                RouteEventLog.BeginRunStamp(route.Id, window.InstantUT);
                try
                {
                    outcome = route.Stops != null && route.Stops.Count > 1
                        ? FlyMultiStopWindow(best, window, currentUT, env,
                            ref dispatched, ref transitioned, ref skipped)
                        : FlySingleStopWindow(best, window, currentUT, env,
                            ref dispatched, ref transitioned, ref skipped);
                }
                catch (Exception ex)
                {
                    errored++;
                    best.HasWindow = false;
                    best.HasLaunch = false;
                    ParsekLog.Error(Tag,
                        $"Tick: route {ShortIdForLog(route)} threw {ex.GetType().Name} flying window " +
                        $"cycle={window.Cycle.ToString(IC)} stop={window.StopIndex.ToString(IC)}: {ex.Message}");
                    continue;
                }
                finally
                {
                    RouteEventLog.EndRunStamp();
                }
                if (RouteEventLog.IsCatchUpOpen)
                    RouteEventLog.FoldFinishedRun(route.Id,
                        "cycle-" + (route.CompletedCycles + route.SkippedCycles).ToString(IC));

                flown++;
                if (best.Flown == 0)
                    routesFlown++;
                best.Flown++;
                if (outcome == WindowOutcome.Held)
                    held++;
                if (double.IsNaN(firstRunUT))
                    firstRunUT = window.InstantUT;
                lastRunUT = window.InstantUT;

                // A window that paused the route (an armed Send once / pause after this cycle)
                // or lost its endpoint takes it out of running: its remaining windows wait,
                // exactly as at 1x, where they would come in later ticks.
                if (!RouteStatusPolicy.GhostDriving(route.Status))
                {
                    best.HasWindow = false;
                    best.HasLaunch = false;
                    bool multi = route.Stops != null && route.Stops.Count > 1;
                    ParsekLog.Info(Tag,
                        $"LoopRoute{(multi ? "(multi)" : "")}: route {ShortIdForLog(route)} left ghost-driving " +
                        $"(status={route.Status}) after window cycle={window.Cycle.ToString(IC)} " +
                        $"stop={window.StopIndex.ToString(IC)} runUT={window.InstantUT.ToString("R", IC)} " +
                        "- no further windows for it this tick");
                    continue;
                }

                // A run under way may just have finished: a deferred seed applies now, before
                // the route's next window is asked for. Where the change that asked for it owes the
                // windows after it, they are flown at any warp: the seed lands where the run ended.
                TrySeedPendingCursors(route, best.Unit, double.IsNaN(route.CursorSeedFromUT) ? best.ClockUT
                    : Math.Min(best.ClockUT, Math.Max(window.InstantUT, route.CursorSeedFromUT)));
                best.HasWindow = NextOwedWindow(route, best.Unit, best.ClockUT, out best.Window);
                best.HasLaunch = NextLaunchToCheck(best);
                // The last window of an earlier clock: the route goes on with today's in this tick.
                if (!best.HasWindow && best.ClockUT < currentUT
                    && PrepareLoopRoute(route, currentUT, best.Order, best, ref skipped))
                    best.HasWindow = NextOwedWindow(route, best.Unit, best.ClockUT, out best.Window);
            }

            int carried = CloseRunPool(runCount, currentUT, env);

            catchUpBacklogOpen = carried > 0;
            if (!clockFast && carried == 0)
                RouteEventLog.EndCatchUp("clock at 1x");
            if (jumpDrain && carried == 0)
            {
                timeJumpDrainPending = false;
                ParsekLog.Info(Tag,
                    $"Route catch-up: time jump backlog drained at ut={currentUT.ToString("R", IC)} " +
                    $"(last tick flew {flown.ToString(IC)} window(s))");
            }

            if (flown == 0)
                return;
            // One summary per tick that flew windows (plan 4.9), rate-limited: a backlog ticks
            // every Update. Each run's own FIRED / BLOCKED line stays; the summary is Info only
            // for a tick that flew several windows (a real catch-up), Verbose otherwise.
            double ms = CatchUpElapsedMs(start);
            string summary =
                $"Route catch-up: flew {flown.ToString(IC)} window(s) for {routesFlown.ToString(IC)} route(s) " +
                $"ut={currentUT.ToString("R", IC)} first={firstRunUT.ToString("R", IC)} " +
                $"last={lastRunUT.ToString("R", IC)} held={held.ToString(IC)} carried={carried.ToString(IC)} " +
                $"budget={(budgetHit ? "hit" : "ok")} ms={ms.ToString("F2", IC)} launches={launches.ToString(IC)}" +
                (jumpDrain ? " jump=1" : "");
            if (flown > 1)
                ParsekLog.InfoRateLimited(Tag, CatchUpSummaryLogKey, summary, 5.0);
            else
                ParsekLog.VerboseRateLimited(Tag, CatchUpSummaryLogKey, summary, 5.0);
            if (budgetHit)
            {
                ParsekLog.VerboseRateLimited(Tag, CatchUpBudgetHitLogKey,
                    $"Route catch-up: budget hit after {flown.ToString(IC)} window(s) " +
                    $"(max {maxWindows.ToString(IC)}, {budgetMs.ToString("R", IC)} ms); " +
                    $"{carried.ToString(IC)} route(s) carry owed windows to the next tick", 5.0);
            }
        }
    }
}
