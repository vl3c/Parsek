using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Per-frame ghost-driving SELECTOR for Supply Routes (design §0.4; plan
    /// Phase 3 task 1). Filters the committed routes down to the ones that should
    /// render a looping ghost RIGHT NOW (<see cref="RouteStatusPolicy.GhostDriving"/>),
    /// and materializes each as its route-owned backing <see cref="Mission"/> via
    /// <see cref="RouteBackingMission.BuildMission"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The returned missions are appended (by the three host push seams:
    /// <c>ParsekFlight</c> / <c>ParsekKSC</c> / <c>ParsekTrackingStation</c>
    /// <c>DriveMissionLoopUnits</c>) to a NEW unioned list alongside
    /// <c>MissionStore.Missions</c>, and that unioned list is passed as the single
    /// argument to the EXISTING <c>MissionLoopUnitBuilder.Build</c> /
    /// <c>BuildSignature</c>. Route missions fold into the existing signature +
    /// owner/member collision logging automatically by being in the passed list —
    /// no union-side LoopUnitSet helper, and no edit to any locked Missions file.
    /// </para>
    /// <para>
    /// Reads ONLY <see cref="RouteStore.CommittedRoutes"/> (the route store
    /// surface), so it sits outside the ERS/ELS grep gate (mirrors
    /// <see cref="RouteTreeGuard"/>). Pure with respect to Unity: the caller passes
    /// <paramref name="currentUT"/> in. <see cref="RouteBackingMission.BuildMission"/>
    /// uses <c>currentUT</c> for its Verbose log only — render phase is owned by the
    /// loop clock, not the Mission anchor (Phase 0 pin).
    /// </para>
    /// </remarks>
    internal static class RouteGhostDriverSelector
    {
        private const string Tag = "RouteGhost";

        /// <summary>
        /// Selects the backing <see cref="Mission"/> objects for every committed
        /// route in a <see cref="RouteStatusPolicy.GhostDriving"/> status and
        /// returns them as a fresh list (never null). Routes in a non-ghost-driving
        /// status (Paused / EndpointLost / MissingSourceRecording / SourceChanged)
        /// and null routes are skipped, and so is a ghost-driving route whose origin or
        /// destination station is off the orbit its backing flight recorded
        /// (<see cref="RouteStationOrbitGate"/>, looped station dock step 7). A route whose ship did
        /// not leave (<see cref="RouteLaunchGate.ShowsNoShip"/>) stays in the result with
        /// <see cref="Mission.WaitsForLaunch"/> set: its unit stays built, the scenes leave it out of
        /// the set they publish. A null-yielding
        /// <see cref="RouteBackingMission.BuildMission"/> (null route) never reaches
        /// the result. Emits a rate-limited per-frame summary (shared key).
        /// </summary>
        /// <param name="routes">Committed routes, normally
        /// <see cref="RouteStore.CommittedRoutes"/>.</param>
        /// <param name="currentUT">Game UT, threaded into
        /// <see cref="RouteBackingMission.BuildMission"/> for its diagnostic log.</param>
        internal static IReadOnlyList<Mission> SelectGhostDrivingBackingMissions(
            IReadOnlyList<Route> routes, double currentUT)
        {
            var result = new List<Mission>();
            if (routes == null)
                return result;

            int ghostDriving = 0;
            int skippedByStatus = 0;
            int skippedNull = 0;
            int skippedByStation = 0;
            int skippedByError = 0;
            int waiting = 0;
            for (int i = 0; i < routes.Count; i++)
            {
                Route r = routes[i];
                if (r == null)
                {
                    skippedNull++;
                    continue;
                }
                if (!RouteStatusPolicy.GhostDriving(r.Status))
                {
                    skippedByStatus++;
                    continue;
                }

                Mission mission;
                try
                {
                    mission = RouteBackingMission.BuildMission(r, currentUT);
                    if (mission != null)
                    {
                        mission.WaitsForLaunch = RouteLaunchGate.ShowsNoShip(r, currentUT);
                        RouteLaunchGate.HoldsBack(r, mission, currentUT);
                    }
                }
                catch (Exception ex)
                {
                    // One unreadable route must not take every other route's ghost with it.
                    skippedByError++;
                    ParsekLog.WarnRateLimited(Tag, "select-failed-" + r.Id,
                        $"SelectGhostDrivingBackingMissions: route {r.Id ?? "<none>"} skipped, its mission " +
                        $"was not built: {ex.GetType().Name}: {ex.Message}", 60.0);
                    continue;
                }
                if (mission == null)
                {
                    skippedNull++;
                    continue;
                }
                // Looped station dock step 7: the route's destination station no longer passes
                // the meeting point the backing flight recorded (or its origin station left the
                // orbit it was on at the recorded undock), so its runs are held and its
                // ghost is not drawn (it would dock with empty space). The route's own loop clock
                // keeps its unit (RouteOrchestrator.ResolveLoopUnit), which keeps the reading
                // current; the ghost comes back when the station matches again.
                if (RouteStationOrbitGate.TryGetHold(r, mission.Id, out _, out int stationStop, out StationLoopReading reading))
                {
                    skippedByStation++;
                    // Per frame per held route in every host: the key is cached per route id and
                    // the text is built only when the limiter emits.
                    ParsekLog.VerboseRateLimitedComposed(Tag, StationHiddenLogKeys.Get(r.Id),
                        new StationHiddenLog { RouteId = r.Id, Stop = stationStop, Reading = reading },
                        StationHiddenFormatter, 5.0);
                    continue;
                }
                if (mission.WaitsForLaunch)
                {
                    waiting++;
                    ParsekLog.VerboseRateLimitedComposed(Tag, WaitingLogKeys.Get(r.Id),
                        new WaitingLog { RouteId = r.Id, UT = currentUT }, WaitingFormatter, 5.0);
                }
                result.Add(mission);
                ghostDriving++;
            }

            var ic = CultureInfo.InvariantCulture;
            // This summary is identical frame-to-frame for a stable route roster (and is
            // all-zeros when no routes exist, the common case). A time-based rate limit
            // still re-emits the same line every interval; change-detection collapses a
            // steady state to a single line and re-emits only when a count actually moves.
            string stateKey = string.Format(ic, "{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                ghostDriving, skippedByStatus, skippedNull, routes.Count, skippedByStation, skippedByError, waiting);
            ParsekLog.VerboseOnChange(Tag, "select-ghost-driving", stateKey,
                $"SelectGhostDrivingBackingMissions: ghostDriving={ghostDriving.ToString(ic)} " +
                $"skippedByStatus={skippedByStatus.ToString(ic)} skippedNull={skippedNull.ToString(ic)} " +
                $"skippedByStation={skippedByStation.ToString(ic)} " +
                (skippedByError > 0 ? $"skippedByError={skippedByError.ToString(ic)} " : "") +
                $"totalRoutes={routes.Count.ToString(ic)} waiting={waiting.ToString(ic)}");
            return result;
        }

        private struct WaitingLog
        {
            public string RouteId;
            public double UT;
        }

        private static readonly LogKeyCache<string> WaitingLogKeys =
            new LogKeyCache<string>(Tag, id => "waits-for-launch-" + id);

        private static readonly Func<WaitingLog, string> WaitingFormatter = FormatWaitingLine;

        private static string FormatWaitingLine(WaitingLog state)
        {
            return "SelectGhostDrivingBackingMissions: route " + state.RouteId
                + " ghost hidden: its ship did not leave, ut="
                + state.UT.ToString("F1", CultureInfo.InvariantCulture);
        }

        private struct StationHiddenLog
        {
            public string RouteId;
            public int Stop;
            public StationLoopReading Reading;
        }

        private static readonly LogKeyCache<string> StationHiddenLogKeys =
            new LogKeyCache<string>(Tag, id => "station-hidden-" + id);

        private static readonly Func<StationHiddenLog, string> StationHiddenFormatter =
            FormatStationHiddenLine;

        private static string FormatStationHiddenLine(StationHiddenLog state)
        {
            return "SelectGhostDrivingBackingMissions: route " + state.RouteId + " ghost hidden: "
                + (state.Stop < 0 ? "origin" : "stop " + state.Stop.ToString(CultureInfo.InvariantCulture))
                + " station=" + state.Reading.StationPid.ToString(CultureInfo.InvariantCulture)
                + " class=" + state.Reading.Class
                + " is off the orbit the route was recorded to";
        }
    }
}
