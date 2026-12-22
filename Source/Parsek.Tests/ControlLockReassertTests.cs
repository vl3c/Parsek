using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A watch keeps its control lock while it runs: stock empties KSP's whole lock list when
    /// docking mode is picked on the map, so both watches put their lock back on the next
    /// frame instead of leaving the unattended ship's staging and warp keys live.
    /// </summary>
    [Collection("Sequential")]
    public class ControlLockReassertTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ControlLockReassertTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            InputLockManager.lockStack.Remove(WatchModeController.WatchModeLockId);
        }

        public void Dispose()
        {
            InputLockManager.lockStack.Remove(WatchModeController.WatchModeLockId);
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        public void OnlyAHeldLockThatIsGoneIsSetAgain(bool watchHoldsIt, bool inLockList, bool expected)
        {
            Assert.Equal(expected, WatchModeController.ShouldReassertControlLock(watchHoldsIt, inLockList));
        }

        [Fact]
        public void WatchLock_ClearedDuringTheWatch_IsSetAgainWithTheWatchMask()
        {
            WatchModeController.ReassertWatchModeControlLock();

            Assert.True(InputLockManager.lockStack.TryGetValue(WatchModeController.WatchModeLockId, out ulong mask));
            Assert.Equal((ulong)WatchModeController.WatchModeLockMask, mask);
            Assert.Contains(logLines, l => l.Contains("[CameraFollow]")
                && l.Contains("\"ParsekWatch\" was cleared by something else during the watch: set again"));

            logLines.Clear();
            WatchModeController.ReassertWatchModeControlLock();
            Assert.Empty(logLines);
        }

        // Called every frame of a watch, after the not-watching return and the exits (a call
        // before them would lock the controls of a flight nobody watches).
        [Fact]
        public void BothWatches_CheckTheirLockEveryFrameTheyRun()
        {
            string watch = Read("WatchModeController.cs");
            int update = watch.IndexOf("internal void UpdateWatchCamera()", StringComparison.Ordinal);
            int notWatching = watch.IndexOf("if (watchedRecordingIndex < 0)", update, StringComparison.Ordinal);
            int suppressedExit = watch.IndexOf("WatchEndWarp.ReasonReFlySuppressed", update, StringComparison.Ordinal);
            int reassert = watch.IndexOf("ReassertWatchModeControlLock();", update, StringComparison.Ordinal);
            int nextStep = watch.IndexOf("HandleRewatchTabRecenter();", update, StringComparison.Ordinal);
            Assert.True(update > 0 && notWatching > update && suppressedExit > notWatching
                && reassert > suppressedExit && nextStep > reassert);

            string far = Read("FarWatchController.cs");
            int farUpdate = far.IndexOf("internal void Update()", StringComparison.Ordinal);
            int notRunning = far.IndexOf("if (!IsRunning)", farUpdate, StringComparison.Ordinal);
            int farReassert = far.IndexOf("ReassertInputLock();", farUpdate, StringComparison.Ordinal);
            int liveness = far.IndexOf("CheckShipLiveness();", farUpdate, StringComparison.Ordinal);
            Assert.True(farUpdate > 0 && notRunning > farUpdate && farReassert > notRunning && liveness > farReassert);
        }

        private static string Read(string file)
            => SourceTextCache.ReadAllText(Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", file));
    }
}
