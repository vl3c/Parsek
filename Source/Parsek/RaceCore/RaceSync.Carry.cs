using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    // A mission that cannot be shared as it is now stays as it was last shared (design 6.3): its rows of
    // the newest own standing go into the next one unchanged. A flight leaves only when the own model says
    // that it is gone, never because of the state of a file.
    internal static partial class RaceSync
    {
        /// <summary>The largest file a race has (design 6.3).</summary>
        private const int MaxCarriedBytes = 32 * 1024 * 1024;
        private const string ReasonOtherBytes = "other-bytes";

        /// <summary>
        /// The rows of the newest standing that the next one repeats, by the reason each mission waits for.
        /// A block of the standing that a later task adds puts its rows of these flights in here too. The loops are
        /// not here: <see cref="LoopRows"/> keeps the rows of a mission that waits. Nor are the numbers (<see cref="NextStats"/>).
        /// </summary>
        private sealed class CarriedRows
        {
            internal readonly List<StandingTree> Trees = new List<StandingTree>();
            internal readonly List<StandingRecording> Recordings = new List<StandingRecording>();
            /// <summary>The dates these flights show.</summary>
            internal readonly List<StandingMilestone> Milestones = new List<StandingMilestone>();
            /// <summary>What these flights left standing.</summary>
            internal readonly List<StandingLeftover> Leftovers = new List<StandingLeftover>();
            internal readonly List<StandingFlag> Flags = new List<StandingFlag>();
            /// <summary>One for each of <see cref="Trees"/>.</summary>
            internal readonly List<string> Reasons = new List<string>();
        }

        private static CarriedRows Carry(PublicState state, Standing latest)
        {
            var carried = new CarriedRows();
            if (latest == null)
                return carried;
            // Asked by id: a flight or a mission that is shared as it is now has its row already, and a
            // second one would make a standing that nobody can read.
            var shared = new HashSet<string>(StringComparer.Ordinal);
            foreach (PublicRecording rec in state.Recordings)
                shared.Add(rec.Id);
            var trees = new HashSet<string>(StringComparer.Ordinal);
            foreach (PublicTree tree in state.Trees)
                trees.Add(tree.Id);
            foreach (PublicTreeNotReady held in state.NotReadyTrees)
            {
                int row = latest.Trees.FindIndex(t => t.Id == held.TreeId);
                if (row < 0 || !trees.Add(held.TreeId))
                    continue;
                List<StandingRecording> flights = latest.Recordings.FindAll(r => r.TreeId == held.TreeId
                    && (held.FlightIds == null || held.FlightIds.Contains(r.Id)) && !shared.Contains(r.Id));
                if (flights.Count == 0)
                    continue;
                carried.Trees.Add(latest.Trees[row]);
                carried.Recordings.AddRange(flights);
                carried.Milestones.AddRange(latest.Milestones.FindAll(m => flights.Exists(r => r.Id == m.RecordingId)));
                carried.Leftovers.AddRange(latest.Leftovers.FindAll(l => flights.Exists(r => r.Id == l.RecordingId)));
                carried.Flags.AddRange(latest.Flags.FindAll(f => flights.Exists(r => r.Id == f.RecordingId)));
                carried.Reasons.Add(held.Reason);
            }
            return carried;
        }

        /// <summary>
        /// The state with the end of each stand that was shared before, while a mission cannot be read: that
        /// mission may be the one that recovered the vessel or took the flag, and the own model does not know
        /// it now. An earlier end counts all the same.
        /// </summary>
        private static PublicState KeepEnds(PublicState state, Standing latest)
        {
            if (latest == null || state.NotReadyTrees.All(held => held.Recordings != null))
                return state;
            var endOf = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (PublicRecording rec in state.Recordings)
                endOf[rec.Id] = rec.EndUT;
            // A flight that was flown on is another one: nothing was shared of how it ends.
            var same = new HashSet<string>(StringComparer.Ordinal);
            foreach (StandingRecording rec in latest.Recordings)
            {
                if (endOf.TryGetValue(rec.Id, out double end) && end == rec.EndUT)
                    same.Add(rec.Id);
            }
            var leftovers = new List<StandingLeftover>();
            foreach (StandingLeftover now in state.Leftovers)
            {
                int row = latest.Leftovers.FindIndex(l => l.RecordingId == now.RecordingId);
                StandingLeftover kept = now;
                if (same.Contains(now.RecordingId))
                {
                    // It was shared as one that left nothing: flown on or docked by that mission.
                    if (row < 0)
                        continue;
                    kept.UntilUT = First(now.UntilUT, latest.Leftovers[row].UntilUT);
                }
                leftovers.Add(kept);
            }
            var flags = new List<StandingFlag>();
            foreach (StandingFlag now in state.Flags)
            {
                int row = same.Contains(now.RecordingId) ? latest.Flags.FindIndex(f => StandingFlag.Compare(f, now) == 0) : -1;
                StandingFlag kept = now;
                if (row >= 0)
                    kept.PickupUT = First(now.PickupUT, latest.Flags[row].PickupUT);
                flags.Add(kept);
            }
            return new PublicState(state.Recordings.ToList(), state.Trees.ToList(), state.NotReadyTrees.ToList(),
                state.Milestones.ToList(), leftovers, flags, state.SaveMarks, state.DebugCompletions, state.Loops).With(state.Stats);
        }

        private static double? First(double? a, double? b)
        {
            return !a.HasValue || b < a ? b ?? a : a;
        }

        /// <summary>Adds the rows of the flights and missions as they are, in the order a standing has them in: an unchanged state keeps its digest.</summary>
        private static void AddCarried(Standing next, CarriedRows carried, Standing latest)
        {
            foreach (StandingRecording rec in carried.Recordings)
            {
                next.Recordings.Add(rec);
                next.FrontierUT = Math.Max(next.FrontierUT, rec.EndUT);
                CopyName(latest.VesselNames, next.VesselNames, rec.Id);
            }
            foreach (StandingTree tree in carried.Trees)
            {
                next.Trees.Add(tree);
                CopyName(latest.MissionNames, next.MissionNames, tree.Id);
            }
            next.Recordings.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            next.Trees.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            next.Leftovers.AddRange(carried.Leftovers);
            next.Leftovers.Sort(StandingLeftover.Compare);
            next.Flags.AddRange(carried.Flags);
            next.Flags.Sort(StandingFlag.Compare);
        }

        private static string Describe(CarriedRows carried)
        {
            return carried.Trees.Count == 0 ? null : "carried trees=" + carried.Trees.Count.ToString(CultureInfo.InvariantCulture)
                + " reasons=" + string.Join(",", new SortedSet<string>(carried.Reasons, StringComparer.Ordinal));
        }

        private static void CopyName(Dictionary<string, string> from, Dictionary<string, string> to, string id)
        {
            string name;
            if (from.TryGetValue(id, out name))
                to[id] = name;
        }

        /// <summary>
        /// Null, or why the carried rows cannot be written again: a file they name is gone from the own mirror
        /// or has other bytes. The save cannot make such a file anew while its mission cannot be read. The
        /// bytes of each file are read once in a game.
        /// </summary>
        private static string MissingCarriedFile(IRaceFolder folder, CarriedRows carried, HashSet<string> payload,
            HashSet<string> treeFiles, HashSet<string> verified)
        {
            for (int i = 0; i < carried.Trees.Count; i++)
            {
                StandingTree tree = carried.Trees[i];
                string why = CheckCarriedFile(folder, RacePaths.OwnTrees, RaceFileNames.Payload(tree.Id, tree.Hash, RaceFileNames.TreeSuffix),
                    treeFiles, verified, bytes => RaceHash.Proof256(bytes) == tree.Proof);
                foreach (StandingRecording rec in carried.Recordings)
                {
                    if (why != null)
                        break;
                    if (rec.TreeId != tree.Id)
                        continue;
                    why = CheckCarriedFile(folder, RacePaths.OwnPayload, RaceFileNames.Payload(rec.Id, rec.Prec, RaceFileNames.TrajectorySuffix),
                        payload, verified, bytes => RaceHash.Name64(bytes) == rec.Prec);
                    if (why == null && rec.Ghost != null)
                        why = CheckCarriedFile(folder, RacePaths.OwnPayload, RaceFileNames.Payload(rec.Id, rec.Ghost, RaceFileNames.GhostSuffix),
                            payload, verified, bytes => RaceHash.Name64(bytes) == rec.Ghost);
                }
                if (why != null)
                    return SharedTreePrefix + carried.Reasons[i] + ":" + why;
            }
            return null;
        }

        /// <summary>Null, or the file's name and what is wrong with it.</summary>
        private static string CheckCarriedFile(IRaceFolder folder, string directory, string name, HashSet<string> present,
            HashSet<string> verified, Func<byte[], bool> matches)
        {
            if (!present.Contains(name))
                return name + ":" + RaceReadReasons.NotFound;
            if (verified.Contains(name))
                return null;
            byte[] bytes;
            string reason;
            if (!folder.TryRead(directory + "/" + name, MaxCarriedBytes, out bytes, out reason))
                return name + ":" + reason;
            if (!matches(bytes))
                return name + ":" + ReasonOtherBytes;
            verified.Add(name);
            return null;
        }
    }
}
