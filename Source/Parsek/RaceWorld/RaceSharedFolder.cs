using System;
using System.Collections.Generic;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// The shared folder on the main thread (design 15.9's fallback form). Its root comes from
    /// <c>local.cfg</c>, so <see cref="Open"/> is the only way in and checks it.
    /// </summary>
    internal sealed class RaceSharedFolder : IRaceSharedFolder
    {
        private readonly string root;

        // What this object put in the folder, for UndoWrites.
        private readonly List<string> writtenFiles = new List<string>();
        private readonly List<string> madeDirectories = new List<string>();

        private RaceSharedFolder(string root)
        {
            this.root = root;
        }

        /// <summary>Null when <paramref name="path"/> is not an absolute path that is safe to use. Touches no file.</summary>
        internal static RaceSharedFolder Open(string path)
        {
            return RacePathRules.CheckRoot(path) ? new RaceSharedFolder(path) : null;
        }

        public bool TryList(string relativeDirectory, int maxEntries, out string[] names, out string reason)
        {
            names = null;
            string path;
            if (!RaceFolder.TryResolve(root, relativeDirectory, out path, out reason))
                return false;
            try
            {
                var found = new List<string>();
                foreach (string entry in Directory.EnumerateFileSystemEntries(path))
                {
                    if (found.Count == maxEntries)
                    {
                        reason = RaceReadReasons.TooManyEntries;
                        return false;
                    }
                    found.Add(Path.GetFileName(entry));
                }
                found.Sort(StringComparer.Ordinal);
                names = found.ToArray();
                return true;
            }
            catch (Exception ex)
            {
                reason = RaceFolder.ReasonOf(ex);
                return false;
            }
        }

        public bool TryRead(string relativePath, int maxBytes, out byte[] bytes, out string reason)
        {
            return RaceFolder.TryReadFile(root, relativePath, maxBytes, out bytes, out reason);
        }

        public bool SafeWriteNew(string relativePath, byte[] bytes, out string reason)
        {
            string path;
            if (!RaceFolder.TryResolve(root, relativePath, out path, out reason))
                return false;
            // A folder that went away (an unplugged drive) must not come back as an empty one.
            if (!Directory.Exists(root))
            {
                reason = RaceReadReasons.NotFound;
                return false;
            }
            if (!RaceFolder.TryWriteNewFile(path, bytes, madeDirectories, out reason))
                return false;
            writtenFiles.Add(path);
            return true;
        }

        public bool CanWrite(out string reason)
        {
            // Ends like a temporary file, which every reader of the folder passes over.
            string path = Path.Combine(root, "parsek-write-test-" + Guid.NewGuid().ToString("N") + FileIOUtils.SafeWriteTempSuffix);
            if (!Directory.Exists(root))
            {
                reason = RaceReadReasons.NotFound;
                return false;
            }
            if (!RaceFolder.TryWriteNewFile(path, new byte[] { (byte)'\n' }, null, out reason))
                return false;
            if (!RaceFolder.TryDeleteFile(path))
                reason = RaceReadReasons.CannotDelete;
            return reason == null;
        }

        public bool UndoWrites()
        {
            if (!RaceFreeze.WritesAllowed(out _))
                return writtenFiles.Count == 0;
            bool clean = true;
            foreach (string path in writtenFiles)
                clean &= RaceFolder.TryDeleteFile(path);
            for (int i = madeDirectories.Count - 1; i >= 0; i--)
            {
                try
                {
                    Directory.Delete(madeDirectories[i], false);
                }
                catch (Exception ex)
                {
                    // Another player's files may have arrived in players/ meanwhile: they stay.
                    ParsekLog.Verbose("Race", "A shared folder made here stays: " + ex.GetType().Name);
                }
            }
            writtenFiles.Clear();
            madeDirectories.Clear();
            return clean;
        }
    }
}
