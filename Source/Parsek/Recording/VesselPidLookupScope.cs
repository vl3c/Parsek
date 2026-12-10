using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// PURE: the first live item per persistent id of a list, built once and reused while the
    /// list is unchanged, so a pass that asks for many pids walks the list once instead of once
    /// per pid (todo MAP-ICON-FRAME-COST: the map presence drive asked
    /// <see cref="FlightRecorder.FindVesselByPid"/> once per ghost per frame, a scan of every
    /// vessel, so the drive was O(ghosts x vessels)).
    ///
    /// <para><b>Same answer as the scan.</b> <see cref="Find"/> returns what
    /// <see cref="Scan"/> returns: the first item, in list order, that is live and carries the
    /// pid. The index holds, per pid, the first live item at build time. It is rebuilt whenever
    /// the list is not the one it was built from, or its count or its last item changed. Stock
    /// changes <c>FlightGlobals.Vessels</c> only by <c>List.Add</c> (a new vessel goes at the
    /// end: the last item changes), <c>List.Remove</c> (the count drops) and <c>Clear</c>
    /// (decompiled KSP 1.12.5 <c>FlightGlobals.AddVessel</c> / <c>RemoveVessel</c>), and Parsek
    /// never edits the list, so a vessel created after the build, ghost or real, makes the next
    /// lookup rebuild and is found. A hit is re-checked (still live, still that pid) and a
    /// failed check falls back to the scan, so a vessel destroyed or re-pidded after the build
    /// is never returned. The one case the fingerprint cannot see is a vessel already in the
    /// list taking a new pid with the list unchanged: stock assigns a vessel's pid before
    /// <c>AddVessel</c> (<c>Vessel.Initialize</c>, <c>ProtoVessel.Load</c>) and Parsek writes
    /// none, so an owner opens a scope only around a pass that docks or merges nothing.</para>
    /// </summary>
    internal sealed class FirstByPidIndex<T> where T : class
    {
        private readonly Dictionary<uint, T> firstByPid = new Dictionary<uint, T>();
        private List<T> builtFrom;
        private int builtCount = -1;
        private T builtLast;

        /// <summary>Times the index was (re)built since the last <see cref="Reset"/>.</summary>
        internal int Builds { get; private set; }

        /// <summary>Lookups answered since the last <see cref="Reset"/>.</summary>
        internal int Lookups { get; private set; }

        /// <summary>Hits that failed the re-check and fell back to the scan.</summary>
        internal int Fallbacks { get; private set; }

        /// <summary>Drops the index and the counters (and every item reference).</summary>
        internal void Reset()
        {
            firstByPid.Clear();
            builtFrom = null;
            builtCount = -1;
            builtLast = null;
            Builds = 0;
            Lookups = 0;
            Fallbacks = 0;
        }

        /// <summary>
        /// The first live item of <paramref name="list"/> carrying <paramref name="pid"/>, or
        /// null: the same answer as <see cref="Scan"/>.
        /// </summary>
        internal T Find(List<T> list, uint pid, Func<T, uint> pidOf, Func<T, bool> isLive)
        {
            if (list == null)
                return null;
            Lookups++;
            int count = list.Count;
            T last = count > 0 ? list[count - 1] : null;
            if (!ReferenceEquals(list, builtFrom) || count != builtCount || !ReferenceEquals(last, builtLast))
                Build(list, pidOf, isLive, count, last);
            if (!firstByPid.TryGetValue(pid, out T hit))
                return null;
            if (isLive(hit) && pidOf(hit) == pid)
                return hit;
            Fallbacks++;
            return Scan(list, pid, pidOf, isLive);
        }

        /// <summary>The first live item of <paramref name="list"/> carrying
        /// <paramref name="pid"/>, or null, by walking the list.</summary>
        internal static T Scan(List<T> list, uint pid, Func<T, uint> pidOf, Func<T, bool> isLive)
        {
            if (list == null)
                return null;
            for (int i = 0; i < list.Count; i++)
            {
                T item = list[i];
                if (isLive(item) && pidOf(item) == pid)
                    return item;
            }
            return null;
        }

        private void Build(List<T> list, Func<T, uint> pidOf, Func<T, bool> isLive, int count, T last)
        {
            firstByPid.Clear();
            for (int i = 0; i < count; i++)
            {
                T item = list[i];
                if (!isLive(item))
                    continue;
                uint pid = pidOf(item);
                if (!firstByPid.ContainsKey(pid))
                    firstByPid.Add(pid, item);
            }
            builtFrom = list;
            builtCount = count;
            builtLast = last;
            Builds++;
        }
    }

    /// <summary>
    /// A pass-long scope in which <see cref="FlightRecorder.FindVesselByPid"/> answers from a
    /// <see cref="FirstByPidIndex{T}"/> over <c>FlightGlobals.Vessels</c> instead of a scan per
    /// call. Opened by the flight map presence drive (<c>MapViewScene.DriveMapPresence</c>),
    /// which asks for every ghost's real vessel each frame; outside a scope every lookup scans,
    /// as before. Scopes nest; the outermost <see cref="End"/> drops the index, so no vessel
    /// reference outlives the pass. The answer is the scan's (see
    /// <see cref="FirstByPidIndex{T}"/>).
    /// </summary>
    internal static class VesselPidLookupScope
    {
        private static int depth;
        private static readonly FirstByPidIndex<Vessel> index = new FirstByPidIndex<Vessel>();

        private static readonly Func<Vessel, uint> PidOf = v => v.persistentId;

        // Unity's null test: a destroyed vessel still in the list reads as null, as in the scan.
        private static readonly Func<Vessel, bool> IsLive = v => v != null;

        private static readonly string SummaryKey = ParsekLog.ComposeKey("MapPresence", "vessel-pid-scope");

        private static readonly Func<(int lookups, int builds, int fallbacks), string> SummaryFormatter =
            s => string.Format(CultureInfo.InvariantCulture,
                "Vessel pid lookup scope: lookups={0} indexBuilds={1} recheckFallbacks={2} "
                + "(one vessel list walk per build instead of one per lookup)",
                s.lookups, s.builds, s.fallbacks);

        /// <summary>True inside an open scope.</summary>
        internal static bool IsOpen => depth > 0;

        /// <summary>Opens a scope (nested scopes share the outermost one's index).</summary>
        internal static void Begin()
        {
            if (depth == 0)
                index.Reset();
            depth++;
        }

        /// <summary>Closes a scope; the outermost close logs the scope's counts (Verbose,
        /// rate-limited) and drops the index.</summary>
        internal static void End()
        {
            if (depth <= 0)
                return;
            depth--;
            if (depth > 0)
                return;
            if (ParsekLog.IsVerboseEnabled && index.Lookups > 0)
                ParsekLog.VerboseRateLimitedComposed("MapPresence", SummaryKey,
                    (index.Lookups, index.Builds, index.Fallbacks), SummaryFormatter, 30.0);
            index.Reset();
        }

        /// <summary>The first live vessel of <paramref name="vessels"/> carrying
        /// <paramref name="pid"/>, from the scope's index.</summary>
        internal static Vessel Find(List<Vessel> vessels, uint pid)
        {
            return index.Find(vessels, pid, PidOf, IsLive);
        }
    }
}
