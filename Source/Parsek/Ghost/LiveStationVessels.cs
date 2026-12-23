using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The live half of <see cref="LiveStationIdentity"/> (todo LOOPED-DOCK-LIVE-STATION): the
    /// real vessels of <c>FlightGlobals.Vessels</c>, never a ghost map ProtoVessel or the camera
    /// drone (<see cref="GhostMapPresence.IsGhostOrDroneVessel"/>), as the identity's live set.
    /// The one lookup the looped station dock's live lock (<c>FlightGlobalsBodyInfo</c>) and its
    /// live approach draw (the flight positioner) share.
    /// </summary>
    internal static class LiveStationVessels
    {
        private struct FlightGlobalsVesselSet : ILiveVesselSet
        {
            internal List<Vessel> Vessels;

            public int Count => Vessels.Count;

            public bool TryGet(int index, out uint pid, out Guid? launchGuid)
            {
                pid = 0u;
                launchGuid = null;
                Vessel v = Vessels[index];
                if (v == null)
                    return false;
                pid = v.persistentId;
                if (GhostMapPresence.IsGhostOrDroneVessel(pid))
                    return false;
                launchGuid = v.id;
                return true;
            }
        }

        // The vessels of the loaded game itself (HighLogic.CurrentGame), which outlive a scene.
        // No ghost filter: a ghost map vessel carries a pid and guid of its own, never a station's.
        private struct GameVesselSet : ILiveVesselSet
        {
            internal List<ProtoVessel> Vessels;

            public int Count => Vessels.Count;

            public bool TryGet(int index, out uint pid, out Guid? launchGuid)
            {
                pid = 0u;
                launchGuid = null;
                ProtoVessel v = Vessels[index];
                if (v == null)
                    return false;
                pid = v.persistentId;
                launchGuid = v.vesselID;
                return true;
            }
        }

        /// <summary>True when the scene has a real vessel; false between two scenes, when KSP has
        /// destroyed one scene's vessels and not yet loaded the next one's.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SceneHasVessels()
        {
            List<Vessel> vessels = FlightRecorder.TryGetFlightGlobalsVessels();
            if (vessels == null)
                return false;
            var set = new FlightGlobalsVesselSet { Vessels = vessels };
            return HasAnyVessel(ref set);
        }

        /// <summary>True when the loaded game's own vessel list carries <paramref name="station"/>,
        /// by the same rule the live lookup uses.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool GameHasStation(LiveStationIdentity station)
        {
            List<ProtoVessel> vessels = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (station == null || vessels == null)
                return false;
            var set = new GameVesselSet { Vessels = vessels };
            return station.Resolve(ref set, out _, out _) != LiveStationMatch.None;
        }

        /// <summary>True when <paramref name="set"/> has a real vessel (no ghost, no drone).</summary>
        internal static bool HasAnyVessel<TSet>(ref TSet set)
            where TSet : struct, ILiveVesselSet
        {
            int count = set.Count;
            for (int i = 0; i < count; i++)
                if (set.TryGet(i, out _, out _))
                    return true;
            return false;
        }

        /// <summary>
        /// The live vessel that IS <paramref name="station"/> (guid, then link, then pid; see
        /// <see cref="LiveStationIdentity"/>), or null. <paramref name="match"/> names the rule;
        /// <paramref name="pidHeldByOtherLaunch"/> is true when the recorded pid is on another
        /// launch of the craft and nothing matched. One scan of the vessel list, no allocation
        /// after the first sight of a live guid.
        /// </summary>
        // NoInlining: FlightGlobals.Vessels runs FlightGlobals' failing initializer at the JIT of
        // the calling method on mono.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Vessel Find(
            LiveStationIdentity station, out LiveStationMatch match, out bool pidHeldByOtherLaunch)
        {
            match = LiveStationMatch.None;
            pidHeldByOtherLaunch = false;
            if (station == null)
                return null;
            List<Vessel> vessels = FlightRecorder.TryGetFlightGlobalsVessels();
            if (vessels == null)
                return null;
            var set = new FlightGlobalsVesselSet { Vessels = vessels };
            match = station.Resolve(ref set, out int index, out pidHeldByOtherLaunch);
            if (match == LiveStationMatch.None || index < 0 || index >= vessels.Count)
                return null;
            return vessels[index];
        }
    }

    /// <summary>
    /// The station approach's live query for the scenes with no flight engine and for the flight
    /// map (<see cref="GhostPlaybackLogic.SceneStationApproachLiveQuery"/>): the live station the
    /// flight positioner draws against, resolved through the same rule
    /// (<see cref="LoopStationAnchor.DecideIdentity"/> over <see cref="LiveStationVessels.Find"/>),
    /// read once per station per frame UT however many map, Tracking Station and Space Center
    /// surfaces ask. Reads live vessels only; changes nothing.
    /// </summary>
    internal sealed class SceneStationLiveQuery : IStationApproachLiveQuery, ILoopStationLiveLookup
    {
        internal static readonly SceneStationLiveQuery Shared = new SceneStationLiveQuery();

        private struct Reading
        {
            internal double UT;
            internal bool Live;
        }

        private readonly LiveStationIdentityCache identities =
            new LiveStationIdentityCache(LoopStationAnchor.Tag, "scene-hide");
        // Keyed by the identity the cache de-duplicates per (pid, guid): a reference key, so a
        // per-frame lookup neither boxes nor reflects (KeyValuePair has no IEquatable).
        private readonly Dictionary<LiveStationIdentity, Reading> readings =
            new Dictionary<LiveStationIdentity, Reading>();

        public bool IsStationLive(LoopStationApproachPlan plan, double frameUT)
        {
            if (plan == null)
                return false;
            LiveStationIdentity key = identities.For(plan.StationPid, plan.StationGuid);
            if (key == null)
                return false;
            if (readings.TryGetValue(key, out Reading r) && r.UT == frameUT)
                return r.Live;
            if (readings.Count >= 64)
                readings.Clear();
            bool live = LoopStationAnchor.DecideIdentity(key, this)
                == LoopStationAnchorDecision.LiveAnchored;
            readings[key] = new Reading { UT = frameUT, Live = live };
            return live;
        }

        LiveStationMatch ILoopStationLiveLookup.ResolveLiveStation(
            LiveStationIdentity station, out bool pidHeldByOtherLaunch)
        {
            LiveStationVessels.Find(station, out LiveStationMatch match, out pidHeldByOtherLaunch);
            return match;
        }

        /// <summary>Forgets the per-UT readings (tests).</summary>
        internal void ResetForTesting() => readings.Clear();
    }
}
