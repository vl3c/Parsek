using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    // The meeting point of a looped station dock (todo LOOPED-DOCK-LIVE-STATION, plan 2.1 / 4.1):
    // the station's recorded position at the recorded instant E, in the stored element frame.
    public class StationMeetingPointTests
    {
        internal const double KerbinRadius = 600000.0;
        internal const double KerbinMu = 3.5316e12;
        internal const double KerbinRotationPeriod = 21549.425;

        internal static BodyRotation Kerbin => new BodyRotation
        {
            BodyName = "Kerbin",
            Radius = KerbinRadius,
            GravParameter = KerbinMu,
            RotationPeriod = KerbinRotationPeriod,
            InitialRotationDeg = 90.0,
            Rotates = true,
        };

        internal static BodyRotation? Bodies(string name) => name == "Kerbin" ? Kerbin : (BodyRotation?)null;

        private static double Dist(Vector3d a, Vector3d b)
        {
            double dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static Quaternion Unit(float x, float y, float z, float w)
            => TrajectoryMath.PureNormalize(new Quaternion(x, y, z, w));

        private static TrajectoryPoint Sample(double ut, double lat, double lon, double alt, Quaternion rot)
            => new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, rotation = rot, bodyName = "Kerbin" };

        [Fact]
        public void BodyFixedToInertial_UsesRotationAtRecordedInstant()
        {
            BodyRotation body = Kerbin;
            Vector3d at1000 = StationMeetingPointMath.BodyFixedToStoredInertial(1.5, -74.5, 100000.0, body, 1000.0);
            Vector3d at4000 = StationMeetingPointMath.BodyFixedToStoredInertial(1.5, -74.5, 100000.0, body, 4000.0);

            // A second instant gives a different inertial point: the body turned under it.
            Assert.True(Dist(at1000, at4000) > 1000.0);

            // The same-instant rule: inertial longitude = body-fixed longitude + rotationAngle(ut).
            double rot1000 = 90.0 + 360.0 * 1000.0 / KerbinRotationPeriod;
            Vector3d expected = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(1.5, -74.5 + rot1000, 100000.0, KerbinRadius);
            Assert.True(Dist(expected, at1000) < 1e-6);

            // And BoundaryFrame lowers it back to the same body-fixed point at the same instant.
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                at4000, body, 4000.0, out double lat, out double lon, out double alt));
            Assert.Equal(1.5, lat, 9);
            Assert.Equal(-74.5, lon, 9);
            Assert.Equal(100000.0, alt, 5);
        }

        [Fact]
        public void BodyLocalPosition_RoundTripsLatLonAlt()
        {
            Vector3d p = StationMeetingPointMath.BodyLocalPosition(12.25, -140.5, 81234.5, KerbinRadius);
            Assert.True(StationMeetingPointMath.TryBodyLocalToLatLonAlt(p, KerbinRadius,
                out double lat, out double lon, out double alt));
            Assert.Equal(12.25, lat, 9);
            Assert.Equal(-140.5, lon, 9);
            Assert.Equal(81234.5, alt, 5);
            // Stock's GetRelSurfaceNVector layout: north on +y, lon 90 on +z.
            Vector3d north = StationMeetingPointMath.BodyLocalPosition(90.0, 0.0, 0.0, KerbinRadius);
            Assert.Equal(KerbinRadius, north.y, 6);
            Vector3d east = StationMeetingPointMath.BodyLocalPosition(0.0, 90.0, 0.0, KerbinRadius);
            Assert.Equal(KerbinRadius, east.z, 6);
        }

        // The station is authored first (position + attitude), the chaser placed against it the
        // way the recorder writes a Relative section: anchor-local offset Inverse(A) * (chaser -
        // station), anchor-local rotation Inverse(A) * F, shadow = the chaser's body-fixed sample.
        private static TrackSection AuthorRelativeSection(
            double ut, double stLat, double stLon, double stAlt,
            Quaternion anchorAttitude, Quaternion chaserAttitude, Vector3 anchorLocalOffset)
        {
            Vector3d station = StationMeetingPointMath.BodyLocalPosition(stLat, stLon, stAlt, KerbinRadius);
            Vector3 bodyOffset = TrajectoryMath.PureRotateVector(anchorAttitude, anchorLocalOffset);
            var chaser = new Vector3d(station.x + bodyOffset.x, station.y + bodyOffset.y, station.z + bodyOffset.z);
            Assert.True(StationMeetingPointMath.TryBodyLocalToLatLonAlt(chaser, KerbinRadius,
                out double cLat, out double cLon, out double cAlt));
            Quaternion localRot = TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(anchorAttitude), chaserAttitude);
            return new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = ut,
                endUT = ut + 10.0,
                anchorVesselId = 999,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = ut, latitude = anchorLocalOffset.x, longitude = anchorLocalOffset.y,
                        altitude = anchorLocalOffset.z, rotation = localRot, bodyName = "Kerbin"
                    }
                },
                bodyFixedFrames = new List<TrajectoryPoint> { Sample(ut, cLat, cLon, cAlt, chaserAttitude) },
            };
        }

        [Fact]
        public void FromRelativeSection_RecoversAnchorPosition()
        {
            Quaternion a = Unit(0.1f, 0.7f, -0.2f, 0.6f);
            Quaternion f = Unit(-0.3f, 0.2f, 0.5f, 0.75f);
            var offset = new Vector3(120f, -40f, 300f);
            TrackSection sec = AuthorRelativeSection(5000.0, 0.3, -74.5, 120000.0, a, f, offset);

            Assert.True(StationMeetingPointMath.TryFromRelativeSection(sec, 5000.0, false, Bodies, out StationMeetingPoint mp));

            Assert.Equal(StationMeetingSource.RelativeSection, mp.Source);
            Assert.Equal(5000.0, mp.UT);
            Assert.Equal("Kerbin", mp.BodyName);
            Vector3d expected = StationMeetingPointMath.BodyFixedToStoredInertial(0.3, -74.5, 120000.0, Kerbin, 5000.0);
            Assert.True(Dist(expected, mp.Inertial) < 1e-3,
                "station recovered within 1 mm, got " + Dist(expected, mp.Inertial));
            // A wrong attitude composition (anchor taken as the chaser's) misses by metres.
            Vector3d chaserInertial = StationMeetingPointMath.BodyFixedToStoredInertial(
                sec.bodyFixedFrames[0].latitude, sec.bodyFixedFrames[0].longitude,
                sec.bodyFixedFrames[0].altitude, Kerbin, 5000.0);
            Assert.True(Dist(chaserInertial, mp.Inertial) > 300.0);
        }

        [Fact]
        public void FromRelativeSection_OwnerIsStation_ReadsShadowItself()
        {
            Quaternion a = Unit(0f, 0f, 0f, 1f);
            TrackSection sec = AuthorRelativeSection(5000.0, 0.3, -74.5, 120000.0, a, a, new Vector3(50f, 0f, 0f));
            TrajectoryPoint s = sec.bodyFixedFrames[0];

            Assert.True(StationMeetingPointMath.TryFromRelativeSection(sec, 0.0, true, Bodies, out StationMeetingPoint mp));

            Assert.Equal(StationMeetingSource.RelativeSectionOwner, mp.Source);
            Vector3d expected = StationMeetingPointMath.BodyFixedToStoredInertial(s.latitude, s.longitude, s.altitude, Kerbin, 5000.0);
            Assert.True(Dist(expected, mp.Inertial) < 1e-6);
        }

        [Fact]
        public void FromRelativeSection_NotRelativeOrUnknownBody_False()
        {
            Quaternion a = Unit(0f, 0f, 0f, 1f);
            TrackSection sec = AuthorRelativeSection(5000.0, 0.3, -74.5, 120000.0, a, a, new Vector3(50f, 0f, 0f));
            sec.referenceFrame = ReferenceFrame.Absolute;
            Assert.False(StationMeetingPointMath.TryFromRelativeSection(sec, 0.0, false, Bodies, out _));
            sec.referenceFrame = ReferenceFrame.Relative;
            Assert.False(StationMeetingPointMath.TryFromRelativeSection(sec, 0.0, false, _ => null, out _));
            // Samples before the window start are skipped: none left.
            Assert.False(StationMeetingPointMath.TryFromRelativeSection(sec, 6000.0, false, Bodies, out _));
        }

        private static Recording ChaserWith(params TrackSection[] sections)
        {
            var rec = new Recording { RecordingId = "chaser", VesselPersistentId = 111 };
            rec.TrackSections.AddRange(sections);
            return rec;
        }

        private static TrackSection Absolute(double start, double end, params TrajectoryPoint[] pts)
            => new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint>(pts),
            };

        [Fact]
        public void FromDockBranchPoint_UsesChaserPositionAtDockUT()
        {
            Quaternion id = Unit(0f, 0f, 0f, 1f);
            Recording chaser = ChaserWith(Absolute(100.0, 102.0,
                Sample(100.0, 0.5, 10.0, 100000.0, id),
                Sample(101.0, 0.5, 10.01, 100000.0, id),
                Sample(102.0, 0.5, 10.02, 100010.0, id)));

            // Exactly on a sample: that sample at its own instant.
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 102.0, Bodies, out StationMeetingPoint exact));
            Assert.Equal(StationMeetingSource.DockBranchPoint, exact.Source);
            Assert.Equal(102.0, exact.UT);
            Assert.Equal(0.5, exact.Latitude, 7);
            Assert.Equal(10.02, exact.Longitude, 7);
            Assert.Equal(100010.0, exact.Altitude, 3);

            // Between samples: both lifted at their own instants, interpolated in the stored frame.
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 101.5, Bodies, out StationMeetingPoint mid));
            Vector3d pa = StationMeetingPointMath.BodyFixedToStoredInertial(0.5, 10.01, 100000.0, Kerbin, 101.0);
            Vector3d pb = StationMeetingPointMath.BodyFixedToStoredInertial(0.5, 10.02, 100010.0, Kerbin, 102.0);
            var expected = new Vector3d((pa.x + pb.x) / 2, (pa.y + pb.y) / 2, (pa.z + pb.z) / 2);
            Assert.True(Dist(expected, mid.Inertial) < 1e-6);
            Assert.Equal(101.5, mid.UT);

            // Outside every section: no meeting point.
            Assert.False(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 50.0, Bodies, out _));
            Assert.False(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 110.0, Bodies, out _));
        }

        [Fact]
        public void FromDockBranchPoint_RelativeSectionAtDock_ReadsBodyFixedShadow()
        {
            Quaternion id = Unit(0f, 0f, 0f, 1f);
            var rel = new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 200.0,
                endUT = 210.0,
                anchorRecordingId = "station",
                // anchor-local metres in lat/lon/alt: would sit deep inside the planet if read as body-fixed
                frames = new List<TrajectoryPoint> { Sample(210.0, 3.0, -2.0, 5.0, id) },
                bodyFixedFrames = new List<TrajectoryPoint> { Sample(210.0, -1.25, 33.0, 95000.0, id) },
            };
            Recording chaser = ChaserWith(Absolute(100.0, 200.0, Sample(200.0, 0.0, 0.0, 90000.0, id)), rel);

            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 210.0, Bodies, out StationMeetingPoint mp));
            Assert.Equal(-1.25, mp.Latitude, 7);
            Assert.Equal(33.0, mp.Longitude, 7);
            Assert.Equal(95000.0, mp.Altitude, 3);
        }

        [Fact]
        public void FromDockBranchPoint_OrbitalCheckpoint_ReadsConicInStoredFrame()
        {
            var seg = new OrbitSegment
            {
                startUT = 0.0, endUT = 5000.0, bodyName = "Kerbin",
                inclination = 3.0, eccentricity = 0.01, semiMajorAxis = 700000.0,
                longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 10.0,
                meanAnomalyAtEpoch = 0.2, epoch = 0.0,
            };
            var sec = new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 0.0,
                endUT = 5000.0,
                checkpoints = new List<OrbitSegment> { seg },
            };
            Recording chaser = ChaserWith(sec);

            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 1234.0, Bodies, out StationMeetingPoint mp));
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, KerbinMu, out TwoBodyOrbit orbit));
            Assert.True(Dist(orbit.GetPositionAtUT(1234.0), mp.Inertial) < 1e-3);
        }

        // ---- The meeting point's velocity (owner ruling 2026-12-12, fable review E1) ---------

        private static OrbitSegment Conic(double sma, double ecc, double inc = 5.0)
            => new OrbitSegment
            {
                startUT = 0.0, endUT = 1e7, bodyName = "Kerbin",
                semiMajorAxis = sma, eccentricity = ecc, inclination = inc,
                longitudeOfAscendingNode = 30.0, argumentOfPeriapsis = 40.0,
                meanAnomalyAtEpoch = 0.5, epoch = 0.0,
            };

        private static TwoBodyOrbit StoredOrbit(OrbitSegment seg)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, KerbinMu, out TwoBodyOrbit o));
            return o;
        }

        private static Vector3d VelocityOf(OrbitSegment seg, double ut)
        {
            StoredOrbit(seg).GetStateAtUT(ut, out _, out Vector3d v);
            return v;
        }

        // The recorder's view of a vessel on the conic: body-fixed samples at each UT.
        private static TrajectoryPoint SampleOn(OrbitSegment seg, double ut)
        {
            Vector3d p = StoredOrbit(seg).GetPositionAtUT(ut);
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(p, Kerbin, ut,
                out double lat, out double lon, out double alt));
            return Sample(ut, lat, lon, alt, Unit(0f, 0f, 0f, 1f));
        }

        [Theory]
        [InlineData(700000.0, 0.001, 0.02)]
        [InlineData(700000.0, 0.001, 1.0)]
        [InlineData(700000.0, 0.001, 10.0)]
        [InlineData(1000000.0, 0.3, 0.02)]
        [InlineData(1000000.0, 0.3, 5.0)]
        [InlineData(1000000.0, 0.3, 10.0)]
        [InlineData(10000000.0, 0.001, 10.0)]
        public void CoastingVelocity_OnAConic_IsTheConicVelocity(double sma, double ecc, double span)
        {
            OrbitSegment seg = Conic(sma, ecc);
            TwoBodyOrbit o = StoredOrbit(seg);
            // Near periapsis for the eccentric orbit, where the acceleration and its rate peak.
            double ta = 0.98 * o.Period;
            double tb = ta + span;
            Vector3d pa = o.GetPositionAtUT(ta), pb = o.GetPositionAtUT(tb);
            foreach (double ut in new[] { ta, 0.5 * (ta + tb), tb, tb + 0.9, ta - 0.9 })
            {
                Assert.True(StationMeetingPointMath.TryCoastingVelocity(pa, ta, pb, tb, ut, KerbinMu, out Vector3d v));
                double err = Dist(v, VelocityOf(seg, ut));
                Assert.True(err < 0.005, "span " + span + " ut " + ut + " error " + err + " m/s");
                // Either order.
                Assert.True(StationMeetingPointMath.TryCoastingVelocity(pb, tb, pa, ta, ut, KerbinMu, out Vector3d w));
                Assert.True(Dist(v, w) < 1e-9);
            }
        }

        [Fact]
        public void CoastingVelocity_RefusesAZeroOrLongSpanOrAFarInstant()
        {
            OrbitSegment seg = Conic(700000.0, 0.001);
            TwoBodyOrbit o = StoredOrbit(seg);
            Vector3d p0 = o.GetPositionAtUT(100.0);
            Assert.False(StationMeetingPointMath.TryCoastingVelocity(p0, 100.0, p0, 100.0, 100.0, KerbinMu, out _));
            double tooLong = 100.0 + StationMeetingPointMath.MaxVelocitySampleSpanSeconds + 0.5;
            Assert.False(StationMeetingPointMath.TryCoastingVelocity(
                p0, 100.0, o.GetPositionAtUT(tooLong), tooLong, 100.0, KerbinMu, out _));
            Assert.False(StationMeetingPointMath.TryCoastingVelocity(
                p0, 100.0, o.GetPositionAtUT(101.0), 101.0, 105.0, KerbinMu, out _));
            Assert.False(StationMeetingPointMath.TryCoastingVelocity(
                p0, 100.0, o.GetPositionAtUT(101.0), 101.0, 100.0, 0.0, out _));
        }

        // ---- A dock's station velocity: the station's, never the docking ship's ----------------

        private const double DockUT = 2002.25;

        // The docking ship: on the station's path at the dock, closing at `closing` m/s prograde
        // (its own conic through the station's position with that extra speed).
        private static OrbitSegment ClosingConic(OrbitSegment station, double ut, double closing)
        {
            StoredOrbit(station).GetStateAtUT(ut, out Vector3d p, out Vector3d v);
            double m = Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            var nv = new Vector3d(v.x + v.x / m * closing, v.y + v.y / m * closing, v.z + v.z / m * closing);
            return StationOrbitMatchTests.SegmentFromState(p, nv, ut);
        }

        private static Recording ChaserClosingAt(OrbitSegment station, double closing)
        {
            OrbitSegment chaserConic = ClosingConic(station, DockUT, closing);
            var pts = new List<TrajectoryPoint>();
            for (int i = 0; i <= 10; i++)
                pts.Add(SampleOn(chaserConic, 1998.0 + 0.5 * i));
            return ChaserWith(Absolute(1998.0, DockUT, pts.ToArray()));
        }

        private static Recording StackWith(params TrackSection[] sections)
        {
            var rec = new Recording { RecordingId = "stack", VesselPersistentId = 222 };
            rec.TrackSections.AddRange(sections);
            return rec;
        }

        private static TrackSection Coasting(TrackSection sec)
        {
            sec.environment = SegmentEnvironment.ExoBallistic;
            return sec;
        }

        // The stack after the dock: samples on the station's conic from `first`, every `step` s.
        private static Recording StackOn(OrbitSegment station, double first, double step, int count,
            SegmentEnvironment env = SegmentEnvironment.ExoBallistic)
        {
            var pts = new List<TrajectoryPoint>();
            for (int i = 0; i < count; i++)
                pts.Add(SampleOn(station, first + step * i));
            TrackSection sec = Absolute(DockUT, first + step * Math.Max(0, count - 1) + 0.02, pts.ToArray());
            sec.environment = env;
            return StackWith(sec);
        }

        private static StationLiveOrbit LiveOn(OrbitSegment seg) => new StationLiveOrbit
        {
            Found = true, Elements = seg, BodyGravParameter = KerbinMu, BodyRadius = KerbinRadius,
            BodyHasAtmosphere = true, BodyAtmosphereDepth = 70000.0,
        };

        // catches: the docking ship's samples (which close on the station at its contact speed)
        // being read as the station's velocity: an unchanged station would then read Moved by
        // the closing speed (the LSD-2 fixture's dock source read 0.93 m/s that way).
        [Fact]
        public void FromDockBranchPoint_TheChasersSamplesNeverGiveTheVelocity()
        {
            OrbitSegment station = Conic(700000.0, 0.001);
            Recording chaser = ChaserClosingAt(station, 0.93);

            // Between samples, on a sample, past the last within the clamp: a position, no velocity.
            foreach (double dockUT in new[] { 2001.75, DockUT, 2002.9 })
            {
                Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, dockUT, Bodies, out StationMeetingPoint mp));
                Assert.False(mp.HasVelocity, "dock " + dockUT);
                Assert.Equal(StationVelocitySource.None, mp.VelocitySource);
                Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, dockUT, null, null, Bodies, out mp));
                Assert.False(mp.HasVelocity, "dock " + dockUT + " (no stack, no station recording)");
            }

            // A chaser on rails at the dock (a checkpoint conic): still no velocity.
            var onRails = new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = 0.0, endUT = 5000.0,
                checkpoints = new List<OrbitSegment> { ClosingConic(station, DockUT, 0.93) },
            };
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(ChaserWith(onRails), DockUT, Bodies, out StationMeetingPoint c));
            Assert.False(c.HasVelocity);

            // Without a velocity the unchanged station matches on the distance alone.
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, DockUT, Bodies, out StationMeetingPoint m));
            StationOrbitMatchResult r = StationOrbitMatch.Classify(m, null, LiveOn(station));
            Assert.Equal(StationOrbitClass.Match, r.Class);
            Assert.True(double.IsNaN(r.SpeedDeltaMetersPerSecond));
        }

        // catches: the stack's velocity not carried back to the dock UT (2.5 s of gravity is
        // about 19 m/s in low orbit), the couple's own sample at the dock read as a coasting
        // one, or the docking ship's velocity winning over the stack's.
        [Theory]
        [InlineData(0.04, 3.0)]   // LSD-1's shape: first sample 0.04 s after the dock, 3 s apart
        [InlineData(0.06, 1.22)]  // LSD-2's shape
        [InlineData(2.5, 0.2)]
        [InlineData(9.5, 0.5)]
        public void FromDockBranchPoint_TheDockedStackGivesTheStationVelocity(double firstAfter, double step)
        {
            OrbitSegment station = Conic(700000.0, 0.001);
            Recording chaser = ChaserClosingAt(station, 0.93);
            Recording stack = StackOn(station, DockUT + firstAfter, step, 4);
            // The couple's own sample AT the dock (the merged child's seed) is not a coasting one.
            stack.TrackSections[0].frames.Insert(0, SampleOn(ClosingConic(station, DockUT, 0.93), DockUT));

            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, DockUT, stack, null, Bodies,
                out StationMeetingPoint mp));
            Assert.True(mp.HasVelocity);
            Assert.Equal(StationVelocitySource.DockedStack, mp.VelocitySource);
            double err = Dist(mp.InertialVelocity, VelocityOf(station, DockUT));
            Assert.True(err < 0.01, "stack velocity error " + err + " m/s");

            StationOrbitMatchResult r = StationOrbitMatch.Classify(mp, null, LiveOn(station));
            Assert.Equal(StationOrbitClass.Match, r.Class);
            Assert.True(r.SpeedDeltaMetersPerSecond < 0.01, "speed delta " + r.SpeedDeltaMetersPerSecond);
        }

        // catches: a stack that burned right after the dock, or one first sampled long after it,
        // being read as the station's velocity at the dock; the station's own recording not
        // taking over; and the stack winning over it when both exist.
        [Fact]
        public void FromDockBranchPoint_StackRefusals_FallBackToTheStationRecording()
        {
            OrbitSegment station = Conic(700000.0, 0.001);
            Recording chaser = ChaserClosingAt(station, 0.93);
            Recording burning = StackOn(station, DockUT + 0.05, 0.5, 4, SegmentEnvironment.ExoPropulsive);
            Recording late = StackOn(station, DockUT + StationMeetingPointMath.MaxVelocitySampleSpanSeconds + 1.0, 0.5, 4);
            Recording single = StackOn(station, DockUT + 0.05, 0.5, 1);
            var pts = new List<TrajectoryPoint>();
            for (int i = 0; i <= 8; i++)
                pts.Add(SampleOn(station, 1999.0 + 0.5 * i));
            Recording own = StackWith(Coasting(Absolute(1999.0, 2003.0, pts.ToArray())));

            foreach (Recording stack in new[] { burning, late, single, null })
            {
                Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, DockUT, stack, null, Bodies,
                    out StationMeetingPoint none));
                Assert.False(none.HasVelocity);

                Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, DockUT, stack, own, Bodies,
                    out StationMeetingPoint mp));
                Assert.True(mp.HasVelocity);
                Assert.Equal(StationVelocitySource.StationRecording, mp.VelocitySource);
                double err = Dist(mp.InertialVelocity, VelocityOf(station, DockUT));
                Assert.True(err < 0.01, "station recording velocity error " + err + " m/s");
            }

            // Both: the stack decides.
            Recording good = StackOn(station, DockUT + 0.05, 0.5, 4);
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, DockUT, good, own, Bodies,
                out StationMeetingPoint both));
            Assert.Equal(StationVelocitySource.DockedStack, both.VelocitySource);

            // A station recording that does not coast there, or is sampled too sparsely, gives none.
            TrackSection burningSection = Absolute(1999.0, 2003.0, pts.ToArray());
            burningSection.environment = SegmentEnvironment.ExoPropulsive;
            Recording ownBurning = StackWith(burningSection);
            Recording ownSparse = StackWith(Coasting(Absolute(1980.0, 2030.0, SampleOn(station, 1980.0), SampleOn(station, 2030.0))));
            foreach (Recording bad in new[] { ownBurning, ownSparse })
            {
                Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, DockUT, null, bad, Bodies,
                    out StationMeetingPoint mp));
                Assert.False(mp.HasVelocity);
            }
        }

        // catches: a stack or station on rails (a checkpoint conic) giving no velocity, or the
        // conic read at the wrong instant.
        [Fact]
        public void FromDockBranchPoint_StackOrStationOnRails_GivesTheConicVelocity()
        {
            OrbitSegment station = Conic(700000.0, 0.01, 3.0);
            Recording chaser = ChaserClosingAt(station, 0.93);
            var rails = new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = DockUT + 0.5,
                endUT = 5000.0,
                checkpoints = new List<OrbitSegment> { station },
            };
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, DockUT, StackWith(rails), null, Bodies,
                out StationMeetingPoint mp));
            Assert.Equal(StationVelocitySource.DockedStack, mp.VelocitySource);
            Assert.True(Dist(mp.InertialVelocity, VelocityOf(station, DockUT)) < 1e-6);

            rails.startUT = 0.0;
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, DockUT, null, StackWith(rails), Bodies,
                out StationMeetingPoint own));
            Assert.Equal(StationVelocitySource.StationRecording, own.VelocitySource);
            Assert.True(Dist(own.InertialVelocity, VelocityOf(station, DockUT)) < 1e-6);
        }

        // catches: the conic carry going the wrong way in time or dropping the gravity term.
        [Fact]
        public void CarryOnConic_IsTheConicVelocityAtTheOtherInstant()
        {
            OrbitSegment seg = Conic(1000000.0, 0.3);
            TwoBodyOrbit o = StoredOrbit(seg);
            o.GetStateAtUT(500.0, out Vector3d p, out Vector3d v);
            foreach (double to in new[] { 500.0, 497.5, 510.0, 300.0 })
            {
                Assert.True(StationMeetingPointMath.TryCarryOnConic(p, v, 500.0, to, KerbinMu, out Vector3d w));
                Assert.True(Dist(w, VelocityOf(seg, to)) < 1e-6, "to " + to);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FromRelativeSection_CarriesTheStationVelocity(bool ownerIsStation)
        {
            // The station on a conic; the chaser held 300 m off it in the station's frame (a
            // fixed attitude), sampled every 0.2 s the way the recorder writes a Relative section.
            OrbitSegment seg = Conic(700000.0, 0.001);
            Quaternion a = Unit(0.1f, 0.7f, -0.2f, 0.6f);
            Quaternion f = Unit(-0.3f, 0.2f, 0.5f, 0.75f);
            var offset = new Vector3(120f, -40f, 300f);
            var frames = new List<TrajectoryPoint>();
            var shadow = new List<TrajectoryPoint>();
            for (int i = 0; i < 6; i++)
            {
                double ut = 3000.0 + 0.2 * i;
                TrajectoryPoint st = SampleOn(seg, ut);
                if (ownerIsStation)
                {
                    shadow.Add(st);
                    continue;
                }
                TrackSection one = AuthorRelativeSection(ut, st.latitude, st.longitude, st.altitude, a, f, offset);
                frames.Add(one.frames[0]);
                shadow.Add(one.bodyFixedFrames[0]);
            }
            var sec = new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 3000.0,
                endUT = 3001.0,
                anchorVesselId = 999,
                frames = ownerIsStation ? new List<TrajectoryPoint>() : frames,
                bodyFixedFrames = shadow,
            };

            // The first sample (velocity from the next one) and the last (from the previous one).
            foreach (double notBefore in new[] { 3000.0, 3001.0 })
            {
                Assert.True(StationMeetingPointMath.TryFromRelativeSection(sec, notBefore, ownerIsStation, Bodies,
                    out StationMeetingPoint mp));
                Assert.True(mp.HasVelocity);
                double err = Dist(mp.InertialVelocity, VelocityOf(seg, mp.UT));
                Assert.True(err < 0.01, "notBefore " + notBefore + " velocity error " + err + " m/s");
            }
        }

        // ---- Reading the station's velocity from samples: no single short pair decides --------

        // A sample stamped `ut` whose position is the conic's at `ut - skew` (the recorder wrote a
        // section's first / last sample a physics frame off its UT on the interbody fixture).
        private static TrajectoryPoint SkewedSampleOn(OrbitSegment seg, double ut, double skew)
        {
            TrajectoryPoint p = SampleOn(seg, ut - skew);
            p.ut = ut;
            return p;
        }

        private static StationMeetingPointMath.SamplePosition OwnPositions => (TrajectoryPoint s, out Vector3d p) =>
        {
            p = StationMeetingPointMath.BodyFixedToStoredInertial(s.latitude, s.longitude, s.altitude, Kerbin, s.ut);
            return true;
        };

        // catches: a section's first sample a physics frame (0.02 s) off its UT deciding the
        // velocity through one 0.2 s pair: about 2,200 m/s * 0.02 s / 0.2 s = 220 m/s off, a
        // false "station moved" (todo ROUTE-STATION-SPEED-CHECK-FALSE-MOVED, 38.8 m/s at the Mun).
        [Fact]
        public void RobustVelocity_ASectionEdgeSampleAFrameOff_IsLeftOut()
        {
            OrbitSegment seg = Conic(700000.0, 0.001);
            var pts = new List<TrajectoryPoint> { SkewedSampleOn(seg, 5000.0, 0.02) };
            for (int i = 1; i < 15; i++)
                pts.Add(SampleOn(seg, 5000.0 + 0.2 * i));
            pts.Add(SkewedSampleOn(seg, 5003.0, -0.02));

            // The old single pair: the edge sample and its neighbour.
            Vector3d p0 = StationMeetingPointMath.BodyFixedToStoredInertial(pts[0].latitude, pts[0].longitude, pts[0].altitude, Kerbin, pts[0].ut);
            Vector3d p1 = StationMeetingPointMath.BodyFixedToStoredInertial(pts[1].latitude, pts[1].longitude, pts[1].altitude, Kerbin, pts[1].ut);
            Assert.True(StationMeetingPointMath.TryCoastingVelocity(p0, pts[0].ut, p1, pts[1].ut, 5000.0, KerbinMu, out Vector3d single));
            Assert.True(Dist(single, VelocityOf(seg, 5000.0)) > 50.0);

            foreach (double ut in new[] { 5000.0, 5001.5, 5003.0 })
            {
                Assert.True(StationMeetingPointMath.TryRobustSampleVelocity(pts, 5000.0, 5003.0, ut,
                    ut - StationMeetingPointMath.VelocityWindowSeconds, ut + StationMeetingPointMath.VelocityWindowSeconds,
                    Kerbin, OwnPositions, out Vector3d v));
                double err = Dist(v, VelocityOf(seg, ut));
                Assert.True(err < 0.01, "ut " + ut + " error " + err + " m/s");
            }
        }

        // catches: a station met by a flight recorded at the lowest density, a sample every 8 s, having no speed: a push of a few m/s was
        // not allowed for then.
        [Theory]
        [InlineData(700000.0, 0.001)]
        [InlineData(700000.0, 0.05)]
        public void RobustVelocity_SamplesEightSecondsApart_AreEnough(double semiMajorAxis, double eccentricity)
        {
            OrbitSegment seg = Conic(semiMajorAxis, eccentricity);
            var pts = new List<TrajectoryPoint>();
            for (int i = 0; i < 6; i++)
                pts.Add(SampleOn(seg, 5000.0 + 8.0 * i));
            foreach (double ut in new[] { 5000.0, 5004.0, 5016.0 })
            {
                Assert.True(StationMeetingPointMath.TryRobustSampleVelocity(pts, 5000.0, 5040.0, ut,
                    ut - StationMeetingPointMath.VelocityWindowSeconds, ut + StationMeetingPointMath.VelocityWindowSeconds,
                    Kerbin, OwnPositions, out Vector3d v));
                double err = Dist(v, VelocityOf(seg, ut));
                Assert.True(err < 0.02, "ut " + ut + " error " + err + " m/s");
            }
        }

        // catches: one bad interior sample (9 m off) pulling the reading: the pairs that hold it
        // disagree with the rest and are left out.
        [Fact]
        public void RobustVelocity_OneBadInteriorSample_TheOtherPairsDecide()
        {
            OrbitSegment seg = Conic(700000.0, 0.001);
            var pts = new List<TrajectoryPoint>();
            for (int i = 0; i < 8; i++)
                pts.Add(i == 3 ? SkewedSampleOn(seg, 6000.0 + 0.5 * i, 0.004) : SampleOn(seg, 6000.0 + 0.5 * i));
            Assert.True(StationMeetingPointMath.TryRobustSampleVelocity(pts, 5990.0, 6010.0, 6000.0,
                5995.0, 6005.0, Kerbin, OwnPositions, out Vector3d v));
            double err = Dist(v, VelocityOf(seg, 6000.0));
            Assert.True(err < 0.05, "error " + err + " m/s");
        }

        // catches: samples that do not agree on a velocity still giving one (and with it a false
        // "moved"): with no agreement there is no velocity, and the distance alone decides.
        [Fact]
        public void RobustVelocity_SamplesThatDisagree_GiveNoVelocity()
        {
            OrbitSegment seg = Conic(700000.0, 0.001);
            var pts = new List<TrajectoryPoint>
            {
                SampleOn(seg, 7000.0),
                SkewedSampleOn(seg, 7000.2, 0.02),
                SkewedSampleOn(seg, 7000.4, -0.03),
            };
            Assert.False(StationMeetingPointMath.TryRobustSampleVelocity(pts, 6990.0, 7010.0, 7000.0,
                6995.0, 7005.0, Kerbin, OwnPositions, out _));

            // Only two usable samples: one pair, taken as it is (nothing to compare it with).
            Assert.True(StationMeetingPointMath.TryRobustSampleVelocity(pts.GetRange(0, 2), 6990.0, 7010.0, 7000.0,
                6995.0, 7005.0, Kerbin, OwnPositions, out _));
        }

        // catches: a docked stack whose last sample in the window is the section's end sample a
        // frame off (bdock-relative-recorded: samples 0.04 s, 3.04 s and 3.12 s after the dock,
        // the last one off): the two interior samples decide.
        [Fact]
        public void StationVelocityAfterDock_TheSectionsEndSampleIsLeftOut()
        {
            OrbitSegment station = Conic(700000.0, 0.001);
            var pts = new List<TrajectoryPoint>
            {
                SampleOn(station, DockUT + 0.04),
                SampleOn(station, DockUT + 3.04),
                SkewedSampleOn(station, DockUT + 3.12, 0.02),
            };
            TrackSection sec = Coasting(Absolute(DockUT + 0.02, DockUT + 3.12, pts.ToArray()));
            Assert.True(StationMeetingPointMath.TryStationVelocityAfterDock(StackWith(sec), DockUT, Kerbin, out Vector3d v));
            double err = Dist(v, VelocityOf(station, DockUT));
            Assert.True(err < 0.01, "error " + err + " m/s");
        }

        // A stack recorded as a stub (two samples one tick apart, the second off by `skew` degrees) and
        // the coast after it, on the station's conic.
        private static Recording StubThenCoast(OrbitSegment station, double skew,
            double stubSeconds = 0.04, SegmentEnvironment next = SegmentEnvironment.ExoBallistic, double gap = 0.0)
        {
            double end = DockUT + stubSeconds;
            TrackSection stub = Coasting(Absolute(DockUT, end,
                SampleOn(station, DockUT + 0.02), SkewedSampleOn(station, end, skew)));
            var pts = new List<TrajectoryPoint>();
            for (int i = 0; i <= 10; i++)
                pts.Add(SampleOn(station, end + gap + 0.5 * i));
            TrackSection coast = Absolute(end + gap, end + gap + 5.0, pts.ToArray());
            coast.environment = next;
            return StackWith(stub, coast);
        }

        private static StationOrbitMatchResult ClassifyAfter(Recording stack, OrbitSegment live, OrbitSegment recorded,
            out StationMeetingPoint m)
        {
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(
                ChaserClosingAt(recorded, 0.3), DockUT, stack, null, Bodies, out m));
            return StationOrbitMatch.Classify(m, null, LiveOn(live));
        }

        // catches: a first section of 0.04 s misreading the station's speed holds a station nobody moved
        // (bdock-station-flown-recorded, lane RDK-6: 2.52 m/s read, 1.91 real).
        [Fact]
        public void AfterDock_AStubSectionsMisreadSpeed_IsCheckedAgainstTheCoastAfterIt()
        {
            OrbitSegment station = Conic(700000.0, 0.001);
            Recording stack = StubThenCoast(station, 2.4e-4);
            StationOrbitMatchResult r = ClassifyAfter(stack, station, station, out StationMeetingPoint m);
            Assert.True(m.HasSettledVelocity);
            Assert.True(Dist(m.InertialVelocity, VelocityOf(station, DockUT)) > 15.1, "the stub does not misread");
            Assert.True(Dist(m.SettledVelocity, VelocityOf(station, DockUT)) < 0.05);
            Assert.Equal(StationOrbitClass.Match, r.Class);

            m.HasSettledVelocity = false;
            Assert.Equal(StationOrbitClass.Moved, StationOrbitMatch.Classify(m, null, LiveOn(station)).Class);
        }

        [Fact]
        public void AfterDock_AStationThatReallyChangedSpeed_StaysMovedByBothReadings()
        {
            OrbitSegment station = Conic(700000.0, 0.001);
            StationOrbitMatchResult r = ClassifyAfter(
                StubThenCoast(station, 2.4e-4), ClosingConic(station, DockUT, 20.0), station, out StationMeetingPoint m);
            Assert.True(m.HasSettledVelocity);
            Assert.True(r.MovedBySpeed);
            Assert.InRange(r.SpeedDeltaMetersPerSecond, 19.8, 20.2);
        }

        [Theory]
        [InlineData(1.5, SegmentEnvironment.ExoBallistic, 0.0)] // the first section is long enough
        [InlineData(0.04, SegmentEnvironment.ExoPropulsive, 0.0)] // the next one burns
        [InlineData(0.04, SegmentEnvironment.ExoBallistic, 3.0)] // the next one does not touch it
        public void AfterDock_NoSecondReading_WhereTheCoastCannotSpeakForTheDock(
            double stubSeconds, SegmentEnvironment next, double gap)
        {
            OrbitSegment station = Conic(700000.0, 0.001);
            ClassifyAfter(StubThenCoast(station, 0.0, stubSeconds, next, gap), station, station, out StationMeetingPoint m);
            Assert.True(m.HasVelocity);
            Assert.False(m.HasSettledVelocity);
        }
    }
}
