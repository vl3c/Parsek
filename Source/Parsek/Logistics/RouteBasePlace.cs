using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// Where the recordings leave a base on the ground: a supply route holds while the real base stands
    /// farther from there than a rebuilt one may (route-and-loop-rules.md, "When a station counts as
    /// moved"). What the recorded flight did to the base, a tow while docked or a drive of its own, is part
    /// of the flight; what a later flight did is not, also when it is in the same tree. The ground twin of
    /// <see cref="StationLeftOrbit"/>. Pure apart from the identity link rows.
    /// </summary>
    internal static class RouteBasePlace
    {
        private const double EdgeSeconds = 1.0;

        internal struct Place
        {
            public string BodyName;
            public double Latitude;
            public double Longitude;
            public double UT;
        }

        /// <summary>The place of <paramref name="end"/>, a stop's base docked with at
        /// <paramref name="metUT"/>, or the route's start base when <paramref name="origin"/>, left at
        /// <paramref name="metUT"/> (NaN when not known).
        /// <paramref name="untilUT"/> is the end of what the route repeats. The endpoint's own
        /// coordinates count when no recording says more.</summary>
        internal static Place Read(
            IEnumerable<Recording> recordings, IReadOnlyList<BranchPoint> branchPoints,
            in RouteEndpoint end, bool origin, double metUT, double untilUT)
        {
            var place = new Place
            {
                BodyName = end.BodyName, Latitude = end.Latitude, Longitude = end.Longitude, UT = double.NegativeInfinity,
            };
            if (recordings == null)
                return place;
            var flown = new List<Recording>();
            foreach (Recording rec in recordings)
                if (rec != null && !rec.IsDebris && string.IsNullOrEmpty(rec.EvaCrewName))
                    flown.Add(rec);

            // The pairs docked with the base: who recorded each, from when to when, and where the base stood
            // at the dock.
            var pairs = new List<(uint pid, double dock, double undock, RouteEndpoint at)>();
            foreach (Recording rec in flown)
            {
                if (origin && rec.RouteOriginProof != null && end.RootPartUId != 0u
                    && rec.RouteOriginProof.StartDockedOriginRootPartUId == end.RootPartUId)
                {
                    double undock = FirstUndock(branchPoints, rec.StartUT);
                    if (!double.IsNaN(undock))
                        pairs.Add((rec.VesselPersistentId, rec.StartUT, undock, end));
                }
                for (int i = 0; rec.RouteConnectionWindows != null && i < rec.RouteConnectionWindows.Count; i++)
                {
                    RouteConnectionWindow w = rec.RouteConnectionWindows[i];
                    if (w != null && w.IsComplete && w.DockUT <= untilUT + EdgeSeconds
                        && (origin || w.DockUT >= metUT - EdgeSeconds) && Names(w, end))
                        pairs.Add((rec.VesselPersistentId, w.DockUT, w.UndockUT,
                            w.EndpointAtDock.HasValue && !string.IsNullOrEmpty(w.EndpointAtDock.Value.BodyName)
                                ? w.EndpointAtDock.Value : end));
                }
            }
            double from = double.IsNaN(metUT) ? double.PositiveInfinity : metUT;
            foreach (var pair in pairs)
            {
                from = Math.Min(from, pair.dock);
                untilUT = Math.Max(untilUT, pair.undock + StationLeftOrbit.UndockSettleSeconds);
            }
            if (double.IsPositiveInfinity(from))
                from = untilUT;

            foreach (Recording rec in flown)
                if (IsBase(end, rec.VesselPersistentId, rec.RecordedVesselGuid))
                    ReadLast(rec, from, untilUT, ref place);
            foreach (var pair in pairs)
                ReadDockedDrive(flown, pair.pid, pair.dock, pair.undock, pair.at, ref place);
            return place;
        }

        private static bool Names(RouteConnectionWindow w, in RouteEndpoint end)
        {
            RouteEndpoint at = w.EndpointAtDock ?? default(RouteEndpoint);
            uint root = w.EndpointRootPartUId != 0u ? w.EndpointRootPartUId : at.RootPartUId;
            return (root != 0u && root == end.RootPartUId)
                || IsBase(end,
                    at.VesselPersistentId != 0u ? at.VesselPersistentId : w.TransferTargetVesselPid, at.LaunchGuid);
        }

        // An endpoint or a recording may know no pid; two unknown ones are not the same vessel.
        private static bool IsBase(in RouteEndpoint end, uint pid, string guid)
        {
            return pid != 0u && RouteStationOrbitGate.IsStation(end, pid, guid);
        }

        private static double FirstUndock(IReadOnlyList<BranchPoint> branchPoints, double afterUT)
        {
            double first = double.NaN;
            for (int i = 0; branchPoints != null && i < branchPoints.Count; i++)
            {
                BranchPoint b = branchPoints[i];
                if (b != null && b.Type == BranchPointType.Undock && b.UT >= afterUT && !(b.UT >= first))
                    first = b.UT;
            }
            return first;
        }

        // The last known place of the ship of one recording between two times, when it is later than the one
        // already found.
        private static void ReadLast(Recording rec, double from, double until, ref Place place)
        {
            if (rec.StartUT > until || rec.EndUT < from)
                return;
            if (rec.TerminalPosition.HasValue && rec.EndUT <= until)
                Take(rec.TerminalPosition.Value, rec.EndUT, ref place);
            for (int i = (rec.Points?.Count ?? 0) - 1; i >= 0 && rec.Points[i].ut > place.UT && rec.Points[i].ut >= from; i--)
            {
                if (rec.Points[i].ut > until || FlatPointFrameDispatch.Classify(rec.TrackSections, rec.Points[i],
                        out TrajectoryPoint p) == FlatPointFrame.RelativeNoShadow)
                    continue;
                place = new Place { BodyName = p.bodyName, Latitude = p.latitude, Longitude = p.longitude, UT = p.ut };
                return;
            }
            // SurfacePos has no time of its own and follows the vessel as long as it is recorded.
            if (rec.SurfacePos.HasValue && rec.EndUT <= until && place.UT < rec.StartUT)
                Take(rec.SurfacePos.Value, rec.EndUT, ref place);
        }

        // The base at the undock: where it stood at the dock, moved as far as the ship it was docked to moved
        // in between. The ship's own place is some metres beside it.
        private static void ReadDockedDrive(
            List<Recording> flown, uint pid, double dock, double undock, in RouteEndpoint at, ref Place place)
        {
            if (undock <= place.UT)
                return;
            double latitude = at.Latitude, longitude = at.Longitude;
            foreach (Recording rec in flown)
            {
                TrajectoryPoint? first = null, last = null;
                for (int i = 0; rec.VesselPersistentId == pid && i < (rec.Points?.Count ?? 0); i++)
                {
                    if (rec.Points[i].ut < dock || rec.Points[i].ut > undock
                        || FlatPointFrameDispatch.Classify(rec.TrackSections, rec.Points[i], out TrajectoryPoint p)
                            == FlatPointFrame.RelativeNoShadow
                        || p.bodyName != at.BodyName)
                        continue;
                    first = first ?? p;
                    last = p;
                }
                if (!first.HasValue)
                    continue;
                latitude += last.Value.latitude - first.Value.latitude;
                longitude += last.Value.longitude - first.Value.longitude;
            }
            place = new Place { BodyName = at.BodyName, UT = undock, Latitude = latitude, Longitude = longitude };
        }

        private static void Take(in SurfacePosition at, double ut, ref Place place)
        {
            if (ut > place.UT && !string.IsNullOrEmpty(at.body))
                place = new Place { BodyName = at.body, Latitude = at.latitude, Longitude = at.longitude, UT = ut };
        }

        /// <summary>Metres over the ground between two places on a body of this radius. Pure.</summary>
        internal static double GroundDistance(double latA, double lonA, double latB, double lonB, double radius)
        {
            const double rad = Math.PI / 180.0;
            double sLat = Math.Sin((latB - latA) * rad / 2.0), sLon = Math.Sin((lonB - lonA) * rad / 2.0);
            double h = sLat * sLat + Math.Cos(latA * rad) * Math.Cos(latB * rad) * sLon * sLon;
            return 2.0 * radius * Math.Asin(Math.Min(1.0, Math.Sqrt(h)));
        }
    }
}
