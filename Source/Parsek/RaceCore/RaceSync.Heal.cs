using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    // Keeps this player's files in the shared folder as this game made them (design 7.15): what is gone or changed
    // there is put back from the own mirror, and a standing that this game did not write is followed by a fresh one.
    // Only from here to there. What is lost here comes back in RaceSync.Rebuild.cs.
    internal static partial class RaceSync
    {
        /// <summary>Another computer writes this player's files too. It lasts until the player presses Sync now or loads the save again.</summary>
        internal const string ReasonTwoComputers = "two-computers";
        /// <summary>Followed by the folder name of the save that this one is a copy of. Both would write as one player.</summary>
        internal const string SaveCopyPrefix = "save-copy:";
        /// <summary>Followed by the numbers of the standings, which this game did not write, that a standing comes after.</summary>
        internal const string NoteReplacesPrefix = "replaces ";

        internal const string MessagePutBack = "Files you shared were missing or changed in the shared folder. This game has put them back.";
        internal const string MessageReplaced = "Another computer shared results in your name. The results of this game count from now on.";
        internal const string MessageTwoComputers = "Two computers are writing your files in the shared folder, so this game has stopped sharing. "
            + "Close the game on the other computer, then press Sync now in Settings.";

        /// <summary>In <see cref="OwnHeal"/>, for the fresh standings after unknown ones: no file has this name.</summary>
        private const string NewerStandings = "newer standings";

        // ------------------------------------------------------------------ standings of another computer

        /// <summary>
        /// The shared folder has a standing above the own highest, and not from this game: its history was all here
        /// before in this visit of the save. Where it never was, the standing can belong to it (<see cref="IsBringingHistory"/>).
        /// It can too when it comes late (<see cref="MayComeLate"/>), until it is seen not to.
        /// </summary>
        private static bool HasUnknownNewer(SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            return shared != null && shared.Answered && !inputs.InFlight && inputs.Memory.HistoryIsHere && !inputs.Memory.Heal.IsStopped
                && (!MayComeLate(inputs) || shared.IsForeign) && shared.HighestSeq > inputs.Mirror.HighestSeq && (shared.Stop == null || IsSharedNewer(shared.Stop));
        }

        /// <summary>
        /// Whether a newer standing can still be of the own history: the save is perhaps a backup, and the sync program brings
        /// what came after it. Not once the player has done something in it, or this game has written a standing: two games
        /// that take each other's for their own would answer each other for ever.
        /// </summary>
        private static bool MayComeLate(SyncInputs inputs)
        {
            return inputs.Memory.LoadedContent.HasValue && !inputs.Memory.HasWritten && !inputs.Memory.Heal.IsStopped;
        }

        private static bool IsSharedNewer(string reason)
        {
            return reason != null && reason.StartsWith(SharedNewerPrefix, StringComparison.Ordinal);
        }

        /// <summary>The number of the next standing.</summary>
        private static int NextSeq(SyncInputs inputs)
        {
            return (HasUnknownNewer(inputs) ? inputs.Memory.Shared.HighestSeq : inputs.Mirror.HighestSeq) + 1;
        }

        /// <summary>
        /// Whether a standing with this number has to be written although nothing is new. Not while an own one waits:
        /// that one gets a number after the unknown ones itself.
        /// </summary>
        private static bool Replaces(SyncInputs inputs, int seq)
        {
            return seq > inputs.Mirror.HighestSeq + 1 && NotOutYet(inputs).Count == 0;
        }

        private static string NoteOfReplaced(SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            return string.Format(CultureInfo.InvariantCulture, "{0}{1}..{2}", NoteReplacesPrefix,
                shared.Seqs.Find(seq => seq > inputs.Mirror.HighestSeq), shared.HighestSeq);
        }

        private static void TellReplaced(SyncInputs inputs, SyncResult result)
        {
            inputs.Memory.Heal.NotePutBack(NewerStandings);
            result.Messages.Add(MessageReplaced);
        }

        /// <summary>
        /// The own standings after the last one that went out. Nobody can have seen them. One before it was passed over,
        /// and the later ones say more.
        /// </summary>
        private static List<int> NotOutYet(SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            OwnMirrorIndex files = inputs.Memory.Files;
            int last = inputs.Mirror.Standings.Keys.Concat(shared != null ? shared.Seqs : new List<int>())
                .Where(seq => files.IsCopiedOut(RaceFileNames.Standing(seq))).DefaultIfEmpty(0).Max();
            return inputs.Mirror.Standings.Keys.Where(seq => seq > last).ToList();
        }

        /// <summary>
        /// Before anything new is written: own standings that are still to go out get numbers after the unknown ones,
        /// or the rivals would get an older result after a newer one. Not while one of their names is taken: the file
        /// there can be the own one, from a game that ended before it could note that. The copy finds out.
        /// </summary>
        private static void MakeRoom(SyncPorts ports, SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            if (ports.Transport == null || inputs.InFlight || shared == null || !shared.Answered || shared.Seq != 0 || shared.Stop != null)
                return;
            if (HasUnknownNewer(inputs) && inputs.Memory.Heal.IsFight(NewerStandings))
            {
                StopForTwoComputers(inputs, RaceFileNames.Standing(shared.HighestSeq));
                return;
            }
            List<int> waiting = NotOutYet(inputs);
            if (waiting.Count > 0 && !waiting.Exists(seq => IsNumberTaken(inputs, seq))
                && shared.Seqs.Exists(seq => seq > waiting[0] && !inputs.Mirror.Standings.ContainsKey(seq) && !inputs.Memory.Files.IsCopiedOut(RaceFileNames.Standing(seq))))
                Renumber(ports, inputs, RaceFileNames.Standing(shared.HighestSeq));
        }

        private static bool IsNumberTaken(SyncInputs inputs, int seq)
        {
            return inputs.Memory.Shared.Names.Contains(RaceFileNames.Standing(seq));
        }

        /// <summary>
        /// Whether nothing may go out behind a standing that this game did not write; <see cref="SharedOwnFiles.Stop"/>
        /// says so then, until the own one after it is written.
        /// </summary>
        private static bool IsBehindUnknown(SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            bool isNewer = shared.HighestSeq > inputs.Mirror.HighestSeq;
            if (!isNewer && IsSharedNewer(shared.Stop))
                shared.Stop = null;
            if (isNewer && shared.Stop == null && !(inputs.Memory.HistoryIsHere && NotOutYet(inputs).Exists(seq => IsNumberTaken(inputs, seq))))
                shared.Stop = SharedNewerPrefix + RaceFileNames.Standing(shared.HighestSeq);
            return IsSharedNewer(shared.Stop);
        }

        /// <summary>
        /// Gives the own standings that nobody can have seen the numbers after the highest one there is, because
        /// <paramref name="taken"/> is another computer's. Their stamps stay: they say when a flight was flown.
        /// False when nothing was changed.
        /// </summary>
        private static bool Renumber(SyncPorts ports, SyncInputs inputs, string taken)
        {
            SyncMemory memory = inputs.Memory;
            SharedOwnFiles shared = memory.Shared;
            List<int> old = NotOutYet(inputs);
            if (old.Count == 0 || !memory.HistoryIsHere || memory.Heal.IsStopped || inputs.RaceFormat == 0 || !RaceFreeze.WritesAllowed(out _))
                return false;
            int next = Math.Max(Math.Max(shared.HighestSeq, inputs.Mirror.HighestSeq), memory.SharedThrough);
            var numbers = new Dictionary<int, int>();
            var proofs = new Dictionary<int, string>();
            var files = new List<KeyValuePair<string, byte[]>>();
            var before = new List<KeyValuePair<string, byte[]>>();
            string reason = null, proof = null;
            foreach (int seq in old)
            {
                byte[] bytes;
                Standing standing;
                if (!ports.Local.TryRead(RacePaths.OwnStanding(seq), StandingCodec.MaxBytes, out bytes, out reason)
                    || !StandingCodec.TryRead(bytes, out standing, out reason))
                    return false;
                before.Add(new KeyValuePair<string, byte[]>(RacePaths.OwnStanding(seq), bytes));
                numbers[seq] = standing.Seq = ++next;
                int to;
                if (numbers.TryGetValue(standing.PrevSeq, out to))
                {
                    standing.PrevSeq = to;
                    standing.PrevHash = proof;
                }
                // A date that one of them was the first to have is first shared under its new number.
                for (int i = 0; i < standing.Milestones.Count; i++)
                {
                    StandingMilestone row = standing.Milestones[i];
                    row.Since = numbers.TryGetValue(row.Since, out to) ? to : row.Since;
                    standing.Milestones[i] = row;
                }
                RenumberStages(standing, numbers, proofs);
                bytes = StandingCodec.Write(standing, inputs.RaceFormat);
                proofs[next] = proof = RaceHash.Proof256(bytes);
                files.Add(new KeyValuePair<string, byte[]>(RacePaths.OwnStanding(next), bytes));
            }
            // The newest first, there and here: a game that is killed in between leaves the newest content as the newest standing.
            files.Reverse();
            before.Reverse();
            if (!files.TrueForAll(f => ports.Local.SafeWriteNew(f.Key, f.Value, out reason)) || !before.TrueForAll(f => ports.Local.Delete(f.Key, out reason)))
            {
                // One content under two numbers would be renumbered again at every poll.
                files.ForEach(f => ports.Local.Delete(f.Key, out _));
                before.ForEach(f => ports.Local.SafeWriteNew(f.Key, f.Value, out _));
                if (memory.Warned.Add("renumber " + reason))
                    ParsekLog.Warn("RaceSync", "own standings not renumbered: file=" + taken + " reason=" + reason);
                return false;
            }
            memory.HasWritten = true;
            old.ForEach(seq => memory.OwnStandings.Remove(seq));
            inputs.Mirror = OwnMirror.Scan(ports.Local, inputs.PlayerId);
            inputs.Mirror.History.Add(memory.Files.History);
            shared.Seq = 0;
            ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture, "own standings renumbered: from={0}..{1} to={2}..{3} because={4}",
                old[0], old[old.Count - 1], numbers[old[0]], next, taken));
            return true;
        }

        // ------------------------------------------------------------------ files that are gone or changed

        private static void StopForTwoComputers(SyncInputs inputs, string file)
        {
            inputs.Memory.Heal.Stop();
            inputs.Memory.Shared.Stop = ReasonTwoComputers;
            ParsekLog.Warn("RaceSync", "sharing stopped, two computers write as this player: file=" + file);
        }

        /// <summary>
        /// Once per tick, when everything of the own mirror is out: looks which of the files that went out are gone or
        /// changed, and puts them back when they were found so before. Each call goes on as far as it can
        /// without waiting. Says in <paramref name="result"/> what the player is told.
        /// </summary>
        private static void Heal(SyncPorts ports, SyncInputs inputs, SyncResult result)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            if (inputs.Memory.Heal.IsStopped)
            {
                if (inputs.Memory.Warned.Add(ReasonTwoComputers))
                    result.Messages.Add(MessageTwoComputers);
                return;
            }
            if (shared.Stop != null || shared.Open.Count > 0 || result.ShareLeft > 0 || result.Outcome == SyncOutcome.Deriving
                || inputs.Leaving || inputs.Race == null || inputs.Memory.FilesReason != null || !inputs.Memory.HistoryIsHere
                || !RaceFreeze.WritesAllowed(out _))
                return;
            if (shared.ToHeal == null)
            {
                shared.ToHeal = new List<OwnFileThere>();
                LookForWrong(ports, inputs);
            }
            else if (shared.ToHeal.Count == 0 && shared.Healed.Count == 0)
                return;
            // The standings last, so that none is there without its files.
            for (int pass = 0; pass < 2 && shared.Open.Count == 0; pass++)
            {
                List<OwnFileThere> now = shared.ToHeal.FindAll(f => pass == 0 ? f.Seq == 0 : HasItsFiles(ports, inputs, f));
                shared.ToHeal.RemoveAll(f => pass == 1 || f.Seq == 0);
                OwnFileThere fight = now.Find(f => inputs.Memory.Heal.IsFight(f.Name));
                if (fight != null)
                {
                    StopForTwoComputers(inputs, fight.Name);
                    Heal(ports, inputs, result);
                    return;
                }
                now.Sort((a, b) => a.Seq != b.Seq ? a.Seq.CompareTo(b.Seq) : string.CompareOrdinal(a.Name, b.Name));
                foreach (OwnFileThere file in now)
                {
                    file.Copy.IfThere = file.StampThere == null ? RaceIfThere.Leave : RaceIfThere.Replace;
                    shared.Healing.Add(file.Copy.SharedPath, file);
                    RequestCopy(ports.Transport, shared, file.Copy);
                }
            }
            if (shared.Open.Count > 0 || shared.Healed.Count == 0)
                return;
            ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture, "put back into the shared folder: files={0} first={1}",
                shared.Healed.Count, shared.Healed[0]));
            if (shared.Healed.Exists(name => !IsOfRace(name)))
                result.Messages.Add(MessagePutBack);
            shared.Healed.Clear();
        }

        private static void LookForWrong(SyncPorts ports, SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            inputs.Memory.Heal.NoteThere(shared.Stamps.Keys);
            // First: a joiner who sees the race file asks for the table.
            if (shared.NoRaceFile && RaceGameTable.IsGameId(inputs.Race?.ContentTableId))
                LookAt(ports, inputs, new OwnFileThere { Name = RaceGameTable.FileName, Copy = new RaceCopyRequest
                {
                    SharedPath = RaceGameTable.FileName, LocalPath = RaceGameTable.FileName, MaxBytes = RaceGameTable.MaxBytes,
                } });
            if (shared.NoRaceFile && inputs.RaceFormat != 0)
                LookAt(ports, inputs, new OwnFileThere { Name = RaceManifestCodec.RaceFileName, Copy = new RaceCopyRequest
                {
                    SharedPath = RaceManifestCodec.RaceFileName, LocalPath = RaceManifestCodec.RaceFileName, MaxBytes = RaceCfgText.MaxBytes,
                } });
            LookAtJoinRecord(ports, inputs);
            foreach (string refused in inputs.Mirror.Refused)
            {
                string name = refused.Substring(0, refused.IndexOf(':'));
                if (inputs.Memory.Files.IsCopiedOut(name) && !shared.Names.Contains(name))
                    WarnNotPutBack(inputs, name, refused.Substring(name.Length + 1));
            }

            KeepRule kept = shared.HealsOf = WhatIsKept(ports, inputs, new List<int>(inputs.Mirror.Standings.Keys));
            if (kept == null)
                return;
            var trees = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (int seq in inputs.Mirror.Standings.Keys.Where(seq => kept.Names.Contains(RaceFileNames.Standing(seq))))
                KeptOwn(ports, inputs, seq)?.Trees.ForEach(t => trees[RaceFileNames.Payload(t.Id, t.Hash, RaceFileNames.TreeSuffix)] = t.Proof);
            foreach (string name in kept.Names)
            {
                RaceFileName file;
                string proof;
                if (!inputs.Memory.Files.IsCopiedOut(name) || inputs.Memory.Files.IsUnkept(name) || !RaceFileNames.TryParse(name, out file, out _))
                    continue;
                bool isStanding = file.FileKind == RaceFileKind.Standing;
                if (!(isStanding ? inputs.Mirror.Standings.TryGetValue(file.Seq, out proof) : trees.TryGetValue(name, out proof)) && isStanding)
                    continue;
                LookAt(ports, inputs, new OwnFileThere { Name = name, Seq = file.Seq, Copy = new RaceCopyRequest
                {
                    SharedPath = SharedFolderOf(inputs, file.FileKind) + "/" + name, LocalPath = OwnFolderOf(file.FileKind) + "/" + name,
                    MaxBytes = isStanding ? StandingCodec.MaxBytes : MaxPayloadBytes,
                    Proof = proof ?? inputs.Memory.Files.ProofOf(name), Name64 = isStanding ? null : file.Hash,
                } });
            }
        }

        /// <summary>It is written once, at the join, with the same bytes here and there.</summary>
        private static void LookAtJoinRecord(SyncPorts ports, SyncInputs inputs)
        {
            byte[] bytes;
            ConfigNode node;
            PlayerManifest own;
            if (ports.Local.TryRead(RacePaths.OwnPlayer, RaceCfgText.MaxBytes, out bytes, out _) && RaceCfgText.TryParse(bytes, out node, out _)
                && RaceManifestCodec.TryReadPlayer(node, out own, out _) && own.PlayerId == inputs.PlayerId && RaceSlots.IsOfRace(own, inputs.RaceId))
                LookAt(ports, inputs, new OwnFileThere { Name = RaceManifestCodec.PlayerFileName, Copy = new RaceCopyRequest
                {
                    SharedPath = RacePaths.SharedPlayer(inputs.PlayerId) + "/" + RaceManifestCodec.PlayerFileName, LocalPath = RacePaths.OwnPlayer,
                    MaxBytes = RaceCfgText.MaxBytes, Proof = RaceHash.Proof256(bytes),
                } });
        }

        /// <summary>
        /// Notes a file that has to go there again, or asks for its proof: when it changed since it was last found to be
        /// right, and not found to be wrong as it is.
        /// </summary>
        private static void LookAt(SyncPorts ports, SyncInputs inputs, OwnFileThere file)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            OwnHeal heal = inputs.Memory.Heal;
            // One that went there in this tick was not listed yet.
            if (!shared.Stamps.TryGetValue(file.Name, out file.StampThere) && shared.Names.Contains(file.Name))
                return;
            if (file.StampThere != null && inputs.Memory.Files.IsRightAt(file.Name, file.StampThere))
                heal.NoteRight(file.Name);
            else if (file.StampThere == null || heal.IsKnownWrong(file.Name, file.StampThere))
                NoteWrong(inputs, file);
            else
            {
                shared.Healing.Add(file.Copy.SharedPath, file);
                shared.Open.Add(file.Copy.SharedPath);
                ports.Transport.RequestProof(file.Copy);
            }
        }

        private static void NoteWrong(SyncInputs inputs, OwnFileThere file)
        {
            if (inputs.Memory.Heal.IsWrongForGood(file.Name, file.StampThere))
                inputs.Memory.Shared.ToHeal.Add(file);
        }

        private static void TakeHealed(SyncPorts ports, SyncInputs inputs, RaceArrival arrival)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            OwnFileThere file = shared.Healing[arrival.SharedPath];
            shared.Healing.Remove(arrival.SharedPath);
            if (arrival.IsProof)
            {
                if (arrival.Reason == RaceReadReasons.OtherBytes || arrival.Reason == RaceReadReasons.TooLarge)
                    NoteWrong(inputs, file);
                else if (arrival.Reason == null)
                {
                    inputs.Memory.Heal.NoteRight(file.Name);
                    inputs.Memory.Files.NoteRightAt(file.Name, file.StampThere);
                    inputs.Memory.UnsavedFiles++;
                }
                return;
            }
            // Somebody else put one there meanwhile. The next tick looks at it.
            if (arrival.Reason == RaceReadReasons.AlreadyExists)
                return;
            if (arrival.Reason != null)
            {
                WarnNotPutBack(inputs, file.Name, arrival.Reason);
                // What is damaged here is of no use. The next export makes it again, if the save still has the flight.
                if (arrival.Reason == RaceReadReasons.OtherBytes && file.Seq == 0 && file.Copy.Name64 != null)
                    ports.Local.Delete(file.Copy.LocalPath, out _);
                return;
            }
            NoteOut(inputs, file.Name);
            NoteHealed(inputs, file.Name);
        }

        private static bool IsOfRace(string name) => name == RaceManifestCodec.RaceFileName || name == RaceGameTable.FileName;

        private static void NoteHealed(SyncInputs inputs, string name)
        {
            // All players' games put the race's files back, so those say nothing of a second computer.
            if (IsOfRace(name))
                inputs.Memory.Heal.NoteRight(name);
            else
                inputs.Memory.Heal.NotePutBack(name);
            inputs.Memory.Shared.Healed.Add(name);
        }

        private static void WarnNotPutBack(SyncInputs inputs, string name, string reason)
        {
            if (inputs.Memory.Warned.Add("not put back " + name))
                ParsekLog.Warn("RaceSync", "own shared file is gone or changed and cannot be put back: file=" + name + " reason=" + reason);
        }

        /// <summary>Whether every file that the standing names, and that is still kept, is in the shared folder.</summary>
        private static bool HasItsFiles(SyncPorts ports, SyncInputs inputs, OwnFileThere file)
        {
            Standing standing = KeptOwn(ports, inputs, file.Seq);
            KeepRule kept = inputs.Memory.Shared.HealsOf;
            if (standing == null || kept == null)
                return false;
            string missing = RivalFile.Of(standing).ConvertAll(f => f.Name).Find(name => kept.Names.Contains(name) && !inputs.Memory.Shared.Names.Contains(name));
            if (missing != null)
                WarnNotPutBack(inputs, file.Name, "without " + missing);
            return missing == null;
        }

        /// <summary>
        /// The file of a standing on its way has another one under its name, whose bytes the hash in the name does not
        /// fit. True when it goes now, since it has been so for long enough.
        /// </summary>
        private static bool ReplacesWrongFile(SyncPorts ports, SyncInputs inputs, string name)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            string stamp;
            int at = shared.Files.FindIndex(f => NameOf(f.SharedPath) == name);
            if (at < 0 || !shared.Stamps.TryGetValue(name, out stamp) || !inputs.Memory.Heal.IsWrongForGood(name, stamp))
                return false;
            if (inputs.Memory.Heal.IsFight(name))
            {
                StopForTwoComputers(inputs, name);
                return true;
            }
            RaceCopyRequest file = shared.Files[at];
            file.IfThere = RaceIfThere.Replace;
            shared.Files[at] = file;
            RequestCopy(ports.Transport, shared, file);
            return true;
        }
    }
}
