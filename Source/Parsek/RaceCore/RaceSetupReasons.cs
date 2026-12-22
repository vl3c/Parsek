namespace Parsek
{
    /// <summary>
    /// Why a race was not created: one plain token each, in <see cref="All"/>, with a detail after a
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
        internal const string CalendarUnknown = "calendar-unknown";
        internal const string LadderUnknown = "ladder-unknown";
        /// <summary>A race file would not read back as it was written.</summary>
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

        /// <summary>What this install has could not be read.</summary>
        internal const string InstallUnreadable = "install-unreadable";

        internal const string SavePathTooLong = "save-path-too-long";
        internal const string SaveNameUnusable = "save-name-unusable";
        internal const string SaveExists = "save-exists";

        /// <summary><see cref="RaceFreeze"/> allows no race write now.</summary>
        internal const string Frozen = "race-frozen";

        // These come after the first write; the create has been undone when they are given.
        internal const string SaveNotCreated = "save-not-created";
        internal const string SaveNotWritten = "save-not-written";
        internal const string FolderNotWritten = "folder-not-written";

        /// <summary>The race and its save are complete, but the game did not start.</summary>
        internal const string StartFailed = "start-failed";

        /// <summary>Added to a reason when what had been written could not all be removed.</summary>
        internal const string LeftBehind = "left-behind";

        /// <summary>Every token, mirrored by <c>hlib.RACESETUP_CREATE_REASONS</c>.</summary>
        internal static readonly string[] All =
        {
            "race-name-empty", "race-name-too-long", "race-name-characters",
            "display-name-empty", "display-name-too-long", "display-name-characters",
            LookInvalid, ModeUnsupported, EndDatePast, PartSetUnknown, MakingHistoryMissing,
            DateUnitNotSecond, CalendarUnknown, LadderUnknown, FileNotReadable,
            FolderPathUnsafe, FolderCharacters, FolderPathTooLong, FolderMissing, FolderNotWritable, FolderUnreadable,
            FolderHasRace, FolderHasPlayers, InstallUnreadable,
            SavePathTooLong, SaveNameUnusable, SaveExists, Frozen,
            SaveNotCreated, SaveNotWritten, FolderNotWritten, StartFailed,
        };

        internal static string With(string token, string detail)
        {
            return string.IsNullOrEmpty(detail) ? token : token + " " + detail;
        }
    }
}
