using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight from one orbiting station to another: timed by both (StationLadder).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// A flight between two orbiting stations: a loop's (<see cref="TimeLoopByBothStations"/>), or
        /// the station ladder of a supply route (lock plan 4.1 and 4.6): on a copy of the focused
        /// extraction, marks the destination and appends the start station
        /// (<see cref="StationLadder.TryApplyLadderRoles"/>), then builds the
        /// ladder schedule from the route's chain base (<see cref="Mission.RouteLadderBase"/>),
        /// the commitment the last build of this session published or else the route's
        /// announced launch (<see cref="Mission.RouteLadderNext"/>), and the mission id as its
        /// tag. The unit then runs that schedule: its first launch is the phase anchor and the cadence
        /// is the spacing (at least the span). A refusal (one rate-limited Verbose line names why)
        /// leaves the flight to the destination lock alone. A route whose cursors need a base that
        /// cannot be derived yet (<see cref="Mission.RouteLadderBaseDeferred"/>) is not put on the
        /// ladder this build. A flight with no destination station, or whose start station was not
        /// read (<see cref="LaunchPlanRequest.OriginRead"/>), is refused with no line.
        /// </summary>
        internal static string TimeByBothStations(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (!request.HasDestinationStation)
                return request.TripRefusal ?? LaunchRefusals.NoDestinationStation;
            if (!request.OriginRead)
                return LaunchRefusals.StartsAtNoStation;
            // Round the Sun every window needs a new path (TimeByTour), not a wait until both stand as they did. Two that go
            // round side by side are one place to a tour, which declines them.
            if (!request.Settings.FollowsEarlierRules && (IsRoundTheSun(request.StationLock, request.Bodies) || IsRoundTheSun(request.OriginLock, request.Bodies))
                && TimeByTour(request, new LaunchPlan { CadenceSeconds = request.CadenceSeconds }) == null)
                return LaunchRefusals.StationRoundTheSun;
            if (request.Settings.CountsFromItsAnchor)
                return TimeLoopByBothStations(request, launch);
            Mission mission = request.Mission;
            MissionTrip trip = request.Trip;
            RecordingTree tree = request.Tree;
            ConstraintExtraction extraction = request.Extraction;
            StationLockResult originLock = request.OriginLock, stationLock = request.StationLock;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex = request.MemberWindowByIndex;
            IReadOnlyList<Recording> committed = request.Committed;
            IReadOnlyList<int> memberIndices = request.MemberIndices;
            double spanStartUT = request.SpanStartUT, spanEndUT = request.SpanEndUT, span = request.Span;
            IBodyInfo bodyInfo = request.Bodies;
            double cadence = request.CadenceSeconds;
            bool mayCircle = request.Settings.MayCircle && StationLadder.CirclingEnabled;
            var ic = CultureInfo.InvariantCulture;
            string refusal, reason;
            if (mission.RouteLadderBaseDeferred)
            {
                refusal = LaunchRefusals.BaseDeferred;
                reason = "base deferred (no usable UT for the route's cursors yet)";
            }
            else
            {
                refusal = LaunchRefusals.StationsNotTimed;
                ConstraintExtraction ladderExtraction = extraction;
                ladderExtraction.Constraints = extraction.Constraints != null
                    ? new List<PhaseConstraint>(extraction.Constraints)
                    : null;
                // Its landing place is brought back by a wait of its own. A run that goes up to a station again from there is timed by
                // the ground as before: nothing waits for that station.
                LandingAfterLaps landing = ReadLandingFromAStation(request);
                if (landing != null && (request.Trip == null || request.Trip.Stops.Exists(s => !s.OnGround && s.DockUT > landing.Wait.HoldUT)))
                {
                    landing = null;
                    if (!SuppressLogging)
                        ParsekLog.VerboseRateLimited("Mission", "landing-between-stations|" + mission.Id,
                            $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} that landing is not waited for: " +
                            "a dock in orbit follows it", 60.0);
                }
                if (landing != null)
                    ladderExtraction = WithoutTheGround(ladderExtraction, extraction.LaunchBodyName);
                if (StationLadder.TryApplyLadderRoles(ref ladderExtraction, originLock, out reason))
                {
                    // A round trip: the start station is strict at the return dock too (R-3).
                    StationLockResult returnLock = StationOriginLock.ReadReturn(
                        trip, tree, MissionMemberWindows.ComputeTimingMemberWindows(memberWindowByIndex, committed),
                        committed, bodyInfo as IStationGeometrySource);
                    StationLockFocus next = StationLockFocus.None;
                    StationLockResult nextLock = default;
                    bool fliesOn = MayFlyOnTo(mission, landing)
                        && ReadNextStation(mission, trip, tree, memberWindowByIndex, committed, bodyInfo, out next, out nextLock);
                    // A run back to the start station, or on to one more, also waits after its first
                    // dock: docked, and on the leg that follows.
                    bool waitsAfterDock = mission.RouteGoesBack || fliesOn;
                    // The ship is another vessel after its undock there.
                    LapsBesideOtherShips besideLater = waitsAfterDock
                        ? ShipsBeside(request, FindMemberIndex(committed, memberIndices, (fliesOn ? nextLock : returnLock).Candidate.Carrier))
                        : null;
                    StationLadderStay stay = LadderStayOf(mission, waitsAfterDock, stationLock, spanStartUT, spanEndUT, besideLater);
                    string noCoastBack = "not asked";
                    StationLadderCoast coastBack = waitsAfterDock && stationLock.HaveMeeting
                        ? ReadCoastBack(committed, memberIndices, tree, fliesOn ? nextLock : returnLock, stationLock.Meeting,
                            spanStartUT, spanEndUT, bodyInfo, out noCoastBack, besideLater)
                        : null;
                    FurtherStations further = fliesOn
                        ? ReadFurtherLegs(request, next, nextLock, fromGround: false, HasLaps(stay) || coastBack != null) : FurtherStations.None;
                    string furtherWords = further.Words;
                    if (!further.MayWait)
                    {
                        fliesOn = false;
                        further = FurtherStations.None;
                        waitsAfterDock = mission.RouteGoesBack;
                        stay = LadderStayOf(mission, false, stationLock, spanStartUT, spanEndUT, null);
                        coastBack = null;
                    }
                    // A run on is brought back to the start station by its own waits.
                    bool returnStrict = !fliesOn && StationLadder.TryAppendReturnConstraint(ref ladderExtraction, returnLock);
                    if (fliesOn)
                        StationLadder.AppendNextConstraint(ref ladderExtraction, nextLock, next);
                    // The coast rung 2 changes the laps of: the ship's last whole-lap coast before
                    // the destination dock. Read on the docking ship's own line (the unit's owner can
                    // be the start station's piece the undock left behind) and with the
                    // destination-only extraction (the start station's undock would close the guard
                    // at once).
                    int carrierIndex = FindMemberIndex(
                        committed, memberIndices, stationLock.HaveDock ? stationLock.Dock.Carrier : null);
                    LapsBesideOtherShips beside = ShipsBeside(request, carrierIndex);
                    LaunchPlanRequest asked = request;
                    double minSpacing = cadence;
                    IReadOnlyList<StationCommittedLaunch> pins = StationLaunchCommitment.For(mission.Id, minSpacing);
                    string pinSource = pins != null ? "session" : "none";
                    if (pins == null && mission.RouteLadderNextSet)
                    {
                        pins = new[] { mission.RouteLadderNext };
                        pinSource = "route";
                    }
                    StationLadderCoast coast = ChooseLadderCoast(
                        StationLadder.DirectHopLapsEnabled,
                        StationLadderCoast.From(
                            BuildPhasingKnobInput(
                                committed, memberIndices, carrierIndex,
                                extraction, spanStartUT, spanEndUT, bodyInfo, mission.Name,
                                orbits => LapsEveryShipLetsChange(asked, carrierIndex, orbits, StationLadder.MaxExtraLaps, lapsAreSaved: true)),
                            originLock.Candidate.UT),
                        committed, memberIndices, carrierIndex, tree, extraction,
                        ladderExtraction.Constraints, originLock.Candidate.UT, spanStartUT, spanEndUT,
                        bodyInfo, mission.Id,
                        StationLadder.RunningCoastLapSeconds(mission.RouteLadderBase, pins), beside);
                    CirclingRefusal noCircling = CirclingRefusal.None;
                    CirclingDeparture circling = mayCircle
                        ? ReadCirclingDeparture(committed, memberIndices, carrierIndex, tree, extraction,
                            ladderExtraction.Constraints, originLock.Candidate.UT, stationLock, spanStartUT, spanEndUT, bodyInfo, out noCircling, beside)
                        : null;
                    CirclingRefusal noCirclingBack = CirclingRefusal.None;
                    CirclingDeparture circlingBack = mayCircle && waitsAfterDock && stationLock.HaveMeeting
                        ? ReadCirclingBack(committed, memberIndices, tree, fliesOn ? nextLock : returnLock, stationLock.Meeting,
                            spanStartUT, spanEndUT, bodyInfo, out noCirclingBack, besideLater)
                        : null;
                    string notTurned = null;
                    TurnedAfterDock afterDock = waitsAfterDock && landing == null
                        ? ReadTurnedAfterDock(request, (fliesOn || returnStrict ? 1 : 0) + further.Legs.Count, out notTurned) : null;
                    if (MissionPeriodicity.TryBuildRelaunchSchedule(
                            ladderExtraction.Constraints, ladderExtraction.Support, ladderExtraction.UT0,
                            request.ReferenceUT, bodyInfo, out MissionRelaunchSchedule sched, minSpacing,
                            ladderExtraction.LaunchBodyName, request.RotationMode, null, pins, false,
                            mission.RouteLadderBase, mission.Id, coast, mission.RouteLadderBuildUT,
                            stay, coastBack, ladderCircling: circling, ladderCirclingBack: circlingBack,
                            ladderFurther: further.Legs, ladderAfterDock: afterDock, ladderUndocks: ReadUndocks(request, landingWaits: landing != null),
                            ladderLanding: landing)
                        && sched.IsStationLadder)
                    {
                        // Without a clock a launch let go may have been re-derived in the past: the
                        // next build must not take that one for a launch that flew.
                        if (request.Settings.AnnouncesLaunches && !double.IsNaN(mission.RouteLadderBuildUT))
                            StationLaunchCommitment.Publish(mission.Id, minSpacing, sched.ResolvedStationLaunches);
                        launch.PhaseLocked = true;
                        launch.RelaunchSchedule = sched;
                        launch.LaterDockLock = fliesOn ? nextLock : returnStrict ? returnLock : default;
                        launch.FurtherDockLocks = further.Readings;
                        // No launch that meets the next station found yet: the unit parks like a
                        // station-locked one with none.
                        launch.PhaseAnchorUT = sched.IsPendingNoLaunch ? sched.NoLaunchScannedUntilUT : sched.FirstLaunchUT;
                        launch.CadenceSeconds = double.IsNaN(sched.MinIntervalSeconds)
                            ? Math.Max(span, cadence)
                            : Math.Max(span, sched.MinIntervalSeconds);
                        launch.OverlapCadenceSeconds = launch.CadenceSeconds;
                        if (!SuppressLogging)
                            ParsekLog.InfoRateLimited("Mission", "station-ladder-applied|" + mission.Id + "|" + mission.RouteLadderBase,
                                $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} station ladder: " +
                                $"base=[{mission.RouteLadderBase}] pins={pinSource} " +
                                $"firstCycle={sched.LadderFirstCycle.ToString(ic)} " +
                                $"firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                                $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s " +
                                $"cadence={launch.CadenceSeconds.ToString("F2", ic)}s " +
                                $"kept={sched.CommittedLaunchesKept.ToString(ic)} " +
                                $"coast=[{(coast != null ? coast.ToString() : "none")}] " +
                                (mayCircle ? $"circling=[{circling?.ToString() ?? "none: " + noCircling}] " : "") +
                                $"return={(returnStrict ? "strict" : returnLock.State == StationLockState.NotEvaluated ? "none" : returnLock.State + " (" + returnLock.Reason + ")")}" +
                                (fliesOn ? $" next={nextLock.State} ({nextLock.Reason})" : "") +
                                (waitsAfterDock
                                    ? $" stay=[{(stay.IsSet ? stay.ToString() : "none")}] " +
                                      $"coastBack=[{(coastBack != null ? coastBack.ToString() : "none: " + noCoastBack)}]" +
                                      (mayCircle ? $" circlingBack=[{circlingBack?.ToString() ?? "none: " + noCirclingBack}]" : "")
                                    : "") + furtherWords +
                                (waitsAfterDock ? $" afterDock=[{afterDock?.ToString() ?? "none: " + notTurned}]" : ""),
                                60.0);
                        return null;
                    }
                    refusal = LaunchRefusals.NoSchedule;
                    reason = "the ladder schedule did not build";
                }
            }
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "station-ladder-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} no station ladder: {reason}",
                    10.0);
            return refusal;
        }

        private static bool IsRoundTheSun(in StationLockResult station, IBodyInfo bodies)
            => station.HaveMeeting && !GoesRoundABody(station.Meeting.BodyName, bodies);

        /// <summary>
        /// The coast rung 2 changes the laps of. The recorded whole-lap coast
        /// (<paramref name="wholeLap"/>, step 4) as it is while <paramref name="directHopLaps"/>
        /// is off or when its laps change the arrival; otherwise the direct hop's coast under one
        /// lap (<see cref="StationLadderCoast.FromDirect"/>), read on the docking ship's own line
        /// up to the meeting with the destination, or the whole-lap coast again when there is
        /// none, with one line naming why. "Its laps change the arrival" is read from the live
        /// stations at every build, so a coast near that limit could come and go: while a launch
        /// with changed laps is under way or announced (<paramref name="runningLapSeconds"/>,
        /// <see cref="StationLadder.RunningCoastLapSeconds"/>) its coast is kept, whatever the
        /// reading says. <paramref name="beside"/>: the other ships the launch draws, null for none.
        /// Pure apart from that line.
        /// </summary>
        internal static StationLadderCoast ChooseLadderCoast(
            bool directHopLaps, StationLadderCoast wholeLap,
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, int carrierIndex,
            RecordingTree tree, ConstraintExtraction extraction, IReadOnlyList<PhaseConstraint> ladderConstraints,
            double undockUT, double spanStartUT, double spanEndUT, IBodyInfo bodyInfo, string missionId,
            double runningLapSeconds = 0.0, LapsBesideOtherShips beside = null)
        {
            if (!directHopLaps
                || (wholeLap != null && StationLadder.IsSameCoastLap(wholeLap.PeriodSeconds, runningLapSeconds)))
                return wholeLap;
            // A build with no ladder set gives an all-zero station, which the finder refuses.
            PhaseConstraint origin = default(PhaseConstraint), destination = default(PhaseConstraint);
            for (int i = (ladderConstraints?.Count ?? 0) - 1; i >= 0; i--)
            {
                if (ladderConstraints[i].Role == StationRole.Origin)
                    origin = ladderConstraints[i];
                else if (ladderConstraints[i].Role == StationRole.Destination)
                    destination = ladderConstraints[i];
            }
            double tolerance = MissionPeriodicity.ToleranceSecondsFor(destination, null);
            bool wholeLapHelps = wholeLap != null && StationLadder.LapsMoveTheArrival(
                wholeLap.PeriodSeconds, destination.PeriodSeconds, tolerance);
            if (wholeLapHelps && !(runningLapSeconds > 0.0))
                return wholeLap;

            List<OrbitSegment> segments = GatherSelfLineSegments(
                committed, memberIndices, carrierIndex, out _, out HashSet<string> shipRecordingIds);
            // The launch grid counts from UT0 and the clock from the span start (rule 5 of
            // BuildPhasingKnobInput): apart, no lap count can be scored.
            bool originsAgree = Math.Abs(extraction.UT0 - spanStartUT) <= 1.0;
            string body = string.IsNullOrEmpty(origin.BodyName) || origin.BodyName == destination.BodyName
                ? destination.BodyName : null;
            var query = new DirectCoastQuery
            {
                Segments = segments,
                UndockUT = originsAgree ? Math.Max(undockUT, spanStartUT) : double.NaN,
                MeetingUT = ComputeCoastGuardUT(segments, extraction, spanEndUT, out _),
                DockEventUTs = CollectDockEventUTs(tree, shipRecordingIds),
                StationBody = body,
                Limits = bodyInfo is IBodyOrbitLimitsSource source
                    && source.TryGetOrbitLimits(body, out BodyOrbitLimits limits) ? limits : (BodyOrbitLimits?)null,
                OriginPeriodSeconds = origin.PeriodSeconds,
                OriginToleranceSeconds = MissionPeriodicity.ToleranceSecondsFor(origin, null),
                DestinationPeriodSeconds = destination.PeriodSeconds,
                DestinationToleranceSeconds = tolerance,
                SpanSeconds = spanEndUT - spanStartUT,
                RunningLapSeconds = runningLapSeconds > 0.0 ? runningLapSeconds : 0.0,
                Beside = beside,
            };
            StationLadderCoast direct = StationLadderCoast.FromDirect(query, out DirectCoastRefusal refusal, out string detail);
            if (wholeLapHelps && (direct == null || !StationLadder.IsSameCoastLap(direct.PeriodSeconds, runningLapSeconds)))
                return wholeLap;
            // A save written before the route kept a launch's coast lap has its lap count alone.
            if (direct == null && wholeLap == null && double.IsNaN(runningLapSeconds))
            {
                query.RunningLapSeconds = double.NaN;
                direct = StationLadderCoast.FromDirect(query, out refusal, out detail);
            }
            if (direct == null && !SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "station-ladder-direct|" + missionId + "|" + refusal,
                    $"MissionLoopUnit: mission={missionId} direct coast refused: {refusal}" +
                    (detail.Length > 0 ? $" ({detail})" : ""), 60.0);
            return direct ?? wholeLap;
        }

        // The instants the ship docks or undocks: the tree's Dock and Undock branch points that
        // name one of its recordings.
        private static List<double> CollectDockEventUTs(RecordingTree tree, HashSet<string> shipRecordingIds)
        {
            var uts = new List<double>();
            for (int i = 0; i < (tree?.BranchPoints?.Count ?? 0); i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || (bp.Type != BranchPointType.Dock && bp.Type != BranchPointType.Undock))
                    continue;
                if (shipRecordingIds.Overlaps(bp.ParentRecordingIds) || shipRecordingIds.Overlaps(bp.ChildRecordingIds))
                    uts.Add(bp.UT);
            }
            return uts;
        }

        // The committed index of `rec` when it is a unit member, else -1.
        private static int FindMemberIndex(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, Recording rec)
        {
            if (rec == null || committed == null || memberIndices == null)
                return -1;
            for (int m = 0; m < memberIndices.Count; m++)
            {
                int idx = memberIndices[m];
                if (idx >= 0 && idx < committed.Count && ReferenceEquals(committed[idx], rec))
                    return idx;
            }
            return -1;
        }
    }
}
