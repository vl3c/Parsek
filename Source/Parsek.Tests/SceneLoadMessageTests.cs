using System;
using System.Collections.Generic;
using Parsek.Logistics;
using Parsek.Tests.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Messages raised while a scene is being loaded, or right before one is, wait for the next
    /// settled scene (todo DESIGN-REVIEW-2026-12-23 S12-G5). Stock drops every post from the load
    /// request until the level finished loading, and removes the messages already on screen at the
    /// request. With no sink installed the post fails here the way stock drops it in a load.
    /// </summary>
    [Collection("Sequential")]
    public class SceneLoadMessageTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> shown = new List<string>();

        public SceneLoadMessageTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            StartupNotices.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.PendingScienceSubjects.Clear();
            ParsekScenario.ResetInstanceForTesting();
            RouteStore.ResetForTesting();
            RouteRunPrompt.ResetForTesting();
            MissionStore.ResetForTesting();
        }

        public void Dispose()
        {
            MissionStore.ResetForTesting();
            RouteRunPrompt.ResetForTesting();
            RouteStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.PendingScienceSubjects.Clear();
            ParsekScenario.ResetInstanceForTesting();
            StartupNotices.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = false;
        }

        // catches: the Re-Fly seal line lost in the load that follows the merge dialog.
        [Fact]
        public void SealLine_RaisedWhileASceneLoads_Waits()
        {
            MergeDialog.ApplyPlayerRequestedSeal(null);

            Assert.Equal(1, StartupNotices.PendingCount);
        }

        // catches: the ledger guard line (once per session) spending its one show on a post that
        // stock dropped.
        [Fact]
        public void LedgerGuardLine_RaisedWhileASceneLoads_Waits()
        {
            bool latch = false;
            KspStatePatcher.EmitDrawdownGuardClamp(
                "Funds", runningBalance: 60000.0, currentLive: 100000.0,
                wouldBeTarget: 60000.0, clampedTo: 100000.0,
                toastText: "Kept your earned funds",
                sessionToastLatch: ref latch, perSubjectScienceNote: false);

            Assert.True(latch);
            Assert.Equal(1, StartupNotices.PendingCount);
        }

        // catches: the merge on the way out of the flight handing the route line to stock one call
        // before the scene load removes it (stock takes the post, so a drop check alone misses it).
        [Fact]
        public void ExitMerge_RouteLineWaitsForTheNextScene_TheMergeLineDoesNot()
        {
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => shown.Add(m);
            RecordingTree tree = RouteRunPromptTests.BuildEligibleTree("t-exit");

            MergeDialog.PreTransitionOutcome outcome = MergeDialog.CommitPreTransitionWithoutDialog(
                () => PendingTreeSlot.StashPendingTree(tree), "test");

            Assert.Equal(MergeDialog.PreTransitionOutcome.Completed, outcome);
            Assert.DoesNotContain(shown, m => m.Contains("qualifies as a Supply Route"));
            Assert.Equal(1, StartupNotices.PendingCount);
            Assert.False(RouteStore.IsCandidatePrompted("t-exit"));
            Assert.Contains(shown, m => m.StartsWith("Merged", StringComparison.Ordinal));
        }
    }
}
