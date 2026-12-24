using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Mission Rewatch's end (docs/dev/design-mission-rewatch.md 4, 6.1, 6.2; owner requests
    /// 2026-12-01 17:06Z / 17:10Z / 17:11Z): the Ending countdown at 1x, [ ] / W* starting it
    /// and a second press skipping it, the restore message's frame before the restore, no
    /// leave inside a far-watch or policy callback, no real spawn once the mission ended, and
    /// the restore's size and time prefilter.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchEndingTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private readonly string tempDir;
        private readonly ITestOutputHelper output;
        private int restoreCalls;
        private int coldReturns;
        private int warpIndex;
        private float warpRate = 1f;
        private int warpDrops;
        private float now;
        private bool paused;
        private readonly List<bool> warpLocks = new List<bool>();

        public MissionRewatchEndingTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => screenMessages.Add(m);
            RewatchSession.ResetForTesting();
            RewatchSession.InstallHooks();
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.WarpRateIndexForTesting = () => warpIndex;
            RewatchSession.WarpRateForTesting = () => warpRate;
            RewatchSession.PausedForTesting = () => paused;
            RewatchSession.WarpTo1xForTesting = () =>
            {
                warpDrops++;
                warpIndex = 0;
                warpRate = 1f;
            };
            RewatchSession.RestoreForTesting = () =>
            {
                restoreCalls++;
                return new RewatchReturnPoint.RestoreOutcome { Ok = true, Verified = true, Restored = 3 };
            };
            RewatchSession.ColdReturnForTesting = () => coldReturns++;
            RewatchSession.EndingWarpLockForTesting = on => warpLocks.Add(on);
            tempDir = Path.Combine(Path.GetTempPath(), "parsek_rewatch_end_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RewatchSession.ResetForTesting();
            try { Directory.Delete(tempDir, true); } catch (Exception) { }
        }

        private static void RunQueuedRestore()
        {
            for (int i = 0; i < RewatchSession.RestoreQueueTicks; i++)
                RewatchSession.Tick();
        }

        private List<string> CountdownMessages()
        {
            return screenMessages.Where(m => m.StartsWith("Rewatch ending:", StringComparison.Ordinal)).ToList();
        }

        // ------------------------------------------------------------------ pure decisions

        [Theory]
        [InlineData((int)RewatchState.Watching, (int)RewatchLeaveReason.MissionEnded, (int)RewatchEndRequestStep.StartCountdown)]
        [InlineData((int)RewatchState.Watching, (int)RewatchLeaveReason.PlayerStop, (int)RewatchEndRequestStep.StartCountdown)]
        [InlineData((int)RewatchState.Watching, (int)RewatchLeaveReason.MissionButton, (int)RewatchEndRequestStep.StartCountdown)]
        [InlineData((int)RewatchState.Watching, (int)RewatchLeaveReason.Seam, (int)RewatchEndRequestStep.LeaveNow)]
        [InlineData((int)RewatchState.Watching, (int)RewatchLeaveReason.Aborted, (int)RewatchEndRequestStep.LeaveNow)]
        [InlineData((int)RewatchState.Watching, (int)RewatchLeaveReason.SceneChange, (int)RewatchEndRequestStep.LeaveNow)]
        [InlineData((int)RewatchState.Ending, (int)RewatchLeaveReason.PlayerStop, (int)RewatchEndRequestStep.LeaveNow)]
        [InlineData((int)RewatchState.Ending, (int)RewatchLeaveReason.MissionButton, (int)RewatchEndRequestStep.LeaveNow)]
        [InlineData((int)RewatchState.Ending, (int)RewatchLeaveReason.MissionEnded, (int)RewatchEndRequestStep.Ignore)]
        [InlineData((int)RewatchState.Ending, (int)RewatchLeaveReason.Aborted, (int)RewatchEndRequestStep.LeaveNow)]
        [InlineData((int)RewatchState.Entering, (int)RewatchLeaveReason.PlayerStop, (int)RewatchEndRequestStep.LeaveNow)]
        [InlineData((int)RewatchState.Idle, (int)RewatchLeaveReason.PlayerStop, (int)RewatchEndRequestStep.Ignore)]
        [InlineData((int)RewatchState.Restoring, (int)RewatchLeaveReason.MissionEnded, (int)RewatchEndRequestStep.Ignore)]
        [InlineData((int)RewatchState.Returning, (int)RewatchLeaveReason.PlayerStop, (int)RewatchEndRequestStep.Ignore)]
        public void EndRequest_CountsDownOrLeavesByStateAndReason(int state, int reason, int expected)
        {
            Assert.Equal((RewatchEndRequestStep)expected,
                RewatchDecisions.DecideEndRequest((RewatchState)state, (RewatchLeaveReason)reason));
        }

        [Fact]
        public void EndingTick_WarpFirstThenOneNumberASecondThenTheLeave()
        {
            int n;
            Assert.Equal(RewatchEndingStep.Paused, RewatchDecisions.DecideEndingTick(true, 0, 1f, 0, 0, out n));
            Assert.Equal(RewatchEndingStep.DropWarp, RewatchDecisions.DecideEndingTick(false, 3, 50f, 0, 0, out n));
            Assert.Equal(RewatchEndingStep.DropWarp, RewatchDecisions.DecideEndingTick(false, 1, 2f, 4.9, 1, out n));
            // Index 0 with the rate still coming down is not yet 1x.
            Assert.Equal(RewatchEndingStep.WaitWarp, RewatchDecisions.DecideEndingTick(false, 0, 4f, 0, 0, out n));
            Assert.Equal(RewatchEndingStep.Show, RewatchDecisions.DecideEndingTick(false, 0, 1f, 0, 0, out n));
            Assert.Equal(5, n);
            Assert.Equal(RewatchEndingStep.Hold, RewatchDecisions.DecideEndingTick(false, 0, 1f, 0.99, 5, out n));
            Assert.Equal(RewatchEndingStep.Show, RewatchDecisions.DecideEndingTick(false, 0, 1f, 1.0, 5, out n));
            Assert.Equal(4, n);
            Assert.Equal(RewatchEndingStep.Show, RewatchDecisions.DecideEndingTick(false, 0, 1f, 4.5, 2, out n));
            Assert.Equal(1, n);
            Assert.Equal(RewatchEndingStep.Leave, RewatchDecisions.DecideEndingTick(false, 0, 1f, 5.0, 1, out n));
            Assert.Equal(5, RewatchDecisions.EndCountdownSeconds);
            Assert.True(RewatchDecisions.IsWarpAt1x(0, 1f));
            Assert.False(RewatchDecisions.IsWarpAt1x(0, 1.5f));
            Assert.False(RewatchDecisions.IsWarpAt1x(2, 1f));
            Assert.Equal("Rewatch ending: back to the Space Center in 3", RewatchDecisions.EndCountdownText(3));
        }

        [Theory]
        [InlineData((int)RewatchState.Watching, false, false)]
        [InlineData((int)RewatchState.Watching, true, true)]
        [InlineData((int)RewatchState.Entering, true, true)]
        [InlineData((int)RewatchState.Ending, false, true)]
        [InlineData((int)RewatchState.Restoring, false, true)]
        [InlineData((int)RewatchState.Returning, false, true)]
        [InlineData((int)RewatchState.Idle, false, false)]
        [InlineData((int)RewatchState.Rewinding, true, false)]
        public void RealSpawns_AreBlockedOnceTheRewatchEnds(int state, bool queued, bool blocked)
        {
            Assert.Equal(blocked, RewatchDecisions.BlocksRealSpawns((RewatchState)state, queued));
        }

        // ------------------------------------------------------------------ the session's end

        // catches (design 14): the far watch's end with no other mission ship flying jumping or
        // waiting instead of the end countdown, and the decision not logged.
        [Fact]
        public void MissionEnd_NoOtherShip_TheNextShipDecisionEndsTheRewatch()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchSession.NextShipRowsForTesting = () => new List<RewatchNextShipCandidate>();
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Equal(RewatchNextShipPhase.None, RewatchSession.NextShipPhase);
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch]") && l.Contains("NextShip none source=far-watch-end step=EndRewatch why=no-other-vessel"));
        }

        // catches: the rewatch leaving (restore + Space Center load) the instant the mission
        // ended, with nothing on screen (owner report 2026-12-01 17:06Z), or counting down
        // while time warp still runs (17:10Z).
        [Fact]
        public void MissionEnd_DropsWarpThenCountsFiveToOneAt1xThenRestores()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            warpIndex = 4;
            warpRate = 100f;
            now = 10f;
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Equal(0, restoreCalls);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Ending reason=MissionEnded: time warp to 1x"));

            RewatchSession.Tick();
            Assert.Equal(1, warpDrops);
            Assert.Empty(CountdownMessages());
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Ending: time warp to 1x from rateIndex=4"));

            for (int s = 0; s < 3; s++)
            {
                RewatchSession.Tick();
                now += 1f;
            }
            Assert.Equal(new[] { "in 5", "in 4", "in 3" }, CountdownMessages().Select(m => m.Substring(m.LastIndexOf("in ", StringComparison.Ordinal))).ToArray());

            // The player warps again: warp goes back to 1x and the count waits for it.
            warpIndex = 3;
            warpRate = 10f;
            now += 7f;
            RewatchSession.Tick();
            Assert.Equal(2, warpDrops);
            Assert.Contains(logLines, l => l.Contains("warp re-engaged during the countdown"));
            Assert.Equal(3, CountdownMessages().Count);
            // The pause menu holds the count too.
            paused = true;
            RewatchSession.Tick();
            now += 30f;
            RewatchSession.Tick();
            paused = false;
            Assert.Equal(3, CountdownMessages().Count);
            Assert.Equal(0, restoreCalls);

            for (int s = 0; s < 6 && restoreCalls == 0; s++)
            {
                RewatchSession.Tick();
                now += 1f;
            }
            RunQueuedRestore();
            Assert.Equal(1, restoreCalls);
            Assert.Equal(1, coldReturns);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
            Assert.Equal(RewatchLeaveReason.MissionEnded, RewatchSession.LastLeaveReason);
            Assert.Equal(new[] { "in 5", "in 4", "in 3", "in 2", "in 1" },
                CountdownMessages().Select(m => m.Substring(m.LastIndexOf("in ", StringComparison.Ordinal))).ToArray());
            // The restore message follows the last number.
            int last = screenMessages.FindLastIndex(m => m.StartsWith("Rewatch ending:", StringComparison.Ordinal));
            Assert.Equal(RewatchDecisions.RestoringText, screenMessages[last + 1]);
            Assert.Contains(logLines, l => l.Contains("Ending countdown done: ") && l.Contains("warpDrops=2"));
        }

        // catches: the player able to raise time warp during the end countdown (owner,
        // 2026-12-03: "block raising warp in the 5 second countdown at the end of rewatch"), or
        // the lock outliving the countdown (stock's control locks survive a scene change).
        [Fact]
        public void EndCountdown_LocksStockWarpUntilTheLeave()
        {
            Assert.False(RewatchDecisions.EndingBlocksWarpRaise(RewatchState.Watching));
            Assert.True(RewatchDecisions.EndingBlocksWarpRaise(RewatchState.Ending));
            Assert.False(RewatchDecisions.EndingBlocksWarpRaise(RewatchState.Returning));
            Assert.False(RewatchDecisions.EndingBlocksWarpRaise(RewatchState.Idle));

            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            Assert.Empty(warpLocks);
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.Equal(new[] { true }, warpLocks.ToArray());
            Assert.Contains(logLines, l => l.Contains("[Rewatch]")
                && l.Contains("Ending: time warp raise blocked (stock TIMEWARP lock ParsekRewatchEndingWarp, state-Ending)"));
            for (int s = 0; s < 8 && restoreCalls == 0; s++)
            {
                RewatchSession.Tick();
                now += 1f;
            }
            RunQueuedRestore();
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
            Assert.Equal(new[] { true, false }, warpLocks.ToArray());
            Assert.Contains(logLines, l => l.Contains("Ending: time warp raise unblocked") && l.Contains("state-Restoring"));
        }

        // catches: a cold load (or the test reset) leaving the countdown's warp lock set.
        [Fact]
        public void EndCountdown_ColdResetRemovesTheWarpLock()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchHooks.CallLeave(RewatchLeaveReason.PlayerStop);
            Assert.Equal(new[] { true }, warpLocks.ToArray());
            RewatchSession.ResetForTesting();
            Assert.Equal(new[] { true, false }, warpLocks.ToArray());
        }

        // catches: [ ] (or W*) leaving at once and freezing the game with no notice (owner
        // 17:11Z), and a second press not skipping the rest of the countdown.
        [Fact]
        public void PlayerStop_StartsTheCountdownAndASecondPressSkipsIt()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchHooks.CallLeave(RewatchLeaveReason.PlayerStop);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            RewatchSession.Tick();
            Assert.Single(CountdownMessages());
            // The mission's own end during the countdown changes nothing.
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.True(RewatchHooks.CallBlocksRealSpawns());
            RewatchSession.Tick();
            Assert.Equal(0, restoreCalls);

            RewatchHooks.CallLeave(RewatchLeaveReason.MissionButton);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]")
                && l.Contains("End request reason=MissionButton state=Ending: the countdown is skipped"));
            Assert.Equal(0, restoreCalls);
            RewatchSession.Tick();
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Leave reason=MissionButton"));
            RunQueuedRestore();
            Assert.Equal(1, restoreCalls);
            Assert.Equal(RewatchLeaveReason.MissionButton, RewatchSession.LastLeaveReason);
            Assert.Single(CountdownMessages());
        }

        // catches: the playtest's ordering (19:03:12): the far watch's end ran Leave inside the
        // playback policy's deferred-spawn flush, so the restore ran nested and the policy
        // then spawned a real vessel into the flight AFTER the verified restore.
        [Fact]
        public void EndFromACallback_NeverRestoresInsideItAndBlocksTheSpawnAfter()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            Assert.False(RewatchHooks.CallBlocksRealSpawns());
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            Assert.Equal(0, restoreCalls);
            Assert.True(RewatchHooks.CallBlocksRealSpawns());
        }

        [Fact]
        public void AbortFromACallback_LeavesOnlyFromTheSessionsUpdate()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchHooks.CallLeave(RewatchLeaveReason.Aborted);
            Assert.Equal(0, restoreCalls);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            RewatchSession.Tick();
            // A leave under way blocks spawns too, before the state moves.
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.True(RewatchHooks.CallBlocksRealSpawns());
            Assert.Equal(0, restoreCalls);
            RunQueuedRestore();
            Assert.Equal(1, restoreCalls);
            Assert.True(RewatchHooks.CallBlocksRealSpawns());
        }

        // catches: the restore running in the same frame as its message, so the message is
        // never drawn during the pause.
        [Fact]
        public void Leave_ShowsTheRestoreMessageAFrameBeforeTheRestore()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchSession.Leave(RewatchLeaveReason.Seam);
            Assert.Equal(RewatchDecisions.RestoringText, screenMessages.Last());
            Assert.Equal(0, restoreCalls);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Restore message shown reason=Seam"));
            RewatchSession.Tick();
            Assert.Equal(0, restoreCalls);
            RewatchSession.Leave(RewatchLeaveReason.PlayerStop);
            RewatchSession.Tick();
            Assert.Equal(1, restoreCalls);
            Assert.Equal(RewatchLeaveReason.Seam, RewatchSession.LastLeaveReason);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
        }

        [Fact]
        public void Wiring_TheFlightSpawnChokeAsksTheRewatchFirst()
        {
            string src = File.ReadAllText(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", "ParsekFlightSpawnHost.cs")));
            src = SourceScanText.StripCommentsAndMaskLiterals(src);
            int method = src.IndexOf("internal void SpawnVesselOrChainTip(Recording rec, int index)", StringComparison.Ordinal);
            int gate = src.IndexOf("RewatchHooks.CallBlocksRealSpawns()", method, StringComparison.Ordinal);
            int live = src.IndexOf("GhostPlaybackLogic.ShouldRefuseLiveFlownSpawn(", method, StringComparison.Ordinal);
            Assert.True(method > 0 && gate > method && live > gate, "the rewatch spawn gate is the spawn choke's first check");
            int hold = src.IndexOf("RewatchHooks.CallHoldsRealSpawnOf(rec?.RecordingId)", method, StringComparison.Ordinal);
            Assert.True(hold > gate && live > hold, "a ship the camera is leaving is held before any spawn check");
        }

        // ------------------------------------------------------------------ restore prefilter (6.2)

        private static RewatchFileEntry F(string path, long size, string sha, long mtime)
        {
            return new RewatchFileEntry { Path = path, Size = size, Sha1 = sha, MTimeUtcTicks = mtime };
        }

        [Fact]
        public void Prefilter_SizeAndTimeVouchOnlyForFilesWrittenBeforeTheVisit()
        {
            long start = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc).Ticks;
            long trust = RewatchRestorePlan.StatTrustBefore(start);
            long old = start - TimeSpan.FromMinutes(5).Ticks;
            long hot = start - TimeSpan.FromSeconds(2).Ticks;
            RewatchFileEntry m = F("a.prec", 10, "aa", old);
            Assert.True(RewatchRestorePlan.IsStatTrusted(m, F("a.prec", 10, null, old), trust));
            Assert.False(RewatchRestorePlan.NeedsHash(m, F("a.prec", 10, null, old), trust));
            // A same-size rewrite in the visit carries a later time: hashed.
            Assert.False(RewatchRestorePlan.IsStatTrusted(m, F("a.prec", 10, null, start + 50), trust));
            Assert.True(RewatchRestorePlan.NeedsHash(m, F("a.prec", 10, null, start + 50), trust));
            // A resized file is copied back with no hash.
            Assert.False(RewatchRestorePlan.NeedsHash(m, F("a.prec", 11, null, old), trust));
            // A file written just before the start (the entry save) is always hashed.
            RewatchFileEntry hotM = F("persistent.sfs", 10, "bb", hot);
            Assert.True(RewatchRestorePlan.NeedsHash(hotM, F("persistent.sfs", 10, null, hot), trust));
            // An older marker with no time: hashed.
            Assert.True(RewatchRestorePlan.NeedsHash(F("c", 3, "cc", 0), F("c", 3, null, old), trust));

            var marker = new List<RewatchFileEntry> { m, hotM, F("gone", 1, "g", old) };
            var current = new List<RewatchFileEntry>
            {
                F("a.prec", 10, null, old),
                F("persistent.sfs", 10, "zz", start + 99),
                F("extra", 4, null, start + 1),
            };
            RewatchRestorePlan plan = RewatchRestorePlan.Compute(marker, current, trust);
            Assert.Equal(new[] { "gone", "persistent.sfs" }, plan.Restore.ToArray());
            Assert.Equal(new[] { "extra" }, plan.Delete.ToArray());
            Assert.Equal(1, plan.StatOnly);
            // A file that carries a hash is judged by it, whatever its time says.
            var hashed = new List<RewatchFileEntry> { F("a.prec", 10, "different", old), F("persistent.sfs", 10, "bb", hot), F("gone", 1, "g", old) };
            RewatchRestorePlan plan2 = RewatchRestorePlan.Compute(marker, hashed, trust);
            Assert.Equal(new[] { "a.prec" }, plan2.Restore.ToArray());
        }

        [Fact]
        public void Marker_CarriesEachFilesTime()
        {
            var m = new RewatchMarker { Phase = RewatchMarkerPhase.Ready, SaveFolder = "c1", StartedUtcTicks = 5 };
            m.Files.Add(new RewatchFileEntry { Path = "a", Size = 1, Sha1 = "aa", MTimeUtcTicks = 638700000000000000L });
            m.Files.Add(new RewatchFileEntry { Path = "b", Size = 1, Sha1 = "bb" });
            RewatchMarker back = RewatchMarker.FromNode(m.ToNode());
            Assert.Equal(638700000000000000L, back.Files[0].MTimeUtcTicks);
            Assert.Equal(0L, back.Files[1].MTimeUtcTicks);
        }

        private string MakeFolder(string name, int files, int bytesEach, DateTime writtenUtc)
        {
            string dir = Path.Combine(tempDir, "saves", name);
            var rng = new Random(7);
            var buf = new byte[bytesEach];
            for (int i = 0; i < files; i++)
            {
                string sub = Path.Combine(dir, "Parsek", "Recordings", (i % 20).ToString("00"));
                Directory.CreateDirectory(sub);
                string p = Path.Combine(sub, "r" + i.ToString("0000") + ".prec");
                rng.NextBytes(buf);
                File.WriteAllBytes(p, buf);
                File.SetLastWriteTimeUtc(p, writtenUtc);
            }
            File.WriteAllText(Path.Combine(dir, "persistent.sfs"), "GAME { UT = 1 }");
            return dir;
        }

        // catches: the prefilter skipping a file the visit rewrote with the same size, or the
        // verify trusting a file it copied back without hashing it.
        [Fact]
        public void Restore_HashesOnlyWhatTheVisitTouchedAndStillPutsEverythingBack()
        {
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("p1", 40, 512, old);
            string point = Path.Combine(tempDir, "Rewatch", "p1");
            // A second back, see ReturnPoint_PrepareThenRestorePutsTheFolderBack.
            var marker = new RewatchMarker { SaveFolder = "p1", ProcessSessionId = "p", StartedUtcTicks = DateTime.UtcNow.AddSeconds(-1).Ticks };
            Assert.Null(RewatchReturnPoint.Prepare(save, point, marker, null));

            string same = Path.Combine(save, "Parsek", "Recordings", "03", "r0003.prec");
            byte[] original = File.ReadAllBytes(same);
            byte[] rewritten = (byte[])original.Clone();
            rewritten[0] ^= 0xFF;
            File.WriteAllBytes(same, rewritten);
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 2 }");
            File.WriteAllText(Path.Combine(save, "Parsek", "new.cfg"), "x");

            RewatchReturnPoint.RestoreOutcome o = RewatchReturnPoint.Restore(save, point, "Return restore", false);
            Assert.True(o.Ok);
            Assert.True(o.Verified);
            Assert.Equal(2, o.Restored);
            Assert.Equal(1, o.Deleted);
            Assert.Equal(original, File.ReadAllBytes(same));
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            // 39 old recordings vouched for by size and time; never hashed.
            Assert.Equal(39, o.StatOnly);
            Assert.True(o.HashedFiles <= 6, "hashed=" + o.HashedFiles);
            // Not discarded: the session deletes the point at the cold return's load.
            Assert.True(Directory.Exists(point));
            Assert.Equal(RewatchMarkerPhase.Restored, RewatchReturnPoint.ReadMarker(point).Phase);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]")
                && l.Contains("Return restore folder=p1 restored=2 deleted=1 unchanged=")
                && l.Contains("verified=True statOnly=39 hashed="));
        }

        // The measurement for the owner's timing ask (design 11): a folder like the playtest's
        // (1193 files, 71 MB, 3 files differing). Runs only with PARSEK_REWATCH_TIMING=1.
        [Fact]
        public void Timing_RestoreOfAPlaytestSizedFolder()
        {
            if (Environment.GetEnvironmentVariable("PARSEK_REWATCH_TIMING") != "1")
                return;
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("big", 1192, 71_000_000 / 1192, old);
            string point = Path.Combine(tempDir, "Rewatch", "big");
            var marker = new RewatchMarker { SaveFolder = "big", ProcessSessionId = "p", StartedUtcTicks = DateTime.UtcNow.Ticks };
            var sw = Stopwatch.StartNew();
            Assert.Null(RewatchReturnPoint.Prepare(save, point, marker, null));
            long prepareMs = sw.ElapsedMilliseconds;
            Action visit = () =>
            {
                File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 2 }");
                foreach (string f in new[] { "r0001.prec", "r0002.prec" })
                {
                    string p = Directory.GetFiles(save, f, SearchOption.AllDirectories)[0];
                    File.WriteAllText(p, "changed");
                }
            };

            // Before: the full hash of every file, twice (plan and re-digest), as step 1 shipped.
            visit();
            sw.Restart();
            RewatchMarker m = RewatchReturnPoint.ReadMarker(point);
            var cur = RewatchReturnPoint.ListFolder(save, hash: true);
            RewatchRestorePlan plan = RewatchRestorePlan.Compute(m.Files, cur);
            foreach (string r in plan.Restore)
                File.Copy(Path.Combine(point, "copy", r), Path.Combine(save, r), true);
            RewatchRestorePlan check = RewatchRestorePlan.Compute(m.Files, RewatchReturnPoint.ListFolder(save, hash: true));
            long beforeMs = sw.ElapsedMilliseconds;
            Assert.Empty(check.Restore);

            // After: the prefilter (the restore itself, discard deferred).
            visit();
            sw.Restart();
            RewatchReturnPoint.RestoreOutcome o = RewatchReturnPoint.Restore(save, point, "Return restore", false);
            long afterMs = sw.ElapsedMilliseconds;
            Assert.True(o.Verified);
            sw.Restart();
            RewatchReturnPoint.Discard(point, "timing");
            long discardMs = sw.ElapsedMilliseconds;
            output.WriteLine("prepare ms=" + prepareMs + " restore-before ms=" + beforeMs + " restore-after ms=" + afterMs
                + " restored=" + o.Restored + " statOnly=" + o.StatOnly + " hashed=" + o.HashedFiles
                + " hashedBytes=" + o.HashedBytes + " discard ms=" + discardMs);
            Console.WriteLine("REWATCH-TIMING prepare ms=" + prepareMs + " before ms=" + beforeMs + " after ms=" + afterMs
                + " discard ms=" + discardMs + " statOnly=" + o.StatOnly + " hashed=" + o.HashedFiles);
        }
    }
}
