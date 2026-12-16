using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ghost under thrust follows the curve of its recorded velocity change (ThrustCurve, todo
    /// GHOST-BURN-CHORD-DIP), through the same gate and the same readers as a coast.
    /// </summary>
    public partial class CoastArcTests
    {
        private const double Omega = 2.0 * Math.PI / MunPeriod;
        private const int StepsPerSecond = 200;
        private static Vector3d[] burnPositions;
        private static Vector3d[] burnVelocities;

        // --- the burn: 12 m/s2 for 60 s, integrated in inertial space, no code under test ---

        private static void BurnState(double ut, out Vector3d position, out Vector3d velocity)
        {
            if (burnPositions == null)
            {
                int count = 60 * StepsPerSecond + 1;
                var x = new Vector3d[count];
                var v = new Vector3d[count];
                var thrust = new Vector3d(-3.0, 4.0, 10.9);
                Func<Vector3d, Vector3d> accel = p => p * (-MunMu / Math.Pow(p.magnitude, 3)) + thrust;
                x[0] = new Vector3d(OrbitRadius, 0.0, 0.0);
                v[0] = new Vector3d(0.0, 180.0, 500.0);
                const double h = 1.0 / StepsPerSecond;
                for (int i = 1; i < count; i++)
                {
                    Vector3d half = v[i - 1] + accel(x[i - 1]) * (0.5 * h);
                    x[i] = x[i - 1] + half * h;
                    v[i] = half + accel(x[i]) * (0.5 * h);
                }
                burnVelocities = v;
                burnPositions = x;
            }
            int at = (int)Math.Round((ut - Start) * StepsPerSecond);
            position = burnPositions[at];
            velocity = burnVelocities[at];
        }

        private static Vector3d Yaw(Vector3d v, double radians)
        {
            double c = Math.Cos(radians), s = Math.Sin(radians);
            return new Vector3d(c * v.x - s * v.z, v.y, s * v.x + c * v.z);
        }

        /// <summary>
        /// A sample of the burn as a recorder stores it: a place on the turning body, and a velocity
        /// over the surface or inertial, in world axes that stood elsewhere that day.
        /// </summary>
        private static TrajectoryPoint BurnSample(double ut, double lift, bool inertialVelocity, double axes)
        {
            BurnState(ut, out Vector3d x, out Vector3d v);
            x = x + x.normalized * lift;
            double turned = Omega * (ut - Start);
            Vector3d onBody = Yaw(x, -turned);
            // Over the surface the axes turn with the body; inertial ones stand still.
            Vector3d stored = inertialVelocity
                ? Yaw(v, axes)
                : Yaw(Yaw(v, -turned) - Vector3d.Cross(Mun.AngularVelocity, onBody), axes);
            return new TrajectoryPoint
            {
                ut = ut,
                bodyName = "Mun",
                latitude = Math.Asin(onBody.y / onBody.magnitude) * 180.0 / Math.PI,
                longitude = Math.Atan2(onBody.z, onBody.x) * 180.0 / Math.PI,
                altitude = onBody.magnitude - MunRadius,
                rotation = Quaternion.identity,
                velocity = (Vector3)stored,
            };
        }

        private static TrajectoryPoint OnBurn(double ut, double lift)
        {
            return BurnSample(ut, lift, inertialVelocity: true, axes: 2.1);
        }

        private static List<TrajectoryPoint> Burn(bool inertialVelocity = true, double axes = 2.1, int count = 8)
        {
            return Enumerable.Range(0, count)
                .Select(i => BurnSample(Start + i * Step, 0.0, inertialVelocity, axes)).ToList();
        }

        private static CoastArcScope BurnScope(List<TrajectoryPoint> frames)
        {
            return CoastArcScope.ForSection(Section(frames, SegmentEnvironment.ExoPropulsive));
        }

        private static Vector3d ThrustPosition(List<TrajectoryPoint> frames, int i, float t)
        {
            Assert.True(CoastArc.TryEvaluate(PairCurve.Thrust, World(frames[i]), World(frames[i + 1]),
                frames[i].velocity, frames[i + 1].velocity, frames[i + 1].ut - frames[i].ut, t, Mun,
                out Vector3d pos));
            return pos;
        }

        [Theory]
        [InlineData(true, 0.0)]
        [InlineData(true, 2.1)]
        [InlineData(true, -1.3)]
        [InlineData(false, 0.0)]
        [InlineData(false, 2.9)]
        [InlineData(false, -2.2)]
        public void Burn_LineDipsThirteenMetres_CurveStaysWithinCentimetres_WhateverAxesItWasStoredIn(
            bool inertialVelocity, double axes)
        {
            List<TrajectoryPoint> frames = Burn(inertialVelocity, axes);
            double worstLine = 0.0, worstCurve = 0.0;
            for (int i = 0; i < frames.Count - 1; i++)
            {
                Assert.True(Gate(frames, i, BurnScope(frames), out string reason), reason);
                Assert.Equal("thrust", reason);
                for (float t = 0f; t <= 1f; t += 0.125f)
                {
                    Vector3d truth = World(OnBurn(frames[i].ut + t * Step, 0.0));
                    worstLine = Math.Max(worstLine,
                        (Vector3d.Lerp(World(frames[i]), World(frames[i + 1]), t) - truth).magnitude);
                    worstCurve = Math.Max(worstCurve, (ThrustPosition(frames, i, t) - truth).magnitude);
                }
                Assert.Equal(0.0, (ThrustPosition(frames, i, 0f) - World(frames[i])).magnitude, 9);
                Assert.Equal(0.0, (ThrustPosition(frames, i, 1f) - World(frames[i + 1])).magnitude, 9);
            }
            Assert.InRange(worstLine, 12.0, 15.0);
            Assert.InRange(worstCurve, 0.0, 0.03);
        }

        [Fact]
        public void BurnToCoast_TheCurvesMeetWithoutAKink()
        {
            // Speed jump at a sample, from the positions drawn one frame either side of it.
            List<TrajectoryPoint> frames = Burn();
            const float frame = 1f / 150f;
            Vector3d SpeedInto(int i, Func<int, float, Vector3d> at) => (at(i, 1f) - at(i, 1f - frame)) / (Step * frame);
            Vector3d SpeedOut(int i, Func<int, float, Vector3d> at) => (at(i, frame) - at(i, 0f)) / (Step * frame);
            Func<int, float, Vector3d> curve = (i, t) => ThrustPosition(frames, i, t);
            Func<int, float, Vector3d> line = (i, t) => Vector3d.Lerp(World(frames[i]), World(frames[i + 1]), t);
            for (int i = 1; i < frames.Count - 1; i++)
            {
                Assert.InRange((SpeedOut(i, line) - SpeedInto(i - 1, line)).magnitude, 30.0, 45.0);
                // Two half frames of 12 m/s2 remain: the curve itself bending.
                Assert.InRange((SpeedOut(i, curve) - SpeedInto(i - 1, curve)).magnitude, 0.0, 0.35);
                // Beside a pair that stays straight the jump is half of what the line has.
                Assert.InRange((SpeedOut(i, line) - SpeedInto(i - 1, curve)).magnitude, 15.0, 23.0);
            }
        }

        private static List<TrajectoryPoint> WithVelocity(List<TrajectoryPoint> frames, int i,
            Func<TrajectoryPoint, Vector3> velocity)
        {
            var copy = new List<TrajectoryPoint>(frames);
            TrajectoryPoint p = copy[i];
            p.velocity = velocity(p);
            copy[i] = p;
            return copy;
        }

        [Fact]
        public void VelocitiesThatCannotBeTrusted_KeepTheLine()
        {
            List<TrajectoryPoint> frames = Burn();
            string Refused(List<TrajectoryPoint> f)
            {
                Assert.False(Gate(f, 3, BurnScope(f), out string why));
                Assert.False(CoastArc.TryEvaluate(PairCurve.Line, World(f[3]), World(f[4]), f[3].velocity,
                    f[4].velocity, Step, 0.5f, Mun, out _));
                return why;
            }

            Assert.Equal("velocity-missing", Refused(WithVelocity(frames, 4, p => Vector3.zero)));
            Assert.Equal("velocity-missing", Refused(WithVelocity(WithVelocity(frames, 3, p => Vector3.zero), 4,
                p => Vector3.zero)));
            Refused(WithVelocity(frames, 4, p => new Vector3(float.NaN, p.velocity.y, p.velocity.z)));
            Refused(WithVelocity(frames, 4, p => new Vector3(float.PositiveInfinity, p.velocity.y, p.velocity.z)));
            // One end over the surface, the other inertial: in the same axes, and in others.
            Refused(WithVelocity(frames, 4, p => BurnSample(p.ut, 0.0, inertialVelocity: false, axes: 2.1).velocity));
            Refused(WithVelocity(frames, 4, p => BurnSample(p.ut, 0.0, inertialVelocity: false, axes: 0.4).velocity));
            // The axes moved between the two samples (a scene change).
            Refused(WithVelocity(frames, 4, p => (Vector3)Yaw(p.velocity, 0.2)));
            Refused(WithVelocity(frames, 4, p => (Vector3)Yaw(p.velocity, 2.0)));
            // Another vessel's, or scaled by a warp factor.
            Assert.Equal("velocity-does-not-fit-the-pair", Refused(WithVelocity(WithVelocity(frames, 3,
                p => p.velocity * 2f), 4, p => p.velocity * 2f)));
            // The mean fits and the change does not: only the neighbours can tell.
            Vector3 push = new Vector3(40f, 0f, 0f);
            Assert.Equal("neighbours-accelerate-otherwise", Refused(WithVelocity(WithVelocity(frames, 3,
                p => p.velocity + push), 4, p => p.velocity - push)));
        }

        [Fact]
        public void EngineCutOffInsideThePair_KeepsTheLine()
        {
            // Coasting from 1.5 s into the pair: the mean of its velocities is not the mean speed.
            List<TrajectoryPoint> frames = Burn(inertialVelocity: true, axes: 0.0);
            BurnState(frames[3].ut + 1.5, out Vector3d x, out Vector3d v);
            for (int i = 4; i < frames.Count; i++)
            {
                double dt = frames[i].ut - frames[3].ut - 1.5;
                Vector3d gravity = x * (-MunMu / Math.Pow(x.magnitude, 3));
                Vector3d at = Yaw(x + v * dt + gravity * (0.5 * dt * dt), -Omega * (frames[i].ut - Start));
                TrajectoryPoint p = frames[i];
                p.latitude = Math.Asin(at.y / at.magnitude) * 180.0 / Math.PI;
                p.longitude = Math.Atan2(at.z, at.x) * 180.0 / Math.PI;
                p.altitude = at.magnitude - MunRadius;
                p.velocity = (Vector3)(v + gravity * dt);
                frames[i] = p;
            }
            Assert.True(Gate(frames, 1, BurnScope(frames), out _));
            Assert.False(Gate(frames, 3, BurnScope(frames), out string reason));
            Assert.Equal("velocity-does-not-fit-the-pair", reason);
        }

        [Fact]
        public void Burn_NeedsANeighbour_AndItsOwnSection()
        {
            List<TrajectoryPoint> frames = Burn();
            CoastArcScope scope = BurnScope(frames);
            Assert.Equal(PairCurve.Thrust, scope.Curve);
            // 0.04 s apart: too short a neighbouring gap to measure an acceleration from.
            var tight = new List<TrajectoryPoint>
            {
                OnBurn(frames[3].ut - 0.04, 0.0), frames[3], frames[4], OnBurn(frames[4].ut + 0.04, 0.0),
            };
            Assert.False(Gate(tight, 1, BurnScope(tight), out string reason));
            Assert.Equal("no-neighbour-sample", reason);
            // The recorded velocities are not read for a coast section's pair.
            Assert.False(Gate(frames, 3, CoastArcScope.ForSection(Section(frames)), out reason));
            Assert.Equal("acceleration-is-not-gravity", reason);
            foreach (SegmentEnvironment other in new[] { SegmentEnvironment.Atmospheric, SegmentEnvironment.Approach,
                SegmentEnvironment.SurfaceMobile, SegmentEnvironment.SurfaceStationary })
                Assert.False(CoastArcScope.ForSection(Section(frames, other)).HasCurve);
            // Dense samples keep the line: under 2 cm of dip.
            List<TrajectoryPoint> dense = Enumerable.Range(0, 8).Select(i => OnBurn(Start + i * 0.1, 0.0)).ToList();
            Assert.False(Gate(dense, 3, BurnScope(dense), out reason));
            Assert.Equal("dip-below-threshold", reason);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Burn_EveryReaderDrawsTheSamePlace(bool inertialVelocity)
        {
            CelestialBody mun = InstallMun();
            List<TrajectoryPoint> frames = Burn(inertialVelocity);
            CoastArcScope scope = BurnScope(frames);
            var positioner = new ParsekFlightGhostPositioner(null);
            for (float t = 0.125f; t < 1f; t += 0.125f)
            {
                double ut = frames[3].ut + t * Step;
                Vector3d truth = World(OnBurn(ut, 0.0));
                ParsekFlight.GhostPosEntry entry = Entry(mun, frames[3], frames[4], t);
                Assert.True(positioner.TryPlaceOnCoastArc(ref entry, scope, 3, frames[3], frames[4],
                    out Vector3d update));
                Assert.Equal(PairCurve.Thrust, entry.pairCurve);
                Assert.InRange((update - truth).magnitude, 0.0, 0.03);
                Assert.True(ParsekFlightGhostPositioner.ResolvePointPairPosition(entry) == update, "t=" + t);

                int cachedIndex = 0;
                Assert.True(positioner.TryResolvePointWorldPosition(frames, ref cachedIndex, ut, out Vector3d drawn,
                    coastScope: scope));
                Assert.InRange((drawn - update).magnitude, 0.0, 1e-4);

                RecordingTree tree = TreeOf(Mothership(frames, SegmentEnvironment.ExoPropulsive));
                Assert.InRange((Anchor(Context(tree, arc: true), "mothership", ut) - update).magnitude, 0.0, 1e-4);
                // The recorder keeps the line.
                Assert.InRange((Anchor(Context(tree, arc: false), "mothership", ut)
                    - Vector3d.Lerp(World(frames[3]), World(frames[4]), t)).magnitude, 0.0, 1e-4);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Burn_EveryPlaybackAnchorHost_DrawsTheLanderOnItsTruePath(bool ghostAnchor)
        {
            AssertEveryAnchorHostIsOnTheTruePath(Burn(), ghostAnchor, OnBurn, SegmentEnvironment.ExoPropulsive);
        }
    }
}
