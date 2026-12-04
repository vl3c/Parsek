using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Parsek.Display;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The map's group lookup, wired LOG ONLY (docs/dev/design-map-lines-by-section.md 2.7,
    /// 2.8, 7.1, step 3): the head's group per run, the build cadence, and the three log
    /// shapes (<c>Map group:</c>, <c>Map groups built:</c>, <c>Map group fallback:</c>) plus
    /// the <c>Render run:</c> tokens.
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

            public RecordingSectionSlice ForRecording(string treeId, string recordingId)
            {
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
        public void Resolve_LoopUnitAndOverlap_FallBackAndLogRateLimited()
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

            now += MapGroupLookup.FallbackLogIntervalSeconds + 1;
            lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts { LoopUnit = true }, 100, 20);
            Assert.Equal(2, Lines("Map group fallback: rec=r1 reason=loop-unit").Count);

            // A changed reason prints at once, under its own key.
            a = lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts { Overlap = true }, 100, 21);
            Assert.Equal(MapGroupFallback.Overlap, a.Reason);
            Assert.Single(Lines("Map group fallback: rec=r1 reason=overlap"));
            Assert.Single(Lines("src=fallback:overlap"));

            // Back on the group: a profile line again.
            Assert.True(lookup.Resolve("r1", One("t1", "r1"), new MapGroupFrameFacts(), 100, 22).FromProfile);
            Assert.Single(Lines("Map group: rec=r1 idx=0/3"));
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

            // No tree id: the source's own none answer (no build).
            MapGroupAnswer noTree = lookup.Resolve("x", One(null, "x"), new MapGroupFrameFacts(), 100, 4);
            Assert.False(noTree.FromProfile);
            Assert.Equal(1, src.Collects);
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

        // catches: the overlap fact (a list per looped auto-queue member per call) asked every
        // frame, or a memo that keeps an answer across a changed loop set, committed list or
        // frame window.
        [Fact]
        public void FactMemo_ReusesAnAnswerForItsWindowOnly()
        {
            var memo = new MapGroupFactMemo();
            object units = new object(), committed = new object();
            Assert.False(memo.TryGet("r1", 100, units, committed, 3, out _));
            memo.Store("r1", 100, units, committed, 3, true);
            Assert.True(memo.TryGet("r1", 100, units, committed, 3, out bool v) && v);
            Assert.True(memo.TryGet("r1", 100 + MapGroupFactMemo.RefreshFrames - 1, units, committed, 3, out v) && v);
            Assert.False(memo.TryGet("r1", 100 + MapGroupFactMemo.RefreshFrames, units, committed, 3, out _));
            Assert.False(memo.TryGet("r1", 99, units, committed, 3, out _));
            Assert.False(memo.TryGet("r1", 101, new object(), committed, 3, out _));
            Assert.False(memo.TryGet("r1", 101, units, new object(), 3, out _));
            Assert.False(memo.TryGet("r1", 101, units, committed, 4, out _));
            Assert.False(memo.TryGet("r2", 101, units, committed, 3, out _));
            memo.Store("r1", 200, null, null, 0, false);
            Assert.True(memo.TryGet("r1", 210, null, null, 0, out v));
            Assert.False(v);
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
    /// Step 3 is LOG ONLY (design-map-lines-by-section.md 7.4): a source gate that no draw
    /// reads the group. The lookup is asked after every draw of a run is enqueued, its answer
    /// reaches only the <c>Render run:</c> line, and no production code calls the draw
    /// decisions of 3.1 to 3.4. The checker runs on the real sources and, mutated, must red.
    /// </summary>
    public class MapGroupLogOnlyGateTests
    {
        private const string RendererDir = "Display";
        private const string RendererMain = "Display/GhostTrajectoryPolylineRenderer.cs";
        private const string ForwardSig = "private void DecideForwardWindowForRecording(";

        // The draw decisions step 4 will wire; until then only their own file names them.
        private static readonly string[] DrawDecisions =
        {
            "ResolveMapDrawWindow(", "ResolveLegClip(", "ResolveArcClip(", "DrawStopUT(",
            "GroupDrawStopUT(", "ResolveLegDrawIndexRange(", "ForwardArcSampleIndex(",
            "UnknownShapeStayDrawStopUT(", "AirPassDrawStopUT(",
        };

        // What a draw is made of after the lookup: none of it may follow the call.
        private static readonly string[] DrawStateAfterLookup =
        {
            "pendingDraws", "pendingForwardArcs", "pendingBridge", ".Add(", "winStart =", "winStop =",
            "winStart=", "winStop=", "DecideSeamBridges(", "frameForwardLegs++", "frameForwardArcs++",
        };

        private static string SourceRoot()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string dir = Path.Combine(root, "Source", "Parsek");
            Assert.True(Directory.Exists(dir), "Source dir not found at " + dir);
            return dir;
        }

        /// <summary>Every production .cs file, comment-stripped, keyed by its path under Source/Parsek.</summary>
        private static Dictionary<string, string> ProductionSources()
        {
            string dir = SourceRoot();
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string path in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(dir.Length + 1).Replace(Path.DirectorySeparatorChar, '/');
                if (rel.StartsWith("bin/", StringComparison.Ordinal) || rel.StartsWith("obj/", StringComparison.Ordinal))
                    continue;
                files[rel] = SourceScanText.StripCSharpComments(File.ReadAllText(path));
            }
            Assert.True(files.ContainsKey(RendererMain), "renderer not found");
            return files;
        }

        private static int Count(string text, string needle)
        {
            int n = 0;
            for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0;
                 i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
                n++;
            return n;
        }

        /// <summary>The gate. Returns every violation; empty means log only.</summary>
        internal static List<string> Check(IReadOnlyDictionary<string, string> files)
        {
            var bad = new List<string>();
            string renderer = files[RendererMain];
            string rendererClass = string.Concat(files
                .Where(kv => kv.Key.StartsWith(RendererDir + "/GhostTrajectoryPolylineRenderer", StringComparison.Ordinal))
                .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value));

            int sig = renderer.IndexOf(ForwardSig, StringComparison.Ordinal);
            if (sig < 0) { bad.Add("forward pass not found"); return bad; }
            string masked = SourceScanText.StripCommentsAndMaskLiterals(renderer);
            int open = masked.IndexOf('{', sig);
            string maskedBody = SourceScanText.BraceMatchedBlock(masked, open);
            string body = renderer.Substring(open, maskedBody.Length);

            int bridges = body.LastIndexOf("DecideSeamBridges(", StringComparison.Ordinal);
            int gate = body.IndexOf("if (!ParsekLog.IsVerboseEnabled) return;", StringComparison.Ordinal);
            int call = body.IndexOf("ResolveMapGroupForRenderLog(", StringComparison.Ordinal);
            int line = body.IndexOf("LogRenderRun(RenderRunLogKey(", StringComparison.Ordinal);
            if (bridges < 0 || gate < 0 || call < 0 || line < 0)
                bad.Add("forward pass lost a marker: bridges=" + bridges + " gate=" + gate + " call=" + call + " line=" + line);
            else
            {
                if (!(bridges < gate && gate < call && call < line))
                    bad.Add("order: the lookup (and its verbose return) must follow every draw and precede only the Render run line");
                string after = body.Substring(call);
                foreach (string s in DrawStateAfterLookup)
                    if (after.Contains(s)) bad.Add("draw state after the lookup: " + s);
                // ANY verbose read before the last draw can skip a draw on a player's setting,
                // whatever its spelling (== false, a local, a ternary).
                for (int i = maskedBody.IndexOf(VerboseRead, StringComparison.Ordinal); i >= 0;
                     i = maskedBody.IndexOf(VerboseRead, i + VerboseRead.Length, StringComparison.Ordinal))
                    if (i < bridges) bad.Add("verbose read before the draws at forward-body offset " + i);
            }
            // The renderer reads verbose in three places: the two frame lookups (null when off)
            // and the forward return above. A new one may skip a draw: re-check it, then raise this.
            int verboseReads = Count(SourceScanText.StripCommentsAndMaskLiterals(rendererClass), VerboseRead);
            if (verboseReads != 3 || Count(rendererClass, "frameMapGroupLookup = ParsekLog.IsVerboseEnabled ?") != 2)
                bad.Add("verbose read in the renderer: expected three (two frame lookups, one forward return), got "
                    + verboseReads);

            // The answer and its piece reach only the Render run line's state, and the state's
            // group and piece only the token formatter.
            if (Count(rendererClass, "mapGroupLog") != 2 || Count(rendererClass, "Group = mapGroupLog") != 1)
                bad.Add("mapGroupLog read outside the Render run line");
            if (Count(rendererClass, "mapGroupPiece") != 2 || Count(rendererClass, "Piece = mapGroupPiece") != 1)
                bad.Add("mapGroupPiece read outside the Render run line");
            string maskedClass = SourceScanText.StripCommentsAndMaskLiterals(rendererClass);
            string helperBody = MethodBody(maskedClass, HelperName) ?? "";
            if (Count(rendererClass, "FormatRenderRunTokens(") != 1
                || !rendererClass.Contains("FormatRenderRunTokens(s.Group, s.Piece)")
                || MemberReads(maskedClass, "Group") - MemberReads(helperBody, "Group") != 1
                || MemberReads(maskedClass, "Piece") - MemberReads(helperBody, "Piece") != 1)
                bad.Add("a group read in the renderer outside the lookup helper and the token formatter");
            if (Count(rendererClass, "frameMapGroupLookup") != 4)
                bad.Add("frameMapGroupLookup: expected the field, two frame assignments and one read");
            if (Count(rendererClass, "ResolveMapGroupForRenderLog(") != 2)
                bad.Add("ResolveMapGroupForRenderLog: expected one definition and one call");

            CheckHelperWritesNoDrawState(rendererClass, bad);

            foreach (KeyValuePair<string, string> kv in files)
            {
                if (kv.Key == "Display/MapLineGroups.cs") continue;
                foreach (string d in DrawDecisions)
                    if (kv.Value.Contains("MapLineGroups." + d) || (kv.Key == "Display/MapGroupLookup.cs" && kv.Value.Contains(d)))
                        bad.Add("draw decision named in " + kv.Key + ": " + d);
                bool lookupOwner = kv.Key == "Display/MapGroupLookup.cs" || kv.Key == RendererMain
                    || kv.Key == "Controllers/ParsekFlight.cs" || kv.Key == "Controllers/ParsekTrackingStation.cs";
                if (!lookupOwner && (kv.Value.Contains("MapGroupLookup") || kv.Value.Contains("MapGroupAnswer")))
                    bad.Add("map group lookup named outside its owners: " + kv.Key);
            }
            return bad;
        }

        private static int MemberReads(string text, string member)
            => Regex.Matches(text, @"\.\s*" + member + @"(?![A-Za-z0-9_])").Count;

        private const string VerboseRead = "IsVerboseEnabled";
        private const string HelperName = "ResolveMapGroupForRenderLog";

        // A draw's state: the helper and what it calls may not name it at all.
        private static readonly Regex DrawStateName = new Regex(
            @"(?<![A-Za-z0-9_])(pendingDraws\w*|pendingForwardArcs|pendingBridge\w*|bridgeLegScratch|"
            + @"drewNonOrbitalLegRecordings|chainRunProcessedThisFrame|forwardArcCache|frameForwardLegs|"
            + @"frameForwardArcs|winStart|winStop|DecideSeamBridges)(?![A-Za-z0-9_])");

        // A collection write: allowed only on the helper's own candidate scratch.
        private static readonly Regex CollectionWrite = new Regex(
            @"(?<![A-Za-z0-9_])([A-Za-z_]\w*)\s*(?:\.\s*(?:Add|AddRange|Clear|Insert|Remove|RemoveAt|RemoveAll|"
            + @"RemoveWhere|Sort|Reverse)\s*\(|\[[^\]\n]*\]\s*=(?!=))");

        private static readonly Regex UnqualifiedCall = new Regex(@"(?<![A-Za-z0-9_\.])([A-Za-z_]\w*)\s*\(");

        private static readonly HashSet<string> NotACall = new HashSet<string>(StringComparer.Ordinal)
        {
            "if", "for", "foreach", "while", "switch", "return", "new", "default", "typeof", "nameof",
            "sizeof", "using", "catch", "lock", "out", "ref", "in", "is", "as", "throw", "when",
        };

        /// <summary>
        /// Scans the lookup helper's body, and every renderer method it calls unqualified
        /// (transitively), for a draw's state or a collection write other than its own
        /// candidate scratch; and requires the overlap fact to go through its memo.
        /// </summary>
        private static void CheckHelperWritesNoDrawState(string rendererClass, List<string> bad)
        {
            string masked = SourceScanText.StripCommentsAndMaskLiterals(rendererClass);
            string helper = MethodBody(masked, HelperName);
            if (helper == null) { bad.Add("helper not found: " + HelperName); return; }

            int tryGet = helper.IndexOf("mapGroupOverlapMemo.TryGet(", StringComparison.Ordinal);
            int ask = helper.IndexOf("IsOverlapRecording(", StringComparison.Ordinal);
            int store = helper.IndexOf("mapGroupOverlapMemo.Store(", StringComparison.Ordinal);
            if (ask >= 0 && !(tryGet >= 0 && tryGet < ask && ask < store
                    && Count(helper, "IsOverlapRecording(") == 1))
                bad.Add("overlap fact asked without the memo (a list per looped member per frame)");

            var visited = new HashSet<string>(StringComparer.Ordinal) { HelperName };
            var queue = new Queue<KeyValuePair<string, string>>();
            queue.Enqueue(new KeyValuePair<string, string>(HelperName, helper));
            while (queue.Count > 0)
            {
                KeyValuePair<string, string> m = queue.Dequeue();
                foreach (Match d in DrawStateName.Matches(m.Value))
                    bad.Add("helper writes draw state: " + d.Groups[1].Value + " in " + m.Key);
                foreach (Match w in CollectionWrite.Matches(m.Value))
                    if (w.Groups[1].Value != "mapGroupCandidateScratch")
                        bad.Add("helper writes draw state: " + w.Groups[1].Value + " in " + m.Key);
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

        /// <summary>The body of the renderer method declared with this name, or null.</summary>
        private static string MethodBody(string masked, string name)
        {
            Match decl = Regex.Match(masked,
                @"(?:private|internal|public|protected)\s[^;{}=()]*?(?<![A-Za-z0-9_])" + Regex.Escape(name) + @"\s*\(");
            if (!decl.Success) return null;
            int depth = 0, i = decl.Index + decl.Length - 1;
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

        // catches: the group result deciding a draw (read before or by a draw, or a draw
        // decision called), which step 3 forbids.
        [Fact]
        public void ProductionSources_ReadTheGroupForTheLogOnly()
        {
            List<string> bad = Check(ProductionSources());
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        // catches: a checker that passes whatever the source says (each mutation must red).
        [Fact]
        public void Checker_RedsOnEachMutation()
        {
            Dictionary<string, string> real = ProductionSources();
            string r = real[RendererMain];
            const string Call = "MapGroupAnswer mapGroupLog = ResolveMapGroupForRenderLog(";
            const string Bridges = "int bridgesArmed = DecideSeamBridges(";
            const string Line = "LogRenderRun(RenderRunLogKey(";
            const string Scratch = "mapGroupCandidateScratch.Clear();";

            Assert.Contains(Call, r);
            Assert.Contains(Bridges, r);
            Assert.Contains(Line, r);
            Assert.Contains(Scratch, r);

            // 1. The lookup moved before the bridges.
            string moved = r.Replace(Bridges,
                "var early = ResolveMapGroupForRenderLog(rec, headUT, drawFrame, loopUnits, committed, windowSegs, false, out _);\n"
                + "                " + Bridges);
            AssertReds(real, moved, "order");

            // 2. A draw window written from the answer after the lookup.
            string written = r.Replace(Line, "winStop = mapGroupLog.Group.EndUT;\n                " + Line);
            AssertReds(real, written, "winStop =");

            // 3. The verbose return moved before the draws.
            string early = r.Replace("if (!ParsekLog.IsVerboseEnabled) return;", "")
                .Replace(Bridges, "if (!ParsekLog.IsVerboseEnabled) return;\n                " + Bridges);
            AssertReds(real, early, "order");

            // 4. A draw decision called from another file.
            var other = new Dictionary<string, string>(real);
            other["Display/GhostOrbitArcPrefix.cs"] = "class X { void M() { MapLineGroups.ResolveArcClip(0, 1, 0, null, 0, false, false); } }";
            Assert.Contains(Check(other), v => v.Contains("ResolveArcClip"));

            // 5. The lookup named by another module.
            var outside = new Dictionary<string, string>(real);
            outside["UI/Spy.cs"] = "class Y { MapGroupLookup l; }";
            Assert.Contains(Check(outside), v => v.Contains("UI/Spy.cs"));

            // 6. The helper itself clears a draw list.
            AssertReds(real, r.Replace(Scratch, Scratch + "\n                pendingDraws.Clear();"),
                "helper writes draw state: pendingDraws");

            // 7. Another verbose-conditional return before the draws, the real one kept.
            AssertReds(real, r.Replace(Bridges,
                "if (ParsekLog.IsVerboseEnabled == false) return;\n                " + Bridges),
                "verbose read before the draws");

            // 8. A renderer method the helper calls clears the forward arcs.
            string viaCallee = r.Replace(Scratch, Scratch + "\n                NoteMapGroupAsked();")
                .Replace("private int DecideSeamBridges(",
                    "private void NoteMapGroupAsked() { pendingForwardArcs.Clear(); }\n\n            private int DecideSeamBridges(");
            AssertReds(real, viaCallee, "pendingForwardArcs in NoteMapGroupAsked");

            // 9. The overlap fact asked every frame, past its memo.
            AssertReds(real, r.Replace(Scratch, Scratch
                    + "\n                bool eager = GhostMapPresence.IsOverlapRecording(rec, 0, committed, loopUnits);"),
                "overlap fact asked without the memo");
        }

        private static void AssertReds(Dictionary<string, string> real, string mutated, string expect)
        {
            Assert.NotEqual(real[RendererMain], mutated);
            var files = new Dictionary<string, string>(real) { [RendererMain] = mutated };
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
