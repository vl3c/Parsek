using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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
        /// on (design 15.9). A drive letter of a network folder is known from Windows' own table.
        /// </summary>
        internal static bool? IsThere(string path)
        {
            return IsThere(path, KindOfDrive);
        }

        /// <param name="kindOfDrive"><see cref="KindOfDrive"/>, or a test's own.</param>
        internal static bool? IsThere(string path, Func<char, uint> kindOfDrive)
        {
            if (!RacePathRules.CheckRoot(path))
                return false;
            if (IsSeparator(path[0]) && path.Length > 1 && IsSeparator(path[1]))
                return null;
            if (!IsSeparator(path[0]))
            {
                switch (kindOfDrive(path[0]))
                {
                    case DriveNoRoot:
                        return false;
                    case DriveUnknown:
                    case DriveRemote:
                        return null;
                }
            }
            return Directory.Exists(path);
        }

        // GetDriveTypeW's answers.
        internal const uint DriveUnknown = 0, DriveNoRoot = 1, DriveFixed = 3, DriveRemote = 4;

        /// <summary>
        /// What Windows says this one letter is; <see cref="DriveNoRoot"/> for a letter nothing has. Not
        /// <c>DriveInfo</c>: Mono's asks every drive of the PC for its format first, also those of a PC that
        /// is off, and throws for a letter nothing has. Outside Windows no path has a letter.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static uint KindOfDrive(char letter)
        {
            return Environment.OSVersion.Platform == PlatformID.Win32NT ? GetDriveTypeW(letter + ":\\") : DriveFixed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint GetDriveTypeW(string root);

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
