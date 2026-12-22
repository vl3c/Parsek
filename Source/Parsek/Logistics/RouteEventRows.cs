using System.Collections;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// A list of stored route event rows read as the rows they stand for: every
    /// <see cref="RouteRunTable"/> among them gives back its runs' rows one by one, in place.
    /// Read only; a row that comes out of a table is built when it is read, so a reader that
    /// walks every row at a UI rate reads the stored rows instead
    /// (<see cref="RouteEventLog.StoredRows"/>).
    /// </summary>
    internal sealed class RouteEventRows : IReadOnlyList<RouteEvent>
    {
        private readonly IReadOnlyList<RouteEvent> stored;
        // The first expanded index of each stored row; one more entry holds the total.
        private readonly int[] firstIndex;
        private int lastStored;

        private RouteEventRows(IReadOnlyList<RouteEvent> stored)
        {
            this.stored = stored;
            firstIndex = new int[stored.Count + 1];
            for (int i = 0; i < stored.Count; i++)
                firstIndex[i + 1] = firstIndex[i] + (stored[i]?.RunTable != null ? stored[i].RunTable.RowCount : 1);
        }

        /// <summary>
        /// <paramref name="stored"/> with every table expanded; the list itself when it holds no
        /// table. The view reads the list as it is now: take a new one after the list changes.
        /// </summary>
        internal static IReadOnlyList<RouteEvent> Of(IReadOnlyList<RouteEvent> stored)
        {
            if (stored == null)
                return null;
            for (int i = 0; i < stored.Count; i++)
            {
                if (stored[i]?.RunTable != null)
                    return new RouteEventRows(stored);
            }
            return stored;
        }

        public int Count => firstIndex[firstIndex.Length - 1];

        public RouteEvent this[int index]
        {
            get
            {
                int s = FindStored(index);
                RouteEvent e = stored[s];
                return e?.RunTable != null ? e.RunTable.RowAt(index - firstIndex[s]) : e;
            }
        }

        // Readers walk forward, so the stored row of the previous read (or the one after it) is
        // almost always the answer.
        private int FindStored(int index)
        {
            if (index < 0 || index >= Count)
                throw new System.ArgumentOutOfRangeException(nameof(index));
            int s = lastStored;
            if (index >= firstIndex[s])
            {
                if (index < firstIndex[s + 1])
                    return s;
                if (index < firstIndex[s + 2])
                    return lastStored = s + 1;
            }
            int lo = 0;
            int hi = stored.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (firstIndex[mid] <= index)
                    lo = mid;
                else
                    hi = mid - 1;
            }
            return lastStored = lo;
        }

        public IEnumerator<RouteEvent> GetEnumerator()
        {
            for (int i = 0; i < stored.Count; i++)
            {
                RouteRunTable table = stored[i]?.RunTable;
                if (table == null)
                {
                    yield return stored[i];
                    continue;
                }
                for (int r = 0; r < table.RowCount; r++)
                    yield return table.RowAt(r);
            }
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
