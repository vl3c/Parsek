namespace Parsek
{
    /// <summary>
    /// Why a race was not created or joined: one plain token each, in <see cref="All"/>, with a detail after a
    /// space where a cause is known (<c>folder-not-writable io:IOException</c>). The setup dialog and
    /// the automation seam give the same ones. The names' own reasons are
    /// <see cref="RaceNames"/> suffixes on <see cref="RaceNamePrefix"/> and <see cref="DisplayNamePrefix"/>.
    /// </summary>
    internal static class RaceSetupReasons
    {
        internal const string RaceNamePrefix = "race-name-";
        internal const string DisplayNamePrefix = "display-name-";
        internal const string LookInvalid = "look-invalid";
        internal const string ModeUnsupported = "mode-unsupported";
        internal const string EndDatePast = "end-date-past";
        internal const string PartSetUnknown = "part-set-unknown";
        internal const string MakingHistoryMissing = "making-history-missing";
        internal const string DateUnitNotSecond = "date-unit-not-second";
        /// <summary>The race shows its dates in a calendar this build cannot read.</summary>
        internal const string CalendarUnknown = "calendar-unknown";
        /// <summary>A race file would not read back as it was written; <c>differs:&lt;key&gt;</c>: it reads, as something else.</summary>
        internal const string FileNotReadable = "file-not-readable";

        internal const string FolderPathUnsafe = "folder-path-unsafe";
        /// <summary>A brace, <c>//</c> or a control character, which <c>local.cfg</c> cannot hold.</summary>
        internal const string FolderCharacters = "folder-characters";
        internal const string FolderPathTooLong = "folder-path-too-long";
        internal const string FolderMissing = "folder-missing";
        internal const string FolderNotWritable = "folder-not-writable";
        internal const string FolderUnreadable = "folder-unreadable";
        internal const string FolderHasRace = "folder-has-race";
        /// <summary>No race file, but players: the folder of a race whose race file is gone or late.</summary>
        internal const string FolderHasPlayers = "folder-has-players";

        // Of a join only.
        internal const string FolderNoRace = "folder-no-race";
        /// <summary>The race file does not read: still arriving, or damaged.</summary>
        internal const string RaceUnreadable = "race-unreadable";
        internal const string RaceFormatNewer = "race-format-newer";
        /// <summary>The race's difficulty is not what its digest says, or holds a value that does not read.</summary>
        internal const string DifficultyUnreadable = "difficulty-unreadable";
        /// <summary>
        /// A player folder does not read yet, or the creator's is not there, so no seat, site or look is
        /// known to be free. The player may join anyway. Followed by the first such folder and its reason.
        /// </summary>
        internal const string PlayersArriving = "players-arriving";
        internal const string RaceFull = "race-full";
        /// <summary>
        /// Followed by that player's id and, when he has shared nothing yet, <see cref="NothingShared"/>:
        /// starting over as him then loses nothing.
        /// </summary>
        internal const string DisplayNameTaken = "display-name-taken";
        internal const string LookTaken = "look-taken";
        /// <summary>Starting over as a player whose record is not in the folder.</summary>
        internal const string PlayerUnknown = "player-unknown";
        internal const string PlayerUnreadable = "player-unreadable";

        // Of a race this build has no table for.
        internal const string LadderUnknown = "ladder-unknown";
        internal const string SiteTableUnknown = "site-table-unknown";
        internal const string ContentTableUnknown = "content-table-unknown";

        /// <summary>
        /// The table of a game with gameplay mods is not beside its race file, or not as that names it: still
        /// arriving, or damaged. Of a load: neither the save nor the shared folder has it.
        /// </summary>
        internal const string ContentTableMissing = "content-table-missing";
        /// <summary>This install lacks mods the creator of the game ticked. Followed by their names.</summary>
        internal const string ModsMissing = "mods-missing";
        /// <summary>This install has gameplay mods the creator did not tick. Followed by their names.</summary>
        internal const string ModsNotAllowed = "mods-not-allowed";
        /// <summary>
        /// Of a create others may play without scoring: some of the gameplay mods here are ticked and some are not. Followed
        /// by the names of the unticked ones.
        /// </summary>
        internal const string ModsMixed = "mods-mixed";

        /// <summary>A mod changes Kerbin in this install. Followed by what is different.</summary>
        internal const string KerbinChanged = "kerbin-changed";

        /// <summary>
        /// The tech tree, the parts, the physics settings or the planets of this install are not the race's, and it does not allow play
        /// without scoring. Followed by the player's words for what differs (<see cref="RaceSetupText.Describe"/>).
        /// </summary>
        internal const string ContentDiffers = "content-differs";

        /// <summary>The same in a race that does allow it, and the warning was not answered with Continue.</summary>
        internal const string ContentNotConfirmed = "content-not-confirmed";

        /// <summary>What this install has could not be read.</summary>
        internal const string InstallUnreadable = "install-unreadable";

        internal const string SavePathTooLong = "save-path-too-long";
        internal const string SaveNameUnusable = "save-name-unusable";
        internal const string SaveExists = "save-exists";

        /// <summary><see cref="RaceFreeze"/> allows no race write now.</summary>
        internal const string Frozen = "race-frozen";

        // These come after the first write; what was written has been undone when they are given.
        internal const string SaveNotCreated = "save-not-created";
        internal const string SaveNotWritten = "save-not-written";
        internal const string FolderNotWritten = "folder-not-written";

        /// <summary>Somebody who joined at the same moment has the seat.</summary>
        internal const string SeatTaken = "seat-taken";

        /// <summary>The race and its save are complete, but the game did not start.</summary>
        internal const string StartFailed = "start-failed";

        /// <summary>Added to a reason when what had been written could not all be removed.</summary>
        internal const string LeftBehind = "left-behind";

        /// <summary>Added to <see cref="DisplayNameTaken"/>.</summary>
        internal const string NothingShared = "nothing-shared";

        /// <summary>Every token, mirrored by <c>hlib.RACESETUP_REASONS</c>.</summary>
        internal static readonly string[] All =
        {
            "race-name-empty", "race-name-too-long", "race-name-characters", "race-name-invisible",
            "display-name-empty", "display-name-too-long", "display-name-characters", "display-name-invisible", "display-name-reserved",
            LookInvalid, ModeUnsupported, EndDatePast, PartSetUnknown, MakingHistoryMissing,
            DateUnitNotSecond, CalendarUnknown, FileNotReadable,
            FolderPathUnsafe, FolderCharacters, FolderPathTooLong, FolderMissing, FolderNotWritable, FolderUnreadable,
            FolderHasRace, FolderHasPlayers, FolderNoRace, RaceUnreadable, RaceFormatNewer, DifficultyUnreadable,
            PlayersArriving, RaceFull, DisplayNameTaken, LookTaken, PlayerUnknown, PlayerUnreadable,
            LadderUnknown, SiteTableUnknown, ContentTableUnknown, ContentTableMissing, KerbinChanged,
            ModsMissing, ModsNotAllowed, ModsMixed,
            ContentDiffers, ContentNotConfirmed, InstallUnreadable,
            SavePathTooLong, SaveNameUnusable, SaveExists, Frozen,
            SaveNotCreated, SaveNotWritten, FolderNotWritten, SeatTaken, StartFailed,
        };

        internal static string With(string token, string detail)
        {
            return string.IsNullOrEmpty(detail) ? token : token + " " + detail;
        }
    }
}
