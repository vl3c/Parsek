using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// S1-G1: a parked ship no saved flight owns, flown from the Tracking Station or a Space Center
    /// marker, starts its recording at its first change although it never leaves the ground. The
    /// scene's vessel change arms the watch before the flight-ready reset clears it, so the
    /// flight-ready setup arms it once more as its last step.
    /// </summary>
    public class FlightReadyWatchTests
    {
        private static string Skip(
            bool restoreScheduled = false, bool hasActiveTree = false, bool hasPendingTree = false,
            bool reFlyActive = false, bool onThePad = false, bool freshRollout = false,
            bool savedFlightOwnsVessel = false, bool isRecording = false, bool ghost = false, bool eva = false,
            bool enabled = true)
        {
            var arm = ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchAutoRecordArmDecision(
                ParsekFlightPostSwitchAutoRecord.ShouldArmPostSwitchAutoRecord(
                    enabled, isRecording, hasNewVessel: true, newVesselIsGhost: ghost),
                trackedInActiveTree: false,
                newVesselIsEva: eva);
            return ParsekFlightPostSwitchAutoRecord.FlightReadyWatchSkipReason(
                restoreScheduled, hasActiveTree, hasPendingTree, reFlyActive, onThePad, freshRollout,
                savedFlightOwnsVessel, arm);
        }

        [Fact]
        public void ParkedShipNoSavedFlightOwns_IsWatched()
        {
            Assert.Null(Skip());
        }

        [Fact]
        public void EveryOtherOwnerOfTheNextStart_KeepsTheWatchOff()
        {
            Assert.Equal("restore-scheduled", Skip(restoreScheduled: true));
            Assert.Equal("active-tree", Skip(hasActiveTree: true));
            Assert.Equal("pending-tree", Skip(hasPendingTree: true));
            Assert.Equal("re-fly", Skip(reFlyActive: true));
            Assert.Equal("on-the-pad", Skip(onThePad: true));
            Assert.Equal("fresh-rollout", Skip(freshRollout: true));
            Assert.Equal("saved-flight-owns-vessel", Skip(savedFlightOwnsVessel: true));
            Assert.Equal("not-armable", Skip(isRecording: true));
            Assert.Equal("not-armable", Skip(ghost: true));
            Assert.Equal("not-armable", Skip(eva: true));
            Assert.Equal("not-armable", Skip(enabled: false));
        }

        [Fact]
        public void FlightReadySetup_ArmsAfterTheResetAndEveryRestore()
        {
            string repo = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string source = SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(
                Path.Combine(repo, "Source", "Parsek", "Controllers", "ParsekFlight.cs")));
            int sig = source.IndexOf("void OnFlightReady()", StringComparison.Ordinal);
            Assert.True(sig >= 0);
            string body = SourceScanText.BraceMatchedBlock(source, source.IndexOf('{', sig));

            const string arm = "PostSwitchAutoRecorder.ArmPostSwitchAutoRecordAtFlightReady();";
            int at = body.IndexOf(arm, StringComparison.Ordinal);
            Assert.True(at >= 0,
                "the flight-ready reset clears the watch and nothing arms it again: a parked ship records nothing");
            Assert.Equal(at, body.LastIndexOf(arm, StringComparison.Ordinal));
            foreach (string before in new[]
                     {
                         "ResetFlightReadyState();",
                         "StartCoroutine(RestoreActiveTreeFromPending());",
                         "StartCoroutine(RestoreActiveTreeFromPendingForVesselSwitch());",
                         "TryRestoreCommittedTreeForSpawnedActiveVessel();",
                         "ConsumeFreshRecordingAfterDiscardedRestore(",
                         "MaybeShowPendingTreeMergeDialogOnFlightReady();",
                         "SwapReservedCrewInFlight();"
                     })
            {
                int step = body.LastIndexOf(before, StringComparison.Ordinal);
                Assert.True(step >= 0 && step < at, before + " must run before the watch is armed");
            }
        }
    }
}
