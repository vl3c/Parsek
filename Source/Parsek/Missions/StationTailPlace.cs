using System;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// Whether the real station or depot of a loop still is where the flight's recordings leave it, for one the flight
    /// records again later: moved away, its ghost is drawn between two visits; in its place the real one is seen there
    /// (docs/dev/route-and-loop-rules.md, "The ship is always drawn"). Judged when the loop is planned, so the ghost does not
    /// come and go while the player drives the depot. Pure.
    /// </summary>
    internal static class StationTailPlace
    {
        /// <summary>How far a depot on the ground may stand from its place: the same as for a supply route's
        /// (<c>RouteOrchestrator.SurfaceProximityRadiusMeters</c>, pinned equal by a test).</summary>
        internal const double MaxGroundMeters = 100.0;

        /// <summary>True when the real one was found somewhere else than at the end of <paramref name="last"/>, the flight's last
        /// recording of it. False for one that is not there at all, which the scenes see for themselves, and where the
        /// recording does not say.</summary>
        internal static bool IsElsewhere(Recording last, in StationLiveOrbit live, out string why)
        {
            why = null;
            if (last == null || !live.Found || string.IsNullOrEmpty(live.Elements.bodyName))
                return false;
            var ic = CultureInfo.InvariantCulture;
            if (last.TerminalPosition is SurfacePosition at && !string.IsNullOrEmpty(at.body))
            {
                if (!live.OnSurface || !string.Equals(at.body, live.Elements.bodyName, StringComparison.Ordinal))
                    why = (live.OnSurface ? "on " : "in space at ") + live.Elements.bodyName + ", left on " + at.body;
                else
                {
                    double metres = LaunchAreaGeometry.SurfaceDistanceMeters(at.latitude, at.longitude, live.Latitude, live.Longitude, live.BodyRadius);
                    if (metres > MaxGroundMeters)
                        why = metres.ToString("F0", ic) + " m from where it was left";
                }
                return why != null;
            }
            if (last.TerminalStateValue != TerminalState.Orbiting || string.IsNullOrEmpty(last.TerminalOrbitBody))
                return false;
            if (live.OnSurface || !string.Equals(last.TerminalOrbitBody, live.Elements.bodyName, StringComparison.Ordinal))
            {
                why = (live.OnSurface ? "on " : "at ") + live.Elements.bodyName + ", left in orbit round " + last.TerminalOrbitBody;
                return true;
            }
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(last.TerminalOrbitAsSegment(), live.BodyGravParameter, out TwoBodyOrbit orbit)
                || !(orbit.Eccentricity < 1.0))
                return false;
            var left = new StationMeetingPoint { BodyName = last.TerminalOrbitBody, UT = last.EndUT, HasVelocity = true };
            orbit.GetStateAtUT(last.EndUT, out left.Inertial, out left.InertialVelocity);
            // Its launch was looked up already.
            StationOrbitMatchResult match = StationOrbitMatch.Classify(left, null, live);
            if (match.Class == StationOrbitClass.Match)
                return false;
            why = match.Class + " miss=" + match.MissDistanceMeters.ToString("F0", ic) + "m speed="
                + match.SpeedDeltaMetersPerSecond.ToString("F2", ic) + "m/s";
            return true;
        }
    }
}
