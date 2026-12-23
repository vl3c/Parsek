namespace Parsek
{
    /// <summary>
    /// The LOCAL race directory beside the save, <c>Parsek/Race/</c> (design 15.3): the only race
    /// files the game reads on its own. Paths are relative, <c>/</c>-separated, and an
    /// implementation refuses one <see cref="RacePathRules.CheckRelative"/> refuses. No member
    /// throws. A write, a move and a removal ask <see cref="RaceFreeze"/> first.
    /// </summary>
    internal interface IRaceFolder
    {
        /// <summary>
        /// Reads a whole file of at most <paramref name="maxBytes"/>. False with a reason of
        /// <see cref="RaceReadReasons"/> otherwise, and <paramref name="bytes"/> is then null.
        /// </summary>
        bool TryRead(string relativePath, int maxBytes, out byte[] bytes, out string reason);

        /// <summary>
        /// Writes a file that is not there yet, whole or not at all (a temporary file, then a
        /// rename), making its folders. False with a reason of <see cref="RaceReadReasons"/>
        /// otherwise; a file already there is never touched
        /// (<see cref="RaceReadReasons.AlreadyExists"/>).
        /// </summary>
        bool SafeWriteNew(string relativePath, byte[] bytes, out string reason);

        /// <summary>
        /// Writes a file whole in the place of the one that is there, if any: its reader finds the old
        /// one or the new one. For this PC's own notes alone.
        /// </summary>
        bool Replace(string relativePath, byte[] bytes, out string reason);

        /// <summary>
        /// Puts back the old file that a <see cref="Replace"/> cut off half way has left aside, and
        /// removes what else it left. Asked before the file is read; does nothing while no file may
        /// be written.
        /// </summary>
        void RepairReplace(string relativePath);

        /// <summary>
        /// The names (no paths) of every file and folder directly in <paramref name="relativeDirectory"/>,
        /// sorted ordinally. False with a reason when it cannot be listed or holds more than
        /// <paramref name="maxEntries"/>.
        /// </summary>
        bool TryList(string relativeDirectory, int maxEntries, out string[] names, out string reason);

        /// <summary>
        /// Where the file is on the disk, for a reader that opens it itself; null when there is no such
        /// place. The file need not be there.
        /// </summary>
        string PathOf(string relativePath);

        /// <summary>Whether a file of that name is there. False too when it cannot be asked.</summary>
        bool Exists(string relativePath);

        /// <summary>
        /// Moves a file to a name that is not taken, making its folders. False with a reason
        /// otherwise, and the file is then where it was.
        /// </summary>
        bool Move(string fromPath, string toPath, out string reason);

        /// <summary>Removes a file; one that is not there is removed already.</summary>
        bool Delete(string relativePath, out string reason);
    }

    /// <summary>
    /// The race's SHARED folder, read directly on the main thread. Any other player's sync program
    /// writes there, so a read may stall and any content may be half there or not ours. Only the
    /// setup dialog and the automation seam use it (design 15.9), never a load or a tick, which go
    /// through <see cref="IRaceTransport"/>. Same path and no-throw rules as <see cref="IRaceFolder"/>.
    /// </summary>
    internal interface IRaceSharedFolder
    {
        /// <summary><see cref="IRaceFolder.TryList"/>.</summary>
        bool TryList(string relativeDirectory, int maxEntries, out string[] names, out string reason);

        bool TryRead(string relativePath, int maxBytes, out byte[] bytes, out string reason);

        /// <summary><see cref="IRaceFolder.SafeWriteNew"/>, in the shared folder; the folder itself is never made.</summary>
        bool SafeWriteNew(string relativePath, byte[] bytes, out string reason);

        /// <summary>
        /// Whether a file can be written and removed directly in the folder, by doing it once.
        /// <see cref="RaceReadReasons.NotFound"/>: there is no such folder.
        /// </summary>
        bool CanWrite(out string reason);

        /// <summary>
        /// Removes the files this object wrote and the folders it made for them, if they are empty.
        /// Nothing else is ever removed. False when something of its own is still there, or the folder
        /// is out of reach so that nobody can tell; asked again, it goes on from there.
        /// </summary>
        bool UndoWrites();
    }

    /// <summary>Why a race file or folder could not be read or written; one plain token each.</summary>
    internal static class RaceReadReasons
    {
        internal const string NoRoot = "no-root";
        internal const string UnsafePath = "unsafe-path";
        internal const string NotFound = "not-found";
        internal const string TooLarge = "too-large";
        internal const string TooManyEntries = "too-many-entries";
        internal const string AlreadyExists = "already-exists";
        internal const string CannotDelete = "cannot-delete";
        /// <summary>The shared folder itself is not there: a drive that is not plugged in, a network that is down.</summary>
        internal const string Offline = "offline";
        /// <summary>The file does not have the bytes it was asked for by.</summary>
        internal const string OtherBytes = "other-bytes";
        /// <summary>Only the file's name is on this PC, so it was not opened.</summary>
        internal const string KeptOnline = "kept-online";
        /// <summary>Followed by the reason of <see cref="RaceFreeze"/>.</summary>
        internal const string FrozenPrefix = "frozen:";
        /// <summary>Followed by the exception's type name.</summary>
        internal const string IoPrefix = "io:";
    }

    /// <summary>
    /// The pure path checks in front of every race file access. A race path is built from names
    /// other players' files carry, so each segment passes <see cref="SafeFileId"/>, whose fixed
    /// character set answers the same on every system.
    /// </summary>
    internal static class RacePathRules
    {
        private static readonly char[] Separators = { '/', '\\' };

        /// <summary>True for a relative, <c>/</c>-separated path that cannot leave its root.</summary>
        internal static bool CheckRelative(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath))
                return false;
            foreach (string segment in relativePath.Split('/'))
            {
                if (!IsSafeSegment(segment))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// True for a shared folder's location as a player types it: absolute (a drive, a network
        /// share, or a Unix path) with no segment that climbs or that a file system refuses, and no
        /// brace: local.cfg holds the path, and <see cref="RaceCfgText"/> refuses the whole file for
        /// one. This is about the text only; whether the folder exists is asked when it is read.
        /// </summary>
        internal static bool CheckRoot(string path)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf('{') >= 0 || path.IndexOf('}') >= 0)
                return false;
            string rest;
            if (path[0] == '/' || path.StartsWith("\\\\", System.StringComparison.Ordinal))
                rest = path;
            else if (path.Length >= 3 && IsDriveLetter(path[0]) && path[1] == ':'
                && (path[2] == '/' || path[2] == '\\'))
                rest = path.Substring(3);
            else
                return false;
            foreach (string segment in rest.Split(Separators))
            {
                if (segment.Length > 0 && !IsSafeSegment(segment))
                    return false;
            }
            return true;
        }

        private static bool IsSafeSegment(string segment)
        {
            return segment != "." && SafeFileId.Check(segment) == SafeFileIdVerdict.Ok;
        }

        private static bool IsDriveLetter(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        }
    }
}
