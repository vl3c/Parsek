using System;
using System.IO;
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadRootCore()
        {
            string save = HighLogic.SaveFolder;
            if (string.IsNullOrEmpty(save))
                return null;
            return Path.Combine(Path.Combine(Path.Combine(Path.Combine(
                KSPUtil.ApplicationRootPath, "saves"), save), "Parsek"), DirectoryName);
        }

        public bool TryRead(string relativePath, int maxBytes, out byte[] bytes, out string reason)
        {
            return TryReadFile(root, relativePath, maxBytes, out bytes, out reason);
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
