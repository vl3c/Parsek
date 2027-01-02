using System;
using System.Collections.Generic;
using System.IO;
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
            RewindVesselHold.ResetForTesting();
            RecordingStore.ClearCommittedInternal();
            RecordingStore.CommittedTrees.Clear();
            SceneEntryVesselScope.ResetForTesting();
            // The Tracking Station tick reads the held ships; one left by another class sends it into FlightGlobals.
            RewindVesselHold.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            GhostPlaybackLogic.ResetVesselCacheForTesting();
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

        // ---- the passes that run before the create loop -------------------------------------

        private static void Tick()
        {
            GhostMapPresence.UpdateTrackingStationGhostLifecycle(refreshStockList: false);
        }

        // The tick's closing summary reads Unity members of every tracked vessel, which this host
        // refuses; it is a verbose line, so a case with a tracked ghost runs with verbose off.
        private static void SkipTheVesselSummary() => ParsekLog.VerboseOverrideForTesting = false;

        // The create loop stores this for every recording whose source it resolved.
        private static bool GotItsCreateTurn(int index) =>
            TrackingStationRefreshCharacterizationTests.SvCachedIndices.ContainsKey(index);

        private int FailureLines(string pass) => logLines.Count(l => l.Contains("scene=" + pass + " #"));

        // Recording 0 has a map ghost and is still being replayed (its end is ahead, so no end
        // spawn is due); its live-vessel lookup throws. Recording 1 has no ghost and is due.
        private Recording AddTrackedBadAndUntrackedGood()
        {
            SkipTheVesselSummary();
            GhostMapPresence.CurrentUTNow = () => 500.0;
            Recording bad = TrackingStationRefreshCharacterizationTests.Orbiting("bad");
            bad.VesselName = "Bad Ship";
            bad.VesselPersistentId = BadPid;
            RecordingStore.AddCommittedInternal(bad);
            RecordingStore.AddCommittedInternal(new Recording
                { RecordingId = "good", VesselName = "Good", TerminalStateValue = null });
            TrackingStationRefreshCharacterizationTests.Ghost(0, 9001u);
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid =>
                pid == BadPid ? throw new NullReferenceException("vessel lookup failed") : false);
            return bad;
        }

        [Fact]
        public void ATrackedGhostThatThrowsInTheRefresh_LeavesTheOthersTheirTurn_AndIsRetriedAfterItsPause()
        {
            AddTrackedBadAndUntrackedGood();

            Assert.Null(Record.Exception(Tick));

            Assert.Contains(logLines, l => l.Contains("[WARN][GhostMap]")
                && l.Contains("scene=tracking-station-refresh #0") && l.Contains("id=bad")
                && l.Contains("vessel='Bad Ship'") && l.Contains("NullReferenceException: vessel lookup failed"));
            Assert.Contains(logLines, l => l.Contains("tracking-station-refresh: recordings that threw this pass=1 paused=0"));
            Assert.True(GotItsCreateTurn(1));
            // The failed one keeps its map ghost and is remembered: the create loop, which only
            // counts it as tracked, does not forget it.
            Assert.True(TrackingStationRefreshCharacterizationTests.GhostsByIndex.ContainsKey(0));
            Assert.Equal(1, GhostMapPresence.TrackingStationFailedRecordingCountForTesting);

            // Paused: not tried again within 10 s.
            realtime += 9.0;
            Assert.Null(Record.Exception(Tick));
            Assert.Equal(1, FailureLines("tracking-station-refresh"));
            Assert.True(TrackingStationRefreshCharacterizationTests.GhostsByIndex.ContainsKey(0));

            // Tried again after the pause; it still throws, and counts on (no second stack trace).
            realtime += 1.0;
            Assert.Null(Record.Exception(Tick));
            Assert.Contains(logLines, l => l.Contains("scene=tracking-station-refresh #0") && l.Contains("failures=2"));
        }

        [Fact]
        public void ATrackedGhostPausedInTheRefresh_IsRetriedAfterACommittedListChange()
        {
            AddTrackedBadAndUntrackedGood();
            Tick();
            Assert.Equal(1, FailureLines("tracking-station-refresh"));

            RecordingStore.AddCommittedInternal(new Recording { RecordingId = "new", TerminalStateValue = null });
            Tick();

            Assert.Equal(2, FailureLines("tracking-station-refresh"));
        }

        [Fact]
        public void ATrackedGhostThatWorksAgain_IsForgotten()
        {
            Recording bad = AddTrackedBadAndUntrackedGood();
            Tick();
            Assert.Equal(1, GhostMapPresence.TrackingStationFailedRecordingCountForTesting);

            // Its refresh works now.
            bad.VesselPersistentId = 0;
            bad.OrbitSegments = null;
            realtime += 10.0;
            Tick();

            Assert.Equal(0, GhostMapPresence.TrackingStationFailedRecordingCountForTesting);
            Assert.Contains(logLines, l => l.Contains("works again") && l.Contains("id=bad") && l.Contains("failures=1"));
        }

        // Recording 0 is past its end and due for its end spawn; recording 1 is a plain one.
        private void AddSpawnDueAndGood()
        {
            Recording due = SpawnDue("bad", BadPid);
            RecordingStore.AddCommittedInternal(due);
            RecordingStore.AddCommittedInternal(new Recording
                { RecordingId = "good", VesselName = "Good", TerminalStateValue = null });
            GhostMapPresence.CurrentUTNow = () => 2001.0;
        }

        private static Recording SpawnDue(string id, uint pid)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "ORBITING");
            snapshot.AddValue("type", "Ship");
            snapshot.AddValue("name", "Ship " + id);
            return new Recording
            {
                RecordingId = id,
                VesselName = "Ship " + id,
                VesselPersistentId = pid,
                ExplicitStartUT = 1000,
                ExplicitEndUT = 2000,
                VesselSnapshot = snapshot,
                PlaybackEnabled = true,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Mun",
                TerminalOrbitSemiMajorAxis = 250000,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 1000, bodyName = "Mun", altitude = 15000 },
                    new TrajectoryPoint { ut = 2000, bodyName = "Mun", altitude = 15000 }
                }
            };
        }

        [Fact]
        public void ARecordingThatThrowsInItsEndSpawnDecision_LeavesTheOthersTheirTurn()
        {
            AddSpawnDueAndGood();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid =>
                pid == BadPid ? throw new NullReferenceException("vessel lookup failed") : false);

            Assert.Null(Record.Exception(Tick));

            Assert.Contains(logLines, l => l.Contains("scene=tracking-station-spawn-decision #0") && l.Contains("id=bad"));
            Assert.Contains(logLines, l => l.Contains("tracking-station-spawn-decision: recordings that threw this pass=1 paused=0"));
            // Paused for the rest of the tick too, and the good one had its turn.
            Assert.Contains(logLines, l => l.Contains("tracking-station-lifecycle: recordings that threw this pass=0 paused=1"));
            Assert.True(GotItsCreateTurn(1));
            Assert.Equal(1, GhostMapPresence.TrackingStationFailedRecordingCountForTesting);

            realtime += 9.0;
            Tick();
            Assert.Equal(1, FailureLines("tracking-station-spawn-decision"));
            realtime += 1.0;
            Tick();
            Assert.Contains(logLines, l => l.Contains("scene=tracking-station-spawn-decision #0") && l.Contains("failures=2"));
        }

        [Fact]
        public void AnEndSpawnThatThrows_LeavesTheOtherSpawnsTheirTurn()
        {
            // Both recorded vessels are live, so each handoff adopts its vessel; the first one's
            // lookup throws the second time it is asked, in the handoff itself.
            RecordingStore.AddCommittedInternal(SpawnDue("bad", BadPid));
            RecordingStore.AddCommittedInternal(SpawnDue("good", 777u));
            GhostMapPresence.CurrentUTNow = () => 2001.0;
            SceneEntryVesselScope.SceneEntryActiveVesselPid = 777;
            bool deciding = true;
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid =>
            {
                if (pid == 777u)
                    deciding = false;
                if (pid == BadPid && !deciding)
                    throw new NullReferenceException("vessel lookup failed");
                return true;
            });

            Assert.Null(Record.Exception(Tick));

            Assert.Contains(logLines, l => l.Contains("scene=tracking-station-spawn-handoff #0") && l.Contains("id=bad"));
            Assert.Contains(logLines, l => l.Contains("tracking-station-spawn-handoff: recordings that threw this pass=1"));
            Assert.False(RecordingStore.CommittedRecordings[0].VesselSpawned);
            Assert.True(RecordingStore.CommittedRecordings[1].VesselSpawned);
        }

        [Fact]
        public void ALoopedRecordingThatThrowsInTheOverlapSweep_KeepsItsCopies_AndLeavesTheOthersTheirTurn()
        {
            GhostMapPresence.CurrentUTNow = () => 5000.0;
            Recording looped = TrackingStationRefreshCharacterizationTests.Orbiting("bad");
            looped.VesselPersistentId = BadPid;
            looped.LoopPlayback = true;
            looped.LoopIntervalSeconds = 100.0;
            RecordingStore.AddCommittedInternal(looped);
            RecordingStore.AddCommittedInternal(new Recording
                { RecordingId = "good", VesselName = "Good", TerminalStateValue = null });
            GhostMapPresence.StoreOverlapCopy(0, 7L, TrackingStationRefreshCharacterizationTests.FakeGhost(9100u));
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid =>
                pid == BadPid ? throw new NullReferenceException("vessel lookup failed") : false);

            Assert.Null(Record.Exception(Tick));

            Assert.Contains(logLines, l => l.Contains("scene=map-overlap-sweep #0") && l.Contains("id=bad"));
            Assert.Contains(logLines, l => l.Contains("map-overlap-sweep: recordings that threw this pass=1 paused=0"));
            Assert.True(GotItsCreateTurn(1));
            Assert.Equal(1, GhostMapPresence.GetOverlapInstanceCount(0));

            // Paused: neither driven nor reaped.
            realtime += 9.0;
            Tick();
            Assert.Equal(1, FailureLines("map-overlap-sweep"));
            Assert.Equal(1, GhostMapPresence.GetOverlapInstanceCount(0));
            realtime += 1.0;
            Tick();
            Assert.Contains(logLines, l => l.Contains("scene=map-overlap-sweep #0") && l.Contains("failures=2"));
        }

        [Fact]
        public void AGhostRemovalThatThrows_LeavesTheOtherRemovals_AndIsNotLoggedOnEveryTick()
        {
            // Two ghosts whose recordings are gone; the first has lost its vessel object, so its
            // removal throws. It names no recording, so nothing can be paused.
            SkipTheVesselSummary();
            GhostMapPresence.CurrentUTNow = () => 500.0;
            RecordingStore.AddCommittedInternal(new Recording
                { RecordingId = "good", VesselName = "Good", TerminalStateValue = null });
            TrackingStationRefreshCharacterizationTests.GhostsByIndex[5] = null;
            TrackingStationRefreshCharacterizationTests.Ghost(6, 9006u);

            Assert.Null(Record.Exception(Tick));

            Assert.Contains(logLines, l => l.Contains("scene=tracking-station-removal #5") && l.Contains("id=(none)"));
            Assert.False(TrackingStationRefreshCharacterizationTests.GhostsByIndex.ContainsKey(6));
            Assert.Equal(0, GhostMapPresence.TrackingStationFailedRecordingCountForTesting);

            Tick();
            Tick();
            Assert.Equal(1, FailureLines("tracking-station-removal"));
        }

        // The remaining guards of the tick cannot be made to throw headless, so their source is
        // checked: the call stands in a try whose catch contains the failure under that pass name.
        [Theory]
        [InlineData("GhostMapPresence.TrackingStationLifecycle.cs", "TrySwitchTrackingStationGhostToPlaced(", "tracking-station-placed-switch")]
        [InlineData("GhostMapPresence.PlacedModes.cs", "ShouldDeferTrackingStationChainRemoval(", "tracking-station-chain-removal")]
        [InlineData("GhostMapPresence.OverlapInstances.cs", "DestroyAllOverlapInstancesForRecording(", "map-overlap-reap")]
        public void AGuardThatCannotBeDrivenHeadless_IsInTheSource(string file, string call, string pass)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Ghost", file);
            string code = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(path));
            int label = code.IndexOf("\"" + pass + "\"", StringComparison.Ordinal);
            Assert.True(label >= 0, "no containment under " + pass);
            int tryAt = code.LastIndexOf("try\n", label, StringComparison.Ordinal);
            Assert.True(tryAt >= 0);
            int open = code.IndexOf('{', tryAt);
            string guarded = SourceScanText.BraceMatchedBlock(code, open);
            Assert.Contains(call, guarded);
            string rest = code.Substring(open + guarded.Length).TrimStart();
            Assert.Matches(@"^catch \((System\.)?Exception ex\)", rest);
            string handler = SourceScanText.BraceMatchedBlock(rest, rest.IndexOf('{'));
            Assert.Contains("ContainTrackingStationRecordingFailure(", handler);
            Assert.Contains("\"" + pass + "\"", handler);
        }
    }
}
