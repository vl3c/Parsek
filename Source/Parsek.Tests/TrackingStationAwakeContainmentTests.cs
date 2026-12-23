using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// PAT-3: a throw while Parsek pre-creates its Tracking Station ghosts must never stop stock
    /// <c>SpaceTracking.Awake</c> (the prefix is called itself, through reflection, as Harmony calls
    /// it), and one recording that throws in the startup create or the lifecycle pass leaves the
    /// others their turn (called through <see cref="GhostMapPresence.CreateGhostVesselsFromCommittedRecordings"/>
    /// and <see cref="GhostMapPresence.UpdateTrackingStationGhostLifecycle(bool)"/>). Headless, no
    /// ghost vessel can be built (that needs the game), so the others' turn is read from the pass's
    /// own skip buckets.
    /// </summary>
    [Collection("Sequential")]
    public class TrackingStationAwakeContainmentTests : IDisposable
    {
        private const uint BadPid = 666u;
        private readonly List<string> logLines = new List<string>();
        private double realtime = 50.0;

        public TrackingStationAwakeContainmentTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostMapPresence.RealtimeNowForTesting = () => realtime;
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetVesselExistsOverride();
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            GhostMapPresence.ResetForTesting();
            RecordingStore.ClearCommittedInternal();
            RecordingStore.CommittedTrees.Clear();
            ParsekSettingsPersistence.ResetForTesting();
        }

        private static void InvokeAwakePrefix()
        {
            MethodInfo prefix = typeof(GhostMapPresence).Assembly
                .GetType("Parsek.Patches.GhostTrackingStationInitPatch", true)
                .GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(prefix);
            Assert.Equal(typeof(void), prefix.ReturnType);
            prefix.Invoke(null, null);
        }

        [Fact]
        public void TheAwakePrefix_SwallowsAGhostCreationFailure_SoStockAwakeRuns()
        {
            RecordingStore.AddCommittedInternal(new Recording { RecordingId = "bad" });
            GhostMapPresence.CurrentUTNow = () => throw new InvalidOperationException("one bad recording");

            Exception ex = Record.Exception(() => InvokeAwakePrefix());

            // A void prefix that returns lets Harmony run stock Awake; a throw would skip it.
            Assert.True(ex == null, "the exception reaches Harmony and skips stock Awake: " + (ex?.InnerException ?? ex));
            Assert.Contains(logLines, l => l.Contains("[ERROR][GhostMap]")
                && l.Contains("SpaceTracking.Awake")
                && l.Contains("InvalidOperationException: one bad recording"));
        }

        [Fact]
        public void TheAwakePrefix_StillCreatesAsBefore_WhenNothingThrows()
        {
            GhostMapPresence.CurrentUTNow = () => 500.0;
            RecordingStore.AddCommittedInternal(new Recording { RecordingId = "no-orbit", TerminalStateValue = null });

            Assert.Null(Record.Exception(() => InvokeAwakePrefix()));
            Assert.Contains(logLines, l => l.Contains("CreateGhostVesselsFromCommittedRecordings: created=0 from 1 recordings"));
            Assert.DoesNotContain(logLines, l => l.Contains("[ERROR]"));
        }

        // The bad recording throws in its own turn: the live-vessel lookup the source resolver
        // makes for a recording with a vessel pid.
        private void AddThreeWithTheBadOneAt(int badIndex)
        {
            for (int k = 0; k < 3; k++)
            {
                RecordingStore.AddCommittedInternal(k == badIndex
                    ? new Recording { RecordingId = "bad", VesselName = "Bad Ship", VesselPersistentId = BadPid }
                    : new Recording { RecordingId = "good-" + k, VesselName = "Good " + k, TerminalStateValue = null });
            }
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid =>
            {
                if (pid == BadPid)
                    throw new NullReferenceException("vessel lookup failed");
                return false;
            });
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void OneRecordingThrowsAtStartup_TheOthersStillGetTheirTurn(int badIndex)
        {
            GhostMapPresence.CurrentUTNow = () => 500.0;
            AddThreeWithTheBadOneAt(badIndex);

            int created = 0;
            Exception ex = Record.Exception(() => created = GhostMapPresence.CreateGhostVesselsFromCommittedRecordings());

            Assert.Null(ex);
            Assert.Equal(0, created);
            // Both good recordings reached their skip bucket; the bad one is in none.
            Assert.Contains(logLines, l => l.Contains("CreateGhostVesselsFromCommittedRecordings: created=0 from 3 recordings")
                && l.Contains("noOrbit=2"));
            Assert.Contains(logLines, l => l.Contains("[WARN][GhostMap]")
                && l.Contains("scene=tracking-station-startup #" + badIndex)
                && l.Contains("id=bad") && l.Contains("vessel='Bad Ship'")
                && l.Contains("NullReferenceException: vessel lookup failed"));
            Assert.Contains(logLines, l => l.Contains("tracking-station-startup: recordings that threw this pass=1"));
            Assert.Equal(1, GhostMapPresence.TrackingStationFailedRecordingCountForTesting);
        }

        [Fact]
        public void AFailedRecording_IsPausedForTheLifecycleTick_ThenRetried_AndForgottenWhenItWorks()
        {
            GhostMapPresence.CurrentUTNow = () => 500.0;
            AddThreeWithTheBadOneAt(1);
            GhostMapPresence.CreateGhostVesselsFromCommittedRecordings();
            Assert.Equal(1, GhostMapPresence.TrackingStationFailedRecordingCountForTesting);

            // It recovered, but the lifecycle tick 0.25 s later is still inside its pause.
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(_ => false);
            realtime += 0.25;
            logLines.Clear();
            Assert.Null(Record.Exception(() => GhostMapPresence.UpdateTrackingStationGhostLifecycle(refreshStockList: false)));
            Assert.Contains(logLines, l => l.Contains("tracking-station-lifecycle: recordings that threw this pass=0 paused=1"));
            Assert.Equal(1, GhostMapPresence.TrackingStationFailedRecordingCountForTesting);

            // After the pause it is tried again, works, and is forgotten.
            realtime += 10.0;
            logLines.Clear();
            Assert.Null(Record.Exception(() => GhostMapPresence.UpdateTrackingStationGhostLifecycle(refreshStockList: false)));
            Assert.Equal(0, GhostMapPresence.TrackingStationFailedRecordingCountForTesting);
            Assert.Contains(logLines, l => l.Contains("[INFO][GhostMap]") && l.Contains("works again") && l.Contains("id=bad"));
        }

        [Fact]
        public void OneRecordingThrowsInTheLifecycleTick_TheOthersStillGetTheirTurn()
        {
            GhostMapPresence.CurrentUTNow = () => 500.0;
            AddThreeWithTheBadOneAt(0);

            Assert.Null(Record.Exception(() => GhostMapPresence.UpdateTrackingStationGhostLifecycle(refreshStockList: false)));

            Assert.Contains(logLines, l => l.Contains("[WARN][GhostMap]")
                && l.Contains("scene=tracking-station-lifecycle #0") && l.Contains("id=bad"));
            Assert.Contains(logLines, l => l.Contains("tracking-station-lifecycle: recordings that threw this pass=1 paused=0"));
            Assert.Equal(1, GhostMapPresence.TrackingStationFailedRecordingCountForTesting);
        }
    }
}
