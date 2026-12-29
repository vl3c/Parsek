using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo RECORDINGS-WINDOW-SLOW-REFLY: the Unfinished Flights member list and the timeline build
    /// share one <see cref="EffectiveState.RewindSlotClaims"/> per pass, and the Recordings window hands one member
    /// list to every folder. Every answer inside a pass equals the answer to a single question, over
    /// every harness fixture save that holds a rewind point and over a career of a real one's shape.
    /// </summary>
    [Collection("Sequential")]
    public class UnfinishedFlightsSlotClaimsTests : IDisposable
    {
        public UnfinishedFlightsSlotClaimsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            Reset();
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        public static IEnumerable<object[]> FixturesWithRewindPoints()
        {
            foreach (string fixture in FixtureCorpus.FixturesWithTrees())
            {
                ConfigNode node = FixtureCorpus.HarnessScenarioNode(fixture);
                if (node != null && node.GetNodes("REWIND_POINTS").Any(l => l.GetNodes("POINT").Length > 0))
                    yield return new object[] { fixture };
            }
        }

        [Theory]
        [MemberData(nameof(FixturesWithRewindPoints))]
        public void FixtureSave_PassAnswersEqualSingleAnswers(string fixture)
        {
            ConfigNode node = FixtureCorpus.HarnessScenarioNode(fixture);
            foreach (ConfigNode treeNode in node.GetNodes("RECORDING_TREE"))
            {
                RecordingTree tree = RecordingTree.Load(treeNode);
                foreach (Recording rec in tree.Recordings.Values) RecordingStore.AddCommittedInternal(rec);
                RecordingStore.AddCommittedTreeForTesting(tree);
            }
            RealCareerShape.InstallScenario(
                node.GetNodes("RECORDING_SUPERSEDES").SelectMany(l => l.GetNodes("ENTRY"))
                    .Select(RecordingSupersedeRelation.LoadFrom).ToList(),
                node.GetNodes("REWIND_POINTS").SelectMany(l => l.GetNodes("POINT"))
                    .Select(RewindPoint.LoadFrom).ToList());

            Assert.True(AssertPassEqualsSingle() > 0, "no recording of " + fixture + " belongs to a slot");
        }

        [Fact]
        public void RealCareerShape_PassAnswersEqualSingleAnswers()
        {
            RealCareerShape.Install(5);
            Assert.Equal(550, RecordingStore.CommittedRecordings.Count);
            Assert.True(AssertPassEqualsSingle() > 0);
        }

        // catches: a pass that reuses the storage of the last one reading an answer from before a change.
        [Fact]
        public void Forget_DropsEveryAnswer()
        {
            Crashed("open", "tree_a").ChainId = "chain";
            RealCareerShape.InstallScenario(new List<RecordingSupersedeRelation>(),
                new List<RewindPoint> { PointFor("tree_a", "open") });
            var kept = new EffectiveState.RewindSlotClaims();
            List<bool> Answers(EffectiveState.RewindSlotClaims claims) => RecordingStore.CommittedRecordings
                .SelectMany(r => new[]
                {
                    EffectiveState.IsUnfinishedFlight(r, claims),
                    EffectiveState.IsChainMemberOfUnfinishedFlight(r, claims),
                }).ToList();

            List<bool> before = Answers(kept);
            Assert.Contains(true, before);
            // Its rewind point goes, so nothing is unfinished any more.
            ParsekScenario.Instance.RewindPoints.Clear();
            kept.Forget();
            List<bool> after = Answers(kept);
            Assert.Equal(Answers(new EffectiveState.RewindSlotClaims()), after);
            Assert.DoesNotContain(true, after);
        }

        /// <summary>Compares every recording x rewind point answer and every folder's list;
        /// returns how many slot answers named a slot.</summary>
        private static int AssertPassEqualsSingle()
        {
            ParsekScenario scenario = ParsekScenario.Instance;
            var claims = new EffectiveState.RewindSlotClaims();
            int claimed = 0;
            foreach (RewindPoint rp in scenario.RewindPoints)
                foreach (Recording rec in RecordingStore.CommittedRecordings)
                {
                    int single = EffectiveState.ResolveRewindPointSlotIndexForRecording(
                        rp, rec, scenario.RecordingSupersedes, out int singleSecond);
                    int pass = EffectiveState.ResolveRewindPointSlotIndexForRecording(
                        rp, rec, scenario.RecordingSupersedes, out int passSecond, claims);
                    Assert.Equal(single, pass);
                    Assert.Equal(singleSecond, passSecond);
                    if (single >= 0) claimed++;
                }

            List<Recording> expected = EffectiveState.ComputeERS()
                .Where(r => EffectiveState.IsListedUnfinishedFlight(r)).ToList();
            IReadOnlyList<Recording> members = UnfinishedFlightsGroup.ComputeMembers();
            Assert.Equal(expected, members);

            // What a row of the Recordings tab asks, from the pass and on its own.
            foreach (Recording rec in RecordingStore.CommittedRecordings)
            {
                Assert.Equal(EffectiveState.IsUnfinishedFlight(rec), EffectiveState.IsUnfinishedFlight(rec, claims));
                Assert.Equal(EffectiveState.IsListedUnfinishedFlight(rec),
                    EffectiveState.IsListedUnfinishedFlight(rec, claims));
                Assert.Equal(EffectiveState.IsChainMemberOfUnfinishedFlight(rec),
                    EffectiveState.IsChainMemberOfUnfinishedFlight(rec, claims));
                Assert.Equal(RecordingsTableUI.ResolveReFlyColumnAction(rec),
                    RecordingsTableUI.ResolveReFlyColumnAction(rec, claims));
                foreach (double now in new[] { rec.StartUT - 1.0, rec.EndUT + 1.0 })
                    Assert.Equal(RecordingsTableUI.ShouldShowLegacyRewindButton(rec, now),
                        RecordingsTableUI.ShouldShowLegacyRewindButton(rec, now, claims));
            }

            foreach (RecordingTree tree in RecordingStore.CommittedTrees)
            {
                IReadOnlyList<Recording> folder = RecordingsTableUI.CollectUnfinishedFlightsForTreeGroup(
                    tree.AutoGeneratedRootGroupName, members);
                if (expected.Count == 0 || string.IsNullOrEmpty(tree.AutoGeneratedRootGroupName))
                    Assert.Null(folder);
                else
                    Assert.Equal(expected.Where(r => r.TreeId == tree.Id), folder);
            }
            return claimed;
        }

        private static Recording Crashed(string id, string treeId)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, TreeId = treeId,
                MergeState = MergeState.CommittedProvisional,
                TerminalStateValue = TerminalState.Destroyed, ParentBranchPointId = "bp_" + treeId,
            };
            RecordingTree tree = RecordingStore.FindCommittedTreeById(treeId);
            if (tree == null)
            {
                tree = new RecordingTree { Id = treeId, AutoGeneratedRootGroupName = "folder " + treeId };
                RecordingStore.AddCommittedTreeForTesting(tree);
            }
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedInternal(rec);
            return rec;
        }

        private static RewindPoint PointFor(string treeId, params string[] slotIds)
        {
            var slots = new List<ChildSlot>();
            for (int i = 0; i < slotIds.Length; i++)
                slots.Add(new ChildSlot { SlotIndex = i, OriginChildRecordingId = slotIds[i], Controllable = true });
            return new RewindPoint
            {
                RewindPointId = "rp_" + treeId, BranchPointId = "bp_" + treeId,
                FocusSlotIndex = -1, ChildSlots = slots,
            };
        }

        // Each folder shows its own tree's crashed flights out of the one list, and no other's.
        [Fact]
        public void OneMemberList_SplitsByFolder()
        {
            Recording a1 = Crashed("a1", "tree_a"), a2 = Crashed("a2", "tree_a"), b1 = Crashed("b1", "tree_b");
            RealCareerShape.InstallScenario(new List<RecordingSupersedeRelation>(),
                new List<RewindPoint> { PointFor("tree_a", "a1", "a2"), PointFor("tree_b", "b1") });

            IReadOnlyList<Recording> members = UnfinishedFlightsGroup.ComputeMembers();
            Assert.Equal(new[] { a1, a2, b1 }, members);
            Assert.Equal(new[] { a1, a2 },
                RecordingsTableUI.CollectUnfinishedFlightsForTreeGroup("folder tree_a", members));
            Assert.Equal(new[] { b1 },
                RecordingsTableUI.CollectUnfinishedFlightsForTreeGroup("folder tree_b", members));
            Assert.Null(RecordingsTableUI.CollectUnfinishedFlightsForTreeGroup("Unrelated", members));
        }

        // Todo REWATCH-LOG-SCAN-2026-12-12 c: with the Recordings window open the list is computed
        // on every draw. An unchanged verdict is written once, a changed one again.
        [Fact]
        public void ARepeatedPassWithNothingChanged_WritesOnlyTheSummary()
        {
            Recording open = Crashed("open", "tree_a");
            Recording noSlot = Crashed("no_slot", "tree_a");
            Recording noPoint = Crashed("no_point", "tree_b");
            Recording sealedTip = Crashed("sealed", "tree_c");
            sealedTip.MergeState = MergeState.Immutable;
            RealCareerShape.InstallScenario(new List<RecordingSupersedeRelation>(),
                new List<RewindPoint> { PointFor("tree_a", "open"), PointFor("tree_c", "sealed") });

            var lines = new List<string>();
            double clock = 1000.0;
            ParsekLog.ClockOverrideForTesting = () => clock;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => lines.Add(line);

            Assert.Equal(new[] { open }, UnfinishedFlightsGroup.ComputeMembers());
            foreach (string id in new[] { "open", "no_slot", "no_point", "sealed" })
                Assert.Contains(lines, l => l.Contains("[UnfinishedFlights]") && l.Contains(" rec=" + id + " reason="));
            Assert.Contains(lines, l => l.Contains("rec=sealed reason=sealedTipClosed"));

            lines.Clear();
            for (int draw = 0; draw < 10; draw++)
            {
                clock += 6.0;
                UnfinishedFlightsGroup.ComputeMembers();
            }
            Assert.DoesNotContain(lines, l => l.Contains(" rec="));
            Assert.Equal(10, lines.Count(l => l.Contains("recompute: 1 entries")));

            lines.Clear();
            open.TerminalStateValue = TerminalState.Landed;
            clock += 6.0;
            Assert.Empty(UnfinishedFlightsGroup.ComputeMembers());
            Assert.Single(lines, l => l.Contains(" rec="));
            Assert.Contains(lines, l => l.Contains("IsUnfinishedFlight=false rec=open reason=stableTerminal"));
        }

        // Todo RECORDINGS-TAB-SLOW-FIRST-FRAME: opening the tab meets every recording at once. The
        // first few with no rewind point get their line, the rest one count, and a recording that
        // was only counted still gets its own line when its answer changes.
        [Fact]
        public void FirstPassOverACareer_WritesFewLines()
        {
            RealCareerShape.Install(5);
            var lines = new List<string>();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => lines.Add(line);

            UnfinishedFlightsGroup.ComputeMembers();
            int perRecording = lines.Count(l => l.Contains("reason=noMatchingRP") || l.Contains("reason=noParentBp"));
            Assert.Equal(EffectiveState.RewindSlotClaims.FirstSeenLinesPerPass, perRecording);
            string summary = Assert.Single(lines, l => l.Contains(" more recordings with no rewind point"));
            int counted = int.Parse(System.Text.RegularExpressions.Regex.Match(summary, "for ([0-9]+) more").Groups[1].Value);
            Assert.InRange(counted, 400, 550);

            lines.Clear();
            UnfinishedFlightsGroup.ComputeMembers();
            Assert.DoesNotContain(lines, l => l.Contains(" rec=") || l.Contains(" more recordings"));

            Recording last = RecordingStore.CommittedRecordings.Last(r =>
                EffectiveState.IsVisible(r, ParsekScenario.Instance.RecordingSupersedes)
                && !string.IsNullOrEmpty(r.ParentBranchPointId)
                && !UnfinishedFlightClassifier.TryResolveRewindPointForRecording(r, out _, out _));
            last.ParentBranchPointId = null;
            last.ChildBranchPointId = null;
            lines.Clear();
            UnfinishedFlightsGroup.ComputeMembers();
            Assert.Contains(lines, l => l.Contains(" rec=" + last.RecordingId + " reason=noParentBp"));
        }

        // The rows of one pass read one answer per recording; the next pass asks again.
        [Fact]
        public void APass_WorksOutEachRecordingOnce()
        {
            Recording flight = Crashed("flight", "tree_a");
            flight.ChainId = "chain";
            RealCareerShape.InstallScenario(new List<RecordingSupersedeRelation>(),
                new List<RewindPoint> { PointFor("tree_a", "flight") });

            var pass = new EffectiveState.RewindSlotClaims();
            Assert.Equal(new[] { flight }, UnfinishedFlightsGroup.ComputeMembers(pass));
            flight.MergeState = MergeState.Immutable;
            Assert.True(EffectiveState.IsUnfinishedFlight(flight, pass));
            Assert.True(EffectiveState.IsChainMemberOfUnfinishedFlight(flight, pass));

            var next = new EffectiveState.RewindSlotClaims();
            Assert.False(EffectiveState.IsUnfinishedFlight(flight, next));
            Assert.False(EffectiveState.IsChainMemberOfUnfinishedFlight(flight, next));
        }

        // Nothing outlives a pass: a supersede row and a merge state that change between two
        // draws are in the next draw's list, with no version bump at all.
        [Fact]
        public void NextPass_SeesEveryChange()
        {
            Recording first = Crashed("first", "tree_a");
            Recording retry = Crashed("retry", "tree_a");
            retry.ParentBranchPointId = null;
            RewindPoint rp = PointFor("tree_a", "first");
            ParsekScenario scenario = RealCareerShape.InstallScenario(
                new List<RecordingSupersedeRelation>(), new List<RewindPoint> { rp });

            var before = new EffectiveState.RewindSlotClaims();
            Assert.Equal(-1, EffectiveState.ResolveRewindPointSlotIndexForRecording(
                rp, retry, scenario.RecordingSupersedes, before));
            Assert.Equal(new[] { first }, UnfinishedFlightsGroup.ComputeMembers());

            scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
            {
                RelationId = "rsr_1", OldRecordingId = "first", NewRecordingId = "retry",
            });
            Assert.Equal(0, EffectiveState.ResolveRewindPointSlotIndexForRecording(
                rp, retry, scenario.RecordingSupersedes, new EffectiveState.RewindSlotClaims()));

            scenario.RecordingSupersedes.Clear();
            first.MergeState = MergeState.Immutable;
            Assert.Empty(UnfinishedFlightsGroup.ComputeMembers());
            first.MergeState = MergeState.CommittedProvisional;
            Assert.Equal(new[] { first }, UnfinishedFlightsGroup.ComputeMembers());
        }

        // The cost, counted instead of timed: a pass walks the supersede list a fixed number of
        // times per slot, not once per recording and slot.
        [Fact]
        public void Pass_WalksEachSlotOnce()
        {
            RealCareerShape.Install(1);
            RewindPoint rp = ParsekScenario.Instance.RewindPoints.Single();
            var supersedes = new CountingRows();
            foreach (RecordingSupersedeRelation row in
                     RealCareerShape.SupersedeRows(RecordingStore.CommittedRecordings, 2))
                supersedes.Rows.Add(row);

            var claims = new EffectiveState.RewindSlotClaims();
            Resolve(rp, RecordingStore.CommittedRecordings[0], supersedes, claims);
            int firstRecording = supersedes.Reads;
            Assert.True(firstRecording > 0);
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                Resolve(rp, rec, supersedes, claims);
            Assert.Equal(firstRecording, supersedes.Reads);
        }

        private static void Resolve(RewindPoint rp, Recording rec,
            IReadOnlyList<RecordingSupersedeRelation> supersedes, EffectiveState.RewindSlotClaims claims)
            => EffectiveState.ResolveRewindPointSlotIndexForRecording(rp, rec, supersedes, claims);

        private sealed class CountingRows : IReadOnlyList<RecordingSupersedeRelation>
        {
            internal readonly List<RecordingSupersedeRelation> Rows = new List<RecordingSupersedeRelation>();
            internal int Reads;

            public RecordingSupersedeRelation this[int index] { get { Reads++; return Rows[index]; } }
            public int Count => Rows.Count;
            public IEnumerator<RecordingSupersedeRelation> GetEnumerator() { Reads++; return Rows.GetEnumerator(); }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
