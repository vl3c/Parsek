using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Display;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A re-aim window is known by its number and its unit's plan digest: a loop started again counts
    /// its windows from zero, and its window 0 leaves on another date (todo REAIM-MAP-LEG-TURN-LEFTOVERS,
    /// MAP2-3). The Director's chain cache and the run arcs' key both carry the digest.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimWindowCacheKeyTests : IDisposable
    {
        public ReaimWindowCacheKeyTests() => Reset();
        public void Dispose()
        {
            Reset();
            // Left true, it silences the lines the loop tests that run later in the process look for.
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = null;
            ReaimPlaybackResolver.Shared.ArrivalTurnOverrideForTesting = null;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ShadowRenderDriver.Reset();
            OptimizerRepeatPassSweepTests.Reset();
        }

        private static GhostPlaybackLogic.LoopUnit UnitAt(
            double anchorUT, List<RecordingTree> trees, List<Recording> committed)
        {
            foreach (RecordingTree tree in trees)
            {
                var m = new Mission("m-" + tree.Id, tree.Id, "x")
                {
                    LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0, LoopAnchorUT = anchorUT,
                };
                if (MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(m, trees, committed, 30.0,
                        new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose, false,
                        out GhostPlaybackLogic.LoopUnit unit) && unit.IsReaim)
                    return unit;
            }
            throw new InvalidOperationException("no re-aim unit");
        }

        [Fact]
        public void RestartedLoopsWindowZero_IsNotDrawnFromTheOldWindowZero()
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("dres-orbit-recorded");
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            GhostPlaybackLogic.LoopUnit before = UnitAt(u.Unit.PhaseAnchorUT, trees, u.Committed);
            GhostPlaybackLogic.LoopUnit after = UnitAt(before.PhaseAnchorUT + 2.5 * before.CadenceSeconds, trees, u.Committed);
            Assert.NotEqual(before.ReaimSchedule.Value.FirstDepartureUT, after.ReaimSchedule.Value.FirstDepartureUT);

            Recording tm = u.Committed[u.TransferMemberIndex];
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan p,
                    ReaimWindowPlanner.ReaimWindowSchedule s, long w, out double shift) =>
                {
                    shift = 0.0;
                    var list = new List<OrbitSegment>(segs);
                    for (int i = 0; i < list.Count; i++)
                    {
                        OrbitSegment seg = list[i];
                        if (seg.bodyName == "Sun")
                            seg.longitudeOfAscendingNode = s.FirstDepartureUT % 360.0; // aimed per departure
                        list[i] = seg;
                    }
                    return list;
                };

            object a = Chain(before, u.TransferMemberIndex, tm, out List<OrbitSegment> segsA, out long wa);
            object again = Chain(before, u.TransferMemberIndex, tm, out _, out _);
            object b = Chain(after, u.TransferMemberIndex, tm, out List<OrbitSegment> segsB, out long wb);
            Assert.Equal(0L, wa);
            Assert.Equal(0L, wb);
            Assert.NotEqual(segsA.First(s => s.bodyName == "Sun").longitudeOfAscendingNode,
                segsB.First(s => s.bodyName == "Sun").longitudeOfAscendingNode);
            Assert.Same(a, again); // the same window still reuses its chain
            Assert.NotSame(a, b);
        }

        // A turned later piece shares its transfer member's window, so its key carries that member's plan.
        [Fact]
        public void RestartedLandingLoop_TurnsTheLaterPieceAgain()
        {
            Action<List<Recording>> parents = committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
            string pieceId = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock", parents).Plan.LaterPieces.AcceptedIds[0];
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock", committed =>
            {
                parents(committed);
                Recording p = committed.Single(r => r.RecordingId == pieceId);
                p.OrbitSegments.Add(new OrbitSegment
                {
                    bodyName = "Eve", startUT = p.StartUT, endUT = p.StartUT + 5.0, epoch = p.StartUT,
                    semiMajorAxis = 760000.0, eccentricity = 0.07, inclination = 12.0,
                });
            });
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            GhostPlaybackLogic.LoopUnit before = UnitAt(u.Unit.PhaseAnchorUT, trees, u.Committed);
            GhostPlaybackLogic.LoopUnit after = UnitAt(before.PhaseAnchorUT + 2.5 * before.CadenceSeconds, trees, u.Committed);
            Assert.NotEqual(before.ReaimSchedule.Value.FirstDepartureUT, after.ReaimSchedule.Value.FirstDepartureUT);
            int idx = u.Committed.FindIndex(r => r.RecordingId == pieceId);
            Recording piece = u.Committed[idx];
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan p,
                    ReaimWindowPlanner.ReaimWindowSchedule s, long w, out double shift) =>
                {
                    shift = 0.0;
                    return new List<OrbitSegment>(segs);
                };

            ReaimPlaybackResolver.Shared.ArrivalTurnOverrideForTesting = (id, w) => 45.0;
            object a = Chain(before, idx, piece, out List<OrbitSegment> segsA, out long wa);
            Assert.Same(a, Chain(before, idx, piece, out _, out _));
            ReaimPlaybackResolver.Shared.ArrivalTurnOverrideForTesting = (id, w) => 80.0;
            object b = Chain(after, idx, piece, out List<OrbitSegment> segsB, out long wb);

            Assert.Equal(0L, wa);
            Assert.Equal(0L, wb);
            Assert.Equal(35.0, segsB.Last().longitudeOfAscendingNode - segsA.Last().longitudeOfAscendingNode, 6);
            Assert.NotEqual(0UL, GhostMapPresence.ResolveReaimWindowDigest(
                idx, pieceId, piece.OrbitSegments, DescentTriggerDirectPathHazardTests.UnitSet(before), wa));
            Assert.NotSame(a, b);
        }

        [Fact]
        public void RunArcKey_AndChainSignature_TellTwoWindowsOfOneNumberApart()
        {
            var picked = new List<int> { 0, 2 };
            string old = GhostTrajectoryPolylineRenderer.BuildForwardArcKey(picked, 0, 0xAAUL);
            Assert.NotEqual(old, GhostTrajectoryPolylineRenderer.BuildForwardArcKey(picked, 0, 0xBBUL));
            Assert.Equal(old, GhostTrajectoryPolylineRenderer.BuildForwardArcKey(picked, 0, 0xAAUL));
            Assert.Equal("0,2|-1", GhostTrajectoryPolylineRenderer.BuildForwardArcKey(picked, -1));

            var rec = new Recording { RecordingId = "r" };
            var a = ShadowRenderDriver.ChainSignatureKey.Of(rec, 0, 1, 0, 0, 0xAAUL);
            Assert.False(a.Matches(ShadowRenderDriver.ChainSignatureKey.Of(rec, 0, 1, 0, 0, 0xBBUL)));
            Assert.True(a.Matches(ShadowRenderDriver.ChainSignatureKey.Of(rec, 0, 1, 0, 0, 0xAAUL)));
            Assert.Equal("r|0|1|0|0|w0:aa", ShadowRenderDriver.BuildChainSignature(rec, 0, 1, 0, 0xAAUL));
            Assert.Equal("r|0|1|0|0|w-1", ShadowRenderDriver.BuildChainSignature(rec, 0, 1, -1));
        }

        // The run arcs' cache key is built inside the Unity draw pass; what it hands over is read here.
        [Fact]
        public void RunArcs_KeyOnTheSameDigest()
        {
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(
                OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.cs")));
            src = System.Text.RegularExpressions.Regex.Replace(src, @"\s+", " ");
            Assert.Contains("BuildForwardArcKey( arcIndices, chainRunMemberReaimScratch[mi], chainRunMemberReaimDigestScratch[mi])", src);
            Assert.Contains("chainRunMemberReaimDigestScratch.Add(GhostMapPresence.ResolveReaimWindowDigest(", src);
        }

        private static object Chain(GhostPlaybackLogic.LoopUnit unit, int idx, Recording tm,
            out List<OrbitSegment> effective, out long window)
        {
            GhostPlaybackLogic.LoopUnitSet set = DescentTriggerDirectPathHazardTests.UnitSet(unit);
            double live = unit.PhaseAnchorUT + 0.5 * (unit.SpanEndUT - unit.SpanStartUT);
            effective = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                idx, tm.RecordingId, tm.OrbitSegments, live, set, out window);
            var args = new object[]
            {
                77u, tm, idx, unit.MemberStartUT(idx, tm.StartUT), unit.MemberEndUT(idx, tm.EndUT), live, set, null, false, null, null,
            };
            return typeof(ShadowRenderDriver).GetMethod("GetOrBuildChain", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, args);
        }
    }
}
