using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo FLIGHT-GHOST-CREATED-MAP-SEED-NO-RETRY: the flight ghost-created handler's initial map
    /// vessel create, refused with <c>retryLater</c> (a degenerate state-vector seed, the active
    /// Re-Fly gate), queues the recording for the per-frame pending pass instead of dropping it.
    /// The handler itself is Unity-bound, so its wiring is pinned by source; the outcome is pure.
    /// </summary>
    public class FlightGhostCreatedMapRetryTests
    {
        [Fact]
        public void ClassifyInitialMapCreate_RefusedWithRetryLater_IsQueued()
        {
            Assert.Equal(GhostMapPresence.InitialMapCreateOutcome.Created,
                GhostMapPresence.ClassifyInitialMapCreate(true, false));
            Assert.Equal(GhostMapPresence.InitialMapCreateOutcome.Created,
                GhostMapPresence.ClassifyInitialMapCreate(true, true));
            Assert.Equal(GhostMapPresence.InitialMapCreateOutcome.QueuedForRetry,
                GhostMapPresence.ClassifyInitialMapCreate(false, true));
            Assert.Equal(GhostMapPresence.InitialMapCreateOutcome.Dropped,
                GhostMapPresence.ClassifyInitialMapCreate(false, false));
        }

        // catches: the handler calling the overload without retryLater (the refusal dropped on
        // the floor), or deciding the retry without queuing the pending entry the per-frame pass
        // reads.
        [Fact]
        public void HandleFlightGhostCreatedMapPresence_QueuesARefusedCreateForRetry()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", ".."));
            string path = Path.Combine(root, "Source", "Parsek", "Ghost", "GhostMapPresence.FlightMapLifecycle.cs");
            Assert.True(File.Exists(path), "source not found at " + path);
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path)).Replace("\r\n", "\n");
            int start = src.IndexOf("internal static void HandleFlightGhostCreatedMapPresence(", StringComparison.Ordinal);
            int end = src.IndexOf("internal static InitialMapCreateOutcome ClassifyInitialMapCreate(", StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start, "handler body not found");
            string body = src.Substring(start, end - start);

            Assert.Contains("startUT,\n                    out bool retryLater);", body);
            int decide = body.IndexOf(
                "if (ClassifyInitialMapCreate(ghost != null, retryLater) == InitialMapCreateOutcome.QueuedForRetry)",
                StringComparison.Ordinal);
            Assert.True(decide >= 0, "the handler must decide the retry through ClassifyInitialMapCreate");
            int queue = body.IndexOf("flightPendingMapVessels[evt.Index] = new PendingMapVessel(", decide,
                StringComparison.Ordinal);
            int created = body.IndexOf("else if (ghost != null)", decide, StringComparison.Ordinal);
            Assert.True(queue > decide && created > queue,
                "a refused create with retryLater must queue the pending entry before the created branch");
        }
    }
}
