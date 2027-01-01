using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The route detail's "Warp to next..." (owner request 2027-01-01): where the warp stops, when it
    /// starts, and the driver over a simulated stock warp (an eased rate change, a limit, a pause, a key).
    /// </summary>
    [Collection("Sequential")]
    public class RouteRunWarpTests : IDisposable
    {
        private static readonly float[] Rails = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };
        private const double Run = 600.0, Step = 50000.0, Anchor = 1000.0;

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();
        private readonly List<int> requests = new List<int>();
        private readonly Route route;
        private readonly object scenario = new object();
        private RouteRunWarpShip ship = new RouteRunWarpShip();
        private GhostPlaybackLogic.LoopUnit? unit = Flat(Anchor);
        private double ut = 2000.0;
        private float realNow = 10f;
        private int warpIndex, limitIndex = 7;
        private bool paused, warpKey, lowMode;
        private double alarmUT = double.NaN;
        private int easeTo = -1;
        private double easeFrom;
        private float easeStart;

        public RouteRunWarpTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => messages.Add(m);
            RewatchSession.ResetForTesting();
            RouteRunWarp.ResetForTesting();
            RouteStore.ResetForTesting();
            RewatchSession.RealtimeForTesting = () => realNow;
            RewatchSession.UniversalTimeForTesting = () => ut;
            RewatchSession.WarpRateIndexForTesting = () => warpIndex;
            RewatchSession.WarpRateForTesting = () => (float)LiveRate();
            RewatchSession.PausedForTesting = () => paused;
            RewatchSession.WarpKeyPressedForTesting = () => warpKey;
            RewatchSession.WarpRatesForTesting = () => Rails;
            RewatchSession.LowWarpModeForTesting = () => lowMode;
            RewatchSession.FrameBoundRealSForTesting = () => 0.02;
            RewatchSession.CancelAutoWarpForTesting = () => false;
            RewatchSession.SetWarpRateForTesting = (i, instant) =>
            {
                requests.Add(i);
                double from = Rails[warpIndex];
                warpIndex = Math.Min(i, limitIndex);
                easeTo = instant ? -1 : warpIndex;
                easeFrom = from;
                easeStart = realNow;
            };
            RouteRunWarp.ShipForTesting = now => ship;
            RouteRunWarp.AlarmForTesting = (now, target) => JumpAlarmStop.Resolve(now, target, double.IsNaN(alarmUT)
                ? new List<JumpAlarm>()
                : new List<JumpAlarm> { new JumpAlarm { Id = "1", Title = "Dres window", UT = alarmUT, StopsWarp = true } });
            RouteRunWarp.AskStockForReasonForTesting = i => true;
            RouteOrchestrator.LoopUnitResolverForTesting = (r, now) => unit;
            route = new Route { Id = "route-warp-1", Name = "Ore run", Status = RouteStatus.Active };
            RouteStore.AddRoute(route);
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteStore.ResetForTesting();
            RouteRunWarp.ResetForTesting();
            RewatchSession.ResetForTesting();
            RewatchSession.InstallHooks();
            ParsekLog.ResetTestOverrides();
        }

        private static GhostPlaybackLogic.LoopUnit Flat(double anchor)
            => new GhostPlaybackLogic.LoopUnit(0, new[] { 0 }, 100.0, 100.0 + Run, Step, anchor);

        private double LiveRate()
        {
            double t = (realNow - easeStart) / RewatchDecisions.WarpStepEaseRealSeconds;
            return easeTo == warpIndex && easeTo >= 0 && t >= 0.0 && t < 1.0
                ? easeFrom + (Rails[warpIndex] - easeFrom) * t
                : Rails[warpIndex];
        }

        private void Frame(double seconds = 0.02)
        {
            RouteRunWarp.Tick(scenario);
            if (!paused)
                ut += LiveRate() * seconds;
            realNow += (float)seconds;
        }

        private void RunOut(double mostRealSeconds = 120.0)
        {
            for (int i = 0; i < mostRealSeconds / 0.02 && RouteRunWarp.IsRunning; i++)
                Frame();
            Assert.False(RouteRunWarp.IsRunning);
        }

        private void Start()
        {
            Assert.Equal("start", RouteRunWarpHooks.Press(route.Id));
            Frame();
            Assert.True(RouteRunWarp.IsRunning);
        }

        private RouteWarpView View() => LogisticsRoutePresentation.DecideRouteWarp(route, RouteRunWarpHooks.ReadFacts(route.Id));

        // ---- the next launch ----

        [Fact]
        public void NextLaunch_IsTheNextStepOfTheRoutesLoop()
        {
            Assert.True(RouteOrchestrator.TryGetNextLaunchUT(route, ut, out double next));
            Assert.Equal(Anchor + Step, next, 6);
            Assert.True(RouteOrchestrator.TryGetNextLaunchUT(route, Anchor + Step + 1.0, out next));
            Assert.Equal(Anchor + 2 * Step, next, 6);
        }

        [Fact]
        public void NextLaunch_NoneForARouteThatDoesNotRun()
        {
            foreach (RouteStatus status in new[] { RouteStatus.Paused, RouteStatus.EndpointLost, RouteStatus.SourceChanged })
            {
                route.Status = status;
                Assert.False(RouteOrchestrator.TryGetNextLaunchUT(route, ut, out double next));
                Assert.True(double.IsNaN(next));
            }
        }

        [Fact]
        public void NextLaunch_NoneOnceTheRoutePausesAfterTheRunUnderWay()
        {
            route.PauseAfterCurrentCycle = true;
            Assert.False(RouteOrchestrator.TryGetNextLaunchUT(route, ut, out _));
            // A Send whose run has not left: that run is the next one.
            route.SendOnceArmed = true;
            Assert.True(RouteOrchestrator.TryGetNextLaunchUT(route, ut, out _));
            // It has left: the route pauses after it.
            route.Status = RouteStatus.InTransit;
            Assert.False(RouteOrchestrator.TryGetNextLaunchUT(route, ut, out _));
            Assert.Equal(LogisticsRoutePresentation.RouteWarpLastRunReason, View().Reason);
        }

        // ---- where it stops ----

        private RouteRunWarpPlan Plan(double launch, JumpEnd? alarm = null)
            => RouteRunWarpPlanner.Make(ut, launch, ship, (n, t) => alarm ?? new JumpEnd { UT = t, RequestedUT = t });

        [Fact]
        public void Plan_StopsFiveSecondsBeforeTheLaunch_OrEarlierForTheShipOrAnAlarm()
        {
            RouteRunWarpPlan p = Plan(50000.0);
            Assert.Equal(RouteRunWarpEnd.Launch, p.End);
            Assert.Equal(49995.0, p.TargetUT);

            ship = new RouteRunWarpShip { HasShip = true, NodeUTs = { 1500.0, 40000.0, 30000.0 } };
            p = Plan(50000.0);
            Assert.Equal(RouteRunWarpEnd.Maneuver, p.End);
            Assert.Equal(30000.0 - FarWatchShipSafety.NodeLeadSeconds, p.TargetUT);

            ship.DangerUT = 20000.0;
            p = Plan(50000.0);
            Assert.Equal(RouteRunWarpEnd.Danger, p.End);
            Assert.Equal(20000.0 - FarWatchShipSafety.DangerLeadSeconds, p.TargetUT);

            p = Plan(50000.0, new JumpEnd { UT = 9999.0, AlarmUT = 10000.0, StopsAtAlarm = true });
            Assert.Equal(RouteRunWarpEnd.Alarm, p.End);
            Assert.Equal(9999.0, p.TargetUT);

            // Without a ship in flight nothing of it counts.
            ship.HasShip = false;
            Assert.Equal(RouteRunWarpEnd.Launch, Plan(50000.0).End);
        }

        [Fact]
        public void BlockedReason_NamesWhatIsTooClose_AndStocksOwnRefusalFirst()
        {
            ship = new RouteRunWarpShip { HasShip = true, NodeUTs = { ut + 100.0 } };
            Assert.Contains("maneuver", View().Reason);
            ship.DangerUT = ut + 60.0;
            Assert.Contains("air or ground", View().Reason);
            ship.StockBlock = RouteRunWarpPlanner.StockBlockText(FarWatchRefusal.NotInAtmosphere);
            realNow += 2f; // past the button's cached reading
            Assert.Equal(ship.StockBlock, View().Reason);
            Assert.Null(RouteRunWarpPlanner.StockBlockText(FarWatchRefusal.None));
        }

        // ---- the button ----

        [Fact]
        public void Button_LiveWithANextRun_GreyedWithItsReasonOtherwise()
        {
            RouteWarpView v = View();
            Assert.True(v.Enabled);
            Assert.Equal(LogisticsRoutePresentation.RouteWarpTooltip, v.Tooltip);

            route.LastHoldKind = RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo;
            v = View();
            Assert.True(v.Enabled);
            Assert.EndsWith(LogisticsRoutePresentation.RouteWarpHeldNote, v.Tooltip);

            unit = null;
            Assert.Equal(LogisticsRoutePresentation.RouteWarpUnknownReason, View().Reason);
            unit = Flat(Anchor);
            ut = Anchor + Step - 6.0;
            Assert.Equal(LogisticsRoutePresentation.RouteWarpTooCloseReason, View().Reason);
            route.Status = RouteStatus.Paused;
            Assert.Equal(LogisticsRoutePresentation.RouteWarpPausedReason, View().Reason);
            route.Status = RouteStatus.EndpointLost;
            v = View();
            Assert.Equal(LogisticsRoutePresentation.RouteWarpBrokenReason, v.Reason);
            Assert.False(v.Enabled);
        }

        // ---- the driver ----

        [Fact]
        public void Warp_ClimbsToTheTop_StepsDown_AndEndsAtOneTimesFiveSecondsBeforeTheLaunch()
        {
            Start();
            Assert.Equal(new[] { "Warping to the next run of Ore run, in " + ParsekTimeFormat.FormatSpanShort(Anchor + Step - 2000.0) }, messages);
            Assert.True(View().Running);
            Assert.True(requests[0] >= 5);
            RunOut();
            Assert.Equal("arrived", RouteRunWarp.LastEnd);
            Assert.Equal(0, warpIndex);
            Assert.InRange(ut, Anchor + Step - 5.3, Anchor + Step - 4.5);
            Assert.Single(messages);
            Assert.False(View().Running);
            // The way down visits every rung once, none skipped.
            int top = requests.Max();
            Assert.Equal(Enumerable.Range(0, top + 1).Reverse(), requests.SkipWhile(i => i != top).Distinct());
            Assert.Contains(logLines, l => l.Contains("[RouteWarp]") && l.Contains("Warp start route=route-wa 'Ore run' launchUT=51000"));
            Assert.Contains(logLines, l => l.Contains("[RouteWarp]") && l.Contains("Warp arrived route=route-wa 'Ore run' stop=Launch"));
        }

        [Fact]
        public void Warp_APressAgain_StopsItAtOneTimes()
        {
            Start();
            for (int i = 0; i < 20; i++) Frame();
            Assert.True(warpIndex > 0);
            Assert.Equal("stop", RouteRunWarpHooks.Press(route.Id));
            Assert.False(View().Running);
            Frame();
            Assert.False(RouteRunWarp.IsRunning);
            Assert.Equal("player-stop", RouteRunWarp.LastEnd);
            Assert.Equal(0, warpIndex);
        }

        [Fact]
        public void Warp_TheWarpKeyOrControl_EndsIt_AndKeepsThePlayersRate()
        {
            Start();
            for (int i = 0; i < 20; i++) Frame();
            int rate = warpIndex;
            warpKey = true;
            Frame();
            Assert.Equal("warp-key", RouteRunWarp.LastEnd);
            Assert.Equal(rate, warpIndex);
            Assert.True(rate > 0);

            warpKey = false;
            warpIndex = 0;
            Start();
            RouteRunWarp.NotePlayerWarpControl("gauge");
            Frame();
            Assert.Equal("warp-control-gauge", RouteRunWarp.LastEnd);
        }

        [Fact]
        public void Warp_StopsJustBeforeAnAlarm_WithTheAlarmsMessage()
        {
            alarmUT = 20000.0;
            Start();
            RunOut();
            Assert.Equal(0, warpIndex);
            Assert.InRange(ut, 19998.5, 20000.0);
            Assert.Contains(messages, m => m.Contains("Dres window"));
            Assert.Contains(logLines, l => l.Contains("Warp arrived") && l.Contains("stop=Alarm"));
        }

        [Fact]
        public void Warp_StopsForAManeuverAddedWhileItRuns()
        {
            ship = new RouteRunWarpShip { HasShip = true };
            Start();
            ship.NodeUTs.Add(40000.0);
            RunOut();
            Assert.InRange(ut, 40000.0 - 180.3, 40000.0 - 179.0);
            Assert.Contains(messages, m => m.StartsWith("Warp stopped: your ship's maneuver is in 3m"));
            Assert.Contains(logLines, l => l.Contains("Plan changed") && l.Contains("stop=Maneuver"));
        }

        [Fact]
        public void Warp_WhereTheShipsPathIsNotKnownFurther_LooksAgainAndGoesOn()
        {
            ship = new RouteRunWarpShip { HasShip = true, PathKnownUntilUT = 10000.0 };
            RouteRunWarp.ShipForTesting = now => now < 9000.0 ? ship : new RouteRunWarpShip { HasShip = true };
            Start();
            RunOut();
            Assert.Contains(logLines, l => l.Contains("worked out further"));
            Assert.InRange(ut, Anchor + Step - 5.3, Anchor + Step - 4.5);
        }

        [Fact]
        public void Warp_FollowsALaunchThatMoves()
        {
            Start();
            unit = Flat(Anchor - 10000.0);
            RunOut();
            Assert.InRange(ut, Anchor + Step - 10000.0 - 5.3, Anchor + Step - 10000.0 - 4.5);
            Assert.Contains(logLines, l => l.Contains("Plan changed") && l.Contains("launchUT=51000"));
        }

        [Fact]
        public void Warp_EndsWithAMessage_WhenTheRouteIsPausedMeanwhile()
        {
            Start();
            for (int i = 0; i < 10; i++) Frame();
            route.Status = RouteStatus.Paused;
            RunOut();
            Assert.Equal("no-next-launch", RouteRunWarp.LastEnd);
            Assert.Equal(0, warpIndex);
            Assert.Contains(RouteRunWarpPlanner.NoNextRunMessage, messages);
        }

        [Fact]
        public void Warp_ALaunchNotFoundForAMoment_DoesNotEndIt()
        {
            Start();
            unit = null;
            for (int i = 0; i < 40; i++) Frame();
            Assert.True(RouteRunWarp.IsRunning);
            unit = Flat(Anchor);
            RunOut();
            Assert.Equal("arrived", RouteRunWarp.LastEnd);
        }

        [Fact]
        public void Warp_ARateStockGrantsLower_IsAskedAgain_AndClimbsOnceStockAllowsMore()
        {
            limitIndex = 3;
            Start();
            for (int i = 0; i < 50; i++) Frame();
            Assert.Equal(3, warpIndex);
            limitIndex = 7;
            for (int i = 0; i < 300; i++) Frame();
            Assert.True(warpIndex > 3);
            RunOut();
            Assert.Equal("arrived", RouteRunWarp.LastEnd);
        }

        [Fact]
        public void Warp_StockAllowsNone_EndsWithStocksReason()
        {
            limitIndex = 0;
            var asked = new List<int>();
            RouteRunWarp.AskStockForReasonForTesting = i => { asked.Add(i); return true; };
            Start();
            RunOut(10.0);
            Assert.Equal("stock-refused", RouteRunWarp.LastEnd);
            Assert.Single(asked);
            Assert.True(asked[0] > 0);
            Assert.DoesNotContain(RouteRunWarpPlanner.StockRefusedMessage, messages);

            // Physics warp mode, which stock keeps in the air: its own message is not to be had.
            lowMode = true;
            Start();
            RunOut(10.0);
            Assert.Equal("stock-refused", RouteRunWarp.LastEnd);
            Assert.Contains(RouteRunWarpPlanner.StockRefusedMessage, messages);
        }

        [Fact]
        public void Warp_APauseDoesNotEndIt()
        {
            Start();
            paused = true;
            for (int i = 0; i < 500; i++) Frame();
            Assert.True(RouteRunWarp.IsRunning);
            paused = false;
            RunOut();
            Assert.Equal("arrived", RouteRunWarp.LastEnd);
        }

        [Fact]
        public void Warp_ALoad_ARewatch_OrTheClockSetBack_EndsIt()
        {
            Start();
            RouteRunWarp.Tick(new object());
            Assert.Equal("load", RouteRunWarp.LastEnd);

            Start();
            ut -= 500.0;
            Frame();
            Assert.Equal("clock-set", RouteRunWarp.LastEnd);

            Start();
            RewatchSession.SetStateForTesting(RewatchState.Watching, "tree-1", "rec-a");
            RewatchSession.SetOverlayFactsForTesting("Mun Express", 1000.0);
            Frame();
            Assert.Equal("rewatch", RouteRunWarp.LastEnd);
        }

        [Fact]
        public void Press_WithNothingToWarpTo_StartsNothing()
        {
            route.Status = RouteStatus.Paused;
            RouteRunWarpHooks.Press(route.Id);
            Frame();
            Assert.False(RouteRunWarp.IsRunning);
            Assert.Empty(requests);
            Assert.Empty(messages);
            Assert.Contains(logLines, l => l.Contains("[RouteWarp]") && l.Contains("Not started") && l.Contains("no-next-launch"));
        }

        [Fact]
        public void Press_OnAnotherRoute_TurnsTheWarpToThatOne()
        {
            var other = new Route { Id = "route-warp-2", Name = "Fuel run", Status = RouteStatus.Active };
            RouteStore.AddRoute(other);
            Start();
            Assert.Equal("start", RouteRunWarpHooks.Press(other.Id));
            Frame();
            Assert.True(RouteRunWarpHooks.ReadFacts(other.Id).Running);
            Assert.False(RouteRunWarpHooks.ReadFacts(route.Id).Running);
            Assert.Contains(logLines, l => l.Contains("Warp retarget route=route-wa 'Fuel run'"));
        }
    }
}
