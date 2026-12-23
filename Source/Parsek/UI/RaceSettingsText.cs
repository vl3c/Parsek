using System;
using System.Collections.Generic;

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
        internal const string CheckHover = "See whether the folder can be reached and holds this game.";
        internal const string ChangeFolderHover = "Name another shared folder.";
        internal const string ChangePlayerHover = "Take another name, or another color and suit.";
        internal const string SetFolderFirst = "Set the shared folder first.";
        internal const string PutBackFirst = "A rewatch was cut off. Restart KSP to put this save back first.";

        internal const string NoFolder = "No shared folder is set.";
        /// <summary>The line under it also says why Change beside the player's name is greyed.</summary>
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
            { RaceSetupReasons.DisplayNameTaken, "A player in this game already has this name. Take another one." },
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

        /// <summary>The section's line under the folder.</summary>
        internal static string Status(bool hasFolder, string seen)
        {
            return !hasFolder ? NoFolderStatus
                : seen == null ? NotChecked : seen == RaceStatus.FolderOk ? Reached : ForReason(seen);
        }
    }
}
