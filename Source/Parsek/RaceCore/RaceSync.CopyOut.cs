using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Copies this player's standings from the own mirror to the shared folder (design 6.3, 7.5): the
    // oldest first, and each one after every file it names is seen there. Nothing there is ever written
    // over. The folder is asked anew at every tick, so a run that is cut off anywhere is taken up from
    // what is there.
    internal static partial class RaceSync
    {
        /// <summary>
        /// Followed by the name of a standing of this player that the own mirror does not have: this save
        /// is new or older, or another PC plays it. A standing from here would tell the rivals that
        /// everything in that one is gone.
        /// </summary>
        internal const string SharedNewerPrefix = "shared-newer:";
        /// <summary>The new standing would only take flights back, and nothing says yet that this is meant.</summary>
        internal const string ReasonWithdrawal = "withdrawal";
        /// <summary>Followed by the name of a file that is in the shared folder with other bytes.</summary>
        internal const string ConflictPrefix = "conflict:";
        /// <summary>The folder's <c>race.cfg</c> is another race's.</summary>
        internal const string ReasonOtherRace = "other-race";
        /// <summary>Neither a <c>race.cfg</c> nor this player's folder is there: a wrong folder, or a new one.</summary>
        internal const string ReasonNoRace = "no-race";
        /// <summary>Followed by why the folder's <c>race.cfg</c> does not read.</summary>
        internal const string SharedRacePrefix = "shared-race:";
        /// <summary>Followed by why this player's folder there could not be listed.</summary>
        internal const string SharedListPrefix = "shared-list:";
        /// <summary>Followed by why a file could not be copied out.</summary>
        internal const string CopyPrefix = "copy:";
        /// <summary>The folder does not say whose it is before the next tick: its <c>race.cfg</c> is kept online.</summary>
        internal const string ReasonNoAnswer = "no-answer";
        /// <summary>The newest standing's files are not in the own mirror as it names them; the next export makes them again.</summary>
        internal const string ReasonOwnFiles = "own-files";

        /// <summary>Far above what this PC makes of a flight; it only bounds one copy.</summary>
        private const int MaxPayloadBytes = 64 * 1024 * 1024;

        /// <summary>
        /// Asks the shared folder what it holds of this player, once per tick, and takes what it says.
        /// True until everything was answered.
        /// </summary>
        private static bool IsAsking(SyncPorts ports, SyncInputs inputs)
        {
            if (ports.Transport == null || !RaceFreeze.WritesAllowed(out _))
                return false;
            if (inputs.Memory.Shared == null)
                Ask(ports.Transport, inputs);
            TakeArrivals(ports, inputs);
            return !inputs.Memory.Shared.Answered;
        }

        private static void Ask(IRaceTransport transport, SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared = new SharedOwnFiles();
            transport.BeginPoll();
            string me = inputs.PlayerId;
            RequestCopy(transport, shared, new RaceCopyRequest
            {
                Direction = RaceCopyDirection.ToLocal, SharedPath = RaceManifestCodec.RaceFileName, LocalPath = RacePaths.SharedRaceCopy,
                MaxBytes = RaceCfgText.MaxBytes,
            });
            foreach (string directory in new[] { RacePaths.SharedPlayer(me), RacePaths.SharedStandings(me), RacePaths.SharedPayload(me), RacePaths.SharedTrees(me) })
            {
                shared.Open.Add(directory);
                transport.RequestListing(directory, MaxPayloadEntries);
            }
        }

        private static void RequestCopy(IRaceTransport transport, SharedOwnFiles shared, RaceCopyRequest request)
        {
            shared.Open.Add(request.SharedPath);
            transport.RequestCopy(request);
        }

        /// <summary>The transport has no more to say in this tick. What it did not answer by now it will not.</summary>
        internal static void StopAsking(SyncPorts ports, SyncInputs inputs)
        {
            if (!IsAsking(ports, inputs))
                return;
            inputs.Memory.Shared.Answered = true;
            inputs.Memory.Shared.Stop = inputs.Memory.Shared.Stop ?? ReasonNoAnswer;
        }

        /// <summary>
        /// Goes on with the copy to the shared folder, as far as it goes without waiting, and says in
        /// <paramref name="result"/> where it stands. The caller calls it again while the transport works.
        /// </summary>
        internal static void CopyOut(SyncPorts ports, SyncInputs inputs, SyncResult result)
        {
            result.ShareReason = null;
            result.ShareLeft = 0;
            if (ports.Transport == null)
            {
                result.Share = ShareState.NoFolder;
                return;
            }
            SharedOwnFiles shared = inputs.Memory.Shared;
            if (shared == null)
            {
                result.Share = ShareState.Held;
                result.ShareReason = result.Reason;
                return;
            }
            TakeArrivals(ports, inputs);
            if (inputs.Mirror.ListReason != null)
                shared.Stop = shared.Stop ?? OwnMirrorPrefix + inputs.Mirror.ListReason;
            else if (shared.Stop == null && shared.HighestSeq > inputs.Mirror.HighestSeq)
                shared.Stop = SharedNewerPrefix + RaceFileNames.Standing(shared.HighestSeq);
            while (shared.Stop == null && shared.Open.Count == 0 && (shared.Seq != 0 || TakeNext(ports, inputs)))
                RequestNext(ports, inputs);

            foreach (int seq in inputs.Mirror.Standings.Keys)
            {
                if (!inputs.Memory.Files.IsCopiedOut(RaceFileNames.Standing(seq)) && !shared.PassedOver.Contains(seq))
                    result.ShareLeft++;
            }
            result.ShareReason = shared.Stop ?? (result.ShareLeft > 0 ? null
                : inputs.Mirror.Latest != null && shared.PassedOver.Contains(inputs.Mirror.Latest.Seq) ? ReasonOwnFiles : result.Reason);
            result.Share = shared.Stop == RaceReadReasons.Offline ? ShareState.Offline
                : result.ShareReason != null ? ShareState.Held
                : result.ShareLeft > 0 || result.Outcome == SyncOutcome.Deriving ? ShareState.Sending : ShareState.UpToDate;
        }

        /// <summary>
        /// Why the new standing is not written; null when it may be. Its flights' files are, so nothing is
        /// made twice when the hold is over.
        /// </summary>
        private static string HoldNewStanding(SyncPorts ports, SyncInputs inputs, Standing latest, Standing next)
        {
            if (inputs.FirstImportDone == false)
                return ReasonFirstImport;
            string seat = inputs.Memory.Rivals.HoldOwn(ports.Local);
            if (seat != null)
                return seat;
            SharedOwnFiles shared = inputs.Memory.Shared;
            if (shared != null && shared.HighestSeq > inputs.Mirror.HighestSeq)
                return SharedNewerPrefix + RaceFileNames.Standing(shared.HighestSeq);
            if (!inputs.HoldWithdrawal || latest == null)
                return null;
            // Judged by the ids: an older save also holds older versions of the flights it still has, and
            // flights that were replaced since. Those were listed once, so they are no new ones.
            if (!next.Recordings.TrueForAll(r => inputs.Mirror.Flights.Contains(r.Id)))
                return null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            next.Recordings.ForEach(r => ids.Add(r.Id));
            return latest.Recordings.TrueForAll(r => ids.Contains(r.Id)) ? null : ReasonWithdrawal;
        }

        /// <summary>Takes the oldest standing that is not out yet. False when there is none.</summary>
        private static bool TakeNext(SyncPorts ports, SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            foreach (KeyValuePair<int, string> own in inputs.Mirror.Standings)
            {
                if (inputs.Memory.Files.IsCopiedOut(RaceFileNames.Standing(own.Key)) || shared.PassedOver.Contains(own.Key))
                    continue;
                byte[] bytes;
                string reason;
                Standing standing;
                if (!ports.Local.TryRead(RacePaths.OwnStanding(own.Key), StandingCodec.MaxBytes, out bytes, out reason)
                    || !StandingCodec.TryRead(bytes, out standing, out reason))
                {
                    PassOver(inputs, own.Key, RaceFileNames.Standing(own.Key), reason);
                    continue;
                }
                shared.Seq = own.Key;
                shared.FilesCopied = 0;
                shared.Files.Clear();
                foreach (StandingRecording rec in standing.Recordings)
                {
                    AddFile(inputs, rec.Id, rec.Prec, RaceFileNames.TrajectorySuffix, null);
                    AddFile(inputs, rec.Id, rec.Ghost, RaceFileNames.GhostSuffix, null);
                }
                foreach (StandingTree tree in standing.Trees)
                    AddFile(inputs, tree.Id, tree.Hash, RaceFileNames.TreeSuffix, tree.Proof);
                return true;
            }
            return false;
        }

        private static void AddFile(SyncInputs inputs, string id, string hash, string suffix, string proof)
        {
            if (hash == null)
                return;
            string name = RaceFileNames.Payload(id, hash, suffix);
            bool isTree = suffix == RaceFileNames.TreeSuffix;
            inputs.Memory.Shared.Files.Add(new RaceCopyRequest
            {
                SharedPath = (isTree ? RacePaths.SharedTrees(inputs.PlayerId) : RacePaths.SharedPayload(inputs.PlayerId)) + "/" + name,
                LocalPath = (isTree ? RacePaths.OwnTrees : RacePaths.OwnPayload) + "/" + name,
                // Without the index nothing else says what the file must hold, and it is never replaced there.
                MaxBytes = MaxPayloadBytes, Proof = proof ?? inputs.Memory.Files.ProofOf(name), Name64 = hash,
            });
        }

        /// <summary>
        /// Asks for the files of the standing on its way that are not seen in the shared folder, or for the
        /// standing itself when all are. One whose own name is there went out after its files, so it is
        /// compared at once.
        /// </summary>
        private static void RequestNext(SyncPorts ports, SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            string name = RaceFileNames.Standing(shared.Seq);
            if (!shared.Names.Contains(name))
            {
                foreach (RaceCopyRequest file in shared.Files)
                {
                    if (!IsOut(inputs, NameOf(file.SharedPath)))
                        RequestCopy(ports.Transport, shared, file);
                }
                if (shared.Open.Count > 0)
                    return;
            }
            RequestCopy(ports.Transport, shared, new RaceCopyRequest
            {
                SharedPath = RacePaths.SharedStandings(inputs.PlayerId) + "/" + name, LocalPath = RacePaths.OwnStanding(shared.Seq),
                MaxBytes = StandingCodec.MaxBytes, Proof = inputs.Mirror.Standings[shared.Seq],
            });
        }

        private static bool IsOut(SyncInputs inputs, string name)
        {
            return inputs.Memory.Files.IsCopiedOut(name) && inputs.Memory.Shared.Names.Contains(name);
        }

        private static string NameOf(string path)
        {
            return path.Substring(path.LastIndexOf('/') + 1);
        }

        private static void TakeArrivals(SyncPorts ports, SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            foreach (RaceArrival arrival in ports.Transport.Drain())
            {
                if (!shared.Open.Remove(arrival.SharedPath))
                {
                    // One of the import's, or an answer to a tick before this one, which says nothing now.
                    inputs.Memory.Rivals.Take(arrival);
                    continue;
                }
                if (arrival.Reason == RaceReadReasons.Offline)
                    shared.Stop = arrival.Reason;
                else if (arrival.IsListing)
                    TakeListing(shared, arrival, inputs);
                else if (arrival.SharedPath == RaceManifestCodec.RaceFileName)
                    TakeRaceFile(ports, inputs, arrival.Reason);
                else
                    TakeCopy(ports, inputs, arrival);
            }
            if (shared.Answered || shared.Open.Count > 0)
                return;
            shared.Answered = true;
            shared.IsThisRace |= shared.NoRaceFile && shared.HasPlayerFolder;
            if (shared.Stop == null && shared.NoRaceFile && !shared.HasPlayerFolder)
                shared.Stop = ReasonNoRace;
        }

        private static void TakeListing(SharedOwnFiles shared, RaceArrival arrival, SyncInputs inputs)
        {
            if (arrival.Reason != null)
            {
                shared.Stop = shared.Stop ?? SharedListPrefix + arrival.Reason;
                return;
            }
            if (arrival.SharedPath == RacePaths.SharedPlayer(inputs.PlayerId))
            {
                shared.HasPlayerFolder = arrival.Names.Length > 0;
                return;
            }
            shared.Names.UnionWith(arrival.Names);
            if (arrival.SharedPath != RacePaths.SharedStandings(inputs.PlayerId))
                return;
            shared.StandingsListed = true;
            List<int> seqs = OwnMirror.GivenOut(arrival.Names, new List<string>());
            if (seqs.Count > 0)
                shared.HighestSeq = seqs[seqs.Count - 1];
        }

        private static void TakeRaceFile(SyncPorts ports, SyncInputs inputs, string reason)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            shared.NoRaceFile = reason == RaceReadReasons.NotFound;
            if (shared.NoRaceFile)
                return;
            byte[] bytes;
            ConfigNode node;
            RaceManifest race = null;
            if (reason == null && ports.Local.TryRead(RacePaths.SharedRaceCopy, RaceCfgText.MaxBytes, out bytes, out reason)
                && RaceCfgText.TryParse(bytes, out node, out reason))
                RaceManifestCodec.TryReadRace(node, out race, out reason);
            if (reason != null)
                shared.Stop = shared.Stop ?? SharedRacePrefix + reason;
            else if (race.RaceId != inputs.RaceId)
                shared.Stop = ReasonOtherRace;
            else
                shared.IsThisRace = true;
        }

        private static void TakeCopy(SyncPorts ports, SyncInputs inputs, RaceArrival arrival)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            string name = NameOf(arrival.SharedPath);
            bool isStanding = name == RaceFileNames.Standing(shared.Seq);
            if (arrival.Reason == RaceReadReasons.NotFound || arrival.Reason == RaceReadReasons.OtherBytes)
            {
                // A file of the own mirror. The next export makes it again when it is not there, and what
                // is there under the name with other bytes is of no use to anybody.
                RaceCopyRequest file = shared.Files.Find(f => f.SharedPath == arrival.SharedPath);
                if (arrival.Reason == RaceReadReasons.OtherBytes && file.LocalPath != null)
                    ports.Local.Delete(file.LocalPath, out _);
                if (shared.Seq != 0)
                    PassOver(inputs, shared.Seq, name, arrival.Reason);
                return;
            }
            if (arrival.Reason != null)
            {
                bool conflict = arrival.Reason == RaceReadReasons.AlreadyExists;
                shared.Stop = shared.Stop ?? (conflict ? ConflictPrefix + name : CopyPrefix + arrival.Reason);
                if (inputs.Memory.Warned.Add(conflict ? shared.Stop : arrival.Reason))
                    ParsekLog.Warn("RaceSync", "not copied out: file=" + name + " reason=" + arrival.Reason);
                return;
            }
            NoteOut(inputs, name);
            if (!isStanding)
            {
                shared.FilesCopied++;
                return;
            }
            foreach (RaceCopyRequest file in shared.Files)
            {
                if (shared.Names.Contains(NameOf(file.SharedPath)))
                    NoteOut(inputs, NameOf(file.SharedPath));
            }
            shared.HighestSeq = Math.Max(shared.HighestSeq, shared.Seq);
            ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture,
                "copied out seq={0} files={1} of={2}", shared.Seq, shared.FilesCopied, shared.Files.Count));
            shared.Seq = 0;
        }

        private static void NoteOut(SyncInputs inputs, string name)
        {
            inputs.Memory.Shared.Names.Add(name);
            if (inputs.Memory.Files.NoteCopiedOut(name))
                inputs.Memory.UnsavedFiles++;
        }

        /// <summary>
        /// Goes on without a standing that cannot be sent whole. The next one says more than it did, and a
        /// reader takes the gap in the numbers as a pruned one.
        /// </summary>
        private static void PassOver(SyncInputs inputs, int seq, string file, string reason)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            shared.PassedOver.Add(seq);
            shared.Seq = 0;
            if (inputs.Memory.Warned.Add(RaceFileNames.Standing(seq)))
                ParsekLog.Warn("RaceSync", string.Format(CultureInfo.InvariantCulture,
                    "standing passed over: seq={0} file={1} reason={2}", seq, file, reason));
        }
    }
}
