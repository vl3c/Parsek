using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What a scan of the own mirror found.</summary>
    internal sealed class OwnMirrorState
    {
        /// <summary>Why the folder could not be listed; null when it was, or when there is none yet.</summary>
        internal string ListReason;

        /// <summary>The SHA-256 of every standing file that reads as this player's, by its number.</summary>
        internal readonly SortedDictionary<int, string> Standings = new SortedDictionary<int, string>();

        /// <summary>The flights in every one of <see cref="Standings"/> by id, each with the ends it was shared with.</summary>
        internal readonly Dictionary<string, HashSet<double>> Flights = new Dictionary<string, HashSet<double>>(StringComparer.Ordinal);

        /// <summary>The newest of <see cref="Standings"/>; null when there is none.</summary>
        internal Standing Latest;

        /// <summary>The lowest number any of <see cref="Standings"/> gives for a date, by <see cref="MilestoneTable.KeyOf(StandingMilestone)"/>.</summary>
        internal readonly Dictionary<string, int> FirstShared = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>
        /// The highest number any standing's NAME here carries, a file that does not read included:
        /// that number was given out, so the next standing goes after it. One no game can have given out
        /// (<see cref="OwnMirror.IgnoredSeqTooHigh"/>) does not count.
        /// </summary>
        internal int HighestSeq;

        /// <summary>
        /// The file with the highest number does not read, so <see cref="Latest"/> is older than what was
        /// said last, or null.
        /// </summary>
        internal bool NewestIsUnread => HighestSeq > (Latest != null ? Latest.Seq : 0);

        /// <summary>The first standing whose file before it is here with other bytes than it says; 0 when there is none.</summary>
        internal int ChainBrokenAt;

        /// <summary>
        /// Standings whose file before them is gone or could not be read. The normal shape of a long
        /// race: older standings are pruned (design 6.3).
        /// </summary>
        internal int Gaps;

        /// <summary><c>name:reason</c> of every file passed over.</summary>
        internal readonly List<string> Ignored = new List<string>();

        /// <summary><c>name:reason</c> of every standing that could not be used.</summary>
        internal readonly List<string> Refused = new List<string>();

        /// <summary>Takes one more standing, newer than every other.</summary>
        internal void Add(Standing standing, string proof)
        {
            Standings[standing.Seq] = proof;
            foreach (StandingRecording rec in standing.Recordings)
            {
                HashSet<double> ends;
                if (!Flights.TryGetValue(rec.Id, out ends))
                    Flights.Add(rec.Id, ends = new HashSet<double>());
                ends.Add(rec.EndUT);
            }
            Latest = standing;
            foreach (StandingMilestone row in standing.Milestones)
            {
                string key = MilestoneTable.KeyOf(row);
                int since;
                if (!FirstShared.TryGetValue(key, out since) || row.Since < since)
                    FirstShared[key] = row.Since;
            }
        }
    }

    /// <summary>
    /// Reads this player's own copies of the standings they shared (<c>own/standings/</c>, design
    /// 6.1, 7.15) and checks the chain between them. It writes nothing, and no file in the folder, of
    /// whatever content, stops it. A stamp lower than the one before it is not a fault (design 6.5).
    /// </summary>
    internal static class OwnMirror
    {
        /// <summary>Pruning keeps some tens of standings; a folder with more entries than this is not ours to walk.</summary>
        internal const int MaxEntries = 10000;

        internal const string ReasonOtherPlayer = "other-player";
        internal const string ReasonOtherSeq = "other-seq";
        /// <summary>
        /// Its number lies more than <see cref="MaxSeqStep"/> above the one before it: no game gave it
        /// out. Followed as if one had, a single stray name (<c>999999999.pstd</c>) would leave the player
        /// without a next number.
        /// </summary>
        internal const string IgnoredSeqTooHigh = "seq-too-high";
        /// <summary>Far more standings than a race has, and a thousandth of the numbers there are.</summary>
        internal const int MaxSeqStep = 1000000;

        internal static OwnMirrorState Scan(IRaceFolder folder, string playerId)
        {
            var state = new OwnMirrorState();
            string[] names;
            string reason;
            if (!folder.TryList(RacePaths.OwnStandings, MaxEntries, out names, out reason))
            {
                state.ListReason = reason != RaceReadReasons.NotFound ? reason : null;
                return state;
            }

            List<int> seqs = GivenOut(names, state.Ignored);
            if (seqs.Count > 0)
                state.HighestSeq = seqs[seqs.Count - 1];

            // The proof of every file whose bytes were read, a damaged one's too: the standing after
            // it says what they should have been.
            var proofs = new Dictionary<int, string>();
            foreach (int seq in seqs)
            {
                Standing standing;
                string proof;
                reason = Read(folder, seq, playerId, out standing, out proof);
                if (proof != null)
                    proofs[seq] = proof;
                if (reason != null)
                {
                    state.Refused.Add(RaceFileNames.Standing(seq) + ":" + reason);
                    continue;
                }
                CheckLink(state, proofs, standing);
                state.Add(standing, proof);
            }
            return state;
        }

        /// <summary>
        /// Reads the newest file again when it did not read: another program may have held it for a moment.
        /// True when it reads now.
        /// </summary>
        internal static bool ReadNewestAgain(IRaceFolder folder, string playerId, OwnMirrorState state)
        {
            Standing standing;
            string proof;
            if (!state.NewestIsUnread || Read(folder, state.HighestSeq, playerId, out standing, out proof) != null)
                return false;
            state.Add(standing, proof);
            return true;
        }

        /// <summary>Null, or why the file is no standing of this player; the proof is null when there are no bytes.</summary>
        private static string Read(IRaceFolder folder, int seq, string playerId, out Standing standing, out string proof)
        {
            byte[] bytes;
            string reason;
            standing = null;
            proof = null;
            if (!folder.TryRead(RacePaths.OwnStanding(seq), StandingCodec.MaxBytes, out bytes, out reason))
                return reason;
            proof = RaceHash.Proof256(bytes);
            if (!StandingCodec.TryRead(bytes, out standing, out reason))
                return reason;
            return standing.PlayerId != playerId ? ReasonOtherPlayer : standing.Seq != seq ? ReasonOtherSeq : null;
        }

        /// <summary>
        /// The numbers of the standings among the names of a folder, ascending, without those no game can
        /// have given out.
        /// </summary>
        internal static List<int> GivenOut(string[] names, List<string> ignored)
        {
            var seqs = new List<int>();
            foreach (string name in names)
            {
                RaceFileName file;
                string why;
                if (!RaceFileNames.TryParse(name, out file, out why) || file.FileKind != RaceFileKind.Standing)
                    ignored.Add(name + ":" + (why ?? RaceFileNames.IgnoredUnknown));
                else
                    seqs.Add(file.Seq);
            }
            seqs.Sort();
            int kept = 0;
            while (kept < seqs.Count && seqs[kept] - (kept > 0 ? seqs[kept - 1] : 0) <= MaxSeqStep)
                kept++;
            for (int i = kept; i < seqs.Count; i++)
                ignored.Add(RaceFileNames.Standing(seqs[i]) + ":" + IgnoredSeqTooHigh);
            seqs.RemoveRange(kept, seqs.Count - kept);
            return seqs;
        }

        private static void CheckLink(OwnMirrorState state, Dictionary<int, string> proofs, Standing standing)
        {
            string before = null;
            bool broken;
            if (standing.PrevSeq == 0)
                broken = state.Standings.Count > 0;
            else if (proofs.TryGetValue(standing.PrevSeq, out before))
                broken = before != standing.PrevHash;
            else
            {
                state.Gaps++;
                return;
            }
            if (broken && state.ChainBrokenAt == 0)
                state.ChainBrokenAt = standing.Seq;
        }
    }
}
