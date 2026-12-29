using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalLaneFrame"/> (multiplayer R3W-07): which rival flights a frame plays, which it
    /// leaves out and why, and which payloads it opens next.
    /// </summary>
    [Collection("Sequential")]
    public class RivalLaneFrameTests : IDisposable
    {
        private const double Lead = 30.0;
        private readonly List<string> logLines = new List<string>();

        public RivalLaneFrameTests()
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
        }

        public void Dispose()
        {
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = null;
            DiagnosticsState.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static readonly Func<string, bool> AllShown = p => true;

        private static RivalFlight Closed(string rec, double startUT, double endUT, string player = "ana", bool playable = true)
            => RivalPlaybackPolicyTests.RivalFlightHeaderOnly(player, rec, startUT, endUT, playable);

        /// <summary>An opened flight of [100, 200] with nothing to draw inside (140, 160).</summary>
        private static RivalFlight OpenWithAGap()
        {
            RivalFlight f = Closed("rec1", 100, 200);
            Assert.True(f.AttachPayload(new RivalFlightPayload
            {
                Points = new[] { 100.0, 200.0 }.Select(ut => new TrajectoryPoint
                {
                    ut = ut, bodyName = "Kerbin", rotation = new Quaternion(0f, 0f, 0f, 1f),
                    recordedGroundClearance = double.NaN,
                }).ToList(),
                NotDrawnWindows = new List<RivalUtWindow> { new RivalUtWindow { StartUT = 140, EndUT = 160 } },
            }, name => null, out string reason), reason);
            return f;
        }

        private static TrajectoryPlaybackFlags FlagsAt(RivalFlight flight, double ut, bool shown, out RivalLaneVerdict verdict)
        {
            var flags = new TrajectoryPlaybackFlags[1];
            var verdicts = new RivalLaneVerdict[1];
            RivalLaneFrame.ComputeFlags(new[] { flight }, ut, Lead, p => shown, flags, verdicts);
            verdict = verdicts[0];
            return flags[0];
        }

        private static string VerdictAt(RivalFlight flight, double ut, bool shown = true)
        {
            FlagsAt(flight, ut, shown, out RivalLaneVerdict verdict);
            return verdict.ToString();
        }

        [Fact]
        public void TruthTable()
        {
            RivalFlight closed = Closed("rec1", 100, 200), open = OpenWithAGap();
            RivalFlight unplayable = Closed("rec2", 100, 200, playable: false);

            // A payload not attached: the window is [start - lead, end], both ends inside.
            Assert.Equal("OutsideWindow", VerdictAt(closed, 69.9));
            Assert.Equal("Pending", VerdictAt(closed, 70));
            Assert.Equal("Pending", VerdictAt(closed, 150));
            Assert.Equal("Pending", VerdictAt(closed, 200));
            Assert.Equal("OutsideWindow", VerdictAt(closed, 200.1));

            // Attached: played from the lead on, and past the end, where the engine ends it.
            Assert.Equal("OutsideWindow", VerdictAt(open, 69.9));
            Assert.Equal("Play", VerdictAt(open, 70));
            Assert.Equal("Play", VerdictAt(open, 140));
            Assert.Equal("NotDrawn", VerdictAt(open, 150));
            Assert.Equal("Play", VerdictAt(open, 160));
            Assert.Equal("Play", VerdictAt(open, 500));

            // Hidden wins over the clock, unplayable over hidden.
            Assert.Equal("Hidden", VerdictAt(open, 150, shown: false));
            Assert.Equal("Hidden", VerdictAt(closed, 0, shown: false));
            Assert.Equal("Unplayable", VerdictAt(unplayable, 150, shown: false));
            Assert.Equal("Unplayable", VerdictAt(unplayable, 0));
        }

        [Fact]
        public void EveryFlagButTheSkipIsTheSameInEveryVerdict()
        {
            RivalFlight closed = Closed("rec1", 100, 200), open = OpenWithAGap();
            var seen = new HashSet<RivalLaneVerdict>();
            foreach (RivalFlight f in new[] { closed, open, Closed("rec1", 100, 200, playable: false) })
            foreach (bool shown in new[] { true, false })
            foreach (double ut in new[] { 0.0, 120.0, 150.0, 500.0 })
            {
                TrajectoryPlaybackFlags flags = FlagsAt(f, ut, shown, out RivalLaneVerdict verdict);
                seen.Add(verdict);
                bool skip = verdict != RivalLaneVerdict.Play;
                Assert.Equal(new TrajectoryPlaybackFlags
                {
                    skipGhost = skip,
                    skipReason = skip ? GhostPlaybackSkipReason.HostFiltered : GhostPlaybackSkipReason.None,
                    chainEndUT = 200,
                    recordingId = "rec1/ana",
                }, flags);
            }
            Assert.Equal(6, seen.Count);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ACrashTheRivalFlewOnFrom_PlaysNoEnding(bool flownOn)
        {
            RivalFlight flight = RivalPlaybackPolicyTests.RivalFlightHeaderOnly("ana", "rec1", 100, 200,
                end: TerminalState.Destroyed, endIsLinkedOldTip: flownOn);
            Assert.True(flight.AttachPayload(new RivalFlightPayload(), name => null, out string reason), reason);
            TrajectoryPlaybackFlags flags = FlagsAt(flight, 201, true, out RivalLaneVerdict verdict);

            Assert.Equal(RivalLaneVerdict.Play, verdict);
            Assert.Equal(TerminalState.Destroyed, ((IPlaybackTrajectory)flight).TerminalStateValue);
            // The engine's own questions before the explosion, at the past end and in the frame.
            Assert.Equal(!flownOn, GhostPlaybackEngine.ShouldPlayEndingEffectsAtPastEnd(flags));
            Assert.Equal(flownOn, GhostPlaybackEngine.IsLinkedOldTipEndThisFrame(new[] { flags }, 0));
        }

        [Fact]
        public void EveryFlagTheOwnLaneHas_IsDecidedForARival()
        {
            // A new flag has to be decided for a rival, not defaulted: write it, or say in
            // ComputeFlags why the default is right.
            var decided = new[]
            {
                "skipGhost", "skipReason", "chainEndUT", "endIsLinkedOldTip", "recordingId",
                "endSpawnLeftToGhostChain",
                "isMidChain", "needsSpawn", "isActiveChainMember", "isChainLooping", "vesselPersistentId",
                "sessionSuppressedRenderCarveOutEligible", "sessionSuppressed", "anchorReFlyUnstable",
                "isChainSeamSuccessor", "isSeatDismountSuccessor",
                "seamSuccessors", "seamUntilUT", "seamWaitsForBuild",
            };
            Assert.Equal(decided.OrderBy(n => n, StringComparer.Ordinal),
                typeof(TrajectoryPlaybackFlags).GetFields().Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void ShownIsAskedPerPlayer()
        {
            var flights = new[] { Closed("rec1", 100, 200), Closed("rec1", 100, 200, player: "bob") };
            var verdicts = new RivalLaneVerdict[2];
            RivalLaneFrame.ComputeFlags(flights, 150, Lead, p => p == "bob", new TrajectoryPlaybackFlags[2], verdicts);
            Assert.Equal(new[] { RivalLaneVerdict.Hidden, RivalLaneVerdict.Pending }, verdicts);
        }

        [Fact]
        public void TheCauseIsLoggedWhenItChangesAndOnlyThen()
        {
            var flights = new[] { OpenWithAGap(), Closed("rec2", 5000, 6000) };
            var flags = new TrajectoryPlaybackFlags[2];
            var verdicts = new RivalLaneVerdict[2];
            logLines.Clear();
            foreach (double ut in new[] { 120.0, 121.0, 150.0, 151.0, 170.0 })
                RivalLaneFrame.ComputeFlags(flights, ut, Lead, AllShown, flags, verdicts);

            Assert.Equal(3, logLines.Count);
            Assert.Contains("[RivalLane] lane verdicts: flights=2 new=2 play=1 unplayable=0 hidden=0 window=1 pending=0 not-drawn=0 far=0 ut=120.00", logLines[0]);
            Assert.Contains("[RivalLane] lane verdict player=ana rec=rec1 play->not-drawn ut=150.00", logLines[1]);
            Assert.Contains("[RivalLane] lane verdict player=ana rec=rec1 not-drawn->play ut=170.00", logLines[2]);
        }

        [Fact]
        public void Opens_TheMostUrgentFirstAndNeverMoreThanMax()
        {
            var flights = new[]
            {
                Closed("in20", 1020, 2000), Closed("in5", 1005, 2000), Closed("running-a", 100, 2000),
                Closed("over", 100, 999), Closed("far", 1031, 2000), Closed("broken", 100, 2000, playable: false),
                OpenWithAGap(), Closed("hidden", 900, 2000, player: "bob"), Closed("running-b", 990, 2000),
                Closed("in10", 1010, 2000),
            };
            Func<string, bool> notBob = p => p != "bob";
            string Opens(int max)
            {
                var into = new List<RivalFlight> { flights[3] };
                RivalLaneFrame.SelectOpens(flights, 1000, Lead, notBob, max, into);
                return string.Join(" ", into.Select(f => f.Header.RecordingId));
            }
            Assert.Equal("running-a running-b in5 in10 in20", Opens(99));
            Assert.Equal("running-a running-b in5", Opens(3));
            Assert.Equal("running-a", Opens(1));
            Assert.Equal("", Opens(0));
        }

        private static readonly RivalFlightPayload AnyPayload = new RivalFlightPayload();

        private static bool Attach(RivalFlight flight)
        {
            Assert.True(flight.AttachPayload(AnyPayload, name => null, out string reason), reason);
            return false;
        }

        [Fact]
        public void TheLeadGrowsWithTheWarp()
        {
            Assert.Equal(65.0, RivalLaneFrame.OpenLeadSeconds(1));
            Assert.Equal(65.0, RivalLaneFrame.OpenLeadSeconds(0));
            Assert.Equal(5060.0, RivalLaneFrame.OpenLeadSeconds(1000));
        }

        [Fact]
        public void OneFlightIsOpenedAtATime_AndIsFinishedBeforeAMoreUrgentOne()
        {
            var flights = new[] { Closed("soon", 1020, 2000), Closed("later", 1025, 2000), Closed("now", 1000.5, 2000) };
            var log = new List<string>();
            var queue = new RivalOpenQueue(f =>
            {
                int left = 3;
                return () =>
                {
                    log.Add(f.Header.RecordingId + left);
                    return --left > 0 || Attach(f);
                };
            });
            queue.Tick(flights, 970, Lead, AllShown);
            Assert.Empty(log);
            queue.Tick(flights.Take(2).ToArray(), 1000, Lead, AllShown);
            // The clock has reached another flight, and the one being opened has been hidden.
            for (int frame = 0; frame < 9; frame++)
                queue.Tick(flights, 1001, Lead, p => frame > 1);

            Assert.Equal("soon3 soon2 soon1 now3 now2 now1 later3 later2 later1", string.Join(" ", log));
            Assert.All(flights, f => Assert.True(f.HasPayload));
            Assert.Equal(3, logLines.Count(l => l.Contains("[RivalLane] opening player=ana rec=")));
        }

        [Theory]
        [InlineData("begin throws")]
        [InlineData("step throws")]
        [InlineData("ends with nothing")]
        public void AnOpenThatFails_IsOfferedOnceAndTheNextFlightFollows(string how)
        {
            var flights = new[] { Closed("bad", 100, 200), Closed("good", 110, 200) };
            var asked = new List<string>();
            var queue = new RivalOpenQueue(f =>
            {
                asked.Add(f.Header.RecordingId);
                if (f == flights[1])
                    return () => Attach(f);
                if (how == "begin throws")
                    throw new InvalidOperationException("no such file");
                return () => how == "step throws" ? throw new InvalidOperationException("no such file") : false;
            });
            for (int frame = 0; frame < 4; frame++)
                queue.Tick(flights, 120, Lead, AllShown);

            Assert.Equal(new[] { "bad", "good" }, asked);
            Assert.Equal("payload", flights[0].UnplayableReason);
            Assert.True(flights[1].HasPayload);
            Assert.Equal(how == "ends with nothing" ? 0 : 1, logLines.Count(l =>
                l.Contains("[RivalLane] open threw player=ana rec=bad") && l.Contains("no such file")));
        }

        [Fact]
        public void ASceneOpensNoMoreThanItsCap_AndSaysSoOnce()
        {
            RivalFlight[] flights = Enumerable.Range(0, RivalOpenQueue.MaxOpensPerScene + 2)
                .Select(i => Closed("c" + i, 100, 200)).ToArray();
            var queue = new RivalOpenQueue(f => () => Attach(f));
            for (int frame = 0; frame < flights.Length + 3; frame++)
                queue.Tick(flights, 120, Lead, AllShown);

            Assert.Equal(RivalOpenQueue.MaxOpensPerScene, flights.Count(f => f.HasPayload));
            Assert.All(flights, f => Assert.True(f.Playable));
            Assert.Single(logLines, l => l.Contains("no more flights are opened in this scene"));
        }

        [Fact]
        public void ASteadyFrameAllocatesNothing()
        {
            RivalFlight[] flights = Enumerable.Range(0, 200)
                .Select(i => i % 2 == 0 ? OpenWithAGap() : Closed("c" + i, 100, 200)).ToArray();
            var flags = new TrajectoryPlaybackFlags[flights.Length];
            var verdicts = new RivalLaneVerdict[flights.Length];
            var opens = new List<RivalFlight>(4);
            void Frame()
            {
                RivalLaneFrame.SelectOpens(flights, 120, Lead, AllShown, 2, opens);
                RivalLaneFrame.ComputeFlags(flights, 120, Lead, AllShown, flags, verdicts);
            }
            Frame();
            // The per-thread counter exists on mono (CI) and not in the Windows .NET Framework host,
            // where this cell asserts nothing.
            MethodInfo method = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null) return;
            var allocatedBytes = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), method);
            allocatedBytes();
            long before = allocatedBytes();
            for (int n = 0; n < 100; n++) Frame();
            Assert.Equal(0L, allocatedBytes() - before);
        }

        [UnityEntryFact]
        public void PastItsEnd_AnOpenedFlightEndsThroughTheEngineAndThePolicy()
        {
            var flights = new[] { OpenWithAGap() };
            var flags = new TrajectoryPlaybackFlags[1];
            var verdicts = new RivalLaneVerdict[1];
            GhostPlaybackEngine engine = RivalPlaybackPolicyTests.NewEngine();
            var completed = new List<int>();
            engine.OnPlaybackCompleted += e => completed.Add(e.Index);
            new RivalPlaybackPolicy(engine);
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = "Kerbal X" };

            RivalLaneFrame.ComputeFlags(flights, 201, Lead, AllShown, flags, verdicts);
            engine.UpdatePlayback(flights, flags,
                new FrameContext { currentUT = 201, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1 });

            Assert.Equal(new[] { 0 }, completed);
            Assert.Empty(engine.ghostStates);
            Assert.Contains(logLines, l => l.Contains("destroyed (rival flight over)"));
        }
    }
}
