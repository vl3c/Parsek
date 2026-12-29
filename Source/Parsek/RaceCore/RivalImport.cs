using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>For whom the rivals' standings are brought.</summary>
    internal sealed class ImportingPlayer
    {
        internal string PlayerId;
        internal string RaceId;
        internal StandingLook Look;
        /// <summary>Of a game that joined and does not know yet what the others shared: they are not news to it.</summary>
        internal bool IsNewcomer;
        /// <summary>The race's own file was read. Without it nobody knows whether there is an end.</summary>
        internal bool HasRules;
        /// <summary>The house rule asks for the standing in which a date was first shared (design 7.11).</summary>
        internal bool NoRetakes;
        /// <summary>The end in the race's file; null for none. The one that counts now is <see cref="RaceStages.CurrentEnd"/>.</summary>
        internal DateTime? RaceEnd;
        internal OwnMirrorState Mirror;
        /// <summary>A standing of the own mirror was in the shared folder when that was last asked.</summary>
        internal bool HadShared;
    }

    /// <summary>
    /// Brings the rivals' standings and the files they name into <c>rivals/</c> (design 6.3, 7.6). For each
    /// rival it goes down from the highest number to the first standing that is complete, which is in effect
    /// at once; the flights' files follow (RivalImport.Files.cs), and RivalImport.Outcome.cs says what all that
    /// means for the player. Everything a rival's folder can hold comes to one rival's own reasons: it never
    /// throws and never holds up another one.
    ///
    /// <para>There is one for a visit of the save. It remembers what the files in
    /// <c>rivals/</c> say by themselves, and which of the rival's files were wrong.</para>
    /// </summary>
    internal sealed partial class RivalImport
    {
        private const string Tag = "RaceSync";
        /// <summary>After so many polls a file that is still wrong, or a folder that still cannot be read, is not waited for.</summary>
        internal const int PatientPolls = 3;

        private readonly SortedDictionary<string, RivalState> rivals = new SortedDictionary<string, RivalState>(StringComparer.Ordinal);
        /// <summary>The requests that have no answer yet, by their shared path.</summary>
        private readonly Dictionary<string, Action<RaceArrival>> open = new Dictionary<string, Action<RaceArrival>>(StringComparer.Ordinal);
        /// <summary>Of those, the ones of <see cref="AskFirstOnes"/>, answered or not.</summary>
        private readonly HashSet<string> firstOnes = new HashSet<string>(StringComparer.Ordinal);
        private bool firstOnesAnswered;
        private SyncPorts ports;
        private ImportingPlayer self;
        /// <summary>What the transport brought and <see cref="Step"/> has not looked at.</summary>
        private readonly List<RaceArrival> arrivals = new List<RaceArrival>();
        private readonly HashSet<string> said = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The players' folder was not listed yet in this poll.</summary>
        private bool waitsForPlayers;
        private bool playersSettled;
        private int failedLists;
        private bool offline;

        /// <summary>The look at the shared folder that the poll belongs to: the export asks whose folder it is.</summary>
        internal SharedOwnFiles Poll { get; private set; }

        /// <summary>Each listed rival's newest complete standing is in effect or was refused, or there is none.</summary>
        internal bool IsSettled
        {
            get
            {
                if (Poll == null || waitsForPlayers || !playersSettled || offline)
                    return false;
                foreach (RivalState rival in rivals.Values)
                {
                    if (!rival.Settled)
                        return false;
                }
                return true;
            }
        }

        internal void Begin(SyncPorts syncPorts, SharedOwnFiles poll, ImportingPlayer player)
        {
            // The cache would change under a Mission Rewatch, which puts the save's folder back at its end.
            if (!RaceFreeze.WritesAllowed(out _))
                return;
            LetGo();
            Poll = poll;
            offline = playersSettled = isConcluded = isPruned = false;
            waitsForPlayers = true;
            ReadKnown(syncPorts, player);
            wroteWitness = false;
            pollAt = ports.Clock.UtcNow;
            foreach (RivalState rival in rivals.Values)
                rival.BeginPoll();
            List(RacePaths.SharedPlayers, RacePlayerFolders.MaxEntries, TakePlayers);
        }

        /// <summary>
        /// Everything that is asked for is let go: nothing of a rival may be taken in now. The next
        /// <see cref="Begin"/> asks anew, and what is in the cache by then is not copied twice.
        /// </summary>
        internal void Pause()
        {
            // The transport would bring into the cache what nobody waits for any more.
            foreach (string asked in open.Keys)
                ports.Transport.Forget(asked);
            LetGo();
        }

        private void LetGo()
        {
            Poll = null;
            open.Clear();
            firstOnes.Clear();
            firstOnesAnswered = false;
            arrivals.Clear();
            openFiles = openChecks = 0;
            foreach (RivalState rival in rivals.Values)
                rival.StopAsking();
        }

        /// <summary>What the cache says holds without the shared folder, which can be away or go away at any time.</summary>
        private void ReadKnown(SyncPorts syncPorts, ImportingPlayer player)
        {
            ports = syncPorts;
            // The race's file was put back since: which standing is the last before the end was not known.
            if (self != null && self.RaceEnd != player.RaceEnd)
            {
                Stages = null;
                foreach (RivalState rival in rivals.Values)
                {
                    rival.AfterEnd.Clear();
                    rival.CacheRead = false;
                }
            }
            self = player;
            ReadIndex(ports.Local);
            foreach (KeyValuePair<string, string> known in folders)
                StateOf(known.Key);
            foreach (RivalState rival in rivals.Values)
                ReadCache(rival);
            FindStages();
            CompareReceipts();
        }

        /// <summary>An answer of the transport to one of the import's requests; any other is passed over.</summary>
        internal void Take(RaceArrival arrival)
        {
            if (open.ContainsKey(arrival.SharedPath))
                arrivals.Add(arrival);
        }

        private void TakeArrivals()
        {
            // One can ask for more, and the last of them can be that the folder went away.
            foreach (RaceArrival arrival in arrivals.ToArray())
                TakeArrival(arrival);
            arrivals.Clear();
        }

        private void TakeArrival(RaceArrival arrival)
        {
            Action<RaceArrival> take;
            if (!open.TryGetValue(arrival.SharedPath, out take))
                return;
            open.Remove(arrival.SharedPath);
            if (arrival.Reason != RaceReadReasons.Offline)
            {
                take(arrival);
                return;
            }
            offline = true;
            open.Clear();
            openFiles = openChecks = 0;
            foreach (RivalState rival in rivals.Values)
                rival.StopAsking();
        }

        private void List(string directory, int maxEntries, Action<RaceArrival> take)
        {
            open[directory] = take;
            ports.Transport.RequestListing(directory, maxEntries);
        }

        private void Copy(string sharedPath, string localPath, int maxBytes, string proof, Action<RaceArrival> take)
        {
            open[sharedPath] = take;
            ports.Transport.RequestCopy(new RaceCopyRequest
            {
                Direction = RaceCopyDirection.ToLocal, SharedPath = sharedPath, LocalPath = localPath, MaxBytes = maxBytes, Proof = proof,
            });
        }

        // ------------------------------------------------------------------ who is there

        private void TakePlayers(RaceArrival arrival)
        {
            waitsForPlayers = false;
            bool failed = IsFailure(arrival.Reason);
            if (arrival.Reason != null)
                Warn("rivals not listed: reason=" + arrival.Reason);
            failedLists = failed ? failedLists + 1 : 0;
            playersSettled = failedLists == 0 || failedLists >= PatientPolls;
            foreach (string name in arrival.Names ?? new string[0])
            {
                if (!RaceIds.IsPlayerId(name) || name == self.PlayerId)
                    continue;
                RivalState rival = StateOf(name);
                rival.IsThere = true;
                AskRival(rival);
            }
            // One of whom only the cache knows.
            foreach (RivalState rival in rivals.Values)
            {
                if (rival.Unanswered != 0)
                    continue;
                rival.Unlisted = arrival.Reason != null;
                Walk(rival);
            }
        }

        private RivalState StateOf(string playerId)
        {
            RivalState rival;
            if (rivals.TryGetValue(playerId, out rival))
                return rival;
            string folder;
            if (!folders.TryGetValue(playerId, out folder))
                folders[playerId] = folder = RaceIds.ShortId(playerId, new HashSet<string>(folders.Values, StringComparer.Ordinal));
            rivals[playerId] = rival = new RivalState(playerId, RacePaths.RivalFolder(folder));
            byte[] bytes;
            string reason, path = rival.CacheDir + "/" + RaceManifestCodec.PlayerFileName;
            if (ports.Local.TryRead(path, RaceCfgText.MaxBytes, out bytes, out reason))
                rival.Record = ReadRecord(bytes, playerId, out reason);
            if (reason != null && reason != RaceReadReasons.NotFound)
                Warn("rival's kept join record not used: player=" + playerId + " reason=" + reason);
            return rival;
        }

        private void AskRival(RivalState rival)
        {
            // One who is new since the poll began.
            if (!rival.CacheRead)
                ReadCache(rival);
            rival.Unanswered = 3;
            List(RacePaths.SharedStandings(rival.PlayerId), OwnMirror.MaxEntries, a => TakeNames(rival, a, true));
            List(RacePaths.SharedPayload(rival.PlayerId), MaxPayloadEntries, a => TakeNames(rival, a, false));
            List(RacePaths.SharedTrees(rival.PlayerId), MaxPayloadEntries, a => TakeNames(rival, a, false));
            // Written once, at the join.
            if (rival.Record != null)
                return;
            rival.Unanswered++;
            Copy(RacePaths.SharedPlayer(rival.PlayerId) + "/" + RaceManifestCodec.PlayerFileName,
                RacePaths.RivalIncoming(rival.CacheDir, RaceManifestCodec.PlayerFileName), RaceCfgText.MaxBytes, null, a => TakeRecord(rival, a));
        }

        private void TakeRecord(RivalState rival, RaceArrival arrival)
        {
            string reason = arrival.Reason, path = RacePaths.RivalIncoming(rival.CacheDir, RaceManifestCodec.PlayerFileName);
            byte[] bytes = null;
            if (reason == null && ports.Local.TryRead(path, RaceCfgText.MaxBytes, out bytes, out reason))
                rival.Record = ReadRecord(bytes, rival.PlayerId, out reason);
            if (arrival.Reason == null)
                Discard(path);
            if (reason == null)
                rival.NewRecord = bytes;
            else
                Warn("rival's join record not used: player=" + rival.PlayerId + " reason=" + reason);
            rival.Failed |= IsFailure(reason);
            CountAnswer(rival);
        }

        private static PlayerManifest ReadRecord(byte[] bytes, string playerId, out string reason)
        {
            ConfigNode node;
            PlayerManifest player;
            if (!RaceCfgText.TryParse(bytes, out node, out reason) || !RaceManifestCodec.TryReadPlayer(node, out player, out reason))
                return null;
            if (player.PlayerId == playerId)
                return player;
            reason = RacePlayerFolders.ReasonPlayerIdMismatch;
            return null;
        }

        private void TakeNames(RivalState rival, RaceArrival arrival, bool standings)
        {
            if (arrival.Reason != null)
            {
                Warn("rival's folder not listed: folder=" + arrival.SharedPath + " reason=" + arrival.Reason);
                rival.Unlisted = true;
                rival.Failed |= IsFailure(arrival.Reason);
                rival.ListFailed |= arrival.Reason != RaceReadReasons.NotFound;
            }
            string[] names = arrival.Names ?? new string[0];
            var ignored = new List<string>();
            if (standings)
                rival.Seqs = OwnMirror.GivenOut(names, ignored);
            else
            {
                rival.Listed.UnionWith(names);
                foreach (string name in names)
                {
                    string why;
                    if (arrival.SharedPath + "/" + name != RacePaths.SharedTrees(rival.PlayerId) && !RaceFileNames.TryParse(name, out _, out why))
                        ignored.Add(name + ":" + why);
                }
            }
            // A copy on its way leaves such a name for a moment.
            ignored.RemoveAll(name => name.EndsWith(":" + RaceFileNames.IgnoredTemporary, StringComparison.Ordinal));
            if (ignored.Count > 0)
                Warn(string.Format(CultureInfo.InvariantCulture, "rival's files ignored: folder={0} count={1} first={2}",
                    arrival.SharedPath, ignored.Count, ignored[0]));
            CountAnswer(rival);
        }

        private void CountAnswer(RivalState rival)
        {
            if (--rival.Unanswered == 0)
                Walk(rival);
        }

        /// <summary>Whether the reason says something of this PC or of the way there, and not of the rival's file.</summary>
        private static bool IsFailure(string reason)
        {
            return reason != null && (reason.StartsWith(RaceReadReasons.IoPrefix, StringComparison.Ordinal)
                || reason.StartsWith(RaceReadReasons.FrozenPrefix, StringComparison.Ordinal));
        }

        // ------------------------------------------------------------------ which standing is in effect

        private void Walk(RivalState rival)
        {
            rival.IsWithoutRecord = rival.Record == null && rival.Seqs.Count > 0;
            // Without a record nobody can tell whose race his standings are of.
            if (rival.Unlisted || rival.Record == null || !IsOfThisRace(rival))
                rival.Seqs.Clear();
            // What was refused before would be taken as new.
            if (rival.IsWitnessUnread)
            {
                rival.Seqs.Clear();
                rival.Unlisted = rival.Failed = true;
            }
            Next(rival);
        }

        private bool IsOfThisRace(RivalState rival)
        {
            return RaceSlots.IsOfRace(rival.Record, self.RaceId);
        }

        private void Next(RivalState rival)
        {
            int seq = NextSeq(rival);
            // All that can have a turn had one: the round begins anew, at once if this poll gave none.
            if (seq == 0 && rival.Turns < MaxRereads && rival.HadTurn.Count > 0)
            {
                rival.HadTurn.Clear();
                if (rival.Turns == 0)
                    seq = NextSeq(rival);
            }
            if (seq == 0)
            {
                rival.Walked = true;
                if (!rival.Unlisted)
                    rival.NewestSeq = rival.Seqs.Count > 0 ? rival.Seqs[rival.Seqs.Count - 1] : 0;
                CheckNumbers(rival);
                KeepRecord(rival);
                rival.FailedPolls = rival.Failed ? rival.FailedPolls + 1 : 0;
                rival.Settled = rival.FailedPolls == 0 || rival.FailedPolls >= PatientPolls;
                AskFirstOnes(rival);
                PlanFiles(rival);
                CheckAgain(rival);
                return;
            }
            rival.Tried.Add(seq);
            RefusedStanding row = rival.Witness.RefusalOf(seq);
            if (row != null)
            {
                rival.Turns++;
                rival.HadTurn.Add(seq);
            }
            if (row == null || row.File == null)
                AskStanding(rival, seq);
            else
                AskFault(rival, row, isRight =>
                {
                    if (isRight)
                    {
                        ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                            "rival's file is right again: player={0} seq={1} file={2}", rival.PlayerId, seq, row.File));
                        ClearRefusalsFor(rival, row);
                    }
                    AskStanding(rival, seq);
                });
        }

        /// <summary>Asks for the file for which a standing was refused, unless that was done in this poll.</summary>
        private void AskFault(RivalState rival, RefusedStanding row, Action<bool> then)
        {
            RivalFile file = RivalFile.Named(row.File, row.FileProof);
            RaceFileName before;
            RaceFileNames.TryParse(row.File, out before, out _);
            // A standing in effect needs its own bytes of a tree file, and one that names it with others does not take them away.
            if (file != null && !rival.Asked.Contains(file.Name) && !WantsOther(rival.Shared, file) && !WantsOther(rival.BeforeEnd, file))
                AskFile(rival, file, then);
            else if (file != null)
                then(false);
            // The owner took the older standing away, so there is nothing that it does not connect to.
            else if (!rival.Seqs.Contains(before.Seq))
                then(true);
            else
                Reread(rival, before.Seq, (proof, bytes, reason) => then(proof == row.FileProof));
        }

        private static bool WantsOther(Standing standing, RivalFile file)
        {
            return standing != null && file.IsTree && RivalFile.Of(standing).Exists(f => f.Name == file.Name && f.Proof != file.Proof);
        }

        /// <summary>
        /// The next standing to look at: down to the one in effect, and below it only for the last one before
        /// the race's end. 0: there is none.
        /// </summary>
        private int NextSeq(RivalState rival)
        {
            for (int i = rival.Seqs.Count - 1; i >= 0; i--)
            {
                int seq = rival.Seqs[i];
                if (seq < rival.AppliedSeq && (!IsAfterEnd(rival.Shared) || seq <= (rival.BeforeEnd?.Seq ?? 0)))
                    return 0;
                if (!rival.Tried.Contains(seq) && !rival.Cached.Contains(seq) && !rival.AfterEnd.Contains(seq) && MayTake(rival, seq))
                    return seq;
            }
            return 0;
        }

        /// <summary>
        /// Asks for all standings at once that <see cref="IsWantedOld"/> names and that are not here. Their files can
        /// be gone from the rival's folder, and nothing needs them. So can those of the one that the rival names as counting,
        /// when an earlier end was heard of late.
        /// </summary>
        private void AskFirstOnes(RivalState rival)
        {
            foreach (int seq in rival.Seqs)
            {
                string name = RaceFileNames.Standing(seq), shared = RacePaths.SharedStandings(rival.PlayerId) + "/" + name;
                if (rival.Cached.Contains(seq) || !IsWantedOld(rival, seq) && !IsNamedByCounts(rival, seq) || open.ContainsKey(shared))
                    continue;
                string path = RacePaths.RivalIncoming(rival.CacheDir, name);
                firstOnes.Add(shared);
                Copy(shared, path, StandingCodec.MaxBytes, null, arrival => TakeFirstOne(rival, seq, path, arrival));
            }
        }

        private void TakeFirstOne(RivalState rival, int seq, string path, RaceArrival arrival)
        {
            string reason = arrival.Reason, proof = arrival.Proof, seen = rival.Witness.ProofOf(seq);
            byte[] bytes;
            Standing standing;
            firstOnesAnswered = true;
            // The newest one can have been withdrawn since: then this one is the walk's, which asks for its files.
            bool isNamed = IsNamedByCounts(rival, seq);
            if (!IsWantedOld(rival, seq) && !isNamed)
            {
                Discard(path);
                return;
            }
            // Other bytes than the one in effect proves are looked into by CheckAgain.
            bool isContradicted = rival.Shared.PrevSeq == seq && rival.Shared.PrevHash != proof;
            // The same bytes as before are no news.
            if (reason == null && rival.Witness.RefusalOf(seq)?.Proof != proof && !isContradicted
                && ports.Local.TryRead(path, StandingCodec.MaxBytes, out bytes, out reason)
                && (seen == null || seen == proof || TakesOtherBytes(rival, seq, proof, bytes))
                // The one that counts at the end waits for its files, and the walk takes it then; not when the rival itself names it.
                && RivalStandingCheck.Judge(bytes, rival.PlayerId, seq, name => true, out standing, out reason) == RivalStandingUse.Applies
                && (isNamed && rival.Shared.Counts.Share.Proof == proof || !IsLastBeforeEnd(rival, standing)) && FitsHistory(rival, standing, proof))
            {
                Apply(rival, standing, proof, path);
                isChanged = isIndexDue = true;
                // Its own dates can ask for more.
                AskFirstOnes(rival);
            }
            if (reason != null)
                Info("rival's older standing not used", rival, seq, reason);
            Discard(path);
            CheckAgain(rival);
        }

        /// <summary>
        /// Whether one of them has no answer yet. The board does not wait for it, and this player's own share does not
        /// (design 7.6); a message about a first does, which the rule could take back a moment later.
        /// </summary>
        internal bool AwaitsFirstOnes
        {
            get
            {
                foreach (string shared in firstOnes)
                {
                    if (open.ContainsKey(shared))
                        return true;
                }
                return false;
            }
        }

        /// <summary>Whether one of them was answered since the last call: the board is another one, or a message waited.</summary>
        internal bool TakeFirstOnesAnswered()
        {
            bool answered = firstOnesAnswered;
            firstOnesAnswered = false;
            return answered;
        }

        /// <summary>Whether a standing older than the one in effect is a later one before the end than the one known.</summary>
        private bool IsLastBeforeEnd(RivalState rival, Standing standing)
        {
            return standing.Seq < rival.AppliedSeq && standing.Seq > (rival.BeforeEnd?.Seq ?? 0) && IsAfterEnd(rival.Shared) && !IsAfterEnd(standing);
        }

        /// <summary>
        /// Refused standings have their turn a few at a poll, whatever a folder is filled with. One that the standing
        /// after it contradicts is not taken in the place of that one: nobody can tell which of the two was changed.
        /// </summary>
        private static bool MayTake(RivalState rival, int seq)
        {
            if (rival.Witness.RefusalOf(seq) != null)
                return rival.Turns < MaxRereads && !rival.HadTurn.Contains(seq);
            string name = RaceFileNames.Standing(seq);
            foreach (RefusedStanding row in rival.Witness.Refused.Values)
            {
                if (row.File == name)
                    return false;
            }
            return true;
        }

        /// <summary>Null, or why the file is still there.</summary>
        private string Discard(string path)
        {
            string reason;
            ports.Local.Delete(path, out reason);
            return reason;
        }

        private void AskStanding(RivalState rival, int seq)
        {
            string name = RaceFileNames.Standing(seq);
            Copy(RacePaths.SharedStandings(rival.PlayerId) + "/" + name, RacePaths.RivalIncoming(rival.CacheDir, name),
                StandingCodec.MaxBytes, null, a => TakeStanding(rival, seq, a));
        }

        private void TakeStanding(RivalState rival, int seq, RaceArrival arrival)
        {
            string reason = arrival.Reason, path = RacePaths.RivalIncoming(rival.CacheDir, RaceFileNames.Standing(seq));
            string seen = rival.Witness.ProofOf(seq);
            byte[] bytes = null;
            RefusedStanding row = rival.Witness.RefusalOf(seq);
            // The same bytes as before are no news.
            if (reason == null && row?.Proof != arrival.Proof)
                ports.Local.TryRead(path, StandingCodec.MaxBytes, out bytes, out reason);
            if (bytes != null && (seen == null || seen == arrival.Proof || TakesOtherBytes(rival, seq, arrival.Proof, bytes)))
                Judge(rival, seq, arrival.Proof, bytes, path);
            else if (reason == RaceReadReasons.TooLarge && seen != null)
                TakesOtherBytes(rival, seq, null, null);
            else if (reason == RaceReadReasons.TooLarge)
                RefuseOwnBytes(rival, seq, null, reason);
            else if (IsFailure(reason))
            {
                rival.Failed = true;
                Warn("rival's standing not copied", rival, seq, reason);
            }
            Discard(path);
            Next(rival);
        }

        private void Judge(RivalState rival, int seq, string proof, byte[] bytes, string path)
        {
            Standing standing;
            string reason;
            RivalStandingUse use = RivalStandingCheck.Judge(bytes, rival.PlayerId, seq,
                name => rival.Listed.Contains(name) || rival.Here.Contains(name), out standing, out reason);
            RefusedStanding row = rival.Witness.RefusalOf(seq);
            if (use == RivalStandingUse.Refused)
            {
                RefuseOwnBytes(rival, seq, proof, reason);
                return;
            }
            if (row != null)
                ClearRefusal(rival, row);
            switch (use)
            {
                case RivalStandingUse.Applies:
                    if (FitsHistory(rival, standing, proof) && !NamesFileAtFault(rival, standing, proof))
                        Apply(rival, standing, proof, path);
                    break;
                case RivalStandingUse.NewerFormat:
                    // Kept for the update that reads it; the walk goes on to one that this build can use.
                    if (seq > rival.AppliedSeq && Keep(rival, seq, path))
                        rival.NewerSeq = Math.Max(rival.NewerSeq, seq);
                    Info("rival's standing is of a newer race format", rival, seq, null);
                    break;
                default:
                    Info("rival's standing is still arriving", rival, seq, reason);
                    break;
            }
        }

        private void Apply(RivalState rival, Standing standing, string proof, string path)
        {
            bool isNewest = standing.Seq > rival.AppliedSeq, isLast = IsLastBeforeEnd(rival, standing);
            if (!isNewest && IsAfterEnd(standing))
                rival.AfterEnd.Add(standing.Seq);
            if (!isNewest && !isLast && !IsWantedOld(rival, standing.Seq) && !IsNamedByCounts(rival, standing.Seq))
                return;
            if (!Keep(rival, standing.Seq, path))
                return;
            rival.Right.Add(standing.Seq);
            if (rival.Witness.ProofOf(standing.Seq) == null)
            {
                rival.Witness.See(standing.Seq, new SeenStanding { Proof = proof, FirstSeenUtc = ports.Clock.UtcNow });
                rival.Fresh.Add(standing.Seq);
            }
            if (isNewest)
            {
                ClearRefusalsUpTo(rival, standing.Seq);
                rival.Shared = standing;
                FindBeforeEnd(rival);
            }
            else if (isLast)
                rival.BeforeEnd = standing;
            else
                rival.Older[standing.Seq] = standing;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "rival's standing applied: player={0} seq={1} flights={2} stamp={3}{4}",
                rival.PlayerId, standing.Seq, standing.Recordings.Count, RaceTimestamp.Format(standing.ExportedRealTime), isNewest ? "" : isLast ? " as the last before the end" : IsCounted(rival, standing.Seq) || IsNamedByCounts(rival, standing.Seq) ? " as counted" : " for its dates"));
        }

        /// <summary>Moves a standing to where the next scene load finds it.</summary>
        private bool Keep(RivalState rival, int seq, string path)
        {
            string kept = RacePaths.RivalStandings(rival.CacheDir) + "/" + RaceFileNames.Standing(seq), reason;
            // One that is there under the name did not read, or the walk had not come here.
            if (ports.Local.Delete(kept, out reason) && ports.Local.Move(path, kept, out reason))
            {
                rival.Cached.Add(seq);
                // One under the same number may have said something else.
                rival.Older.Remove(seq);
                rival.KeptOf = null;
                return true;
            }
            rival.Failed = true;
            Warn("rival's standing not kept", rival, seq, reason);
            return false;
        }

        private bool IsAfterEnd(Standing standing)
        {
            return standing != null && KeepRule.IsAfterEnd(standing.ExportedRealTime, Stages != null ? Stages.CurrentEnd : self.RaceEnd);
        }

        // ------------------------------------------------------------------ what is here

        /// <summary>
        /// Lists the rival's cache, and reads the standings in effect when that was not done yet or one of
        /// them is gone since.
        /// </summary>
        private void ReadCache(RivalState rival)
        {
            if (rival.Witness == null || rival.IsWitnessUnread)
            {
                ReadWitness(rival);
                rival.CacheRead = false;
            }
            var seqs = new List<int>();
            foreach (string name in ListLocal(RacePaths.RivalStandings(rival.CacheDir)))
            {
                RaceFileName file;
                if (RaceFileNames.TryParse(name, out file, out _) && file.FileKind == RaceFileKind.Standing)
                    seqs.Add(file.Seq);
            }
            seqs.Sort();
            rival.Here.Clear();
            rival.Here.UnionWith(ListLocal(RacePaths.RivalPayload(rival.CacheDir)));
            rival.Here.UnionWith(ListLocal(RacePaths.RivalTrees(rival.CacheDir)));
            if (rival.CacheRead && (rival.Shared == null || seqs.Contains(rival.Shared.Seq))
                && (rival.BeforeEnd == null || seqs.Contains(rival.BeforeEnd.Seq)))
                return;
            rival.CacheRead = true;
            rival.Cached.Clear();
            rival.Older.Clear();
            rival.KeptOf = null;
            rival.Cached.UnionWith(seqs);
            rival.Shared = null;
            rival.NewerSeq = 0;
            for (int i = seqs.Count - 1; i >= 0 && rival.Shared == null; i--)
                rival.Shared = ReadKept(rival, seqs[i]);
            FindBeforeEnd(rival);
            ClearSettled(rival);
        }

        private string[] ListLocal(string directory)
        {
            string[] names;
            string reason;
            if (!ports.Local.TryList(directory, MaxPayloadEntries, out names, out reason) && reason != RaceReadReasons.NotFound)
                Warn("rival's cache not listed: folder=" + directory + " reason=" + reason);
            return names ?? new string[0];
        }

        /// <summary>
        /// A standing of the cache; null when it cannot be used. One that is damaged there counts as not
        /// here, so it is fetched again.
        /// </summary>
        private Standing ReadKept(RivalState rival, int seq)
        {
            byte[] bytes;
            string reason, proof = null, seen = rival.Witness.ProofOf(seq);
            Standing standing = null;
            RivalStandingUse use = RivalStandingUse.Refused;
            if (ports.Local.TryRead(RacePaths.RivalStandings(rival.CacheDir) + "/" + RaceFileNames.Standing(seq), StandingCodec.MaxBytes, out bytes, out reason))
            {
                proof = RaceHash.Proof256(bytes);
                // Its files were listed when it was put there.
                if (seen != null && seen != proof)
                    reason = RaceReadReasons.OtherBytes;
                else
                    use = RivalStandingCheck.Judge(bytes, rival.PlayerId, seq, name => true, out standing, out reason);
            }
            if (proof != null && rival.Witness.RefusalOf(seq)?.Proof == proof)
            {
                rival.Cached.Remove(seq);
                return null;
            }
            if (use == RivalStandingUse.Applies && seen == null)
                rival.Witness.See(seq, new SeenStanding { Proof = proof, FirstSeenUtc = ports.Clock.UtcNow });
            if (use == RivalStandingUse.NewerFormat)
                rival.NewerSeq = Math.Max(rival.NewerSeq, seq);
            else if (use != RivalStandingUse.Applies)
            {
                rival.Cached.Remove(seq);
                Warn("rival's kept standing not used", rival, seq, reason);
            }
            return standing;
        }

        /// <summary>The last standing before the end among those of the cache, when the one in effect is a later one.</summary>
        private void FindBeforeEnd(RivalState rival)
        {
            rival.BeforeEnd = null;
            if (!IsAfterEnd(rival.Shared))
                return;
            var older = new List<int>(rival.Cached);
            older.RemoveAll(seq => seq >= rival.Shared.Seq || rival.AfterEnd.Contains(seq));
            older.Sort();
            for (int i = older.Count - 1; i >= 0 && rival.BeforeEnd == null; i--)
            {
                Standing standing = ReadKept(rival, older[i]);
                if (standing != null && !IsAfterEnd(standing))
                    rival.BeforeEnd = standing;
                else if (standing != null)
                    rival.AfterEnd.Add(older[i]);
            }
        }

        // ------------------------------------------------------------------ the log

        // A poll finds the same as the one before it, so each is said once in a visit of the save.
        private void Warn(string line)
        {
            if (said.Add(line))
                ParsekLog.Warn(Tag, line);
        }

        private void Warn(string what, RivalState rival, int seq, string reason)
        {
            Warn(ImportLine(what, rival, seq, reason));
        }

        private void Info(string line)
        {
            if (said.Add(line))
                ParsekLog.Info(Tag, line);
        }

        private void Info(string what, RivalState rival, int seq, string reason)
        {
            Info(ImportLine(what, rival, seq, reason));
        }

        private static string ImportLine(string what, RivalState rival, int seq, string reason)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}: player={1} seq={2}{3}", what, rival.PlayerId, seq,
                reason != null ? " reason=" + reason : "");
        }
    }
}
