using System.Collections.Generic;

namespace Parsek
{
    /// <summary>Which end of a science data move a <see cref="ScienceDataMove"/> record is.</summary>
    internal enum ScienceDataMoveSide
    {
        Left = 0,     // the data left the holder this record names
        Arrived = 1   // the data arrived at the holder this record names
    }

    /// <summary>Why science data left or arrived at a holder.</summary>
    internal enum ScienceDataMoveCause
    {
        Moved = 0,                    // from one vessel or kerbal to another (EVA take, store, board, transfer)
        Transmitted = 1,              // left into a transmitter
        ProcessedInLab = 2,           // left into a science lab's processed list
        LostWithPart = 3,             // its part was destroyed
        Discarded = 4,                // reset, discarded, or a repeat thrown away on store
        ReturnedFromTransmitter = 5,  // came back from an aborted transmission
        Appeared = 6,                 // arrived from nowhere the tracker saw
        RunIntoHolder = 7,            // a run of the vessel's experiment put straight into this holder (For Science!)
        WentWithPart = 8              // a split carried its holder part onto another recorded vessel
    }

    /// <summary>
    /// One end of a science data move, recorded on the recording that owned the holder's
    /// vessel at that moment (design: the science data tracker; owner rulings 2026-11-29).
    /// Playback, spawning, the ledger and the optimizer's decisions never read it: the vessel Log
    /// shows it, and a visit that holds one is kept
    /// (<see cref="SwitchSegmentNoOpClassifier.IsNoOpSegment"/>). Saved as a MOVE child of the optional SCIENCE_DATA node of the recording
    /// metadata (<see cref="ScienceDataMoveCodec"/>).
    /// </summary>
    internal sealed class ScienceDataMove
    {
        internal double UT;
        internal ScienceDataMoveSide Side;
        internal ScienceDataMoveCause Cause;
        internal uint PartPersistentId;
        internal string PartName;
        internal int ModuleIndex;
        /// <summary>The kerbal's name when the holder is a kerbal on EVA; else null.</summary>
        internal string HolderKerbal;
        internal string SubjectId;
        /// <summary>The other holder (Moved), the transmitter (Transmitted / Returned), the lab
        /// (ProcessedInLab), the holder already keeping a copy (Discarded) or the experiment
        /// that ran (RunIntoHolder); null when none.</summary>
        internal string CounterpartPartName;
        internal string CounterpartKerbal;
        /// <summary>The counterpart's vessel name, set only when it is not this holder's vessel.</summary>
        internal string CounterpartVesselName;
        /// <summary>The recording of the counterpart's vessel when the tree records it; else null.</summary>
        internal string CounterpartRecordingId;
        /// <summary>The counterpart holder part's persistentId (a move's other end); 0 when none.
        /// Stable across the optimizer's splits and merges, which re-key recording ids.</summary>
        internal uint CounterpartPartPersistentId;

        /// <summary>
        /// A MOVE node this build cannot read (a side or cause a later build added, or a
        /// malformed node), held verbatim and written back unchanged (save-format policy:
        /// newer data is never wiped). Nothing else in the move is meaningful then, except
        /// <see cref="UT"/> when the node's ut parsed (else negative infinity, so splits keep
        /// it on the first half and trims keep it). The Log and every reader skip it.
        /// </summary>
        internal ConfigNode Raw;

        internal bool IsRaw => Raw != null;

        internal ScienceDataMove Clone()
        {
            var copy = (ScienceDataMove)MemberwiseClone();
            if (Raw != null) copy.Raw = Raw.CreateCopy();
            return copy;
        }
    }

    /// <summary>
    /// Pure list operations on a recording's <see cref="Recording.ScienceDataMoves"/>: the
    /// copies, the optimizer split and merge carries and the trims. A null list means none.
    /// </summary>
    internal static class ScienceDataMoveList
    {
        /// <summary>The most moves one recording keeps; a busy science flight writes a few dozen.</summary>
        internal const int MaxMovesPerRecording = 2000;

