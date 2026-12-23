using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The near-ghost rule between 50x and 100x measures from the watched ghost at the clock of the
    /// frame, not from where last frame left it (todo REENTRY-FIRE-300M-REACH, review of PR 3278).
    /// The tests drive the engine's pass frame by frame: 50 physics ticks a second, each 2 s of
    /// game time at 100x, read at the frame rate under test, so a frame holds no, one or two ticks.
    /// </summary>
    [Collection("Sequential")]
    public class NearGhostWatchClockTests : IDisposable
    {
        private const double Beside = 300.0;
        private readonly List<string> logLines = new List<string>();

        public NearGhostWatchClockTests()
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

        private static MockTrajectory Traj(string id, double start = 100, double end = 100000)
        {
            var t = new MockTrajectory().WithTimeRange(start, end);
            t.RecordingId = id;
            return t;
        }

        private static List<IPlaybackTrajectory> Trajs(params MockTrajectory[] trajs)
            => trajs.Cast<IPlaybackTrajectory>().ToList();

        private static FrameContext Ctx(double ut, int watched = 0, float warp = 100f, long cycle = -1)
            => new FrameContext
            {
                currentUT = ut, warpRate = warp, protectedIndex = watched, protectedLoopCycleIndex = cycle,
            };

        private static double ClockAt(int frame, int fps) => 500.0 + Math.Floor((frame + 0.5) * 50.0 / fps) * 2.0;

        /// <summary>Two ghosts in formation at <paramref name="speed"/>, the second
        /// <see cref="Beside"/> m off and falling behind at <paramref name="drift"/>.</summary>
        private sealed class Formation
        {
            public double Speed, Drift, FrameUT, LastFrameUT;
            public bool WorldFollowsTheWatch;
            public readonly List<double> AskedWatchedUTs = new List<double>();

            public bool Place(int i, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, out Vector3d place)
            {
                if (i == 0) AskedWatchedUTs.Add(ut);
                // A far watch's floating origin rides the drone beside the watched ghost.
                double origin = WorldFollowsTheWatch ? Speed * FrameUT : 0.0;
                place = new Vector3d(Speed * ut - i * Drift * (ut - 500.0) - origin, i * Beside, 0.0);
                return true;
            }

            // What the rule read before: the second ghost's place at this frame's clock from the
            // watched ghost's transform, which last frame placed.
            public double DistanceFromLastFramesTransform(
                int i, IPlaybackTrajectory traj, GhostPlaybackState state, double ut)
                => Math.Sqrt(Beside * Beside + Math.Pow(Speed * (ut - LastFrameUT), 2));
        }

        private static GhostPlaybackEngine NewEngine(Formation formation) => new GhostPlaybackEngine(null)
        {
            ResolvePlaybackPlace = formation.Place,
            ResolvePlaybackDistanceOverride = formation.DistanceFromLastFramesTransform,
        };

        public static IEnumerable<object[]> SpeedsAndFrameRates()
        {
            foreach (double speed in new[] { 0.0, 300.0, 1000.0, 1150.0, 1500.0, 2200.0, 3400.0, 9500.0 })
                foreach (int fps in new[] { 40, 60, 120 })
                    foreach (bool far in new[] { false, true })
                        yield return new object[] { speed, fps, far };
        }

        // catches: a distance from the watched ghost's transform of last frame to the other ghost's
        // place of this frame: 61 on/off changes in 3 s at 1500 m/s and 60 fps.
        [Theory]
        [MemberData(nameof(SpeedsAndFrameRates))]
        public void AStageBesideTheWatchedGhost_IsDrawnOnEveryFrame(double speed, int fps, bool farWatch)
        {
            var formation = new Formation { Speed = speed, WorldFollowsTheWatch = farWatch, LastFrameUT = 500.0 };
            GhostPlaybackEngine engine = NewEngine(formation);
            var trajs = Trajs(Traj("watched"), Traj("stage"));
            var flags = new TrajectoryPlaybackFlags[2];
            var ticksSeen = new HashSet<double>();
            int frames = 3 * fps, drawn = 0, changes = 0;
            bool last = true;
            for (int f = 0; f < frames; f++)
            {
                double ut = ClockAt(f, fps);
                ticksSeen.Add((ut - formation.LastFrameUT) / 2.0);
                formation.FrameUT = ut;
                engine.UpdateNearWarpKeep(trajs, flags, Ctx(ut));
                bool kept = engine.IsNearWarpKept(1);
                if (kept) drawn++;
                if (kept != last) changes++;
                last = kept;
                // The detail level is judged from the same viewer.
                Assert.Equal(Beside, engine.ResolvePlaybackDistance(1, trajs[1], null, ut, Vector3d.zero), 3);
                formation.LastFrameUT = ut;
            }
            Assert.Equal(frames, drawn);
            Assert.Equal(0, changes);
            Assert.Single(logLines, l => l.Contains("near ghosts at warp: near="));
            if (fps == 40) Assert.Contains(2.0, ticksSeen);
            else Assert.Contains(0.0, ticksSeen);
        }

        [Theory]
        [InlineData(40)]
        [InlineData(60)]
        [InlineData(120)]
        public void AStageFallingBehind_LeavesOnce(int fps)
        {
            var formation = new Formation { Speed = 2200.0, Drift = 30.0, LastFrameUT = 500.0 };
            GhostPlaybackEngine engine = NewEngine(formation);
            var trajs = Trajs(Traj("watched"), Traj("stage"));
            var flags = new TrajectoryPlaybackFlags[2];
            int changes = 0;
            bool last = true;
            for (int f = 0; f < 3 * fps; f++)
            {
                double ut = ClockAt(f, fps);
                engine.UpdateNearWarpKeep(trajs, flags, Ctx(ut));
                if (engine.IsNearWarpKept(1) != last) changes++;
                last = engine.IsNearWarpKept(1);
            }
            Assert.False(last);
            Assert.Equal(1, changes);
            Assert.Equal(2, logLines.Count(l => l.Contains("near ghosts at warp: near=")));   // in, out
        }

        // A continuation coast beside the watched ghost: placed at this frame's clock before it is
        // asked about, so it is measured from the same viewer, not from the ship on the pad.
        [Fact]
        public void ACoastPastItsEnd_IsMeasuredFromTheWatchedGhost()
        {
            var formation = new Formation { Speed = 2200.0 };
            GhostPlaybackEngine engine = NewEngine(formation);
            var trajs = Trajs(Traj("watched"), Traj("stage"));
            engine.UpdateNearWarpKeep(trajs, new TrajectoryPlaybackFlags[2], Ctx(700));
            Assert.True(engine.IsNearThisFramesViewer(new Vector3d(2200.0 * 700, Beside, 0), wasNear: false));
            Assert.False(engine.IsNearThisFramesViewer(Vector3d.zero, wasNear: true));
        }

        // --- the watched ghost past its end ---

        [Fact]
        public void AWatchedGhostHeldPastItsEnd_IsWhereItsHoldDrawsIt()
        {
            var formation = new Formation { Speed = 2200.0 };
            GhostPlaybackEngine engine = NewEngine(formation);
            var asked = new List<double>();
            engine.ResolveHeldGhostPlace = (int i, IPlaybackTrajectory t, double ut, out Vector3d place) =>
            {
                asked.Add(ut);
                place = new Vector3d(2200.0 * ut, 0, 0);   // its end orbit goes on
                return true;
            };
            var trajs = Trajs(Traj("watched", end: 600), Traj("stage"));
            for (int f = 0; f < 180; f++)
            {
                engine.UpdateNearWarpKeep(trajs, new TrajectoryPlaybackFlags[2], Ctx(ClockAt(f, 60)));
                Assert.True(engine.IsNearWarpKept(1));
            }
            Assert.Equal(602.0, asked[0]);
            Assert.All(formation.AskedWatchedUTs, ut => Assert.True(ut <= 600.0));
        }

        // Nothing holds it yet, or it blew up: the near ghosts keep the answer they had.
        [Fact]
        public void AWatchedGhostWithNoPlace_ChangesNothing()
        {
            var formation = new Formation { Speed = 2200.0 };
            GhostPlaybackEngine engine = NewEngine(formation);
            var trajs = Trajs(Traj("watched", end: 600), Traj("stage"), Traj("far"));
            var flags = new TrajectoryPlaybackFlags[3];
            GhostPlaybackEngine.PlaybackPlaceResolver two = engine.ResolvePlaybackPlace;
            engine.ResolvePlaybackPlace =
                (int i, IPlaybackTrajectory t, GhostPlaybackState s, double ut, out Vector3d place) =>
                {
                    two(i, t, s, ut, out place);
                    if (i == 2) place.y += 50000.0;
                    return true;
                };
            engine.UpdateNearWarpKeep(trajs, flags, Ctx(599));
            for (int f = 0; f < 60; f++)
            {
                engine.UpdateNearWarpKeep(trajs, flags, Ctx(601 + 2 * f));
                Assert.True(engine.IsNearWarpKept(1));
                Assert.False(engine.IsNearWarpKept(2));
            }
            Assert.True(engine.IsNearThisFramesViewer(Vector3d.zero, wasNear: true));
            Assert.False(engine.IsNearThisFramesViewer(Vector3d.zero, wasNear: false));
            Assert.Single(logLines, l => l.Contains("near ghosts at warp: near="));
        }

        // Debris outside its recorded coverage is not drawn: it takes no place among the three and
        // is not asked for a position.
        [Fact]
        public void RetiredDebris_IsNotCounted()
        {
            var formation = new Formation { Speed = 2200.0 };
            GhostPlaybackEngine engine = NewEngine(formation);
            MockTrajectory debris = Traj("debris");
            debris.IsDebris = true;
            debris.ParentAnchorRecordingId = "watched";
            debris.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative, startUT = 100, endUT = 200,
                frames = new List<TrajectoryPoint>(), anchorRecordingId = "watched",
            });
            var trajs = Trajs(Traj("watched"), Traj("stage"), debris);
            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(debris, 700));
            engine.UpdateNearWarpKeep(trajs, new TrajectoryPlaybackFlags[3], Ctx(700));
            Assert.True(engine.IsNearWarpKept(1));
            Assert.False(engine.IsNearWarpKept(2));
            Assert.Contains(logLines, l => l.Contains("near ghosts at warp: near=1 "));
        }

        // --- the watched ghost before its start, and on a loop clock ---

        [Fact]
        public void AWatchedGhostBeforeItsStart_StandsAtItsFirstPoint()
        {
            var formation = new Formation();
            GhostPlaybackEngine engine = NewEngine(formation);
            var trajs = Trajs(Traj("watched", start: 800), Traj("stage"));
            engine.UpdateNearWarpKeep(trajs, new TrajectoryPlaybackFlags[2], Ctx(700));
            Assert.Equal(new[] { 800.0 }, formation.AskedWatchedUTs);
        }

        private static GhostPlaybackState LoopCopy(double lastLiveUT, double lastDrawnUT, long cycle)
            => new GhostPlaybackState
            {
                loopTurnBackBodies = new LoopTurnBackBodies(null, null, null),
                loopTurnBackLiveUT = lastLiveUT,
                loopReplayOffsetSeconds = lastLiveUT - lastDrawnUT,
                loopCycleIndex = cycle,
            };

        private double WatchedUT(GhostPlaybackEngine engine, Formation formation,
            List<IPlaybackTrajectory> trajs, double ut, long cycle = -1)
        {
            formation.AskedWatchedUTs.Clear();
            engine.UpdateNearWarpKeep(trajs, new TrajectoryPlaybackFlags[trajs.Count], Ctx(ut, cycle: cycle));
            return Assert.Single(formation.AskedWatchedUTs);
        }

        [Theory]
        [InlineData(5000.0, 200.0, 5002.0, 202.0)]     // one tick on
        [InlineData(5000.0, 200.0, 5000.0, 200.0)]     // a frame without a tick
        [InlineData(5000.0, 299.0, 5004.0, 300.0)]     // reaches the end of its window
        [InlineData(5000.0, 300.0, 5002.0, 300.0)]     // stands there until the next cycle
        public void AWatchedLoop_RunsOnItsOwnClock(double lastLive, double lastDrawn, double now, double expected)
        {
            var formation = new Formation { Speed = 2200.0 };
            GhostPlaybackEngine engine = NewEngine(formation);
            MockTrajectory loop = Traj("loop", 100, 1000);
            loop.LoopPlayback = true;
            loop.LoopStartUT = 150;
            loop.LoopEndUT = 300;
            GhostPlaybackState copy = LoopCopy(lastLive, lastDrawn, 3);
            engine.ghostStates[0] = copy;
            Assert.Equal(expected, WatchedUT(engine, formation, Trajs(loop, Traj("stage")), now, cycle: 3));
            // The positioner turns a body-fixed stretch back by live minus drawn.
            Assert.Equal(now, copy.loopTurnBackLiveUT);
        }

        [Fact]
        public void AnOlderWatchedCopy_IsReadOnItsOwnCycle_NeverTheBoundarySecondary()
        {
            var formation = new Formation();
            GhostPlaybackEngine engine = NewEngine(formation);
            MockTrajectory loop = Traj("loop", 100, 1000);
            loop.LoopPlayback = true;
            GhostPlaybackState secondary = LoopCopy(5000, 900, 4);
            secondary.isBoundaryOverlapSecondary = true;
            engine.ghostStates[0] = LoopCopy(5000, 200, 5);
            engine.overlapGhosts[0] = new List<GhostPlaybackState> { secondary, LoopCopy(5000, 700, 4) };
            Assert.Equal(702.0, WatchedUT(engine, formation, Trajs(loop), 5002, cycle: 4));
            Assert.Equal(202.0, WatchedUT(engine, formation, Trajs(loop), 5002, cycle: 5));
        }

        [Fact]
        public void AWatchedMissionMember_ReadsTheMissionsClock_AndStandsAtItsEnd()
        {
            var formation = new Formation();
            GhostPlaybackEngine engine = NewEngine(formation);
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { 0 }, 100, 1000, 2000, 10000);
            engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 } }));
            // Last drawn elsewhere (a hold of the mission's clock): the clock is asked, not the offset.
            engine.ghostStates[0] = LoopCopy(10400, 450, 0);
            var trajs = Trajs(Traj("member", 100, 1000));
            Assert.Equal(502.0, WatchedUT(engine, formation, trajs, 10402));
            Assert.Equal(1000.0, WatchedUT(engine, formation, trajs, 11500));   // between two launches
        }

        [Fact]
        public void AWatchedLoopNotDrawnYet_HasNoPlace()
        {
            var formation = new Formation();
            GhostPlaybackEngine engine = NewEngine(formation);
            MockTrajectory loop = Traj("loop");
            loop.LoopPlayback = true;
            engine.UpdateNearWarpKeep(Trajs(loop, Traj("stage")), new TrajectoryPlaybackFlags[2], Ctx(700));
            engine.ghostStates[0] = new GhostPlaybackState();   // never placed on a loop clock
            engine.UpdateNearWarpKeep(Trajs(loop, Traj("stage")), new TrajectoryPlaybackFlags[2], Ctx(700));
            Assert.Empty(formation.AskedWatchedUTs);
            Assert.False(engine.IsNearWarpKept(1));
        }

        // --- cost and wiring ---

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AWatchedFrame_AllocatesNothing(bool looped)
        {
            MethodInfo counter = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (counter == null) return;   // a runtime without the per-thread counter
            var engine = new GhostPlaybackEngine(null)
            {
                ResolvePlaybackPlace = (int i, IPlaybackTrajectory t, GhostPlaybackState s, double ut, out Vector3d place) =>
                {
                    place = new Vector3d(2200.0 * ut, i * 10.0, 0);
                    return true;
                },
            };
            MockTrajectory watched = Traj("watched");
            watched.LoopPlayback = looped;
            if (looped) engine.ghostStates[0] = LoopCopy(500, 500, 0);
            var trajs = Trajs(watched, Traj("a"), Traj("b"));
            var flags = new TrajectoryPlaybackFlags[3];
            FrameContext ctx = Ctx(600);
            var read = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), counter);
            for (int f = 0; f < 50; f++) engine.UpdateNearWarpKeep(trajs, flags, ctx);
            long before = read();
            for (int f = 0; f < 500; f++) engine.UpdateNearWarpKeep(trajs, flags, ctx);
            Assert.Equal(0L, read() - before);
            Assert.True(engine.IsNearWarpKept(1));
        }

        private static string Source(params string[] path)
            => SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(new[]
            {
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek",
            }.Concat(path).ToArray())));

        // The headless host cannot build the flight scene, so the two resolvers are read from the source.
        [Fact]
        public void TheFlightScene_GivesBothPlacesTheSameResolver()
        {
            string flight = Source("Controllers", "ParsekFlight.cs");
            Assert.Matches(@"engine\.ResolvePlaybackPlace =[^;]*Positioner\.TryResolvePlaybackWorldPosition\(\s*index, traj, state, playbackUT, out place\);", flight);
            Assert.Contains("engine.ResolveHeldGhostPlace = PlaybackHost.TryResolveHeldGhostPlace;", flight);
            string keep = Source("Ghost", "GhostPlaybackEngine.NearWarpKeep.cs");
            int viewer = keep.IndexOf("nearViewerKnown = TryResolveNearViewer(trajectories, ctx, out nearViewerPlace);", StringComparison.Ordinal);
            int ghosts = keep.IndexOf("TryResolveNearViewerDistance(i, traj, state, ctx.currentUT,", StringComparison.Ordinal);
            Assert.True(viewer > 0 && ghosts > viewer, "viewer=" + viewer + " ghosts=" + ghosts);
            Assert.DoesNotContain("activeVesselPos", keep);
        }
    }
}
