using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// PURE: the chain facts of one list of recordings, built in one walk, so a pass that asks the
    /// chain queries of <c>RecordingChainQueries</c> for every recording pays one walk of
    /// the list instead of several per recording (todo PLAYBACK-FLAGS-CHAIN-QUERIES-QUADRATIC: the
    /// flight playback flags pass asked about seven whole-list walks per chain piece every frame).
    ///
    /// <para><b>Same answers as the walks.</b> Each query here returns what its walk in
    /// <c>RecordingChainQueries</c> (<c>...Walk</c>) or <see cref="LinkedOldTip"/> returns
    /// over the list the index was built from, for any recording, in the list or not, with the
    /// walk's own guards first. Per chain id and branch (ordinal, as the walks compare) it keeps
    /// the highest chain index (mid-segment, linked old tip); per parent branch point id the vessel
    /// pids of the rows that start there and how many are switch continuation segments (the
    /// switch-link half of the linked old tip); per chain id on branch 0 it keeps
    /// whether any piece loops, the end UT the walk's strict-greater fold over the list would
    /// reach (the first piece in list order holding the highest end, NaN never taken), and the
    /// distinct chain indices of its pieces in ascending order with the first list position of
    /// each (predecessor: the highest non-negative index below the asked one, else the walk's
    /// fallback match on <see cref="NoPreviousChainIndexSentinel"/>). Null entries
    /// and entries with no chain id are skipped; no walk can match them (the mid-segment, end,
    /// looping and predecessor walks would throw on a null entry instead).</para>
    ///
    /// <para>The answers hold while the list and the chain fields, branch point ids, vessel pids,
    /// switch segment stamps, terminal states, loop flag, split rule version and trajectory bounds
    /// of its recordings are unchanged since <see cref="Build"/>; the
    /// owner builds it once per synchronous pass that changes none of them. A rebuild reuses
    /// every buffer, so a steady list allocates nothing.</para>
    ///
    /// <para>The facts are kept from one pass to the next, together with everything
    /// <see cref="Build"/> read of each row (<see cref="RowFacts"/>): a later build compares the
    /// rows to that and refills only when one of them reads otherwise. A field <see cref="Build"/>
    /// starts to read must be added there.</para>
    /// </summary>
    internal sealed class CommittedChainIndex
    {
        private struct ChainKey
        {
            internal string ChainId;
            internal int Branch;
        }

        private sealed class ChainKeyComparer : IEqualityComparer<ChainKey>
        {
            internal static readonly ChainKeyComparer Instance = new ChainKeyComparer();

            public bool Equals(ChainKey a, ChainKey b)
            {
                return a.Branch == b.Branch && string.Equals(a.ChainId, b.ChainId, StringComparison.Ordinal);
            }

            public int GetHashCode(ChainKey key)
            {
                // string.GetHashCode is ordinal.
                return unchecked(key.ChainId.GetHashCode() * 31 + key.Branch);
            }
        }

        private struct ChainFacts
        {
            internal int MaxChainIndex;
            // Branch 0 only.
            internal bool Looping;
            internal double MaxEndUT;
            internal int PieceStart;
            internal int PieceCount;
        }

        /// <summary>One branch-0 piece: its chain slot, chain index and list position.</summary>
        private struct Piece
        {
            internal int Slot;
            internal int ChainIndex;
            internal int Position;
        }

        /// <summary>The value of <c>RecordingChainQueries.NoPreviousChainIndex</c>, held here so
        /// this type names nothing it is asked from (equality pinned in CommittedChainIndexTests).</summary>
        internal const int NoPreviousChainIndexSentinel = int.MinValue;

        private readonly Dictionary<ChainKey, int> slotByKey =
            new Dictionary<ChainKey, int>(ChainKeyComparer.Instance);
        private ChainFacts[] facts = new ChainFacts[16];
        private int factCount;
        private Piece[] pieces = new Piece[16];
        private int pieceCount;
        // The rows that start at a branch point, for the switch-link half of LinkedOldTip: per
        // parent branch point id, the vessel pids of its children and whether one is a switch
        // continuation segment.
        private readonly Dictionary<string, List<uint>> childPidsByParentBranchPoint =
            new Dictionary<string, List<uint>>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> switchSegmentsByParentBranchPoint =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Stack<List<uint>> spareChildPidLists = new Stack<List<uint>>();
        private IReadOnlyList<Recording> builtFrom;
        private int builtCount = -1;

        /// <summary>Everything <see cref="Build"/> reads of one row.</summary>
        private struct RowFacts
        {
            internal string ChainId;
            internal string ParentBranchPointId;
            internal string SwitchSegmentSessionId;
            internal double EndUT;
            internal int Branch;
            internal int ChainIndex;
            internal uint VesselPersistentId;
            internal bool Looping;

            internal static RowFacts Of(Recording rec)
            {
                RowFacts row = default(RowFacts);
                if (rec == null)
                    return row;
                if (!string.IsNullOrEmpty(rec.ParentBranchPointId))
                {
                    row.ParentBranchPointId = rec.ParentBranchPointId;
                    row.VesselPersistentId = rec.VesselPersistentId;
                    row.SwitchSegmentSessionId = rec.SwitchSegmentSessionId;
                }
                if (string.IsNullOrEmpty(rec.ChainId))
                    return row;
                row.ChainId = rec.ChainId;
                row.Branch = rec.ChainBranch;
                row.ChainIndex = rec.ChainIndex;
                if (row.Branch == 0)
                {
                    row.Looping = rec.LoopPlayback;
                    row.EndUT = rec.EndUT;
                }
                return row;
            }

            internal bool SameAs(in RowFacts other)
            {
                return ReferenceEquals(ChainId, other.ChainId)
                    && ReferenceEquals(ParentBranchPointId, other.ParentBranchPointId)
                    && ReferenceEquals(SwitchSegmentSessionId, other.SwitchSegmentSessionId)
                    && Branch == other.Branch
                    && ChainIndex == other.ChainIndex
                    && VesselPersistentId == other.VesselPersistentId
                    && Looping == other.Looping
                    && EndUT.Equals(other.EndUT);
            }
        }

        // What the kept facts were built from, by list position; rowCount is -1 while there are none.
        private RowFacts[] rowFacts = new RowFacts[0];
        private int rowCount = -1;
        // The last slot lookup: a pass asks several queries of one recording in a row.
        private string lastChainId;
        private int lastBranch;
        private int lastSlot;

        /// <summary>The list the index was last built from (null after <see cref="Clear"/>).</summary>
        internal IReadOnlyList<Recording> BuiltFrom => builtFrom;

        /// <summary>The list's count at the last build.</summary>
        internal int BuiltCount => builtCount;

        /// <summary>Distinct (chain id, branch) pairs seen by the last build.</summary>
        internal int ChainBranchCount => factCount;

        /// <summary>Drops every fact and every recording reference; buffers stay allocated.</summary>
        internal void Clear()
        {
            rowCount = -1;
            lastChainId = null;
            slotByKey.Clear();
            foreach (List<uint> pids in childPidsByParentBranchPoint.Values)
            {
                pids.Clear();
                spareChildPidLists.Push(pids);
            }
            childPidsByParentBranchPoint.Clear();
            switchSegmentsByParentBranchPoint.Clear();
            factCount = 0;
            pieceCount = 0;
            builtFrom = null;
            builtCount = -1;
        }

        /// <summary>
        /// Drops the list and keeps the facts, which name no recording: a <see cref="Build"/> from
        /// rows that still say the same takes them over.
        /// </summary>
        internal void Release()
        {
            builtFrom = null;
            builtCount = -1;
        }

        /// <summary>Builds the index from <paramref name="rows"/> in one walk (null reads as empty).
        /// Facts kept from an earlier build stand when every row reads as it did then.</summary>
        internal void Build(IReadOnlyList<Recording> rows)
        {
            int count = rows == null ? 0 : rows.Count;
            if (HoldsFactsOf(rows, count))
            {
                builtFrom = rows;
                builtCount = count;
                return;
            }
            Clear();
            if (rowFacts.Length < count)
                rowFacts = new RowFacts[count];
            for (int i = 0; i < count; i++)
            {
                Recording rec = rows[i];
                rowFacts[i] = RowFacts.Of(rec);
                if (rec != null && !string.IsNullOrEmpty(rec.ParentBranchPointId))
                {
                    if (!childPidsByParentBranchPoint.TryGetValue(rec.ParentBranchPointId, out List<uint> pids))
                    {
                        pids = spareChildPidLists.Count > 0 ? spareChildPidLists.Pop() : new List<uint>(2);
                        childPidsByParentBranchPoint.Add(rec.ParentBranchPointId, pids);
                    }
                    pids.Add(rec.VesselPersistentId);
                    if (!string.IsNullOrEmpty(rec.SwitchSegmentSessionId))
                    {
                        switchSegmentsByParentBranchPoint.TryGetValue(rec.ParentBranchPointId, out int n);
                        switchSegmentsByParentBranchPoint[rec.ParentBranchPointId] = n + 1;
                    }
                }
                if (rec == null || string.IsNullOrEmpty(rec.ChainId))
                    continue;
                var key = new ChainKey { ChainId = rec.ChainId, Branch = rec.ChainBranch };
                if (!slotByKey.TryGetValue(key, out int slot))
                {
                    slot = factCount++;
                    if (slot == facts.Length)
                        Array.Resize(ref facts, facts.Length * 2);
                    facts[slot] = new ChainFacts
                    {
                        MaxChainIndex = rec.ChainIndex,
                        MaxEndUT = double.NegativeInfinity,
                    };
                    slotByKey.Add(key, slot);
                }
                else if (rec.ChainIndex > facts[slot].MaxChainIndex)
                {
                    facts[slot].MaxChainIndex = rec.ChainIndex;
                }

                if (rec.ChainBranch != 0)
                    continue;
                if (rec.LoopPlayback)
                    facts[slot].Looping = true;
                // The walk's fold: strictly greater wins, so the first piece in list order holding
                // the highest end is kept and a NaN end is never taken.
                double endUT = rec.EndUT;
                if (endUT > facts[slot].MaxEndUT)
                    facts[slot].MaxEndUT = endUT;
                if (pieceCount == pieces.Length)
                    Array.Resize(ref pieces, pieces.Length * 2);
                pieces[pieceCount++] = new Piece { Slot = slot, ChainIndex = rec.ChainIndex, Position = i };
            }

            SortPieces(pieces, pieceCount);
            // Keep the first list position of each (slot, chain index): the walk's first match.
            int kept = 0;
            for (int p = 0; p < pieceCount; p++)
            {
                Piece piece = pieces[p];
                if (kept > 0 && pieces[kept - 1].Slot == piece.Slot && pieces[kept - 1].ChainIndex == piece.ChainIndex)
                    continue;
                if (kept == 0 || pieces[kept - 1].Slot != piece.Slot)
                    facts[piece.Slot].PieceStart = kept;
                facts[piece.Slot].PieceCount++;
                pieces[kept++] = piece;
            }
            pieceCount = kept;
            rowCount = count;
            builtFrom = rows;
            builtCount = count;
        }

        private bool HoldsFactsOf(IReadOnlyList<Recording> rows, int count)
        {
            if (rowCount != count)
                return false;
            for (int i = 0; i < count; i++)
                if (!RowFacts.Of(rows[i]).SameAs(in rowFacts[i]))
                    return false;
            return true;
        }

        private bool TryGetSlot(string chainId, int branch, out int slot)
        {
            if (chainId != null && ReferenceEquals(chainId, lastChainId) && branch == lastBranch)
            {
                slot = lastSlot;
                return slot >= 0;
            }
            bool found = slotByKey.TryGetValue(new ChainKey { ChainId = chainId, Branch = branch }, out slot);
            if (!found)
                slot = -1;
            lastChainId = chainId;
            lastBranch = branch;
            lastSlot = slot;
            return found;
        }

        /// <summary><c>RecordingChainQueries.IsChainLoopingWalk</c> from the index.</summary>
        internal bool IsChainLooping(string chainId)
        {
            if (string.IsNullOrEmpty(chainId)) return false;
            return TryGetSlot(chainId, 0, out int slot) && facts[slot].Looping;
        }

        /// <summary><c>RecordingChainQueries.IsChainMidSegmentWalk</c> from the index.</summary>
        internal bool IsChainMidSegment(Recording rec)
        {
            if (string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0) return false;
            if (rec.ChainBranch > 0) return false;
            return TryGetSlot(rec.ChainId, 0, out int slot) && facts[slot].MaxChainIndex > rec.ChainIndex;
        }

        /// <summary><c>RecordingChainQueries.GetChainEndUTWalk</c> from the index.</summary>
        internal double GetChainEndUT(Recording rec)
        {
            if (string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0) return rec.EndUT;
            double maxEnd = rec.EndUT;
            if (TryGetSlot(rec.ChainId, 0, out int slot) && facts[slot].MaxEndUT > maxEnd)
                maxEnd = facts[slot].MaxEndUT;
            return maxEnd;
        }

        /// <summary><see cref="LinkedOldTip.Is(Recording, IReadOnlyList{Recording})"/> over the
        /// built list, from the index.</summary>
        internal bool IsLinkedOldTip(Recording rec)
        {
            if (!LinkedOldTip.CanBeOne(rec))
                return false;
            if (!string.IsNullOrEmpty(rec.ChainId)
                && TryGetSlot(rec.ChainId, rec.ChainBranch, out int slot)
                && facts[slot].MaxChainIndex > rec.ChainIndex)
                return true;
            return LinkedOldTip.IsSwitchLinkCandidate(rec) && FliesOnAtChildBranchPoint(rec);
        }

        /// <summary>A row other than <paramref name="rec"/> starts at its child branch point with its
        /// vessel pid, or is a switch continuation segment there.</summary>
        private bool FliesOnAtChildBranchPoint(Recording rec)
        {
            string bpId = rec.ChildBranchPointId;
            // The walk skips the row itself; a row that starts at its own child branch point is not
            // a shape any writer makes, but the counts below leave it out the same way.
            bool selfStartsThere = string.Equals(rec.ParentBranchPointId, bpId, StringComparison.Ordinal);
            switchSegmentsByParentBranchPoint.TryGetValue(bpId, out int segments);
            if (selfStartsThere && !string.IsNullOrEmpty(rec.SwitchSegmentSessionId))
                segments--;
            if (segments > 0)
                return true;
            if (!childPidsByParentBranchPoint.TryGetValue(bpId, out List<uint> pids))
                return false;
            int same = 0;
            for (int i = 0; i < pids.Count; i++)
                if (pids[i] == rec.VesselPersistentId)
                    same++;
            if (selfStartsThere)
                same--;
            return same > 0;
        }

        /// <summary><c>RecordingChainQueries.GetChainPredecessorIndexWalk</c> from the index.</summary>
        internal int GetChainPredecessorIndex(Recording rec)
        {
            if (rec == null) return -1;
            if (string.IsNullOrEmpty(rec.ChainId)) return -1;
            if (rec.ChainBranch != 0) return -1;
            if (rec.ChainIndex <= 0) return -1;
            if (!TryGetSlot(rec.ChainId, 0, out int slot)) return -1;
            int start = facts[slot].PieceStart;
            int count = facts[slot].PieceCount;
            // The highest chain index below the asked one (ascending run).
            int lo = start, hi = start + count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (pieces[mid].ChainIndex < rec.ChainIndex)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            if (found >= 0 && pieces[found].ChainIndex >= 0)
                return pieces[found].Position;
            // No non-negative piece below: the walk then looks for a piece whose index is the
            // "none" sentinel, which sorts first.
            if (count > 0 && pieces[start].ChainIndex == NoPreviousChainIndexSentinel)
                return pieces[start].Position;
            return -1;
        }

        private static bool PieceLess(Piece a, Piece b)
        {
            if (a.Slot != b.Slot) return a.Slot < b.Slot;
            if (a.ChainIndex != b.ChainIndex) return a.ChainIndex < b.ChainIndex;
            return a.Position < b.Position;
        }

        /// <summary>In-place heapsort by (slot, chain index, position): no allocation, and
        /// O(n log n) whatever order the list holds its pieces in.</summary>
        private static void SortPieces(Piece[] a, int n)
        {
            for (int i = n / 2 - 1; i >= 0; i--)
                SiftDown(a, i, n);
            for (int end = n - 1; end > 0; end--)
            {
                Piece top = a[0];
                a[0] = a[end];
                a[end] = top;
                SiftDown(a, 0, end);
            }
        }

        private static void SiftDown(Piece[] a, int root, int n)
        {
            while (true)
            {
                int child = 2 * root + 1;
                if (child >= n) return;
                if (child + 1 < n && PieceLess(a[child], a[child + 1]))
                    child++;
                if (!PieceLess(a[root], a[child]))
                    return;
                Piece t = a[root];
                a[root] = a[child];
                a[child] = t;
                root = child;
            }
        }
    }

    /// <summary>
    /// A pass-long scope in which the committed-list chain queries of
    /// <c>RecordingChainQueries</c> (<c>IsChainLooping</c>, <c>IsChainMidSegment</c>,
    /// <c>GetChainEndUT</c>, <c>GetChainPredecessorIndex</c>, <c>IsLinkedOldTip</c>) answer from a
    /// <see cref="CommittedChainIndex"/> built once at <see cref="Begin"/> instead of walking the
    /// store's committed list per call. Opened by the flight playback
    /// flags pass (<c>ParsekFlightPlaybackHost.ComputePlaybackFlags</c>, try / finally), which
    /// changes neither the list nor any recording's chain fields, loop flag, split rule version or
    /// trajectory; outside a scope every query walks, as before. A query whose list is not the one
    /// the index was built from, or whose count or the store's state version (<c>RecordingStore.StateVersion</c>, passed in by the callers)
    /// moved since, walks too (counted as a fallback). Scopes nest; the outermost
    /// <see cref="End"/> logs the counts (Verbose, rate-limited) and releases the list, so no
    /// recording reference outlives the pass (the facts, which name none, are kept).
    /// </summary>
    internal static class CommittedChainIndexScope
    {
        private static int depth;
        private static int builtStateVersion;
        private static int lookups;
        private static int fallbacks;
        private static readonly CommittedChainIndex index = new CommittedChainIndex();

        private static readonly string SummaryKey = ParsekLog.ComposeKey("RecordingStore", "chain-index-scope");

        private static readonly Func<(int rows, int chains, int lookups, int fallbacks), string> SummaryFormatter =
            s => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Chain query index: rows={0} chainBranches={1} lookups={2} walkFallbacks={3} "
                + "(one committed-list walk per pass instead of one per query)",
                s.rows, s.chains, s.lookups, s.fallbacks);

        /// <summary>True inside an open scope.</summary>
        internal static bool IsOpen => depth > 0;

        /// <summary>Queries answered from the index in the open (or last closed) scope.</summary>
        internal static int Lookups => lookups;

        /// <summary>Queries in the open (or last closed) scope that walked because the index was stale.</summary>
        internal static int Fallbacks => fallbacks;

        /// <summary>Opens a scope over <paramref name="rows"/> at the store's
        /// <paramref name="stateVersion"/>; the outermost open builds the index.</summary>
        internal static void Begin(IReadOnlyList<Recording> rows, int stateVersion)
        {
            if (depth == 0)
            {
                lookups = 0;
                fallbacks = 0;
                index.Build(rows);
                builtStateVersion = stateVersion;
            }
            depth++;
        }

        /// <summary>Closes a scope; the outermost close logs the counts and releases the list.</summary>
        internal static void End()
        {
            if (!IsOpen)
                return;
            depth--;
            if (IsOpen)
                return;
            if (ParsekLog.IsVerboseEnabled && (Lookups > 0 || Fallbacks > 0))
                ParsekLog.VerboseRateLimitedComposed("RecordingStore", SummaryKey,
                    (index.BuiltCount, index.ChainBranchCount, Lookups, Fallbacks), SummaryFormatter, 30.0);
            index.Release();
        }

        /// <summary>
        /// The open scope's index when it was built from <paramref name="rows"/> and neither the
        /// count nor the store's state version (<paramref name="stateVersion"/>, the caller's
        /// current read) moved since; otherwise null (the caller walks).
        /// </summary>
        internal static CommittedChainIndex ActiveFor(IReadOnlyList<Recording> rows, int stateVersion)
        {
            if (depth == 0)
                return null;
            if (rows != null && ReferenceEquals(rows, index.BuiltFrom) && rows.Count == index.BuiltCount
                && stateVersion == builtStateVersion)
            {
                lookups++;
                return index;
            }
            fallbacks++;
            return null;
        }

        /// <summary>Closes every open scope and zeroes the counts.</summary>
        internal static void ResetForTesting()
        {
            depth = 0;
            lookups = 0;
            fallbacks = 0;
            builtStateVersion = 0;
            index.Clear();
        }
    }
}
