using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The rule that found the live vessel which IS a recorded vessel (todo
    /// LOOPED-DOCK-LIVE-STATION), the best one last but for <see cref="Part"/>, which is asked only when
    /// no other answers. The numbers are saved (<see cref="StationReadings"/>), so none changes.
    /// </summary>
    internal enum LiveStationMatch
    {
        /// <summary>No live vessel is the recorded identity.</summary>
        None = 0,
        /// <summary>The recorded pid, with a guid unknown on one side (the standing
        /// unknown-guid fallback of <see cref="VesselLaunchIdentity"/>).</summary>
        Pid = 1,
        /// <summary>A live guid that continues the recorded guid through the identity link
        /// rows (a Parsek spawn, a resumed spawn or an undock re-keyed the vessel), any pid.</summary>
        Link = 2,
        /// <summary>The recorded launch guid itself, any pid.</summary>
        Guid = 3,
        /// <summary>The station is docked to a ship that kept its own id: the live vessel carries
        /// the part that was the station's root when it docked. A part's flightID is launch-unique,
        /// as a guid is.</summary>
        Part = 4,
    }

    /// <summary>
    /// The live vessels a <see cref="LiveStationIdentity"/> is resolved against. A struct
    /// implementation keeps the scan free of boxing and allocation.
    /// </summary>
    internal interface ILiveVesselSet
    {
        int Count { get; }

        /// <summary>The live vessel at <paramref name="index"/>: its persistentId and launch
        /// guid (<c>Vessel.id</c>, null when unknown). False for a slot that is never a
        /// candidate (no vessel, a ghost map ProtoVessel, the camera drone).</summary>
        bool TryGet(int index, out uint pid, out Guid? launchGuid);

        /// <summary>True when the vessel at <paramref name="index"/> has the part with flightID
        /// <paramref name="partFlightId"/>, loaded or not. Asked only of a candidate.</summary>
        bool Carries(int index, uint partFlightId);
    }

    /// <summary>
    /// A recorded vessel identity (persistentId plus launch guid) and the one rule that finds the
    /// live vessel that IS it, shared by the looped station dock's live lock (step 3, through
    /// <c>FlightGlobalsBodyInfo</c>) and its live approach draw (step 5, through the flight
    /// positioner). persistentId is craft-baked, so the guid decides:
    /// <list type="number">
    /// <item>a live vessel whose guid equals the recorded guid, any pid;</item>
    /// <item>else a live vessel whose guid continues the recorded guid through the link rows,
    /// either direction (the link half of
    /// <see cref="VesselLaunchIdentity.GuidsPositivelySameIdentity"/>), any pid: an undock
    /// returns a station under a fresh pid and guid, linked by an UndockReturn row;</item>
    /// <item>else the live vessel with the recorded pid when a guid is unknown on either
    /// side;</item>
    /// <item>else the live vessel that carries the station's root part, when a dock put the station
    /// into a ship that kept its own id (stock keeps one id of the two, and the station's is gone
    /// until it undocks). The part is known by its flightID from the row the dock left
    /// (<see cref="VesselLaunchIdentity.RootPartsOfDocked"/>); a part's persistentId is baked into
    /// the craft file as a vessel's is, and is never asked.</item>
    /// </list>
    /// A pid match whose guid conclusively differs with no link is another launch of the same
    /// craft and never matches. An unknown guid is null, blank or the all-zero guid on either
    /// side (<see cref="VesselLaunchIdentity.KnownGuidOrNull"/>). Pure over the live set and the
    /// link rows. One instance per call site and identity, kept across frames
    /// (<see cref="LiveStationIdentityCache"/>): the recorded guid is parsed once, the guids
    /// joined to it through the link rows are read once per link-row version (and never while
    /// there are no link rows), so the scan of the live vessels compares Guid values and
    /// allocates nothing; the rule that found the vessel is logged once per change.
    /// </summary>
    internal sealed class LiveStationIdentity
    {
        private readonly string logTag;
        private readonly string site;
        private readonly bool guidKnown;
        private readonly bool guidParsed;
        private readonly Guid guidValue;
        // The first outcome of an identity a cache re-created after evicting it is Verbose: a
        // fresh object is not a fresh outcome.
        private readonly bool quietFirstLog;

        // The live guids that continue the recorded guid, or that it continues, through the link
        // rows; rebuilt when the link rows change, built only when a scan needs it.
        private readonly HashSet<Guid> linkedGuids = new HashSet<Guid>();
        private bool linkedGuidsBuilt;
        private int linkedGuidsVersion;

        // The root parts the station docked with, by the rows of the docks it was absorbed in, kept like
        // the linked guids; and the vessel that carried one last, which is asked first.
        private List<uint> dockedRoots;
        private bool dockedRootsBuilt;
        private int dockedRootsVersion;
        private int dockedRootsLinkVersion;
        private int lastCarrier;

        private bool logged;
        private LiveStationMatch loggedMatch;
        private uint loggedPid;
        private Guid? loggedGuid;
        private bool loggedOtherLaunch;

        internal LiveStationIdentity(uint pid, string recordedGuid, string logTag, string site)
            : this(pid, recordedGuid, logTag, site, false)
        {
        }

        internal LiveStationIdentity(uint pid, string recordedGuid, string logTag, string site, bool quietFirstLog)
        {
            Pid = pid;
            GuidText = recordedGuid;
            this.logTag = logTag;
            this.site = site;
            this.quietFirstLog = quietFirstLog;
            string known = VesselLaunchIdentity.KnownGuidOrNull(recordedGuid);
            if (known != null)
            {
                guidKnown = true;
                guidParsed = System.Guid.TryParse(known, out guidValue);
            }
        }

        /// <summary>The recorded persistentId.</summary>
        internal uint Pid { get; }

        /// <summary>The recorded launch guid as stored (null when unknown).</summary>
        internal string GuidText { get; }

        /// <summary>The flightID of the station's root part on the ship it is docked to, by the last
        /// <see cref="Resolve"/>; 0 when the found vessel is the station itself, or none was found.</summary>
        internal uint DockedRootPartUId { get; private set; }

        /// <summary>How many times the joined guid set was (re)built from the link rows, for tests.</summary>
        internal int LinkedGuidBuildsForTesting { get; private set; }

        /// <summary>
        /// Scans <paramref name="set"/> and returns the best rule any live vessel answers
        /// (Guid over Link over Pid over Part; the first vessel wins a tie), its index in
        /// <paramref name="index"/> (-1 on None). The first pass looks for the recorded guid and
        /// pid; the link rows are consulted, in a second pass, only when no vessel carries the
        /// recorded guid and some live guid is joined to it. <paramref name="pidHeldByOtherLaunch"/>
        /// is true when nothing matched and a vessel carries the recorded pid under a known guid
        /// that is not the station's (another launch of the same craft). Logs the outcome once
        /// per change. Allocates nothing outside a rebuild of the joined guids.
        /// </summary>
        internal LiveStationMatch Resolve<TSet>(ref TSet set, out int index, out bool pidHeldByOtherLaunch)
            where TSet : struct, ILiveVesselSet
        {
            index = -1;
            pidHeldByOtherLaunch = false;
            LiveStationMatch best = LiveStationMatch.None;
            uint bestPid = 0u;
            Guid? bestGuid = null;
            bool sawKnownOtherGuid = false;
            bool pidOnOtherGuid = false;
            int count = set.Count;
            for (int i = 0; i < count; i++)
            {
                if (!set.TryGet(i, out uint pid, out Guid? liveGuid))
                    continue;
                bool liveKnown = liveGuid.HasValue && liveGuid.Value != System.Guid.Empty;
                if (liveKnown && guidKnown)
                {
                    if (guidParsed && liveGuid.Value == guidValue)
                    {
                        best = LiveStationMatch.Guid;
                        index = i;
                        bestPid = pid;
                        bestGuid = liveGuid;
                        break;
                    }
                    sawKnownOtherGuid = true;
                    if (Pid != 0u && pid == Pid)
                        pidOnOtherGuid = true;
                    continue;
                }
                if (best == LiveStationMatch.None && Pid != 0u && pid == Pid)
                {
                    best = LiveStationMatch.Pid;
                    index = i;
                    bestPid = pid;
                    bestGuid = liveGuid;
                }
            }
            if (best != LiveStationMatch.Guid && sawKnownOtherGuid)
            {
                HashSet<Guid> linked = LinkedGuids();
                if (linked.Count != 0)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (!set.TryGet(i, out uint pid, out Guid? liveGuid))
                            continue;
                        if (!liveGuid.HasValue || !linked.Contains(liveGuid.Value))
                            continue;
                        best = LiveStationMatch.Link;
                        index = i;
                        bestPid = pid;
                        bestGuid = liveGuid;
                        break;
                    }
                }
            }
            DockedRootPartUId = 0u;
            if (best == LiveStationMatch.None && TryFindCarrier(ref set, count, out index, out bestPid, out bestGuid))
                best = LiveStationMatch.Part;
            pidHeldByOtherLaunch = best == LiveStationMatch.None && pidOnOtherGuid;
            NoteOutcome(best, bestPid, bestGuid, pidHeldByOtherLaunch);
            return best;
        }

        private bool TryFindCarrier<TSet>(ref TSet set, int count, out int index, out uint pid, out Guid? guid)
            where TSet : struct, ILiveVesselSet
        {
            index = -1;
            pid = 0u;
            guid = null;
            List<uint> roots = DockedRoots();
            if (roots == null)
                return false;
            for (int n = -1; n < count; n++)
            {
                int i = n < 0 ? lastCarrier : n;
                if (i >= count || !set.TryGet(i, out uint livePid, out Guid? liveGuid))
                    continue;
                for (int r = 0; r < roots.Count; r++)
                {
                    if (!set.Carries(i, roots[r]))
                        continue;
                    DockedRootPartUId = roots[r];
                    index = lastCarrier = i;
                    pid = livePid;
                    guid = liveGuid;
                    return true;
                }
            }
            return false;
        }

        private List<uint> DockedRoots()
        {
            int version = VesselLaunchIdentity.DockRowsVersion, links = VesselLaunchIdentity.LinkRowsVersion;
            if (dockedRootsBuilt && version == dockedRootsVersion && links == dockedRootsLinkVersion)
                return dockedRoots;
            dockedRootsBuilt = true;
            dockedRootsVersion = version;
            dockedRootsLinkVersion = links;
            dockedRoots = guidKnown ? VesselLaunchIdentity.RootPartsOfDocked(GuidText) : null;
            return dockedRoots;
        }

        // Both directions: a link points from the fresh guid to the identity it continues, and
        // the recorded guid may be either end (a station recorded before an undock and seen after
        // it is live -> recorded; a station recorded as a spawn and seen as its source is
        // recorded -> live). Two guids that only share an ancestor stay apart.
        private HashSet<Guid> LinkedGuids()
        {
            int version = VesselLaunchIdentity.LinkRowsVersion;
            if (linkedGuidsBuilt && version == linkedGuidsVersion)
                return linkedGuids;
            linkedGuidsBuilt = true;
            linkedGuidsVersion = version;
            linkedGuids.Clear();
            if (!guidKnown || VesselLaunchIdentity.LinkRowCount == 0)
                return linkedGuids;
            LinkedGuidBuildsForTesting++;
            List<string> joined = VesselLaunchIdentity.GuidsJoinedThroughLinks(GuidText);
            if (joined == null)
                return linkedGuids;
            for (int i = 0; i < joined.Count; i++)
            {
                if (joined[i] == null || !System.Guid.TryParse(joined[i], out Guid g) || g == System.Guid.Empty)
                    continue;
                if (guidParsed && g == guidValue)
                    continue;
                linkedGuids.Add(g);
            }
            return linkedGuids;
        }

        private void NoteOutcome(LiveStationMatch match, uint livePid, Guid? liveGuid, bool otherLaunch)
        {
            if (logged && match == loggedMatch && livePid == loggedPid
                && Nullable.Equals(liveGuid, loggedGuid) && otherLaunch == loggedOtherLaunch)
                return;
            bool verbose = !logged && quietFirstLog;
            logged = true;
            loggedMatch = match;
            loggedPid = livePid;
            loggedGuid = liveGuid;
            loggedOtherLaunch = otherLaunch;
            if (verbose && !ParsekLog.IsVerboseEnabled)
                return;
            var ic = CultureInfo.InvariantCulture;
            string recorded = "recordedPid=" + Pid.ToString(ic) + " recordedGuid="
                + (VesselLaunchIdentity.NormalizeGuid(GuidText) ?? "(unknown)");
            string line;
            if (match == LiveStationMatch.None)
                line = "Live station identity: rule=None " + recorded
                    + (otherLaunch ? " (the pid is held by another launch of the craft, no link)" : " (no live vessel is it)")
                    + " site=" + (site ?? "?");
            else
                line = "Live station identity: rule=" + match.ToString() + " " + recorded
                    + " livePid=" + livePid.ToString(ic) + " liveGuid="
                    + (liveGuid.HasValue ? liveGuid.Value.ToString("N", ic) : "(unknown)")
                    + (match == LiveStationMatch.Part ? " dockedRootPart=" + DockedRootPartUId.ToString(ic) : "")
                    + " site=" + (site ?? "?");
            if (verbose)
                ParsekLog.Verbose(logTag, line + " (identity re-created after a cache eviction)");
            else
                ParsekLog.Info(logTag, line);
        }
    }

    /// <summary>
    /// The <see cref="LiveStationIdentity"/> instances one call site resolves, keyed by the
    /// recorded (pid, guid as stored), kept across frames so each identity keeps its parsed guid,
    /// its joined guid set and its once-per-change log. A lookup is one dictionary probe and
    /// allocates nothing. The capacity is far above any real count of station anchors (the
    /// per-frame loop signature probes every anchor of every looping mission and route); past
    /// it the least recently used half is evicted, and an identity re-created after an
    /// eviction logs its first outcome at Verbose.
    /// </summary>
    internal sealed class LiveStationIdentityCache
    {
        internal const int DefaultCapacity = 1024;

        private struct Key : IEquatable<Key>
        {
            internal uint Pid;
            internal string Guid;

            public bool Equals(Key other)
                => Pid == other.Pid && string.Equals(Guid, other.Guid, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is Key other && Equals(other);

            public override int GetHashCode()
                => unchecked((int)Pid * 397) ^ (Guid == null ? 0 : StringComparer.Ordinal.GetHashCode(Guid));
        }

        private sealed class Entry
        {
            internal LiveStationIdentity Identity;
            internal long LastTouch;
        }

        private readonly Dictionary<Key, Entry> entries = new Dictionary<Key, Entry>();
        private readonly string logTag;
        private readonly string site;
        private readonly int capacity;
        private long touch;

        internal LiveStationIdentityCache(string logTag, string site, int capacity = DefaultCapacity)
        {
            this.logTag = logTag;
            this.site = site;
            this.capacity = capacity < 2 ? 2 : capacity;
        }

        /// <summary>Identities evicted since the cache was made.</summary>
        internal int Evictions { get; private set; }

        /// <summary>
        /// The identity for (<paramref name="pid"/>, <paramref name="recordedGuid"/>), created on
        /// first use.
        /// </summary>
        internal LiveStationIdentity For(uint pid, string recordedGuid)
        {
            touch++;
            var key = new Key { Pid = pid, Guid = recordedGuid };
            if (entries.TryGetValue(key, out Entry entry))
            {
                entry.LastTouch = touch;
                return entry.Identity;
            }
            if (entries.Count >= capacity)
                EvictLeastRecentlyUsedHalf();
            var identity = new LiveStationIdentity(pid, recordedGuid, logTag, site, Evictions > 0);
            entries[key] = new Entry { Identity = identity, LastTouch = touch };
            return identity;
        }

        private void EvictLeastRecentlyUsedHalf()
        {
            int before = entries.Count;
            var touches = new long[before];
            int n = 0;
            foreach (Entry e in entries.Values)
                touches[n++] = e.LastTouch;
            Array.Sort(touches);
            long threshold = touches[before / 2];
            var stale = new List<Key>(before / 2 + 1);
            foreach (KeyValuePair<Key, Entry> kv in entries)
                if (kv.Value.LastTouch < threshold)
                    stale.Add(kv.Key);
            for (int i = 0; i < stale.Count; i++)
                entries.Remove(stale[i]);
            Evictions += stale.Count;
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Verbose(logTag, "Live station identity cache: evicted " + stale.Count.ToString(ic)
                + " of " + before.ToString(ic) + " least recently used identities (capacity "
                + capacity.ToString(ic) + ") site=" + (site ?? "?"));
        }
    }
}
