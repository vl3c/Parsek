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

        // Row id to recorded id of the rows in play: the drawing code asks in every frame, and is
        // answered with the recording's own string. PlaybackRows sets it with the rows.
        private static IReadOnlyDictionary<string, string> recordedInPlay;

        internal static void SetInPlay(IReadOnlyDictionary<string, string> recordedByRowId)
            => recordedInPlay = recordedByRowId;

        internal static string Of(string id, int ship)
            => string.IsNullOrEmpty(id) || ship <= 0
                ? id : id + Mark + ship.ToString(CultureInfo.InvariantCulture);

        /// <summary>The recorded flight's id behind <paramref name="id"/>; the id itself for every other
        /// one. A reader that looks a recording's data up by the id of a drawn row asks with this one.</summary>
        internal static string Recorded(string id)
        {
            int at = id != null ? id.IndexOf(Mark, StringComparison.Ordinal) : -1;
            if (at < 0)
                return id;
            return recordedInPlay != null && recordedInPlay.TryGetValue(id, out string recorded)
                ? recorded : id.Substring(0, at);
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
        private readonly Dictionary<string, string> recordedIdById;
        // The committed list the rows were last made from.
        private int madeAtCount = -1, madeAtVersion = -1;
        private readonly int[] recordedIndexAt;

        internal ShipRows(List<Recording> rows)
        {
            this.rows = rows;
            positionById = new Dictionary<string, int>(rows.Count, StringComparer.Ordinal);
            recordedIdById = new Dictionary<string, string>(rows.Count, StringComparer.Ordinal);
            recordedIndexAt = new int[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                positionById[rows[i].RecordingId] = i;
                if (rows[i].ShipRowOf?.RecordingId != null)
                    recordedIdById[rows[i].RecordingId] = rows[i].ShipRowOf.RecordingId;
                recordedIndexAt[i] = -1;
            }
        }

        internal int Count => rows.Count;
        internal Recording this[int position] => rows[position];
        internal bool Contains(string id) => id != null && positionById.ContainsKey(id);

        /// <summary>The recorded id behind the id of each row.</summary>
        internal IReadOnlyDictionary<string, string> RecordedIds => recordedIdById;

        /// <summary>Where the last <see cref="Refresh"/> found the recording of a row, -1 for nowhere. The
        /// list may have changed since: a reader checks the id there.</summary>
        internal int RecordedIndexAt(int position) => recordedIndexAt[position];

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
                {
                    recordedIndexAt[i] = -1;
                    continue;
                }
                recordedIndexAt[i] = recorded;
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
    /// flights that have several under way at once (docs/dev/done/plans/plan-ships-at-every-window.md). A row of
    /// a further ship shares the recorded flight's data under ids of its own, so state kept by row index,
    /// recording id or chain id stays apart for every ship.
    ///
    /// Readers that place, draw or watch ghosts by row index read <see cref="All"/>. Readers that ask what
    /// happened in the career, look a recording up by id, spawn, save or change one keep reading
    /// <see cref="RecordingStore.CommittedRecordings"/>: a further ship is no flight of its own.
    /// While no flight has several ships <see cref="All"/> is the committed list object itself.
    ///
    /// The row of a looped or route flight that is drawn past the end of its recording is a view of it
    /// (<see cref="ShowTails"/>), the committed ones too: whoever writes on a row writes on
    /// <see cref="Recording.Flown"/>.
    /// </summary>
    internal static class PlaybackRows
    {
        private static ShipRows ships = ShipRows.None;
        private static readonly RowList Rows = new RowList(true), FlownRows = new RowList(false);

        // [ERS-exempt] The rows are positions in the raw committed list, like every index-keyed ghost slot.
        private static IReadOnlyList<Recording> Committed => RecordingStore.CommittedRecordings;

        internal static bool HasShipRows => ships.Count > 0;

        /// <summary>Another object whenever the rows after the committed list are others. A cache that keeps
        /// a row index keys on it beside <see cref="RecordingStore.StateVersion"/>, which rows of further
        /// ships do not move.</summary>
        internal static object ShipRowsKey => ships;

        internal static IReadOnlyList<Recording> All => ships.Count == 0 && tails == null ? Committed : Rows;

        // The views of the rows drawn past their end, by row index.
        private static IReadOnlyDictionary<int, Recording> tails;

        /// <summary><see cref="All"/> without what is drawn past the end of a recording.</summary>
        internal static IReadOnlyList<Recording> WithoutTails => ships.Count == 0 ? Committed : FlownRows;

        /// <summary>
        /// Draws the rows <paramref name="views"/> names on past the end of their recordings (owner ruling 2026-12-26: a
        /// looped or route ship is always drawn), until the next call; null for none. Called once a frame with the units
        /// of that frame, because a flight that is still on its first run is drawn as it was recorded.
        /// </summary>
        internal static void ShowTails(IReadOnlyDictionary<int, Recording> views)
        {
            tails = views == null || views.Count == 0 ? null : views;
            if (tails != null)
                foreach (Recording view in tails.Values)
                    view.TakeLiveStateOfTailFrom(view.Tail.Of);
        }

        /// <summary>Up to its end the rows are drawn on as <paramref name="rows"/> has them: for whoever reads how a launch to come will
        /// be drawn, before the first of its loop has left.</summary>
        internal static ShownAs ShowAs(IReadOnlyList<Recording> rows)
        {
            var before = new ShownAs(tails);
            IReadOnlyList<Recording> flown = WithoutTails;
            Dictionary<int, Recording> views = null;
            for (int i = 0; rows != null && i < rows.Count && i < flown.Count; i++)
                if (rows[i]?.Tail != null && string.Equals(rows[i].RecordingId, flown[i]?.RecordingId, StringComparison.Ordinal))
                    (views = views ?? new Dictionary<int, Recording>())[i] = rows[i];
            tails = views;
            return before;
        }

        internal struct ShownAs : IDisposable
        {
            private readonly IReadOnlyDictionary<int, Recording> before;

            internal ShownAs(IReadOnlyDictionary<int, Recording> before) { this.before = before; }

            public void Dispose() => tails = before;
        }

        /// <summary>Whether the recording <paramref name="recordingId"/> is drawn on along an orbit behind its end now
        /// (<see cref="DrawnTail.FliesOn"/>).</summary>
        internal static bool FliesOnPastItsEnd(string recordingId)
        {
            if (tails != null && recordingId != null)
                foreach (Recording view in tails.Values)
                    if (string.Equals(view.RecordingId, recordingId, StringComparison.Ordinal))
                        return view.Tail.FliesOn;
            return false;
        }

        /// <summary>The row of <paramref name="recording"/> as it is drawn, for a reader that has the recording and not
        /// its index.</summary>
        internal static Recording Drawn(Recording recording)
        {
            if (tails != null && recording != null)
                foreach (Recording view in tails.Values)
                    if (string.Equals(view.RecordingId, recording.RecordingId, StringComparison.Ordinal))
                        return view;
            return recording;
        }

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
            // Asked for every row in every frame: the place it had at the last refresh first.
            int last = ships.RecordedIndexAt(index - Committed.Count);
            if (last >= 0 && last < Committed.Count
                && string.Equals(Committed[last]?.RecordingId, id, StringComparison.Ordinal))
                return last;
            for (int i = 0; i < Committed.Count; i++)
                if (string.Equals(Committed[i]?.RecordingId, id, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        /// <summary>The id the ship that draws the row <paramref name="ofRowId"/> has for the recording
        /// <paramref name="recordedId"/>: its own row's, the recording's own when it has no row of it.
        /// An anchor or a neighbour named by its recorded id is looked for on the same ship with this.</summary>
        internal static string IdOnShipOf(string recordedId, string ofRowId)
        {
            int ship = ships.Count == 0 ? 0 : ShipRowId.ShipOf(ofRowId);
            if (ship == 0 || string.IsNullOrEmpty(recordedId))
                return recordedId;
            string id = ShipRowId.Of(ShipRowId.Recorded(recordedId), ship);
            return ships.Contains(id) ? id : recordedId;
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
                Set(new ShipRows(new List<Recording>(now)));
                RecordingStore.NotifyCommittedRecordingRemoved(committed + k, row, null);
                gone++;
            }
            for (int k = 0; k < next.Count; k++)
            {
                if (k < now.Count && string.Equals(now[k].RecordingId, next[k].RecordingId, StringComparison.Ordinal))
                    continue;
                now.Insert(k, next[k]);
                Set(new ShipRows(new List<Recording>(now)));
                RecordingStore.NotifyCommittedRecordingInserted(committed + k);
                come++;
            }
            Set(next);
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
        internal static void Clear()
        {
            tails = null;
            Set(ShipRows.None);
        }

        private static void Set(ShipRows next)
        {
            ships = next;
            ShipRowId.SetInPlay(next.Count == 0 ? null : next.RecordedIds);
        }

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
            private readonly bool withTails;

            internal RowList(bool withTails) => this.withTails = withTails;

            public int Count => Committed.Count + ships.Count;

            public Recording this[int index]
            {
                get
                {
                    Recording row = index < Committed.Count ? Committed[index] : ships[index - Committed.Count];
                    // The list may have changed since the views were shown.
                    return withTails && tails != null && tails.TryGetValue(index, out Recording view)
                        && ReferenceEquals(view.Tail.Of, row) ? view : row;
                }
            }

            public IEnumerator<Recording> GetEnumerator()
            {
                for (int i = 0; i < Count; i++)
                    yield return this[i];
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
