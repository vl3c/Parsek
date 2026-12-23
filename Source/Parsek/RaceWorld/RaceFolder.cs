using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The local race directory of one save, <c>saves/&lt;save&gt;/Parsek/Race/</c>. The path is
    /// built here and not taken from <c>RecordingPaths</c>, because RaceWorld names the Recording
    /// module in its loader files only.
    /// </summary>
    internal sealed class RaceFolder : IRaceFolder
    {
        /// <summary>Equal to <c>RaceDirectoryKeep.DirectoryName</c>, which keeps this folder out of every sweep.</summary>
        internal const string DirectoryName = "Race";

        private readonly string root;

        /// <param name="root">The race directory; null when there is none to read, and every read then says so.</param>
        internal RaceFolder(string root)
        {
            this.root = root;
        }

        /// <summary>The loaded save's race directory. Touches no file.</summary>
        internal static RaceFolder ForCurrentSave()
        {
            string root = null;
            try
            {
                root = ReadRootCore();
            }
            catch (Exception ex)
            {
                // Only outside the game (the unit-test host): the live reads below cannot throw there.
                ParsekLog.Verbose("Race", "No local race directory: " + ex.GetType().Name);
            }
            return new RaceFolder(root);
        }

        /// <summary>The race directory inside a save folder. Touches no file.</summary>
        internal static RaceFolder ForSave(string saveDirectory)
        {
            return new RaceFolder(Path.Combine(Path.Combine(saveDirectory, "Parsek"), DirectoryName));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadRootCore()
        {
            string save = HighLogic.SaveFolder;
            if (string.IsNullOrEmpty(save))
                return null;
            return ForSave(Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "saves"), save)).root;
        }

        public bool TryRead(string relativePath, int maxBytes, out byte[] bytes, out string reason)
        {
            return TryReadFile(root, relativePath, maxBytes, out bytes, out reason);
        }

        public bool SafeWriteNew(string relativePath, byte[] bytes, out string reason)
        {
            string path;
            return TryResolve(root, relativePath, out path, out reason)
                && TryWriteNewFile(path, bytes, null, out reason);
        }

        public bool Replace(string relativePath, byte[] bytes, out string reason)
        {
            string path;
            if (!TryResolve(root, relativePath, out path, out reason) || !MayWrite(out reason))
                return false;
            try
            {
                FileIOUtils.SafeWriteBytes(bytes, path, "Race");
            }
            catch (Exception ex)
            {
                reason = ReasonOf(ex);
            }
            return reason == null;
        }

        public void RepairReplace(string relativePath)
        {
            string path;
            if (TryResolve(root, relativePath, out path, out _) && MayWrite(out _))
                FileIOUtils.SweepStaleSafeWriteTemp(path, "Race");
        }

        /// <summary>
        /// The name to read <paramref name="relativePath"/> under when nothing may be written: its own, or
        /// while a cut-off <see cref="Replace"/> has left none there, that of the old file which
        /// <see cref="RepairReplace"/> would put back.
        /// </summary>
        internal string StandingName(string relativePath)
        {
            string path;
            if (!TryResolve(root, relativePath, out path, out _) || File.Exists(path))
                return relativePath;
            string old = FileIOUtils.FindSingleSwapBackup(path);
            return old == null ? relativePath : relativePath + Path.GetFileName(old).Substring(Path.GetFileName(path).Length);
        }

        public bool TryList(string relativeDirectory, int maxEntries, out string[] names, out string reason)
        {
            return TryListNames(root, relativeDirectory, maxEntries, out names, out reason);
        }

        public string PathOf(string relativePath)
        {
            string path;
            return TryResolve(root, relativePath, out path, out _) ? path : null;
        }

        public bool Exists(string relativePath)
        {
            string path;
            return TryResolve(root, relativePath, out path, out _) && File.Exists(path);
        }

        public bool Move(string fromPath, string toPath, out string reason)
        {
            string from, to;
            if (!TryResolve(root, fromPath, out from, out reason) || !TryResolve(root, toPath, out to, out reason)
                || !MayWrite(out reason))
                return false;
            try
            {
                if (File.Exists(to) || Directory.Exists(to))
                {
                    reason = RaceReadReasons.AlreadyExists;
                    return false;
                }
                if (!File.Exists(from))
                {
                    reason = RaceReadReasons.NotFound;
                    return false;
                }
                MakeDirectories(Path.GetDirectoryName(to), null, null);
                File.Move(from, to);
                return true;
            }
            catch (Exception ex)
            {
                reason = ReasonOf(ex);
                return false;
            }
        }

        public bool Delete(string relativePath, out string reason)
        {
            string path;
            if (!TryResolve(root, relativePath, out path, out reason) || !MayWrite(out reason))
                return false;
            if (!RaceWriteTrail.TryDeleteFile(path))
                reason = RaceReadReasons.CannotDelete;
            return reason == null;
        }

        private static bool MayWrite(out string reason)
        {
            string frozen;
            reason = RaceFreeze.WritesAllowed(out frozen) ? null : RaceReadReasons.FrozenPrefix + frozen;
            return reason == null;
        }

        /// <summary>The names in one folder under <paramref name="root"/>, for both race folders.</summary>
        internal static bool TryListNames(string root, string relativeDirectory, int maxEntries, out string[] names, out string reason)
        {
            return TryList(root, relativeDirectory, maxEntries, false, out names, out _, out reason);
        }

        /// <summary>The same with <see cref="RaceArrival.Stamps"/>. Asking for them can cost a look at each file.</summary>
        internal static bool TryListStamped(string root, string relativeDirectory, int maxEntries, out string[] names, out string[] stamps, out string reason)
        {
            return TryList(root, relativeDirectory, maxEntries, true, out names, out stamps, out reason);
        }

        private static bool TryList(string root, string relativeDirectory, int maxEntries, bool withStamps, out string[] names, out string[] stamps, out string reason)
        {
            names = stamps = null;
            string path;
            if (!TryResolve(root, relativeDirectory, out path, out reason))
                return false;
            try
            {
                var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (FileSystemInfo entry in withStamps ? new DirectoryInfo(path).EnumerateFileSystemInfos()
                    : Directory.EnumerateFileSystemEntries(path).Select(p => (FileSystemInfo)new FileInfo(p)))
                {
                    if (found.Count == maxEntries)
                    {
                        reason = RaceReadReasons.TooManyEntries;
                        return false;
                    }
                    found[entry.Name] = withStamps ? StampOf(entry) : "";
                }
                names = found.Keys.ToArray();
                stamps = withStamps ? found.Values.ToArray() : null;
                return true;
            }
            catch (Exception ex)
            {
                reason = ReasonOf(ex);
                return false;
            }
        }

        private static string StampOf(FileSystemInfo entry)
        {
            var file = entry as FileInfo;
            try
            {
                return file == null ? "" : file.Length.ToString(CultureInfo.InvariantCulture) + "-"
                    + file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            }
            catch (IOException)
            {
                // It went away while the folder was gone through. The rest of the folder is still there.
                return "";
            }
        }

        /// <summary>
        /// Writes a file that must not exist yet, for both race folders: a temporary file beside it,
        /// flushed to the disk, then a rename, which the file system refuses when the name is taken
        /// meanwhile. In a shared folder <paramref name="trail"/> does the rename and notes what was made;
        /// null: the save's own folder.
        /// </summary>
        internal static bool TryWriteNewFile(string path, byte[] bytes, RaceWriteTrail trail, out string reason)
        {
            if (!MayWrite(out reason))
                return false;
            // RacePaths.TemporarySuffixLength counts what is added here.
            string temporary = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + FileIOUtils.SafeWriteTempSuffix;
            try
            {
                if (File.Exists(path) || Directory.Exists(path))
                {
                    reason = RaceReadReasons.AlreadyExists;
                    return false;
                }
                MakeDirectories(Path.GetDirectoryName(path), trail?.Directories, trail?.Root);
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (trail != null)
                    trail.Rename(temporary, path, bytes);
                else
                    File.Move(temporary, path);
                reason = null;
                return true;
            }
            catch (Exception ex)
            {
                trail?.AddTemporary(temporary);
                RaceWriteTrail.TryDeleteFile(temporary);
                // A network folder can report a failure for a rename that happened. The bytes hold
                // this race's or player's own id, so the same bytes are this very write.
                RaceFileState there = RaceWriteTrail.Compare(path, bytes);
                reason = there == RaceFileState.Same ? null
                    : there == RaceFileState.Other ? RaceReadReasons.AlreadyExists : ReasonOf(ex);
                return reason == null;
            }
        }

        /// <summary>Makes a folder and the ones above it, or throws.</summary>
        /// <param name="made">Takes the ones it made, outermost first; may be null.</param>
        /// <param name="root">
        /// A shared folder, which is never made itself: where its drive went away it would come back empty,
        /// in another place. Null: every level may be made.
        /// </param>
        internal static void MakeDirectories(string directory, List<string> made, string root)
        {
            if (Directory.Exists(directory))
                return;
            // Above a drive or a network share there is nothing.
            if (string.IsNullOrEmpty(directory))
                throw new IOException("No drive or folder to make it in.");
            MakeDirectories(Path.GetDirectoryName(directory), made, root);
            if (root != null && !Directory.Exists(root))
                throw new IOException("The shared folder is gone.");
            // Noted first: a folder can report a failure for a step that happened.
            made?.Add(directory);
            Directory.CreateDirectory(directory);
        }

        /// <summary>
        /// Reads one file under <paramref name="root"/>, for both race folders. The size is checked
        /// before anything is read and again while reading, because the file can grow in between.
        /// It is opened without a lock: a sync program must be able to replace it meanwhile.
        /// </summary>
        internal static bool TryReadFile(string root, string relativePath, int maxBytes, out byte[] bytes, out string reason)
        {
            bytes = null;
            string path;
            if (!TryResolve(root, relativePath, out path, out reason))
                return false;
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length > maxBytes)
                    {
                        reason = RaceReadReasons.TooLarge;
                        return false;
                    }
                    var buffer = new byte[(int)stream.Length + 1];
                    int total = 0, got;
                    while (total < buffer.Length && (got = stream.Read(buffer, total, buffer.Length - total)) > 0)
                    {
                        total += got;
                        if (total == buffer.Length && total <= maxBytes)
                            Array.Resize(ref buffer, Math.Min(maxBytes + 1, buffer.Length * 2));
                    }
                    if (total > maxBytes)
                    {
                        reason = RaceReadReasons.TooLarge;
                        return false;
                    }
                    Array.Resize(ref buffer, total);
                    bytes = buffer;
                    return true;
                }
            }
            catch (Exception ex)
            {
                reason = ReasonOf(ex);
                return false;
            }
        }

        /// <summary>The absolute path of a file in this folder, for the copy to and from the shared one.</summary>
        internal bool TryResolve(string relativePath, out string path, out string reason)
        {
            return TryResolve(root, relativePath, out path, out reason);
        }

        /// <summary>The absolute path of <paramref name="relativePath"/> when both halves are safe to use.</summary>
        internal static bool TryResolve(string root, string relativePath, out string path, out string reason)
        {
            path = null;
            if (string.IsNullOrEmpty(root))
            {
                reason = RaceReadReasons.NoRoot;
                return false;
            }
            if (!RacePathRules.CheckRelative(relativePath))
            {
                reason = RaceReadReasons.UnsafePath;
                return false;
            }
            path = root;
            foreach (string segment in relativePath.Split('/'))
                path = Path.Combine(path, segment);
            reason = null;
            return true;
        }

        internal static string ReasonOf(Exception ex)
        {
            return ex is FileNotFoundException || ex is DirectoryNotFoundException
                ? RaceReadReasons.NotFound
                : RaceReadReasons.IoPrefix + ex.GetType().Name;
        }
    }
}
