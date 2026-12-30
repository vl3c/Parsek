using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // What the rivals' standings mean for this player: who has a seat, what is told, what a scene load finds
    // in the cache, and one verdict per rival.
    internal sealed partial class RivalImport
    {
        private const int IndexVersion = 1;
        private const string KeyIndexVersion = "indexVersion";
        private const string NodeRival = "RIVAL";
        /// <summary>The rival's folder under <c>rivals/</c>.</summary>
        private const string KeyFolder = "folder";
        /// <summary>What this player was told once and for all.</summary>
        private const string KeyTold = "told";

        /// <summary>This player is the fifth in the race's folder. Nothing of his is shared.</summary>
        internal const string ReasonNoSeat = "no-seat";
        private const string ToldSameSitePrefix = "same-site:";

        /// <summary>The rivals' folder names, by player id.</summary>
        private readonly Dictionary<string, string> folders = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly SortedDictionary<string, bool> told = new SortedDictionary<string, bool>(StringComparer.Ordinal);
        private bool indexRead;
        /// <summary>There was an index before this visit's first import: whoever is new since then joined meanwhile.</summary>
        private bool hadIndex;
        private string writtenIndex;

        /// <summary>The rivals who have no seat.</summary>
        private readonly HashSet<string> unseated = new HashSet<string>(StringComparer.Ordinal);
        private bool isConcluded;
        /// <summary>The verdicts of the last result are no longer true.</summary>
        private bool isChanged;
        private bool isIndexDue;
        private bool wasReceiving;
        private readonly Dictionary<string, string> loggedVerdicts = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Whether a step can come by something before the next poll, apart from what the transport does.</summary>
        internal bool HasWork => Poll != null && !offline && (arrivals.Count > 0 || mayAsk || IsSettled && !isConcluded || HasPartsWork);

        /// <summary>The rivals' results are in as of this look at the shared folder.</summary>
        internal bool IsConcludedAt(SharedOwnFiles poll)
        {
            return poll != null && Poll == poll && isConcluded;
        }

        /// <summary>How far the look at the rivals' folders is. <see cref="SyncResult.IsArriving"/> says whether all of it was there.</summary>
        /// <param name="isWorking">Something is still being asked or taken in.</param>
        internal RivalsLook LookAt(SharedOwnFiles poll, bool isWorking)
        {
            if (offline && Poll != null && Poll == poll)
                return RivalsLook.Offline;
            if (!IsConcludedAt(poll))
                return isWorking ? RivalsLook.UnderWay : RivalsLook.Failed;
            // After a few polls the import no longer waits for a folder that does not read. It is not looked at for that.
            bool isUnread = failedLists > 0;
            foreach (RivalState rival in rivals.Values)
                isUnread |= HasPart(rival) && (rival.Failed || rival.ListFailed);
            return isUnread ? RivalsLook.Failed : RivalsLook.Done;
        }

        private bool HasPart(RivalState rival)
        {
            return !unseated.Contains(rival.PlayerId) && (rival.Record == null || IsOfThisRace(rival));
        }

        /// <summary>
        /// Says in the result of a new run where the rivals stand: from the first one on, by what the cache of
        /// this PC says.
        /// </summary>
        internal void Report(SyncPorts syncPorts, ImportingPlayer player, SyncResult result)
        {
            StagesNow(syncPorts, player);
            Fill(result);
        }

        /// <summary>Goes on as far as it goes without waiting, and says in <paramref name="result"/> where it stands.</summary>
        internal void Step(SyncResult result)
        {
            if (Poll == null)
                return;
            TakeArrivals();
            AskForFiles();
            if (!isConcluded && IsSettled && !GoesThroughAgain())
            {
                isConcluded = true;
                Settle(result);
            }
            if (isConcluded && !isPruned)
                Prune();
            if (HasPartsWork && !offline)
                CheckParts();
            bool isIdle = !HasWork && !ports.Transport.HasWork;
            if (isIndexDue && (isConcluded || isIdle))
                WriteIndex();
            if (isIdle && !wroteWitness)
            {
                wroteWitness = true;
                WriteWitness();
            }
            if (isChanged)
                Fill(result);
        }

        /// <summary>Why this player writes no standing; null when he may.</summary>
        internal string HoldOwn(IRaceFolder local)
        {
            ReadIndex(local);
            return told.ContainsKey(ReasonNoSeat) ? ReasonNoSeat : null;
        }

        // ------------------------------------------------------------------ seats

        private void Settle(SyncResult result)
        {
            unseated.Clear();
            var players = new List<PlayerManifest>();
            foreach (RivalState rival in rivals.Values)
            {
                if (rival.Record != null && IsOfThisRace(rival))
                    players.Add(AsNow(rival));
            }
            PlayerManifest own = ReadOwn();
            if (own != null)
                players.Add(own);
            List<PlayerManifest> ignored, seated = RaceSlots.RacePlayers(players, out ignored);
            foreach (PlayerManifest player in ignored)
            {
                if (player != own)
                    unseated.Add(player.PlayerId);
                Warn("no seat: player=" + player.PlayerId);
            }
            if (own != null && !ignored.Contains(own))
                told.Remove(ReasonNoSeat);
            else if (own != null && !told.ContainsKey(ReasonNoSeat))
                Tell(result, ReasonNoSeat, "This game already has four players.");

            foreach (RivalState rival in rivals.Values)
            {
                if (!rival.IsNew || unseated.Contains(rival.PlayerId))
                    continue;
                rival.IsNew = false;
                // After the end only the final results are announced (design 7.2, Q-16); the board shows the player.
                if (KeepRule.IsAfterEnd(ports.Clock.UtcNow, Stages.CurrentEnd))
                    Info("joined after the end, not announced: player=" + rival.PlayerId);
                else
                    result.Messages.Add(NameOf(AsNow(rival)) + " joined the game");
            }
            if (own != null && seated.Contains(own))
                NoteClashes(seated, own, result);
            CompareReceipts();
            foreach (RivalState rival in rivals.Values)
                rival.Fresh.Clear();
            hadIndex = isIndexDue = isChanged = true;
        }

        /// <summary>The record brought up to date with the standing in effect, as <see cref="RaceSlots"/> wants it.</summary>
        private static PlayerManifest AsNow(RivalState rival)
        {
            return rival.Shared == null ? rival.Record : rival.Record.AsIn(rival.Shared);
        }

        private PlayerManifest ReadOwn()
        {
            byte[] bytes;
            string reason;
            PlayerManifest own = null;
            if (ports.Local.TryRead(RacePaths.OwnPlayer, RaceCfgText.MaxBytes, out bytes, out reason))
                own = ReadRecord(bytes, self.PlayerId, out reason);
            if (own == null)
                Warn("own join record not used, reason=" + reason);
            return own?.AsNow(self.Look.DisplayName, self.Look.Look, self.Look.SiteSlot, Poll.HighestSeq > 0 || !Poll.StandingsListed && self.HadShared,
                HasSharedAFlight, self.Look.Wears);
        }

        private bool HasSharedAFlight => self.Mirror.Latest != null && self.Mirror.Latest.Recordings.Count > 0;

        /// <summary>
        /// The join record goes beside the rival's first standing, so the cache alone can name him. Until it is
        /// there he is new to this player.
        /// </summary>
        private void KeepRecord(RivalState rival)
        {
            if (rival.NewRecord == null || rival.Shared == null)
                return;
            string path = rival.CacheDir + "/" + RaceManifestCodec.PlayerFileName, reason;
            bool isNew = hadIndex && !self.IsNewcomer && !ports.Local.Exists(path);
            if (!ports.Local.Replace(path, rival.NewRecord, out reason))
            {
                Warn("rival's join record not kept: player=" + rival.PlayerId + " reason=" + reason);
                return;
            }
            rival.NewRecord = null;
            rival.IsNew = isNew;
        }

        private static string NameOf(PlayerManifest player)
        {
            return RaceText.CleanName(player.DisplayName);
        }

        private void NoteClashes(List<PlayerManifest> seated, PlayerManifest own, SyncResult result)
        {
            bool hasLaunched = result.PublicState != null && result.PublicState.Recordings.Count + result.PublicState.NotReadyTrees.Count > 0
                || HasSharedAFlight || ports.Own.HasVessel();
            RaceClash clash = RaceSlots.ResolveClashes(seated, own.PlayerId, hasLaunched);
            if (clash.LookChanged)
            {
                PlayerManifest other = seated.Find(p => p != own && p.Look == own.Look);
                result.NewLook = clash.Look;
                result.Messages.Add(NameOf(other) + " already has your color. Yours changes at the next load.");
            }
            // With more in the shared folder than this save knows of (he started over), it cannot tell whether he
            // has launched, and nothing it says would go out.
            if (clash.SameSiteAs == null || Poll.HighestSeq > self.Mirror.HighestSeq)
                return;
            PlayerManifest neighbour = seated.Find(p => p.PlayerId == clash.SameSiteAs);
            Warn(string.Format(CultureInfo.InvariantCulture, "same space center: player={0} later={1} moveTo={2}",
                neighbour.PlayerId, clash.LaterAtSite, clash.MoveToSlot));
            if (clash.MoveToSlot >= 0)
            {
                result.NewSlot = clash.MoveToSlot;
                result.NewSlotMessage = NameOf(neighbour) + " joined at the same moment and has " + RaceSetupText.NumberOfSlot(own.SiteSlot)
                    + ". Yours is now " + RaceSetupText.NumberOfSlot(clash.MoveToSlot) + ", from the next scene on.";
                return;
            }
            // A later joiner who has not launched moves away, which is no clash that stays.
            string key = ToldSameSitePrefix + neighbour.PlayerId;
            if ((clash.LaterAtSite || neighbour.HasFlown) && !told.ContainsKey(key))
                Tell(result, key, NameOf(neighbour) + " has the same space center as you. You both keep it.");
        }

        private void Tell(SyncResult result, string key, string message)
        {
            told[key] = true;
            result.Messages.Add(message);
        }

        // ------------------------------------------------------------------ the index of the cache

        private void ReadIndex(IRaceFolder local)
        {
            if (indexRead)
                return;
            indexRead = true;
            byte[] bytes;
            string reason;
            ConfigNode node;
            int version = 0;
            if (local.TryRead(RacePaths.RivalIndex, RaceCfgText.MaxBytes, out bytes, out reason) && RaceCfgText.TryParse(bytes, out node, out reason)
                && RaceLinkCodec.TryReadInt(node, KeyIndexVersion, out version, out reason) && version == IndexVersion)
            {
                hadIndex = true;
                foreach (string key in node.GetValues(KeyTold))
                    told[key] = true;
                foreach (ConfigNode row in node.GetNodes(NodeRival))
                {
                    string id = row.GetValue(RaceLinkCodec.KeyPlayerId), folder = row.GetValue(KeyFolder);
                    // The start of a player id cannot leave the folder it is put in.
                    if (RaceIds.IsPlayerId(id) && folder != null && folder.Length >= RaceIds.ShortLength
                        && id.StartsWith(folder, StringComparison.Ordinal) && !folders.ContainsValue(folder))
                        folders[id] = folder;
                }
            }
            else if (reason != RaceReadReasons.NotFound)
                ParsekLog.Info("RaceSync", "rivals' index not used, reason=" + (reason ?? OwnMirrorIndex.ReasonOtherVersion));
        }

        /// <summary>Names the rivals that a scene load reads from the cache: those with a seat, and a standing or a mark.</summary>
        private void WriteIndex()
        {
            var node = new ConfigNode();
            node.AddValue(KeyIndexVersion, IndexVersion.ToString(CultureInfo.InvariantCulture));
            foreach (string key in told.Keys)
                node.AddValue(KeyTold, key);
            foreach (RivalState rival in rivals.Values)
            {
                if (rival.Cached.Count + rival.Witness.Refused.Count == 0 || unseated.Contains(rival.PlayerId))
                    continue;
                ConfigNode row = node.AddNode(NodeRival);
                row.AddValue(RaceLinkCodec.KeyPlayerId, rival.PlayerId);
                row.AddValue(KeyFolder, folders[rival.PlayerId]);
            }
            isIndexDue = false;
            byte[] bytes;
            string reason, text = RaceCfgText.Text(node, "\n");
            if (text == writtenIndex)
                return;
            if (RaceCfgText.TryFormat(node, out bytes, out reason) && ports.Local.Replace(RacePaths.RivalIndex, bytes, out reason))
                writtenIndex = text;
            else
                Warn("rivals' index not written, reason=" + reason);
        }

        // ------------------------------------------------------------------ the verdicts

        private void Fill(SyncResult result)
        {
            isChanged = false;
            result.Verdicts.Clear();
            result.FilesDone = 0;
            result.IsArriving = false;
            int left = openFiles - openChecks;
            foreach (RivalState rival in rivals.Values)
            {
                if (!HasPart(rival))
                    continue;
                RivalStandingVerdict verdict = VerdictOf(rival);
                result.Verdicts.Add(verdict);
                result.FilesDone += rival.Named.FindAll(f => rival.Here.Contains(f.Name)).Count;
                left += rival.Wanted.FindAll(f => !rival.Here.Contains(f.Name)).Count;
                // The mark of an older share says nothing about the newest.
                result.IsArriving |= verdict.FilesDone < verdict.FilesTotal || rival.IsWithoutRecord
                    || rival.NewestSeq > rival.AppliedSeq && rival.NewerSeq <= rival.AppliedSeq && rival.Witness.RefusalOf(rival.NewestSeq) == null;
                Log(verdict);
            }
            result.FilesTotal = result.FilesDone + left;
            if (left > 0 != wasReceiving)
                ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture, "rivals' files: {0} done={1} of={2}",
                    left > 0 ? "receiving" : "received", result.FilesDone, result.FilesTotal));
            wasReceiving = left > 0;
        }

        private RivalStandingVerdict VerdictOf(RivalState rival)
        {
            Standing beforeEnd = LastBeforeEnd(rival);
            var verdict = new RivalStandingVerdict
            {
                PlayerId = rival.PlayerId, CacheDir = rival.CacheDir, AppliedSeq = rival.AppliedSeq, Shared = rival.Shared,
                BeforeEnd = beforeEnd, Kept = seq => KeptOf(rival, seq), Manifest = rival.Record, Marks = rival.Witness.Marks(),
                ProofOf = rival.Witness.ProofOf,
                SeenFrom = seq => rival.Witness.FirstSeen(seq, beforeEnd?.Seq ?? 0), Disagreements = new List<string>(rival.Disagreements),
            };
            if (rival.NewerSeq > rival.AppliedSeq)
                verdict.Outcome = RivalStandingOutcome.NewerFormat;
            else if (rival.Shared == null)
                verdict.Outcome = verdict.Marks.Count > 0 ? RivalStandingOutcome.Refused : RivalStandingOutcome.KeptPrevious;
            else
                verdict.Outcome = verdict.Marks.Count == 0 && rival.NewestSeq <= rival.AppliedSeq ? RivalStandingOutcome.Applied : RivalStandingOutcome.KeptPrevious;
            if (rival.NamedBy != rival.Shared)
                NameFiles(rival);
            verdict.FilesTotal = rival.SharedFiles;
            for (int i = 0; i < rival.SharedFiles; i++)
            {
                if (rival.Here.Contains(rival.Named[i].Name))
                    verdict.FilesDone++;
            }
            return verdict;
        }

        private void Log(RivalStandingVerdict verdict)
        {
            string line = string.Format(CultureInfo.InvariantCulture, "rival: player={0} outcome={1} seq={2} flights={3}{4}",
                verdict.PlayerId, verdict.Outcome, verdict.AppliedSeq, verdict.Shared?.Recordings.Count ?? 0,
                verdict.Marks.Count > 0 ? " marks=" + string.Join(",", verdict.Marks.ToArray()) : ""), logged;
            if (loggedVerdicts.TryGetValue(verdict.PlayerId, out logged) && logged == line)
                return;
            loggedVerdicts[verdict.PlayerId] = line;
            ParsekLog.Info("RaceSync", line);
        }
    }
}
