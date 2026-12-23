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

        /// <summary>
        /// Whether the copy of a mission that waits for its merge holds a flight that the committed one lost.
        /// A save can hold a mission twice, and a load that cannot read a flight's file drops the flight from
        /// the committed copy alone; the merge reads the file again and brings the flight back.
        /// </summary>
        internal static bool HasFlightKeptForMerge(RecordingTree committed, List<RecordingTree> awaitingMerge)
        {
            foreach (RecordingTree waiting in awaitingMerge)
            {
                if (waiting.Id != committed.Id)
                    continue;
                foreach (Recording rec in waiting.Recordings.Values)
                {
                    if (rec.SidecarUnreadableKept && !committed.Recordings.ContainsKey(rec.RecordingId)
                        && !IsReplacedOrRetired(rec.RecordingId))
                        return true;
                }
            }
            return false;
        }
    }
}
