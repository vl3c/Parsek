using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Ids of the rows a second ship of one looped flight plays on (<see cref="PlaybackRows"/>): the
    /// recorded flight's own id, "#ship" and the ship's number from 1. Never saved.
    /// </summary>
    internal static class ShipRowId
    {
        private const string Mark = "#ship";

        internal static string Of(string id, int ship)
            => string.IsNullOrEmpty(id) || ship <= 0
                ? id : id + Mark + ship.ToString(CultureInfo.InvariantCulture);

        /// <summary>The recorded flight's id behind <paramref name="id"/>; the id itself for every other
        /// one. A reader that looks a recording's data up by the id of a drawn row asks with this one.</summary>
        internal static string Recorded(string id)
        {
            int at = id != null ? id.IndexOf(Mark, StringComparison.Ordinal) : -1;
            return at < 0 ? id : id.Substring(0, at);
        }

        /// <summary>The number of the ship, 0 for the recorded flight's own row.</summary>
        internal static int ShipOf(string id)
        {
            int at = id != null ? id.IndexOf(Mark, StringComparison.Ordinal) : -1;
            return at >= 0 && int.TryParse(id.Substring(at + Mark.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out int ship) ? ship : 0;
        }
    }

    /// <summary>The rows of the ships a scene's loop units play beside the recorded flights' own
    /// (<see cref="PlaybackRows"/>), in the order they follow the committed list. Which
    /// rows there are never changes; <see cref="Refresh"/> keeps each like its recording.</summary>
    internal sealed class ShipRows
    {
        internal static readonly ShipRows None = new ShipRows(new List<Recording>());

        private readonly List<Recording> rows;
        private readonly Dictionary<string, int> positionById;
        // The committed list the rows were last made from.
        private int madeAtCount = -1, madeAtVersion = -1;

        internal ShipRows(List<Recording> rows)
        {
            this.rows = rows;
            positionById = new Dictionary<string, int>(rows.Count, StringComparer.Ordinal);
            for (int i = 0; i < rows.Count; i++)
                positionById[rows[i].RecordingId] = i;
        }

        internal int Count => rows.Count;
        internal Recording this[int position] => rows[position];
        internal bool Contains(string id) => id != null && positionById.ContainsKey(id);

        /// <summary>Keeps the rows like the recordings they show: made anew when the committed list has
        /// changed, and between two changes only what the game writes in place.</summary>
        internal void Refresh(IReadOnlyList<Recording> committed, int version)
        {
            if (rows.Count == 0)
                return;
            if (madeAtCount == committed.Count && madeAtVersion == version)
            {
                for (int i = 0; i < rows.Count; i++)
                    rows[i].TakeLiveStateFrom(rows[i].ShipRowOf);
                return;
            }
            madeAtCount = committed.Count;
            madeAtVersion = version;
            var recordedIndex = new Dictionary<string, int>(committed.Count, StringComparer.Ordinal);
            for (int i = 0; i < committed.Count; i++)
                if (committed[i]?.RecordingId != null)
                    recordedIndex[committed[i].RecordingId] = i;
            for (int i = 0; i < rows.Count; i++)
            {
                // A deleted recording keeps its row until the next build drops it.
                if (!recordedIndex.TryGetValue(rows[i].ShipRowOf.RecordingId, out int recorded))
                    continue;
                Recording of = committed[recorded];
                int ship = ShipRowId.ShipOf(rows[i].RecordingId), parent = of.LoopSyncParentIdx;
                Recording row = rows[i] = of.CreateShipRow(ship);
                if (parent >= 0 && parent < committed.Count && committed[parent] != null
                    && positionById.TryGetValue(ShipRowId.Of(committed[parent].RecordingId, ship), out int position))
                    row.LoopSyncParentIdx = committed.Count + position;
            }
        }
    }

    /// <summary>
    /// The rows a scene draws ghosts by: the committed list, then the rows of further ships of looped
    /// flights that have several under way at once (docs/dev/plans/plan-ships-at-every-window.md). A row of
    /// a further ship shares the recorded flight's data under ids of its own, so state kept by row index,
    /// recording id or chain id stays apart for every ship.
    ///
    /// Readers that place, draw or watch ghosts by row index read <see cref="All"/>. Readers that ask what
    /// happened in the career, look a recording up by id, spawn, save or change one keep reading
    /// <see cref="RecordingStore.CommittedRecordings"/>: a further ship is no flight of its own.
    /// While no flight has several ships <see cref="All"/> is the committed list object itself.
    /// </summary>
    internal static class PlaybackRows
    {
        private static ShipRows ships = ShipRows.None;
        private static readonly RowList Rows = new RowList();

        // [ERS-exempt] The rows are positions in the raw committed list, like every index-keyed ghost slot.
        private static IReadOnlyList<Recording> Committed => RecordingStore.CommittedRecordings;

        internal static bool HasShipRows => ships.Count > 0;

        /// <summary>Another object whenever the rows after the committed list are others. A cache that keeps
        /// a row index keys on it beside <see cref="RecordingStore.StateVersion"/>, which rows of further
        /// ships do not move.</summary>
        internal static object ShipRowsKey => ships;

        internal static IReadOnlyList<Recording> All => ships.Count == 0 ? Committed : Rows;

        /// <summary>True for the row of a further ship: never spawned, saved, scored or recorded into.</summary>
        internal static bool IsShipRow(int index)
            => ships.Count > 0 && index >= Committed.Count && index < Committed.Count + ships.Count;

        /// <summary>The committed index of the recorded flight behind a row, the index itself for a
        /// committed one, -1 when the recording is gone.</summary>
        internal static int RecordedIndexOf(int index)
        {
            if (!IsShipRow(index))
                return index;
            string id = ships[index - Committed.Count].ShipRowOf.RecordingId;
            for (int i = 0; i < Committed.Count; i++)
                if (string.Equals(Committed[i]?.RecordingId, id, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        /// <summary>
        /// Makes <paramref name="next"/> the rows after the committed list. Rows that go and rows that come
        /// are announced one by one through the committed list's own notifications, so every index-keyed
        /// state of the scene ends the ghosts of the former and moves with the latter.
        /// </summary>
        internal static void Publish(ShipRows next)
        {
            next = next ?? ShipRows.None;
            if (ReferenceEquals(next, ships))
                return;
            int committed = Committed.Count, gone = 0, come = 0;
            var now = new List<Recording>(ships.Count);
            for (int i = 0; i < ships.Count; i++)
                now.Add(ships[i]);
            bool sameOrder = KeepsOrder(now, next);
            for (int k = now.Count - 1; k >= 0; k--)
            {
                if (sameOrder && next.Contains(now[k].RecordingId))
                    continue;
                Recording row = now[k];
                RecordingStore.NotifyCommittedRecordingRemoving(committed + k, row);
                now.RemoveAt(k);
                ships = new ShipRows(new List<Recording>(now));
                RecordingStore.NotifyCommittedRecordingRemoved(committed + k, row, null);
                gone++;
            }
            for (int k = 0; k < next.Count; k++)
            {
                if (k < now.Count && string.Equals(now[k].RecordingId, next[k].RecordingId, StringComparison.Ordinal))
                    continue;
                now.Insert(k, next[k]);
                ships = new ShipRows(new List<Recording>(now));
                RecordingStore.NotifyCommittedRecordingInserted(committed + k);
                come++;
            }
            ships = next;
            Refresh();
            if (gone > 0 || come > 0)
                ParsekLog.Info("ShipRows",
                    "rows of further ships: " + next.Count.ToString(CultureInfo.InvariantCulture)
                    + " after " + committed.ToString(CultureInfo.InvariantCulture) + " committed, came="
                    + come.ToString(CultureInfo.InvariantCulture) + " went=" + gone.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Called by the committed list right after it grew at its end: the rows after it moved up
        /// by one, which only they notice.</summary>
        internal static void OnCommittedAppended(int index)
        {
            if (ships.Count == 0)
                return;
            ships.Refresh(Committed, RecordingStore.StateVersion);
            RecordingStore.NotifyCommittedRecordingInserted(index);
        }

        /// <summary>Once a frame, before the ghosts are placed.</summary>
        internal static void Refresh()
        {
            if (ships.Count > 0)
                ships.Refresh(Committed, RecordingStore.StateVersion);
        }

        /// <summary>Forgets the rows without a word: a scene that starts or ends holds no state for them.</summary>
        internal static void Clear() => ships = ShipRows.None;

        // The rows both hold stand in the same order.
        private static bool KeepsOrder(List<Recording> now, ShipRows next)
        {
            var kept = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording row in now)
                kept.Add(row.RecordingId);
            int at = 0;
            for (int k = 0; k < next.Count; k++)
            {
                if (!kept.Contains(next[k].RecordingId))
                    continue;
                while (at < now.Count && !next.Contains(now[at].RecordingId))
                    at++;
                if (at >= now.Count || !string.Equals(now[at].RecordingId, next[k].RecordingId, StringComparison.Ordinal))
                    return false;
                at++;
            }
            return true;
        }

        // The live view: a commit in mid-frame is seen at once, as on the committed list itself.
        private sealed class RowList : IReadOnlyList<Recording>
        {
            public int Count => Committed.Count + ships.Count;

            public Recording this[int index]
                => index < Committed.Count ? Committed[index] : ships[index - Committed.Count];

            public IEnumerator<Recording> GetEnumerator()
            {
                for (int i = 0; i < Count; i++)
                    yield return this[i];
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
