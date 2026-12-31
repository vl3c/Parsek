using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What a rival's flight left behind (design 7.7): the craft on its last orbit or at its last place on
    /// the ground, from the flight's end until the date the rival's own game gives. Everything of it is in
    /// the header, so the map shows it with no file of the flight opened. Pure.
    /// </summary>
    internal static class RivalLeftover
    {
        /// <summary>The end of one that still stands: far past every calendar, and a number like any other
        /// for whoever counts with a flight's end.</summary>
        internal const double OpenEndUT = 1e12;

        /// <summary>How far from a craft on a launch site the rest of its mission may end and still keep it in view.</summary>
        internal const double BesideMeters = 2500.0;
        /// <summary>How long at most it is kept so: nothing parks there (owner, 2026-11-14).</summary>
        internal const double MostSecondsBeside = 3600.0;

        internal const string DroppedEnding = "ending";
        internal const string DroppedNoPlace = "no-place";
        internal const string DroppedOrbit = "orbit";
        internal const string DroppedLaunchArea = "launch-area";
        internal const string DroppedOver = "over";

        /// <summary>
        /// Puts the leftover of the rival's row into the header, or says why there is none. The flight itself
        /// is played either way.
        /// </summary>
        /// <param name="mission">The flights of the header's own mission; null for none known.</param>
        internal static bool TryAdd(ref RivalFlightHeader header, StandingLeftover row,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, out string dropped, IReadOnlyList<RivalFlightHeader> mission = null)
        {
            dropped = null;
            if (!header.Playable || header.IsDebris || !LeavesACraft(header.TerminalStateValue))
            {
                dropped = DroppedEnding;
                return false;
            }
            double until = Math.Min(row.UntilUT ?? OpenEndUT, OpenEndUT);
            if (StandsOnGround(header))
            {
                var place = header.EndPlace;
                if (!place.HasValue)
                    dropped = DroppedNoPlace;
                else if (SiteTable.IsInLaunchArea(place.Value.body, place.Value.latitude, place.Value.longitude))
                {
                    double beside = LastBesideUT(header, bodies(place.Value.body)?.Rotation.Radius ?? 0.0, mission);
                    if (beside > header.EndUT)
                        until = Math.Min(until, beside);
                    else
                        dropped = DroppedLaunchArea;
                }
            }
            else
                dropped = CutToOrbit(header, bodies, ref until);
            if (dropped == null && !(until > header.EndUT))
                dropped = DroppedOver;
            if (dropped != null)
                return false;
            header.LeftoverUntilUT = until;
            header.LeftoverLost = row.Lost;
            VesselType type;
            // A name alone: the parser takes numbers and lists too.
            if (!string.IsNullOrEmpty(row.TypeName) && char.IsLetter(row.TypeName[0]) && Enum.TryParse(row.TypeName, out type)
                && IsCraft(type))
                header.LeftoverType = type;
            return true;
        }

        // Why there is no orbit to stay on; null, with the date it leaves the body at the latest, when there is one.
        private static string CutToOrbit(RivalFlightHeader header, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, ref double until)
        {
            if (string.IsNullOrEmpty(header.TerminalOrbitBody))
                return DroppedNoPlace;
            UnrecordedCoastBridge.BridgeBody? body = bodies(header.TerminalOrbitBody);
            double mu = body?.Rotation.GravParameter ?? 0.0;
            until = Math.Min(until, LeavesBodyUT(OrbitOf(header, header.EndUT, until), mu, body?.SphereOfInfluence ?? 0.0));
            return until > header.EndUT && !StockOrbitLimits.CanSolve(OrbitOf(header, header.EndUT, until), mu) ? DroppedOrbit : null;
        }

        /// <summary>
        /// Up to when a ship that flies again and again can be drawn where its recording left it, until its loop
        /// takes it away. Nothing is parked, so a launch site is a place like any other. The flight's own end for
        /// a ship that nobody can say this of.
        /// </summary>
        internal static double DrawnOnUntilUT(RivalFlightHeader header, double untilUT, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            if (!(untilUT > header.EndUT) || !LeavesACraft(header.TerminalStateValue))
                return header.EndUT;
            if (StandsOnGround(header))
                return header.EndPlace.HasValue ? untilUT : header.EndUT;
            return CutToOrbit(header, bodies, ref untilUT) == null ? Math.Max(untilUT, header.EndUT) : header.EndUT;
        }

        /// <summary>
        /// When the last of the mission's flights is over that were under way as the craft's own ended and that
        /// end near it on the ground: a pilot who climbed out walks beside his ship, whose recording is cut ten
        /// seconds after its last event. A tower is not kept by the rocket that flew away. The craft's own end
        /// for none.
        /// </summary>
        private static double LastBesideUT(RivalFlightHeader header, double radius, IReadOnlyList<RivalFlightHeader> mission)
        {
            double last = header.EndUT;
            if (mission == null || !(radius > 0.0))
                return last;
            var at = header.EndPlace.Value;
            foreach (RivalFlightHeader other in mission)
            {
                var end = other.EndPlace;
                if (other.Playable && !other.IsDebris && other.StartUT <= header.EndUT && other.EndUT > last && StandsOnGround(other)
                    && end.HasValue && end.Value.body == at.body
                    && LaunchAreaGeometry.SurfaceDistanceMeters(end.Value.latitude, end.Value.longitude, at.latitude, at.longitude, radius) < BesideMeters)
                    last = other.EndUT;
            }
            return Math.Min(last, header.EndUT + MostSecondsBeside);
        }

        private static bool IsCraft(VesselType type)
            => type == VesselType.Probe || type == VesselType.Relay || type == VesselType.Rover || type == VesselType.Lander
                || type == VesselType.Ship || type == VesselType.Plane || type == VesselType.Station || type == VesselType.Base;

        // The rival's game decides what stands; an ending that leaves nothing is refused all the same. One in
        // flight is a craft on its way out of a body's reach.
        private static bool LeavesACraft(TerminalState? end)
            => !end.HasValue || end == TerminalState.Orbiting || end == TerminalState.SubOrbital
                || end == TerminalState.Landed || end == TerminalState.Splashed;

        internal static bool StandsOnGround(RivalFlightHeader header)
            => header.TerminalStateValue == TerminalState.Landed || header.TerminalStateValue == TerminalState.Splashed
                || !header.TerminalStateValue.HasValue && header.EndPlace.HasValue;

        internal static OrbitSegment OrbitOf(RivalFlightHeader header, double startUT, double endUT)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                bodyName = header.TerminalOrbitBody,
                semiMajorAxis = header.TerminalOrbitSemiMajorAxis,
                eccentricity = header.TerminalOrbitEccentricity,
                inclination = header.TerminalOrbitInclination,
                longitudeOfAscendingNode = header.TerminalOrbitLAN,
                argumentOfPeriapsis = header.TerminalOrbitArgumentOfPeriapsis,
                meanAnomalyAtEpoch = header.TerminalOrbitMeanAnomalyAtEpoch,
                epoch = header.TerminalOrbitEpoch,
            };
        }

        /// <summary>
        /// When a craft on the orbit crosses the edge of the body's sphere of influence on its way out, the
        /// first time after the orbit's start; infinity when it never does, minus infinity when it is outside
        /// already. Where it goes from there no orbit of the file says.
        /// </summary>
        internal static double LeavesBodyUT(OrbitSegment orbit, double gravParameter, double sphereOfInfluence)
        {
            double e = orbit.eccentricity;
            double a = orbit.semiMajorAxis;
            if (!(gravParameter > 0.0) || !(sphereOfInfluence > 0.0) || double.IsInfinity(sphereOfInfluence)
                || e < 1.0 && a * (1.0 + e) <= sphereOfInfluence)
                return double.PositiveInfinity;
            double meanMotion = Math.Sqrt(gravParameter / Math.Abs(a * a * a));
            // r = a (1 - e cos E), and a (1 - e cosh H) for an open orbit.
            double anomaly = (1.0 - sphereOfInfluence / a) / e;
            double meanAtEdge;
            if (e < 1.0)
            {
                if (anomaly >= 1.0)
                    return double.NegativeInfinity;
                double eccentric = Math.Acos(anomaly);
                meanAtEdge = eccentric - e * Math.Sin(eccentric);
            }
            else
            {
                if (anomaly <= 1.0)
                    return double.NegativeInfinity;
                double hyperbolic = Math.Log(anomaly + Math.Sqrt(anomaly * anomaly - 1.0));
                meanAtEdge = e * Math.Sinh(hyperbolic) - hyperbolic;
            }
            double now = orbit.meanAnomalyAtEpoch + meanMotion * (orbit.startUT - orbit.epoch);
            if (e >= 1.0)
                return now >= meanAtEdge ? double.NegativeInfinity : orbit.startUT + (meanAtEdge - now) / meanMotion;
            // Inside while the mean anomaly is within its value at the edge of the low point.
            double turn = 2.0 * Math.PI;
            now -= turn * Math.Round(now / turn);
            return Math.Abs(now) >= meanAtEdge ? double.NegativeInfinity : orbit.startUT + (meanAtEdge - now) / meanMotion;
        }
    }
}
