using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The words of the Multiplayer section of Settings and of the two pages it opens (multiplayer
    /// plan R1-18). A reason reads as in <see cref="RaceSetupText"/> unless that line speaks of
    /// creating or joining a game.
    /// </summary>
    internal static class RaceSettingsText
    {
        // Hover texts, each within the Settings window's two-line strip (71 characters).
        internal const string ChangeFolderHover = "Name another shared folder.";
        internal const string ChangePlayerHover = "Take another name, or another color and suit.";
        internal const string SyncHover = "Share what is new and get what the others shared, right now.";
        internal const string SetFolderFirst = "Set the shared folder first.";
        internal const string PutBackFirst = "A rewatch was cut off. Restart KSP to put this save back first.";

        internal const string NoFolder = "No shared folder is set.";
        /// <summary>The line under it also says why Change player is greyed.</summary>
        internal const string NoFolderStatus = "Set the folder your game is shared in. Without it nobody sees what you fly, "
            + "and you cannot change your name or color.";
        internal const string NotChecked = "Not checked yet.";
        internal const string Reached = "The folder can be reached and holds this game.";

        internal const string MoveWarning = "There is no game in this folder yet. Parsek puts this game there, and the other players "
            + "have to set the same folder. Until they do, they do not see what you fly and you do not see what they fly.";

        private static readonly Dictionary<string, string> Reasons = new Dictionary<string, string>
        {
            { RaceSession.ReasonOtherRace, "This folder holds another multiplayer game, not this one." },
            { RacePlayerSettings.LocalNotWritten, "Parsek could not write in your save. Nothing was changed." },
            { RacePlayerSettings.LocalNewer, "A newer Parsek wrote your multiplayer settings in this save. Update Parsek to change them." },
            { RacePlayerSettings.OwnFilesUnreadable,
                "This folder has no game file, and your save's copy of it is damaged. Use the folder the other players use." },
            { RaceSetupReasons.RaceFormatNewer, "The game in this folder was written by a newer Parsek. Update Parsek." },
        };

        internal static string ForReason(string reason)
        {
            string[] parts = reason.Split(new[] { ' ' }, 2);
            string text;
            if (parts[0] == RaceSetupReasons.Frozen)
                return WhyBlocked(parts.Length > 1 ? parts[1] : null);
            return Reasons.TryGetValue(parts[0], out text) ? text : RaceSetupText.ForReason(reason);
        }

        /// <summary>The hover of a greyed button for a reason of <see cref="RaceFreeze"/>; null when nothing is frozen.</summary>
        internal static string WhyBlocked(string freeze)
        {
            return freeze == RaceFreeze.ReasonNone ? null
                : freeze == RaceFreeze.ReasonReturnPoint ? PutBackFirst : RewatchHooks.NotWhileRewatchingText;
        }

        /// <summary>The answer of Check on the folder page.</summary>
        internal static string FoundIn(RaceFolderUse use)
        {
            return use == RaceFolderUse.ThisRace ? "This game is in the folder."
                : use == RaceFolderUse.PutBack ? "This is the folder of this game, but its game file is gone. Save puts it back."
                : "There is no game in this folder. Save asks whether this game moves there.";
        }

        // ------------------------------------------------------------------ the line on the sharing

        /// <summary>Of a folder that was named in this scene.</summary>
        internal const string NextScene = "Sharing begins in the next scene.";
        private const string WaitsForAFile = "A file cannot be read or written now. Parsek tries again every minute.";

        /// <summary>By what a reason of <see cref="RaceSync"/> begins with. The rest are files that do not open.</summary>
        private static readonly Dictionary<string, string> Waits = new Dictionary<string, string>
        {
            { RaceSync.ReasonOtherRace, "Nothing is shared: this folder holds another multiplayer game." },
            { RaceSync.ReasonNoRace, "Nothing is shared: this game is not in the folder." },
            { RaceSync.ReasonNoRaceFile, "Nothing is shared: this save's copy of the game's rules cannot be read." },
            { RaceSync.SaveCopyPrefix, "Nothing is shared: this save is a copy. To share from this one, press Sync now." },
            { RaceSync.ReasonTwoComputers, "Stopped: two computers write your files. Close the game on the other one, then press Sync now." },
            { RivalImport.ReasonNoSeat, "Nothing of yours is shared: this game already has four players." },
            { RaceSync.ReasonFirstImport, "Getting what the others shared. Your flights go out after that." },
            { RaceSync.ReasonClockUnsure, "Your PC's clock reads earlier than at your last share. Your flights go out once your rivals' dates are known." },
            { RaceSync.ReasonOwnHistory, "Waiting for your own earlier shares to arrive in the folder." },
            { RaceSync.SharedNewerPrefix, "The folder has a newer share of yours, from another PC or another copy of this save." },
            { RaceSync.ConflictPrefix, "A file of yours in the folder is not the one this game put there." },
            { RaceSync.ReasonWithdrawal, "This save is older than what you shared. The next thing you do in it shares it." },
            { RaceSync.ReasonReFly, "Waiting until you merge or discard your Re-Fly." },
        };

        /// <summary>The line of a pause that lasts until the player presses Sync now, the only time the button is there.</summary>
        internal static bool AsksForSyncNow(string syncLine)
        {
            return syncLine == Waits[RaceSync.SaveCopyPrefix] || syncLine == Waits[RaceSync.ReasonTwoComputers];
        }

        /// <summary>Where the exchange stands. What the player can do something about, or waits for, comes first.</summary>
        internal static string Sync(RaceSyncReport sync, DateTime utcNow)
        {
            if (sync.Freeze != null)
                return WhyBlocked(sync.Freeze);
            if (sync.LookedAt == null)
                return "The folder was not looked at yet.";
            if (sync.InFlight)
                return sync.ToSend > 0 ? "What you flew goes out after this flight." : "Sharing goes on after this flight.";
            if (sync.Outcome == SyncOutcome.Asking)
                return "Looking at the folder.";
            if (sync.Share == ShareState.NoFolder)
                return NextScene;
            if (sync.Share == ShareState.Offline || sync.Rivals == RivalsLook.Offline)
                return "The folder is not there now. Everything goes out when it is back.";
            if (sync.WaitsFor != null)
                return Waits.TryGetValue(sync.WaitsFor.Substring(0, sync.WaitsFor.IndexOf(':') + 1), out string text)
                    || Waits.TryGetValue(sync.WaitsFor, out text) ? text : WaitsForAFile;
            if (sync.ImportHold == RaceSync.HoldNotMerged)
                return "What the others shared waits until you merge or discard your flight.";
            if (sync.Outcome == SyncOutcome.Deriving || sync.Share == ShareState.Sending)
                return "Sending your flights.";
            if (sync.FilesDone < sync.FilesTotal)
                return string.Format(CultureInfo.InvariantCulture, "Receiving: {0} of {1} files are here.", sync.FilesDone, sync.FilesTotal);
            if (sync.ImportHold == RaceSync.OwnFlightPrefix + RaceSync.ReasonFilesDirty)
                return "What you flew goes out once the game was saved.";
            if (sync.ImportHold != null || sync.Rivals == RivalsLook.Failed)
                return WaitsForAFile;
            if (sync.Rivals == RivalsLook.UnderWay)
                return "Looking at what the others shared.";
            if (sync.IsArriving)
                return "Something the others shared is still on its way.";
            if (sync.NeverOut > 0)
                return string.Format(CultureInfo.InvariantCulture, "{0} of your missions cannot be shared: files of it are missing or damaged.", sync.NeverOut);
            return "Synced " + SpaceRaceText.Ago(utcNow - sync.LookedAt.Value) + ".";
        }

        /// <summary>Whether <see cref="Status"/> is worth a line beside how the sharing stands.</summary>
        internal static bool IsProblem(string status)
        {
            return status != NotChecked && status != Reached;
        }

        /// <summary>What the last look at the folder by a page of the setup dialog found, or what the player misses without a folder.</summary>
        internal static string Status(bool hasFolder, string seen)
        {
            return !hasFolder ? NoFolderStatus
                : seen == null ? NotChecked : seen == RaceStatus.FolderOk ? Reached : ForReason(seen);
        }
    }
}
