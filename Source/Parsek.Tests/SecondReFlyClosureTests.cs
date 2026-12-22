using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>A second Re-Fly of a slot must hide the first attempt however long the load took (todo SECOND-REFLY-SHOWS-FIRST-ATTEMPT).</summary>
    [Collection("Sequential")]
    public class SecondReFlyClosureTests : IDisposable
    {
        public SecondReFlyClosureTests() => Reset();
        public void Dispose() => Reset();
        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
        }

        private static Recording Rec(string id, double startUT, MergeState state)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, TreeId = "t", VesselPersistentId = 42u, MergeState = state,
                TerminalStateValue = TerminalState.Destroyed,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = startUT + 60, bodyName = "Kerbin" });
            return rec;
        }

        // The rewind point is at 100; attempt 1's first sample came 0.1 s later.
        [Theory]
        [InlineData(100.1)] // control: the second load was as quick as the first
        [InlineData(100.5)] // the second load needed 0.5 s of game time before the marker was written
        public void FirstAttempt_StaysHiddenInTheSecondSession(double secondInvokedUT)
        {
            Recording origin = Rec("origin", 100.0, MergeState.Immutable);
            Recording attempt1 = Rec("attempt1", 100.1, MergeState.CommittedProvisional);
            var tree = new RecordingTree { Id = "t", TreeName = "T" };
            foreach (Recording r in new[] { origin, attempt1 })
            {
                tree.AddOrReplaceRecording(r);
                RecordingStore.AddRecordingWithTreeForTesting(r, "t");
            }
            RecordingStore.CommittedTrees.RemoveAll(x => x.Id == "t");
            RecordingStore.CommittedTrees.Add(tree);
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation { RelationId = "r1", OldRecordingId = "origin", NewRecordingId = "attempt1" },
                },
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "s2", TreeId = "t", ActiveReFlyRecordingId = "attempt2",
                    OriginChildRecordingId = "origin", SupersedeTargetId = "attempt1",
                    RewindPointUT = 100.0, InvokedUT = secondInvokedUT, PreSessionBranchPointIds = new List<string>(),
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();

            Assert.DoesNotContain("attempt1", EffectiveState.ComputeERS().Select(r => r.RecordingId));
        }

        [Theory]
        [InlineData(100.0, 100.5, 100.0)]        // play: the clock after the load is later
        [InlineData(81.2, 21.2, 21.2)]           // an injected point later than its save's clock keeps the clock
        [InlineData(double.NaN, 100.5, 100.5)]   // a marker from before the field
        [InlineData(0.0, 100.5, 100.5)]
        [InlineData(double.PositiveInfinity, 100.5, 100.5)]
        [InlineData(100.0, double.NaN, double.NaN)]
        public void TheCutoffIsTheRewindPointsOwnTime(double rewindPointUT, double invokedUT, double expected)
        {
            double min = EffectiveState.ResolvePidPeerMinStartUT(
                new ReFlySessionMarker { RewindPointUT = rewindPointUT, InvokedUT = invokedUT });
            Assert.Equal(expected - EffectiveState.PidPeerStartUtEpsilonSeconds, min);
            Assert.True(double.IsNaN(EffectiveState.ResolvePidPeerMinStartUT(null)));
        }

        // Lane RF-23's premise, on its own fixture: with the clock 1.25 s later, only the rewind
        // point's time reaches the merged first attempt. NaN is the code before the fix.
        [Theory]
        [InlineData(131.53999999999348, true)]
        [InlineData(double.NaN, false)]
        public void LaneFixture_FirstAttemptIsReachedByTheRewindPointsTimeOnly(double rewindPointUT, bool hidden)
        {
            RecordingTree tree = FixtureCorpus.HarnessScenarioNode("refly-autopilot-recorded")
                .GetNodes("RECORDING_TREE").Select(RecordingTree.Load)
                .Single(t => t.Recordings.ContainsKey("rec_c54a110cecb542e5b848e4e9d7fbd920"));
            // The attempt's start is in its trajectory file, not in the save.
            Assert.True(RecordingSidecarStore.LoadTrajectorySidecarForTesting(
                System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), "refly-autopilot-recorded", "Parsek",
                    "Recordings", "rec_c54a110cecb542e5b848e4e9d7fbd920.prec"),
                tree.Recordings["rec_c54a110cecb542e5b848e4e9d7fbd920"]));
            foreach (Recording r in tree.Recordings.Values)
                RecordingStore.AddRecordingWithTreeForTesting(r, tree.Id);
            RecordingStore.CommittedTrees.RemoveAll(x => x.Id == tree.Id);
            RecordingStore.CommittedTrees.Add(tree);
            var marker = new ReFlySessionMarker
            {
                SessionId = "s2", TreeId = tree.Id, ActiveReFlyRecordingId = "attempt2",
                OriginChildRecordingId = "4a7739f6cc074185a82cbd10ccaeb01d",
                SupersedeTargetId = "rec_c54a110cecb542e5b848e4e9d7fbd920",
                RewindPointUT = rewindPointUT, InvokedUT = 131.55999999999349 + 1.25,
                PreSessionBranchPointIds = new List<string>(),
            };
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RewindPoints = new List<RewindPoint>(), ActiveReFlySessionMarker = marker,
            });
            EffectiveState.ResetCachesForTesting();

            var closure = EffectiveState.ComputeSessionSuppressedSubtree(marker);
            Assert.Contains("4a7739f6cc074185a82cbd10ccaeb01d", closure);
            Assert.Equal(hidden, closure.Contains("rec_c54a110cecb542e5b848e4e9d7fbd920"));
        }

        // The mirror case: the vessel's life before the separation stays on the timeline.
        [Fact]
        public void ALegFromBeforeTheRewindPoint_StaysVisible()
        {
            Assert.True(99.9 < EffectiveState.ResolvePidPeerMinStartUT(
                new ReFlySessionMarker { RewindPointUT = 100.0, InvokedUT = 101.6 }));
        }
    }
}
