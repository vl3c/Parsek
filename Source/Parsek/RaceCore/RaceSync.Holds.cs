using System;
using System.Collections.Generic;

namespace Parsek
{
    // What holds a withdrawal back, and what holds the import back (design 7.5). Both ask the same: does
    // what the save says now say what the player did?
    internal static partial class RaceSync
    {
        /// <summary>The new standing would take something back, and the player only looked into an older save.</summary>
        internal const string ReasonWithdrawal = "withdrawal";
        /// <summary>
        /// The shared folder was not asked yet in this visit of the save, so whether a standing there already
        /// has the next number is not known.
        /// </summary>
        internal const string ReasonNotAsked = "not-asked";

        internal const string HoldInFlight = "in-flight";
        internal const string HoldLeaving = "leaving";
        internal const string HoldAsking = "asking";
        internal const string HoldDeriving = "deriving";
        /// <summary>A mission is flown on, or waits for the player to merge or discard it.</summary>
        internal const string HoldNotMerged = "not-merged";
        /// <summary>Followed by why a flight of this player is not out yet.</summary>
        internal const string OwnFlightPrefix = "own-flight:";

        /// <summary>
        /// Notes what a loaded save holds, once per load, and forgets it when the player has done something in
        /// it. While a mission is flown on or waits for its merge its flights can be out of the committed ones,
        /// which is no doing yet.
        /// </summary>
        private static void NoteLoadedContent(SyncPorts ports, SyncMemory memory)
        {
            if (memory.JustLoaded)
            {
                memory.JustLoaded = false;
                memory.LoadedContent = ports.Own.ChangeToken();
            }
            else if (memory.LoadedContent.HasValue && memory.LoadedContent != ports.Own.ChangeToken() && !ports.Own.HasPendingFlight())
                memory.LoadedContent = null;
        }

        /// <summary>
        /// Whether the next standing says less than the newest: a flight is gone, or ends earlier, as it does
        /// in a save from before it was flown on.
        /// </summary>
        private static bool SaysLess(Standing latest, Standing next)
        {
            var ends = new Dictionary<string, double>(StringComparer.Ordinal);
            next.Recordings.ForEach(r => ends[r.Id] = r.EndUT);
            double end;
            return latest.Recordings.Exists(r => !ends.TryGetValue(r.Id, out end) || end < r.EndUT);
        }

        /// <summary>
        /// Why the new standing is not written; null when it may be. Its flights' files are, so nothing is
        /// made twice when the hold is over.
        /// </summary>
        private static string HoldNewStanding(SyncPorts ports, SyncInputs inputs, Standing latest, Standing next)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            if (shared != null && shared.HighestSeq > inputs.Mirror.HighestSeq)
                return SharedNewerPrefix + RaceFileNames.Standing(shared.HighestSeq);
            if (inputs.InFlight && ports.Transport != null && (shared == null || !shared.Answered))
                return ReasonNotAsked;
            // A flight that was never out was flown after the save was: the player had played on in it before,
            // and the game ended before that could be shared.
            return inputs.Memory.LoadedContent.HasValue && latest != null && SaysLess(latest, next)
                && next.Recordings.TrueForAll(r => inputs.Mirror.Flights.Contains(r.Id)) ? ReasonWithdrawal : null;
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
            var outUntil = new Dictionary<string, double>(StringComparer.Ordinal);
            inputs.Mirror.Latest?.Recordings.ForEach(r => outUntil[r.Id] = r.EndUT);
            foreach (PublicRecording rec in result.PublicState.Recordings)
            {
                if (IsNotOut(rec, outUntil, inputs.Mirror.Flights))
                    return OwnFlightPrefix + result.Reason;
            }
            // Only for what passes: a file that is damaged for good would keep the rivals away for good.
            foreach (PublicTreeNotReady held in result.PublicState.NotReadyTrees)
            {
                if (!held.CanPass || held.Recordings == null)
                    continue;
                foreach (PublicRecording rec in held.Recordings)
                {
                    if (IsNotOut(rec, outUntil, inputs.Mirror.Flights))
                        return OwnFlightPrefix + held.Reason;
                }
            }
            return null;
        }

        /// <summary>No standing has it, or the newest has it from before it was flown on.</summary>
        private static bool IsNotOut(PublicRecording rec, Dictionary<string, double> outUntil, HashSet<string> everOut)
        {
            double end;
            return outUntil.TryGetValue(rec.Id, out end) ? end < rec.EndUT : !everOut.Contains(rec.Id);
        }
    }
}
