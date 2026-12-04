using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The recording-to-sections lookup (design-mission-profile.md 4.9 / 4.10) through the
    /// Profile's own line builder and analyzer: per recording, the sections of the line that
    /// holds it; the cache and its invalidation; and, on committed fixtures, the Recordings
    /// table's own blocks grouped with every row whole. The fixture cells assert STRUCTURE
    /// only: section names and edges move with the section rules.
    /// </summary>
    [Collection("Sequential")]
    public class RecordingSectionLookupTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        public RecordingSectionLookupTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionStructureBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            MissionStructureListBuilder.SuppressLogging = true;
            DockEventGraph.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionStructureBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = false;
        }

        // ------------------------------------------------------------------ synthetic trees

        private static Recording Leg(ProfilePiece piece, double start, double end, uint pid,
            TerminalState? terminal = null, string name = "Ship")
        {
            Recording r = piece.Build();
            r.ExplicitStartUT = start;
            r.ExplicitEndUT = end;
            r.VesselPersistentId = pid;
            r.TerminalStateValue = terminal;
            r.VesselName = name;
            r.Controllers = new List<ControllerInfo> { new ControllerInfo { type = "ProbeCore" } };
            return r;
        }

        private static BranchPoint BP(string id, BranchPointType type, double ut, string[] parents, string[] children)
            => new BranchPoint
            {
                Id = id, Type = type, UT = ut,
                ParentRecordingIds = new List<string>(parents),
                ChildRecordingIds = new List<string>(children),
            };

        private static RecordingTree Tree(string root, IEnumerable<Recording> recs, IEnumerable<BranchPoint> bps)
        {
            var tree = new RecordingTree { Id = "t-" + root, RootRecordingId = root, TreeName = "Synthetic" };
            foreach (Recording r in recs)
            {
                r.TreeId = tree.Id;
                tree.Recordings[r.RecordingId] = r;
            }
            foreach (BranchPoint b in bps) tree.BranchPoints.Add(b);
            foreach (BranchPoint b in bps)
            {
                foreach (string c in b.ChildRecordingIds) tree.Recordings[c].ParentBranchPointId = b.Id;
                foreach (string p in b.ParentRecordingIds)
                    if (Math.Abs(tree.Recordings[p].EndUT - b.UT) < 1e-6) tree.Recordings[p].ChildBranchPointId = b.Id;
            }
            return tree;
        }

        private static MissionProfileRequest Request(RecordingTree tree)
            => new MissionProfileRequest { Tree = tree, BodyFacts = RecordingOptimizer.StockBodyFacts };

        private static ProfilePiece Orbiting(string id, double t0, double t1)
            => new ProfilePiece(id).Cp(t0, t1, "Kerbin", 680000, 0.005);

        // Every slice covers its own recording's range with sections of the line that holds
        // it, first to last, and that line really holds it.
        private static void AssertSliceShape(RecordingSectionMap map, Recording rec, List<MissionProfileLine> lines)
        {
            RecordingSectionSlice slice = map.ForRecording(rec.RecordingId);
            Assert.True(slice.NoneReason == null, rec.RecordingId + " has no slice: " + slice.NoneReason);
            MissionProfileLine line = MissionProfileLineBuilder.All(lines).Single(l => l.LineId == slice.LineId);
            Assert.Contains(line.Pieces, p => p.RecordingId == rec.RecordingId);
            Assert.NotEmpty(slice.Sections);
            Assert.All(slice.Sections, s => Assert.Contains(s, slice.LineSections));
            for (int i = 1; i < slice.Sections.Count; i++)
                Assert.True(slice.Sections[i - 1].Index < slice.Sections[i].Index);
        }

        // catches: an EVA kerbal's recording without its own line's sections (an EVA line runs
        // its own small rule set, 4.3).
        [Fact]
        public void EvaLine_TheKerbalsRecordingReadsItsOwnLine()
        {
            Recording ship = Leg(Orbiting("ship", 0, 100), 0, 100, 1);
            Recording during = Leg(Orbiting("during", 100, 500), 100, 500, 1, TerminalState.Boarded);
            Recording kerbal = Leg(new ProfilePiece("jeb", "Jebediah Kerman").Eva("Jebediah Kerman")
                .Sec(SegmentEnvironment.ExoBallistic, 100, 500), 100, 500, 9, TerminalState.Boarded, "Jebediah Kerman");
            kerbal.EvaCrewName = "Jebediah Kerman";
            Recording after = Leg(Orbiting("after", 500, 900), 500, 900, 1, TerminalState.Orbiting);
            RecordingTree tree = Tree("ship", new[] { ship, during, kerbal, after }, new[]
            {
                BP("eva", BranchPointType.EVA, 100, new[] { "ship" }, new[] { "during", "jeb" }),
                BP("board", BranchPointType.Board, 500, new[] { "jeb", "during" }, new[] { "after" }),
            });
            RecordingSectionMap map = RecordingSections.BuildForTree(Request(tree));
            List<MissionProfileLine> lines = MissionProfileBuilder.BuildAnalyzedLines(Request(tree), out _, out _);
            AssertSliceShape(map, kerbal, lines);
            Assert.Equal("jeb", map.ByRecording["jeb"].LineId);
            foreach (Recording r in new[] { ship, during, after }) AssertSliceShape(map, r, lines);
            Assert.NotEqual("jeb", map.ByRecording["ship"].LineId);
        }

        // catches: debris or a recording of no tree given sections, a missing tree throwing,
        // or a recording with no sections answered by null instead of a reason a consumer can log.
        [Fact]
        public void RecordingOutsideEveryPlan_AnswersNoneWithAReason()
        {
            Recording root = Leg(Orbiting("root", 0, 1000), 0, 1000, 1, TerminalState.Orbiting);
            Recording debris = Leg(Orbiting("d1", 100, 200), 100, 200, 5, TerminalState.Destroyed, "Ship Debris");
            debris.IsDebris = true;
            RecordingTree tree = Tree("root", new[] { root, debris }, new[]
            {
                BP("stage", BranchPointType.JointBreak, 100, new[] { "root" }, new[] { "d1" }),
            });
            RecordingSectionMap map = RecordingSections.BuildForTree(Request(tree));
            Assert.Null(map.ForRecording("root").NoneReason);
            Assert.True(map.ForRecording("root").HasSections);
            AssertNone(map.ForRecording("d1"), RecordingSectionReason.NotOnALine);
            AssertNone(map.ForRecording("not-in-any-tree"), RecordingSectionReason.NotOnALine);
            AssertNone(map.ForRecording(null), RecordingSectionReason.NoRecordingId);
            Assert.Same(map.ForRecording("d1"), map.ForRecording("d1"));
            AssertNone(RecordingSections.BuildForTree(null).ForRecording("root"), RecordingSectionReason.NoTree);

            var cache = new RecordingSectionCache(id =>
            {
                if (id == "throws") throw new InvalidOperationException("boom");
                return id == tree.Id ? RecordingSections.BuildForTree(Request(tree)) : null;
            });
            cache.Sync(new RecordingSectionCacheKey(1, 0, 0));
            AssertNone(cache.ForRecording("no-such-tree", "root"), RecordingSectionReason.NoTree);
            AssertNone(cache.ForRecording(null, "root"), RecordingSectionReason.NoTree);
            AssertNone(cache.ForRecording("throws", "root"), RecordingSectionReason.BuildFailed);
            AssertNone(cache.ForRecording(tree.Id, "d1"), RecordingSectionReason.NotOnALine);
            Assert.Null(cache.ForRecording(tree.Id, "root").NoneReason);
            Assert.Contains(logLines, l => l.Contains("[Profile]") && l.Contains("build failed tree=throws"));
        }

        private static void AssertNone(RecordingSectionSlice slice, string reason)
        {
            Assert.NotNull(slice);
            Assert.Equal(reason, slice.NoneReason);
            Assert.False(slice.HasSections);
            Assert.Empty(slice.Sections);
        }

        // catches: an undrawn line's reason (a partner leg, a collapsed EVA) lost, and every
        // drawn line not handing its pieces one shared whole-line object.
        [Fact]
        public void UndrawnLineReasons_AndTheWholeLineIsShared()
        {
            Assert.Equal(RecordingSectionReason.PartnerLeg, RecordingSections.UndrawnReason(new MissionProfileLine { IsPartner = true }));
            Assert.Equal(RecordingSectionReason.CollapsedToEvent, RecordingSections.UndrawnReason(new MissionProfileLine { CollapsedToEvent = true }));
            Assert.Equal(RecordingSectionReason.MergedLine, RecordingSections.UndrawnReason(new MissionProfileLine { MergedIntoLineId = "x" }));
            Assert.Equal(RecordingSectionReason.HiddenLine, RecordingSections.UndrawnReason(new MissionProfileLine { Hidden = true }));
            Assert.Equal(RecordingSectionReason.NoPlan, RecordingSections.UndrawnReason(new MissionProfileLine()));
            Assert.Null(RecordingSections.UndrawnReason(new MissionProfileLine { Plan = new PhasePlan() }));

            Recording a = Leg(Orbiting("a", 0, 500), 0, 500, 1, null);
            Recording b = Leg(Orbiting("b", 500, 1000), 500, 1000, 1, TerminalState.Orbiting);
            a.ChainId = b.ChainId = "c1";
            a.ChainIndex = 0;
            b.ChainIndex = 1;
            RecordingTree tree = Tree("a", new[] { a, b }, new BranchPoint[0]);
            RecordingSectionMap map = RecordingSections.BuildForTree(Request(tree));
            RecordingSectionSlice sa = map.ForRecording("a"), sb = map.ForRecording("b");
            Assert.Same(sa.Line, sb.Line);
            Assert.Equal(sa.LineId, sb.LineId);
            Assert.Same(sa.Line.Sections, sa.LineSections);
        }

        // catches: a docked leg that carries the partner's pid (the table draws it in the
        // partner's block) reading another line than the one the Profile puts it on, or the
        // block's rows split.
        [Fact]
        public void DockedLegCarryingThePartnersPid_ReadsTheLineThatHoldsIt()
        {
            Recording ship = Leg(Orbiting("ship", 0, 100), 0, 100, 1, TerminalState.Docked, "Ship");
            Recording station = Leg(Orbiting("station", 0, 100), 0, 100, 2, null, "Station");
            Recording combined = Leg(Orbiting("combined", 100, 300), 100, 300, 2, TerminalState.Orbiting, "Station");
            RecordingTree tree = Tree("ship", new[] { ship, station, combined }, new[]
            {
                BP("dock", BranchPointType.Dock, 100, new[] { "ship", "station" }, new[] { "combined" }),
            });
            List<MissionProfileLine> lines = MissionProfileBuilder.BuildAnalyzedLines(Request(tree), out _, out _);
            RecordingSectionMap map = RecordingSections.BuildForTree(Request(tree));
            foreach (Recording r in new[] { ship, station, combined }) AssertSliceShape(map, r, lines);
            List<MissionProfileLine> holders = MissionProfileLineBuilder.All(lines)
                .Where(l => l.IsDrawn && l.Pieces.Any(p => p.RecordingId == "combined")).ToList();
            if (holders.Count > 1)
                Assert.Contains(holders.Single(l => l.LineId == map.ByRecording["combined"].LineId).Pieces,
                    p => p.RecordingId != "combined" && p.VesselPersistentId == 2);

            // The table's own block for pid 2 (station + combined): every row whole, one group each
            // or one over both, never a row in two groups.
            var committed = new List<Recording> { ship, station, combined };
            SectionRowGrouping g = RecordingsTableUI.BuildBlockSectionGrouping(new[] { 1, 2 }, committed,
                (treeId, recId) => map.ForRecording(recId));
            Assert.True(g.HeadersShown);
            Assert.All(g.GroupOfRow, x => Assert.True(x >= 0));
            Assert.Equal(2, g.Groups.Sum(x => x.Rows.Count));
        }

        // catches: the cache rebuilding a tree on every question (the per-call cost must be a
        // dictionary read), or serving a stale plan after the store, the supersede rows or a
        // name moved.
        [Fact]
        public void Cache_BuildsATreeOnce_AndDropsItWhenTheKeyMoves()
        {
            Recording root = Leg(Orbiting("root", 0, 1000), 0, 1000, 1, TerminalState.Orbiting);
            RecordingTree tree = Tree("root", new[] { root }, new BranchPoint[0]);
            int built = 0;
            var cache = new RecordingSectionCache(id => { built++; return RecordingSections.BuildForTree(Request(tree)); });
            var key = new RecordingSectionCacheKey(5, 1, 2);
            Assert.True(cache.Sync(key));
            RecordingSectionSlice first = cache.ForRecording(tree.Id, "root");
            for (int i = 0; i < 10; i++)
            {
                Assert.False(cache.Sync(key));
                Assert.Same(first, cache.ForRecording(tree.Id, "root"));
            }
            Assert.Equal(1, built);
            Assert.Contains(logLines, l => l.Contains("[Profile]") && l.Contains("Recording sections built: tree=t-root"));

            foreach (RecordingSectionCacheKey moved in new[]
            {
                new RecordingSectionCacheKey(6, 1, 2), new RecordingSectionCacheKey(6, 2, 2), new RecordingSectionCacheKey(6, 2, 3),
            })
            {
                int before = built;
                Assert.True(cache.Sync(moved));
                Assert.NotSame(first, cache.ForRecording(tree.Id, "root"));
                Assert.Equal(before + 1, built);
                first = cache.ForRecording(tree.Id, "root");
            }
            Assert.Contains(logLines, l => l.Contains("Recording sections invalidated: trees=1"));
        }

        // catches: the table-side log line losing the fields a lane reads.
        [Fact]
        public void TableGroupingLogLine_NamesBlockCountsAndHeaders()
        {
            var line = new List<RecordingSection>
            {
                new RecordingSection { LineId = "L", Index = 0, StartUT = 0, EndUT = 100, Label = "A" },
                new RecordingSection { LineId = "L", Index = 1, StartUT = 100, EndUT = 200, Label = "B" },
            };
            SectionRowGrouping g = RecordingSectionGrouping.Group(new[]
            {
                new SectionGroupRow("r1", 0, 100, new RecordingSectionSlice { Line = new RecordingSectionLine { LineId = "L", Sections = line }, Sections = RecordingSections.Covering(line, 0, 100) }),
                new SectionGroupRow("r2", 100, 200, new RecordingSectionSlice { Line = new RecordingSectionLine { LineId = "L", Sections = line }, Sections = RecordingSections.Covering(line, 100, 200) }),
            });
            Assert.Equal("Recordings section headers rebuilt: block='k' rows=2 groups=2 headers=2 shown=true reason=- [A x1 | B x1]",
                RecordingsTableUI.FormatSectionGroupingLog("k", 2, g));
        }

        // ------------------------------------------------------------------ committed fixtures

        internal static MissionProfileRequest FixtureRequest(List<RecordingTree> trees, RecordingTree tree,
            ICollection<string> effective, IReadOnlyList<RecordingSupersedeRelation> rels)
        {
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            var partners = new HashSet<string>(StringComparer.Ordinal);
            Func<string, string> missionOf = id => trees.FirstOrDefault(t => t.Id == id)?.TreeName;
            Dictionary<string, string> names = MissionVesselNaming.Build(tree, structure,
                MissionVesselNaming.LaunchIndex.Build(trees), missionOf, out MissionVesselNaming.Tally _, null, partners);
            DockEventGraph graph = DockEventGraph.Build(trees, id => true, "test");
            return new MissionProfileRequest
            {
                Tree = tree,
                Structure = structure,
                VesselNames = names,
                PartnerLegIds = partners,
                EffectiveRecordingIds = effective,
                SupersedeRelations = rels,
                BodyFacts = RecordingOptimizer.StockBodyFacts,
                MergePartnerResolver = (bp, viewer) => MissionStructureListBuilder.DescribeMergePartnerFromGraph(
                    graph, tree.Id, bp, viewer, (tid, rid) => missionOf(tid)),
                CommittedTrees = trees,
                TreeMissionName = missionOf,
            };
        }

        internal sealed class FixtureBlock
        {
            public string Fixture;
            public string Key;
            public string Name;
            public List<int> Members;
            public List<Recording> Committed;
            public SectionRowGrouping Grouping;
        }

        // The Recordings table's own blocks of every tree of a fixture (its block builder over
        // the tree's recordings in launch-time order, the default sort), each grouped through
        // the table's own grouping over the lookup.
        internal static List<FixtureBlock> FixtureBlocks(string fixture)
        {
            List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1)
                .GroupBy(t => t.Id).Select(g => g.First()).ToList();
            ConfigNode scen = MissionProfileFixtureTests.ScenarioNode(fixture);
            List<RecordingSupersedeRelation> rels = MissionProfileFixtureTests.LoadSupersedes(scen);
            HashSet<string> effective = rels.Count > 0 ? MissionProfileFixtureTests.EffectiveIds(trees, rels) : null;
            var maps = new Dictionary<string, RecordingSectionMap>(StringComparer.Ordinal);
            foreach (RecordingTree t in trees) maps[t.Id] = RecordingSections.BuildForTree(FixtureRequest(trees, t, effective, rels));
            var blocks = new List<FixtureBlock>();
            foreach (RecordingTree t in trees)
            {
                List<Recording> committed = t.Recordings.Values
                    .Where(r => effective == null || effective.Contains(r.RecordingId))
                    .OrderBy(r => r.StartUT).ThenBy(r => r.RecordingId, StringComparer.Ordinal).ToList();
                foreach (Recording r in committed) if (string.IsNullOrEmpty(r.TreeId)) r.TreeId = t.Id;
                List<int> direct = Enumerable.Range(0, committed.Count).ToList();
                var chainToRecs = new Dictionary<string, List<int>>();
                for (int i = 0; i < committed.Count; i++)
                {
                    if (string.IsNullOrEmpty(committed[i].ChainId)) continue;
                    if (!chainToRecs.TryGetValue(committed[i].ChainId, out List<int> l))
                        chainToRecs[committed[i].ChainId] = l = new List<int>();
                    l.Add(i);
                }
                foreach (RecordingsTableUI.GroupDisplayBlock b in
                    RecordingsTableUI.BuildGroupDisplayBlocks(t.TreeName, direct, committed, chainToRecs))
                {
                    if (b.Members.Count < 2) continue;
                    blocks.Add(new FixtureBlock
                    {
                        Fixture = fixture, Key = b.Key, Name = b.DisplayName, Members = b.Members, Committed = committed,
                        Grouping = RecordingsTableUI.BuildBlockSectionGrouping(b.Members, committed,
                            (treeId, recId) => treeId != null && maps.TryGetValue(treeId, out RecordingSectionMap m)
                                ? m.ForRecording(recId) : null),
                    });
                }
            }
            return blocks;
        }

        // The structure every grouping must keep: each covered row in exactly one group, a
        // group's rows consecutive in time, a group boundary only where a phase edge of the
        // line meets the row boundary (or the line changes), and a group's sections never
        // shared with the next group of the same line.
        private static List<string> StructureProblems(FixtureBlock b)
        {
            var problems = new List<string>();
            SectionRowGrouping g = b.Grouping;
            string where = b.Fixture + "/" + b.Key;
            var inGroup = new int[b.Members.Count];
            foreach (SectionRowGroup grp in g.Groups)
                foreach (int r in grp.Rows) inGroup[r]++;
            for (int i = 0; i < b.Members.Count; i++)
            {
                Recording rec = b.Committed[b.Members[i]];
                bool covered = g.GroupOfRow[i] >= 0;
                if (covered && inGroup[i] != 1) problems.Add(where + ": row " + rec.RecordingId + " in " + inGroup[i] + " groups");
            }
            for (int k = 1; k < g.Groups.Count; k++)
            {
                SectionRowGroup a = g.Groups[k - 1], c = g.Groups[k];
                Recording last = b.Committed[b.Members[a.Rows[a.Rows.Count - 1]]];
                Recording first = b.Committed[b.Members[c.Rows[0]]];
                if (a.Sections.Count == 0 || c.Sections.Count == 0) problems.Add(where + ": a group with no section");
                if (a.Sections.Count == 0 || c.Sections.Count == 0) continue;
                if (a.Sections[0].LineId != c.Sections[0].LineId) continue;
                if (a.Sections.Intersect(c.Sections).Any())
                    problems.Add(where + ": groups " + (k - 1) + " and " + k + " share a section ('" + a.Header + "' / '" + c.Header + "')");
            }
            for (int i = 0; i + 1 < g.GroupOfRow.Length; i++)
            {
                int ga = g.GroupOfRow[i], gb = g.GroupOfRow[i + 1];
                if (ga < 0 || gb < 0 || ga == gb) continue;
                // The earlier side of a cut is the earlier group's row reaching furthest in time
                // (a row wholly inside another never moves the boundary).
                int reach = g.Groups[ga].Rows.OrderByDescending(r => b.Committed[b.Members[r]].EndUT).First();
                Recording ra = b.Committed[b.Members[reach]], rb = b.Committed[b.Members[i + 1]];
                double tol = RecordingSections.EdgeToleranceSeconds;
                bool sameLine = g.Groups[ga].Sections[0].LineId == g.Groups[gb].Sections[0].LineId;
                // The instants that may cut: the gap between rows that meet or part, else the
                // later row's start (and the earlier's end when it ends inside the later).
                var windows = new List<(double lo, double hi)>();
                if (rb.StartUT >= ra.EndUT - tol)
                    windows.Add((Math.Min(ra.EndUT, rb.StartUT) - tol, Math.Max(ra.EndUT, rb.StartUT) + tol));
                else
                {
                    windows.Add((rb.StartUT - tol, rb.StartUT + tol));
                    if (ra.EndUT <= rb.EndUT) windows.Add((ra.EndUT - tol, ra.EndUT + tol));
                }
                bool edge = g.Groups[ga].Sections.Concat(g.Groups[gb].Sections).Any(s => windows.Any(w =>
                    (s.StartUT >= w.lo && s.StartUT <= w.hi) || (s.EndUT >= w.lo && s.EndUT <= w.hi)));
                if (sameLine && !edge)
                    problems.Add(where + ": groups cut between " + ra.RecordingId + " and " + rb.RecordingId + " with no phase edge");
            }
            return problems;
        }

        // catches: on real recorded flights, a row split or given two groups, a group cut
        // where no phase edge meets the row boundary, or the headers never drawn at all.
        [Fact]
        public void CommittedFixtures_EveryBlockGroupsWholeRows()
        {
            int blocks = 0, shown = 0, multiGroup = 0, headers = 0;
            var problems = new List<string>();
            foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
            {
                List<FixtureBlock> list;
                try
                {
                    list = FixtureBlocks(fixture);
                }
                catch (Exception ex)
                {
                    problems.Add(fixture + ": threw " + ex.GetType().Name + " " + ex.Message);
                    continue;
                }
                foreach (FixtureBlock b in list)
                {
                    blocks++;
                    if (!b.Grouping.HeadersShown) continue;
                    shown++;
                    if (b.Grouping.Groups.Count > 1) multiGroup++;
                    headers += b.Grouping.HeaderCount;
                    problems.AddRange(StructureProblems(b));
                }
            }
            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "blocks={0} shown={1} multiGroup={2} headers={3}", blocks, shown, multiGroup, headers));
            Assert.True(problems.Count == 0, string.Join("\n", problems));
            Assert.True(shown > 0 && multiGroup > 0, "no fixture block drew a header");
        }

        // catches: the docked corpus the GUI census photographs (GUI-4, bdock-recorded) drawing
        // no section header in any vessel block, which would leave that lane's log contract
        // unmet for a reason other than the draw.
        [Fact]
        public void BdockFixture_SomeVesselBlockDrawsHeaders()
        {
            List<FixtureBlock> list = FixtureBlocks("bdock-recorded");
            foreach (FixtureBlock b in list)
            {
                output.WriteLine(b.Key + " '" + b.Name + "' shown=" + b.Grouping.HeadersShown);
                var slots = new List<RecordingsTableUI.SectionLayoutSlot>();
                for (int i = 0; i < b.Members.Count; i++)
                    slots.Add(RecordingsTableUI.SectionSlotOf(b.Grouping, i, true, 0));
                RecordingsTableUI.SectionLayoutStep[] steps = RecordingsTableUI.PlanSectionLayout(slots, false);
                for (int i = 0; i < b.Members.Count; i++)
                {
                    if (steps[i].Header != null) output.WriteLine("  [" + steps[i].Header + "]");
                    output.WriteLine((steps[i].Nested ? "      " : "    ") + b.Committed[b.Members[i]].VesselName + " "
                        + b.Committed[b.Members[i]].StartUT.ToString("F0", CultureInfo.InvariantCulture));
                }
            }
            Assert.Contains(list, b => b.Grouping.HeadersShown && b.Grouping.HeaderCount >= 1);
        }
    }
}
