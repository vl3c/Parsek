using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using Parsek.Display;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The map's group lookup (docs/dev/design-map-lines-by-section.md 2.7, 2.8, 7.1; steps 3
    /// and 4): the head's group per run, the build cadence, the groups kept while a tree is
    /// rebuilt, and the three log shapes (<c>Map group:</c>, <c>Map groups built:</c>,
    /// <c>Map group fallback:</c>) plus the <c>Render run:</c> tokens.
    /// </summary>
    [Collection("Sequential")]
    public class MapGroupLookupTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public MapGroupLookupTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>A section source over hand-written slices, counting tree builds.</summary>
        private sealed class FakeSource : IRecordingSectionSource
        {
            internal readonly Dictionary<string, List<RecordingSectionSlice>> Trees =
                new Dictionary<string, List<RecordingSectionSlice>>(StringComparer.Ordinal);
            internal int Collects;
            internal int Questions;

            public RecordingSectionSlice ForRecording(string treeId, string recordingId)
            {
                Questions++;
                if (treeId != null && Trees.TryGetValue(treeId, out List<RecordingSectionSlice> slices))
                    foreach (RecordingSectionSlice s in slices)
                        if (s.RecordingId == recordingId) return s;
                return RecordingSectionSlice.None(recordingId, RecordingSectionReason.NotOnALine);
            }

            public void CollectTree(string treeId, List<RecordingSectionSlice> into)
            {
                Collects++;
                if (Trees.TryGetValue(treeId, out List<RecordingSectionSlice> slices)) into.AddRange(slices);
            }
        }

        // Three groups: an orbit cut by a plane change (two stays), then a transfer.
        private static RecordingSectionLine ThreeGroupLine()
            => MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 1000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.PlaneChange, 400, 410) }),
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 1000, 5000));

        private static RecordingSectionSlice Slice(string rec, RecordingSectionLine line)
            => new RecordingSectionSlice
            {
                RecordingId = rec, Line = line, Sections = line.Sections,
                StartUT = line.LineStartUT, EndUT = line.LineEndUT,
            };

        private static MapGroupLookup Lookup(FakeSource source)
            => new MapGroupLookup(source, RecordingOptimizer.StockBodyFacts);

        private static List<MapGroupCandidate> One(string tree, string rec)
            => new List<MapGroupCandidate> { new MapGroupCandidate(tree, rec) };

        private static FakeSource OneTree(out RecordingSectionLine line)
        {
            line = ThreeGroupLine();
            var src = new FakeSource();
            src.Trees["t1"] = new List<RecordingSectionSlice> { Slice("r1", line), Slice("r2", line) };
            return src;
        }

        private List<string> Lines(string marker) => logLines.Where(l => l.Contains(marker)).ToList();

        // catches: the head's group not being the one Find returns, or the answer not naming
        // its group, kind and profile source.
        [Fact]
        public void Resolve_FindsTheHeadsGroup()
        {
            FakeSource src = OneTree(out RecordingSectionLine line);
            MapLineGroup[] expected = MapLineFixtures.Groups(line);
            Assert.Equal(3, expected.Length);
            MapGroupLookup lookup = Lookup(src);

            MapGroupAnswer a = lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 2000, 1);
            Assert.True(a.FromProfile);
            Assert.Equal(2, a.GroupIndex);
            Assert.Equal(3, a.GroupCount);
            Assert.Equal(MapGroupRule.Transfer.ToString(), a.Kind);
            Assert.Equal(MapGroupLookup.ProfileSrc, a.Src);
            Assert.Null(a.Reason);
            Assert.Equal(expected[2].StartUT, a.Group.StartUT);
            Assert.Equal(expected[2].EndUT, a.Group.EndUT);

            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Map groups built: tree=t1 lines=1 recordings=2 groups=3 fallbackLines=0 ms="));
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Map group: rec=r1 idx=2/3 kind=Transfer phase=Transfer body=Kerbin span=[")
                && l.Contains("src=profile skipped=0"));
            Assert.Empty(Lines("Map group fallback:"));
        }

        // catches (2.7): more than one tree built in a frame (a stall when many trees come in
        // at once), or a not-ready tree never built on a later frame.
        [Fact]
        public void Resolve_BuildsAtMostOneTreePerFrame()
        {
            RecordingSectionLine line = ThreeGroupLine();
            var src = new FakeSource();
            src.Trees["tA"] = new List<RecordingSectionSlice> { Slice("a", line) };
            src.Trees["tB"] = new List<RecordingSectionSlice> { Slice("b", ThreeGroupLine()) };
            MapGroupLookup lookup = Lookup(src);

            Assert.True(lookup.Resolve("a", One("tA", "a"), new MapGroupFrameFacts(), 100, 7).FromProfile);
            MapGroupAnswer b = lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts(), 100, 7);
            Assert.False(b.FromProfile);
            Assert.Equal(MapGroupFallback.NotReady, b.Reason);
            Assert.Equal("fallback:not-ready", b.Src);
            Assert.Equal(1, src.Collects);

            b = lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts(), 100, 8);
            Assert.True(b.FromProfile);
            Assert.Equal(2, src.Collects);
            Assert.Equal(2, Lines("Map groups built:").Count);
        }

        // catches (7.1 VerboseOnChange): a steady head re-logging every frame, or rebuilding.
        [Fact]
        public void Resolve_SteadyFrames_NeitherRebuildNorRelog()
        {
            FakeSource src = OneTree(out _);
            MapGroupLookup lookup = Lookup(src);
            for (int f = 0; f < 20; f++)
                lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 100 + f, f);
            Assert.Equal(1, src.Collects);
            Assert.Single(Lines("Map groups built:"));
            Assert.Single(Lines("Map group: rec=r1"));
        }

        // catches (7.1 skipped=): a warp across groups not counting the groups it jumped, or a
        // step to the next group counting one.
        [Fact]
        public void Resolve_CountsSkippedGroups()
        {
            FakeSource src = OneTree(out _);
            MapGroupLookup lookup = Lookup(src);
            lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 100, 1);
            lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 2000, 2);
            lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 2100, 3);
            lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 500, 4);
            List<string> lines = Lines("Map group: rec=r1");
            Assert.Equal(3, lines.Count);
            Assert.Contains("idx=0/3", lines[0]);
            Assert.Contains("skipped=0", lines[0]);
            Assert.Contains("idx=2/3", lines[1]);
            Assert.Contains("skipped=1", lines[1]);
            Assert.Contains("idx=1/3", lines[2]);
            Assert.Contains("skipped=0", lines[2]);
        }

        // catches (2.8): a loop unit or an overlap recording taking the group, and the
        // fallback line missing its reason or flooding every frame.
        [Fact]
        public void Resolve_LoopUnitAndOverlap_FallBackAndLogOnReasonChange()
        {
            double now = 1000;
            ParsekLog.ClockOverrideForTesting = () => now;
            FakeSource src = OneTree(out _);
            MapGroupLookup lookup = Lookup(src);

            MapGroupAnswer a = lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts { LoopUnit = true }, 100, 1);
            Assert.False(a.FromProfile);
            Assert.Equal(-1, a.GroupIndex);
            Assert.Equal(3, a.GroupCount);
            Assert.Equal(MapGroupFallback.LoopUnit, a.Reason);
            Assert.Equal("fallback:loop-unit", a.Src);
            for (int f = 2; f < 10; f++)
                lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts { LoopUnit = true }, 100, f);
            Assert.Single(Lines("Map group fallback: rec=r1 reason=loop-unit"));
            Assert.Contains(logLines, l => l.Contains("Map group: rec=r1 idx=-1/3 kind=none phase=none body=- span=[NaN,NaN]")
                && l.Contains("src=fallback:loop-unit skipped=0"));

            // A standing reason does not repeat on a timer: it prints only when it changes.
            now += 600;
            lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts { LoopUnit = true }, 100, 20);
            Assert.Single(Lines("Map group fallback: rec=r1 reason=loop-unit"));

            // A changed reason prints at once.
            a = lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts { Overlap = true }, 100, 21);
            Assert.Equal(MapGroupFallback.Overlap, a.Reason);
            Assert.Single(Lines("Map group fallback: rec=r1 reason=overlap"));
            Assert.Single(Lines("src=fallback:overlap"));

            // Back on the group: a profile line again.
            Assert.True(lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 100, 22).FromProfile);
            Assert.Single(Lines("Map group: rec=r1 idx=0/3"));

            // The same reason after a profile answer is a change again.
            lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts { Overlap = true }, 100, 23);
            Assert.Equal(2, Lines("Map group fallback: rec=r1 reason=overlap").Count);
        }

        // catches (7.1): the fallback line repeating a standing reason, or missing a change.
        [Theory]
        [InlineData(null, "loop-unit", true)]
        [InlineData("loop-unit", "loop-unit", false)]
        [InlineData("loop-unit", "overlap", true)]
        [InlineData("loop-unit", null, false)]
        [InlineData(null, null, false)]
        public void ShouldLogFallback_PrintsOnlyOnAReasonChange(string last, string reason, bool expected)
        {
            Assert.Equal(expected, MapGroupLookup.ShouldLogFallback(last, reason));
        }

        // catches (2.8 none answers): a recording no line holds answering anything but its
        // slice's reason, and a head past the line reading as a group.
        [Fact]
        public void Resolve_NoneSliceAndOutsideLine_NameTheirReasons()
        {
            FakeSource src = OneTree(out _);
            MapGroupLookup lookup = Lookup(src);
            MapGroupAnswer none = lookup.Resolve("debris", One("t1", "debris"), new MapGroupFrameFacts(), 100, 1);
            Assert.Equal("none:not-on-a-line", none.Reason);
            Assert.Equal("fallback:none:not-on-a-line", none.Src);
            Assert.Equal(0, none.GroupCount);
            Assert.Contains(logLines, l => l.Contains("Map group fallback: rec=debris reason=none:not-on-a-line"));

            MapGroupAnswer past = lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 9000, 2);
            Assert.Equal(MapGroupFallback.OutsideLine, past.Reason);
            MapGroupAnswer before = lookup.Resolve("r2", One("t1", "r2"), new MapGroupFrameFacts(), -10, 3);
            Assert.Equal(MapGroupFallback.BeforeLine, before.Reason);

            // No tree id: the none answer, never asked of the source (no build, no slice).
            int questions = src.Questions;
            MapGroupAnswer noTree = lookup.Resolve("x", One(null, "x"), new MapGroupFrameFacts(), 100, 4);
            Assert.False(noTree.FromProfile);
            Assert.Equal(MapGroupLookup.NoTreeReason, noTree.Reason);
            Assert.Equal("none:tree-not-committed", noTree.Reason);
            Assert.Equal("fallback:none:tree-not-committed", noTree.Src);
            Assert.Equal(MapGroupLookup.NoTreeReason,
                lookup.Resolve("x", One("", "x"), new MapGroupFrameFacts(), 100, 5).Reason);
            Assert.Equal(questions, src.Questions);
            Assert.Equal(1, src.Collects);
        }

        // catches (2.7, step 4): a cache-key move drawing today's window on the frames a tree
        // waits to be rebuilt (one tree per frame), so the window flips to today's and back for
        // up to one frame per tree ahead of it; the kept groups served once the tree is rebuilt,
        // or kept when the rebuilt tree has no line for the recording.
        [Fact]
        public void Invalidate_KeepsTheLastGroupsUntilTheTreeIsRebuilt()
        {
            var src = new FakeSource();
            src.Trees["tA"] = new List<RecordingSectionSlice> { Slice("a", ThreeGroupLine()) };
            src.Trees["tB"] = new List<RecordingSectionSlice> { Slice("b", ThreeGroupLine()) };
            MapGroupLookup lookup = Lookup(src);
            Assert.True(lookup.Resolve("a", One("tA", "a"), new MapGroupFrameFacts(), 2000, 1).FromProfile);
            MapGroupAnswer before = lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts(), 2000, 2);
            Assert.True(before.FromProfile);

            lookup.Invalidate();
            Assert.True(lookup.Resolve("a", One("tA", "a"), new MapGroupFrameFacts(), 2000, 3).FromProfile);
            // tA took this frame's build: b keeps the groups it was drawn from.
            MapGroupAnswer kept = lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts(), 2000, 3);
            Assert.True(kept.FromProfile);
            Assert.Same(before.Group, kept.Group);
            Assert.Equal(MapGroupLookup.ProfileSrc, kept.Src);
            // The kept answer still reads the per-frame fallback: a loop toggled now falls back.
            MapGroupAnswer looped = lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts { LoopUnit = true }, 2000, 3);
            Assert.Equal(MapGroupFallback.LoopUnit, looped.Reason);
            Assert.Single(Lines("Map group kept while its tree is rebuilt: rec=b"));
            Assert.Equal(3, src.Collects);

            // Next frame tB is rebuilt and answers with its own groups.
            MapGroupAnswer rebuilt = lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts(), 2000, 4);
            Assert.True(rebuilt.FromProfile);
            Assert.NotSame(before.Group, rebuilt.Group);
            Assert.Equal(4, src.Collects);

            // A rebuilt tree with no line for b drops the kept groups at once.
            lookup.Invalidate();
            src.Trees["tB"] = new List<RecordingSectionSlice>();
            lookup.Resolve("a", One("tA", "a"), new MapGroupFrameFacts(), 2000, 5);
            Assert.True(lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts(), 2000, 5).FromProfile);
            MapGroupAnswer gone = lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts(), 2000, 6);
            Assert.False(gone.FromProfile);
            Assert.Equal("none:not-on-a-line", gone.Reason);
            lookup.Invalidate();
            lookup.Resolve("a", One("tA", "a"), new MapGroupFrameFacts(), 2000, 7);
            Assert.Equal(MapGroupFallback.NotReady,
                lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts(), 2000, 7).Reason);
        }

        // catches (step 4): the kept groups (a draw input) depending on the log level, or a
        // lookup that formats a line on a frame that prints nothing.
        [Fact]
        public void Resolve_VerboseOff_KeepsTheSameAnswersAndPrintsNothing()
        {
            ParsekLog.VerboseOverrideForTesting = false;
            var src = new FakeSource();
            src.Trees["tA"] = new List<RecordingSectionSlice> { Slice("a", ThreeGroupLine()) };
            src.Trees["tB"] = new List<RecordingSectionSlice> { Slice("b", ThreeGroupLine()) };
            MapGroupLookup lookup = Lookup(src);
            lookup.Resolve("a", One("tA", "a"), new MapGroupFrameFacts(), 2000, 1);
            MapGroupAnswer before = lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts(), 2000, 2);
            lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts { Overlap = true }, 2000, 2);
            lookup.Invalidate();
            lookup.Resolve("a", One("tA", "a"), new MapGroupFrameFacts(), 2000, 3);
            Assert.Same(before.Group, lookup.Resolve("b", One("tB", "b"), new MapGroupFrameFacts(), 2000, 3).Group);
            Assert.Empty(logLines);
        }

        // catches (2.6): the head's member not asked first, or a later member on a line not
        // giving the group when the first has none.
        [Fact]
        public void Resolve_AsksCandidatesInOrder()
        {
            RecordingSectionLine line = ThreeGroupLine();
            RecordingSectionLine other = MapLineFixtures.Line(MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 0, 9000));
            var src = new FakeSource();
            src.Trees["t1"] = new List<RecordingSectionSlice> { Slice("head", line), Slice("next", other) };
            MapGroupLookup lookup = Lookup(src);

            var order = new List<MapGroupCandidate>
            {
                new MapGroupCandidate("t1", "head"), new MapGroupCandidate("t1", "next"),
            };
            Assert.Equal(3, lookup.Resolve("head", order, new MapGroupFrameFacts(), 100, 1).GroupCount);
            order.Reverse();
            Assert.Equal(1, lookup.Resolve("head", order, new MapGroupFrameFacts(), 100, 2).GroupCount);
            var debrisFirst = new List<MapGroupCandidate>
            {
                new MapGroupCandidate("t1", "debris"), new MapGroupCandidate("t1", "head"),
            };
            MapGroupAnswer a = lookup.Resolve("head", debrisFirst, new MapGroupFrameFacts(), 100, 3);
            Assert.True(a.FromProfile);
            Assert.Equal(3, a.GroupCount);
        }

        // catches (2.7): an invalidation that keeps serving the old groups, or never rebuilds.
        [Fact]
        public void Invalidate_RebuildsOnTheNextQuestion()
        {
            FakeSource src = OneTree(out _);
            MapGroupLookup lookup = Lookup(src);
            MapGroupAnswer first = lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 100, 1);
            lookup.Invalidate();
            Assert.Contains(logLines, l => l.Contains("Map groups invalidated: trees=1"));
            src.Trees["t1"] = new List<RecordingSectionSlice> { Slice("r1", ThreeGroupLine()) };
            MapGroupAnswer second = lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 100, 1);
            Assert.True(second.FromProfile);
            Assert.NotSame(first.Group, second.Group);
            Assert.Equal(2, src.Collects);
        }

        // catches: a line whose group build throws breaking the map's draw pass (the lookup
        // runs inside it); the line falls back with the none answer's build-failed reason.
        [Fact]
        public void Resolve_BuildThatThrows_FallsBackAndWarns()
        {
            RecordingSectionLine held = MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 8000, body: "Mun", first: MapLineFixtures.Held("Mun")));
            var src = new FakeSource();
            src.Trees["t1"] = new List<RecordingSectionSlice> { Slice("r1", held) };
            var lookup = new MapGroupLookup(src, name => throw new InvalidOperationException("no bodies"));
            MapGroupAnswer a = lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 100, 1);
            Assert.False(a.FromProfile);
            Assert.Equal("none:build-failed", a.Reason);
            Assert.Equal(MapGroupLookup.BuildFailedReason, a.Reason);
            Assert.Contains(logLines, l => l.Contains("[WARN][GhostMap]")
                && l.Contains("Map groups: build failed tree=t1 line=line InvalidOperationException: no bodies"));
            Assert.Contains(logLines, l => l.Contains("Map groups built: tree=t1 lines=1 recordings=1 groups=0 fallbackLines=1"));
            lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 100, 2);
            Assert.Equal(1, src.Collects);
        }

        // catches (7.1): a comma decimal in a pinned log token under a non-English culture.
        [Fact]
        public void LogLines_AreInvariantUnderAGermanCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                RecordingSectionLine line = MapLineFixtures.Line(
                    MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 0.25, 1000.75));
                var src = new FakeSource();
                src.Trees["t1"] = new List<RecordingSectionSlice> { Slice("r1", line) };
                MapGroupAnswer a = Lookup(src).Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 100, 1);
                Assert.Contains(logLines, l => l.Contains("span=[0.3,1000.8]") || l.Contains("span=[0.2,1000.8]"));
                Assert.Contains(logLines, l => l.Contains("Map groups built:") && l.Contains(" ms=")
                    && !l.Substring(l.IndexOf(" ms=", StringComparison.Ordinal)).Contains(","));
                string tokens = MapGroupLookup.FormatRenderRunTokens(a, MapGroupLookup.PieceOpen);
                Assert.DoesNotContain(",", tokens);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // catches (7.1): the Render run tokens losing a key, or a fallback printing a span.
        [Fact]
        public void FormatRenderRunTokens_ProfileAndFallback()
        {
            FakeSource src = OneTree(out _);
            MapGroupLookup lookup = Lookup(src);
            MapGroupAnswer a = lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 2000, 1);
            Assert.Equal(" group=Transfer groupStart=1000.0 groupEnd=5000.0 piece=open groupSrc=profile",
                MapGroupLookup.FormatRenderRunTokens(a, MapGroupLookup.PieceOpen));
            MapGroupAnswer f = lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts { Overlap = true }, 2000, 2);
            Assert.Equal(" group=none groupStart=NaN groupEnd=NaN piece=none groupSrc=fallback:overlap",
                MapGroupLookup.FormatRenderRunTokens(f, MapGroupLookup.PieceNone));
            Assert.Equal(" group=none groupStart=NaN groupEnd=NaN piece=none groupSrc=fallback:not-ready",
                MapGroupLookup.FormatRenderRunTokens(default(MapGroupAnswer), null));
        }

        // catches (2.5 piece=): a stay ellipse conic reading open, a falling conic in a stay
        // reading stay, or a head with no group reading anything but none.
        [Fact]
        public void PieceOf_StayOpenAndNone()
        {
            FakeSource src = OneTree(out RecordingSectionLine line);
            MapLineGroup[] g = MapLineFixtures.Groups(line);
            MapGroupLookup lookup = Lookup(src);
            Assert.Equal(MapGroupRule.Orbit, g[0].Rule);
            Assert.Equal(MapGroupLookup.PieceNone, lookup.PieceOf(null, false, default(OrbitSegment)));
            Assert.Equal(MapGroupLookup.PieceStay,
                lookup.PieceOf(g[0], true, MapLineFixtures.Conic(0, 400, 700000, 0.001)));
            Assert.Equal(MapGroupLookup.PieceOpen,
                lookup.PieceOf(g[0], true, MapLineFixtures.Conic(0, 400, 450000, 0.5)));
            Assert.Equal(MapGroupLookup.PieceOpen,
                lookup.PieceOf(g[0], true, MapLineFixtures.Conic(0, 400, 700000, 0.001, body: "NoSuchBody")));
            Assert.Equal(g[0].HasStayElements ? MapGroupLookup.PieceStay : MapGroupLookup.PieceOpen,
                lookup.PieceOf(g[0], false, default(OrbitSegment)));
            Assert.Equal(MapGroupLookup.PieceOpen, lookup.PieceOf(g[2], false, default(OrbitSegment)));
            Assert.Equal(MapGroupLookup.PieceOpen,
                new MapGroupLookup(src, null).PieceOf(g[0], true, MapLineFixtures.Conic(0, 400, 700000, 0.001)));
        }

        // catches: the section cache's tree collection missing a slice, or building a tree
        // again for the collection after a question built it.
        [Fact]
        public void SectionCache_CollectTree_AppendsEveryAnswerOnce()
        {
            int built = 0;
            RecordingSectionLine line = ThreeGroupLine();
            var cache = new RecordingSectionCache(id =>
            {
                built++;
                var map = new RecordingSectionMap(id);
                map.ByRecording["r1"] = Slice("r1", line);
                map.ByRecording["r2"] = Slice("r2", line);
                return map;
            });
            cache.Sync(new RecordingSectionCacheKey(1, 0, 0));
            Assert.Same(line, cache.ForRecording("t1", "r1").Line);
            var into = new List<RecordingSectionSlice>();
            cache.CollectTree("t1", into);
            Assert.Equal(new[] { "r1", "r2" }, into.Select(s => s.RecordingId).OrderBy(s => s).ToArray());
            Assert.Equal(1, built);
            cache.CollectTree("", into);
            cache.CollectTree("t1", null);
            Assert.Equal(2, into.Count);
            Assert.Equal(1, built);
        }

        private static GhostTrajectoryPolylineRenderer.RenderRunLogState RunState(string rec, MapGroupAnswer group)
            => new GhostTrajectoryPolylineRenderer.RenderRunLogState
            {
                RecordingId = rec, GhostPid = 4242, CurrentIndex = 1, RunStartUT = 100.25, StopUT = 900.75,
                Reason = default(ForwardRenderWindow.ForwardStopReason), RunLegs = 2, RunArcs = 3, DrawFrom = 120.5,
                Members = 2, Segs = 4, HeadUT = 150.05, Bridges = 1, BridgeLegs = 2, DrawStop = 800.95,
                Group = group, Piece = MapGroupLookup.PieceOpen,
            };

        // catches (step 3 cost, verbose is on by default): the Render run line formatted on
        // every frame for every run although the rate limit prints it once per 2 s; and the
        // suppressed count not reaching the line that prints.
        [Fact]
        public void RenderRunLine_IsFormattedOnlyOnAFrameThatPrints()
        {
            double now = 10;
            ParsekLog.ClockOverrideForTesting = () => now;
            int formats = 0;
            Func<GhostTrajectoryPolylineRenderer.RenderRunLogState, string> counting = s =>
            {
                formats++;
                return GhostTrajectoryPolylineRenderer.FormatRenderRunLine(s);
            };
            string key = ParsekLog.ComposeKey("GhostMap", "fwd-window.r1");
            GhostTrajectoryPolylineRenderer.RenderRunLogState st = RunState("r1", default(MapGroupAnswer));

            for (int i = 0; i < 50; i++)
            {
                GhostTrajectoryPolylineRenderer.LogRenderRun(key, st, counting);
                now += 0.02;
            }
            Assert.Equal(1, formats);
            now = 12.5;
            GhostTrajectoryPolylineRenderer.LogRenderRun(key, st, counting);
            Assert.Equal(2, formats);
            List<string> lines = Lines("Render run: rec=r1");
            Assert.Equal(2, lines.Count);
            Assert.Contains("[GhostMap]", lines[1]);
            Assert.EndsWith(" groupSrc=fallback:not-ready | suppressed=49", lines[1]);

            // Verbose off: never formatted.
            ParsekLog.VerboseOverrideForTesting = false;
            now = 100;
            GhostTrajectoryPolylineRenderer.LogRenderRun(key, st, counting);
            Assert.Equal(2, formats);
        }

        // catches: the lazy Render run line drifting from the eager one the lane pins read
        // (FRM-2, FW-23, RF-7M): it must be the same text, token for token.
        [Fact]
        public void RenderRunLine_IsTheEagerLineByteForByte()
        {
            FakeSource src = OneTree(out _);
            MapGroupAnswer a = Lookup(src).Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 2000, 1);
            GhostTrajectoryPolylineRenderer.RenderRunLogState s = RunState("r1", a);
            string eager = string.Format(CultureInfo.InvariantCulture,
                "Render run: rec={0} pid={1} curIdx={2} runStart={3:F1} stopUT={4:F1} reason={5} " +
                "runLegs+={6} runArcs+={7} drawFrom={8:F1} members={9} segs={10} headUT={11:F1} " +
                "bridges+={12} bridgeLegs={13} drawStop={14:F1}{15}",
                "r1", 4242u, 1, 100.25, 900.75, default(ForwardRenderWindow.ForwardStopReason), 2, 3, 120.5,
                2, 4, 150.05, 1, 2, 800.95, MapGroupLookup.FormatRenderRunTokens(a, MapGroupLookup.PieceOpen));
            Assert.Equal(eager, GhostTrajectoryPolylineRenderer.FormatRenderRunLine(s));
            Assert.EndsWith(" group=Transfer groupStart=1000.0 groupEnd=5000.0 piece=open groupSrc=profile",
                GhostTrajectoryPolylineRenderer.FormatRenderRunLine(s));
        }

        // catches: the piece test reading the live body facts (a Unity name string per read)
        // on every frame, or a cache that survives Invalidate.
        [Fact]
        public void PieceOf_ReadsEachBodysFactsOncePerLookup()
        {
            FakeSource src = OneTree(out RecordingSectionLine line);
            MapLineGroup[] g = MapLineFixtures.Groups(line);
            int reads = 0;
            var lookup = new MapGroupLookup(src, name =>
            {
                reads++;
                return RecordingOptimizer.StockBodyFacts(name);
            });
            OrbitSegment stay = MapLineFixtures.Conic(0, 400, 700000, 0.001);
            for (int i = 0; i < 5; i++)
                Assert.Equal(MapGroupLookup.PieceStay, lookup.PieceOf(g[0], true, stay));
            Assert.Equal(1, reads);
            lookup.Invalidate();
            Assert.Equal(MapGroupLookup.PieceStay, lookup.PieceOf(g[0], true, stay));
            Assert.Equal(2, reads);
        }
    }

    /// <summary>
    /// The overlap fact the forward pass reads every frame (design-map-lines-by-section.md 2.7,
    /// 2.8): <see cref="GhostMapPresence.IsStandaloneOverlapRecording"/> must answer exactly
    /// what <see cref="GhostMapPresence.IsOverlapRecording"/> answers with no loop unit, the
    /// auto-queue twin included.
    /// </summary>
    [Collection("Sequential")]
    public class MapGroupOverlapFactTests : IDisposable
    {
        public MapGroupOverlapFactTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekSettings.CurrentOverrideForTesting = null;
            ParsekLog.ResetTestOverrides();
        }

        private static Recording Loop(string id, double start, double end, LoopTimeUnit unit, double interval,
            bool loop = true, bool enabled = true)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, PlaybackEnabled = enabled, LoopPlayback = loop,
                LoopTimeUnit = unit, LoopIntervalSeconds = interval,
            };
            rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Kerbin" });
            return rec;
        }

        private static void AssertTwin(List<Recording> committed, ref int overlaps, ref int clear)
        {
            for (int i = -1; i <= committed.Count; i++)
            {
                for (int r = 0; r < committed.Count; r++)
                {
                    bool expected = GhostMapPresence.IsOverlapRecording(
                        committed[r], i, committed, GhostPlaybackLogic.LoopUnitSet.Empty);
                    bool actual = GhostMapPresence.IsStandaloneOverlapRecording(committed[r], i, committed);
                    Assert.True(expected == actual, string.Format(CultureInfo.InvariantCulture,
                        "rec={0} idx={1} queue={2}: predicate {3}, twin {4}", committed[r].RecordingId, i,
                        committed.Count(GhostPlaybackLogic.ShouldUseGlobalAutoLaunchQueue), expected, actual));
                    if (expected) overlaps++; else clear++;
                }
            }
        }

        // catches (C7, step 4): the per-frame overlap fact differing from the predicate the map
        // presence sweep reads (a recording drawn with its group while the sweep draws it as
        // overlap copies, or the reverse): the auto-queue cadence (gap times queue size), a
        // recording out of the queue, an index naming another recording or out of range.
        [Fact]
        public void Twin_AnswersLikeThePredicate()
        {
            int overlaps = 0, clear = 0;
            foreach (double gap in new[] { double.NaN, 30.0, 45.0 })
            {
                ParsekSettings.CurrentOverrideForTesting = double.IsNaN(gap)
                    ? null : new ParsekSettings { autoLoopIntervalSeconds = (float)gap };
                for (int queued = 1; queued <= 8; queued++)
                {
                    var committed = new List<Recording>();
                    for (int q = 0; q < queued; q++)
                        committed.Add(Loop("auto" + q, 1000 + q, 1200 + q, LoopTimeUnit.Auto, 0));
                    committed.Add(Loop("sec-overlap", 0, 300, LoopTimeUnit.Sec, 30));
                    committed.Add(Loop("sec-clear", 0, 300, LoopTimeUnit.Sec, 500));
                    committed.Add(Loop("auto-disabled", 0, 300, LoopTimeUnit.Auto, 0, enabled: false));
                    committed.Add(Loop("auto-unlooped", 0, 300, LoopTimeUnit.Auto, 0, loop: false));
                    committed.Add(Loop("auto-short", 0, 0.5, LoopTimeUnit.Auto, 0));
                    AssertTwin(committed, ref overlaps, ref clear);
                }
            }
            Assert.True(overlaps > 0 && clear > 0, "overlaps=" + overlaps + " clear=" + clear);
            Assert.False(GhostMapPresence.IsStandaloneOverlapRecording(null, 0, new List<Recording>()));
            Recording lone = Loop("lone", 0, 300, LoopTimeUnit.Auto, 0);
            Assert.Equal(GhostMapPresence.IsOverlapRecording(lone, 0, null, GhostPlaybackLogic.LoopUnitSet.Empty),
                GhostMapPresence.IsStandaloneOverlapRecording(lone, 0, null));
        }

        // catches (C7): a queue that grows past the overlap edge read late. With a 30 s gap a
        // 200 s loop overlaps while the queue launches it within 200 s (six members) and not
        // from seven on; the answer follows the list it is given, every call.
        [Fact]
        public void AutoQueue_FlipsWithTheQueueSizeOnTheSameCall()
        {
            var committed = new List<Recording>();
            for (int q = 0; q < 6; q++) committed.Add(Loop("auto" + q, 1000, 1200, LoopTimeUnit.Auto, 0));
            Assert.True(GhostMapPresence.IsStandaloneOverlapRecording(committed[0], 0, committed));
            committed.Add(Loop("auto6", 1000, 1200, LoopTimeUnit.Auto, 0));
            Assert.False(GhostMapPresence.IsStandaloneOverlapRecording(committed[0], 0, committed));
            committed[6].LoopPlayback = false;
            Assert.True(GhostMapPresence.IsStandaloneOverlapRecording(committed[0], 0, committed));
            committed[0].LoopPlayback = false;
            Assert.False(GhostMapPresence.IsStandaloneOverlapRecording(committed[0], 0, committed));
        }
    }

    /// <summary>
    /// Step 4 (design-map-lines-by-section.md 3.1, 3.6, 7.4): the head's group reaches the draw
    /// ONLY through the named pure functions. In the forward pass the lookup follows the
    /// before-data return and precedes the window, the window is
    /// <c>DecideForwardRunWindow</c>'s (which alone reads today's early-return reasons and calls
    /// <c>KeepsForwardRun</c> / <c>ResolveMapDrawWindow</c>), every later draw reads that window,
    /// the seam bridges get its stop, and the one verbose read is the log tail's return after
    /// the last draw. The lookup is read on every frame, its helper writes no draw state, the
    /// overlap fact is read every frame without allocating, the lookup's own log lines format
    /// nothing unless verbose is on, and no production file but <c>MapLineGroups.cs</c> names
    /// the draw decisions of 3.2 to 3.4 (steps 5 to 7). The checker runs on the real sources
    /// and, mutated, must red. It pins WHERE the window is decided, not what the no-group pair
    /// computes: C8 (no group draws today's window) is held by the behaviour cells
    /// <c>MapGroupForwardRunWindowTests.NoGroup_IsTodaysWindowForEveryReason</c>,
    /// <c>GhostTrajectoryPolylineBuildTests.RunDrawWindow_GroupedTransfer_DrawsTheTransferArcFromTheBurnStart</c>,
    /// <c>GhostTrajectoryPolylineBuildTests.IsBridgeConicOutsideDrawWindow_GroupEnd_ArmsTheBurnToArcBridge</c>
    /// and <c>MissionProfileSectionsMapTests.Step4_Frm2Preset_GroupedWindowIsTodays</c> (each reds
    /// when the no-group stop is replaced by <c>window.StopUT</c>, which this gate passes).
    /// </summary>
    public class MapGroupDrawGateTests
    {
        private const string RendererDir = "Display";
        private const string RendererMain = "Display/GhostTrajectoryPolylineRenderer.cs";
        private const string ForwardArcsFile = "Display/GhostTrajectoryPolylineRenderer.ForwardArcs.cs";
        private const string LookupFile = "Display/MapGroupLookup.cs";
        private const string LegDrawFile = "Display/GhostTrajectoryPolylineRenderer.LegDraw.cs";
        private const string TracedPathFile = "MapRender/TracedPathTreatment.cs";
        private const string RunLegClip = "DecideRunLegClip";
        private const string HeadLegClips = "ApplyHeadLegClips";
        private const string LegDrawWindow = "ResolveLegDrawWindow";
        private const string ForwardSig = "private void DecideForwardWindowForRecording(";
        private const string DrawHelper = "ResolveMapGroupForDraw";
        private const string PieceHelper = "MapGroupPieceForLog";
        private const string LoopFacts = "ResolveRunLoopFacts";
        private const string Decision = "DecideForwardRunWindow";
        private const string VerboseRead = "IsVerboseEnabled";
        private const string StockStay = "StockLineFullAtHead";
        private const string StockStayDecision = "DecideStockLineFullAtHead";
        private const string ArcAnswer = "GetRunArcAnswer";
        private const string ArcAnswerRead = "ReadRunArcAnswer";
        private const string ArcPlan = "DecideGhostArcDraw";
        private const string ArcFacts = "ReadArcPidFacts";
        private const string BridgeSide = "IsBridgeLegSideDrawn";
        private const string ArcPatchFile = "Patches/GhostOrbitLinePatch.cs";
        private const string StayEllipseDecision = "DecideStayEllipse";
        private const string StayEllipseEnqueue = "EnqueueStayEllipse";
        private const string ArcDrawStart = "DecideForwardArcDrawStart";
        private const string LinePieces = "TakeLinePieces";
        private const string LegInSpace = "DecideLegInSpace";

        // Every read of the run's group in the forward pass but its declaration and the log
        // tail (step 7): the context each starts and how often. The leg-less return and its
        // log; the stay test, the stay ellipse and the window decision (the three decisions);
        // the forward arcs' head clip (grouped or not); the stay ellipse's cache key and its
        // refusal log.
        private static readonly KeyValuePair<string, int>[] MapGroupReads =
        {
            new KeyValuePair<string, int>("mapGroup.Group == null)", 1),
            new KeyValuePair<string, int>("mapGroup);", 1),
            new KeyValuePair<string, int>("mapGroup.Group, headUT, drawFrame,\n                    leglessEntry ? int.MaxValue : recordingIndex, out StayStockRead stayRead);", 1),
            new KeyValuePair<string, int>("mapGroup.Group, windowSegs, headUT, stayRead, stayBodyFacts,\n                        stayInitialRotation);", 1),
            new KeyValuePair<string, int>("mapGroup.Group, windowSegs, headUT, chainDataEndUT, surface,", 1),
            new KeyValuePair<string, int>("mapGroup.Group != null, fset.arcs[a].sampleUTs, headUT);", 1),
            // The line's pieces ahead (2.6), taken before the stay test and the window decision.
            new KeyValuePair<string, int>("mapGroup, headUT, currentUT, committed, loopUnits,\n                        ref windowSegs, ref window, ref chainDataEndUT))", 1),
            new KeyValuePair<string, int>("mapGroup.Group, stayPlan);", 2),
        };

        // The draw decisions of steps 5 to 7: only their own file names them.
        private static readonly string[] LaterDrawDecisions =
        {
            "ResolveLegClip(", "ResolveArcClip(", "DrawStopUT(", "GroupDrawStopUT(", "ResolveLegDrawIndexRange(",
            "ForwardArcSampleIndex(", "UnknownShapeStayDrawStopUT(", "AirPassDrawStopUT(",
        };

        // The step 5 decisions (3.2) and the one method of their own file's partner that may
        // name each: the leg clip only in the run's clip, the drawn index range only in the
        // leg draw's window.
        private static readonly Dictionary<string, KeyValuePair<string, string>> LegClipCallers =
            new Dictionary<string, KeyValuePair<string, string>>(StringComparer.Ordinal)
            {
                ["ResolveLegClip("] = new KeyValuePair<string, string>(ForwardArcsFile, RunLegClip),
                ["ResolveLegDrawIndexRange("] = new KeyValuePair<string, string>(LegDrawFile, LegDrawWindow),
                ["ForwardArcSampleIndex("] = new KeyValuePair<string, string>(ForwardArcsFile, ArcDrawStart),
            };

        // The files that declare the lookup's owners (LookupOwners): no mutable static, so the
        // answer cannot leave the lookup through one (the IL walk allows only their instance
        // fields).
        private static readonly string[] LookupOwnerFiles =
        {
            LookupFile, "Display/MapLineGroups.cs", "Missions/RecordingSections.cs", "Recording/RecordingSectionTypes.cs",
        };

        private static readonly Regex MutableStatic = new Regex(
            @"(?<![A-Za-z0-9_])static\s+(?!readonly\b|class\b|extern\b|void\b|partial\b|async\b)"
            + @"(?:volatile\s+)?[A-Za-z_][\w<>\[\],.?\s]*?\s+([A-Za-z_]\w*)\s*(?:=(?!>)|;)");

        // The step 4 decisions: named once each, inside DecideForwardRunWindow.
        private static readonly string[] WindowDecisions = { "KeepsForwardRun(", "ResolveMapDrawWindow(" };

        // Today's early-return reasons and window functions: only DecideForwardRunWindow reads them.
        private static readonly string[] TodaysWindowReads =
        {
            "HasForwardRange", "IconOnClosedOrbit", "NoCurrentElement", "ResolveDrawFromUT(", "ResolveDrawStopUT(",
        };

        // The forward body's markers, in the order they must appear.
        private static readonly string[] OrderedMarkers =
        {
            "ForwardRenderWindow.ComputeForwardWindow(",
            "if (window.Reason == ForwardRenderWindow.ForwardStopReason.BeforeDataStart)",
            "MapGroupAnswer mapGroup = ResolveMapGroupForDraw(",
            "if (leglessEntry && mapGroup.Group == null)",
            "if (!TakeLinePieces(rec, mapGroup, headUT, currentUT, committed, loopUnits,",
            "bool stockLineFull = StockLineFullAtHead(mapGroup.Group, headUT, drawFrame,\n                    leglessEntry ? int.MaxValue : recordingIndex, out StayStockRead stayRead);",
            "StayEllipsePlan stayPlan = boundaryOverlapSecondary",
            "ForwardRunWindow runWindow = DecideForwardRunWindow(",
            "if (!runWindow.Draw)",
            "double winStart = runWindow.From;",
            "double winStop = runWindow.Stop;",
            "winStop = ClampChainDataEndForDescentTransfer(",
            "StockLinePid = stayRead.StockLinePid, StaySma = stayRead.StaySma,",
            "MapLegClip fwdClip = DecideRunLegClip(runWindow, false, leg.startUT, leg.endUT, headUT);",
            "pendingDraws.Add(",
            "pendingForwardArcs.Add(",
            "if (stayPlan.Draw)\n                    " + StayEllipseEnqueue + "(",
            "int bridgesArmed = DecideSeamBridges(scene, surface, drawFrame, headUT, winStop);",
            "if (!ParsekLog.IsVerboseEnabled) return;",
            "string mapGroupPiece = MapGroupPieceForLog(mapGroup, windowSegs, headUT);",
            "LogRenderRun(RenderRunLogKey(",
        };

        private static string SourceRoot()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string dir = Path.Combine(root, "Source", "Parsek");
            Assert.True(Directory.Exists(dir), "Source dir not found at " + dir);
            return dir;
        }

        // The production tree does not change while the suite runs, so the comment-stripped
        // files are read once per process; each caller gets its own dictionary over the same
        // strings, so the per-file results cached by text identity below are reused.
        private static readonly object ProductionSourcesLock = new object();
        private static Dictionary<string, string> productionSourcesOnce;

        /// <summary>Every production .cs file, comment-stripped, keyed by its path under Source/Parsek.</summary>
        private static Dictionary<string, string> ProductionSources()
        {
            lock (ProductionSourcesLock)
            {
                if (productionSourcesOnce == null) productionSourcesOnce = ProductionSources(SourceRoot());
                return new Dictionary<string, string>(productionSourcesOnce, StringComparer.Ordinal);
            }
        }

        // The stripped form of a file's LF text. A second copy of the tree whose file reads back
        // as the same text (the CRLF copy below) gets the first copy's stripped instance: the
        // strip is a function of the text, and the per-text results below are kept by instance.
        private static readonly Dictionary<string, KeyValuePair<string, string>> StrippedByFile =
            new Dictionary<string, KeyValuePair<string, string>>(StringComparer.Ordinal);

        private static string StrippedOf(string rel, string text)
        {
            lock (StrippedByFile)
            {
                if (StrippedByFile.TryGetValue(rel, out KeyValuePair<string, string> known)
                    && string.Equals(known.Key, text, StringComparison.Ordinal))
                    return known.Value;
                string stripped = SourceScanText.StripCSharpComments(text);
                if (known.Key == null) StrippedByFile[rel] = new KeyValuePair<string, string>(text, stripped);
                return stripped;
            }
        }

        /// <summary>Every .cs file under <paramref name="dir"/> (bin/ and obj/ left out), read as
        /// the gate reads a checkout (LF text, comment-stripped), keyed by its relative path.</summary>
        private static Dictionary<string, string> ProductionSources(string dir)
        {
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string path in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(dir.Length + 1).Replace(Path.DirectorySeparatorChar, '/');
                if (rel.StartsWith("bin/", StringComparison.Ordinal) || rel.StartsWith("obj/", StringComparison.Ordinal))
                    continue;
                files[rel] = StrippedOf(rel, SourceScanText.ReadSourceText(path));
            }
            Assert.True(files.ContainsKey(RendererMain), "renderer not found");
            Assert.True(files.ContainsKey(ForwardArcsFile), "forward arcs partial not found");
            Assert.True(files.ContainsKey(LookupFile), "lookup not found");
            return files;
        }

        // The checker runs once per mutation (Checker_RedsOnEachMutation_*) over the whole tree,
        // and a mutation changes one file. Every result below is a pure function of its input
        // text, so it is cached by the text's identity (a file a mutation left alone is the same
        // string instance; the renderer class is joined again only when one of its files
        // changed, see Joined), so an unchanged text keeps its masked instance and with it the
        // method lookups cached on that instance.
        private sealed class Verdicts
        {
            internal readonly Dictionary<string, List<string>> ByKey = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, Verdicts> FileVerdicts =
            new System.Runtime.CompilerServices.ConditionalWeakTable<string, Verdicts>();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, Verdicts> ArcFileVerdicts =
            new System.Runtime.CompilerServices.ConditionalWeakTable<string, Verdicts>();

        private static List<string> PerFile(System.Runtime.CompilerServices.ConditionalWeakTable<string, Verdicts> table,
            string key, string text, Func<KeyValuePair<string, string>, List<string>> verdict)
        {
            Verdicts v = table.GetValue(text, _ => new Verdicts());
            lock (v)
            {
                if (!v.ByKey.TryGetValue(key, out List<string> found))
                {
                    found = verdict(new KeyValuePair<string, string>(key, text));
                    v.ByKey[key] = found;
                }
                return found;
            }
        }

        // The LF form of a text, by its identity; a text without a CR is its own LF form, so a
        // file a mutation left alone keeps its instance and with it the per-file verdicts.
        private sealed class NormalForm { internal string Text; }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, NormalForm> NormalForms =
            new System.Runtime.CompilerServices.ConditionalWeakTable<string, NormalForm>();

        private static string Normalized(string text)
            => NormalForms.GetValue(text, t => new NormalForm
            {
                Text = t.IndexOf('\r') >= 0 ? SourceScanText.NormalizeLineEndings(t) : t,
            }).Text;

        // The masked form of a text, by its identity.
        private sealed class MaskedForm { internal string Text; }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, MaskedForm> MaskedForms =
            new System.Runtime.CompilerServices.ConditionalWeakTable<string, MaskedForm>();

        /// <summary><see cref="SourceScanText.StripCommentsAndMaskLiterals"/>, computed once per
        /// text instance.</summary>
        private static string Masked(string text)
            => MaskedForms.GetValue(text, t => new MaskedForm { Text = SourceScanText.StripCommentsAndMaskLiterals(t) }).Text;

        // The renderer class (its files joined in path order) and its masked form, by the
        // identity of the joined files: a check whose mutation is in another file gets the
        // instances of the last check that joined the same files. Bounded: a mutated join is
        // seen once.
        private sealed class JoinedClass
        {
            internal string[] Parts;
            internal string Text;
            internal string MaskedText;
        }

        private const int JoinedClassLimit = 4;
        private static readonly List<JoinedClass> JoinedClasses = new List<JoinedClass>();

        private static JoinedClass Joined(string[] parts)
        {
            lock (JoinedClasses)
            {
                foreach (JoinedClass j in JoinedClasses)
                {
                    if (j.Parts.Length != parts.Length) continue;
                    bool same = true;
                    for (int k = 0; k < parts.Length && same; k++) same = ReferenceEquals(j.Parts[k], parts[k]);
                    if (same) return j;
                }
                string text = string.Concat(parts);
                var made = new JoinedClass { Parts = parts, Text = text, MaskedText = Masked(text) };
                JoinedClasses.Insert(0, made);
                if (JoinedClasses.Count > JoinedClassLimit) JoinedClasses.RemoveAt(JoinedClasses.Count - 1);
                return made;
            }
        }

        // MethodBody / MethodParameters answers per masked text instance and name (null kept).
        private sealed class MethodAnswers
        {
            internal readonly Dictionary<string, string> Bodies = new Dictionary<string, string>(StringComparer.Ordinal);
            internal readonly Dictionary<string, string> Parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, MethodAnswers> MethodAnswersByText =
            new System.Runtime.CompilerServices.ConditionalWeakTable<string, MethodAnswers>();

        private static int Count(string text, string needle)
        {
            int n = 0;
            for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0;
                 i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
                n++;
            return n;
        }

        private static bool IsAsciiWordChar(char c)
            => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';

        // Words and MemberReads count what their regexes count (kept below as the reference for
        // a word that is not a plain identifier), by an ordinal scan: the regex interpreter took
        // most of a check over the renderer class.
        private static int Words(string text, string word)
        {
            if (!Identifier.IsMatch(word))
                return Regex.Matches(text, @"(?<![A-Za-z0-9_])" + Regex.Escape(word) + @"(?![A-Za-z0-9_])").Count;
            // An identifier bounded on both sides cannot overlap another such match.
            int n = 0;
            for (int i = text.IndexOf(word, StringComparison.Ordinal); i >= 0;
                 i = text.IndexOf(word, i + 1, StringComparison.Ordinal))
            {
                int end = i + word.Length;
                if ((i == 0 || !IsAsciiWordChar(text[i - 1])) && (end >= text.Length || !IsAsciiWordChar(text[end])))
                    n++;
            }
            return n;
        }

        private static int MemberReads(string text, string member)
        {
            if (!Identifier.IsMatch(member))
                return Regex.Matches(text, @"\.\s*" + member + @"(?![A-Za-z0-9_])").Count;
            // A match starts at a '.', which the member and the white space after the dot do
            // not contain, so matches never overlap.
            int n = 0;
            for (int dot = text.IndexOf('.'); dot >= 0; dot = text.IndexOf('.', dot + 1))
            {
                int k = dot + 1;
                while (k < text.Length && char.IsWhiteSpace(text[k])) k++;
                if (k + member.Length > text.Length || string.CompareOrdinal(text, k, member, 0, member.Length) != 0) continue;
                int end = k + member.Length;
                if (end >= text.Length || !IsAsciiWordChar(text[end])) n++;
            }
            return n;
        }

        /// <summary>The gate. Returns every violation; empty means the group reaches the draw
        /// only through the named functions.</summary>
        internal static List<string> Check(IReadOnlyDictionary<string, string> input)
        {
            var bad = new List<string>();
            // The anchors below are LF text; a CRLF checkout reads the same.
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> kv in input)
                files[kv.Key] = Normalized(kv.Value);
            string renderer = files[RendererMain];
            JoinedClass joined = Joined(files
                .Where(kv => kv.Key.StartsWith(RendererDir + "/GhostTrajectoryPolylineRenderer", StringComparison.Ordinal))
                .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value).ToArray());
            string rendererClass = joined.Text;
            string maskedClass = joined.MaskedText;

            int sig = renderer.IndexOf(ForwardSig, StringComparison.Ordinal);
            if (sig < 0) { bad.Add("forward pass not found"); return bad; }
            string masked = Masked(renderer);
            int open = masked.IndexOf('{', sig);
            string maskedBody = SourceScanText.BraceMatchedBlock(masked, open);
            string body = renderer.Substring(open, maskedBody.Length);

            // 1. Order: the before-data return, the lookup, the window, then every draw; the
            // bridges get the window's stop; the verbose return and the piece come after them.
            int last = -1;
            string lastMarker = "(start)";
            foreach (string m in OrderedMarkers)
            {
                int at = body.IndexOf(m, StringComparison.Ordinal);
                if (at < 0) { bad.Add("forward pass lost a marker: " + m); continue; }
                if (at < last) bad.Add("order: " + m + " before " + lastMarker);
                last = at;
                lastMarker = m;
            }
            int resolveAt = body.IndexOf("MapGroupAnswer mapGroup = ResolveMapGroupForDraw(", StringComparison.Ordinal);
            int noDrawAt = body.IndexOf("if (!runWindow.Draw)", StringComparison.Ordinal);
            int gateAt = body.IndexOf("if (!ParsekLog.IsVerboseEnabled) return;", StringComparison.Ordinal);

            // 2. The answer reaches the draw only through the named decisions (step 7): the
            // leg-less return, the stay test, the stay ellipse and the window decision before the
            // no-draw return; after it the forward arcs' head clip and the stay ellipse's key and
            // refusal log; the log tail's two reads.
            if (Words(maskedClass, "mapGroup") != 12)
                bad.Add("mapGroup: expected the declaration, the leg-less return and its log, the line's pieces ahead, the stay test, the stay ellipse, the window decision, the arcs' head clip, the stay ellipse's key and refusal log and two log reads, got "
                    + Words(maskedClass, "mapGroup"));
            foreach (KeyValuePair<string, int> read in MapGroupReads)
                if (Count(maskedBody, read.Key) != read.Value)
                    bad.Add("mapGroup: expected " + read.Value + " read(s) as " + read.Key);
            if (Count(body, "surface,\n                    stockLineFull || stayPlan.Draw);") != 1
                || Words(maskedBody, "stockLineFull") != 2)
                bad.Add(StockStay + " must be the window decision's last argument, on the run's group, with the stay ellipse");
            // The one stay decision (3.3, step 6 fix-up): the stay test's read is stored with the
            // run answer and feeds the stay ellipse (3.5), nothing else.
            if (Words(maskedBody, "stayRead") != 7
                || Count(body, "StockLinePid = stayRead.StockLinePid, StaySma = stayRead.StaySma,\n                                StayEcc = stayRead.StayEcc,") != 1
                || Count(maskedBody, "stayRead.MemberId ?? rec.RecordingId") != 2)
                bad.Add("stockLinePid: expected the stay test's read stored with the run answer, the stay ellipse's decision and its member only");
            if (Words(maskedBody, "stayPlan") != 9 || Count(maskedBody, StayEllipseDecision + "(") != 1
                || Count(maskedClass, StayEllipseDecision + "(") != 2
                || Count(maskedClass, StayEllipseEnqueue + "(") != 2
                || Count(maskedBody, "runWindow.StayEllipse && stayPlan.HasStayOrbit, stayPlan.StayOrbit);") != 1)
                bad.Add("stayPlan: expected one stay ellipse decision, read by the window decision, the arc selection, its refusal log and its one enqueue");
            if (Count(maskedClass, ArcDrawStart + "(") != 2 || Count(maskedBody, "drawStartIndex = drawStart,") != 1)
                bad.Add(ArcDrawStart + ": expected one definition and one call, the forward arcs' draw start");
            if (Words(maskedBody, "leglessEntry") != 2 || Words(maskedClass, "leglessEntry") != 4)
                bad.Add("leglessEntry: expected the parameter, the leg-less call and two reads (the fallback return, the stay test's walked-through index)");
            if (!Regex.IsMatch(maskedBody,
                    @"if \(leglessEntry && mapGroup\.Group == null\)\s*\{\s*LogLeglessFallback\(rec\.RecordingId, mapGroup\);\s*return;\s*\}"))
                bad.Add("leglessEntry: on a fallback the leg-less entry must log and return before anything is stored or drawn");
            // Every sampled forward arc carries the UTs of its samples, taken once at sampling
            // (3.4), and a stay ellipse is counted apart from the run arcs (stays=, 7.1).
            if (Count(maskedClass, "FillArcSampleUTs(") != 2
                || !Regex.IsMatch(maskedClass,
                    @"if \(!FillArcSampleUTs\(res\.FromE, res\.ToE, seg\.eccentricity, orbit\.meanMotion,\s*seg\.startUT, sampleUTs, cnt\)\)\s*sampleUTs = null;")
                || Count(maskedClass, "sampleUTs = sampleUTs,") != 1)
                bad.Add("FillArcSampleUTs: expected one definition and one call, at sampling, stored on the arc");
            if (Count(maskedClass, "if (ArcSpansARevolution(seg.eccentricity, orbit.meanMotion, seg.startUT, seg.endUT))\n                        sampleUTs = null;") != 1)
                bad.Add("ArcSpansARevolution: a conic stored over a revolution must draw whole (no sample UTs)");
            if (Regex.Matches(maskedClass, @"if \(fset\.hasStayKey\) stayEllipsesDrawn\+\+;\s*else fwdArcsDrawn\+\+;").Count != 1
                || Count(maskedClass, "hasStayKey = true,") != 1 || Words(maskedClass, "stayEllipsesDrawn") != 3
                // The log line reads it inside an interpolated string, which the mask blanks.
                || Count(rendererClass, " stays={stayEllipsesDrawn}\"") != 1)
                bad.Add("stayEllipsesDrawn: a stay ellipse must be counted apart from the run arcs (stays=)");
            foreach (Match m in Regex.Matches(maskedBody, @"(?<![A-Za-z0-9_])mapGroup(?![A-Za-z0-9_])"))
            {
                bool declaration = m.Index >= 15
                    && maskedBody.Substring(m.Index - 15, 15) == "MapGroupAnswer ";
                string rest = maskedBody.Substring(m.Index);
                bool named = MapGroupReads.Any(r => rest.StartsWith(r.Key, StringComparison.Ordinal));
                bool decision = rest.StartsWith(MapGroupReads[2].Key, StringComparison.Ordinal)
                    || rest.StartsWith(MapGroupReads[3].Key, StringComparison.Ordinal)
                    || rest.StartsWith(MapGroupReads[4].Key, StringComparison.Ordinal)
                    || rest.StartsWith(MapGroupReads[0].Key, StringComparison.Ordinal)
                    || rest.StartsWith(MapGroupReads[1].Key, StringComparison.Ordinal)
                    || rest.StartsWith(MapGroupReads[6].Key, StringComparison.Ordinal);
                bool logTail = gateAt >= 0 && m.Index > gateAt;
                if (!declaration && !named && !logTail)
                    bad.Add("mapGroup read outside the named decisions and the log tail at forward-body offset " + m.Index);
                else if (decision && !(resolveAt >= 0 && m.Index > resolveAt && noDrawAt > m.Index))
                    bad.Add("mapGroup decision read outside the window decision's span at forward-body offset " + m.Index);
            }
            // The head leg's bridge candidate is built in AddHeadLegBridgeCandidate, which
            // takes the run answer as a parameter: one pass-through argument and one parameter.
            if (Words(maskedClass, "runWindow") != 11
                || Count(maskedClass, "DecideLegInSpace(\n                                runWindow, legAnchorSegs ?? member.rec.OrbitSegments, leg.bodyName, leg.startUT, leg.endUT);") != 1
                || Count(maskedClass, "headUT, loopUnits, runWindow,") != 1
                || Count(maskedClass, "GhostPlaybackLogic.LoopUnitSet loopUnits, ForwardRunWindow runWindow,") != 1
                || Count(maskedClass, "runWindow.Draw") != 1 || Count(maskedClass, "runWindow.From") != 1
                || Count(maskedClass, "runWindow.Stop") != 1
                || Count(maskedClass, RunLegClip + "(runWindow, false,") != 1
                || Count(maskedClass, RunLegClip + "(runWindow, true, hl.startUT, hl.endUT, headUT)") != 1
                || Count(maskedClass, "Window = runWindow,") != 1
                || Count(maskedClass, "runWindow.StayEllipse") != 1)
                bad.Add("runWindow: expected the declaration, one read each of Draw, From, Stop and StayEllipse (the arc selection), the forward legs' clip, the head leg's bridge clip (passed once to AddHeadLegBridgeCandidate), the forward legs' in-space test and the stored run answer");

            // 3. The window is assigned once, from the decision; only the C4 clamp narrows it.
            int winStartWrites = Regex.Matches(maskedClass, @"(?<![A-Za-z0-9_])winStart\s*=(?!=)").Count;
            int winStopWrites = Regex.Matches(maskedClass, @"(?<![A-Za-z0-9_])winStop\s*=(?!=)").Count;
            if (winStartWrites != 1 || winStopWrites != 2
                || Count(maskedClass, "winStop = ClampChainDataEndForDescentTransfer(") != 1)
                bad.Add("draw window written outside the decision and the C4 clamp: winStart=" + winStartWrites
                    + " winStop=" + winStopWrites);

            // 4. Today's early returns and window functions: read only by the decision.
            string decisionBody = MethodBody(maskedClass, Decision);
            if (decisionBody == null) bad.Add("decision not found: " + Decision);
            else
            {
                foreach (string t in TodaysWindowReads)
                    if (Count(maskedClass, t) - Count(decisionBody, t) != (t == "ResolveDrawStopUT(" ? 1 : 0))
                        bad.Add("today's window read outside " + Decision + ": " + t);
                foreach (string d in WindowDecisions)
                    if (Count(decisionBody, "MapLineGroups." + d) != 1)
                        bad.Add(Decision + " must call MapLineGroups." + d + " once");
                foreach (Match m in Regex.Matches(decisionBody, @"MapLineGroups\.([A-Za-z_]\w*)"))
                    if (!WindowDecisions.Contains(m.Groups[1].Value + "("))
                        bad.Add(Decision + " calls another group function: " + m.Groups[1].Value);
                if (Count(decisionBody, "BeforeDataStart") != 1)
                    bad.Add(Decision + " lost the before-data skip");
            }
            if (Count(maskedClass, Decision + "(") != 2)
                bad.Add(Decision + ": expected one definition and one call");

            // 5. The lookup is read on every frame: one verbose read in the renderer, the log
            // tail's return, after the last draw.
            if (Count(maskedClass, VerboseRead) != 1)
                bad.Add("verbose read in the renderer: expected one (the forward log tail), got "
                    + Count(maskedClass, VerboseRead));
            if (Count(rendererClass, "frameMapGroupLookup = tsCtl.CurrentMapGroupLookup;") != 1
                || Count(rendererClass, "frameMapGroupLookup = flCtl.CurrentMapGroupLookup;") != 1
                || Count(maskedClass, "frameMapGroupLookup") != 5)
                bad.Add("frameMapGroupLookup: expected the field, two unconditional frame assignments and two helper reads");

            // 6. The answer's group is read by the window decision's argument and the token
            // formatter, and inside the two helpers; the piece only by the formatter.
            string drawHelper = MethodBody(maskedClass, DrawHelper) ?? "";
            string pieceHelper = MethodBody(maskedClass, PieceHelper) ?? "";
            string runLegClip = MethodBody(maskedClass, RunLegClip) ?? "";
            string arcAnswer = MethodBody(maskedClass, ArcAnswerRead) ?? "";
            if (MemberReads(runLegClip, "Group") != 1)
                bad.Add(RunLegClip + " must read the run answer's group once");
            if (MemberReads(arcAnswer, "Group") != 1)
                bad.Add(ArcAnswerRead + " must read the stored answer's group once");
            // The line's pieces ahead (2.6): asked once, on a group only, up to the group's end; and the
            // in-space test (3.8) reads the run answer's group in its one definition.
            string linePieces = MethodBody(maskedClass, LinePieces) ?? "";
            string legInSpace = MethodBody(maskedClass, LegInSpace) ?? "";
            if (Count(maskedClass, LinePieces + "(") != 2 || MemberReads(linePieces, "Group") != 3
                || Count(linePieces, "if (answer.Group == null || answer.Group.Rule == MapGroupRule.SurfaceOrAir) return true;") != 1
                || Count(linePieces, "pieces, headPiece, answer.Group.EndUT, committed, loopUnits, chainRunMemberScratch);") != 1)
                bad.Add(LinePieces + ": expected one definition and one call, taking the line's pieces up to the group's end and nothing with no group or on the ground");
            if (Count(maskedClass, LegInSpace + "(") != 4 || MemberReads(legInSpace, "Group") != 3
                || Count(legInSpace, "MapLineGroups.IsCoastOnOneOrbit(") != 1
                || Count(legInSpace, "MapLineGroups.LeadsIntoOrbit(") != 1)
                bad.Add(LegInSpace + ": expected one definition and three calls (the forward legs, the head leg on its own answer, a kerbal's on the ship's)");
            CheckHelperWritesNoDrawState(maskedClass, LegInSpace, bad);
            // Two more: the line log's group end, and the kerbal's test for no group of its own.
            if (MemberReads(maskedClass, "Group") - MemberReads(drawHelper, "Group") - MemberReads(pieceHelper, "Group")
                    - MemberReads(runLegClip, "Group") - MemberReads(arcAnswer, "Group")
                    - MemberReads(linePieces, "Group") - MemberReads(legInSpace, "Group") != 10
                || Count(rendererClass, "FormatRenderRunTokens(") != 1
                || !rendererClass.Contains("FormatRenderRunTokens(s.Group, s.Piece)")
                || MemberReads(maskedClass, "Piece") != 1)
                bad.Add("a group read in the renderer outside the window decision, the helpers and the token formatter");
            if (Count(maskedClass, DrawHelper + "(") != 2) bad.Add(DrawHelper + ": expected one definition and one call");
            if (Count(maskedClass, PieceHelper + "(") != 2) bad.Add(PieceHelper + ": expected one definition and one call");

            CheckHelperWritesNoDrawState(maskedClass, DrawHelper, bad);
            CheckHelperWritesNoDrawState(maskedClass, PieceHelper, bad);
            CheckHelperWritesNoDrawState(maskedClass, StockStay, bad);
            CheckHelperWritesNoDrawState(maskedClass, ArcAnswer, bad);
            CheckHelperWritesNoDrawState(maskedClass, ArcAnswerRead, bad);
            CheckArcWiring(maskedClass, files, bad);
            string factsBody = MethodBody(maskedClass, LoopFacts) ?? "";
            if (Count(drawHelper, "GhostTrajectoryPolylineRenderer." + LoopFacts + "(") != 1)
                bad.Add(DrawHelper + " must read the run's loop facts through " + LoopFacts + " once");
            if (Count(factsBody, "GhostMapPresence.IsStandaloneOverlapRecording(") != 1
                || Count(factsBody, "IsOverlapRecording(") != 0)
                bad.Add("overlap fact not asked through GhostMapPresence.IsStandaloneOverlapRecording (the predicate allocates per auto-queue member)");

            // 7. The lookup's own lines format nothing unless verbose is on.
            CheckLookupLogging(files[LookupFile], bad);

            // 7b. One resolve per run per frame (3.2): the lookup is asked once, by the draw
            // helper, with the loop facts read once; the window and both leg callers read the
            // one answer it returns.
            if (Regex.Matches(maskedClass, @"(?<![A-Za-z0-9_])Resolve\s*\(").Count != 1
                || Regex.Matches(drawHelper, @"\blookup\.Resolve\s*\(").Count != 1)
                bad.Add("the lookup must be asked once, by " + DrawHelper);
            if (Count(maskedClass, LoopFacts + "(") != 2)
                bad.Add(LoopFacts + ": expected one definition and one call");
            CheckLegClips(masked, maskedClass, rendererClass, body, files, bad);

            // 8. Files: steps 5 to 7's decisions are named only by their own file; the window
            // decisions only by DecideForwardRunWindow; the lookup only by its owners.
            foreach (KeyValuePair<string, string> kv in files)
                bad.AddRange(PerFile(FileVerdicts, kv.Key, kv.Value, FileVerdict));
            return bad;
        }

        // Step 8 for one file: what it reports depends only on the file's path and text.
        private static List<string> FileVerdict(KeyValuePair<string, string> kv)
        {
            var bad = new List<string>();
            if (LookupOwnerFiles.Contains(kv.Key))
                foreach (Match st in MutableStatic.Matches(Masked(kv.Value)))
                    bad.Add("mutable static in a lookup owner file " + kv.Key + ": " + st.Groups[1].Value);
            if (kv.Key == "Display/MapLineGroups.cs") return bad;
            foreach (string d in LaterDrawDecisions)
            {
                int allowed = LegClipCallers.TryGetValue(d, out KeyValuePair<string, string> caller) && caller.Key == kv.Key ? 1 : 0;
                if (Count(kv.Value, "MapLineGroups." + d) != allowed || (kv.Key == LookupFile && kv.Value.Contains(d)))
                    bad.Add("draw decision named in " + kv.Key + ": " + d);
            }
            foreach (string d in WindowDecisions)
                if (Count(kv.Value, "MapLineGroups." + d) != (kv.Key == ForwardArcsFile ? 1 : 0))
                    bad.Add("window decision named in " + kv.Key + ": " + d);
            bool lookupOwner = kv.Key == LookupFile || kv.Key == RendererMain
                || kv.Key == "Controllers/ParsekFlight.cs" || kv.Key == "Controllers/ParsekTrackingStation.cs";
            if (!lookupOwner && (kv.Value.Contains("MapGroupLookup") || kv.Value.Contains("MapGroupAnswer")))
                bad.Add("map group lookup named outside its owners: " + kv.Key);
            return bad;
        }

        // The partial leg draw (3.2): the forward legs and the head-gated legs take their clip
        // from the one run answer, the head-gated ones after the walk from the stored answer
        // only, and both draw hosts pass it to the leg draw.
        private static void CheckLegClips(string masked, string maskedClass, string rendererClass, string body,
            IReadOnlyDictionary<string, string> files, List<string> bad)
        {
            foreach (KeyValuePair<string, KeyValuePair<string, string>> c in LegClipCallers)
            {
                string callerBody = MethodBody(maskedClass, c.Value.Value) ?? "";
                if (Count(callerBody, "MapLineGroups." + c.Key) != 1)
                    bad.Add(c.Value.Value + " must call MapLineGroups." + c.Key + " once");
            }
            if (Count(maskedClass, RunLegClip + "(") != 4)
                bad.Add(RunLegClip + ": expected one definition and three calls (the forward legs, the head legs, the head leg's bridge)");
            // The fourth call is the head publish (map icons step 5), which reads the same drawn
            // window so the published head sits on the drawn range.
            if (Count(maskedClass, LegDrawWindow + "(") != 5)
                bad.Add(LegDrawWindow + ": expected one definition and four calls (the draw, the clip log, the bridge side, the head publish)");

            string head = MethodBody(maskedClass, HeadLegClips);
            if (head == null) { bad.Add(HeadLegClips + " not found"); return; }
            if (Count(head, "runLegClips.TryGetValue(p.recordingId, out RunLegClipEntry entry)") != 1
                || Count(head, RunLegClip + "(entry.Window, true,") != 1
                || Count(head, "&& entry.HeadUT == p.clipHeadUT;") != 1
                || Count(head, "if (!answered) continue;") != 1)
                bad.Add(HeadLegClips + " must clip the head leg from the stored run answer at the same head");
            foreach (string n in new[] { DrawHelper, LoopFacts, Decision, "frameMapGroupLookup", "MapLineGroups." })
                if (head.Contains(n)) bad.Add(HeadLegClips + " reads the group outside the stored run answer: " + n);
            // A kerbal with no group of its own reads the ship's answer at the same head (3.8).
            if (Count(head, "runLegClips.TryGetValue(p.rec.ParentRecordingId, out RunLegClipEntry ship)\n                        && ship.HeadUT == p.clipHeadUT") != 1)
                bad.Add(HeadLegClips + " must read the ship's stored answer for a kerbal at the same head");
            if (Words(maskedClass, "runLegClips") != 6 || Count(maskedClass, "runLegClips.Clear();") != 1
                || Count(maskedClass, "runLegClips[") != 1
                || Count(MethodBody(maskedClass, ArcAnswer) ?? "", "d.runLegClips.TryGetValue(recordingId, out entry)") != 1)
                bad.Add("runLegClips: expected the field, one clear, one write (the forward pass) and three reads (the head legs, a kerbal's ship, the arc answer)");
            int store = body.IndexOf("runLegClips[", StringComparison.Ordinal);
            string beforeStore = store >= 0 ? body.Substring(0, store).TrimEnd() : "";
            if (store < 0 || !Regex.IsMatch(beforeStore,
                    @"if \(!boundaryOverlapSecondary\)\s*for \(int mi = 0; mi < chainRunMemberScratch\.Count; mi\+\+\)\s*if \(IsOwnRunMember\(chainRunMemberScratch\[mi\]\.rec, rec\)\)$"))
                bad.Add("runLegClips: the forward pass stores the run answer for every member of its own, never for a piece further along the line nor for the boundary-overlap secondary");
            int walkEnd = masked.LastIndexOf("boundaryOverlapSecondary: true);", StringComparison.Ordinal);
            int apply = masked.IndexOf(HeadLegClips + "();", StringComparison.Ordinal);
            int stamp = masked.IndexOf("pendingDrawsFrame = drawFrame;", StringComparison.Ordinal);
            if (Count(masked, HeadLegClips + "();") != 1 || !(walkEnd >= 0 && walkEnd < apply && apply < stamp))
                bad.Add(HeadLegClips + " must run once, after the walk and before the draw handoff");
            // The head publish (map icons step 5) reads the head clips, so it runs once, after
            // them and before the draw handoff, on the frame the draw then uses.
            int publish = masked.IndexOf("PublishPolylineHeads(drawFrame);", StringComparison.Ordinal);
            if (Count(masked, "PublishPolylineHeads(drawFrame);") != 1 || !(apply < publish && publish < stamp))
                bad.Add("PublishPolylineHeads must run once, after " + HeadLegClips + " and before the draw handoff");
            // The leg-less recordings (7.4 row 7): collected once, in the walk's no-legs branch,
            // for the primary head only; each enters the forward pass once, after the walk (so a
            // chain member with legs decides its chain first) and before the head clips.
            int legless = masked.IndexOf("leglessEntry: true);", StringComparison.Ordinal);
            if (Count(masked, "leglessEntry: true);") != 1 || !(walkEnd >= 0 && walkEnd < legless && legless < apply)
                || Count(masked, "for (int li = 0; li < leglessRunScratch.Count; li++)") != 1)
                bad.Add("the leg-less recordings must enter the forward pass once each, after the walk and before " + HeadLegClips);
            if (Count(masked, "leglessRunScratch.Add(") != 1
                || !Regex.IsMatch(masked, @"frameSkippedNoLegs\+\+;\s*if \(primaryRenders\)\s*leglessRunScratch\.Add\(")
                || Count(masked, "leglessRunScratch.Clear();") != 1)
                bad.Add("leglessRunScratch: expected one clear per frame and one add, in the walk's no-legs branch, for the primary head");

            if (Count(body, "if (!fwdClip.Draw)") != 1 || Count(body, "clipFromUT = fwdClip.From,") != 2
                || Count(body, "clipToUT = fwdClip.To,") != 2)
                bad.Add("forward legs must skip and clip by their run clip (fwdClip), and carry it to their bridge");
            // The head-gated legs are clipped unless they are a deorbit tail (drawn whole, with
            // the loop head the stitcher re-anchors).
            // Four words: the field, its one write, ApplyHeadLegClips' read, and the head publish's read
            // (map icons step 5: only a head-clipped primary leg publishes its head).
            if (Count(rendererClass, "clipHead = !deorbitTailLeg,") != 1 || Words(maskedClass, "clipHead") != 4)
                bad.Add("the head-gated pass must clip every head leg but a deorbit tail (clipHead = !deorbitTailLeg)");
            if (Count(rendererClass, "clipFromUT: clipFrom, clipToUT: clipTo") != 2)
                bad.Add("the precull draw must pass the clip to both leg draw hosts");
            if (!files.TryGetValue(TracedPathFile, out string traced)
                || Count(traced, "clipFromUT: clipFromUT, clipToUT: clipToUT") != 1)
                bad.Add("TracedPathTreatment.TryDrawOwnedLeg must pass the clip to TryDrawLeg");
            if (Count(maskedClass, "clipFromUT, clipToUT, out int drawStart, out int drawEnd);") != 1)
                bad.Add("TryDrawLeg must narrow its drawn range through " + LegDrawWindow);
        }

        // The arc Prefix (3.3, step 6): it reads the forward run's stored answer, never a resolve
        // of its own; its decision is one call; the forward pass's stay test reads the same
        // decision; the bridges leave only a drawn leg end.
        private static void CheckArcWiring(string maskedClass, IReadOnlyDictionary<string, string> files, List<string> bad)
        {
            if (!files.TryGetValue(ArcPatchFile, out string patch)) { bad.Add("arc patch not found"); return; }
            string maskedPatch = Masked(patch);
            int cls = maskedPatch.IndexOf("internal static class GhostOrbitArcPatch", StringComparison.Ordinal);
            if (cls < 0) { bad.Add("GhostOrbitArcPatch not found"); return; }
            string arc = SourceScanText.BraceMatchedBlock(maskedPatch, maskedPatch.IndexOf('{', cls));
            if (Count(arc, "Driver." + ArcAnswer + "(p.RecordingId, frame)") != 1 || Count(arc, ArcAnswer + "(") != 1)
                bad.Add("the arc Prefix must read this frame's stored run answer once (" + ArcAnswer + ")");
            if (Count(arc, "MapLineGroups." + ArcPlan + "(") != 1
                || Count(arc, ArcFacts + "(pid), p.Answer, currentUT,\n                startUT, endUT, orbit.period, p.Hyperbolic, orbit.semiMajorAxis, orbit.eccentricity);") != 1)
                bad.Add("the arc Prefix must decide its line once (" + ArcPlan + "), on the stored answer, the vessel's fallback facts, the bounds and the live orbit's shape");
            foreach (string n in new[] { "ArcFallbackReason(", "ResolveGhostArcClip(", "ResolveArcClip(", "IsStayConic(", "StockLinePid" })
                if (Count(arc, n) != 0) bad.Add("the arc Prefix decides outside " + ArcPlan + ": " + n);
            foreach (string n in new[] { "MapGroupLookup", "Resolve(", "ResolveRunLoopFacts", "RecordLineIntent", "TryGetVisibleOrbitBoundsForGhostVessel" })
                if (Count(arc, n) != (n == "TryGetVisibleOrbitBoundsForGhostVessel" ? 1 : 0))
                    bad.Add("the arc Prefix names " + n + " outside the one bounds read");
            CheckArcPrefixReadsThePlan(arc, patch, bad);
            foreach (KeyValuePair<string, string> kv in files)
                bad.AddRange(PerFile(ArcFileVerdicts, kv.Key, kv.Value, ArcFileVerdict));
            if (Count(MethodBody(maskedClass, StockStay) ?? "", ArcFacts + "(pid)") != 1
                || Count(maskedClass, ArcFacts + "(") != 2)
                bad.Add(ArcFacts + ": expected one definition and one call in the renderer, from " + StockStay);
            if (Count(MethodBody(maskedClass, StockStay) ?? "",
                    "headUT >= m.StartUT && (headUT < m.EndUT || (mi == lastMember && headUT <= m.EndUT))") != 1)
                bad.Add(StockStay + " must pick the head's member half-open, the last member's end inclusive");
            if (Regex.Matches(maskedClass, @"(?<![A-Za-z0-9_])" + StockStay + @"\s*\(").Count != 2)
                bad.Add(StockStay + ": expected one definition and one call");
            if (Count(maskedClass, StockStayDecision + "(") != 2
                || Count(MethodBody(maskedClass, StockStay) ?? "", "bool full = " + StockStayDecision + "(") != 1
                || Count(MethodBody(maskedClass, StockStay) ?? "", "if (full)\n                {\n                    read.StockLinePid = pid;") != 1
                || Count(MethodBody(maskedClass, StockStay) ?? "", "read.StockLinePid") != 1
                || Count(MethodBody(maskedClass, StockStay) ?? "",
                    "boundsStart, boundsEnd, stayBodyFacts, out double staySma, out double stayEcc,\n                    out OrbitSegment stayConic);") != 1)
                bad.Add(StockStayDecision + ": expected one definition and one call, from " + StockStay);
            // The stay read's facts (review of 163ffd584, s1, s2, s6): the live orbit's shape read
            // once in its order and handed on unswapped, the no-map-vessel answer from the forward
            // pass's own current-arc test, and the line's show decision read for the member, with
            // a hidden line answering no stay.
            string stockStayBody = MethodBody(maskedClass, StockStay) ?? "";
            if (Count(stockStayBody, "GhostMapPresence.TryGetGhostMapOrbitShape(memberIndex, pid, out double liveSma, out double liveEcc);") != 1
                || Count(stockStayBody, "read.LiveSma = liveSma;") != 1 || Count(stockStayBody, "read.LiveEcc = liveEcc;") != 1
                || Count(stockStayBody, "boundsFound, boundsStart, boundsEnd, liveSma, liveEcc),") != 1)
                bad.Add(StockStay + " must read the live orbit's shape once and hand sma and ecc on in order");
            if (Count(stockStayBody, "read.NoMapVesselEver = ShouldForwardDrawCurrentArc(\n                        pid, GhostMapPresence.ResolveGhostProtoPresenceTerminal(member));") != 1)
                bad.Add(StockStay + " must answer a pid of 0 with the forward pass's current-arc test");
            if (Count(stockStayBody, "read.StockLineShows = !read.FallbackFact && DecideStockLineShowsAtHead(") != 1
                || Count(stockStayBody, "ReadStockLineShowFacts(pid, member, memberIndex <= walkedThroughIndex, headUT, drawFrame,") != 1
                || Count(stockStayBody, "if (!read.StockLineShows) return false;") != 1
                || Count(MethodBody(maskedClass, "ReadStockLineShowFacts") ?? "",
                    "HeadLegDraws = memberWalked\n                        ? GhostMapPresence.IsPolylineOwningGhostPhase(pid)\n                        : CachedHeadLegDraws(member.RecordingId, headUT),") != 1)
                bad.Add(StockStay + " must decide whether the line shows from the line's own predicates, for the member, before the stay test");
            // The parking-conic hold's two inputs (step 8, n8): the hold read at the head for the
            // map vessel, and the live orbit counted only as a finite ellipse. Both sit inline in
            // a method that reads live statics, so the gate pins their text.
            string showFactsBody = MethodBody(maskedClass, "ReadStockLineShowFacts") ?? "";
            if (Count(showFactsBody, "f.ParkingHoldActive = GhostMapPresence.TryGetParkingConicLineHold(pid, headUT, out _);") != 1
                || Count(showFactsBody, "f.LiveOrbitFiniteElliptical = liveSma > 0 && liveEcc >= 0 && liveEcc < 1\n                    && !double.IsInfinity(liveSma);") != 1)
                bad.Add("ReadStockLineShowFacts must read the parking hold at the head and the live orbit as a finite ellipse");
            // The Postfix's below-atmosphere hide, read for the map vessel through the one predicate
            // the Postfix uses, and counted before the early return (todo
            // MAP-STAY-TEST-IGNORES-BELOW-ATMOSPHERE-HIDE).
            if (Count(showFactsBody, "BelowAtmosphere = GhostMapPresence.IsGhostMapOrbitBelowAtmosphere(pid),") != 1
                || Count(showFactsBody, "if (f.TracedPathOwned || f.HeadLegDraws || f.BelowAtmosphere\n") != 1)
                bad.Add("ReadStockLineShowFacts must read the map vessel's below-atmosphere hide and return on it");
            // The measured stay ellipse's node rebase reads the live body's initial rotation
            // (todo MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT): one delegate over the one reader.
            if (Count(maskedClass, "private readonly Func<string, double> stayInitialRotation = ReadBodyInitialRotationDeg;") != 1)
                bad.Add("the stay decision's initial rotation must be ReadBodyInitialRotationDeg");
            // The leg-less pass hands the forward pass the recording's map vessel (s5: its gap hold).
            if (Count(maskedClass, "GhostMapPresence.GetGhostVesselPidForRecording(c.Index), drawFrame, surface,") != 1)
                bad.Add("the leg-less pass must hand the forward pass the recording's map vessel pid");
            // A stay ellipse reused only for its own key (s3), and a forward arc trimmed under a
            // bridge by the one trim (s4, s9).
            if (Count(maskedClass, "if (StayEllipseUpToDate(have, existing, key))") != 1
                || Count(maskedClass, "StayEllipseUpToDate(") != 2)
                bad.Add("the stay ellipse must be reused only through StayEllipseUpToDate");
            if (Count(maskedClass, "TrimArcUnderBridge(bridge.atLegStart, len, joinIndex, ref pd.drawStartIndex, ref pd.drawEndIndex);") != 1
                || Count(maskedClass, "TrimArcUnderBridge(") != 2)
                bad.Add("a forward arc under a seam bridge must be trimmed through TrimArcUnderBridge");
            if (Count(maskedClass, ArcAnswer + "(") != 1) bad.Add(ArcAnswer + ": expected the definition only");
            if (Count(maskedClass, ArcAnswerRead + "(") != 2
                || Count(MethodBody(maskedClass, ArcAnswer) ?? "", "return " + ArcAnswerRead + "(found, entry, frame);") != 1)
                bad.Add(ArcAnswerRead + ": expected one definition and one call, from " + ArcAnswer);
            if (Count(MethodBody(maskedClass, ArcAnswerRead) ?? "", "if (!found || entry.Frame != frame)") != 1)
                bad.Add(ArcAnswerRead + " must answer only for the frame the forward pass stored");
            if (Count(maskedClass, "hasClip = !boundaryOverlapSecondary,") != 1 || Count(maskedClass, "hasClip = true,") != 2)
                bad.Add("every bridge candidate must carry its leg's clip (the head leg's unless the boundary-overlap secondary; a forward leg's, like its pending draw)");
            string bridges = MethodBody(maskedClass, "DecideSeamBridges") ?? "";
            if (Count(maskedClass, BridgeSide + "(") != 2 || Count(bridges, "if (!" + BridgeSide + "(leg.recordedUTs, leg.PointCount, cand.hasClip,") != 1)
                bad.Add("the seam bridges must skip a leg side the clip leaves undrawn (" + BridgeSide + ")");
        }

        // The arc wiring's walk over every file, for one file.
        private static List<string> ArcFileVerdict(KeyValuePair<string, string> kv)
        {
            var bad = new List<string>();
            if (kv.Key == "Display/MapLineGroups.cs") return bad;
            if (Count(kv.Value, "MapLineGroups.ResolveGhostArcClip(") != (kv.Key == ForwardArcsFile ? 1 : 0))
                bad.Add("arc clip decision named in " + kv.Key);
            if (Count(kv.Value, "MapLineGroups." + ArcPlan + "(") != (kv.Key == ArcPatchFile ? 1 : 0))
                bad.Add("arc draw decision named in " + kv.Key);
            if (kv.Key != RendererMain && kv.Key != ArcPatchFile && kv.Value.Contains(ArcAnswer + "("))
                bad.Add("stored run answer read outside the arc Prefix: " + kv.Key);
            return bad;
        }

        // The arc Prefix after its plan (3.3, step 6 fix-up): what it samples, logs and taps is the
        // plan's window, never the bounds again; and its log lines build nothing on a frame that
        // prints nothing (composed keys built once per pid, formatters run only on a print). Since
        // map icons step 7 the plan is PlanArcClip (logs nothing, also asked by the placement pass
        // through PredictClipThisFrame) and the Prefix draws from it.
        private static void CheckArcPrefixReadsThePlan(string arc, string patch, List<string> bad)
        {
            int pre = arc.IndexOf("static bool PrefixCore(OrbitRendererBase __instance)", StringComparison.Ordinal);
            if (pre < 0) { bad.Add("arc Prefix not found"); return; }
            string prefix = SourceScanText.BraceMatchedBlock(arc, arc.IndexOf('{', pre));
            int planCallAt = prefix.IndexOf("ArcClipPlan clip = PlanArcClip(pid, orbit, currentUT, frame);", StringComparison.Ordinal);
            int planDef = arc.IndexOf("internal static ArcClipPlan PlanArcClip(", StringComparison.Ordinal);
            if (planCallAt < 0 || planDef < 0) { bad.Add("arc Prefix lost its plan"); return; }
            string planBody = SourceScanText.BraceMatchedBlock(arc, arc.IndexOf('{', planDef));
            int planAt = planBody.IndexOf("MapLineGroups." + ArcPlan + "(", StringComparison.Ordinal);
            if (planAt < 0) { bad.Add("arc Prefix lost its plan"); return; }
            string planAfter = planBody.Substring(planBody.IndexOf(';', planAt) + 1);
            string afterPlan = prefix.Substring(planCallAt);
            if (Words(afterPlan, "startUT") != 0 || Words(afterPlan, "endUT") != 0
                || Words(planAfter, "startUT") != 0 || Words(planAfter, "endUT") != 0)
                bad.Add("the arc Prefix reads the bounds after its plan (startUT / endUT)");
            if (Count(planAfter, "if (p.Plan.Draw != MapLineGroups.MapArcDraw.Sample)") != 1
                || Count(afterPlan, "if (clip.Outcome != ArcClipOutcome.Sample)") != 1)
                bad.Add("the arc Prefix must leave every stock draw to stock, on the plan");
            if (Count(planBody, "ParsekLog.") != 0)
                bad.Add("the arc plan (PlanArcClip) must log nothing: the placement pass asks it every frame");
            if (Count(planAfter, "arcLiveClock ? p.Plan.FromUT : GhostMapPresence.MapLiveUTToEffUT(p.Plan.FromUT, arcShift);") != 1
                || Count(planAfter, "arcLiveClock ? p.Plan.ToUT : GhostMapPresence.MapLiveUTToEffUT(p.Plan.ToUT, arcShift);") != 1
                || Count(afterPlan, "double startUTRaw = clip.FromRaw;") != 1
                || Count(afterPlan, "double endUTRaw = clip.ToRaw;") != 1
                || Count(afterPlan, "OrbitArcSampler.SampleSegmentArc(orbit, startUTRaw, endUTRaw, orbitPoints);") != 1)
                bad.Add("the arc Prefix must sample the plan's window");
            if (Count(afterPlan, "StartUT = plan.FromUT, EndUT = plan.ToUT };") != 1 || Count(arc, "drawnArcClips[") != 1)
                bad.Add("the dump tap must record the plan's sampled window");
            if (Count(afterPlan, "FromHead = plan.FromHead, ToGroup = plan.ToGroup,") != 1
                || Count(afterPlan, "FromUT = plan.FromUT, ToUT = plan.ToUT,") != 1)
                bad.Add("the Arc clip line must print the plan's sampled window");
            if (Regex.IsMatch(prefix, @"string\.Format\(|\$\s*""|\+\s*pid\b|pid\.ToString\(")
                || Regex.IsMatch(arc, @"ParsekLog\.(VerboseRateLimited|VerboseOnChange|InfoRateLimited|Info)\("))
                bad.Add("the arc Prefix formats a line on a frame that may print nothing");
            if (Count(prefix, "if (ParsekLog.IsVerboseEnabled)\n                ParsekLog.VerboseRateLimitedComposed(") != 1
                || Count(prefix, "ParsekLog.") != 2)
                bad.Add("the Arc clip line must be composed behind a verbose read");
            foreach (string m in new[] { "LogArcFullStay", "LogNoBounds", "NoteArcFallback", "LogArcStayNotLive" })
            {
                string mb = MethodBody(arc, m);
                if (mb == null || !Regex.IsMatch(mb, @"^\{\s*if \(!ParsekLog\.IsVerboseEnabled\) return;"))
                    bad.Add(m + " must return before it builds anything with verbose off");
            }
            string note = MethodBody(arc, "NoteArcFallback") ?? "";
            if (Count(note, "if (!MapLineGroups.DecideArcFallbackPrint(ArcLog(pid).Fallback, reason, (int)scene, ParsekLog.LogClockSeconds()))\n                return;") != 1
                || Count(note, "ParsekLog.Verbose(") != 1 || Count(note, "RateLimited") != 0)
                bad.Add("Arc group fallback must print on a change of reason per pid under its floor (DecideArcFallbackPrint), not on a timer");
            if (Count(patch, "\"fullstay-\" + id") != 1 || Count(patch, "\"nobounds-\" + id") != 1
                || Count(patch, "\"staynotlive-\" + id") != 1
                || Count(patch, "\"arcfallback-") != 0 || Count(arc, "ArcLog(pid)") != 5)
                bad.Add("the arc lines' rate keys must be composed once per pid (ArcLog)");
        }

        // Every Verbose call of the lookup sits behind a verbose read, and the per-frame answer
        // log returns before it composes anything.
        private static void CheckLookupLogging(string lookup, List<string> bad)
        {
            string masked = Masked(lookup);
            int plain = Regex.Matches(masked, @"ParsekLog\.Verbose\(").Count;
            int guarded = Regex.Matches(masked, @"if\s*\([^()]*ParsekLog\.IsVerboseEnabled\)\s*ParsekLog\.Verbose\(").Count;
            if (plain != guarded)
                bad.Add("lookup formats a Verbose line with verbose off: " + (plain - guarded) + " unguarded");
            if (Regex.IsMatch(masked, @"ParsekLog\.(VerboseRateLimited|VerboseOnChange|Info|InfoRateLimited)\("))
                bad.Add("lookup logs through an eager (non-composed) per-frame call");
            string log = MethodBody(masked, "LogAnswer");
            if (log == null) { bad.Add("lookup LogAnswer not found"); return; }
            int ret = log.IndexOf("ParsekLog.IsVerboseEnabled) return;", StringComparison.Ordinal);
            if (ret < 0 || log.IndexOf("ParsekLog.", StringComparison.Ordinal) != ret)
                bad.Add("lookup LogAnswer composes before its verbose return");
        }

        // A draw's state: the helpers and what they call may not name it at all.
        private static readonly Regex DrawStateName = new Regex(
            @"(?<![A-Za-z0-9_])(pendingDraws\w*|pendingForwardArcs|pendingBridge\w*|bridgeLegScratch|"
            + @"drewNonOrbitalLegRecordings|chainRunProcessedThisFrame|forwardArcCache|frameForwardLegs|"
            + @"frameForwardArcs|winStart|winStop|runWindow|DecideSeamBridges)(?![A-Za-z0-9_])");

        // A collection write: allowed only on the draw helper's own candidate scratch.
        private static readonly Regex CollectionWrite = new Regex(
            @"(?<![A-Za-z0-9_])([A-Za-z_]\w*)\s*(?:\.\s*(?:Add|AddRange|Clear|Insert|Remove|RemoveAt|RemoveAll|"
            + @"RemoveWhere|Sort|Reverse)\s*\(|\[[^\]\n]*\]\s*=(?!=))");

        // A call the helpers' walk follows: unqualified, or qualified by the renderer class.
        private static readonly Regex UnqualifiedCall = new Regex(
            @"(?:(?<![A-Za-z0-9_\.])|(?<=(?<![A-Za-z0-9_\.])GhostTrajectoryPolylineRenderer\s*\.\s*))([A-Za-z_]\w*)\s*\(");

        private static readonly HashSet<string> NotACall = new HashSet<string>(StringComparer.Ordinal)
        {
            "if", "for", "foreach", "while", "switch", "return", "new", "default", "typeof", "nameof",
            "sizeof", "using", "catch", "lock", "out", "ref", "in", "is", "as", "throw", "when",
        };

        /// <summary>
        /// Scans a helper's body, and every renderer method it calls unqualified or qualified by
        /// the renderer class (transitively), for a draw's state, a collection write other than
        /// the candidate scratch, and any write that does not land in the method's own locals
        /// (<see cref="CSharpWriteScan"/>: a field of any kind, scalar or not, or a member of a
        /// shared object). The built IL of the helpers and of every Parsek method they reach is
        /// read by <c>CompiledHelpers_WriteNoFieldButTheLookupsAndTheLogsOwnState</c>.
        /// </summary>
        private static void CheckHelperWritesNoDrawState(string masked, string helperName, List<string> bad)
        {
            string helper = MethodBody(masked, helperName);
            if (helper == null) { bad.Add("helper not found: " + helperName); return; }
            var visited = new HashSet<string>(StringComparer.Ordinal) { helperName };
            var queue = new Queue<KeyValuePair<string, string>>();
            queue.Enqueue(new KeyValuePair<string, string>(helperName, helper));
            while (queue.Count > 0)
            {
                KeyValuePair<string, string> m = queue.Dequeue();
                foreach (Match d in DrawStateName.Matches(m.Value))
                    bad.Add("helper writes draw state: " + d.Groups[1].Value + " in " + m.Key);
                foreach (Match w in CollectionWrite.Matches(m.Value))
                    if (w.Groups[1].Value != "mapGroupCandidateScratch"
                        && !(w.Groups[1].Value == "candidates" && m.Key == "CollectMapGroupCandidates"))
                        bad.Add("helper writes draw state: " + w.Groups[1].Value + " in " + m.Key);
                foreach (string w in CSharpWriteScan.NonLocalWrites(MethodParameters(masked, m.Key), m.Value, IsValueTypeName))
                    bad.Add("helper writes outside its locals: " + w + " in " + m.Key);
                foreach (Match c in UnqualifiedCall.Matches(m.Value))
                {
                    string name = c.Groups[1].Value;
                    if (NotACall.Contains(name) || !visited.Add(name)) continue;
                    string preceding = m.Value.Substring(0, c.Index).TrimEnd();
                    if (preceding.EndsWith("new", StringComparison.Ordinal)) continue;
                    string calleeBody = MethodBody(masked, name);
                    if (calleeBody != null) queue.Enqueue(new KeyValuePair<string, string>(name, calleeBody));
                }
            }
        }

        /// <summary>The parameter list text of the method declared with this name, or null.</summary>
        private static string MethodParameters(string masked, string name)
        {
            MethodAnswers a = MethodAnswersByText.GetValue(masked, _ => new MethodAnswers());
            lock (a)
            {
                if (!a.Parameters.TryGetValue(name, out string found))
                {
                    found = MethodParametersUncached(masked, name);
                    a.Parameters[name] = found;
                }
                return found;
            }
        }

        // A declaration: a modifier, then no ; { } = ( ) up to the first identifier followed by
        // its parenthesis. Between the modifier and that parenthesis no other parenthesis may
        // stand, so the identifier is the one right before the first ( after the modifier:
        // every match of this pattern names one method, and the first match for a name is the
        // match Regex.Match(masked, modifier + "..." + name + "\\s*\\(") returns (a start inside
        // an earlier match reaches the same parenthesis and so the same name).
        private static readonly Regex AnyDeclaration = new Regex(
            @"(?:private|internal|public|protected)\s[^;{}=()]*?(?<![A-Za-z0-9_])([A-Za-z_]\w*)\s*\(");

        private static readonly Regex Identifier = new Regex(@"^[A-Za-z_]\w*$");

        private sealed class DeclarationIndex
        {
            internal readonly Dictionary<string, KeyValuePair<int, int>> First =
                new Dictionary<string, KeyValuePair<int, int>>(StringComparer.Ordinal);
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, DeclarationIndex> DeclarationIndexes =
            new System.Runtime.CompilerServices.ConditionalWeakTable<string, DeclarationIndex>();

        private static DeclarationIndex BuildDeclarationIndex(string text)
        {
            var built = new DeclarationIndex();
            bool ascii = true;
            foreach (char c in text)
                if (c > 127) { ascii = false; break; }
            if (!ascii)
            {
                // Regex \w and \s take non-ASCII characters the scan below does not model.
                foreach (Match m in AnyDeclaration.Matches(text))
                    if (!built.First.ContainsKey(m.Groups[1].Value))
                        built.First[m.Groups[1].Value] = new KeyValuePair<int, int>(m.Index, m.Length);
                return built;
            }
            foreach (KeyValuePair<string, KeyValuePair<int, int>> m in ScanDeclarations(text))
                if (!built.First.ContainsKey(m.Key))
                    built.First[m.Key] = m.Value;
            return built;
        }

        private static readonly string[] DeclarationModifiers = { "private", "internal", "public", "protected" };
        private static readonly char[] DeclarationStops = { ';', '{', '}', '=', '(', ')' };

        private static bool IsAsciiSpace(char c) => c == ' ' || (c >= '\t' && c <= '\r');

        /// <summary>
        /// The matches of <see cref="AnyDeclaration"/> over an ASCII text, in order, as (name,
        /// (index, length)), found without the regex interpreter: at each modifier that is
        /// followed by white space, the first of ; { } = ( ) after it must be the (, and the name
        /// is the identifier right before it (white space between allowed). A start that does
        /// not match moves on one character, a match moves past its (, as Regex.Matches does.
        /// </summary>
        private static IEnumerable<KeyValuePair<string, KeyValuePair<int, int>>> ScanDeclarations(string text)
        {
            int n = text.Length;
            var next = new int[DeclarationModifiers.Length];
            for (int m = 0; m < next.Length; m++) next[m] = text.IndexOf(DeclarationModifiers[m], StringComparison.Ordinal);
            int pos = 0;
            while (true)
            {
                int p = -1, which = -1;
                for (int m = 0; m < next.Length; m++)
                {
                    if (next[m] >= 0 && next[m] < pos)
                        next[m] = text.IndexOf(DeclarationModifiers[m], pos, StringComparison.Ordinal);
                    if (next[m] >= 0 && (p < 0 || next[m] < p)) { p = next[m]; which = m; }
                }
                if (p < 0) yield break;
                int q = p + DeclarationModifiers[which].Length;
                int r = q < n && IsAsciiSpace(text[q]) ? text.IndexOfAny(DeclarationStops, q + 1) : -1;
                if (r < 0 || text[r] != '(') { pos = p + 1; continue; }
                int e = r;
                while (e > q + 1 && IsAsciiSpace(text[e - 1])) e--;
                int s0 = e;
                while (s0 > q + 1 && IsAsciiWordChar(text[s0 - 1])) s0--;
                // The identifier starts at a letter or _ (s0 - 1 is white space, never a word char).
                if (s0 == e || char.IsDigit(text[s0])) { pos = p + 1; continue; }
                yield return new KeyValuePair<string, KeyValuePair<int, int>>(
                    text.Substring(s0, e - s0), new KeyValuePair<int, int>(p, r + 1 - p));
                pos = r + 1;
            }
        }

        /// <summary>The first declaration of <paramref name="name"/> in <paramref name="masked"/>:
        /// its index and length as the per-name regex reads them. The whole text is indexed in
        /// one pass the first time it is asked, so a name with no declaration costs a lookup,
        /// not a scan of the text.</summary>
        private static bool FindDeclaration(string masked, string name, out int index, out int length)
        {
            index = length = 0;
            if (!Identifier.IsMatch(name))
            {
                Match decl = Regex.Match(masked,
                    @"(?:private|internal|public|protected)\s[^;{}=()]*?(?<![A-Za-z0-9_])" + Regex.Escape(name) + @"\s*\(");
                if (!decl.Success) return false;
                index = decl.Index;
                length = decl.Length;
                return true;
            }
            DeclarationIndex idx = DeclarationIndexes.GetValue(masked, BuildDeclarationIndex);
            if (!idx.First.TryGetValue(name, out KeyValuePair<int, int> at)) return false;
            index = at.Key;
            length = at.Value;
            return true;
        }

        private static string MethodParametersUncached(string masked, string name)
        {
            if (!FindDeclaration(masked, name, out int declIndex, out int declLength)) return null;
            int open = declIndex + declLength - 1, depth = 0, i = open;
            for (; i < masked.Length; i++)
            {
                if (masked[i] == '(') depth++;
                else if (masked[i] == ')' && --depth == 0) break;
            }
            return masked.Substring(open + 1, i - open - 1);
        }

        private static readonly Assembly[] TypeAssemblies =
        {
            typeof(MapGroupLookup).Assembly, typeof(int).Assembly, typeof(UnityEngine.Vector3).Assembly,
        };

        // A type name's answer is fixed for the life of the process (the assemblies are loaded
        // once); asking it again re-listed every type of three assemblies.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool?> ValueTypeNameAnswers =
            new System.Collections.Concurrent.ConcurrentDictionary<string, bool?>(StringComparer.Ordinal);

        private static readonly Lazy<Type[]> TypeAssemblyTypes = new Lazy<Type[]>(() =>
        {
            var all = new List<Type>();
            foreach (Assembly a in TypeAssemblies)
            {
                Type[] types;
                try { types = a.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types.Where(x => x != null).ToArray(); }
                all.AddRange(types);
            }
            return all.ToArray();
        }, LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>Whether a declared type's text names a value type; null when it cannot tell.</summary>
        internal static bool? IsValueTypeName(string type)
        {
            if (string.IsNullOrEmpty(type)) return null;
            return ValueTypeNameAnswers.GetOrAdd(type, IsValueTypeNameUncached);
        }

        private static bool? IsValueTypeNameUncached(string type)
        {
            if (type.StartsWith("(", StringComparison.Ordinal)) return true;
            if (type.EndsWith("[]", StringComparison.Ordinal)) return false;
            if (type.EndsWith("?", StringComparison.Ordinal)) return true;
            switch (type)
            {
                case "int": case "double": case "bool": case "float": case "long": case "short": case "byte":
                case "sbyte": case "char": case "uint": case "ulong": case "ushort": case "decimal":
                    return true;
                case "string": case "object": case "var":
                    return type == "var" ? (bool?)null : false;
            }
            int lt = type.IndexOf('<');
            string name = lt >= 0 ? type.Substring(0, lt) : type;
            name = name.Substring(name.LastIndexOf('.') + 1);
            if (lt >= 0)
            {
                int arity = 1, depth = 0;
                for (int k = lt + 1; k < type.Length; k++)
                {
                    char c = type[k];
                    if (c == '<' || c == '(' || c == '[') depth++;
                    else if (c == '>' || c == ')' || c == ']') depth--;
                    else if (c == ',' && depth == 0) arity++;
                }
                name += "`" + arity.ToString(CultureInfo.InvariantCulture);
            }
            var found = TypeAssemblyTypes.Value.Where(x => x.Name == name).ToList();
            if (found.Count == 0) return null;
            if (found.All(x => x.IsValueType)) return true;
            if (found.All(x => !x.IsValueType)) return false;
            return null;
        }

        /// <summary>The body of the method declared with this name, or null.</summary>
        private static string MethodBody(string masked, string name)
        {
            MethodAnswers a = MethodAnswersByText.GetValue(masked, _ => new MethodAnswers());
            lock (a)
            {
                if (!a.Bodies.TryGetValue(name, out string found))
                {
                    found = MethodBodyUncached(masked, name);
                    a.Bodies[name] = found;
                }
                return found;
            }
        }

        private static string MethodBodyUncached(string masked, string name)
        {
            if (!FindDeclaration(masked, name, out int declIndex, out int declLength)) return null;
            int depth = 0, i = declIndex + declLength - 1;
            for (; i < masked.Length; i++)
            {
                if (masked[i] == '(') depth++;
                else if (masked[i] == ')' && --depth == 0) break;
            }
            int brace = masked.IndexOf('{', i);
            int arrow = masked.IndexOf("=>", i, StringComparison.Ordinal);
            int semi = masked.IndexOf(';', i);
            if (arrow >= 0 && (brace < 0 || arrow < brace) && (semi < 0 || arrow < semi))
                return masked.Substring(arrow, masked.IndexOf(';', arrow) - arrow + 1);
            if (brace < 0 || (semi >= 0 && semi < brace)) return null;
            return SourceScanText.BraceMatchedBlock(masked, brace);
        }

        // catches: the group deciding a draw anywhere but through DecideForwardRunWindow's
        // window, a draw skipped on the log level, or a later step's decision wired early.
        [Fact]
        public void ProductionSources_TheGroupReachesTheDrawOnlyThroughTheWindowDecision()
        {
            List<string> bad = Check(ProductionSources());
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        // The lookup and the objects its tree build makes: their fields are the lookup's build
        // cache and change-log state, which the renderer reaches only through the two helpers
        // (the frameMapGroupLookup count in Check), and the groups, drafts, section maps and
        // slices that build constructs.
        private static readonly Type[] LookupOwners =
        {
            typeof(MapGroupLookup), typeof(MapLineGroups), typeof(MapLineGroup),
            typeof(RecordingSectionMap), typeof(RecordingSectionSlice),
        };

        private static bool OwnedBy(Type t, Type[] owners)
        {
            for (Type o = t; o != null; o = o.DeclaringType)
                if (owners.Contains(o)) return true;
            return false;
        }

        private static bool CompilerGenerated(Type t)
        {
            for (Type o = t; o != null; o = o.DeclaringType)
                if (o.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)) return true;
            return false;
        }

        // The fields the two helpers and every method they reach may write ("the named log
        // state"): the log's own rate-limit state; a field of a value type (a local's: the
        // answer, the facts, a candidate; writing one inside a class field takes that class
        // field's address, which is reported by itself); a compiler-generated closure or
        // cached-delegate field; and the lookup's own state, written only by the lookup and
        // its build. Nothing else: no renderer field, no static of another type, no field of a
        // recording, a unit set or any other object a later draw could read. One exception: the
        // bounds a recording keeps of its own lists. They carry no answer of the lookup, only what
        // the walk of those lists gives, and every read compares the lists (TrajectoryBoundsMemo).
        internal static bool IsAllowedHelperFieldWrite(IlFieldWriteWalk.FieldWrite w)
            => IsAllowedHelperFieldWrite(w, LookupOwners);

        // The lookup's own state is its INSTANCE fields (and those of the objects its build
        // constructs): a static on an owner type is shared state a later draw could read, so it
        // is refused like any other.
        internal static bool IsAllowedHelperFieldWrite(IlFieldWriteWalk.FieldWrite w, Type[] owners)
        {
            Type t = w.Field.DeclaringType;
            if (t == null) return false;
            if (t.IsValueType && !w.Field.IsStatic) return true;
            if (OwnedBy(t, new[] { typeof(ParsekLog) })) return true;
            if (CompilerGenerated(t)) return true;
            if (IsKeptBoundsWrite(w)) return true;
            if (!OwnedBy(w.Method.DeclaringType, owners)) return false;
            if (w.Field.IsStatic) return false;
            // The lookup's build reads a struct member of a Profile object through its address
            // (ldflda for a property getter, ProfileManeuverSpan.After.IsKnown).
            if (w.Op == "ldflda" && w.Field.FieldType.IsValueType) return true;
            return OwnedBy(t, owners);
        }

        private static bool IsKeptBoundsWrite(IlFieldWriteWalk.FieldWrite w)
            => !w.Field.IsStatic
                && (w.Method.DeclaringType == typeof(TrajectoryBoundsMemo) || w.Method.DeclaringType == typeof(Recording))
                && (w.Field.DeclaringType == typeof(TrajectoryBoundsMemo)
                    || (w.Field.DeclaringType == typeof(Recording) && w.Field.Name == "boundsMemo"));

        // catches: a mutable static declared on the lookup or an object its build makes (the
        // IL walk refuses a write to one; this reds even before anything writes it).
        [Fact]
        public void LookupOwners_DeclareNoMutableStatic()
        {
            var found = new List<string>();
            foreach (Type owner in LookupOwners)
                foreach (Type t in new[] { owner }.Concat(owner.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)))
                    foreach (FieldInfo f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (!f.IsLiteral && !f.IsInitOnly && !CompilerGenerated(t)
                            && !f.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
                            found.Add(t.FullName + "::" + f.Name);
            Assert.True(found.Count == 0, "mutable statics on the lookup's owners: " + string.Join(", ", found));
        }

        internal static IEnumerable<MethodBase> HelperRoots()
        {
            Type driver = typeof(GhostTrajectoryPolylineRenderer).GetNestedType("Driver", BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(driver);
            foreach (string name in new[] { DrawHelper, PieceHelper })
            {
                MethodInfo m = driver.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                Assert.True(m != null, "helper not found in the built renderer: " + name);
                yield return m;
            }
        }

        // catches: the group answer leaving the two helpers through a field of any kind (a
        // renderer field, a static anywhere, a field of a recording or of any other object)
        // that a later draw reads: a scalar as well as a collection. Reads the BUILT IL of the
        // helpers and of every method of Parsek.dll they reach (interface and virtual calls
        // followed to every body), so no comment, string or rename hides a write.
        [Fact]
        public void CompiledHelpers_WriteNoFieldButTheLookupsAndTheLogsOwnState()
        {
            List<IlFieldWriteWalk.FieldWrite> writes = IlFieldWriteWalk.Walk(HelperRoots(), out List<MethodBase> walked);
            Assert.Contains(walked, m => m.Name == "Resolve" && m.DeclaringType == typeof(MapGroupLookup));
            Assert.Contains(walked, m => m.Name == "ResolveRunLoopFacts");
            Assert.Contains(walked, m => m.Name == "IsStandaloneOverlapRecording");
            List<string> bad = writes.Where(w => !IsAllowedHelperFieldWrite(w)).Select(w => w.ToString())
                .Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert.True(bad.Count == 0, "walked " + walked.Count + " methods; field writes outside the lookup's and the log's state:\n"
                + string.Join("\n", bad));
        }

        // catches: the syntax scan reading a field write as a local one (each shape it must
        // report) or a local write as a field one (each shape it must pass).
        [Fact]
        public void WriteScan_ReportsEveryNonLocalWriteShape_AndPassesLocals()
        {
            Func<string, bool?> types = IsValueTypeName;
            string Bad(string body) => string.Join(" | ", CSharpWriteScan.NonLocalWrites(
                "MapGroupAnswer answer, List<int> xs, ref MapGroupFrameFacts byRef", "{ " + body + " }", types));
            foreach (string field in new[]
            {
                "lastEnd = 1;", "if (answer.Group != null) lastEnd = answer.Group.EndUT;", "this.lastEnd += 2;",
                "lastEnd++;", "--lastEnd;", "Foo(out lastEnd);", "Foo(ref lastEnd);", "Renderer.LastEnd = 3;",
                "else lastEnd = 1;", "for (int i = 0; i < 2; i++) lastEnd = i;", "lastEnd ??= 4;",
            })
                Assert.True(Bad(field).Contains("field write"), field + " -> " + Bad(field));
            foreach (string shared in new[]
            {
                "xs[0] = 1;", "answer.Group.EndUT = 1;", "var g = answer.Group; g.EndUT = 2;",
                "var list = Make(); list.Count = 1;", "(int a, Recording r) t = Get(); t.r.LoopSyncParentIdx = 1;",
            })
                Assert.True(Bad(shared).Contains("write into a shared object"), shared + " -> " + Bad(shared));
            foreach (string local in new[]
            {
                "int a = 1; a = 2; a++; a += 3;", "var f = new MapGroupFrameFacts(); f.Loop = true;",
                "MapGroupFrameFacts f = default(MapGroupFrameFacts); if (true) f.Overlap = true;",
                "answer.Src = null;", "byRef.Loop = true;", "Foo(out int n); n = 2;", "Foo(out _);",
                "Foo(out var v); v = 1;", "var x = new MapGroupAnswer { GroupIndex = -1, Src = null };",
                "foreach (var y in xs) { int z = y; z++; }", "Bar(q => q + 1);", "Bar((p, q) => { int w = p; w = q; return w; });",
                "(int index, Recording rec) m = Get(); m.index = 1;", "OrbitSegment c = default(OrbitSegment); c = Next();",
                "bool b = x == 1 ? a : c;", "if (a is MapGroupAnswer ma) ma.Src = null;",
            })
                Assert.True(Bad(local).Length == 0, local + " -> " + Bad(local));
        }

        // catches: a walker that misses a write (the allow-list would then pass anything).
        [Fact]
        public void IlWalker_SeesAScalarWriteInACalleeOfACallee()
        {
            List<IlFieldWriteWalk.FieldWrite> writes = IlFieldWriteWalk.Walk(
                new MethodBase[] { typeof(WalkProbe).GetMethod(nameof(WalkProbe.Outer), BindingFlags.NonPublic | BindingFlags.Static) },
                out _);
            Assert.Contains(writes, w => w.Field.Name == nameof(WalkProbe.LastGroupEnd) && w.Op == "stsfld");
            Assert.Contains(writes, w => w.Field.Name == nameof(WalkProbe.Box.Value) && w.Op == "stfld");
            Assert.DoesNotContain(writes, w => IsAllowedHelperFieldWrite(w));

            // With the probe as the owner, its instance field is the owner's own state and its
            // static is not (the reviewer's leak: a static on an owner written by the lookup).
            var probeOwners = new[] { typeof(WalkProbe) };
            Assert.Contains(writes, w => w.Field.Name == nameof(WalkProbe.Box.Value) && IsAllowedHelperFieldWrite(w, probeOwners));
            Assert.DoesNotContain(writes, w => w.Field.Name == nameof(WalkProbe.LastGroupEnd) && IsAllowedHelperFieldWrite(w, probeOwners));
        }

        // catches: a walker that reports reading a member of a struct field as a write, or one that
        // drops a real write through the same address.
        [Fact]
        public void IlWalker_ReadsThroughAStructField_AndStillSeesAWriteThroughOne()
        {
            Func<string, string[]> ops = name => IlFieldWriteWalk.Walk(
                    new MethodBase[] { typeof(WalkProbe).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static) }, out _)
                .Select(w => w.Op + " " + w.Field.Name).ToArray();
            Assert.Empty(ops(nameof(WalkProbe.ReadsNested)));
            Assert.Equal(new[] { "ldflda Outer", "ldflda Mid", "stfld Leaf" }, ops(nameof(WalkProbe.WritesNested)));
            Assert.Equal(new[] { "ldflda Outer" }, ops(nameof(WalkProbe.PassesAddress)));
        }

        private static class WalkProbe
        {
            internal struct Low { internal double Leaf; }
            internal struct High { internal Low Mid; }
            internal sealed class Nest { internal High Outer; }
            internal static double ReadsNested(Nest n) => n.Outer.Mid.Leaf;
            internal static void WritesNested(Nest n) { n.Outer.Mid.Leaf = 1; }
            internal static void PassesAddress(Nest n) { TakesAddress(ref n.Outer); }
            private static void TakesAddress(ref High h) { }

            internal static double LastGroupEnd;
            internal sealed class Box { internal double Value; }
            internal static double Outer(Box b) => Middle(b) + 1;
            private static double Middle(Box b) { Inner(b); return 0; }
            private static void Inner(Box b) { LastGroupEnd = 2; b.Value = 3; }
        }

        // catches: a checker that passes whatever the source says (each mutation must red).
        // Three tests by the part of the gate the mutations change (1 to 15 here): one test over all
        // of them took 8 to 10 s on a hosted runner, at the edge of the 10 s budget per test.
        [Fact]
        public void Checker_RedsOnEachMutation_WindowAndLookup()
        {
            Dictionary<string, string> real = ProductionSources();
            string r = real[RendererMain];
            string arcs = real[ForwardArcsFile];
            string lookup = real[LookupFile];
            const string Decide = "ForwardRunWindow runWindow = DecideForwardRunWindow(";
            const string Bridges = "int bridgesArmed = DecideSeamBridges(scene, surface, drawFrame, headUT, winStop);";
            const string WinStop = "double winStop = runWindow.Stop;";
            const string Scratch = "chainRunMemberScratch, headUT, mapGroupCandidateScratch);";
            const string Gate = "if (!ParsekLog.IsVerboseEnabled) return;";
            const string FrameLookup = "frameMapGroupLookup = flCtl.CurrentMapGroupLookup;";
            const string Keeps = "!MapLineGroups.KeepsForwardRun(group, window.HasForwardRange)";
            const string StaleLog = "if (ParsekLog.IsVerboseEnabled)\n                        ParsekLog.Verbose(Tag, \"Map group kept";

            foreach (string m in new[] { Decide, Bridges, WinStop, Scratch, Gate, FrameLookup })
                Assert.Contains(m, r);
            Assert.Contains(Keeps, arcs);
            Assert.Contains(StaleLog, lookup);

            // 1. A draw enqueued before the window is decided.
            AssertReds(real, RendererMain, r.Replace(Decide,
                "pendingDraws.Add(default(PendingLegDraw));\n                " + Decide), "order: pendingDraws.Add(");

            // 1b. A second window decision that ignores the group.
            AssertReds(real, RendererMain, r.Replace("MapGroupAnswer mapGroup = ResolveMapGroupForDraw(",
                "ForwardRunWindow early = DecideForwardRunWindow(window, null, windowSegs, headUT, chainDataEndUT, surface);\n"
                + "                MapGroupAnswer mapGroup = ResolveMapGroupForDraw("), "expected one definition and one call");

            // 1c. The answer's per-frame log composed before the verbose return.
            AssertReds(real, LookupFile, lookup.Replace("if (st == null || !ParsekLog.IsVerboseEnabled) return;",
                "string eager = ParsekLog.ComposeKey(Tag, recordingId);\n            if (st == null || !ParsekLog.IsVerboseEnabled) return;"),
                "LogAnswer composes before its verbose return");

            // 2. A draw stop written from the group past the decision.
            AssertReds(real, RendererMain, r.Replace(WinStop,
                WinStop + "\n                if (mapGroup.Group != null) winStop = mapGroup.Group.EndUT;"), "winStop");

            // 3. Today's closed-orbit return read in the forward pass again.
            AssertReds(real, RendererMain, r.Replace("if (!runWindow.Draw)",
                "if (window.Reason == ForwardRenderWindow.ForwardStopReason.IconOnClosedOrbit) return;\n"
                + "                if (!runWindow.Draw)"), "IconOnClosedOrbit");

            // 4. The bridges given today's stop instead of the window's.
            AssertReds(real, RendererMain, r.Replace(Bridges,
                "int bridgesArmed = DecideSeamBridges(scene, surface, drawFrame, headUT, window.StopUT);"),
                "forward pass lost a marker: int bridgesArmed");

            // 5. The lookup skipped with verbose off again.
            AssertReds(real, RendererMain, r.Replace(FrameLookup,
                "frameMapGroupLookup = ParsekLog.IsVerboseEnabled ? flCtl.CurrentMapGroupLookup : null;"),
                "verbose read in the renderer");

            // 6. A verbose return before the draws.
            AssertReds(real, RendererMain, r.Replace(Bridges, Gate + "\n                " + Bridges), "order");

            // 7. The decision ignores the group (no bypass).
            AssertReds(real, ForwardArcsFile, arcs.Replace(Keeps, "!window.HasForwardRange"),
                "must call MapLineGroups.KeepsForwardRun");

            // 8. The decision reads a later step's clip.
            AssertReds(real, ForwardArcsFile, arcs.Replace("MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(",
                "double unused = MapLineGroups.DrawStopUT(group, headUT, runDataEndUT);\n"
                + "            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow("), "DrawStopUT(");

            // 9. The helper clears a draw list.
            AssertReds(real, RendererMain, r.Replace(Scratch, Scratch + "\n                pendingDraws.Clear();"),
                "helper writes draw state: pendingDraws");

            // 10. A renderer method the helper calls clears the forward arcs.
            AssertReds(real, RendererMain, r.Replace(Scratch, Scratch + "\n                NoteMapGroupAsked();")
                .Replace("private int DecideSeamBridges(",
                    "private void NoteMapGroupAsked() { pendingForwardArcs.Clear(); }\n\n            private int DecideSeamBridges("),
                "pendingForwardArcs in NoteMapGroupAsked");

            // 11. The overlap fact asked through the allocating predicate.
            AssertReds(real, ForwardArcsFile, arcs.Replace("GhostMapPresence.IsStandaloneOverlapRecording(member.rec, member.index, committed, loopUnits)",
                "GhostMapPresence.IsOverlapRecording(member.rec, member.index, committed, loopUnits)"),
                "overlap fact not asked through GhostMapPresence.IsStandaloneOverlapRecording");

            // 11b. The answer leaving the helper through a scalar renderer field that a
            // later draw reads (a side channel no collection write and no draw-state name shows).
            const string HelperReturn = "return lookup.Resolve(rec.RecordingId, mapGroupCandidateScratch, facts, headUT, drawFrame);";
            Assert.Contains(HelperReturn, r);
            AssertReds(real, RendererMain, r.Replace(HelperReturn,
                    "MapGroupAnswer seen = lookup.Resolve(rec.RecordingId, mapGroupCandidateScratch, facts, headUT, drawFrame);\n"
                    + "                lastMapGroupEnd = seen.Group != null ? seen.Group.EndUT : double.NaN;\n"
                    + "                return seen;")
                .Replace("private int DecideSeamBridges(", "private double lastMapGroupEnd;\n\n            private int DecideSeamBridges("),
                "field write: lastMapGroupEnd");
            AssertReds(real, RendererMain, r.Replace(HelperReturn,
                    "MapGroupAnswer seen = lookup.Resolve(rec.RecordingId, mapGroupCandidateScratch, facts, headUT, drawFrame);\n"
                    + "                this.lastMapGroupEnd += seen.GroupCount;\n"
                    + "                return seen;"),
                "field write: this.lastMapGroupEnd");

            // 11c. The same through a static written by a callee the helper names qualified.
            const string FactsReturn = "if (facts.LoopUnit || !facts.Loop) return facts;";
            Assert.Contains(FactsReturn, arcs);
            AssertReds(real, ForwardArcsFile, arcs.Replace(FactsReturn,
                "LastRunLooped = facts.Loop;\n            " + FactsReturn), "field write: LastRunLooped");

            // 11d. A write into a shared object (a recording a later draw reads).
            AssertReds(real, ForwardArcsFile, arcs.Replace(FactsReturn,
                "members[0].rec.LoopSyncParentIdx = 0;\n            " + FactsReturn), "write into a shared object");
            AssertReds(real, ForwardArcsFile, arcs.Replace(FactsReturn,
                "if (n > 0) { var first = members[0]; first.rec.LoopSyncParentIdx = 0; }\n            " + FactsReturn),
                "write into a shared object: first.rec.LoopSyncParentIdx");

            // 12. A lookup log line formatted with verbose off.
            AssertReds(real, LookupFile, lookup.Replace(StaleLog,
                "if (true)\n                        ParsekLog.Verbose(Tag, \"Map group kept"), "unguarded");

            // 13. A later step's decision called from another file.
            var other = new Dictionary<string, string>(real);
            other["Display/GhostOrbitArcPrefix.cs"] = "class X { void M() { MapLineGroups.ResolveArcClip(0, 1, 0, null, 0, false, false); } }";
            Assert.Contains(Check(other), v => v.Contains("ResolveArcClip"));

            // 14. The lookup named by another module.
            var outside = new Dictionary<string, string>(real);
            outside["UI/Spy.cs"] = "class Y { MapGroupLookup l; }";
            Assert.Contains(Check(outside), v => v.Contains("UI/Spy.cs"));

            // 15. The answer leaving the lookup through a static on an owner type, written in
            // Resolve and read by the seam bridges (a stop no draw decision shows).
            string lines = real["Display/MapLineGroups.cs"];
            const string LinesOpen = "internal static class MapLineGroups\n    {";
            const string ResolveOpen = "MapGroupFrameFacts facts, double headUT, int frame)\n        {";
            const string BridgesOpen = "double drawStopUT)\n            {";
            Assert.Contains(LinesOpen, lines);
            Assert.Contains(ResolveOpen, lookup);
            Assert.Contains(BridgesOpen, r);
            var leak = new Dictionary<string, string>(real)
            {
                ["Display/MapLineGroups.cs"] = lines.Replace(LinesOpen, LinesOpen + "\n        internal static double ReviewLeakStop = double.NaN;"),
                [LookupFile] = lookup.Replace(ResolveOpen, ResolveOpen + "\n            MapLineGroups.ReviewLeakStop = headUT;"),
                [RendererMain] = r.Replace(BridgesOpen, BridgesOpen + "\n                drawStopUT = Math.Min(drawStopUT, MapLineGroups.ReviewLeakStop);"),
            };
            Assert.Contains(Check(leak), v => v.Contains("mutable static in a lookup owner file Display/MapLineGroups.cs: ReviewLeakStop"));
        }

        // The same, mutations 16 to 31 (the leg clips and the arc patch).
        [Fact]
        public void Checker_RedsOnEachMutation_LegAndArcClips()
        {
            Dictionary<string, string> real = ProductionSources();
            string r = real[RendererMain];
            string arcs = real[ForwardArcsFile];

            // 16. A forward leg drawn whole past the run's clip.
            AssertReds(real, RendererMain, r.Replace("if (!fwdClip.Draw)", "if (fwdClip.From > fwdClip.To)"), "fwdClip");
            AssertReds(real, RendererMain, r.Replace("clipToUT = fwdClip.To,", "clipToUT = double.NaN,"), "fwdClip");

            // 17. The head leg clipped from a second window decision instead of the stored answer.
            const string HeadClip = "DecideRunLegClip(entry.Window, true,";
            Assert.Contains(HeadClip, r);
            AssertReds(real, RendererMain, r.Replace(HeadClip,
                "DecideRunLegClip(DecideForwardRunWindow(default(ForwardRenderWindow.ForwardWindow), null, null, p.clipHeadUT, double.PositiveInfinity, null), true,"),
                "must clip the head leg from the stored run answer");

            // 18. A second resolve (the loop facts asked again for the head legs).
            AssertReds(real, RendererMain, r.Replace("ApplyHeadLegClips();",
                "GhostTrajectoryPolylineRenderer.ResolveRunLoopFacts(chainRunMemberScratch, null, null);\n                ApplyHeadLegClips();"),
                LoopFacts + ": expected one definition and one call");

            // 19. The boundary-overlap secondary overwriting the primary's stored answer.
            AssertReds(real, RendererMain, r.Replace("if (!boundaryOverlapSecondary)\n                    for (int mi = 0; mi < chainRunMemberScratch.Count; mi++)\n                        if (IsOwnRunMember(chainRunMemberScratch[mi].rec, rec))\n                            runLegClips[",
                "for (int mi = 0; mi < chainRunMemberScratch.Count; mi++)\n                        if (IsOwnRunMember(chainRunMemberScratch[mi].rec, rec))\n                            runLegClips["), "nor for the boundary-overlap secondary");

            // 19b. The answer stored for a piece further along the line; the line's pieces taken past
            // the group's end, or with no group.
            AssertReds(real, RendererMain, r.Replace("if (IsOwnRunMember(chainRunMemberScratch[mi].rec, rec))\n", "\n"),
                "stores the run answer for every member of its own");
            AssertReds(real, RendererMain, r.Replace("pieces, headPiece, answer.Group.EndUT, committed,",
                "pieces, headPiece, double.PositiveInfinity, committed,"), "TakeLinePieces: expected");
            AssertReds(real, RendererMain, r.Replace("if (answer.Group == null || answer.Group.Rule == MapGroupRule.SurfaceOrAir) return true;", ""), "TakeLinePieces: expected");

            // 20. The head clips applied before the walk ends.
            AssertReds(real, RendererMain, r.Replace("                ApplyHeadLegClips();\n", "")
                .Replace("chainRunProcessedThisFrame.Clear();\n                runLegClips.Clear();",
                    "chainRunProcessedThisFrame.Clear();\n                runLegClips.Clear();\n                ApplyHeadLegClips();"),
                "must run once, after the walk");

            // 20b. The head publish run before the head clips it reads (map icons step 5).
            AssertReds(real, RendererMain, r.Replace("                PublishPolylineHeads(drawFrame);\n", "")
                .Replace("                ApplyHeadLegClips();\n",
                    "                PublishPolylineHeads(drawFrame);\n                ApplyHeadLegClips();\n"),
                "PublishPolylineHeads must run once, after " + HeadLegClips);

            // 21. An owned leg drawn whole (the clip not passed through the treatment).
            AssertReds(real, TracedPathFile, real[TracedPathFile].Replace("clipFromUT: clipFromUT, clipToUT: clipToUT", ""),
                "TracedPathTreatment.TryDrawOwnedLeg must pass the clip");

            // 22. A Driver-direct leg drawn whole (one host drops the clip).
            int firstPass = r.IndexOf("clipFromUT: clipFrom, clipToUT: clipTo", StringComparison.Ordinal);
            Assert.True(firstPass >= 0);
            AssertReds(real, RendererMain, r.Remove(firstPass, "clipFromUT: clipFrom, clipToUT: clipTo".Length)
                .Insert(firstPass, "clipFromUT: double.NaN, clipToUT: double.NaN"), "must pass the clip to both leg draw hosts");

            // 23. The leg draw calling the index range directly (a second clip path).
            string legDraw = real[LegDrawFile];
            AssertReds(real, LegDrawFile, legDraw.Replace("leg.vectorLine.drawEnd = drawEnd;",
                "leg.vectorLine.drawEnd = drawEnd;\n            MapLineGroups.ResolveLegDrawIndexRange(leg.recordedUTs, clipFromUT, clipToUT, out drawStart, out drawEnd);"),
                "draw decision named in " + LegDrawFile);

            // 24. The run clip reading another group than the run answer's.
            AssertReds(real, ForwardArcsFile, arcs.Replace("=> MapLineGroups.ResolveLegClip(run.Group,", "=> MapLineGroups.ResolveLegClip(null,"),
                RunLegClip + " must read the run answer's group once");

            // 25. Step 6: the arc Prefix deciding a clip (a stay) of its own beside the plan.
            string patch = real[ArcPatchFile];
            const string Note = "NoteArcFallback(pid, recordingId, plan.FallbackReason);";
            Assert.Contains(Note, patch);
            AssertReds(real, ArcPatchFile, patch.Replace(Note, Note
                + "\n            MapArcClip own = MapLineGroups.ResolveGhostArcClip(startUT, endUT, currentUT, answer.Group, orbit.period, hyperbolic, true);"),
                "the arc Prefix decides outside " + ArcPlan);

            // 26. The arc Prefix resolving its own loop facts (a second resolve).
            AssertReds(real, ArcPatchFile, patch.Replace(Note,
                "Parsek.Display.GhostTrajectoryPolylineRenderer.ResolveRunLoopFacts(null, null, null);\n            " + Note),
                "the arc Prefix names ResolveRunLoopFacts");

            // 27. The arc clip or the arc plan decided in another file (a second arc decision).
            var arcElsewhere = new Dictionary<string, string>(real);
            arcElsewhere["UI/ArcSpy.cs"] = "class Z { void M() { MapLineGroups.ResolveGhostArcClip(0, 1, 0, null, 0, false, false); "
                + "MapLineGroups.DecideGhostArcDraw(0, default(MapLineGroups.ArcPidFacts), default(MapLineGroups.RunArcAnswer), 0, 0, 1, 0, false, 0, 0); } }";
            Assert.Contains(Check(arcElsewhere), v => v.Contains("arc clip decision named in UI/ArcSpy.cs"));
            Assert.Contains(Check(arcElsewhere), v => v.Contains("arc draw decision named in UI/ArcSpy.cs"));

            // 28. The window decision not told that stock draws the stay full.
            AssertReds(real, RendererMain, r.Replace("surface,\n                    stockLineFull || stayPlan.Draw);",
                "surface,\n                    stayPlan.Draw);"), "must be the window decision's last argument");

            // 29. The stored answer read for any frame.
            AssertReds(real, RendererMain, r.Replace("if (!found || entry.Frame != frame)", "if (!found)"),
                "must answer only for the frame the forward pass stored");

            // 29b. (reviewer mA, Prefix side) the bounds sampled instead of the plan's window.
            AssertReds(real, ArcPatchFile, patch.Replace(
                "arcLiveClock ? p.Plan.FromUT : GhostMapPresence.MapLiveUTToEffUT(p.Plan.FromUT, arcShift);",
                "arcLiveClock ? startUT : GhostMapPresence.MapLiveUTToEffUT(startUT, arcShift);"),
                "reads the bounds after its plan");

            // 29c. (reviewer mE) the dump tap recording the stored segment, not the drawn window.
            AssertReds(real, ArcPatchFile, patch.Replace("StartUT = plan.FromUT, EndUT = plan.ToUT };",
                "StartUT = startUT, EndUT = endUT };"), "the dump tap must record the plan's sampled window");

            // 29d. The Arc clip line's window tokens taken from anything but the sampled window.
            AssertReds(real, ArcPatchFile, patch.Replace("FromHead = plan.FromHead, ToGroup = plan.ToGroup,",
                "FromHead = true, ToGroup = plan.ToGroup,"), "the Arc clip line must print the plan's sampled window");

            // 29e. A stock draw of the plan other than its stay or full period sampled anyway.
            AssertReds(real, ArcPatchFile, patch.Replace("if (p.Plan.Draw != MapLineGroups.MapArcDraw.Sample)",
                "if (p.Plan.Draw == MapLineGroups.MapArcDraw.StockFullPeriod)"), "must leave every stock draw to stock");
            AssertReds(real, ArcPatchFile, patch.Replace("if (clip.Outcome != ArcClipOutcome.Sample)",
                "if (clip.Outcome == ArcClipOutcome.Stock && false)"), "must leave every stock draw to stock");

            // 29e'. (map icons step 7) the plan, which the placement pass asks every frame, logging.
            AssertReds(real, ArcPatchFile, patch.Replace("p.RecordingId = GhostMapPresence.FindRecordingIdByVesselPid(pid);",
                "p.RecordingId = GhostMapPresence.FindRecordingIdByVesselPid(pid);\n            if (ParsekLog.IsVerboseEnabled) LogNoBounds(pid);"),
                "the arc plan (PlanArcClip) must log nothing");

            // 29f. (fix-up item 3) the stay decision not stored, so the Prefix cannot follow it.
            AssertReds(real, RendererMain, r.Replace("StockLinePid = stayRead.StockLinePid,", "StockLinePid = 0u,"),
                "stockLinePid");

            // 29k. (step 6 flight, FRM-2 period=78508.2) the stay conic's shape not stored, or the
            // Prefix comparing the stay with itself instead of the live orbit it hands to stock.
            AssertReds(real, RendererMain, r.Replace("StaySma = stayRead.StaySma,", "StaySma = double.NaN,"), "stockLinePid");
            AssertReds(real, ArcPatchFile, patch.Replace("p.Hyperbolic, orbit.semiMajorAxis, orbit.eccentricity);",
                "p.Hyperbolic, p.Answer.StaySma, p.Answer.StayEcc);"), "the live orbit's shape");
            AssertReds(real, RendererMain, r.Replace("boundsStart, boundsEnd, stayBodyFacts, out double staySma, out double stayEcc,",
                "boundsStart, boundsEnd, stayBodyFacts, out _, out double stayEcc,"), "expected one definition and one call");

            // 29g. (reviewer mF, wiring side) the stay test reading other facts than the Prefix's.
            AssertReds(real, RendererMain, r.Replace("MapLineGroups.ArcPidFacts facts = ReadArcPidFacts(pid);",
                "MapLineGroups.ArcPidFacts facts = default(MapLineGroups.ArcPidFacts);"),
                ArcFacts + ": expected one definition and one call");

            // 29h. (fix-up item 3) the chain member boundary inclusive on both ends again.
            AssertReds(real, RendererMain, r.Replace("(headUT < m.EndUT || (mi == lastMember && headUT <= m.EndUT))",
                "headUT <= m.EndUT"), "half-open");

            // 29i. (fix-up item 5) an arc line built on a frame that prints nothing.
            AssertReds(real, ArcPatchFile, patch.Replace(Note,
                "ParsekLog.VerboseRateLimited(Tag, \"arcfallback-\" + pid, \"x\");\n            " + Note),
                "formats a line on a frame that may print nothing");
            const string FullStayGate = "if (!ParsekLog.IsVerboseEnabled) return;\n            ParsekLog.VerboseRateLimitedComposed(Tag, ArcLog(pid).FullStayKey";
            Assert.Contains(FullStayGate, patch);
            AssertReds(real, ArcPatchFile, patch.Replace(FullStayGate,
                "string eager = \"fullstay-\" + pid;\n            " + FullStayGate),
                "LogArcFullStay must return before it builds anything");

            // 29j. (fix-up item 4) Arc group fallback printed on a timer again.
            const string OnChange = "if (!MapLineGroups.DecideArcFallbackPrint(ArcLog(pid).Fallback, reason, (int)scene, ParsekLog.LogClockSeconds()))\n                return;";
            Assert.Contains(OnChange, patch);
            AssertReds(real, ArcPatchFile, patch.Replace(OnChange, ""), "on a change of reason per pid");

            // 30. A bridge from a leg end the clip leaves undrawn (carry-over: the guard gone,
            // or the head leg's clip not carried).
            AssertReds(real, RendererMain, r.Replace("if (!IsBridgeLegSideDrawn(", "if (false && !IsBridgeLegSideDrawn("),
                "must skip a leg side the clip leaves undrawn");
            AssertReds(real, RendererMain, r.Replace("hasClip = !boundaryOverlapSecondary,", "hasClip = false,"),
                "every bridge candidate must carry its leg's clip");

            // 31. The deorbit-tail exemption (carry-over 1): a deorbit tail leg clipped like any head leg.
            AssertReds(real, RendererMain, r.Replace("clipHead = !deorbitTailLeg,", "clipHead = true,"),
                "clipHead = !deorbitTailLeg");
        }

        // The same, mutations 32 to 50 (the stay ellipse, the arcs and the leg-less recordings).
        [Fact]
        public void Checker_RedsOnEachMutation_StayEllipseAndLeglessRuns()
        {
            Dictionary<string, string> real = ProductionSources();
            string r = real[RendererMain];
            string arcs = real[ForwardArcsFile];

            // Step 7 (3.4, 3.5, 7.4 row 7).
            // 32. The window decision not told the stay ellipse stands for the stay.
            AssertReds(real, RendererMain, r.Replace("surface,\n                    stockLineFull || stayPlan.Draw);",
                "surface,\n                    stockLineFull);"), "must be the window decision's last argument");
            // 33. The stay ellipse decided a second time, or on another group.
            AssertReds(real, RendererMain, r.Replace("if (stayPlan.Draw)\n                    EnqueueStayEllipse(",
                "if (DecideStayEllipse(null, windowSegs, headUT, stayRead, stayBodyFacts, stayInitialRotation).Draw || stayPlan.Draw)\n                    EnqueueStayEllipse("),
                "stayPlan: expected one stay ellipse decision");
            // 34. Same-stay conics selected under a stay ellipse (a double of the stay).
            AssertReds(real, RendererMain, r.Replace("runWindow.StayEllipse && stayPlan.HasStayOrbit, stayPlan.StayOrbit);",
                "false, stayPlan.StayOrbit);"), "runWindow");
            // 35. Every forward arc drawn whole again (no head clip), or clipped without a group.
            AssertReds(real, RendererMain, r.Replace("drawStartIndex = drawStart,", "drawStartIndex = 0,"),
                ArcDrawStart + ": expected one definition and one call");
            AssertReds(real, RendererMain, r.Replace("mapGroup.Group != null, fset.arcs[a].sampleUTs, headUT);",
                "true, fset.arcs[a].sampleUTs, headUT);"), "mapGroup");
            // 36. The arc head clip computed from its own binary search (a second sample index).
            AssertReds(real, ForwardArcsFile, arcs.Replace("? MapLineGroups.ForwardArcSampleIndex(sampleUTs, sampleUTs.Length, headUT)",
                "? MapLineGroups.ForwardArcSampleIndex(sampleUTs, sampleUTs.Length, headUT) + MapLineGroups.ForwardArcSampleIndex(sampleUTs, 2, headUT)"),
                ArcDrawStart + " must call MapLineGroups.ForwardArcSampleIndex( once");
            // 37. The leg-less recordings entered inside the walk (before a chain member with
            // legs), twice, or for the boundary-overlap secondary.
            const string LeglessCollect = "if (primaryRenders)\n                            leglessRunScratch.Add(";
            Assert.Contains(LeglessCollect, r);
            AssertReds(real, RendererMain, r.Replace(LeglessCollect, "leglessRunScratch.Add("), "leglessRunScratch");
            AssertReds(real, RendererMain, r.Replace("for (int li = 0; li < leglessRunScratch.Count; li++)",
                "for (int li = 0; li < leglessRunScratch.Count * 2; li++)"), "leg-less recordings must enter");
            const string LeglessPass = "for (int li = 0; li < leglessRunScratch.Count; li++)";
            int lp = r.IndexOf(LeglessPass, StringComparison.Ordinal);
            Assert.True(lp > 0);
            int lpEnd = r.IndexOf("leglessEntry: true);", lp, StringComparison.Ordinal);
            lpEnd = r.IndexOf('}', lpEnd) + 1;
            string block = r.Substring(lp, lpEnd - lp);
            const string SecondaryPass = "if (hasSecondaryHead)\n                    {\n                        DecideForwardWindowForRecording(";
            Assert.Contains(SecondaryPass, r);
            AssertReds(real, RendererMain, r.Remove(lp, lpEnd - lp)
                .Replace(SecondaryPass, block + "\n                    " + SecondaryPass),
                "leg-less recordings must enter");
            // 38. A leg-less recording drawn on a fallback (its line is today's), or the fallback
            // return dropped.
            AssertReds(real, RendererMain, r.Replace("if (leglessEntry && mapGroup.Group == null)", "if (leglessEntry && mapGroup.Group == null && false)"),
                "mapGroup");
            // 39. The stored stay answer taken from another read than the stay test's.
            AssertReds(real, RendererMain, r.Replace("StockLinePid = stayRead.StockLinePid,", "StockLinePid = stayRead.Pid,"),
                "stockLinePid");
            // 40. The leg-less fallback logged but not returned (the pass goes on to store and draw).
            const string LeglessReturn = "LogLeglessFallback(rec.RecordingId, mapGroup);\n                    return;";
            Assert.Contains(LeglessReturn, r);
            AssertReds(real, RendererMain, r.Replace(LeglessReturn, "LogLeglessFallback(rec.RecordingId, mapGroup);"),
                "the leg-less entry must log and return");
            // 41. A forward arc sampled without the UTs of its samples (every head clip a whole arc).
            const string FillAtSampling = "if (!FillArcSampleUTs(res.FromE, res.ToE, seg.eccentricity, orbit.meanMotion,\n                            seg.startUT, sampleUTs, cnt))\n                        sampleUTs = null;";
            Assert.Contains(FillAtSampling, r);
            AssertReds(real, RendererMain, r.Replace(FillAtSampling, "sampleUTs = null;"), "FillArcSampleUTs");
            // 42. A stay ellipse counted as a run arc (count= no longer the run arcs' reading).
            AssertReds(real, RendererMain, r.Replace("if (fset.hasStayKey) stayEllipsesDrawn++;", "if (false) stayEllipsesDrawn++;"),
                "stayEllipsesDrawn");
            // 42b (review note 3). A conic stored over more than one period clipped on its first lap.
            AssertReds(real, RendererMain, r.Replace("if (ArcSpansARevolution(seg.eccentricity, orbit.meanMotion, seg.startUT, seg.endUT))",
                "if (false)"), "ArcSpansARevolution");
            // 43 (review of 163ffd584, s1). The live sma and ecc swapped.
            AssertReds(real, RendererMain, r.Replace("read.LiveSma = liveSma;", "read.LiveSma = liveEcc;"),
                "live orbit's shape");
            // 44 (s2). A pid of 0 answered as one that never gets a map vessel.
            AssertReds(real, RendererMain, r.Replace("read.NoMapVesselEver = ShouldForwardDrawCurrentArc(",
                "read.NoMapVesselEver = true || ShouldForwardDrawCurrentArc("), "current-arc test");
            // 45 (the blocker, s6). The line's show decision dropped: a hidden line read as stock's
            // full stay, or the walk's own publish ignored for a member it has passed.
            AssertReds(real, RendererMain, r.Replace("if (!read.StockLineShows) return false;", ""),
                "the line's own predicates");
            AssertReds(real, RendererMain, r.Replace("memberIndex <= walkedThroughIndex", "false"),
                "the line's own predicates");
            // 46 (s5). The leg-less pass with no map vessel pid.
            AssertReds(real, RendererMain, r.Replace("GhostMapPresence.GetGhostVesselPidForRecording(c.Index), drawFrame, surface,",
                "0u, drawFrame, surface,"), "map vessel pid");
            // 47 (s3, s4, s9). The stay ellipse's reuse and the bridge trim decided inline.
            AssertReds(real, RendererMain, r.Replace("if (StayEllipseUpToDate(have, existing, key))",
                "if (have && existing.hasStayKey && existing.arcs != null)"), "StayEllipseUpToDate");
            AssertReds(real, RendererMain, r.Replace("TrimArcUnderBridge(bridge.atLegStart, len, joinIndex, ref pd.drawStartIndex, ref pd.drawEndIndex);",
                "pd.drawStartIndex = BridgeMergeSampleCount;"), "TrimArcUnderBridge");
            // 48 (step 8, n8). The parking hold read as always on, or a parabolic live orbit
            // counted as an ellipse.
            AssertReds(real, RendererMain, r.Replace("f.ParkingHoldActive = GhostMapPresence.TryGetParkingConicLineHold(pid, headUT, out _);",
                "f.ParkingHoldActive = true;"), "parking hold");
            AssertReds(real, RendererMain, r.Replace("liveEcc >= 0 && liveEcc < 1\n", "liveEcc >= 0 && liveEcc <= 1\n"),
                "parking hold");
            // 49 (todo MAP-STAY-TEST-IGNORES-BELOW-ATMOSPHERE-HIDE). The below-atmosphere hide not
            // read, or read and then not returned on.
            AssertReds(real, RendererMain, r.Replace("BelowAtmosphere = GhostMapPresence.IsGhostMapOrbitBelowAtmosphere(pid),",
                "BelowAtmosphere = false,"), "below-atmosphere");
            AssertReds(real, RendererMain, r.Replace("if (f.TracedPathOwned || f.HeadLegDraws || f.BelowAtmosphere\n",
                "if (f.TracedPathOwned || f.HeadLegDraws\n"), "below-atmosphere");
            // 50 (todo MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT). The stay decision not given the
            // body's initial rotation (every measured stay refused), or given none to read.
            AssertReds(real, RendererMain, r.Replace("stayBodyFacts,\n                        stayInitialRotation);",
                "stayBodyFacts,\n                        null);"), "stayInitialRotation");
            AssertReds(real, RendererMain, r.Replace("private readonly Func<string, double> stayInitialRotation = ReadBodyInitialRotationDeg;",
                "private readonly Func<string, double> stayInitialRotation = _ => double.NaN;"), "ReadBodyInitialRotationDeg");
        }

        // catches: a gate that reads a Windows (core.autocrlf) checkout differently, on any host:
        // a real CRLF copy of every production file, read through the same reader the gate
        // uses (ProductionSources), must come back as LF text whose multi-line anchors are
        // found, and get the LF copy's verdicts, clean and mutated. A reader that hands back
        // the raw file (File.ReadAllText) reds here on Linux too.
        [Fact]
        public void Checker_ReadsACrlfCheckoutLikeAnLfOne()
        {
            Dictionary<string, string> real = ProductionSources();
            Assert.DoesNotContain(real, kv => kv.Value.IndexOf('\r') >= 0);

            string root = SourceRoot();
            string temp = Path.Combine(Path.GetTempPath(), "parsek-crlf-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
                {
                    string rel = path.Substring(root.Length + 1).Replace(Path.DirectorySeparatorChar, '/');
                    if (rel.StartsWith("bin/", StringComparison.Ordinal) || rel.StartsWith("obj/", StringComparison.Ordinal))
                        continue;
                    string dest = Path.Combine(temp, rel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    string lf = File.ReadAllText(path).Replace("\r\n", "\n");
                    File.WriteAllText(dest, lf.Replace("\n", "\r\n"));
                }
                Assert.Contains("\r\n", File.ReadAllText(Path.Combine(temp, LookupFile.Replace('/', Path.DirectorySeparatorChar))));

                Dictionary<string, string> crlf = ProductionSources(temp);
                Assert.Equal(real.Keys.OrderBy(k => k, StringComparer.Ordinal), crlf.Keys.OrderBy(k => k, StringComparer.Ordinal));
                Assert.DoesNotContain(crlf, kv => kv.Value.IndexOf('\r') >= 0);

                const string StaleLog = "if (ParsekLog.IsVerboseEnabled)\n                        ParsekLog.Verbose(Tag, \"Map group kept";
                Assert.Contains(StaleLog, crlf[LookupFile]);
                Assert.Equal(Check(real), Check(crlf));
                Assert.Empty(Check(crlf));

                var mutated = new Dictionary<string, string>(crlf)
                {
                    [LookupFile] = crlf[LookupFile].Replace(StaleLog, "if (true)\n                        ParsekLog.Verbose(Tag, \"Map group kept"),
                };
                List<string> verdict = Check(mutated);
                Assert.Contains(verdict, v => v.Contains("unguarded"));
                var lfMutated = new Dictionary<string, string>(real)
                {
                    [LookupFile] = real[LookupFile].Replace(StaleLog, "if (true)\n                        ParsekLog.Verbose(Tag, \"Map group kept"),
                };
                Assert.Equal(Check(lfMutated), verdict);
            }
            finally
            {
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
            }
        }

        private static void AssertReds(Dictionary<string, string> real, string file, string mutated, string expect)
        {
            Assert.NotEqual(real[file], mutated);
            var files = new Dictionary<string, string>(real) { [file] = mutated };
            List<string> bad = Check(files);
            Assert.True(bad.Any(v => v.Contains(expect)), "expected a violation naming '" + expect + "', got: "
                + string.Join(" | ", bad));
        }
    }

    /// <summary>The three leftovers of steps 1 and 2 (design 8.2): one cell each.</summary>
    public class MapGroupLeftoverTests
    {
        // catches (leftover a): a stay of unknown shape whose one lap ahead ends before its
        // closing orbit change starts drawing that change with From > To; nothing of it is
        // ahead, so the leg is not drawn.
        [Fact]
        public void ResolveLegClip_StayStopBeforeTheClosingBurn_IsNotDrawn()
        {
            MapLineGroup stay = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 0, 8000, body: "Mun", first: MapLineFixtures.Held("Mun"),
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.PlaneChange, 4000, 4030, body: "Mun") }),
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 8000, 9000, body: "Mun")))[0];
            Assert.Equal(MapGroupRule.Orbit, stay.Rule);
            Assert.False(stay.HasStayElements);
            Assert.NotNull(stay.ClosingManeuver);
            double lap = stay.LapSeconds;
            Assert.InRange(lap, 3640, 3660);
            double stop = MapLineGroups.DrawStopUT(stay, 5, double.PositiveInfinity);
            Assert.Equal(5 + lap, stop, 6);
            Assert.True(stop < stay.ClosingManeuver.FirstBurnStartUT);

            MapLegClip c = MapLineGroups.ResolveLegClip(stay, true, false, 0, 4100, 5, double.NaN, double.NaN);
            Assert.False(c.Draw);
            // A head a lap later reaches the burn: drawn from its start, never From > To.
            MapLegClip later = MapLineGroups.ResolveLegClip(stay, true, false, 0, 4100, 1000, double.NaN, double.NaN);
            Assert.True(later.Draw);
            Assert.Equal(4000, later.From);
            Assert.True(double.IsNaN(later.To) || later.To > later.From);
        }

        // catches (leftover b, documented): the arc of a head at or past the stop read as
        // "nothing"; it is a 1 s arc ending AT the head, which the wiring must skip by
        // To <= head.
        [Fact]
        public void ResolveArcClip_HeadAtOrPastTheStop_IsOneSecondBehindTheHead()
        {
            MapLineGroup t = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 0, 5000)))[0];
            foreach (double head in new[] { 300.0, 350.0 })
            {
                MapArcClip c = MapLineGroups.ResolveArcClip(100, 400, head, t, 9000, false, false, runDataEndUT: 300);
                Assert.Equal(MapArcClipMode.Open, c.Mode);
                Assert.Equal(head, c.To);
                Assert.Equal(head - MapLineGroups.MinOpenArcSeconds, c.From, 9);
                Assert.True(c.To <= head);
            }
            MapArcClip ahead = MapLineGroups.ResolveArcClip(100, 400, 250, t, 9000, false, false, runDataEndUT: 300);
            Assert.True(ahead.To > 250);
        }

        private static Recording Piece(double start, double end, params OrbitSegment[] segs)
        {
            var r = new Recording { ExplicitStartUT = start, ExplicitEndUT = end };
            r.OrbitSegments.AddRange(segs);
            return r;
        }

        private static OrbitSegment Predicted(double start, double end)
        {
            OrbitSegment s = MapLineFixtures.Conic(start, end, 700000);
            s.isPredicted = true;
            return s;
        }

        // catches (leftover c): a null entry in a line's pieces read as the next piece (a NaN
        // start that keeps every prediction) or as the line's end, instead of being skipped.
        [Fact]
        public void LineConics_NullNextPiece_IsSkipped()
        {
            Recording first = Piece(0, 100, MapLineFixtures.Conic(0, 50, 700000), Predicted(50, 500));
            Recording second = Piece(100, 200, MapLineFixtures.Conic(100, 200, 700000));

            // The next non-null piece starts at 100: the prediction to 500 was replaced.
            List<OrbitSegment> skipped = RecordingSections.LineConics(new[] { first, null, second });
            Assert.Equal(new[] { 0.0, 100.0 }, skipped.Select(s => s.startUT).ToArray());
            Assert.Equal(RecordingSections.LineConics(new[] { first, second }).Select(s => s.startUT),
                skipped.Select(s => s.startUT));

            // Only nulls after it: the piece is the last and keeps its predicted tail.
            List<OrbitSegment> last = RecordingSections.LineConics(new[] { first, null, null });
            Assert.Equal(new[] { 0.0, 50.0 }, last.Select(s => s.startUT).ToArray());
            Assert.True(last[1].isPredicted);
            Assert.Empty(RecordingSections.LineConics(null));
            Assert.Empty(RecordingSections.LineConics(new Recording[] { null }));
        }
    }
}
