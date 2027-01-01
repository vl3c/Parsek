using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Parsek.Logistics;

namespace Parsek
{
    /// <summary>
    /// The warp to a supply route's next run (docs/parsek-logistics-supply-routes-design.md, "Warp to
    /// next..."; owner request 2027-01-01): a real rails warp on the rewatch jump's own drive
    /// (<see cref="RewatchJumpDrive.DecideTick"/>: the climb, the slowdown rung by rung, the player's warp
    /// keys and controls taking over), in every scene the Logistics window opens in. The target is the next
    /// launch <see cref="RouteOrchestrator.TryGetNextLaunchUT"/> names, read again while it warps, or an
    /// earlier stop of <see cref="RouteRunWarpPlanner"/>. It moves the clock as the player's own warp does and
    /// writes nothing into a save. Ticked by <c>ParsekScenario.Update</c>; a press waits for that tick.
    /// </summary>
    internal static class RouteRunWarp
    {
        internal const string Tag = "RouteWarp";

        /// <summary>Real seconds between two reads of the next launch, the alarms and the maneuvers while it warps.</summary>
        internal const double ReplanRealSeconds = 0.5;
        /// <summary>Real seconds after which a rate stock granted lower than asked is asked again: its limit
        /// rises as the ship climbs.</summary>
        internal const double LowerRateReaskRealSeconds = 2.0;
        /// <summary>Real seconds at 1x with a higher rate asked for after which the warp gives up.</summary>
        internal const double StockRefusalRealSeconds = 5.0;
        /// <summary>Reads in a row that find no next launch before the warp ends: a launch list may be worked
        /// out again in between.</summary>
        internal const int LaunchMissesAllowed = 4;
        /// <summary>Game seconds past the target that only a clock set forward by something else explains.</summary>
        internal const double ClockJumpSeconds = 30.0;
        /// <summary>Real seconds a reading of the player's ship serves the button for.</summary>
        internal const float ShipCacheRealSeconds = 1f;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        // A press waiting for the next tick.
        private static string pendingRouteId;
        private static bool pendingStop;

        // The running warp.
        private static bool running;
        private static string routeId;
        private static string routeName;
        private static RouteRunWarpPlan plan;
        private static RouteRunWarpShip ship;
        private static double launchUT;
        private static double fromUT;
        // The scenario module the warp was started under: a load of any kind makes a new one.
        private static object host;
        private static int launchMisses;
        private static double startReal;
        private static double nextPlanReal;
        private static int lastApplied;
        private static int lastRequested;
        private static bool reaskPending;
        private static double lastRateEventReal;
        private static double heldAt1xSinceReal;
        private static double maxRate;
        private static string playerControl;

        // The button's reading of the player's ship.
        private static RouteRunWarpShip cachedShip;
        private static float cachedShipReal;

        // Stock's private TimeWarp.setMode(Modes), for a ship left in physics warp mode.
        private static MethodInfo stockSetMode;

        /// <summary>Test seam: the player's own ship (null = the flight's).</summary>
        internal static Func<double, RouteRunWarpShip> ShipForTesting;
        /// <summary>Test seam: the alarm on the way (null = the game's alarms).</summary>
        internal static Func<double, double, JumpEnd> AlarmForTesting;
        /// <summary>Test seam: stock's own reason posted for a refused warp (null = the game's).</summary>
        internal static Func<int, bool> AskStockForReasonForTesting;

        internal static bool IsRunning => running;
        internal static string LastEnd { get; private set; }

        static RouteRunWarp()
        {
            InstallHooks();
        }

        internal static void InstallHooks()
        {
            RouteRunWarpHooks.Install(ReadFacts, Press);
        }

        internal static RouteRunWarpFacts ReadFacts(string id)
        {
            double now = RewatchSession.NowUT();
            var facts = new RouteRunWarpFacts { NowUT = now, NextLaunchUT = double.NaN };
            if (string.IsNullOrEmpty(id))
                return facts;
            facts.Running = pendingRouteId != null ? IsSame(pendingRouteId, id)
                : running && !pendingStop && IsSame(routeId, id);
            if (RouteStore.TryGetRoute(id, out Route route)
                && RouteOrchestrator.TryGetNextLaunchUT(route, now, out double next))
            {
                facts.NextLaunchUT = next;
                RouteRunWarpShip s = ReadShipCached(now);
                facts.BlockedReason = RouteRunWarpPlanner.BlockedReason(
                    RouteRunWarpPlanner.Make(now, next, s, ReadAlarm), s, now);
            }
            return facts;
        }

