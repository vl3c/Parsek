using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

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

            public bool Carries(int index, uint partFlightId) => LiveStationVessels.Carries(Vessels[index], partFlightId);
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

            public bool Carries(int index, uint partFlightId)
                => IndexOfPart(Vessels[index]?.protoPartSnapshots, partFlightId) >= 0;
        }

        /// <summary>True when <paramref name="v"/> has the part with flightID
        /// <paramref name="partFlightId"/>: its live parts, or the saved ones of a vessel on rails.</summary>
        internal static bool Carries(Vessel v, uint partFlightId)
        {
            if (v == null || partFlightId == 0u)
                return false;
            if (v.parts != null && v.parts.Count != 0)
                return PartOf(v, partFlightId) != null;
            return IndexOfPart(v.protoVessel?.protoPartSnapshots, partFlightId) >= 0;
        }

        internal static Part PartOf(Vessel v, uint partFlightId)
        {
            for (int p = 0; v.parts != null && p < v.parts.Count; p++)
                if (v.parts[p] != null && v.parts[p].flightID == partFlightId)
                    return v.parts[p];
            return null;
        }

        internal static int IndexOfPart(List<ProtoPartSnapshot> parts, uint partFlightId)
        {
            for (int p = 0; partFlightId != 0u && parts != null && p < parts.Count; p++)
                if (parts[p] != null && parts[p].flightID == partFlightId)
                    return p;
            return -1;
        }

        /// <summary>
        /// Where the part with flightID <paramref name="partFlightId"/> sits on <paramref name="v"/>,
        /// against the vessel's own root (<c>vesselTransform</c>), and how it is turned. A station
        /// docked into a bigger ship is flown to by this part, which was its root. False when the
        /// vessel has no such part. A saved part's place is stock's own <c>orgPos</c> / <c>orgRot</c>,
        /// measured from the root of the whole ship.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryReadPartPose(Vessel v, uint partFlightId, out Vector3 offset, out Quaternion turn)
        {
            offset = Vector3.zero;
            turn = Quaternion.identity;
            if (v == null || partFlightId == 0u)
                return false;
            Part live = PartOf(v, partFlightId);
            Transform own = v.vesselTransform;
            if (live != null && own != null)
            {
                turn = TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(own.rotation), live.transform.rotation);
                offset = TrajectoryMath.PureRotateVector(TrajectoryMath.PureInverse(own.rotation), live.transform.position - own.position);
                return true;
            }
            List<ProtoPartSnapshot> saved = v.protoVessel?.protoPartSnapshots;
            int index = IndexOfPart(saved, partFlightId);
            if (index < 0)
                return false;
            offset = saved[index].position;
            turn = saved[index].rotation;
            return true;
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

        /// <summary>A pose on a ship's root, read from the part at <paramref name="offset"/> and
        /// <paramref name="turn"/> on it instead.</summary>
        internal static void OnPart(Vector3 offset, Quaternion turn, ref Vector3 position, ref Quaternion rotation)
        {
            Quaternion back = TrajectoryMath.PureInverse(turn);
            position = TrajectoryMath.PureRotateVector(back, position - offset);
            rotation = TrajectoryMath.PureMultiply(back, rotation);
        }

        /// <summary>The pose of a part that sits at <paramref name="offset"/> with
        /// <paramref name="turn"/> on a ship whose root stands at <paramref name="position"/> with
        /// <paramref name="rotation"/>, written over those two.</summary>
        internal static void MoveToPart(Vector3 offset, Quaternion turn, ref Vector3d position, ref Quaternion rotation)
        {
            position += (Vector3d)TrajectoryMath.PureRotateVector(rotation, offset);
            rotation = TrajectoryMath.PureMultiply(rotation, turn);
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
        /// The live vessel that IS <paramref name="station"/> (guid, then link, then pid, then the
        /// bigger ship it is docked to; see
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

        /// <summary>The same, with how the station is turned on the ship it is docked to (none when the
        /// vessel is the station itself): a bigger ship's attitude is not the station's.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Vessel Find(
            LiveStationIdentity station, out LiveStationMatch match, out bool pidHeldByOtherLaunch, out Quaternion turn)
        {
            Vessel v = Find(station, out match, out pidHeldByOtherLaunch);
            if (match != LiveStationMatch.Part || !TryReadPartPose(v, station.DockedRootPartUId, out _, out turn))
                turn = Quaternion.identity;
            return v;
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
