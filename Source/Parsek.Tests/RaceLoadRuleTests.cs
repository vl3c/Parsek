using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Which saves a running multiplayer game loads (multiplayer R1-29, design 7.16): the rule over the
    /// nodes the real save code writes, and the answer the two stock load paths get. That the patches stand
    /// on stock's own methods is proved in game (RaceSaveLoadInGameTests).
    /// </summary>
    [Collection("Sequential")]
    public class RaceLoadRuleTests : IDisposable
    {
        private const int Flight = (int)GameScenes.FLIGHT;
        private const int SpaceCenter = (int)GameScenes.SPACECENTER;

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();

        public RaceLoadRuleTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => messages.Add(text);
            RaceGate.Apply(new RaceGateDecision(RaceLaunchRulesTests.Link(false), false, RaceGate.ReasonRace), out _);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            RecordingStore.ResetForTesting();
            InertRecordingTrees.ResetForTesting();
            RaceGate.Clear(out _);
            ParsekLog.ResetTestOverrides();
        }

        internal static RecordingTree Tree(string id, double end, MergeState state = MergeState.Immutable)
        {
            var tree = new RecordingTree { Id = "tree-" + id, TreeName = id, RootRecordingId = id };
            tree.Recordings[id] = new Recording
            {
                RecordingId = id, TreeId = tree.Id, VesselName = "Ship " + id,
                ExplicitStartUT = 1.0, ExplicitEndUT = end, MergeState = state,
            };
            return tree;
        }

        /// <summary>The root of a save file, with Parsek's missions as its own code writes them.</summary>
        internal static ConfigNode File(int scene, IEnumerable<RecordingTree> merged, RecordingTree inTheAir = null,
            string marker = "isActive", RaceLink link = null)
        {
            var root = new ConfigNode();
            ConfigNode game = root.AddNode("GAME");
            game.AddValue("scene", scene.ToString(CultureInfo.InvariantCulture));
            ConfigNode mark = game.AddNode(RaceLinkCodecTests.BuildLinkNode());
            if (link != null)
            {
                mark.SetValue(RaceLinkCodec.KeyRaceId, link.RaceId);
                mark.SetValue(RaceLinkCodec.KeyPlayerId, link.PlayerId);
            }
            ConfigNode parsek = game.AddNode("SCENARIO");
            parsek.AddValue("name", ScenarioNodeLookup.ParsekScenarioName);
            foreach (RecordingTree tree in merged)
                tree.Save(parsek.AddNode("RECORDING_TREE"));
            if (inTheAir != null)
            {
                ConfigNode node = parsek.AddNode("RECORDING_TREE");
                inTheAir.Save(node);
                node.AddValue(marker, "True");
            }
            return root;
        }

        private static void Merge(params RecordingTree[] trees)
        {
            foreach (RecordingTree tree in trees)
                RecordingStore.CommittedTrees.Add(tree);
        }

        private static string Reason(ConfigNode file) => RaceSaveLoadGuard.Reason(file, out _);

        [Fact]
        public void QuicksaveOfTheFlightInTheAir_Loads()
        {
            Merge(Tree("a", 100.123456789), Tree("b", 200.0));
            ConfigNode file = File(Flight, new[] { Tree("a", 100.123456789), Tree("b", 200.0) }, Tree("c", 300.0));

            Assert.Null(Reason(file));
            Assert.True(RaceSaveLoadGuard.Allow(file, "flight"));
            Assert.Empty(messages);
            // Stock hands over the GAME node or the root that holds it.
            Assert.Null(Reason(file.GetNode("GAME")));
        }

        [Fact]
        public void FirstFlightOfTheGame_Loads()
        {
            Assert.Null(Reason(File(Flight, new RecordingTree[0], Tree("a", 50.0))));
            Assert.Null(Reason(File(Flight, new RecordingTree[0])));
        }

        [Theory]
        [InlineData("isActive")]
        [InlineData("isPending")]
        public void QuicksaveOfAFlightMergedSince_IsRefused(string marker)
        {
            Merge(Tree("a", 100.0), Tree("c", 350.0));
            ConfigNode file = File(Flight, new[] { Tree("a", 100.0) }, Tree("c", 300.0), marker);

            Assert.False(RaceSaveLoadGuard.Allow(file, "flight"));

            Assert.Equal(new[] { "Not loaded: that save is from before the flight of Ship c was merged, and other "
                + "players may have seen it. To fly earlier, use Rewind." }, messages);
            Assert.Single(logLines, l => l.Contains("[WARN][Race]")
                && l.Contains("save refused from=flight reason=lacks-flight:c flight=Ship c"));
        }

        [Fact]
        public void SaveFromBeforeAMergedFlight_IsRefused()
        {
            Merge(Tree("a", 100.0), Tree("b", 200.0));
            Assert.Equal("lacks-flight:b", Reason(File(Flight, new[] { Tree("a", 100.0) }, Tree("c", 300.0))));
        }

        [Fact]
        public void MergedFlightThatWentOnSince_IsRefused_ButNotForTheLastDigit()
        {
            Merge(Tree("a", 105.0));
            Assert.Equal("lacks-flight:a", Reason(File(Flight, new[] { Tree("a", 100.0) })));
            Assert.Null(Reason(File(Flight, new[] { Tree("a", 105.0 - 1e-9) })));
            Assert.Null(Reason(File(Flight, new[] { Tree("a", 140.0) })));
        }

        [Fact]
        public void FlightWithoutAnEnd_IsComparedByIdAlone()
        {
            Merge(Tree("a", double.NaN), Tree("b", 200.0));
            Assert.Null(Reason(File(Flight, new[] { Tree("a", 100.0), Tree("b", double.NaN) })));
            Assert.Equal("lacks-flight:a", Reason(File(Flight, new[] { Tree("b", 200.0) })));
        }

        [Fact]
        public void ContinuedMission_InTheSaveBothAsMergedAndInTheAir_Loads()
        {
            Merge(Tree("a", 100.0));
            Assert.Null(Reason(File(Flight, new[] { Tree("a", 100.0) }, Tree("a", 160.0))));
        }

        [Fact]
        public void SaveWithMoreThanTheRunningGame_Loads()
        {
            // KSP ended early after a merge in the air: the game came back without that flight.
            Merge(Tree("a", 100.0));
            Assert.Null(Reason(File(Flight, new[] { Tree("a", 100.0), Tree("b", 200.0) })));
        }

        [Fact]
        public void OpenReFlyAttempt_IsNotAMergedFlight()
        {
            Merge(Tree("a", 100.0), Tree("attempt", 170.0, MergeState.NotCommitted));
            Assert.Null(Reason(File(Flight, new[] { Tree("a", 100.0) })));

            RecordingStore.ResetForTesting();
            Merge(Tree("attempt", 170.0));
            Assert.Equal("lacks-flight:attempt",
                Reason(File(Flight, new[] { Tree("attempt", 170.0, MergeState.NotCommitted) })));
        }

        [Fact]
        public void SpaceCenterSave_IsRefused_WithEveryFlightInIt()
        {
            Merge(Tree("a", 100.0));
            Assert.False(RaceSaveLoadGuard.Allow(File(SpaceCenter, new[] { Tree("a", 100.0) }), "space-center"));
            Assert.Equal(new[] { "Not loaded: a multiplayer game loads only a save made during a flight that is not merged yet." },
                messages);
            Assert.Single(logLines, l => l.Contains("save refused from=space-center reason=not-in-flight"));
        }

        [Theory]
        [InlineData(RaceLinkCodec.KeyRaceId, "race_ffffffffffffffffffffffffffffffff")]
        [InlineData(RaceLinkCodec.KeyPlayerId, "p_ffffffffffffffffffffffffffffffff")]
        [InlineData(RaceLinkCodec.KeyRaceLinkFormat, "999")]
        public void SaveOfAnotherGameOrPlayer_IsRefused(string key, string value)
        {
            ConfigNode file = File(Flight, new RecordingTree[0]);
            file.GetNode("GAME").GetNode("SCENARIO").SetValue(key, value);
            Assert.Equal(RaceLoadRule.ReasonOtherGame, Reason(file));
        }

        [Fact]
        public void SaveWithoutAMark_IsRefused()
        {
            Assert.False(RaceSaveLoadGuard.Allow(new ConfigNode("GAME"), "flight"));
            Assert.Equal(new[] { "Not loaded: that save is not of this multiplayer game." }, messages);
        }

        [Fact]
        public void MissionThisBuildDoesNotRead_CountsAsMerged()
        {
            var node = new ConfigNode("RECORDING_TREE");
            Tree("old", 100.0).Save(node);
            InertRecordingTrees.SetAside(node, "tree-format-newer");
            Assert.Equal("lacks-flight:old", Reason(File(Flight, new RecordingTree[0])));
            Assert.Null(Reason(File(Flight, new[] { Tree("old", 100.0) })));
        }

        [Fact]
        public void FlightHeldBecauseItsFileDoesNotRead_IsNotMerged()
        {
            Assert.Equal(InertRecordingTrees.HeldFlightKey, RaceLoadRule.KeyHeldFlight);
            var node = new ConfigNode("RECORDING_TREE");
            Tree("held", 100.0).Save(node);
            InertRecordingTrees.HoldFlight(node, InertRecordingTrees.HeldActiveKind, "test");
            Assert.Null(Reason(File(Flight, new RecordingTree[0])));
        }

        [Fact]
        public void WhileParsekIsOff_ASpaceCenterSaveLoads_AndTheMarkStillCounts()
        {
            RaceGate.Apply(new RaceGateDecision(RaceLaunchRulesTests.Link(false), true, RaceGate.ReasonInert), out _);
            Assert.Null(Reason(File(SpaceCenter, new RecordingTree[0])));
            Assert.Equal(RaceLoadRule.ReasonOtherGame, Reason(new ConfigNode("GAME")));
        }

        [Fact]
        public void MergeStateName_IsTheOneTheSaveHolds()
        {
            var node = new ConfigNode("RECORDING_TREE");
            Tree("a", 1.0, MergeState.NotCommitted).Save(node);
            var parsek = new ConfigNode();
            parsek.AddNode(node);
            Assert.Empty(RaceLoadRule.MergedFlights(parsek));
            Assert.Empty(RaceLoadRule.MergedFlights(null));
        }
    }
}
