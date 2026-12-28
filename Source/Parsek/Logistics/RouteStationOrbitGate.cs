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
    /// <para>The origin half (owner ruling 2026-12-12): a route that starts docked at an orbital
    /// station (a Stop start or a mid-tree docked origin) holds the same way while that station is
    /// off the orbit it was on at the recorded undock. Missions reads it in the same build
    /// (<c>StationOriginLock</c>, kept by <c>StationLoopCancel.TryGetRouteBackingOriginReading</c>);
    /// the detail is <c>origin-endpoint-station-off-orbit:&lt;class&gt;</c>, the screen messages
    /// are the stop hold's, and the origin is checked first (<see cref="TryGetHold(Route, string, out string, out int, out StationLoopReading)"/>).</para>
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
        // The ground half, a base that was driven away, is RouteBaseGate; TryGetHold asks both.

        /// <summary>The hold token of an endpoint whose station left its recorded orbit. Hold
        /// presentation keys on it, so it is one constant. The full detail is
        /// <c>stop-&lt;i&gt;-endpoint-station-off-orbit:&lt;class&gt;</c>, with
        /// <c>:speed</c> appended when the speed check alone moved it (see
        /// <see cref="FormatDetail"/>): the cause, never the miss, so a hold episode writes one
        /// RouteHeld row per cause and a changing miss writes none.</summary>
        internal const string HoldReason = "endpoint-station-off-orbit";

        /// <summary>The suffix of a detail whose station was moved by the speed check alone.</summary>
        internal const string SpeedSuffix = "speed";

        /// <summary>The prefix of the ORIGIN station hold's detail
        /// (<c>origin-endpoint-station-off-orbit:&lt;class&gt;[:speed]</c>, see
        /// <see cref="FormatOriginDetail(StationOrbitClass, bool)"/>): the <c>origin-</c> spelling
        /// every origin EndpointLost detail carries, around the same <see cref="HoldReason"/>, so
        /// <see cref="IsStationOffOrbitHold"/> and <see cref="TryParseStationCause"/> read it
        /// unchanged.</summary>
        internal const string OriginPrefix = "origin-";

        /// <summary>
        /// True when the route's backing mission met a station outside its tree that does not
        /// pass the recorded meeting point now, and that station is one of the route's orbital
        /// stops (the reading's pid with a launch guid that does not conclusively differ, links
        /// allowed, or the same identity by guid). <paramref name="stopIndex"/> names the stop.
        /// A surface stop, a route that is not a loop route, a missing reading and a matched
        /// reading are never held. With the destination in place, the station the route flies on to
        /// from there (<see cref="StationLoopCancel.TryGetRouteBackingNextReading"/>) holds it the
        /// same way, and so do every one after that and the one it goes up to first on its way to another planet
        /// (<see cref="StationLoopCancel.TryGetRouteBackingFirstReading"/>).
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
            if (StationLoopCancel.TryGetRouteBackingReading(backingMissionId, out reading) && reading.NotMatched)
            {
                stopIndex = FindHeldStop(route, reading.StationPid, reading.StationGuid);
                if (stopIndex >= 0)
                    return true;
            }
            if (StationLoopCancel.TryGetRouteBackingFirstReading(backingMissionId, out StationLoopReading first) && first.NotMatched)
            {
                reading = first;
                stopIndex = FindHeldStop(route, reading.StationPid, reading.StationGuid);
                if (stopIndex >= 0)
                    return true;
            }
            for (int n = 0; StationLoopCancel.TryGetRouteBackingNextReading(backingMissionId, out StationLoopReading next, n); n++)
            {
                if (!next.NotMatched)
                    continue;
                reading = next;
                stopIndex = FindHeldStop(route, reading.StationPid, reading.StationGuid);
                if (stopIndex >= 0)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The stop a not-matched reading holds: the route's destination stop
        /// (<see cref="RouteBackingMission.ResolveDestinationStation"/>, the station the route is
        /// locked to) when the reading names it, so a station visited at an earlier stop too is
        /// named at the stop the route is timed to; else the first orbital stop that is the station
        /// (<see cref="FindStationStop"/>). -1 when no stop is. Pure apart from the link rows.
        /// </summary>
        internal static int FindHeldStop(Route route, uint stationPid, string stationGuid)
        {
            if (route?.Stops == null || stationPid == 0)
                return -1;
            RouteBackingMission.RouteDestinationStation destination = RouteBackingMission.ResolveDestinationStation(route);
            if (destination.Found && IsStation(route.Stops[destination.StopIndex].Endpoint, stationPid, stationGuid))
                return destination.StopIndex;
            return FindStationStop(route.Stops, stationPid, stationGuid);
        }

        /// <summary>
        /// True when <paramref name="route"/> starts docked at an orbital station
        /// (<see cref="RouteBackingMission.HasOrbitalOriginStation"/>: a Stop start or a mid-tree
        /// docked origin), it is a loop route, and the last reading of that station
        /// (<c>StationOriginLock</c>, kept by <see cref="StationLoopCancel.TryGetRouteBackingOriginReading"/>)
        /// says it is off the orbit it was on at the recorded undock, and the reading's station is
        /// the route's origin (the stop rule: same pid with a guid that does not conclusively
        /// differ, links allowed, or the same identity by guid). A route with a Space Center,
        /// harvest, surface or launch-rooted origin, a missing reading and a matched reading are
        /// never held this way.
        /// </summary>
        internal static bool TryGetOriginBlock(Route route, string backingMissionId, out StationLoopReading reading)
        {
            reading = default(StationLoopReading);
            if (route == null || !route.IsLoopRoute || !RouteBackingMission.HasOrbitalOriginStation(route))
                return false;
            if (!StationLoopCancel.TryGetRouteBackingOriginReading(backingMissionId, out reading)
                || !reading.NotMatched || reading.StationPid == 0)
                return false;
            return IsStation(route.Origin, reading.StationPid, reading.StationGuid);
        }

        /// <summary>
        /// The route's station hold, origin first (owner ruling 2026-12-12: a route whose start
        /// station moved pauses too): the origin station off its recorded orbit
        /// (<see cref="TryGetOriginBlock"/>) or the start base away from its place
        /// (<see cref="RouteBaseGate"/>), else a stop station off its recorded orbit
        /// (<see cref="TryGetBlock(Route, string, out int, out StationLoopReading)"/>) or a stop's
        /// base away from its place.
        /// <paramref name="detail"/> is the EndpointLost detail
        /// (<see cref="FormatOriginDetail(in StationLoopReading)"/> or
        /// <see cref="FormatDetail(int, in StationLoopReading)"/>); <paramref name="stopIndex"/>
        /// is -1 for the origin. False (nulls) when neither holds.
        /// </summary>
        internal static bool TryGetHold(
            Route route, string backingMissionId, out string detail, out int stopIndex, out StationLoopReading reading)
        {
            detail = null;
            stopIndex = -1;
            reading = default(StationLoopReading);
            if (route == null || !route.IsLoopRoute)
                return false;
            if (TryGetOriginBlock(route, backingMissionId, out reading)
                || RouteBaseGate.TryGetHold(route, true, out stopIndex, out reading))
            {
                detail = FormatOriginDetail(reading);
                return true;
            }
            if (TryGetBlock(route, backingMissionId, out stopIndex, out reading)
                || RouteBaseGate.TryGetHold(route, false, out stopIndex, out reading))
            {
                detail = FormatDetail(stopIndex, reading);
                return true;
            }
            return false;
        }

        /// <summary>The hold of a station in space alone, which is what the loop clock is timed to: a
        /// base that left its place on the ground changes no launch.</summary>
        internal static bool TryGetStationHold(Route route, string backingMissionId, out string detail)
        {
            detail = TryGetOriginBlock(route, backingMissionId, out StationLoopReading reading) ? FormatOriginDetail(reading)
                : TryGetBlock(route, backingMissionId, out int stopIndex, out reading) ? FormatDetail(stopIndex, reading)
                : null;
            return detail != null;
        }

        /// <summary>As <see cref="TryGetHold(Route, string, out string, out int, out StationLoopReading)"/>
        /// for the route's own backing mission id.</summary>
        internal static bool TryGetHold(Route route, out string detail, out int stopIndex, out StationLoopReading reading)
        {
            detail = null;
            stopIndex = -1;
            reading = default(StationLoopReading);
            return route != null && route.IsLoopRoute
                && TryGetHold(route, RouteBackingMission.MissionIdFor(route), out detail, out stopIndex, out reading);
        }

        /// <summary>The origin station hold's detail:
        /// <c>origin-endpoint-station-off-orbit:&lt;class&gt;</c>, plus <c>:speed</c> when
        /// <paramref name="movedBySpeed"/> (a Moved by the speed check alone). Pure.</summary>
        internal static string FormatOriginDetail(StationOrbitClass cls, bool movedBySpeed = false)
        {
            return OriginPrefix + HoldReason + ":" + cls.ToString()
                + (movedBySpeed && cls == StationOrbitClass.Moved ? ":" + SpeedSuffix : "");
        }

        /// <summary>The origin hold detail for <paramref name="reading"/>. Pure.</summary>
        internal static string FormatOriginDetail(in StationLoopReading reading)
        {
            return FormatOriginDetail(reading.Class, reading.MovedBySpeed);
        }

        /// <summary>True when a station hold detail names the route's origin station
        /// (<see cref="FormatOriginDetail(StationOrbitClass, bool)"/>). Pure.</summary>
        internal static bool IsOriginStationHold(string detail)
        {
            return detail != null && detail.StartsWith(OriginPrefix + HoldReason, StringComparison.Ordinal);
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

        internal static bool IsStation(RouteEndpoint endpoint, uint stationPid, string stationGuid)
        {
            if (endpoint.VesselPersistentId == stationPid
                && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(endpoint.LaunchGuid, stationGuid))
                return true;
            return VesselLaunchIdentity.GuidsPositivelySameIdentity(endpoint.LaunchGuid, stationGuid);
        }

        /// <summary>The hold detail for stop <paramref name="stopIndex"/>: the evaluator's
        /// <c>stop-N-</c> shape around <see cref="HoldReason"/> and the class, plus
        /// <c>:speed</c> when <paramref name="movedBySpeed"/> (a Moved by the speed check
        /// alone). Pure.</summary>
        internal static string FormatDetail(int stopIndex, StationOrbitClass cls, bool movedBySpeed = false)
        {
            return "stop-" + stopIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "-" + HoldReason + ":" + cls.ToString()
                + (movedBySpeed && cls == StationOrbitClass.Moved ? ":" + SpeedSuffix : "");
        }

        /// <summary>The hold detail for the reading <paramref name="reading"/> at stop
        /// <paramref name="stopIndex"/>. Pure.</summary>
        internal static string FormatDetail(int stopIndex, in StationLoopReading reading)
        {
            return FormatDetail(stopIndex, reading.Class, reading.MovedBySpeed);
        }

        /// <summary>
        /// The cause a station hold detail carries (<see cref="FormatDetail(int, StationOrbitClass, bool)"/>):
        /// the class after <see cref="HoldReason"/> and whether <c>:speed</c> follows. False for a
        /// detail that is not a station hold or whose class does not parse (an older or newer
        /// build's word), which presentation reads as the generic off-orbit clause. Pure.
        /// </summary>
        internal static bool TryParseStationCause(string detail, out StationOrbitClass cls, out bool movedBySpeed)
        {
            cls = StationOrbitClass.Moved;
            movedBySpeed = false;
            if (detail == null)
                return false;
            int at = detail.IndexOf(HoldReason + ":", StringComparison.Ordinal);
            if (at < 0)
                return false;
            string rest = detail.Substring(at + HoldReason.Length + 1);
            int colon = rest.IndexOf(':');
            string word = colon >= 0 ? rest.Substring(0, colon) : rest;
            switch (word)
            {
                case "Gone": cls = StationOrbitClass.Gone; break;
                case "NotAnOrbit": cls = StationOrbitClass.NotAnOrbit; break;
                case "OtherBody": cls = StationOrbitClass.OtherBody; break;
                case "Moved": cls = StationOrbitClass.Moved; break;
                case "LeftItsPlace": cls = StationOrbitClass.LeftItsPlace; break;
                default: return false;
            }
            movedBySpeed = cls == StationOrbitClass.Moved && colon >= 0
                && string.Equals(rest.Substring(colon + 1), SpeedSuffix, StringComparison.Ordinal);
            return true;
        }

        /// <summary>
        /// The route tick's station hold observation (looped station dock, owner request
        /// 2026-12-12: say why a route stopped delivering): reads <see cref="TryGetHold(Route, string, out string, out int, out StationLoopReading)"/>
        /// (origin station first, then a stop station) for a running loop route right after its unit resolved (the build that refreshes the
        /// reading) and hands the verdict to <c>StationLoopCancel.ObserveRouteHold</c>, which
        /// posts one screen message at the transition into and out of the hold, never on the
        /// first reading after a load. A route whose station is neither its origin nor one of its
        /// stops is never held, so never announced.
        /// </summary>
        /// <remarks><paramref name="backingMissionId"/> is <c>RouteBackingMission.MissionIdFor(route)</c>,
        /// which the route tick keeps per route so a tick allocates no id string.</remarks>
        internal static void ObserveHold(Route route, string backingMissionId)
        {
            if (route == null || string.IsNullOrEmpty(route.Id))
                return;
            bool held = TryGetHold(route, backingMissionId, out _, out int stopIndex, out StationLoopReading reading);
            if (!held && ShouldForgetHoldSilently(route, backingMissionId))
            {
                StationLoopCancel.ForgetRouteHold(route.Id);
                return;
            }
            StationLoopCancel.ObserveRouteHold(route.Id, route.Name, held, reading, held && stopIndex < 0);
        }

        /// <summary>
        /// True when a route that is not held now must forget its hold memory without a resumed
        /// message: the reading that held it is gone, so the station coming back is not what ended
        /// the hold. A route held for its origin station checks the origin reading, read only while
        /// the route still starts at an orbital station
        /// (<see cref="RouteBackingMission.HasOrbitalOriginStation"/>; a route re-trimmed to
        /// another start keeps no origin); a route held for a stop checks the stop reading (its
        /// backing flight no longer meets a station). A route not held either way forgets when
        /// neither reading exists. A route held for a base on the ground
        /// (<see cref="RouteBaseGate"/>) checks that base alone. A route whose reading of the held kind is still there and now
        /// matches is released with the resumed message.
        /// </summary>
        internal static bool ShouldForgetHoldSilently(Route route, string backingMissionId)
        {
            bool heldNow = StationLoopCancel.TryGetRouteHoldKind(
                route.Id, out bool heldForOrigin, out StationOrbitClass heldFor, out uint heldPid);
            if (heldNow && heldFor == StationOrbitClass.LeftItsPlace)
                return !RouteBaseGate.HasReading(route, heldForOrigin, heldPid);
            bool haveOrigin = RouteBackingMission.HasOrbitalOriginStation(route)
                && StationLoopCancel.TryGetRouteBackingOriginReading(backingMissionId, out _);
            bool haveStop = StationLoopCancel.TryGetRouteBackingReading(backingMissionId, out _)
                || StationLoopCancel.TryGetRouteBackingFirstReading(backingMissionId, out _)
                || StationLoopCancel.TryGetRouteBackingNextReading(backingMissionId, out _);
            if (heldNow)
                return heldForOrigin ? !haveOrigin : !haveStop;
            return !haveOrigin && !haveStop
                && !RouteBaseGate.HasReading(route, true) && !RouteBaseGate.HasReading(route, false);
        }

        /// <summary>True when an EndpointLost detail carries <see cref="HoldReason"/>. Pure.</summary>
        internal static bool IsStationOffOrbitHold(string detail)
        {
            return detail != null && detail.IndexOf(HoldReason, StringComparison.Ordinal) >= 0;
        }
    }
}
