using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Which shared file each version of a recording became, with the file's proof
    /// (<c>own/index.cfg</c>, design 6.3), so that nothing is derived or hashed twice. It only ever
    /// speaks of files that are there (<see cref="KeepOnly"/>), and losing that costs time and nothing
    /// else: a file derived again has the same name.
    ///
    /// <para>It also holds what the deleted standings said (<see cref="History"/>). Without it an older save
    /// from their time would look like one that was played on.</para>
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
        private const string KeyUnkept = "unkeptSince";
        private const string KeyAwaited = "historyAwaitedSince";
        private const string KeyRight = "rightAt";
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

        /// <summary>
        /// The files that <see cref="KeepRule"/> does not keep, here or in the shared folder, each with when that
        /// was first seen.
        /// </summary>
        private Dictionary<string, DateTime> unkeptSince = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        /// <summary>
        /// The size and write time (<see cref="RaceArrival.Stamps"/>) at which a file in the shared folder was last found
        /// to be right. While it keeps them it is not opened again.
        /// </summary>
        private readonly Dictionary<string, string> rightAt = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Since when the shared folder answers without own standings that were in it; null when none is missing.</summary>
        private DateTime? awaitedSince;

        /// <summary>The flights of every standing that went out, and what all said when one was deleted.</summary>
        internal readonly OwnHistory History = new OwnHistory();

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

        /// <summary>
        /// Notes the flights of the standings that are out. Those of one that is not are left alone: when its file is
        /// damaged its flights have to go out again. Not the dates: the number one is known since changes with its standing's.
        /// </summary>
        internal void NoteFlights(OwnMirrorState mirror)
        {
            foreach (int seq in new List<int>(mirror.FlightsToNote.Keys))
            {
                if (!IsCopiedOut(RaceFileNames.Standing(seq)))
                    continue;
                mirror.FlightsToNote[seq].ForEach(f => History.Add(f.Key, f.Value));
                mirror.FlightsToNote.Remove(seq);
            }
        }

        internal bool IsRightAt(string name, string stamp)
        {
            string right;
            return !string.IsNullOrEmpty(stamp) && rightAt.TryGetValue(name, out right) && right == stamp;
        }

        /// <summary>For one of the exchange's files, and for the join record.</summary>
        internal void NoteRightAt(string name, string stamp)
        {
            if (!string.IsNullOrEmpty(stamp) && (name == RaceManifestCodec.PlayerFileName || RaceFileNames.TryParse(name, out _, out _)))
                rightAt[name] = stamp;
        }

        /// <summary>The file is deleted, here and there.</summary>
        internal void Forget(string name)
        {
            Remove(name);
            copiedOut.Remove(name);
            unkeptSince.Remove(name);
            rightAt.Remove(name);
        }

        /// <summary>Whether the file waits to be deleted.</summary>
        internal bool IsUnkept(string name)
        {
            return unkeptSince.ContainsKey(name);
        }

        /// <summary>
        /// Notes the files that are not kept now, and forgets every other: one that is of use again gets its whole
        /// time anew. True when that changed anything.
        /// </summary>
        internal bool NoteUnkept(IEnumerable<string> names, DateTime now)
        {
            var noted = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            bool changed = false;
            foreach (string name in names)
            {
                DateTime since;
                // Later than now: the clock was ahead then.
                bool known = unkeptSince.TryGetValue(name, out since) && since <= now;
                noted[name] = known ? since : now;
                changed |= !known;
            }
            changed |= noted.Count != unkeptSince.Count;
            unkeptSince = noted;
            return changed;
        }

        /// <summary>The files that were not kept for so long, in the order of their names.</summary>
        internal List<string> UnkeptFor(TimeSpan time, DateTime now)
        {
            var names = new List<string>();
            foreach (KeyValuePair<string, DateTime> file in unkeptSince)
            {
                if (now - file.Value >= time)
                    names.Add(file.Key);
            }
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        /// <summary>Notes that own standings are missing. True when the time begins now.</summary>
        internal bool BeginAwaiting(DateTime now)
        {
            // Later than now: the clock was ahead then.
            if (awaitedSince.HasValue && awaitedSince.Value <= now)
                return false;
            awaitedSince = now;
            return true;
        }

        internal bool HasAwaitedFor(TimeSpan time, DateTime now)
        {
            return awaitedSince.HasValue && now - awaitedSince.Value >= time;
        }

        /// <summary>True when it was waited for them.</summary>
        internal bool EndAwaiting()
        {
            bool waited = awaitedSince.HasValue;
            awaitedSince = null;
            return waited;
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
            // These two do not depend on how files are derived.
            History.Read(node);
            DateTime awaited;
            if (RaceTimestamp.TryParse(node.GetValue(KeyAwaited) ?? "", out awaited))
                awaitedSince = awaited;
            if (version != Version)
            {
                reason = ReasonOtherVersion;
                return false;
            }
            foreach (ConfigNode row in node.GetNodes(NodeFile))
                Add(row.GetValue(StandingCodec.KeyName) ?? "", row.GetValue(StandingCodec.KeyProof), row.GetValue(KeyFrom));
            foreach (string name in node.GetValues(KeyCopiedOut))
                NoteCopiedOut(name);
            foreach (string line in node.GetValues(KeyRight))
            {
                string[] words = line.Split(' ');
                if (words.Length == 2)
                    NoteRightAt(words[1], words[0]);
            }
            foreach (string line in node.GetValues(KeyUnkept))
            {
                string[] words = line.Split(' ');
                DateTime since;
                if (words.Length == 2 && RaceTimestamp.TryParse(words[0], out since) && KeepRule.IsOurs(words[1], out _))
                    unkeptSince[words[1]] = since;
            }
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
            names = new List<string>(rightAt.Keys);
            names.Sort(StringComparer.Ordinal);
            foreach (string name in names)
                node.AddValue(KeyRight, rightAt[name] + " " + name);
            names = new List<string>(unkeptSince.Keys);
            names.Sort(StringComparer.Ordinal);
            foreach (string name in names)
                node.AddValue(KeyUnkept, RaceTimestamp.Format(unkeptSince[name]) + " " + name);
            if (awaitedSince.HasValue)
                node.AddValue(KeyAwaited, RaceTimestamp.Format(awaitedSince.Value));
            History.Write(node);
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