        private static string Press(string id)
        {
            if (!RouteStore.TryGetRoute(id, out Route route))
                return null;
            bool stop = ReadFacts(id).Running;
            pendingRouteId = stop ? null : id;
            pendingStop = stop;
            ParsekLog.Info(Tag, string.Format(ic, "{0} pressed route={1} '{2}' ut={3}: takes effect with the next update",
                stop ? "Stop" : "Warp to next", Short(id), route.Name ?? "", RewatchJumpDrive.FormatUT(RewatchSession.NowUT())));
            return stop ? "stop" : "start";
        }

        private static bool IsSame(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);

        /// <summary>The player used one of stock's warp controls (<c>RewatchJumpWarpControlPatch</c>): the
        /// warp ends with the next tick and the rate is the player's.</summary>
        internal static void NotePlayerWarpControl(string source)
        {
            if (running)
                playerControl = string.IsNullOrEmpty(source) ? "unknown" : source;
        }

        /// <summary>One Update of <paramref name="scenario"/>, in every game scene.</summary>
        internal static void Tick(object scenario)
        {
            if (running && !ReferenceEquals(host, scenario))
                End("load", keepRate: true);
            if (pendingStop)
            {
                pendingStop = false;
                pendingRouteId = null;
                if (running)
                    End("player-stop");
            }
            if (pendingRouteId != null)
            {
                string id = pendingRouteId;
                pendingRouteId = null;
                Start(id, scenario);
            }
            if (running)
                Drive();
        }

        private static void Start(string id, object scenario)
        {
            double now = RewatchSession.NowUT();
            string refusal = null;
            string name = null;
            double next = double.NaN;
            RouteRunWarpShip s = null;
            var made = default(RouteRunWarpPlan);
            if (ReadBlocked(out string blocked))
                refusal = blocked;
            else if (!RouteStore.TryGetRoute(id, out Route route))
                refusal = "route-gone";
            else if (!RouteOrchestrator.TryGetNextLaunchUT(route, now, out next))
                refusal = "no-next-launch";
            else
            {
                s = ReadShip(now);
                made = RouteRunWarpPlanner.Make(now, next, s, ReadAlarm);
                if (s.HasShip && s.StockBlock != null)
                    refusal = "stock-block";
                else if (!RouteRunWarpPlanner.CanStart(made, now))
                    refusal = "too-close-" + made.End;
                name = route.Name;
            }
            if (refusal != null)
            {
                ParsekLog.Info(Tag, string.Format(ic, "Not started route={0} reason={1} ut={2} launchUT={3}",
                    Short(id), refusal, RewatchJumpDrive.FormatUT(now), RewatchJumpDrive.FormatUT(next)));
                return;
            }
            bool retarget = running;
            running = true;
            routeId = id;
            routeName = name;
            host = scenario;
            launchMisses = 0;
            ship = s;
            plan = made;
            launchUT = next;
            fromUT = now;
            playerControl = null;
            double real = RewatchSession.RealNow();
            nextPlanReal = real + ReplanRealSeconds;
            heldAt1xSinceReal = double.NaN;
            if (!retarget)
            {
                startReal = real;
                lastApplied = -1;
                lastRequested = -1;
                reaskPending = false;
                lastRateEventReal = double.NaN;
                maxRate = 1.0;
            }
            bool autoWarp = RewatchSession.TryCancelStockAutoWarp();
            LastEnd = null;
            ParsekLog.Info(Tag, string.Format(ic,
                "Warp {0} route={1} '{2}' launchUT={3} fromUT={4} {5}{6}",
                retarget ? "retarget" : "start", Short(id), routeName ?? "", RewatchJumpDrive.FormatUT(launchUT),
                RewatchJumpDrive.FormatUT(now), DescribePlan(), autoWarp ? " (stock's warp-to cancelled)" : ""));
            ParsekLog.ScreenMessage(RouteRunWarpPlanner.StartMessage(routeName,
                ParsekTimeFormat.FormatSpanShort(launchUT - now)), 5f);
        }

