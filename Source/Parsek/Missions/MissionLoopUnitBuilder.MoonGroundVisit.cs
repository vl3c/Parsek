using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // A flight that goes from the station of a moon down to that moon's ground, which turns against the planet, and then on:
    // back to the station, home, or both (MoonMeeting.GroundVisit; plan-route-catch-up-hop.md section 11).
    internal static partial class MissionLoopUnitBuilder
    {
        // Two readings of one orbit are of one size, but for this share of it.
        private const double SameOrbitAsStationShare = 0.005;

        // Where the ship waits on such a visit.
        private sealed class GroundVisitOrbits
        {
            // Null for a flight that starts at the station.
            public LowOrbitWait Down;
            // Null for one that ends there, or flew no level orbit after the ground.
            public LowOrbitWait Up;
            public PlanetTie Ground;
            public double AtUT;
            public bool WaitsBesideStation;

            internal MoonMeeting.GroundVisit Between(MoonTurn moon, out string reason)
            {
                reason = null;
                var visit = new MoonMeeting.GroundVisit { AtUT = AtUT, WaitsBesideStation = WaitsBesideStation };
                return (Down != null && (visit.Down = MoonWay.TryBuild(true, Ground, moon, Down, out reason)) == null)
                    || (Up != null && (visit.Up = MoonWay.TryBuild(false, Ground, moon, Up, out reason)) == null) ? null : visit;
            }
        }

        // What is on the ground of the moon after the dock with `met`, on the same visit, when the flight goes on after it. Null
        // with the reason for one that does not, that was on that ground before, that leaves the moon and lands on it on a later
        // visit, or that flew no orbit to wait in.
        private static GroundVisitOrbits ReadGroundVisit(
            in MoonTrip trip, List<MoonTrip.Piece> pieces, in LaunchPlanRequest request, StationEnd met, out string reason)
        {
            reason = "the moon's ground turns under the station the flight comes back to";
            string moonName = trip.MoonName;
            double metUT = met.Lock.Meeting.UT, homeUT = trip.HomeUT, endUT = double.IsNaN(homeUT) ? double.PositiveInfinity : homeUT;
            TrajectoryMath.BoundaryFrame.BodyRotation? moon = ((IStationGeometrySource)request.Bodies).BodyRotationOf(moonName);
            if (!moon.HasValue || !moon.Value.Rotates || trip.ComesBackToTheMoon || !(metUT < endUT)
                || Array.Exists(trip.CrossingUTs, ut => ut > metUT && ut < endUT)
                || MeetsGround(pieces, moonName, double.NegativeInfinity, metUT, request.Committed)
                || !TryReadStop(pieces, moonName, metUT, endUT, out uint lander, out double landsUT, out double liftsOffUT))
                return null;
            // The ship goes on from there: to the station again, or home.
            double backUT = double.NegativeInfinity;
            foreach (StationLockFocus dock in DocksBackAt(request.Trip ?? request.ReadTrip, met.Lock, metUT))
                if (dock.DockUT > landsUT && dock.DockUT < endUT)
                    backUT = Math.Max(backUT, dock.DockUT);
            bool comesBack = !double.IsNegativeInfinity(backUT);
            if (!comesBack && double.IsNaN(homeUT))
                return null;
            var visit = new GroundVisitOrbits
            {
                Ground = PlanetTie.Ground(moon.Value.RotationPeriod), AtUT = 0.5 * (landsUT + liftsOffUT), WaitsBesideStation = comesBack,
            };
            // A flight recorded from an orbit of the planet on has the first station it docks with for its start: it comes to that.
            if (!met.IsStart || trip.CrossingUTs[0] < metUT)
            {
                visit.Down = comesBack ? OrbitOfTheStation(pieces, met, lander, moon.Value, landsUT, out reason)
                    : OrbitOfTheLander(pieces, moon.Value, request, metUT, landsUT, lander);
                if (visit.Down == null)
                    return null;
            }
            // The last orbit it flew before it left the moon, clear of all that belongs to the ground.
            if (!double.IsNaN(homeUT))
                visit.Up = LowOrbitWait.TryFind(
                    pieces, trip.ShipCrossings[trip.ShipCrossings.Length - 1].Ship, moon.Value, homeUT, out _, Math.Max(liftsOffUT, backUT));
            reason = null;
            return visit;
        }

        // The first ship that stands on the ground of the body in that time, from when to when it does.
        private static bool TryReadStop(
            List<MoonTrip.Piece> pieces, string bodyName, double fromUT, double untilUT, out uint ship, out double landsUT, out double liftsOffUT)
        {
            ship = 0u;
            landsUT = double.PositiveInfinity;
            liftsOffUT = double.NegativeInfinity;
            foreach (MoonTrip.Piece piece in pieces)
                for (int s = 0; !piece.Recording.IsDebris && s < (piece.Recording.TrackSections?.Count ?? 0); s++)
                {
                    TrackSection at = piece.Recording.TrackSections[s];
                    double start = Math.Max(at.startUT, piece.FromUT), end = Math.Min(at.endUT, piece.ToUT);
                    if ((at.environment != SegmentEnvironment.SurfaceStationary && at.environment != SegmentEnvironment.SurfaceMobile)
                        || !(end > Math.Max(fromUT, start)) || !(start < untilUT)
                        || !string.Equals(GhostPlaybackLogic.SectionBody(at), bodyName, StringComparison.Ordinal))
                        continue;
                    if (start < landsUT)
                    {
                        landsUT = start;
                        ship = piece.Recording.VesselPersistentId;
                    }
                    liftsOffUT = Math.Max(liftsOffUT, end);
                }
            return landsUT < double.PositiveInfinity;
        }

        // The wait in the station's own orbit before the way down: the last piece of it that the lander flew after the undock,
        // else the docked one. In any other orbit the ship would find the station gone on when it comes back.
        private static LowOrbitWait OrbitOfTheStation(
            List<MoonTrip.Piece> pieces, StationEnd met, uint lander, in TrajectoryMath.BoundaryFrame.BodyRotation body, double landsUT, out string reason)
        {
            return TryFindOrbitOfTheStation(pieces, met, lander, body, landsUT, out OrbitSegment last, out uint ship, out reason)
                ? LowOrbitWait.OverGroundAtTheEndOf(last, ship, body, out reason) : null;
        }

        // That piece, and the ship that flew it.
        private static bool TryFindOrbitOfTheStation(
            List<MoonTrip.Piece> pieces, StationEnd met, uint lander, in TrajectoryMath.BoundaryFrame.BodyRotation body, double beforeUT,
            out OrbitSegment orbit, out uint ship, out string reason)
        {
            orbit = default;
            ship = 0u;
            StationMeetingPoint meeting = met.Lock.Meeting;
            reason = "the station's orbit is not known";
            double lap = RecordedLapSeconds(meeting, body.GravParameter);
            if (double.IsNaN(lap))
                return false;
            OrbitSegment? last = null;
            foreach (MoonTrip.Piece piece in pieces)
                for (int s = 0; !piece.Recording.IsDebris && s < (piece.Recording.OrbitSegments?.Count ?? 0); s++)
                {
                    OrbitSegment at = piece.Recording.OrbitSegments[s];
                    uint flownBy = piece.Recording.VesselPersistentId;
                    double endUT = Math.Min(at.endUT, piece.ToUT);
                    if (at.isPredicted || !string.Equals(at.bodyName, body.BodyName, StringComparison.Ordinal) || !(endUT < beforeUT)
                        || !(endUT > Math.Max(meeting.UT, Math.Max(at.startUT, piece.FromUT)))
                        || !(Math.Abs(ReaimLoiterCompressor.OrbitalPeriod(at.semiMajorAxis, body.GravParameter) / lap - 1.0) <= SameOrbitAsStationShare)
                        || (last.HasValue && (flownBy == lander) == (ship == lander) ? !(endUT > last.Value.endUT) : last.HasValue && ship == lander))
                        continue;
                    at.endUT = endUT;
                    last = at;
                    ship = flownBy;
                }
            reason = "the ship was on no recorded orbit beside the station before its way down";
            orbit = last ?? default;
            return last.HasValue;
        }
    }
}
