using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half and dispatch rows of <c>RenameVessel name= [pid=]</c>: a player's accept in
    /// the stock rename dialog for one live vessel (vessel names, design 15.3).
    /// </summary>
    public class TestCommandRenameVesselTests
    {
        private const string Verb = "RenameVessel";

        private static DispatchState At(TestCommandScene scene) => new DispatchState
        {
            Scene = scene,
            GameLoaded = true,
            SettingsPresent = true,
        };

        private static ParsedCommand Cmd(string args)
            => TestCommandParser.ParseLine("id=1 cmd=" + Verb + " " + args, 1);

        private static string Value(List<KeyValuePair<string, string>> payload, string key)
            => payload.Single(kv => kv.Key == key).Value;

        private static VesselNameDecision Decision(long seq, string name, VesselNameSource source)
            => new VesselNameDecision { Seq = seq, Name = name, Source = source };

        // ----- table rows -----

        [Fact]
        public void TheVerbIsImplemented_VesselScenes_DefaultBudget_AndMutating()
        {
            Assert.Equal(TestCommandRenameVessel.Verb, Verb);
            Assert.Equal(TestCommandVerbClass.Implemented, TestCommandVerbs.Classify(Verb));
            Assert.Equal(VerbSceneRequirement.RequiresVesselScene, TestCommandDispatcher.RequirementFor(Verb));
            Assert.Equal(60.0, DeferralBudget.BudgetSeconds(Verb));
            Assert.True(TestCommandVerbs.IsStateMutatingVerb(Verb));
        }

        [Fact]
        public void Dispatch_ExecutesInFlight_EvenWithALiveRecorder()
        {
            // A live recorder is the ordinary case: the capture needs a recorded vessel.
            var st = At(TestCommandScene.Flight);
            st.Recording = true;
            st.HasTree = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("name=VN"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void Dispatch_ExecutesInTheTrackingStation()
        {
            // The Tracking Station's vessel info header renames an unloaded vessel.
            var r = TestCommandDispatcher.DecideDispatch(Cmd("name=VN pid=42"), At(TestCommandScene.TrackingStation));
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Theory]
        [InlineData("SpaceCenter")]
        [InlineData("MainMenu")]
        [InlineData("Editor")]
        [InlineData("Other")]
        public void Dispatch_DefersOutsideFlightAndTheTrackingStation(string sceneName)
        {
            var scene = (TestCommandScene)System.Enum.Parse(typeof(TestCommandScene), sceneName);
            var r = TestCommandDispatcher.DecideDispatch(Cmd("name=VN"), At(scene));
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(TestCommandDispatcher.NotInVesselSceneReason, r.Reason);
            Assert.Equal("not-in-vessel-scene", r.Reason);
        }

        [Fact]
        public void IsVesselScene_IsExactlyFlightAndTheTrackingStation()
        {
            foreach (TestCommandScene scene in System.Enum.GetValues(typeof(TestCommandScene)))
            {
                bool expected = scene == TestCommandScene.Flight || scene == TestCommandScene.TrackingStation;
                Assert.Equal(expected, TestCommandDispatcher.IsVesselScene(scene));
            }
        }

        [Fact]
        public void RequiresVesselScene_IsExactlyRenameVessel()
        {
            int rows = 0;
            foreach (var kv in TestCommandDispatcher.PreconditionTable)
            {
                if (kv.Value != VerbSceneRequirement.RequiresVesselScene) continue;
                rows++;
                Assert.Equal(Verb, kv.Key);
            }
            Assert.Equal(1, rows);
        }

        [Fact]
        public void APercentEncodedNameWithSpacesReachesTheVerbDecoded()
        {
            ParsedCommand cmd = Cmd("name=VN1%20Alpha%20Probe pid=42");
            Assert.True(cmd.ParseOk);
            Assert.Equal("VN1 Alpha Probe", cmd.Args["name"]);
            Assert.Null(TestCommandRenameVessel.ParseName(cmd.Args["name"], out string name));
            Assert.Equal("VN1 Alpha Probe", name);
        }

        // ----- args -----

        [Theory]
        [InlineData(null, "renamevessel-name-arg-missing")]
        [InlineData("", "renamevessel-name-arg-missing")]
        [InlineData(" ", "renamevessel-name-arg-invalid")]
        [InlineData("\t  ", "renamevessel-name-arg-invalid")]
        public void ParseName_RefusesAbsentAndBlank(string raw, string reason)
        {
            Assert.Equal(reason, TestCommandRenameVessel.ParseName(raw, out string name));
            Assert.Null(name);
        }

        [Theory]
        [InlineData("VN1 Alpha")]
        [InlineData(" padded ")]
        [InlineData("#autoLOC_501232")]
        public void ParseName_PassesTheNameVerbatim(string raw)
        {
            Assert.Null(TestCommandRenameVessel.ParseName(raw, out string name));
            Assert.Equal(raw, name);
        }

        [Fact]
        public void ParsePid_AbsentMeansTheActiveVessel()
        {
            Assert.Null(TestCommandRenameVessel.ParsePid(null, out uint pid, out bool hasPid));
            Assert.False(hasPid);
            Assert.Equal(0u, pid);
            Assert.Null(TestCommandRenameVessel.ParsePid("", out pid, out hasPid));
            Assert.False(hasPid);
        }

        [Theory]
        [InlineData("1", 1u)]
        [InlineData("2200110033", 2200110033u)]
        [InlineData("4294967295", 4294967295u)]
        public void ParsePid_AcceptsAPositiveDecimalUint(string raw, uint expected)
        {
            Assert.Null(TestCommandRenameVessel.ParsePid(raw, out uint pid, out bool hasPid));
            Assert.True(hasPid);
            Assert.Equal(expected, pid);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-5")]
        [InlineData("+5")]
        [InlineData(" 5")]
        [InlineData("abc")]
        [InlineData("4294967296")]
        [InlineData("1.5")]
        public void ParsePid_RefusesAnythingElse(string raw)
        {
            Assert.Equal(TestCommandRenameVessel.PidArgInvalidReason,
                TestCommandRenameVessel.ParsePid(raw, out uint pid, out bool hasPid));
            Assert.False(hasPid);
            Assert.Equal(0u, pid);
        }

        // ----- target gate -----

        [Fact]
        public void DecideTarget_RefusesInGateOrder()
        {
            Assert.Equal("renamevessel-vessel-not-found",
                TestCommandRenameVessel.DecideTarget(true, false, true, false));
            Assert.Equal("renamevessel-no-active-vessel",
                TestCommandRenameVessel.DecideTarget(false, false, true, false));
            Assert.Equal("renamevessel-target-is-ghost",
                TestCommandRenameVessel.DecideTarget(true, true, true, false));
            Assert.Equal("renamevessel-accept-unavailable",
                TestCommandRenameVessel.DecideTarget(false, true, false, false));
            Assert.Null(TestCommandRenameVessel.DecideTarget(true, true, false, true));
            Assert.Null(TestCommandRenameVessel.DecideTarget(false, true, false, true));
        }

        [Fact]
        public void EveryGateReasonIsInTheReasonsTable_InOrder()
        {
            Assert.Equal(new[]
            {
                TestCommandRenameVessel.NameArgMissingReason,
                TestCommandRenameVessel.NameArgInvalidReason,
                TestCommandRenameVessel.PidArgInvalidReason,
                TestCommandRenameVessel.PriorityArgMissingReason,
                TestCommandRenameVessel.PriorityArgInvalidReason,
                TestCommandRenameVessel.PriorityWithoutPartReason,
                TestCommandRenameVessel.NoActiveVesselReason,
                TestCommandRenameVessel.VesselNotFoundReason,
                TestCommandRenameVessel.TargetIsGhostReason,
                TestCommandRenameVessel.VesselUnloadedReason,
                TestCommandRenameVessel.PartNotFoundReason,
                TestCommandRenameVessel.PartAmbiguousReason,
                TestCommandRenameVessel.PartNamingUnavailableReason,
                TestCommandRenameVessel.AcceptUnavailableReason,
                TestCommandRenameVessel.RecWithPidReason,
                TestCommandRenameVessel.RecWithPartReason,
                TestCommandRenameVessel.TypeWithoutRecReason,
                TestCommandRenameVessel.TypeArgInvalidReason,
                TestCommandRenameVessel.GhostMapClosedReason,
                TestCommandRenameVessel.GhostNotFoundReason,
                TestCommandRenameVessel.GhostPanelUnavailableReason,
            }, TestCommandRenameVessel.Reasons);
            Assert.Equal(new[]
            {
                TestCommandRenameVessel.AcceptThrewReason,
                TestCommandRenameVessel.NotAppliedReason,
                TestCommandRenameVessel.GhostPanelNotShowingReason,
                TestCommandRenameVessel.GhostDialogNotOpenedReason,
                TestCommandRenameVessel.GhostDialogLostReason,
                TestCommandRenameVessel.GhostTimeoutReason,
                TestCommandRenameVessel.GhostSeedMismatchReason,
                TestCommandRenameVessel.GhostTypeUnavailableReason,
                TestCommandRenameVessel.GhostNotRecordedReason,
                TestCommandRenameVessel.GhostLockHeldReason,
                TestCommandRenameVessel.GhostStockActionsUnlockedReason,
            }, TestCommandRenameVessel.ErrorReasons);
            Assert.Empty(TestCommandRenameVessel.Reasons.Intersect(TestCommandRenameVessel.ErrorReasons));
        }

        [Fact]
        public void WasApplied_IsAnOrdinalCompare()
        {
            Assert.True(TestCommandRenameVessel.WasApplied("VN", "VN"));
            Assert.False(TestCommandRenameVessel.WasApplied("VN", "vn"));
            Assert.False(TestCommandRenameVessel.WasApplied("VN", null));
        }

        // ----- decision read -----

        [Fact]
        public void PickDecision_TakesTheHighestSeqOverTheIdentityGuids()
        {
            var byGuid = new Dictionary<string, VesselNameDecision>
            {
                ["a"] = Decision(3, "Old", VesselNameSource.StockDialog),
                ["b"] = Decision(7, "New", VesselNameSource.ParsekRename),
            };
            VesselNameDecision d = TestCommandRenameVessel.PickDecision(
                new[] { "a", "missing", "b" }, g => byGuid.TryGetValue(g, out var x) ? x : null);
            Assert.Equal(7L, d.Seq);
            Assert.Equal("New", d.Name);
            Assert.Null(TestCommandRenameVessel.PickDecision(new[] { "missing" }, g => null));
            Assert.Null(TestCommandRenameVessel.PickDecision(null, g => null));
        }

        // ----- answer -----

        [Fact]
        public void BuildOkPayload_CarriesTheOldAndNewNamesAndTheDecision()
        {
            List<KeyValuePair<string, string>> p = TestCommandRenameVessel.BuildOkPayload(
                2200110033u, "GS1 Auto-Chute Booster", "VN1 Alpha", "Ship", true, 1,
                Decision(4, "VN1 Alpha", VesselNameSource.StockDialog));
            Assert.Equal(new[] { "pid", "old", "new", "type", "active", "changed", "legs", "decision", "decisionName" },
                p.Select(kv => kv.Key).ToArray());
            Assert.Equal("2200110033", Value(p, "pid"));
            Assert.Equal("GS1 Auto-Chute Booster", Value(p, "old"));
            Assert.Equal("VN1 Alpha", Value(p, "new"));
            Assert.Equal("true", Value(p, "changed"));
            Assert.Equal("1", Value(p, "legs"));
            Assert.Equal("StockDialog", Value(p, "decision"));
            Assert.Equal("VN1 Alpha", Value(p, "decisionName"));
        }

        [Fact]
        public void BuildOkPayload_WithNoDecision_SaysNone()
        {
            List<KeyValuePair<string, string>> p = TestCommandRenameVessel.BuildOkPayload(
                5u, "Same", "Same", "Probe", false, 0, null);
            Assert.Equal("false", Value(p, "changed"));
            Assert.Equal("false", Value(p, "active"));
            Assert.Equal("0", Value(p, "legs"));
            Assert.Equal("none", Value(p, "decision"));
            Assert.Equal("", Value(p, "decisionName"));
        }

        [Fact]
        public void FormatAppliedLine_IsGrepStableAndQuotesTheNames()
        {
            Assert.Equal(
                "renamevessel applied pid=42 old='VN1 Alpha' new='VN1 Bravo' type=Ship active=true " +
                "changed=true legs=2 decision=StockDialog decisionName='VN1 Bravo'",
                TestCommandRenameVessel.FormatAppliedLine(42u, "VN1 Alpha", "VN1 Bravo", "Ship", true, 2,
                    Decision(9, "VN1 Bravo", VesselNameSource.StockDialog)));
            Assert.Equal(
                "renamevessel applied pid=7 old='' new='X' type=Probe active=false changed=true " +
                "legs=0 decision=none decisionName=''",
                TestCommandRenameVessel.FormatAppliedLine(7u, null, "X", "Probe", false, 0, null));
        }

        // ----- part naming (part= priority=) -----

        [Fact]
        public void ParsePartNaming_BothAbsentIsTheVesselAccept()
        {
            Assert.Null(TestCommandRenameVessel.ParsePartNaming(null, null, 20,
                out string partName, out int priority, out bool hasPart));
            Assert.False(hasPart);
            Assert.Null(partName);
            Assert.Equal(0, priority);
            Assert.Null(TestCommandRenameVessel.ParsePartNaming("", "", 20, out partName, out priority, out hasPart));
            Assert.False(hasPart);
        }

        [Theory]
        [InlineData("mk1pod.v2", "0", 0)]
        [InlineData("mk1pod.v2", "5", 5)]
        [InlineData("probeCoreOcto2.v2", "20", 20)]
        public void ParsePartNaming_AcceptsAPartAndAPriorityInTheSliderRange(string part, string raw, int expected)
        {
            Assert.Null(TestCommandRenameVessel.ParsePartNaming(part, raw, 20,
                out string partName, out int priority, out bool hasPart));
            Assert.True(hasPart);
            Assert.Equal(part, partName);
            Assert.Equal(expected, priority);
        }

        [Theory]
        [InlineData(null, "5", "renamevessel-priority-without-part")]
        [InlineData("", "5", "renamevessel-priority-without-part")]
        [InlineData("mk1pod.v2", null, "renamevessel-priority-arg-missing")]
        [InlineData("mk1pod.v2", "", "renamevessel-priority-arg-missing")]
        [InlineData("mk1pod.v2", "21", "renamevessel-priority-arg-invalid")]
        [InlineData("mk1pod.v2", "-1", "renamevessel-priority-arg-invalid")]
        [InlineData("mk1pod.v2", "+5", "renamevessel-priority-arg-invalid")]
        [InlineData("mk1pod.v2", " 5", "renamevessel-priority-arg-invalid")]
        [InlineData("mk1pod.v2", "2.5", "renamevessel-priority-arg-invalid")]
        [InlineData("mk1pod.v2", "high", "renamevessel-priority-arg-invalid")]
        [InlineData("mk1pod.v2", "99999999999", "renamevessel-priority-arg-invalid")]
        public void ParsePartNaming_RefusesAnUnpairedOrOutOfRangePriority(string part, string raw, string reason)
        {
            Assert.Equal(reason, TestCommandRenameVessel.ParsePartNaming(part, raw, 20,
                out string partName, out int priority, out bool _));
            Assert.Null(partName);
            Assert.Equal(0, priority);
        }

        [Fact]
        public void ParsePartNaming_TheCeilingIsTheGivenSliderMax()
        {
            Assert.Null(TestCommandRenameVessel.ParsePartNaming("p", "30", 30, out _, out int priority, out _));
            Assert.Equal(30, priority);
            Assert.Equal(TestCommandRenameVessel.PriorityArgInvalidReason,
                TestCommandRenameVessel.ParsePartNaming("p", "11", 10, out _, out _, out _));
        }

        [Fact]
        public void APartNamingCommandReachesTheVerbWithItsArgs()
        {
            ParsedCommand cmd = Cmd("name=VN11%20Capsule part=mk1pod.v2 priority=5");
            Assert.True(cmd.ParseOk);
            Assert.Equal("mk1pod.v2", cmd.Args[TestCommandRenameVessel.PartKey]);
            Assert.Equal("5", cmd.Args[TestCommandRenameVessel.PriorityKey]);
            var r = TestCommandDispatcher.DecideDispatch(cmd, At(TestCommandScene.Flight));
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void DecidePartTarget_RefusesInGateOrder()
        {
            Assert.Equal("renamevessel-vessel-unloaded",
                TestCommandRenameVessel.DecidePartTarget(false, 0, false, false));
            Assert.Equal("renamevessel-part-not-found",
                TestCommandRenameVessel.DecidePartTarget(true, 0, true, true));
            Assert.Equal("renamevessel-part-ambiguous",
                TestCommandRenameVessel.DecidePartTarget(true, 2, true, true));
            Assert.Equal("renamevessel-part-naming-unavailable",
                TestCommandRenameVessel.DecidePartTarget(true, 1, false, false));
            Assert.Equal("renamevessel-accept-unavailable",
                TestCommandRenameVessel.DecidePartTarget(true, 1, true, false));
            Assert.Null(TestCommandRenameVessel.DecidePartTarget(true, 1, true, true));
        }

        [Fact]
        public void ThePartNamingButtonIsStocksSetVesselNamingEvent()
        {
            Assert.Equal("SetVesselNaming", TestCommandRenameVessel.PartNamingEventName);
        }

        [Fact]
        public void WasPartNamingApplied_NeedsTheNamingNameAndPriority()
        {
            Assert.True(TestCommandRenameVessel.WasPartNamingApplied("VN", 5, true, "VN", 5));
            Assert.False(TestCommandRenameVessel.WasPartNamingApplied("VN", 5, false, null, 0));
            Assert.False(TestCommandRenameVessel.WasPartNamingApplied("VN", 5, true, "vn", 5));
            Assert.False(TestCommandRenameVessel.WasPartNamingApplied("VN", 5, true, "VN", 4));
        }

        [Fact]
        public void BuildPartOkPayload_IsTheVesselPayloadPlusThePartFields()
        {
            List<KeyValuePair<string, string>> p = TestCommandRenameVessel.BuildPartOkPayload(
                "probeCoreOcto2.v2", 4012u, 2, "VN11 Lower",
                2200110033u, "VN11 Capsule", "VN11 Capsule", "Ship", true, 1,
                Decision(3, "VN11 Capsule", VesselNameSource.StockPartNaming));
            Assert.Equal(new[]
            {
                "pid", "old", "new", "type", "active", "changed", "legs", "decision", "decisionName",
                "part", "partId", "priority", "requested",
            }, p.Select(kv => kv.Key).ToArray());
            Assert.Equal("false", Value(p, "changed"));
            Assert.Equal("StockPartNaming", Value(p, "decision"));
            Assert.Equal("probeCoreOcto2.v2", Value(p, "part"));
            Assert.Equal("4012", Value(p, "partId"));
            Assert.Equal("2", Value(p, "priority"));
            Assert.Equal("VN11 Lower", Value(p, "requested"));
        }

        [Fact]
        public void FormatPartAppliedLine_PutsThePartFirstSoAVesselPatternNeverMatchesIt()
        {
            string line = TestCommandRenameVessel.FormatPartAppliedLine(
                "mk1pod.v2", 77u, 5, "VN11 Capsule",
                42u, "GS1 Auto-Chute Booster", "VN11 Capsule", "Ship", true, 1,
                Decision(1, "VN11 Capsule", VesselNameSource.StockPartNaming));
            Assert.Equal(
                "renamevessel applied part='mk1pod.v2' partId=77 priority=5 requested='VN11 Capsule' " +
                "pid=42 old='GS1 Auto-Chute Booster' new='VN11 Capsule' type=Ship active=true " +
                "changed=true legs=1 decision=StockPartNaming decisionName='VN11 Capsule'",
                line);
            Assert.False(line.StartsWith("renamevessel applied pid=", System.StringComparison.Ordinal));
        }
    
        // ----- ghost rename (rec=) -----

        [Fact]
        public void Dispatch_AGhostRename_ExecutesInFlightAndInTheTrackingStation()
        {
            Assert.Equal(DispatchDecision.Execute, TestCommandDispatcher.DecideDispatch(
                Cmd("rec=cn-relay-a name=VN type=Probe"), At(TestCommandScene.Flight)).Decision);
            Assert.Equal(DispatchDecision.Execute, TestCommandDispatcher.DecideDispatch(
                Cmd("rec=cn-relay-a name=VN"), At(TestCommandScene.TrackingStation)).Decision);
        }

        [Fact]
        public void ParseGhostArgs_NoRec_IsTheVesselPath_UnlessTypeIsGiven()
        {
            Assert.Null(TestCommandRenameVessel.ParseGhostArgs(null, null, false, false,
                out string recId, out VesselType? type, out bool hasRec));
            Assert.False(hasRec);
            Assert.Null(recId);
            Assert.Null(type);
            Assert.Null(TestCommandRenameVessel.ParseGhostArgs("", "", true, true, out _, out _, out hasRec));
            Assert.False(hasRec);
            Assert.Equal(TestCommandRenameVessel.TypeWithoutRecReason,
                TestCommandRenameVessel.ParseGhostArgs(null, "Probe", false, false, out _, out _, out _));
        }

        [Fact]
        public void ParseGhostArgs_RecExcludesPidAndPartNaming_InThatOrder()
        {
            Assert.Equal(TestCommandRenameVessel.RecWithPidReason,
                TestCommandRenameVessel.ParseGhostArgs("r", "Bogus", true, true, out _, out _, out bool hasRec));
            Assert.True(hasRec);
            Assert.Equal(TestCommandRenameVessel.RecWithPartReason,
                TestCommandRenameVessel.ParseGhostArgs("r", "Bogus", false, true, out _, out _, out _));
            Assert.Equal(TestCommandRenameVessel.TypeArgInvalidReason,
                TestCommandRenameVessel.ParseGhostArgs("r", "Bogus", false, false, out _, out _, out _));
        }

        [Fact]
        public void ParseGhostArgs_TypeIsOneOfTheShipTypes_Ordinal()
        {
            foreach (string t in TestCommandRenameVessel.GhostTypeValues)
            {
                Assert.Null(TestCommandRenameVessel.ParseGhostArgs("r", t, false, false,
                    out string recId, out VesselType? type, out bool hasRec));
                Assert.True(hasRec);
                Assert.Equal("r", recId);
                Assert.Equal(t, type.Value.ToString());
            }
            // Refused kinds and a wrong case are not ship types.
            foreach (string bad in new[] { "Debris", "SpaceObject", "DeployedScienceController", "Flag", "EVA", "probe" })
                Assert.Equal(TestCommandRenameVessel.TypeArgInvalidReason,
                    TestCommandRenameVessel.ParseGhostArgs("r", bad, false, false, out _, out _, out _));
            Assert.Null(TestCommandRenameVessel.ParseGhostArgs("r", null, false, false,
                out _, out VesselType? none, out _));
            Assert.Null(none);
        }

        [Fact]
        public void DecideGhostTarget_GateOrder()
        {
            Assert.Equal(TestCommandRenameVessel.GhostMapClosedReason,
                TestCommandRenameVessel.DecideGhostTarget(true, false, false, false, false));
            // The Tracking Station has no map toggle to check.
            Assert.Equal(TestCommandRenameVessel.GhostNotFoundReason,
                TestCommandRenameVessel.DecideGhostTarget(false, false, false, false, false));
            Assert.Equal(TestCommandRenameVessel.GhostNotFoundReason,
                TestCommandRenameVessel.DecideGhostTarget(true, true, false, false, false));
            Assert.Equal(TestCommandRenameVessel.GhostPanelUnavailableReason,
                TestCommandRenameVessel.DecideGhostTarget(true, true, true, false, false));
            Assert.Equal(TestCommandRenameVessel.AcceptUnavailableReason,
                TestCommandRenameVessel.DecideGhostTarget(false, false, true, true, false));
            Assert.Null(TestCommandRenameVessel.DecideGhostTarget(true, true, true, true, true));
            Assert.Null(TestCommandRenameVessel.DecideGhostTarget(false, false, true, true, true));
        }

        [Fact]
        public void DecideGhostOpen_PanelFirst_ThenDialog()
        {
            Assert.Equal(TestCommandRenameVessel.GhostPanelNotShowingReason,
                TestCommandRenameVessel.DecideGhostOpen(false, false));
            Assert.Equal(TestCommandRenameVessel.GhostPanelNotShowingReason,
                TestCommandRenameVessel.DecideGhostOpen(false, true));
            Assert.Equal(TestCommandRenameVessel.GhostDialogNotOpenedReason,
                TestCommandRenameVessel.DecideGhostOpen(true, false));
            Assert.Null(TestCommandRenameVessel.DecideGhostOpen(true, true));
        }

        [Fact]
        public void IsGhostSeedOk_TheBareShipNameAndItsType()
        {
            const string prefix = "Ghost: ";
            Assert.True(TestCommandRenameVessel.IsGhostSeedOk("CN Relay A", VesselType.Relay,
                "CN Relay A", true, VesselType.Relay, prefix));
            Assert.False(TestCommandRenameVessel.IsGhostSeedOk("Ghost: CN Relay A", VesselType.Relay,
                "Ghost: CN Relay A", true, VesselType.Relay, prefix));
            Assert.False(TestCommandRenameVessel.IsGhostSeedOk("CN Relay a", VesselType.Relay,
                "CN Relay A", true, VesselType.Relay, prefix));
            Assert.False(TestCommandRenameVessel.IsGhostSeedOk("CN Relay A", VesselType.Probe,
                "CN Relay A", true, VesselType.Relay, prefix));
            // An unknown ship type checks the name alone.
            Assert.True(TestCommandRenameVessel.IsGhostSeedOk("CN Relay A", VesselType.Probe,
                "CN Relay A", false, VesselType.Relay, prefix));
            Assert.False(TestCommandRenameVessel.IsGhostSeedOk(null, VesselType.Relay,
                null, false, VesselType.Relay, prefix));
        }

        [Fact]
        public void DecideGhostPress_WaitsForTheDialogsStart_OnALaterFrame()
        {
            Assert.Equal(TestCommandRenameVessel.GhostPressStep.DialogLost,
                TestCommandRenameVessel.DecideGhostPress(false, true, 5, 0, 60));
            Assert.Equal(TestCommandRenameVessel.GhostPressStep.KeepWaiting,
                TestCommandRenameVessel.DecideGhostPress(true, false, 5, 1, 60));
            Assert.Equal(TestCommandRenameVessel.GhostPressStep.KeepWaiting,
                TestCommandRenameVessel.DecideGhostPress(true, true, 0, 1, 60));
            Assert.Equal(TestCommandRenameVessel.GhostPressStep.Press,
                TestCommandRenameVessel.DecideGhostPress(true, true, 1, 1, 60));
            // A started dialog presses even past the budget; a dialog that never started times out.
            Assert.Equal(TestCommandRenameVessel.GhostPressStep.Press,
                TestCommandRenameVessel.DecideGhostPress(true, true, 3, 61, 60));
            Assert.Equal(TestCommandRenameVessel.GhostPressStep.Timeout,
                TestCommandRenameVessel.DecideGhostPress(true, false, 3, 60, 60));
        }

        [Fact]
        public void DecideGhostResult_RecordedThenLockThenStockActions()
        {
            string ok = VesselNameGhostRename.OutcomeRecorded;
            Assert.Equal(TestCommandRenameVessel.GhostNotRecordedReason,
                TestCommandRenameVessel.DecideGhostResult(null, true, true));
            Assert.Equal(TestCommandRenameVessel.GhostNotRecordedReason,
                TestCommandRenameVessel.DecideGhostResult(VesselNameGhostRename.OutcomeWrongScene, false, false));
            Assert.Equal(TestCommandRenameVessel.GhostLockHeldReason,
                TestCommandRenameVessel.DecideGhostResult(ok, true, true));
            Assert.Equal(TestCommandRenameVessel.GhostStockActionsUnlockedReason,
                TestCommandRenameVessel.DecideGhostResult(ok, false, true));
            Assert.Null(TestCommandRenameVessel.DecideGhostResult(ok, false, false));
        }

        [Fact]
        public void FormatButtonState_LockedUnlockedOrNotApplicable()
        {
            Assert.Equal("locked", TestCommandRenameVessel.FormatButtonState(false));
            Assert.Equal("unlocked", TestCommandRenameVessel.FormatButtonState(true));
            Assert.Equal("n/a", TestCommandRenameVessel.FormatButtonState(null));
        }

        private static TestCommandRenameVessel.GhostRenameResult TsResult() => new TestCommandRenameVessel.GhostRenameResult
        {
            RecId = "cn-relay-a",
            Pid = 4242,
            Scene = "TRACKSTATION",
            SeedName = "CN Relay A",
            SeedType = VesselType.Relay,
            TypeButtonsShown = true,
            NewName = "VN16 TS Relay",
            RequestedType = VesselType.Probe,
            Outcome = VesselNameGhostRename.OutcomeRecorded,
            ProtoName = "Ghost: VN16 TS Relay",
            ProtoType = VesselType.Probe,
            LockHeld = false,
            Decision = new VesselNameDecision
            {
                Seq = 1, Name = "VN16 TS Relay", Source = VesselNameSource.ParsekRename,
                TypeRow = new VesselTypeRow { Type = VesselType.Probe },
            },
            FlyInteractable = false,
            RecoverInteractable = false,
            DeleteInteractable = false,
        };

        [Fact]
        public void BuildGhostOkPayload_KeysInWireOrder()
        {
            var payload = TestCommandRenameVessel.BuildGhostOkPayload(TsResult());
            Assert.Equal(new[]
            {
                "rec", "pid", "scene", "seedName", "seedType", "typeButtons", "new", "type", "outcome",
                "proto", "protoType", "lockHeld", "decision", "decisionName", "decisionType",
                "fly", "recover", "delete",
            }, payload.Select(kv => kv.Key).ToArray());
            Assert.Equal("4242", Value(payload, "pid"));
            Assert.Equal("Relay", Value(payload, "seedType"));
            Assert.Equal("shown", Value(payload, "typeButtons"));
            Assert.Equal("Probe", Value(payload, "type"));
            Assert.Equal("recorded", Value(payload, "outcome"));
            Assert.Equal("Ghost: VN16 TS Relay", Value(payload, "proto"));
            Assert.Equal("ParsekRename", Value(payload, "decision"));
            Assert.Equal("Probe", Value(payload, "decisionType"));
            Assert.Equal("locked", Value(payload, "fly"));
        }

        [Fact]
        public void BuildGhostOkPayload_InFlight_NoTypeNoDecision_ReadsNotApplicable()
        {
            var r = TsResult();
            r.Scene = "FLIGHT";
            r.RequestedType = null;
            r.Decision = null;
            r.FlyInteractable = r.RecoverInteractable = r.DeleteInteractable = null;
            var payload = TestCommandRenameVessel.BuildGhostOkPayload(r);
            Assert.Equal("n/a", Value(payload, "type"));
            Assert.Equal(TestCommandRenameVessel.NoDecisionToken, Value(payload, "decision"));
            Assert.Equal("", Value(payload, "decisionName"));
            Assert.Equal("n/a", Value(payload, "fly"));
            Assert.Equal("n/a", Value(payload, "recover"));
            Assert.Equal("n/a", Value(payload, "delete"));
        }

        [Fact]
        public void FormatGhostLines_AreGrepStable()
        {
            string opened = TestCommandRenameVessel.FormatGhostOpenedLine("cn-relay-a", 4242, "TRACKSTATION",
                "Ghost: CN Relay A", true, "CN Relay A", VesselType.Relay, true);
            Assert.Equal("renamevessel ghost dialog opened rec=cn-relay-a pid=4242 scene=TRACKSTATION "
                + "ghost='Ghost: CN Relay A' panelLive=true seedName='CN Relay A' seedType=Relay allowType=true", opened);
            string applied = TestCommandRenameVessel.FormatGhostResultLine(TestCommandRenameVessel.GhostAppliedHead, TsResult());
            Assert.Equal("renamevessel ghost applied rec=cn-relay-a pid=4242 scene=TRACKSTATION "
                + "seedName='CN Relay A' seedType=Relay typeButtons=shown new='VN16 TS Relay' type=Probe "
                + "outcome=recorded proto='Ghost: VN16 TS Relay' protoType=Probe lockHeld=false "
                + "decision=ParsekRename decisionName='VN16 TS Relay' decisionType=Probe "
                + "fly=locked recover=locked delete=locked", applied);
        }
    }
}
