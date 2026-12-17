using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo WATCH-CHAIN-SEAM-WARP-HIDDEN: at 100x in flight view the watched recording's chain
    /// successor was hidden by the warp mesh hide, never built, and the watch held its ended
    /// ghost until map view lifted the hide. The successor the watch moves to is now exempt from
    /// the hide from the moment the watched recording nears its end.
    /// </summary>
    [Collection("Sequential")]
    public class WatchSuccessorWarpHideTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public WatchSuccessorWarpHideTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        [Theory]
        [InlineData(5, 4, 5, 1000.0, 1000.0, true)]    // at the seam
        [InlineData(5, 4, 5, 881.0, 1000.0, true)]     // inside the lead
        [InlineData(5, 4, 5, 879.0, 1000.0, false)]    // long before the end
        [InlineData(5, 4, 5, 2400.0, 1000.0, true)]    // the watch's end hold, past the end
        [InlineData(6, 4, 5, 1000.0, 1000.0, false)]   // another slot keeps the hide
        [InlineData(4, 4, 4, 1000.0, 1000.0, false)]   // never the watched slot itself
        [InlineData(5, -1, 5, 1000.0, 1000.0, false)]  // no watch
        [InlineData(5, 4, -1, 1000.0, 1000.0, false)]  // no successor
        [InlineData(5, 4, 5, double.NaN, 1000.0, false)]
        [InlineData(5, 4, 5, 1000.0, double.NaN, false)]
        public void IsWatchSuccessorWarpExempt_TruthTable(int index, int watched, int successor,
            double currentUT, double watchedEndUT, bool expected)
        {
            Assert.Equal(expected, GhostPlaybackLogic.IsWatchSuccessorWarpExempt(
                index, watched, successor, currentUT, watchedEndUT));
        }

        [Fact]
        public void FormatWatchSuccessorWarpExemptLine_IsInvariant()
        {
            Assert.Equal("warp hide: watched recording's successor stays built #109 watched=#108 warp=100x ut=520785.2",
                GhostPlaybackLogic.FormatWatchSuccessorWarpExemptLine(109, 108, 100f, 520785.24));
        }

        [Fact]
        public void Engine_AsksThePolicyOnlyForAWatchedFrame_AndNeverForTheWatchedSlot()
        {
            var engine = new GhostPlaybackEngine(null);
            var asked = new List<string>();
            engine.IsWatchSuccessorWarpExemptSlot = (idx, w, ut) =>
            {
                asked.Add(idx + "/" + w + "/" + ut);
                return idx == 1 && w == 0;
            };

            var watching = new FrameContext { currentUT = 99, warpRate = 100f, protectedIndex = 0 };
            Assert.True(engine.IsWatchSuccessorSlot(1, watching));
            Assert.False(engine.IsWatchSuccessorSlot(2, watching));
            Assert.False(engine.IsWatchSuccessorSlot(0, watching));   // the watched slot: not asked
            var unwatched = new FrameContext { currentUT = 99, warpRate = 100f, protectedIndex = -1 };
            Assert.False(engine.IsWatchSuccessorSlot(1, unwatched));  // no watch: not asked
            Assert.Equal(new List<string> { "1/0/99", "2/0/99" }, asked);

            engine.IsWatchSuccessorWarpExemptSlot = null;
            Assert.False(engine.IsWatchSuccessorSlot(1, watching));
        }

        [Fact]
        public void Policy_ResolvesTheChainSuccessorTheAutoFollowPicks_WithNoGhostBuilt()
        {
            var head = Piece("head", 0, 0, 100);
            var tail = Piece("tail", 1, 100, 200);
            RecordingStore.AddRecordingWithTreeForTesting(head);
            RecordingStore.AddRecordingWithTreeForTesting(tail);
            int headIdx = IndexOf(head);
            int tailIdx = IndexOf(tail);

            var engine = new GhostPlaybackEngine(null);
            var policy = new ParsekPlaybackPolicy(engine, NewHost())
            {
                WatchedRecordingIndexOverrideForTesting = () => headIdx,
            };

            // No ghost exists for the tail: the auto-follow itself would wait; the resolver
            // names it anyway, so the engine builds it at warp.
            Assert.Equal(tailIdx, policy.ResolveWatchSuccessorIndex(headIdx));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Watch successor resolved for the warp hide: watched=#" + headIdx + " id=head successor=#" + tailIdx));

            // Cached per watched index and store version: a repeat ask logs nothing new.
            int before = logLines.Count;
            Assert.Equal(tailIdx, policy.ResolveWatchSuccessorIndex(headIdx));
            Assert.Equal(before, logLines.Count);

            // The engine's question: the tail near or past the head's end (100), nothing else.
            Assert.True(engine.IsWatchSuccessorWarpExemptSlot(tailIdx, headIdx, 99.0));
            Assert.True(engine.IsWatchSuccessorWarpExemptSlot(tailIdx, headIdx, 400.0));
            Assert.False(engine.IsWatchSuccessorWarpExemptSlot(tailIdx, headIdx, -50.0));
            Assert.False(engine.IsWatchSuccessorWarpExemptSlot(headIdx, tailIdx, 199.0));
            Assert.False(engine.IsWatchSuccessorWarpExemptSlot(tailIdx, 99, 99.0));

            Assert.Equal(-1, policy.ResolveWatchSuccessorIndex(tailIdx));
            Assert.Equal(-1, policy.ResolveWatchSuccessorIndex(-1));
            Assert.Equal(-1, policy.ResolveWatchSuccessorIndex(99));

            // A store change invalidates the cache.
            RecordingStore.BumpStateVersion();
            before = logLines.Count;
            Assert.Equal(tailIdx, policy.ResolveWatchSuccessorIndex(headIdx));
            Assert.Contains(logLines.GetRange(before, logLines.Count - before),
                l => l.Contains("Watch successor resolved"));
        }

        // catches: V's Steam rewatch 2026-12-13 (`logs/steam-camera-test3-2026-12-13`, #333 ->
        // #334 at 100x): the successor ended before its ghost was built, the hide kept only that
        // ended piece, the end hold never found a live continuation and the rewatch ended.
        [Fact]
        public void Policy_WalksPastSuccessorsTheClockHasPassed()
        {
            var a = Piece("a", 0, 0, 100);
            var b = Piece("b", 1, 100, 116);
            var c = Piece("c", 2, 116, 300);
            var d = Piece("d", 3, 300, 900);
            foreach (var r in new[] { a, b, c, d })
                RecordingStore.AddRecordingWithTreeForTesting(r);
            int ai = IndexOf(a), bi = IndexOf(b), ci = IndexOf(c), di = IndexOf(d);

            var engine = new GhostPlaybackEngine(null);
            var policy = new ParsekPlaybackPolicy(engine, NewHost())
            {
                WatchedRecordingIndexOverrideForTesting = () => ai,
            };

            // Before and inside the first successor: that successor, as before.
            Assert.Equal(bi, policy.ResolveWatchSuccessorIndexAt(ai, 50.0));
            Assert.Equal(bi, policy.ResolveWatchSuccessorIndexAt(ai, 116.0));
            // Past it: the piece the clock is in.
            Assert.Equal(ci, policy.ResolveWatchSuccessorIndexAt(ai, 117.0));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Watch successor walked past ended recordings for the warp hide: watched=#" + ai
                    + " first=#" + bi + " successor=#" + ci + " id=c hops=1"));
            Assert.Equal(di, policy.ResolveWatchSuccessorIndexAt(ai, 500.0));
            // Past the line's end: its last piece.
            Assert.Equal(di, policy.ResolveWatchSuccessorIndexAt(ai, 5000.0));
            // Cached inside its window: a repeat ask logs nothing new.
            Assert.Equal(ci, policy.ResolveWatchSuccessorIndexAt(ai, 200.0));
            int before = logLines.Count;
            Assert.Equal(ci, policy.ResolveWatchSuccessorIndexAt(ai, 250.0));
            Assert.Equal(before, logLines.Count);

            // The engine's question keeps the piece the clock is in built, not the ended one.
            Assert.True(engine.IsWatchSuccessorWarpExemptSlot(ci, ai, 250.0));
            Assert.False(engine.IsWatchSuccessorWarpExemptSlot(bi, ai, 250.0));
            Assert.True(engine.IsWatchSuccessorWarpExemptSlot(bi, ai, 110.0));
            Assert.Equal(-1, policy.ResolveWatchSuccessorIndexAt(di, 5000.0));
        }

        // catches: an ended ghost with no mesh kept (the watch waits on it), or a drawn, live or
        // held ghost dropped.
        [Theory]
        [InlineData(true, false, 101.0, 100.0, false, true)]
        [InlineData(true, false, 100.0, 100.0, false, false)]   // still inside its recording
        [InlineData(true, true, 101.0, 100.0, false, false)]    // drawn: the ordinary past-end cleanup
        [InlineData(true, false, 101.0, 100.0, true, false)]    // held by the policy
        [InlineData(false, false, 101.0, 100.0, false, false)]
        [InlineData(true, false, double.NaN, 100.0, false, false)]
        public void ShouldDropEndedUnbuiltGhostAtWarp_TruthTable(bool hasState, bool hasMesh,
            double currentUT, double endUT, bool held, bool expected)
        {
            Assert.Equal(expected, GhostPlaybackEngine.ShouldDropEndedUnbuiltGhostAtWarp(
                hasState, hasMesh, currentUT, endUT, held));
        }

        private static Recording Piece(string id, int index, double start, double end, string chainId = "chain_seam")
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Seam",
                VesselPersistentId = 7u,
                ChainId = chainId,
                ChainIndex = index,
                ChainBranch = 0,
            };
            rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Kerbin" });
            return rec;
        }

        private static ParsekFlight NewHost()
        {
            return (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
        }

        private static int IndexOf(Recording rec)
        {
            var committed = RecordingStore.CommittedRecordings;
            for (int k = 0; k < committed.Count; k++)
                if (ReferenceEquals(committed[k], rec)) return k;
            return -1;
        }
    }

    /// <summary>Source gate: the successor exemption sits with the other warp-hide exemptions.</summary>
    public class WatchSuccessorWarpHideGateTests
    {
        [Fact]
        public void TheEngine_ExemptsTheSuccessorBeforeAnyDispatchReadsTheHide()
        {
            string engine = FarWatchSource.Strip(FarWatchSource.Read("Ghost", "GhostPlaybackEngine.cs"));
            string body = FarWatchSource.Body(engine, "internal void UpdatePlaybackEntry(");
            int watched = body.IndexOf("suppressGhosts = !ExemptWatchedGhostFromWarpHide(i, ctx);", StringComparison.Ordinal);
            int unit = body.IndexOf("UpdateUnitMemberPlayback(", StringComparison.Ordinal);
            int loop = body.IndexOf("UpdateLoopingPlayback(", StringComparison.Ordinal);
            int hide = body.IndexOf("GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(", StringComparison.Ordinal);
            Assert.True(watched >= 0 && unit > watched && loop > watched && hide > watched,
                "the watched exemption (which reads the successor's) precedes every dispatch that reads suppressGhosts");
            Assert.Contains("HideEntryAtWarp(i, traj, f, ctx, state, ghostActive);\n                return;",
                body.Substring(hide).Replace("\r\n", "\n"));
            string hideBody = FarWatchSource.Body(engine, "internal void HideEntryAtWarp(");
            int drop = hideBody.IndexOf("DropEndedUnbuiltGhostAtWarp(i, traj, f, ctx, state);", StringComparison.Ordinal);
            int hidden = hideBody.IndexOf("CountFrameSkip(GhostPlaybackSkipReason.WarpHidden);", StringComparison.Ordinal);
            Assert.True(drop >= 0 && hidden > drop, "the warp hide drops an ended ghost that was never built before it returns");
            string helper = FarWatchSource.Body(engine, "private bool ExemptWatchedGhostFromWarpHide(");
            Assert.Contains("return ExemptWatchSuccessorFromWarpHide(i, ctx);", helper);
            string policy = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekPlaybackPolicy.cs"));
            Assert.Contains("engine.IsWatchSuccessorWarpExemptSlot = (idx, watched, ut) => IsWatchSuccessorWarpExemptSlot(idx, watched, ut);", policy);
        }
    }
}