        private static string DescribePlan()
        {
            return string.Format(ic, "targetUT={0} stop={1} causeUT={2}", RewatchJumpDrive.FormatUT(plan.TargetUT), plan.End,
                RewatchJumpDrive.FormatUT(plan.CauseUT));
        }

        private static void Drive()
        {
            double now = RewatchSession.NowUT();
            double real = RewatchSession.RealNow();
            if (ReadBlocked(out string blocked))
            {
                End(blocked);
                return;
            }
            if (now < fromUT - 1.0 || now > plan.TargetUT + ClockJumpSeconds)
            {
                End("clock-set");
                return;
            }
            if (real >= nextPlanReal)
            {
                nextPlanReal = real + ReplanRealSeconds;
                if (!Replan(now))
                    return;
            }

            RewatchSession.ReadWarp(out int rateIndex, out float rate);
            string control = playerControl;
            playerControl = null;
            var inputs = new RewatchJumpTickInputs
            {
                Watching = true,
                Paused = RewatchSession.ReadPaused(),
                WarpKeyPressed = RewatchSession.ReadWarpKeyPressed(),
                PlayerWarpControl = control != null,
                CurrentRateIndex = rateIndex,
                CurrentRate = rate,
                LastAppliedIndex = lastApplied,
                LastRequestedIndex = lastRequested,
                ReaskPending = reaskPending,
                RealNow = real,
                LastRateEventReal = lastRateEventReal,
                NowUT = now,
                TargetUT = plan.TargetUT,
                SeamUT = double.NaN,
                Rates = RewatchSession.ReadWarpRates(),
                LowMode = RewatchSession.ReadLowWarpMode(),
                TickRealS = RewatchSession.ReadFrameBoundRealS(),
                CapSecondsAhead = RewatchSession.ReadWatchWarpCapSecondsAhead(),
            };
            inputs.CapAhead = !double.IsNaN(inputs.CapSecondsAhead);
            inputs.CeilingIndex = RewatchJumpDrive.CeilingIndexFor(inputs.Rates);
            RewatchJumpTickResult result = RewatchJumpDrive.DecideTick(inputs);
            if (result.Moved)
            {
                ParsekLog.InfoRateLimited(Tag, "rate-moved-" + lastApplied.ToString(ic) + "-" + rateIndex.ToString(ic),
                    string.Format(ic, "Rate moved without the player from={0} to={1} remainingS={2} ut={3}: the warp plans from it",
                        lastApplied, rateIndex, (plan.TargetUT - now).ToString("F1", ic), RewatchJumpDrive.FormatUT(now)), 5.0);
                lastApplied = rateIndex;
                reaskPending = true;
                lastRateEventReal = real;
            }
            if (result.Step == RewatchJumpStep.Paused)
            {
                heldAt1xSinceReal = double.NaN;
                return;
            }
            if (result.Step == RewatchJumpStep.Cancel)
            {
                End(control != null ? result.Reason + "-" + control : result.Reason,
                    keepRate: RewatchJumpDrive.CancelKeepsRate(result.Reason));
                return;
            }
            if (result.Step == RewatchJumpStep.Arrived)
            {
                Arrive(now);
                return;
            }
            if (StockHoldsIt(inputs, result, real))
                return;
            if (result.Step == RewatchJumpStep.RailsMode)
            {
                SetRailsMode();
                return;
            }
            if (result.Step == RewatchJumpStep.SetRate)
                RequestRate(inputs, result, now);
            else if (result.Reason == "granted-lower" && real - lastRateEventReal >= LowerRateReaskRealSeconds)
                reaskPending = true;
        }

