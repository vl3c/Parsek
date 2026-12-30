using System;
using System.Globalization;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// FW-6 (2026-11-29) and V's owner watch: during a far watch only physics warp (stock LOW,
    /// at most 4x) was reachable. Stock's <c>TimeWarp.Update</c> (decompiled 1.12.5) switches
    /// HIGH -> LOW at an idle low rung when the ACTIVE vessel is not landed and reads positive
    /// static pressure at its position, and switches LOW -> HIGH only when it reads zero
    /// pressure or is landed and still. The drone is never landed and is built in the ship's air
    /// beside a landed ship, so stock went LOW in HandoverOut (the refusal covered Following
    /// only) and never came back while the drone stayed in an atmosphere; the seam's auto
    /// ladder then read the physics ceiling (<c>stockMode=LOW ceilingIndex=3</c>) and its rung 3
    /// sat above stock's mode-switch rung for the whole warp. The far watch now refuses the
    /// automatic LOW switch for its whole ownership of the warp and puts stock back on HIGH at
    /// rung 0 (design-far-watch.md 8.4).
    /// </summary>
    public class FarWatchRailsWarpModeTests
    {
        [Fact]
        public void OutsideTheFarWatch_StockOwnsTheMode()
        {
            Assert.Equal(FarWatchWarpModeStep.NotOwned, FarWatchWarpLimits.DecideWarpMode(false, true, 0, true, false, false));
            Assert.Equal(FarWatchWarpModeStep.NotOwned, FarWatchWarpLimits.DecideWarpMode(false, false, 0, true, false, false));
            Assert.Equal(FarWatchWarpModeStep.NotOwned, FarWatchWarpLimits.DecideWarpMode(false, true, 2, true, true, false));
        }

        [Fact]
        public void HighMode_IsLeftAlone()
        {
            Assert.Equal(FarWatchWarpModeStep.Rails, FarWatchWarpLimits.DecideWarpMode(true, false, 0, true, false, false));
            Assert.Equal(FarWatchWarpModeStep.Rails, FarWatchWarpLimits.DecideWarpMode(true, false, 5, false, true, false));
        }

        [Fact]
        public void LowAtOneX_GoesBackToRails_TheFw6Case()
        {
            // FW-6: LOW at rung 0 when the follow began, the drone in Kerbin's air at the build.
            Assert.Equal(FarWatchWarpModeStep.RestoreRails, FarWatchWarpLimits.DecideWarpMode(true, true, 0, true, false, false));
        }

        [Fact]
        public void APhysicsRungAboveOneX_IsThePlayersAndStands()
        {
            for (int idx = 1; idx <= 3; idx++)
                Assert.Equal(FarWatchWarpModeStep.PlayerPhysics, FarWatchWarpLimits.DecideWarpMode(true, true, idx, true, false, false));
        }

        [Fact]
        public void TheRampDownAndATimeWarpLock_HoldTheRestore()
        {
            Assert.Equal(FarWatchWarpModeStep.Settling, FarWatchWarpLimits.DecideWarpMode(true, true, 0, false, false, false));
            Assert.Equal(FarWatchWarpModeStep.Locked, FarWatchWarpLimits.DecideWarpMode(true, true, 0, true, true, false));
        }

        // catches: a warp key in the second after a far watch raising physics warp while the parked ship
        // unpacks, which threw it into the air and started a recording (FW-45, 2026-12-30_1855).
        [Fact]
        public void AWarpRaise_WaitsUntilTheShipStandsAgain()
        {
            Assert.True(FarWatchWarpLimits.RefusesRaiseWhileShipReturns(FarWatchState.HandoverBack, true, false, false, false, 0, 2));
            Assert.True(FarWatchWarpLimits.RefusesRaiseWhileShipReturns(FarWatchState.Teardown, true, false, false, false, 0, 1));
            Assert.True(FarWatchWarpLimits.RefusesRaiseWhileShipReturns(FarWatchState.Idle, true, false, true, true, 0, 2));
            // Slower or the same is never refused, nor a raise once the ship stands or another ship is flown.
            Assert.False(FarWatchWarpLimits.RefusesRaiseWhileShipReturns(FarWatchState.HandoverBack, true, false, false, false, 2, 0));
            Assert.False(FarWatchWarpLimits.RefusesRaiseWhileShipReturns(FarWatchState.Teardown, true, false, true, true, 2, 2));
            Assert.False(FarWatchWarpLimits.RefusesRaiseWhileShipReturns(FarWatchState.Idle, true, false, false, false, 0, 5));
            Assert.False(FarWatchWarpLimits.RefusesRaiseWhileShipReturns(FarWatchState.Idle, true, false, true, false, 0, 5));
            foreach (FarWatchState s in new[] { FarWatchState.Spawning, FarWatchState.HandoverOut, FarWatchState.Following, FarWatchState.Aborted })
                Assert.False(FarWatchWarpLimits.RefusesRaiseWhileShipReturns(s, true, false, false, false, 0, 5));
        }

        // catches: a stock warp-to under way, cut off at the hand-back, after which the carried rate had no stop.
        [Fact]
        public void AStockWarpTo_AndAShipInOrbit_KeepTheirWarp()
        {
            foreach (FarWatchState s in new[] { FarWatchState.HandoverBack, FarWatchState.Teardown, FarWatchState.Idle })
            {
                Assert.False(FarWatchWarpLimits.RefusesRaiseWhileShipReturns(s, true, true, true, true, 0, 5));
                Assert.False(FarWatchWarpLimits.RefusesRaiseWhileShipReturns(s, false, false, true, true, 0, 5));
            }
            Assert.Equal(typeof(bool), HarmonyLib.AccessTools.Field(typeof(TimeWarp), "autoWarpEngaged").FieldType);
        }

        [Fact]
        public void TheReturnPatch_FindsStocksRateFunnel_AndTheSettleStepRunsAfterTheCheckEnds()
        {
            var target = typeof(FarWatchReturnWarpPatch).GetMethod("TargetMethod",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.NotNull(target.Invoke(null, null));
            // The carry and the watch-end 1x go only with the settle check disarmed, so the refusal never meets them.
            string refusal;
            Assert.Equal(FarWatchHandbackWarpStep.WaitSettle, FarWatchWarpCarry.DecideHandbackStep(true,
                FarWatchWarpCarryMoment.HandBack, 0.0, null, true, false, 0, out refusal));
        }

        [Fact]
        public void TheAutomaticLowSwitch_IsRefusedForTheWholeOwnership()
        {
            // OwnsWarp is HandoverOut or Following; the drone is active from HandoverOut on.
            Assert.True(FarWatchWarpLimits.RefusesAutomaticModeSwitch(true, true));
            Assert.False(FarWatchWarpLimits.RefusesAutomaticModeSwitch(false, true));
            Assert.False(FarWatchWarpLimits.RefusesAutomaticModeSwitch(true, false));
        }

        [Fact]
        public void RailsToken_PerStep()
        {
            Assert.Equal("allowed", FarWatchWarpLimits.DescribeRails(FarWatchWarpModeStep.Rails, false));
            Assert.Equal("allowed", FarWatchWarpLimits.DescribeRails(FarWatchWarpModeStep.RestoreRails, true));
            Assert.Equal("restore-refused", FarWatchWarpLimits.DescribeRails(FarWatchWarpModeStep.RestoreRails, false));
            Assert.Equal("player-physics", FarWatchWarpLimits.DescribeRails(FarWatchWarpModeStep.PlayerPhysics, false));
            Assert.Equal("held-by-lock", FarWatchWarpLimits.DescribeRails(FarWatchWarpModeStep.Locked, false));
            Assert.Equal("settling", FarWatchWarpLimits.DescribeRails(FarWatchWarpModeStep.Settling, false));
            Assert.Equal("stock", FarWatchWarpLimits.DescribeRails(FarWatchWarpModeStep.NotOwned, false));
        }

        [Fact]
        public void WarpModeLine_IsInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("far watch warp mode: drone situation=FLYING stockMode=HIGH rails=allowed step=RestoreRails rateIndex=0 context=tick",
                    FarWatchWarpLimits.FormatWarpModeLine("FLYING", "HIGH", FarWatchWarpModeStep.RestoreRails, true, 0, "tick"));
                Assert.Equal("far watch warp mode: drone situation=none stockMode=LOW rails=player-physics step=PlayerPhysics rateIndex=2 context=warptout",
                    FarWatchWarpLimits.FormatWarpModeLine(null, "LOW", FarWatchWarpModeStep.PlayerPhysics, false, 2, "warptout"));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }

    /// <summary>
    /// Source gates: the rails-mode step and the LOW refusal apply only while the far watch owns
    /// the warp, so the near watch and normal play keep stock's own mode logic; the decision
    /// reads no vessel (the drone's situation is on the log line only), so neither the drone nor
    /// a ghost can stop rails warp (owner rulings 2026-11-29).
    /// </summary>
    public class FarWatchRailsWarpModeGateTests
    {
        private static string Warp() => FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.Warp.cs"));
        private static string Controller() => FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.cs"));
        private static string Patch() => FarWatchSource.Strip(FarWatchSource.Read("Patches", "FarWatchWarpLimitPatch.cs"));
        private static string Seam() => FarWatchSource.Strip(FarWatchSource.Read("TestCommands", "ParsekTestCommandAddon.WarpToUT.cs"));

        [Fact]
        public void RailsModeStep_ReturnsBeforeAnyModeWrite_UnlessTheFarWatchOwnsTheWarp()
        {
            string body = FarWatchSource.Body(Warp(), "internal void ApplyRailsWarpMode(");
            int gate = body.IndexOf("if (tw == null || !OwnsWarp)", StringComparison.Ordinal);
            int write = body.IndexOf("InvokeStockSetMode(", StringComparison.Ordinal);
            Assert.True(gate >= 0 && write > gate, "the mode write must sit behind the OwnsWarp gate");
            Assert.Contains("FarWatchWarpLimits.DecideWarpMode(true, ", body);
            Assert.Contains("TimeWarp.Modes.HIGH", body);
            Assert.DoesNotContain("TimeWarp.Modes.LOW)", body.Substring(write));
            // The decision reads only stock's TimeWarp state; the drone is named on the line only.
            string decision = body.Substring(0, body.IndexOf("string sit = ", StringComparison.Ordinal));
            foreach (string bad in new[] { "ActiveVessel", "drone", "ghost", "ship" })
                Assert.DoesNotContain(bad, decision);
        }

        [Fact]
        public void TheModeWrite_IsStocksOwnSetMode_AndTheOnlyOne()
        {
            string warp = Warp();
            Assert.Contains("GetMethod(\"setMode\", BindingFlags.Instance | BindingFlags.NonPublic", warp);
            Assert.DoesNotContain(".Mode = ", warp);
            Assert.Equal(1, Count(warp, "InvokeStockSetMode(tw, "));
        }

        [Fact]
        public void TheTick_RunsTheRailsStepOnlyForARunningWatch()
        {
            string body = FarWatchSource.Body(Controller(), "internal void Tick(");
            int running = body.IndexOf("if (!IsRunning)", StringComparison.Ordinal);
            int step = body.IndexOf("ApplyRailsWarpMode(\"tick\");", StringComparison.Ordinal);
            int ceiling = body.IndexOf("ApplyWarpCeiling();", StringComparison.Ordinal);
            Assert.True(running >= 0 && step > running && ceiling > step,
                "the rails step runs after the running gate and before the ceiling");
        }

        [Fact]
        public void TheLowRefusal_ReadsTheOwnership_AndThePatchIsInertWithoutTheDrone()
        {
            string body = FarWatchSource.Body(Warp(), "internal bool ShouldRefuseStockModeSwitch(");
            Assert.Contains("FarWatchWarpLimits.RefusesAutomaticModeSwitch(OwnsWarp, mode == TimeWarp.Modes.LOW)", body);
            string prefix = FarWatchSource.Body(Patch().Substring(Patch().IndexOf("class FarWatchWarpModePatch", StringComparison.Ordinal)),
                "static bool Prefix(");
            int drone = prefix.IndexOf("if (!CameraDroneIdentity.Exists)", StringComparison.Ordinal);
            int ask = prefix.IndexOf("fw.ShouldRefuseStockModeSwitch(mode)", StringComparison.Ordinal);
            Assert.True(drone >= 0 && ask > drone, "the mode patch must be inert without the drone");
            Assert.Contains("GameSettings.MODIFIER_KEY", prefix);
        }

        [Fact]
        public void TheSeam_AsksTheFarWatchOnlyWhileItOwnsTheWarp_AndOnlyForAnAutoLadder()
        {
            string seam = Seam();
            string helper = FarWatchSource.Body(seam, "private static void FarWatchRestoreRailsMode(");
            Assert.Contains("if (fw != null && fw.OwnsWarp)", helper);
            Assert.Contains("fw.ApplyRailsWarpMode(\"warptout\")", helper);
            string impl = FarWatchSource.Body(seam, "private void WarpToUTImpl(");
            int call = impl.IndexOf("FarWatchRestoreRailsMode();", StringComparison.Ordinal);
            int guard = impl.LastIndexOf("if (mode != WarpLadderMode.Physics)", call, StringComparison.Ordinal);
            int start = impl.IndexOf("$\"warptout start ut=", StringComparison.Ordinal);
            Assert.True(guard >= 0 && call > guard && start > call, "the auto-ladder restore runs before the start line");
        }

        private static int Count(string s, string what)
        {
            int n = 0, at = 0;
            while ((at = s.IndexOf(what, at, StringComparison.Ordinal)) >= 0) { n++; at += what.Length; }
            return n;
        }
    }
}
