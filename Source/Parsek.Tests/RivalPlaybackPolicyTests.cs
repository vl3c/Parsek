using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalPlaybackPolicy"/> (multiplayer R3W-06) on a real engine: a rival ghost goes when
    /// its flight is over, and nothing is held, handed on or spawned.
    /// </summary>
    [Collection("Sequential")]
    public class RivalPlaybackPolicyTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<int> destroyed = new List<int>();
        private readonly GhostPlaybackEngine engine;
        private readonly RivalFlight flight;

        public RivalPlaybackPolicyTests()
        {
            ParsekLog.ResetTestOverrides();
            // Test classes outside this collection run beside it and share the sink: keep this thread's lines.
            int testThread = Environment.CurrentManagedThreadId;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (Environment.CurrentManagedThreadId == testThread)
                    logLines.Add(line);
            };
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            // Lets a headless engine frame run to its end.
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = () => 1f;
            engine = NewEngine();
            engine.OnGhostDestroyed += e => destroyed.Add(e.Index);
            flight = RivalFlightWithPoints("ana", "rec1", 100, 200);
        }

        public void Dispose()
        {
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = null;
            DiagnosticsState.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>An engine for frames past a flight's end, which reach no positioner.</summary>
        internal static GhostPlaybackEngine NewEngine()
            => new GhostPlaybackEngine(new GhostSpawnFrameBudgetTests.UnreachedPositioner())
                { DestroyGhostResourcesOverrideForTesting = s => { } };

        internal static RivalFlight RivalFlightWithPoints(string player, string rec, double startUT, double endUT)
        {
            RivalFlight f = RivalFlightHeaderOnly(player, rec, startUT, endUT);
            Assert.True(f.AttachPayload(new RivalFlightPayload
            {
                Points = new List<TrajectoryPoint> { At(startUT), At(endUT) },
            }, name => null, out string reason), reason);
            return f;
        }

        internal static RivalFlight RivalFlightHeaderOnly(string player, string rec, double startUT, double endUT,
            bool playable = true, TerminalState? end = null, bool endIsLinkedOldTip = false)
            => new RivalFlight(new RivalFlightHeader
            {
                PlayerId = player, RecordingId = rec, VesselName = "Kerbal X", RecordingFormatVersion = 2,
                StartUT = startUT, EndUT = endUT, Playable = playable, TerrainHeightAtEnd = double.NaN,
                TerminalStateValue = end, EndIsLinkedOldTip = endIsLinkedOldTip,
            });

        private static TrajectoryPoint At(double ut)
            => new TrajectoryPoint
            {
                ut = ut, bodyName = "Kerbin", rotation = new Quaternion(0f, 0f, 0f, 1f),
                recordedGroundClearance = double.NaN,
            };

        private void Frame(double ut)
            => engine.UpdatePlayback(new IPlaybackTrajectory[] { flight },
                new[] { new TrajectoryPlaybackFlags { recordingId = flight.RecordingId, chainEndUT = flight.EndUT } },
                new FrameContext { currentUT = ut, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1 });

        [Fact]
        public void NothingIsHeldAndNoSlotHasANextPiece()
        {
            // Values an own lane would have set: the policy must not leave them standing.
            engine.IsGhostHeld = i => true;
            engine.ResolveChainNextIndex = i => i + 1;
            new RivalPlaybackPolicy(engine);
            Assert.Null(engine.IsGhostHeld);
            Assert.Null(engine.ResolveChainNextIndex);
        }

        [UnityEntryFact]
        public void AFlightThatThrows_LeavesTheOtherRivalsTheirFrame()
        {
            // The same recording id in two players' saves: the pause is one player's flight, not both.
            var flights = new List<RivalFlight> { flight, RivalFlightWithPoints("bob", "rec1", 100, 200) };
            var asked = new List<int>();
            engine.MayBuildGhost = slot =>
            {
                asked.Add(slot);
                if (slot == 0)
                    throw new InvalidOperationException("one bad rival flight");
                return false;
            };
            var flags = new TrajectoryPlaybackFlags[2];
            var verdicts = new RivalLaneVerdict[2];
            var frame = new FrameContext { currentUT = 150, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1 };
            for (int n = 0; n < 2; n++)
            {
                RivalLaneFrame.ComputeFlags(flights, 150, 30, p => true, flags, verdicts);
                engine.UpdatePlayback(flights, flags, frame);
            }

            Assert.Equal(new[] { 0, 1, 1 }, asked);
            Assert.True(engine.IsPlaybackEntryPausedForTesting("rec1/ana", 0));
            Assert.False(engine.IsPlaybackEntryPausedForTesting("rec1/bob", 0));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("id=rec1/ana") && l.Contains("one bad rival flight"));
        }

        [UnityEntryFact]
        public void FlightOver_TheGhostIsDestroyedOnceAndNoSpawnIsCounted()
        {
            new RivalPlaybackPolicy(engine);
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = "Kerbal X" };
            int failures = DiagnosticsState.health.spawnFailures;

            Frame(201);
            Assert.Empty(engine.ghostStates);
            Frame(202);
            Frame(203);

            Assert.Equal(new[] { 0 }, destroyed);
            Assert.Equal(failures, DiagnosticsState.health.spawnFailures);
            Assert.Contains(logLines, l => l.Contains("[Engine]") && l.Contains("destroyed (rival flight over)"));
            // The destroy re-arms the engine's completion once, and then it is quiet.
            Assert.Equal(new[] { "ghost=destroy", "ghost=none" },
                logLines.Where(l => l.Contains("[RivalLane] flight over player=ana rec=rec1 slot=0"))
                    .Select(l => l.Substring(l.LastIndexOf(' ') + 1)).ToArray());
            Assert.Single(logLines, l => l.Contains("[RivalLane] ghost destroyed player=ana rec=rec1"));
        }

        [UnityEntryFact]
        public void Disposed_ItHearsNothingMore()
        {
            var policy = new RivalPlaybackPolicy(engine);
            policy.Dispose();
            logLines.Clear();
            engine.IsGhostHeld = i => true;
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = "Kerbal X" };
            Frame(201);
            Assert.True(engine.ghostStates.ContainsKey(0));
            engine.DestroyGhost(0, flight);
            Assert.DoesNotContain(logLines, l => l.Contains("[RivalLane]"));
        }
    }
}
