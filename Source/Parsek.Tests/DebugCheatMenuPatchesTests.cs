using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The stock Alt+F12 debug menu patches: the console's <c>/switch</c> routed through the
    /// alarm Jump's rules, the Rendezvous cheat refusing a ghost map vessel or the camera
    /// drone as its target, and the Comets "Kill" button keeping claimed comets.
    /// </summary>
    [Collection("Sequential")]
    public class DebugCheatMenuPatchesTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public DebugCheatMenuPatchesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ReFlySwitchGate.ResetForTesting();
            GhostMapPresence.ResetForTesting();
        }

        public void Dispose()
        {
            ReFlySwitchGate.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static void InstallSession()
        {
            var tree = new RecordingTree { Id = "tree-1" };
            tree.Recordings["P"] = new Recording { RecordingId = "P", VesselPersistentId = 100u, TreeId = "tree-1" };
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess-1",
                TreeId = "tree-1",
                ActiveReFlyRecordingId = "P",
            };
            ReFlySwitchGate.LiveSessionProviderForTesting = () =>
                new ReFlySwitchGate.LiveSession { Marker = marker, Tree = tree };
        }

        // ---------------- /switch ----------------

        [Theory]
        [InlineData(false, "LeaveToStock", false, "LeaveToStock")]
        [InlineData(false, "RefuseGhost", true, "LeaveToStock")]
        [InlineData(true, "RefuseGhost", true, "Refuse")]
        [InlineData(true, "RefuseReFly", true, "Refuse")]
        [InlineData(true, "RefuseReFly", false, "Refuse")]
        [InlineData(true, "RefuseClaimed", false, "Refuse")]
        [InlineData(true, "LeaveToStock", true, "FlightGates")]
        [InlineData(true, "LeaveToStock", false, "NonFlightPrepare")]
        public void ConsoleSwitch_Route_Matrix(bool found, string decision, bool flightBranch, string expected)
        {
            var d = (AlarmJumpSwitchPatch.JumpDecision)Enum.Parse(
                typeof(AlarmJumpSwitchPatch.JumpDecision), decision);
            Assert.Equal(expected, ConsoleSwitchCommandPatch.Route(found, d, flightBranch).ToString());
        }

        // catches: CHEAT-CONSOLE-SWITCH-EDGES edge 2 - in FLIGHT before FlightGlobals.ready
        // stock takes its save-and-reload branch, which skips the Merge / Discard question; the
        // route must refuse it there and keep the save-and-index preparation outside FLIGHT.
        [Theory]
        [InlineData(true, "LeaveToStock", false, true, "RefuseFlightNotReady")]
        [InlineData(true, "LeaveToStock", false, false, "NonFlightPrepare")]
        [InlineData(true, "LeaveToStock", true, true, "FlightGates")]
        [InlineData(true, "RefuseGhost", false, true, "Refuse")]
        [InlineData(false, "LeaveToStock", false, true, "LeaveToStock")]
        public void ConsoleSwitch_Route_FlightBeforeReady(
            bool found, string decision, bool flightBranch, bool flightScene, string expected)
        {
            var d = (AlarmJumpSwitchPatch.JumpDecision)Enum.Parse(
                typeof(AlarmJumpSwitchPatch.JumpDecision), decision);
            Assert.Equal(expected, ConsoleSwitchCommandPatch.Route(found, d, flightBranch, flightScene).ToString());
        }

        [Fact]
        public void ConsoleSwitch_NotReadyLine_NamesTheVessel()
        {
            string line = ConsoleSwitchCommandPatch.FormatConsoleNotReady("Mun Base");
            Assert.StartsWith("Parsek: cannot switch to \"Mun Base\" yet:", line);
        }

        // catches: the Prefix computing the scene but not passing it, so the not-ready route
        // never fires live (the 3-argument call reads flightScene=false).
        [Fact]
        public void ConsoleSwitch_Prefix_PassesTheFlightSceneAndHandlesNotReady()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Patches", "DebugCheatMenuPatches.cs"));
            string prefix = FarWatchSource.Body(src, "static bool Prefix(string arg, out Guid __state)");
            Assert.Contains("Route(true, decision, stockFlightBranch, flightScene)", prefix);
            int notReady = prefix.IndexOf("case ConsoleSwitchRoute.RefuseFlightNotReady:", StringComparison.Ordinal);
            Assert.True(notReady >= 0, "the Prefix must handle RefuseFlightNotReady");
            int ret = prefix.IndexOf("return false;", notReady, StringComparison.Ordinal);
            int next = prefix.IndexOf("case ConsoleSwitchRoute.FlightGates:", notReady, StringComparison.Ordinal);
            Assert.True(ret > notReady && ret < next, "the not-ready route must not run stock");
        }

        // catches: CHEAT-CONSOLE-SWITCH-EDGES edge 1 - the Switch-To gates standing aside on
        // CanSwitchVesselsFar=false for the alarm Jump and the console /switch, whose stock
        // code switches anyway (SetActiveVessel / ForceSetActiveVessel, no rule read).
        [Fact]
        public void FarSwitchRule_IsReadOnlyByTheMapSwitchTo()
        {
            Assert.True(MapFocusObjectOnSelectPatch.StockReadsFarSwitchRule(ReFlySwitchGate.PathMapSwitchTo));
            Assert.False(MapFocusObjectOnSelectPatch.StockReadsFarSwitchRule(ReFlySwitchGate.PathAlarmJump));
            Assert.False(MapFocusObjectOnSelectPatch.StockReadsFarSwitchRule(ReFlySwitchGate.PathConsoleSwitch));
            Assert.False(MapFocusObjectOnSelectPatch.StockReadsFarSwitchRule(ReFlySwitchGate.PathKerbalEngineer));
            Assert.False(MapFocusObjectOnSelectPatch.StockReadsFarSwitchRule(ReFlySwitchGate.PathKerbalAlarmClock));
            Assert.False(MapFocusObjectOnSelectPatch.StockReadsFarSwitchRule(ReFlySwitchGate.PathHaystack));
            Assert.False(MapFocusObjectOnSelectPatch.StockReadsFarSwitchRule(null));
        }

        // catches: the rule read moved out from under the path check (or the early return left
        // ungated), which lets a forced switch skip the pre-switch Merge / Discard decision.
        [Fact]
        public void PrepareOwnedVesselSwitch_ReadsTheFarRuleOnlyForThePathThatHasIt()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Patches", "MapFocusObjectOnSelectPatch.cs"));
            string prep = FarWatchSource.Body(src, "internal static bool PrepareOwnedVesselSwitch(");
            int derive = prep.IndexOf("bool readsFarSwitchRule = stockFarSwitchRule ?? StockReadsFarSwitchRule(reFlyPath);",
                StringComparison.Ordinal);
            int gate = prep.IndexOf("if (readsFarSwitchRule)", StringComparison.Ordinal);
            Assert.True(derive >= 0 && gate > derive, "derive=" + derive + " gate=" + gate);
            int read = prep.IndexOf(".CanSwitchVesselsFar", StringComparison.Ordinal);
            int dialog = prep.IndexOf("TryTakePreSwitch(", StringComparison.Ordinal);
            Assert.True(gate >= 0 && read > gate && dialog > read,
                "gate=" + gate + " read=" + read + " dialog=" + dialog);
            Assert.Equal(prep.IndexOf(".CanSwitchVesselsFar", StringComparison.Ordinal),
                prep.LastIndexOf(".CanSwitchVesselsFar", StringComparison.Ordinal));
        }

        // catches: an outside switch the far-watch token refused (console /switch, any
        // ForceSetActiveVessel) replaying on the map path, whose derived far-switch rule let the
        // gates stand aside on CanSwitchVesselsFar=false and skip the Merge / Discard decision.
        [Fact]
        public void Replay_PassesItsOwnFarRuleToTheGates()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Patches", "MapFocusObjectOnSelectPatch.cs"));
            string replay = FarWatchSource.Body(src, "internal static void ReplayOwnedVesselSwitch(");
            Assert.Contains("out intentId, stockFarSwitchRule)", replay);
            string drone = FarWatchSource.Strip(FarWatchSource.Read("Patches", "CameraDronePatches.cs"));
            Assert.Contains("ReFlySwitchGate.PathMapSwitchTo, \"Switch\", stockFarSwitchRule: false", drone);
        }

        [Fact]
        public void ConsoleSwitch_FindFirstNameMatch_IsStocksOrdinalFirstMatch()
        {
            var names = new List<string> { "Ghost: Duna Outpost", "duna outpost", "Duna Outpost", "Duna Outpost" };
            Assert.Equal(2, ConsoleSwitchCommandPatch.FindFirstNameMatch(names, "Duna Outpost"));
            Assert.Equal(0, ConsoleSwitchCommandPatch.FindFirstNameMatch(names, "Ghost: Duna Outpost"));
            Assert.Equal(-1, ConsoleSwitchCommandPatch.FindFirstNameMatch(names, "Mun Base"));
            Assert.Equal(-1, ConsoleSwitchCommandPatch.FindFirstNameMatch(null, "Mun Base"));
            Assert.Equal(-1, ConsoleSwitchCommandPatch.FindFirstNameMatch(new List<string>(), null));
        }

        [Theory]
        [InlineData("RefuseGhost", "never flown")]
        [InlineData("RefuseReFly", "Re-Fly session")]
        [InlineData("RefuseClaimed", "committed future flight holds this vessel")]
        public void ConsoleSwitch_RefusalLine_NamesTheVesselAndTheReason(string decision, string reason)
        {
            var d = (AlarmJumpSwitchPatch.JumpDecision)Enum.Parse(
                typeof(AlarmJumpSwitchPatch.JumpDecision), decision);
            string line = ConsoleSwitchCommandPatch.FormatConsoleRefusal("Mun Base", d);
            Assert.StartsWith("Parsek: cannot switch to \"Mun Base\": ", line);
            Assert.Contains(reason, line);
        }

        [Fact]
        public void ConsoleSwitch_HandoffLine_NamesTheVessel()
        {
            Assert.Contains("\"Mun Base\"", ConsoleSwitchCommandPatch.FormatConsoleHandoff("Mun Base"));
        }

        // catches: the console path reusing the alarm's Re-Fly path name or skipping the gate.
        [Fact]
        public void ConsoleSwitch_DecideLive_ReFlySessionRefusesOnTheConsolePath()
        {
            InstallSession();

            Assert.Equal(AlarmJumpSwitchPatch.JumpDecision.RefuseReFly,
                AlarmJumpSwitchPatch.DecideLive(200u, false, null, false, true,
                    ReFlySwitchGate.PathConsoleSwitch, ConsoleSwitchCommandPatch.Label, out _));
            Assert.Contains(logLines, l =>
                l.Contains("[ReFlySession]")
                && l.Contains("Switch refused sess=sess-1 path=consoleSwitch target=200 reason=notSessionVessel"));

            // The session's own vessel is reachable.
            Assert.Equal(AlarmJumpSwitchPatch.JumpDecision.LeaveToStock,
                AlarmJumpSwitchPatch.DecideLive(100u, false, null, false, true,
                    ReFlySwitchGate.PathConsoleSwitch, ConsoleSwitchCommandPatch.Label, out _));
        }

        [Fact]
        public void ConsoleSwitch_DecideLive_GhostMapVesselIsRefused()
        {
            GhostMapPresence.RegisterGhostMapVesselPidForTesting(555u);
            Assert.Equal(AlarmJumpSwitchPatch.JumpDecision.RefuseGhost,
                AlarmJumpSwitchPatch.DecideLive(555u, true, null, true, true,
                    ReFlySwitchGate.PathConsoleSwitch, ConsoleSwitchCommandPatch.Label, out _));
        }

        // The alarm overload keeps its own path name.
        [Fact]
        public void AlarmJump_DecideLive_StillUsesTheAlarmPath()
        {
            InstallSession();
            AlarmJumpSwitchPatch.DecideLive(200u, false, null, false, true, out _);
            Assert.Contains(logLines, l => l.Contains("path=alarmJump target=200"));
            Assert.DoesNotContain(logLines, l => l.Contains("path=consoleSwitch"));
        }

        // ---------------- Rendezvous ----------------

        [Theory]
        [InlineData(false, false, "LeaveToStock")]
        [InlineData(true, false, "RefuseGhostMapVessel")]
        [InlineData(true, true, "RefuseCameraDrone")]
        public void Rendezvous_Decide_Matrix(bool ghostOrDrone, bool drone, string expected)
        {
            Assert.Equal(expected, CheatRendezvousTargetPatch.Decide(ghostOrDrone, drone).ToString());
        }

        [Fact]
        public void Rendezvous_LivePredicate_RefusesARegisteredGhostAndLeavesARealVessel()
        {
            GhostMapPresence.RegisterGhostMapVesselPidForTesting(777u);
            Assert.Equal(CheatRendezvousTargetPatch.RendezvousDecision.RefuseGhostMapVessel,
                CheatRendezvousTargetPatch.Decide(GhostMapPresence.IsGhostOrDroneVessel(777u),
                    CameraDroneIdentity.IsDrone(777u)));
            Assert.Equal(CheatRendezvousTargetPatch.RendezvousDecision.LeaveToStock,
                CheatRendezvousTargetPatch.Decide(GhostMapPresence.IsGhostOrDroneVessel(778u),
                    CameraDroneIdentity.IsDrone(778u)));
        }

        [Fact]
        public void Rendezvous_RefusalLine_NamesTheTarget()
        {
            Assert.Equal(
                "Rendezvous cheat refused: the target is a Parsek ghost map vessel (a recorded flight, not a vessel) "
                + "targetPid=777 name='Ghost: Station'",
                CheatRendezvousTargetPatch.FormatRefusal(
                    CheatRendezvousTargetPatch.RendezvousDecision.RefuseGhostMapVessel, 777u, "Ghost: Station"));
            Assert.Contains("far-watch camera drone", CheatRendezvousTargetPatch.FormatRefusal(
                CheatRendezvousTargetPatch.RendezvousDecision.RefuseCameraDrone, 9u, null));
        }

        // ---------------- Comets Kill ----------------

        [Theory]
        [InlineData(false, false, false, "NotAComet")]
        [InlineData(false, true, true, "NotAComet")]
        [InlineData(true, true, false, "KeepGhost")]
        [InlineData(true, true, true, "KeepGhost")]
        [InlineData(true, false, true, "KeepClaimed")]
        [InlineData(true, false, false, "Kill")]
        public void CometKill_Decide_Matrix(bool comet, bool ghost, bool claimed, string expected)
        {
            Assert.Equal(expected, CheatCometKillPatch.Decide(comet, ghost, claimed).ToString());
        }

        [Fact]
        public void CometKill_Summary_CountsEveryOutcome()
        {
            Assert.Equal("Comet Kill cheat: killed=3 keptClaimed=0 keptGhost=0",
                CheatCometKillPatch.FormatSummary(3, 0, 0));
            string kept = CheatCometKillPatch.FormatSummary(1, 2, 1);
            Assert.StartsWith("Comet Kill cheat: killed=1 keptClaimed=2 keptGhost=1", kept);
            Assert.Contains("committed future flight", kept);
        }

        // catches: the kill keeping a comet the claim gate would not hold, or the reverse; the
        // live arm the patch reads is the Tracking Station Recover / Delete gate's own.
        [Fact]
        public void CometKill_ClaimedArm_IsTheDisposalGatesPredicate()
        {
            try
            {
                ClaimedVesselDisposalGate.ChainsOverrideForTesting = () => new Dictionary<uint, GhostChain>();
                ClaimedVesselDisposalGate.UtOverrideForTesting = () => 1000.0;
                ClaimedVesselDisposalGate.FutureUseOverrideForTesting = (pid, guid, crew, spaceObject, now) =>
                    pid == 42u ? new ReFlyHoldEntry { Pid = 42u, Evidence = "grab", RecordingId = "r1" } : null;

                bool held = ClaimedVesselDisposalGate.IsHeldLive(42u, "g42", CheatCometKillPatch.Site, out _);
                bool free = ClaimedVesselDisposalGate.IsHeldLive(43u, "g43", CheatCometKillPatch.Site, out _);
                Assert.Equal(CheatCometKillPatch.CometKillVerdict.KeepClaimed,
                    CheatCometKillPatch.Decide(true, false, held));
                Assert.Equal(CheatCometKillPatch.CometKillVerdict.Kill,
                    CheatCometKillPatch.Decide(true, false, free));
            }
            finally
            {
                ClaimedVesselDisposalGate.ResetForTesting();
            }
        }

        // ---------------- patch targets ----------------

        [Fact]
        public void Patches_TargetStockDebugMenuMembers()
        {
            const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            MethodInfo onSwitch = typeof(ConsoleCommands).GetMethod("OnSwitchCommand", Inst);
            Assert.NotNull(onSwitch);
            ParameterInfo[] sp = onSwitch.GetParameters();
            Assert.Single(sp);
            Assert.Equal(typeof(string), sp[0].ParameterType);
            Assert.Equal("arg", sp[0].Name); // Harmony binds the Prefix's `arg` by name

            MethodInfo rendezvous = typeof(FlightGlobals).GetMethod(
                nameof(FlightGlobals.SetShipOrbitRendezvous), Inst);
            Assert.NotNull(rendezvous);
            ParameterInfo[] rp = rendezvous.GetParameters();
            Assert.Equal(3, rp.Length);
            Assert.Equal(typeof(Vessel), rp[0].ParameterType);
            Assert.Equal("target", rp[0].Name); // Harmony binds the Prefix's `target` by name

            MethodInfo kill = typeof(CheatsComets).GetMethod("OnKillClick", Inst);
            Assert.NotNull(kill);
            Assert.Empty(kill.GetParameters());

            foreach (Type t in new[]
            {
                typeof(ConsoleSwitchCommandPatch), typeof(CheatRendezvousTargetPatch), typeof(CheatCometKillPatch),
            })
            {
                Assert.NotEmpty(t.GetCustomAttributes(typeof(HarmonyPatch), false));
                MethodInfo prefix = t.GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(prefix);
                Assert.Equal(typeof(bool), prefix.ReturnType);
            }
        }
    }
}
