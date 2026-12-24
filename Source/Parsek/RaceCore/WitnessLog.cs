using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>A standing of a rival that this PC has taken.</summary>
    internal struct SeenStanding
    {
        /// <summary>The SHA-256 of its file.</summary>
        internal string Proof;
        internal DateTime FirstSeenUtc;
        /// <summary>
        /// What another player had seen under the number when this PC took it; null when nobody said otherwise.
        /// Who saw a file only after it was changed cannot tell, and by this he takes the real one when it is back.
        /// </summary>
        internal string OtherProof;
        /// <summary>
        /// Its files were held against it, and none shows a part that it leaves out (RivalImport.Parts.cs). It never changes,
        /// so it is not done again.
        /// </summary>
        internal bool PartsChecked;
    }

    /// <summary>A standing of a rival that is not used, and why.</summary>
    internal sealed class RefusedStanding
    {
        internal int Seq;
        /// <summary>Of the bytes that are refused; <see cref="WitnessLog.NoBytes"/> when they could not be had.</summary>
        internal string Proof;
        /// <summary>The player's mark, see <see cref="WitnessLog.Mark"/>.</summary>
        internal string Reason;
        /// <summary>The name of the file at fault; null when it is the standing's own.</summary>
        internal string File;
        /// <summary>The proof that file must have for the standing to be looked at again.</summary>
        internal string FileProof;
        internal DateTime FirstRefusedUtc;
    }

    /// <summary>
    /// What this PC has seen and refused of one rival (<c>witness.cfg</c>, design 6.1, 7.15). It is never
    /// shared: the shared files are held against it. There is one refusal per number.
    /// </summary>
    internal sealed class WitnessLog
    {
        internal const string NodeSeen = "SEEN_STANDING";
        internal const string KeyFirstSeen = "firstSeenUtc";
        internal const string KeyOtherProof = "otherProof";
        /// <summary>There only when it is true.</summary>
        internal const string KeyPartsChecked = "partsChecked";
        /// <summary>By number and proof; other bytes under the number are judged anew.</summary>
        internal const string NodeRefused = "REFUSED";
        internal const string KeyReason = "reason";
        internal const string KeyFile = "file";
        internal const string KeyFileProof = "fileProof";
        internal const string KeyFirstRefused = "firstRefusedUtc";

        /// <summary>
        /// Every mark says this one thing, that files in the player's folder were changed, and then how it was
        /// noticed. Nobody can tell who changed them, so no word may say so.
        /// </summary>
        internal const string MarkPrefix = "files-changed:";
        /// <summary>A file no longer has the bytes that it had, or that its owner proved.</summary>
        internal const string WordChanged = "changed";
        /// <summary>Two whole standings under one number: the player may be playing on two computers.</summary>
        internal const string WordTwoVersions = "two-versions";
        /// <summary>The standing names another one before it than there is.</summary>
        internal const string WordChain = "chain";
        /// <summary>The newest standing is gone.</summary>
        internal const string WordBackwards = "backwards";
        /// <summary>
        /// The player's own files show a part that keeps a flight from scoring, and the standing does not say it. The
        /// right bytes of the standing do not settle it, only another one does.
        /// </summary>
        internal const string WordParts = "uncounted-parts-disagree";

        /// <summary>Of each kind of row in the file, which keeps it far under what its reader takes. The lowest numbers go first.</summary>
        internal const int MaxRows = 2000;

        /// <summary>The proof of a file of no bytes, which no standing has.</summary>
        internal static readonly string NoBytes = RaceHash.Proof256(new byte[0]);

        internal readonly SortedDictionary<int, SeenStanding> Seen = new SortedDictionary<int, SeenStanding>();
        internal readonly SortedDictionary<int, RefusedStanding> Refused = new SortedDictionary<int, RefusedStanding>();

        /// <summary>The highest number that was ever in effect here; 0 with none.</summary>
        internal int Highest { get; private set; }

        /// <summary>The proof of the standing as it was seen; null when it was not.</summary>
        internal string ProofOf(int seq)
        {
            SeenStanding seen;
            return Seen.TryGetValue(seq, out seen) ? seen.Proof : null;
        }

        /// <summary>It is refused for what it says, so its own bytes being right does not settle it.</summary>
        internal static bool IsForParts(RefusedStanding row) => row.Reason == Mark(WordParts);

        internal RefusedStanding RefusalOf(int seq)
        {
            RefusedStanding refused;
            return Refused.TryGetValue(seq, out refused) ? refused : null;
        }

        internal void See(int seq, SeenStanding seen)
        {
            Seen[seq] = seen;
            Highest = Math.Max(Highest, seq);
        }

        /// <summary>
        /// The earliest time at which one of these numbers was first taken; null when none was. A game that was
        /// closed for a while takes only the newest, which holds what the ones before it said.
        /// </summary>
        internal DateTime? FirstSeen(int from, int to)
        {
            DateTime? first = null;
            foreach (KeyValuePair<int, SeenStanding> seen in Seen)
            {
                if (seen.Key >= from && seen.Key <= to && !(first <= seen.Value.FirstSeenUtc))
                    first = seen.Value.FirstSeenUtc;
            }
            return first;
        }

        internal void Forget(int seq)
        {
            Seen.Remove(seq);
            Highest = 0;
            foreach (int left in Seen.Keys)
                Highest = left;
        }

        internal static string Mark(string word)
        {
            return MarkPrefix + word;
        }

        /// <summary>Each once, as <see cref="RivalCache"/> finds them in the file.</summary>
        internal List<string> Marks()
        {
            return MarksOf(Refused.Values);
        }

        internal static List<string> MarksOf(IEnumerable<RefusedStanding> refused)
        {
            var marks = new List<string>();
            foreach (RefusedStanding row in refused)
            {
                if (!marks.Contains(row.Reason))
                    marks.Add(row.Reason);
            }
            return marks;
        }

        // ------------------------------------------------------------------ the file

        /// <summary>Takes what can be read of it; <paramref name="badRows"/> counts the rest.</summary>
        internal static WitnessLog Read(ConfigNode node, out int badRows)
        {
            var log = new WitnessLog();
            foreach (RefusedStanding row in ReadRefused(node, out badRows))
                log.Refused[row.Seq] = row;
            foreach (ConfigNode row in node.GetNodes(NodeSeen))
            {
                int seq;
                var seen = new SeenStanding
                {
                    Proof = row.GetValue(StandingCodec.KeyProof), OtherProof = row.GetValue(KeyOtherProof),
                    PartsChecked = row.GetValue(KeyPartsChecked) == "True",
                };
                if (TryReadSeq(row, out seq) && RaceHash.IsProof256(seen.Proof) && (seen.OtherProof == null || RaceHash.IsProof256(seen.OtherProof))
                    && RaceTimestamp.TryParse(row.GetValue(KeyFirstSeen), out seen.FirstSeenUtc))
                    log.See(seq, seen);
                else
                    badRows++;
            }
            return log;
        }

        internal static List<RefusedStanding> ReadRefused(ConfigNode node, out int badRows)
        {
            var refused = new List<RefusedStanding>();
            badRows = 0;
            foreach (ConfigNode row in node.GetNodes(NodeRefused))
            {
                var read = new RefusedStanding
                {
                    Proof = row.GetValue(StandingCodec.KeyProof), Reason = row.GetValue(KeyReason),
                    File = row.GetValue(KeyFile), FileProof = row.GetValue(KeyFileProof),
                };
                // The time is for who reads the file.
                RaceTimestamp.TryParse(row.GetValue(KeyFirstRefused), out read.FirstRefusedUtc);
                if (TryReadSeq(row, out read.Seq) && RaceHash.IsProof256(read.Proof) && !string.IsNullOrEmpty(read.Reason)
                    && (read.File == null || RaceFileNames.TryParse(read.File, out _, out _) && RaceHash.IsProof256(read.FileProof)))
                    refused.Add(read);
                else
                    badRows++;
            }
            return refused;
        }

        private static bool TryReadSeq(ConfigNode row, out int seq)
        {
            return RaceLinkCodec.TryReadInt(row, StandingCodec.KeySeq, out seq, out _) && seq > 0 && seq <= RaceFileNames.MaxSeq;
        }

        internal ConfigNode Write()
        {
            var node = new ConfigNode();
            int over = Seen.Count - MaxRows;
            foreach (KeyValuePair<int, SeenStanding> seen in Seen)
            {
                if (over-- > 0)
                    continue;
                ConfigNode row = AddRow(node, NodeSeen, seen.Key, seen.Value.Proof);
                if (seen.Value.OtherProof != null)
                    row.AddValue(KeyOtherProof, seen.Value.OtherProof);
                if (seen.Value.PartsChecked)
                    row.AddValue(KeyPartsChecked, "True");
                row.AddValue(KeyFirstSeen, RaceTimestamp.Format(seen.Value.FirstSeenUtc));
            }
            over = Refused.Count - MaxRows;
            foreach (RefusedStanding refused in Refused.Values)
            {
                if (over-- > 0)
                    continue;
                ConfigNode row = AddRow(node, NodeRefused, refused.Seq, refused.Proof);
                row.AddValue(KeyReason, refused.Reason);
                if (refused.File != null)
                {
                    row.AddValue(KeyFile, refused.File);
                    row.AddValue(KeyFileProof, refused.FileProof);
                }
                row.AddValue(KeyFirstRefused, RaceTimestamp.Format(refused.FirstRefusedUtc));
            }
            return node;
        }

        private static ConfigNode AddRow(ConfigNode node, string name, int seq, string proof)
        {
            ConfigNode row = node.AddNode(name);
            row.AddValue(StandingCodec.KeySeq, seq.ToString(CultureInfo.InvariantCulture));
            row.AddValue(StandingCodec.KeyProof, proof);
            return row;
        }
    }
}
