using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The rows of Real Spawn Control that a time jump carries over until their speed is measured again
    /// (flight recorder design 14.6). A jump turns the line between the player and a ghost with the orbit or
    /// the ground, so a position sampled before it reads as tens of metres per second against one after it: the
    /// row fell out of the list as a ghost flying past, and the window closed itself (lane RSC-7,
    /// 2026-12-31_2026). The same holds between a ship on rails and in physics in the seconds after the jump.
    /// </summary>
    internal sealed class JumpedRows
    {
        private readonly HashSet<string> waiting = new HashSet<string>();
        private int clockSetFrame = int.MinValue;
        private float begunAt;

        /// <summary>How long after a jump a carried ghost may be out of the list before its row counts as ended:
        /// the replay of the ship's next flight is built in the first frames after the jump.</summary>
        internal const float GraceSeconds = 3f;

        /// <summary>A carried row still has no speed: the next scan comes early, and the window stays open.</summary>
        internal bool Waiting => waiting.Count > 0;
        internal int Count => waiting.Count;

        /// <summary>True once per jump, told by the frame of the last clock set
        /// (<see cref="TimeJumpManager.LastClockSetFrame"/>; <c>int.MinValue</c> is "none").</summary>
        internal bool IsNewJump(int lastClockSetFrame)
            => lastClockSetFrame != int.MinValue && lastClockSetFrame != clockSetFrame;

        /// <summary>Carries every row of the list as it was before the jump.</summary>
        internal void Begin(int lastClockSetFrame, float now, IEnumerable<NearbySpawnCandidate> rows)
        {
            clockSetFrame = lastClockSetFrame;
            begunAt = now;
            waiting.Clear();
            foreach (NearbySpawnCandidate row in rows)
                if (!string.IsNullOrEmpty(row.recordingId))
                    waiting.Add(row.recordingId);
        }

        /// <summary>
        /// Whether two samples of a ghost make a speed. While rows are carried, only two of the same kind do,
        /// both on rails or both in physics.
        /// </summary>
        internal bool CanCompare(bool thenOnRails, bool nowOnRails) => waiting.Count == 0 || thenOnRails == nowOnRails;

        /// <summary>A ghost with no speed yet: true keeps its row, with the speed unknown and its Warp greyed.</summary>
        internal bool Keeps(string recordingId) => recordingId != null && waiting.Contains(recordingId);

        /// <summary>The ghost has a speed again, so the ordinary limits decide.</summary>
        internal void Measured(string recordingId)
        {
            if (recordingId != null)
                waiting.Remove(recordingId);
        }

        /// <summary>After a scan: past <see cref="GraceSeconds"/> a carried row the scan did not list has ended
        /// (real by now, or out of reach).</summary>
        internal void KeepOnly(IEnumerable<NearbySpawnCandidate> listed, float now)
        {
            if (waiting.Count == 0 || now - begunAt < GraceSeconds)
                return;
            var ids = new HashSet<string>();
            foreach (NearbySpawnCandidate row in listed)
                if (row.recordingId != null)
                    ids.Add(row.recordingId);
            waiting.IntersectWith(ids);
        }

        internal void Clear() => waiting.Clear();
    }
}
