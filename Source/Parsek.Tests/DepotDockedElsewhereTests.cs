using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // The preset behind lane CI-16 (DepotDockedElsewhereFixture): the shipped code gives, over the trees the lane
    // injects, the lines the lane reads, and the code before the fix did not.
    [Collection("Sequential")]
    public class DepotDockedElsewhereTests : IDisposable
    {
        private const string Spec = "CI-16-depot-docked-by-another-mission.toml";

        public DepotDockedElsewhereTests() => Reset();

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
        }

        private static Recording Commit()
        {
            void Add(RecordingBuilder[] legs, BranchPoint[] branches)
            {
                RecordingTree tree = ScenarioWriter.MaterializeTree(legs, null, branches);
                foreach (RecordingBuilder leg in legs)
                {
                    Recording rec = tree.Recordings[leg.GetRecordingId()];
                    TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(leg.BuildTrajectoryNode(), rec);
                    RecordingStore.AddCommittedInternal(rec);
                }
                RecordingStore.AddCommittedTreeForTesting(tree);
            }
            Add(new[] { DepotDockedElsewhereFixture.Depot() }, null);
            Add(DepotDockedElsewhereFixture.DockingMission(), new[] { DepotDockedElsewhereFixture.Docking() });
            return RecordingStore.CommittedRecordings.Single(r => r.RecordingId == DepotDockedElsewhereFixture.DepotId);
        }

        [Fact]
        public void TheDepotWaitsForTheDocking_AndOnlyTheGhostChainKnowsOfIt()
        {
            Recording depot = Commit();
            Assert.Equal(DepotDockedElsewhereFixture.DepotEndUT, depot.EndUT, 6);
            Assert.False(GhostPlaybackLogic.LaterFlightOwnsTheEnd(depot));
            GhostChain chain = GhostChainWalker.LiveChainHoldingTheEndOf(depot);
            Assert.Equal(DepotDockedElsewhereFixture.JoinedId, chain.TipRecordingId);

            Assert.False(GhostMapPresence.TryDecideVesselGonePastEnd(depot, 590, out _, out _));
            Assert.True(GhostMapPresence.TryDecideVesselGonePastEnd(depot, 600, out string reason, out _));
            Assert.Equal("chain-continued", reason);
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(
                depot, false, false, 590, RecordingStore.CommittedRecordings, out double takeoverUT, out string carrier));
            Assert.Equal(600.0, takeoverUT);
            Assert.Equal(DepotDockedElsewhereFixture.JoinedId, carrier);
        }

        [Fact]
        public void TheLanesPatterns_TellTheFixedRunFromTheOldOne()
        {
            Recording depot = Commit();
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            GhostMapPresence.LogFlightContinuationMapRetention(depot, 0, 482, 600, DepotDockedElsewhereFixture.JoinedId);
            string kept = Assert.Single(lines);
            string Gone(string reason) => GhostMapPresence.BuildGhostMapDecisionLine(new GhostMapPresence.GhostMapDecisionFields
            {
                Action = "destroy", RecordingId = depot.RecordingId, VesselName = depot.VesselName, Reason = reason,
                WorldPos = new Vector3d(1, 2, 3), GhostPid = 7, UT = 600,
            });
            string Mark(string label) => TestCommands.TestCommandMissionMark.FormatMarkMessage(label, 590.02);
            const string made = "[GhostMap] Created ghost vessel 'Ghost: DDE Depot' ghostPid=7", tug = "[GhostMap] Created ghost vessel 'Ghost: DDE Tug' ghostPid=8";
            string Run(string tsKept, string tsGone, string mapKept, string mapGone, string again) => string.Join("\n",
                made, tsKept, tug, Mark("ci16-ts-waits"), tsGone, again, Mark("ci16-ts-docked"),
                made, mapKept, tug, Mark("ci16-map-waits"), mapGone, Mark("ci16-map-docked"));

            List<string> required = DepartureTurnLaneSyncTests.Patterns(DepartureTurnLaneSyncTests.ReadSpec(Spec), "required");
            bool Green(string log) => required.All(p => Regex.IsMatch(log, p));
            string left = Gone("continuation-taken-over");
            Assert.True(Green(Run("", Gone("chain-continued"), kept, left, "")));
            Assert.False(Green(Run("", "", kept, left, "")));                                    // stays for good in the Tracking Station
            Assert.False(Green(Run(Gone("chain-continued"), "", kept, left, "")));               // goes before the docking
            Assert.False(Green(Run("", Gone("chain-continued"), kept, left, made)));             // comes back
            Assert.False(Green(Run("", Gone("chain-continued"), "", left, "")));                 // kept for a real ship in flight
            Assert.False(Green(Run("", Gone("chain-continued"), kept, "", "")));                 // stays on the flight map
        }
    }
}
