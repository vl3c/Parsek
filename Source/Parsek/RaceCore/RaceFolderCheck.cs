namespace Parsek
{
    /// <summary>
    /// The checks of a shared folder before a race is made in it or joined there (design 7.2, 6.3).
    ///
    /// <para>The lengths are upper bounds of the exchange layout (design 4.1) with a recording id of
    /// 36 characters, a 16-character hash, the longest payload suffix and a temporary file's own
    /// suffix. R3E-01 replaces them with the lengths its file names really have.</para>
    /// </summary>
    internal static class RaceFolderCheck
    {
        /// <summary>Windows allows 259 characters, 247 for a folder; the rest is left for sync programs' own suffixes.</summary>
        internal const int MaxPathLength = 250;

        /// <summary><c>/players/&lt;id&gt;/payload/&lt;recording id&gt;.&lt;hash&gt;_ghost.craft</c> and a temporary suffix.</summary>
        internal const int LongestSharedPath = 132;

        /// <summary><c>/Parsek/Race/rivals/&lt;short id&gt;/payload/</c> and the same file name.</summary>
        internal const int LongestLocalPath = 118;

        /// <summary>A race save's name is never cut shorter than this; a KSP folder too deep for it is refused.</summary>
        internal const int MinSaveNameLength = 24;

        internal const int MaxSaveNameLength = 80;

        /// <summary>Null when a race may be made in the folder, else why not. Writes and removes one small test file.</summary>
        internal static string CheckForCreate(IRaceSharedFolder shared, int rootLength)
        {
            return CheckUsable(shared, rootLength) ?? CheckHoldsNoRace(shared);
        }

        /// <summary>Null when a race's files can be written in the folder, else why not. Writes and removes one small test file.</summary>
        internal static string CheckUsable(IRaceSharedFolder shared, int rootLength)
        {
            if (rootLength + LongestSharedPath > MaxPathLength)
                return RaceSetupReasons.FolderPathTooLong;
            string reason;
            if (shared.CanWrite(out reason))
                return null;
            return reason == RaceReadReasons.NotFound
                ? RaceSetupReasons.FolderMissing
                : RaceSetupReasons.With(RaceSetupReasons.FolderNotWritable, reason);
        }

        /// <summary>Null when the folder holds no race file and no player, else why it is somebody's already.</summary>
        internal static string CheckHoldsNoRace(IRaceSharedFolder shared)
        {
            string reason;
            // A race file that is there and does not read is still somebody's race.
            byte[] bytes;
            if (shared.TryRead(RaceManifestCodec.RaceFileName, RaceCfgText.MaxBytes, out bytes, out reason)
                || reason == RaceReadReasons.TooLarge)
                return RaceSetupReasons.FolderHasRace;
            if (reason != RaceReadReasons.NotFound)
                return RaceSetupReasons.With(RaceSetupReasons.FolderUnreadable, reason);
            string[] names;
            if (shared.TryList(RacePlayerFolders.DirectoryName, RacePlayerFolders.MaxEntries, out names, out reason))
                return System.Array.Exists(names, RaceIds.IsPlayerId) ? RaceSetupReasons.FolderHasPlayers : null;
            return reason == RaceReadReasons.NotFound
                ? null
                : RaceSetupReasons.With(RaceSetupReasons.FolderUnreadable, reason);
        }

        /// <summary>
        /// The longest name a save may have under a <c>saves</c> folder whose path has
        /// <paramref name="savesRootLength"/> characters; below <see cref="MinSaveNameLength"/> when
        /// no usable one fits.
        /// </summary>
        internal static int SaveNameBudget(int savesRootLength)
        {
            return System.Math.Min(MaxSaveNameLength, MaxPathLength - LongestLocalPath - savesRootLength - 1);
        }
    }
}
