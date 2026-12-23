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
        private readonly RaceWriteTrail trail;

        private RaceSharedFolder(string root)
        {
            this.root = root;
            trail = new RaceWriteTrail(root);
        }

        /// <summary>Null when <paramref name="path"/> is not an absolute path that is safe to use. Touches no file.</summary>
        internal static RaceSharedFolder Open(string path)
        {
            return RacePathRules.CheckRoot(path) ? new RaceSharedFolder(path) : null;
        }

        /// <summary>
        /// Whether the folder stands, answered at once. Null for one on a network: Windows can hold that
        /// question for many seconds when the other PC does not answer, and Parsek has no thread to ask it
        /// on (design 15.9). The kind of a drive is known without asking the drive itself.
        /// </summary>
        internal static bool? IsThere(string path)
        {
            if (!RacePathRules.CheckRoot(path))
                return false;
            if (IsSeparator(path[0]) && path.Length > 1 && IsSeparator(path[1]))
                return null;
            if (!IsSeparator(path[0]))
            {
                DriveType kind = new DriveInfo(path.Substring(0, 1)).DriveType;
                if (kind == DriveType.Network || kind == DriveType.Unknown)
                    return null;
            }
            return Directory.Exists(path);
        }

        private static bool IsSeparator(char c)
        {
            return c == '/' || c == '\\';
        }

        public bool TryList(string relativeDirectory, int maxEntries, out string[] names, out string reason)
        {
            return RaceFolder.TryListNames(root, relativeDirectory, maxEntries, out names, out reason);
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
            return RaceFolder.TryWriteNewFile(path, bytes, trail, out reason);
        }

        public bool CanWrite(out string reason)
        {
            string frozen;
            if (!RaceFreeze.WritesAllowed(out frozen))
            {
                reason = RaceReadReasons.FrozenPrefix + frozen;
                return false;
            }
            // Ends like a temporary file, which every reader of the folder passes over.
            string path = Path.Combine(root, "parsek-write-test-" + Guid.NewGuid().ToString("N") + FileIOUtils.SafeWriteTempSuffix);
            if (!Directory.Exists(root))
            {
                reason = RaceReadReasons.NotFound;
                return false;
            }
            var test = new RaceWriteTrail(root);
            bool written = RaceFolder.TryWriteNewFile(path, new byte[] { (byte)'\n' }, test, out reason);
            if (!test.Undo() && written)
                reason = RaceReadReasons.CannotDelete;
            return reason == null;
        }

        public bool UndoWrites()
        {
            return trail.Undo();
        }
    }
}
