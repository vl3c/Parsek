using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Mission Rewatch crash and quit recovery (docs/dev/design-mission-rewatch.md 6.4): at the
    /// main menu, before any save can load, every return point left by a rewatch that did not
    /// finish in this process is put back (or swept). All of that is synchronous in Awake; only
    /// the one screen message waits for a later frame (stock refuses posts until the main menu's
    /// load completes, <see cref="RewatchRecovery.RecoveryMessageMaxFrames"/>).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, false)]
    public class RewatchRecoveryAddon : MonoBehaviour
    {
        private const string Tag = RewatchDecisions.Tag;

        /// <summary>The one screen message of a recovery that put a save back (design 6.4).</summary>
        internal const string RecoveryMessage = "Your save was put back as it was before the rewatch";

        // The folders this pass put back, whose message is not shown yet; null when none.
        private string pendingMessageFolders;
        private int messageFramesTried;

        public void Awake()
        {
            try
            {
                // A return to the main menu (a pause-menu Main Menu, design 6.1) ends here, its
                // return point deleted first, so the pass below finds nothing of it.
                RewatchSession.OnMainMenuLoaded();
                var restoredFolders = new List<string>();
                RunRecovery(RewatchReturnPoint.ReturnPointsRoot(), ParsekProcess.ProcessSessionId.ToString("N"),
                    RewatchSession.IsActive, RewatchReturnPoint.SaveDirFor, restoredFolders);
                if (restoredFolders.Count > 0)
                {
                    pendingMessageFolders = string.Join(",", restoredFolders.ToArray());
                    messageFramesTried = 0;
                    ParsekLog.Verbose(Tag, "Recovery message queued folder=" + pendingMessageFolders
                        + ": posted from the main menu's first frame that takes it");
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "recovery threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        public void Update()
        {
            if (pendingMessageFolders == null)
                return;
            messageFramesTried++;
            if (TickRecoveryMessage(pendingMessageFolders, messageFramesTried) != RecoveryMessageStep.KeepWaiting)
                pendingMessageFolders = null;
        }

        public void OnDestroy()
        {
            if (pendingMessageFolders != null)
                ParsekLog.Warn(Tag, "Recovery message not shown folder=" + pendingMessageFolders + " frames="
                    + messageFramesTried + ": the main menu closed before stock took it");
        }

        /// <summary>
        /// One main-menu frame of the recovery's screen message: try the post, then log by
        /// <see cref="RewatchRecovery.DecideRecoveryMessage"/> (Info once posted, Warn on the
        /// give-up, nothing while it waits). Returns the step.
        /// </summary>
        internal static RecoveryMessageStep TickRecoveryMessage(string folders, int framesTried)
        {
            bool pending = !string.IsNullOrEmpty(folders);
            bool posted = pending && ParsekLog.TryScreenMessage(RecoveryMessage, 8f);
            RecoveryMessageStep step = RewatchRecovery.DecideRecoveryMessage(pending, posted, framesTried);
            if (step == RecoveryMessageStep.Posted)
                ParsekLog.Info(Tag, "Recovery message shown folder=" + folders + " posted=True frames=" + framesTried);
            else if (step == RecoveryMessageStep.GiveUp)
                ParsekLog.Warn(Tag, "Recovery message shown folder=" + folders + " posted=False frames=" + framesTried
                    + ": stock refused every post; given up");
            return step;
        }

        /// <summary>
        /// One pass over <paramref name="root"/>: for each return point directory, the pure
        /// <see cref="RewatchRecovery.Decide"/> and its action. Returns the number of folders
        /// put back; each such folder name is added to <paramref name="restoredFolders"/> (the
        /// caller posts the screen message on a later frame). Driven by the unit tests over temp
        /// folders.
        /// </summary>
        internal static int RunRecovery(string root, string thisProcessSessionId, bool sessionActiveInProcess,
            Func<string, string> saveDirFor, List<string> restoredFolders = null)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                ParsekLog.Verbose(Tag, "recovery: no return points");
                return 0;
            }
            string[] dirs = Directory.GetDirectories(root);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            int restored = 0;
            for (int i = 0; i < dirs.Length; i++)
            {
                string pointDir = dirs[i];
                string folder = Path.GetFileName(pointDir);
                try
                {
                    RewatchReturnPoint.RecoverMarkerFile(pointDir);
                }
                catch (Exception ex)
                {
                    // Its marker is there but not in place: "no marker" would delete the copy.
                    ParsekLog.Warn(Tag, "recovery: folder=" + folder + " marker not put back " + ex.GetType().Name + ": "
                        + ex.Message + "; kept, nothing is restored");
                    continue;
                }
                bool markerPresent = File.Exists(Path.Combine(pointDir, RewatchReturnPoint.MarkerFileName));
                RewatchMarker marker = markerPresent ? RewatchReturnPoint.ReadMarker(pointDir) : null;
                RewatchMarkerPhase phase = marker != null ? marker.Phase : RewatchMarkerPhase.Unknown;
                string saveDir = saveDirFor(marker != null && !string.IsNullOrEmpty(marker.SaveFolder)
                    ? marker.SaveFolder : folder);
                bool folderExists = Directory.Exists(saveDir);
                if (RewatchReturnPoint.IsSkipped(saveDir, marker))
                    phase = RewatchMarkerPhase.Skipped;
                bool stillTheVisits = false;
                // A marker this process wrote is left to the session whatever the folder holds
                // (RewatchRecovery.Decide), so only another process's marker is compared.
                if (marker != null && folderExists
                    && (phase == RewatchMarkerPhase.Ready || phase == RewatchMarkerPhase.Restoring)
                    && !string.Equals(marker.ProcessSessionId, thisProcessSessionId, StringComparison.Ordinal))
                {
                    // The full compare (no size and time prefilter): each file against the
                    // marker's entry digest (an older marker) or its copy, byte for byte (11.19).
                    try
                    {
                        List<RewatchFileEntry> current;
                        RewatchReturnPoint.ContentCheck check;
                        RewatchRestorePlan plan = RewatchReturnPoint.PlanFull(saveDir, pointDir, marker, out current, out check);
                        stillTheVisits = RewatchRecovery.IsFolderStillTheVisits(plan, current, marker.StartedUtcTicks,
                            marker.RecoveryRule);
                        ParsekLog.Verbose(Tag, "recovery: compared folder=" + folder + " differing=" + (plan.Restore.Count + plan.Delete.Count)
                            + " hashed=" + check.HashedFiles + " compared=" + check.ComparedFiles
                            + " unreadable=" + check.Unreadable + " recoveryRule=" + marker.RecoveryRule.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + " stillTheVisits=" + stillTheVisits
                            + " leftAlone=" + plan.LeftAlone.Count + " first=" + plan.FirstLeftAlone());
                        if (check.Unreadable > 0)
                            ParsekLog.Warn(Tag, "recovery: folder=" + folder + " files that could not be read=" + check.Unreadable
                                + " first=" + check.FirstUnreadable + "; judged by size and date");
                    }
                    catch (RewatchCopyDamagedException ex)
                    {
                        // A damaged copy cannot put the folder back: keep it. Final like every
                        // skip: the player may play on from here.
                        ParsekLog.Warn(Tag, "recovery: folder=" + folder + " compare failed " + ex.GetType().Name + ": " + ex.Message
                            + "; the copy is kept and nothing is restored");
                        RewatchReturnPoint.GiveUp(saveDir, pointDir, marker, "copy-damaged");
                        continue;
                    }
                    catch (Exception ex)
                    {
                        // Nothing is known about the folder: it could not even be listed. No
                        // reason to give an unfinished visit up.
                        ParsekLog.Warn(Tag, "recovery: folder=" + folder + " could not be compared " + ex.GetType().Name + ": "
                            + ex.Message + "; nothing is restored, the next start tries again");
                        continue;
                    }
                }
                RewatchRecoveryAction action = RewatchRecovery.Decide(markerPresent && marker != null, phase,
                    marker != null ? marker.ProcessSessionId : null, thisProcessSessionId, sessionActiveInProcess,
                    folderExists, stillTheVisits);
                if (markerPresent && marker == null)
                    action = RewatchRecoveryAction.KeepUnreadable;
                switch (action)
                {
                    case RewatchRecoveryAction.Sweep:
                        RewatchReturnPoint.Discard(pointDir, "recovery-sweep");
                        break;
                    case RewatchRecoveryAction.SweepCopying:
                        ParsekLog.Info(Tag, "recovery: a rewatch stopped while copying folder=" + folder
                            + "; the save holds at most the entry save, swept");
                        RewatchReturnPoint.Discard(pointDir, "recovery-sweep-copying");
                        break;
                    case RewatchRecoveryAction.SweepNoFolder:
                        ParsekLog.Warn(Tag, "recovery: the save folder is gone folder=" + folder + "; return point swept");
                        RewatchReturnPoint.Discard(pointDir, "recovery-no-folder");
                        break;
                    case RewatchRecoveryAction.Restore:
                        RewatchReturnPoint.RestoreOutcome outcome = RewatchReturnPoint.Restore(
                            saveDir, pointDir, "Recovered unfinished rewatch");
                        if (outcome.Ok)
                        {
                            restored++;
                            if (restoredFolders != null)
                                restoredFolders.Add(folder);
                        }
                        break;
                    case RewatchRecoveryAction.SkipFolderChanged:
                        ParsekLog.Warn(Tag, "recovery: folder=" + folder
                            + " changed before the visit started; the copy is kept and nothing is restored");
                        RewatchReturnPoint.GiveUp(saveDir, pointDir, marker, "folder-changed");
                        break;
                    case RewatchRecoveryAction.AlreadySkipped:
                        RewatchReturnPoint.GiveUp(saveDir, pointDir, marker, "skipped-earlier");
                        break;
                    case RewatchRecoveryAction.LeaveToSession:
                        ParsekLog.Info(Tag, "recovery: folder=" + folder + " phase=" + phase
                            + " was written by this game session; not restored here (the next start does, if it is still there)");
                        break;
                    default:
                        ParsekLog.Warn(Tag, "recovery: unreadable return point folder=" + folder + "; kept");
                        break;
                }
            }
            return restored;
        }
    }
}