        private static void RequestRate(RewatchJumpTickInputs inputs, RewatchJumpTickResult result, double now)
        {
            RewatchSession.SetWarpRate(result.RateIndex, result.Instant);
            RewatchSession.ReadWarp(out int applied, out float appliedRate);
            lastRequested = result.RateIndex;
            lastApplied = applied;
            reaskPending = false;
            lastRateEventReal = inputs.RealNow;
            double rung = inputs.Rates != null && applied >= 0 && applied < inputs.Rates.Count ? inputs.Rates[applied] : appliedRate;
            maxRate = Math.Max(maxRate, rung);
            ParsekLog.VerboseRateLimited(Tag, "ladder-" + result.RateIndex.ToString(ic) + "-" + applied.ToString(ic), string.Format(ic,
                "Ladder requested={0} applied={1} instant={2} remainingS={3} ut={4}", result.RateIndex, applied,
                result.Instant ? "true" : "false", (plan.TargetUT - now).ToString("F1", ic), RewatchJumpDrive.FormatUT(now)), 1.0);
        }

        /// <summary>
        /// Stock keeps the clock at 1x although a higher rate was asked for, or keeps physics warp: after
        /// <see cref="StockRefusalRealSeconds"/> the warp ends with stock's own reason, so it never stands
        /// as running while nothing moves. True when it ended.
        /// </summary>
        private static bool StockHoldsIt(RewatchJumpTickInputs inputs, RewatchJumpTickResult result, double real)
        {
            bool held = inputs.CurrentRateIndex == 0
                && (result.Step == RewatchJumpStep.RailsMode || (lastRequested > 0 && result.Reason != null));
            if (!held)
            {
                // A request made again at 1x is still the same refusal.
                if (inputs.CurrentRateIndex > 0 || result.Step != RewatchJumpStep.SetRate || lastRequested <= 0)
                    heldAt1xSinceReal = double.NaN;
                return false;
            }
            if (double.IsNaN(heldAt1xSinceReal))
                heldAt1xSinceReal = real;
            if (real - heldAt1xSinceReal < StockRefusalRealSeconds)
                return false;
            bool told = !inputs.LowMode && AskStockForReason(lastRequested);
            RewatchSession.ReadWarp(out int granted, out float _);
            if (told && granted > 0)
            {
                lastApplied = granted;
                lastRateEventReal = real;
                heldAt1xSinceReal = double.NaN;
                return true;
            }
            if (!told)
                ParsekLog.ScreenMessage(RouteRunWarpPlanner.StockRefusedMessage, 5f);
            End("stock-refused");
            return true;
        }

        // Reads the launch, the alarms and the maneuvers again. False when the warp ended.
        private static bool Replan(double now)
        {
            bool there = RouteStore.TryGetRoute(routeId, out Route route);
            if (!there || !RouteOrchestrator.TryGetNextLaunchUT(route, now, out double next))
            {
                bool still = there && RouteStatusPolicy.GhostDriving(route.Status) && !RouteOrchestrator.IsOnItsLastRun(route);
                if (still && now < launchUT && ++launchMisses <= LaunchMissesAllowed)
                    return true;
                ParsekLog.ScreenMessage(RouteRunWarpPlanner.NoNextRunMessage, 5f);
                End(there ? "no-next-launch" : "route-gone");
                return false;
            }
            launchMisses = 0;
            // The run has started meanwhile, so the launch read now is the one after it.
            if (next > launchUT + RouteRunWarpPlanner.SameLaunchSeconds && now >= launchUT)
            {
                End("run-started");
                return false;
            }
            ReadNodes(ship);
            RouteRunWarpPlan before = plan;
            bool moved = Math.Abs(next - launchUT) > RouteRunWarpPlanner.SameLaunchSeconds;
            plan = RouteRunWarpPlanner.Make(now, next, ship, ReadAlarm);
            if (moved || plan.End != before.End)
                ParsekLog.Info(Tag, string.Format(ic, "Plan changed route={0} launchUT={1}->{2} stop was {3} at {4}, now {5} ut={6}",
                    Short(routeId), RewatchJumpDrive.FormatUT(launchUT), RewatchJumpDrive.FormatUT(next), before.End,
                    RewatchJumpDrive.FormatUT(before.TargetUT), DescribePlan(), RewatchJumpDrive.FormatUT(now)));
            launchUT = next;
            return true;
        }

