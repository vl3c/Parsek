using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Brings this player's own shared history back from the shared folder (design 7.2, 9): after a move to a new
    // PC with nothing but the save, a lost race directory, or an older backup. It belongs to the first questions
    // of a tick, so nothing is shared before it is done: without the history every date would look as if
    // it had been reached today.
    internal static partial class RaceSync
    {
        /// <summary>
        /// This player has shared before, the own mirror holds nothing of it, and the shared folder cannot say
        /// what it was.
        /// </summary>
        internal const string ReasonOwnHistory = "own-history";
        /// <summary>
        /// In the place of the last standing's digest while <c>local.cfg</c> is lost, or was made anew: this
        /// player may have shared before.
        /// </summary>
        internal const string DigestNotKnown = "not-known";
        /// <summary>The standing names another file before it than the one that is here.</summary>
        internal const string ReasonOtherChain = "other-chain";
        /// <summary>The standing goes on from an own one that is not the newest.</summary>
        internal const string ReasonNotTheNewest = "not-the-newest";
        internal const string ReasonNotArrived = "not-arrived";

        /// <summary>
        /// Goes on with the own history once the folder has answered what it holds. True while it waits for a file.
        /// Only until it was whole once in this visit of the save, or for as long as some of it may come late: what comes
        /// after that is from another PC, which plays the same save now, and is not this game's history.
        /// </summary>
        private static bool IsBringingHistory(SyncPorts ports, SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            bool isWhole = inputs.Memory.HistoryIsHere
                && (!MayComeLate(inputs) || shared.HighestSeq <= inputs.Mirror.HighestSeq);
            if (isWhole || shared.Stop != null || inputs.Mirror.ListReason != null)
                return false;
            if (shared.Brought == null)
            {
                shared.Brought = new HashSet<string>(StringComparer.Ordinal);
                if (shared.HighestSeq > inputs.Mirror.HighestSeq)
                    RequestOwnStandings(ports, inputs);
                if (shared.HasPlayerFolder && !ports.Local.Exists(RacePaths.OwnPlayer))
                    RequestCopy(ports.Transport, shared, new RaceCopyRequest
                    {
                        Direction = RaceCopyDirection.ToLocal, MaxBytes = RaceCfgText.MaxBytes,
                        SharedPath = RacePaths.SharedPlayer(inputs.PlayerId) + "/" + RaceManifestCodec.PlayerFileName, LocalPath = RacePaths.OwnIncomingPlayer,
                    });
                if (shared.Open.Count > 0)
                    return true;
            }
            if (!shared.HistoryJudged)
            {
                shared.HistoryJudged = true;
                shared.StandingsTaken = TakeOwnStandings(ports, inputs);
                RequestOwnFiles(ports, inputs);
                if (shared.Open.Count > 0)
                    return true;
            }
            // The save may be older than the last share, or was written before that one was out. A number that is only in
            // the folder can be anybody's file.
            foreach (int seq in shared.Seqs)
            {
                if (inputs.Mirror.Standings.ContainsKey(seq))
                    inputs.Memory.SharedThrough = Math.Max(seq, inputs.Memory.SharedThrough);
            }
            inputs.Memory.HistoryIsHere |= Math.Max(shared.HighestSeq, inputs.Memory.SharedThrough) <= inputs.Mirror.HighestSeq;
            if (shared.StandingsTaken > 0)
                ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture,
                    "own mirror rebuilt: standings={0} files={1} through={2}", shared.StandingsTaken,
                    shared.FilesBrought, inputs.Mirror.HighestSeq));
            return false;
        }

        private static void RequestOwnStandings(SyncPorts ports, SyncInputs inputs)
        {
            foreach (int seq in inputs.Memory.Shared.Seqs)
            {
                if (inputs.Mirror.Standings.ContainsKey(seq) || inputs.Memory.HistoryIsHere && seq < inputs.Mirror.HighestSeq)
                    continue;
                RequestCopy(ports.Transport, inputs.Memory.Shared, new RaceCopyRequest
                {
                    Direction = RaceCopyDirection.ToLocal, MaxBytes = StandingCodec.MaxBytes,
                    SharedPath = RacePaths.SharedStandings(inputs.PlayerId) + "/" + RaceFileNames.Standing(seq),
                    LocalPath = RacePaths.OwnIncoming(seq),
                });
            }
        }

        /// <summary>The own join record, which says that this player has a seat. It is written once, at the join.</summary>
        private static string TakeOwnPlayer(SyncPorts ports, SyncInputs inputs)
        {
            byte[] bytes;
            string reason;
            ConfigNode node;
            PlayerManifest own;
            if (ports.Local.TryRead(RacePaths.OwnIncomingPlayer, RaceCfgText.MaxBytes, out bytes, out reason)
                && RaceCfgText.TryParse(bytes, out node, out reason) && RaceManifestCodec.TryReadPlayer(node, out own, out reason))
            {
                if (own.PlayerId != inputs.PlayerId)
                    reason = OwnMirror.ReasonOtherPlayer;
                else if (ports.Local.Replace(RacePaths.OwnPlayer, bytes, out reason))
                    ParsekLog.Info("RaceSync", "own join record put back from the shared folder");
            }
            ports.Local.Delete(RacePaths.OwnIncomingPlayer, out _);
            return reason;
        }

        private static void TakeOwnCopy(SyncPorts ports, SyncInputs inputs, RaceArrival arrival)
        {
            string name = NameOf(arrival.SharedPath), reason = arrival.Reason;
            bool isRecord = name == RaceManifestCodec.PlayerFileName;
            if (reason == null && isRecord)
                reason = TakeOwnPlayer(ports, inputs);
            if (reason != null && inputs.Memory.Warned.Add("back " + name))
                ParsekLog.Warn("RaceSync", "own file not brought back: file=" + name + " reason=" + reason);
            if (reason != null || isRecord)
                return;
            SharedOwnFiles shared = inputs.Memory.Shared;
            shared.Brought.Add(name);
            // A standing is not in the own mirror before it was judged.
            if (!shared.HistoryJudged)
                return;
            shared.FilesBrought++;
            NoteOut(inputs, name);
        }

        /// <summary>
        /// Puts the standings that arrived into the own mirror, the oldest first, up to the first that is
        /// not there or does not fit: a cut anywhere leaves a mirror that the next look goes on from.
        /// </summary>
        /// <returns>How many.</returns>
        private static int TakeOwnStandings(SyncPorts ports, SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            var proofs = new Dictionary<int, string>(inputs.Mirror.Standings);
            string refused = null;
            int taken = 0;
            // What comes late can only go on from the newest one that was here or that the save knows (its mirror can be lost), and it comes in any order: an own standing that
            // replaced another PC's goes on from the one before that. At the first look an own number may be missing anywhere.
            bool isLate = inputs.Memory.HistoryIsHere;
            int newest = inputs.Memory.HighestAtFirst ?? Math.Max(inputs.Mirror.HighestSeq, inputs.Memory.SharedThrough);
            inputs.Memory.HighestAtFirst = newest;
            if (shared.HighestSeq <= inputs.Mirror.HighestSeq || !RaceFreeze.WritesAllowed(out _))
                return 0;
            foreach (int seq in shared.Seqs)
            {
                if (proofs.ContainsKey(seq) || isLate && seq < inputs.Mirror.HighestSeq)
                    continue;
                string reason = refused, name = RaceFileNames.Standing(seq);
                bool isHere = shared.Brought.Contains(name);
                byte[] bytes = null;
                if (reason == null)
                    reason = !isHere ? ReasonNotArrived : Judge(ports.Local, inputs.PlayerId, seq, proofs, isLate ? newest : 0, out bytes);
                if (reason == null && !KeepFile(ports.Local, RacePaths.OwnStanding(seq), bytes, out reason))
                    reason = WritePrefix + reason;
                if (isHere)
                    ports.Local.Delete(RacePaths.OwnIncoming(seq), out _);
                if (reason == null)
                {
                    proofs[seq] = RaceHash.Proof256(bytes);
                    NoteOut(inputs, name);
                    taken++;
                }
                else if (refused == null && inputs.Memory.Warned.Add("history " + name + reason))
                    ParsekLog.Warn("RaceSync", "own mirror not rebuilt past: file=" + name + " reason=" + reason);
                shared.IsForeign |= isLate && (reason == ReasonOtherChain || reason == ReasonNotTheNewest);
                refused = reason;
            }
            if (taken > 0)
            {
                inputs.Mirror = OwnMirror.Scan(ports.Local, inputs.PlayerId);
                inputs.Mirror.History.Add(inputs.Memory.Files.History);
            }
            return taken;
        }

        /// <summary>
        /// Null, or why it is no standing of this history. One whose file before it is gone fits: the older ones
        /// are deleted in time (design 6.3). None may go on from one below <paramref name="newest"/>.
        /// </summary>
        private static string Judge(IRaceFolder local, string playerId, int seq, Dictionary<int, string> proofs, int newest, out byte[] bytes)
        {
            Standing standing;
            string reason, before;
            if (!local.TryRead(RacePaths.OwnIncoming(seq), StandingCodec.MaxBytes, out bytes, out reason))
                return reason;
            reason = OwnMirror.Check(bytes, seq, playerId, out standing);
            if (reason != null)
                return reason;
            if (standing.PrevSeq < newest)
                return ReasonNotTheNewest;
            return proofs.TryGetValue(standing.PrevSeq, out before) && before != standing.PrevHash ? ReasonOtherChain : null;
        }

        /// <summary>
        /// Asks for the kept flights' files that are there and not here. What does not come is no loss as long as
        /// the save has the flight: they are derived again.
        /// </summary>
        private static void RequestOwnFiles(SyncPorts ports, SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            HashSet<string> payload, trees;
            KeepRule kept = inputs.Race == null ? null : WhatIsKept(ports, inputs, new List<int>(inputs.Mirror.Standings.Keys));
            if (kept == null || !TryListOwn(ports.Local, RacePaths.OwnPayload, out payload, out _)
                || !TryListOwn(ports.Local, RacePaths.OwnTrees, out trees, out _))
                return;
            foreach (string name in kept.Names)
            {
                RaceFileName file;
                if (!shared.Names.Contains(name) || payload.Contains(name) || trees.Contains(name)
                    || !RaceFileNames.TryParse(name, out file, out _) || file.FileKind == RaceFileKind.Standing)
                    continue;
                RequestCopy(ports.Transport, shared, new RaceCopyRequest
                {
                    Direction = RaceCopyDirection.ToLocal, SharedPath = SharedFolderOf(inputs, file.FileKind) + "/" + name,
                    LocalPath = OwnFolderOf(file.FileKind) + "/" + name, MaxBytes = MaxPayloadBytes, Name64 = file.Hash,
                });
            }
        }

        /// <summary>
        /// The race's own file is lost here, or damaged: the shared one takes its place. It never changes, and
        /// the race mark in the save says what its settings must be.
        /// </summary>
        private static void PutRaceFileBack(SyncPorts ports, SyncInputs inputs, RaceManifest race, byte[] bytes)
        {
            string reason;
            inputs.Race = race;
            inputs.RaceFormat = race.RaceFormat;
            if (ports.Local.Replace(RaceManifestCodec.RaceFileName, bytes, out reason))
                ParsekLog.Info("RaceSync", "race file put back from the shared folder");
            else if (inputs.Memory.Warned.Add("race file " + reason))
                ParsekLog.Warn("RaceSync", "race file not put back: reason=" + reason);
        }
    }
}
