using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// A made-up flight from a planet to one of its moons, and back when asked, on orbits that hold
    /// together: every coast starts and ends where the one beside it does. The moon stands where
    /// <see cref="MoonSystemBodies"/> has it. Burns take no time, and a landing or a climb is a few samples
    /// on one spot of the ground.
    /// </summary>
    internal sealed class MoonFlight
    {
        public string Moon;
        public double LaunchUT = 5000.0;
        /// <summary>The flight starts on the planet's ground; else in low orbit.</summary>
        public bool FromGround = true;
        /// <summary>It lands on the moon; else it stays in low orbit there.</summary>
        public bool Lands = true;
        public bool ComesBack;
        /// <summary>The way back ends on the planet's ground; else in low orbit.</summary>
        public bool LandsHome = true;
        /// <summary>It leaves the moon into a high orbit round the planet, and burns home this long after the moon's edge; 0 for
        /// a ship that leaves the moon straight for home.</summary>
        public double BurnsAfterSeconds;
        /// <summary>A few samples of the coast there, as a recording holds after a time at normal speed.</summary>
        public bool SampledOnTheWay = true;
        public uint Pid = 4242u;
        public string Id = "flight";

        /// <summary>When the ship leaves low orbit, when it passes the moon's edge, and when it is down there.</summary>
        public double LeaveUT { get; private set; }
        public double EdgeUT { get; private set; }
        public double DownUT { get; private set; }

        private const double TransferAngle = 150.0 * Math.PI / 180.0;

        private readonly MoonSystemBodies bodies;
        private readonly Recording rec = new Recording();
        private double now;

        internal MoonFlight(MoonSystemBodies bodies, string moon)
        {
            this.bodies = bodies;
            Moon = moon;
        }

        private MoonSystemBodies.Body Planet => bodies[bodies.ReferenceBodyName(Moon)];

        private void MoonAt(double ut, out Vector3d position, out Vector3d velocity)
        {
            StationLiveOrbit o = bodies.ReadBodyOrbit(Moon);
            TwoBodyOrbit.TryCreateFromSegmentStoredFrame(o.Elements, o.BodyGravParameter, out TwoBodyOrbit orbit);
            orbit.GetStateAtUT(ut, out position, out velocity);
        }

        internal Recording Build()
        {
            MoonSystemBodies.Body planet = Planet, moon = bodies[Moon];
            rec.RecordingId = Id;
            rec.VesselName = "Moon ship " + Id;
            rec.VesselPersistentId = Pid;
            now = LaunchUT;
            if (FromGround)
                Ground(planet, 12.0, 250.0);

            // Low orbit until the moon stands the transfer angle ahead of where it is reached.
            double low = planet.Radius * 1.2, coast = CoastSeconds(planet, moon);
            var parking = Circle(planet, low, now, 0.3);
            double lap = parking.Period, leave = now, best = double.PositiveInfinity;
            for (int i = 1; i <= 720; i++)
            {
                double ut = now + 600.0 + i * lap / 720.0;
                MoonAt(ut + coast, out Vector3d m, out _);
                Vector3d p = parking.GetPositionAtUT(ut);
                double off = Math.Abs(Math.IEEERemainder(Math.Atan2(m.y, m.x) - Math.Atan2(p.y, p.x) - TransferAngle, 2.0 * Math.PI));
                if (off < best)
                {
                    best = off;
                    leave = ut;
                }
            }
            Coast(parking, planet, now, leave, 0);

            double edge = leave + coast;
            LeaveUT = leave;
            EdgeUT = edge;
            MoonAt(edge, out Vector3d at, out Vector3d moving);
            Vector3d from = parking.GetPositionAtUT(leave);
            if (!TryEdge(planet, moon, from, at, moving, coast, true, out Vector3d side, out Vector3d leaving, out Vector3d arriving))
                throw new InvalidOperationException("no way to " + Moon);
            Coast(Orbit(from, leaving, planet, leave), planet, leave, edge, SampledOnTheWay ? 5 : 0);
            TwoBodyOrbit inbound = Orbit(side, arriving - moving, moon, edge);
            double down = Nearest(inbound, moon, edge, 1.0);
            Coast(inbound, moon, edge, down, 0);
            DownUT = down;

            // Down there, then up again to leave towards the planet.
            double stay = ComesBack ? 0.13 * bodies.OrbitPeriod(Moon) : 3000.0;
            TwoBodyOrbit outbound = default, before = default, home = default;
            double exit = 0.0, up = down + stay, end = 0.0;
            if (ComesBack)
            {
                exit = up + (down - edge);
                MoonAt(exit, out at, out moving);
                double angle = Math.Atan2(at.y, at.x) + TransferAngle;
                var landing = new Vector3d(low * Math.Cos(angle), low * Math.Sin(angle), 0.0);
                Vector3d high = landing.normalized * (0.6 * moon.Sma);
                bool burnsLater = BurnsAfterSeconds > 0.0;
                if (!TryEdge(planet, moon, burnsLater ? high : landing, at, moving, burnsLater ? HalfLap(planet, high.magnitude, moon) : coast, false, out side, out leaving, out arriving))
                    throw new InvalidOperationException("no way back from " + Moon);
                outbound = Orbit(side, leaving - moving, moon, exit);
                home = Orbit(at + side, leaving, planet, exit);
                up = Nearest(outbound, moon, exit, -1.0);
                end = exit + coast;
                if (burnsLater)
                {
                    before = home;
                    Vector3d there = before.GetPositionAtUT(exit + BurnsAfterSeconds);
                    if (!UvLambert.Solve(planet.GravParameter, there, landing, coast - BurnsAfterSeconds, true, new Vector3d(0.0, 0.0, 1.0),
                            out Vector3d burned, out _))
                        throw new InvalidOperationException("no way home from beside " + Moon);
                    home = Orbit(there, burned, planet, exit + BurnsAfterSeconds);
                }
            }
            if (Lands)
                Ground(moon, -33.0, up - down);
            else
                Coast(Circle(moon, 2.0 * moon.Radius, now, 0.0), moon, down, up, 0);
            if (ComesBack)
            {
                Coast(outbound, moon, up, exit, 0);
                if (BurnsAfterSeconds > 0.0)
                    Coast(before, planet, exit, exit + BurnsAfterSeconds, SampledOnTheWay ? 5 : 0);
                Coast(home, planet, exit + BurnsAfterSeconds, end, 0);
                if (LandsHome)
                    Ground(planet, 70.0, 300.0);
                else
                    Coast(Circle(planet, low, now, 1.0), planet, now, now + lap, 0);
            }
            rec.ExplicitStartUT = LaunchUT;
            rec.ExplicitEndUT = now;
            rec.TerminalStateValue = (ComesBack ? LandsHome : Lands) ? TerminalState.Landed : TerminalState.Orbiting;
            rec.EndpointBodyName = ComesBack ? planet.Name : Moon;
            return rec;
        }

        /// <summary>What <paramref name="ship"/> flew from one instant to another, as another ship's
        /// recording. A cut goes through coasts only.</summary>
        internal static Recording Part(Recording ship, string id, uint pid, double fromUT, double toUT)
        {
            var part = new Recording
            {
                RecordingId = id, VesselName = "Moon ship " + id, VesselPersistentId = pid,
                ExplicitStartUT = fromUT, ExplicitEndUT = toUT,
                TerminalStateValue = toUT < ship.EndUT ? TerminalState.Orbiting : ship.TerminalStateValue,
                EndpointBodyName = ship.EndpointBodyName,
            };
            OrbitSegment Cut(OrbitSegment s)
            {
                s.startUT = Math.Max(s.startUT, fromUT);
                s.endUT = Math.Min(s.endUT, toUT);
                return s;
            }
            foreach (OrbitSegment recorded in ship.OrbitSegments)
                if (Cut(recorded) is OrbitSegment s && s.endUT > s.startUT)
                    part.OrbitSegments.Add(s);
            foreach (TrackSection recorded in ship.TrackSections)
            {
                TrackSection section = recorded;
                section.startUT = Math.Max(section.startUT, fromUT);
                section.endUT = Math.Min(section.endUT, toUT);
                if (section.endUT <= section.startUT)
                    continue;
                section.checkpoints = section.checkpoints.ConvertAll(Cut);
                part.TrackSections.Add(section);
                part.Points.AddRange(section.frames);
            }
            return part;
        }

        private static double CoastSeconds(MoonSystemBodies.Body planet, MoonSystemBodies.Body moon)
            => HalfLap(planet, planet.Radius * 1.2, moon);

        private static double HalfLap(MoonSystemBodies.Body planet, double lowRadius, MoonSystemBodies.Body moon)
        {
            double a = (lowRadius + moon.Sma) / 2.0;
            return Math.PI * Math.Sqrt(a * a * a / planet.GravParameter) * 0.92;
        }

        // Where on the moon's edge the ship passes, for a coast that goes in (or out) there and comes low
        // over the moon.
        private static bool TryEdge(
            MoonSystemBodies.Body planet, MoonSystemBodies.Body moon, Vector3d low, Vector3d moonAt, Vector3d moonMoving,
            double seconds, bool inward, out Vector3d side, out Vector3d leaving, out Vector3d arriving)
        {
            side = leaving = arriving = default;
            double bestLow = double.PositiveInfinity;
            Vector3d plane = Vector3d.Cross(moonAt, moonMoving).normalized;
            Vector3d ahead = moonMoving.normalized;
            for (int i = 0; i < 360; i++)
            {
                double a = i * Math.PI / 180.0;
                Vector3d d = moon.SoiRadius * (Math.Cos(a) * ahead + Math.Sin(a) * Vector3d.Cross(plane, ahead));
                Vector3d edge = moonAt + d;
                if (!UvLambert.Solve(planet.GravParameter, inward ? low : edge, inward ? edge : low, seconds, true,
                        new Vector3d(0.0, 0.0, 1.0), out Vector3d v1, out Vector3d v2))
                    continue;
                Vector3d relative = (inward ? v2 : v1) - moonMoving;
                if ((Vector3d.Dot(relative, d) < 0.0) != inward
                    || !TwoBodyOrbit.TryCreate(d, relative, moon.GravParameter, 0.0, out TwoBodyOrbit orbit))
                    continue;
                double nearest = orbit.SemiMajorAxis * (1.0 - orbit.Eccentricity);
                if (nearest >= bestLow)
                    continue;
                bestLow = nearest;
                side = d;
                leaving = v1;
                arriving = v2;
            }
            return !double.IsInfinity(bestLow);
        }

        // When the ship on this orbit is lowest over the moon, or down at 1.5 radii: forward or back from
        // the edge.
        private static double Nearest(TwoBodyOrbit orbit, MoonSystemBodies.Body moon, double edgeUT, double direction)
        {
            double speed = 0.0;
            orbit.GetStateAtUT(edgeUT, out _, out Vector3d v);
            speed = v.magnitude;
            double step = direction * moon.SoiRadius / speed / 400.0, ut = edgeUT, last = double.PositiveInfinity;
            for (int i = 0; i < 4000; i++)
            {
                double r = orbit.GetPositionAtUT(ut + step).magnitude;
                if (r >= last || r < 1.5 * moon.Radius)
                    return ut;
                last = r;
                ut += step;
            }
            return ut;
        }

        private static TwoBodyOrbit Orbit(Vector3d position, Vector3d velocity, MoonSystemBodies.Body body, double ut)
            => TwoBodyOrbit.TryCreate(position, velocity, body.GravParameter, ut, out TwoBodyOrbit orbit)
                ? orbit : throw new InvalidOperationException("no orbit round " + body.Name);

        private static TwoBodyOrbit Circle(MoonSystemBodies.Body body, double radius, double ut, double angle)
        {
            double v = Math.Sqrt(body.GravParameter / radius);
            return Orbit(new Vector3d(radius * Math.Cos(angle), radius * Math.Sin(angle), 0.0),
                new Vector3d(-v * Math.Sin(angle), v * Math.Cos(angle), 0.01), body, ut);
        }

        private void Coast(TwoBodyOrbit orbit, MoonSystemBodies.Body body, double from, double to, int samples)
        {
            OrbitSegment segment = BallisticExtrapolator.CreateSegmentStoredFrame(orbit, body.Name, from, to);
            rec.OrbitSegments.Add(segment);
            now = to;
            if (samples == 0)
            {
                Section(from, to, ReferenceFrame.OrbitalCheckpoint, SegmentEnvironment.ExoBallistic, null, segment);
                return;
            }
            // The middle tenth at normal speed.
            double a = from + 0.45 * (to - from), b = from + 0.55 * (to - from);
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < samples; i++)
            {
                double ut = a + (b - a) * i / (samples - 1);
                TrajectoryMath.BoundaryFrame.BodyRotation spin = bodies.BodyRotationOf(body.Name).Value;
                TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                    orbit.GetPositionAtUT(ut), spin, ut, out double lat, out double lon, out double alt);
                frames.Add(new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = body.Name,
                    rotation = UnityEngine.Quaternion.identity, recordedGroundClearance = double.NaN });
            }
            Section(from, a, ReferenceFrame.OrbitalCheckpoint, SegmentEnvironment.ExoBallistic, null, segment);
            Section(a, b, ReferenceFrame.Absolute, SegmentEnvironment.ExoBallistic, frames, segment);
            Section(b, to, ReferenceFrame.OrbitalCheckpoint, SegmentEnvironment.ExoBallistic, null, segment);
        }

        private void Ground(MoonSystemBodies.Body body, double longitude, double seconds)
        {
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 5; i++)
                frames.Add(new TrajectoryPoint { ut = now + seconds * i / 5.0, latitude = 0.5, longitude = longitude, altitude = 70.0,
                    bodyName = body.Name, rotation = UnityEngine.Quaternion.identity, recordedGroundClearance = double.NaN });
            Section(now, now + seconds, ReferenceFrame.Absolute, SegmentEnvironment.SurfaceStationary, frames, default);
            now += seconds;
        }

        private void Section(double from, double to, ReferenceFrame frame, SegmentEnvironment environment,
            List<TrajectoryPoint> frames, OrbitSegment segment)
        {
            var section = new TrackSection
            {
                startUT = from, endUT = to, referenceFrame = frame, environment = environment,
                frames = frames ?? new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(),
            };
            if (frame == ReferenceFrame.OrbitalCheckpoint)
            {
                segment.startUT = from;
                segment.endUT = to;
                section.checkpoints.Add(segment);
            }
            rec.TrackSections.Add(section);
            if (frames != null)
                rec.Points.AddRange(frames);
        }
    }
}
