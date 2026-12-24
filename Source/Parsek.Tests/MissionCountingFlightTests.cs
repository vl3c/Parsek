using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The one filter step for a mission with merged Re-Flies (<see cref="MissionCountingFlight"/>),
    /// over synthetic trees of the shapes a merge leaves: the replaced attempt stays in the tree,
    /// the new one names the same parent branch point without being in its child list, and a
    /// supersede row links the two.
    /// </summary>
    [Collection("Sequential")]
    public class MissionCountingFlightTests : IDisposable
    {
        public MissionCountingFlightTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Leg(string id, double start, double end, TerminalState? terminal = null,
            string parentBp = null, string childBp = null, string eva = null, bool debris = false)
            => new Recording
            {
                RecordingId = id, TreeId = "t", VesselName = id, EvaCrewName = eva, IsDebris = debris,
                ExplicitStartUT = start, ExplicitEndUT = end,
                TerminalStateValue = terminal, ParentBranchPointId = parentBp, ChildBranchPointId = childBp,
            };

        private static BranchPoint Split(string id, double ut, string parent, params string[] children)
            => new BranchPoint
            {
                Id = id, Type = BranchPointType.JointBreak, UT = ut,
                ParentRecordingIds = new List<string> { parent },
                ChildRecordingIds = new List<string>(children),
            };

        private static RecordingTree Tree(List<Recording> recordings, params BranchPoint[] splits)
        {
            var tree = new RecordingTree { Id = "t", RootRecordingId = recordings[0].RecordingId };
            foreach (Recording r in recordings) tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.AddRange(splits);
            return tree;
        }

        private static RecordingSupersedeRelation Row(string from, string to)
            => new RecordingSupersedeRelation
            {
                RelationId = "rsr_" + from, OldRecordingId = from, NewRecordingId = to, UT = 200.0,
            };

        // The probe left the ship at 200, was lost at 1450 and re-flown to orbit by 1070.
        private static RecordingTree ReflownProbe(out List<Recording> committed)
        {
            committed = new List<Recording>
            {
                Leg("ship", 100.0, 200.0, childBp: "bp"),
                Leg("main", 200.0, 500.0, TerminalState.Orbiting, "bp"),
                Leg("probe-old", 200.0, 1450.0, TerminalState.Destroyed, "bp"),
                Leg("probe-new", 200.0, 1070.0, TerminalState.Orbiting, "bp"),
            };
            return Tree(committed, Split("bp", 200.0, "ship", "main", "probe-old"));
        }

        // The ship was split at the rewind instant: the head is kept, its tail replaced. In the
        // replaced tail a lander left the ship and a stage dropped off.
        private static RecordingTree ReflownTail(out List<Recording> committed)
        {
            Recording head = Leg("head", 100.0, 200.0);
            head.ChainId = "c"; head.ChainIndex = 0;
            Recording tip = Leg("tip", 200.0, 300.0, TerminalState.Destroyed, childBp: "late");
            tip.ChainId = "c"; tip.ChainIndex = 1;
            committed = new List<Recording>
            {
                head, tip,
                Leg("tip-end", 300.0, 900.0, TerminalState.Destroyed, "late"),
                Leg("lander", 300.0, 400.0, TerminalState.Landed, "late"),
                Leg("stage", 300.0, 320.0, TerminalState.Destroyed, "late", debris: true),
                Leg("fork", 200.0, 600.0, TerminalState.Orbiting),
            };
            return Tree(committed, Split("late", 300.0, "tip", "tip-end", "lander", "stage"));
        }

        private static readonly List<RecordingSupersedeRelation> TailRows =
            new List<RecordingSupersedeRelation> { Row("tip", "fork"), Row("tip-end", "fork"), Row("stage", "fork") };

        private static Mission Looping(params string[] excluded)
        {
            var mission = new Mission("m", "t", "Reflown") { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto };
            foreach (string key in excluded) mission.ExcludedIntervalKeys.Add(key);
            return mission;
        }

        private static GhostPlaybackLogic.LoopUnitSet BuildLoop(RecordingTree tree, List<Recording> committed,
            List<RecordingSupersedeRelation> rows, params string[] excluded)
            => MissionLoopUnitBuilder.Build(new List<Mission> { Looping(excluded) }, new[] { tree }, committed, 30.0,
                supersedes: rows);

        private static string Signature(RecordingTree tree, List<Recording> committed,
            List<RecordingSupersedeRelation> rows, int version)
            => MissionLoopUnitBuilder.BuildSignature(new List<Mission> { Looping() }, new[] { tree }, committed, 30.0,
                supersedes: rows, supersedeVersion: version);

        private static MissionCountingFlight Counting(RecordingTree tree, List<RecordingSupersedeRelation> rows)
            => MissionCountingFlight.Of(tree, MissionStructureBuilder.Build(tree), rows);

        private static List<MissionCompositionNode> Flatten(IEnumerable<MissionCompositionNode> nodes)
        {
            var all = new List<MissionCompositionNode>();
            foreach (MissionCompositionNode node in nodes)
            {
                all.Add(node);
                all.AddRange(Flatten(node.Children));
            }
            return all;
        }

        private static List<MissionCompositionNode> RawRoots(RecordingTree tree)
            => MissionCompositionBuilder.Build(MissionStructureBuilder.Build(tree));

        // ---- the loop -------------------------------------------------------------------------

        [Fact]
        public void LoopSpan_EndsWithTheKeptAttempt()
        {
            RecordingTree tree = ReflownProbe(out List<Recording> committed);

            GhostPlaybackLogic.LoopUnitSet set = BuildLoop(tree, committed,
                new List<RecordingSupersedeRelation> { Row("probe-old", "probe-new") });

            Assert.True(set.TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            Assert.Equal(1070.0, unit.SpanEndUT);
            Assert.Equal(new[] { 0, 1, 3 }, unit.MemberIndices.OrderBy(i => i));
        }

        // A running Re-Fly has written no row yet: its ghosts are hidden by the session, and the
        // loop keeps the timing it has until the merge.
        [Fact]
        public void LoopSpan_BeforeTheMerge_StaysAsItIs()
        {
            RecordingTree tree = ReflownProbe(out List<Recording> committed);

            Assert.True(BuildLoop(tree, committed, null).TryGetUnitForMember(2, out GhostPlaybackLogic.LoopUnit unit));
            Assert.Equal(1450.0, unit.SpanEndUT);
        }

        [Fact]
        public void LoopSpan_SplitShip_KeepsTheHeadAndTheLanderThatStillCounts()
        {
            RecordingTree tree = ReflownTail(out List<Recording> committed);

            Assert.True(BuildLoop(tree, committed, TailRows).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            Assert.Equal(100.0, unit.SpanStartUT);
            Assert.Equal(600.0, unit.SpanEndUT);
            Assert.Equal(new[] { 0, 3, 5 }, unit.MemberIndices.OrderBy(i => i)); // head, lander, fork
        }

        [Fact]
        public void LoopSpan_ReflownTwice_IsTheLastAttempt()
        {
            RecordingTree tree = ReflownProbe(out List<Recording> committed);
            Recording third = Leg("probe-third", 200.0, 800.0, TerminalState.Landed, "bp");
            committed.Add(third);
            tree.Recordings[third.RecordingId] = third;
            var rows = new List<RecordingSupersedeRelation>
            {
                Row("probe-old", "probe-new"), Row("probe-new", "probe-third"),
            };

            Assert.True(BuildLoop(tree, committed, rows).TryGetUnitForMember(4, out GhostPlaybackLogic.LoopUnit unit));
            Assert.Equal(800.0, unit.SpanEndUT);
            Assert.Equal(new[] { 0, 1, 4 }, unit.MemberIndices.OrderBy(i => i));

            MissionReflight only = Assert.Single(Counting(tree, rows).Reflights);
            Assert.Equal("probe-third", only.ForkHeadId);
            Assert.Equal("probe-old", only.ReplacedLegId);
        }

        // An empty row hides nothing in either.
        [Fact]
        public void LoopSpan_MatchesWhatPlaybackHides()
        {
            RecordingTree tree = ReflownProbe(out List<Recording> committed);
            var rows = new List<RecordingSupersedeRelation> { Row("probe-old", "probe-new"), new RecordingSupersedeRelation() };

            HashSet<string> hidden = EffectiveState.ComputeSupersededRecordingIdsByRelation(committed, rows);
            Dictionary<string, int> counting = MissionCountingFlight.BuildIndexById(committed, rows);

            Assert.Equal(committed.Select(r => r.RecordingId).Where(id => !hidden.Contains(id)).OrderBy(id => id),
                counting.Keys.OrderBy(id => id));
        }

        // An unticked interval keeps its key and its meaning: unticking the new attempt leaves the
        // rest of the mission, unticking an interval of the replaced one changes nothing any more.
        [Fact]
        public void UntickedIntervals_KeepTheirKeys()
        {
            RecordingTree tree = ReflownProbe(out List<Recording> committed);
            var rows = new List<RecordingSupersedeRelation> { Row("probe-old", "probe-new") };

            Assert.True(BuildLoop(tree, committed, rows, "probe-new").TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit without));
            Assert.Equal(new[] { 0, 1 }, without.MemberIndices.OrderBy(i => i));
            Assert.True(BuildLoop(tree, committed, rows, "probe-old").TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit same));
            Assert.Equal(new[] { 0, 1, 3 }, same.MemberIndices.OrderBy(i => i));
        }

        [Fact]
        public void Riders_LeaveOutTheStagesOfTheReplacedAttempt()
        {
            RecordingTree tree = ReflownTail(out List<Recording> committed);

            Assert.Equal(new[] { "stage" }, MissionLoopUnitBuilder.CollectLoopRiders(committed, new[] { 0 }, tree)
                .Select(r => r.RecordingId));
            Assert.Empty(MissionLoopUnitBuilder.CollectLoopRiders(committed, new[] { 0 }, Counting(tree, TailRows).Tree));
        }

        // ---- the build signature --------------------------------------------------------------

        [Fact]
        public void Signature_MovesWithTheRowsAndTheVersion()
        {
            RecordingTree tree = ReflownProbe(out List<Recording> committed);
            var rows = new List<RecordingSupersedeRelation> { Row("probe-old", "probe-new") };

            string before = Signature(tree, committed, null, 1);
            string merged = Signature(tree, committed, rows, 2);

            Assert.NotEqual(before, merged);
            Assert.NotEqual(merged, Signature(tree, committed, rows, 3));
        }

        // A tree no row touches must not rebuild (and re-derive a running loop) when another
        // tree's Re-Fly merges.
        [Fact]
        public void Signature_WithoutARowOfTheTree_IsUnchanged()
        {
            RecordingTree tree = ReflownProbe(out List<Recording> committed);
            string none = MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { Looping() }, new[] { tree }, committed, 30.0);

            Assert.Equal(none, Signature(tree, committed,
                new List<RecordingSupersedeRelation> { Row("elsewhere", "elsewhere-new") }, 7));
        }

        // Every production caller hands the rows over: one that forgot would time the replaced
        // attempt again, and its unit would differ from the others'.
        [Fact]
        public void EveryProductionCall_PassesTheRows()
        {
            var call = new Regex(@"MissionLoopUnitBuilder\s*\.\s*(Build|BuildSignature|TryBuildLoopUnitForSelection|ExtractPeriodicityConstraints)\s*\(");
            var missing = new List<string>();
            int calls = 0;
            foreach (string path in System.IO.Directory.GetFiles(
                System.IO.Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek"), "*.cs", System.IO.SearchOption.AllDirectories))
            {
                char sep = System.IO.Path.DirectorySeparatorChar;
                if (path.Contains(sep + "obj" + sep) || path.Contains(sep + "InGameTests" + sep)) continue;
                string text = string.Join("\n", System.IO.File.ReadAllLines(path)
                    .Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
                foreach (Match m in call.Matches(text))
                {
                    calls++;
                    int depth = 1, end = m.Index + m.Length;
                    while (depth > 0) { char c = text[end++]; if (c == '(') depth++; else if (c == ')') depth--; }
                    if (text.Substring(m.Index, end - m.Index).IndexOf("supersedes", StringComparison.OrdinalIgnoreCase) < 0)
                        missing.Add(System.IO.Path.GetFileName(path) + ": " + m.Value);
                }
            }
            Assert.True(calls >= 10, "calls found: " + calls);
            Assert.True(missing.Count == 0, string.Join("; ", missing));
        }

        // ---- the counting tree ----------------------------------------------------------------

        [Fact]
        public void NoRows_GivesTheSameObjectsBack()
        {
            RecordingTree tree = ReflownProbe(out _);
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);

            MissionCountingFlight flight = MissionCountingFlight.Of(tree, structure, new List<RecordingSupersedeRelation>());

            Assert.False(flight.AnyReplaced);
            Assert.Same(tree, flight.Tree);
            Assert.Same(structure, flight.Structure);
            Assert.Same(roots, flight.RowRoots(roots));
        }

        [Fact]
        public void CountingTree_LeavesTheMissionTreeAlone()
        {
            RecordingTree tree = ReflownTail(out _);

            MissionCountingFlight flight = Counting(tree, TailRows);

            Assert.Equal(6, tree.Recordings.Count);
            Assert.Equal(new[] { "tip-end", "lander", "stage" }, tree.BranchPoints.Single().ChildRecordingIds);
            Assert.Equal(new[] { "head", "lander", "fork" }, flight.Tree.Recordings.Keys);
        }

        // The lander left the replaced attempt and was not flown again: it stays, under the ship
        // that flies on now, and is no launch of its own.
        [Fact]
        public void VesselThatLeftTheReplacedAttempt_StaysWithoutALaunch()
        {
            MissionCountingFlight flight = Counting(ReflownTail(out _), TailRows);

            Assert.Equal(new[] { "head" }, flight.Structure.RootLegIds);
            Assert.Equal("fork", flight.Structure.LegsById["head"].SequenceNextId);
            Assert.Equal(new[] { "fork" }, flight.Tree.BranchPoints.Single().ParentRecordingIds);
            Assert.Equal(new[] { "lander" }, flight.Tree.BranchPoints.Single().ChildRecordingIds);
        }

        // The replaced attempt docked with this mission's own station: the station still counts, the
        // docking does not, and neither the pair that came of it.
        [Fact]
        public void DockOfTheReplacedAttempt_IsGone_TheStationStays()
        {
            var committed = new List<Recording>
            {
                Leg("head", 100.0, 200.0, childBp: "drop"),
                Leg("station", 200.0, 400.0, TerminalState.Docked, "drop", "dock"),
                Leg("tip", 200.0, 400.0, TerminalState.Docked, "drop", "dock"),
                Leg("pair", 400.0, 900.0, TerminalState.Orbiting, "dock"),
                Leg("fork", 200.0, 500.0, TerminalState.Orbiting, "drop"),
            };
            var dock = new BranchPoint
            {
                Id = "dock", Type = BranchPointType.Dock, UT = 400.0,
                ParentRecordingIds = new List<string> { "tip", "station" },
                ChildRecordingIds = new List<string> { "pair" },
            };
            RecordingTree tree = Tree(committed, Split("drop", 200.0, "head", "tip", "station"), dock);
            var rows = new List<RecordingSupersedeRelation> { Row("tip", "fork"), Row("pair", "fork") };

            MissionCountingFlight flight = Counting(tree, rows);

            Assert.Equal("drop", Assert.Single(flight.Tree.BranchPoints).Id);
            Assert.Equal(new[] { "head", "station", "fork" }, flight.Structure.LegsById.Keys);
            List<StructureStep> steps = MissionStructureListBuilder.Build(
                tree, MissionStructureBuilder.Build(tree), counting: flight);
            Assert.DoesNotContain(steps, s => s.Kind == StructureStepKind.Dock);
            Assert.True(BuildLoop(tree, committed, rows).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            Assert.Equal(500.0, unit.SpanEndUT);
            Assert.Contains(flight.RowRoots(RawRoots(tree)).SelectMany(r => Flatten(new[] { r })),
                n => n.HeadLegId == "station");
        }

        // ---- the Missions tab -----------------------------------------------------------------

        [Fact]
        public void Rows_KeepTheRawKeys_AndPutTheNewAttemptBehindTheShip()
        {
            RecordingTree tree = ReflownTail(out _);
            List<MissionCompositionNode> raw = RawRoots(tree);
            var rawKeys = new HashSet<string>(Flatten(raw).Where(n => n.IsSelectable).Select(n => n.HeadLegId));

            List<MissionCompositionNode> shown = Counting(tree, TailRows).RowRoots(raw);

            MissionCompositionNode head = Assert.Single(shown);
            Assert.Equal("head", head.HeadLegId);
            Assert.Equal(200.0, head.EndUT);
            Assert.Equal(MissionCountingFlight.FlownAgainText, head.EndEvent);
            List<MissionCompositionNode> all = Flatten(shown).Where(n => n.IsSelectable).ToList();
            Assert.All(all, n => Assert.Contains(n.HeadLegId, rawKeys));
            Assert.Equal(all.Count, all.Select(n => n.HeadLegId).Distinct().Count());
            MissionCompositionNode fork = all.Single(n => n.HeadLegId == "fork");
            Assert.Equal("head", fork.OwnerHeadId);
            Assert.Equal("Orbiting", fork.EndEvent);
            Assert.Contains(all, n => n.HeadLegId == "lander");
            Assert.DoesNotContain(all, n => n.EndEvent == "Destroyed");
        }

        // The raw nodes are the ones a mission's windows are read from: the display works on copies.
        [Fact]
        public void Rows_DoNotChangeTheRawComposition()
        {
            RecordingTree tree = ReflownTail(out _);
            List<MissionCompositionNode> raw = RawRoots(tree);
            string before = string.Join("|", Flatten(raw).Select(n => n.HeadLegId + n.OwnerHeadId + n.StartUT + n.EndUT + n.EndEvent + n.Children.Count));

            Counting(tree, TailRows).RowRoots(raw);

            Assert.Equal(before, string.Join("|", Flatten(raw).Select(n => n.HeadLegId + n.OwnerHeadId + n.StartUT + n.EndUT + n.EndEvent + n.Children.Count)));
        }

        [Fact]
        public void EventPhrase_ProbeFlownAgainWhole_NamesItOnce()
        {
            RecordingTree tree = ReflownProbe(out _);
            MissionCountingFlight flight = Counting(tree,
                new List<RecordingSupersedeRelation> { Row("probe-old", "probe-new") });

            List<MissionVesselRow> rows = MissionVesselRowBuilder.BuildForMission(
                flight.RowRoots(RawRoots(tree)), flight.Structure, MissionThroughLineBuilder.Build(flight.Structure),
                new Dictionary<string, string>(), new HashSet<string>());

            Assert.Equal(2, MissionReflownFixtureTests.AllRows(rows).Count);
            string probe = MissionReflownFixtureTests.AllRows(rows).Select(r => MissionVesselRowBuilder.BuildEventPhrase(r, null))
                .Single(p => p.Contains(MissionCountingFlight.FlownAgainText));
            Assert.EndsWith("Orbiting", probe);
            Assert.DoesNotContain("Destroyed", probe);
            Assert.Equal(probe.IndexOf(MissionCountingFlight.FlownAgainText, StringComparison.Ordinal),
                probe.LastIndexOf(MissionCountingFlight.FlownAgainText, StringComparison.Ordinal));
        }

        // A kerbal who stepped out in the replaced attempt only is still aboard in the kept one.
        [Fact]
        public void Rows_KerbalWhoLeftOnlyInTheReplacedAttempt_IsGone()
        {
            var committed = new List<Recording>
            {
                Leg("head", 100.0, 200.0),
                Leg("tip", 200.0, 300.0, null, childBp: "eva"),
                Leg("tip-end", 300.0, 500.0, TerminalState.Destroyed, "eva"),
                Leg("bob", 300.0, 400.0, TerminalState.Destroyed, "eva", eva: "Bob Kerman"),
                Leg("fork", 200.0, 600.0, TerminalState.Landed),
            };
            committed[0].ChainId = committed[1].ChainId = "c";
            committed[0].ChainIndex = 0; committed[1].ChainIndex = 1;
            BranchPoint eva = Split("eva", 300.0, "tip", "tip-end", "bob");
            eva.Type = BranchPointType.EVA;
            RecordingTree tree = Tree(committed, eva);
            var rows = new List<RecordingSupersedeRelation> { Row("tip", "fork"), Row("tip-end", "fork"), Row("bob", "fork") };

            List<MissionCompositionNode> shown = Counting(tree, rows).RowRoots(RawRoots(tree));

            Assert.Equal(new[] { "head", "fork" }, Flatten(shown).Where(n => n.IsSelectable).Select(n => n.HeadLegId));
            Assert.Single(Counting(tree, rows).Reflights);
        }

        // ---- the Log and the digest -----------------------------------------------------------

        [Fact]
        public void Log_ReflownTail_HasOneLaunchOneFlownAgainRowAndTheKeptEnds()
        {
            RecordingTree tree = ReflownTail(out _);
            MissionStructure structure = MissionStructureBuilder.Build(tree);

            List<StructureStep> steps = MissionStructureListBuilder.Build(
                tree, structure, counting: MissionCountingFlight.Of(tree, structure, TailRows));

            Assert.Equal("head", Assert.Single(steps, s => s.Kind == StructureStepKind.Launch).RecordingId);
            StructureStep again = Assert.Single(steps, s => s.Kind == StructureStepKind.FlownAgain);
            Assert.Equal(MissionCountingFlight.FlownAgainText, again.Label);
            Assert.Equal(200.0, again.UT);
            Assert.Equal(new[] { "fork", "lander" }, steps.Where(s => s.Kind == StructureStepKind.Terminal)
                .Select(s => s.RecordingId).OrderBy(id => id));
        }

        // The include filter reads the raw keys, so a mission that left the new attempt out loses
        // its rows and keeps the rest.
        [Fact]
        public void Log_UntickedNewAttempt_LosesItsRows()
        {
            RecordingTree tree = ReflownProbe(out _);
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            var rows = new List<RecordingSupersedeRelation> { Row("probe-old", "probe-new") };

            List<StructureStep> steps = MissionStructureListBuilder.Build(tree, structure,
                excludedIntervalKeys: new HashSet<string> { "probe-new" },
                counting: MissionCountingFlight.Of(tree, structure, rows));

            Assert.DoesNotContain(steps, s => s.RecordingId == "probe-new" || s.RecordingId == "probe-old");
            Assert.Contains(steps, s => s.Kind == StructureStepKind.Launch);
        }

        [Fact]
        public void Digest_TellsTheFlightThatCounts()
        {
            RecordingTree tree = ReflownTail(out List<Recording> committed);
            MissionCountingFlight flight = Counting(tree, TailRows);
            HashSet<string> hidden = EffectiveState.ComputeSupersededRecordingIdsByRelation(committed, TailRows);
            DockEventGraph graph = DockEventGraph.Build(new[] { tree }, id => !hidden.Contains(id));

            List<MissionEventRow> rows = MissionEventDigest.Build(graph, tree, Looping(), (a, b) => null, a => null, flight);

            Assert.Equal(new[] { "Launched head", "Flown again from here fork", "Landed lander", "Orbiting fork" },
                rows.Select(r => r.Verb + " " + r.SubjectName));
        }
    }
}
