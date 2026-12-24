using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Category <c>OneFailingRecording</c>: one recording whose playback throws must not stop the
    /// recordings after it in the committed list, in flight and at the Space Center (todo GPE2-5 /
    /// PAT-6). The throw is <see cref="PlaybackEntryFailurePause.ThrowForRecordingIdForTesting"/>,
    /// armed here for one recording id and cleared in a finally.
    ///
    /// <para>Needs two recordings with a ghost on screen, the later one within a minute of its end
    /// and owing a real vessel there: the <c>spawn-control-loop</c> preset. Anything less skips.</para>
    /// </summary>
    public class OneFailingRecordingInGameTests
    {
        private const string Tag = "OneFailingRecording";
        private const float PairWaitSeconds = 40f;
        private const double MaxSecondsToLaterEnd = 60.0;
        private const float SpawnGraceSeconds = 20f;
        private const float RetryGraceSeconds = 5f;

        /// <summary>One loop lap of the preset, whose trimmed recording has no ghost between laps.</summary>
        private const float ShownAgainSeconds = 25f;

        /// <summary>The later ghost is rebuilt at a lap change, so a few frames without it are normal.</summary>
        private const int MinLaterShownPercent = 80;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = "OneFailingRecording", Scene = GameScenes.FLIGHT,
            Description = "In flight a recording whose playback throws is logged and paused with its ghost hidden, the recording after it keeps its ghost and gets its real vessel at its end, and the failed one plays again once it stops throwing")]
        public IEnumerator Flight_TheRecordingsAfterAFailingOneGoOn()
        {
            GhostPlaybackEngine engine = ParsekFlight.Instance?.Engine;
            if (engine == null)
                InGameAssert.Skip("needs the flight ghost engine");
            return Run("flight", i => engine.TryGetGhostState(i, out GhostPlaybackState s) ? s : null);
        }

        [InGameTest(Category = "OneFailingRecording", Scene = GameScenes.SPACECENTER,
            Description = "At the Space Center a recording whose playback throws is logged and paused with its ghost hidden, the recording after it keeps its ghost and gets its real vessel at its end, and the failed one plays again once it stops throwing")]
        public IEnumerator SpaceCenter_TheRecordingsAfterAFailingOneGoOn()
        {
            ParsekKSC ksc = UnityEngine.Object.FindObjectOfType<ParsekKSC>();
            if (ksc == null)
                InGameAssert.Skip("needs the Space Center ghost host (ParsekKSC)");
            return Run("space-center",
                i => ksc.PrimaryGhostStatesForTesting.TryGetValue(i, out GhostPlaybackState s) ? s : null);
        }

        private static IEnumerator Run(string scene, Func<int, GhostPlaybackState> ghostAt)
        {
            int failing = -1, later = -1;
            float deadline = Time.realtimeSinceStartup + PairWaitSeconds;
            while (!FindPair(ghostAt, out failing, out later) && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (later < 0)
                InGameAssert.Skip("needs two recordings with a shown ghost, the later one within "
                    + MaxSecondsToLaterEnd.ToString("F0", IC) + " s of its end and without its real vessel yet");

            // [ERS-exempt] (folder allowlisted): ghost slots are raw committed-list indices.
            Recording failingRec = RecordingStore.CommittedRecordings[failing];
            Recording laterRec = RecordingStore.CommittedRecordings[later];
            string failureHead = "Playback of one recording threw, contained: scene=" + scene;
            string failureOfThis = failureHead + " #" + failing.ToString(IC) + " id=" + failingRec.RecordingId + " ";
            int failures = 0, otherFailures = 0;
            bool firstWasWarn = false, worksAgain = false;

            Action<string> prior = ParsekLog.TestObserverForTesting;
            ParsekLog.TestObserverForTesting = line =>
            {
                if (line.Contains(failureOfThis))
                {
                    if (failures++ == 0) firstWasWarn = line.Contains("[WARN]") && line.Contains(" failures=1 ");
                }
                else if (line.Contains(failureHead))
                    otherFailures++;
                else if (line.Contains("works again after it threw: #" + failing.ToString(IC) + " "))
                    worksAgain = true;
                prior?.Invoke(line);
            };
            try
            {
                PlaybackEntryFailurePause.ThrowForRecordingIdForTesting = failingRec.RecordingId;
                deadline = Time.realtimeSinceStartup + RetryGraceSeconds;
                while (failures == 0 && Time.realtimeSinceStartup < deadline)
                    yield return null;
                InGameAssert.IsTrue(failures == 1 && firstWasWarn,
                    "the throw of '" + failingRec.VesselName + "' was not logged once as a warning: lines="
                    + failures.ToString(IC));

                int frames = 0, laterShown = 0, failingShown = 0;
                deadline = Time.realtimeSinceStartup + SpawnGraceSeconds
                    + (float)Math.Max(0.0, laterRec.EndUT - Planetarium.GetUniversalTime());
                while (laterRec.SpawnedVesselPersistentId == 0 && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    frames++;
                    if (IsShown(ghostAt(later))) laterShown++;
                    if (IsShown(ghostAt(failing))) failingShown++;
                }
                bool failingSpawnedMeanwhile = failingRec.VesselSpawned;
                uint laterPid = laterRec.SpawnedVesselPersistentId;

                PlaybackEntryFailurePause.ThrowForRecordingIdForTesting = null;
                deadline = Time.realtimeSinceStartup + (float)PlaybackEntryFailurePause.PauseSeconds + RetryGraceSeconds;
                while (!worksAgain && Time.realtimeSinceStartup < deadline)
                    yield return null;
                bool shownAgain = false;
                deadline = Time.realtimeSinceStartup + ShownAgainSeconds;
                while (worksAgain && !shownAgain && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    shownAgain = IsShown(ghostAt(failing));
                }

                string summary = FormatSummary(scene, failing, failingRec.VesselName, later, laterRec.VesselName,
                    failures, otherFailures, frames, laterShown, failingShown, laterPid, worksAgain, shownAgain);
                ParsekLog.Info(Tag, summary);

                InGameAssert.IsTrue(laterPid != 0, "the later recording got no real vessel at its end: " + summary);
                InGameAssert.IsTrue(frames > 0 && laterShown * 100 >= frames * MinLaterShownPercent,
                    "the later recording's ghost was not kept on screen: " + summary);
                InGameAssert.IsTrue(failingShown == 0, "the failed recording's ghost hung on screen: " + summary);
                InGameAssert.IsFalse(failingSpawnedMeanwhile,
                    "the failing recording's turn ran to its end spawn, so nothing threw: " + summary);
                InGameAssert.IsTrue(otherFailures == 0, "another recording threw too: " + summary);
                InGameAssert.IsTrue(worksAgain && shownAgain,
                    "the failed recording did not play again after its pause: " + summary);
            }
            finally
            {
                PlaybackEntryFailurePause.ThrowForRecordingIdForTesting = null;
                ParsekLog.TestObserverForTesting = prior;
            }
        }

        internal static string FormatSummary(string scene, int failing, string failingName, int later,
            string laterName, int failures, int otherFailures, int frames, int laterShown, int failingShown,
            uint laterPid, bool worksAgain, bool shownAgain)
        {
            return string.Format(IC,
                "OneFailingRecording summary: scene={0} failing=#{1} '{2}' later=#{3} '{4}' failuresLogged={5} "
                + "otherFailures={6} frames={7} laterShown={8} failingShown={9} laterVesselPid={10} "
                + "worksAgain={11} shownAgain={12}",
                scene, failing, failingName, later, laterName, failures, otherFailures, frames, laterShown,
                failingShown, laterPid, worksAgain, shownAgain);
        }

        private static bool FindPair(Func<int, GhostPlaybackState> ghostAt, out int failing, out int later)
        {
            failing = later = -1;
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            double ut = Planetarium.GetUniversalTime();
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (string.IsNullOrEmpty(rec.RecordingId) || !IsShown(ghostAt(i)))
                    continue;
                if (failing < 0)
                    failing = i;
                else if (!rec.VesselSpawned && rec.EndUT > ut && rec.EndUT - ut <= MaxSecondsToLaterEnd)
                {
                    later = i;
                    return true;
                }
            }
            return false;
        }

        private static bool IsShown(GhostPlaybackState state)
            => state != null && state.ghost != null && state.ghost.activeSelf;
    }
}