        private static void Arrive(double now)
        {
            if (plan.End == RouteRunWarpEnd.PathEnd)
            {
                // The path is worked out from here on, and the warp goes on unless something is close.
                ship = ReadShip(now);
                plan = RouteRunWarpPlanner.Make(now, launchUT, ship, ReadAlarm);
                if (RouteRunWarpPlanner.CanStart(plan, now))
                {
                    ParsekLog.Info(Tag, "The ship's path is worked out further: the warp goes on " + DescribePlan());
                    return;
                }
            }
            if (plan.End == RouteRunWarpEnd.Alarm)
                JumpAlarmStop.AnnounceStop(plan.Alarm, fromUT);
            string message = RouteRunWarpPlanner.StopMessage(plan.End, ParsekTimeFormat.FormatSpanShort(plan.CauseUT - now));
            if (message != null)
                ParsekLog.ScreenMessage(message, 5f);
            running = false;
            LastEnd = "arrived";
            ParsekLog.Info(Tag, string.Format(ic,
                "Warp arrived route={0} '{1}' stop={2} ut={3} targetUT={4} errS={5} launchInS={6} maxRate={7} realS={8}",
                Short(routeId), routeName ?? "", plan.End, RewatchJumpDrive.FormatUT(now), RewatchJumpDrive.FormatUT(plan.TargetUT),
                (now - plan.TargetUT).ToString("0.00", ic), (launchUT - now).ToString("F1", ic), maxRate.ToString("0.##", ic),
                (RewatchSession.RealNow() - startReal).ToString("F1", ic)));
        }

        private static void End(string reason, bool keepRate = false)
        {
            running = false;
            playerControl = null;
            LastEnd = reason;
            RewatchSession.ReadWarp(out int rateIndex, out float _);
            if (!keepRate && rateIndex > 0)
                RewatchSession.SetWarpRate(0, true);
            ParsekLog.Info(Tag, string.Format(ic, "Warp ended route={0} reason={1} ut={2} targetUT={3} rateIndex={4}: {5}",
                Short(routeId), reason, RewatchJumpDrive.FormatUT(RewatchSession.NowUT()),
                RewatchJumpDrive.FormatUT(plan.TargetUT), rateIndex,
                keepRate ? "the rate stays (the player's)" : rateIndex > 0 ? "time warp back to 1x" : "already at 1x"));
        }

        internal static void ResetForTesting()
        {
            pendingRouteId = null;
            pendingStop = false;
            running = false;
            playerControl = null;
            host = null;
            ship = null;
            cachedShip = null;
            LastEnd = null;
            ShipForTesting = null;
            AlarmForTesting = null;
            AskStockForReasonForTesting = null;
            InstallHooks();
        }

        private static string Short(string id) => string.IsNullOrEmpty(id) ? "<none>" : id.Length > 8 ? id.Substring(0, 8) : id;

        // A rewatch owns the clock while it runs, and an inert save has no routes.
        private static bool ReadBlocked(out string reason)
        {
            reason = RewatchSession.IsActive ? "rewatch" : ParsekGameModeGate.IsInertForCurrentGame ? "inert-game" : null;
            return reason != null;
        }

        private static JumpEnd ReadAlarm(double nowUT, double targetUT)
        {
            return AlarmForTesting != null ? AlarmForTesting(nowUT, targetUT) : JumpAlarmStop.OnTheWay(nowUT, targetUT);
        }

        private static RouteRunWarpShip ReadShipCached(double now)
        {
            float real = RewatchSession.RealNow();
            if (cachedShip == null || real < cachedShipReal || real - cachedShipReal >= ShipCacheRealSeconds)
            {
                cachedShip = ReadShip(now);
                cachedShipReal = real;
            }
            return cachedShip;
        }

        private static RouteRunWarpShip ReadShip(double now)
        {
            if (ShipForTesting != null)
                return ShipForTesting(now) ?? new RouteRunWarpShip();
            try
            {
                return ReadShipCore(now);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "ship-read-threw", "The player's ship could not be read ("
                    + ex.GetType().Name + ": " + ex.Message + "): the warp does not stop for it", 10.0);
                return new RouteRunWarpShip();
            }
        }

