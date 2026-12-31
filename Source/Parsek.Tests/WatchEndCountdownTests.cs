using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;
using System.Reflection;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo WATCH-END-COUNTDOWN (owner request 2026-12-01 18:06Z): a watch that ends at the end
    /// of its recording counts down "Watch ending: back to &lt;ship&gt; in N" for 5 real seconds
    /// at 1x with the camera held, then hands back; an end spawn happens at the countdown's
    /// start and its hand-off at its end; [ or ] ends it at once.
    /// </summary>
    [Collection("Sequential")]
    public class WatchEndCountdownTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public WatchEndCountdownTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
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
        }

        [Fact]
        public void TheCountdownIsFiveRealSeconds()
        {
            Assert.Equal(5f, WatchEndCountdown.Seconds);
        }

        [Theory]
        [InlineData(10f, 10f, 5)]
        [InlineData(10f, 10.5f, 5)]
        [InlineData(10f, 11f, 4)]
        [InlineData(10f, 11.01f, 4)]
        [InlineData(10f, 13.99f, 2)]
        [InlineData(10f, 14.2f, 1)]
        [InlineData(10f, 15f, 0)]
        [InlineData(10f, 30f, 0)]
        [InlineData(10f, 9f, 5)]   // a clock read before the start counts as the start
        public void SecondsLeft_CountsWholeSecondsDown(float start, float now, int expected)
        {
            Assert.Equal(expected, WatchEndCountdown.SecondsLeft(start, now));
        }

        [Fact]
        public void SecondsLeft_ShowsEachOfFiveToOneOnce()
        {
            var shown = new List<int>();
            for (float t = 0f; t <= 5.5f; t += 0.02f)
            {
                int n = WatchEndCountdown.SecondsLeft(0f, t);
                if (n > 0 && (shown.Count == 0 || shown[shown.Count - 1] != n))
                    shown.Add(n);
            }
            Assert.Equal(new List<int> { 5, 4, 3, 2, 1 }, shown);
        }

        [Theory]
        [InlineData(false, true)]   // nothing continues the watch: count down
        [InlineData(true, false)]   // a later recording is about to start: the watch may go on
        public void ShouldCountDownEndHold(bool waitsForContinuation, bool expected)
        {
            Assert.Equal(expected, WatchEndCountdown.ShouldCountDownEndHold(waitsForContinuation));
        }

        [Theory]
        [InlineData(true, true, true, true)]
        [InlineData(true, true, false, false)]   // the real vessel is not drawn: the ghost stands in
        [InlineData(true, false, true, false)]   // already hidden
        [InlineData(false, true, true, false)]   // no spawn countdown
        public void ShouldHideGhostForSpawnedVessel(bool spawnCountdown, bool shown, bool loaded, bool expected)
        {
            Assert.Equal(expected, WatchEndCountdown.ShouldHideGhostForSpawnedVessel(spawnCountdown, shown, loaded));
        }

        [Fact]
        public void Lines_AreInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("Watch ending: back to Jumping Flea in 3", WatchEndCountdown.FormatMessage("Jumping Flea", 3));
                Assert.Equal("Watch ending: back to your vessel in 1", WatchEndCountdown.FormatMessage(null, 1));
                Assert.Equal("watch end countdown: start reason=ghost-spawned rec=#9 id=rec-a ship='Flea' seconds=5 spawnedPid=42",
                    WatchEndCountdown.FormatStartLine(WatchEndCountdown.ReasonGhostSpawned, 9, "rec-a", "Flea", 42u));
                Assert.Equal("watch end countdown: tick 4 reason=ghost-ended rec=#2",
                    WatchEndCountdown.FormatTickLine(4, WatchEndCountdown.ReasonGhostEnded, 2));
                Assert.Equal("watch end countdown: end reason=ghost-ended rec=#2 elapsed=5.0s",
                    WatchEndCountdown.FormatEndLine(WatchEndCountdown.ReasonGhostEnded, 2, 5.02f));
                Assert.Equal("watch end countdown: interrupted by=key reason=ghost-spawned rec=#2 elapsed=1.5s",
                    WatchEndCountdown.FormatInterruptedLine(WatchEndCountdown.InterruptedKey,
                        WatchEndCountdown.ReasonGhostSpawned, 2, 1.5f));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void LiveCountdown_PostsFiveToOneOnce_AndHidesTheStandInGhostOnceTheVesselIsDrawn()
        {
            var previousNow = WatchModeController.RealtimeNow;
            var messages = new List<string>();
            float now = 100f;
            bool loaded = false;
            try
            {
                WatchModeController.RealtimeNow = () => now;
                ParsekLog.ScreenMessageSinkForTesting = (m, d) => messages.Add(m + "|" + d.ToString(CultureInfo.InvariantCulture));
                var watch = new WatchModeController(NewHost()) { SpawnedVesselLoadedOverrideForTesting = pid => loaded };
                Assert.False(watch.IsEndCountdownRunning);
                Assert.False(watch.TrySkipEndCountdownByKey());   // no countdown: [ / ] keep their exit

                watch.StartEndCountdown(WatchEndCountdown.ReasonGhostSpawned, 4, "rec-live", 555u);
                Assert.True(watch.IsEndCountdownRunning);
                for (float t = 100f; t < 105f; t += 0.1f)
                {
                    now = t;
                    if (t >= 102f) loaded = true;
                    watch.TickEndCountdown();
                }

                Assert.Equal(new List<string>
                {
                    "Watch ending: back to your vessel in 5|1", "Watch ending: back to your vessel in 4|1",
                    "Watch ending: back to your vessel in 3|1", "Watch ending: back to your vessel in 2|1",
                    "Watch ending: back to your vessel in 1|1",
                }, messages);
                Assert.Contains(logLines, l => l.Contains("[INFO][WatchEnd]")
                    && l.Contains("watch end countdown: start reason=ghost-spawned rec=#4 id=rec-live") && l.Contains("spawnedPid=555"));
                Assert.Contains(logLines, l => l.Contains("[VERBOSE][WatchEnd]") && l.Contains("watch end countdown: tick 1 reason=ghost-spawned rec=#"));
                Assert.Single(logLines, l => l.Contains("the spawned vessel pid=555 is drawn; the held ghost #"));
            }
            finally
            {
                WatchModeController.RealtimeNow = previousNow;
                ParsekLog.ScreenMessageSinkForTesting = null;
            }
        }

        [Theory]
        [InlineData(false, true, "ghost-gone", 0)]
        [InlineData(true, true, "ghost-gone", 2)]      // ship destroyed (near)
        [InlineData(true, true, "far-ShipUnsafe", 2)]  // far watch's own end
        [InlineData(true, true, "key", 2)]
        [InlineData(true, true, "auto-follow", 1)]          // the watch goes on
        [InlineData(true, false, "player-stop", 1)]         // no spawn to hand over
        public void DecideOnInterrupt_TruthTable(bool running, bool spawn, string by, int expected)
        {
            Assert.Equal((WatchEndCountdownInterrupt)expected, WatchEndCountdown.DecideOnInterrupt(running, spawn, by));
        }

        // catches: "Watch ending" at a loop's end that goes on to another ship or to the next launch.
        [Theory]
        [InlineData(true, false, false, 7L, true)]    // every ship has ended, the next launch is far off
        [InlineData(true, false, true, 8L, false)]    // it flies when the hold is over
        [InlineData(true, false, false, 8L, false)]   // it came and its first ship ended again, at high warp
        [InlineData(true, true, false, 7L, false)]    // the first ship of this launch still flies
        [InlineData(true, true, true, 7L, false)]
        [InlineData(false, false, false, -1L, false)] // not such a mission, or its copies overlap
        public void CountsAtLoopEnd_OnlyWhenTheWatchEndsWithTheHold(
            bool known, bool fliesNow, bool fliesThen, long cycleThen, bool counts)
        {
            Assert.Equal(counts, WatchEndCountdown.CountsAtLoopEnd(known, fliesNow, fliesThen, cycleThen, 7L));
        }

        [Fact]
        public void ResolveIndexByRecordingId_FollowsAShiftedList()
        {
            var a = new Recording { RecordingId = "a" };
            var b = new Recording { RecordingId = "b" };
            var x = new Recording { RecordingId = "x" };
            Assert.Equal(1, WatchEndCountdown.ResolveIndexByRecordingId(new List<Recording> { a, b }, "b"));
            Assert.Equal(2, WatchEndCountdown.ResolveIndexByRecordingId(new List<Recording> { x, a, b }, "b"));
            Assert.Equal(-1, WatchEndCountdown.ResolveIndexByRecordingId(new List<Recording> { a }, "b"));
            Assert.Equal(-1, WatchEndCountdown.ResolveIndexByRecordingId(null, "b"));
            Assert.Equal(-1, WatchEndCountdown.ResolveIndexByRecordingId(new List<Recording> { a }, null));
        }

        [Fact]
        public void ShipDestroyedDuringASpawnCountdown_StillHandsTheVesselOver()
        {
            var rec = MakeRecording("rec-near");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = IndexOf(rec);
            var calls = new List<string>();
            var host = NewHost();
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            host.policy = new ParsekPlaybackPolicy(engine, host)
            {
                WatchedRecordingIndexOverrideForTesting = () => index,
                ExitWatchModeOverrideForTesting = () => calls.Add("exit-watch"),
                DeferredActivateVesselOverrideForTesting = pid => calls.Add("activate:" + pid),
                DestroyGhostOverrideForTesting = (i, reason) => calls.Add("destroy:" + reason),
            };
            var watch = new WatchModeController(host);
            watch.StartEndCountdown(WatchEndCountdown.ReasonGhostSpawned, index, "rec-near", 9001u);

            // A continuation taking the watch only stops it; the ship's loss (any other end) hands over.
            Assert.False(watch.TryCompleteEndSpawnCountdownEarly(WatchEndCountdown.InterruptedAutoFollow, false));
            Assert.True(watch.IsEndCountdownRunning);
            Assert.True(watch.TryCompleteEndSpawnCountdownEarly(WatchEndWarp.ReasonGhostGone, skipCameraRestore: true));

            Assert.False(watch.IsEndCountdownRunning);
            Assert.Equal(new List<string> { "exit-watch", "activate:9001", "destroy:end spawn countdown" }, calls);
            Assert.Contains(logLines, l => l.Contains("watch end countdown: interrupted by=ghost-gone reason=ghost-spawned")
                && l.Contains("the spawn's hand-off runs now"));
        }

        [Fact]
        public void FarWatchShipUnsafeDuringASpawnCountdown_EndsThroughTheSpawnsHandOff()
        {
            var rec = MakeRecording("rec-far");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = IndexOf(rec);
            var calls = new List<string>();
            var host = NewHost();
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            host.policy = new ParsekPlaybackPolicy(engine, host)
            {
                WatchedRecordingIndexOverrideForTesting = () => index,
                ExitWatchModeOverrideForTesting = () => calls.Add("exit-watch"),
                DeferredActivateVesselOverrideForTesting = pid => calls.Add("activate:" + pid),
                DestroyGhostOverrideForTesting = (i, reason) => calls.Add("destroy"),
            };
            host.watchMode = new WatchModeController(host);
            host.watchMode.StartEndCountdown(WatchEndCountdown.ReasonGhostSpawned, index, "rec-far", 77u);
            var far = new FarWatchController(host);
            typeof(FarWatchController).GetField("state", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(far, FarWatchState.Following);

            far.RequestEnd(FarWatchEndReason.ShipUnsafe);

            // The far watch did not start its own hand-back: the spawn's hand-off ends it.
            Assert.Equal(FarWatchState.Following, far.State);
            Assert.Equal(new List<string> { "exit-watch", "activate:77", "destroy" }, calls);
            Assert.Contains(logLines, l => l.Contains("interrupted by=far-ShipUnsafe"));
            Assert.Contains(logLines, l => l.Contains("RequestEnd reason=ShipUnsafe during the end-spawn countdown"));
        }

        [Fact]
        public void ACommitShiftingTheListDuringTheCountdown_HidesTheCountedDownGhost()
        {
            var a = MakeRecording("rec-a");
            var b = MakeRecording("rec-b");
            RecordingStore.AddRecordingWithTreeForTesting(a);
            RecordingStore.AddRecordingWithTreeForTesting(b);
            int bIndex = IndexOf(b);
            var previousNow = WatchModeController.RealtimeNow;
            try
            {
                WatchModeController.RealtimeNow = () => 10f;
                ParsekLog.ScreenMessageSinkForTesting = (m, d) => { };
                var watch = new WatchModeController(NewHost()) { SpawnedVesselLoadedOverrideForTesting = pid => true };
                bool loaded = false;
                watch.SpawnedVesselLoadedOverrideForTesting = pid => loaded;
                watch.StartEndCountdown(WatchEndCountdown.ReasonGhostSpawned, bIndex, "rec-b", 5u);

                RecordingStore.InsertCommittedAt(0, MakeRecording("rec-new"));
                Assert.Equal(bIndex + 1, IndexOf(b));
                loaded = true;
                watch.TickEndCountdown();

                Assert.Contains(logLines, l => l.Contains("the held ghost #" + (bIndex + 1) + " hides"));
                Assert.DoesNotContain(logLines, l => l.Contains("the held ghost #" + bIndex + " hides"));
            }
            finally
            {
                WatchModeController.RealtimeNow = previousNow;
                ParsekLog.ScreenMessageSinkForTesting = null;
            }
        }

        // catches: a continuation taking the watch during an end spawn's countdown, whose exit gives
        // no reason, read as a watch exit: the spawn's hand-off ran while the watch went on.
        [Fact]
        public void TransferToTheNextSegment_StopsTheCountdownBeforeItsExit()
        {
            Assert.Equal(WatchEndCountdownInterrupt.CompleteHandOff,
                WatchEndCountdown.DecideOnInterrupt(true, true, WatchEndWarp.NearReasonToken(null)));
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            string transfer = FarWatchSource.Body(watch, "internal bool TransferWatchToNextSegment(");
            int deferred = transfer.IndexOf("return false;", StringComparison.Ordinal);
            int stop = transfer.IndexOf("InterruptEndCountdown(WatchEndCountdown.InterruptedAutoFollow);", StringComparison.Ordinal);
            int exit = transfer.IndexOf("ExitWatchMode(skipCameraRestore: true);", StringComparison.Ordinal);
            Assert.True(deferred >= 0 && stop > deferred && exit > stop, "the countdown stops after the checks and before the exit");
        }

        [Fact]
        public void ExitWatchModeAndFarRequestEnd_RouteThroughTheHandOff()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            string exit = FarWatchSource.Body(watch, "internal void ExitWatchMode(");
            int complete = exit.IndexOf("TryCompleteEndSpawnCountdownEarly(WatchEndWarp.NearReasonToken(endReason), skipCameraRestore)", StringComparison.Ordinal);
            int interrupt = exit.IndexOf("InterruptEndCountdown(WatchEndWarp.NearReasonToken(endReason));", StringComparison.Ordinal);
            int restore = exit.IndexOf("RestoreCameraAfterWatchExit(", StringComparison.Ordinal);
            Assert.True(complete >= 0 && interrupt > complete && restore > interrupt, "the hand-off runs before the exit's own work");
            string far = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.cs"));
            string requestEnd = FarWatchSource.Body(far, "internal void RequestEnd(FarWatchEndReason reason)");
            int hook = requestEnd.IndexOf("host.TryCompleteEndSpawnCountdownFromFarWatch(", StringComparison.Ordinal);
            int sw = requestEnd.IndexOf("switch (state)", StringComparison.Ordinal);
            Assert.True(hook >= 0 && sw > hook, "the far watch asks the countdown before its own hand-back");
            Assert.Contains("reason != FarWatchEndReason.SwitchRequested", requestEnd);
        }

        [Fact]
        public void WatchedSpawnAt1x_SpawnsFirst_HoldsAndCountsDown_ThenHandsOver()
        {
            var rec = MakeRecording("rec-spawn");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = IndexOf(rec);

            int watchedIndex = index;
            var calls = new List<string>();
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            var policy = new ParsekPlaybackPolicy(engine, NewHost())
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentRealTimeOverrideForTesting = () => 30f,
                CurrentUTOverrideForTesting = () => 3000.0,
                TimelineInactiveIdsOverrideForTesting = c => new Dictionary<string, TimelineInactiveReason>(),
                WatchedRecordingIndexOverrideForTesting = () => watchedIndex,
                ExitWatchModeOverrideForTesting = () => { calls.Add("exit-watch"); watchedIndex = -1; },
                SpawnVesselOrChainTipOverrideForTesting = (r, i) =>
                {
                    calls.Add("spawn");
                    r.VesselSpawned = true;
                    r.SpawnedVesselPersistentId = 777u;
                },
                DeferredActivateVesselOverrideForTesting = pid => calls.Add("activate:" + pid),
                StartEndWatchHoldOverrideForTesting = (until, pending, max) =>
                    calls.Add("hold:" + until.ToString("0.#", CultureInfo.InvariantCulture)),
                StartEndCountdownOverrideForTesting = (reason, i, id, pid) =>
                    calls.Add("countdown:" + reason + ":" + id + ":" + pid),
                DestroyGhostOverrideForTesting = (i, reason) => calls.Add("destroy:" + reason),
            };
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = rec.VesselName };

            engine.RunPastEndFrameTailForTesting(index, rec, MakeFlags(rec), rec.EndUT + 1.0, queueCompletion: true);

            // The spawn runs at the countdown's start; the watch is still on, the ghost kept.
            Assert.Equal(new List<string> { "spawn", "hold:35", "countdown:ghost-spawned:rec-spawn:777" }, calls);
            Assert.True(engine.HasGhost(index));
            Assert.Contains(logLines, l => l.Contains("[Policy]") && l.Contains("End spawn countdown: #" + index)
                && l.Contains("pid=777"));

            // The countdown's end hands over in today's order.
            calls.Clear();
            policy.CompleteEndSpawnCountdown("rec-spawn", 777u);
            Assert.Equal(new List<string> { "exit-watch", "activate:777", "destroy:end spawn countdown" }, calls);
            Assert.Contains(logLines, l => l.Contains("End spawn countdown complete: #" + index));
        }

        [Fact]
        public void WatchedSpawnThatFails_EndsTheWatchAsBefore_NoCountdown()
        {
            var rec = MakeRecording("rec-blocked");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = IndexOf(rec);

            int watchedIndex = index;
            var calls = new List<string>();
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            var policy = new ParsekPlaybackPolicy(engine, NewHost())
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentRealTimeOverrideForTesting = () => 30f,
                WatchedRecordingIndexOverrideForTesting = () => watchedIndex,
                ExitWatchModeOverrideForTesting = () => { calls.Add("exit-watch"); watchedIndex = -1; },
                SpawnVesselOrChainTipOverrideForTesting = (r, i) => calls.Add("spawn"),
                StartEndCountdownOverrideForTesting = (reason, i, id, pid) => calls.Add("countdown"),
            };
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = rec.VesselName };

            engine.RunPastEndFrameTailForTesting(index, rec, MakeFlags(rec), rec.EndUT + 1.0, queueCompletion: true);

            Assert.Equal(new List<string> { "spawn", "exit-watch" }, calls);
            Assert.True(policy.heldGhosts.ContainsKey(index));   // the blocked spawn's retry hold, as before
        }

        [Fact]
        public void WatchedEndWithNoSpawn_CountsDownFiveSeconds_InsteadOfTheOldHold()
        {
            var rec = MakeRecording("rec-end");
            rec.VesselSnapshot = null;   // no spawn
            rec.TerminalStateValue = TerminalState.SubOrbital;
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = IndexOf(rec);

            bool warp = true;
            var calls = new List<string>();
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            var policy = new ParsekPlaybackPolicy(engine, NewHost())
            {
                IsWarpActiveOverrideForTesting = () => warp,
                CurrentRealTimeOverrideForTesting = () => 30f,
                WatchedRecordingIndexOverrideForTesting = () => index,
                FindNextWatchTargetOverrideForTesting = (i, r) => -1,
                StartEndWatchHoldOverrideForTesting = (until, pending, max) =>
                    calls.Add("hold:" + until.ToString("0.#", CultureInfo.InvariantCulture)
                        + ":" + max.ToString("0.#", CultureInfo.InvariantCulture)),
                StartEndCountdownOverrideForTesting = (reason, i, id, pid) => calls.Add("countdown:" + reason + ":" + pid),
                DropWarpForWatchedEndSpawnOverrideForTesting = () =>
                {
                    warp = false;
                    calls.Add("drop");
                    return new FarWatchWarpSnapshot { Valid = true, RateIndex = 4, Rate = 100f };
                },
            };
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = rec.VesselName };
            var flags = MakeFlags(rec);
            flags.needsSpawn = false;

            engine.RunPastEndFrameTailForTesting(index, rec, flags, rec.EndUT + 1.0, queueCompletion: true);

            // 5 s (the countdown) where SubOrbital held 3 s before; warp went to 1x first.
            Assert.Equal(new List<string> { "hold:35:35", "drop", "countdown:ghost-ended:0" }, calls);
            Assert.Contains(logLines, l => l.Contains("Watch hold started for #" + index + ": 5s terminal=SubOrbital"));
            Assert.Contains(logLines, l => l.Contains("Watch end countdown: time warp dropped to 1x: #" + index)
                && l.Contains("fromRate=100 fromIndex=4 rails"));
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void RunsForWatch_NeverInARewatch(bool rewatch, bool expected)
        {
            Assert.Equal(expected, WatchEndCountdown.RunsForWatch(rewatch));
        }

        /// <summary>
        /// A Mission Rewatch has its own Ending countdown ("Rewatch ending: back to the Space
        /// Center in N"): the watched ghost's end with no spawn keeps the old short hold and
        /// starts no regular countdown, so only one countdown ever runs in a rewatch.
        /// </summary>
        [Fact]
        public void RewatchWatchedEndWithNoSpawn_StartsNoRegularCountdown_OnlyTheRewatchsOwnRuns()
        {
            var rec = MakeRecording("rec-rewatch-end");
            rec.VesselSnapshot = null;   // no spawn
            rec.TerminalStateValue = TerminalState.SubOrbital;
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = IndexOf(rec);

            var calls = new List<string>();
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            var policy = new ParsekPlaybackPolicy(engine, NewHost())
            {
                IsRewatchOverrideForTesting = () => true,
                IsWarpActiveOverrideForTesting = () => true,
                CurrentRealTimeOverrideForTesting = () => 30f,
                WatchedRecordingIndexOverrideForTesting = () => index,
                FindNextWatchTargetOverrideForTesting = (i, r) => -1,
                StartEndWatchHoldOverrideForTesting = (until, pending, max) =>
                    calls.Add("hold:" + until.ToString("0.#", CultureInfo.InvariantCulture)),
                StartEndCountdownOverrideForTesting = (reason, i, id, pid) => calls.Add("countdown"),
                DropWarpForWatchedEndSpawnOverrideForTesting = () =>
                {
                    calls.Add("drop");
                    return new FarWatchWarpSnapshot { Valid = true, RateIndex = 4, Rate = 100f };
                },
            };
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = rec.VesselName };
            var flags = MakeFlags(rec);
            flags.needsSpawn = false;

            engine.RunPastEndFrameTailForTesting(index, rec, flags, rec.EndUT + 1.0, queueCompletion: true);

            // The old 3 s SubOrbital hold, no regular countdown and no countdown warp drop (the
            // rewatch's Ending drops warp itself).
            Assert.Equal(new List<string> { "hold:33" }, calls);
            Assert.Contains(logLines, l => l.Contains("[WatchEnd]")
                && l.Contains("watch end countdown: skipped in a rewatch reason=ghost-ended rec=#" + index));
            Assert.DoesNotContain(logLines, l => l.Contains("watch end countdown: start"));
        }

        /// <summary>
        /// In a rewatch the watched ghost's end spawn under warp still drops warp to 1x and
        /// spawns at once (the watch branch's fix), then hands over at once with no regular
        /// countdown, as before the countdown existed; the rewatch's own countdown follows.
        /// </summary>
        [Fact]
        public void RewatchWatchedSpawnUnderWarp_DropsWarpAndSpawns_ThenHandsOverWithNoRegularCountdown()
        {
            var rec = MakeRecording("rec-rewatch-spawn");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = IndexOf(rec);

            bool warp = true;
            int watchedIndex = index;
            var calls = new List<string>();
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            var policy = new ParsekPlaybackPolicy(engine, NewHost())
            {
                IsRewatchOverrideForTesting = () => true,
                IsWarpActiveOverrideForTesting = () => warp,
                CurrentRealTimeOverrideForTesting = () => 30f,
                CurrentUTOverrideForTesting = () => 3000.0,
                TimelineInactiveIdsOverrideForTesting = c => new Dictionary<string, TimelineInactiveReason>(),
                WatchedRecordingIndexOverrideForTesting = () => watchedIndex,
                ExitWatchModeOverrideForTesting = () => { calls.Add("exit-watch"); watchedIndex = -1; },
                SpawnVesselOrChainTipOverrideForTesting = (r, i) =>
                {
                    calls.Add("spawn");
                    r.VesselSpawned = true;
                    r.SpawnedVesselPersistentId = 778u;
                },
                DeferredActivateVesselOverrideForTesting = pid => calls.Add("activate:" + pid),
                StartEndWatchHoldOverrideForTesting = (until, pending, max) => calls.Add("hold"),
                StartEndCountdownOverrideForTesting = (reason, i, id, pid) => calls.Add("countdown"),
                DropWarpForWatchedEndSpawnOverrideForTesting = () =>
                {
                    warp = false;
                    calls.Add("drop");
                    return new FarWatchWarpSnapshot { Valid = true, RateIndex = 4, Rate = 100f };
                },
            };
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = rec.VesselName };

            engine.RunPastEndFrameTailForTesting(index, rec, MakeFlags(rec), rec.EndUT + 1.0, queueCompletion: true);

            Assert.Equal(new List<string> { "drop", "spawn", "exit-watch", "activate:778" }, calls);
            Assert.Contains(logLines, l => l.Contains("[WatchEnd]")
                && l.Contains("watch end countdown: skipped in a rewatch reason=ghost-spawned rec=#" + index));
            Assert.DoesNotContain(logLines, l => l.Contains("End spawn countdown: #"));
        }

        private static Recording MakeRecording(string id)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Probe",
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Orbiting,
            };
        }

        private static TrajectoryPlaybackFlags MakeFlags(Recording rec)
        {
            return new TrajectoryPlaybackFlags
            {
                recordingId = rec.RecordingId,
                needsSpawn = true,
                chainEndUT = rec.EndUT,
            };
        }

        private static ParsekFlight NewHost()
        {
            return (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
        }

        private static int IndexOf(Recording rec)
        {
            var committed = RecordingStore.CommittedRecordings;
            for (int k = 0; k < committed.Count; k++)
                if (ReferenceEquals(committed[k], rec)) return k;
            return -1;
        }
    }
}
