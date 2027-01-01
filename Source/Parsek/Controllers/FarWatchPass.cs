using System;

namespace Parsek
{
    /// <summary>
    /// Whether a far-watched ghost that came within the hand-back distance of the player's ship only
    /// passes it (design-far-watch.md 8.4). Handing it back would give the view to the ship and take it
    /// again seconds later, on every orbit over the launch site. Pure.
    /// </summary>
    internal static class FarWatchPass
    {
        /// <summary>How far ahead a pass must be over, game seconds. A low orbit of the Mun leaves a base's range in about 11 minutes.</summary>
        internal const double LookAheadSeconds = 1200.0;
        private const double StepSeconds = 10.0;
        /// <summary>A ghost that comes closer than this is handed back all the same: the drone flies beside it,
        /// and stock would load the player's ship around the drone.</summary>
        internal const double MinPassDistanceMeters = 30_000.0;

        /// <summary>
        /// True when the ghost, coasting on from here above <paramref name="airTopRadius"/>, is
        /// <see cref="FarWatchDecisions.TakeoverDistanceMeters"/> from the ship again within
        /// <see cref="LookAheadSeconds"/> and never nearer than <see cref="MinPassDistanceMeters"/> on the way.
        /// Positions are body-relative and velocities inertial, all in the same world axes. A ship on the ground
        /// (<paramref name="shipOnGround"/>) turns with the body (the cross-product convention of
        /// <see cref="FarWatchConicMath.RotateAbout"/>), any other coasts on its own orbit. A path that cannot
        /// be computed is no pass.
        /// </summary>
        internal static bool Passes(Vector3d ghostPos, Vector3d ghostVel, Vector3d shipPos, Vector3d shipVel,
            bool shipOnGround, Vector3d bodyAngularVelocity, double mu, double airTopRadius,
            out double closestMeters, out double awaySeconds)
        {
            closestMeters = double.NaN;
            awaySeconds = double.NaN;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreate(ghostPos, ghostVel, mu, 0.0, out var ghost))
                return false;
            var ship = default(BallisticExtrapolator.TwoBodyOrbit);
            if (!shipOnGround && !BallisticExtrapolator.TwoBodyOrbit.TryCreate(shipPos, shipVel, mu, 0.0, out ship))
                return false;
            double turnRate = bodyAngularVelocity.magnitude;
            double closest = double.MaxValue;
            for (double t = 0.0; t <= LookAheadSeconds; t += StepSeconds)
            {
                ghost.GetStateAtUT(t, out Vector3d g, out _);
                Vector3d s;
                if (shipOnGround)
                    s = FarWatchConicMath.RotateAbout(shipPos, bodyAngularVelocity, turnRate * t);
                else
                    ship.GetStateAtUT(t, out s, out _);
                double distance = (g - s).magnitude;
                if (!(g.magnitude > airTopRadius) || !(distance >= MinPassDistanceMeters))
                    return false;
                closest = Math.Min(closest, distance);
                if (distance >= FarWatchDecisions.TakeoverDistanceMeters)
                {
                    closestMeters = closest;
                    awaySeconds = t;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The mirror case: the ghost stands on the ground and turns with the body, and the player's ship
        /// coasts past it. True when the ship is <see cref="FarWatchGroundView.EnterDistanceMeters"/> away
        /// again within <see cref="LookAheadSeconds"/> and never nearer than
        /// <see cref="FarWatchGroundView.MinStandingPassMeters"/> nor at or under <paramref name="airTopRadius"/>
        /// on the way. Axes as in <see cref="Passes"/>.
        /// </summary>
        internal static bool ShipPassesStandingGhost(Vector3d ghostPos, Vector3d shipPos, Vector3d shipVel,
            Vector3d bodyAngularVelocity, double mu, double airTopRadius, out double closestMeters, out double awaySeconds)
        {
            closestMeters = double.NaN;
            awaySeconds = double.NaN;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreate(shipPos, shipVel, mu, 0.0, out var ship))
                return false;
            double turnRate = bodyAngularVelocity.magnitude;
            double closest = double.MaxValue;
            for (double t = 0.0; t <= LookAheadSeconds; t += StepSeconds)
            {
                ship.GetStateAtUT(t, out Vector3d s, out _);
                double distance = (FarWatchConicMath.RotateAbout(ghostPos, bodyAngularVelocity, turnRate * t) - s).magnitude;
                if (!(s.magnitude > airTopRadius) || !(distance >= FarWatchGroundView.MinStandingPassMeters))
                    return false;
                closest = Math.Min(closest, distance);
                if (distance >= FarWatchGroundView.EnterDistanceMeters)
                {
                    closestMeters = closest;
                    awaySeconds = t;
                    return true;
                }
            }
            return false;
        }
    }
}
