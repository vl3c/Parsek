using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // What holds a new standing back, and what holds the import back (design 7.5). Both ask the same: does
    // what the save says now say what the player did?
    internal static partial class RaceSync
    {
        /// <summary>
        /// The new standing would take flights back, or bring back what was taken back, and the player only
        /// looked into another save.
        /// </summary>
        internal const string ReasonWithdrawal = "withdrawal";
        /// <summary>
        /// The shared folder was not asked yet in this visit of the save, so whether a standing there already
        /// has the next number is not known.
        /// </summary>
        internal const string ReasonNotAsked = "not-asked";
        /// <summary>
        /// Followed by the name of the newest own standing: the rivals can have it, its file here does not read,
        /// and the new one could lack something it says. It ends when the file reads, or when the player does something
        /// while every mission can be read.
        /// </summary>
        internal const string OwnNewestPrefix = "own-newest:";
        /// <summary>Followed by why <c>own/index.cfg</c> could not be opened (<see cref="SyncMemory.FilesReason"/>).</summary>
        internal const string OwnIndexPrefix = "own-index:";
        /// <summary>
        /// A new PC's sync program can take that long to bring the player's own files. What is not there by then is lost.
        /// </summary>
        internal static readonly TimeSpan HistoryArrivesIn = TimeSpan.FromDays(3);

        internal const string HoldInFlight = "in-flight";
        internal const string HoldLeaving = "leaving";
        internal const string HoldAsking = "asking";
        internal const string HoldDeriving = "deriving";
        /// <summary>A mission is flown on, or waits for the player to merge or discard it.</summary>
        internal const string HoldNotMerged = "not-merged";
        /// <summary>Followed by why a flight of this player is not out yet.</summary>
        internal const string OwnFlightPrefix = "own-flight:";

        /// <summary>
        /// Notes what a save holds that was just loaded. At once, not when the shared folder has answered: what
        /// the player does until then is a doing.
        /// </summary>
        internal static void NoteLoadedContent(IPublicStateSource own, SyncMemory memory)
        {
            memory.LoadedContent = own.ChangeToken();
            memory.LoadedPending = own.HasPendingFlight();
            memory.LoadedDiscards = own.DiscardsByPlayer();
        }

        /// <summary>
        /// Forgets the loaded content when the player has done something in it. While a mission is flown on or
        /// waits for its merge its flights can be out of the committed ones, which is no doing yet. That the player
        /// discarded the one that the save was loaded with is a doing; that the game dropped it, because nothing had
        /// changed in it, is none.
        /// </summary>
        private static void ForgetLoadedContent(SyncPorts ports, SyncMemory memory)
        {
            if (!memory.LoadedContent.HasValue || ports.Own.HasPendingFlight())
                return;
            if (memory.LoadedContent != ports.Own.ChangeToken()
                || memory.LoadedPending && memory.LoadedDiscards != ports.Own.DiscardsByPlayer())
                memory.LoadedContent = null;
            // It is over, so a discard from here on is of a mission that was begun after the load.
            memory.LoadedPending = false;
        }

        private static Dictionary<string, double> EndsOf(Standing standing)
        {
            var ends = new Dictionary<string, double>(StringComparer.Ordinal);
            standing?.Recordings.ForEach(r => ends[r.Id] = r.EndUT);
            return ends;
        }

        /// <summary>
        /// Whether a flight is not out: no own standing has it with this end, and neither the newest one, nor
        /// any where that one lacks it, has it flown further. An older save can hold a flight as it was
        /// between two shares.
        /// </summary>
        private static bool IsNotOut(string id, double end, Dictionary<string, double> newest, OwnMirrorState mirror)
        {
            HashSet<double> ends;
            double last;
            return !mirror.Flights.TryGetValue(id, out ends)
                || !ends.Contains(end) && (newest.TryGetValue(id, out last) ? last : ends.Max()) < end;
        }

        /// <summary>
        /// Why the new standing is not written; null when it may be. Its flights' files are, so nothing is
        /// made twice when the hold is over.
        /// </summary>
        private static string HoldNewStanding(SyncPorts ports, SyncInputs inputs, PublicState state, Standing next)
        {
            if (inputs.FirstImportDone == false)
                return ReasonFirstImport;
            string seat = inputs.Memory.Rivals.HoldOwn(ports.Local);
            if (seat != null)
                return seat;
            SharedOwnFiles shared = inputs.Memory.Shared;
            OwnMirrorState mirror = inputs.Mirror;
            if (inputs.Memory.FilesReason != null)
                return OwnIndexPrefix + inputs.Memory.FilesReason;
            if (shared != null && shared.HighestSeq > mirror.HighestSeq)
                return SharedNewerPrefix + RaceFileNames.Standing(shared.HighestSeq);
            if (inputs.InFlight && ports.Transport != null && (shared == null || !shared.Answered))
                return ReasonNotAsked;
            if (IsHistoryAwaited(ports, inputs, next))
                return ReasonOwnHistory;
            if (mirror.HighestSeq == 0 && inputs.LastStandingDigest != null && (shared == null || !shared.Answered || shared.Stop != null))
                return ReasonOwnHistory;
            bool isAsLoaded = inputs.Memory.LoadedContent.HasValue;
            if (mirror.NewestIsUnread && CanBeOut(ports, inputs) && (isAsLoaded || state.NotReadyTrees.Count > 0))
                return OwnNewestPrefix + RaceFileNames.Standing(mirror.HighestSeq);
            if (!isAsLoaded || mirror.Latest == null)
                return null;
            // A flight that is not out was flown after the save was: the player had played on in it before, and
            // the game ended before that could be shared.
            Dictionary<string, double> newest = EndsOf(mirror.Latest);
            double end;
            bool differs = next.Recordings.Count != newest.Count
                || next.Recordings.Exists(r => !newest.TryGetValue(r.Id, out end) || end != r.EndUT);
            return differs && !next.Recordings.Exists(r => IsNotOut(r.Id, r.EndUT, newest, mirror)) ? ReasonWithdrawal : null;
        }

        /// <summary>
        /// Whether standings of this player are missing here that the sync program may still bring: this player
        /// shared before, none of the standings here is the last one, and the save has a flight that none of them
        /// has. A number given out twice would hold this seat for good, and a date in a missing one would
        /// be shared as new.
        /// </summary>
        private static bool IsHistoryAwaited(SyncPorts ports, SyncInputs inputs, Standing next)
        {
            SyncMemory memory = inputs.Memory;
            // The number of a file that is here and does not read is not given out again.
            if (memory.HistoryIsWhole || inputs.LastStandingDigest == null || inputs.Mirror.NewestIsUnread)
                return false;
            Dictionary<string, double> newest = EndsOf(inputs.Mirror.Latest);
            // What the player flies while it is waited for is in none of them.
            Dictionary<string, double> flights = memory.Files.AwaitedFlights ?? EndsOf(next);
            var missing = flights.Where(f => IsNotOut(f.Key, f.Value, newest, inputs.Mirror)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
            if (missing.Count > 0 && !HasLastShared(ports, inputs))
            {
                SharedOwnFiles shared = memory.Shared;
                memory.HistoryIsHere = false;
                bool isAnswered = shared != null && shared.Answered && shared.Stop == null;
                if (memory.Files.AwaitHistory(missing, isAnswered, ports.Clock.UtcNow))
                    memory.UnsavedFiles++;
                if (!memory.Files.HasAwaitedFor(HistoryArrivesIn, ports.Clock.UtcNow) || !isAnswered)
                    return true;
                ParsekLog.Warn("RaceSync", "own history does not come any more: goes on after=" + RaceFileNames.Standing(inputs.Mirror.HighestSeq));
            }
            memory.HistoryIsWhole = true;
            memory.UnsavedFiles += memory.Files.EndAwaiting() ? 1 : 0;
            return false;
        }

        /// <summary>Whether the last standing this PC wrote is here, by the note in <c>local.cfg</c>.</summary>
        private static bool HasLastShared(SyncPorts ports, SyncInputs inputs)
        {
            if (inputs.LastStandingDigest == DigestNotKnown)
                return false;
            foreach (int seq in inputs.Mirror.Standings.Keys.Reverse())
            {
                Standing standing = KeptOwn(ports, inputs, seq);
                if (standing != null && StandingCodec.Digest(standing) == inputs.LastStandingDigest)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Whether the shared folder may hold the standing with the highest own number. Not only by the own
        /// notes: a game that ends right after a copy has not written them. While the folder does not answer
        /// nobody knows, and nothing could go there anyway.
        /// </summary>
        private static bool CanBeOut(SyncPorts ports, SyncInputs inputs)
        {
            string name = RaceFileNames.Standing(inputs.Mirror.HighestSeq);
            SharedOwnFiles shared = inputs.Memory.Shared;
            return inputs.Memory.Files.IsCopiedOut(name)
                || ports.Transport != null && (shared == null || shared.Stop != null || shared.Names.Contains(name));
        }

        /// <summary>
        /// Why nothing of a rival may be taken in after this run. A standing names what its player had seen
        /// when it was written, so a rival's result that came in before a flight already flown went out would
        /// be named as seen before that flight.
        /// </summary>
        private static string HoldImport(SyncPorts ports, SyncInputs inputs, SyncResult result)
        {
            if (inputs.InFlight)
                return HoldInFlight;
            if (inputs.Leaving)
                return HoldLeaving;
            if (result.PublicState == null)
                return result.Reason;
            if (ports.Own.HasPendingFlight())
                return HoldNotMerged;
            if (result.Outcome == SyncOutcome.Deriving)
                return HoldDeriving;
            // These two wait for the import themselves: a newcomer for what the others shared before him, the
            // fifth player for a seat.
            if (result.Reason == ReasonFirstImport || result.Reason == RivalImport.ReasonNoSeat)
                return null;
            Dictionary<string, double> newest = EndsOf(inputs.Mirror.Latest);
            foreach (PublicRecording rec in result.PublicState.Recordings)
            {
                // With nothing new they are all in the newest standing, also when its file does not read.
                if (result.Outcome != SyncOutcome.Unchanged && IsNotOut(rec.Id, rec.EndUT, newest, inputs.Mirror))
                    return OwnFlightPrefix + result.Reason;
            }
            // Only for what passes: a file that is damaged for good would keep the rivals away for good.
            foreach (PublicTreeNotReady held in result.PublicState.NotReadyTrees)
            {
                if (!held.CanPass || held.Recordings == null)
                    continue;
                foreach (PublicRecording rec in held.Recordings)
                {
                    if (IsNotOut(rec.Id, rec.EndUT, newest, inputs.Mirror))
                        return OwnFlightPrefix + held.Reason;
                }
            }
            return null;
        }
    }
}
