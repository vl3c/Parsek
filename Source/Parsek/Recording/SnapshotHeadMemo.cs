using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What this process last wrote to each snapshot file, so a save whose snapshot did not change
    /// leaves the file alone (todo SAVE-FREEZE-MANY-RECORDINGS): a flight in progress rewrites its
    /// recording on every save, and its snapshots are mostly the same. The snapshots' readable
    /// <c>.txt</c> copies have entries of their own. An entry answers only while
    /// the file still has the length and write time that write left.
    /// </summary>
    internal static class SnapshotHeadMemo
    {
        private struct Entry
        {
            public string PayloadHash;
            public int PayloadLength;
            public string FileHash;
            public SidecarVerifiedStamps.FileState State;
        }

        private static readonly Dictionary<string, Entry> entries =
            new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>
        /// True when the file at <paramref name="path"/> already holds this payload;
        /// <paramref name="fileHash"/> is then the hash of the file's bytes.
        /// </summary>
        internal static bool Holds(string path, string payloadHash, int payloadLength, out string fileHash)
        {
            fileHash = null;
            if (string.IsNullOrEmpty(path) || !entries.TryGetValue(path, out Entry held)
                || held.PayloadLength != payloadLength
                || !string.Equals(held.PayloadHash, payloadHash, StringComparison.Ordinal)
                || !held.State.Exists
                || !held.State.SameAs(SidecarVerifiedStamps.ReadFileState(path)))
                return false;
            fileHash = held.FileHash;
            return true;
        }

        /// <summary>Remembers a write that just landed at <paramref name="path"/>.</summary>
        internal static void Remember(string path, string payloadHash, int payloadLength, string fileHash)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(fileHash))
                return;
            entries[path] = new Entry
            {
                PayloadHash = payloadHash,
                PayloadLength = payloadLength,
                FileHash = fileHash,
                State = SidecarVerifiedStamps.ReadFileState(path),
            };
        }

        internal static void Clear()
        {
            entries.Clear();
        }
    }
}
