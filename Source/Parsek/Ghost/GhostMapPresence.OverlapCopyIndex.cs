using System.Collections.Generic;

namespace Parsek
{
    // The one writer of overlapInstanceVessels and of its pid -> (recording index, cycle) mirror.
    // Per-ghost per-frame readers (the map spine, the line patch, the marker decision) ask "which
    // copy is this pid" several times a frame, so the answer is a lookup, not a walk. Every store,
    // removal, re-key and clear goes through this file (source-gated), so the two cannot drift.
    internal static partial class GhostMapPresence
    {
        /// <summary>
        /// pid -&gt; the key its map vessel has in <see cref="overlapInstanceVessels"/>.
        /// </summary>
        private static readonly Dictionary<uint, (int recIdx, long cycle)> overlapCopyByPid =
            new Dictionary<uint, (int, long)>();

        /// <summary>Registers (or re-keys, after a <see cref="DropOverlapCopy"/>) one copy's vessel.</summary>
        internal static void StoreOverlapCopy(int recIdx, long cycle, Vessel vessel)
        {
            DropOverlapCopy(recIdx, cycle);
            overlapInstanceVessels[(recIdx, cycle)] = vessel;
            // Reference test: the pid is a plain field, readable on a vessel Unity already destroyed.
            if (!ReferenceEquals(vessel, null))
                overlapCopyByPid[vessel.persistentId] = (recIdx, cycle);
        }

        /// <summary>Forgets one copy: its slot, its pid and what was remembered about its orbit.</summary>
        internal static void DropOverlapCopy(int recIdx, long cycle)
        {
            if (!overlapInstanceVessels.TryGetValue((recIdx, cycle), out Vessel vessel))
                return;
            overlapInstanceVessels.Remove((recIdx, cycle));
            if (ReferenceEquals(vessel, null))
                return;
            overlapCopyByPid.Remove(vessel.persistentId);
            overlapReseedDeclinedByPid.Remove(vessel.persistentId);
        }

        /// <summary>Forgets every copy, with everything remembered per copy and per schedule.</summary>
        private static void ClearOverlapCopies()
        {
            overlapInstanceVessels.Clear();
            overlapCopyByPid.Clear();
            overlapReseedDeclinedByPid.Clear();
            ClearOverlapScheduleFrameCache();
        }

        /// <summary>
        /// Re-keys every copy after the committed list lost or gained an entry at
        /// <paramref name="pivot"/>; a copy of the removed entry is dropped.
        /// </summary>
        private static void ShiftOverlapCopies(int pivot, bool insert)
        {
            // Keyed by committed index too, and the entry at an index is another recording now.
            ClearOverlapScheduleFrameCache();
            if (overlapInstanceVessels.Count == 0)
                return;

            var before = new List<KeyValuePair<(int recIdx, long cycle), Vessel>>(overlapInstanceVessels);
            overlapInstanceVessels.Clear();
            overlapCopyByPid.Clear();
            for (int i = 0; i < before.Count; i++)
            {
                int recIdx = before[i].Key.recIdx;
                Vessel vessel = before[i].Value;
                if (!insert && recIdx == pivot)
                {
                    if (!ReferenceEquals(vessel, null))
                        overlapReseedDeclinedByPid.Remove(vessel.persistentId);
                    continue;
                }
                StoreOverlapCopy(
                    insert ? IndexShift.AfterInsert(recIdx, pivot) : IndexShift.AfterDelete(recIdx, pivot),
                    before[i].Key.cycle, vessel);
            }
        }

        /// <summary>
        /// True when <paramref name="pid"/> is a live per-instance overlap map vessel. Read only;
        /// the arc Prefix and the forward pass's stay test keep today's clip for one
        /// (design-map-lines-by-section.md 2.8).
        /// </summary>
        internal static bool IsOverlapInstanceVesselPid(uint pid)
        {
            return TryGetOverlapCycleForPid(pid, out _, out _);
        }

        /// <summary>
        /// Read-only reverse of <see cref="TryGetOverlapInstancePidForCycle"/>: the overlap
        /// (recIdx, cycle) a live per-instance ProtoVessel pid belongs to, or false when the pid
        /// is not an overlap instance (a primary ghost) or its vessel is destroyed. One lookup,
        /// allocation-free.
        /// </summary>
        internal static bool TryGetOverlapCycleForPid(uint pid, out int recIdx, out long cycle)
        {
            if (pid != 0u
                && overlapCopyByPid.TryGetValue(pid, out (int recIdx, long cycle) key)
                && overlapInstanceVessels.TryGetValue(key, out Vessel vessel)
                && vessel != null)
            {
                recIdx = key.recIdx;
                cycle = key.cycle;
                return true;
            }
            recIdx = -1;
            cycle = 0;
            return false;
        }

        /// <summary>
        /// The map vessel of the ghost drawn for row <paramref name="recIdx"/> on launch
        /// <paramref name="cycle"/>, or null: that launch's own one, else, for the row's
        /// <paramref name="primary"/> ghost only, the one the row has for all launches.
        /// </summary>
        internal static Vessel MapVesselOfDrawnGhost(int recIdx, long cycle, bool primary)
        {
            if (overlapInstanceVessels.TryGetValue((recIdx, cycle), out Vessel copy) && copy != null)
                return copy;
            return primary && vesselsByRecordingIndex.TryGetValue(recIdx, out Vessel single) ? single : null;
        }

        /// <summary>
        /// Read-only: every live map vessel of one recording by launch cycle, its overlap copies
        /// and its one per-recording vessel (under <paramref name="singleKey"/>). Empty when the
        /// map shows none. For the automation seam's <c>MapCamera recording=</c>.
        /// </summary>
        internal static Dictionary<long, Vessel> CollectMapVesselsForRecordingId(
            string recordingId, long singleKey)
        {
            var live = new Dictionary<long, Vessel>();
            if (string.IsNullOrEmpty(recordingId))
                return live;
            foreach (KeyValuePair<uint, string> kv in vesselPidToRecordingId)
            {
                if (!string.Equals(kv.Value, recordingId, System.StringComparison.Ordinal))
                    continue;
                if (TryGetOverlapCycleForPid(kv.Key, out int recIdx, out long cycle))
                    live[cycle] = overlapInstanceVessels[(recIdx, cycle)];
                else if (vesselPidToRecordingIndex.TryGetValue(kv.Key, out int index)
                    && vesselsByRecordingIndex.TryGetValue(index, out Vessel single)
                    && single != null && single.persistentId == kv.Key)
                    live[singleKey] = single;
            }
            return live;
        }
    }
}
