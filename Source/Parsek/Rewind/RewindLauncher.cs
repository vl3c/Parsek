using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Rewind launcher (RecordingStore services plan, service O): the plain rewind
    /// (Rewind-to-Launch and Warp-to-game-start) from the gate to the scene load. The
    /// can-rewind / can-fast-forward gates, the two entry points and their shared save-copy /
    /// pre-process / LoadGame / Space Center load, the rewind-save pre-processing (vessel strip
    /// and lead-time windback), the persistent.sfs writes around the load
    /// (<c>RewindLauncher.PersistentWrite.cs</c>), the playback-state reset a rewind runs on
    /// every committed recording, and the one-shot cleanup sets the OnLoad revert / rewind
    /// path arms for <c>ParsekFlight.OnFlightReady</c>. The rewind context itself stays in
    /// <see cref="RewindContext"/>, and the deferred UT-adjustment flags stay on
    /// <see cref="RecordingStore"/>: the ghost map presence, the KSC and tracking-station
    /// hosts and the kerbal walk read them, and those reads would put this type on their cycles.
    /// </summary>
    internal static partial class RewindLauncher
    {
        /// <summary>
        /// What a rewind does to later purchases, said in the rewind question and in the two Warp
        /// to time questions that go back (owner, 2026-12-29): the ledger rows stay and each
        /// applies when the clock reaches its date (docs/parsek-flight-recorder-design.md 14.1).
        /// </summary>
        internal const string PurchasesStaySentence =
            "What you bought since then stays on the timeline and arrives on its date.";

        /// <summary>The opening of the rewind and Re-Fly questions: today's game date, or nothing
        /// when it cannot be printed. Pure.</summary>
        internal static string NowSentence(string nowText)
            => string.IsNullOrEmpty(nowText) ? "" : "It is " + nowText + " now. ";

        /// <summary>
        /// The rewind question (owner, 2026-12-29): today's date, the launch and its date, the
        /// branch the button was on (<paramref name="branchName"/>, null on the flight's own row),
        /// where and when the player arrives, what replays and what becomes of later purchases.
        /// Pure; the caller prints the dates.
        /// </summary>
        internal static string ComposeRewindQuestion(string nowText, string vesselName, string launchDate,
            string branchName, int futureCount)
        {
            return NowSentence(nowText) + "Go back to the launch of \"" + vesselName + "\" on " + launchDate + "?"
                + (branchName != null ? "\n(from branch \"" + branchName + "\")" : "")
                + "\n\nYou arrive at the Space Center "
                + RecordingStore.RewindToLaunchLeadTimeSeconds.ToString("0", CultureInfo.InvariantCulture)
                + " seconds before it. " + FormatReplaysSentence(futureCount)
                + "\n\n" + PurchasesStaySentence;
        }

        /// <summary>Which flights replay after a rewind, with the number of later recordings
        /// (<see cref="RecordingStore.CountRecordingsWithLaterFlights"/>). Pure.</summary>
        internal static string FormatReplaysSentence(int futureCount)
            => futureCount <= 0
                ? "This flight flies again as a ghost."
                : "This flight and the later ones fly again as ghosts ("
                    + futureCount.ToString(CultureInfo.InvariantCulture)
                    + (futureCount == 1 ? " recording" : " recordings") + " after this launch).";

        /// <summary>
        /// Save-scoped reset (<see cref="RecordingStore.ResetSaveScopedStateForLoad"/>): drops the
        /// one-shot cleanup sets, as the store did before they moved here.
        /// </summary>
        internal static void ResetForLoad()
        {
            PendingCleanupPids = null;
            PendingCleanupNames = null;
            PendingRevertPreExistingPids = null;
        }

        /// <summary>
        /// Test reset (<see cref="RecordingStore.ResetForTesting"/>): the same fields as
        /// <see cref="ResetForLoad"/>. The two test seams stay as the test left them.
        /// </summary>
        internal static void ResetForTesting()
        {
            PendingCleanupPids = null;
            PendingCleanupNames = null;
            PendingRevertPreExistingPids = null;
        }

        /// <summary>
        /// Resets all playback state on committed recordings.
        /// Called during rewind to prepare all recordings for fresh replay.
        /// <paramref name="keepSpawnStateRecordingIds"/> names recordings whose spawned vessel
        /// the rewind kept as committed history (<see cref="RewindSpawnScope.ResolveRewindSpawnStripScope"/>):
        /// their spawn state (VesselSpawned / SpawnedVesselPersistentId and the spawn
        /// bookkeeping) is preserved so the kept vessel stays linked to its recording, the
        /// same way a revert restores an earlier tree's spawn state from the revert target.
        /// The post-strip reconcile still resets any of them whose vessel did not survive.
        /// </summary>
        internal static (int recordingCount, int treeCount) ResetAllPlaybackState(
            HashSet<string> keepSpawnStateRecordingIds = null)
        {
            TreeCommitService.MarkSupersededTerminalSpawnsForCommittedContinuations("ResetAllPlaybackState");

            var keptLogged = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < RecordingStore.CommittedRecordings.Count; i++)
                ResetRecordingPlaybackFields(RecordingStore.CommittedRecordings[i], keepSpawnStateRecordingIds, keptLogged);

            for (int i = 0; i < RecordingStore.CommittedTrees.Count; i++)
            {
                foreach (var rec in RecordingStore.CommittedTrees[i].Recordings.Values)
                    ResetRecordingPlaybackFields(rec, keepSpawnStateRecordingIds, keptLogged);
            }

            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    $"Playback state reset: {RecordingStore.CommittedRecordings.Count} recording(s), {RecordingStore.CommittedTrees.Count} tree(s), " +
                    $"keptHistorySpawnState={keptLogged.Count}");

            return (RecordingStore.CommittedRecordings.Count, RecordingStore.CommittedTrees.Count);
        }

        internal static void ResetRecordingPlaybackFields(
            Recording rec,
            HashSet<string> keepSpawnStateRecordingIds = null,
            HashSet<string> keptLogged = null)
        {
            // The terminal verdict is NOT touched: a committed recording's
            // TerminalStateValue is recorded content (real-vessel terminal events stamp
            // only the pending tree), and Destroyed / Recovered are never spawnable, so
            // the spawn fields below are all a re-spawn needs. Same rule as the OnLoad
            // tree-mutable-state reset (ParsekScenario.ResetTreeRecordingMutableStateForLoad).

            bool keepSpawnState = ShouldKeepSpawnState(keepSpawnStateRecordingIds, rec.RecordingId);
            if (keepSpawnState)
            {
                // Committed history the rewind kept: its vessel exists at the rewind target
                // and nothing that replays spawns it again, so its spawn link is kept too.
                if (keptLogged != null && keptLogged.Add(rec.RecordingId) && !RecordingStore.SuppressLogging)
                    ParsekLog.Verbose("Rewind",
                        $"Playback reset kept spawn state for committed history \"{rec.VesselName}\" " +
                        $"id={rec.RecordingId} spawnedPid={rec.SpawnedVesselPersistentId} vesselSpawned={rec.VesselSpawned}");
            }
            else
            {
                ClearSpawnState(rec);
            }
            rec.LastAppliedResourceIndex = -1;
            // SpawnSuppressedByRewind is cleared here so a subsequent rewind starts
            // from a clean slate. ParsekScenario.HandleRewindOnLoad re-marks the
            // active/source recording AFTER ResetAllPlaybackState fires.
            if (rec.SpawnSuppressedByRewind && !RecordingStore.SuppressLogging)
                ParsekLog.Verbose("Rewind",
                    $"SpawnSuppressedByRewind reset: \"{rec.VesselName}\" id={rec.RecordingId} " +
                    $"reason={rec.SpawnSuppressedByRewindReason ?? "<none>"}");
            rec.SpawnSuppressedByRewind = false;
            rec.SpawnSuppressedByRewindReason = null;
            rec.SpawnSuppressedByRewindUT = double.NaN;

            rec.SceneExitSituation = -1;
        }

        /// <summary>
        /// True when the rewind keeps this recording's spawn state: the keep set names its
        /// (non-empty) id.
        /// </summary>
        internal static bool ShouldKeepSpawnState(HashSet<string> keepSpawnStateRecordingIds, string recordingId)
        {
            return keepSpawnStateRecordingIds != null
                && !string.IsNullOrEmpty(recordingId)
                && keepSpawnStateRecordingIds.Contains(recordingId);
        }

        /// <summary>
        /// Zeroes the spawn link and every spawn-attempt counter, and drops the terminal
        /// spawn-safety deferral, so a replay can spawn the recording's vessel again.
        /// </summary>
        internal static void ClearSpawnState(Recording rec)
        {
            rec.ClearTransientSpawnState();
            rec.VesselDestroyed = false;
            TerminalOrbitSpawnSafety.Clear(rec);
        }

        /// <summary>
        /// Collects SpawnedVesselPersistentId values and vessel names from all committed
        /// recordings (standalone + tree) that currently have a spawned vessel.
        /// Must be called BEFORE ResetAllPlaybackState
        /// zeroes the PIDs.
        /// </summary>
        internal static (HashSet<uint> pids, HashSet<string> names) CollectSpawnedVesselInfo()
        {
            var pids = new HashSet<uint>();
            var names = new HashSet<string>();

            for (int i = 0; i < RecordingStore.CommittedRecordings.Count; i++)
            {
                uint pid = RecordingStore.CommittedRecordings[i].SpawnedVesselPersistentId;
                if (pid != 0)
                {
                    pids.Add(pid);
                    if (!string.IsNullOrEmpty(RecordingStore.CommittedRecordings[i].VesselName))
                        names.Add(RecordingStore.CommittedRecordings[i].VesselName);
                }
            }

            for (int i = 0; i < RecordingStore.CommittedTrees.Count; i++)
            {
                foreach (var rec in RecordingStore.CommittedTrees[i].Recordings.Values)
                {
                    if (rec.SpawnedVesselPersistentId != 0)
                    {
                        pids.Add(rec.SpawnedVesselPersistentId);
                        if (!string.IsNullOrEmpty(rec.VesselName))
                            names.Add(rec.VesselName);
                    }
                }
            }

            if (!RecordingStore.SuppressLogging && pids.Count > 0)
                ParsekLog.Info("RecordingStore",
                    $"CollectSpawnedVesselInfo: {pids.Count} PID(s), {names.Count} name(s)");

            return (pids, names);
        }

        // One-shot cleanup data: populated in ParsekScenario.OnLoad revert/rewind path
        // (before spawn state reset), consumed and cleared in ParsekFlight.OnFlightReady.
        internal static HashSet<uint> PendingCleanupPids { get; set; }

        internal static HashSet<string> PendingCleanupNames { get; set; }

        // BUG-H: pids of vessels present in the revert-target launch/prelaunch quicksave
        // (FlightDriver.PreLaunchState / PostInitState). A vessel whose pid is in this set
        // pre-existed the reverted launch and must NEVER be stripped/recovered — it belongs
        // to an unrelated mission, not the reverted flight. Populated in the OnLoad revert
        // path, consumed and cleared in ParsekFlight.OnFlightReady (belt-and-suspenders
        // cleanup). Null when there is no active revert scope.
        internal static HashSet<uint> PendingRevertPreExistingPids { get; set; }

        /// <summary>
        /// Bug #134: after the rewind strip has already removed orphaned spawned
        /// protoVessels from the loaded flight state, the pending one-shot cleanup
        /// data must be dropped so <c>ParsekFlight.OnFlightReady</c> does not re-run
        /// with the overbroad all-recording name set and destroy freshly-spawned past
        /// vessels. The revert path's alreadyHasCleanupData guard then sees null and
        /// collects fresh data if it needs any.
        /// Called from <c>ParsekScenario.HandleRewindOnLoad</c> right after the strip.
        /// </summary>
        internal static void ClearPendingCleanupAfterRewindStrip()
        {
            PendingCleanupPids = null;
            PendingCleanupNames = null;
            PendingRevertPreExistingPids = null;
            ParsekLog.Info("Rewind",
                "OnLoad: cleared PendingCleanupPids/Names after strip - " +
                "prevents OnFlightReady from destroying freshly-spawned past vessels");
        }

        /// <summary>
        /// The armed-cleanup trigger <c>ParsekFlight.OnFlightReady</c> tests before
        /// running its belt-and-suspenders orphaned-vessel recovery. Kept next to
        /// <see cref="ClearPendingCleanupAfterRewindStrip"/> so the clear and the gate
        /// it silences read the same two fields.
        /// </summary>
        internal static bool ShouldRunPendingCleanupOnFlightReady()
        {
            return PendingCleanupPids != null || PendingCleanupNames != null;
        }

        /// <summary>
        /// Checks whether the player can rewind to a given recording's launch point.
        /// </summary>
        internal static bool CanRewind(Recording rec, out string reason, bool isRecording)
        {
            return CanRewind(rec, out reason, isRecording, allowBeforeReinstall: false);
        }

        /// <summary>
        /// <see cref="CanRewind(Recording, out string, bool)"/>; <paramref name="allowBeforeReinstall"/>
        /// is true only for a Mission Rewatch, a visit that puts the save back afterwards, so it
        /// may show a launch from before a reinstall (owner ruling 7, 2026-12-18).
        /// </summary>
        internal static bool CanRewind(Recording rec, out string reason, bool isRecording, bool allowBeforeReinstall)
        {
            string resolvedSave = RecordingStore.GetRewindSaveFileName(rec);
            // Read only when no save resolves: the table calls this per frame for rows that have one.
            bool flewBeforeRecording = string.IsNullOrEmpty(resolvedSave)
                && LineStartedWithoutLaunch(rec, RecordingStore.CommittedTrees);
            bool beforeReinstall = !allowBeforeReinstall && !string.IsNullOrEmpty(resolvedSave)
                && IsLaunchRewindBeforeReinstall(rec);
            if (!CanRewindPreFileCheck(resolvedSave, out reason, isRecording, flewBeforeRecording, beforeReinstall))
                return false;

            // The stored save is <name>.sfs.gz or, written before compression or by the plain
            // fallback, <name>.sfs.
            bool saveExists = RecordingPaths.ResolveRewindSavePath(resolvedSave) != null;
            return CanRewindWithResolvedSaveState(resolvedSave, saveExists, out reason, isRecording, beforeReinstall);
        }

        /// <summary>
        /// <see cref="UninstallGapTakeover.IsBeforeReinstall"/> against the loaded save's latest
        /// reinstall (<see cref="Ledger.LatestReinstallUT"/>). Logs the refusal rate-limited per
        /// <paramref name="what"/>, because the UI gates read it every frame. Every way back in
        /// time (Rewind to Launch, Re-Fly, its Retry, the career start) asks this.
        /// </summary>
        internal static bool IsBeforeLatestReinstall(double targetUT, string what)
        {
            double latest = Ledger.LatestReinstallUT;
            bool before = UninstallGapTakeover.IsBeforeReinstall(targetUT, latest);
            if (before)
                ParsekLog.InfoRateLimited(UninstallGapTakeover.Tag, "before-reinstall|" + (what ?? "(none)"),
                    string.Format(CultureInfo.InvariantCulture,
                        "refused going back to ut={0} ({1}): before the latest reinstall at ut={2}",
                        targetUT.ToString("R", CultureInfo.InvariantCulture), what ?? "(none)",
                        latest.ToString("R", CultureInfo.InvariantCulture)));
            return before;
        }

        /// <summary>
        /// Whether <paramref name="rec"/>'s launch save (its rewind owner's, dated at the owner's
        /// start) lies before the save's latest reinstall: going back there is refused like going
        /// back to before a first install (owner ruling 7, 2026-12-18;
        /// <see cref="UninstallGapTakeover.BeforeReinstallReason"/>). False with no gap.
        /// </summary>
        internal static bool IsLaunchRewindBeforeReinstall(Recording rec)
        {
            Recording owner = RecordingStore.GetRewindRecording(rec);
            if (owner == null)
                return false;
            return IsBeforeLatestReinstall(owner.StartUT,
                "rewind-to-launch rec=" + (owner.RecordingId ?? "(none)"));
        }

        /// <summary>
        /// Testable core of <see cref="CanRewind"/> once tree-root save resolution and file
        /// existence have already been computed by the caller.
        /// </summary>
        internal static bool CanRewindWithResolvedSaveState(
            string resolvedSave, bool saveExists, out string reason, bool isRecording,
            bool beforeReinstall = false)
        {
            if (!CanRewindPreFileCheck(resolvedSave, out reason, isRecording, false, beforeReinstall))
                return false;

            if (!saveExists)
            {
                reason = "Rewind save file missing";
                // Per-frame logging removed (was 3.7% of all log output); reason returned to caller
                return false;
            }

            reason = "";
            // Per-frame logging removed; reason returned to caller
            return true;
        }

        /// <summary>The refusals of <see cref="InFlightRefusal"/>.</summary>
        internal const string LeaveFlightFirstReason = "Leave the flight first, then rewind";
        internal const string DecideLastFlightFirstReason = "Merge or discard your last flight first";

        /// <summary>The refusal when no rewind save resolves for a recording.</summary>
        internal const string NoRewindSaveReason = "No rewind save available";

        /// <summary>
        /// The refusal when no rewind save resolves because the vessel's recorded line began
        /// in flight, not at a launch: the vessel was already flying (or landed somewhere)
        /// when Parsek started recording it, typically a vessel from before Parsek was
        /// installed, first recorded on a Tracking Station Fly or a map switch. Its start is
        /// recorded with no rewind save by design (owner ruling 2026-12-18).
        /// </summary>
        internal const string FlewBeforeRecordingReason =
            "This ship was already flying before Parsek recorded it, so there is no launch to go back to";

        /// <summary>
        /// The recording that starts <paramref name="rec"/>'s recorded line: its tree's root
        /// when the tree is found among <paramref name="trees"/>, else the recording itself.
        /// Pure.
        /// </summary>
        internal static Recording ResolveLineStartRecording(Recording rec, IList<RecordingTree> trees)
        {
            if (rec == null) return null;
            if (string.IsNullOrEmpty(rec.TreeId) || trees == null) return rec;
            for (int i = 0; i < trees.Count; i++)
            {
                RecordingTree tree = trees[i];
                if (tree == null || !string.Equals(tree.Id, rec.TreeId, StringComparison.Ordinal))
                    continue;
                Recording root;
                if (!string.IsNullOrEmpty(tree.RootRecordingId)
                    && tree.Recordings != null
                    && tree.Recordings.TryGetValue(tree.RootRecordingId, out root)
                    && root != null)
                    return root;
                break;
            }
            return rec;
        }

        /// <summary>
        /// Whether a recording's start shows no launch: no launch site was captured, and the
        /// start situation is known and is not Prelaunch. A launch start always carries its
        /// site (<c>FlightRecorder.ShouldCaptureLaunchSite</c>), so a launch whose save was lost
        /// or pruned keeps the plain "no rewind save" wording. An unknown situation (a recording
        /// written before start locations were captured) and an EVA start are not claimed.
        /// Pure.
        /// </summary>
        internal static bool IsStartWithoutLaunch(Recording start)
        {
            if (start == null) return false;
            if (!string.IsNullOrEmpty(start.LaunchSiteName)) return false;
            if (string.IsNullOrEmpty(start.StartSituation)) return false;
            if (string.Equals(start.StartSituation, "Prelaunch", StringComparison.Ordinal)) return false;
            if (string.Equals(start.StartSituation, "EVA", StringComparison.Ordinal)) return false;
            return true;
        }

        /// <summary>
        /// Whether <paramref name="rec"/>'s recorded line began without a launch (see
        /// <see cref="IsStartWithoutLaunch"/> on <see cref="ResolveLineStartRecording"/>), so
        /// a missing rewind save is explained by <see cref="FlewBeforeRecordingReason"/>.
        /// Logs the decision rate-limited per line start, since UI gates read it every frame.
        /// </summary>
        internal static bool LineStartedWithoutLaunch(Recording rec, IList<RecordingTree> trees)
        {
            Recording start = ResolveLineStartRecording(rec, trees);
            bool result = IsStartWithoutLaunch(start);
            if (start != null)
            {
                ParsekLog.VerboseRateLimited("Rewind",
                    "no-launch-save-" + (start.RecordingId ?? "<none>"),
                    () => string.Format(CultureInfo.InvariantCulture,
                        "No rewind save for rec={0} lineStart={1} vessel=\"{2}\" startSituation={3} launchSite={4}: {5}",
                        rec.RecordingId ?? "<none>",
                        start.RecordingId ?? "<none>",
                        start.VesselName ?? "",
                        start.StartSituation ?? "(null)",
                        start.LaunchSiteName ?? "(null)",
                        result ? "line began in flight, no launch to rewind to" : "launch line, save missing"));
            }
            return result;
        }

        /// <summary>
        /// The gate's in-flight half. A flight being flown, or a crashed one that waits, does not
        /// refuse a rewind: <see cref="LeaveFlightAndRewind"/> saves it first. What still refuses is
        /// a Re-Fly attempt, which only the player's own Merge or Discard ends, and a waiting flight
        /// that is not saved without a question (auto-merge off).
        /// </summary>
        private static string InFlightRefusal(bool isRecording)
        {
            if (isRecording && ParsekScenario.IsReFlyOrMergeJournalLive())
                return LeaveFlightFirstReason;
            if (PendingTreeSlot.HasPendingTree && !IsWaitingFlightSavedFirst())
                return DecideLastFlightFirstReason;
            return null;
        }

        private static bool IsWaitingFlightSavedFirst()
        {
            return PendingTreeSlot.PendingTreeStateValue == PendingTreeState.Finalized
                && ParsekFlight.Instance != null
                && ParsekScenario.IsAutoMerge
                && !ParsekScenario.IsReFlyOrMergeJournalLive();
        }

        internal static bool CanRewindPreFileCheck(string resolvedSave, out string reason, bool isRecording,
            bool flewBeforeRecording = false, bool beforeReinstall = false)
        {
            if (CameraDroneIdentity.Exists)
            {
                reason = CameraDroneIdentity.BlockedHoverText;
                return false;
            }

            if (RewindContext.IsRewinding)
            {
                reason = "Rewind already in progress";
                // Per-frame logging removed (was 3.7% of all log output); reason returned to caller
                return false;
            }

            if (string.IsNullOrEmpty(resolvedSave))
            {
                reason = flewBeforeRecording ? FlewBeforeRecordingReason : NoRewindSaveReason;
                // Per-frame logging removed (was 3.7% of all log output); reason returned to caller
                return false;
            }

            // A launch save dated before the latest reinstall: going back there is refused for
            // good (owner ruling 7), so it comes before the reasons the player can clear.
            if (beforeReinstall)
            {
                reason = UninstallGapTakeover.BeforeReinstallReason;
                return false;
            }

            string inFlight = InFlightRefusal(isRecording);
            if (inFlight != null)
            {
                reason = inFlight;
                // Per-frame logging removed (was 3.7% of all log output); reason returned to caller
                return false;
            }

            reason = "";
            // Per-frame logging removed; reason returned to caller
            return true;
        }

        /// <summary>
        /// Validates whether the player can fast-forward to a future recording's start.
        /// No save file is required (FF advances UT, doesn't load a save), and a running or a just
        /// crashed flight does not refuse it: the clock moves on in place as at a mission's Warp
        /// to..., and the flight goes on.
        /// </summary>
        internal static bool CanFastForward(Recording rec, out string reason)
        {
            if (!CanFastForwardPreRuntime(rec, out reason))
                return false;

            return CanFastForwardAtUT(rec, Planetarium.GetUniversalTime(), out reason);
        }

        /// <summary>
        /// Testable core of <see cref="CanFastForward"/> with the current UT supplied by the caller.
        /// </summary>
        internal static bool CanFastForwardAtUT(Recording rec, double now, out string reason)
        {
            return CanFastForwardAtUT(rec, now, out reason, ForwardJumpLadderGate.KerbalOnLadderNow());
        }

        /// <summary>The whole gate, with the ladder reading supplied by the caller.</summary>
        internal static bool CanFastForwardAtUT(Recording rec, double now, out string reason, bool kerbalOnLadder)
        {
            if (!CanFastForwardPreRuntime(rec, out reason))
                return false;

            if (now >= rec.StartUT)
            {
                reason = "Recording is not in the future";
                // Per-frame logging removed (was 20% of all log output); reason returned to caller
                return false;
            }

            if (kerbalOnLadder)
            {
                reason = ForwardJumpLadderGate.HoverText;
                return false;
            }

            reason = "";
            // Per-frame logging removed; reason returned to caller
            return true;
        }

        internal static bool CanFastForwardPreRuntime(Recording rec, out string reason)
        {
            if (CameraDroneIdentity.Exists)
            {
                reason = CameraDroneIdentity.BlockedHoverText;
                return false;
            }

            if (RewindContext.IsRewinding)
            {
                reason = "Rewind already in progress";
                // Per-frame logging removed (was 20% of all log output); reason returned to caller
                return false;
            }

            if (rec == null || rec.Points.Count == 0)
            {
                reason = "Recording not available";
                // Per-frame logging removed (was 20% of all log output); reason returned to caller
                return false;
            }

            var scenario = ParsekScenario.Instance;
            // Cascade overload: a parent-anchored debris child whose parent
            // was retired must also refuse fast-forward; without this, the
            // child stays interactive in the recordings table even though
            // its trajectory belongs to a retired re-fly fork.
            if (EffectiveState.IsRewindRetired(
                    rec,
                    RecordingStore.CommittedRecordings,
                    object.ReferenceEquals(null, scenario) ? null : scenario.RecordingRewindRetirements))
            {
                reason = "This recording was removed by a rewind";
                return false;
            }

            reason = "";
            // Per-frame logging removed; reason returned to caller
            return true;
        }

        /// <summary>
        /// Clears the rewind context + the replay-target scope. The production callers are
        /// the load-failure paths inside <see cref="ExecuteRewindSaveLoad"/>, which is the
        /// ONLY place a rewind can unwind itself: the flags otherwise live until
        /// <c>HandleRewindOnLoad</c>'s <c>EndRewind()</c> in the reloaded scene.
        ///
        /// <para>Internal (not private) for ONE seam-abort consumer: the test-command
        /// applier <c>ParsekTestCommandAddon.TryCompleteInvokeRewindToLaunch</c>'s
        /// rewind-timeout branch. A reload that never settles reaches neither of the two
        /// clearing paths, so <c>RewindContext.IsRewinding</c> would stay armed for the
        /// rest of the process - the next <c>ParsekScenario.OnLoad</c> would take the
        /// rewind branch, and every later <see cref="CanRewind"/> would refuse. The verb
        /// that aborts the seam resets what the abort stranded.</para>
        /// </summary>
        internal static void ResetRewindFlags()
        {
            RewindContext.EndRewind();
            SceneEntryVesselScope.ClearRewindReplayTargetScope();
            RewindCarry.ClearRewindCarriedRewindPoints("rewind-flags-reset");
            RewindCarry.ClearRewindCarriedStagedLists("rewind-flags-reset");
        }

        /// <summary>
        /// Initiates a rewind to the given recording's launch point.
        /// Sets rewind flags, copies the save file to the root saves dir (KSP's LoadGame
        /// doesn't support subdirectory paths), loads it, then deletes the temp copy.
        /// Returns true when the Space Center load was requested; false when it refused (no
        /// rewind owner, an unfinished re-fly merge journal) or the load failed, and the
        /// player stays in the current scene.
        /// </summary>
        internal static bool InitiateRewind(Recording rec)
        {
            return InitiateRewind(rec, out _);
        }

        /// <summary>
        /// <see cref="InitiateRewind(Recording)"/>, also telling the caller whether a failure
        /// already posted its own screen message (<see cref="RewindSaveDamagedMessage"/> or
        /// <see cref="SaveFileInUseMessage"/>), so a caller with its own failure message shows one
        /// message per click (ruling R9).
        /// </summary>
        internal static bool InitiateRewind(Recording rec, out bool refusalAnnounced)
        {
            return InitiateRewind(rec, out refusalAnnounced, allowBeforeReinstall: false);
        }

        /// <summary>
        /// <see cref="InitiateRewind(Recording, out bool)"/>; <paramref name="allowBeforeReinstall"/>
        /// is true only for a Mission Rewatch (a visit that puts the save back afterwards). Any
        /// other rewind to a launch save dated before the latest reinstall is refused here too,
        /// whatever gate the caller read (owner ruling 7).
        /// </summary>
        internal static bool InitiateRewind(Recording rec, out bool refusalAnnounced, bool allowBeforeReinstall)
        {
            refusalAnnounced = false;
            if (!allowBeforeReinstall && rec != null && IsLaunchRewindBeforeReinstall(rec))
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Warn("Rewind",
                        $"InitiateRewind refused for '{rec.VesselName}' (id={rec.RecordingId}): " +
                        "its launch save is dated before the latest reinstall");
                return false;
            }
            // Resolve the rewind save owner — may be the tree root for branch recordings.
            // All save-related fields (filename, resources, UT) come from the owner,
            // since the quicksave was captured at the owner's launch.
            var owner = RecordingStore.GetRewindRecording(rec);
            if (owner == null)
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Error("Rewind",
                        $"InitiateRewind: no rewind owner for '{rec.VesselName}' (id={rec.RecordingId})");
                return false;
            }

            bool isTreeBranch = owner != rec;
            if (isTreeBranch && !RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    $"Rewind via tree root: branch '{rec.VesselName}' -> root '{owner.VesselName}' " +
                    $"save={owner.RewindSaveFileName}");

            // Refuse rewind during an active re-fly merge journal. The rewind carries the
            // RecordingSupersedes list the merge journal is in the middle of writing
            // across the load; running both concurrently could leave the ledger
            // half-committed across the LoadGame boundary. Half-fix is worse than
            // no-fix — let MergeJournalOrchestrator.RunFinisher resolve the journal
            // on the next OnLoad first, then the user can rewind.
            var scenarioForJournalCheck = ParsekScenario.Instance;
            if (IsMergeJournalUnfinished(scenarioForJournalCheck?.ActiveMergeJournal))
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Error("Rewind",
                        $"Cannot rewind during an active re-fly merge — finish the merge first " +
                        $"(journalPhase={scenarioForJournalCheck.ActiveMergeJournal.Phase})");
                ParsekLog.ScreenMessage("Cannot rewind during an active re-fly merge", 3f);
                return false;
            }

            // Before the live Re-Fly session ends and before the rewind is armed: refused here,
            // nothing has changed.
            if (RefuseWhileSaveFileInUse("Rewind"))
            {
                refusalAnnounced = true;
                return false;
            }

            ModProgressHooks.RaiseLedgerLeaving("rewind");

            // A plain rewind taken while a Re-Fly session is live ends that session here, before
            // the rewind is armed and before the load (operator ruling 2026-09-24; the reasons
            // it cannot wait for the rewind's OnLoad are on the callee).
            // It cannot wait for the write either: the save's preprocessing reads the committed
            // recordings, the ghost chains and the spawn lineage as they are with the session gone.
            bool reFlyEnded = MergeDialog.TryDiscardLiveReFlySessionForRewind(
                ParsekFlight.Instance?.ActiveTreeForSerialization, "Rewind",
                out string droppedLiveTreeId, out bool droppedTreeRestored);

            BeginRewindForOwner(owner);

            // Shared load: pre-process (strip + lead-time windback) keyed by the owner, and
            // log the owner tree's supersede rows the rewind keeps.
            bool loaded = ExecuteRewindSaveLoad(
                owner.RewindSaveFileName,
                preProcessOwner: owner,
                supersedeAuditOwner: owner,
                messageLabel: "Rewind",
                reFlyEnded: reFlyEnded,
                refusalAnnounced: out refusalAnnounced);
            if (!loaded)
                UndoLiveTreeDropAfterFailedRewind(droppedLiveTreeId, droppedTreeRestored, "Rewind");
            return loaded;
        }

        /// <summary>
        /// True while a re-fly merge journal exists and has not reached its Complete phase:
        /// both rewind entry points refuse then, so the journal finishes on the next OnLoad
        /// instead of straddling the rewind's LoadGame.
        /// </summary>
        internal static bool IsMergeJournalUnfinished(MergeJournal journal)
        {
            return journal != null && journal.Phase != MergeJournal.Phases.Complete;
        }

        /// <summary>
        /// A rewind whose load failed stays in the flight scene. When ending the live Re-Fly
        /// session armed the scene exit to drop the live tree, disarm it, and when the tree was
        /// also put back in the committed store take it out again, so the flight keeps one live
        /// tree (minus the discarded attempt) instead of a tree that is live and committed at
        /// once. The session itself stays ended.
        /// </summary>
        internal static void UndoLiveTreeDropAfterFailedRewind(
            string treeId, bool restoredToCommitted, string label)
        {
            if (string.IsNullOrEmpty(treeId))
                return;
            PendingTreeSlot.TryConsumeNextTreeSceneExitCommitSuppression(GameScenes.FLIGHT, out _);
            bool removed = restoredToCommitted
                && RecordingStore.RemoveCommittedTreeById(treeId, $"{label} load failed");
            ParsekLog.Warn("Rewind",
                $"{label} load failed after ending the live Re-Fly session: tree={treeId} " +
                $"returned to the flight scene (removedFromCommitted={removed}); the session stays ended");
        }

        // internal (not private) so RewindLoggingTests can drive the real
        // baseline-argument selection instead of re-issuing BeginRewind inline.
        internal static void BeginRewindForOwner(Recording owner)
        {
            var reserved = new BudgetSummary
            {
                reservedFunds = owner.RewindReservedFunds,
                reservedScience = owner.RewindReservedScience,
                reservedReputation = owner.RewindReservedRep
            };

            // Baseline resources from the owner's pre-launch snapshot.
            // The rewind save was captured at the same moment as PreLaunch values.
            RewindContext.BeginRewind(owner.StartUT, reserved,
                owner.PreLaunchFunds, owner.PreLaunchScience, owner.PreLaunchReputation);
            SceneEntryVesselScope.SetRewindReplayTargetScope(owner);

            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    $"Rewind-to-Launch initiated to UT {owner.StartUT} " +
                    $"(save: {owner.RewindSaveFileName}). Plain launch rewind via parsek_rw_* quicksave; " +
                    $"this is NOT a Re-Fly (no RewindPoint / ReFlySessionMarker / MergeJournal)");
        }

        /// <summary>
        /// Shared load mechanics for both rewind entry points (<see cref="InitiateRewind"/>
        /// and <see cref="InitiateRewindToCareerStart"/>). Copies the Parsek/Saves snapshot to
        /// the root saves dir (KSP's LoadGame cannot read subdirectory paths), optionally
        /// pre-processes it, loads it via <see cref="GamePersistence.LoadGame"/>, deletes the
        /// temp copy, captures the adjusted UT, optionally drops supersede relations rewound
        /// out of existence, swaps in the loaded game, and loads the Space Center. On any
        /// failure resets the rewind flags and removes the temp copy. Returns true when the
        /// scene load was initiated.
        ///
        /// <para>Callers own the precondition gates (merge-journal refusal, supersede-count
        /// refusal) and the rewind-context setup (<see cref="BeginRewindForOwner"/> vs the
        /// UT-0 reset) BEFORE calling this; this helper is purely the mechanical save-copy /
        /// load / scene-swap wrapper that the two entry points used to duplicate.</para>
        /// </summary>
        /// <param name="saveFileName">Parsek/Saves snapshot base name (no .sfs extension).</param>
        /// <param name="preProcessOwner">When non-null, runs <see cref="PreProcessRewindSave"/>
        /// with that owner's strip set plus the rewind-to-launch lead-time windback. Null skips
        /// pre-processing (the pristine career-start snapshot, which must not be wound back
        /// below UT 0).</param>
        /// <param name="supersedeAuditOwner">When non-null, logs the supersede rows of that
        /// owner's tree the rewind reaches once the adjusted UT is known; every row is kept.
        /// Null skips the audit (the career-start path refuses up front when any supersede
        /// relation exists).</param>
        /// <param name="messageLabel">Message-text prefix for the adjusted-UT / failure logs
        /// ("Rewind" vs "Warp-to-game-start"); the subsystem tag stays "Rewind" either way.</param>
        /// <param name="reFlyEnded">True when this click already ended a live Re-Fly session, which a
        /// stop on a held save file then says.</param>
        /// <param name="refusalAnnounced">True only when the rewind stopped with its own screen
        /// message: a damaged compressed save (<see cref="RewindSaveDamagedMessage"/>), or a save
        /// file another program holds (<see cref="SaveFileInUseMessage"/>).</param>
        private static bool ExecuteRewindSaveLoad(
            string saveFileName,
            Recording preProcessOwner,
            Recording supersedeAuditOwner,
            string messageLabel,
            bool reFlyEnded,
            out bool refusalAnnounced)
        {
            refusalAnnounced = false;
            string tempCopyName = null;
            double rewindSaveOwnUT = double.NaN;
            bool sceneLoadRequested = false;
            bool saveParsed = false;
            Dictionary<uint, ConfigNode> holdCopiesBefore = ClaimedVesselHoldGhost.RewindSaveVessels;
            var replayScopeBefore = new PlaybackScopeTracker.ScopeCopy();
            // The OnLoad this load leads to does NOT read the rewind save's scenario node:
            // SpaceCenterMain.Start reloads persistent.sfs from disk, so the RP list it
            // restores is whatever the last persistent write held. Carry the in-memory
            // list across instead (see ReinstallRewindCarriedRewindPointsAfterLoad).
            RewindCarry.CaptureRewindPointsForRewind(ParsekScenario.Instance, messageLabel);
            try
            {
                string savesDir = ResolveRewindSavesDir();

                // The stored save is <name>.sfs.gz (compressed) or <name>.sfs; a missing one
                // falls back to the plain path, whose copy then throws as it always did.
                string sourcePath = RecordingPaths.ResolveRewindSavePath(saveFileName)
                    ?? Path.Combine(savesDir, RecordingPaths.BuildRewindSaveRelativePath(saveFileName));
                tempCopyName = saveFileName;
                string tempPath = BuildRewindTempSavePath(savesDir, tempCopyName);

                // Expand (or copy) from Parsek/Saves/ to the root saves dir so LoadGame can find
                // it. A damaged compressed save throws RewindFileDamagedException before the
                // temp is written.
                RewindFileStats expanded = RewindFileContainer.ExpandTo(sourcePath, tempPath);
                if (expanded.Compressed && !RecordingStore.SuppressLogging)
                    ParsekLog.Info("Rewind",
                        $"Rewind save expanded: name={saveFileName} stored={expanded.StoredBytes.ToString(CultureInfo.InvariantCulture)} " +
                        $"raw={expanded.RawBytes.ToString(CultureInfo.InvariantCulture)} crc=ok");

                if (preProcessOwner != null)
                {
                    // Pre-process the save file before KSP parses it:
                    // 1. Remove recorded vessel + any EVA child vessels (other vessels stay intact)
                    // 2. Wind back UT by the rewind-to-launch lead time so the player can
                    //    regain control on the pad before launch.
                    // The owner strip removes the owner's own vessel by name AND launch guid,
                    // so an earlier launch of the same craft still standing in the quicksave
                    // (same name, different guid) is kept as committed history.
                    var ownerStrip = RewindSpawnScope.BuildRewindOwnerStrip(preProcessOwner);
                    // Collect spawned vessel PIDs for PID-based stripping (belt-and-suspenders
                    // alongside name matching, catches renamed vessels or debris)
                    // The PID set is scoped to vessels a replaying recording will re-produce:
                    // committed history the rewind keeps (an earlier tree's spawned vessel)
                    // stays in the save and therefore in the quicksave whitelist.
                    RewindContext.SetHistoricalSpawnKeepRecordingIds(null);
                    RewindContext.SetRewindMaterializeRecordingIds(null);
                    RewindContext.SetRewindSaveInventory(null);
                    rewindSaveOwnUT = PreProcessRewindSave(
                        tempPath, ownerStrip, RewindSpawnScope.ResolveRewindStripSpawnedPids,
                        RecordingStore.RewindToLaunchLeadTimeSeconds, RewindSpawnScope.ResolveRewindClaimedVesselPids);
                }

                // Parsek's time travel keeps the current difficulty settings (owner ruling Q1):
                // captured before the load, installed before the game is written or started.
                ConfigNode liveParameters = DifficultySettingsCarry.CaptureLive(messageLabel);
                // A rewind keeps every alarm (owner ruling 2026-12-29).
                AlarmCapture liveAlarms = AlarmCarry.CaptureLive(messageLabel, GhostMapPresence.IsGhostOrDroneVessel,
                    GhostMapPresence.FindRecordingIdByVesselPid, EffectiveState.ComputeERS);
                // The pre-rewind world's ground-science clusters and crew, for the restored
                // world this load lands in (todo REWIND-RESTORED-WORLD-PHASE-3).
                PreRewindWorldCapture.CaptureLive(messageLabel, ReadPreRewindSpawnLineage,
                    GhostMapPresence.IsGhostOrDroneVessel, ReadPreRewindParsekSpawnPids());
                saveParsed = true;
                Game game = GamePersistence.LoadGame(tempCopyName, HighLogic.SaveFolder, true, false);

                // Delete the temp copy (file already parsed into Game object)
                TryDeleteFileQuietly(tempPath);

                if (game == null)
                {
                    PreRewindWorldCapture.Drop("rewind load failed");
                    ResetRewindFlags();
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Error("Rewind",
                            $"{messageLabel} failed: LoadGame returned null for save '{saveFileName}'. " +
                            $"Flags reset: IsRewinding={RewindContext.IsRewinding}, RewindUT={RewindContext.RewindUT}, RewindAdjustedUT={RewindContext.RewindAdjustedUT}");
                    return false;
                }

                // Capture the adjusted UT from the (possibly preprocessed) save.
                RewindContext.SetAdjustedUT(game.flightState.universalTime);

                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Info("Rewind",
                        $"{messageLabel}: adjustedUT={RewindContext.RewindAdjustedUT:F1}, " +
                        $"rewindUT={RewindContext.RewindUT:F1}, flags=[IsRewinding={RewindContext.IsRewinding}]");

                // A rewind moves the clock and keeps every supersede row of the rewound tree
                // (owner ruling 2026-10-24): log what it keeps. Runs AFTER SetAdjustedUT so the
                // scope reads the post-load UT.
                if (supersedeAuditOwner != null)
                    RewindCarry.LogSupersedesKeptAcrossRewind(supersedeAuditOwner, RewindContext.RewindAdjustedUT);

                // Same stale-persistent reason as the RP capture above, for the supersede,
                // rewind-retirement and tombstone lists and the merge journal.
                RewindCarry.CaptureRewindStagedListsForRewind(ParsekScenario.Instance, messageLabel);

                // Same reason, for the rewind save's own route copy: OnLoad will read persistent's
                // ROUTES, of unknown age, so the go-back loop-position restore in
                // HandleRewindOnLoad reads this save's from the parsed game's scenario protos,
                // which still hold the file's nodes. That copy is as of the save's own UT, before
                // the lead-time windback the parsed clock already carries, and the go-back route
                // reconcile keys its cutoff to it.
                Logistics.RouteLoadReconcile.CaptureRewindSaveRoutes(game.scenarios,
                    Logistics.RouteLoadReconcile.ResolveRewindSaveOwnUT(
                        rewindSaveOwnUT, game.flightState.universalTime),
                    messageLabel);

                // The ledger held-through UT the rewind save carries (a save written inside an
                // earlier Rewind-to-Launch lead window): its world is as of that UT, so the new
                // floor HandleRewindOnLoad sets rises to it (LedgerHeldWindow.ResolveAtRewind).
                RewindContext.SetRewindSaveLedgerHeldThroughUT(
                    LedgerHeldWindow.ReadSavedFromScenarios(game.scenarios));

                // Same reason: the splice below puts the session's ledger in the node OnLoad
                // reads, and only the rewind save's own names the timeline it was written on.
                RewindContext.SetRewindSaveLedger(ParsekScenario.SavedLedgerNode(
                    RevertInterceptor.FindParsekScenarioProtoNode(game)));

                // The replay-scope latch the rewind save carries: a recording that replayed when
                // that save was written replays again from its UT, even after a load since
                // reset memory's latch (archived todo REPLAY-SCOPE-LOST-ON-SAVE-LOAD). Memory's is kept.
                // PreProcessRewindSave already merged it before its strip; this covers the
                // un-preprocessed path and is a no-op otherwise.
                PlaybackScopeTracker.UnionFromScenarios(game.scenarios, messageLabel);

                DifficultySettingsCarry.ApplyTo(game, liveParameters, messageLabel);
                LaunchCounterCarry.KeepHigher(game, HighLogic.CurrentGame, messageLabel);
                RewindMissingScenarios.AddTo(game, messageLabel);
                AlarmCarry.ApplyTo(game, liveAlarms, messageLabel,
                    RewindContext.IsRewinding ? RewindContext.RewindSaveInventory?.Vessels : null);

                // The Space Center start reloads persistent.sfs, not CurrentGame: put the rewind
                // game there so the rewind lands in the rewind save's own world.
                WriteRewindGameAsPersistent(game, messageLabel, out bool saveFileInUse);
                if (saveFileInUse)
                {
                    // Taken between the check at the click and this write. The rewind is neither
                    // on disk nor the current game yet, so it stops here (owner ruling
                    // 2026-12-22) instead of landing in the newest world with the clock wound back.
                    PreRewindWorldCapture.Drop("save file in use");
                    ResetRewindFlags();
                    AnnounceSaveFileInUse(messageLabel, reFlyEnded);
                    refusalAnnounced = true;
                    return false;
                }

                HighLogic.CurrentGame = game;
                HighLogic.LoadScene(GameScenes.SPACECENTER);
                sceneLoadRequested = true;

                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Info("Rewind",
                        $"{messageLabel}: loading save '{saveFileName}' into SpaceCenter");
                return true;
            }
            catch (RewindFileDamagedException damaged)
            {
                // Only a compressed save raises this, before any temp file is written. One
                // message per click: this method runs once per click and nothing retries it.
                // No load follows: a capture held now would reach the next restored-world load.
                PreRewindWorldCapture.Drop("rewind save damaged");
                ResetRewindFlags();

                DeleteTemporaryRewindSaveCopy(tempCopyName);

                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Error("Rewind",
                        $"Rewind save damaged: name={saveFileName} reason={damaged.Reason}. {messageLabel} not started; " +
                        $"the file is kept. Flags reset: IsRewinding={RewindContext.IsRewinding}");
                ParsekLog.ScreenMessage(RewindSaveDamagedMessage, 5f);
                refusalAnnounced = true;
                return false;
            }
            catch (Exception ex)
            {
                // The capture taken before LoadGame belongs to a load that will not happen; left
                // held, a later Discard Re-fly would add its vessels to it and keep these stale
                // clusters and crew (PreRewindWorldCapture.InstallVessels keeps an unconsumed one).
                PreRewindWorldCapture.Drop("rewind load threw");
                ResetRewindFlags();

                DeleteTemporaryRewindSaveCopy(tempCopyName);

                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Error("Rewind",
                        $"{messageLabel} failed: {ex.Message}. " +
                        $"Flags reset: IsRewinding={RewindContext.IsRewinding}, RewindUT={RewindContext.RewindUT}, RewindAdjustedUT={RewindContext.RewindAdjustedUT}");
                return false;
            }
            finally
            {
                if (!sceneLoadRequested)
                    UndoAbandonedRewind(replayScopeBefore, holdCopiesBefore, saveParsed, messageLabel);
            }
        }

        /// <summary>
        /// Every exit of <see cref="ExecuteRewindSaveLoad"/> that leaves the player in the scene
        /// they clicked in: the replay scope and an earlier rewind's held vessel copies go back
        /// to what they were, and KSP's vessel id tables are rebuilt when the save was parsed.
        /// <c>GamePersistence.LoadGame</c> empties those tables and fills them with the parsed
        /// save's vessels, which have no live vessel behind them.
        /// </summary>
        private static void UndoAbandonedRewind(
            PlaybackScopeTracker.ScopeCopy replayScopeBefore,
            Dictionary<uint, ConfigNode> holdCopiesBefore, bool saveParsed, string messageLabel)
        {
            PlaybackScopeTracker.RestoreAfterAbandonedRewind(replayScopeBefore);
            ClaimedVesselHoldGhost.RestoreRewindSaveVessels(holdCopiesBefore);
            if (saveParsed)
                VesselIdTables.Rebuild("rewind-stopped " + messageLabel);
        }

        /// <summary>
        /// Resets the game to its career-start snapshot (UT 0): reloads the pristine
        /// snapshot captured at career creation, restoring initial resources/facilities/clock
        /// while KEEPING the in-memory recordings as future ghosts (the OnLoad rewind branch
        /// skips the .sfs recording reload). Used by "Warp to time" for targets at/before the
        /// first launch so Year 1 / Day 1 is a true reset rather than landing at the earliest
        /// launch. Mirrors <see cref="InitiateRewind"/> minus the strip / lead-time windback
        /// (the snapshot is pristine) and minus owner-specific budget / replay scope.
        ///
        /// <para>Refuses when re-fly supersede relations exist: a UT-0 reset would otherwise
        /// leave superseded originals hidden. The caller selects the earliest-launch rewind
        /// path instead in that case (the owner-keyed rewind is the tested route).</para>
        /// </summary>
        internal static bool InitiateRewindToCareerStart(string saveFileName)
        {
            if (string.IsNullOrEmpty(saveFileName))
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Error("Rewind", "InitiateRewindToCareerStart: null/empty save name");
                return false;
            }

            var scenario = ParsekScenario.Instance;
            if (IsMergeJournalUnfinished(scenario?.ActiveMergeJournal))
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Error("Rewind",
                        $"Cannot warp to game start during an active re-fly merge " +
                        $"(journalPhase={scenario.ActiveMergeJournal.Phase})");
                ParsekLog.ScreenMessage("Cannot warp to game start during an active re-fly merge", 3f);
                return false;
            }

            // The career start lies before every reinstall (owner ruling 7).
            if (IsBeforeLatestReinstall(0.0, "warp-to-game-start"))
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Warn("Rewind",
                        "InitiateRewindToCareerStart refused: the career start lies before the latest reinstall");
                return false;
            }

            int supersedeCount = scenario?.RecordingSupersedes?.Count ?? 0;
            if (supersedeCount > 0)
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Warn("Rewind",
                        $"InitiateRewindToCareerStart refused: {supersedeCount} supersede relation(s) present " +
                        "(UT-0 reset would hide superseded originals); caller should use earliest-launch rewind");
                return false;
            }

            // Same save file check and live Re-Fly session end as InitiateRewind.
            if (RefuseWhileSaveFileInUse("Warp-to-game-start"))
                return false;

            ModProgressHooks.RaiseLedgerLeaving("rewind");

            bool reFlyEnded = MergeDialog.TryDiscardLiveReFlySessionForRewind(
                ParsekFlight.Instance?.ActiveTreeForSerialization, "Warp-to-game-start",
                out string droppedLiveTreeId, out bool droppedTreeRestored);

            // UT-0 reset: no owner, no reserved budget, no baseline. ApplyRewindResourceAdjustment
            // recalcs the ledger at the adjusted UT (~0), which restores pristine career resources.
            RewindContext.BeginRewind(0.0, default(BudgetSummary), 0, 0, 0f);
            RewindContext.SetQuicksaveVesselPids(null);   // no PreProcessRewindSave -> no whitelist
            SceneEntryVesselScope.ClearRewindReplayTargetScope();               // no specific owner to replay-scope
            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    $"Warp-to-game-start initiated to UT 0 (snapshot: {saveFileName}). Keeps in-memory " +
                    "recordings as future ghosts; NOT a Re-Fly.");

            // Pristine snapshot: no PreProcessRewindSave (no future vessels to strip, and it
            // must NOT be wound back below UT 0) and no supersede audit (refused above when any
            // supersede relation exists).
            bool loaded = ExecuteRewindSaveLoad(
                saveFileName,
                preProcessOwner: null,
                supersedeAuditOwner: null,
                messageLabel: "Warp-to-game-start",
                reFlyEnded: reFlyEnded,
                refusalAnnounced: out _);
            if (!loaded)
                UndoLiveTreeDropAfterFailedRewind(droppedLiveTreeId, droppedTreeRestored, "Warp-to-game-start");
            return loaded;
        }

        private static void DeleteTemporaryRewindSaveCopy(string tempCopyName)
        {
            // Clean up temp copy on failure
            if (tempCopyName == null)
                return;

            try
            {
                DeleteFileIfPresent(BuildRewindTempSavePath(ResolveRewindSavesDir(), tempCopyName));
            }
            catch { }
        }

        /// <summary>
        /// The on-screen message of a Rewind-to-Launch click whose compressed save is damaged
        /// (design-recorder-format-step.md 8.5, ruling R9).
        /// </summary>
        internal const string RewindSaveDamagedMessage = "Cannot rewind: the saved game for this launch is damaged";

        /// <summary>
        /// The on-screen message of a rewind that stopped because another program holds the save
        /// file (owner ruling 2026-12-22: "Retry briefly, then stop").
        /// </summary>
        internal const string SaveFileInUseMessage =
            "Cannot rewind: the save file is in use by another program. Try again in a moment.";

        /// <summary>
        /// <see cref="SaveFileInUseMessage"/> for a rewind that had already ended the Re-Fly under
        /// way when the save file turned out to be held.
        /// </summary>
        internal const string SaveFileInUseReFlyEndedMessage =
            "Cannot rewind: the save file is in use by another program. The Re-Fly has ended.";

        private static void AnnounceSaveFileInUse(string messageLabel, bool reFlyEnded)
        {
            ParsekLog.Error("Rewind",
                $"{messageLabel} refused: persistent.sfs is held by another program; the game stays as it is" +
                $" reFlyEnded={reFlyEnded}");
            ParsekLog.ScreenMessage(reFlyEnded ? SaveFileInUseReFlyEndedMessage : SaveFileInUseMessage, 5f);
        }

        /// <summary>
        /// The check at the top of both rewind entry points: the rewind has to overwrite
        /// persistent.sfs for the Space Center to load its world, so a file still held after a
        /// short wait refuses the click, with one message, before anything is changed.
        /// </summary>
        private static bool RefuseWhileSaveFileInUse(string messageLabel)
        {
            if (FileIOUtils.WaitUntilWritable(ResolvePersistentSavePath(), "Rewind"))
                return false;
            AnnounceSaveFileInUse(messageLabel, reFlyEnded: false);
            return true;
        }

        /// <summary>
        /// The save folder LoadGame reads: the test save root when one is set
        /// (<see cref="RecordingPaths.SaveRootOverrideForTesting"/>, null in the game), else
        /// the install's <c>saves/&lt;folder&gt;</c>.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string ResolveRewindSavesDir()
        {
            string overrideRoot = RecordingPaths.SaveRootOverrideForTesting;
            if (!string.IsNullOrEmpty(overrideRoot))
                return overrideRoot;
            return BuildRewindSavesDir(KSPUtil.ApplicationRootPath, HighLogic.SaveFolder);
        }

        /// <summary>
        /// The save folder's directory under the install's <c>saves</c> root; a null root or
        /// folder reads as empty. LoadGame reads only this directory, never a subdirectory.
        /// </summary>
        internal static string BuildRewindSavesDir(string applicationRootPath, string saveFolder)
        {
            return Path.Combine(applicationRootPath ?? "", "saves", saveFolder ?? "");
        }

        /// <summary>The temporary root-level copy of a rewind save that LoadGame reads.</summary>
        internal static string BuildRewindTempSavePath(string savesDir, string tempCopyName)
        {
            return Path.Combine(savesDir, tempCopyName + ".sfs");
        }

        /// <summary>Deletes the file when it exists; a missing file is not an error.</summary>
        internal static void DeleteFileIfPresent(string path)
        {
            if (File.Exists(path))
                File.Delete(path);
        }

        internal static void TryDeleteFileQuietly(string path)
        {
            try { File.Delete(path); }
            catch { }
        }

        /// <summary>
        /// Modifies the temp rewind save file before KSP parses it:
        /// removes the recorded vessel and winds back UT so the player
        /// has time to reach the launch pad before the ghost appears.
        /// </summary>
        internal static void PreProcessRewindSave(string sfsPath, string vesselName, double leadTime)
        {
            PreProcessRewindSave(sfsPath, new HashSet<string> { vesselName }, leadTime);
        }

        internal static void PreProcessRewindSave(string sfsPath, HashSet<string> vesselNames, double leadTime)
        {
            PreProcessRewindSave(sfsPath, vesselNames, (HashSet<uint>)null, leadTime);
        }

        /// <summary>
        /// Extended overload that strips vessels by both name AND persistent ID.
        /// PID matching catches renamed vessels or debris that name matching misses.
        /// The .sfs ConfigNode reliably has "persistentId" as a text field.
        /// </summary>
        internal static void PreProcessRewindSave(
            string sfsPath, HashSet<string> vesselNames, HashSet<uint> vesselPids, double leadTime)
        {
            PreProcessRewindSave(sfsPath, vesselNames, _ => vesselPids, leadTime);
        }

        /// <summary>
        /// Resolver overload: the PID strip set is resolved from the ADJUSTED (wound-back) UT,
        /// which is only known once the save's own UT is parsed. The plain rewind passes
        /// <see cref="RewindSpawnScope.ResolveRewindStripSpawnedPids"/> so a spawned vessel of committed history
        /// that no replaying recording will re-produce stays in the save (and so in the
        /// quicksave whitelist). The resolver receives NaN when the save's UT is missing or
        /// unparseable.
        /// </summary>
        internal static void PreProcessRewindSave(
            string sfsPath, HashSet<string> vesselNames,
            Func<double, HashSet<uint>> resolveVesselPids, double leadTime)
        {
            PreProcessRewindSave(
                sfsPath, RewindSpawnScope.RewindOwnerStrip.FromNames(vesselNames), resolveVesselPids, leadTime);
        }

        /// <summary>
        /// Owner-strip overload: the name half of the strip is identity-aware
        /// (<see cref="RewindSpawnScope.ClassifyRewindOwnerStripVessel"/>), so a vessel carrying the owner's name
        /// but a conclusively different launch guid (an earlier launch of the same craft) stays
        /// in the save and in the quicksave whitelist.
        /// Returns the save's own UT as written, before the lead-time windback (the moment every
        /// scenario node in the file describes), or NaN when the save has no parseable UT.
        /// </summary>
        internal static double PreProcessRewindSave(
            string sfsPath, RewindSpawnScope.RewindOwnerStrip ownerStrip,
            Func<double, HashSet<uint>> resolveVesselPids, double leadTime,
            Func<double, HashSet<uint>> resolveClaimedVesselPids = null)
        {
            if (ownerStrip == null)
                ownerStrip = new RewindSpawnScope.RewindOwnerStrip();
            ConfigNode root = ConfigNode.Load(sfsPath);
            if (root == null)
                return double.NaN;

            ConfigNode gameNode = root.HasNode("GAME") ? root.GetNode("GAME") : root;

            // The rewind save's replay-scope latch joins memory's BEFORE the strip resolvers run:
            // they decide which recordings replay after the rewind (WillReplayAfterRewind), and a
            // recording replaying when this save was written replays again from its UT (todo
            // REPLAY-SCOPE-LOST-ON-SAVE-LOAD).
            PlaybackScopeTracker.UnionFromGameNode(gameNode, "rewind save pre-process");

            ConfigNode flightState = gameNode.GetNode("FLIGHTSTATE");
            if (flightState == null)
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Warn("Rewind",
                        $"PreProcessRewindSave: no FLIGHTSTATE node in save '{sfsPath}'");
                FileIOUtils.SaveConfigNodeInPlace(root, sfsPath, "Rewind");
                return double.NaN;
            }

            double saveOwnUT;
            double adjustedUT = WindBackFlightStateUT(flightState, leadTime, out saveOwnUT);
            ConfigNode landedParsekNode = SavedAtUTStamp.FindParsekScenarioNode(gameNode);
            SavedAtUTStamp.Restamp(landedParsekNode, adjustedUT, "rewind-wind-back");

            // What the save holds before anything is stripped from it: the strip resolver keeps
            // committed history only where the save really holds it, and brings back the rest.
            RewindSpawnScope.RewindSaveInventory inventory =
                RewindSpawnScope.RewindSaveInventory.Read(gameNode, flightState);
            inventory.ClockUT = saveOwnUT;
            // The holds, this save's own and the session's, that the load after this brings over
            // (ParsekScenario.LoadRewindVesselHolds): such a ship comes back through its hold alone.
            inventory.NoteHeldShips(
                RewindVesselHold.ShipsComingOver(adjustedUT, inventory.Vessels, landedParsekNode), adjustedUT);
            RewindContext.SetRewindSaveInventory(inventory);

            // Remove vessels matching name OR persistentId
            HashSet<uint> vesselPids = resolveVesselPids != null
                ? resolveVesselPids(adjustedUT)
                : null;
            List<ConfigNode> strippedVessels = StripRewindSaveVessels(flightState, ownerStrip, vesselPids);
            FrozenCrewReader.ReleaseInSave(
                gameNode, strippedVessels, flightState.GetNodes("VESSEL"), "rewind save strip");

            // Capture PIDs of surviving vessels in the quicksave.
            // Used by StripFuturePrelaunchVessels to whitelist known-good PRELAUNCH
            // vessels and strip only unknown ones that appeared after the rewind point.
            var survivingPids = CollectSurvivingVesselPids(flightState);
            RewindContext.SetQuicksaveVesselPids(survivingPids.Count > 0 ? survivingPids : null);
            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    $"Captured {survivingPids.Count} surviving vessel PID(s) from quicksave");

            // Keep the rewind save's own (pre-claim) copy of each vessel a committed future
            // claims for the ghost that stands in for it until the claim: the landing scene
            // reloads persistent.sfs, which holds the latest (post-claim) form whenever the
            // rewind game's own write there was refused or failed.
            if (resolveClaimedVesselPids != null)
            {
                HashSet<uint> claimedPids = resolveClaimedVesselPids(adjustedUT);
                int heldCopies = ClaimedVesselHoldGhost.CaptureRewindSaveVessels(flightState, claimedPids);
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Info("Rewind",
                        $"Captured {heldCopies} rewind-save copy(ies) of {claimedPids?.Count ?? 0} " +
                        "vessel(s) a committed future claims");
            }

            FileIOUtils.SaveConfigNodeInPlace(root, sfsPath, "Rewind");
            return saveOwnUT;
        }

        /// <summary>
        /// Winds the FLIGHTSTATE clock back by <paramref name="leadTime"/>, never below 0, and
        /// writes it round-trip invariant. Returns the wound-back UT and gives the save's own
        /// UT in <paramref name="saveOwnUT"/>; both are NaN (and the node is untouched) when
        /// the UT value is missing or unparseable.
        /// </summary>
        internal static double WindBackFlightStateUT(ConfigNode flightState, double leadTime, out double saveOwnUT)
        {
            string utStr = flightState.GetValue("UT");
            double ut;
            double adjustedUT = double.NaN;
            saveOwnUT = double.NaN;
            if (!string.IsNullOrEmpty(utStr) &&
                double.TryParse(utStr, NumberStyles.Any, CultureInfo.InvariantCulture, out ut))
            {
                saveOwnUT = ut;
                double newUT = Math.Max(0, ut - leadTime);
                // A launch save written after a reinstall never winds back to before it (owner
                // ruling 7); an older save (a Mission Rewatch's) keeps the plain wind-back.
                double clamped = UninstallGapTakeover.ClampWindBackToReinstall(
                    newUT, ut, Ledger.LatestReinstallUT);
                if (clamped != newUT && !RecordingStore.SuppressLogging)
                    ParsekLog.Info("Rewind",
                        $"UT wind-back held at the latest reinstall: {newUT.ToString("R", CultureInfo.InvariantCulture)} -> " +
                        $"{clamped.ToString("R", CultureInfo.InvariantCulture)}");
                newUT = clamped;
                adjustedUT = newUT;
                flightState.SetValue("UT", newUT.ToString("R", CultureInfo.InvariantCulture));
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Info("Rewind",
                        $"UT adjusted: {ut:F1} → {newUT:F1} (lead time {leadTime}s)");
            }
            else if (!RecordingStore.SuppressLogging)
            {
                ParsekLog.Warn("Rewind",
                    $"PreProcessRewindSave: missing or invalid UT value '{utStr ?? "(null)"}' in FLIGHTSTATE");
            }
            return adjustedUT;
        }

        /// <summary>
        /// Removes from FLIGHTSTATE every vessel the owner strip claims (by name or owner
        /// guid) and every vessel whose persistentId is in <paramref name="vesselPids"/>, keeps
        /// an earlier launch of the owner's craft, and logs one summary of the counts. Returns the
        /// removed nodes.
        /// </summary>
        internal static List<ConfigNode> StripRewindSaveVessels(
            ConfigNode flightState, RewindSpawnScope.RewindOwnerStrip ownerStrip, HashSet<uint> vesselPids)
        {
            bool hasPids = vesselPids != null && vesselPids.Count > 0;
            int removedByName = 0;
            int removedByGuid = 0;
            int removedByPid = 0;
            int keptOtherLaunch = 0;
            var removed = new List<ConfigNode>();
            var vesselNodes = flightState.GetNodes("VESSEL");
            var vesselGuids = ReadVesselNodeGuids(vesselNodes);
            bool ownerAnchored = RewindSpawnScope.RewindOwnerStripIsAnchored(ownerStrip, vesselGuids);
            for (int i = vesselNodes.Length - 1; i >= 0; i--)
            {
                string name = Recording.ResolveLocalizedName(vesselNodes[i].GetValue("name"));
                RewindSpawnScope.RewindOwnerStripDecision ownerDecision = RewindSpawnScope.ClassifyRewindOwnerStripVessel(
                    name, vesselGuids[i], ownerStrip, ownerAnchored);
                if (ownerDecision == RewindSpawnScope.RewindOwnerStripDecision.StripName
                    || ownerDecision == RewindSpawnScope.RewindOwnerStripDecision.StripOwnerGuid)
                {
                    flightState.RemoveNode(vesselNodes[i]);
                    removed.Add(vesselNodes[i]);
                    if (ownerDecision == RewindSpawnScope.RewindOwnerStripDecision.StripName)
                        removedByName++;
                    else
                        removedByGuid++;
                    continue;
                }

                if (ownerDecision == RewindSpawnScope.RewindOwnerStripDecision.KeepOtherLaunch)
                {
                    keptOtherLaunch++;
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Info("Rewind",
                            $"Rewind owner strip: keeping vessel '{name}' (pid={vesselNodes[i].GetValue("persistentId") ?? "(none)"}, " +
                            $"guid={vesselGuids[i]}) in rewind save: owner's name but a different launch " +
                            $"(owner guid={ownerStrip.OwnerGuid})");
                }

                if (hasPids && IsVesselNodePidIn(vesselNodes[i], vesselPids))
                {
                    flightState.RemoveNode(vesselNodes[i]);
                    removed.Add(vesselNodes[i]);
                    removedByPid++;
                }
            }

            if (!RecordingStore.SuppressLogging)
            {
                string namesStr = string.Join(", ", ownerStrip.AllNames());
                ParsekLog.Info("Rewind",
                    $"Stripped {removedByName + removedByGuid + removedByPid} vessel(s) from save " +
                    $"({removedByName} by name [{namesStr}], {removedByGuid} by owner guid, " +
                    $"{removedByPid} by PID; kept {keptOtherLaunch} other launch(es) of the owner's craft)");
            }
            return removed;
        }

        /// <summary>Each VESSEL node's launch guid, by index (null where none is readable).</summary>
        internal static string[] ReadVesselNodeGuids(ConfigNode[] vesselNodes)
        {
            var vesselGuids = new string[vesselNodes.Length];
            for (int g = 0; g < vesselNodes.Length; g++)
                vesselGuids[g] = VesselLaunchIdentity.TryReadVesselGuid(vesselNodes[g]);
            return vesselGuids;
        }

        /// <summary>
        /// True when the VESSEL node's persistentId parses (invariant integer) to a member of
        /// <paramref name="pids"/>.
        /// </summary>
        internal static bool IsVesselNodePidIn(ConfigNode vesselNode, HashSet<uint> pids)
        {
            string pidStr = vesselNode.GetValue("persistentId");
            uint pid;
            return pidStr != null
                && uint.TryParse(pidStr, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out pid)
                && pids.Contains(pid);
        }

        /// <summary>
        /// The persistentIds of the VESSEL nodes left in FLIGHTSTATE, skipping any that do not
        /// parse: the quicksave whitelist for the post-load prelaunch strip.
        /// </summary>
        internal static HashSet<uint> CollectSurvivingVesselPids(ConfigNode flightState)
        {
            var survivingPids = new HashSet<uint>();
            var survivingNodes = flightState.GetNodes("VESSEL");
            for (int s = 0; s < survivingNodes.Length; s++)
            {
                uint spid;
                if (uint.TryParse(survivingNodes[s].GetValue("persistentId"), out spid))
                    survivingPids.Add(spid);
            }
            return survivingPids;
        }
    }
}
