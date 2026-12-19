using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Parsek.Tests
{
    /// <summary>
    /// Read-once cache for the repository's own source text, shared by the source-text gates.
    /// A file under <c>Source/Parsek/</c> or <c>scripts/</c> is read from disk once per test
    /// process and the same string is handed to every later caller; any other path (a temp
    /// file, a test's own output, the build directory) is read straight from disk every time,
    /// because a test may write such a file and read it back. Production source does not
    /// change while the suite runs, so a cached text is the text on disk.
    /// Thread-safe: classes outside the Sequential collection run in parallel on Windows.
    /// </summary>
    internal static class SourceTextCache
    {
        private static readonly ConcurrentDictionary<string, string> Texts =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        private static readonly ConcurrentDictionary<string, string[]> Lines =
            new ConcurrentDictionary<string, string[]>(StringComparer.Ordinal);

        private static readonly string[] CachedRoots = BuildCachedRoots();

        private static string[] BuildCachedRoots()
        {
            string repo = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return new[]
            {
                Path.Combine(repo, "Source", "Parsek") + Path.DirectorySeparatorChar,
                Path.Combine(repo, "scripts") + Path.DirectorySeparatorChar,
            };
        }

        /// <summary>Whether <paramref name="fullPath"/> is repository source the cache may hold
        /// (under Source/Parsek/ or scripts/, and not in a build output folder).</summary>
        internal static bool IsCacheable(string fullPath)
        {
            StringComparison cmp = Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            foreach (string root in CachedRoots)
            {
                if (!fullPath.StartsWith(root, cmp)) continue;
                string rel = fullPath.Substring(root.Length).Replace('\\', '/');
                return !(rel.StartsWith("bin/", StringComparison.Ordinal) || rel.StartsWith("obj/", StringComparison.Ordinal));
            }
            return false;
        }

        /// <summary><see cref="File.ReadAllText(string)"/>, read once per process for repository
        /// source. The returned string is shared (strings are immutable).</summary>
        internal static string ReadAllText(string path)
        {
            string full = Path.GetFullPath(path);
            if (!IsCacheable(full)) return File.ReadAllText(path);
            return Texts.GetOrAdd(full, p => File.ReadAllText(p));
        }

        private static readonly ConcurrentDictionary<string, string> Joins =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// <c>string.Join(separator, paths.Select(ReadAllText))</c>, with the same joined
        /// instance handed back for the same paths when every one is cacheable, so the
        /// identity-keyed caches of the text scanners (<see cref="SourceScanText"/>) hit for a
        /// reader that joins a partial class's files.
        /// </summary>
        internal static string ReadJoined(IEnumerable<string> paths, string separator)
        {
            var full = new List<string>();
            foreach (string path in paths) full.Add(Path.GetFullPath(path));
            foreach (string p in full)
                if (!IsCacheable(p)) return string.Join(separator, full.Select(ReadAllText));
            string key = separator + "\0" + string.Join("\0", full);
            return Joins.GetOrAdd(key, _ => string.Join(separator, full.Select(ReadAllText)));
        }

        /// <summary><see cref="File.ReadAllLines(string)"/>, read once per process for repository
        /// source. Each call returns a fresh copy of the array, so one caller cannot change
        /// what another reads.</summary>
        internal static string[] ReadAllLines(string path)
        {
            string full = Path.GetFullPath(path);
            if (!IsCacheable(full)) return File.ReadAllLines(path);
            return (string[])Lines.GetOrAdd(full, p => File.ReadAllLines(p)).Clone();
        }
    }
}