        private static void ReadNodes(RouteRunWarpShip into)
        {
            if (into == null || !into.HasShip || ShipForTesting != null)
                return;
            into.NodeUTs.Clear();
            ReadNodesCore(into.NodeUTs);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadNodesCore(List<double> into)
        {
            Vessel v = PlayersShip();
            if (v != null)
                FarWatchPathGatherer.ReadNodeUTs(v, into);
        }

        // Never the camera's drone of a far watch (FarWatchPlayerVessel).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vessel PlayersShip()
        {
            return HighLogic.LoadedSceneIsFlight && FlightGlobals.ready ? FarWatchPlayerVessel.Resolve() : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static RouteRunWarpShip ReadShipCore(double now)
        {
            var read = new RouteRunWarpShip();
            Vessel v = PlayersShip();
            if (v == null)
                return read;
            read.HasShip = true;
            // Stock answers for the active vessel, which a far watch makes its drone.
            if (!CameraDroneIdentity.Exists)
                read.StockBlock = RouteRunWarpPlanner.StockBlockText(
                    FarWatchShipSafety.MapClearToSave(FlightGlobals.ClearToSave(false)));
            FarWatchPathGatherer.ReadNodeUTs(v, read.NodeUTs);
            if (v.LandedOrSplashed || read.StockBlock != null)
                return read;
            if (!IncompleteBallisticSceneExitFinalizer.TryBuildExtrapolationBodies("route-warp", now,
                    out Dictionary<string, ExtrapolationBody> bodies))
                return read;
            var tops = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, ExtrapolationBody> kv in bodies)
                if (kv.Value.AtmosphereDepth > 0.0)
                    tops[kv.Key] = kv.Value.Radius + kv.Value.AtmosphereDepth;
            FarWatchSafetyPath path = FarWatchPathGatherer.WalkPath(v, now, bodies);
            RouteRunWarpPlanner.ReadPath(path, tops, now, out read.DangerUT, out read.PathKnownUntilUT);
            ParsekLog.VerboseRateLimited(Tag, "ship-path", string.Format(ic,
                "Ship '{0}' path ending={1} segments={2} dangerUT={3} knownUntilUT={4} nodes={5} ut={6}", v.vesselName, path.Ending,
                path.Segments.Count, RewatchJumpDrive.FormatUT(read.DangerUT), RewatchJumpDrive.FormatUT(read.PathKnownUntilUT),
                read.NodeUTs.Count, RewatchJumpDrive.FormatUT(now)), 10.0);
            return read;
        }

        /// <summary>Asks the rate once more with stock's own screen message on, which says why it refuses
        /// (decompiled <c>TimeWarp.setRate</c>). False when stock could not be asked.</summary>
        private static bool AskStockForReason(int index)
        {
            return AskStockForReasonForTesting != null ? AskStockForReasonForTesting(index) : AskStockForReasonCore(index);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool AskStockForReasonCore(int index)
        {
            try
            {
                if (TimeWarp.fetch == null)
                    return false;
                TimeWarp.SetRate(index, true, true);
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Asking stock for its reason threw " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Puts stock back from physics warp mode to rails at 1x, as its own Update does when no Parsek window
        /// under the pointer locks the control (decompiled <c>TimeWarp.Update</c> / private <c>setMode</c>). In
        /// the air stock keeps physics mode, and the warp ends (<see cref="StockHoldsIt"/>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetRailsMode()
        {
            if (ShipForTesting != null)
                return;
            try
            {
                TimeWarp warp = TimeWarp.fetch;
                if (warp == null)
                    return;
                if (stockSetMode == null)
                    stockSetMode = typeof(TimeWarp).GetMethod("setMode", BindingFlags.Instance | BindingFlags.NonPublic,
                        null, new[] { typeof(TimeWarp.Modes) }, null);
                object ok = stockSetMode?.Invoke(warp, new object[] { TimeWarp.Modes.HIGH });
                ParsekLog.VerboseRateLimited(Tag, "rails-mode", "Physics warp mode at 1x: switching to rails ok="
                    + (ok ?? "method-not-found"), 2.0);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "rails-mode-threw", "Switching to rails warp threw " + ex.GetType().Name
                    + ": " + ex.Message, 5.0);
            }
        }
    }
}
