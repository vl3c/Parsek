using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// GPE2-5: one recording whose playback throws stays alone. Driven through the real entry point,
    /// <see cref="GhostPlaybackEngine.UpdatePlayback"/>: the other recordings still get their frame and
    /// their completion (the event that spawns the real vessel), the failing one is paused for 10 s of
    /// real time or until the committed list changes, a retry never sends a completion twice, and a
    /// handler that throws while the frame tail delivers events loses none of the later events.
    /// UnityEntryFact: the engine's frame tail has bodies that call Unity, so the mono run (CI) carries it.
    /// </summary>
    [Collection("Sequential")]
    public class OneFailingRecordingPlaybackTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private double realtime = 1000.0;

        public OneFailingRecordingPlaybackTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackEngine.MeshTraceUTOverrideForTesting = () => 12345.0;
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = () => (float)realtime;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostPlaybackEngine.MeshTraceUTOverrideForTesting = null;
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = null;
            PlaybackEntryFailurePause.ThrowForRecordingIdForTesting = null;
            ParsekSettings.CurrentOverrideForTesting = null;
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>A trajectory that throws when the engine reads one of its members.</summary>
        private sealed class FailingTrajectory : MockTrajectory, IPlaybackTrajectory
        {
            public bool ThrowOnPoints;
            public bool ThrowOnLoopAnchor;

            List<TrajectoryPoint> IPlaybackTrajectory.Points
            {
                get
                {
                    if (ThrowOnPoints)
                        throw new InvalidOperationException("one bad recording");
                    return Points;
                }
            }

            uint IPlaybackTrajectory.LoopAnchorVesselId
            {
                get
                {
                    if (ThrowOnLoopAnchor)
                        throw new InvalidOperationException("one bad loop recording");
                    return LoopAnchorVesselId;
                }
            }
        }

        private static FailingTrajectory Flight(string id, double startUT = 100, double endUT = 200)
        {
            var t = new FailingTrajectory { RecordingId = id, VesselName = "Ship " + id };
            t.WithTimeRange(startUT, endUT);
            return t;
        }

        private static TrajectoryPlaybackFlags Flags(string id, double chainEndUT = 200, bool needsSpawn = false)
            => new TrajectoryPlaybackFlags { recordingId = id, chainEndUT = chainEndUT, needsSpawn = needsSpawn };

        private static FrameContext Frame(double ut, int stateVersion = 7) => new FrameContext
        {
            currentUT = ut,
            warpRate = 1f,
            protectedIndex = -1,
            protectedLoopCycleIndex = -1,
            committedStateVersion = stateVersion,
        };

        private sealed class Harness
        {
            internal readonly GhostPlaybackEngine Engine = new GhostPlaybackEngine(new NoopPositioner());
            internal readonly List<string> Completions = new List<string>();
            internal Harness()
            {
                Engine.OnPlaybackCompleted += e =>
                    Completions.Add(e.Flags.recordingId + (e.LoopFirstRun ? ":first-run" : string.Empty));
            }

            internal Exception Run(List<IPlaybackTrajectory> trajs, TrajectoryPlaybackFlags[] flags, FrameContext ctx)
                => Record.Exception(() => Engine.UpdatePlayback(trajs, flags, ctx));
        }

        // ---- 1. the failing recording first, in the middle and last -------------------------

        private void AssertOneFailingFlightLeavesTheOthersAlone(int badIndex)
        {
            var ids = new[] { "a", "b", "c" };
            var trajs = ids.Select(id => (IPlaybackTrajectory)Flight(id)).ToList();
            ((FailingTrajectory)trajs[badIndex]).ThrowOnPoints = true;
            var flags = ids.Select(id => Flags(id)).ToArray();
            var h = new Harness();

            Exception ex = h.Run(trajs, flags, Frame(500));

            Assert.Null(ex);
            var expected = ids.Where((id, k) => k != badIndex).ToList();
            Assert.Equal(expected, h.Completions);
            Assert.Equal(1, h.Engine.FailedPlaybackEntryCountForTesting);
            Assert.True(h.Engine.IsPlaybackEntryPausedForTesting(ids[badIndex], 7));
            Assert.Contains(logLines, l => l.Contains("[WARN][Engine]")
                && l.Contains("id=" + ids[badIndex])
                && l.Contains("vessel='Ship " + ids[badIndex] + "'")
                && l.Contains("InvalidOperationException: one bad recording"));
        }

        [UnityEntryFact]
        public void Control_ThreeGoodFlights_EachCompletes()
        {
            var ids = new[] { "a", "b", "c" };
            var trajs = ids.Select(id => (IPlaybackTrajectory)Flight(id)).ToList();
            var h = new Harness();

            Assert.Null(h.Run(trajs, ids.Select(id => Flags(id)).ToArray(), Frame(500)));

            Assert.Equal(ids, h.Completions);
            Assert.Equal(0, h.Engine.FailedPlaybackEntryCountForTesting);
        }

        [UnityEntryFact]
        public void WithGhostTracingOn_AFailedFlightIsInTheTraces_AndTheFrameKeepsItsEvents()
        {
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings { ghostRenderTracing = true };
            var trajs = new List<IPlaybackTrajectory> { Flight("a"), Flight("b") };
            ((FailingTrajectory)trajs[0]).ThrowOnPoints = true;
            var h = new Harness();

            Assert.Null(h.Run(trajs, new[] { Flags("a"), Flags("b") }, Frame(500)));

            Assert.Equal(new[] { "b" }, h.Completions);
            Assert.Contains(logLines, l => l.Contains("[GhostCensus] ut=500.0")
                && l.Contains(FlightGhostCensus.ReasonPlaybackFailed));
            Assert.Contains(logLines, l => l.Contains("#0:threw=InvalidOperationException"));
        }

        [UnityEntryFact]
        public void TheFirstFlightThrows_TheOthersStillComplete() => AssertOneFailingFlightLeavesTheOthersAlone(0);

        [UnityEntryFact]
        public void TheMiddleFlightThrows_TheOthersStillComplete() => AssertOneFailingFlightLeavesTheOthersAlone(1);

        [UnityEntryFact]
        public void TheLastFlightThrows_TheOthersStillComplete() => AssertOneFailingFlightLeavesTheOthersAlone(2);

        // ---- the fault injector of the in-game category OneFailingRecording (lane KSG-2) ----

        [UnityEntryFact]
        public void TheFaultInjector_FailsOnlyTheRecordingItNames_AndOnlyWhileArmed()
        {
            var ids = new[] { "a", "b", "c" };
            var trajs = ids.Select(id => (IPlaybackTrajectory)Flight(id)).ToList();
            var flags = ids.Select(id => Flags(id)).ToArray();
            var h = new Harness();

            Assert.Null(PlaybackEntryFailurePause.ThrowForRecordingIdForTesting);
            PlaybackEntryFailurePause.ThrowForRecordingIdForTesting = "a";
            Assert.Null(h.Run(trajs, flags, Frame(500)));
            Assert.Equal(new[] { "b", "c" }, h.Completions);

            PlaybackEntryFailurePause.ThrowForRecordingIdForTesting = null;
            realtime += PlaybackEntryFailurePause.PauseSeconds + 1;
            Assert.Null(h.Run(trajs, flags, Frame(501)));
            Assert.Equal(new[] { "b", "c", "a" }, h.Completions);
            Assert.Equal(0, h.Engine.FailedPlaybackEntryCountForTesting);
        }

        [Fact]
        public void TheFaultInjector_LeftArmedByACancelledTest_IsClearedByTheNextScene()
        {
            PlaybackEntryFailurePause.ThrowForRecordingIdForTesting = "a";
            var engine = new GhostPlaybackEngine(null);
            Assert.Equal(0, engine.FailedPlaybackEntryCountForTesting);
            Assert.Null(PlaybackEntryFailurePause.ThrowForRecordingIdForTesting);
        }

        [Fact]
        public void TheLaneReadsTheProductsLines()
        {
            string spec = System.IO.File.ReadAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "scenarios",
                "KSG-2-one-recording-throws-others-play-on.toml"));
            var pins = System.Text.RegularExpressions.Regex.Matches(spec, "^  \"(.*)\",\r?$",
                    System.Text.RegularExpressions.RegexOptions.Multiline)
                .Cast<System.Text.RegularExpressions.Match>()
                .Select(m => m.Groups[1].Value.Replace("\\\\", "\\")).ToList();
            PlaybackEntryFailurePause.ThrowForRecordingIdForTesting = "rsc-loop-0001";
            Exception thrown = Assert.Throws<InvalidOperationException>(
                () => PlaybackEntryFailurePause.ThrowIfArmedForTesting("rsc-loop-0001"));

            foreach (string[] c in new[]
            {
                new[] { "flight", "Engine", "ghost-hidden" },
                new[] { "space-center", "KSCGhost", "ghosts-hidden=1" },
            })
            {
                logLines.Clear();
                PlaybackEntryFailurePause.LogFailure(c[1], c[0], 0, "rsc-loop-0001", "Spawn Control Loop",
                    thrown, 1, c[2], PlaybackEntryFailurePause.PauseSeconds);
                string marks = "MISSIONMARK label=ksg2-flight ut=60\n" + (c[0] == "flight" ? "" : "MISSIONMARK label=ksg2-spacecenter ut=60\n");
                string log = marks + Assert.Single(logLines) + "\nMISSIONMARK label=ksg2-spacecenter ut=60\n";
                Assert.Matches(Assert.Single(pins, p => p.Contains("threw, contained: scene=" + c[0] + " ")), log);

                string summary = InGameTests.OneFailingRecordingInGameTests.FormatSummary(c[0], 0,
                    "Spawn Control Loop", 1, "Spawn Control Overlap", 2, 0, 900, 890, 0, 1234567, true, true);
                string pin = Assert.Single(pins, p => p.Contains("summary: scene=" + c[0] + " "));
                Assert.Matches(pin, summary);
                Assert.DoesNotMatch(pin, summary.Replace("laterVesselPid=1234567", "laterVesselPid=0"));
            }
        }

        [UnityEntryFact]
        public void TheFirstFailureCarriesTheStack_TheRepeatsAreRateLimited()
        {
            var bad = Flight("bad");
            bad.ThrowOnPoints = true;
            var trajs = new List<IPlaybackTrajectory> { bad };
            var flags = new[] { Flags("bad") };
            var h = new Harness();

            h.Run(trajs, flags, Frame(500));
            realtime += 11;
            h.Run(trajs, flags, Frame(501));
            realtime += 11;
            h.Run(trajs, flags, Frame(502));

            var failures = logLines.Where(l => l.Contains("[Engine]") && l.Contains("id=bad")
                && l.Contains("InvalidOperationException")).ToList();
            Assert.Single(failures.Where(l => l.Contains("failures=1")));
            Assert.Contains("FailingTrajectory", failures.First(l => l.Contains("failures=1")));
            // The second failure prints within the repeat window only once (rate-limited per id).
            Assert.Equal(2, failures.Count);
            Assert.DoesNotContain("FailingTrajectory", failures[1]);
        }

        // ---- 3. the pause ends, a recovered recording plays again -------------------------

        [UnityEntryFact]
        public void AFailedFlightIsPausedTenSeconds_ThenRetried_AndCompletesWhenItRecovered()
        {
            var bad = Flight("bad");
            bad.ThrowOnPoints = true;
            var trajs = new List<IPlaybackTrajectory> { Flight("a"), bad };
            var flags = new[] { Flags("a"), Flags("bad") };
            var h = new Harness();

            h.Run(trajs, flags, Frame(500));
            Assert.Equal(new[] { "a" }, h.Completions);

            // Recovered, but still inside its pause: not tried, so no completion yet.
            bad.ThrowOnPoints = false;
            realtime += 9.5;
            Assert.Null(h.Run(trajs, flags, Frame(501)));
            Assert.Equal(new[] { "a" }, h.Completions);
            Assert.Equal(1, h.Engine.FailedPlaybackEntryCountForTesting);

            // The pause ran out: tried again, plays, completes once and is forgotten.
            realtime += 1.0;
            Assert.Null(h.Run(trajs, flags, Frame(502)));
            Assert.Equal(new[] { "a", "bad" }, h.Completions);
            Assert.Equal(0, h.Engine.FailedPlaybackEntryCountForTesting);
            Assert.Contains(logLines, l => l.Contains("[INFO][Engine]") && l.Contains("works again")
                && l.Contains("id=bad") && l.Contains("failures=1"));

            realtime += 1.0;
            h.Run(trajs, flags, Frame(503));
            Assert.Equal(new[] { "a", "bad" }, h.Completions);
        }

        [UnityEntryFact]
        public void ACommittedListChange_EndsThePauseAtOnce()
        {
            var bad = Flight("bad");
            bad.ThrowOnPoints = true;
            var trajs = new List<IPlaybackTrajectory> { bad };
            var flags = new[] { Flags("bad") };
            var h = new Harness();

            h.Run(trajs, flags, Frame(500, stateVersion: 7));
            bad.ThrowOnPoints = false;
            realtime += 1.0;
            h.Run(trajs, flags, Frame(501, stateVersion: 7));
            Assert.Empty(h.Completions);

            h.Run(trajs, flags, Frame(502, stateVersion: 8));
            Assert.Equal(new[] { "bad" }, h.Completions);
        }

        [UnityEntryFact]
        public void RemovingAnEarlierRecording_DoesNotMoveThePause()
        {
            var bad = Flight("bad");
            bad.ThrowOnPoints = true;
            var h = new Harness();
            var trajs = new List<IPlaybackTrajectory> { Flight("a"), bad };
            h.Run(trajs, new[] { Flags("a"), Flags("bad") }, Frame(500));
            Assert.Equal(new[] { "a" }, h.Completions);

            // "a" leaves the list: the engine shifts its index-keyed state, "bad" is now #0 and a new
            // recording takes #1, the index "bad" failed at. Same committed-list version, so only the
            // key decides: "bad" stays paused, the newcomer plays.
            h.Engine.ReindexAfterDelete(0);
            bad.ThrowOnPoints = false;
            var shifted = new List<IPlaybackTrajectory> { bad, Flight("newcomer") };
            realtime += 1.0;
            Assert.Null(h.Run(shifted, new[] { Flags("bad"), Flags("newcomer") }, Frame(501)));

            Assert.Equal(new[] { "a", "newcomer" }, h.Completions);
            Assert.True(h.Engine.IsPlaybackEntryPausedForTesting("bad", 7));
            Assert.False(h.Engine.IsPlaybackEntryPausedForTesting("newcomer", 7));

            realtime += 10.0;
            h.Run(shifted, new[] { Flags("bad"), Flags("newcomer") }, Frame(502));
            Assert.Equal(new[] { "a", "newcomer", "bad" }, h.Completions);
        }

        // ---- 2. a recording that fails after its completion was sent ----------------------

        [UnityEntryFact]
        public void AThrowAfterTheLoopFirstRunSpawnWasQueued_IsNotQueuedAgainOnTheRetry()
        {
            // A looping flight past its first run queues its one spawn completion at the top of its
            // entry, then throws later in the same entry (the loop dispatch).
            var loop = Flight("loop");
            loop.WithLoop(10);
            loop.ThrowOnLoopAnchor = true;
            var trajs = new List<IPlaybackTrajectory> { loop, Flight("b") };
            var flags = new[] { Flags("loop", needsSpawn: true), Flags("b") };
            var h = new Harness();

            Assert.Null(h.Run(trajs, flags, Frame(500)));
            Assert.Equal(new[] { "loop:first-run", "b" }, h.Completions);
            Assert.Equal(1, h.Engine.FailedPlaybackEntryCountForTesting);

            // Retried after its pause (and again after the next one): the latch the throw left set
            // keeps the spawn completion from going out a second time.
            realtime += 11.0;
            Assert.Null(h.Run(trajs, flags, Frame(510)));
            Assert.Contains(logLines, l => l.Contains("id=loop") && l.Contains("failures=2"));
            realtime += 11.0;
            Assert.Null(h.Run(trajs, flags, Frame(520)));
            Assert.Equal(new[] { "loop:first-run", "b" }, h.Completions);
            Assert.Equal(1, h.Engine.FailedPlaybackEntryCountForTesting);
        }

        // ---- the frame tail: one throwing handler loses no later event --------------------

        [UnityEntryFact]
        public void AHandlerThatThrowsForOneCompletion_LosesNoLaterCompletion_AndTheDeliveryIsNotRepeated()
        {
            var trajs = new List<IPlaybackTrajectory> { Flight("a"), Flight("b"), Flight("c") };
            var flags = new[] { Flags("a"), Flags("b"), Flags("c") };
            var engine = new GhostPlaybackEngine(new NoopPositioner());
            var seen = new List<string>();
            engine.OnPlaybackCompleted += e =>
            {
                seen.Add(e.Flags.recordingId);
                if (e.Flags.recordingId == "a")
                    throw new NullReferenceException("policy failed for a");
            };

            Assert.Null(Record.Exception(() => engine.UpdatePlayback(trajs, flags, Frame(500))));
            Assert.Equal(new[] { "a", "b", "c" }, seen);
            Assert.Contains(logLines, l => l.Contains("[WARN][Engine]") && l.Contains("Deferred completed event handler threw")
                && l.Contains("id=a") && l.Contains("NullReferenceException: policy failed for a"));

            // With no ghost left to clean up, the next frame does not complete it again.
            Assert.Null(Record.Exception(() => engine.UpdatePlayback(trajs, flags, Frame(501))));
            Assert.Equal(new[] { "a", "b", "c" }, seen);
        }

        [UnityEntryFact]
        public void AHandlerThatThrows_WhileTheGhostIsStillThere_CompletesOnceMoreAfterTheCleanup_AndThenNoMore()
        {
            var trajs = new List<IPlaybackTrajectory> { Flight("a"), Flight("b") };
            var flags = new[] { Flags("a"), Flags("b") };
            var engine = new GhostPlaybackEngine(new NoopPositioner()) { DestroyGhostResourcesOverrideForTesting = s => { } };
            engine.ghostStates[0] = new GhostPlaybackState { recordingId = "a", vesselName = "Ship a" };
            var seen = new List<string>();
            engine.OnPlaybackCompleted += e =>
            {
                seen.Add(e.Flags.recordingId);
                if (e.Flags.recordingId == "a")
                    throw new NullReferenceException("policy failed for a");
            };

            for (int frame = 0; frame < 5; frame++)
                Assert.Null(Record.Exception(() => engine.UpdatePlayback(trajs, flags, Frame(500 + frame))));

            Assert.False(engine.ghostStates.ContainsKey(0));
            Assert.Equal(new[] { "a", "b", "a" }, seen);
        }

        // ---- leftovers ---------------------------------------------------------------------

        [UnityEntryFact]
        public void ALeftoverTimeSlicedBuild_IsDiscardedWhenItsEntryThrows()
        {
            var bad = Flight("bad");
            bad.ThrowOnPoints = true;
            var trajs = new List<IPlaybackTrajectory> { Flight("a"), bad };
            var h = new Harness();
            var state = new GhostPlaybackState
            {
                vesselName = "Ship bad",
                recordingId = "bad",
                pendingVisualBuild = new PendingGhostVisualBuild { rootName = "Parsek_Timeline_1" },
            };
            h.Engine.ghostStates[1] = state;

            Assert.Null(h.Run(trajs, new[] { Flags("a"), Flags("bad") }, Frame(500)));

            Assert.Null(state.pendingVisualBuild);
            Assert.True(h.Engine.ghostStates.ContainsKey(1), "the slot's state is kept, only the broken build goes");
            Assert.Contains(logLines, l => l.Contains("id=bad") && l.Contains("cleanup=pending-build-discarded"));
        }

        // The early debris end plays its splash and explosion with a built ghost only, which the
        // headless host cannot make, so its order is read from the source: the completion is queued
        // with the completion marks, before the ending effects, so an effect that throws cannot leave
        // the slot marked completed with no completion sent.
        [Fact]
        public void TheEarlyDebrisEnd_QueuesItsCompletion_BeforeItsEndingEffects()
        {
            string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Ghost", "GhostPlaybackEngine.Completion.cs");
            string src = SourceScanText.StripCommentsAndMaskLiterals(SourceScanText.ReadSourceText(path));
            int at = src.IndexOf("private bool TryHandleEarlyDestroyedDebrisCompletion(", StringComparison.Ordinal);
            string body = SourceScanText.BraceMatchedBlock(src, src.IndexOf('{', at));
            int marks = body.IndexOf("earlyDestroyedDebrisCompleted.Add(index);", StringComparison.Ordinal);
            int queued = body.IndexOf("deferredCompletedEvents.Add(", StringComparison.Ordinal);
            int splash = body.IndexOf("EvaluateGhostSplashAtEnd(", StringComparison.Ordinal);
            int boom = body.IndexOf("TriggerExplosionIfDestroyed(", StringComparison.Ordinal);
            Assert.True(marks > 0 && queued > marks && splash > queued && boom > splash,
                $"marks={marks} queued={queued} splash={splash} boom={boom}");
        }

        private sealed class NoopPositioner : IGhostPositioner
        {
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double a, out double b)
            { a = double.NaN; b = double.NaN; return false; }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) { }
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) { }
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) { }
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out UnityEngine.Vector3 p)
            { p = default(UnityEngine.Vector3); return false; }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
                => default(ZoneRenderingResult);
        }
    }
}