        /// <summary>A deep copy (null for null or empty).</summary>
        internal static List<ScienceDataMove> Copy(List<ScienceDataMove> source)
        {
            if (source == null || source.Count == 0)
                return null;
            var copy = new List<ScienceDataMove>(source.Count);
            for (int i = 0; i < source.Count; i++)
                if (source[i] != null)
                    copy.Add(source[i].Clone());
            return copy.Count > 0 ? copy : null;
        }

        /// <summary>
        /// Appends <paramref name="move"/> after every move whose UT is not later. Returns false
        /// (nothing added) at the cap.
        /// </summary>
        internal static bool TryInsertByUT(ref List<ScienceDataMove> list, ScienceDataMove move,
            int cap = MaxMovesPerRecording)
        {
            if (move == null)
                return false;
            if (list == null)
                list = new List<ScienceDataMove>();
            if (list.Count >= cap)
                return false;
            int index = list.Count;
            while (index > 0 && list[index - 1] != null && list[index - 1].UT > move.UT)
                index--;
            list.Insert(index, move);
            return true;
        }

        /// <summary>
        /// Split carry: moves every record at or after <paramref name="splitUT"/> to the
        /// returned list (the later half), the rule the part events follow. Either side becomes
        /// null when empty.
        /// </summary>
        internal static List<ScienceDataMove> SplitAtUT(ref List<ScienceDataMove> first, double splitUT)
        {
            if (first == null || first.Count == 0)
            {
                first = null;
                return null;
            }
            List<ScienceDataMove> kept = null;
            List<ScienceDataMove> moved = null;
            for (int i = 0; i < first.Count; i++)
            {
                ScienceDataMove m = first[i];
                if (m == null)
                    continue;
                if (m.UT >= splitUT)
                    (moved ?? (moved = new List<ScienceDataMove>())).Add(m);
                else
                    (kept ?? (kept = new List<ScienceDataMove>())).Add(m);
            }
            first = kept;
            return moved;
        }

        /// <summary>Merge carry: both lists in UT order, target first on ties. Null when empty.</summary>
        internal static List<ScienceDataMove> Concat(List<ScienceDataMove> target, List<ScienceDataMove> absorbed)
        {
            int count = (target?.Count ?? 0) + (absorbed?.Count ?? 0);
            if (count == 0)
                return null;
            var merged = new List<ScienceDataMove>(count);
            if (target != null)
                merged.AddRange(target);
            if (absorbed != null)
                for (int i = 0; i < absorbed.Count; i++)
                    TryInsertByUT(ref merged, absorbed[i], int.MaxValue);
            merged.RemoveAll(m => m == null);
            return merged.Count > 0 ? merged : null;
        }

        /// <summary>Removes every move later than <paramref name="cutoffUT"/> (the quickload
        /// trim: that future did not happen).</summary>
        internal static bool TrimPastUT(List<ScienceDataMove> list, double cutoffUT)
        {
            if (list == null || list.Count == 0)
                return false;
            int before = list.Count;
            list.RemoveAll(m => m == null || m.UT > cutoffUT);
            return list.Count != before;
        }

        /// <summary>
        /// Moves every record later than <paramref name="endUT"/> onto it (the boring-tail
        /// trim: the data still moved, and the trimmed tail holds no flight to place it on).
        /// </summary>
        internal static bool ClampPastUT(List<ScienceDataMove> list, double endUT)
        {
            if (list == null || list.Count == 0 || double.IsNaN(endUT))
                return false;
            bool changed = false;
            for (int i = 0; i < list.Count; i++)
            {
                ScienceDataMove m = list[i];
                // A held unreadable node is written back verbatim, so its ut is not moved.
                if (m == null || m.IsRaw || m.UT <= endUT)
                    continue;
                ScienceDataMove copy = m.Clone();
                copy.UT = endUT;
                list[i] = copy;
                changed = true;
            }
            return changed;
        }
    }
}
