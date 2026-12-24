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
        /// <paramref name="refusal"/> and its <paramref name="reason"/> in words. It may meet no station in orbit: turning the flight would carry
        /// the meeting away from where the station passes. A base on the ground turns along. Pure apart
        /// from the reads of the bodies.
        /// </summary>
        internal static MoonTurn ReadMoonTurn(
            in ConstraintExtraction extraction, in StationLockResult stationLock,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, IBodyInfo bodyInfo,
            out MoonTrip trip, out string refusal, out string reason)
        {
            trip = default;
            refusal = LaunchRefusals.NotAPlanetAndItsMoon;
            if (!(bodyInfo is IMoonOrbitSource) || !(bodyInfo is IStationGeometrySource))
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
                refusal = LaunchRefusals.MeetsStationInOrbit;
                reason = "the flight meets a station in orbit";
                return null;
            }
            List<MoonTrip.Piece> pieces = DrawnPieces(memberWindows, committed, riders);
            return MoonTrip.TryRead(pieces, GroundOf(pieces, committed), bodyInfo, out trip, out reason)
                ? TurnToMoon(trip, pieces, bodyInfo, out refusal, out reason) : null;
        }

        // The launches on which the moon of `trip` is on the turned path, or can be aimed at.
        private static MoonTurn TurnToMoon(
            in MoonTrip trip, List<MoonTrip.Piece> pieces, IBodyInfo bodyInfo, out string refusal, out string reason)
        {
            var orbits = (IMoonOrbitSource)bodyInfo;
            var geometry = (IStationGeometrySource)bodyInfo;
            refusal = LaunchRefusals.MoonOutOfPlace;
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = geometry.BodyRotationOf(trip.PlanetName);
            if (!planet.HasValue)
            {
                reason = "the planet's turning is not known";
                return null;
            }
            if (trip.VisitsSeveralMoons)
            {
                MoonTour moons = MoonTour.TryRead(trip, orbits, geometry, bodyInfo, out reason);
                MoonTurn several = moons == null ? null
                    : MoonTurn.TryBuildTour(trip, pieces, moons, planet.Value, out reason);
                if (several != null)
                    refusal = null;
                return several;
            }
            StationLiveOrbit moonOrbit = orbits.ReadBodyOrbit(trip.MoonName);
            double moonSpin = bodyInfo.RotationPeriod(trip.MoonName), moonReach = bodyInfo.SoiRadius(trip.MoonName);
            MoonTurn turned = MoonTurn.TryBuild(trip, moonOrbit, planet.Value, moonSpin, moonReach, out reason);
            if (turned == null || turned.FurthestMissMeters > MoonTurn.SeamlessShareOfReach * moonReach)
            {
                // Not on the turned path every time: the ship is aimed at it on the way.
                TrajectoryMath.BoundaryFrame.BodyRotation? moon = geometry.BodyRotationOf(trip.MoonName);
                MoonTurn aimed = MoonTurn.TryBuildAimed(
                    trip, pieces, moonOrbit, planet.Value,
                    moon?.GravParameter ?? double.NaN, moonSpin, moonReach, out string notAimed);
                turned = aimed ?? turned;
                reason = turned != null ? null : reason + "; " + notAimed;
            }
            if (turned != null)
                refusal = null;
            return turned;
        }

        /// <summary>The bodies whose ground <paramref name="pieces"/> have to stay over. Pure.</summary>
        private static HashSet<string> GroundOf(IReadOnlyList<MoonTrip.Piece> pieces, IReadOnlyList<Recording> committed)
        {
            var touched = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < pieces.Count; i++)
                GhostPlaybackLogic.CollectSurfaceCoupledBodies(pieces[i].Recording, touched, committed);
            return touched;
        }

        /// <summary>What a loop of <paramref name="memberWindows"/> (committed index to the drawn part of it)
        /// and <paramref name="riders"/> draws. Pure.</summary>
        internal static List<MoonTrip.Piece> DrawnPieces(
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders)
        {
            var pieces = new List<MoonTrip.Piece>();
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> member in memberWindows)
                pieces.Add(DrawnPiece(committed[member.Key], member.Value.StartUT, member.Value.EndUT));
            for (int i = 0; riders != null && i < riders.Count; i++)
                pieces.Add(DrawnPiece(riders[i], double.NegativeInfinity, double.PositiveInfinity));
            return pieces;
        }

        private static MoonTrip.Piece DrawnPiece(Recording rec, double fromUT, double toUT)
            => new MoonTrip.Piece { Recording = rec, FromUT = fromUT, ToUT = toUT, Bridges = CoastBridgePlayback.Bridges(rec) };

        private static bool MeetsStationInOrbit(in ConstraintExtraction extraction, in StationLockResult stationLock)
        {
            for (int i = 0; extraction.Constraints != null && i < extraction.Constraints.Count; i++)
                if (extraction.Constraints[i].Kind == ConstraintKind.VesselOrbital)
                    return true;
            return stationLock.State == StationLockState.MultipleStations
                || (stationLock.HaveCandidate && !StationLoopCancel.IsGroundMeeting(stationLock.Candidate));
        }

        /// <summary>
        /// Times a mission between a planet and its moon by <see cref="ReadMoonTurn"/>, in place of the
        /// windows it has: a player's loop counts its launches from its own anchor, a mission that carries
        /// a launch chain from the chain's base (<see cref="LaunchSettings.KeepsLaunchChain"/>). One flight at
        /// a time: a loop to one moon that already flies several at once, one from each of its windows, keeps them.
        /// One rate-limited line says why a mission keeps its windows. Until a hand-over from an earlier clock
        /// is settled (<see cref="Mission.LoopTrueWindowsFromUT"/>) a chain announces no launch.
        /// </summary>
        internal static string TimeByMoonTurn(in LaunchPlanRequest request, LaunchPlan launch)
        {
            Mission mission = request.Mission;
            bool chainGoesOn = request.Settings.KeepsLaunchChain;
            string refusal = null, reason = null;
            MoonTrip trip = default;
            MoonTurn moon = null;
            if (request.Settings.FollowsEarlierRules)
                return LaunchRefusals.TimedAsBefore;
            if (request.Trip?.StartFocus.IsSet == true)
            {
                refusal = LaunchRefusals.StartsAtStation;
                reason = "the flight starts at a station in orbit";
            }
            else if (chainGoesOn && mission.RouteLadderBaseDeferred)
            {
                refusal = LaunchRefusals.BaseDeferred;
                reason = "base deferred (no usable UT for the chain's cursors yet)";
            }
            else
                moon = ReadMoonTurn(
                    request.Extraction, request.StationLock, request.MemberWindowByIndex, request.Committed,
                    CollectLoopRiders(request.Committed, request.MemberIndices, request.Tree), request.Bodies,
                    out trip, out refusal, out reason);
            if (moon != null && !trip.VisitsSeveralMoons && request.Settings.LaunchesFromEveryWindow
                && OverlapsAtItsWindows(request, launch))
            {
                refusal = LaunchRefusals.SeveralAtOnce;
                reason = "several of its flights are under way at once, one from each of its windows";
            }
            else if (moon != null)
            {
                double spanStartUT = request.SpanStartUT, spanEndUT = request.SpanEndUT;
                double lastFitUT = moon.Bends != null
                    ? Math.Max(trip.LastCrossingUT, moon.Bends.LastEndUT) : trip.LastCrossingUT;
                IReadOnlyList<GhostPlaybackLogic.LoopCut> dockedCuts = request.DockedCuts;
                MissionRelaunchSchedule.StayCuts stayCuts = !request.LeavesDockedTimeOut
                    || MissionRelaunchSchedule.StayCuts.Refuse(
                        dockedCuts, request.LeadCuts, false, lastFitUT, spanStartUT, spanEndUT) != null
                        ? null : new MissionRelaunchSchedule.StayCuts(dockedCuts, request.LeadCuts, spanEndUT - spanStartUT);
                double spacing = ScheduleSpacing(mission, stayCuts, request.CadenceSeconds);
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
                        moon, request.Extraction.UT0, request.ReferenceUT, out MissionRelaunchSchedule sched, spacing, stayCuts,
                        lastFitUT, pins, chainGoesOn ? mission.RouteLadderBase : default, mission.Id,
                        chainGoesOn ? mission.RouteLadderBuildUT : double.NaN))
                {
                    if (request.Settings.AnnouncesLaunches && chainGoesOn && !double.IsNaN(mission.RouteLadderBuildUT)
                        && double.IsNaN(mission.LoopTrueWindowsFromUT))
                        StationLaunchCommitment.Publish(mission.Id, spacing, sched.ResolvedStationLaunches);
                    launch.PhaseLocked = true;
                    launch.RelaunchSchedule = sched;
                    launch.PhaseAnchorUT = sched.IsPendingNoLaunch ? sched.NoLaunchScannedUntilUT : sched.FirstLaunchUT;
                    launch.CadenceSeconds = launch.OverlapCadenceSeconds = Math.Max(
                        PlayedSpan(stayCuts, spanEndUT - spanStartUT),
                        double.IsNaN(sched.MinIntervalSeconds) ? spacing : sched.MinIntervalSeconds);
                    if (!SuppressLogging)
                    {
                        var ic = CultureInfo.InvariantCulture;
                        ParsekLog.InfoRateLimited("Mission", "moon-turn-applied|" + mission.Id + "|" + mission.RouteLadderBase,
                            $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} turns to {string.Join(" and ", trip.Moons)} " +
                            $"round {trip.PlanetName}: [{moon}] firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                            $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s cadence={launch.CadenceSeconds.ToString("F2", ic)}s " +
                            $"stayCuts={(stayCuts != null ? stayCuts.Cuts.Count : 0).ToString(ic)}", 60.0);
                    }
                    return null;
                }
                refusal = LaunchRefusals.NoSchedule;
                reason = "the schedule did not build";
            }
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "moon-turn-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} is not turned to a moon: {reason}", 10.0);
            return refusal;
        }

        // Whether the windows it would keep find one flight still under way when the next one leaves.
        private static bool OverlapsAtItsWindows(in LaunchPlanRequest request, LaunchPlan asRecorded)
        {
            LaunchPlan windows = asRecorded.Copy();
            return TimeByWholePeriods(request, windows) == null
                && windows.RelaunchSchedule == null && windows.OverlapCadenceSeconds < request.Span;
        }
    }
}
