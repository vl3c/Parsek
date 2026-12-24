using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A flight between a planet and one of its own moons, launched whenever the launch site and the
    // moon stand to each other as recorded, and flown turned to where the moon is (MoonTurn).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The launches a mission between a planet and its moon can be taken on, or null with
        /// <paramref name="reason"/>. It may meet no station in orbit: turning the flight would carry
        /// the meeting away from where the station passes. A base on the ground turns along. Pure apart
        /// from the reads of the bodies.
        /// </summary>
        internal static MoonTurn ReadMoonTurn(
            in ConstraintExtraction extraction, in StationLockResult stationLock,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, IBodyInfo bodyInfo,
            out MoonTrip trip, out string reason)
        {
            trip = default;
            if (!(bodyInfo is IMoonOrbitSource orbits) || !(bodyInfo is IStationGeometrySource geometry))
            {
                reason = "the moons' orbits are not known";
                return null;
            }
            if (extraction.Support != Support.Supported)
            {
                reason = "the flight cannot be timed (" + extraction.Support + ")";
                return null;
            }
            if (MeetsStationInOrbit(extraction, stationLock))
            {
                reason = "the flight meets a station in orbit";
                return null;
            }
            if (!MoonTrip.TryRead(memberWindows, committed, riders, bodyInfo, out trip, out reason))
                return null;
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = geometry.BodyRotationOf(trip.PlanetName);
            if (!planet.HasValue)
            {
                reason = "the planet's turning is not known";
                return null;
            }
            return MoonTurn.TryBuild(
                trip, orbits.ReadBodyOrbit(trip.MoonName), planet.Value,
                bodyInfo.RotationPeriod(trip.MoonName), bodyInfo.SoiRadius(trip.MoonName), out reason);
        }

        private static bool MeetsStationInOrbit(in ConstraintExtraction extraction, in StationLockResult stationLock)
        {
            for (int i = 0; extraction.Constraints != null && i < extraction.Constraints.Count; i++)
                if (extraction.Constraints[i].Kind == ConstraintKind.VesselOrbital)
                    return true;
            return stationLock.State == StationLockState.MultipleStations
                || (stationLock.HaveCandidate && !StationLoopCancel.IsGroundMeeting(stationLock.Candidate));
        }

        /// <summary>How a unit is launched on the steps of a <see cref="MoonTurn"/>.</summary>
        private readonly struct MoonTurnTiming
        {
            internal readonly MissionRelaunchSchedule Schedule;
            internal readonly double PhaseAnchorUT;
            internal readonly double CadenceSeconds;

            internal MoonTurnTiming(MissionRelaunchSchedule schedule, double playedSeconds, double spacingSeconds)
            {
                Schedule = schedule;
                PhaseAnchorUT = schedule.IsPendingNoLaunch ? schedule.NoLaunchScannedUntilUT : schedule.FirstLaunchUT;
                CadenceSeconds = Math.Max(playedSeconds,
                    double.IsNaN(schedule.MinIntervalSeconds) ? spacingSeconds : schedule.MinIntervalSeconds);
            }
        }

        /// <summary>
        /// Times a mission between a planet and its moon by <see cref="ReadMoonTurn"/>, in place of the
        /// windows it has: a player's loop counts its launches from its own anchor, a mission that carries
        /// a launch chain from the chain's base. One flight at a time: a loop that already flies several at
        /// once, one at each of its windows (<paramref name="overlapsAtItsWindows"/>), keeps them. False,
        /// with one rate-limited line naming why, leaves the mission its windows.
        /// A chain that takes over from an earlier clock (<see cref="UnitTiming.StartsOver"/>) starts at its
        /// first cycle, whatever its cursors count: they are the earlier clock's. Until that is settled
        /// (<see cref="Mission.LoopTrueWindowsFromUT"/>) it announces no launch.
        /// </summary>
        private static bool TryTimeMoonTurn(
            Mission mission, MissionTrip stations, RecordingTree tree, in ConstraintExtraction extraction,
            in StationLockResult stationLock,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> dockedCuts, int leadCuts,
            double spanStartUT, double spanEndUT, double referenceUT, IBodyInfo bodyInfo, double cadence,
            bool overlapsAtItsWindows, in UnitTiming rules, out MoonTurnTiming timing)
        {
            timing = default;
            bool chainGoesOn = mission.RouteCarriesLaunchChain && !rules.StartsOver;
            string reason = null;
            if (stations?.StartFocus.IsSet == true)
                reason = "the flight starts at a station in orbit";
            else if (chainGoesOn && mission.RouteLadderBaseDeferred)
                reason = "base deferred (no usable UT for the chain's cursors yet)";
            else if (overlapsAtItsWindows && !mission.RouteCarriesLaunchChain)
                reason = "several of its flights are under way at once, one from each of its windows";
            MoonTrip trip = default;
            MoonTurn moon = reason != null ? null : ReadMoonTurn(
                extraction, stationLock, memberWindows, committed,
                CollectLoopRiders(committed, memberIndices, mission.TreeId), bodyInfo, out trip, out reason);
            if (moon != null)
            {
                MissionRelaunchSchedule.StayCuts stayCuts = dockedCuts == null || dockedCuts.Count == 0
                    || MissionRelaunchSchedule.StayCuts.Refuse(
                        dockedCuts, leadCuts, false, trip.LastCrossingUT, spanStartUT, spanEndUT) != null
                        ? null : new MissionRelaunchSchedule.StayCuts(dockedCuts, leadCuts, spanEndUT - spanStartUT);
                double spacing = ScheduleSpacing(mission, stayCuts, cadence);
                // Only a launch chain has a base and launches to keep: a loop's launches all follow from
                // its anchor.
                IReadOnlyList<StationCommittedLaunch> pins = null;
                if (chainGoesOn)
                {
                    pins = StationLaunchCommitment.For(mission.Id, spacing);
                    if (pins == null && mission.RouteLadderNextSet)
                        pins = new[] { mission.RouteLadderNext };
                }
                if (StationLadder.TryBuildMoonSchedule(
                        moon, extraction.UT0, referenceUT, out MissionRelaunchSchedule sched, spacing, stayCuts,
                        trip.LastCrossingUT, pins, chainGoesOn ? mission.RouteLadderBase : default, mission.Id,
                        chainGoesOn ? mission.RouteLadderBuildUT : double.NaN))
                {
                    if (chainGoesOn && !double.IsNaN(mission.RouteLadderBuildUT)
                        && double.IsNaN(mission.LoopTrueWindowsFromUT))
                        StationLaunchCommitment.Publish(mission.Id, spacing, sched.ResolvedStationLaunches);
                    timing = new MoonTurnTiming(sched, PlayedSpan(stayCuts, spanEndUT - spanStartUT), spacing);
                    if (!SuppressLogging)
                    {
                        var ic = CultureInfo.InvariantCulture;
                        ParsekLog.InfoRateLimited("Mission", "moon-turn-applied|" + mission.Id + "|" + mission.RouteLadderBase,
                            $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} turns to {trip.MoonName} " +
                            $"round {trip.PlanetName}: [{moon}] firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                            $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s cadence={timing.CadenceSeconds.ToString("F2", ic)}s " +
                            $"stayCuts={(stayCuts != null ? stayCuts.Cuts.Count : 0).ToString(ic)}", 60.0);
                    }
                    return true;
                }
                reason = "the schedule did not build";
            }
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "moon-turn-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} is not turned to a moon: {reason}", 10.0);
            return false;
        }
    }
}
