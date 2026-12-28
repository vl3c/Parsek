using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Whether the bent way between two recorded points leaves the first and reaches the second at the speeds that were recorded
    /// there. A coast is bent by gravity and the turning of the body, so nothing of the recorded speeds is in the way the game
    /// draws; in a burn their change is, but not how the game turns them.
    /// <para>A recorded speed is over the ground low down and in space higher up, in axes that stood at an angle about the pole
    /// nobody stored. That angle, and which of the two it is, are read here from up to <see cref="Reach"/> stretches before the
    /// two points and after them, never from the stretch between them or from the bent way.</para>
    /// All places turn with the body and have z along its pole.
    /// </summary>
    internal readonly struct ArcSpeeds
    {
        /// <summary>The larger of the differences at the two ends, and what is allowed, in m/s.</summary>
        internal readonly double Off, Allowed;
        /// <summary>How far, in metres, a way with speeds that are just allowed can lie from the right one in the middle.</summary>
        internal readonly double Open;
        internal bool Agree => Off <= Allowed;

        private const int Reach = 3;
        // Two physics ticks: a place and its speed are read up to one apart, and so is what the angle is read from. In a burn half
        // a tick of its push is what three pairs in four stay within.
        private const double TickSeconds = 0.04;
        // Places are good to about a centimetre at each end, of the stretch itself and of those beside it.
        private const double PlaceMeters = 0.04;
        // The bent way has one pull from end to end. Where the pull changes evenly by some amount the speed at the ends is off by a
        // twelfth of that times the seconds, and the angle, read from stretches with the same fault, by as much again.
        private const double PullShare = 1.0 / 6.0;
        // An engine does not push evenly: it starts, stops or is throttled between two points. Half of a bend would be off by a quarter.
        private const double BurnShare = 0.05;

        private ArcSpeeds(double off, double allowed, double seconds)
        {
            (Off, Allowed) = (off, allowed);
            // Between two fixed ends the way leaves the right one by a quarter of what its end speeds are off by, times the seconds.
            Open = allowed * seconds / 4.0;
        }

        /// <summary>The way from sample <paramref name="i"/> to the next, given as a place for each share of the time, against the
        /// recorded speeds; null where one of the two points has none, or no stretch beside them tells how the axes stood.</summary>
        internal static ArcSpeeds? Of(IReadOnlyList<TrajectoryPoint> samples, int i, bool burns, CelestialBody body, Func<float, Vector3d> way)
        {
            TrajectoryPoint a = samples[i], b = samples[i + 1];
            double seconds = b.ut - a.ut, spin = -body.angularVelocity.y;
            Vector3d Place(int n) => GhostExpectations.Fixed(samples[n], body.Radius);
            if (!Known(a) || !Known(b) || !(seconds > 0.0))
                return null;
            Vector3d from = Place(i), to = Place(i + 1), q1 = way(0.25f), q2 = way(0.5f), q3 = way(0.75f);
            // Exact for a way of the third order, which the game's is.
            Vector3d leaves = (from * -11.0 + q1 * 18.0 - q2 * 9.0 + q3 * 2.0) / (1.5 * seconds);
            Vector3d comes = (to * 11.0 - q3 * 18.0 + q2 * 9.0 - q1 * 2.0) / (1.5 * seconds);

            double best = double.PositiveInfinity, off = double.NaN;
            foreach (double turning in new[] { 0.0, spin })
            {
                // Over the ground (0), or in axes that stand still while the body turns.
                Vector3d Still(Vector3d v, double ut) => Turned(v, turning * (ut - a.ut));
                var beside = new List<(Vector3d Flown, Vector3d Said)>();
                double across = 0.0, along = 0.0;
                for (int n = Math.Max(0, i - Reach); n < Math.Min(samples.Count - 1, i + 1 + Reach); n++)
                {
                    TrajectoryPoint p = samples[n], q = samples[n + 1];
                    if (n == i || !(q.ut - p.ut > CoastArc.MinNeighbourGapSeconds) || p.bodyName != a.bodyName || q.bodyName != a.bodyName || !Known(p) || !Known(q))
                        continue;
                    Vector3d flown = (Still(Place(n + 1), q.ut) - Still(Place(n), p.ut)) / (q.ut - p.ut), said = (Speed(p) + Speed(q)) * 0.5;
                    beside.Add((flown, said));
                    across += said.x * flown.y - said.y * flown.x;
                    along += said.x * flown.x + said.y * flown.y;
                }
                if (beside.Count == 0)
                    return null;
                double angle = Math.Atan2(across, along);
                double[] misses = beside.Select(x => (Turned(x.Said, angle) - x.Flown).magnitude).OrderBy(m => m).ToArray();
                double miss = misses[misses.Length / 2];
                if (!(miss < best))
                    continue;
                best = miss;
                double At(TrajectoryPoint p, Vector3d at, Vector3d v)
                    => (Turned(Speed(p), angle) - Still(v + new Vector3d(-turning * at.y, turning * at.x, 0.0), p.ut)).magnitude;
                off = Math.Max(At(a, from, leaves), At(b, to, comes));
            }

            Vector3d chord = (to - from) / seconds;
            Vector3d first = Pull(body, spin, from, chord), last = Pull(body, spin, to, chord);
            // Nothing of the way itself may widen what is allowed.
            double most = Math.Max(first.magnitude, last.magnitude), change = burns ? (Speed(b) - Speed(a)).magnitude : 0.0;
            double allowed = TickSeconds * Math.Max(most, change / seconds) + PlaceMeters / seconds + PullShare * (last - first).magnitude * seconds + BurnShare * change;
            return new ArcSpeeds(off, allowed, seconds);
        }

        private static bool Known(TrajectoryPoint p) => p.velocity.sqrMagnitude > 0f;

        // Recorded with y along the pole.
        private static Vector3d Speed(TrajectoryPoint p) => new Vector3d(p.velocity.x, p.velocity.z, p.velocity.y);

        private static Vector3d Turned(Vector3d v, double angle)
        {
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            return new Vector3d(v.x * cos - v.y * sin, v.x * sin + v.y * cos, v.z);
        }

        // What pulls a coasting ship aside as seen from the turning body.
        private static Vector3d Pull(CelestialBody body, double spin, Vector3d at, Vector3d speed)
        {
            double r = at.magnitude;
            return at * (-body.gravParameter / (r * r * r)) + new Vector3d(speed.y, -speed.x, 0.0) * (2.0 * spin) + new Vector3d(at.x, at.y, 0.0) * (spin * spin);
        }
    }
}
