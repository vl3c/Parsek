using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// What a trip between two bodies round the same one costs: the burns out of and into a low orbit, and the
    /// bend on the way. The cheaper of one flat path and of one that leaves in the plane of the launch body's orbit
    /// and bends a quarter lap before the target, which is where a small bend does the most: near half a lap the
    /// flat path has to cross the poles, and no ship is drawn on it. PURE.
    /// </summary>
    internal static class TripCost
    {
        /// <summary>What a trip costs at one end: from (or into) a circular orbit just over the ground of a
        /// body, given the speed relative to it far away. A flight aimed from a burn round the Sun starts at no
        /// body (<paramref name="mu"/> or <paramref name="radius"/> not positive): the change of speed itself.</summary>
        internal static double BurnMetersPerSecond(double vInfinity, double mu, double radius)
        {
            if (!(mu > 0.0) || !(radius > 0.0))
                return vInfinity;
            return Math.Sqrt(vInfinity * vInfinity + 2.0 * mu / radius) - Math.Sqrt(mu / radius);
        }

        /// <summary>One end of a trip, for <see cref="BurnMetersPerSecond"/>.</summary>
        internal struct End
        {
            public double Mu;
            public double Radius;
        }

        /// <summary>In m/s; positive infinity for no path. <paramref name="normal"/> is the unit normal of the launch
        /// body's orbit, on the side it goes round. With <paramref name="mustClose"/> a path that leaves the
        /// system counts as none, and without <paramref name="mayBend"/> only the flat path counts.
        /// Only paths that come in at the target where <paramref name="side"/> has them at <paramref name="arrivalUT"/> count.</summary>
        internal static double MetersPerSecond(ITransferSolver solver, double mu, Vector3d r1, Vector3d launchVel,
            Vector3d r2, Vector3d targetVel, double seconds, Vector3d normal, End launch, End target,
            bool prograde = true, bool mustClose = false, bool mayBend = true, ArrivalSide side = default, double arrivalUT = double.NaN)
        {
            double cheaper = double.PositiveInfinity;
            if (solver.Solve(mu, r1, r2, seconds, prograde, normal, out Vector3d v1, out Vector3d v2)
                && !(mustClose && IsOpen(mu, r1, v1)) && side.Meets(v2 - targetVel, arrivalUT))
                cheaper = Ends(v1 - launchVel, v2 - targetVel, launch, target);

            double up = Vector3d.Dot(r2, normal), distance = r2.magnitude;
            double lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, up / distance)));
            if (!prograde || !mayBend || Math.Abs(lat) < 1e-6)
                return Finite(cheaper);
            Vector3d inPlane = (r2 - normal * up).normalized, along = Vector3d.Cross(normal, inPlane);
            if (solver.Solve(mu, r1, inPlane * distance, seconds, true, normal, out v1, out v2)
                && !(mustClose && IsOpen(mu, r1, v1))
                && BendsAfter(r1, -along, normal))
            {
                Vector3d bent = r2 * (Vector3d.Dot(v2, inPlane) / distance) + along * Vector3d.Dot(v2, along);
                double bend = 2.0 * Math.Sin(0.5 * Math.Abs(lat)) * SpeedTowards(mu, r1, v1, -along);
                if (side.Meets(bent - targetVel, arrivalUT))
                    cheaper = Math.Min(cheaper, Ends(v1 - launchVel, bent - targetVel, launch, target) + bend);
            }
            return Finite(cheaper);
        }

        private static double Ends(Vector3d leaving, Vector3d arriving, End launch, End target)
            => BurnMetersPerSecond(leaving.magnitude, launch.Mu, launch.Radius)
                + BurnMetersPerSecond(arriving.magnitude, target.Mu, target.Radius);

        private static double Finite(double cost) => double.IsNaN(cost) ? double.PositiveInfinity : cost;

        private static bool IsOpen(double mu, Vector3d r, Vector3d v) => 0.5 * v.sqrMagnitude - mu / r.magnitude >= 0.0;

        // The quarter lap before the target is on the way only when the arc is longer than that.
        private static bool BendsAfter(Vector3d r1, Vector3d hinge, Vector3d normal)
        {
            double sweep = Math.Atan2(Vector3d.Dot(Vector3d.Cross(r1, hinge), normal), Vector3d.Dot(r1, hinge));
            return (sweep < 0.0 ? sweep + 2.0 * Math.PI : sweep) < 1.5 * Math.PI;
        }

        // How fast the ship is where its orbit passes the given direction.
        private static double SpeedTowards(double mu, Vector3d r, Vector3d v, Vector3d direction)
        {
            Vector3d h = Vector3d.Cross(r, v);
            Vector3d ecc = Vector3d.Cross(v, h) / mu - r.normalized;
            double there = h.sqrMagnitude / mu / (1.0 + Vector3d.Dot(ecc, direction));
            return Math.Sqrt(Math.Max(0.0, v.sqrMagnitude + 2.0 * mu * (1.0 / there - 1.0 / r.magnitude)));
        }
    }
}
