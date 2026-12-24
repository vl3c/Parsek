using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight from one orbiting station to another: timed by both (StationLadder).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The station ladder of a supply route between two orbiting stations (lock plan 4.1 and
        /// 4.6): on a copy of the focused extraction, marks the destination and appends the
        /// start station (<see cref="StationLadder.TryApplyLadderRoles"/>), then builds the
        /// ladder schedule from the route's chain base (<see cref="Mission.RouteLadderBase"/>),
        /// the commitment the last build of this session published or else the route's
        /// announced launch (<see cref="Mission.RouteLadderNext"/>), and the mission id as its
        /// tag. On success the unit runs that schedule: its first launch is the phase anchor and
        /// the cadence is the spacing (at least the span). False, with one rate-limited Verbose
        /// line naming why, leaves every output untouched (the destination lock alone, today's
        /// shape). A route whose cursors need a base that cannot be derived yet
        /// (<see cref="Mission.RouteLadderBaseDeferred"/>) is not put on the ladder this build.
        /// Only a route-focused unit (<paramref name="destinationLocked"/>) whose start station
        /// was read (<paramref name="originRead"/>) is tried; any other unit returns false at
        /// once, with no line. <paramref name="laterDockLock"/> is the reading of the dock the run
        /// flies on to from its destination, when the ladder times one.
        /// </summary>
        private static bool TryApplyStationLadder(
            bool destinationLocked, bool originRead, Mission mission, MissionTrip trip, RecordingTree tree,
            ConstraintExtraction extraction,
            in StationLockResult originLock, in StationLockResult stationLock,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex,
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices,
            double spanStartUT, double spanEndUT, double referenceUT, IBodyInfo bodyInfo,
            double cadence, double span, TransitedBodyRotationMode transitedBodyRotationMode,
            ref MissionRelaunchSchedule relaunchSchedule, ref double phaseAnchorUT,
            ref double effectiveCadence, ref double effectiveOverlapCadence, out StationLockResult laterDockLock)
        {
            laterDockLock = default;
            if (!destinationLocked || !originRead)
                return false;
            var ic = CultureInfo.InvariantCulture;
            string reason;
            if (mission.RouteLadderBaseDeferred)
            {
                reason = "base deferred (no usable UT for the route's cursors yet)";
            }
            else
            {
                ConstraintExtraction ladderExtraction = extraction;
                ladderExtraction.Constraints = extraction.Constraints != null
                    ? new List<PhaseConstraint>(extraction.Constraints)
                    : null;
                if (StationLadder.TryApplyLadderRoles(ref ladderExtraction, originLock, out reason))
                {
                    // A round trip: the start station is strict at the return dock too (R-3).
                    StationLockResult returnLock = StationOriginLock.ReadReturn(
                        trip, tree, MissionMemberWindows.ComputeTimingMemberWindows(memberWindowByIndex, committed),
                        committed, bodyInfo as IStationGeometrySource);
                    bool returnStrict = StationLadder.TryAppendReturnConstraint(ref ladderExtraction, returnLock);
                    bool fliesOn = AppendNextStation(mission, trip, tree, memberWindowByIndex, committed, bodyInfo,
                        ref ladderExtraction, out StationLockResult nextLock);
                    bool waitsAfterDock = mission.RouteGoesBack || fliesOn;
                    // The coast rung 2 changes the laps of: the ship's last whole-lap coast before
                    // the destination dock. Read on the docking ship's own line (the unit's owner can
                    // be the start station's piece the undock left behind) and with the
                    // destination-only extraction (the start station's undock would close the guard
                    // at once).
                    int carrierIndex = FindMemberIndex(
                        committed, memberIndices, stationLock.HaveDock ? stationLock.Dock.Carrier : null);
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
                                extraction, spanStartUT, spanEndUT, bodyInfo, mission.Name),
                            originLock.Candidate.UT),
                        committed, memberIndices, carrierIndex, tree, extraction,
                        ladderExtraction.Constraints, originLock.Candidate.UT, spanStartUT, spanEndUT,
                        bodyInfo, mission.Id,
                        StationLadder.RunningCoastLapSeconds(mission.RouteLadderBase, pins));
                    // A run back to the start station, or on to one more, also waits after its first
                    // dock: docked, and on the leg that follows.
                    StationLadderStay stay = LadderStayOf(mission, waitsAfterDock, spanStartUT, spanEndUT);
                    string noCoastBack = "not asked";
                    StationLadderCoast coastBack = waitsAfterDock && stationLock.HaveMeeting
                        ? ReadCoastBack(committed, memberIndices, tree, fliesOn ? nextLock : returnLock, stationLock.Meeting,
                            spanStartUT, spanEndUT, bodyInfo, out noCoastBack)
                        : null;
                    CirclingRefusal noCircling = CirclingRefusal.None;
                    CirclingDeparture circling = StationLadder.CirclingEnabled
                        ? ReadCirclingDeparture(committed, memberIndices, carrierIndex, tree, extraction,
                            ladderExtraction.Constraints, originLock.Candidate.UT, stationLock, spanStartUT, spanEndUT, bodyInfo, out noCircling)
                        : null;
                    CirclingRefusal noCirclingBack = CirclingRefusal.None;
                    CirclingDeparture circlingBack = StationLadder.CirclingEnabled && waitsAfterDock && stationLock.HaveMeeting
                        ? ReadCirclingBack(committed, memberIndices, tree, fliesOn ? nextLock : returnLock, stationLock.Meeting,
                            spanStartUT, spanEndUT, bodyInfo, out noCirclingBack)
                        : null;
                    if (MissionPeriodicity.TryBuildRelaunchSchedule(
                            ladderExtraction.Constraints, ladderExtraction.Support, ladderExtraction.UT0,
                            referenceUT, bodyInfo, out MissionRelaunchSchedule sched, minSpacing,
                            ladderExtraction.LaunchBodyName, transitedBodyRotationMode, null, pins, false,
                            mission.RouteLadderBase, mission.Id, coast, mission.RouteLadderBuildUT,
                            stay, coastBack, ladderCircling: circling, ladderCirclingBack: circlingBack)
                        && sched.IsStationLadder)
                    {
                        // Without a clock a launch let go may have been re-derived in the past: the
                        // next build must not take that one for a launch that flew.
                        if (!double.IsNaN(mission.RouteLadderBuildUT))
                            StationLaunchCommitment.Publish(mission.Id, minSpacing, sched.ResolvedStationLaunches);
                        relaunchSchedule = sched;
                        laterDockLock = fliesOn ? nextLock : returnStrict ? returnLock : default;
                        // No launch that meets the next station found yet: the unit parks like a
                        // station-locked one with none.
                        phaseAnchorUT = sched.IsPendingNoLaunch ? sched.NoLaunchScannedUntilUT : sched.FirstLaunchUT;
                        effectiveCadence = double.IsNaN(sched.MinIntervalSeconds)
                            ? Math.Max(span, cadence)
                            : Math.Max(span, sched.MinIntervalSeconds);
                        effectiveOverlapCadence = effectiveCadence;
                        if (!SuppressLogging)
                            ParsekLog.InfoRateLimited("Mission", "station-ladder-applied|" + mission.Id + "|" + mission.RouteLadderBase,
                                $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} station ladder: " +
                                $"base=[{mission.RouteLadderBase}] pins={pinSource} " +
                                $"firstCycle={sched.LadderFirstCycle.ToString(ic)} " +
                                $"firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                                $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s " +
                                $"cadence={effectiveCadence.ToString("F2", ic)}s " +
                                $"kept={sched.CommittedLaunchesKept.ToString(ic)} " +
                                $"coast=[{(coast != null ? coast.ToString() : "none")}] " +
                                (StationLadder.CirclingEnabled ? $"circling=[{circling?.ToString() ?? "none: " + noCircling}] " : "") +
                                $"return={(returnStrict ? "strict" : returnLock.State == StationLockState.NotEvaluated ? "none" : returnLock.State + " (" + returnLock.Reason + ")")}" +
                                (fliesOn ? $" next={nextLock.State} ({nextLock.Reason})" : "") +
                                (waitsAfterDock
                                    ? $" stay=[{(stay.IsSet ? stay.ToString() : "none")}] " +
                                      $"coastBack=[{(coastBack != null ? coastBack.ToString() : "none: " + noCoastBack)}]" +
                                      (StationLadder.CirclingEnabled ? $" circlingBack=[{circlingBack?.ToString() ?? "none: " + noCirclingBack}]" : "")
                                    : ""),
                                60.0);
                        return true;
                    }
                    reason = "the ladder schedule did not build";
                }
            }
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "station-ladder-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} no station ladder: {reason}",
                    10.0);
            return false;
        }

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
        /// reading says. Pure apart from that line.
        /// </summary>
        internal static StationLadderCoast ChooseLadderCoast(
            bool directHopLaps, StationLadderCoast wholeLap,
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, int carrierIndex,
            RecordingTree tree, ConstraintExtraction extraction, IReadOnlyList<PhaseConstraint> ladderConstraints,
            double undockUT, double spanStartUT, double spanEndUT, IBodyInfo bodyInfo, string missionId,
            double runningLapSeconds = 0.0)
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
