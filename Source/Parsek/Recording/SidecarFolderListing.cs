using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Parsek
{
    /// <summary>
    /// One listing of the recordings folder: the length and write time of every trajectory and
    /// snapshot file, read in one pass over the directory instead of one question per file (todo
    /// SAVE-FREEZE-MANY-RECORDINGS). Windows only, because .NET Framework and Unity's mono return
    /// names without lengths and times; elsewhere, and on any failure, there is no listing and the
    /// caller asks each file.
    /// <para>A listing only confirms: a save trusts it when it agrees with a
    /// <see cref="SidecarVerifiedStamps"/> stamp, and asks the file itself when it does not. Windows
    /// updates a directory entry when the writer closes the file, so a file another program still
    /// has open for writing can read as unchanged here; the next save sees it.</para>
    /// </summary>
    internal sealed class SidecarFolderListing
    {
        private readonly string folderPrefix;
        private readonly Dictionary<string, SidecarVerifiedStamps.FileState> files;

        internal SidecarFolderListing(
            string folder, Dictionary<string, SidecarVerifiedStamps.FileState> filesByName)
        {
            folderPrefix = folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            files = filesByName;
        }

        internal int Count => files.Count;

        /// <summary>
        /// The file's state from the listing; false when <paramref name="path"/> is not a file of
        /// the listed folder. A file the folder does not hold reads as absent, like
        /// <see cref="SidecarVerifiedStamps.ReadFileState"/> reads it.
        /// </summary>
        internal bool TryGetState(string path, out SidecarVerifiedStamps.FileState state)
        {
            state = default(SidecarVerifiedStamps.FileState);
            if (string.IsNullOrEmpty(path)
                || !path.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase)
                || path.IndexOfAny(Separators, folderPrefix.Length) >= 0
                || !IsListedKind(path))
                return false;
            files.TryGetValue(path.Substring(folderPrefix.Length), out state);
            return true;
        }

        private static readonly char[] Separators = { '\\', '/' };

        private static bool IsListedKind(string name)
        {
            return name.EndsWith(".prec", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".craft", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Lists <paramref name="folder"/>, or returns null when it cannot.</summary>
        internal static SidecarFolderListing TryRead(string folder)
        {
            if (string.IsNullOrEmpty(folder) || Environment.OSVersion.Platform != PlatformID.Win32NT)
                return null;
            try
            {
                var found = new Dictionary<string, SidecarVerifiedStamps.FileState>(
                    2048, StringComparer.OrdinalIgnoreCase);
                return Native.AddMatches(folder, "*.prec", found) && Native.AddMatches(folder, "*.craft", found)
                    ? new SidecarFolderListing(folder, found)
                    : null;
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("RecordingStore", "sidecar-folder-listing-failed",
                    $"Recordings folder not listed, each file is asked instead: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        // Kept in a nested type so no other platform resolves kernel32.
        private static class Native
        {
            private const int ErrorFileNotFound = 2;
            private const int ErrorNoMoreFiles = 18;
            private const int FindExInfoBasic = 1;
            private const int FindExSearchNameMatch = 0;
            private const int FindFirstExLargeFetch = 2;
            private const uint AttributeDirectory = 0x10;
            private const uint AttributeReparsePoint = 0x400;
            private static readonly IntPtr InvalidHandle = new IntPtr(-1);

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            private struct FindData
            {
                public uint Attributes;
                public uint CreationLow, CreationHigh;
                public uint AccessLow, AccessHigh;
                public uint WriteLow, WriteHigh;
                public uint SizeHigh, SizeLow;
                public uint Reserved0, Reserved1;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
                public string Name;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
                public string ShortName;
            }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "FindFirstFileExW")]
            private static extern IntPtr FindFirstFileEx(
                string pattern, int infoLevel, out FindData data, int searchOp, IntPtr filter, int flags);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "FindNextFileW")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool FindNextFile(IntPtr handle, out FindData data);

            [DllImport("kernel32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool FindClose(IntPtr handle);

            internal static bool AddMatches(
                string folder, string pattern, Dictionary<string, SidecarVerifiedStamps.FileState> found)
            {
                IntPtr handle = FindFirstFileEx(Path.Combine(folder, pattern), FindExInfoBasic,
                    out FindData data, FindExSearchNameMatch, IntPtr.Zero, FindFirstExLargeFetch);
                if (handle == InvalidHandle)
                    return Marshal.GetLastWin32Error() == ErrorFileNotFound;
                try
                {
                    do
                    {
                        // A link's entry holds the link's own length and time, not its target's.
                        if ((data.Attributes & AttributeReparsePoint) != 0)
                            return false;
                        if ((data.Attributes & AttributeDirectory) == 0)
                            found[data.Name] = new SidecarVerifiedStamps.FileState
                            {
                                Exists = true,
                                Length = ((long)data.SizeHigh << 32) | data.SizeLow,
                                WriteTicksUtc = DateTime.FromFileTimeUtc(
                                    ((long)data.WriteHigh << 32) | data.WriteLow).Ticks,
                            };
                    }
                    while (FindNextFile(handle, out data));
                    return Marshal.GetLastWin32Error() == ErrorNoMoreFiles;
                }
                finally
                {
                    FindClose(handle);
                }
            }
        }
    }
}
