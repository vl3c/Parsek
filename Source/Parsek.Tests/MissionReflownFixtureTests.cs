using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Recorded saves with a merged Re-Fly, read back the way a cold load reads them (trees,
    /// trajectories and supersede rows): the loop, the Missions tab, the Log and the digest tell
    /// the flight that counts.
    /// </summary>
    [Collection("Sequential")]
    public class MissionReflownFixtureTests : IDisposable
    {
        private const string OldTail = "2e31fb1e46d34f8b92aacb9cff38507d";
        private const string Fork = "rec_92498045bde0451ebb7a7a1038a0d06c";
        private readonly ITestOutputHelper output;

        public MissionReflownFixtureTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        internal static List<RecordingSupersedeRelation> Rows(string fixture)
        {
            string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
            return FixtureCorpus.ScenarioNodes(dir)
                .SelectMany(s => s.GetNodes("RECORDING_SUPERSEDES")).SelectMany(l => l.GetNodes("ENTRY"))
                .Select(RecordingSupersedeRelation.LoadFrom).ToList();
        }

        private static MissionCountingFlight Load(string fixture, out RecordingTree tree, out MissionStructure structure)
        {
            List<RecordingSupersedeRelation> rows = Rows(fixture);
            Assert.NotEmpty(rows);
            tree = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1)
                .First(t => rows.Any(r => t.Recordings.ContainsKey(r.OldRecordingId)));
            structure = MissionStructureBuilder.Build(tree);
            return MissionCountingFlight.Of(tree, structure, rows);
        }

        // A crewed Kerbal X was lost at 139.3, re-flown from 119.6 and brought to orbit.
        [Fact]
        public void SplitCrewed_SummaryLine_ReadsTheShipThatWasSaved()
        {
            MissionCountingFlight flight = Load("refly-split-crewed-merged", out RecordingTree tree, out MissionStructure structure);

            Assert.Equal("Destroyed", Facts(structure, MissionCompositionBuilder.Build(structure)).TerminalWord);
            MissionPresentation.MissionSummaryFacts facts = Facts(
                flight.Structure, flight.RowRoots(MissionCompositionBuilder.Build(structure)));
            output.WriteLine("terminal=" + facts.TerminalWord + " vessels=" + facts.VesselCount);
            Assert.Equal("Orbiting", facts.TerminalWord);
            Assert.Equal(TerminalState.Orbiting, tree.Recordings[Fork].TerminalStateValue);
            Assert.Equal(2, facts.VesselCount); // the ship and the probe it dropped
        }

        [Fact]
        public void SplitCrewed_Log_HasOneLaunchAndOneFlownAgainRow()
        {
            MissionCountingFlight flight = Load("refly-split-crewed-merged", out RecordingTree tree, out MissionStructure structure);

            List<StructureStep> steps = MissionStructureListBuilder.Build(tree, structure, counting: flight);
            foreach (StructureStep s in steps)
                output.WriteLine($"{s.UT:R} {s.Kind} | {s.Label} | {s.Location} | {s.VesselName} | {s.RecordingId}");

            Assert.Single(steps, s => s.Kind == StructureStepKind.Launch);
            StructureStep again = Assert.Single(steps, s => s.Kind == StructureStepKind.FlownAgain);
            Assert.Equal(Fork, again.RecordingId);
            Assert.DoesNotContain(steps, s => s.RecordingId == OldTail);
            Assert.Contains(steps, s => s.Kind == StructureStepKind.Terminal && s.RecordingId == Fork);
        }

        [Fact]
        public void SplitCrewed_VesselRow_SaysFlownAgainOnce()
        {
            MissionCountingFlight flight = Load("refly-split-crewed-merged", out RecordingTree tree, out MissionStructure structure);
            Dictionary<string, string> names = MissionVesselNaming.Build(tree, structure,
                MissionVesselNaming.LaunchIndex.Build(new[] { tree }), _ => null, out _, null, null);

            List<MissionVesselRow> rows = MissionVesselRowBuilder.BuildForMission(
                flight.RowRoots(MissionCompositionBuilder.Build(structure)), flight.Structure,
                MissionThroughLineBuilder.Build(flight.Structure), names, null);
            rows = AllRows(rows);
            var phrases = rows.Select(r => r.VesselName + ": " + MissionVesselRowBuilder.BuildEventPhrase(r, null)).ToList();
            foreach (string p in phrases) output.WriteLine(p);

            Assert.Equal(2, rows.Count);
            Assert.Single(phrases, p => p.Contains(MissionCountingFlight.FlownAgainText));
            Assert.DoesNotContain(phrases, p => p.Contains("#2"));
        }

        [Fact]
        public void SplitCrewed_Digest_HasNoSecondLaunchAndNoCrash()
        {
            MissionCountingFlight flight = Load("refly-split-crewed-merged", out RecordingTree tree, out _);

            List<MissionEventRow> rows = MissionEventDigest.Build(null, tree, null, null, null, flight);
            foreach (MissionEventRow r in rows) output.WriteLine($"{r.UT:R} {r.Verb} {r.SubjectName}");

            Assert.Single(rows, r => r.Verb == MissionEventDigest.VerbLaunched);
            Assert.Single(rows, r => r.Verb == MissionEventDigest.VerbFlownAgain);
            Assert.DoesNotContain(rows, r => r.UT == tree.Recordings[OldTail].EndUT);
        }

        // Every fixture with a merged Re-Fly: members, rows and Log read one set of recordings.
        [Theory]
        [InlineData("refly-split-crewed-merged")]
        [InlineData("refly-a-recorded")]
        [InlineData("refly-a-recorded-end-spawn")]
        [InlineData("refly-a-recorded-replay-scope")]
        [InlineData("refly-autopilot-recorded")]
        public void EveryReader_LeavesOutTheReplacedAttempt(string fixture)
        {
            MissionCountingFlight flight = Load(fixture, out RecordingTree tree, out MissionStructure structure);
            Assert.True(flight.AnyReplaced);
            Assert.NotEmpty(flight.Reflights);
            List<MissionCompositionNode> raw = MissionCompositionBuilder.Build(structure);

            var committed = tree.Recordings.Values.ToList();
            var mission = new Mission("m", tree.Id, "m") { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto };
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { tree }, committed, 30.0, supersedes: Rows(fixture));
            for (int i = 0; i < committed.Count; i++)
                if (flight.ReplacedIds.Contains(committed[i].RecordingId))
                    Assert.False(set.TryGetUnitForMember(i, out _));

            List<StructureStep> steps = MissionStructureListBuilder.Build(tree, structure, counting: flight);
            foreach (StructureStep s in steps)
                output.WriteLine($"{s.UT:R} {s.Kind} | {s.Label} | {s.VesselName} | {s.RecordingId}");
            Assert.DoesNotContain(steps, s => s.RecordingId != null && flight.ReplacedIds.Contains(s.RecordingId));
            Assert.Single(steps, s => s.Kind == StructureStepKind.Launch);
            Assert.Equal(flight.Reflights.Count, steps.Count(s => s.Kind == StructureStepKind.FlownAgain));

            List<MissionCompositionNode> shown = flight.RowRoots(raw);
            HashSet<string> rawKeys = Keys(raw), shownKeys = Keys(shown);
            Assert.Subset(rawKeys, shownKeys);
            Assert.DoesNotContain(shownKeys, k => flight.ReplacedIds.Contains(k));
            foreach (MissionReflight r in flight.Reflights)
                Assert.Contains(r.ForkHeadId, shownKeys);
        }

        internal static List<MissionVesselRow> AllRows(IEnumerable<MissionVesselRow> rows)
            => rows.SelectMany(r => new[] { r }.Concat(AllRows(r.Children))).ToList();

        private static HashSet<string> Keys(IEnumerable<MissionCompositionNode> nodes)
        {
            var keys = new HashSet<string>();
            foreach (MissionCompositionNode node in nodes)
            {
                if (node.IsSelectable && !node.IsAtom) keys.Add(node.HeadLegId);
                keys.UnionWith(Keys(node.Children));
            }
            return keys;
        }

        // This save replaced the whole ship, its ascent included, by an attempt that starts at its
        // separation: the launch and the stages stay told where they happened.
        [Fact]
        public void ReplacedFromTheLaunch_Log_KeepsTheLaunchTime()
        {
            MissionCountingFlight flight = Load("refly-autopilot-recorded", out RecordingTree tree, out MissionStructure structure);
            MissionReflight r = Assert.Single(flight.Reflights);
            Assert.Null(r.KeptBeforeId);

            List<StructureStep> steps = MissionStructureListBuilder.Build(tree, structure, counting: flight);

            Assert.Equal(StructureStepKind.Launch, steps[0].Kind);
            Assert.Equal(tree.Recordings[r.ReplacedLegId].StartUT, steps[0].UT);
            Assert.True(r.UT > steps[0].UT + 100.0);
            List<MissionEventRow> rows = MissionEventDigest.Build(null, tree, null, null, null, flight);
            Assert.Equal(MissionEventDigest.VerbLaunched, rows[0].Verb);
            Assert.Equal(steps[0].UT, rows[0].UT);
        }

        private static MissionPresentation.MissionSummaryFacts Facts(MissionStructure structure, List<MissionCompositionNode> roots)
            => MissionPresentation.ComputeSummaryFacts(structure, MissionThroughLineBuilder.Build(structure), roots, null);
    }
}
