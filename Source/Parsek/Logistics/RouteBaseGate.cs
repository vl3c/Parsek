using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek.Logistics
{
    /// <summary>What a route kept of its bases on the ground (<see cref="RouteBaseGate"/>); runtime only.</summary>
    internal sealed class RouteBaseReadings
    {
        internal struct End
        {
            public RouteEndpoint Endpoint;
            public RouteBasePlace.Place Place;
            /// <summary>The base was found: held or not, this end has a reading.</summary>
            public bool Read;
            public bool Moved;
            public double Metres;
            public string Name;
        }

        internal int StateVersion;
        internal double UntilUT;
        internal int Frame;
        /// <summary>The origin first, then the stops in order; an end that is no base has no body name.</summary>
        internal End[] Ends;
    }

    /// <summary>
    /// The ground half of a route's station hold (todo ROUTE-BASE-DRIVEN-AWAY-STILL-SERVED): a base or rover on
    /// the ground, a stop or the route's start, that stands more than
    /// <see cref="RouteOrchestrator.SurfaceProximityRadiusMeters"/> from where the recordings leave it
    /// (<see cref="RouteBasePlace"/>) holds the route like a station off its orbit, and the route goes on by
    /// itself when the base is back. Part of <see cref="RouteStationOrbitGate.TryGetHold(Route, string, out string, out int, out StationLoopReading)"/>.
    /// Only a vessel known by its launch or its root part counts as the base: a persistentId alone is baked
    /// into the craft file, so in an old recording it may name a later launch of the same craft.
    /// A base that is gone is not held here: the resolver looks for another one at the place (design 10.1).
    /// </summary>
    internal static class RouteBaseGate
    {
        internal struct LiveBase
        {
            public string Name;
            public string BodyName;
            public double BodyRadius;
            public double Latitude;
            public double Longitude;
            /// <summary>Orbiting, on a suborbital path or escaping: it left the ground.</summary>
            public bool InSpace;
        }

        /// <summary>Frames a reading of the live bases is used for.</summary>
        private const int LiveReadFrames = 10;

        /// <summary>Test seam for the live base of an endpoint; null for one that is not in the world.</summary>
        internal static Func<RouteEndpoint, LiveBase?> LiveBaseForTesting;

        /// <summary>The first base of <paramref name="route"/> that left its place, its start before its
        /// stops (<paramref name="stopIndex"/> -1 for the start).</summary>
        internal static bool TryGetHold(Route route, bool origin, out int stopIndex, out StationLoopReading reading)
        {
            stopIndex = -1;
            reading = default(StationLoopReading);
            RouteBaseReadings.End[] ends = Refresh(route);
            for (int i = origin ? 0 : 1; ends != null && i < (origin ? 1 : ends.Length); i++)
            {
                if (!ends[i].Moved)
                    continue;
                stopIndex = i - 1;
                reading = new StationLoopReading
                {
                    NotMatched = true,
                    Class = StationOrbitClass.LeftItsPlace,
                    Miss100 = StationLoopCancel.RoundMissTo100m(ends[i].Metres),
                    StationPid = ends[i].Endpoint.VesselPersistentId,
                    StationGuid = ends[i].Endpoint.LaunchGuid,
                    StationName = ends[i].Name,
                    HowFarOff = StationLoopCancel.FormatHowFarAway(ends[i].Metres),
                };
                return true;
            }
            return false;
        }

        /// <summary>True when a base of the route, its start or one of its stops, was found now, in its place
        /// or not; the one <paramref name="pid"/> names when given.</summary>
        internal static bool HasReading(Route route, bool origin, uint? pid = null)
        {
            RouteBaseReadings.End[] ends = Refresh(route);
            for (int i = origin ? 0 : 1; ends != null && i < (origin ? 1 : ends.Length); i++)
                if (ends[i].Read && (pid == null || ends[i].Endpoint.VesselPersistentId == pid))
                    return true;
            return false;
        }

        private static bool IsBase(in RouteEndpoint end)
        {
            return end.IsSurface && !string.IsNullOrEmpty(end.BodyName)
                && (!string.IsNullOrEmpty(end.LaunchGuid) || end.RootPartUId != 0u);
        }

        // The window, the ghost selector and the route tick all ask, several times a frame: the places are read
        // again when the recordings or an end changed, the live bases every few frames.
        private static RouteBaseReadings.End[] Refresh(Route route)
        {
            int count = 1 + (route?.Stops?.Count ?? 0);
            bool any = false;
            for (int i = 0; route != null && i < count && !any; i++)
                any = TryGetEnd(route, i, out _);
            if (!any)
                return null;
            RouteBaseReadings kept = route.BaseReadings;
            int version = RecordingStore.StateVersion;
            bool stale = kept == null || kept.StateVersion != version || kept.UntilUT != route.LastUsedUndockUT
                || kept.Ends.Length != count;
            for (int i = 0; !stale && i < count; i++)
                stale = !SameEnd(kept.Ends[i].Endpoint, TryGetEnd(route, i, out RouteEndpoint end) ? end : default(RouteEndpoint));
            int frame = CurrentFrame();
            if (stale)
                route.BaseReadings = kept = ReadPlaces(route, count, version);
            else if (frame - kept.Frame < LiveReadFrames && LiveBaseForTesting == null)
                return kept.Ends;
            kept.Frame = frame;
            for (int i = 0; i < count; i++)
                ReadLive(route, i, ref kept.Ends[i]);
            return kept.Ends;
        }

        private static bool TryGetEnd(Route route, int i, out RouteEndpoint end)
        {
            end = default(RouteEndpoint);
            if (i > 0 ? route.Stops[i - 1] == null : route.IsKscOrigin || route.IsHarvestOrigin)
                return false;
            RouteEndpoint found = i > 0 ? route.Stops[i - 1].Endpoint : route.Origin;
            if (!IsBase(found))
                return false;
            end = found;
            return true;
        }

        private static bool SameEnd(in RouteEndpoint a, in RouteEndpoint b)
        {
            return a.VesselPersistentId == b.VesselPersistentId && a.RootPartUId == b.RootPartUId
                && string.Equals(a.LaunchGuid, b.LaunchGuid, StringComparison.Ordinal)
                && string.Equals(a.BodyName, b.BodyName, StringComparison.Ordinal)
                && a.Latitude == b.Latitude && a.Longitude == b.Longitude;
        }

        private static RouteBaseReadings ReadPlaces(Route route, int count, int version)
        {
            var kept = new RouteBaseReadings
            {
                StateVersion = version, UntilUT = route.LastUsedUndockUT, Ends = new RouteBaseReadings.End[count],
            };
            RecordingTree tree = RecordingStore.CommittedTrees?.Find(
                t => t != null && string.Equals(t.Id, route.BackingMissionTreeId, StringComparison.Ordinal));
            IReadOnlyList<RecordingSupersedeRelation> supersedes = EffectiveState.CurrentSupersedesOrEmpty();
            var flown = new List<Recording>();
            if (tree?.Recordings != null)
                foreach (Recording rec in tree.Recordings.Values)
                    if (EffectiveState.IsVisible(rec, supersedes))
                        flown.Add(rec);
            for (int i = 0; i < count; i++)
            {
                if (!TryGetEnd(route, i, out RouteEndpoint end))
                    continue;
                double metUT = i == 0 ? (route.RecordedOriginUndockUT > 0.0 ? route.RecordedOriginUndockUT : double.NaN)
                    : route.Stops[i - 1].RecordedDockUT > 0.0 ? route.Stops[i - 1].RecordedDockUT : route.RecordedDockUT;
                RouteBasePlace.Place place = RouteBasePlace.Read(flown, tree?.BranchPoints, end, i == 0, metUT,
                    Math.Max(route.LastUsedUndockUT > 0.0 ? route.LastUsedUndockUT : 0.0,
                        i > 0 ? metUT : route.RecordedDockUT));
                kept.Ends[i] = new RouteBaseReadings.End { Endpoint = end, Place = place };
                ParsekLog.Verbose(StationLoopCancel.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Route base place: route={0} {1} pid={2} body={3} lat={4:F6} lon={5:F6} from={6}",
                    route.Id, i == 0 ? "origin" : "stop=" + (i - 1).ToString(CultureInfo.InvariantCulture),
                    end.VesselPersistentId, place.BodyName, place.Latitude, place.Longitude,
                    double.IsNegativeInfinity(place.UT) ? "the endpoint"
                        : "recordings at ut=" + place.UT.ToString("F1", CultureInfo.InvariantCulture)));
            }
            return kept;
        }

        private static void ReadLive(Route route, int i, ref RouteBaseReadings.End end)
        {
            bool was = end.Moved;
            end.Read = end.Moved = false;
            if (string.IsNullOrEmpty(end.Place.BodyName) || !TryReadLive(end.Endpoint, out LiveBase live))
                return;
            end.Read = true;
            end.Name = live.Name;
            bool here = !live.InSpace && string.Equals(live.BodyName, end.Place.BodyName, StringComparison.Ordinal);
            end.Metres = here ? RouteBasePlace.GroundDistance(
                end.Place.Latitude, end.Place.Longitude, live.Latitude, live.Longitude, live.BodyRadius) : double.NaN;
            end.Moved = !(end.Metres <= RouteOrchestrator.SurfaceProximityRadiusMeters);
            if (end.Moved != was)
                ParsekLog.InfoRateLimited(StationLoopCancel.Tag, "route-base|" + route.Id + "|"
                    + i.ToString(CultureInfo.InvariantCulture) + (end.Moved ? "|moved" : "|back"),
                    string.Format(CultureInfo.InvariantCulture,
                        "Route base {0}: route='{1}' {2} base='{3}' body={4} metres={5:F0} limit={6:F0}",
                        end.Moved ? "left its place" : "is back in its place", route.Name,
                        i == 0 ? "origin" : "stop=" + (i - 1).ToString(CultureInfo.InvariantCulture), end.Name,
                        live.BodyName, end.Metres, RouteOrchestrator.SurfaceProximityRadiusMeters),
                    StationLoopCancel.MinMessageSpacingSeconds);
        }

        private static bool TryReadLive(in RouteEndpoint end, out LiveBase live)
        {
            LiveBase? read = null;
            try { read = LiveBaseForTesting != null ? LiveBaseForTesting(end) : ReadLiveCore(end); }
            catch (System.Security.SecurityException) { }
            catch (TypeInitializationException) { }
            catch (MissingMethodException) { }
            live = read ?? default(LiveBase);
            return read.HasValue;
        }

        // Kept out of line so no caller the tests run is compiled against FlightGlobals.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static LiveBase? ReadLiveCore(RouteEndpoint end)
        {
            Vessel v = RouteEndpointResolver.FindByIdentity(end);
            if (v == null || string.IsNullOrEmpty(end.LaunchGuid)
                    && RouteEndpointResolver.ResolveRootPartFlightId(v) != end.RootPartUId)
                v = RouteEndpointResolver.FindCarrying(end.RootPartUId);
            if (v == null || v.mainBody == null)
                return null;
            return new LiveBase
            {
                Name = v.vesselName, BodyName = v.mainBody.bodyName, BodyRadius = v.mainBody.Radius,
                Latitude = v.latitude, Longitude = v.longitude,
                InSpace = v.situation == Vessel.Situations.ORBITING || v.situation == Vessel.Situations.SUB_ORBITAL
                    || v.situation == Vessel.Situations.ESCAPING,
            };
        }

        private static int CurrentFrame()
        {
            try { return ReadFrameCore(); }
            catch (System.Security.SecurityException) { return 0; }
            catch (MissingMethodException) { return 0; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCore() => Time.frameCount;
    }
}
