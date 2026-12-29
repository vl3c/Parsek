using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class FastForwardTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public FastForwardTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            // CanFastForward_AlreadyRewinding_ReturnsFalse raises the static
            // RewindContext.IsRewinding, which the rest of this Sequential collection would
            // otherwise inherit. Today RecordingStore.ResetForTesting() happens to reset
            // RewindContext too, so the leak is closed only as a side effect of a DIFFERENT
            // type's reset; this states the dependency directly instead.
            RewindContext.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording MakeFutureRecording()
        {
            var rec = new Recording { VesselName = "TestVessel" };
            // Points with UTs far in the future (won't collide with Planetarium default of 0)
            rec.Points.Add(new TrajectoryPoint { ut = 999999 });
            rec.Points.Add(new TrajectoryPoint { ut = 1000099 });
            return rec;
        }

        private List<TrajectoryPoint> MakePoints(int count, double startUT = 100)
        {
            var points = new List<TrajectoryPoint>();
            for (int i = 0; i < count; i++)
            {
                points.Add(new TrajectoryPoint
                {
                    ut = startUT + i * 10,
                    latitude = 0, longitude = 0, altitude = 100,
                    velocity = new Vector3(10, 50, 0)
                });
            }
            return points;
        }

        [Fact]
        public void CanFastForward_AlreadyRewinding_ReturnsFalse()
        {
            var rec = MakeFutureRecording();
            RewindContext.BeginRewind(0, default(BudgetSummary), 0, 0, 0);
            string reason;
            Assert.False(RewindLauncher.CanFastForward(rec, out reason, isRecording: false));
            Assert.Equal("Rewind already in progress", reason);
            // Bug #117: blocked-path VERBOSE logs removed (per-frame UI spam).
            // Reason is conveyed via the out parameter, not log output.
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[RecordingStore]") && l.Contains("CanFastForward") && l.Contains("blocked"));
        }

        [Fact]
        public void CanFastForward_NullRecording_ReturnsFalse()
        {
            string reason;
            Assert.False(RewindLauncher.CanFastForward(null, out reason, isRecording: false));
            Assert.Equal("Recording not available", reason);
        }

        [Fact]
        public void CanFastForward_EmptyPoints_ReturnsFalse()
        {
            var rec = new Recording { VesselName = "Empty" };
            string reason;
            Assert.False(RewindLauncher.CanFastForward(rec, out reason, isRecording: false));
            Assert.Equal("Recording not available", reason);
        }

        [Fact]
        public void CanFastForwardAtUT_CurrentRecording_ReturnsFalse()
        {
            var rec = new Recording { VesselName = "Current" };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 150.0 });

            string reason;
            Assert.False(RewindLauncher.CanFastForwardAtUT(rec, 100.0, out reason, isRecording: false));
            Assert.Equal("Recording is not in the future", reason);
        }

        [Fact]
        public void CanFastForwardAtUT_PastRecording_ReturnsFalse()
        {
            var rec = new Recording { VesselName = "Past" };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 150.0 });

            string reason;
            Assert.False(RewindLauncher.CanFastForwardAtUT(rec, 500.0, out reason, isRecording: false));
            Assert.Equal("Recording is not in the future", reason);
        }

        [Fact]
        public void CanFastForwardAtUT_FutureRecording_ReturnsTrue()
        {
            var rec = new Recording { VesselName = "Future" };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 150.0 });

            string reason;
            Assert.True(RewindLauncher.CanFastForwardAtUT(rec, 50.0, out reason, isRecording: false));
            Assert.Equal(string.Empty, reason);
        }

        // todo FORWARD-JUMP-EVA-LADDER-DRIFT: stock refuses rails warp with a kerbal on a ladder.
        [Fact]
        public void CanFastForwardAtUT_KerbalOnALadder_ReturnsFalse()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint { ut = 500 });
            rec.Points.Add(new TrajectoryPoint { ut = 600 });

            string reason;
            Assert.False(RewindLauncher.CanFastForwardAtUT(rec, 100.0, out reason, false, kerbalOnLadder: true));
            Assert.Equal(ForwardJumpLadderGate.HoverText, reason);
            Assert.True(RewindLauncher.CanFastForwardAtUT(rec, 100.0, out reason, false, kerbalOnLadder: false));
        }

        [Fact]
        public void MissionWarpTo_KerbalOnALadder_IsGreyedWithTheSameLine()
        {
            Assert.Equal(ForwardJumpLadderGate.HoverText, MissionsWindowUI.MissionWarpToDisabledReason(
                true, true, false, true, true, rewatching: false, kerbalOnLadder: true));
            Assert.Equal(string.Empty, MissionsWindowUI.MissionWarpToDisabledReason(
                true, true, false, true, true, rewatching: false, kerbalOnLadder: false));
        }

        [Fact]
        public void CanFastForward_IsRecording_ReturnsFalse()
        {
            var rec = MakeFutureRecording();
            string reason;
            Assert.False(RewindLauncher.CanFastForward(rec, out reason, isRecording: true));
            Assert.Equal("Leave the flight first, then fast-forward", reason);
        }

        [Fact]
        public void CanFastForward_HasPendingTree_ReturnsFalse()
        {
            var rec = MakeFutureRecording();
            PendingTreeSlot.StashPendingTree(new RecordingTree());
            Assert.True(PendingTreeSlot.HasPendingTree);

            string reason;
            Assert.False(RewindLauncher.CanFastForward(rec, out reason, isRecording: false));
            Assert.Equal("Merge or discard your last flight first", reason);
        }

        [Fact]
        public void CanFastForward_NoSaveFile_PassesPreRuntimeGuards()
        {
            // Key difference from CanRewind: FF does NOT require a save file.
            // Verify it passes all non-runtime guards (IsRewinding, null, isRecording,
            // HasPendingTree). The Planetarium.GetUniversalTime() timing
            // check requires KSP runtime and can't be tested here.
            var rec = MakeFutureRecording();
            Assert.Null(rec.RewindSaveFileName);
            Assert.False(RewindContext.IsRewinding);
            Assert.False(PendingTreeSlot.HasPendingTree);
            // If we get past all testable guards, the next call would be
            // Planetarium.GetUniversalTime() which throws in unit tests.
            // The fact that it throws (not returns false) proves all prior guards passed.
            string reason;
            Assert.Throws<System.NullReferenceException>(() =>
                RewindLauncher.CanFastForward(rec, out reason, isRecording: false));
        }
    }
}
