using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Deletes what is of no use any more from what this PC keeps of a rival (design 6.3, "What is kept"; 7.6): the
    // rule is the one by which the rival clears the shared folder. Nobody is on the way to one of these
    // files, so it is done at once, but never in a flight: no import runs there.
    internal sealed partial class RivalImport
    {
        /// <summary>The deletions of one poll: they happen in one frame.</summary>
        private const int MostDeleted = 100;

        /// <summary>In this poll the cache was gone through.</summary>
        private bool isPruned;

        private void Prune()
        {
            isPruned = true;
            if (!self.HasRules || !RaceFreeze.WritesAllowed(out _))
                return;
            int left = MostDeleted;
            foreach (RivalState rival in rivals.Values)
            {
                DeleteStrayCopies(rival);
                if (rival.Shared != null && rival.Record != null && IsOfThisRace(rival))
                    left -= Prune(rival, left);
            }
        }

        /// <summary>
        /// A standing or a join record that got here as the scene ended was never judged, and it is asked for again
        /// only while it is of use. A rival has a few of them at the most.
        /// </summary>
        private void DeleteStrayCopies(RivalState rival)
        {
            string[] names;
            if (!ports.Local.TryList(RacePaths.RivalIncoming(rival.CacheDir, "").TrimEnd('/'), OwnMirror.MaxEntries, out names, out _))
                return;
            foreach (string name in names)
            {
                RaceFileKind kind;
                string whole = KeepRule.WholeName(name);
                string shared = whole == RaceManifestCodec.PlayerFileName ? RacePaths.SharedPlayer(rival.PlayerId) + "/" + whole
                    : KeepRule.IsOurs(name, out kind) && kind == RaceFileKind.Standing ? RacePaths.SharedStandings(rival.PlayerId) + "/" + whole : null;
                if (shared != null && !open.ContainsKey(shared) && Discard(RacePaths.RivalIncoming(rival.CacheDir, name)) == null)
                    ParsekLog.Info("RaceSync", "rival's stray copy deleted: player=" + rival.PlayerId + " file=" + name);
            }
        }

        /// <returns>How many files were deleted.</returns>
        private int Prune(RivalState rival, int most)
        {
            // A newer standing that is not in effect for one wrong file still names the right ones.
            foreach (RefusedStanding row in rival.Witness.Refused.Values)
            {
                if (row.File != null && row.Seq > rival.AppliedSeq)
                    return 0;
            }
            KeepRule kept = WhatIsKept(rival);
            if (kept == null || most <= 0)
                return 0;
            var standings = new List<int>(rival.Cached);
            // Those of a newer race format wait for the update that reads them.
            standings.RemoveAll(seq => seq > rival.AppliedSeq || kept.Names.Contains(RaceFileNames.Standing(seq)));
            var files = new List<string>(rival.Here);
            files.RemoveAll(name => kept.Names.Contains(KeepRule.WholeName(name)) || !KeepRule.IsOurs(name, out _));
            int deleted = 0;
            string first = null;
            foreach (int seq in standings)
            {
                string name = RaceFileNames.Standing(seq);
                if (deleted >= most || !DeleteKept(rival, RacePaths.RivalStandings(rival.CacheDir), name))
                    continue;
                rival.Cached.Remove(seq);
                rival.Older.Remove(seq);
                // Not asked for again: it was here, so it is known not to be the last before the end.
                rival.AfterEnd.Add(seq);
                first = first ?? name;
                deleted++;
            }
            int others = 0;
            foreach (string name in files)
            {
                RaceFileKind kind;
                KeepRule.IsOurs(name, out kind);
                if (deleted + others >= most
                    || !DeleteKept(rival, kind == RaceFileKind.Tree ? RacePaths.RivalTrees(rival.CacheDir) : RacePaths.RivalPayload(rival.CacheDir), name))
                    continue;
                rival.Here.Remove(name);
                rival.Proven.Remove(name);
                first = first ?? name;
                others++;
            }
            if (first != null)
                ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture, "rival's old files deleted: player={0} standings={1} others={2} first={3}",
                    rival.PlayerId, deleted, others, first));
            return deleted + others;
        }

        private bool DeleteKept(RivalState rival, string directory, string name)
        {
            string reason = Discard(directory + "/" + name);
            if (reason != null)
                Warn("rival's old file not deleted: player=" + rival.PlayerId + " file=" + name + " reason=" + reason);
            return reason == null;
        }

        /// <summary>Null while a standing that decides does not read: then nothing is known to be of no use.</summary>
        private KeepRule WhatIsKept(RivalState rival)
        {
            var seqs = new List<int>(rival.Cached);
            seqs.RemoveAll(seq => seq > rival.AppliedSeq);
            seqs.Sort();
            int beforeEnd = LastBeforeEnd(rival)?.Seq ?? 0;
            // The same standings give the same answer without being read again; Keep forgets it for a new one.
            List<int> counted = Stages.CountedOf(rival.PlayerId);
            int? keptAfter = Stages.KeptAfter(rival.PlayerId);
            string of = string.Format(CultureInfo.InvariantCulture, "{0}/{1}/{2}/{3}", string.Join(" ", seqs), beforeEnd, string.Join(" ", counted), keptAfter);
            if (rival.KeptOf != of)
                rival.Kept = KeepRule.For(seqs, beforeEnd, counted, keptAfter, seq => KeptOf(rival, seq));
            rival.KeptOf = of;
            return rival.Kept;
        }

        /// <summary>
        /// The standing that counts at the current end, which can be the one in effect; null with none, or without an end. It is the one
        /// that the rival's own newest standing names; a later one from before the end is of another computer that wrote in the rival's name.
        /// </summary>
        private Standing LastBeforeEnd(RivalState rival)
        {
            StandingCounts counts = rival.Shared?.Counts;
            if (counts != null && counts.At == Stages.CurrentEnd)
            {
                Standing named = counts.Share.Seq > 0 && rival.Witness.ProofOf(counts.Share.Seq) == counts.Share.Proof ? KeptOf(rival, counts.Share.Seq) : null;
                if (named != null || counts.Share.Seq == 0)
                    return named;
            }
            return IsAfterEnd(rival.Shared) ? rival.BeforeEnd : Stages.CurrentEnd.HasValue ? rival.Shared : null;
        }

        /// <summary>A standing of the cache by its number; null when it is not here or does not read. Each is read once in a visit of the save.</summary>
        private Standing KeptOf(RivalState rival, int seq)
        {
            if (seq == rival.AppliedSeq)
                return rival.Shared;
            if (rival.BeforeEnd != null && rival.BeforeEnd.Seq == seq)
                return rival.BeforeEnd;
            Standing standing;
            if (!rival.Cached.Contains(seq))
                return null;
            if (!rival.Older.TryGetValue(seq, out standing))
                rival.Older[seq] = standing = ReadKept(rival, seq);
            return standing;
        }
    }
}
