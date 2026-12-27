using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo FAR-WATCH-HANDBACK-UNPACK-BOUNCE, measurement 1: the hold release line and the
    /// first-unpacked-ticks summary that let a re-fly of FW-14 and FW-9 tell Parsek's release
    /// timing from stock's own unpack settle. Report-only diagnostics.
    /// </summary>
    public class FarWatchUnpackBounceTests
    {
        private static string Read(string rel)
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers"));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, rel)));
        }

        private static string Body(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing " + signature);
            int open = src.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced " + signature);
        }

        private static int At(string body, string text, int from = 0)
        {
            int i = body.IndexOf(text, from, StringComparison.Ordinal);
            Assert.True(i >= 0, "not found: " + text);
            return i;
        }

        // ---- pure helpers ----

        [Theory]
        [InlineData(100.0, 2207.5, 2107.5)]
        [InlineData(5.0, 5.0, 0.0)]
        [InlineData(10.0, 9.0, double.NaN)]
        [InlineData(double.NaN, 9.0, double.NaN)]
        [InlineData(1.0, double.PositiveInfinity, double.NaN)]
        public void SpanSeconds_NaNUnlessBothFiniteAndForward(double from, double to, double expected)
        {
            double got = FarWatchReturnChecks.SpanSeconds(from, to);
            if (double.IsNaN(expected))
                Assert.True(double.IsNaN(got));
            else
                Assert.Equal(expected, got, 9);
        }

        [Fact]
        public void PeakIndex_FirstLargestFiniteValue()
        {
            Assert.Equal(1, FarWatchReturnChecks.PeakIndex(new[] { 0.1, 0.54, 0.3, 0.54 }, 4));
            Assert.Equal(2, FarWatchReturnChecks.PeakIndex(new[] { double.NaN, 0.2, 0.3 }, 3));
            // Only the first count values are read.
            Assert.Equal(0, FarWatchReturnChecks.PeakIndex(new[] { 0.2, 0.1, 9.0 }, 2));
            Assert.Equal(-1, FarWatchReturnChecks.PeakIndex(new[] { double.NaN, double.PositiveInfinity }, 2));
            Assert.Equal(-1, FarWatchReturnChecks.PeakIndex(new double[0], 0));
            Assert.Equal(-1, FarWatchReturnChecks.PeakIndex(null, 3));
        }

        [Fact]
        public void FirstContactIndex_FirstTickWithAPartOnTheGround()
        {
            Assert.Equal(2, FarWatchReturnChecks.FirstContactIndex(new[] { 0, 0, 1, 3 }, 4));
            Assert.Equal(0, FarWatchReturnChecks.FirstContactIndex(new[] { 2, 0 }, 2));
            Assert.Equal(-1, FarWatchReturnChecks.FirstContactIndex(new[] { 0, 0, 4 }, 2));
            Assert.Equal(-1, FarWatchReturnChecks.FirstContactIndex(null, 2));
        }

        [Fact]
        public void UnpackTrace_FillsToCapacity_KeepsTheFirstTicksFacts()
        {
            var t = new FarWatchUnpackTrace();
            t.Reset();
            for (int i = 0; i < FarWatchUnpackTrace.Capacity - 1; i++)
                Assert.False(t.Add(3 + i, 0.1 * i, 70.0, 0.5, i, i == 0));
            Assert.True(t.Add(99, 0.0, 70.0, 0.5, 1, false));
            Assert.True(t.IsFull);
            Assert.False(t.Add(100, 5.0, 70.0, 0.5, 1, false));
            Assert.Equal(FarWatchUnpackTrace.Capacity, t.Count);
            Assert.Equal(3, t.UnpackAfterTicks);
            Assert.True(t.SkipGroundPositioningAtUnpack);
            Assert.Equal(0.0, t.SrfSpeeds[FarWatchUnpackTrace.Capacity - 1]);
            t.MarkLogged();
            Assert.True(t.Logged);
            t.Reset();
            Assert.Equal(0, t.Count);
            Assert.False(t.Logged);
        }

        // ---- formatters ----

        [Fact]
        public void HoldReleaseGroundLine_IsInvariantAndComplete()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var f = new FarWatchHoldReleaseFacts
                {
                    Target = "ship",
                    Pid = 2905720181u,
                    TerrainWait = true,
                    TeardownTicks = 12,
                    Hit = true,
                    ColliderName = "KSC_LaunchPad_level_2_terrain",
                    ColliderLayer = 15,
                    HitDistanceMeters = 20.4321,
                    ColliderChanges = 1,
                    HeightFromTerrain = 0.4567,
                    Altitude = 70.12345,
                    Situation = "PRELAUNCH",
                    SkipGroundPositioning = false,
                    VesselSpawning = false,
                    VesselPqsMin = 0,
                    VesselPqsMax = 0,
                    BodyPqsMin = 2,
                    BodyPqsMax = 12,
                    AwaySeconds = 2107.34,
                    UnloadedSeconds = 2090.06,
                    LoadedSeconds = 5.26,
                    Unloads = 1,
                };
                Assert.Equal("hold release ground target=ship pid=2905720181 terrainWait=True ticks=12 hit=True "
                    + "collider='KSC_LaunchPad_level_2_terrain' layer=15 hitDistM=20.432 colliderChanges=1 "
                    + "heightFromTerrainM=0.457 altM=70.123 sit=PRELAUNCH skipGroundPositioning=False "
                    + "vesselSpawning=False vesselPqs=0/0 bodyPqs=2/12 awayS=2107.3 unloadedS=2090.1 "
                    + "loadedS=5.3 unloads=1",
                    FarWatchReturnChecks.FormatHoldReleaseGroundLine(f));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void HoldReleaseGroundLine_NoHit_NamesNoCollider()
        {
            var f = new FarWatchHoldReleaseFacts
            {
                Target = "spawned",
                Pid = 7u,
                TerrainWait = false,
                TeardownTicks = 10,
                Hit = false,
                ColliderName = "stale",
                ColliderLayer = 15,
                HitDistanceMeters = 3.0,
                HeightFromTerrain = -1.0,
                Altitude = double.NaN,
                VesselPqsMin = -1,
                VesselPqsMax = -1,
                BodyPqsMin = -1,
                BodyPqsMax = -1,
                AwaySeconds = double.NaN,
                UnloadedSeconds = double.NaN,
                LoadedSeconds = double.NaN,
            };
            Assert.Equal("hold release ground target=spawned pid=7 terrainWait=False ticks=10 hit=False "
                + "collider='(none)' layer=-1 hitDistM=nan colliderChanges=0 heightFromTerrainM=-1.000 "
                + "altM=nan sit=(none) skipGroundPositioning=False vesselSpawning=False vesselPqs=-1/-1 "
                + "bodyPqs=-1/-1 awayS=nan unloadedS=nan loadedS=nan unloads=0",
                FarWatchReturnChecks.FormatHoldReleaseGroundLine(f));
        }

        [Fact]
        public void UnpackTraceLine_ListsTheTicks_PeakAndFirstContact()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var t = new FarWatchUnpackTrace();
                t.Reset();
                t.Add(3, 0.0, 70.1234, 0.512, 0, false);
                t.Add(4, 0.54, 70.1101, 0.499, 2, false);
                t.Add(5, 0.2, 70.1157, 0.503, 3, false);
                Assert.Equal("ship unpack trace shipPid=2905720181 ticks=3 unpackAfterTicks=3 skipGroundPositioning=False "
                    + "srfSpeed=[0.000,0.540,0.200] altM=[70.123,70.110,70.116] heightFromTerrainM=[0.512,0.499,0.503] "
                    + "contactParts=[0,2,3] peakTick=1 peakSrfSpeed=0.540 firstContactTick=1",
                    FarWatchReturnChecks.FormatUnpackTraceLine(2905720181u, t));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void UnpackTraceLine_Empty_SaysNone()
        {
            var t = new FarWatchUnpackTrace();
            t.Reset();
            string expected = "ship unpack trace shipPid=5 ticks=0 unpackAfterTicks=none skipGroundPositioning=unknown "
                + "srfSpeed=[] altM=[] heightFromTerrainM=[] contactParts=[] peakTick=none peakSrfSpeed=nan firstContactTick=none";
            Assert.Equal(expected, FarWatchReturnChecks.FormatUnpackTraceLine(5u, t));
            Assert.Equal(expected, FarWatchReturnChecks.FormatUnpackTraceLine(5u, null));
        }

        // ---- source gates: the wiring no headless cell can reach ----

        // catches: the release line moved off the release (or after the refs clear, where the
        // ship it reads is gone), or the ray's hit no longer recorded.
        [Fact]
        public void ReleaseLine_IsWrittenAtTheRelease_FromTheTerrainWaitRay()
        {
            string main = Read("FarWatchController.cs");
            string finish = Body(main, "private void FinishTeardown()");
            int released = At(finish, "hold released after {0} ticks (terrainWait={1})");
            int line = At(finish, "LogHoldReleaseGround();");
            int arm = At(finish, "ArmShipSettle(ship);");
            int refs = At(finish, "ClearRefs();");
            Assert.True(released < line && line < arm && arm < refs, finish);

            string teardown = Body(main, "private void TickTeardown()");
            int ray = At(teardown, "RaycastGroundUnder(");
            int record = At(teardown, "RecordTeardownHit(hitTerrain, hit);");
            int ready = At(teardown, "terrainReadyTicks = CountReadyTicks(terrainReadyTicks, hitTerrain, tv,");
            Assert.True(ray < record && record < ready, teardown);
            Assert.True(At(teardown, "ResetTeardownHitTrace();") < ray, teardown);

            string trace = Read("FarWatchController.UnpackTrace.cs");
            string log = Body(trace, "private void LogHoldReleaseGround()");
            Assert.Contains("ParsekLog.Info(Tag, FarWatchReturnChecks.FormatHoldReleaseGroundLine(f));", log);
            Assert.Contains("tv.skipGroundPositioning", log);
            Assert.Contains("tv.PQSminLevel", log);
            Assert.Contains("pqs.minLevel", log);
        }

        // catches: the trace sampled after the settle step (one tick late), never flushed when
        // the check ends early, or the load tracking dropped from the running tick.
        [Fact]
        public void UnpackTrace_SampledBeforeTheSettleStep_AndFlushedAtTheVerdict()
        {
            string main = Read("FarWatchController.cs");
            string settle = Body(main, "private void TickShipSettle()");
            int sample = At(settle, "SampleUnpackTrace(s, alive, packed);");
            int step = At(settle, "settleWatch.Step(alive, packed, drift, speed)");
            int flush = At(settle, "LogUnpackTrace();");
            int verdictLine = At(settle, "FormatSettleLine(");
            Assert.True(sample < step && step < flush && flush < verdictLine, settle);

            Assert.Contains("unpackTrace.Reset();", Body(main, "private void ArmShipSettle("));
            Assert.Contains("ResetReleaseTraceState();", Body(main, "private void ResetPerWatchState()"));
            Assert.Contains("MarkHandoverOutForReleaseTrace();", Body(main, "private void BeginHandoverOut()"));
            string tick = Body(main, "internal void Tick()");
            Assert.True(At(tick, "OrbitPhysicsManager.HoldVesselUnpack(2)") < At(tick, "TrackShipLoadForReleaseTrace();"), tick);

            string trace = Read("FarWatchController.UnpackTrace.cs");
            Assert.Contains("ParsekLog.Info(Tag, FarWatchReturnChecks.FormatUnpackTraceLine(settleShipPid, unpackTrace));",
                Body(trace, "private void LogUnpackTrace()"));
        }
    }
}
