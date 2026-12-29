using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using KSP.UI;
using KSP.UI.Screens;
using Parsek.Patches;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// FLY-GATE-CLAIMED-VESSEL (owner ruling 2026-11-30): a real vessel a committed future
    /// flight holds is not flown before its chain tip spawns. Every stock save-and-index Fly
    /// (Tracking Station Fly, KSC marker Fly, the launch-site dialog's go-to, the alarm Jump
    /// outside flight) reads GC-2's own predicate, so Fly and Recover always agree.
    /// </summary>
    [Collection("Sequential")]
    public class ClaimedVesselFlyGateTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        private const uint StationPid = 100u;
        private const uint TugPid = 50u;

        public ClaimedVesselFlyGateTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ClaimedVesselDisposalGate.ResetForTesting();
            ReFlySwitchGate.ResetForTesting();
            GhostMapPresence.ResetForTesting();
        }

        public void Dispose()
        {
            ClaimedVesselDisposalGate.ResetForTesting();
            ReFlySwitchGate.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
        }

        /// <summary>Tug (pid 50) docks to the station (pid 100) at UT 500; the merged leaf ends at 600.</summary>
        private static Dictionary<uint, GhostChain> StationDockChains()
        {
            var tug = new Recording
            {
                RecordingId = "T", VesselPersistentId = TugPid,
                ExplicitStartUT = 300, ExplicitEndUT = 500,
                ChildBranchPointId = "bp-dock", Points = new List<TrajectoryPoint>()
            };
            var merged = new Recording
            {
                RecordingId = "T-merged", VesselPersistentId = StationPid,
                ExplicitStartUT = 500, ExplicitEndUT = 600,
                ParentBranchPointId = "bp-dock", Points = new List<TrajectoryPoint>()
            };
            var tree = new RecordingTree { Id = "tree-T", RootRecordingId = "T" };
            foreach (var r in new[] { tug, merged })
            {
                r.TreeId = tree.Id;
                tree.Recordings[r.RecordingId] = r;
            }
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock", Type = BranchPointType.Dock, UT = 500,
                TargetVesselPersistentId = StationPid,
                ParentRecordingIds = new List<string> { "T" },
                ChildRecordingIds = new List<string> { "T-merged" }
            });
            return GhostChainWalker.ComputeAllGhostChains(new List<RecordingTree> { tree }, 0.0);
        }

        private void InstallChains(double ut)
        {
            var chains = StationDockChains();
            ClaimedVesselDisposalGate.ChainsOverrideForTesting = () => chains;
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => ut;
        }

        // ---- the shared Fly click-block ----

        [Fact]
        public void RefuseFly_HeldVessel_IsRefusedAndLogged()
        {
            InstallChains(300);
            Assert.True(ClaimedVesselDisposalPatches.RefuseFly(StationPid, null, "Station",
                "Tracking Station Fly", log: true));
            Assert.Contains(logLines, l => l.Contains("[" + ClaimedVesselDisposalGate.Tag + "]")
                && l.Contains("Blocked Tracking Station Fly of claimed vessel 'Station'")
                && l.Contains("pid=100") && l.Contains("chainTip=T-merged") && l.Contains("spawnUT=600"));
        }

        [Fact]
        public void RefuseFly_MirrorCall_DoesNotLog()
        {
            InstallChains(300);
            Assert.True(ClaimedVesselDisposalPatches.RefuseFly(StationPid, null, "Station",
                "Tracking Station Fly", log: false));
            Assert.DoesNotContain(logLines, l => l.Contains("Blocked Tracking Station Fly"));
        }

        [Fact]
        public void RefuseFly_AgreesWithTheRecoverPredicate()
        {
            // Fly and Recover read one predicate: whenever one is held the other is too.
            foreach (double ut in new[] { 100.0, 300.0, 550.0, 599.0, 600.0, 700.0 })
            {
                InstallChains(ut);
                foreach (uint pid in new[] { StationPid, TugPid, 777u })
                {
                    bool recoverHeld = ClaimedVesselDisposalGate.IsHeldByCommittedFuture(
                        StationDockChains(), pid, ut, _ => null, out _);
                    Assert.Equal(recoverHeld,
                        ClaimedVesselDisposalPatches.RefuseFly(pid, null, "V", "test", log: false));
                }
            }
        }

        [Fact]
        public void RefuseFly_AtOrAfterTheTipSpawn_FliesAsStock()
        {
            InstallChains(600);
            Assert.False(ClaimedVesselDisposalPatches.RefuseFly(StationPid, null, "Station",
                "KSC marker Fly", log: true));
            Assert.DoesNotContain(logLines, l => l.Contains("Blocked KSC marker Fly"));
        }

        [Fact]
        public void RefuseFly_UnclaimedOrNullOrGhost_FliesAsStock()
        {
            InstallChains(300);
            Assert.False(ClaimedVesselDisposalPatches.RefuseFly(777u, null, "Rover", "x", log: true));
            Assert.False(ClaimedVesselDisposalPatches.RefuseFly((Vessel)null, "x", log: true));
            // A ghost map vessel is the ghost block's, never the claimed-vessel block's.
            GhostMapPresence.RegisterGhostMapVesselPidForTesting(StationPid);
            Assert.False(ClaimedVesselDisposalPatches.RefuseFly(StationPid, null, "Station", "x", log: true));
        }

        [Fact]
        public void RefuseFly_AnotherLaunchOfTheClaimedCraft_FliesAsStock()
        {
            var chain = new GhostChain { OriginalVesselPid = StationPid, SpawnUT = 600, TipRecordingId = "tip" };
            chain.AddClaimedVessel(300u, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 400);
            var chains = new Dictionary<uint, GhostChain> { { StationPid, chain } };
            ClaimedVesselDisposalGate.ChainsOverrideForTesting = () => chains;
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => 350;

            Assert.True(ClaimedVesselDisposalPatches.RefuseFly(
                300u, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Depot", "x", log: false));
            Assert.False(ClaimedVesselDisposalPatches.RefuseFly(
                300u, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "Depot", "x", log: false));
        }

        // ---- the alarm Jump outside flight ----

        [Theory]
        [InlineData(false, false, false, "LeaveToStock")]
        [InlineData(false, false, true, "RefuseClaimed")]
        [InlineData(true, false, true, "RefuseGhost")]
        [InlineData(false, true, true, "RefuseReFly")]
        public void AlarmJump_Decide_ClaimedRanksAfterGhostAndReFly(
            bool ghost, bool reFly, bool claimed, string expected)
        {
            Assert.Equal(expected, AlarmJumpSwitchPatch.Decide(ghost, reFly, claimed).ToString());
        }

        [Fact]
        public void AlarmJump_DecideLive_RefusesAHeldVesselOutsideFlightOnly()
        {
            InstallChains(300);
            Assert.Equal(AlarmJumpSwitchPatch.JumpDecision.RefuseClaimed,
                AlarmJumpSwitchPatch.DecideLive(StationPid, true, null, false, false, out GhostChain claiming));
            Assert.Equal("T-merged", claiming.TipRecordingId);
            // In FLIGHT the flight load already ghosted it; the gate leaves FLIGHT to stock.
            Assert.Equal(AlarmJumpSwitchPatch.JumpDecision.LeaveToStock,
                AlarmJumpSwitchPatch.DecideLive(StationPid, true, null, true, false, out _));
            // No live target: no claimed check.
            Assert.Equal(AlarmJumpSwitchPatch.JumpDecision.LeaveToStock,
                AlarmJumpSwitchPatch.DecideLive(StationPid, false, null, false, false, out _));
            Assert.Equal(AlarmJumpSwitchPatch.JumpDecision.LeaveToStock,
                AlarmJumpSwitchPatch.DecideLive(777u, true, null, false, false, out _));
        }

        [Fact]
        public void AlarmJump_DecisionToken_HasTheClaimedMember()
        {
            Assert.Equal("refuse-claimed",
                TestCommandAlarmJump.DecisionToken(AlarmJumpSwitchPatch.JumpDecision.RefuseClaimed));
        }

        // ---- the launch-site dialog's go-to ----

        private static ClaimedVesselDisposalGate.HeldVessel Held(uint pid, string name)
        {
            return new ClaimedVesselDisposalGate.HeldVessel { Pid = pid, Name = name };
        }

        [Fact]
        public void HeldResumeTarget_MatchesTheVesselTheGoToFlies()
        {
            var held = new List<ClaimedVesselDisposalGate.HeldVessel> { Held(100u, "Rig") };

            Assert.Equal(100u, ClaimedVesselLaunchSite.HeldResumeTarget(held, 100u).Value.Pid);
            // The go-to flies another vessel at the site: not refused.
            Assert.False(ClaimedVesselLaunchSite.HeldResumeTarget(held, 95u).HasValue);
            // Nothing held: never refused.
            Assert.False(ClaimedVesselLaunchSite.HeldResumeTarget(
                new List<ClaimedVesselDisposalGate.HeldVessel>(), 100u).HasValue);
            Assert.False(ClaimedVesselLaunchSite.HeldResumeTarget(null, null).HasValue);
        }

        [Fact]
        public void HeldResumeTarget_UnknownTarget_FailsClosedWhileAVesselIsHeld()
        {
            var held = new List<ClaimedVesselDisposalGate.HeldVessel> { Held(100u, "Rig") };
            Assert.Equal(100u, ClaimedVesselLaunchSite.HeldResumeTarget(held, null).Value.Pid);
        }

        private static void ResumeFlightOnSite() { }
        private static void Cancel() { }

        [Fact]
        public void IsResumeCallback_MatchesStocksGoToCallbackOnly()
        {
            Assert.True(ClaimedVesselLaunchSite.IsResumeCallback((Callback)ResumeFlightOnSite));
            Assert.False(ClaimedVesselLaunchSite.IsResumeCallback((Callback)Cancel));
            Assert.False(ClaimedVesselLaunchSite.IsResumeCallback(null));
        }

        // The Space Center launch-site dialog's labels as LS-2's flight (2026-11-30_2137) read
        // them: stock shipSelected builds go-to, proceed, Cancel in that order.
        private const string StockProceed = "Clear the Launchpad and proceed (Recover Logi Cargo Rig)";
        private static readonly string[] StockFacilityLabels =
        {
            "Go to Logi Cargo Rig on Launchpad",
            StockProceed,
            "Cancel",
        };

        [Fact]
        public void ResumeOptionIndex_FindsStocksGoToButton_ByPositionAndProceedLabel()
        {
            Assert.Equal(0, ClaimedVesselLaunchSite.ResumeOptionIndex(StockFacilityLabels, StockProceed));
            // Localized labels: only the position and the proceed label are read.
            Assert.Equal(0, ClaimedVesselLaunchSite.ResumeOptionIndex(
                new[] { "Gehe zu Rig", "Weiter (Rig bergen)", "Abbrechen" }, "Weiter (Rig bergen)"));
        }

        [Fact]
        public void ResumeOptionIndex_MatchesNothing_WithoutAnUnambiguousGoToButton()
        {
            // Proceed label unknown or absent: no guess.
            Assert.Equal(-1, ClaimedVesselLaunchSite.ResumeOptionIndex(StockFacilityLabels, null));
            Assert.Equal(-1, ClaimedVesselLaunchSite.ResumeOptionIndex(StockFacilityLabels, "Recover and launch"));
            // No go-to button (proceed + Cancel only), or two candidates.
            Assert.Equal(-1, ClaimedVesselLaunchSite.ResumeOptionIndex(new[] { StockProceed, "Cancel" }, StockProceed));
            Assert.Equal(-1, ClaimedVesselLaunchSite.ResumeOptionIndex(
                new[] { "Go to A", "Go to B", StockProceed, "Cancel" }, StockProceed));
            Assert.Equal(-1, ClaimedVesselLaunchSite.ResumeOptionIndex(null, StockProceed));
        }

        [Fact]
        public void DescribeCallback_NamesMethodAndDeclaringType()
        {
            string text = ClaimedVesselLaunchSite.DescribeCallback((Callback)ResumeFlightOnSite);
            Assert.StartsWith("ResumeFlightOnSite@", text);
            Assert.Contains(nameof(ClaimedVesselFlyGateTests), text);
            Assert.Equal("null", ClaimedVesselLaunchSite.DescribeCallback(null));
        }

        // ---- the Alarm Clock app's Switch To ----

        [Fact]
        public void AlarmAppSwitchTo_RefusesEveryJumpRefusal()
        {
            Assert.False(AlarmAppSwitchTo.Refuses(AlarmJumpSwitchPatch.JumpDecision.LeaveToStock));
            Assert.True(AlarmAppSwitchTo.Refuses(AlarmJumpSwitchPatch.JumpDecision.RefuseGhost));
            Assert.True(AlarmAppSwitchTo.Refuses(AlarmJumpSwitchPatch.JumpDecision.RefuseReFly));
            Assert.True(AlarmAppSwitchTo.Refuses(AlarmJumpSwitchPatch.JumpDecision.RefuseClaimed));
        }

        [Fact]
        public void AlarmAppSwitchTo_HeldStation_DecidesRefuseClaimed_OutsideFlightOnly()
        {
            InstallChains(300);
            Assert.True(AlarmAppSwitchTo.Refuses(
                AlarmJumpSwitchPatch.DecideLive(StationPid, true, null, false, false, out GhostChain claiming)));
            Assert.NotNull(claiming);
            Assert.False(AlarmAppSwitchTo.Refuses(
                AlarmJumpSwitchPatch.DecideLive(StationPid, true, null, true, false, out _)));
        }

        [Fact]
        public void AlarmAppSwitchTo_MarkReevaluates_OnANewAlarm_AChangedList_OrAfterTheInterval()
        {
            Assert.True(AlarmAppSwitchTo.NeedsReevaluation(false, 0u, 0, 0f, 7u, 3, 10f));
            Assert.False(AlarmAppSwitchTo.NeedsReevaluation(true, 7u, 3, 10f, 7u, 3, 10.5f));
            Assert.True(AlarmAppSwitchTo.NeedsReevaluation(true, 7u, 3, 10f, 8u, 3, 10.5f));
            Assert.True(AlarmAppSwitchTo.NeedsReevaluation(true, 7u, 3, 10f, 7u, 4, 10.5f));
            Assert.True(AlarmAppSwitchTo.NeedsReevaluation(true, 7u, 3, 10f, 7u, 3,
                10f + AlarmAppSwitchTo.RecheckSeconds));
            Assert.True(AlarmAppSwitchTo.NeedsReevaluation(true, 7u, 3, 10f, 7u, 3, 9f));
        }

        // ---- wiring ----

        private static List<(Type patch, Type target, string method)> HarmonyTargets()
        {
            var result = new List<(Type, Type, string)>();
            foreach (Type t in typeof(ParsekHarmony).Assembly.GetTypes())
            {
                foreach (HarmonyPatch attr in t.GetCustomAttributes(typeof(HarmonyPatch), false))
                {
                    if (attr.info?.declaringType != null)
                        result.Add((t, attr.info.declaringType, attr.info.methodName));
                }
            }
            return result;
        }

        [Theory]
        [InlineData(typeof(SpaceTracking), "FlyVessel")]
        [InlineData(typeof(KSCVesselMarkers), "FlyVessel")]
        [InlineData(typeof(LaunchSiteFacility), "ResumeFlightOnSite")]
        [InlineData(typeof(AlarmClockMessageDialog), "OnJump")]
        [InlineData(typeof(AlarmClockUIFrame), "OnSwitchTo")]
        [InlineData(typeof(AlarmClockUIFrame), "EnableActionButtons")]
        [InlineData(typeof(AlarmClockUIFrame), "DisableActionButtons")]
        public void StockFlyTarget_IsPatched_AndExists(Type stockType, string method)
        {
            Assert.Contains(HarmonyTargets(), x => x.target == stockType && x.method == method);
            Assert.NotNull(AccessTools.Method(stockType, method));
        }

        [Fact]
        public void StockFlyButtons_AndTheGoToIndex_Exist()
        {
            Assert.NotNull(AccessTools.Field(typeof(SpaceTracking), "FlyButton"));
            Assert.NotNull(AccessTools.Field(typeof(KSCVesselMarker), "FlyButton"));
            Assert.NotNull(AccessTools.Field(typeof(PreFlightTests.LaunchSiteClear), "st"));
            Assert.NotNull(AccessTools.Method(typeof(PreFlightTests.LaunchSiteClear), "GetObstructingVesselIndex"));
            Assert.NotNull(AccessTools.Field(typeof(DialogGUIButton), "onOptionSelected"));
            Assert.NotNull(AccessTools.Field(typeof(AlarmClockUIFrame), "switchToAlarmButton"));
            Assert.NotNull(AccessTools.Field(typeof(AlarmClockUIFrame), "selectedAlarm"));
        }

        [Fact]
        public void LaunchSiteBuildingClick_IsNotPatched()
        {
            // OnClicked raises a go-to dialog only in a Making History mission, where Parsek is
            // inert; a postfix there would only warn about a go-to button that is not shown.
            Assert.DoesNotContain(HarmonyTargets(),
                x => x.target == typeof(LaunchSiteFacility) && x.method == "OnClicked");
        }

        private static string Source(string file)
        {
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Patches", file)));
        }

        [Fact]
        public void EveryGreyedFly_HasItsClickBlock_OnTheSamePredicate()
        {
            string disposal = Source("ClaimedVesselDisposalPatches.cs");
            // The marks: the Tracking Station's and the KSC marker's Fly greyed with the reason.
            Assert.Contains("Grey(tracking.FlyButton)", disposal);
            Assert.Contains("string flyWhy = held ? why :", disposal);
            Assert.Contains("StockUiReasonTooltip.Sync(tracking.FlyButton, flyWhy != null, flyWhy", disposal);
            Assert.Contains("ReadMarkerButton(__result, \"FlyButton\")", disposal);
            Assert.Contains("Surface + \" KSC Fly\"", disposal);

            // The blocks behind them.
            string ts = Source("GhostTrackingStationPatch.cs");
            Assert.Contains("ClaimedVesselDisposalPatches.RefuseFly(v, \"Tracking Station Fly\", log: true)", ts);
            Assert.Contains("ClaimedVesselDisposalPatches.RefuseFly(v, \"Tracking Station Fly\", log: false)", ts);
            Assert.Contains("ClaimedVesselDisposalPatches.RefuseFly(v, \"KSC marker Fly\", log: true)",
                Source("KscVesselMarkerFlyPatch.cs"));
            string site = Source("ClaimedVesselLaunchSitePatches.cs");
            Assert.Contains("ClaimedVesselLaunchSite.GreyResumeIfHeld(test, \"Space Center launch-site\")", site);
            Assert.Contains("[HarmonyPatch(typeof(LaunchSiteFacility), ClaimedVesselLaunchSite.ResumeMethodName)]", site);

            // The Alarm Clock app's Switch To: greyed and refused on the Jump's own decision.
            string alarm = Source("AlarmJumpSwitchPatch.cs");
            Assert.Contains("[HarmonyPatch(typeof(AlarmClockUIFrame), \"OnSwitchTo\")]", alarm);
            Assert.Contains("AlarmJumpSwitchPatch.DecideLive(pid, target, false, true, out GhostChain claiming)", alarm);
            Assert.Contains("[HarmonyPatch(typeof(AlarmClockUIFrame), \"EnableActionButtons\")]", alarm);
            Assert.Contains("AlarmJumpSwitchPatch.DecideLive(pid, target, false, false, out cachedClaiming)", alarm);
            Assert.Contains("button.interactable = false;", alarm);
        }
    }
}
