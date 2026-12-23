using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Which shared file each version of a recording became, with the file's proof
    /// (<c>own/index.cfg</c>, design 6.3), so that nothing is derived or hashed twice. It only ever
    /// speaks of files that are there (<see cref="KeepOnly"/>), and losing it costs time and nothing
    /// else: a file derived again has the same name.
    /// </summary>
    internal sealed class OwnMirrorIndex
    {
        /// <summary>
        /// Raised by a change that derives other bytes from the same recording: an index of another
        /// number is not used.
        /// </summary>
        internal const int Version = 1;

        private const string KeyVersion = "indexVersion";
        private const string NodeFile = "FILE";
        private const string KeyFrom = "from";
        private const string KeyCopiedOut = "copiedOut";
        internal const string ReasonOtherVersion = "other-version";

        private sealed class Entry
        {
            internal RaceFileName File;
            internal string Proof;
            internal string From;
        }

        private readonly Dictionary<string, Entry> byName = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Dictionary<string, Entry> bySource = new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>
        /// The names of the files that were seen whole in the shared folder: standings, flights' files and
        /// tree files. No two kinds share a name. One that is gone there since stays noted; whether it is
        /// there now, the folder's listing says.
        /// </summary>
        private readonly HashSet<string> copiedOut = new HashSet<string>(StringComparer.Ordinal);

        internal int Count => byName.Count;

        internal bool IsCopiedOut(string name)
        {
            return copiedOut.Contains(name);
        }

        /// <summary>True when it was not noted yet.</summary>
        internal bool NoteCopiedOut(string name)
        {
            return RaceFileNames.TryParse(name, out _, out _) && copiedOut.Add(name);
        }

        /// <summary>The proof of one of the flights' files; null when it is not known.</summary>
        internal string ProofOf(string name)
        {
            Entry entry;
            return byName.TryGetValue(name, out entry) ? entry.Proof : null;
        }

        /// <summary>The shared file made from one version of a recording's file; false when there is none.</summary>
        internal bool TryFind(string id, string from, out string hash, out string proof)
        {
            Entry entry;
            bool found = bySource.TryGetValue(SourceKey(id, from), out entry);
            hash = found ? entry.File.Hash : null;
            proof = found ? entry.Proof : null;
            return found;
        }

        internal void Add(string name, string proof, string from)
        {
            RaceFileName file;
            string ignored;
            if (!RaceFileNames.TryParse(name, out file, out ignored) || !RaceHash.IsProof256(proof) || string.IsNullOrEmpty(from))
                return;
            // The save's file can change where the shared one does not: it holds a save counter.
            Remove(name);
            var entry = new Entry { File = file, Proof = proof, From = from };
            byName[name] = entry;
            bySource[SourceKey(file.Id, from)] = entry;
        }

        private void Remove(string name)
        {
            Entry entry, found;
            if (!byName.TryGetValue(name, out entry))
                return;
            byName.Remove(name);
            string source = SourceKey(entry.File.Id, entry.From);
            if (bySource.TryGetValue(source, out found) && found == entry)
                bySource.Remove(source);
        }

        /// <summary>Forgets every file that is not in <paramref name="present"/>.</summary>
        internal void KeepOnly(ICollection<string> present)
        {
            foreach (string name in new List<string>(byName.Keys))
            {
                if (!present.Contains(name))
                    Remove(name);
            }
        }

        /// <summary>Adds what the file says. A row that does not read costs deriving its file again.</summary>
        internal bool TryRead(byte[] bytes, out string reason)
        {
            ConfigNode node;
            int version;
            if (!RaceCfgText.TryParse(bytes, StandingCodec.MaxLines, out node, out reason)
                || !RaceLinkCodec.TryReadInt(node, KeyVersion, out version, out reason))
                return false;
            if (version != Version)
            {
                reason = ReasonOtherVersion;
                return false;
            }
            foreach (ConfigNode row in node.GetNodes(NodeFile))
                Add(row.GetValue(StandingCodec.KeyName) ?? "", row.GetValue(StandingCodec.KeyProof), row.GetValue(KeyFrom));
            foreach (string name in node.GetValues(KeyCopiedOut))
                NoteCopiedOut(name);
            return true;
        }

        internal bool TryWrite(out byte[] bytes, out string reason)
        {
            var node = new ConfigNode();
            node.AddValue(KeyVersion, Version.ToString(CultureInfo.InvariantCulture));
            var names = new List<string>(copiedOut);
            names.Sort(StringComparer.Ordinal);
            foreach (string name in names)
                node.AddValue(KeyCopiedOut, name);
            names = new List<string>(byName.Keys);
            names.Sort(StringComparer.Ordinal);
            foreach (string name in names)
            {
                ConfigNode row = node.AddNode(NodeFile);
                row.AddValue(StandingCodec.KeyName, name);
                row.AddValue(StandingCodec.KeyProof, byName[name].Proof);
                row.AddValue(KeyFrom, byName[name].From);
            }
            return RaceCfgText.TryFormat(node, StandingCodec.MaxBytes, StandingCodec.MaxLines, out bytes, out reason);
        }

        private static string SourceKey(string id, string from)
        {
            return id + "/" + from;
        }
    }
}
