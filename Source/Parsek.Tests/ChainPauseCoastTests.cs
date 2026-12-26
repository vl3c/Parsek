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
    }
}
