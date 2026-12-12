using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// The Logistics read side of the looped station dock (todo LOOPED-DOCK-LIVE-STATION, step 7):
    /// a loop route whose backing mission docks with one station outside its tree runs only while
    /// the live station still passes the recorded meeting point. The rule and the meeting point
    /// live in Missions (<c>StationMeetingPoint</c>, <c>StationOrbitMatch.Classify</c>, read by
    /// <c>StationPhaseLock</c> in every build of the backing mission's loop unit); this class only
    /// reads the last reading <c>StationLoopCancel</c> kept for the backing mission and matches its
    /// station to one of the route's orbital stops. No orbit math here.
    ///
    /// <para>Consumers: <see cref="RouteDispatchEvaluator.CheckEligibility"/> maps a non-match to
    /// the existing EndpointLost failure (the loop path holds the run: no dispatch, no debit, no
    /// delivery, one RouteHeld row per hold episode and reason, no status change), the ghost
    /// selector (<see cref="RouteGhostDriverSelector"/>) draws no ghost for the route, and the
    /// Logistics window's status text names the reason. The route resumes by itself at the first
    /// dock crossing after the station matches again (owner ruling Q2). Nothing is stored: no save
    /// key, no route field.</para>
    ///
    /// <para>The reading is the backing mission's last build. Every build rebuilds when the
    /// station's class or rounded miss changes (the loop-unit signature folds them), and the route
    /// tick resolves the unit before it checks a crossing. A load clears the readings while an
    /// in-session load keeps the route's cached unit, so the route's loop clock keys its cache on
    /// <c>StationLoopCancel.ReadingsEpoch</c> and rebuilds once after every load
    /// (<c>station-readings-reset</c>): the tick's resolve reads the station again before the
    /// crossing check, and a held route stays held across the load. A route whose build meets no
    /// station has no reading and is not held.</para>
    /// </summary>
    internal static class RouteStationOrbitGate
    {
        /// <summary>The hold token of an endpoint whose station left its recorded orbit. Hold
        /// presentation keys on it, so it is one constant. The full detail is
        /// <c>stop-&lt;i&gt;-endpoint-station-off-orbit:&lt;class&gt;</c> (see
        /// <see cref="FormatDetail"/>): the class, never the miss, so a hold episode writes one
        /// RouteHeld row per class and a changing miss writes none.</summary>
        internal const string HoldReason = "endpoint-station-off-orbit";

        /// <summary>
        /// True when the route's backing mission met a station outside its tree that does not
        /// pass the recorded meeting point now, and that station is one of the route's orbital
        /// stops (the reading's pid with a launch guid that does not conclusively differ, links
        /// allowed, or the same identity by guid). <paramref name="stopIndex"/> names the stop.
        /// A surface stop, a route that is not a loop route, a missing reading and a matched
        /// reading are never held.
        /// </summary>
        internal static bool TryGetBlock(Route route, out int stopIndex, out StationLoopReading reading)
        {
            stopIndex = -1;
            reading = default(StationLoopReading);
            if (route == null || !route.IsLoopRoute)
                return false;
            return TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out stopIndex, out reading);
        }

        /// <summary>As <see cref="TryGetBlock(Route, out int, out StationLoopReading)"/>, with
        /// the backing mission id the caller already holds.</summary>
        internal static bool TryGetBlock(
            Route route, string backingMissionId, out int stopIndex, out StationLoopReading reading)
        {
            stopIndex = -1;
            reading = default(StationLoopReading);
            if (route == null || !route.IsLoopRoute || route.Stops == null || route.Stops.Count == 0)
                return false;
            if (!StationLoopCancel.TryGetRouteBackingReading(backingMissionId, out reading)
                || !reading.NotMatched)
                return false;
            stopIndex = FindStationStop(route.Stops, reading.StationPid, reading.StationGuid);
            return stopIndex >= 0;
        }

        /// <summary>The index of the first orbital stop whose endpoint is the station, or -1.
        /// Pure apart from the link rows <see cref="VesselLaunchIdentity"/> reads.</summary>
        internal static int FindStationStop(IList<RouteStop> stops, uint stationPid, string stationGuid)
        {
            if (stops == null || stationPid == 0)
                return -1;
            for (int i = 0; i < stops.Count; i++)
            {
                RouteStop stop = stops[i];
                if (stop == null || stop.Endpoint.IsSurface || stop.Endpoint.VesselPersistentId == 0)
                    continue;
                if (IsStation(stop.Endpoint, stationPid, stationGuid))
                    return i;
            }
            return -1;
        }

        private static bool IsStation(RouteEndpoint endpoint, uint stationPid, string stationGuid)
        {
            if (endpoint.VesselPersistentId == stationPid
                && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(endpoint.LaunchGuid, stationGuid))
                return true;
            return VesselLaunchIdentity.GuidsPositivelySameIdentity(endpoint.LaunchGuid, stationGuid);
        }

        /// <summary>The hold detail for stop <paramref name="stopIndex"/>: the evaluator's
        /// <c>stop-N-</c> shape around <see cref="HoldReason"/> and the class. Pure.</summary>
        internal static string FormatDetail(int stopIndex, StationOrbitClass cls)
        {
            return "stop-" + stopIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "-" + HoldReason + ":" + cls.ToString();
        }

        /// <summary>True when an EndpointLost detail carries <see cref="HoldReason"/>. Pure.</summary>
        internal static bool IsStationOffOrbitHold(string detail)
        {
            return detail != null && detail.IndexOf(HoldReason, StringComparison.Ordinal) >= 0;
        }
    }
}
