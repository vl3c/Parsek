using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A chain whose next piece starts after a stretch nobody recorded (todo SHIP-GONE-IN-A-CHAIN-PAUSE): the ghost
    /// coasts on its end orbit until that piece starts and hands the watch over there; without an orbit it stands
    /// where it ended, and the watch waits with it. Driven through the engine's real completion tail.
    /// </summary>
    [Collection("Sequential")]
    public class ChainPauseCoastTests : IDisposable
    {
        private const string Guid = "bbbbbbbb-0000-0000-0000-00000000000b";
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> calls = new List<string>();

        public ChainPauseCoastTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
        }

        private static Recording Piece(string id, double start, double end, int chainIndex)
        {
            Recording rec = ContinuationCoastSwitchChildTests.Ended(id, start, end, Guid);
            rec.ChainId = "chain";
            rec.ChainIndex = chainIndex;
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        private static int IndexOf(Recording rec) => RecordingStore.CommittedRecordings.ToList().IndexOf(rec);

        private static TrajectoryPlaybackFlags MidChain(Recording first, Recording last, double untilUT = 0)
            => new TrajectoryPlaybackFlags
            {
                recordingId = first.RecordingId, isMidChain = true, chainEndUT = last.EndUT, seamUntilUT = untilUT,
            };

        private GhostPlaybackEngine Engine(Recording first)
        {
            GhostPlaybackEngine engine = ContinuationCoastSwitchChildTests.MakeEngine();
            engine.ghostStates[IndexOf(first)] = new GhostPlaybackState { vesselName = first.VesselName };
            return engine;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Pause_GhostCoastsUntilTheNextPiece_AndHandsAWatchOverOnce(bool watched)
        {
            Recording first = Piece("a", 100, 200, 0), next = Piece("b", 430, 500, 1);
            int fi = IndexOf(first), ni = IndexOf(next);
            double ut = 200.5;
            bool nextDrawn = false;
            GhostPlaybackEngine engine = Engine(first);
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => ut, () => 10f, () => watched ? fi : -1, calls, () => nextDrawn);

            engine.RunPastEndFrameTailForTesting(fi, first, MidChain(first, next), ut, queueCompletion: true);

            Assert.True(policy.continuationCoasts.ContainsKey("a"));
            Assert.True(engine.HasGhost(fi));
            Assert.Contains(logLines, l => l.Contains(watched ? "the watched ghost coasts" : "Ghost coasts")
                && l.Contains("until=430.0") && l.Contains("id=b"));

            ut = 429.0;
            policy.UpdateContinuationCoasts();
            Assert.Contains("position:a", calls);
            Assert.DoesNotContain(calls, c => c.StartsWith("transfer:", StringComparison.Ordinal));
            Assert.True(engine.HasGhost(fi));

            ut = 430.1;
            nextDrawn = true;
            policy.UpdateContinuationCoasts();
            policy.UpdateContinuationCoasts();
            Assert.Equal(watched ? 1 : 0, calls.Count(c => c == "transfer:" + ni));
            Assert.DoesNotContain("exit-watch", calls);
            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(fi));
        }

        // catches: a watch lost because the coast waited for a recording of a single moment, which is never
        // drawn, while the ship flew on in the recording that began in that same moment.
        [Theory]
        [InlineData(430.0)]
        [InlineData(460.0)]
        public void NextPieceHoldsASingleMoment_TheCoastWaitsForTheRecordingThatFliesOn(double fliesOnFromUT)
        {
            Recording first = Piece("a", 100, 200, 0), moment = Piece("moment", 430, 430, 1);
            Recording fliesOn = ContinuationCoastSwitchChildTests.Ended("flies-on", fliesOnFromUT, 900, Guid);
            RecordingStore.AddRecordingWithTreeForTesting(fliesOn);
            int fi = IndexOf(first);
            double ut = 200.5;
            GhostPlaybackEngine engine = Engine(first);
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => ut, () => 10f, () => fi, calls, () => ut > fliesOnFromUT);

            engine.RunPastEndFrameTailForTesting(fi, first, MidChain(first, moment), ut, queueCompletion: true);
            Assert.Equal("flies-on", policy.continuationCoasts["a"].TakeoverRecordingId);
            Assert.Equal(fliesOnFromUT, policy.continuationCoasts["a"].TakeoverUT);

            ut = fliesOnFromUT + 0.1;
            policy.UpdateContinuationCoasts();
            Assert.Contains("transfer:" + IndexOf(fliesOn), calls);
            Assert.DoesNotContain("exit-watch", calls);
        }

        [Fact]
        public void PieceThatFlies_IsTheNextOneItself_UnlessAnotherGoesOnFromItsMoment()
        {
            Recording first = Piece("a", 100, 200, 0), moment = Piece("moment", 430, 430, 1);
            Recording earlier = ContinuationCoastSwitchChildTests.Ended("earlier", 150, 440, Guid);
            var alone = new List<Recording> { first, moment };
            Assert.Equal(1, ParsekPlaybackPolicy.ResolvePieceThatFlies(1, alone, null));
            Assert.Equal(1, ParsekPlaybackPolicy.ResolvePieceThatFlies(
                1, new List<Recording> { first, moment, earlier }, null));

            Recording next = ContinuationCoastSwitchChildTests.Ended("next", 430, 500, Guid);
            Recording later = ContinuationCoastSwitchChildTests.Ended("later", 430, 900, Guid);
            Assert.Equal(1, ParsekPlaybackPolicy.ResolvePieceThatFlies(1, new List<Recording> { first, next, later }, null));
            Assert.Equal(2, ParsekPlaybackPolicy.ResolvePieceThatFlies(1, new List<Recording> { first, moment, later }, null));
            Assert.Equal(1, ParsekPlaybackPolicy.ResolvePieceThatFlies(1, new List<Recording> { first, moment, later },
                new Dictionary<string, TimelineInactiveReason> { { "later", TimelineInactiveReason.RewindRetired } }));
        }

        [Theory]
        // pause end, clock, why there is no coast
        [InlineData(200.4, 200.1)]      // a split: the ghost is carried over it
        [InlineData(203.0, 203.5)]      // the next piece has begun (warp stepped over the pause)
        [InlineData(200.0, 200.1)]      // no pause at all
        public void NoPauseToCoast_NoCoast(double nextStartUT, double ut)
        {
            Recording first = Piece("a", 100, 200, 0), next = Piece("b", nextStartUT, 500, 1);
            GhostPlaybackEngine engine = Engine(first);
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => ut, () => 10f, () => -1, calls, () => false);

            engine.RunPastEndFrameTailForTesting(
                IndexOf(first), first, MidChain(first, next), ut, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
        }

        [Fact]
        public void NextPieceRetiredByARewind_NoCoast()
        {
            Recording first = Piece("a", 100, 200, 0), next = Piece("b", 430, 500, 1);
            var scenario = new ParsekScenario();
            scenario.RecordingRewindRetirements.Add(new RecordingRewindRetirement { RecordingId = "b" });
            ParsekScenario.SetInstanceForTesting(scenario);
            GhostPlaybackEngine engine = Engine(first);
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => 200.5, () => 10f, () => -1, calls, () => false);

            engine.RunPastEndFrameTailForTesting(
                IndexOf(first), first, MidChain(first, next), 200.5, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
        }

        [Fact]
        public void PauseOnTheGround_StandsUntilTheNextPiece_AndTheWatchWaitsForItsStart()
        {
            Recording first = Piece("a", 100, 200, 0), next = Piece("b", 203, 500, 1);
            first.TerminalStateValue = TerminalState.Landed;
            first.TerminalOrbitBody = null;
            int fi = IndexOf(first);
            GhostPlaybackEngine engine = Engine(first);
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => 200.5, () => 10f, () => fi, calls, () => false);
            float until = 0, max = 0;
            double pending = 0;
            policy.StartEndWatchHoldOverrideForTesting = (u, p, m) => { until = u; pending = p; max = m; };

            engine.RunPastEndFrameTailForTesting(fi, first, MidChain(first, next, 203), 200.5, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
            Assert.Contains(logLines, l => l.Contains("chain pause without an orbit to coast on"));
            Assert.Contains(logLines, l => l.Contains("Mid-chain watch hold started for #" + fi));
            Assert.Equal(203.0, pending, 6);
            Assert.True(until > 10f && max >= until);
            Assert.True(engine.HasGhost(fi));
        }

        [Theory]
        // stamped start of the next piece, clock, still standing
        [InlineData(203.0, 203.9, true)]
        [InlineData(203.0, 204.3, false)]
        [InlineData(5000.0, 4999.0, true)]
        [InlineData(5000.0, 5001.3, false)]
        [InlineData(0.0, 200.9, true)]
        [InlineData(0.0, 201.3, false)]
        public void StandingGhost_LastsForThePauseAndAMoment(double untilUT, double laterUT, bool stands)
        {
            Recording first = Piece("a", 100, 200, 0), next = Piece("b", 203, 500, 1);
            int fi = IndexOf(first), ni = IndexOf(next);
            GhostPlaybackEngine engine = Engine(first);
            engine.IsGhostHeld = i => false;
            engine.ResolveChainNextIndex = i => i == fi ? ni : -1;

            engine.RunPastEndFrameTailForTesting(fi, first, MidChain(first, next, untilUT), 200.1, queueCompletion: true);
            engine.RunPastEndFrameTailForTesting(fi, first, MidChain(first, next, untilUT), laterUT, queueCompletion: false);

            Assert.Equal(stands, engine.HasGhost(fi));
        }

        // catches: a ghost that began to stand late (after a warp or a watch) and stood on past the start of the next piece,
        // beside the real ship.
        [Theory]
        [InlineData(4999.0, true)]
        [InlineData(5000.9, true)]
        [InlineData(5001.3, false)]
        [InlineData(6500.0, false)]
        public void StandingGhost_GoesAtTheNextPiecesStart_HoweverLateItBeganToStand(double laterUT, bool stands)
        {
            Recording first = Piece("a", 100, 200, 0), next = Piece("b", 5000, 5500, 1);
            int fi = IndexOf(first), ni = IndexOf(next);
            GhostPlaybackEngine engine = Engine(first);
            engine.IsGhostHeld = i => false;
            engine.ResolveChainNextIndex = i => i == fi ? ni : -1;

            engine.RunPastEndFrameTailForTesting(fi, first, MidChain(first, next, 5000), 4000, queueCompletion: true);
            Assert.True(engine.HasGhost(fi));
            engine.RunPastEndFrameTailForTesting(fi, first, MidChain(first, next, 5000), laterUT, queueCompletion: false);

            Assert.Equal(stands, engine.HasGhost(fi));
        }

        [Fact]
        public void StandingGhost_FirstAskedAfterTheNextPieceBegan_DoesNotStand()
        {
            Recording first = Piece("a", 100, 200, 0), next = Piece("b", 5000, 5500, 1);
            int fi = IndexOf(first), ni = IndexOf(next);
            GhostPlaybackEngine engine = Engine(first);
            engine.IsGhostHeld = i => false;
            engine.ResolveChainNextIndex = i => i == fi ? ni : -1;

            engine.RunPastEndFrameTailForTesting(fi, first, MidChain(first, next, 5000), 5400, queueCompletion: true);

            Assert.False(engine.HasGhost(fi));
        }

        // catches: a landed ghost the warp hid once and that then stayed invisible for the rest of the pause.
        [Fact]
        public void StandingGhost_HiddenByAWarp_IsShownAgainAfterIt_ButNotWhileItIsFarOrHasNoPlace()
        {
            Recording first = Piece("a", 100, 200, 0), next = Piece("b", 5000, 5500, 1);
            int fi = IndexOf(first), ni = IndexOf(next);
            first.TerminalStateValue = TerminalState.Landed;
            first.TerminalOrbitBody = null;
            first.Points.Add(new TrajectoryPoint { ut = 200, bodyName = "Mun" });
            var world = new StandingWorld();
            var engine = new GhostPlaybackEngine(world)
            {
                DestroyGhostResourcesOverrideForTesting = state => { },
                IsGhostHeld = i => false,
                ResolveChainNextIndex = i => i == fi ? ni : -1,
                ResolvePlaybackDistanceOverride = (i, traj, state, ut) => world.Distance,
                ResolvePlaybackActiveVesselDistanceOverride = (i, traj, state, ut) => world.Distance,
            };
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName, ghost = FakeLoadedGhost() };
            bool? shown = null;
            engine.SetStandingGhostVisibleOverrideForTesting = (state, visible) => { shown = visible; return true; };
            TrajectoryPlaybackFlags flags = MidChain(first, next, 5000);
            bool? ShownAt(double ut, float warp, bool queue = false)
            {
                shown = null;
                engine.lastFrameWarpRate = warp;
                engine.RunPastEndFrameTailForTesting(fi, first, flags, ut, queueCompletion: queue);
                Assert.True(engine.HasGhost(fi));
                return shown;
            }

            Assert.True(ShownAt(201, 1f, queue: true));
            Assert.False(ShownAt(1000, 1000f));
            Assert.True(ShownAt(2000, 1f));
            Assert.Contains(logLines, l => l.Contains("Standing ghost shown") && l.Contains("id=a"));

            world.Distance = 500000;
            Assert.False(ShownAt(2001, 1f));
            world.Distance = 300;
            Assert.True(ShownAt(2002, 1f));

            world.HasNoPlace = true;
            Assert.False(ShownAt(2003, 1f));
            world.HasNoPlace = false;
            Assert.True(ShownAt(2004, 1f));
        }

        internal static UnityEngine.GameObject FakeLoadedGhost()
        {
            var ghost = (UnityEngine.GameObject)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(UnityEngine.GameObject));
            typeof(UnityEngine.Object).GetField("m_CachedPtr",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(ghost, new IntPtr(1));
            return ghost;
        }

        internal sealed class StandingWorld : IGhostPositioner
        {
            internal double Distance = 300;
            internal bool HasNoPlace;

            private void Place(GhostPlaybackState state) => state.anchorRetiredThisFrame |= HasNoPlace;

            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => Place(state);
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) => Place(state);
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double bracketBeforeUT, out double bracketAfterUT)
            {
                bracketBeforeUT = bracketAfterUT = double.NaN;
                return false;
            }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) => Place(state);
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) => Place(state);
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) => Place(state);
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => Place(state);
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out UnityEngine.Vector3 worldPosition)
            {
                worldPosition = UnityEngine.Vector3.zero;
                return false;
            }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
                => new ZoneRenderingResult { hiddenByZone = distance > 100000 };
        }
    }
}
