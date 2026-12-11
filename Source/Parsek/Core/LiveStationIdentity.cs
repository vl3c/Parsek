using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The rule that found the live vessel which IS a recorded vessel (todo
    /// LOOPED-DOCK-LIVE-STATION). Ordered by preference: a higher value wins over a lower one when
    /// two live vessels answer.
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
    }

    /// <summary>
    /// A recorded vessel identity (persistentId plus launch guid) and the one rule that finds the
    /// live vessel that IS it, shared by the looped station dock's live lock (step 3, through
    /// <c>FlightGlobalsBodyInfo</c>) and its live approach draw (step 5, through the flight
    /// positioner). persistentId is craft-baked, so the guid decides:
    /// <list type="number">
    /// <item>a live vessel whose guid equals the recorded guid, any pid;</item>
    /// <item>else a live vessel whose guid continues the recorded guid through the link rows,
    /// either direction (<see cref="VesselLaunchIdentity.GuidsPositivelySameIdentity"/>), any
    /// pid: an undock returns a station under a fresh pid and guid, linked by an UndockReturn
    /// row;</item>
    /// <item>else the live vessel with the recorded pid when a guid is unknown on either
    /// side.</item>
    /// </list>
    /// A pid match whose guid conclusively differs with no link is another launch of the same
    /// craft and never matches. Pure over the live set and the link rule. One instance per call
    /// site and identity, kept across frames: the recorded guid is parsed once, the link verdict
    /// of each live guid is formatted and computed once per link-row version, and the rule that
    /// found the vessel is logged once per change.
    /// </summary>
    internal sealed class LiveStationIdentity
    {
        private const int MaxLinkVerdicts = 256;

        private readonly string logTag;
        private readonly string site;
        private readonly bool guidKnown;
        private readonly bool guidParsed;
        private readonly Guid guidValue;
        private readonly Dictionary<Guid, bool> linkVerdicts = new Dictionary<Guid, bool>();
        private int linkVerdictsVersion;

        private bool logged;
        private LiveStationMatch loggedMatch;
        private uint loggedPid;
        private Guid? loggedGuid;
        private bool loggedOtherLaunch;

        internal LiveStationIdentity(uint pid, string recordedGuid, string logTag, string site)
        {
            Pid = pid;
            GuidText = recordedGuid;
            this.logTag = logTag;
            this.site = site;
            string trimmed = recordedGuid?.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                guidParsed = System.Guid.TryParse(trimmed, out guidValue);
                guidKnown = !guidParsed || guidValue != System.Guid.Empty;
            }
            linkVerdictsVersion = VesselLaunchIdentity.LinkRowsVersion;
        }

        /// <summary>
        /// The cached identity for (<paramref name="pid"/>, <paramref name="recordedGuid"/>) in
        /// <paramref name="cache"/>, created on first use (a call site keeps one list across
        /// frames, so the guid parse, the link verdicts and the once-per-change log survive).
        /// The list is bounded: past <paramref name="max"/> entries it starts over.
        /// </summary>
        internal static LiveStationIdentity For(
            List<LiveStationIdentity> cache, uint pid, string recordedGuid, int max,
            string logTag, string site)
        {
            for (int i = 0; i < cache.Count; i++)
                if (cache[i].Is(pid, recordedGuid))
                    return cache[i];
            if (cache.Count >= max)
                cache.Clear();
            var identity = new LiveStationIdentity(pid, recordedGuid, logTag, site);
            cache.Add(identity);
            return identity;
        }

        /// <summary>The recorded persistentId.</summary>
        internal uint Pid { get; }

        /// <summary>The recorded launch guid as stored (null when unknown).</summary>
        internal string GuidText { get; }

        /// <summary>True when this instance is for (<paramref name="pid"/>,
        /// <paramref name="recordedGuid"/>) as stored. Pure.</summary>
        internal bool Is(uint pid, string recordedGuid)
            => Pid == pid && string.Equals(GuidText, recordedGuid, StringComparison.Ordinal);

        /// <summary>
        /// How one live vessel answers the recorded identity (no preference between vessels; see
        /// <see cref="Resolve{TSet}"/>). An empty guid is unknown on either side. Pure apart from
        /// the link rule, whose verdict is cached per live guid.
        /// </summary>
        internal LiveStationMatch Classify(uint livePid, Guid? liveGuid)
        {
            bool liveKnown = liveGuid.HasValue && liveGuid.Value != System.Guid.Empty;
            if (liveKnown && guidKnown)
            {
                if (guidParsed && liveGuid.Value == guidValue)
                    return LiveStationMatch.Guid;
                if (IsLinked(liveGuid.Value))
                    return LiveStationMatch.Link;
                return LiveStationMatch.None;
            }
            if (Pid != 0u && livePid == Pid)
                return LiveStationMatch.Pid;
            return LiveStationMatch.None;
        }

        /// <summary>
        /// Scans <paramref name="set"/> and returns the best rule any live vessel answers
        /// (Guid over Link over Pid; the first vessel wins a tie), its index in
        /// <paramref name="index"/> (-1 on None). <paramref name="pidHeldByOtherLaunch"/> is true
        /// when a vessel carries the recorded pid but answered None (another launch of the same
        /// craft). Logs the outcome once per change. No allocation after the first sight of a
        /// live guid.
        /// </summary>
        internal LiveStationMatch Resolve<TSet>(ref TSet set, out int index, out bool pidHeldByOtherLaunch)
            where TSet : struct, ILiveVesselSet
        {
            index = -1;
            pidHeldByOtherLaunch = false;
            LiveStationMatch best = LiveStationMatch.None;
            uint bestPid = 0u;
            Guid? bestGuid = null;
            int count = set.Count;
            for (int i = 0; i < count; i++)
            {
                if (!set.TryGet(i, out uint pid, out Guid? liveGuid))
                    continue;
                LiveStationMatch m = Classify(pid, liveGuid);
                if (m == LiveStationMatch.None)
                {
                    if (Pid != 0u && pid == Pid)
                        pidHeldByOtherLaunch = true;
                    continue;
                }
                if (m <= best)
                    continue;
                best = m;
                index = i;
                bestPid = pid;
                bestGuid = liveGuid;
                if (best == LiveStationMatch.Guid)
                    break;
            }
            NoteOutcome(best, bestPid, bestGuid, best == LiveStationMatch.None && pidHeldByOtherLaunch);
            return best;
        }

        private bool IsLinked(Guid liveGuid)
        {
            int version = VesselLaunchIdentity.LinkRowsVersion;
            if (version != linkVerdictsVersion || linkVerdicts.Count >= MaxLinkVerdicts)
            {
                linkVerdicts.Clear();
                linkVerdictsVersion = version;
            }
            if (linkVerdicts.TryGetValue(liveGuid, out bool linked))
                return linked;
            // Both directions: a link points from the fresh guid to the identity it continues,
            // and the recorded guid may be either end (a station recorded before an undock and
            // seen after it is live -> recorded; a station recorded as a spawn and seen as its
            // source is recorded -> live). Two guids that only share an ancestor stay apart.
            linked = VesselLaunchIdentity.GuidsPositivelySameIdentity(
                GuidText, liveGuid.ToString("N", CultureInfo.InvariantCulture));
            linkVerdicts[liveGuid] = linked;
            return linked;
        }

        private void NoteOutcome(LiveStationMatch match, uint livePid, Guid? liveGuid, bool otherLaunch)
        {
            if (logged && match == loggedMatch && livePid == loggedPid
                && Nullable.Equals(liveGuid, loggedGuid) && otherLaunch == loggedOtherLaunch)
                return;
            logged = true;
            loggedMatch = match;
            loggedPid = livePid;
            loggedGuid = liveGuid;
            loggedOtherLaunch = otherLaunch;
            var ic = CultureInfo.InvariantCulture;
            string recorded = "recordedPid=" + Pid.ToString(ic) + " recordedGuid="
                + (VesselLaunchIdentity.NormalizeGuid(GuidText) ?? "(unknown)");
            if (match == LiveStationMatch.None)
            {
                ParsekLog.Info(logTag, "Live station identity: rule=None " + recorded
                    + (otherLaunch ? " (the pid is held by another launch of the craft, no link)" : " (no live vessel is it)")
                    + " site=" + (site ?? "?"));
                return;
            }
            ParsekLog.Info(logTag, "Live station identity: rule=" + match.ToString() + " " + recorded
                + " livePid=" + livePid.ToString(ic) + " liveGuid="
                + (liveGuid.HasValue ? liveGuid.Value.ToString("N", ic) : "(unknown)")
                + " site=" + (site ?? "?"));
        }
    }
}
