using System;
using System.Globalization;

namespace Parsek
{
    internal enum RaceFileKind
    {
        /// <summary>Not a file of the exchange.</summary>
        None,
        /// <summary><c>000005.pstd</c></summary>
        Standing,
        /// <summary><c>&lt;recording id&gt;.&lt;hash&gt;.prec</c></summary>
        Trajectory,
        /// <summary><c>&lt;recording id&gt;.&lt;hash&gt;_ghost.craft</c></summary>
        Ghost,
        /// <summary><c>&lt;tree id&gt;.&lt;hash&gt;.cfg</c>, in the folder <c>trees</c></summary>
        Tree,
    }

    /// <summary>A file name of the exchange, taken apart.</summary>
    internal struct RaceFileName
    {
        internal RaceFileKind FileKind;
        /// <summary>The share number of a standing; 0 for the other kinds.</summary>
        internal int Seq;
        internal string Id;
        internal string Hash;
    }

    /// <summary>
    /// The strict grammar of the names in a player's folder (design 4.1, 6.3). One file has exactly
    /// one name: a standing's number has six digits, and more only when it needs them. Everything
    /// else a folder holds is passed over with a reason: sync programs add copies, and Parsek's own
    /// writes and stock file tools leave temporary names behind.
    /// </summary>
    internal static class RaceFileNames
    {
        internal const string StandingSuffix = ".pstd";
        internal const string TrajectorySuffix = ".prec";
        internal const string GhostSuffix = "_ghost.craft";
        internal const string TreeSuffix = ".cfg";
        /// <summary>What a copy between the two folders ends in until it is whole.</summary>
        internal const string PartSuffix = ".parsek-part";

        /// <summary>Parsek's ids have 32 or 36 characters. Without a limit no path length could be promised.</summary>
        internal const int MaxIdLength = 40;
        internal const int MaxSeq = 999999999;

        internal const string IgnoredConflictCopy = "conflict-copy";
        internal const string IgnoredTemporary = "temp";
        internal const string IgnoredUnknown = "unknown";

        internal static string Standing(int seq)
        {
            return seq.ToString("D6", CultureInfo.InvariantCulture) + StandingSuffix;
        }

        internal static string Payload(string id, string hash, string suffix)
        {
            return id + "." + hash + suffix;
        }

        /// <summary>False with one of the <c>Ignored</c> reasons when <paramref name="name"/> is no file of the exchange.</summary>
        internal static bool TryParse(string name, out RaceFileName file, out string ignored)
        {
            ignored = null;
            if (TryParseStanding(name, out file)
                || TryParsePayload(name, TrajectorySuffix, RaceFileKind.Trajectory, out file)
                || TryParsePayload(name, GhostSuffix, RaceFileKind.Ghost, out file)
                || TryParsePayload(name, TreeSuffix, RaceFileKind.Tree, out file))
                return true;
            if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase)
                || name.IndexOf(".bak.", StringComparison.OrdinalIgnoreCase) >= 0)
                ignored = IgnoredTemporary;
            else if (name.IndexOf(" (", StringComparison.Ordinal) >= 0
                || name.IndexOf("conflict", StringComparison.OrdinalIgnoreCase) >= 0)
                ignored = IgnoredConflictCopy;
            else
                ignored = IgnoredUnknown;
            return false;
        }

        /// <summary>
        /// Whether an id from a shared file may become a file name on this PC. Stricter than
        /// <see cref="SafeFileId"/>, which guards the player's own save and passes names Windows
        /// cannot create (<c>NUL</c>) or silently changes (a dot or blank at the end).
        /// </summary>
        internal static bool IsSafeSharedId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > MaxIdLength)
                return false;
            foreach (char c in id)
            {
                if (!(c >= 'a' && c <= 'z') && !(c >= 'A' && c <= 'Z') && !IsDigit(c) && c != '_' && c != '-')
                    return false;
            }
            return !IsWindowsDevice(id.ToLowerInvariant());
        }

        private static bool IsWindowsDevice(string lower)
        {
            return lower == "con" || lower == "prn" || lower == "aux" || lower == "nul"
                || (lower.Length == 4 && IsDigit(lower[3])
                    && (lower.StartsWith("com", StringComparison.Ordinal) || lower.StartsWith("lpt", StringComparison.Ordinal)));
        }

        private static bool TryParseStanding(string name, out RaceFileName file)
        {
            file = default(RaceFileName);
            int digits = name.Length - StandingSuffix.Length;
            int seq = 0;
            if (digits < 1 || digits > 9)
                return false;
            for (int i = 0; i < digits; i++)
            {
                if (!IsDigit(name[i]))
                    return false;
                seq = seq * 10 + (name[i] - '0');
            }
            if (seq == 0 || name != Standing(seq))
                return false;
            file.FileKind = RaceFileKind.Standing;
            file.Seq = seq;
            return true;
        }

        private static bool TryParsePayload(string name, string suffix, RaceFileKind kind, out RaceFileName file)
        {
            file = default(RaceFileName);
            int dot = name.IndexOf('.');
            if (dot < 0 || name.Length != dot + 1 + RaceHash.NameLength + suffix.Length
                || !name.EndsWith(suffix, StringComparison.Ordinal))
                return false;
            string id = name.Substring(0, dot);
            string hash = name.Substring(dot + 1, RaceHash.NameLength);
            if (!IsSafeSharedId(id) || !RaceHash.IsName64(hash))
                return false;
            file.FileKind = kind;
            file.Id = id;
            file.Hash = hash;
            return true;
        }

        private static bool IsDigit(char c)
        {
            return c >= '0' && c <= '9';
        }
    }
}
