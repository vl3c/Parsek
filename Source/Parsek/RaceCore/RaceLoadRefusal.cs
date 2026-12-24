using System;

namespace Parsek
{
    /// <summary>
    /// What the player is told when a race save is not loaded (multiplayer design 7.3, case 24). The
    /// reason behind it is a log word: one of <see cref="RaceSitesPlan"/>'s or
    /// <see cref="RaceGate"/>'s.
    /// </summary>
    internal static class RaceLoadRefusal
    {
        internal const float MessageSeconds = 10f;

        internal static string MessageFor(string reason)
        {
            return "This multiplayer save was not loaded, and nothing in it was changed. " + Why(reason);
        }

        private static string Why(string reason)
        {
            if (reason == RaceGate.ReasonLinkNewer || reason == RaceSitesPlan.ReasonUnknownTable
                || reason == RaceSetupReasons.ContentTableUnknown)
                return "It was made with a newer version of Parsek.";
            if (reason.StartsWith(RaceSitesPlan.ReasonKerbinChanged, StringComparison.Ordinal))
                return RaceSetupText.ForReason(RaceSetupReasons.KerbinChanged);
            if (reason.StartsWith(RaceSitesPlan.ReasonSetupFailed, StringComparison.Ordinal))
                return "Its space centers could not be set up.";
            if (reason.StartsWith(RaceSetupReasons.ContentTableMissing, StringComparison.Ordinal))
                return "Its list of mods and parts is gone, and the shared folder does not have it.";
            if (reason.StartsWith(RaceSetupReasons.ContentDiffers, StringComparison.Ordinal)
                || reason.StartsWith(RaceSetupReasons.ModsMissing, StringComparison.Ordinal)
                || reason.StartsWith(RaceSetupReasons.ModsNotAllowed, StringComparison.Ordinal))
                return RaceSetupText.ForReason(reason);
            if (reason == RaceSetupReasons.ContentNotConfirmed)
                return RaceSetupText.ForReason(reason) + " Open it from the main menu to choose.";
            return RaceSaveListing.NoteUnreadable;
        }
    }
}
