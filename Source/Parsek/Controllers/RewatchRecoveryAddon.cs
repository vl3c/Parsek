using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Parsek
{
    /// <summary>How one return point left by an unfinished rewatch stands after a try (6.4).</summary>
    internal enum RewatchFinishResult
    {
        /// <summary>Nothing to put back in this save.</summary>
        Nothing,
        /// <summary>The save is back as it was before the rewatch.</summary>
        PutBack,
        /// <summary>The last try: the career file is back, some other file refused and was left behind; the copy is kept.</summary>
        PutBackPartly,
        /// <summary>Nothing could be, or may be, put back: the save stays as it is and the copy is kept.</summary>
        KeptAside,
        /// <summary>The save stays as it is and the copy is a save of its own beside it.</summary>
        KeptBoth,
        /// <summary>Not finished yet: the save must not load, and the next try goes on.</summary>
        Pending,
    }

    /// <summary>Why a return point was given up, for the player's message (6.4).</summary>
    internal enum RewatchKeepReason
    {
        CouldNotPutBack,
        PlayedOn,
        FolderGone,
        /// <summary>A new game over the name, or a give-up of an earlier start finished now.</summary>
        OldSaveOnly,
    }

    /// <summary>One try's result and what the player's message needs.</summary>
    internal struct RewatchFinish
    {
        internal RewatchFinishResult Result;
        /// <summary>The kept copy's directory under <c>GameData/Parsek/PluginData</c>, for the two kept results.</summary>
        internal string KeptAt;
        /// <summary>The name of the save the copy became, or null; with it <see cref="KeptAt"/> is null.</summary>
        internal string OwnSave;
        /// <summary>The listed files that save does not hold, for the message; null when it is whole.</summary>
        internal string OwnSaveMissing;
        /// <summary>The save that holds what the put-back of an older build's marker replaced, or null.</summary>
        internal string ReplacedSave;
        internal RewatchKeepReason Reason;
        /// <summary>The file that refused, or null.</summary>
        internal string ProblemPath;
        internal bool ProblemHeld;
        /// <summary>Not a file: another KSP that still runs has this save in a rewatch.</summary>
        internal bool OtherGame;

        internal static RewatchFinish Of(RewatchFinishResult result)
        {
            return new RewatchFinish { Result = result };
        }
    }

    /// <summary>
    /// Mission Rewatch crash and quit recovery (docs/dev/design-mission-rewatch.md 6.4): at the
    /// main menu, before any save can load, every return point left by a rewatch that did not
    /// finish in this process is put back (or swept). All of that is synchronous in Awake; only
    /// the screen messages wait for a later frame (stock refuses posts until the main menu's
    /// load completes, <see cref="RewatchRecovery.RecoveryMessageMaxFrames"/>). A folder that
    /// could not be put back is handed to <see cref="RewatchPutBackGate"/>, which lets it load only
    /// once it is.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, false)]
    public class RewatchRecoveryAddon : MonoBehaviour
    {
        private const string Tag = RewatchDecisions.Tag;

        // The folders this pass put back, whose message is not shown yet; null when none.
        private string pendingMessageFolders;
        private int messageFramesTried;
        // The messages of the folders this pass gave up, shown after it, one at a time.
        private readonly List<KeyValuePair<string, string>> pendingKept = new List<KeyValuePair<string, string>>();
        private int keptFramesTried;

        public void Awake()
        {
            try
            {
                // A return to the main menu (a pause-menu Main Menu, design 6.1) ends here, its
                // return point deleted first, so the pass below finds nothing of it.
                RewatchSession.OnMainMenuLoaded();
                var restoredFolders = new List<string>();
                RunRecovery(RewatchReturnPoint.ReturnPointsRoot(), ParsekProcess.ProcessSessionId.ToString("N"),
                    RewatchSession.IsActive, RewatchReturnPoint.SaveDirFor, restoredFolders, pendingKept);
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
            GameEvents.onGameNewStart.Add(OnGameNewStart);
        }

        // MainMenu.CreateAndStartGame fires it after CreateNewGame set the save folder and before
        // the game starts its first scene.
        private void OnGameNewStart()
        {
            RewatchPutBackGate.OnNewGameStarted(HighLogic.SaveFolder);
        }

        public void Update()
        {
            if (pendingMessageFolders != null)
            {
                messageFramesTried++;
                if (TickRecoveryMessage(pendingMessageFolders, messageFramesTried) != RecoveryMessageStep.KeepWaiting)
                    pendingMessageFolders = null;
            }
            if (pendingKept.Count > 0)
            {
                keptFramesTried++;
                if (TickMessage("Recovery kept-copy message", pendingKept[0].Value, RewatchPutBackGate.KeptMessageSeconds, pendingKept[0].Key,
                    keptFramesTried) != RecoveryMessageStep.KeepWaiting)
                {
                    pendingKept.RemoveAt(0);
                    keptFramesTried = 0;
                }
            }
        }

        public void OnDestroy()
        {
            GameEvents.onGameNewStart.Remove(OnGameNewStart);
            if (pendingMessageFolders != null)
                ParsekLog.Warn(Tag, "Recovery message not shown folder=" + pendingMessageFolders + " frames="
                    + messageFramesTried + ": the main menu closed before stock took it");
            for (int i = 0; i < pendingKept.Count; i++)
                ParsekLog.Warn(Tag, "Recovery kept-copy message not shown folder=" + pendingKept[i].Key
                    + ": the main menu closed before stock took it");
        }

        /// <summary>
        /// One main-menu frame of the recovery's screen message: try the post, then log by
        /// <see cref="RewatchRecovery.DecideRecoveryMessage"/> (Info once posted, Warn on the
        /// give-up, nothing while it waits). Returns the step.
        /// </summary>
        internal static RecoveryMessageStep TickRecoveryMessage(string folders, int framesTried)
        {
            return TickMessage("Recovery message", RewatchPutBackGate.RecoveryMessage, 8f, folders, framesTried);
        }

        private static RecoveryMessageStep TickMessage(string label, string text, float seconds, string folders, int framesTried)
        {
            bool pending = !string.IsNullOrEmpty(folders);
            bool posted = pending && ParsekLog.TryScreenMessage(text, seconds);
            RecoveryMessageStep step = RewatchRecovery.DecideRecoveryMessage(pending, posted, framesTried);
            if (step == RecoveryMessageStep.Posted)
                ParsekLog.Info(Tag, label + " shown folder=" + folders + " posted=True frames=" + framesTried);
            else if (step == RecoveryMessageStep.GiveUp)
                ParsekLog.Warn(Tag, label + " shown folder=" + folders + " posted=False frames=" + framesTried
                    + ": stock refused every post; given up");
            return step;
        }

        /// <summary>
        /// One pass over <paramref name="root"/>: <see cref="FinishFolder"/> for each return point
        /// directory. Returns the number of folders put back; each such folder name is added to
        /// <paramref name="restoredFolders"/>, and each folder given up, with its message, to
        /// <paramref name="keptMessages"/> (the caller posts on a later frame). A folder that is
        /// not back yet is registered with <see cref="RewatchPutBackGate"/>. Driven by the unit
        /// tests over temp folders.
        /// </summary>
        internal static int RunRecovery(string root, string thisProcessSessionId, bool sessionActiveInProcess,
            Func<string, string> saveDirFor, List<string> restoredFolders = null,
            List<KeyValuePair<string, string>> keptMessages = null)
        {
            RewatchPutBackGate.BeginPass();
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
                string folder = Path.GetFileName(dirs[i]);
                var point = new RewatchPendingPoint(dirs[i], thisProcessSessionId, sessionActiveInProcess, saveDirFor);
                point.Finish = last => FinishFolder(point, last);
                point.KeepAside = () => KeepForNewGame(point);
                RewatchFinish finish = point.Finish(false);
                switch (finish.Result)
                {
                    case RewatchFinishResult.PutBack:
                        restored++;
                        if (finish.ReplacedSave != null)
                        {
                            if (keptMessages != null)
                                keptMessages.Add(new KeyValuePair<string, string>(folder, RewatchPutBackGate.MessageFor(folder, finish)));
                        }
                        else if (restoredFolders != null)
                            restoredFolders.Add(folder);
                        break;
                    case RewatchFinishResult.KeptAside:
                    case RewatchFinishResult.KeptBoth:
                        if (keptMessages != null)
                            keptMessages.Add(new KeyValuePair<string, string>(folder, RewatchPutBackGate.MessageFor(folder, finish)));
                        break;
                    case RewatchFinishResult.Pending:
                        RewatchPutBackGate.Hold(point);
                        ParsekLog.Info(Tag, "recovery: folder=" + folder + " is not back yet; it loads only once it is");
                        break;
                }
            }
            return restored;
        }

        /// <summary>
        /// One try at one return point: the pure <see cref="RewatchRecovery.Decide"/> and its
        /// action. On <paramref name="lastTry"/> (<see cref="RewatchRecovery.IsLastTry"/>) nothing
        /// stays pending: a file that still refuses is left behind and the career file is put back
        /// without it, or, when the career file itself refuses, the copy is moved aside, so the
        /// player is not kept out of his save. Only a give-up that could be recorded nowhere
        /// stays pending: a later start would restore over what was played since. Never throws.
        /// </summary>
        private static RewatchFinish FinishFolder(RewatchPendingPoint point, bool lastTry)
        {
            string pointDir = point.PointDir;
            string folder = Path.GetFileName(pointDir);
            try
            {
                return FinishFolderCore(point, lastTry);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "recovery: folder=" + folder + " threw " + ex.GetType().Name + ": " + ex.Message
                    + "; kept, nothing is restored");
                return Unread(point, lastTry, FileIOUtils.IsHeldFile(ex));
            }
        }

        private static RewatchFinish FinishFolderCore(RewatchPendingPoint point, bool lastTry)
        {
            string pointDir = point.PointDir;
            string folder = Path.GetFileName(pointDir);
            if (!Directory.Exists(pointDir))
                return Gone(point);
            if (RewatchInUseLock.IsHeldByAnotherGame(pointDir))
            {
                // Its visit is not over, so no last try either: the save opens when that game is done.
                ParsekLog.Warn(Tag, "recovery: folder=" + folder + " is in a rewatch of another running KSP; left alone, and closed here until it ends");
                return new RewatchFinish { Result = RewatchFinishResult.Pending, OtherGame = true };
            }
            try
            {
                RewatchReturnPoint.RecoverMarkerFile(pointDir);
            }
            catch (Exception ex)
            {
                // Its marker is there but not in place: "no marker" would delete the copy.
                ParsekLog.Warn(Tag, "recovery: folder=" + folder + " marker not put back " + ex.GetType().Name + ": "
                    + ex.Message + "; kept, nothing is restored");
                return Unread(point, lastTry, FileIOUtils.IsHeldFile(ex));
            }
            bool markerPresent = File.Exists(Path.Combine(pointDir, RewatchReturnPoint.MarkerFileName));
            bool markerHeld = false;
            RewatchMarker marker = markerPresent ? RewatchReturnPoint.ReadMarker(pointDir, out markerHeld) : null;
            if (markerPresent && marker == null)
            {
                ParsekLog.Warn(Tag, "recovery: unreadable return point folder=" + folder + " held=" + markerHeld + "; kept");
                return Unread(point, lastTry, markerHeld);
            }
            RewatchMarkerPhase phase = marker != null ? marker.Phase : RewatchMarkerPhase.Unknown;
            // The return point's directory has the save's exact name; the marker's text may not (a brace).
            string saveDir = point.SaveDirFor(folder);
            if (!Directory.Exists(saveDir) && marker != null && !string.IsNullOrEmpty(marker.SaveFolder))
                saveDir = point.SaveDirFor(marker.SaveFolder);
            point.SaveFolder = Path.GetFileName(saveDir);
            bool folderExists = Directory.Exists(saveDir);
            if (RewatchReturnPoint.IsSkipped(saveDir, marker))
                phase = RewatchMarkerPhase.Skipped;
            if ((phase == RewatchMarkerPhase.Skipped || phase == RewatchMarkerPhase.Ready || phase == RewatchMarkerPhase.Restoring)
                && !Directory.Exists(Path.Combine(pointDir, RewatchReturnPoint.CopyDirName)))
            {
                // It became a save of its own and only the marker could not be deleted, or somebody
                // took it away: there is nothing to put back.
                ParsekLog.Warn(Tag, "recovery: folder=" + folder + " phase=" + phase + " has no copy any more; swept");
                RewatchReturnPoint.Discard(pointDir, "no-copy");
                return RewatchFinish.Of(RewatchFinishResult.Nothing);
            }
            bool stillTheVisits = false;
            var career = RewatchCareerWorld.ByDates;
            var facts = new RewatchCareerFacts();
            string replacedSave = null;
            // A marker this process wrote is left to the session whatever the folder holds
            // (RewatchRecovery.Decide), so only another process's marker is compared.
            if (marker != null && folderExists
                && (phase == RewatchMarkerPhase.Ready || phase == RewatchMarkerPhase.Restoring)
                && !string.Equals(marker.ProcessSessionId, point.ProcessSessionId, StringComparison.Ordinal))
            {
                // The full compare (no size and time prefilter): each file against the
                // marker's entry digest (an older marker) or its copy, byte for byte (11.19).
                string reading = null;
                try
                {
                    List<RewatchFileEntry> current;
                    RewatchReturnPoint.ContentCheck check;
                    RewatchRestorePlan plan = RewatchReturnPoint.PlanFull(saveDir, pointDir, marker, out current, out check);
                    reading = RewatchRestorePlan.CareerFileName;
                    facts = RewatchReturnPoint.ReadCareerFacts(saveDir,
                        plan.Unchanged.Exists(RewatchRestorePlan.IsCareerFile));
                    career = RewatchRecovery.ClassifyCareerFile(facts, marker.RecoveryRule, phase, marker.StartedUtcTicks);
                    stillTheVisits = career == RewatchCareerWorld.ByDates
                        ? RewatchRecovery.IsFolderStillTheVisits(plan, current, marker.StartedUtcTicks, marker.RecoveryRule)
                        : career != RewatchCareerWorld.PlayedOn && career != RewatchCareerWorld.LeftHalfDone;
                    // An earlier try of this build judged this very file, kept it and was then refused;
                    // its marker says Restoring since, which must not read as 1.0.5's.
                    if (marker.RecoveryRule != RewatchMarker.CurrentRecoveryRule && facts.HasGame && !facts.SameAsCopy)
                        replacedSave = RewatchOwnSave.FindReplaced(saveDir, marker);
                    if (replacedSave != null)
                    {
                        career = RewatchCareerWorld.ByDates;
                        stillTheVisits = true;
                    }
                    ParsekLog.Info(Tag, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "recovery: career file folder={0} world={1} stamp={2} visit={3} clockUT={4:R} savedAtUT={5:R} sameAsCopy={6} hasGame={7} recoveryRule={8} phase={9}",
                        folder, career, facts.VisitStamp, marker.StartedUtcTicks, facts.ClockUT, facts.SavedAtUT,
                        facts.SameAsCopy, facts.HasGame, marker.RecoveryRule, phase)
                        + (replacedSave != null ? " keptBefore=" + replacedSave : ""));
                    ParsekLog.Verbose(Tag, "recovery: compared folder=" + folder + " differing=" + (plan.Restore.Count + plan.Delete.Count)
                        + " hashed=" + check.HashedFiles + " compared=" + check.ComparedFiles
                        + " unreadable=" + check.Unreadable + " recoveryRule=" + marker.RecoveryRule.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " stillTheVisits=" + stillTheVisits
                        + " leftAlone=" + plan.LeftAlone.Count + " first=" + plan.FirstLeftAlone()
                        + " damagedCopies=" + check.DamagedCopies);
                    if (check.Unreadable > 0)
                        ParsekLog.Warn(Tag, "recovery: folder=" + folder + " files that could not be read=" + check.Unreadable
                            + " first=" + check.FirstUnreadable + "; judged by size and date");
                }
                catch (Exception ex)
                {
                    // Nothing is known about the folder: it could not even be listed. No
                    // reason to give an unfinished visit up before the last try.
                    ParsekLog.Warn(Tag, "recovery: folder=" + folder + " could not be compared " + ex.GetType().Name + ": "
                        + ex.Message + "; nothing is restored" + (lastTry ? "" : ", the next try goes on"));
                    return lastTry ? Keep(saveDir, pointDir, marker, "not-comparable")
                        : new RewatchFinish { Result = RewatchFinishResult.Pending, ProblemPath = reading, ProblemHeld = FileIOUtils.IsHeldFile(ex) };
                }
            }
            RewatchRecoveryAction action = RewatchRecovery.Decide(marker != null, phase,
                marker != null ? marker.ProcessSessionId : null, point.ProcessSessionId, point.SessionActiveInProcess,
                folderExists, stillTheVisits, career);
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
                case RewatchRecoveryAction.KeepNoFolder:
                    ParsekLog.Warn(Tag, "recovery: the save folder is gone folder=" + folder + "; the copy is kept");
                    return Keep(saveDir, pointDir, marker, "no-folder", RewatchKeepReason.FolderGone);
                case RewatchRecoveryAction.Restore:
                    if (replacedSave == null && RewatchRecovery.MustKeepReplaced(action, career, facts))
                    {
                        string file;
                        bool held;
                        replacedSave = RewatchOwnSave.KeepReplaced(saveDir, marker, out file, out held);
                        // The last try needs no room: the copy is renamed and the save stays as it is.
                        if (replacedSave == null)
                            return lastTry ? Keep(saveDir, pointDir, marker, "replaced-not-kept")
                                : new RewatchFinish { Result = RewatchFinishResult.Pending, ProblemPath = file, ProblemHeld = held };
                    }
                    RewatchFinish done = PutBack(saveDir, pointDir, marker, lastTry);
                    done.ReplacedSave = replacedSave;
                    return done;
                case RewatchRecoveryAction.SkipFolderChanged:
                    ParsekLog.Warn(Tag, "recovery: folder=" + folder
                        + " changed before the visit started; the copy is kept and nothing is restored");
                    return Keep(saveDir, pointDir, marker, "folder-changed");
                case RewatchRecoveryAction.KeepPlayedOn when career == RewatchCareerWorld.LeftHalfDone:
                    ParsekLog.Warn(Tag, "recovery: folder=" + folder
                        + " was left half put back by an older version; it stays as it is and the copy becomes a save of its own");
                    return Keep(saveDir, pointDir, marker, "older-put-back-unfinished");
                case RewatchRecoveryAction.KeepPlayedOn:
                    ParsekLog.Warn(Tag, "recovery: folder=" + folder
                        + " was played on after the visit; it stays as it is and the copy becomes a save of its own");
                    return Keep(saveDir, pointDir, marker, "played-on", RewatchKeepReason.PlayedOn);
                case RewatchRecoveryAction.AlreadySkipped:
                    // Its message was shown when it was given up; a copy that becomes a save now is news.
                    string own, missing = null;
                    RewatchReturnPoint.GiveUp(saveDir, pointDir, marker, "skipped-earlier",
                        () => RewatchOwnSave.TryKeep(saveDir, pointDir, marker, out missing), out _, out _, out own, folderExists);
                    if (own != null)
                        return new RewatchFinish { Result = RewatchFinishResult.KeptBoth, OwnSave = own, OwnSaveMissing = missing, Reason = RewatchKeepReason.OldSaveOnly };
                    break;
                case RewatchRecoveryAction.LeaveToSession:
                    ParsekLog.Info(Tag, "recovery: folder=" + folder + " phase=" + phase
                        + " was written by this game session; not restored here (the next start does, if it is still there)");
                    break;
                default:
                    ParsekLog.Warn(Tag, "recovery: unreadable return point folder=" + folder + "; kept");
                    break;
            }
            return RewatchFinish.Of(RewatchFinishResult.Nothing);
        }

        private static RewatchFinish PutBack(string saveDir, string pointDir, RewatchMarker marker, bool lastTry)
        {
            RewatchReturnPoint.RestoreOutcome outcome = RewatchReturnPoint.Restore(
                saveDir, pointDir, "Recovered unfinished rewatch", finishAnyway: lastTry);
            if (outcome.Ok && outcome.LeftBehind == 0)
                return RewatchFinish.Of(RewatchFinishResult.PutBack);
            RewatchFinish finish;
            if (outcome.Ok)
            {
                finish = Keep(saveDir, pointDir, marker, "put-back-partly");
                if (finish.Result != RewatchFinishResult.Pending)
                    finish.Result = RewatchFinishResult.PutBackPartly;
            }
            else if (outcome.Problem == RewatchReturnPoint.ProblemCareerCopyDamaged)
                finish = Keep(saveDir, pointDir, marker, "copy-damaged");
            else if (lastTry)
                finish = Keep(saveDir, pointDir, marker, "put-back-refused");
            else
                finish = RewatchFinish.Of(RewatchFinishResult.Pending);
            if (finish.ProblemPath == null)
            {
                finish.ProblemPath = outcome.ProblemPath;
                finish.ProblemHeld = outcome.ProblemHeld;
            }
            return finish;
        }

        private static RewatchFinish Keep(string saveDir, string pointDir, RewatchMarker marker, string reason,
            RewatchKeepReason why = RewatchKeepReason.CouldNotPutBack)
        {
            bool final, held;
            string own, missing = null;
            string kept = RewatchReturnPoint.GiveUp(saveDir, pointDir, marker, reason,
                () => RewatchOwnSave.TryKeep(saveDir, pointDir, marker, out missing), out final, out held, out own,
                why != RewatchKeepReason.FolderGone);
            RewatchFinish finish = own != null
                ? new RewatchFinish { Result = RewatchFinishResult.KeptBoth, OwnSave = own, OwnSaveMissing = missing }
                : GivenUp(pointDir, kept, final, held);
            finish.Reason = why;
            return finish;
        }

        private static RewatchFinish GivenUp(string pointDir, string kept, bool final, bool held)
        {
            // Recorded nowhere: opened now, the save would be put back over at a later start.
            return final ? new RewatchFinish { Result = RewatchFinishResult.KeptAside, KeptAt = KeptAt(pointDir, kept) }
                : new RewatchFinish
                {
                    Result = RewatchFinishResult.Pending,
                    ProblemPath = "its Parsek folder",
                    ProblemHeld = held,
                };
        }

        /// <summary>Only a put-back that is done (or a give-up) deletes a return point: the other game, whose
        /// rewatch this one was waiting for, left it. Nothing here may touch or note anything in the save.</summary>
        private static RewatchFinish Gone(RewatchPendingPoint point)
        {
            ParsekLog.Info(Tag, "recovery: folder=" + point.SaveFolder + " has no return point any more; nothing to put back");
            return RewatchFinish.Of(RewatchFinishResult.Nothing);
        }

        /// <summary>The marker cannot be read: the save waits, and the last try gives the point up. One
        /// given up at an earlier start is only moved, if it can be by now.</summary>
        private static RewatchFinish Unread(RewatchPendingPoint point, bool lastTry, bool held)
        {
            if (!Directory.Exists(point.PointDir))
                return Gone(point);
            if (RewatchReturnPoint.UndatedSkipNoteCovers(point.SaveDirFor(point.SaveFolder), long.MinValue))
            {
                string kept = RewatchReturnPoint.MoveToKept(point.PointDir, DateTime.UtcNow.Ticks);
                ParsekLog.Info(Tag, "recovery: folder=" + point.SaveFolder + " was given up earlier keptAs=" + (kept ?? "-"));
                return RewatchFinish.Of(RewatchFinishResult.Nothing);
            }
            if (lastTry)
                return KeepWithoutMarker(point);
            return new RewatchFinish
            {
                Result = RewatchFinishResult.Pending,
                ProblemPath = RewatchReturnPoint.MarkerFileName,
                ProblemHeld = held,
            };
        }

        private static RewatchFinish KeepWithoutMarker(RewatchPendingPoint point)
        {
            bool final, held;
            string kept = RewatchReturnPoint.GiveUpUnread(point.SaveDirFor(point.SaveFolder), point.PointDir, out final, out held);
            return GivenUp(point.PointDir, kept, final, held);
        }

        private static string KeptAt(string pointDir, string kept)
        {
            return kept != null ? RewatchReturnPoint.KeptDirName + "/" + kept
                : "Rewatch/" + Path.GetFileName(pointDir);
        }

        /// <summary>A new game was started over a save that was still waiting: the copy of the old one is kept.</summary>
        private static RewatchFinish KeepForNewGame(RewatchPendingPoint point)
        {
            if (!Directory.Exists(point.PointDir))
                return Gone(point);
            RewatchMarker marker = RewatchReturnPoint.ReadMarker(point.PointDir);
            return marker != null ? Keep(point.SaveDirFor(point.SaveFolder), point.PointDir, marker, "new-game-over-it",
                    RewatchKeepReason.OldSaveOnly)
                : KeepWithoutMarker(point);
        }
    }
}
