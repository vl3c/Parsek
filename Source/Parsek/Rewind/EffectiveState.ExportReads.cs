using System.Collections.Generic;

namespace Parsek
{
    public static partial class EffectiveState
    {
        /// <summary>
        /// Whether a Re-Fly is being flown. Until it is merged or given up the flights it would
        /// replace are neither settled nor gone, so nothing is shared (multiplayer design 7.5).
        /// </summary>
        internal static bool HasActiveReFlySession()
        {
            var scenario = ParsekScenario.Instance;
            // By reference, like ComputeERS: Unity's == calls a destroyed scenario null.
            return !object.ReferenceEquals(null, scenario) && scenario.ActiveReFlySessionMarker != null;
        }

        /// <summary>Which flights a merged Re-Fly replaced; never null.</summary>
        internal static IReadOnlyList<RecordingSupersedeRelation> Supersedes
        {
            get
            {
                var scenario = ParsekScenario.Instance;
                return !object.ReferenceEquals(null, scenario) && scenario.RecordingSupersedes != null ? scenario.RecordingSupersedes
                    : (IReadOnlyList<RecordingSupersedeRelation>)System.Array.Empty<RecordingSupersedeRelation>();
            }
        }

        /// <summary>
        /// Whether a merged Re-Fly replaced a recording, or a rewind retired it. Asked by id, for one of a
        /// mission this build could not read: ComputeERS answers only for recordings that are loaded.
        /// </summary>
        internal static bool IsReplacedOrRetired(string recordingId)
        {
            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario) || string.IsNullOrEmpty(recordingId))
                return false;
            return EffectiveRecordingId(recordingId, scenario.RecordingSupersedes) != recordingId
                || ComputeRewindRetiredRecordingIds(scenario.RecordingRewindRetirements).Contains(recordingId);
        }

        /// <summary>
        /// The missions that are flown on, or that wait for the player to merge or discard them. Their
        /// committed flights can be out of ERS meanwhile, though they are not gone.
        /// </summary>
        /// <param name="flown">The one that is being flown, or null.</param>
        internal static List<RecordingTree> TreesAwaitingMerge(RecordingTree flown)
        {
            var trees = new List<RecordingTree>
            {
                PendingTreeSlot.PendingTree,
                PendingTreeSlot.SavedPendingTreeDuringActiveRestore,
                flown,
            };
            trees.RemoveAll(tree => tree == null);
            return trees;
        }

        /// <summary>How often the player threw away a mission of <see cref="TreesAwaitingMerge"/>; what Parsek dropped by itself is not in it.</summary>
        internal static int DiscardsByPlayer => PendingTreeSlot.DiscardsByPlayer;

        /// <summary>
        /// Whether the copy of a mission that waits for its merge holds a flight that the committed one lost.
        /// A save can hold a mission twice, and a load that cannot read a flight's file drops the flight from
        /// the committed copy alone; the merge reads the file again and brings the flight back. The mark of such
        /// a flight goes with the next save in flight (<c>ResolveUnreadableKeepBeforeWrite</c>) and with
        /// every load, so a flight that was shared counts without it.
        /// </summary>
        /// <param name="shared">The ids of the flights shared last; null when there are none.</param>
        internal static bool HasFlightKeptForMerge(RecordingTree committed, List<RecordingTree> awaitingMerge, ICollection<string> shared)
        {
            foreach (RecordingTree waiting in awaitingMerge)
            {
                if (waiting.Id != committed.Id)
                    continue;
                foreach (Recording rec in waiting.Recordings.Values)
                {
                    if ((rec.SidecarUnreadableKept || shared != null && shared.Contains(rec.RecordingId)) && !committed.Recordings.ContainsKey(rec.RecordingId)
                        && !IsReplacedOrRetired(rec.RecordingId))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// One number for what the player has: the flights that count with their ends, and the ledger rows that
        /// count. By content, because a scene change renews both lists. Rows that a load books by itself are
        /// left out: they are no doing of the player, and each load gives them new ids.
        /// </summary>
        internal static ulong ContentToken(IReadOnlyList<Recording> flights, IReadOnlyList<GameAction> actions)
        {
            unchecked
            {
                ulong token = 0;
                foreach (Recording rec in flights)
                {
                    token += Mixed(rec.RecordingId, (ulong)System.BitConverter.DoubleToInt64Bits(rec.EndUT));
                    if (PredictedTouchdownStockFate.IsMergedAwayCrash(rec))
                        token += Mixed(rec.RecordingId, (ulong)System.BitConverter.DoubleToInt64Bits(rec.MergedAwayUT));
                }
                foreach (GameAction action in actions)
                {
                    if (!IsBookedByLoad(action.Type))
                        token += Mixed(action.ActionId, 1);
                }
                return token;
            }
        }

        private static bool IsBookedByLoad(GameActionType type)
        {
            switch (type)
            {
                case GameActionType.FundsInitial:
                case GameActionType.ScienceInitial:
                case GameActionType.ReputationInitial:
                case GameActionType.StockPoolAdjustment:
                case GameActionType.KerbalAssignment:
                case GameActionType.KerbalStandIn:
                    return true;
                default:
                    return false;
            }
        }

        // FNV-1a with a last mix, so that a sum of them does not depend on the order and hides no change.
        private static ulong Mixed(string id, ulong with)
        {
            unchecked
            {
                ulong hash = 14695981039346656037;
                foreach (char c in id ?? "")
                    hash = (hash ^ c) * 1099511628211;
                hash = (hash ^ with) * 1099511628211;
                hash = (hash ^ hash >> 33) * 0xff51afd7ed558ccd;
                return hash ^ hash >> 33;
            }
        }
    }
}
