using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight whose bodies, ground and stations are waited for: whole periods of them,
    // and one schedule when one period does not fit them all.
    internal static partial class MissionLoopUnitBuilder
    {
        private static bool LeavesAMoonForAStationOfItsPlanet(in LaunchPlanRequest request)
        {
            string launchBody = request.Extraction.LaunchBodyName;
            return TryFindStation(request.Extraction, request.StationLock, out PhaseConstraint station)
                && station.BodyName != launchBody && station.BodyName == request.Bodies?.ReferenceBodyName(launchBody);
        }

        /// <summary>
        /// Times the launches by the periods after which everything the flight needs is back in place
        /// (<see cref="LaunchPlanRequest.Periods"/>): whole multiples of the one period that fits, or a
        /// schedule that picks each launch on its own when no period fits all of them. A station with no
        /// launch found yet counts as timed: the unit waits and the schedule scans on.
        /// </summary>
        internal static string TimeByWholePeriods(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (!SolveLocksPhase(request.Periods))
                return request.Periods.Support == Support.UnsupportedCrossParent ? LaunchRefusals.ToAnotherPlanet
                    : request.Periods.Support == Support.UnsupportedRendezvous ? LaunchRefusals.StationNotUsable
                    : LaunchRefusals.NoCommonPeriod;
            // Nobody waits the years until a moon the flight left, that moon's ground and a station of the planet all
            // stand as recorded; before such a flight was timed at all (MoonMeeting) it launched at its interval, and
            // the clock a save hands over is still that one.
            if (LeavesAMoonForAStationOfItsPlanet(request))
                return LaunchRefusals.StationNotUsable;
            // A drive between bases waits for nothing: it keeps the player's own interval, to the second.
            if (request.Extraction.BasesLeftOut > 0 && request.Extraction.Constraints.Count == 0)
                return LaunchRefusals.NoCommonPeriod;
            Mission mission = request.Mission;
            RecordingTree tree = request.Tree;
            ConstraintExtraction extraction = request.Extraction;
            StationLockResult stationLock = request.StationLock;
            List<int> memberIndices = request.MemberIndices;
            IBodyInfo bodyInfo = request.Bodies;
            double spanStartUT = request.SpanStartUT, spanEndUT = request.SpanEndUT, span = request.Span;
            double cadence = request.CadenceSeconds;

            launch.PhaseAnchorUT = request.Periods.NextWindowUT;
            launch.CadenceSeconds = QuantizeCadenceToMultipleOfP(cadence, request.Periods.P);
            launch.OverlapCadenceSeconds = QuantizeCadenceToMultipleOfP(request.OverlapCadenceSeconds, request.Periods.P);
            launch.PhaseLocked = true;

            // 7d. Zero-drift per-window reschedule (docs/dev/plans/zero-drift-reschedule.md):
            //     for a DRIFTING multi-constraint incommensurate config, replace the fixed
            //     cadence with a NON-UNIFORM schedule so each relaunch is independently within
            //     tolerance instead of accumulating drift. The schedule anchors on the TIGHTEST
            //     constraint (the pad) for the densest attainable cadence, then THROTTLES down to
            //     the player's requested relaunch period (minSpacing) - the player picks how
            //     often to launch, never faster than physics allows. TryBuildRelaunchSchedule
            //     returns no schedule for single-constraint / tidal-collapse / unsupported
            //     configs (they keep the fixed cadence above, byte-identical).
            // minSpacing = the throttle = `cadence` (the player's requested relaunch period,
            // already raised to at least the span and floored at MinCycleDuration). FLOORING AT
            // THE SPAN is the non-overlap guarantee: the schedule places consecutive launches
            // >= minSpacing apart, and minSpacing >= span, so EVERY interval is >= span. That
            // makes a scheduled unit non-overlapping BY CONSTRUCTION (UnitMemberOverlaps false),
            // independent of the MinIntervalSeconds probe - which only sampled the first few
            // launches and could otherwise miss a later short gap (review S1). Auto throttles to
            // one mission instance per span (faithful windows >= span apart); an explicit period
            // launches no more often than that. The realistic faithful gap (days for an
            // inter-body mission) is >> span, so this floor only bites a pathological short-gap
            // config (where it correctly merges to one-at-a-time single-instance playback).
            // A locked station that is the only constraint (an orbit start that meets one
            // station) builds the lone-station schedule, timed to the station alone (owner
            // ruling Q6), except on a supply route's backing mission (ShouldBuildLoneStationSchedule).
            bool loneStation = DecideLoneStationSchedule(mission, tree, stationLock, extraction.Constraints);
            // Docked time on the ground is left out of every launch, so the
            // throttle and the floor read the played run. The lone-station schedule takes no
            // cuts and plays the recorded run, so it is spaced for that one.
            MissionRelaunchSchedule.StayCuts stayCuts = loneStation ? null : ResolveScheduleStayCuts(
                request.DockedCuts, request.LeadCuts, extraction, spanStartUT, spanEndUT);
            double playedSpan = PlayedSpan(stayCuts, span);
            double minSpacing = ScheduleSpacing(mission, stayCuts, cadence);
            // M4b phasing-loiter knob (docs/dev/plans/mission-loiter-knob.md): builder-side
            // engagement rules 2 and 5 (a phasing run exists on the owner's own segments
            // before the rendezvous/SOI guard; the extraction UT0 coincides with the span
            // start). Rules 3/4 (anchor placement, shiftable partition) are checked inside
            // TryBuildRelaunchSchedule on the same effective constraint list the schedule
            // uses. A null input simply builds the schedule exactly as before (fail closed).
            LaunchPlanRequest knobRequest = request;
            PhasingKnobInput knobInput = BuildPhasingKnobInput(
                request.Committed, memberIndices, memberIndices[0], extraction, spanStartUT, spanEndUT,
                bodyInfo, mission.Name, orbits => LapsEveryShipLetsChange(knobRequest, memberIndices[0], orbits));
            bool changesLaps = knobInput != null;
            Dictionary<int, double> waysIn = null;
            if (!request.Settings.FollowsEarlierRules)
            {
                knobInput = KeepLandingInPlace(
                    knobInput, mission, tree, extraction, stationLock, request.MemberWindowByIndex,
                    request.Committed, bodyInfo);
                waysIn = ReadWaysInToTheGround(
                    extraction, request.MemberWindowByIndex, request.Committed, bodyInfo.ReferenceBodyName);
                AddWaysIn(knobInput?.Landing, waysIn);
            }
            // A station-locked schedule keeps the launches the last build resolved while
            // they are still admissible under this build's reading (StationLaunchCommitment).
            if (MissionPeriodicity.TryBuildRelaunchSchedule(
                    extraction.Constraints, extraction.Support, extraction.UT0, request.ReferenceUT,
                    bodyInfo, out MissionRelaunchSchedule sched, minSpacing,
                    extraction.LaunchBodyName, request.RotationMode, knobInput,
                    StationLaunchCommitment.For(LaunchesKeyOf(mission, request.Settings.FollowsEarlierRules), minSpacing), loneStation,
                    stayCuts: stayCuts, followsEarlierRules: request.Settings.FollowsEarlierRules))
            {
                if (waysIn != null)
                    AddWaysIn(sched.WayIn = new LandingAfterLaps(), waysIn);
                sched.KeepsLapsForItsLanding = changesLaps && knobInput == null;
                if (sched.IsStationLocked && request.Settings.AnnouncesLaunches)
                    StationLaunchCommitment.Publish(mission.Id, minSpacing, sched.ResolvedStationLaunches);
                LogLoneStationSchedule(mission, tree, stationLock, extraction.Constraints, sched);
                // minSpacing >= span guarantees sched.MinIntervalSeconds >= span; this gate is a
                // defensive belt-and-suspenders that always passes for a built schedule.
                if (sched.IsPendingNoLaunch)
                {
                    // Station-locked with no admissible launch in the look-ahead window:
                    // "no launch scheduled yet". The unit parks (the schedule resolves no
                    // active launch) and the schedule scans on as time moves.
                    launch.RelaunchSchedule = sched;
                    launch.PhaseAnchorUT = sched.NoLaunchScannedUntilUT;
                    launch.CadenceSeconds = Math.Max(span, cadence);
                    launch.OverlapCadenceSeconds = launch.CadenceSeconds;
                    if (!SuppressLogging)
                        ParsekLog.Info("Mission",
                            $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} station-locked: " +
                            "no launch scheduled yet (no admissible window up to UT " +
                            sched.NoLaunchScannedUntilUT.ToString("F0", CultureInfo.InvariantCulture) +
                            "); the schedule scans on as time moves");
                }
                else if (sched.IsStationLocked || sched.MinIntervalSeconds >= playedSpan)
                {
                    launch.RelaunchSchedule = sched;
                    launch.PhaseAnchorUT = sched.FirstLaunchUT;             // L_0 (>= the first-play floor)
                    // A station-locked schedule may hold a single launch (its next one still
                    // pending), whose probe measured no gap: NaN-safe max.
                    launch.CadenceSeconds = double.IsNaN(sched.MinIntervalSeconds)
                        ? Math.Max(span, cadence)
                        : Math.Max(span, sched.MinIntervalSeconds);
                    launch.OverlapCadenceSeconds = launch.CadenceSeconds;       // >= span -> never overlaps
                }
                else
                {
                    launch.ScheduleRejectedForOverlap = true;                // (unreachable with the span floor)
                }
            }
            return null;
        }

        /// <summary>
        /// Whether a mission's build may take the lone-station schedule
        /// (<see cref="MissionPeriodicity.TryBuildLoneStationSchedule"/>): its only constraint is
        /// a locked station and it is not a supply route's backing mission. A route keeps the
        /// station-period cadence (its route cursors count that clock) until the route ladder
        /// (docs/dev/plans/plan-route-destination-lock.md step 2b) gives it the schedule. Pure.
        /// </summary>
        internal static bool ShouldBuildLoneStationSchedule(
            Mission mission, IReadOnlyList<PhaseConstraint> constraints)
        {
            if (!LaunchSettings.For(mission).TimesLoneStation)
                return false;
            return MissionPeriodicity.IsLoneStationConstraint(constraints);
        }

        /// <summary>
        /// <see cref="ShouldBuildLoneStationSchedule"/> for this build, logging the route skip
        /// (<see cref="LogLoneStationRouteSkip"/>) when a supply route's backing mission has the
        /// lone station shape.
        /// </summary>
        private static bool DecideLoneStationSchedule(
            Mission mission, RecordingTree tree, in StationLockResult stationLock,
            IReadOnlyList<PhaseConstraint> constraints)
        {
            bool loneStation = ShouldBuildLoneStationSchedule(mission, constraints);
            if (!loneStation && MissionPeriodicity.IsLoneStationConstraint(constraints))
                LogLoneStationRouteSkip(mission, tree, stationLock);
            return loneStation;
        }

        /// <summary>
        /// True when <see cref="MissionPeriodicity.Solve"/> asks for a phase lock and gave a
        /// usable next window and period (the Solve gate of the mission unit build). Pure.
        /// </summary>
        internal static bool SolveLocksPhase(in PeriodicitySolution solution)
            => solution.ShouldPhaseLock
                && !double.IsNaN(solution.NextWindowUT)
                && !double.IsNaN(solution.P) && solution.P > 0.0;

        /// <summary>
        /// One Info line when a looped mission's launches are timed to its one station alone
        /// (owner ruling Q6): the station, its period and bias, the relaunch spacing and the
        /// first launch. The unit is cached by its signature, but every rebuild (a changed
        /// signature, a station re-read) prints it again, so the line is rate-limited per mission
        /// and station.
        /// </summary>
        private static void LogLoneStationSchedule(
            Mission mission, RecordingTree tree, in StationLockResult stationLock,
            IReadOnlyList<PhaseConstraint> constraints, MissionRelaunchSchedule sched)
        {
            if (SuppressLogging || sched == null || !sched.IsLoneStation
                || constraints == null || constraints.Count != 1)
                return;
            PhaseConstraint station = constraints[0];
            var ic = CultureInfo.InvariantCulture;
            string pid = station.AnchorVesselPid.ToString(ic);
            double leftover = sched.TryGetStationLeftoverSeconds(0, out double lo) ? lo : double.NaN;
            ParsekLog.InfoRateLimited("Mission", "lone-station-schedule|" + mission.Id + "|" + pid,
                $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} lone station schedule: " +
                $"station={pid} period={station.PeriodSeconds.ToString("F2", ic)}s " +
                $"bias={station.LivePhaseBiasSeconds.ToString("F2", ic)}s " +
                $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s " +
                $"firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} leftover={leftover.ToString("F2", ic)}s " +
                $"source={(stationLock.HaveCandidate && stationLock.Candidate.Origin == StationMeetingOrigin.DockBranchPoint ? "dock" : "relative")}",
                60.0);
        }

        /// <summary>
        /// One Verbose line when a supply route's backing mission has a lone locked station and
        /// keeps the station-period cadence (the lone-station schedule is for missions that are
        /// not routes until the route ladder). Rate-limited per mission.
        /// </summary>
        private static void LogLoneStationRouteSkip(
            Mission mission, RecordingTree tree, in StationLockResult stationLock)
        {
            if (SuppressLogging || mission == null)
                return;
            ParsekLog.VerboseRateLimited("Mission", "lone-station-route|" + mission.Id,
                $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} lone station " +
                $"{(stationLock.HaveCandidate ? stationLock.Candidate.StationPid.ToString(CultureInfo.InvariantCulture) : "-")}: " +
                "a supply route keeps the station-period cadence (no lone station schedule before the route ladder)",
                60.0);
        }
    }
}
