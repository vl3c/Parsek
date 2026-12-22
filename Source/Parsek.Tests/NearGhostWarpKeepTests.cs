using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The few ghosts around the viewer stay drawn up to 100x (owner words 2026-12-16, todo
    /// REENTRY-FIRE-300M-REACH): at most three moving timeline ghosts within the near range leave
    /// the warp mesh hide between 50x and 100x; with more, all of them hide above 50x as before.
    /// </summary>
    [Collection("Sequential")]
    public class NearGhostWarpKeepTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly Dictionary<int, double> distances = new Dictionary<int, double>();

        public NearGhostWarpKeepTests()
        {
            ParsekLog.ResetTestOverrides();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // The one constant; the distances below are parts of it.
        private const double Range = DistanceThresholds.GhostFlight.NearGhostRangeMeters;

        private GhostPlaybackEngine NewEngine() => new GhostPlaybackEngine(null)
        {
            ResolvePlaybackPlace = PlaceAtDistance,
        };

        // The viewer (the ship, or the watched ghost when a test watches one) stands at the origin.
        private bool PlaceAtDistance(
            int i, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, out Vector3d place)
        {
            bool known = distances.TryGetValue(i, out double d);
            place = new Vector3d(known ? d : 0.0, 0.0, 0.0);
            return known;
        }

        private static MockTrajectory Traj(string id, double start = 100, double end = 1000)
        {
            var t = new MockTrajectory().WithTimeRange(start, end);
            t.RecordingId = id;
            t.VesselName = "V-" + id;
            return t;
        }

        private static List<IPlaybackTrajectory> Trajs(int n)
        {
            var list = new List<IPlaybackTrajectory>();
            for (int i = 0; i < n; i++) list.Add(Traj("t" + i));
            return list;
        }

        private static FrameContext Ctx(float warp, double ut = 500, int watched = -1, bool map = false)
            => new FrameContext { currentUT = ut, warpRate = warp, protectedIndex = watched, mapViewEnabled = map };

        private static string Kept(GhostPlaybackEngine e, int n)
        {
            string s = "";
            for (int i = 0; i < n; i++) s += e.IsNearWarpKept(i) ? "1" : "0";
            return s;
        }

        // --- pure rule ---

        [Theory]
        [InlineData(false, 1f, false)]
        [InlineData(false, 50f, false)]     // still drawn by the ordinary rule
        [InlineData(false, 50.1f, true)]
        [InlineData(false, 100f, true)]
        [InlineData(false, 100.1f, false)]
        [InlineData(false, 1000f, false)]
        [InlineData(true, 100f, false)]     // the map hides nothing
        public void Band_IsAboveTheHideRateUpTo100x(bool map, float rate, bool expected)
            => Assert.Equal(expected, GhostPlaybackLogic.IsNearGhostWarpBand(map, rate));

        [Theory]
        [InlineData(303.0, false, true)]    // the owner's stage when its fire went out
        [InlineData(Range, false, true)]
        [InlineData(Range + 1.0, false, false)]
        [InlineData(Range + 1.0, true, true)]    // hovering at the limit: stays
        [InlineData(Range * 1.149, true, true)]
        [InlineData(Range * 1.151, true, false)]
        [InlineData(double.NaN, true, false)]
        [InlineData(double.MaxValue, true, false)]
        [InlineData(-1.0, true, false)]
        public void Near_EntersAtTheRangeAndLeavesFartherOut(double distance, bool wasNear, bool expected)
            => Assert.Equal(expected, GhostPlaybackLogic.IsNearGhostAtWarp(distance, wasNear));

        [Theory]
        [InlineData(1, false, 0, true)]
        [InlineData(3, false, 0, true)]
        [InlineData(4, false, 1, false)]
        [InlineData(4, true, 1, true)]
        [InlineData(4, true, 10, true)]
        [InlineData(4, true, 11, false)]
        public void Keep_UpToThree_WithAGraceForTheDrawnOnes(int count, bool wasKept, int over, bool expected)
            => Assert.Equal(expected, GhostPlaybackLogic.KeepNearGhostAtWarp(count, wasKept, over));

        // --- the engine's pass ---

        [Fact]
        public void ThreeNear_StayDrawnAt100x_FarOnesHide()
        {
            GhostPlaybackEngine engine = NewEngine();
            List<IPlaybackTrajectory> trajs = Trajs(5);
            var flags = new TrajectoryPlaybackFlags[5];
            distances[0] = Range * 0.13; distances[1] = Range * 0.65; distances[2] = Range - 1; distances[3] = Range * 4; // 4: unknown
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f));
            Assert.Equal("11100", Kept(engine, 5));
            Assert.Contains(logLines, l => l.Contains("[Engine]")
                && l.Contains("near ghosts at warp: near=3 limit=3 range=" + (int)Range + "m kept drawn warp=100x"));

            int before = logLines.Count;
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f));
            Assert.Equal(before, logLines.Count);   // written on a change only

            // Outside the band nothing is kept by this rule.
            foreach (float rate in new[] { 50f, 1000f })
            {
                engine.UpdateNearWarpKeep(trajs, flags, Ctx(rate));
                Assert.Equal("00000", Kept(engine, 5));
            }
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f, map: true));
            Assert.Equal("00000", Kept(engine, 5));
        }

        [Fact]
        public void FourNear_AllHide_AndNoneBlinksWhenAFourthOnlyBrushesTheSet()
        {
            GhostPlaybackEngine engine = NewEngine();
            List<IPlaybackTrajectory> trajs = Trajs(4);
            var flags = new TrajectoryPlaybackFlags[4];
            for (int i = 0; i < 4; i++) distances[i] = Range * 0.2;
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f));
            Assert.Equal("0000", Kept(engine, 4));  // never drawn at this warp: no grace

            // Three drawn, then a fourth for a few frames (a seam overlap): the three stay, the
            // newcomer does not pop in.
            engine = NewEngine();
            distances[3] = Range * 2;
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f));
            Assert.Equal("1110", Kept(engine, 4));
            distances[3] = Range * 0.2;
            for (int f = 0; f < GhostPlaybackLogic.NearGhostOverLimitGraceFrames; f++)
            {
                engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f));
                Assert.Equal("1110", Kept(engine, 4));
            }
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f));
            Assert.Equal("0000", Kept(engine, 4));  // there to stay: all hide, as above 50x today
            Assert.Contains(logLines, l => l.Contains("near=4 limit=3 range=" + (int)Range + "m hidden warp=100x"));
        }

        // catches: two ghosts trading places at the limit switching the whole set on and off.
        [Fact]
        public void AFourthHoveringAtTheLimit_DoesNotToggleTheSet()
        {
            GhostPlaybackEngine engine = NewEngine();
            List<IPlaybackTrajectory> trajs = Trajs(4);
            var flags = new TrajectoryPlaybackFlags[4];
            for (int i = 0; i < 4; i++) distances[i] = Range * 0.2;
            var seen = new List<string>();
            for (int f = 0; f < 60; f++)
            {
                distances[3] = Range + (f % 2 == 0 ? -5 : 5);
                engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f));
                string now = Kept(engine, 4);
                if (seen.Count == 0 || seen[seen.Count - 1] != now) seen.Add(now);
            }
            Assert.Equal(new List<string> { "0000" }, seen);
        }

        [Fact]
        public void OnlyGhostsTheHideWouldTake_Count()
        {
            GhostPlaybackEngine engine = NewEngine();
            engine.IsWatchSuccessorWarpExemptSlot = (i, w, ut) => i == 1;
            engine.IsContinuationCoastTakeover = (i, ut) => i == 2;
            var trajs = Trajs(9);
            var flags = new TrajectoryPlaybackFlags[9];
            for (int i = 0; i < 9; i++) distances[i] = Range * 0.2;
            // 0 watched, 1 its successor, 2 a coast's takeover
            flags[3].skipGhost = true;
            trajs[4] = Traj("later", 600, 900);             // not started
            trajs[5] = Traj("ended", 100, 400);             // over
            ((MockTrajectory)trajs[6]).LoopPlayback = true; // a looped copy
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f, watched: 0));
            Assert.Equal("000000011", Kept(engine, 9));
            Assert.Contains(logLines, l => l.Contains("near=2 limit=3"));
        }

        // catches: a ghost drawn at 100x frozen in hiding at its own end, its explosion put off
        // until the warp drops.
        [Fact]
        public void AKeptGhostWhoseRecordingEnds_StaysUntilItsEndRan()
        {
            GhostPlaybackEngine engine = NewEngine();
            var trajs = Trajs(1);
            var flags = new TrajectoryPlaybackFlags[1];
            distances[0] = Range * 0.3;
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f, ut: 999));
            Assert.True(engine.IsNearWarpKept(0));
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f, ut: 1001));
            Assert.True(engine.IsNearWarpKept(0));

            // One that was never drawn at this warp gains nothing from having ended.
            engine = NewEngine();
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(100f, ut: 1001));
            Assert.False(engine.IsNearWarpKept(0));
        }

        [Fact]
        public void ASteadyFrame_AllocatesNothing()
        {
            if (AllocatedBytesMethod == null) return;   // a runtime without the per-thread counter
            GhostPlaybackEngine engine = NewEngine();
            var trajs = Trajs(40);
            var flags = new TrajectoryPlaybackFlags[40];
            for (int i = 0; i < 40; i++) distances[i] = i < 3 ? Range * 0.2 : Range * 20;
            FrameContext ctx = Ctx(100f);
            var read = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);
            for (int f = 0; f < 50; f++) engine.UpdateNearWarpKeep(trajs, flags, ctx);
            long before = read();
            for (int f = 0; f < 500; f++) engine.UpdateNearWarpKeep(trajs, flags, ctx);
            Assert.Equal(0L, read() - before);
            Assert.Equal("1110", Kept(engine, 4));
        }

        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        // The headless host cannot enter the per-ghost body (it calls Unity), so the two lines
        // that join the rule to the frame are read from the source.
        [Fact]
        public void TheFrameAsksTheRule_BeforeItsLoop_AndTheHideHonoursIt()
        {
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Ghost", "GhostPlaybackEngine.cs")));
            int pass = src.IndexOf("UpdateNearWarpKeep(trajectories, flags, ctx);", StringComparison.Ordinal);
            int loop = src.IndexOf("UpdatePlaybackEntry(\n", StringComparison.Ordinal);
            if (loop < 0) loop = src.IndexOf("UpdatePlaybackEntry(\r\n", StringComparison.Ordinal);
            Assert.True(pass > 0 && loop > pass, "pass=" + pass + " loop=" + loop);
            int exempt = src.IndexOf("if (suppressGhosts && IsNearWarpKept(i))", StringComparison.Ordinal);
            int hide = src.IndexOf("if (suppressGhosts && GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(", StringComparison.Ordinal);
            Assert.True(exempt > loop && hide > exempt, "exempt=" + exempt + " hide=" + hide);
        }
    }
}
