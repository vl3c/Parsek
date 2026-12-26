using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// PAT-6 and PAT-4 at the Space Center. <c>ParsekKSC.Update</c> is a MonoBehaviour callback
    /// that cannot run headless, so its pure parts are tested here (the shared pause rule has its own
    /// class, <see cref="PlaybackEntryFailurePauseTests"/>) and the wiring is read from the source:
    /// the loop calls the extracted per-recording method inside a try/catch, the method keeps no
    /// <c>continue</c>, and the ghost build is skipped once it made no ghost.
    /// </summary>
    [Collection("Sequential")]
    public class SpaceCenterOneFailingRecordingTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SpaceCenterOneFailingRecordingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static string KscSource()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekKSC.cs");
            return SourceScanText.StripCommentsAndMaskLiterals(SourceScanText.ReadSourceText(path));
        }

        private static string BodyOf(string prepared, string signature)
        {
            int at = prepared.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "not found: " + signature);
            return SourceScanText.BraceMatchedBlock(prepared, prepared.IndexOf('{', at));
        }

        // ---- PAT-4: a build that made no ghost is not tried again ---------------------------

        [Fact]
        public void ABuildThatMadeNoGhost_IsSkippedUntilTheCommittedListChanges_AndLoggedOnce()
        {
            var memo = new PlaybackEntryFailurePause();
            var rec = new Recording { RecordingId = "all-parts-missing", VesselName = "Mod Rocket" };
            Assert.False(ParsekKSC.ShouldSkipKscGhostBuild(memo, rec.RecordingId, 4));

            ParsekKSC.RememberFailedKscGhostBuild(memo, 2, rec, 4);

            // The frames after it: no build, and nothing more logged.
            for (int frame = 0; frame < 100; frame++)
                Assert.True(ParsekKSC.ShouldSkipKscGhostBuild(memo, rec.RecordingId, 4));
            Assert.Single(logLines.FindAll(l => l.Contains("[KSCGhost]") && l.Contains("id=all-parts-missing")));
            Assert.Contains(logLines, l => l.Contains("[INFO][KSCGhost]") && l.Contains("Ghost #2 \"Mod Rocket\"")
                && l.Contains("its build made no ghost")
                && l.Contains("end-of-flight vessel spawn is not affected"));

            // Another recording is unaffected; a committed-list change allows one more try.
            Assert.False(ParsekKSC.ShouldSkipKscGhostBuild(memo, "other", 4));
            Assert.False(ParsekKSC.ShouldSkipKscGhostBuild(memo, rec.RecordingId, 5));
        }

        [Fact]
        public void ARecordingWithNoId_IsNotRemembered()
        {
            var memo = new PlaybackEntryFailurePause();
            ParsekKSC.RememberFailedKscGhostBuild(memo, 0, new Recording { RecordingId = null }, 1);
            Assert.Equal(0, memo.Count);
            Assert.False(ParsekKSC.ShouldSkipKscGhostBuild(memo, null, 1));
        }

        [Fact]
        public void SpawnKscGhost_AsksTheMemoBeforeItBuilds_RemembersANullBuild_AndDestroysAnOrphanedRoot()
        {
            string src = KscSource();
            string spawn = BodyOf(src, "GhostPlaybackState SpawnKscGhost(Recording rec, int index)");
            int ask = spawn.IndexOf("ShouldSkipKscGhostBuild(kscGhostBuildFailures", StringComparison.Ordinal);
            int build = spawn.IndexOf("GhostVisualBuilder.BuildTimelineGhostFromSnapshot(", StringComparison.Ordinal);
            int remember = spawn.IndexOf("RememberFailedKscGhostBuild(kscGhostBuildFailures", StringComparison.Ordinal);
            int complete = spawn.IndexOf("CompleteKscGhostState(", StringComparison.Ordinal);
            int orphan = spawn.IndexOf("DestroyOrphanedKscGhostRoot(ghost", StringComparison.Ordinal);
            Assert.True(ask > 0 && build > ask && remember > build && complete > remember && orphan > complete,
                $"ask={ask} build={build} remember={remember} complete={complete} orphan={orphan}");
            Assert.Matches(new Regex(
                @"if \(ShouldSkipKscGhostBuild\(kscGhostBuildFailures, rec\.RecordingId, RecordingStore\.StateVersion\)\)\s*return null;"), spawn);
            Assert.Matches(new Regex(
                @"if \(buildResult == null\)\s*\{\s*RememberFailedKscGhostBuild\(kscGhostBuildFailures, index, rec, RecordingStore\.StateVersion\);\s*return null;"), spawn);
            Assert.Matches(new Regex(@"try\s*\{\s*return CompleteKscGhostState\("), spawn);
            Assert.Matches(new Regex(@"catch \(Exception\)\s*\{\s*DestroyOrphanedKscGhostRoot\(ghost, index, rec\);\s*throw;"), spawn);
        }

        // ---- PAT-6: the loop guards each recording's turn ----------------------------------

        [Fact]
        public void TheUpdateLoop_CallsThePerRecordingTurnInsideATryCatch_AfterThePauseCheck()
        {
            string src = KscSource();
            string update = BodyOf(src, "void Update()");
            Assert.Matches(new Regex(
                @"for \(int i = 0; i < rows\.Count; i\+\+\)\s*\{\s*"
                + @"(//[^\n]*\s*)*var rec = rows\[i\]\?\.ShipRowOf != null \? rows\[i\] : rows\[i\]\?\.Flown;\s*"
                + @"if \(kscFailurePause\.Count > 0 && IsKscRecordingPaused\(rec\)\)\s*\{\s*pausedThisFrame\+\+;\s*continue;\s*\}\s*"
                + @"try\s*\{\s*if \(rec\?\.ShipRowOf != null\)\s*UpdateKscShipRow\(i, rec, rows, currentUT, timelineInactiveIds,\s*"
                + @"warpRate, suppressGhosts, suppressVisualFx\);\s*else\s*"
                + @"UpdateKscRecordingPlayback\(i, rec, rows, currentUT, timelineInactiveIds,\s*"
                + @"ref structuralPass, warpRate, suppressGhosts, suppressVisualFx\);\s*\}\s*"
                + @"catch \(Exception ex\)\s*\{\s*failedThisFrame\+\+;\s*ContainKscRecordingFailure\(i, rec, ex\);\s*continue;\s*\}\s*"
                + @"if \(kscFailurePause\.Count > 0\)\s*NoteKscRecordingWorked\(i, rec\);"), update);
            Assert.Contains("LogKscPassFailures(failedThisFrame, pausedThisFrame, currentUT);", update);
            // The per-recording work lives in the guarded method only.
            Assert.DoesNotContain("UpdateSingleGhostKsc(", update);
            Assert.DoesNotContain("TrySpawnAtRecordingEnd(", update);
        }

        [Fact]
        public void TheTurnOfAFurtherShip_DrawsAndDoesNothingForTheCareer()
        {
            string turn = BodyOf(KscSource(), "private void UpdateKscShipRow(");
            Assert.Contains("UpdateUnitMemberKsc(", turn);
            Assert.DoesNotContain("Spawn", turn);
            Assert.DoesNotContain("flagCatchUp", turn);
            Assert.DoesNotContain("replayScope", turn);
        }

        [Fact]
        public void ThePerRecordingTurn_HasNoContinueLeft_AndHoldsTheDispatch()
        {
            string src = KscSource();
            string turn = BodyOf(src, "private void UpdateKscRecordingPlayback(");
            Assert.DoesNotMatch(new Regex(@"\bcontinue\s*;"), turn);
            Assert.DoesNotMatch(new Regex(@"\b(for|foreach|while)\s*\("), turn);
            // Every spawn asks the spawn half of the rule (a loop does not lift it), the ghost the other.
            Assert.Contains("rec, currentLoopUnits.IsMember(i) || rec.LoopPlayback, currentUT,", turn);
            // The fault injector of the in-game category OneFailingRecording runs before anything else.
            Assert.Matches(new Regex(@"^[^;]*\{\s*PlaybackEntryFailurePause\.ThrowIfArmedForTesting\(rec\.RecordingId\);"), turn);
            Assert.Contains("TryLoopFirstRunSpawnKsc(i, rec, currentUT, replayScope.HoldsSpawn);", turn);
            Assert.Contains("if (currentUT > rec.EndUT && !replayScope.HoldsSpawn)", turn);
            Assert.Equal(1, Regex.Matches(turn, @"replayScope\.HidesGhost").Count);
            Assert.Contains("RunKscSpawnOnlyDispatch(", turn);
            Assert.Contains("TrySpawnAtRecordingEnd(i, rec, loopFirstRun: rec.LoopPlayback);", turn);
            Assert.Contains("TryLoopFirstRunSpawnKsc(", turn);
            Assert.Contains("UpdateUnitMemberKsc(", turn);
            Assert.Contains("UpdateOverlapKsc(", turn);
            Assert.Equal(2, Regex.Matches(turn, @"UpdateSingleGhostKsc\(").Count);
        }

        [Fact]
        public void TheContainment_PausesHidesAndLogs_AndNeverThrows()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekKSC.EntryFailures.cs");
            string src = SourceScanText.StripCommentsAndMaskLiterals(SourceScanText.ReadSourceText(path));
            string contain = BodyOf(src, "private void ContainKscRecordingFailure(");
            Assert.Matches(new Regex(@"try\s*\{[\s\S]*kscFailurePause\.RecordFailure\([\s\S]*HideKscGhostsOfFailedRecording\(index\)[\s\S]*PlaybackEntryFailurePause\.LogFailure\([\s\S]*\}\s*catch \(Exception inner\)"), contain);
        }
    }

    /// <summary>
    /// PAT-7: the crash check's pass-due decision. A pass that threw waits its full retry time,
    /// whatever else would make a pass due; a pass that works behaves as before.
    /// </summary>
    public class PredictedCrashPassDueTests
    {
        private const float Now = 100f;

        private static bool Due(bool evaluatedOnce = true, int stateVersion = 3, int lastStateVersion = 3,
            double ut = 500, double nextDueUT = double.PositiveInfinity,
            float now = Now, float nextRecheck = float.PositiveInfinity, float retryAfter = float.NegativeInfinity)
            => PredictedCrashReconcilerHost.IsPassDue(evaluatedOnce, stateVersion, lastStateVersion, ut, nextDueUT,
                now, nextRecheck, retryAfter);

        [Fact]
        public void AWorkingPass_RunsOnEachTriggerAsBefore()
        {
            Assert.False(Due());
            Assert.True(Due(evaluatedOnce: false));
            Assert.True(Due(stateVersion: 4));
            Assert.True(Due(ut: 600, nextDueUT: 600));
            Assert.True(Due(nextRecheck: Now));
            Assert.False(Due(nextRecheck: Now + 0.1f));
        }

        [Fact]
        public void AFailedPass_WaitsItsFullTime_EvenWhenTheCommittedListChanges()
        {
            float retryAfter = PredictedCrashReconcilerHost.RetryAfterFailedPass(Now);
            Assert.Equal(Now + PredictedCrashReconcilerHost.PendingRecheckRealSeconds, retryAfter);

            // The list moved after the failure, the clock passed a predicted crash, the recheck
            // came, the first pass never finished: none of them runs a pass before the retry time.
            for (float t = Now; t < retryAfter; t += 0.5f)
            {
                Assert.False(Due(stateVersion: 9, now: t, retryAfter: retryAfter));
                Assert.False(Due(ut: 900, nextDueUT: 600, now: t, retryAfter: retryAfter));
                Assert.False(Due(nextRecheck: Now, now: t, retryAfter: retryAfter));
                Assert.False(Due(evaluatedOnce: false, now: t, retryAfter: retryAfter));
            }

            // At the retry time the recheck the failure set (nextRecheck = retryAfter) runs it.
            Assert.True(Due(now: retryAfter, nextRecheck: retryAfter, retryAfter: retryAfter));
            Assert.True(Due(stateVersion: 9, now: retryAfter, retryAfter: retryAfter));
        }

        // catches: a stage of a dropped flight never looked at again (ASR-10,
        // `2026-12-25_1416`): the commit's pass skipped it as owned by the live flight, and the
        // drop moved no committed list
        [Fact]
        public void AnOwnerComingOrGoing_WakesAPass()
        {
            bool Changed(string active = "t1", string lastActive = "t1", string pending = null,
                string lastPending = null, bool reFly = false, bool lastReFly = false)
                => PredictedCrashReconcilerHost.LiveOwnerChanged(
                    active, lastActive, pending, lastPending, reFly, lastReFly);

            Assert.False(Changed());
            Assert.False(Changed(active: null, lastActive: null));
            Assert.True(Changed(active: null));
            Assert.True(Changed(lastActive: null));
            Assert.True(Changed(active: "t2"));
            Assert.True(Changed(pending: "t1"));
            Assert.True(Changed(lastPending: "t1"));
            Assert.True(Changed(reFly: true));
            Assert.True(Changed(lastReFly: true));
        }

        [Fact]
        public void TheHost_ChecksTheOwnersBeforeTheRule()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "PredictedCrashReconcilerHost.cs");
            string src = SourceScanText.StripCommentsAndMaskLiterals(SourceScanText.ReadSourceText(path));
            int tickAt = src.IndexOf("private void Tick()", StringComparison.Ordinal);
            string tick = SourceScanText.BraceMatchedBlock(src, src.IndexOf('{', tickAt));
            Assert.Matches(new Regex(@"if \(LiveOwnerChanged\([\s\S]*lastActiveTreeId = activeTreeId;[\s\S]*lastPendingTreeId = pendingTreeId;[\s\S]*lastReFlyLive = reFlyLive;[\s\S]*evaluatedOnce = false;\s*\}\s*bool due = IsPassDue\("), tick);
        }

        [Fact]
        public void TheHost_AsksTheRule_AndAFailureBlocksTheNextPass()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "PredictedCrashReconcilerHost.cs");
            string src = SourceScanText.StripCommentsAndMaskLiterals(SourceScanText.ReadSourceText(path));
            int tickAt = src.IndexOf("private void Tick()", StringComparison.Ordinal);
            string tick = SourceScanText.BraceMatchedBlock(src, src.IndexOf('{', tickAt));
            Assert.Matches(new Regex(@"bool due = IsPassDue\(evaluatedOnce, stateVersion, lastStateVersion, ut, nextDueUT,\s*now, nextRecheckRealtime, retryAfterRealtime\);"), tick);
            int updateAt = src.IndexOf("private void Update()", StringComparison.Ordinal);
            string update = SourceScanText.BraceMatchedBlock(src, src.IndexOf('{', updateAt));
            Assert.Matches(new Regex(@"catch \(Exception ex\)\s*\{[\s\S]*retryAfterRealtime = RetryAfterFailedPass\(now\);\s*nextRecheckRealtime = retryAfterRealtime;"), update);
        }
    }
}
