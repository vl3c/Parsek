using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>One return point whose save is not back yet, with what another try needs.</summary>
    internal sealed class RewatchPendingPoint
    {
        internal readonly string PointDir;
        internal readonly string ProcessSessionId;
        internal readonly bool SessionActiveInProcess;
        internal readonly Func<string, string> SaveDirFor;
        /// <summary>One more try (true = the last one), and the give-up of a new game's folder. Set by
        /// the main menu's recovery, so the gate names no type above it.</summary>
        internal Func<bool, RewatchFinish> Finish;
        internal Func<RewatchFinish> KeepAside;
        /// <summary>The save folder's name; the return point's own until its marker is read.</summary>
        internal string SaveFolder;
        /// <summary>Refused loads of this save in this game session, and when the first was (real time).</summary>
        internal int Refusals;
        internal float FirstRefusalReal;

        internal RewatchPendingPoint(string pointDir, string processSessionId, bool sessionActiveInProcess,
            Func<string, string> saveDirFor)
        {
            PointDir = pointDir;
            ProcessSessionId = processSessionId;
            SessionActiveInProcess = sessionActiveInProcess;
            SaveDirFor = saveDirFor;
            SaveFolder = Path.GetFileName(pointDir);
        }
    }

    /// <summary>
    /// The save opens only when it is back (docs/dev/design-mission-rewatch.md 6.4): the main
    /// menu's recovery pass registers each save it could not put back yet, and a load of such a
    /// save tries again right there and is refused, with one message, while it is still not back.
    /// Other saves load as always. After <see cref="RewatchRecovery.RefusalsBeforeLastTry"/>
    /// refusals spread over <see cref="RewatchRecovery.SecondsBeforeLastTry"/> the next try is the
    /// last one and nothing waits any more, so the player is not locked out. The one exception: a
    /// give-up that can be recorded nowhere (<see cref="RewatchReturnPoint.GiveUp"/>), because a later
    /// start would put the old save over whatever was played in between.
    /// </summary>
    internal static class RewatchPutBackGate
    {
        private const string Tag = RewatchDecisions.Tag;
        /// <summary>The one screen message of a save that was put back (design 6.4).</summary>
        internal const string RecoveryMessage = "Your save was put back as it was before the rewatch";
        /// <summary>How long a message that names a kept copy stays: it holds a folder path.</summary>
        internal const float KeptMessageSeconds = 15f;
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        private static readonly List<RewatchPendingPoint> waiting = new List<RewatchPendingPoint>();

        /// <summary>Test seam: the real-time clock (null = Unity's).</summary>
        internal static Func<float> RealtimeForTesting;

        internal static int WaitingCount => waiting.Count;

        /// <summary>A recovery pass starts: it judges every return point again.</summary>
        internal static void BeginPass()
        {
            waiting.Clear();
        }

        internal static void Hold(RewatchPendingPoint point)
        {
            waiting.Add(point);
        }

        internal static void ResetForTesting()
        {
            waiting.Clear();
            newGameNotice = null;
            RealtimeForTesting = null;
        }

        private static RewatchPendingPoint Find(string saveFolder)
        {
            for (int i = 0; i < waiting.Count; i++)
                if (string.Equals(waiting[i].SaveFolder, saveFolder, StringComparison.OrdinalIgnoreCase))
                    return waiting[i];
            return null;
        }

        internal static bool IsWaiting(string saveFolder)
        {
            return waiting.Count > 0 && Find(saveFolder) != null;
        }

        /// <summary>
        /// The main menu's Load (<c>MainMenu.OnLoadDialogFinished</c>, before it reads the file):
        /// true lets it go on. A save given up on this click stays closed once more, so the
        /// message is read before the save is played.
        /// </summary>
        internal static bool AllowMenuLoad(string saveFolder)
        {
            if (!IsWaiting(saveFolder))
                return true;
            RewatchFinish finish = TryAgain(Find(saveFolder), "menu-load");
            return finish.Result != RewatchFinishResult.Pending && finish.Result != RewatchFinishResult.KeptAside
                && finish.Result != RewatchFinishResult.KeptBoth;
        }

        /// <summary>
        /// The backstop at the scene gate, for a load that does not come through the main menu's
        /// Load dialog (another mod's button). Such a load read the save before the put-back, so it is
        /// refused even when this try finishes it; the next one reads the right file. When there was
        /// nothing left to put back it goes on.
        /// </summary>
        internal static bool AllowSceneLoad(string destination, string saveFolder)
        {
            if (!RewatchRecovery.SceneLoadsASave(destination) || !IsWaiting(saveFolder))
                return true;
            RewatchFinish finish = TryAgain(Find(saveFolder), "scene-load:" + destination);
            if (finish.Result == RewatchFinishResult.Nothing)
                return true;
            ParsekLog.Warn(Tag, "Scene load refused dest=" + destination + " folder=" + saveFolder + " result=" + finish.Result
                + ": the game was read before its save was back");
            return false;
        }

        private static RewatchFinish TryAgain(RewatchPendingPoint point, string from)
        {
            float now = RealNow();
            bool lastTry = RewatchRecovery.IsLastTry(point.Refusals, now - point.FirstRefusalReal);
            RewatchFinish finish = point.Finish(lastTry);
            string folder = point.SaveFolder;
            if (finish.Result == RewatchFinishResult.Pending)
            {
                // Another game's rewatch is no file that refuses: it does not bring the last try nearer.
                if (!finish.OtherGame)
                {
                    if (point.Refusals == 0)
                        point.FirstRefusalReal = now;
                    point.Refusals++;
                }
                ParsekLog.Info(Tag, "Load refused folder=" + folder + " from=" + from + " try=" + point.Refusals.ToString(ic)
                    + " file=" + (finish.ProblemPath ?? "-") + " held=" + finish.ProblemHeld + (finish.OtherGame ? " otherGame=True" : "")
                    + ": the save is still being put back after a rewatch");
            }
            else
            {
                waiting.Remove(point);
                ParsekLog.Info(Tag, "Put-back finished folder=" + folder + " from=" + from + " result=" + finish.Result
                    + " refusedLoads=" + point.Refusals.ToString(ic) + " lastTry=" + lastTry + " keptAt=" + (finish.KeptAt ?? "-")
                    + " ownSave=" + (finish.OwnSave ?? "-") + " replacedSave=" + (finish.ReplacedSave ?? "-"));
            }
            string text = MessageFor(folder, finish);
            if (text != null)
                ParsekLog.ScreenMessage(text, finish.KeptAt != null || finish.OwnSave != null || finish.ReplacedSave != null ? KeptMessageSeconds : 8f);
            return finish;
        }

        /// <summary>
        /// A new game was made in the folder of a save that was still waiting. Stock asked about the
        /// overwrite and deleted the old folder; putting the old save back would destroy the new
        /// one, so the old one's copy is kept instead and the new game goes on.
        /// </summary>
        internal static void OnNewGameStarted(string saveFolder)
        {
            if (!IsWaiting(saveFolder))
                return;
            RewatchPendingPoint point = Find(saveFolder);
            RewatchFinish finish = point.KeepAside();
            waiting.Remove(point);
            ParsekLog.Info(Tag, "Put-back dropped folder=" + saveFolder + ": a new game was started over it keptAt="
                + (finish.KeptAt ?? "-") + " ownSave=" + (finish.OwnSave ?? "-"));
            newGameNotice = MessageFor(saveFolder, finish);
        }

        // Stock takes no message while the new game's first scene loads: it waits for that scene.
        private static string newGameNotice;

        /// <summary>Each frame of a game scene (<c>RewatchSession.Tick</c>): the waiting message of a new game, once.</summary>
        internal static void TickNotice()
        {
            if (newGameNotice == null || !ParsekLog.TryScreenMessage(newGameNotice, KeptMessageSeconds))
                return;
            ParsekLog.Info(Tag, "New game over a waiting save: message shown");
            newGameNotice = null;
        }

        // ------------------------------------------------------------------ the messages (pure)

        internal static string MessageFor(string folder, RewatchFinish finish)
        {
            if (finish.ReplacedSave == null || finish.Result == RewatchFinishResult.Pending)
                return BaseMessageFor(folder, finish);
            // Only an older build's marker gets here, and most often nobody played on.
            return (finish.Result == RewatchFinishResult.PutBack ? "'" + folder + "' was put back as it was before the rewatch."
                    : BaseMessageFor(folder, finish))
                + " What it held until now is kept as the save '" + finish.ReplacedSave + "', in case you had played on.";
        }

        private static string BaseMessageFor(string folder, RewatchFinish finish)
        {
            if (finish.OwnSave != null)
                return OwnSaveMessage(folder, finish);
            switch (finish.Result)
            {
                case RewatchFinishResult.PutBack:
                    return RecoveryMessage;
                case RewatchFinishResult.PutBackPartly:
                    return "'" + folder + "' was put back as it was before the rewatch, but for "
                        + (finish.ProblemPath ?? "one file") + ". A full copy is in " + KeptPath(finish.KeptAt) + ".";
                case RewatchFinishResult.KeptAside:
                    return finish.Reason == RewatchKeepReason.FolderGone
                        ? "The save folder '" + folder + "' is gone. Your save from before its rewatch is in " + KeptPath(finish.KeptAt) + "."
                        : KeptMessage(folder, finish.KeptAt);
                case RewatchFinishResult.Pending when finish.OtherGame:
                    return "'" + folder + "' is being rewatched in another running KSP. Leave the rewatch there first, "
                        + "or end that KSP in Task Manager if it hangs.";
                case RewatchFinishResult.Pending:
                    return "'" + folder + "' is still being put back after a rewatch: " + (finish.ProblemPath ?? "a file")
                        + (finish.ProblemHeld ? " is in use by another program."
                            : " could not be read or written (is the disk full?).")
                        + " Try again in a moment.";
                default:
                    return null;
            }
        }

        // The copy is a save now, so its name is all the player needs: it is in the Load list.
        private static string OwnSaveMessage(string folder, RewatchFinish finish)
        {
            string own = "'" + finish.OwnSave + "'" + (finish.OwnSaveMissing != null ? ", but for " + finish.OwnSaveMissing : "") + ".";
            if (finish.Result == RewatchFinishResult.PutBackPartly)
                return "'" + folder + "' was put back as it was before the rewatch, but for "
                    + (finish.ProblemPath ?? "one file") + (finish.OwnSaveMissing != null ? ". A copy is now the save " : ". A full copy is now the save ") + own;
            switch (finish.Reason)
            {
                case RewatchKeepReason.PlayedOn:
                    return "'" + folder + "' was played on after an interrupted rewatch and stays as it is. "
                        + "Your save from before the rewatch is now " + own;
                case RewatchKeepReason.FolderGone:
                    return "The save folder '" + folder + "' is gone. Your save from before its rewatch is now " + own;
                case RewatchKeepReason.OldSaveOnly:
                    return "Your old '" + folder + "' from before its rewatch is now " + own;
                default:
                    return "'" + folder + "' could not be put back as it was before the rewatch. It loads as it is now. "
                        + "Your save from before is now " + own;
            }
        }

        private static string KeptMessage(string folder, string keptAt)
        {
            return "'" + folder + "' could not be put back as it was before the rewatch. It loads as it is now. "
                + "Your save from before is in " + KeptPath(keptAt) + ".";
        }

        private static string KeptPath(string keptAt)
        {
            return "GameData/Parsek/PluginData/" + (keptAt ?? RewatchReturnPoint.KeptDirName);
        }

        private static float RealNow()
        {
            return RealtimeForTesting != null ? RealtimeForTesting() : ReadRealtimeCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadRealtimeCore()
        {
            return UnityEngine.Time.realtimeSinceStartup;
        }
    }
}
