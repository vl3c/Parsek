using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// When a ship on the ground beside the player leaves (flight recorder design 14.5, "Surface case"). A
    /// jump moves nobody who stands on the ground, so a ship that becomes real out of their reach offers its
    /// departure, as one in orbit does. Pure: reads the recorded body-fixed samples of all its flights ahead.
    /// </summary>
    internal static class GroundDepartureFinder
    {
        /// <summary>A ship this near to where it stood has not moved: settling, wheels, waves.</summary>
        internal const double StandsWithinMeters = 5.0;
        /// <summary>Farther than this from where it stands now it has left.</summary>
        internal const double LeftBeyondMeters = 50.0;

        private struct Walk
        {
            internal double Radius;
            internal double NowUT;
            internal bool HasPlace;
            /// <summary>Where it stands now.</summary>
            internal TrajectoryPoint Here;
            /// <summary>Where it last stood still.</summary>
            internal TrajectoryPoint Stood;
            internal TrajectoryPoint Last;
            /// <summary>It is still where it last stood.</summary>
            internal bool Stands;
            internal double LastStoodUT;

            internal double Apart(in TrajectoryPoint a, in TrajectoryPoint b)
            {
                if (!string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal))
                    return double.PositiveInfinity;
                double along = LaunchAreaGeometry.SurfaceDistanceMeters(
                    a.latitude, a.longitude, b.latitude, b.longitude, Radius);
                double up = a.altitude - b.altitude;
                return Math.Sqrt(along * along + up * up);
            }

            internal void StoodUntil(double ut)
            {
                if (Stands && ut > LastStoodUT)
                    LastStoodUT = ut;
            }

            /// <summary>Between two of its flights it stands where the first one left it.</summary>
            internal void WaitedUntil(double ut)
            {
                Stood = Last;
                Stands = HasPlace;
                StoodUntil(ut);
            }

            /// <summary>True when the ship has left at this sample.</summary>
            internal bool Step(in TrajectoryPoint p, bool still)
            {
                if (!HasPlace || p.ut <= NowUT)
                {
                    HasPlace = true;
                    Here = Stood = Last = p;
                    Stands = true;
                    StoodUntil(p.ut);
                    return false;
                }
                if (Apart(Here, p) > LeftBeyondMeters)
                    return true;
                Last = p;
                if (still)
                    Stood = p;
                Stands = Apart(Stood, p) <= StandsWithinMeters;
                StoodUntil(p.ut);
                return false;
            }
        }

        /// <summary>
        /// The moment the ship last stands where it is at <paramref name="nowUT"/>; false when no sample
        /// shows it go.
        /// </summary>
        internal static bool TryFind(
            IReadOnlyList<Recording> flights, double nowUT, string body, double bodyRadius, out ShipDeparture departure)
        {
            departure = default(ShipDeparture);
            var walk = new Walk { Radius = bodyRadius, NowUT = nowUT, LastStoodUT = nowUT };
            double lastEndUT = double.NaN;
            for (int i = 0; flights != null && i < flights.Count; i++)
            {
                Recording rec = flights[i];
                if (rec == null)
                    continue;
                if (rec.StartUT > lastEndUT)
                    walk.WaitedUntil(rec.StartUT);
                lastEndUT = rec.EndUT;
                if (!LeavesIn(rec, ref walk))
                    continue;
                departure.DepartureUT = walk.LastStoodUT;
                departure.CoastStartUT = double.NaN;
                Name(rec, body, ref departure);
                return true;
            }
            return false;
        }

        private static bool LeavesIn(Recording rec, ref Walk walk)
        {
            if (rec.TrackSections == null || rec.TrackSections.Count == 0)
                return LeavesIn(rec.Points, false, ref walk);
            for (int s = 0; s < rec.TrackSections.Count; s++)
            {
                TrackSection section = rec.TrackSections[s];
                bool onGround = section.environment == SegmentEnvironment.SurfaceMobile
                    || section.environment == SegmentEnvironment.SurfaceStationary;
                bool still = section.environment == SegmentEnvironment.SurfaceStationary;
                walk.StoodUntil(section.startUT);
                List<TrajectoryPoint> samples = OrbitSeedResolver.SelectAbsoluteFramesList(section, out _);
                if (samples == null || samples.Count == 0)
                {
                    // A stretch in flight with no place recorded: it is gone.
                    if (!onGround && section.endUT > walk.NowUT)
                        return true;
                    continue;
                }
                if (LeavesIn(samples, still, ref walk))
                    return true;
                if (still)
                    walk.StoodUntil(section.endUT);
            }
            return false;
        }

        private static bool LeavesIn(List<TrajectoryPoint> samples, bool still, ref Walk walk)
        {
            for (int i = 0; samples != null && i < samples.Count; i++)
                if (walk.Step(samples[i], still))
                    return true;
            return false;
        }

        // Where the flight that moves it ends.
        private static void Name(Recording rec, string body, ref ShipDeparture departure)
        {
            string end = ShipDepartureFinder.TerminalSurfaceBody(rec);
            departure.Destination = end;
            departure.Kind = end != null && !string.Equals(end, body, StringComparison.Ordinal) ? DepartureKind.OtherBody
                : rec.TerminalStateValue == TerminalState.Orbiting ? DepartureKind.Orbit
                : DepartureKind.OtherPlace;
        }
    }
}
