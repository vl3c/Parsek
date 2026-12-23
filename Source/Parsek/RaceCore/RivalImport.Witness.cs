using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The rival's files held against what this PC and the other players have seen of them (design 7.15). A
    // changed file, a chain that does not connect and a newest standing that is gone take nothing away:
    // the last good standing stays in effect and the player is marked. A sync program can cause each of them for
    // a while, so none counts before it was so in PatientPolls polls a minute apart. A standing that was taken is read again
    // once in a visit of the save, and in every poll while something about it is open.
    internal sealed partial class RivalImport
    {
        /// <summary>
        /// Standings of one rival read again in a poll: so many that were refused, and so many that were taken. The
        /// transport hands out no proof without a copy.
        /// </summary>
        internal const int MaxRereads = 4;
        private const string BytesGone = "gone";

        private bool wroteWitness;
        /// <summary>
        /// The time between two polls that count: a little less than there is between those of one scene. Each scene
        /// begins with one, and a player goes through three in seconds.
        /// </summary>
        private static readonly TimeSpan CountsAfter = TimeSpan.FromSeconds(45);
        /// <summary>When the poll began.</summary>
        private DateTime pollAt;

        // ------------------------------------------------------------------ receipts

        /// <summary>
        /// Says in this player's next standing what he had seen of the others when it was written. A run writes it
        /// before its own import, so a flight that is new in it was flown before that.
        /// </summary>
        internal void AddReceipts(SyncPorts syncPorts, ImportingPlayer player, Standing next)
        {
            if (ports == null)
                ReadKnown(syncPorts, player);
            foreach (RivalState rival in rivals.Values)
            {
                int seq = rival.Witness.Highest;
                if (seq == 0 || unseated.Contains(rival.PlayerId) || rival.Record != null && !IsOfThisRace(rival))
                    continue;
                next.Seen[rival.PlayerId] = seq;
                next.SeenProofs[rival.PlayerId] = rival.Witness.ProofOf(seq);
            }
        }

        /// <summary>
        /// Holds what the rivals say they have seen against what this PC has seen of the same standings, and against
        /// this player's own. A number that this PC does not know contradicts nothing.
        /// </summary>
        private void CompareReceipts()
        {
            foreach (RivalState teller in rivals.Values)
            {
                teller.Disagreements.Clear();
                if (teller.Shared == null || unseated.Contains(teller.PlayerId))
                    continue;
                var told = new List<string>(teller.Shared.Seen.Keys);
                told.Sort(StringComparer.Ordinal);
                foreach (string of in told)
                {
                    int seq = teller.Shared.Seen[of];
                    string proof = teller.Shared.SeenProofs[of], known;
                    RivalState rival = null;
                    if (of == self.PlayerId)
                        self.Mirror.Standings.TryGetValue(seq, out known);
                    else
                        known = rivals.TryGetValue(of, out rival) ? rival.Witness.ProofOf(seq) : null;
                    if (known == null || known == proof)
                        continue;
                    if (rival != null && rival.Fresh.Contains(seq))
                    {
                        SeenStanding seen = rival.Witness.Seen[seq];
                        seen.OtherProof = proof;
                        rival.Witness.See(seq, seen);
                    }
                    string line = string.Format(CultureInfo.InvariantCulture, "{0} {1} {2}", teller.PlayerId, of, seq);
                    teller.Disagreements.Add(line);
                    Warn(string.Format(CultureInfo.InvariantCulture, "receipt disagrees: player={0} saw another standing of={1} seq={2}",
                        teller.PlayerId, of, seq));
                }
            }
        }

        // ------------------------------------------------------------------ what is refused

        /// <param name="proof">Of the refused bytes; null when there are none.</param>
        /// <param name="file">The file at fault, if it is another one than the standing's own.</param>
        private void Refuse(RivalState rival, int seq, string proof, string word, string file = null, string fileProof = null)
        {
            proof = proof ?? WitnessLog.NoBytes;
            RefusedStanding row = rival.Witness.RefusalOf(seq);
            string mark = WitnessLog.Mark(word);
            if (row != null && row.Proof == proof && row.Reason == mark && row.File == file)
                return;
            rival.Witness.Refused[seq] = new RefusedStanding
            {
                Seq = seq, Proof = proof, Reason = mark, File = file, FileProof = fileProof, FirstRefusedUtc = ports.Clock.UtcNow,
            };
            isChanged = isIndexDue = true;
        }

        private void RefuseOwnBytes(RivalState rival, int seq, string proof, string reason)
        {
            Refuse(rival, seq, proof, reason);
            Warn("rival's standing refused", rival, seq, reason);
        }

        private void ClearRefusal(RivalState rival, RefusedStanding row)
        {
            rival.Witness.Refused.Remove(row.Seq);
            isChanged = isIndexDue = true;
            Info("rival's mark cleared", rival, row.Seq, row.Reason);
        }

        /// <summary>
        /// Those a new standing in effect settles: a standing says all there is, so whatever was wrong with one
        /// before it no longer matters.
        /// </summary>
        private void ClearRefusalsUpTo(RivalState rival, int seq)
        {
            foreach (RefusedStanding row in new List<RefusedStanding>(rival.Witness.Refused.Values))
            {
                if (row.Seq <= seq)
                    ClearRefusal(rival, row);
            }
        }

        /// <summary>Takes a standing out of effect for the sake of another file, until that one is right.</summary>
        /// <param name="file">Null when nothing but another standing settles it.</param>
        private void Withdraw(RivalState rival, Standing standing, string file, string fileProof, string word)
        {
            string proof = rival.Witness.ProofOf(standing.Seq);
            string failed = Discard(RacePaths.RivalStandings(rival.CacheDir) + "/" + RaceFileNames.Standing(standing.Seq));
            Refuse(rival, standing.Seq, proof, word, file, fileProof);
            ParsekLog.Warn("RaceSync", string.Format(CultureInfo.InvariantCulture, "rival's standing withdrawn: player={0} seq={1} file={2} reason={3}",
                rival.PlayerId, standing.Seq, file ?? RaceFileNames.Standing(standing.Seq), failed ?? word));
            rival.CacheRead = false;
            ReadCache(rival);
            // What it wanted is not wanted by another one as well. The files are gone through again when the walk is over.
            rival.StopAsking();
        }

        /// <summary>
        /// The file at fault is right again, so every standing that was refused for it is judged anew.
        /// </summary>
        private void ClearRefusalsFor(RivalState rival, RefusedStanding settled)
        {
            foreach (RefusedStanding row in new List<RefusedStanding>(rival.Witness.Refused.Values))
            {
                if (row.File == settled.File && row.FileProof == settled.FileProof)
                    ClearRefusal(rival, row);
            }
        }

        /// <summary>
        /// Clears what a standing in effect had settled before the game ended without writing it down. Later than its own
        /// number, and of the one it names before it, something can be open.
        /// </summary>
        private void ClearSettled(RivalState rival)
        {
            Standing last = IsAfterEnd(rival.Shared) ? rival.BeforeEnd : rival.Shared;
            if (last == null)
                return;
            foreach (RefusedStanding row in new List<RefusedStanding>(rival.Witness.Refused.Values))
            {
                if (row.Seq < last.Seq && (row.File != null || row.Seq != last.PrevSeq || rival.Witness.ProofOf(row.Seq) == null))
                    ClearRefusal(rival, row);
            }
        }

        /// <summary>
        /// Whether the standing names a file for which another one is refused, and gives it the same proof: the wrong
        /// proof can be in the other one. Most of a player's files are in every later standing too, so taking it would
        /// put the fault in effect again. The file is looked at once more before that is final.
        /// </summary>
        private bool NamesFileAtFault(RivalState rival, Standing standing, string proof)
        {
            RivalFile fault = null, open = null;
            List<RivalFile> files = RivalFile.Of(standing);
            foreach (RefusedStanding row in rival.Witness.Refused.Values)
            {
                RivalFile file = files.Find(f => f.Name == row.File), tree;
                if (file == null)
                    continue;
                if (ProofIn(rival, files, file, out tree) == row.FileProof)
                    fault = RivalFile.Named(row.File, row.FileProof);
                else if (tree != null)
                    open = tree;
            }
            // What proves the file is not here yet. It is asked for in the standing's turn, and then the file can be judged.
            fault = fault ?? open;
            if (fault == null)
                return false;
            Refuse(rival, standing.Seq, proof, WitnessLog.WordChanged, fault.Name, fault.Proof);
            Warn("rival's standing refused", rival, standing.Seq, WitnessLog.WordChanged + ", file=" + fault.Name);
            if (!rival.Asked.Contains(fault.Name))
                rival.Tried.Remove(standing.Seq);
            return true;
        }

        /// <summary>
        /// The proof that a standing's <paramref name="files"/> give one of them. That of a flight's file is in the tree
        /// file; null with <paramref name="open"/> set when that one is not here as the standing wants it.
        /// </summary>
        private string ProofIn(RivalState rival, List<RivalFile> files, RivalFile file, out RivalFile open)
        {
            open = null;
            if (file.IsTree || file.TreeName == null)
                return file.Proof;
            RivalFile tree = files.Find(f => f.Name == file.TreeName);
            byte[] bytes;
            if (!ports.Local.TryRead(RacePaths.RivalTrees(rival.CacheDir) + "/" + tree.Name, StandingCodec.MaxBytes, out bytes, out _)
                || RaceHash.Proof256(bytes) != tree.Proof)
            {
                open = tree;
                return null;
            }
            string proof = null;
            RivalFile.ReadProofs(bytes, files, tree.Name, out _)?.TryGetValue(file.Name, out proof);
            return proof;
        }

        /// <summary>Whether the same wrong bytes were there long enough.</summary>
        private bool IsWrongForGood(string sharedPath, string bytes)
        {
            WrongFile wrong;
            if (!wrongFiles.TryGetValue(sharedPath, out wrong) || wrong.Bytes != bytes)
                wrongFiles[sharedPath] = wrong = new WrongFile { Bytes = bytes };
            // A clock that was set back must not stop the count until it is past the old time again.
            if (wrong.Times == 0 || pollAt < wrong.CountedAt || pollAt - wrong.CountedAt >= CountsAfter)
            {
                wrong.Times++;
                wrong.CountedAt = pollAt;
            }
            return wrong.Times >= PatientPolls;
        }

        private static string SharedPathOf(RivalState rival, int seq)
        {
            return RacePaths.SharedStandings(rival.PlayerId) + "/" + RaceFileNames.Standing(seq);
        }

        // ------------------------------------------------------------------ a standing against its history

        /// <summary>
        /// Whether the standing connects to the one it names before it, as far as this PC has seen that one. One that
        /// is in the folder and was never seen here is read afterwards (<see cref="CheckAgain"/>): it can be kept
        /// online, and the board does not wait for it.
        /// </summary>
        private bool FitsHistory(RivalState rival, Standing standing, string proof)
        {
            string seen = rival.Witness.ProofOf(standing.PrevSeq);
            if (standing.PrevSeq == 0 ? standing.Seq > 1 : seen == null && !rival.Seqs.Contains(standing.PrevSeq))
                Info("rival's history is incomplete", rival, standing.Seq, "no-standing:" + standing.PrevSeq.ToString(CultureInfo.InvariantCulture));
            if (seen == null || seen == standing.PrevHash)
                return true;
            if (rival.Witness.Seen[standing.PrevSeq].OtherProof == standing.PrevHash)
            {
                TakeOther(rival, standing.PrevSeq, standing.PrevHash);
                // An older one that is kept for its dates is fetched anew. The one in effect stays until there is another.
                rival.Older.Remove(standing.PrevSeq);
                rival.KeptOf = null;
                if (standing.PrevSeq < rival.AppliedSeq && rival.Cached.Remove(standing.PrevSeq))
                    Discard(RacePaths.RivalStandings(rival.CacheDir) + "/" + RaceFileNames.Standing(standing.PrevSeq));
                return true;
            }
            RefuseOwnBytes(rival, standing.Seq, proof, WitnessLog.WordChain);
            return false;
        }

        /// <summary>
        /// The folder has other bytes under a number that was seen. False: they are not taken. True only when
        /// another player had seen just these, before this PC saw what it has.
        /// </summary>
        private bool TakesOtherBytes(RivalState rival, int seq, string proof, byte[] bytes)
        {
            if (!IsWrongForGood(SharedPathOf(rival, seq), proof ?? RaceReadReasons.TooLarge))
            {
                Info("rival's standing has other bytes than the one that was seen", rival, seq, null);
                return false;
            }
            if (proof != null && rival.Witness.Seen[seq].OtherProof == proof)
            {
                TakeOther(rival, seq, proof);
                return true;
            }
            Standing other;
            bool isWhole = bytes != null && StandingCodec.TryRead(bytes, out other, out _) && other.PlayerId == rival.PlayerId && other.Seq == seq;
            Refuse(rival, seq, proof, isWhole ? WitnessLog.WordTwoVersions : WitnessLog.WordChanged);
            Warn("rival's standing refused", rival, seq, isWhole
                ? WitnessLog.WordTwoVersions + ", the player may be playing on two computers" : WitnessLog.WordChanged);
            return false;
        }

        private void TakeOther(RivalState rival, int seq, string proof)
        {
            Info("rival's standing was changed when it was seen, the other one is taken", rival, seq, null);
            rival.Witness.See(seq, new SeenStanding { Proof = proof, FirstSeenUtc = ports.Clock.UtcNow });
            foreach (RefusedStanding row in new List<RefusedStanding>(rival.Witness.Refused.Values))
            {
                if (row.Seq == seq || row.File == null && row.Reason == WitnessLog.Mark(WitnessLog.WordChain))
                    ClearRefusal(rival, row);
            }
        }

        /// <summary>What the list of the standings alone says, once they were gone through.</summary>
        private void CheckNumbers(RivalState rival)
        {
            // Of a folder that is not there or was not listed nothing is known.
            if (!rival.IsThere || rival.Unlisted || rival.Record == null || !IsOfThisRace(rival))
                return;
            int highest = rival.Witness.Highest;
            foreach (RefusedStanding row in new List<RefusedStanding>(rival.Witness.Refused.Values))
            {
                if (row.Seq != highest && !rival.Seqs.Contains(row.Seq))
                    ClearRefusal(rival, row);
            }
            if (highest == 0)
                return;
            string path = SharedPathOf(rival, highest);
            WrongFile wrong;
            if (rival.Seqs.Contains(highest))
            {
                if (wrongFiles.TryGetValue(path, out wrong) && wrong.Bytes == BytesGone)
                    wrongFiles.Remove(path);
            }
            // A higher one that is on its way may well be the reason why this one is gone.
            else if (!rival.Seqs.Exists(seq => seq > highest && rival.Witness.RefusalOf(seq) == null)
                && IsWrongForGood(path, BytesGone) && rival.Witness.RefusalOf(highest) == null)
                RefuseOwnBytes(rival, highest, null, WitnessLog.WordBackwards);
        }

        // ------------------------------------------------------------------ what was taken, read again

        /// <summary>
        /// One after the other, beside the flights' files. A standing whose bytes differ has to be read in the
        /// next polls too, so it is not among those that are right.
        /// </summary>
        private void CheckAgain(RivalState rival)
        {
            int seq = rival.IsChecking || !rival.Walked ? 0 : NextCheck(rival);
            if (seq == 0)
                return;
            rival.IsChecking = true;
            rival.Checked.Add(seq);
            Reread(rival, seq, (proof, bytes, reason) =>
            {
                rival.IsChecking = false;
                bool wasSeen = rival.Witness.ProofOf(seq) != null;
                string right = wasSeen ? rival.Witness.ProofOf(seq) : rival.Shared?.PrevSeq == seq ? rival.Shared.PrevHash : null;
                if (right == null || reason != null && reason != RaceReadReasons.TooLarge)
                {
                    // Nothing was learned of it.
                }
                else if (proof == right)
                    NoteRight(rival, seq, proof);
                else if (wasSeen)
                {
                    if (TakesOtherBytes(rival, seq, proof, bytes))
                        TakeAnew(rival, seq);
                }
                else if (IsWrongForGood(SharedPathOf(rival, seq), proof ?? reason))
                {
                    int withdrawn = rival.AppliedSeq;
                    Withdraw(rival, rival.Shared, RaceFileNames.Standing(seq), right, WitnessLog.WordChain);
                    // It never fitted, so it is nothing that others could be held against.
                    rival.Witness.Forget(withdrawn);
                    WalkAgain(rival);
                }
                CheckAgain(rival);
            });
        }

        private int NextCheck(RivalState rival)
        {
            if (rival.Unlisted || rival.Checked.Count >= MaxRereads)
                return 0;
            foreach (int seq in new[] { rival.AppliedSeq, rival.Shared?.PrevSeq ?? 0, rival.BeforeEnd?.Seq ?? 0 })
            {
                SeenStanding seen;
                bool isOpen = !rival.Right.Contains(seq) || rival.Witness.Seen.TryGetValue(seq, out seen) && seen.OtherProof != null;
                if (isOpen && MayCheck(rival, seq))
                    return seq;
            }
            foreach (RefusedStanding row in rival.Witness.Refused.Values)
            {
                if (row.File == null && !WitnessLog.IsForParts(row) && MayCheck(rival, row.Seq) && rival.Witness.ProofOf(row.Seq) != null)
                    return row.Seq;
            }
            return 0;
        }

        private bool MayCheck(RivalState rival, int seq)
        {
            return rival.Seqs.Contains(seq) && !rival.Checked.Contains(seq) && !rival.Tried.Contains(seq)
                // One that AskFirstOnes asked for is judged by the answer to that.
                && !open.ContainsKey(SharedPathOf(rival, seq));
        }

        /// <summary>The file has the bytes it was seen with, or those that the standing after it proves.</summary>
        private void NoteRight(RivalState rival, int seq, string proof)
        {
            rival.Right.Add(seq);
            wrongFiles.Remove(SharedPathOf(rival, seq));
            if (rival.Witness.ProofOf(seq) == null)
                rival.Witness.See(seq, new SeenStanding { Proof = proof, FirstSeenUtc = ports.Clock.UtcNow });
            RefusedStanding row = rival.Witness.RefusalOf(seq);
            if (row != null && row.File == null && !WitnessLog.IsForParts(row))
                ClearRefusal(rival, row);
        }

        /// <summary>The bytes of the cache are no longer the ones that count.</summary>
        private void TakeAnew(RivalState rival, int seq)
        {
            if (!rival.Cached.Contains(seq))
                return;
            Discard(RacePaths.RivalStandings(rival.CacheDir) + "/" + RaceFileNames.Standing(seq));
            rival.CacheRead = false;
            ReadCache(rival);
            WalkAgain(rival);
        }

        private void WalkAgain(RivalState rival)
        {
            // While it is at it, it sees for itself what changed.
            if (!rival.Walked)
                return;
            rival.Walked = rival.Settled = isConcluded = false;
            Next(rival);
        }

        /// <param name="take">Told the proof and the bytes, or why there are none.</param>
        private void Reread(RivalState rival, int seq, Action<string, byte[], string> take)
        {
            string path = RacePaths.RivalIncoming(rival.CacheDir, RaceFileNames.Standing(seq));
            Copy(SharedPathOf(rival, seq), path, StandingCodec.MaxBytes, null, arrival =>
            {
                byte[] bytes = null;
                string reason = arrival.Reason;
                if (reason == null)
                    ports.Local.TryRead(path, StandingCodec.MaxBytes, out bytes, out reason);
                Discard(path);
                take(reason == null ? arrival.Proof : null, bytes, reason);
            });
        }

        // ------------------------------------------------------------------ witness.cfg

        private static string WitnessPath(RivalState rival)
        {
            return rival.CacheDir + "/" + RacePaths.WitnessFileName;
        }

        private void ReadWitness(RivalState rival)
        {
            byte[] bytes;
            string reason;
            ConfigNode node;
            int badRows = 0;
            rival.Witness = new WitnessLog();
            ports.Local.RepairReplace(WitnessPath(rival));
            if (ports.Local.TryRead(WitnessPath(rival), StandingCodec.MaxBytes, out bytes, out reason)
                && RaceCfgText.TryParse(bytes, StandingCodec.MaxLines, out node, out reason))
            {
                rival.Witness = WitnessLog.Read(node, out badRows);
                rival.WitnessText = badRows == 0 ? TextOf(rival.Witness) : null;
            }
            // One that is held by another program is not lost: it must not be written anew.
            rival.IsWitnessUnread = IsFailure(reason);
            // One that is gone or damaged is: then the next look at the folder is the first one.
            if (reason != null && reason != RaceReadReasons.NotFound || badRows > 0)
                Warn(string.Format(CultureInfo.InvariantCulture, "rival's witness log not used: player={0} badRows={1} reason={2}",
                    rival.PlayerId, badRows, reason ?? RivalCache.ReasonBadRow));
        }

        private static string TextOf(WitnessLog witness)
        {
            return RaceCfgText.Text(witness.Write(), "\n");
        }

        /// <summary>What was found of the rivals must outlive the visit of the save, so a scene that ends writes it too.</summary>
        internal void WriteWitness()
        {
            foreach (RivalState rival in rivals.Values)
            {
                byte[] bytes;
                string reason, text = TextOf(rival.Witness);
                if (rival.IsWitnessUnread || text == (rival.WitnessText ?? ""))
                    continue;
                if (RaceCfgText.TryFormat(rival.Witness.Write(), StandingCodec.MaxBytes, StandingCodec.MaxLines, out bytes, out reason)
                    && ports.Local.Replace(WitnessPath(rival), bytes, out reason))
                    rival.WitnessText = text;
                else
                    Warn("rival's witness log not written: player=" + rival.PlayerId + " reason=" + reason);
            }
        }
    }
}
